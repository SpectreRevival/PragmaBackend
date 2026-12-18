using System.Diagnostics.CodeAnalysis;

using Packets;

using Serilog;

namespace Processors.Parties;

public class UpdatePartyPlayerProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public UpdatePartyPlayerProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.UpdatePartyPlayerV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        UpdatePartyPlayerRequest request = Packet.GetPayloadAsMessage<UpdatePartyPlayerRequest>();
        Log.Information("PARTYDIAG: UpdatePartyPlayerV1 from {PlayerId} raw={Raw}", ConnectionHandler.PlayerId, Packet.RequestPayload.ToJsonString());
        PartyPlayerUpdateData ext = request.RequestExt ?? new PartyPlayerUpdateData();
        if (ext.RefreshData)
        {
            Model.Party current = await PartyStore.GetOrThrow(Guid.Parse(request.PartyId));
            PartyMembership.EnsureMember(current, ConnectionHandler);
            return await PartyJson.CreatePartyMessage(current);
        }

        Model.Party party = await PartyStore.Change(Guid.Parse(request.PartyId), locked =>
        {
            PartyMembership.EnsureMember(locked, ConnectionHandler);
            locked.ApplyPlayerUpdate(ConnectionHandler.PlayerId, ext);
        });
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}