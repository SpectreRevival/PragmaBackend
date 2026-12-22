using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetDivisionByCrewIdV1Processor
{
    protected override Task<GetDivisionByCrewIdV1Response> Process(GetDivisionByCrewIdV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetDivisionByCrewIdV1Response());
    }
}
