using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewEndOfMatchDataV2Processor
{
    protected override Task<GetCrewEndOfMatchDataV2Response> Process(GetCrewEndOfMatchDataV2Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewEndOfMatchDataV2Response());
    }
}
