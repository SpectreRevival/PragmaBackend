using System.Diagnostics.CodeAnalysis;

using Model;
using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class GetInventoryV2Processor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public GetInventoryV2Processor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("InventoryRpc.GetInventoryV2Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        Inventory resFinal = new();
        FullInventory res = new();
        // one query per kind of item, on one connection, instead of one per item
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        const string ownedByPlayer = "owning_player_id = $1";
        foreach (Model.StackableItem item in await Model.StackableItem.RetrieveWhere(connection, ownedByPlayer, ConnectionHandler.PlayerId))
        {
            res.Stackables.Add(item.ToPacket());
        }
        foreach (CustomizedInstancedItem item in await CustomizedInstancedItem.RetrieveWhere(connection, ownedByPlayer, ConnectionHandler.PlayerId))
        {
            res.Instanced.Add(item.ToPacket());
        }
        foreach (ProgressionTrackingItem item in await ProgressionTrackingItem.RetrieveWhere(connection, ownedByPlayer, ConnectionHandler.PlayerId))
        {
            res.Instanced.Add(item.ToPacket());
        }
        IReadOnlyList<SponsorUnlockTrackerItem> sponsors = [.. await SponsorUnlockTrackerItem.RetrieveWhere(connection, ownedByPlayer, ConnectionHandler.PlayerId)];
        if (Hooks.ServerHooks.Inventory is Hooks.IInventoryHooks hooks)
        {
            sponsors = hooks.Sponsors(sponsors, ConnectionHandler);
        }
        foreach (SponsorUnlockTrackerItem item in sponsors)
        {
            res.Instanced.Add(item.ToPacket());
        }
        Model.TeamTrackedProgression teamProg = (await Model.TeamTrackedProgression.Retrieve(connection, ConnectionHandler.PlayerId))!;
        res.Instanced.Add(teamProg.ToProgressionTrackerItem());
        Model.IndividualTrackedProgression individualProg = (await Model.IndividualTrackedProgression.Retrieve(connection, ConnectionHandler.PlayerId))!;
        res.Instanced.Add(await individualProg.ToProgressionTrackerItem(connection));
        res.Version = (await Model.ProfileData.Retrieve(connection, ConnectionHandler.PlayerId))!.InventoryVersion.ToString();
        resFinal.Full = res;
        return SpectreWebsocketMessage.From(resFinal);
    }
}