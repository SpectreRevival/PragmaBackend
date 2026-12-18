using System.Text.Json.Nodes;

using Model.Persistence;

using Npgsql;

using Processors.Sessions;

using Serilog;

namespace Processors.Parties;

/// <summary>
/// Where parties are stored, and how a party is changed: in a transaction that loads it with a row lock, so another
/// change of the same party waits until this one is committed, from this server or any other.
/// </summary>
public static class PartyStore
{
    public static async Task<Model.Party> GetOrThrow(Guid partyId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        return await Model.Party.Retrieve(connection, partyId) ?? throw Missing(partyId);
    }

    /// <summary>The party the player is in, if any.</summary>
    public static async Task<Guid?> FindPartyOf(Guid playerId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        return await FindPartyOf(connection, playerId);
    }

    public static async Task<Guid?> FindPartyOf(NpgsqlConnection connection, Guid playerId)
    {
        return (await Model.PlayerParty.Retrieve(connection, playerId))?.PartyId;
    }

    public static async Task<T> InTransaction<T>(Func<NpgsqlConnection, Task<T>> work)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        T result = await work(connection);
        await transaction.CommitAsync();
        return result;
    }

    /// <summary>Loads the party and locks it until the transaction ends.</summary>
    public static async Task<Model.Party> LoadLockedOrThrow(NpgsqlConnection connection, Guid partyId)
    {
        return await Model.Party.RetrieveForUpdate(connection, partyId) ?? throw Missing(partyId);
    }

    /// <summary>Applies the change to the party under its lock and saves it.</summary>
    public static Task<Model.Party> Change(Guid partyId, Action<Model.Party> change)
    {
        return InTransaction(async connection =>
        {
            Model.Party party = await LoadLockedOrThrow(connection, partyId);
            change(party);
            await party.Update(connection);
            return party;
        });
    }

    private static readonly SpectreRpcType RemovedNotificationType = new("PartyRpc.RemovedV1Notification");

    /// <summary>
    /// The party a client's request is about. A client may still hold a party that is gone: it then means the party it
    /// is really in, or if it is in none, it is told it was removed from the old one, so it stops sending it.
    /// </summary>
    public static async Task<Guid> ResolveClientPartyOrThrow(string requestedPartyId, Guid playerId)
    {
        Guid requested = Guid.Parse(requestedPartyId);
        await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
        {
            if (await Model.Party.Retrieve(connection, requested) is not null)
            {
                return requested;
            }
            if (await FindPartyOf(connection, playerId) is Guid actual)
            {
                Log.Warning("PARTYDIAG: {PlayerId} sent stale party {StaleId}, using their party {PartyId}", playerId, requested, actual);
                return actual;
            }
        }
        Log.Warning("PARTYDIAG: {PlayerId} sent stale party {StaleId} and is in no party, telling them it was removed", playerId, requested);
        JsonObject removed = new()
        {
            ["partyId"] = requestedPartyId,
            ["removalReason"] = "DISCONNECTED"
        };
        await SessionManager.SendToPlayerAsync(playerId, RemovedNotificationType, removed.ToJsonString());
        throw Missing(requested);
    }

    private static InvalidDataException Missing(Guid partyId)
    {
        Log.Warning("PARTYDIAG: no party {PartyId} (client thinks it is in a party the backend does not have)", partyId);
        return new InvalidDataException($"No party found for id {partyId}");
    }
}