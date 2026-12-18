using System.Text.Json;
using System.Text.Json.Nodes;

namespace Model;

public sealed partial record SeasonEntry
{
    private static readonly SeasonEntry active = Load();

    public static SeasonEntry GetActive()
    {
        return active;
    }

    private static SeasonEntry Load()
    {
        JsonObject json = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "staticdata", "ActiveSeason.json")))!.AsObject();
        // The file does not have the start of the first week, so the game has always been sent the earliest possible time.
        json["FirstWeekStart"] ??= JsonValue.Create(DateTimeOffset.MinValue);
        return json.Deserialize<SeasonEntry>() ?? throw new InvalidDataException("staticdata/ActiveSeason.json is empty");
    }
}
