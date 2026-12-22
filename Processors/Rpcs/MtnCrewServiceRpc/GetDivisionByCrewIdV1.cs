using Google.Protobuf.WellKnownTypes;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetDivisionByCrewIdV1Processor
{
    protected override Task<Empty> Process(Empty request, RpcContext context)
    {
        return Task.FromResult(new Empty());
    }
}