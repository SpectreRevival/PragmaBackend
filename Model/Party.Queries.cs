using Model.Persistence;
using Npgsql;

namespace Model;

public sealed partial class Party
{
    /// <summary>The party with this invite code, whatever the case of the letters.</summary>
    public static async Task<Guid?> FindPartyIdByInviteCode(string inviteCode)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        List<Party> parties = await RetrieveWhere(connection, "upper(invite_code) = upper($1) LIMIT 1", inviteCode);
        return parties.Count == 0 ? null : parties[0].PartyId;
    }
}
