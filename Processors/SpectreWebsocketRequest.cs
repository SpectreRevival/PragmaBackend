using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;

using Google.Protobuf;

namespace Processors;

public record class SpectreWebsocketRequest
{
    public required SpectreRpcType RpcType { get; init; }
    public required JsonObject RequestPayload { get; init; }
    public required int RequestId { get; init; }

    [SetsRequiredMembers]
    public SpectreWebsocketRequest(JsonDocument fullRequest)
    {
        string? rpcType = fullRequest.RootElement.GetProperty("type").GetString() ?? throw new InvalidDataException("rpcType not found in websocket message");
        RpcType = new(rpcType);
        RequestPayload = JsonNode.Parse(fullRequest.RootElement.GetProperty("payload").GetRawText())!.AsObject();
        RequestId = fullRequest.RootElement.GetProperty("requestId").GetInt32();
    }

    [SetsRequiredMembers]
    public SpectreWebsocketRequest(SpectreRpcType rpcType, JsonObject requestPayload, int requestId)
    {
        RpcType = rpcType;
        RequestPayload = requestPayload;
        RequestId = requestId;
    }

    // the client sends fields our protos do not model; a strict parser throws on those and
    // takes the whole request with it
    private static readonly JsonParser TolerantParser = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    public T GetPayloadAsMessage<T>() where T : class, IMessage<T>, new()
    {
        return GetPayloadAsMessage<T>(RequestPayload.ToJsonString());
    }

    public static T GetPayloadAsMessage<T>(string jsonString) where T : class, IMessage<T>, new()
    {
        return TolerantParser.Parse<T>(jsonString);
    }
}