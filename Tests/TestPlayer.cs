using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Processors.Processors;

namespace Tests;

/// <summary>A signed-in player with one open socket, for tests that need a fresh account or several players.</summary>
public sealed class TestPlayer : IAsyncDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private readonly ClientWebSocket socket = new();
    private readonly List<string> notifications = [];
    private int nextRequestId = 1;

    public required Guid PlayerId { get; init; }
    public required string SteamId { get; init; }

    /// <summary>Signs in. The Steam id has to be in the whitelist in Tests/resources/backend.env.json.</summary>
    public static async Task<string> SignInAsync(string steamId, bool socialToken = false)
    {
        AuthenticateHandler.AuthenticateHandlerRequest request = new("STEAM", steamId, "00000000-0000-0000-0000-000000000001", "");
        HttpResponseMessage response = await Http.PostAsJsonAsync($"http://{TestEnvironment.BackendUrl}/v1/account/authenticateorcreatev2", request);
        response.EnsureSuccessStatusCode();
        AuthenticateHandler.AuthenticateHandlerResponse? body = await response.Content.ReadFromJsonAsync<AuthenticateHandler.AuthenticateHandlerResponse>();
        return socialToken ? body!.pragmaTokens.pragmaSocialToken : body!.pragmaTokens.pragmaGameToken;
    }

    public static Guid PlayerIdFromToken(string token)
    {
        return Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.First(c => c.Type == "pragmaPlayerId").Value);
    }

    /// <summary>Connects with the GAME token, or with the SOCIAL one, as the game opens one connection of each.</summary>
    public static async Task<TestPlayer> ConnectAsync(string steamId, bool social = false)
    {
        string token = await SignInAsync(steamId, social);
        TestPlayer player = new() { PlayerId = PlayerIdFromToken(token), SteamId = steamId };
        player.socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        await player.socket.ConnectAsync(new Uri($"ws://{TestEnvironment.BackendUrl}/"), timeout.Token);
        return player;
    }

    /// <summary>Sends a request and returns the raw JSON text of the response payload.</summary>
    public Task<string> SendAsync(string rpcType, JsonNode payload)
    {
        return SendAsync(rpcType, payload.ToJsonString());
    }

    public async Task<string> SendAsync(string rpcType, string payload)
    {
        int requestId = nextRequestId++;
        string message = $$"""{"requestId":{{requestId}},"type":"{{rpcType}}","payload":{{payload}}}""";
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, timeout.Token);

        while (true)
        {
            using JsonDocument received = JsonDocument.Parse(await ReceiveAsync(timeout.Token));
            if (received.RootElement.TryGetProperty("notification", out JsonElement notification))
            {
                notifications.Add(notification.GetRawText());
                continue;
            }
            JsonElement response = received.RootElement.GetProperty("response");
            Assert.AreEqual(requestId, response.GetProperty("requestId").GetInt32(), "response was for a different request");
            return response.GetProperty("payload").GetRawText();
        }
    }

    /// <summary>
    /// Returns everything pushed to this player so far. A heartbeat is used as a fence: a socket is first in first
    /// out, so once it is answered every earlier notification has arrived. Fence the sender before the receiver.
    /// </summary>
    public async Task<List<string>> TakeNotificationsAsync()
    {
        await SendAsync("PlayerSessionRpc.HeartbeatV1Request", new JsonObject());
        List<string> taken = [.. notifications];
        notifications.Clear();
        return taken;
    }

    private async Task<string> ReceiveAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[64 * 1024];
        using MemoryStream message = new();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new WebSocketException("server closed the socket");
            }
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        return Encoding.UTF8.GetString(message.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "test finished", timeout.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException)
        {
        }
        socket.Dispose();
    }
}