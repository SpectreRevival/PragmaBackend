using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

using Processors.Sessions;

namespace Processors.Parties;

public class SendInviteProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public SendInviteProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.SendInviteV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        string? partyIdString = PartyRequests.ReadStringField(Packet.RequestPayload, "partyId", "party_id");
        string? inviteeString = PartyRequests.ReadStringField(Packet.RequestPayload, "inviteePlayerId", "invitee_player_id",
            "playerId", "player_id");
        if (string.IsNullOrEmpty(partyIdString) || string.IsNullOrEmpty(inviteeString))
        {
            throw new InvalidDataException("SendInvite request missing party id or invitee player id");
        }

        Guid partyId = Guid.Parse(partyIdString);
        Guid inviteeId = Guid.Parse(inviteeString);
        Model.Party party = await PartyStore.GetOrThrow(partyId);
        PartyMembership.EnsureMember(party, ConnectionHandler);

        Guid inviteId = Guid.NewGuid();
        string blob = "";
        if (Packet.RequestPayload["extPartyInviteData"] is JsonObject extData)
        {
            blob = PartyRequests.ReadStringField(extData, "blob") ?? "";
        }

        JsonObject response = new() { ["inviteId"] = inviteId.ToString() };

        JsonObject notification = new()
        {
            ["inviteId"] = inviteId.ToString(),
            ["partyId"] = partyId.ToString(),
            ["inviterInfo"] = await PartyJson.CreatePlayerInfoJson(ConnectionHandler.PlayerId),
            ["extPartyInviteData"] = new JsonObject { ["blob"] = blob }
        };

        // the invitation and the notification that announces it are stored together, and it reaches the invitee
        // whenever they are connected
        WebsocketNotification received = new(notification, PartyInvites.InviteReceivedNotificationType) { Reliable = true };
        await PartyStore.InTransaction(async connection =>
        {
            await new Model.PartyInvite
            {
                InviteId = inviteId,
                PartyId = partyId,
                InviterPlayerId = ConnectionHandler.PlayerId,
                InviteePlayerId = inviteeId,
                Blob = blob
            }.Insert(connection);
            await ReliableNotifications.Store(connection, inviteeId, received);
            return true;
        });

        return SpectreWebsocketMessage.From(response, postResponseActions:
        [
            () => ReliableNotifications.DeliverPendingAsync(inviteeId)
        ]);
    }
}