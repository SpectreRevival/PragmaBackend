using System.Globalization;

namespace Model;

// The dates of a crew are sent as UTC text without a zone, and as an empty text when there is none.
internal static class CrewDate
{
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss";

    public static string ToText(DateTimeOffset? date)
    {
        return date?.UtcDateTime.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "";
    }

    public static DateTimeOffset? FromText(string text)
    {
        return text.Length == 0
            ? null
            : DateTimeOffset.ParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }
}
