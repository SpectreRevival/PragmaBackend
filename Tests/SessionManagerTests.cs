using Processors;
using Processors.Sessions;

namespace Tests;

[TestClass]
public class SessionManagerTests
{
    private sealed class FakeConnection(Guid playerId, params string[] services) : ISessionConnection
    {
        public Guid PlayerId { get; } = playerId;
        public Guid ConnectionId { get; } = Guid.NewGuid();
        public List<string> Received { get; } = [];

        public bool Handles(string service)
        {
            return services.Contains(service);
        }

        public bool TrySendNotification(SpectreRpcType type, string payload)
        {
            Received.Add(type.ToString());
            return true;
        }
    }

    [TestMethod]
    public async Task NotificationsGoToTheConnectionOfTheirService()
    {
        Guid player = Guid.NewGuid();
        FakeConnection game = new(player, "PartyRpc");
        FakeConnection social = new(player, "FriendRpc");
        SessionManager.Register(game);
        SessionManager.Register(social);
        try
        {
            Assert.IsTrue(await SessionManager.SendToPlayerAsync(player, new SpectreRpcType("PartyRpc.PartyDetailsV1Notification"), "{}"));
            Assert.IsTrue(await SessionManager.SendToPlayerAsync(player, new SpectreRpcType("FriendRpc.PresenceUpdateV1Notification"), "{}"));
            // neither connection sent a request of this service yet, so both get it
            Assert.IsTrue(await SessionManager.SendToPlayerAsync(player, new SpectreRpcType("GameInstanceRpc.AddedToGameV1Notification"), "{}"));

            CollectionAssert.AreEqual(new[] { "PartyRpc.PartyDetailsV1Notification", "GameInstanceRpc.AddedToGameV1Notification" }, game.Received);
            CollectionAssert.AreEqual(new[] { "FriendRpc.PresenceUpdateV1Notification", "GameInstanceRpc.AddedToGameV1Notification" }, social.Received);
        }
        finally
        {
            SessionManager.Unregister(game);
            SessionManager.Unregister(social);
        }
        Assert.IsFalse(await SessionManager.SendToPlayerAsync(player, new SpectreRpcType("PartyRpc.PartyDetailsV1Notification"), "{}"));
    }

    [TestMethod]
    public async Task ReconnectingCancelsTheCleanup()
    {
        Guid player = Guid.NewGuid();
        FakeConnection first = new(player);
        SessionManager.Register(first);
        Assert.IsTrue(SessionManager.Unregister(first));
        int runs = 0;
        SessionManager.AfterGracePeriod(player, TimeSpan.FromMilliseconds(500), () => { Interlocked.Increment(ref runs); return Task.CompletedTask; });

        FakeConnection again = new(player);
        SessionManager.Register(again);
        await Task.Delay(1500);
        Assert.AreEqual(0, runs);
        SessionManager.Unregister(again);
    }

    [TestMethod]
    public async Task TheGracePeriodCountsFromTheLastDisconnect()
    {
        Guid player = Guid.NewGuid();
        int earlier = 0;
        int later = 0;
        SessionManager.AfterGracePeriod(player, TimeSpan.FromMilliseconds(1000), () => { Interlocked.Increment(ref earlier); return Task.CompletedTask; });
        await Task.Delay(500);
        // the player came back and left again: only this one may run, a second from now
        SessionManager.AfterGracePeriod(player, TimeSpan.FromMilliseconds(1000), () => { Interlocked.Increment(ref later); return Task.CompletedTask; });

        await Task.Delay(700);
        Assert.AreEqual(0, earlier + later, "nothing runs before a second after the last disconnect");
        await Task.Delay(1500);
        Assert.AreEqual(0, earlier);
        Assert.AreEqual(1, later);
    }
}
