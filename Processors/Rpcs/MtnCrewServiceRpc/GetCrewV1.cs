using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewV1Processor
{
    protected override async Task<GetCrewV1Response> Process(GetCrewV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        Model.CrewData? crew = await Model.CrewData.Retrieve(connection, Guid.Parse(request.CrewId));
        if (crew == null)
        {
            return new GetCrewV1Response { Success = false };
        }
        CrewData data = crew.ToPacket();
        data.Roster.AddRange((await CrewQueries.Roster(connection, crew.CrewId)).Select(player => player.PlayerId.ToString()));
        return new GetCrewV1Response { Success = true, CrewData = data };
    }
}
