using Model.Persistence;

using Npgsql;

using Packets;

using Processors.Sessions;

using Serilog;

namespace Processors.Parties;

/// <summary>
/// Who is in which party. A player is in one party at most: the party's members and player_party say the same, and
/// are changed together, in one transaction, under the party's row lock.
/// </summary>
public static class PartyMembership
{
    private const string DefaultPartyExtVersion = "173322";
    private const string DefaultLobbyMode = "standard_casual";
    private const string DefaultCrossplayPlatform = "CROSS_PLAY_PLATFORM_PC";
    private const string FallbackPreferredZone = "uscentral-1";

    /// <summary>The game server zone of a party the game sent none for: DEFAULT_GAME_SERVER_ZONE, or uscentral-1.</summary>
    private static string DefaultPreferredZone =>
        PostgresDatabase.Get().GetConfiguration()["DEFAULT_GAME_SERVER_ZONE"] is string zone && zone.Length > 0 ? zone : FallbackPreferredZone;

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

    /// <summary>Requests that change a party come from its members, or from our game servers.</summary>
    public static void EnsureMember(Model.Party party, SpectreWebsocket connection)
    {
        if (!connection.IsPartnerSession && !Array.Exists(party.Members, m => m.PlayerId == connection.PlayerId))
        {
            throw new InvalidDataException($"Player {connection.PlayerId} is not in party {party.PartyId}");
        }
    }

    public static async Task<Model.Party> CreateParty(CreatePartyRequest request, Guid playerId)
    {
        await LeaveCurrentParty(playerId);

        CreateRequest createRequest = request.CreateRequestExt ?? new CreateRequest();
        JoinRequest joinRequest = request.PlayerJoinRequestExt ?? new JoinRequest();
        string extVersion = string.IsNullOrEmpty(createRequest.Version) ? DefaultPartyExtVersion : createRequest.Version;
        Model.Party party = new()
        {
            PartyId = Guid.NewGuid(),
            Members = [],
            InviteCode = await PartyInvites.CreateInviteCode(),
            QueuePool = "",
            LobbyMode = string.IsNullOrEmpty(createRequest.LobbyMode) ? DefaultLobbyMode : createRequest.LobbyMode,
            ChatId = "",
            UseTeamMmr = createRequest.UseTeamMmr,
            Version = 0,
            PartyExtVersion = extVersion,
            Region = createRequest.Region,
            Tag = createRequest.Tag,
            Profile = createRequest.Profile,
            HasAcceptableRegion = true,
            PreferredGameServerZones = request.PreferredGameServerZones.Count > 0 ? [.. request.PreferredGameServerZones] : [DefaultPreferredZone],
            Standard = createRequest.Standard.Count > 0
                ? createRequest.Standard.ToDictionary(entry => entry.Key, entry => entry.Value)
                : Model.Party.StandardModeDefault(),
            CustomJson = "",
            CrossplayPlatform = string.IsNullOrEmpty(createRequest.CrossPlayPreference?.Platform) ? DefaultCrossplayPlatform : createRequest.CrossPlayPreference.Platform
        };
        // the first member makes it version 1
        party.AddMember(CreateMember(party, playerId, joinRequest, isLeader: true, await IsRankedModeUnlocked(playerId)));

        await PartyStore.InTransaction(async connection =>
        {
            await party.Insert(connection);
            // fails if the player joined another party in the meantime, which rolls the new party back
            await new Model.PlayerParty { PlayerId = playerId, PartyId = party.PartyId }.Insert(connection);
            return true;
        });
        return party;
    }

    public static async Task<Model.Party> JoinPartyById(Guid partyId, Guid joinerId, JoinRequest joinExt)
    {
        await LeaveCurrentParty(joinerId, partyId);
        bool rankedModeUnlocked = await IsRankedModeUnlocked(joinerId);

        return await PartyStore.InTransaction(async connection =>
        {
            Model.Party party = await PartyStore.LoadLockedOrThrow(connection, partyId);
            if (Array.Exists(party.Members, m => m.PlayerId == joinerId))
            {
                return party;
            }

            party.AddMember(CreateMember(party, joinerId, joinExt, isLeader: false, rankedModeUnlocked));
            await party.Update(connection);
            // fails if the player joined another party in the meantime, which rolls this join back
            await new Model.PlayerParty { PlayerId = joinerId, PartyId = partyId }.Insert(connection);
            return party;
        });
    }

    /// <summary>Takes the player out of the party they are in, unless it is exceptPartyId.</summary>
    public static async Task LeaveCurrentParty(Guid playerId, Guid? exceptPartyId = null)
    {
        Guid? partyId = await PartyStore.FindPartyOf(playerId);
        Log.Information("PARTYDIAG: LeaveCurrentParty player {PlayerId}, except {Except}, in party {PartyId}", playerId, exceptPartyId, partyId);
        if (partyId is Guid current && current != exceptPartyId)
        {
            await RemoveFromParty(playerId, current);
        }
    }

    /// <summary>
    /// Takes the player out of this party. The party is deleted with its last member; if the leader leaves, the next
    /// member leads. allowed runs on the locked party first and throws to refuse, such as a kick by someone who is not
    /// the leader. Returns false if the player was not in it.
    /// </summary>
    public static async Task<bool> RemoveFromParty(Guid playerId, Guid partyId, Action<Model.Party>? allowed = null)
    {
        // Remaining is null if the party was deleted
        (bool Removed, Model.Party? Remaining) result = await PartyStore.InTransaction<(bool, Model.Party?)>(async connection =>
        {
            Model.Party? party = await Model.Party.RetrieveForUpdate(connection, partyId);
            if (party is null)
            {
                return (false, null);
            }
            allowed?.Invoke(party);
            if (!party.RemoveMember(playerId))
            {
                return (false, null);
            }

            if (party.Members.Length == 0)
            {
                Log.Information("PARTYDIAG: DELETING party {PartyId} (last member {PlayerId} left)", partyId, playerId);
                // the player_party rows go with it
                await Model.Party.Delete(connection, partyId);
                return (true, null);
            }
            await party.Update(connection);
            await Model.PlayerParty.Delete(connection, playerId);
            return (true, party);
        });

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

    private static Model.PartyMember CreateMember(Model.Party party, Guid playerId, JoinRequest joinRequest, bool isLeader, bool rankedModeUnlocked)
    {
        return new Model.PartyMember
        {
            PlayerId = playerId,
            IsReady = false,
            IsLeader = isLeader,
            // whoever creates the party gets the first open team, as before; a joining player may ask for one
            PreferredTeam = (isLeader ? null : Model.PartyTeams.Parse(joinRequest.PreferredTeam)) ?? party.NextOpenTeam(),
            RankedModeUnlocked = rankedModeUnlocked,
            PartyMemberVersion = long.TryParse(joinRequest.Version, out long version) ? version
                : long.TryParse(party.PartyExtVersion, out long partyVersion) ? partyVersion : 0,
            Region = joinRequest.Region
        };
    }

    private static async Task<bool> IsRankedModeUnlocked(Guid playerId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Model.PlayerConfig? playerConfig = await Model.PlayerConfig.Retrieve(connection, playerId);
        if (playerConfig?.UnlockAllPlayModes == true)
        {
            return true;
        }
        Model.PlayerMatchmakingData? matchmakingData = await Model.PlayerMatchmakingData.Retrieve(connection, playerId);
        return matchmakingData?.CasualMatchesWon >= 15;
    }
}