using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewServiceStatusV1Processor
{
    protected override Task<GetCrewServiceStatusV1Response> Process(GetCrewServiceStatusV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewServiceStatusV1Response { CrewAutomationInProcess = false });
    }
}
