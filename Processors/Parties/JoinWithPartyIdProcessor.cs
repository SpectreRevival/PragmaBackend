using System.Diagnostics.CodeAnalysis;

namespace Processors.Parties;

public class JoinWithPartyIdProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public JoinWithPartyIdProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.JoinWithPartyIdV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        string? partyId = PartyRequests.ReadStringField(Packet.RequestPayload, "partyId", "party_id");
        if (string.IsNullOrEmpty(partyId))
        {
            throw new InvalidDataException("JoinWithPartyId request had no party id");
        }

        Model.Party party = await PartyMembership.JoinPartyById(Guid.Parse(partyId), ConnectionHandler.PlayerId,
            PartyRequests.ReadJoinExt(Packet.RequestPayload));
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}
