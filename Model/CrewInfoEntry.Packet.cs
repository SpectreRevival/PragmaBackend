using System.Globalization;

namespace Model;

// The dates of a crew are sent as UTC text without a zone, and as an empty text when there is none.
public partial record CrewInfoEntry
{
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss";

    private static partial void CreatedDateToPacket(DateTimeOffset? value, Packets.CrewInfoEntry packet)
    {
        packet.CreatedDate = FromDate(value);
    }

    private static partial DateTimeOffset? CreatedDateFromPacket(Packets.CrewInfoEntry packet)
    {
        return ToDate(packet.CreatedDate);
    }

    private static partial void UpdatedDateToPacket(DateTimeOffset? value, Packets.CrewInfoEntry packet)
    {
        packet.UpdatedDate = FromDate(value);
    }

    private static partial DateTimeOffset? UpdatedDateFromPacket(Packets.CrewInfoEntry packet)
    {
        return ToDate(packet.UpdatedDate);
    }

    private static string FromDate(DateTimeOffset? date)
    {
        return date?.UtcDateTime.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "";
    }

    private static DateTimeOffset? ToDate(string text)
    {
        return text.Length == 0
            ? null
            : DateTimeOffset.ParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }
}