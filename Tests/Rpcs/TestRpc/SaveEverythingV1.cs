using Processors.Rpcs;
using Tests.Generated;

namespace Tests.Rpcs.TestRpc;

/// <summary>Saves the row it receives, tells both players, and fails afterwards when asked to.</summary>
public sealed partial class SaveEverythingV1Processor
{
    public static readonly Guid OtherPlayer = Guid.Parse("dddddddd-0000-4000-8000-000000000001");

    protected override async Task<Everything> Process(Everything request, RpcContext context)
    {
        await request.Insert(await context.Database());
        context.Notify(context.PlayerId, "PartyRpc.PartyDetailsV1Notification", new TestPackets.Part { PartId = "to the sender" });
        context.Notify(OtherPlayer, "PartyRpc.PartyDetailsV1Notification", new TestPackets.Part { PartId = "to someone else" });
        if (request.Note == "fail after saving")
        {
            throw new InvalidOperationException("failed on purpose");
        }
        request.Note = "saved by " + context.PlayerId;
        return request;
    }
}
