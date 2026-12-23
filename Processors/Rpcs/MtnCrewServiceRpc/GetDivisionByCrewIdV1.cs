using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetDivisionByCrewIdV1Processor
{
    protected override async Task<GetDivisionByCrewIdV1Response> Process(GetDivisionByCrewIdV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        Model.CrewData? crew = await Model.CrewData.Retrieve(connection, Guid.Parse(request.CrewId));
        Model.CrewDivisionInfo? division = await CrewQueries.Division(connection, crew);
        return new GetDivisionByCrewIdV1Response { Success = division != null, DivisionData = division?.ToPacket() };
    }
}
