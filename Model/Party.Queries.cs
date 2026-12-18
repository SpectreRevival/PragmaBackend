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

    public static async Task<List<Guid>> FindPartyIdsContainingPlayer(Guid playerId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        List<Party> parties = await RetrieveWhere(connection, "EXISTS (SELECT 1 FROM unnest(members) m WHERE m.player_id = $1)", playerId);
        return [.. parties.Select(party => party.PartyId)];
    }

    public static async Task DeleteFromDatabase(Guid partyId)
    {
        await using NpgsqlCommand cmd = PostgresDatabase.CreateCommand("DELETE FROM parties WHERE party_id = @party_id");
        cmd.Parameters.AddWithValue("party_id", partyId);
        await cmd.ExecuteNonQueryAsync();
    }
}
