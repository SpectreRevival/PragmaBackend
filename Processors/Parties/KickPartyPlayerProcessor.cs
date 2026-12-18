using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

using Processors.Sessions;

using Serilog;

namespace Processors.Parties;

public class KickPartyPlayerProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public KickPartyPlayerProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("PartyRpc.KickV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet,
        SpectreWebsocket ConnectionHandler)
    {
        string? targetIdString = PartyRequests.ReadStringField(Packet.RequestPayload, "playerId", "player_id");
        string? partyIdString = PartyRequests.ReadStringField(Packet.RequestPayload, "partyId", "party_id");
        if (string.IsNullOrEmpty(targetIdString) || string.IsNullOrEmpty(partyIdString))
        {
            throw new InvalidDataException("Kick request missing playerId or partyId");
        }

        Guid targetId = Guid.Parse(targetIdString);
        Guid partyId = Guid.Parse(partyIdString);
        if (targetId == ConnectionHandler.PlayerId)
        {
            throw new InvalidDataException("Kick target is the leader, use LeaveV1");
        }

        Log.Information("PARTYDIAG: KickV1 leader {LeaderId} kicking {TargetId} from {PartyId}", ConnectionHandler.PlayerId, targetId, partyIdString);
        // only from this party, and checked under its lock, so the leader can't change in between
        bool removed = await PartyMembership.RemoveFromParty(targetId, partyId, party =>
        {
            Model.PartyMember? requester = Array.Find(party.Members, m => m.PlayerId == ConnectionHandler.PlayerId);
            if (requester is null || !requester.IsLeader)
            {
                throw new InvalidDataException($"Kick requested by non-leader {ConnectionHandler.PlayerId}");
            }
        });
        if (!removed)
        {
            throw new InvalidDataException($"Kick target {targetId} is not in party {partyId}");
        }

        JsonObject removedNotif = new()
        {
            ["partyId"] = partyIdString,
            ["removalReason"] = "KICKED"
        };
        // the kicked player learns it even if they are offline now
        await SessionManager.SendToPlayerAsync(targetId,
            new WebsocketNotification(removedNotif, new SpectreRpcType("PartyRpc.RemovedV1Notification")) { Reliable = true });

        Model.Party updated = await PartyStore.GetOrThrow(partyId);
        return await PartyJson.CreatePartyMessage(updated);
    }
}