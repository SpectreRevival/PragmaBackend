namespace Model;

public partial record CrewInfo
{
    private static partial void CreatedDateToPacket(DateTimeOffset? value, Packets.CrewInfo packet)
    {
        packet.CreatedDate = CrewDate.ToText(value);
    }

    private static partial DateTimeOffset? CreatedDateFromPacket(Packets.CrewInfo packet)
    {
        return CrewDate.FromText(packet.CreatedDate);
    }

    private static partial void UpdatedDateToPacket(DateTimeOffset? value, Packets.CrewInfo packet)
    {
        packet.UpdatedDate = CrewDate.ToText(value);
    }

    private static partial DateTimeOffset? UpdatedDateFromPacket(Packets.CrewInfo packet)
    {
        return CrewDate.FromText(packet.UpdatedDate);
    }
}
