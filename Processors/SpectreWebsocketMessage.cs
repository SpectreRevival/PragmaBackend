using System.Text.Json.Nodes;

using Google.Protobuf;

namespace Processors;

public class SpectreWebsocketMessage
{
    private readonly string _data;
    private readonly WebsocketNotification[] _postSendNotifications;
    private readonly Func<Task>[] _postResponseActions;

    /// <summary>Set for a service error: the client gets an error with this code instead of a response.</summary>
    public int? ServiceErrorCode { get; private init; }

    private SpectreWebsocketMessage(string data, WebsocketNotification[] postSendNotifications, Func<Task>[] postResponseActions)
    {
        _data = data;
        _postSendNotifications = postSendNotifications;
        _postResponseActions = postResponseActions;
    }

    public static SpectreWebsocketMessage From(string data, WebsocketNotification[]? postSendNotifications = null, Func<Task>[]? postResponseActions = null)
    {
        return new SpectreWebsocketMessage(data, postSendNotifications ?? [], postResponseActions ?? []);
    }

    public static SpectreWebsocketMessage From(IMessage protoMessage, WebsocketNotification[]? postSendNotifications = null, Func<Task>[]? postResponseActions = null)
    {
        JsonFormatter outFormatter = new(
    new JsonFormatter.Settings(true)
    .WithFormatDefaultValues(true)
    .WithFormatEnumsAsIntegers(true)
    .WithIndentation("")
    .WithPreserveProtoFieldNames(true)
);
        return new SpectreWebsocketMessage(outFormatter.Format(protoMessage), postSendNotifications ?? [], postResponseActions ?? []);
    }

    public static SpectreWebsocketMessage From(JsonObject json, WebsocketNotification[]? postSendNotifications = null, Func<Task>[]? postResponseActions = null)
    {
        return new SpectreWebsocketMessage(json.ToJsonString(), postSendNotifications ?? [], postResponseActions ?? []);
    }

    /// <summary>Answers the request with a service error carrying the game's platform error code.</summary>
    public static SpectreWebsocketMessage ServiceError(int platformErrorCode)
    {
        return new SpectreWebsocketMessage("{}", [], []) { ServiceErrorCode = platformErrorCode };
    }

    public static SpectreWebsocketMessage Empty()
    {
        return new SpectreWebsocketMessage("{}", [], []);
    }

    public string GetData()
    {
        return _data;
    }

    public WebsocketNotification[] GetNotifications()
    {
        return _postSendNotifications;
    }

    public async Task RunPostResponseActionsAsync()
    {
        foreach (Func<Task> action in _postResponseActions)
        {
            await action();
        }
    }
}