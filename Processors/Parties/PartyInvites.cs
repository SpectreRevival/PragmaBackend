using System.Security.Cryptography;

using Model.Persistence;

using Npgsql;

namespace Processors.Parties;

/// <summary>Invitations to a party, and the codes to join one.</summary>
public static class PartyInvites
{
    private const string InviteCodeChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const int InviteCodeLength = 6;

    public static readonly SpectreRpcType InviteReceivedNotificationType = new("PartyRpc.InviteReceivedV1Notification");
    public static readonly SpectreRpcType InviteResponseNotificationType = new("PartyRpc.InviteResponseV1Notification");

    /// <summary>
    /// Takes the invitation for its invitee to answer, so it can be answered once. Throws if there is none, or if it is
    /// for someone else, who then can't use it up either.
    /// </summary>
    public static Task<Model.PartyInvite> TakeAsync(Guid inviteId, Guid inviteeId)
    {
        return PartyStore.InTransaction(async connection =>
        {
            Model.PartyInvite invite = await Model.PartyInvite.RetrieveForUpdate(connection, inviteId)
                ?? throw new InvalidDataException($"No pending party invite found for id {inviteId}");
            if (invite.InviteePlayerId != inviteeId)
            {
                throw new InvalidDataException($"Player {inviteeId} cannot respond to invite {inviteId}");
            }
            await Model.PartyInvite.Delete(connection, inviteId);
            return invite;
        });
    }

    /// <summary>A code no party uses yet.</summary>
    public static async Task<string> CreateInviteCode()
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        while (true)
        {
            char[] code = new char[InviteCodeLength];
            for (int i = 0; i < code.Length; i++)
            {
                code[i] = InviteCodeChars[RandomNumberGenerator.GetInt32(InviteCodeChars.Length)];
            }
            string inviteCode = new(code);
            if (await Model.Party.FindPartyIdByInviteCode(connection, inviteCode) is null)
            {
                return inviteCode;
            }
        }
    }
}