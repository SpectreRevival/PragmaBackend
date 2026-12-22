using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewChatRoomV1Processor
{
    protected override Task<GetChatRoomV1Response> Process(GetChatRoomV1Request request, RpcContext context)
    {
        return Task.FromResult(new GetChatRoomV1Response());
    }
}
