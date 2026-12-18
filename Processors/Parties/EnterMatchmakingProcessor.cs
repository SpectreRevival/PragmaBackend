using Packets;
using System.Diagnostics.CodeAnalysis;

namespace Processors.Parties;

public class EnterMatchmakingProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public EnterMatchmakingProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.EnterMatchmakingV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        EnterMatchmakingRequest request = Packet.GetPayloadAsMessage<EnterMatchmakingRequest>();
        Model.Party party = await PartyStore.GetOrThrow(Guid.Parse(request.PartyId));
        PartyMembership.EnsureMember(party, ConnectionHandler);
        WebsocketNotification[] postNotifs = await PartyMatchmaking.QueueMatchmakingNotifications(party, ConnectionHandler);
        return await PartyJson.CreatePartyMessage(party, postNotifs);
    }
}
