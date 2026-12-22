using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetNoneCrewMatchesPlayedCountV1Processor
{
    protected override Task<GetNoneCrewMatchesPlayedCountV1Response> Process(GetNoneCrewMatchesPlayedCountV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetNoneCrewMatchesPlayedCountV1Response { Success = true, NoneCrewMatchesPlayedCount = 0, GamesRequiredToJoinCrewCount = 3 });
    }
}
