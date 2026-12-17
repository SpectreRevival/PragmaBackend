using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

namespace Tests;

/// <summary>
/// The format of the step files in Tests/scenarios. step.schema.json is generated from these records, so editors can
/// check the files, and the tests refuse files with missing, unknown or wrongly typed fields.
/// </summary>
[Description("One step of a scenario: a player sends a request, and the server has to answer with this response and these notifications.")]
public sealed record ScenarioStep
{
    [JsonPropertyName("$schema")]
    public required string Schema { get; init; }

    [Description("Optional note for whoever reads the file.")]
    public string? Description { get; init; }

    [Description("Index of the player that sends the request, starting at 0.")]
    public required int Player { get; init; }

    public required ScenarioRequest Request { get; init; }

    [Description("Values to keep from the response for this and later steps: a name, and the path of the value, for example \"partyId\": \"party.partyId\". Use it as $partyId.")]
    public Dictionary<string, string>? Save { get; init; }

    [Description("Expected payload of the response. Recorded by running the tests with UPDATE_SCENARIOS=1.")]
    public JsonElement Response { get; init; }

    [Description("Expected notifications caused by the request, to the sender first, in order of arrival. Recorded by running the tests with UPDATE_SCENARIOS=1.")]
    public ScenarioNotification[]? Notifications { get; init; }

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        NumberHandling = JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
        NewLine = "\n"
    };

    /// <summary>Throws a JsonException that names the problem if the text does not follow the schema.</summary>
    public static ScenarioStep Parse(string json)
    {
        return JsonSerializer.Deserialize<ScenarioStep>(json, Options) ?? throw new JsonException("the file is empty");
    }

    public static string CreateSchema()
    {
        JsonNode schema = Options.GetJsonSchemaAsNode(typeof(ScenarioStep), new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (context, node) =>
            {
                ICustomAttributeProvider source = context.PropertyInfo?.AttributeProvider ?? context.TypeInfo.Type;
                if (source.GetCustomAttributes(typeof(DescriptionAttribute), false).FirstOrDefault() is DescriptionAttribute description)
                {
                    // a field that takes any json is exported as "true", which has no room for a description
                    JsonObject described = node as JsonObject ?? [];
                    described.Insert(0, "description", description.Description);
                    return described;
                }
                return node;
            }
        });
        schema.AsObject().Insert(0, "$schema", "https://json-schema.org/draft/2020-12/schema");
        return schema.ToJsonString(Options) + "\n";
    }
}

public sealed record ScenarioRequest
{
    [Description("RPC name, for example PartyRpc.CreateV1Request.")]
    public required string Type { get; init; }

    [Description("Payload to send. Text may contain placeholders such as $player0.id, see ScenarioValues.")]
    public required JsonElement Payload { get; init; }
}

public sealed record ScenarioNotification
{
    [Description("Index of the player that received it.")]
    public required int Player { get; init; }

    [Description("Notification name, for example PartyRpc.PartyDetailsV1Notification.")]
    public required string Type { get; init; }
    public required JsonElement Payload { get; init; }
}
