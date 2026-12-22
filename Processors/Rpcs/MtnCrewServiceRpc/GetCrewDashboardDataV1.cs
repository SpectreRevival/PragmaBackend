using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewDashboardDataV1Processor
{
    protected override Task<GetCrewDashboardDataV1Response> Process(GetCrewDashboardDataV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewDashboardDataV1Response());
    }
}
