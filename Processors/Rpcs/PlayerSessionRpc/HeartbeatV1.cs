using Google.Protobuf.WellKnownTypes;

namespace Processors.Rpcs.PlayerSessionRpc;

public sealed partial class HeartbeatV1Processor
{
    protected override Task<Empty> Process(Empty request, RpcContext context)
    {
        return Task.FromResult(new Empty());
    }
}
