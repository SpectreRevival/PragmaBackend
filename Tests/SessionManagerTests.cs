using Model.Persistence;

using Npgsql;

using Processors;
using Processors.Sessions;

namespace Tests;

[TestClass]
public class SessionManagerTests
{
    private sealed class FakeConnection(Guid playerId, string backendType) : ISessionConnection
    {
        public Guid PlayerId { get; } = playerId;
        public Guid ConnectionId { get; } = Guid.NewGuid();
        public string BackendType { get; } = backendType;
        public List<string> Received { get; } = [];
        public bool Closed { get; private set; }

        public List<Task> AfterSent { get; } = [];

        public bool TrySendNotification(SpectreRpcType type, string payload, Func<Task>? afterSent = null)
        {
            Received.Add(type.ToString());
            if (afterSent is not null)
            {
                AfterSent.Add(afterSent());
            }
            return true;
        }

        public void CloseReplaced()
        {
            Closed = true;
        }
    }

    [TestMethod]
    public async Task NotificationsGoToTheConnectionOfTheirServicesBackend()
    {
        Guid player = Guid.NewGuid();
        FakeConnection game = new(player, "GAME");
        FakeConnection social = new(player, "SOCIAL");
        SessionManager.Register(game);
        SessionManager.Register(social);
        // learned from requests, of any player; in this test process only these tests teach it
        SessionManager.LearnService(new SpectreRpcType("PartyRpc.CreateV1Request"), "GAME");
        SessionManager.LearnService(new SpectreRpcType("FriendRpc.SetPresenceV1Request"), "SOCIAL");
        try
        {
            Assert.IsTrue(await SessionManager.SendToPlayerAsync(player, new SpectreRpcType("PartyRpc.PartyDetailsV1Notification"), "{}"));
            Assert.IsTrue(await SessionManager.SendToPlayerAsync(player, new SpectreRpcType("FriendRpc.PresenceUpdateV1Notification"), "{}"));
            // no request of this service was seen yet, so both get it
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
    public async Task ANewConnectionReplacesTheOldOneOfTheSameBackend()
    {
        Guid player = Guid.NewGuid();
        FakeConnection stale = new(player, "GAME");
        FakeConnection fresh = new(player, "GAME");
        SessionManager.Register(stale);
        SessionManager.Register(fresh);

        Assert.IsTrue(stale.Closed);
        Assert.IsFalse(fresh.Closed);
        await SessionManager.SendToPlayerAsync(player, new SpectreRpcType("PartyRpc.PartyDetailsV1Notification"), "{}");
        Assert.AreEqual(0, stale.Received.Count);
        Assert.AreEqual(1, fresh.Received.Count);

        // the old one ending doesn't take the new one with it
        Assert.IsFalse(SessionManager.Unregister(stale));
        Assert.IsTrue(SessionManager.IsConnected(player));
        Assert.IsTrue(SessionManager.Unregister(fresh));
    }

    [TestMethod]
    public async Task ReconnectingCancelsTheCleanup()
    {
        Guid player = Guid.NewGuid();
        FakeConnection first = new(player, "GAME");
        SessionManager.Register(first);
        Assert.IsTrue(SessionManager.Unregister(first));
        int runs = 0;
        SessionManager.AfterGracePeriod(player, TimeSpan.FromMilliseconds(500), () => { Interlocked.Increment(ref runs); return Task.CompletedTask; });

        FakeConnection again = new(player, "GAME");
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

    private static async Task<int> StoredFor(Guid player)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        return (await Model.PendingNotification.RetrieveWhere(connection, "player_id = $1", player)).Count;
    }

    [TestMethod]
    public async Task ReliableNotificationsWaitForTheNextLoginAndArriveInOrder()
    {
        Guid player = Guid.NewGuid();
        string[] types = ["PartyRpc.InviteReceivedV1Notification", "PartyRpc.RemovedV1Notification", "PartyRpc.InviteResponseV1Notification"];
        foreach (string type in types)
        {
            await SessionManager.SendToPlayerAsync(player, new WebsocketNotification("{}", new SpectreRpcType(type)) { Reliable = true });
        }
        Assert.AreEqual(3, await StoredFor(player), "kept while the player is offline");

        FakeConnection connection = new(player, "GAME");
        SessionManager.Register(connection);
        try
        {
            for (int i = 0; i < 50 && connection.Received.Count < 3; i++)
            {
                await Task.Delay(100);
            }
            CollectionAssert.AreEqual(types, connection.Received);
            await Task.WhenAll(connection.AfterSent);
            Assert.AreEqual(0, await StoredFor(player), "deleted once sent");
        }
        finally
        {
            SessionManager.Unregister(connection);
        }
    }

    [TestMethod]
    public async Task UnreliableNotificationsToAnOfflinePlayerAreDropped()
    {
        Guid player = Guid.NewGuid();
        Assert.IsFalse(await SessionManager.SendToPlayerAsync(player, new WebsocketNotification("{}", new SpectreRpcType("PartyRpc.PartyDetailsV1Notification"))));
        Assert.AreEqual(0, await StoredFor(player));
    }
}