using System.Text.Json.Nodes;

using Google.Protobuf;

namespace Processors;

public class WebsocketNotification
{
    private readonly string data;
    private readonly SpectreRpcType notificationType;

    /// <summary>
    /// For the server only, never sent. A reliable notification is stored until a connection of the player has sent
    /// it, so it reaches them at their next login if they are offline or their connection or the server dies. Any
    /// other is only kept in memory and lost then, which is right for one that is out of date by the next login.
    /// </summary>
    public bool Reliable { get; init; }

    public WebsocketNotification(string data, SpectreRpcType notificationType)
    {
        this.data = data;
        this.notificationType = notificationType;
    }

    public WebsocketNotification(IMessage data, SpectreRpcType notificationType)
    {
        JsonFormatter outFormatter = new(
    new JsonFormatter.Settings(true)
    .WithFormatDefaultValues(true)
    .WithFormatEnumsAsIntegers(true)
    .WithIndentation("")
    .WithPreserveProtoFieldNames(true)
);
        this.data = outFormatter.Format(data);
        this.notificationType = notificationType;
    }

    public WebsocketNotification(JsonObject data, SpectreRpcType notificationType)
    {
        this.data = data.ToJsonString();
        this.notificationType = notificationType;
    }

    public string GetData()
    {
        return data;
    }

    public SpectreRpcType GetRpcType()
    {
        return notificationType;
    }
}