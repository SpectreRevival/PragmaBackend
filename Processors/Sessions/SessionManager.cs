using Serilog;
using System.Collections.Concurrent;

namespace Processors.Sessions;

/// <summary>A connection of a player that notifications can be sent on.</summary>
public interface ISessionConnection
{
    Guid PlayerId { get; }
    Guid ConnectionId { get; }

    /// <summary>Whether this connection has sent requests of the service, such as PartyRpc.</summary>
    bool Handles(string service);

    /// <summary>Queues the notification without waiting. False if the connection is closed or too far behind.</summary>
    bool TrySendNotification(SpectreRpcType type, string payload);
}

/// <summary>
/// The connections of every player, and where their notifications go. A player has up to two: the game opens one
/// for the GAME backend and one for SOCIAL, and each service lives on one of them. A connection remembers the services
/// it sent requests for, and a notification goes to the connections that handle its service, or to all of them while
/// none does yet.
/// </summary>
public static class SessionManager
{
    private static readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, ISessionConnection>> ConnectionsByPlayer = new();
    private static readonly ConcurrentDictionary<Guid, CancellationTokenSource> PendingDisconnects = new();

    public static void Register(ISessionConnection connection)
    {
        ConnectionsByPlayer.GetOrAdd(connection.PlayerId, _ => new ConcurrentDictionary<Guid, ISessionConnection>())[connection.ConnectionId] = connection;
        // back before the grace period ran out
        if (PendingDisconnects.TryRemove(connection.PlayerId, out CancellationTokenSource? pending))
        {
            pending.Cancel();
        }
    }

    /// <summary>Returns true if that was the player's last connection.</summary>
    public static bool Unregister(ISessionConnection connection)
    {
        if (!ConnectionsByPlayer.TryGetValue(connection.PlayerId, out ConcurrentDictionary<Guid, ISessionConnection>? connections))
        {
            return false;
        }
        connections.TryRemove(new KeyValuePair<Guid, ISessionConnection>(connection.ConnectionId, connection));
        return connections.IsEmpty
            && ConnectionsByPlayer.TryRemove(new KeyValuePair<Guid, ConcurrentDictionary<Guid, ISessionConnection>>(connection.PlayerId, connections));
    }

    public static bool IsConnected(Guid playerId)
    {
        return ConnectionsByPlayer.TryGetValue(playerId, out ConcurrentDictionary<Guid, ISessionConnection>? connections) && !connections.IsEmpty;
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
    /// Queues the notification for the player's connections that handle its service. Returns at once, without waiting
    /// for the player to receive it; false if the player has no connection that took it.
    /// </summary>
    public static Task<bool> SendToPlayerAsync(Guid playerId, SpectreRpcType type, string payload)
    {
        if (!ConnectionsByPlayer.TryGetValue(playerId, out ConcurrentDictionary<Guid, ISessionConnection>? connections))
        {
            return Task.FromResult(false);
        }
        string service = ServiceOf(type);
        List<ISessionConnection> all = [.. connections.Values];
        List<ISessionConnection> handling = [.. all.Where(c => c.Handles(service))];
        bool delivered = false;
        foreach (ISessionConnection connection in handling.Count > 0 ? handling : all)
        {
            delivered |= connection.TrySendNotification(type, payload);
        }
        return Task.FromResult(delivered);
    }

    public static Task<bool> SendToPlayerAsync(Guid playerId, WebsocketNotification notification)
    {
        return SendToPlayerAsync(playerId, notification.GetRpcType(), notification.GetData());
    }

    /// <summary>The service of a request or notification type: PartyRpc for PartyRpc.CreateV1Request.</summary>
    public static string ServiceOf(SpectreRpcType type)
    {
        string name = type.ToString();
        int dot = name.IndexOf('.');
        return dot < 0 ? name : name[..dot];
    }
}
