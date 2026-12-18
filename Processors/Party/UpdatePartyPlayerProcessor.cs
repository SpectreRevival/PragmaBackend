using Packets;
using Serilog;
using System.Diagnostics.CodeAnalysis;

namespace Processors.Party;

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
            Model.Party current = await PartyService.GetPartyOrThrow(request.PartyId);
            PartyService.EnsureMember(current, ConnectionHandler);
            return await PartyJson.CreatePartyMessage(current);
        }

        Model.Party party = await PartyService.WithPartyLock(Guid.Parse(request.PartyId), async () =>
        {
            Model.Party locked = await PartyService.GetPartyOrThrow(request.PartyId);
            PartyService.EnsureMember(locked, ConnectionHandler);
            PartyService.ApplyPartyPlayerUpdate(locked, ConnectionHandler.PlayerId, ext);
            await locked.SyncToDatabase();
            return locked;
        });
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}
