using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

// What several of the crew RPCs read
internal static class CrewQueries
{
    // The lobby and the dashboard show this many crews around the own one
    private const int RankWindow = 5;

    /// <summary>The crew of a player, or null if the player is in none.</summary>
    public static async Task<Model.CrewData?> CrewOfPlayer(NpgsqlConnection connection, Guid playerId)
    {
        Model.CrewPlayer? player = await Model.CrewPlayer.Retrieve(connection, playerId);
        return player == null ? null : await Model.CrewData.Retrieve(connection, player.CrewId);
    }

    public static async Task<List<Model.CrewPlayer>> Roster(NpgsqlConnection connection, Guid crewId)
    {
        return await Model.CrewPlayer.RetrieveWhere(connection, "crew_id = $1 ORDER BY player_id", crewId);
    }

    public static async Task<Model.CrewDivisionInfo?> Division(NpgsqlConnection connection, Model.CrewData? crew)
    {
        return crew?.DivisionId is Guid divisionId ? await Model.CrewDivisionInfo.Retrieve(connection, divisionId) : null;
    }

    public static async Task<Model.CrewLeagueInfo?> League(NpgsqlConnection connection, Model.CrewData? crew)
    {
        return crew?.LeagueId is Guid leagueId ? await Model.CrewLeagueInfo.Retrieve(connection, leagueId) : null;
    }

    /// <summary>The crews of a division this week, the first rank first.</summary>
    public static async Task<List<Model.CrewData>> Ranking(NpgsqlConnection connection, Guid divisionId)
    {
        return await Model.CrewData.RetrieveWhere(connection, "division_id = $1 ORDER BY crew_total_score DESC, crew_id", divisionId);
    }

    /// <summary>The ranks around the one of the crew, or none if the crew has no division.</summary>
    public static async Task<IEnumerable<CrewRankLeaderboardRow>> RanksAround(NpgsqlConnection connection, Model.CrewData crew)
    {
        if (crew.DivisionId is not Guid divisionId)
        {
            return [];
        }
        List<Model.CrewData> ranking = await Ranking(connection, divisionId);
        int own = ranking.FindIndex(other => other.CrewId == crew.CrewId);
        int first = Math.Clamp(own - (RankWindow / 2), 0, Math.Max(0, ranking.Count - RankWindow));
        return ranking.Select((other, index) => new CrewRankLeaderboardRow
        {
            Rank = index + 1,
            CrewId = other.CrewId.ToString(),
            WeeklyPoints = other.CrewTotalScore
        }).Skip(first).Take(RankWindow);
    }
}
