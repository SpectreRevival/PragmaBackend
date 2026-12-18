using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class GetFriendListAndRegisterOnlineProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public GetFriendListAndRegisterOnlineProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("FriendRpc.GetFriendListAndRegisterOnlineV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        // created on first use; Modify makes sure a second request at the same time doesn't overwrite it
        Model.FriendsList friends = await Model.FriendsList.Modify(connection, ConnectionHandler.PlayerId, _ => { },
            () => Model.FriendsList.CreateDefault(ConnectionHandler.PlayerId));

        GetFriendsListAndRegisterOnlineResponse response = new() { FriendList = friends.ToPacket() };

        Model.PlayerPresence presence = await Model.PlayerPresence.Modify(connection, ConnectionHandler.PlayerId, p =>
        {
            p.BasicStatus = Model.PlayerBasicPresence.Online;
            p.LastUpdatedTime = DateTimeOffset.UtcNow;
        }, () => Model.PlayerPresence.CreateDefault(ConnectionHandler.PlayerId));
        await FriendPresenceNotifications.SendPresenceUpdateToFriends(connection, ConnectionHandler.PlayerId, presence);

        return SpectreWebsocketMessage.From(response);
    }
}

public class FriendSetPresenceProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public FriendSetPresenceProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("FriendRpc.SetPresenceV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        Model.PlayerBasicPresence status = ParseBasicPresence(Packet.RequestPayload);
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Model.PlayerPresence presence = await Model.PlayerPresence.Modify(connection, ConnectionHandler.PlayerId, p =>
        {
            p.BasicStatus = status;
            p.LastUpdatedTime = DateTimeOffset.UtcNow;
        }, () => Model.PlayerPresence.CreateDefault(ConnectionHandler.PlayerId));
        await FriendPresenceNotifications.SendPresenceUpdateToFriends(connection, ConnectionHandler.PlayerId, presence);

        return SpectreWebsocketMessage.From(new JsonObject { ["response"] = "Ok" });
    }

    private static Model.PlayerBasicPresence ParseBasicPresence(JsonObject payload)
    {
        JsonNode? rawBasicPresence = payload["basicPresence"];
        if (rawBasicPresence == null)
        {
            return Model.PlayerBasicPresence.Online;
        }

        if (rawBasicPresence.GetValueKind() == System.Text.Json.JsonValueKind.Number)
        {
            int basicPresenceValue = rawBasicPresence.GetValue<int>();
            return Enum.IsDefined(typeof(Model.PlayerBasicPresence), basicPresenceValue)
                ? (Model.PlayerBasicPresence)basicPresenceValue
                : Model.PlayerBasicPresence.Online;
        }

        if (rawBasicPresence.GetValueKind() == System.Text.Json.JsonValueKind.String
            && Enum.TryParse(rawBasicPresence.GetValue<string>(), ignoreCase: true,
                out Model.PlayerBasicPresence basicPresence))
        {
            return basicPresence;
        }

        return Model.PlayerBasicPresence.Online;
    }
}