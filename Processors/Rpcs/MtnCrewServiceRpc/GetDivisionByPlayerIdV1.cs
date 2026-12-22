using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetDivisionByPlayerIdV1Processor
{
    protected override Task<GetDivisionByPlayerIdV1Response> Process(GetDivisionByPlayerIdV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetDivisionByPlayerIdV1Response { Success = false });
    }
}
