using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetDivisionByPlayerIdV1Processor
{
    protected override async Task<GetDivisionByPlayerIdV1Response> Process(GetDivisionByPlayerIdV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        Model.CrewData? crew = await CrewQueries.CrewOfPlayer(connection, Guid.Parse(request.PlayerId));
        Model.CrewDivisionInfo? division = await CrewQueries.Division(connection, crew);
        return new GetDivisionByPlayerIdV1Response { Success = division != null, DivisionData = division?.ToPacket() };
    }
}
