using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using Processors.Sessions;

namespace Processors.Party;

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
        Model.Party party = await PartyService.GetPartyOrThrow(partyIdString);
        if (!Array.Exists(party.Members, m => m.PlayerId == ConnectionHandler.PlayerId))
        {
            throw new InvalidDataException($"Player {ConnectionHandler.PlayerId} is not in party {partyId}");
        }

        Guid inviteId = Guid.NewGuid();
        string blob = "";
        if (Packet.RequestPayload["extPartyInviteData"] is JsonObject extData)
        {
            blob = PartyRequests.ReadStringField(extData, "blob") ?? "";
        }

        PartyService.PendingInvites[inviteId] =
            new PartyService.PendingPartyInvite(inviteId, partyId, ConnectionHandler.PlayerId, inviteeId, blob);
        JsonObject response = new() { ["inviteId"] = inviteId.ToString() };

        JsonObject notification = new()
        {
            ["inviteId"] = inviteId.ToString(),
            ["partyId"] = partyId.ToString(),
            ["inviterInfo"] = await PartyJson.CreatePlayerInfoJson(ConnectionHandler.PlayerId),
            ["extPartyInviteData"] = new JsonObject { ["blob"] = blob }
        };

        return SpectreWebsocketMessage.From(response, postResponseActions:
        [
            async () => await SessionManager.SendToPlayerAsync(
                inviteeId,
                PartyService.InviteReceivedNotificationType,
                notification.ToJsonString())
        ]);
    }
}
