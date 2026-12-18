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
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        WeaponLoadouts responseData = new();
        foreach (Model.WeaponLoadout curLoadout in await Model.WeaponLoadout.RetrieveWhere(connection, "player_id = $1", Guid.Parse(req.PlayerId)))
        {
            Packets.WeaponLoadout packetLoadout = curLoadout.ToPacket();
            // sent back as the client wrote it
            packetLoadout.PlayerId = req.PlayerId;
            responseData.WeaponLoadoutData.Add(packetLoadout);
        }
        return SpectreWebsocketMessage.From(responseData);
    }
}