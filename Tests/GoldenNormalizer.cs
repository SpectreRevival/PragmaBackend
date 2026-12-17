using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tests;

/// <summary>
/// Turns a raw JSON payload into stable text. Field order, number formatting and value types are kept exactly
/// as the server sent them. Only things that legitimately differ between runs are replaced: ids, timestamps
/// near now, and the order of lists that the database returns in no particular order.
/// </summary>
public static partial class GoldenNormalizer
{
    private const int MaxItemsShown = 2;
    private const string GuidMask = "<guid>";

    [GeneratedRegex("[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}|(?<![0-9a-fA-F])[0-9a-fA-F]{32}(?![0-9a-fA-F])")]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"\b1\d{12}\b")]
    private static partial Regex UnixMillisPattern();

    [GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}(?::\d{2}\.\d{3})?\b")]
    private static partial Regex DatePattern();

    public static string Normalize(string json, IReadOnlyDictionary<Guid, string> knownIds, IReadOnlyDictionary<string, string> knownText)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        StringBuilder output = new();
        Write(doc.RootElement, output, 0);

        string text = output.ToString();
        foreach ((string value, string label) in knownText)
        {
            text = text.Replace(value, label);
        }

        Dictionary<Guid, string> labels = new(knownIds);
        int next = 1;
        text = GuidPattern().Replace(text, match =>
        {
            Guid id = Guid.Parse(match.Value);
            if (IsConstant(id))
            {
                return match.Value;
            }
            if (!labels.TryGetValue(id, out string? label))
            {
                label = $"<id{next++}>";
                labels[id] = label;
            }
            return label;
        });
        return MaskTimes(text);
    }

    // the empty id and the fixed shard and title ids are part of the API
    private static bool IsConstant(Guid id)
    {
        return id.ToByteArray().Take(8).All(b => b == 0);
    }

    private static string MaskTimes(string text)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        text = UnixMillisPattern().Replace(text, match =>
            Math.Abs(long.Parse(match.Value) - now.ToUnixTimeMilliseconds()) < TimeSpan.FromDays(2).TotalMilliseconds ? "<recent-ms>" : match.Value);
        return DatePattern().Replace(text, match =>
            DateTimeOffset.TryParse(match.Value + "Z", out DateTimeOffset time) && (time - now).Duration() < TimeSpan.FromDays(2) ? "<recent-date>" : match.Value);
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
            if (property.Name == "inventoryData")
            {
                // two megabytes of static store data; a hash is enough to notice a change
                output.Append($"\"... sha256 {Hash(property.Value.GetRawText())}\"");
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
        List<JsonElement> items = element.EnumerateArray().ToList();
        if (items.Count > 0 && items.All(IsDatabaseRow))
        {
            items = items.OrderBy(MaskedText, StringComparer.Ordinal).ToList();
        }

        output.Append('[');
        bool summarize = items.Count > 20 && items.All(IsDatabaseRow);
        IEnumerable<JsonElement> shown = summarize ? items.Take(MaxItemsShown) : items;
        bool first = true;
        foreach (JsonElement item in shown)
        {
            output.Append(first ? "\n" : ",\n").Append(' ', (depth + 1) * 2);
            Write(item, output, depth + 1);
            first = false;
        }
        if (summarize)
        {
            string all = string.Join('\n', items.Select(MaskedText));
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

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];
    }

    private static string MaskedText(JsonElement element)
    {
        StringBuilder output = new();
        Write(element, output, 0);
        return MaskTimes(GuidPattern().Replace(output.ToString(), match => IsConstant(Guid.Parse(match.Value)) ? match.Value : GuidMask));
    }
}
