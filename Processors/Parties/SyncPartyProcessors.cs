using System.Diagnostics.CodeAnalysis;

namespace Processors.Parties;

/// <summary>The game asks which party it is in when it starts, and again whenever it is unsure.</summary>
public class InitializePartyProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public InitializePartyProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MultiplayerRpc.InitializePartyV1Request");
    }

    public override Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        return PartyJson.CreatePartySyncMessage(ConnectionHandler);
    }
}

public class SyncPartyProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public SyncPartyProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MultiplayerRpc.SyncPartyV1Request");
    }

    public override Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        return PartyJson.CreatePartySyncMessage(ConnectionHandler);
    }
}