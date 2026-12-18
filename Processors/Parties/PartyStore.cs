using Model.Persistence;

using Npgsql;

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

    private static InvalidDataException Missing(Guid partyId)
    {
        Log.Warning("PARTYDIAG: no party {PartyId} (client thinks it is in a party the backend does not have)", partyId);
        return new InvalidDataException($"No party found for id {partyId}");
    }
}