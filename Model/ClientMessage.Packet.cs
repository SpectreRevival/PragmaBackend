namespace Model;

public sealed partial class ClientMessage
{
    private const string SentFormat = "yyyy-MM-dd HH:mm:ss.ff";
    private const string Format = "yyyy-MM-dd HH:mm:ss.fff";

    private static partial void ItemAttachmentCatalogIdToPacket(string? value, Packets.ClientMessage packet)
    {
        if (value != null)
        {
            packet.MessageData.InstancedItemGrantAttachment = new Packets.MessageItemGrant
            {
                CatalogId = value,
                InstanceId = "00000000-0000-0000-0000-000000000000"
            };
        }
    }

    private static partial string? ItemAttachmentCatalogIdFromPacket(Packets.ClientMessage packet)
    {
        return packet.MessageData?.InstancedItemGrantAttachment?.CatalogId;
    }

    private static partial void SentTimeToPacket(DateTimeOffset value, Packets.ClientMessage packet)
    {
        packet.MessageData.SentDate = value.ToString(SentFormat);
        packet.MessageData.SentTimestamp = value.ToUnixTimeMilliseconds().ToString();
    }

    private static partial DateTimeOffset SentTimeFromPacket(Packets.ClientMessage packet)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(packet.MessageData?.SentTimestamp ?? ""));
    }

    // the date of a message that was never read is empty
    private static partial void ReadTimeToPacket(DateTimeOffset value, Packets.ClientMessage packet)
    {
        packet.MessageData.ReadDate = value.ToUnixTimeMilliseconds() == 0 ? "" : value.ToString(Format);
        packet.MessageData.ReadTimestamp = value.ToUnixTimeMilliseconds().ToString();
    }

    private static partial DateTimeOffset ReadTimeFromPacket(Packets.ClientMessage packet)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(packet.MessageData?.ReadTimestamp ?? ""));
    }

    private static partial void ExpirationTimeToPacket(DateTimeOffset value, Packets.ClientMessage packet)
    {
        packet.MessageData.ExpirationDate = value.ToString(Format);
        packet.MessageData.ExpirationTimestamp = value.ToUnixTimeMilliseconds().ToString();
    }

    private static partial DateTimeOffset ExpirationTimeFromPacket(Packets.ClientMessage packet)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(packet.MessageData?.ExpirationTimestamp ?? ""));
    }
}
