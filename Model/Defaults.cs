using System.Collections.Concurrent;
using System.Text.Json;

namespace Model;

/// <summary>Reads the files in Model/defaults, which hold the values of new rows.</summary>
public static class Defaults
{
    private static readonly ConcurrentDictionary<string, string> Files = new();
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new UnixDateTimeOffsetConverter() }
    };

    /// <summary>A new object on every call, so changing it never changes the next one.</summary>
    public static T Read<T>(string file)
    {
        string json = Files.GetOrAdd(file, name => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "defaults", name)));
        return JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidDataException($"defaults/{file} is empty");
    }
}
