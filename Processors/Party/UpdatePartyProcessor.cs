using Packets;
using Serilog;
using System.Diagnostics.CodeAnalysis;

namespace Processors.Party;

public class UpdatePartyProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public UpdatePartyProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.UpdatePartyV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        UpdatePartyRequest request = Packet.GetPayloadAsMessage<UpdatePartyRequest>();
        Log.Information("PARTYDIAG: UpdatePartyV1 from {PlayerId} raw={Raw}", ConnectionHandler.PlayerId, Packet.RequestPayload.ToJsonString());
        Model.Party party = await PartyService.WithPartyLock(Guid.Parse(request.PartyId), async () =>
        {
            Model.Party locked = await PartyService.GetPartyOrThrow(request.PartyId);
            PartyService.EnsureMember(locked, ConnectionHandler);
            PartyService.ApplyPartyUpdate(locked, request.RequestExt ?? new PartyUpdate());
            await locked.SyncToDatabase();
            return locked;
        });
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}
