using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewByPlayerIdV1Processor
{
    protected override Task<GetCrewByPlayerIdV1Response> Process(GetCrewByPlayerIdV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewByPlayerIdV1Response());
    }
}
