using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

namespace Processors.Party;

public class RespondToInviteProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public RespondToInviteProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.RespondToInviteV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        string? inviteIdString = PartyRequests.ReadStringField(Packet.RequestPayload, "inviteId", "invite_id");
        if (string.IsNullOrEmpty(inviteIdString))
        {
            throw new InvalidDataException("RespondToInvite request had no invite id");
        }

        Guid inviteId = Guid.Parse(inviteIdString);
        bool accepted = PartyRequests.ReadBoolField(Packet.RequestPayload, false, "accepted", "accept", "bAccept");
        if (!PartyService.PendingInvites.TryRemove(inviteId, out PartyService.PendingPartyInvite? invite))
        {
            throw new InvalidDataException($"No pending party invite found for id {inviteId}");
        }

        if (invite.InviteePlayerId != ConnectionHandler.PlayerId)
        {
            throw new InvalidDataException($"Player {ConnectionHandler.PlayerId} cannot respond to invite {inviteId}");
        }

        JsonObject responseNotification = new()
        {
            ["inviteId"] = inviteId.ToString(),
            ["accepted"] = accepted,
            ["inviteeInfo"] = await PartyJson.CreatePlayerInfoJson(ConnectionHandler.PlayerId)
        };

        if (!accepted)
        {
            return SpectreWebsocketMessage.From(new JsonObject(), postResponseActions:
            [
                async () => await SpectreWebsocket.SendNotificationToPlayerAsync(
                    invite.InviterPlayerId,
                    PartyService.InviteResponseNotificationType,
                    responseNotification.ToJsonString())
            ]);
        }

        Model.Party party = await PartyService.JoinPartyById(invite.PartyId, ConnectionHandler.PlayerId,
            PartyRequests.ReadJoinExt(Packet.RequestPayload));
        string partyJson = await PartyJson.BuildPartyJson(party);
        return SpectreWebsocketMessage.From(partyJson, postResponseActions:
        [
            async () => await SpectreWebsocket.SendNotificationToPlayerAsync(
                invite.InviterPlayerId,
                PartyService.InviteResponseNotificationType,
                responseNotification.ToJsonString()),
            async () => await PartyJson.NotifyOtherMembersBestEffort(party, ConnectionHandler.PlayerId, partyJson)
        ]);
    }
}
