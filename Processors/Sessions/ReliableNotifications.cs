using System.Collections.Concurrent;

using Model.Persistence;

using Npgsql;

using Serilog;

namespace Processors.Sessions;

/// <summary>
/// Notifications that must reach the player even if they are offline, or their connection or the server dies before
/// they get it. Each is stored in pending_notifications, and deleted only once the client has sent something on the
/// connection after it, which shows the connection was still alive; the game sends heartbeats, so that is soon. What
/// is still stored is sent, in order, when the player connects again. A notification may so arrive twice, but never
/// not at all.
/// </summary>
public static class ReliableNotifications
{
    private static long lastPosition;
    // a notification queued on a connection, so another delivery doesn't queue it again
    private static readonly ConcurrentDictionary<Guid, Guid> ConnectionSending = new();
    // one delivery of a player at a time keeps their notifications in order
    private static readonly SemaphoreSlim[] DeliveryLocks = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];

    /// <summary>
    /// Stores the notification on the given connection, so it can be part of the transaction of the change it is
    /// about. Call DeliverPendingAsync for the player once that is committed.
    /// </summary>
    public static Task Store(NpgsqlConnection connection, Guid playerId, WebsocketNotification notification)
    {
        return new Model.PendingNotification
        {
            NotificationId = Guid.NewGuid(),
            PlayerId = playerId,
            Position = NextPosition(),
            Type = notification.GetRpcType().ToString(),
            Payload = notification.GetData()
        }.Insert(connection);
    }

    /// <summary>Stores the notification and sends it if the player is connected.</summary>
    public static async Task SendAsync(Guid playerId, WebsocketNotification notification)
    {
        await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
        {
            await Store(connection, playerId, notification);
        }
        await DeliverPendingAsync(playerId);
    }

    /// <summary>Queues every stored notification of the player that isn't queued yet, if they are connected.</summary>
    public static async Task DeliverPendingAsync(Guid playerId)
    {
        if (!SessionManager.IsConnected(playerId))
        {
            return;
        }
        SemaphoreSlim playerLock = DeliveryLocks[(playerId.GetHashCode() & int.MaxValue) % DeliveryLocks.Length];
        await playerLock.WaitAsync();
        try
        {
            List<Model.PendingNotification> pending;
            await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
            {
                pending = await Model.PendingNotification.RetrieveWhere(connection, "player_id = $1", playerId);
            }
            foreach (Model.PendingNotification notification in pending.OrderBy(n => n.Position))
            {
                SpectreRpcType type = new(notification.Type);
                ISessionConnection? target = SessionManager.ReliableTarget(playerId, type);
                if (target is null || !ConnectionSending.TryAdd(notification.NotificationId, target.ConnectionId))
                {
                    continue;
                }
                Guid notificationId = notification.NotificationId;
                if (!target.TrySendNotification(type, notification.Payload, () => ReceivedAsync(notificationId)))
                {
                    ConnectionSending.TryRemove(notificationId, out _);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning("Could not send the stored notifications of player {PlayerId}: {Message}", playerId, ex.Message);
        }
        finally
        {
            playerLock.Release();
        }
    }

    /// <summary>
    /// The connection ended: what it had not got through is still stored, and goes to the player's other connection,
    /// if there is one, or to their next one.
    /// </summary>
    public static void Release(ISessionConnection connection)
    {
        foreach (KeyValuePair<Guid, Guid> sending in ConnectionSending.Where(s => s.Value == connection.ConnectionId))
        {
            ConnectionSending.TryRemove(sending);
        }
        _ = DeliverPendingAsync(connection.PlayerId);
    }

    private static async Task ReceivedAsync(Guid notificationId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        await Model.PendingNotification.Delete(connection, notificationId);
        ConnectionSending.TryRemove(notificationId, out _);
    }

    // increasing in this process, and roughly in time across restarts
    private static long NextPosition()
    {
        while (true)
        {
            long previous = Interlocked.Read(ref lastPosition);
            long next = Math.Max(DateTime.UtcNow.Ticks, previous + 1);
            if (Interlocked.CompareExchange(ref lastPosition, next, previous) == previous)
            {
                return next;
            }
        }
    }
}