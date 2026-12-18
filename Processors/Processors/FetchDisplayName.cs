using System.Diagnostics.CodeAnalysis;

using Model;
using Model.Persistence;

using Npgsql;

namespace Processors.Processors;

public class FetchDisplayName : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public FetchDisplayName(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("AccountRpc.GetDisplayNameForPragmaPlayerIdV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        FetchDisplayNameReq req = Packet.GetPayloadAsMessage<FetchDisplayNameReq>();
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        ProfileData playerProfileData = (await Model.ProfileData.Retrieve(connection, Guid.Parse(req.PragmaPlayerId)))!;
        return SpectreWebsocketMessage.From(playerProfileData.DisplayName.ToPacket());
    }
}