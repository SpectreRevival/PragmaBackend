using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class CanJoinCrewV1Processor
{
    protected override Task<CanJoinCrewV1Response> Process(CanJoinCrewV1Request request, RpcContext context)
    {
        return Task.FromResult(new CanJoinCrewV1Response());
    }
}
