using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewByPlayerIdV1Processor
{
    protected override async Task<GetCrewByPlayerIdV1Response> Process(GetCrewByPlayerIdV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        Model.CrewData? crew = await CrewQueries.CrewOfPlayer(connection, Guid.Parse(request.PlayerId));
        if (crew == null)
        {
            // the value login data sends for a player without a crew
            return new GetCrewByPlayerIdV1Response { Success = true, NoCrew = -1 };
        }
        CrewData data = crew.ToPacket();
        data.Roster.AddRange((await CrewQueries.Roster(connection, crew.CrewId)).Select(player => player.PlayerId.ToString()));
        return new GetCrewByPlayerIdV1Response { Success = true, CrewEntry = data };
    }
}
