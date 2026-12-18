using Model.Persistence;
using Npgsql;
using Serilog;

namespace Processors.Party;

/// <summary>
/// Parties outlive a restart, but the connections of their members don't. When the server starts, every member gets
/// the grace period a player gets after disconnecting: whoever doesn't connect again by then leaves their party.
/// </summary>
public static class PartyStartup
{
    /// <summary>Call once the server takes connections, so the grace period counts from when players can come back.</summary>
    public static async Task StartGracePeriodsAsync()
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        List<Model.PlayerParty> members = await Model.PlayerParty.RetrieveWhere(connection, "TRUE");
        foreach (Model.PlayerParty member in members)
        {
            PartyService.LeaveAfterGracePeriod(member.PlayerId);
        }
        Log.Information("PARTYDIAG: {Count} party members have {Seconds} s to connect again", members.Count, PartyService.DisconnectGracePeriod.TotalSeconds);
    }

    /// <summary>
    /// Makes the members of the parties and player_party agree, as they do when everything goes through PartyService;
    /// data from before player_party existed may not. A player in several parties stays in the one player_party names,
    /// or else in the one changed most recently, and leaves the others. Only what disagrees is changed. Returns the
    /// number of rows changed.
    /// </summary>
    public static async Task<int> RepairAsync()
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        List<Model.Party> parties = await Model.Party.RetrieveWhere(connection, "TRUE ORDER BY party_version DESC, party_id");
        Dictionary<Guid, Guid> stored = (await Model.PlayerParty.RetrieveWhere(connection, "TRUE")).ToDictionary(p => p.PlayerId, p => p.PartyId);

        Dictionary<Guid, Guid> partyOf = [];
        foreach (Model.Party party in parties)
        {
            foreach (Model.PartyMember member in party.Members.Where(m => stored.GetValueOrDefault(m.PlayerId) == party.PartyId))
            {
                partyOf[member.PlayerId] = party.PartyId;
            }
        }
        foreach (Model.Party party in parties)
        {
            foreach (Model.PartyMember member in party.Members)
            {
                partyOf.TryAdd(member.PlayerId, party.PartyId);
            }
        }

        int changes = 0;
        foreach (Model.Party party in parties)
        {
            Model.PartyMember[] staying = [.. party.Members.Where(m => partyOf[m.PlayerId] == party.PartyId)];
            if (staying.Length == party.Members.Length)
            {
                continue;
            }
            changes++;
            if (staying.Length == 0)
            {
                await Model.Party.Delete(connection, party.PartyId);
                continue;
            }
            if (!Array.Exists(staying, m => m.IsLeader))
            {
                staying[0] = staying[0] with { IsLeader = true };
            }
            party.Members = staying;
            party.Version++;
            await party.Update(connection);
        }
        foreach ((Guid playerId, Guid partyId) in stored.Where(s => partyOf.GetValueOrDefault(s.Key) != s.Value))
        {
            changes++;
            await Model.PlayerParty.Delete(connection, playerId);
        }
        foreach ((Guid playerId, Guid partyId) in partyOf.Where(p => stored.GetValueOrDefault(p.Key) != p.Value))
        {
            changes++;
            await new Model.PlayerParty { PlayerId = playerId, PartyId = partyId }.Insert(connection);
        }

        await transaction.CommitAsync();
        if (changes > 0)
        {
            Log.Warning("PARTYDIAG: repaired {Count} parties and memberships that did not agree", changes);
        }
        return changes;
    }
}
