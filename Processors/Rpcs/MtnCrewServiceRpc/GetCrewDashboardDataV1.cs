using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewDashboardDataV1Processor
{
    protected override async Task<GetCrewDashboardDataV1Response> Process(GetCrewDashboardDataV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        GetCrewDashboardDataV1Response response = new() { NextAutomationDate = Model.CrewSchedule.NextAutomationDate(now) };
        Model.CrewData? crew = await CrewQueries.CrewOfPlayer(connection, context.PlayerId);
        if (crew == null)
        {
            return response;
        }
        Model.CrewDivisionInfo? division = await CrewQueries.Division(connection, crew);
        Model.PastCrew? previous = await Model.PastCrew.Retrieve(connection, new Model.PastCrewKey(crew.CrewId, Model.CrewSchedule.WeekStart(now).AddDays(-7)));
        // the points of each match are left empty until matches are recorded, and so are the counts that need them
        CrewDashboardData data = new()
        {
            CrewId = crew.CrewId.ToString(),
            CrewInfo = crew.ToCrewInfo().ToPacket(),
            DivsionInfo = division?.ToPacket(),
            DivisionRules = division?.Rules.ToPacket(),
            PerformanceData = new CrewPerformanceData
            {
                CurrentWeekData = new CrewWeekPerformanceData
                {
                    TotalPlayerPointScore = crew.CrewTotalScore - crew.WildcardPointsScore,
                    CrewRosterCount = (await CrewQueries.Roster(connection, crew.CrewId)).Count
                },
                PreviousWeekData = new CrewWeekPerformanceData
                {
                    TotalFilledPlayerPointSlotsCount = previous?.FilledPointSlotsCount ?? 0,
                    TotalPlayerPointScore = previous?.PlayerPointsScore ?? 0,
                    TotalCrewMatchesPlayedCount = previous?.MatchesPlayedCount ?? 0,
                    CrewRosterCount = previous?.RosterCount ?? 0
                }
            },
            CrewLocked = crew.CrewLocked,
            LeagueInfo = (await CrewQueries.League(connection, crew))?.ToPacket()
        };
        data.RankLeaderboardRecords.AddRange(await CrewQueries.RanksAround(connection, crew));
        response.CrewDashboardData = data;
        return response;
    }
}
