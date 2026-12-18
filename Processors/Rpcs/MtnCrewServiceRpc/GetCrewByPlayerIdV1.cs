using Google.Protobuf.WellKnownTypes;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewByPlayerIdV1Processor
{
    protected override Task<Empty> Process(Empty request, RpcContext context)
    {
        return Task.FromResult(new Empty());
    }
}
