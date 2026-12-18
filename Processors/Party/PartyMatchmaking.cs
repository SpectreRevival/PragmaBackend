using Model.Persistence;
using Packets;

namespace Processors.Party;

/// <summary>Sending the players of a party to a game. BeginDeferredMatchmaking and ApplyGameServerOverrides are hooks that other code can implement.</summary>
public static partial class PartyMatchmaking
{
    static partial void BeginDeferredMatchmaking(Model.Party party, SpectreWebsocket connection, ref bool deferred);

    public static async Task<WebsocketNotification[]> QueueMatchmakingNotifications(Model.Party party, SpectreWebsocket connection)
    {
        bool deferred = false;
        BeginDeferredMatchmaking(party, connection, ref deferred);
        if (deferred)
        {
            WebsocketNotification enteredMatchmaking = new(
                "{}",
                new SpectreRpcType("GameInstanceRpc.GameInstanceEnteredMatchmakingV1Notification"));
            foreach (Model.PartyMember member in party.Members)
            {
                if (member.PlayerId == connection.PlayerId)
                {
                    continue;
                }
                await SpectreWebsocket.SendNotificationToPlayerAsync(member.PlayerId, enteredMatchmaking);
            }
            return [enteredMatchmaking];
        }

        GameConnectionDetails details = CreateGameConnectionDetails();
        WebsocketNotification[] leaderNotifications = CreateMatchmakingNotifications(details, true);
        WebsocketNotification[] memberNotifications = CreateMatchmakingNotifications(details, false);

        foreach (Model.PartyMember member in party.Members)
        {
            if (member.PlayerId == connection.PlayerId)
            {
                continue;
            }

            foreach (WebsocketNotification notification in memberNotifications)
            {
                await SpectreWebsocket.SendNotificationToPlayerAsync(member.PlayerId, notification);
            }
        }

        return leaderNotifications;
    }

    private static WebsocketNotification[] CreateMatchmakingNotifications(GameConnectionDetails details,
        bool matchLeader)
    {
        AddedToGameV1Notification addedToGame = new()
        {
            GameInstanceId = details.GameInstanceId,
            Ext = new AddedToGameExt { MatchLeader = matchLeader }
        };

        HostConnectionDetailsV1Notification hostDetails = new()
        {
            ConnectionDetails = details
        };

        return
        [
            new WebsocketNotification(
                "{}",
                new SpectreRpcType("GameInstanceRpc.GameInstanceEnteredMatchmakingV1Notification")),
            new WebsocketNotification(
                addedToGame,
                                new SpectreRpcType("GameInstanceRpc.AddedToGameV1Notification")
),
            new WebsocketNotification(
                hostDetails,
                                new SpectreRpcType("GameInstanceRpc.HostConnectionDetailsV1Notification")
)
        ];
    }

    static partial void ApplyGameServerOverrides(GameConnectionDetails details);

    public static GameConnectionDetails CreateGameConnectionDetails()
    {
        GameConnectionDetails details = new()
        {
            GameInstanceId = GetEnvString("SPECTRE_GAME_INSTANCE_ID", "185206f8-dae2-4144-923d-9ac326240f30"),
            Hostname = GetEnvString("SPECTRE_GAME_HOST", "127.0.0.1"),
            Port = GetEnvInt("SPECTRE_GAME_PORT", 7777),
            ConnectionToken = GetEnvString("SPECTRE_GAME_CONNECTION_TOKEN", "8656593e-1d5c-4a94-b460-190f7b694c95"),
            ExtConnectionDetails = new ExtConnectionDetails
            {
                MatchData = GetEnvString("SPECTRE_GAME_MATCH_DATA", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")
            }
        };
        ApplyGameServerOverrides(details);
        return details;
    }

    private static string GetEnvString(string name, string defaultValue)
    {
        string? value = PostgresDatabase.Get().GetConfiguration()[name];
        return string.IsNullOrEmpty(value) ? defaultValue : value;
    }

    private static int GetEnvInt(string name, int defaultValue)
    {
        string? value = PostgresDatabase.Get().GetConfiguration()[name];
        return int.TryParse(value, out int parsed) ? parsed : defaultValue;
    }
}
