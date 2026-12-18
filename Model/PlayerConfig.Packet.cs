namespace Model;

public sealed partial class PlayerConfig
{
    /// <summary>The packet with the other settings of the player, which have tables of their own, filled in.</summary>
    public async Task<Packets.PlayerConfig> ToPacketFull(Guid playerId)
    {
        Packets.PlayerConfig packet = ToPacket();
        packet.SubtitleUserSettings = (await SubtitleUserSettings.RetrieveFromDatabase(playerId))!.ToPacket();
        packet.CrosshairConfig = (await CrosshairConfig.RetrieveFromDatabase(playerId))!.ToPacket();
        packet.GamepadConfig = (await GamepadConfig.RetrieveFromDatabase(playerId))!.ToPacket();
        packet.ColorVisionConfig = (await ColorVisionConfig.RetrieveFromDatabase(playerId))!.ToPacket();
        return packet;
    }
}
