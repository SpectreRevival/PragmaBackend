using Google.Protobuf.WellKnownTypes;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewDashboardDataV1Processor
{
    protected override Task<Empty> Process(Empty request, RpcContext context)
    {
        return Task.FromResult(new Empty());
    }
}