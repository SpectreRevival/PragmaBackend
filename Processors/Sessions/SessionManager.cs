using System.Collections.Concurrent;

using Serilog;

namespace Processors.Sessions;

/// <summary>A connection of a player that notifications can be sent on.</summary>
public interface ISessionConnection
{
    Guid PlayerId { get; }
    Guid ConnectionId { get; }

    /// <summary>The backend the connection is for, GAME or SOCIAL, as its token says.</summary>
    string BackendType { get; }

    /// <summary>
    /// Queues the notification without waiting. False if the connection is closed or too far behind. afterReceived
    /// runs once the client has sent something after it was written, which shows the client was still reading it; if
    /// the connection ends first, it never runs.
    /// </summary>
    bool TrySendNotification(SpectreRpcType type, string payload, Func<Task>? afterReceived = null);

    /// <summary>Closes the connection, because the player opened a newer one for the same backend.</summary>
    void CloseReplaced();
}

/// <summary>
/// The connections of every player, and where their notifications go. The game opens one connection for the GAME
/// backend and one for SOCIAL, and a player has one of each at most: a newer one replaces and closes the older. Each
/// service lives on one backend, which is learned from the connections its requests arrive on, from any player. A
/// notification goes to the player's connection for the backend of its service, or to all of them while that is not
/// known yet.
/// </summary>
public static class SessionManager
{
    private static readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, ISessionConnection>> ConnectionsByPlayer = new();
    private static readonly ConcurrentDictionary<string, string> BackendOfService = new();
    private static readonly ConcurrentDictionary<Guid, CancellationTokenSource> PendingDisconnects = new();

    public static void Register(ISessionConnection connection)
    {
        ConcurrentDictionary<string, ISessionConnection> connections = ConnectionsByPlayer.GetOrAdd(connection.PlayerId, _ => new ConcurrentDictionary<string, ISessionConnection>());
        ISessionConnection? replaced = null;
        connections.AddOrUpdate(connection.BackendType, connection, (_, previous) =>
        {
            replaced = previous;
            return connection;
        });
        // a connection the server hasn't noticed is gone would otherwise keep getting what is meant for the new one
        if (replaced is not null && replaced != connection)
        {
            Log.Information("Player {PlayerId} opened a new {Backend} connection; closing the old one", connection.PlayerId, connection.BackendType);
            replaced.CloseReplaced();
        }
        // back before the grace period ran out
        if (PendingDisconnects.TryRemove(connection.PlayerId, out CancellationTokenSource? pending))
        {
            pending.Cancel();
        }
        // what was sent while they were away
        _ = ReliableNotifications.DeliverPendingAsync(connection.PlayerId);
    }

    /// <summary>Returns true if that was the player's last connection. A connection that was replaced changes nothing.</summary>
    public static bool Unregister(ISessionConnection connection)
    {
        ReliableNotifications.Release(connection);
        if (!ConnectionsByPlayer.TryGetValue(connection.PlayerId, out ConcurrentDictionary<string, ISessionConnection>? connections)
            || !connections.TryRemove(new KeyValuePair<string, ISessionConnection>(connection.BackendType, connection)))
        {
            return false;
        }
        return connections.IsEmpty
            && ConnectionsByPlayer.TryRemove(new KeyValuePair<Guid, ConcurrentDictionary<string, ISessionConnection>>(connection.PlayerId, connections));
    }

    public static bool IsConnected(Guid playerId)
    {
        return ConnectionsByPlayer.TryGetValue(playerId, out ConcurrentDictionary<string, ISessionConnection>? connections) && !connections.IsEmpty;
    }

    /// <summary>The players with at least one connection, as they are now.</summary>
    public static IReadOnlyCollection<Guid> ConnectedPlayerIds => [.. ConnectionsByPlayer.Where(entry => !entry.Value.IsEmpty).Select(entry => entry.Key)];

    /// <summary>The player's connections, one per backend at most, as they are now.</summary>
    public static IReadOnlyCollection<ISessionConnection> ConnectionsOf(Guid playerId)
    {
        return ConnectionsByPlayer.TryGetValue(playerId, out ConcurrentDictionary<string, ISessionConnection>? connections)
            ? [.. connections.Values]
            : [];
    }

