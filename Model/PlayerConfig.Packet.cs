using Npgsql;

namespace Model;

public sealed partial class PlayerConfig
{
    /// <summary>The packet with the other settings of the player, which have tables of their own, filled in.</summary>
    public async Task<Packets.PlayerConfig> ToPacketFull(NpgsqlConnection connection, Guid playerId)
    {
        Packets.PlayerConfig packet = ToPacket();
        packet.SubtitleUserSettings = (await SubtitleUserSettings.Retrieve(connection, playerId))!.ToPacket();
        packet.CrosshairConfig = (await CrosshairConfig.Retrieve(connection, playerId))!.ToPacket();
        packet.GamepadConfig = (await GamepadConfig.Retrieve(connection, playerId))!.ToPacket();
        packet.ColorVisionConfig = (await ColorVisionConfig.Retrieve(connection, playerId))!.ToPacket();
        return packet;
    }
}
