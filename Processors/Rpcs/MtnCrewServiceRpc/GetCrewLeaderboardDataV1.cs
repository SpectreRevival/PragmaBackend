using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewLeaderboardDataV1Processor
{
    protected override Task<GetCrewLeaderboardDataV1Response> Process(GetCrewLeaderboardDataV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewLeaderboardDataV1Response());
    }
}
