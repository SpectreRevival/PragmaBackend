using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Model.Persistence;

using Npgsql;

namespace Tests;

/// <summary>
/// The placeholders of a scenario. They work in both directions: in a request a placeholder is replaced by its value,
/// and in what the server sends the value is replaced by its placeholder, so the files are the same on every run.
/// <list type="bullet">
/// <item><c>$player0.id</c> and <c>$player0.steamId</c></item>
/// <item><c>$player0.item[catalog id]</c>: instance id of that item in the player's inventory</item>
/// <item><c>$player0.loadout[attackerWeapon]</c>, also defenderWeapon, attackerOutfit and defenderOutfit</item>
/// <item><c>$name</c>: a value an earlier step put in "save"</item>
/// </list>
/// What has no placeholder but differs between runs is masked: <c>&lt;id1&gt;</c>, <c>&lt;recent-ms&gt;</c> and
/// <c>&lt;recent-date&gt;</c>. Everything else is kept exactly as sent, including field order and number formatting.
/// An id written in upper case gets <c>:upper</c> after its placeholder, such as <c>$player0.id:upper</c>, and the same
/// in a request sends it in upper case.
/// </summary>
public sealed partial class ScenarioValues
{
    private const int MaxItemsShown = 2;

    private const string UpperCase = ":upper";

    private readonly Dictionary<string, string> values = [];
    private readonly Dictionary<Guid, string> idPlaceholders = [];
    private readonly Dictionary<string, string> textPlaceholders = [];

    [GeneratedRegex(@"\$[A-Za-z]\w*(?:\.[A-Za-z]\w*(?:\[[^\]]+\])?)?(?::upper)?")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex("[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}|(?<![0-9a-fA-F])[0-9a-fA-F]{32}(?![0-9a-fA-F])")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\b1\d{12}\b")]
    private static partial Regex UnixMillisPattern();

    [GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}(?::\d{2}\.\d{3})?\b")]
    private static partial Regex DatePattern();

    public void Set(string name, string value)
    {
        string placeholder = "$" + name;
        values[placeholder] = value;
        if (Guid.TryParse(value, out Guid id))
        {
            idPlaceholders[id] = placeholder;
        }
        else
        {
            textPlaceholders[value] = placeholder;
        }
    }

    public async Task AddPlayer(int index, TestPlayer player)
    {
        string name = $"player{index}";
        Set($"{name}.id", player.PlayerId.ToString());
        Set($"{name}.steamId", player.SteamId);

        await using NpgsqlCommand cmd = PostgresDatabase.CreateCommand("""
            SELECT 'item[' || catalog_id || ']', instance_id FROM (
                SELECT catalog_id, instance_id, owning_player_id FROM stackable_items
                UNION ALL SELECT catalog_id, instance_id, owning_player_id FROM customized_instanced_items
                UNION ALL SELECT catalog_id, instance_id, owning_player_id FROM progression_tracking_items
                UNION ALL SELECT catalog_id, instance_id, owning_player_id FROM sponsor_tracker_items
            ) AS items WHERE owning_player_id = @player
            UNION ALL
            SELECT 'loadout[' || loadout.name || ']', loadout.id FROM profile_data, LATERAL (VALUES
                ('attackerWeapon', attacker_weapon_loadout_id), ('defenderWeapon', defender_weapon_loadout_id),
                ('attackerOutfit', attacker_outfit_loadout_id), ('defenderOutfit', defender_outfit_loadout_id)
            ) AS loadout (name, id) WHERE player_id = @player
            """);
        cmd.Parameters.AddWithValue("player", player.PlayerId);
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            Set($"{name}.{reader.GetString(0)}", reader.GetGuid(1).ToString());
        }
    }

    /// <summary>Keeps a value from a response. The path looks like party.partyMembers[0].playerId.</summary>
    public void Save(string name, string path, string response)
    {
        using JsonDocument doc = JsonDocument.Parse(response);
        JsonElement current = doc.RootElement;
        foreach (string part in path.Replace("[", ".[").Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            bool found = part[0] == '['
                ? current.ValueKind == JsonValueKind.Array && int.Parse(part[1..^1]) < current.GetArrayLength()
                : current.ValueKind == JsonValueKind.Object && current.TryGetProperty(part, out _);
            if (!found)
            {
                throw new InvalidDataException($"cannot save ${name}: the response has no {path}");
            }
            current = part[0] == '[' ? current[int.Parse(part[1..^1])] : current.GetProperty(part);
        }
        Set(name, current.GetString() ?? throw new InvalidDataException($"cannot save ${name}: {path} is null"));
    }

    /// <summary>Replaces the placeholders in text by their values.</summary>
    public string Expand(string text)
    {
        return PlaceholderPattern().Replace(text, match =>
        {
            bool upper = match.Value.EndsWith(UpperCase);
            string placeholder = upper ? match.Value[..^UpperCase.Length] : match.Value;
            return values.TryGetValue(placeholder, out string? value)
                ? upper ? value.ToUpperInvariant() : value
                : throw new InvalidDataException($"unknown placeholder {match.Value}");
        });
    }

