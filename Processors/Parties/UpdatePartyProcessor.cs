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
        Guid partyId = await PartyStore.ResolveClientPartyOrThrow(request.PartyId, ConnectionHandler.PlayerId);
        Model.Party party = await PartyStore.Change(partyId, locked =>
        {
            PartyMembership.EnsureMember(locked, ConnectionHandler);
            locked.ApplyUpdate(request.RequestExt ?? new PartyUpdate());
        });
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}