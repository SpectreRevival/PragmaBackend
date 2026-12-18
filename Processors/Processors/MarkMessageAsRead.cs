using System.Diagnostics.CodeAnalysis;

using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class MarkMessageAsRead : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public MarkMessageAsRead(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnInboxServiceRpc.MarkMessageAsReadClientV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        ReadMessageRequest req = Packet.GetPayloadAsMessage<ReadMessageRequest>();
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Model.ClientMessage? msg = await Model.ClientMessage.Retrieve(connection, Guid.Parse(req.MessageId));
        if (msg is null || !ConnectionHandler.MayActFor(msg.PlayerId))
        {
            throw new InvalidDataException($"Player {ConnectionHandler.PlayerId} has no message with id {req.MessageId}");
        }
        await Model.ClientMessage.Modify(connection, msg.MessageId, m => m.ReadTime = DateTimeOffset.UtcNow);
        return SpectreWebsocketMessage.Empty();
    }
}