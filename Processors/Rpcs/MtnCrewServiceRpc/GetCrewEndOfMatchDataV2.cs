using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewEndOfMatchDataV2Processor
{
    protected override async Task<GetCrewEndOfMatchDataV2Response> Process(GetCrewEndOfMatchDataV2Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        GetCrewEndOfMatchDataV2Response response = new() { NextAutomationDate = Model.CrewSchedule.NextAutomationDate(now) };
        await AddPlayers(connection, request, response);

        Model.CrewData? crew = await CrewQueries.CrewOfPlayer(connection, context.PlayerId);
        if (crew == null)
        {
            Model.ProfileData profile = await Model.ProfileData.Retrieve(connection, context.PlayerId)
                ?? throw new InvalidOperationException($"player {context.PlayerId} has no profile");
            int required = Model.ProfileData.GamesRequiredToJoinCrew;
            response.CrewUnlockData = new CrewUnlockData
            {
                TotalMatchesPlayed = Math.Clamp(required - profile.GamesRemainingUntilCrewJoin, 0, required),
                GamesRequirementCount = required
            };
            return response;
        }
        Model.CrewDivisionInfo? division = await CrewQueries.Division(connection, crew);
        // the points of the match are left empty until matches are recorded
        CrewEndOfMatchData data = new()
        {
            CrewId = crew.CrewId.ToString(),
            DivisionInfo = division?.ToPacket(),
            DivisionRules = division?.Rules.ToPacket(),
            LeagueInfo = (await CrewQueries.League(connection, crew))?.ToPacket(),
            LastUpdated = now.ToUnixTimeMilliseconds()
        };
        data.RankLeaderboardRecords.AddRange(await CrewQueries.RanksAround(connection, crew));
        response.CrewEndOfMatchData = data;
        return response;
    }

    // The crews of the players of the match, and their divisions
    private static async Task AddPlayers(NpgsqlConnection connection, GetCrewEndOfMatchDataV2Request request, GetCrewEndOfMatchDataV2Response response)
    {
        HashSet<Guid> crewIds = [];
        HashSet<Guid> divisionIds = [];
        foreach (Guid playerId in request.PlayerIds.Select(Guid.Parse).Distinct())
        {
            Model.CrewPlayer? player = await Model.CrewPlayer.Retrieve(connection, playerId);
            Model.CrewData? crew = player == null ? null : await Model.CrewData.Retrieve(connection, player.CrewId);
            if (player == null || crew == null)
            {
                continue;
            }
            response.CrewEntries.Add(new CrewPlayerLookup
            {
                PlayerId = playerId.ToString(),
                CrewPlayerEntry = new CrewPlayer
                {
                    CrewId = crew.CrewId.ToString(),
                    DivisionId = crew.DivisionId?.ToString() ?? "",
                    PlayerCrewScore = (int)player.WeeklyPoints
                }
            });
            if (crewIds.Add(crew.CrewId))
            {
                response.CrewInfoLookup.Add(new CrewInfoLookup { CrewId = crew.CrewId.ToString(), CrewInfoEntry = crew.ToCrewInfo().ToPacket() });
            }
            Model.CrewDivisionInfo? division = await CrewQueries.Division(connection, crew);
            if (division != null && divisionIds.Add(division.DivisionId))
            {
                response.DivisionInfoLookup.Add(new CrewDivisionLookup { DivisionId = division.DivisionId.ToString(), DivisionEntry = division.ToPacket() });
            }
        }
    }
}
