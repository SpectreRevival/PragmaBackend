using System.Diagnostics.CodeAnalysis;

using Packets;

using Serilog;

namespace Processors.Parties;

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
        Model.Party party = await PartyStore.Change(Guid.Parse(request.PartyId), locked =>
        {
            PartyMembership.EnsureMember(locked, ConnectionHandler);
            locked.ApplyUpdate(request.RequestExt ?? new PartyUpdate());
        });
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}