using Npgsql;

namespace Model;

public sealed partial class Party
{
    /// <summary>The party with this invite code, whatever the case of the letters.</summary>
    public static async Task<Guid?> FindPartyIdByInviteCode(NpgsqlConnection connection, string inviteCode)
    {
        List<Party> parties = await RetrieveWhere(connection, "upper(invite_code) = upper($1)", inviteCode);
        return parties.Count == 0 ? null : parties[0].PartyId;
    }
}