    /// <summary>Called for every request: its service lives on the backend of the connection it came on.</summary>
    public static void LearnService(SpectreRpcType requestType, string backendType)
    {
        BackendOfService[ServiceOf(requestType)] = backendType;
    }

    /// <summary>
    /// Runs action once the player has been gone for the grace period, unless they connect again before. A later call
    /// for the same player replaces an earlier one, so the period always counts from the last disconnect.
    /// </summary>
    public static void AfterGracePeriod(Guid playerId, TimeSpan gracePeriod, Func<Task> action)
    {
        CancellationTokenSource cancel = new();
        PendingDisconnects.AddOrUpdate(playerId, cancel, (_, previous) =>
        {
            previous.Cancel();
            return cancel;
        });
        _ = RunAfterAsync(playerId, gracePeriod, cancel, action);
    }

    private static async Task RunAfterAsync(Guid playerId, TimeSpan gracePeriod, CancellationTokenSource cancel, Func<Task> action)
    {
        try
        {
            await Task.Delay(gracePeriod, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        // only the latest timer of a player that is still gone may run
        if (!PendingDisconnects.TryRemove(new KeyValuePair<Guid, CancellationTokenSource>(playerId, cancel)) || IsConnected(playerId))
        {
            return;
        }
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Warning("Cleanup after player {PlayerId} disconnected failed: {Message}", playerId, ex.Message);
        }
    }

    /// <summary>
    /// Queues the notification for the player's connection of the backend of its service. Returns at once, without waiting
    /// for the player to receive it; false if the player has no connection that took it.
    /// </summary>
    public static Task<bool> SendToPlayerAsync(Guid playerId, SpectreRpcType type, string payload)
    {
        if (!ConnectionsByPlayer.TryGetValue(playerId, out ConcurrentDictionary<string, ISessionConnection>? connections))
        {
            return Task.FromResult(false);
        }
        IEnumerable<ISessionConnection> targets;
        if (BackendOfService.TryGetValue(ServiceOf(type), out string? backend))
        {
            targets = connections.TryGetValue(backend, out ISessionConnection? connection) ? [connection] : [];
        }
        else
        {
            targets = [.. connections.Values];
        }
        bool delivered = false;
        foreach (ISessionConnection target in targets)
        {
            delivered |= target.TrySendNotification(type, payload);
        }
        return Task.FromResult(delivered);
    }

    /// <summary>A reliable notification is stored first, and sent when the player is connected; see ReliableNotifications.</summary>
    public static async Task<bool> SendToPlayerAsync(Guid playerId, WebsocketNotification notification)
    {
        if (notification.Reliable)
        {
            await ReliableNotifications.SendAsync(playerId, notification);
            return true;
        }
        return await SendToPlayerAsync(playerId, notification.GetRpcType(), notification.GetData());
    }

    /// <summary>
    /// The one connection a reliable notification is sent on, so it arrives once: the one of its service's backend,
    /// or while that is not known, the GAME connection if there is one.
    /// </summary>
    internal static ISessionConnection? ReliableTarget(Guid playerId, SpectreRpcType type)
    {
        if (!ConnectionsByPlayer.TryGetValue(playerId, out ConcurrentDictionary<string, ISessionConnection>? connections))
        {
            return null;
        }
        if (BackendOfService.TryGetValue(ServiceOf(type), out string? backend))
        {
            return connections.TryGetValue(backend, out ISessionConnection? connection) ? connection : null;
        }
        return connections.TryGetValue("GAME", out ISessionConnection? game) ? game : connections.Values.FirstOrDefault();
    }

    /// <summary>The service of a request or notification type: PartyRpc for PartyRpc.CreateV1Request.</summary>
    public static string ServiceOf(SpectreRpcType type)
    {
        string name = type.ToString();
        int dot = name.IndexOf('.');
        return dot < 0 ? name : name[..dot];
    }
}