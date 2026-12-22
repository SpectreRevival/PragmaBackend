namespace Model;

public partial class CrewData
{
    private static partial void CreatedDateToPacket(DateTimeOffset? value, Packets.CrewData packet)
    {
        packet.CreatedDate = CrewDate.ToText(value);
    }

    private static partial DateTimeOffset? CreatedDateFromPacket(Packets.CrewData packet)
    {
        return CrewDate.FromText(packet.CreatedDate);
    }

    private static partial void UpdatedDateToPacket(DateTimeOffset? value, Packets.CrewData packet)
    {
        packet.UpdatedDate = CrewDate.ToText(value);
    }

    private static partial DateTimeOffset? UpdatedDateFromPacket(Packets.CrewData packet)
    {
        return CrewDate.FromText(packet.UpdatedDate);
    }
}
