using Packets;
using Serilog;
using System.Diagnostics.CodeAnalysis;

namespace Processors.Party;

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
        await PartyService.RemovePlayerFromParties(ConnectionHandler.PlayerId, null);
        Model.Party party =
            await PartyService.CreateParty(Packet.GetPayloadAsMessage<CreatePartyRequest>(), ConnectionHandler.PlayerId);
        return await PartyJson.CreatePartyMessage(party);
    }
}
