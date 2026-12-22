using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewLobbyDataV1Processor
{
    protected override Task<GetCrewLobbyDataV1Response> Process(GetCrewLobbyDataV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetCrewLobbyDataV1Response { NextAutomationDate = "2025-03-04T09:00" });
    }
}
