using System.Globalization;
using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Google.Protobuf;

namespace Model;

/// <summary>The game sends many values as text. Generated classes use this to convert them.</summary>
public static class PacketText
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonParser Parser = new(JsonParser.Settings.Default.WithIgnoreUnknownFields(true));
    private static readonly JsonFormatter Formatter = new(new JsonFormatter.Settings(true)
        .WithFormatDefaultValues(true)
        .WithFormatEnumsAsIntegers(true)
        .WithPreserveProtoFieldNames(true));

    public static string FromId(Guid id)
    {
        return id.ToString();
    }

    public static Guid ToId(string text)
    {
        return Guid.TryParse(text, out Guid id) ? id : throw new FormatException($"'{text}' is not an id");
    }

    public static Guid ToIdOrDefault(string text)
    {
        return Guid.TryParse(text, out Guid id) ? id : Guid.Empty;
    }

    /// <summary>Times are sent as unix milliseconds.</summary>
    public static string FromTime(DateTimeOffset time)
    {
        return time.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
    }

    public static DateTimeOffset ToTime(string text)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(ToNumber<long>(text));
    }

    public static DateTimeOffset ToTimeOrDefault(string text)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(ToNumberOrDefault<long>(text));
    }

    public static string FromNumber<T>(T number) where T : INumber<T>
    {
        return number.ToString(null, CultureInfo.InvariantCulture);
    }

    public static T ToNumber<T>(string text) where T : INumber<T>
    {
        return T.TryParse(text, CultureInfo.InvariantCulture, out T? number) ? number : throw new FormatException($"'{text}' is not a number");
    }

    public static T ToNumberOrDefault<T>(string text) where T : INumber<T>
    {
        return T.TryParse(text, CultureInfo.InvariantCulture, out T? number) ? number : T.Zero;
    }

    public static T ToEnum<T>(string text) where T : struct, Enum
    {
        return Enum.TryParse(text, ignoreCase: true, out T value) && Enum.IsDefined(value) ? value : throw new FormatException($"'{text}' is not a {typeof(T).Name}");
    }

    /// <summary>Some packets contain another packet as JSON inside of a text.</summary>
    public static string FromMessage(IMessage message)
    {
        return JsonNode.Parse(Formatter.Format(message))!.ToJsonString(Compact);
    }

    public static T ToMessage<T>(string json) where T : IMessage<T>, new()
    {
        return json.Length == 0 ? new T() : Parser.Parse<T>(json);
    }
}