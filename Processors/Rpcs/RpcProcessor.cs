using System.Diagnostics.CodeAnalysis;

using Google.Protobuf;

using Processors.Sessions;

namespace Processors.Rpcs;

/// <summary>
/// Base of the processors generated from the services in Model/protos. The generated part reads the request and writes
/// the response. Process is written by hand, in a partial class with the same name.
/// </summary>
public abstract class RpcProcessor<TRequest, TResponse> : WebsocketPacketProcessor
{
    private static readonly JsonParser Parser = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));
    private static readonly JsonFormatter Formatter = new(new JsonFormatter.Settings(true)
        .WithFormatDefaultValues(true)
        .WithFormatEnumsAsIntegers(true)
        .WithIndentation("")
        .WithPreserveProtoFieldNames(true));

    [SetsRequiredMembers]
    protected RpcProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    protected abstract Task<TResponse> Process(TRequest request, RpcContext context);

    protected abstract TRequest ReadRequest(string json);

    protected abstract IMessage WriteResponse(TResponse response);

    protected static T ParsePacket<T>(string json) where T : IMessage<T>, new()
    {
        return Parser.Parse<T>(json);
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        RpcResult result = await Run(Packet.RequestPayload.ToJsonString(), ConnectionHandler);
        WebsocketNotification[] toSender = [.. result.Notifications
            .Where(n => n.Player == ConnectionHandler.PlayerId && !n.Notification.Reliable).Select(n => n.Notification)];
        Func<Task>[] afterResponse =
        [
            .. result.Notifications
                .Where(n => n.Player != ConnectionHandler.PlayerId && !n.Notification.Reliable)
                .Select(n => (Func<Task>)(() => SessionManager.SendToPlayerAsync(n.Player, n.Notification.GetRpcType(), n.Notification.GetData()))),
            // reliable ones were stored with the change; send what each player has waiting
            .. result.Notifications
                .Where(n => n.Notification.Reliable).Select(n => n.Player).Distinct()
                .Select(player => (Func<Task>)(() => ReliableNotifications.DeliverPendingAsync(player)))
        ];
        return SpectreWebsocketMessage.From(result.Response, toSender, afterResponse);
    }

    /// <summary>Handles one request without a socket. Public for tests.</summary>
    public async Task<RpcResult> Run(string requestJson, IRpcSession session)
    {
        await using RpcContext context = new(session);
        // only for this call: Process uses context.Database(), and a mistake opening another connection shows at once
        Model.Persistence.PostgresDatabase.UseOnlyTheConnectionOf(GetType().Name);
        TResponse response = await Process(ReadRequest(requestJson), context);
        await context.Commit();
        return new RpcResult(Formatter.Format(WriteResponse(response)), context.Notifications);
    }
}

public sealed record RpcResult(string Response, IReadOnlyList<(Guid Player, WebsocketNotification Notification)> Notifications);