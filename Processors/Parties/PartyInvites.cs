using Model.Persistence;
using Npgsql;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Processors.Parties;

/// <summary>Invitations to a party, and the codes to join one.</summary>
public static class PartyInvites
{
    private const string InviteCodeChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const int InviteCodeLength = 6;

    public sealed record PendingPartyInvite(Guid InviteId, Guid PartyId, Guid InviterPlayerId, Guid InviteePlayerId, string Blob);

    /// <summary>Invitations waiting for an answer. They are not stored, so a restart forgets them.</summary>
    public static readonly ConcurrentDictionary<Guid, PendingPartyInvite> Pending = new();

    public static readonly SpectreRpcType InviteReceivedNotificationType = new("PartyRpc.InviteReceivedV1Notification");
    public static readonly SpectreRpcType InviteResponseNotificationType = new("PartyRpc.InviteResponseV1Notification");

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
