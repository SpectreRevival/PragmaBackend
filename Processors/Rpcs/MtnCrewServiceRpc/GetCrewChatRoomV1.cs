using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewChatRoomV1Processor
{
    protected override Task<GetChatRoomV1Response> Process(GetChatRoomV1Request request, RpcContext context)
    {
        // crews have no chat rooms yet
        return Task.FromResult(new GetChatRoomV1Response { Success = false, ChatRoomId = "", ChatRoomToken = "" });
    }
}
