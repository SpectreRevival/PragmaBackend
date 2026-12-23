using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewLegacyDataV1Processor
{
    protected override async Task<GetCrewLegacyDataV1Response> Process(GetCrewLegacyDataV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        Model.CrewData? crew = await Model.CrewData.Retrieve(connection, Guid.Parse(request.CrewId));
        Model.CrewLeagueInfo? league = crew?.LeagueId is Guid leagueId ? await Model.CrewLeagueInfo.Retrieve(connection, leagueId) : null;
        return new GetCrewLegacyDataV1Response
        {
            CrewLegacyData = crew?.ToLegacyPacket(league),
            NextAutomationDate = Model.CrewSchedule.NextAutomationDate(DateTimeOffset.UtcNow)
        };
    }
}
