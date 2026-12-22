using System.Globalization;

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
            NextAutomationDate = NextAutomation(DateTime.UtcNow).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)
        };
    }

    // The recorded dates of the game are all a Tuesday at 09:00, so the automation is taken to run weekly then, in UTC.
    private static DateTime NextAutomation(DateTime now)
    {
        DateTime next = now.Date.AddDays(((int)DayOfWeek.Tuesday - (int)now.DayOfWeek + 7) % 7).AddHours(9);
        return next > now ? next : next.AddDays(7);
    }
}