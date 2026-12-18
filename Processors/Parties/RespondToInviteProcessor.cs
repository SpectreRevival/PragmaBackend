using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

using Processors.Sessions;

namespace Processors.Parties;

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
        Model.PartyInvite invite = await PartyInvites.TakeAsync(inviteId, ConnectionHandler.PlayerId);

        JsonObject responseNotification = new()
        {
            ["inviteId"] = inviteId.ToString(),
            ["accepted"] = accepted,
            ["inviteeInfo"] = await PartyJson.CreatePlayerInfoJson(ConnectionHandler.PlayerId)
        };
        // the inviter hears the answer even if they are offline now
        WebsocketNotification answer = new(responseNotification, PartyInvites.InviteResponseNotificationType) { Reliable = true };

        if (!accepted)
        {
            return SpectreWebsocketMessage.From(new JsonObject(), postResponseActions:
            [
                async () => await SessionManager.SendToPlayerAsync(invite.InviterPlayerId, answer)
            ]);
        }

        Model.Party party = await PartyMembership.JoinPartyById(invite.PartyId, ConnectionHandler.PlayerId,
            PartyRequests.ReadJoinExt(Packet.RequestPayload));
        string partyJson = await PartyJson.BuildPartyJson(party);
        return SpectreWebsocketMessage.From(partyJson, postResponseActions:
        [
            async () => await SessionManager.SendToPlayerAsync(invite.InviterPlayerId, answer),
            async () => await PartyJson.NotifyOtherMembersBestEffort(party, ConnectionHandler.PlayerId, partyJson)
        ]);
    }
}