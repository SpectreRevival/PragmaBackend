using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewV1Processor
{
    protected override Task<GetCrewV1Response> Process(GetCrewV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewV1Response());
    }
}
