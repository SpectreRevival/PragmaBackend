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
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        OutfitLoadouts responseData = new();
        foreach (Model.OutfitLoadout curLoadout in await Model.OutfitLoadout.RetrieveWhere(connection, "player_id = $1", Guid.Parse(req.PlayerId)))
        {
            Packets.OutfitLoadout packetLoadout = curLoadout.ToPacket();
            // the player who asked, even when the loadouts are someone else's
            packetLoadout.PlayerId = ConnectionHandler.PlayerId.ToString();
            responseData.Loadouts.Add(packetLoadout);
        }
        responseData.Message.Add($"Loadouts: {responseData.Loadouts.Count}");
        return SpectreWebsocketMessage.From(responseData);
    }
}