using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetDivisionRulesV1Processor
{
    protected override async Task<GetDivisionRulesV1Response> Process(GetDivisionRulesV1Request request, RpcContext context)
    {
        Model.CrewDivisionInfo? division = await Model.CrewDivisionInfo.Retrieve(await context.Database(), Guid.Parse(request.DivisionId));
        return new GetDivisionRulesV1Response { Success = division != null, DivisionRules = division?.Rules.ToPacket() };
    }
}
