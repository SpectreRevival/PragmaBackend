using Packets;
using System.Diagnostics.CodeAnalysis;

namespace Processors.Party;

public class SetReadyProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public SetReadyProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.SetReadyStateV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        SetReadyMessage request = Packet.GetPayloadAsMessage<SetReadyMessage>();
        Model.Party party = await PartyService.WithPartyLock(Guid.Parse(request.PartyId), async () =>
        {
            Model.Party locked = await PartyService.GetPartyOrThrow(request.PartyId);
            PartyService.EnsureMember(locked, ConnectionHandler);
            PartyService.ApplyReadyState(locked, ConnectionHandler.PlayerId, request.Ready);
            await locked.SyncToDatabase();
            return locked;
        });
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}
