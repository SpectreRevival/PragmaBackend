using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Google.Protobuf;

namespace Model;

/// <summary>Reads the files in Model/defaults, which hold the values of new rows.</summary>
public static class Defaults
{
    private static readonly ConcurrentDictionary<string, string> Files = new();
    private static readonly ConcurrentDictionary<string, JsonSerializerOptions> OptionsByKeys = new();

    /// <summary>
    /// A new object on every call, so changing it never changes the next one. Every property has to be in the file,
    /// except the keys, which the caller sets.
    /// </summary>
    public static T Read<T>(string file, params string[] keys)
    {
        string json = Files.GetOrAdd(file, name => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "defaults", name)));
        JsonSerializerOptions options = OptionsByKeys.GetOrAdd(string.Join(',', keys), _ => new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new UnixDateTimeOffsetConverter(), new JsonStringEnumConverter() },
            TypeInfoResolver = new DefaultJsonTypeInfoResolver
            {
                Modifiers =
                {
                    type =>
                    {
                        foreach (JsonPropertyInfo property in type.Properties.Where(p => keys.Contains(p.Name, StringComparer.OrdinalIgnoreCase)))
                        {
                            property.IsRequired = false;
                        }
                    }
                }
            }
        });
        return JsonSerializer.Deserialize<T>(json, options) ?? throw new InvalidDataException($"defaults/{file} is empty");
    }

    // without WithIgnoreUnknownFields, so a misspelled name in the file is an error instead of a default
    private static readonly JsonParser PacketParser = new(JsonParser.Settings.Default);

    /// <summary>Reads a defaults file that is written like the packet, with the packet's field names.</summary>
    public static T ReadPacket<T>(string file) where T : IMessage<T>, new()
    {
        return PacketParser.Parse<T>(Files.GetOrAdd(file, name => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "defaults", name))));
    }
}