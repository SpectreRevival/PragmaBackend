using System.Diagnostics.CodeAnalysis;

using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class FetchPlayerOutfitLoadout : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public FetchPlayerOutfitLoadout(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnLoadoutServiceRpc.FetchPlayerOutfitLoadoutsV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        FetchLoadoutsRequest req = Packet.GetPayloadAsMessage<FetchLoadoutsRequest>();
        NpgsqlCommand cmd = PostgresDatabase.Get().GetRaw().CreateCommand("SELECT loadout_id FROM outfit_loadouts WHERE player_id = @player_id");
        cmd.Parameters.AddWithValue("player_id", Guid.Parse(req.PlayerId));
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync();
        OutfitLoadouts responseData = new();
        while (await reader.ReadAsync())
        {
            Guid loadoutId = reader.GetGuid(0);
            Model.OutfitLoadout curLoadout = await Model.OutfitLoadout.RetrieveFromDatabase(loadoutId);
            Packets.OutfitLoadout packetLoadout = curLoadout.ToPacket();
            // the player who asked, even when the loadouts are someone else's
            packetLoadout.PlayerId = ConnectionHandler.PlayerId.ToString();
            responseData.Loadouts.Add(packetLoadout);
        }
        responseData.Message.Add($"Loadouts: {responseData.Loadouts.Count}");
        return SpectreWebsocketMessage.From(responseData);
    }
}