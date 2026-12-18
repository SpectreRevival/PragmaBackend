using System.Diagnostics.CodeAnalysis;

using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class FetchPlayerWeaponLoadouts : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public FetchPlayerWeaponLoadouts(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnLoadoutServiceRpc.FetchPlayerWeaponLoadoutsV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        FetchLoadoutsRequest req = Packet.GetPayloadAsMessage<FetchLoadoutsRequest>();
        NpgsqlCommand cmd = PostgresDatabase.Get().GetRaw().CreateCommand("SELECT loadout_id FROM weapon_loadouts WHERE player_id = @player_id");
        cmd.Parameters.AddWithValue("player_id", Guid.Parse(req.PlayerId));
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync();
        WeaponLoadouts responseData = new();
        while (await reader.ReadAsync())
        {
            Guid loadoutId = reader.GetGuid(0);
            Model.WeaponLoadout curLoadout = await Model.WeaponLoadout.RetrieveFromDatabase(loadoutId);
            Packets.WeaponLoadout packetLoadout = curLoadout.ToPacket();
            // sent back as the client wrote it
            packetLoadout.PlayerId = req.PlayerId;
            responseData.WeaponLoadoutData.Add(packetLoadout);
        }
        return SpectreWebsocketMessage.From(responseData);
    }
}