using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewLobbyDataV1Processor
{
    protected override async Task<GetCrewLobbyDataV1Response> Process(GetCrewLobbyDataV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        GetCrewLobbyDataV1Response response = new() { NextAutomationDate = Model.CrewSchedule.NextAutomationDate(DateTimeOffset.UtcNow) };
        Model.CrewData? crew = await CrewQueries.CrewOfPlayer(connection, context.PlayerId);
        if (crew == null)
        {
            return response;
        }
        Model.CrewDivisionInfo? division = await CrewQueries.Division(connection, crew);
        // the points of each match are left empty until matches are recorded
        CrewLobbyData data = new()
        {
            CrewId = crew.CrewId.ToString(),
            DivisionInfo = division?.ToPacket(),
            DivisionRules = division?.Rules.ToPacket()
        };
        data.RankLeaderboardRecords.AddRange(await CrewQueries.RanksAround(connection, crew));
        response.CrewLobbyData = data;
        return response;
    }
}
