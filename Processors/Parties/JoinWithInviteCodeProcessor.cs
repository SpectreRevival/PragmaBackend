using System.Diagnostics.CodeAnalysis;

using Model.Persistence;

using Npgsql;

namespace Processors.Parties;

public class JoinWithInviteCodeProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public JoinWithInviteCodeProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.JoinWithInviteCodeV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        string? inviteCode = PartyRequests.ReadStringField(Packet.RequestPayload, "inviteCode", "invite_code", "code");
        if (string.IsNullOrEmpty(inviteCode))
        {
            throw new InvalidDataException("JoinWithInviteCode request had no invite code");
        }

        Guid? partyId;
        await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
        {
            partyId = await Model.Party.FindPartyIdByInviteCode(connection, inviteCode);
        }
        if (partyId is null)
        {
            throw new InvalidDataException($"No party found for invite code {inviteCode}");
        }

        Model.Party party =
            await PartyMembership.JoinPartyById(partyId.Value, ConnectionHandler.PlayerId, PartyRequests.ReadJoinExt(Packet.RequestPayload));
        return await PartyJson.CreatePartyMessageWithMemberFanout(party, ConnectionHandler.PlayerId);
    }
}