using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewLeaderboardDataV1Processor
{
    private const int DefaultLimit = 20;

    protected override async Task<GetCrewLeaderboardDataV1Response> Process(GetCrewLeaderboardDataV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        GetCrewLeaderboardDataV1Response response = new() { NextAutomationDate = Model.CrewSchedule.NextAutomationDate(now) };
        Model.CrewData? crew = await Model.CrewData.Retrieve(connection, Guid.Parse(request.CrewId));
        if (crew == null)
        {
            return response;
        }

        // the division of the week that is asked for, and its crews with the first rank first
        Guid divisionId;
        List<CrewLeaderboardRow> rows;
        if (request.LeaderboardWeekOffset <= 0)
        {
            if (crew.DivisionId is not Guid current)
            {
                return response;
            }
            divisionId = current;
            rows = [.. (await CrewQueries.Ranking(connection, divisionId)).Select(other => Row(other.CrewId, other.CrewTotalScore, other.LifetimeScore))];
        }
        else
        {
            DateTimeOffset week = Model.CrewSchedule.WeekStart(now).AddDays(-7 * request.LeaderboardWeekOffset);
            Model.PastCrew? own = await Model.PastCrew.Retrieve(connection, new Model.PastCrewKey(crew.CrewId, week));
            if (own == null)
            {
                return response;
            }
            divisionId = own.DivisionId;
            List<Model.PastCrew> others = await Model.PastCrew.RetrieveWhere(connection,
                "division_id = $1 AND week_start = $2 ORDER BY player_points_score + wildcard_points_score DESC, crew_id", divisionId, week);
            rows = [.. others.Select(other => Row(other.CrewId, other.PlayerPointsScore + other.WildcardPointsScore, other.LifetimeScore))];
        }
        for (int index = 0; index < rows.Count; index++)
        {
            rows[index].WeeklyRank = index + 1;
        }

        CrewLeaderboardData data = new()
        {
            DivsionInfo = (await Model.CrewDivisionInfo.Retrieve(connection, divisionId))?.ToPacket(),
            LeagueInfo = (await CrewQueries.League(connection, crew))?.ToPacket(),
            CrewLeaderboardData_ = rows.Find(row => row.CrewId == crew.CrewId.ToString())
        };
        data.LeaderboardData.AddRange(rows.Take(request.Limit > 0 ? request.Limit : DefaultLimit));
        response.CrewLeaderboardData = data;
        return response;
    }

    private static CrewLeaderboardRow Row(Guid crewId, long weeklyPoints, long lifetimePoints)
    {
        return new CrewLeaderboardRow { CrewId = crewId.ToString(), WeeklyPoints = weeklyPoints, LifetimePoints = lifetimePoints };
    }
}
