using System.Text.Json.Nodes;

using Google.Protobuf;

using Packets;

using Serilog;

namespace Processors.Parties;

/// <summary>Reading the fields of a party request, which the game does not always send with the same name.</summary>
public static class PartyRequests
{
    private static readonly JsonParser ProtoParserTolerant = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    public static string? ReadStringField(JsonObject payload, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (payload.TryGetPropertyValue(key, out JsonNode? node)
                && node is JsonValue value
                && value.TryGetValue(out string? parsed)
                && !string.IsNullOrEmpty(parsed))
            {
                return parsed;
            }
        }
        return null;
    }

    public static bool ReadBoolField(JsonObject payload, bool defaultValue, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (payload.TryGetPropertyValue(key, out JsonNode? node)
                && node is JsonValue value
                && value.TryGetValue(out bool parsed))
            {
                return parsed;
            }
        }
        return defaultValue;
    }

    public static JoinRequest ReadJoinExt(JsonObject payload)
    {
        foreach (string key in new[] { "playerJoinRequestExt", "playerJoinRequest", "joinRequestExt", "requestExt" })
        {
            if (payload.TryGetPropertyValue(key, out JsonNode? node) && node is JsonObject ext)
            {
                try
                {
                    return ProtoParserTolerant.Parse<JoinRequest>(ext.ToJsonString());
                }
                catch (Exception ex)
                {
                    Log.Warning("Failed to parse party join ext, using defaults: {Message}", ex.Message);
                }
            }
        }
        return new JoinRequest();
    }
}