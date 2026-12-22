using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetDivisionRulesV1Processor
{
    protected override Task<GetDivisionRulesV1Response> Process(GetDivisionRulesV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetDivisionRulesV1Response());
    }
}
