using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewRosterV2Processor
{
    protected override Task<GetCrewRosterV2Response> Process(GetCrewRosterV2Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewRosterV2Response());
    }
}
