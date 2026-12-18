using System.Text.Json.Nodes;

using Google.Protobuf;

using Model.Persistence;

using Npgsql;

namespace Processors.Rpcs;

/// <summary>
/// What a processor needs while it handles one request: who sent it, one database transaction, and notifications to
/// send. The transaction is committed when Process returns and rolled back when it throws. Notifications are only
/// sent after the commit, so nobody hears about a change that did not happen.
/// </summary>
public sealed class RpcContext(IRpcSession session) : IAsyncDisposable
{
    private readonly List<(Guid Player, WebsocketNotification Notification)> notifications = [];
    private NpgsqlConnection? connection;
    private NpgsqlTransaction? transaction;
    private bool committed;

    /// <summary>The player who sent the request. For a partner session, see ResolveActingPlayer.</summary>
    public Guid PlayerId => session.PlayerId;
    public bool IsPartnerSession => session.IsPartnerSession;

    /// <summary>The player a request may act on: always the sender, unless it is a partner session.</summary>
    public Guid ResolveActingPlayer(string requestedPlayerId)
    {
        return IsPartnerSession ? Guid.Parse(requestedPlayerId) : PlayerId;
    }

    public bool MayActFor(Guid playerId)
    {
        return IsPartnerSession || PlayerId == playerId;
    }

    /// <summary>The connection of this request's transaction, opened on first use.</summary>
    public async Task<NpgsqlConnection> Database()
    {
        if (connection is null)
        {
            connection = await PostgresDatabase.OpenOwnConnectionAsync();
            transaction = await connection.BeginTransactionAsync();
        }
        return connection;
    }

    /// <summary>
    /// Sends a notification after the request succeeded. To the sender it arrives on this socket, after the response.
    /// A reliable one is stored in the request's transaction, so it exists exactly when the change does, and reaches
    /// the player at their next login if they are not connected; see ReliableNotifications.
    /// </summary>
    public void Notify(Guid playerId, string type, IMessage payload, bool reliable = false)
    {
        notifications.Add((playerId, new WebsocketNotification(payload, new SpectreRpcType(type)) { Reliable = reliable }));
    }

    public void Notify(Guid playerId, string type, JsonObject payload, bool reliable = false)
    {
        notifications.Add((playerId, new WebsocketNotification(payload, new SpectreRpcType(type)) { Reliable = reliable }));
    }

    public IReadOnlyList<(Guid Player, WebsocketNotification Notification)> Notifications => notifications;

    internal async Task Commit()
    {
        foreach ((Guid player, WebsocketNotification notification) in notifications.Where(n => n.Notification.Reliable))
        {
            await Sessions.ReliableNotifications.Store(await Database(), player, notification);
        }
        if (transaction != null)
        {
            await transaction.CommitAsync();
        }
        committed = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (transaction != null && !committed)
        {
            await transaction.RollbackAsync();
        }
        await (transaction?.DisposeAsync() ?? ValueTask.CompletedTask);
        await (connection?.DisposeAsync() ?? ValueTask.CompletedTask);
    }
}