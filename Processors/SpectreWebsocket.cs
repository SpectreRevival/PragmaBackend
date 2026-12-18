using Model.Persistence;
using Npgsql;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Serilog;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.IdentityModel.Tokens.Jwt;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Processors.Sessions;

namespace Processors;

public partial class SpectreWebsocket : Rpcs.IRpcSession, ISessionConnection
{
    // how long a player who lost every connection keeps their party, in case they come back
    private static readonly TimeSpan DisconnectGracePeriod = TimeSpan.FromSeconds(60);
    // a client this far behind isn't reading; it is disconnected rather than held in memory
    private const int MaxQueuedMessages = 1024;

    public required Guid PlayerId { get; init; }
    public bool IsPartnerSession { get; }
    public Guid ConnectionId { get; } = Guid.NewGuid();
    private WebSocket Socket { get; init; }
    private static readonly int MAX_BUFFER_SIZE = 32 * 1024 * 1024;

    /// <summary>What is sent, in order. One writer sends it, so a slow client never holds up whoever sends to it.</summary>
    private sealed record Outgoing(string Body, SpectreRpcType? NotificationType = null, string? Payload = null);
    private readonly Channel<Outgoing> outbox = Channel.CreateBounded<Outgoing>(
        new BoundedChannelOptions(MaxQueuedMessages) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly ConcurrentDictionary<string, bool> handledServices = new();

    partial void ResolveSessionIdentity(JwtSecurityToken jwt, ref Guid playerId, ref bool isPartnerSession);
    partial void InitTracing();
    partial void TraceConnect();
    partial void TraceRequestReceived(string rpcType, int requestId);
    partial void TraceAfterProcess();
    partial void TraceAfterResponse();
    partial void TraceRpcComplete(string rpcType, int requestId, string requestPayload, string responsePayload, int notifications);
    partial void TraceProcessorError(string rpcType, int requestId, string message);
    partial void TraceNotification(string rpcType, int sequence, string payload);
    partial void TraceDisconnect();

    [SetsRequiredMembers]
    public SpectreWebsocket(HttpContext upgradeRequest, WebSocket webSocket)
    {
        Socket = webSocket;
        StringValues token = upgradeRequest.Request.Headers.Authorization;
        if (StringValues.IsNullOrEmpty(token))
        {
            throw new InvalidDataException("tried to start websocket connection without authorization header");
        }
        string bearer = token.ToString();
        if (!bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("auth header was not a bearer token");
        }
        string rawJwt = bearer[7..].Trim();
        JwtSecurityToken jwt = new JwtSecurityTokenHandler().ReadJwtToken(rawJwt);
        Guid sessionPlayerId = Guid.Empty;
        bool isPartnerSession = false;
        ResolveSessionIdentity(jwt, ref sessionPlayerId, ref isPartnerSession);
        IsPartnerSession = isPartnerSession;
        if (!IsPartnerSession)
        {
            Guid? possiblePID = Guid.Parse(jwt.Claims.FirstOrDefault(c => c.Type == "pragmaPlayerId")?.Value ?? throw new InvalidDataException("failed to get value for pragmaPlayerId claim"));
            if (possiblePID == null)
            {
                throw new InvalidDataException("No valid GUID on pragmaPlayerId claim");
            }
            sessionPlayerId = (Guid)possiblePID;
        }
        PlayerId = sessionPlayerId;
        if (!IsPartnerSession)
        {
            SessionManager.Register(this);
        }
        InitTracing();
    }

    /// <summary>
    /// The player a request may act on. Clients can only act on themselves, whatever id they send.
    /// Partner sessions are our own game servers and act on the player they name.
    /// </summary>
    public Guid ResolveActingPlayer(string requestedPlayerId)
    {
        return IsPartnerSession ? Guid.Parse(requestedPlayerId) : PlayerId;
    }

    public bool MayActFor(Guid playerId)
    {
        return IsPartnerSession || PlayerId == playerId;
    }

    public bool Handles(string service)
    {
        return handledServices.ContainsKey(service);
    }

    public bool TrySendNotification(SpectreRpcType type, string payload)
    {
        return Enqueue(new Outgoing("\"notification\":{\"type\":\"" + type.ToString() + "\",\"payload\":" + payload + "}}", type, payload));
    }

    /// <summary>Queues a notification for this connection; it is sent after everything queued before it.</summary>
    public Task SendNotificationAsync(SpectreRpcType rpcType, string payload, CancellationToken cancellationToken = default)
    {
        TrySendNotification(rpcType, payload);
        return Task.CompletedTask;
    }

    public Task SendNotificationAsync(WebsocketNotification notif, CancellationToken cancellationToken = default)
    {
        return SendNotificationAsync(notif.GetRpcType(), notif.GetData(), cancellationToken);
    }

    private void SendResponse(SpectreWebsocketRequest request, SpectreWebsocketMessage payload)
    {
        Enqueue(new Outgoing("\"response\":{\"requestId\":" + request.RequestId.ToString() + ",\"type\":\"" + request.RpcType.GetResponseType().ToString() + "\",\"payload\":" + payload.GetData() + "}}"));
    }

    private bool Enqueue(Outgoing message)
    {
        if (outbox.Writer.TryWrite(message))
        {
            return true;
        }
        if (Socket.State == WebSocketState.Open)
        {
            Log.Warning("Disconnecting player {PlayerId}: {Count} messages are waiting to be sent", PlayerId, MaxQueuedMessages);
            Socket.Abort();
        }
        return false;
    }

    /// <summary>Sends what is queued, numbering it in the order it is sent.</summary>
    private async Task WriteQueuedAsync(CancellationToken cancellationToken)
    {
        int sequenceId = 0;
        try
        {
            await foreach (Outgoing message in outbox.Reader.ReadAllAsync(cancellationToken))
            {
                int sequence = sequenceId++;
                string fullMessage = "{\"sequenceNumber\":" + sequence.ToString() + "," + message.Body;
                await Socket.SendAsync(Encoding.UTF8.GetBytes(fullMessage), WebSocketMessageType.Text, true, cancellationToken);
                if (message.NotificationType is not null)
                {
                    TraceNotification(message.NotificationType.ToString(), sequence, message.Payload!);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            Log.Warning("Stopped sending to player {PlayerId}: {Message}", PlayerId, ex.Message);
            Socket.Abort();
        }
    }

    public async Task HandleAsync(CancellationToken cancellationToken = default)
    {
        byte[] recv = new byte[MAX_BUFFER_SIZE];

        TraceConnect();
        Task writer = WriteQueuedAsync(cancellationToken);
        try
        {
            while (Socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                using MemoryStream memStream = new();
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await Socket.ReceiveAsync(new Memory<byte>(recv), cancellationToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client closed", cancellationToken);
                        return;
                    }
                    memStream.Write(recv, 0, result.Count);
                } while (!result.EndOfMessage);
                memStream.Seek(0, SeekOrigin.Begin);
                if (result.MessageType == WebSocketMessageType.Text)
                {
                    string rawText = Encoding.UTF8.GetString(memStream.ToArray());
                    SpectreWebsocketRequest wsReq;
                    try
                    {
                        wsReq = new(JsonDocument.Parse(rawText));
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("Failed to parse websocket message from player {PlayerId}: {Message}", PlayerId, ex.Message);
                        continue;
                    }

                    TraceRequestReceived(wsReq.RpcType.ToString(), wsReq.RequestId);
                    // notifications of this service go to this connection from now on
                    handledServices.TryAdd(SessionManager.ServiceOf(wsReq.RpcType), true);
                    WebsocketPacketProcessor? processor = WebsocketPacketProcessor.GetProcessorForRequestType(wsReq.RpcType);
                    if (processor is null)
                    {
                        string error = $"No websocket processor recognized for rpc type {wsReq.RpcType}";
                        Log.Warning("{Message}", error);
                        TraceProcessorError(wsReq.RpcType.ToString(), wsReq.RequestId, error);
                        SendResponse(wsReq, SpectreWebsocketMessage.From("{}"));
                        continue;
                    }

                    SpectreWebsocketMessage messageOut;
                    try
                    {
                        messageOut = await processor.ProcessPacket(wsReq, this);
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "Processor for {RpcType} request {RequestId} failed for player {PlayerId}", wsReq.RpcType, wsReq.RequestId, PlayerId);
                        TraceProcessorError(wsReq.RpcType.ToString(), wsReq.RequestId, ex.Message);
                        SendResponse(wsReq, SpectreWebsocketMessage.From("{}"));
                        continue;
                    }
                    TraceAfterProcess();

                    SendResponse(wsReq, messageOut);
                    TraceAfterResponse();

                    // queued after the response, so they arrive after it
                    WebsocketNotification[] postSendNotifications = messageOut.GetNotifications();
                    foreach (WebsocketNotification notif in postSendNotifications)
                    {
                        TrySendNotification(notif.GetRpcType(), notif.GetData());
                    }

                    try
                    {
                        await messageOut.RunPostResponseActionsAsync();
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "Post-response action for {RpcType} request {RequestId} failed for player {PlayerId}", wsReq.RpcType, wsReq.RequestId, PlayerId);
                    }

                    TraceRpcComplete(wsReq.RpcType.ToString(), wsReq.RequestId, wsReq.RequestPayload.ToJsonString(), messageOut.GetData(), postSendNotifications.Length);
                }
                else
                {
                    Log.Warning($"Unrecognized websocket message type received {result.MessageType}");
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            Log.Error($"Websocket connection closed due to exception: {ex.Message}");
        }
        finally
        {
            outbox.Writer.TryComplete();
            await writer;
            bool wasLastConnection = !IsPartnerSession && SessionManager.Unregister(this);
            if (wasLastConnection)
            {
                await RegisterOfflineAsync();
                Guid playerId = PlayerId;
                SessionManager.AfterGracePeriod(playerId, DisconnectGracePeriod, async () =>
                {
                    Log.Information("PARTYDIAG: evicting disconnected player {PlayerId} from parties", playerId);
                    await global::Processors.Party.PartyService.LeaveCurrentParty(playerId);
                });
            }
            TraceDisconnect();
        }
    }

    private async Task RegisterOfflineAsync()
    {
        try
        {
            await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
            Model.PlayerPresence presence = await Model.PlayerPresence.Modify(connection, PlayerId, p =>
            {
                p.BasicStatus = Model.PlayerBasicPresence.Offline;
                p.LastUpdatedTime = DateTimeOffset.UtcNow;
            }, () => Model.PlayerPresence.CreateDefault(PlayerId));
            await FriendPresenceNotifications.SendPresenceUpdateToFriends(PlayerId, presence);
        }
        catch (Exception ex)
        {
            Log.Warning($"Failed to register player {PlayerId} offline: {ex.Message}");
        }
    }
}