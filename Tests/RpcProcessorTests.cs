using Google.Protobuf;

using Processors;
using Processors.Rpcs;

using Tests.Generated;
using Tests.Rpcs.TestRpc;

namespace Tests;

/// <summary>Tests what every generated processor does around Process, using the one in Rpcs/TestRpc.</summary>
[TestClass]
public class RpcProcessorTests
{
    private sealed record Session(Guid PlayerId, bool IsPartnerSession = false) : IRpcSession;

    private static readonly SaveEverythingV1Processor Processor = new(new SpectreRpcType("PartyRpc.CreateV1Request"));
    private static readonly JsonFormatter Formatter = new(JsonFormatter.Settings.Default);

    private static Everything CreateRow(string note)
    {
        Part part = new() { PartId = Guid.NewGuid(), Details = [] };
        return new Everything
        {
            Id = Guid.NewGuid(),
            BigNumber = 1,
            NumberAsDouble = 2,
            CreatedAt = DateTimeOffset.UnixEpoch,
            Tags = [],
            FriendIds = [],
            Stats = [],
            MainPart = part,
            Parts = [],
            Mood = Mood.Calm,
            OtherMood = Mood.Calm,
            Settings = part,
            Viewed = false,
            Note = note,
            Small = 3,
            Enabled = true,
            Bought = false,
            Secret = ""
        };
    }

    [TestMethod]
    public async Task ConvertsTheRequestAndResponse()
    {
        Guid sender = Guid.NewGuid();
        Everything row = CreateRow("hello");
        RpcResult result = await Processor.Run(Formatter.Format(row.ToPacket()), new Session(sender));

        Everything response = Everything.FromPacket(JsonParser.Default.Parse<TestPackets.Everything>(result.Response));
        Assert.AreEqual(row.Id, response.Id);
        Assert.AreEqual($"saved by {sender}", response.Note);
    }

    [TestMethod]
    public async Task CommitsWhatProcessWrote()
    {
        Everything row = CreateRow("hello");
        await Processor.Run(Formatter.Format(row.ToPacket()), new Session(Guid.NewGuid()));
        Assert.IsNotNull(await Everything.Retrieve(row.Id));
    }

    [TestMethod]
    public async Task RollsBackWhenProcessFails()
    {
        Everything row = CreateRow("fail after saving");
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Processor.Run(Formatter.Format(row.ToPacket()), new Session(Guid.NewGuid())));
        Assert.IsNull(await Everything.Retrieve(row.Id));
    }

    [TestMethod]
    public async Task ReturnsNotificationsForEveryone()
    {
        Guid sender = Guid.NewGuid();
        RpcResult result = await Processor.Run(Formatter.Format(CreateRow("hello").ToPacket()), new Session(sender));

        CollectionAssert.AreEqual(new[] { sender, SaveEverythingV1Processor.OtherPlayer }, result.Notifications.Select(n => n.Player).ToArray());
        Assert.AreEqual("PartyRpc.PartyDetailsV1Notification", result.Notifications[0].Notification.GetRpcType().ToString());
        StringAssert.Contains(result.Notifications[1].Notification.GetData(), "to someone else");
    }

    [TestMethod]
    public async Task OnlyTheContextConnectionCanBeOpenedInsideARequest()
    {
        static async Task InsideARequest()
        {
            Model.Persistence.PostgresDatabase.UseOnlyTheConnectionOf("TestProcessor");
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await Model.Persistence.PostgresDatabase.OpenConnectionAsync());
            await using Npgsql.NpgsqlConnection own = await Model.Persistence.PostgresDatabase.OpenOwnConnectionAsync();
        }

        await InsideARequest();
        // the limit ends with the call that set it
        await using Npgsql.NpgsqlConnection afterwards = await Model.Persistence.PostgresDatabase.OpenConnectionAsync();
    }
}