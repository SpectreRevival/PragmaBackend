using Serilog;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using Processors.Sessions;

namespace Processors.Party;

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
        Model.Party party = await PartyService.GetPartyOrThrow(partyIdString);
        Model.PartyMember? requester = Array.Find(party.Members, m => m.PlayerId == ConnectionHandler.PlayerId);
        if (requester is null || !requester.IsLeader)
        {
            throw new InvalidDataException($"Kick requested by non-leader {ConnectionHandler.PlayerId}");
        }
        if (targetId == ConnectionHandler.PlayerId)
        {
            throw new InvalidDataException("Kick target is the leader, use LeaveV1");
        }

        Log.Information("PARTYDIAG: KickV1 leader {LeaderId} kicking {TargetId} from {PartyId}", ConnectionHandler.PlayerId, targetId, partyIdString);
        // only from this party: the leader of one party can't take a player out of another
        if (!await PartyService.RemoveFromParty(targetId, party.PartyId))
        {
            throw new InvalidDataException($"Kick target {targetId} is not in party {party.PartyId}");
        }

        JsonObject removedNotif = new()
        {
            ["partyId"] = partyIdString,
            ["removalReason"] = "KICKED"
        };
        await SessionManager.SendToPlayerAsync(targetId,
            new SpectreRpcType("PartyRpc.RemovedV1Notification"), removedNotif.ToJsonString());

        Model.Party updated = await PartyService.GetPartyOrThrow(partyIdString);
        return await PartyJson.CreatePartyMessage(updated);
    }
}
