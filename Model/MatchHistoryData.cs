using System.Text.Json;
using System.Text.Json.Nodes;

using Model.Persistence;

using Npgsql;

namespace Model;

/// <summary>
/// A match with its teams and their players, which are stored in tables of their own. The generated methods of the three
/// classes read and write one row, so the methods here read and write all of them. The game gets the match as JSON inside
/// a string, which is written here by hand.
/// </summary>
public sealed partial class MatchHistoryData : IInterchangeable<MatchHistoryData, Packets.MatchData>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>The teams of the match, in the order of their team number. They are stored in a table of their own.</summary>
    public MatchHistoryTeamData[] TeamData { get; private set; } = [];

    public void SetTeamData(MatchHistoryTeamData[] teams)
    {
        TeamData = teams;
    }

    /// <summary>The match with its teams and players, or null if there is no such match.</summary>
    public static async Task<MatchHistoryData?> RetrieveWithTeams(Guid matchId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        return await RetrieveWithTeams(connection, matchId);
    }

    public static async Task<MatchHistoryData?> RetrieveWithTeams(NpgsqlConnection connection, Guid matchId)
    {
        MatchHistoryData? match = await Retrieve(connection, matchId);
        if (match != null)
        {
            await LoadTeams(connection, [match]);
        }
        return match;
    }

    /// <summary>The matches of a player in a period of time, the latest first.</summary>
    public static async Task<MatchHistoryData[]> GetMatchesForPlayer(Guid playerId, int limit, DateTimeOffset begin, DateTimeOffset end)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        List<MatchHistoryData> matches = await RetrieveWhere(connection,
            "match_date BETWEEN $1 AND $2 AND match_id IN (SELECT match_id FROM match_history_player_data WHERE player_id = $3) ORDER BY match_date DESC LIMIT $4",
            begin, end, playerId, limit);
        await LoadTeams(connection, matches);
        return [.. matches];
    }

    /// <summary>The matches of a team in a period of time, the latest first. A match appears once, even if both of its teams have this id.</summary>
    public static async Task<MatchHistoryData[]> GetMatchesForTeam(Guid teamId, int limit, DateTimeOffset begin, DateTimeOffset end)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        List<MatchHistoryData> matches = await RetrieveWhere(connection,
            "match_date BETWEEN $1 AND $2 AND match_id IN (SELECT match_id FROM match_history_team_data WHERE team_id = $3) ORDER BY match_date DESC LIMIT $4",
            begin, end, teamId, limit);
        await LoadTeams(connection, matches);
        return [.. matches];
    }

    private static async Task LoadTeams(NpgsqlConnection connection, List<MatchHistoryData> matches)
    {
        if (matches.Count == 0)
        {
            return;
        }
        Guid[] matchIds = [.. matches.Select(match => match.MatchId)];
        ILookup<Guid, MatchHistoryTeamData> teams = (await MatchHistoryTeamData.RetrieveWhere(connection, "match_id = ANY($1) ORDER BY team_number ASC", matchIds))
            .ToLookup(team => team.MatchId);
        ILookup<(Guid MatchId, int TeamNumber), MatchHistoryPlayerData> players = (await MatchHistoryPlayerData.RetrieveWhere(connection, "match_id = ANY($1) ORDER BY team_number ASC, teammate_index ASC", matchIds))
            .ToLookup(player => (player.MatchId, player.TeamNumber));
        foreach (MatchHistoryData match in matches)
        {
            MatchHistoryTeamData[] matchTeams = [.. teams[match.MatchId]];
            foreach (MatchHistoryTeamData team in matchTeams)
            {
                team.SetPlayerData([.. players[(team.MatchId, team.TeamNumber)]]);
            }
            match.SetTeamData(matchTeams);
        }
    }

    /// <summary>The commands that write the players, the teams and the match, which the database runs as one.</summary>
    public IEnumerable<NpgsqlBatchCommand> CreateBatchSyncCommandWithTeams()
    {
        List<NpgsqlBatchCommand> commands = [];
        foreach (MatchHistoryTeamData team in TeamData)
        {
            foreach (MatchHistoryPlayerData player in team.PlayerData)
            {
                commands.AddRange(player.CreateBatchSyncCommand());
            }
            commands.AddRange(team.CreateBatchSyncCommand());
        }
        commands.AddRange(CreateBatchSyncCommand());
        return commands;
    }

    /// <summary>Writes the match, its teams and their players. Every row carries its own ids, so they have to be set.</summary>
    public async Task SaveWithTeams(NpgsqlConnection connection)
    {
        await using NpgsqlBatch batch = new(connection);
        foreach (NpgsqlBatchCommand command in CreateBatchSyncCommandWithTeams())
        {
            batch.BatchCommands.Add(command);
        }
        await batch.ExecuteNonQueryAsync();
    }

    // What the game gets. The properties are in the order of the JSON that was recorded, which is not the order of the
    // columns, and the names are the camel case ones of the properties.

    private sealed record MatchJson(
        Guid MatchId, DateTimeOffset MatchDate, string QueueName, string QueueGameMode, string QueueGameMap, bool OvertimeEnabled,
        string Region, bool IsRanked, bool IsAbandonedMatch, Guid[] AbandonedPlayerIds, int SurrenderedTeam, TeamJson[] TeamData);

    private sealed record TeamJson(
        Guid MatchId, int TeamNumber, int RoundsPlayed, int RoundsWon, int XpPerRound, int XpPerRoundWon, int XpGained, Guid TeamId,
        int CurrentRankId, int PreviousRankId, int CurrentRankedRating, int PreviousRankedRating, int RankedRatingDelta,
        string[] MatchPlacementData, int NumRankedMatches, int FansPerRound, int FansPerRoundWon, int FansGained, PlayerJson[] PlayerData,
        bool UsedTeamRank, bool IsFullTeamInParty);

    // The game wants the sponsor in selectedSponsor, so sponsorGameId is always null, and the sponsor has to come last.
    private sealed record PlayerJson(
        Guid PlayerId, Guid MatchId, int TeamNumber, string NativePlatformId, string SavedPlayerName, string SelectedBannerCatalogId,
        string SavedSponsorName, string? SponsorGameId, bool IsAnonymousPlayer, bool HasCrewScoreEarned, int TeammateIndex, int NumKills,
        int NumAssists, int NumDeaths, int TotalDamageDone, int CurrentRankId, int PreviousRankId, int CurrentRankedRating,
        int PreviousRankedRating, int RankedRatingDelta, int CrewScore, Guid CrewId, Guid DivisionId, int DivisionType,
        string[] MatchPlacementData, int NumRankedMatches, SponsorJson? SelectedSponsor);

    private sealed record SponsorJson(string TagName);

    public Packets.MatchData ToPacket()
    {
        MatchJson json = new(MatchId, MatchDate, QueueName, QueueGameMode, QueueGameMap, OvertimeEnabled, Region, IsRanked, IsAbandonedMatch,
            AbandonedPlayerIds, SurrenderedTeam,
            [.. TeamData.Select(team => new TeamJson(team.MatchId, team.TeamNumber, team.RoundsPlayed, team.RoundsWon, team.XpPerRound, team.XpPerRoundWon,
                team.XpGained, team.TeamId, team.CurrentRankId, team.PreviousRankId, team.CurrentRankedRating, team.PreviousRankedRating,
                team.RankedRatingDelta, team.MatchPlacementData, team.NumRankedMatches, team.FansPerRound, team.FansPerRoundWon, team.FansGained,
                [.. team.PlayerData.Select(player => new PlayerJson(player.PlayerId, player.MatchId, player.TeamNumber, player.NativePlatformId,
                    player.SavedPlayerName, player.SelectedBannerCatalogId, player.SavedSponsorName, null, player.IsAnonymousPlayer,
                    player.HasCrewScoreEarned, player.TeammateIndex, player.NumKills, player.NumAssists, player.NumDeaths, player.TotalDamageDone,
                    player.CurrentRankId, player.PreviousRankId, player.CurrentRankedRating, player.PreviousRankedRating, player.RankedRatingDelta,
                    player.CrewScore, player.CrewId, player.DivisionId, (int)player.DivisionType, player.MatchPlacementData, player.NumRankedMatches,
                    new SponsorJson(player.SponsorGameId)))],
                team.UsedTeamRank, team.IsFullTeamInParty))]);
        // The game has always been sent the JSON after it was parsed and written again, which escapes the + of the time
        // zone of the date as \u002B. Writing the date directly would leave it.
        string text = JsonSerializer.Serialize(json, JsonOptions);
        return new Packets.MatchData
        {
            MatchId = MatchId.ToString(),
            MatchDate = MatchDate.ToUnixTimeMilliseconds().ToString(),
            MatchData_ = JsonNode.Parse(text)!.ToJsonString()
        };
    }

    public static MatchHistoryData FromPacket(Packets.MatchData packet)
    {
        MatchJson json = JsonSerializer.Deserialize<MatchJson>(packet.MatchData_, JsonOptions) ?? throw new InvalidOperationException("Failed to deserialize MatchHistoryData from packet.");
        MatchHistoryData match = new()
        {
            MatchId = json.MatchId,
            MatchDate = json.MatchDate,
            QueueName = json.QueueName,
            QueueGameMode = json.QueueGameMode,
            QueueGameMap = json.QueueGameMap,
            OvertimeEnabled = json.OvertimeEnabled,
            Region = json.Region,
            IsRanked = json.IsRanked,
            IsAbandonedMatch = json.IsAbandonedMatch,
            AbandonedPlayerIds = json.AbandonedPlayerIds,
            SurrenderedTeam = json.SurrenderedTeam
        };
        match.SetTeamData([.. json.TeamData.Select(ToTeam)]);
        return match;
    }

    private static MatchHistoryTeamData ToTeam(TeamJson json)
    {
        MatchHistoryTeamData team = new()
        {
            MatchId = json.MatchId,
            TeamNumber = json.TeamNumber,
            RoundsPlayed = json.RoundsPlayed,
            RoundsWon = json.RoundsWon,
            XpPerRound = json.XpPerRound,
            XpPerRoundWon = json.XpPerRoundWon,
            TeamId = json.TeamId,
            CurrentRankId = json.CurrentRankId,
            PreviousRankId = json.PreviousRankId,
            CurrentRankedRating = json.CurrentRankedRating,
            PreviousRankedRating = json.PreviousRankedRating,
            RankedRatingDelta = json.RankedRatingDelta,
            MatchPlacementData = json.MatchPlacementData,
            NumRankedMatches = json.NumRankedMatches,
            FansPerRound = json.FansPerRound,
            FansPerRoundWon = json.FansPerRoundWon,
            UsedTeamRank = json.UsedTeamRank,
            IsFullTeamInParty = json.IsFullTeamInParty
        };
        team.SetPlayerData([.. json.PlayerData.Select(ToPlayer)]);
        return team;
    }

    private static MatchHistoryPlayerData ToPlayer(PlayerJson json)
    {
        return new MatchHistoryPlayerData
        {
            MatchId = json.MatchId,
            TeamNumber = json.TeamNumber,
            PlayerId = json.PlayerId,
            NativePlatformId = json.NativePlatformId,
            SavedPlayerName = json.SavedPlayerName,
            SelectedBannerCatalogId = json.SelectedBannerCatalogId,
            SavedSponsorName = json.SavedSponsorName,
            SponsorGameId = json.SelectedSponsor?.TagName ?? throw new InvalidDataException("a player of the match has no selectedSponsor"),
            IsAnonymousPlayer = json.IsAnonymousPlayer,
            HasCrewScoreEarned = json.HasCrewScoreEarned,
            TeammateIndex = json.TeammateIndex,
            NumKills = json.NumKills,
            NumAssists = json.NumAssists,
            NumDeaths = json.NumDeaths,
            TotalDamageDone = json.TotalDamageDone,
            CurrentRankId = json.CurrentRankId,
            PreviousRankId = json.PreviousRankId,
            CurrentRankedRating = json.CurrentRankedRating,
            PreviousRankedRating = json.PreviousRankedRating,
            RankedRatingDelta = json.RankedRatingDelta,
            CrewScore = json.CrewScore,
            CrewId = json.CrewId,
            DivisionId = json.DivisionId,
            DivisionType = (CrewDivisionType)json.DivisionType,
            MatchPlacementData = json.MatchPlacementData,
            NumRankedMatches = json.NumRankedMatches
        };
    }
}