    /// <summary>Formats JSON from the server and replaces everything that differs between runs.</summary>
    public string Normalize(string json)
    {
        foreach ((string value, string placeholder) in textPlaceholders)
        {
            // a short value such as an invite code could also be part of another word, so it has to be the whole text
            json = value.Length < 12 ? json.Replace($"\"{value}\"", $"\"{placeholder}\"") : json.Replace(value, placeholder);
        }
        json = ReplaceIds(json, id => idPlaceholders.GetValueOrDefault(id));

        string text = Format(json);
        Dictionary<Guid, string> unknown = [];
        text = ReplaceIds(text, id =>
        {
            unknown.TryAdd(id, $"<id{unknown.Count + 1}");
            return unknown[id] + ">";
        });
        return MaskTimes(text);
    }

    public static string Format(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        StringBuilder output = new();
        Write(doc.RootElement, output, 0);
        return output.ToString();
    }

    private static string ReplaceIds(string text, Func<Guid, string?> placeholder)
    {
        return IdPattern().Replace(text, match =>
        {
            Guid id = Guid.Parse(match.Value);
            // the empty id and the fixed shard and title ids are part of the API
            bool isConstant = id.ToByteArray().Take(8).All(b => b == 0);
            if (isConstant || placeholder(id) is not string name)
            {
                return match.Value;
            }
            // a client may echo an id in the case it was sent, so the case has to be checked too
            string upper = match.Value.Any(char.IsAsciiLetterUpper) ? UpperCase : "";
            return name.EndsWith('>') ? name[..^1] + upper + ">" : name + upper;
        });
    }

    private static string MaskTimes(string text)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        text = UnixMillisPattern().Replace(text, match =>
            Math.Abs(long.Parse(match.Value) - now.ToUnixTimeMilliseconds()) < TimeSpan.FromDays(2).TotalMilliseconds ? "<recent-ms>" : match.Value);
        return DatePattern().Replace(text, match =>
            // a weekly date, such as the next crew automation, can be up to a week ahead
            DateTimeOffset.TryParse(match.Value + "Z", out DateTimeOffset time) && time - now > TimeSpan.FromDays(-2) && time - now <= TimeSpan.FromDays(7)
                ? "<recent-date>" : match.Value);
    }

    private static void Write(JsonElement element, StringBuilder output, int depth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(element, output, depth);
                break;
            case JsonValueKind.Array:
                WriteArray(element, output, depth);
                break;
            default:
                output.Append(element.GetRawText());
                break;
        }
    }

    private static void WriteObject(JsonElement element, StringBuilder output, int depth)
    {
        output.Append('{');
        bool first = true;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            output.Append(first ? "\n" : ",\n").Append(' ', (depth + 1) * 2).Append('"').Append(property.Name).Append("\": ");
            if (property.Name == "inventoryData" && property.Value.ValueKind == JsonValueKind.Object)
            {
                // two megabytes of static store data; a hash is enough to notice a change. It is read from a file, whose
                // line endings depend on how git checked it out, so those are left out of the hash
                output.Append($"\"... sha256 {Hash(property.Value.GetRawText().ReplaceLineEndings("\n"))}\"");
            }
            else
            {
                Write(property.Value, output, depth + 1);
            }
            first = false;
        }
        if (!first)
        {
            output.Append('\n').Append(' ', depth * 2);
        }
        output.Append('}');
    }

    private static void WriteArray(JsonElement element, StringBuilder output, int depth)
    {
        List<JsonElement> items = [.. element.EnumerateArray()];
        bool areRows = items.Count > 0 && items.All(IsDatabaseRow);
        if (areRows)
        {
            items = [.. items.OrderBy(SortKey, StringComparer.Ordinal)];
        }

        bool summarize = areRows && items.Count > 20;
        output.Append('[');
        bool first = true;
        foreach (JsonElement item in summarize ? items.Take(MaxItemsShown) : items)
        {
            output.Append(first ? "\n" : ",\n").Append(' ', (depth + 1) * 2);
            Write(item, output, depth + 1);
            first = false;
        }
        if (summarize)
        {
            string all = string.Join('\n', items.Select(SortKey));
            output.Append(",\n").Append(' ', (depth + 1) * 2).Append($"\"... {items.Count} items in total, sha256 {Hash(all)}\"");
        }
        if (!first)
        {
            output.Append('\n').Append(' ', depth * 2);
        }
        output.Append(']');
    }

    // inventory items and loadouts come back in whatever order postgres feels like
    private static bool IsDatabaseRow(JsonElement element)
    {
        return element.ValueKind == JsonValueKind.Object
            && (element.TryGetProperty("loadoutId", out _)
                || (element.TryGetProperty("catalogId", out _) && element.TryGetProperty("instanceId", out _)));
    }

    // known ids are placeholders by now, which makes this the same on every run
    private static string SortKey(JsonElement element)
    {
        StringBuilder output = new();
        Write(element, output, 0);
        return MaskTimes(ReplaceIds(output.ToString(), _ => "<id>"));
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];
    }
}