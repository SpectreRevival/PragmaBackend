using System.Diagnostics.CodeAnalysis;

using Packets;

using Serilog;

namespace Processors.Parties;

public class CreatePartyProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public CreatePartyProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.CreateV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        Log.Information("PARTYDIAG: CreateV1 from {PlayerId}", ConnectionHandler.PlayerId);
        Model.Party party =
            await PartyMembership.CreateParty(Packet.GetPayloadAsMessage<CreatePartyRequest>(), ConnectionHandler.PlayerId);
        return await PartyJson.CreatePartyMessage(party);
    }
}