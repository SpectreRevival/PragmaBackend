using Model.Persistence;
using Npgsql;
using Packets;
using Processors.Sessions;
using Serilog;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Processors.Party;

/// <summary>The state of parties and where they are stored: finding, creating, changing and leaving them.</summary>
public static class PartyService
{
    private const string DefaultPartyExtVersion = "173322";
    private const string DefaultLobbyMode = "standard_casual";
    private const string DefaultCrossplayPlatform = "CROSS_PLAY_PLATFORM_PC";
    private const string DefaultPreferredZone = "uscentral-1";
    private const string DefaultPreferredTeam = "TEAM0";
    private const string InviteCodeChars = "ABCDEFGHIJgKLMNOPQRSTUVWXYZ";
    private const int InviteCodeLength = 6;

    // a fixed set of locks, picked by party id, so that locks of deleted parties don't pile up
    private static readonly SemaphoreSlim[] PartyLocks = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];
    public static readonly ConcurrentDictionary<Guid, PendingPartyInvite> PendingInvites = new();

    public static readonly SpectreRpcType InviteReceivedNotificationType =
        new("PartyRpc.InviteReceivedV1Notification");
    public static readonly SpectreRpcType InviteResponseNotificationType =
        new("PartyRpc.InviteResponseV1Notification");

    public sealed record PendingPartyInvite(
        Guid InviteId,
        Guid PartyId,
        Guid InviterPlayerId,
        Guid InviteePlayerId,
        string Blob);

    public static async Task<Model.Party> GetPartyOrThrow(string partyId)
    {
        Model.Party? party = await Model.Party.RetrieveFromDatabase(Guid.Parse(partyId));
        if (party is null)
        {
            Log.Warning("PARTYDIAG: GetPartyOrThrow MISS for party {PartyId} (client thinks it is in a party the backend does not have)", partyId);
            throw new InvalidDataException($"No party found for id {partyId}");
        }
        return party;
    }

    /// <summary>How long a player who lost every connection keeps their party, in case they come back.</summary>
    public static readonly TimeSpan DisconnectGracePeriod = TimeSpan.FromSeconds(60);

    /// <summary>Takes the player out of their party unless they connect again within the grace period.</summary>
    public static void LeaveAfterGracePeriod(Guid playerId)
    {
        SessionManager.AfterGracePeriod(playerId, DisconnectGracePeriod, async () =>
        {
            Log.Information("PARTYDIAG: evicting disconnected player {PlayerId} from parties", playerId);
            await LeaveCurrentParty(playerId);
        });
    }

    /// <summary>The party the player is in, if any.</summary>
    public static async Task<Guid?> FindPartyOf(Guid playerId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        return (await Model.PlayerParty.Retrieve(connection, playerId))?.PartyId;
    }

    /// <summary>Requests that change a party come from its members, or from our game servers.</summary>
    public static void EnsureMember(Model.Party party, SpectreWebsocket connection)
    {
        if (!connection.IsPartnerSession && !Array.Exists(party.Members, m => m.PlayerId == connection.PlayerId))
        {
            throw new InvalidDataException($"Player {connection.PlayerId} is not in party {party.PartyId}");
        }
    }

    /// <summary>Runs one change of a party at a time. Everything that changes a party or who is in it goes through here.</summary>
    public static async Task<T> WithPartyLock<T>(Guid partyId, Func<Task<T>> action)
    {
        SemaphoreSlim partyLock = PartyLocks[(partyId.GetHashCode() & int.MaxValue) % PartyLocks.Length];
        await partyLock.WaitAsync();
        try
        {
            return await action();
        }
        finally
        {
            partyLock.Release();
        }
    }

    /// <summary>The party and the player_party rows are changed together, so they always agree.</summary>
    private static async Task<T> InTransaction<T>(Func<NpgsqlConnection, Task<T>> work)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        T result = await work(connection);
        await transaction.CommitAsync();
        return result;
    }

    public static async Task<Model.Party> JoinPartyById(Guid partyId, Guid joinerId, JoinRequest joinExt)
    {
        await LeaveCurrentParty(joinerId, partyId);
        bool rankedModeUnlocked = await IsRankedModeUnlocked(joinerId);

        return await WithPartyLock(partyId, () => InTransaction(async connection =>
        {
            Model.Party party = await Model.Party.Retrieve(connection, partyId)
                ?? throw new InvalidDataException($"No party found for id {partyId}");
            if (Array.Exists(party.Members, m => m.PlayerId == joinerId))
            {
                return party;
            }

            Model.PartyMember member = new()
            {
                PlayerId = joinerId,
                IsReady = false,
                IsLeader = false,
                PreferredTeam = StringOrDefault(joinExt.PreferredTeam, DefaultPreferredTeam),
                RankedModeUnlocked = rankedModeUnlocked,
                PartyMemberVersion = ParseVersionOrDefault(joinExt.Version, ParseVersionOrDefault(party.PartyExtVersion, 0)),
                Region = joinExt.Region
            };

            party.Members = [.. party.Members, member];
            party.Version++;
            await party.Update(connection);
            // fails if the player joined another party in the meantime, which rolls this join back
            await new Model.PlayerParty { PlayerId = joinerId, PartyId = partyId }.Insert(connection);
            return party;
        }));
    }

    /// <summary>Takes the player out of the party they are in, unless it is exceptPartyId.</summary>
    public static async Task LeaveCurrentParty(Guid playerId, Guid? exceptPartyId = null)
    {
        Guid? partyId = await FindPartyOf(playerId);
        Log.Information("PARTYDIAG: LeaveCurrentParty player {PlayerId}, except {Except}, in party {PartyId}", playerId, exceptPartyId, partyId);
        if (partyId is Guid current && current != exceptPartyId)
        {
            await RemoveFromParty(playerId, current);
        }
    }

    /// <summary>
    /// Takes the player out of this party. The party is deleted with its last member; if the leader leaves, the next
    /// member leads. Returns false if the player was not in it.
    /// </summary>
    public static async Task<bool> RemoveFromParty(Guid playerId, Guid partyId)
    {
        // Removed is false if the player was not in it; Remaining is null if the party was deleted
        (bool Removed, Model.Party? Remaining) result = await WithPartyLock(partyId, () => InTransaction<(bool, Model.Party?)>(async connection =>
        {
            Model.Party? party = await Model.Party.Retrieve(connection, partyId);
            Model.PartyMember? leaving = party is null ? null : Array.Find(party.Members, m => m.PlayerId == playerId);
            if (party is null || leaving is null)
            {
                return (false, null);
            }

            Model.PartyMember[] remaining = [.. party.Members.Where(m => m.PlayerId != playerId)];
            if (remaining.Length == 0)
            {
                Log.Information("PARTYDIAG: DELETING party {PartyId} (last member {PlayerId} left)", partyId, playerId);
                // the player_party rows go with it
                await Model.Party.Delete(connection, partyId);
                return (true, null);
            }

            if (leaving.IsLeader && !Array.Exists(remaining, m => m.IsLeader))
            {
                remaining[0] = remaining[0] with { IsLeader = true };
            }

            party.Members = remaining;
            party.Version++;
            await party.Update(connection);
            await Model.PlayerParty.Delete(connection, playerId);
            return (true, party);
        }));

        if (result.Remaining is Model.Party remainingParty)
        {
            // the player has left whatever happens here, so a failure must not fail the request
            try
            {
                await PartyJson.NotifyOtherMembersBestEffort(remainingParty, playerId, await PartyJson.BuildPartyJson(remainingParty));
            }
            catch (Exception ex)
            {
                Log.Warning("Failed to tell the members of party {PartyId} that {PlayerId} left: {Message}", partyId, playerId, ex.Message);
            }
        }
        return result.Removed;
    }

    public static async Task<Model.Party> CreateParty(CreatePartyRequest request, Guid playerId)
    {
        await LeaveCurrentParty(playerId);

        CreateRequest createRequest = request.CreateRequestExt ?? new CreateRequest();
        JoinRequest joinRequest = request.PlayerJoinRequestExt ?? new JoinRequest();
        string extVersion = StringOrDefault(createRequest.Version, DefaultPartyExtVersion);
        Dictionary<string, string> standard = createRequest.Standard.Count > 0
            ? createRequest.Standard.ToDictionary(entry => entry.Key, entry => entry.Value)
            : new Dictionary<string, string> { ["mode"] = "Standard" };

        Model.PartyMember member = new()
        {
            PlayerId = playerId,
            IsReady = false,
            IsLeader = true,
            PreferredTeam = "TEAM0",
            RankedModeUnlocked = await IsRankedModeUnlocked(playerId),
            PartyMemberVersion = ParseVersionOrDefault(joinRequest.Version, ParseVersionOrDefault(extVersion, 0)),
            Region = joinRequest.Region
        };

        Model.Party party = new()
        {
            PartyId = Guid.NewGuid(),
            Members = [member],
            InviteCode = await CreateInviteCode(),
            QueuePool = "",
            LobbyMode = StringOrDefault(createRequest.LobbyMode, DefaultLobbyMode),
            ChatId = "",
            UseTeamMmr = createRequest.UseTeamMmr,
            Version = 1,
            PartyExtVersion = extVersion,
            Region = createRequest.Region,
            Tag = createRequest.Tag,
            Profile = createRequest.Profile,
            HasAcceptableRegion = true,
            PreferredGameServerZones = request.PreferredGameServerZones.Count > 0
                ? request.PreferredGameServerZones.ToArray()
                : [DefaultPreferredZone],
            Standard = standard,
            CustomJson = "",
            CrossplayPlatform = StringOrDefault(createRequest.CrossPlayPreference?.Platform, DefaultCrossplayPlatform)
        };

        await WithPartyLock(party.PartyId, () => InTransaction(async connection =>
        {
            await party.Insert(connection);
            // fails if the player joined another party in the meantime, which rolls the new party back
            await new Model.PlayerParty { PlayerId = playerId, PartyId = party.PartyId }.Insert(connection);
            return true;
        }));
        return party;
    }

    public static void ApplyPartyUpdate(Model.Party party, PartyUpdate update)
    {
        string pool = update.Pool;
        if (string.IsNullOrEmpty(pool) && !string.IsNullOrEmpty(update.LobbyMode))
        {
            pool = update.LobbyMode;
        }

        party.QueuePool = pool;
        party.LobbyMode = update.LobbyMode;
        party.PartyExtVersion = StringOrDefault(update.Version, party.PartyExtVersion);
        party.Region = update.Region;
        party.Tag = update.Tag;
        party.Profile = update.Profile;
        party.UseTeamMmr = update.UseTeamMmr;
        party.HasAcceptableRegion = update.AcceptableRegions.Count > 0 || party.HasAcceptableRegion;

        if (pool == "custom")
        {
            party.Standard = [];
            party.CustomJson = update.Custom is null ? "" : PartyJson.ProtoFormatter.Format(update.Custom);
        }
        else
        {
            party.Standard = update.Standard.Count > 0
                ? update.Standard.ToDictionary(entry => entry.Key, entry => entry.Value)
                : new Dictionary<string, string> { ["mode"] = "Standard" };
            party.CustomJson = "";
        }

        party.Version++;
    }

    public static void ApplyPartyPlayerUpdate(Model.Party party, Guid playerId, PartyPlayerUpdateData update)
    {
        for (int i = 0; i < party.Members.Length; i++)
        {
            Model.PartyMember member = party.Members[i];
            if (member.PlayerId != playerId)
            {
                continue;
            }

            string requestedTeam = string.IsNullOrEmpty(update.PreferredTeam) ? member.PreferredTeam : update.PreferredTeam;
            if (requestedTeam != member.PreferredTeam && party.QueuePool == "custom" && IsCustomTeamFull(party, requestedTeam))
            {
                requestedTeam = member.PreferredTeam;
            }

            party.Members[i] = member with
            {
                PreferredTeam = requestedTeam,
                PartyMemberVersion = ParseVersionOrDefault(update.Version, member.PartyMemberVersion),
                Region = update.Region
            };

            if (update.PreferredRegions.Count > 0)
            {
                party.PreferredGameServerZones = update.PreferredRegions.ToArray();
            }

            party.Version++;
            return;
        }
    }

    // custom lobbies are 3v3 + 2 observers; the client UI trusts the backend to block overfill
    private static bool IsCustomTeamFull(Model.Party party, string team)
    {
        int cap = team == "SPECTATOR" ? 2 : 3;
        return party.Members.Count(m => m.PreferredTeam == team) >= cap;
    }

    public static void ApplyReadyState(Model.Party party, Guid playerId, bool ready)
    {
        for (int i = 0; i < party.Members.Length; i++)
        {
            Model.PartyMember member = party.Members[i];
            if (member.PlayerId != playerId)
            {
                continue;
            }

            party.Members[i] = member with { IsReady = ready };
            party.Version++;
            return;
        }
    }

    private static async Task<bool> IsRankedModeUnlocked(Guid playerId)
    {
        Model.PlayerConfig? playerConfig = await Model.PlayerConfig.RetrieveFromDatabase(playerId);
        if (playerConfig?.UnlockAllPlayModes == true)
        {
            return true;
        }

        Model.PlayerMatchmakingData? matchmakingData = await Model.PlayerMatchmakingData.RetrieveFromDatabase(playerId);
        return matchmakingData?.CasualMatchesWon >= 15;
    }

    private static async Task<string> CreateInviteCode()
    {
        while (true)
        {
            string inviteCode = CreateRandomInviteCode();
            await using NpgsqlCommand cmd =
                PostgresDatabase.CreateCommand(
                    "SELECT 1 FROM parties WHERE upper(invite_code) = upper(@invite_code) LIMIT 1");
            cmd.Parameters.AddWithValue("invite_code", inviteCode);
            object? existing = await cmd.ExecuteScalarAsync();
            if (existing is null)
            {
                return inviteCode;
            }
        }
    }

    private static string CreateRandomInviteCode()
    {
        char[] code = new char[InviteCodeLength];
        for (int i = 0; i < code.Length; i++)
        {
            code[i] = InviteCodeChars[RandomNumberGenerator.GetInt32(InviteCodeChars.Length)];
        }

        return new string(code);
    }

    private static string StringOrDefault(string? value, string defaultValue)
    {
        return string.IsNullOrEmpty(value) ? defaultValue : value;
    }

    private static long ParseVersionOrDefault(string? value, long defaultValue)
    {
        return long.TryParse(value, out long parsed) ? parsed : defaultValue;
    }
}
