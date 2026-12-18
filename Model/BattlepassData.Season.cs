namespace Model;

public sealed partial class BattlepassData
{
    /// <summary>The packet with the season that is active now, as the game expects it.</summary>
    public Packets.BattlepassData ToPacketWithSeason()
    {
        Packets.BattlepassData packet = ToPacket();
        packet.SeasonEntry = SeasonEntry.GetActive().ToPacket();
        return packet;
    }
}
