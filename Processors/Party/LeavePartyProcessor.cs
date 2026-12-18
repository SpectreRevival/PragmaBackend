using Serilog;
using System.Diagnostics.CodeAnalysis;

namespace Processors.Party;

public class LeavePartyProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public LeavePartyProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.LeaveV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        Log.Information("PARTYDIAG: LeaveV1 from {PlayerId}", ConnectionHandler.PlayerId);
        await PartyService.RemovePlayerFromParties(ConnectionHandler.PlayerId, null);
        return SpectreWebsocketMessage.Empty();
    }
}
