using System.Diagnostics.CodeAnalysis;

using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class GetClientMessages : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public GetClientMessages(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnInboxServiceRpc.GetMessagesClientV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        GetMessagesResponse res = new();
        foreach (Model.ClientMessage msg in await Model.ClientMessage.RetrieveWhere(connection, "player_id = $1", ConnectionHandler.PlayerId))
        {
            res.Messages.Add(msg.ToPacket());
        }
        return SpectreWebsocketMessage.From(res);
    }
}