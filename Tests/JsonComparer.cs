using System.Text.Json;

namespace Tests;

/// <summary>Finds differences between two JSON documents, including field order and how numbers are written.</summary>
public static class JsonComparer
{
    public static List<string> Compare(JsonElement expected, JsonElement actual)
    {
        List<string> differences = [];
        Compare(expected, actual, "", differences);
        return differences;
    }

    private static void Compare(JsonElement expected, JsonElement actual, string path, List<string> differences)
    {
        if (expected.ValueKind == JsonValueKind.Object && actual.ValueKind == JsonValueKind.Object)
        {
            CompareObjects(expected, actual, path, differences);
        }
        else if (expected.ValueKind == JsonValueKind.Array && actual.ValueKind == JsonValueKind.Array)
        {
            JsonElement[] expectedItems = [.. expected.EnumerateArray()];
            JsonElement[] actualItems = [.. actual.EnumerateArray()];
            if (expectedItems.Length != actualItems.Length)
            {
                differences.Add($"{path}: expected {expectedItems.Length} entries, got {actualItems.Length}");
            }
            for (int i = 0; i < Math.Min(expectedItems.Length, actualItems.Length); i++)
            {
                Compare(expectedItems[i], actualItems[i], $"{path}[{i}]", differences);
            }
        }
        else if (expected.GetRawText() != actual.GetRawText())
        {
            differences.Add($"{path}: expected {Shorten(expected)}, got {Shorten(actual)}");
        }
    }

    private static void CompareObjects(JsonElement expected, JsonElement actual, string path, List<string> differences)
    {
        string prefix = path.Length == 0 ? "" : path + ".";
        string[] expectedNames = [.. expected.EnumerateObject().Select(p => p.Name)];
        string[] actualNames = [.. actual.EnumerateObject().Select(p => p.Name)];
        differences.AddRange(expectedNames.Except(actualNames).Select(name => $"{prefix}{name}: missing"));
        differences.AddRange(actualNames.Except(expectedNames).Select(name => $"{prefix}{name}: not expected, got {Shorten(actual.GetProperty(name))}"));

        string[] shared = [.. expectedNames.Intersect(actualNames)];
        if (!shared.SequenceEqual(actualNames.Intersect(expectedNames)))
        {
            differences.Add($"{(path.Length == 0 ? "the document" : path)}: fields are in a different order, expected {string.Join(", ", expectedNames)}");
        }
        foreach (string name in shared)
        {
            Compare(expected.GetProperty(name), actual.GetProperty(name), prefix + name, differences);
        }
    }

    private static string Shorten(JsonElement element)
    {
        string text = element.GetRawText();
        return text.Length <= 120 ? text : text[..120] + "...";
    }
}
