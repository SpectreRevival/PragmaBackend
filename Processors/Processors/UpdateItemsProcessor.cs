using System.Diagnostics.CodeAnalysis;

using Model;
using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class UpdateItemsProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public UpdateItemsProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("InventoryRpc.UpdateItemsV0Request");
    }

    private static Packets.InstancedItem ConvertCustomizedInstanced(CustomizedInstancedItem item)
    {
        Packets.InstancedItem ret = new()
        {
            InstanceId = item.InstanceId.ToString(),
            CatalogId = item.CatalogId
        };
        ret.Ext.Viewed = item.Viewed;
        InstancedCustomizationData altData = new();
        foreach (Model.AlterationChannel altChannel in item.AlterationChannels)
        {
            Packets.AlterationChannel newChannel = new()
            {
                ChannelId = altChannel.ChannelId
            };
            newChannel.OwnedAlterations.AddRange(altChannel.Alterations);
            altData.InstancedAlterationChannels.Add(newChannel);
        }
        ret.Ext.InstancedCustomizationData = altData;
        return ret;
    }

    private static async Task<Packets.InstancedItem> ConvertIndividualProg(IndividualTrackedProgression prog)
    {
        Packets.InstancedItem ret = new()
        {
            InstanceId = prog.PlayerId.ToString(),
            CatalogId = "MtnManualItem:ProgressionTracker"
        };
        ret.Ext.TrackedProgression = await prog.AssemblePacketIndividualProgression();
        return ret;
    }

    private static void EnsureOwned([NotNull] IOwnedItem? item, string instanceId, SpectreWebsocket connection)
    {
        if (item is null || !connection.MayActFor(item.OwningPlayerId))
        {
            throw new InvalidDataException($"Player {connection.PlayerId} does not own an item with instance id {instanceId}");
        }
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        UpdateItemsRequest req = Packet.GetPayloadAsMessage<UpdateItemsRequest>();
        UpdateItemsResponse res = new();
        InventorySegment segment = new();
        InventoryDelta delta = new();
        res.Segment = segment;
        res.Delta = delta;
        foreach (InstancedItemUpdate? instancedItemUpdate in req.InstancedItemUpdates)
        {
            if (instancedItemUpdate.Ext.ProgressionTrackerUpdate != null)
            {
                IndividualTrackedProgression prog = await IndividualTrackedProgression.RetrieveFromDatabase(ConnectionHandler.PlayerId);
                Packets.InstancedItem init = await ConvertIndividualProg(prog);
                InstancedDelta itemDelta = new()
                {
                    Initial = init
                };
                Guid endorsement = Guid.Parse(instancedItemUpdate.Ext.ProgressionTrackerUpdate.NewActiveEndorsement);
                await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
                {
                    prog = await IndividualTrackedProgression.Modify(connection, prog.PlayerId, p => p.ActiveEndorsement = endorsement);
                }
                Packets.InstancedItem final = await ConvertIndividualProg(prog);
                segment.Instanced.Add(final);
                itemDelta.CatalogId = "MtnManualItem:ProgressionTracker";
                itemDelta.Operation = "UPDATED";
                itemDelta.Final = final;
                delta.Instanced.Add(itemDelta);
            }
            else if (instancedItemUpdate.Ext.SetViewed)
            {
                CustomizedInstancedItem? item = await CustomizedInstancedItem.RetrieveFromDatabase(Guid.Parse(instancedItemUpdate.InstanceId));
                EnsureOwned(item, instancedItemUpdate.InstanceId, ConnectionHandler);
                InstancedDelta itemDelta = new()
                {
                    Initial = ConvertCustomizedInstanced(item)
                };
                await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
                {
                    item = await CustomizedInstancedItem.Modify(connection, item.InstanceId, i => i.Viewed = true);
                }
                Packets.InstancedItem final = ConvertCustomizedInstanced(item);
                segment.Instanced.Add(final);
                itemDelta.CatalogId = item.CatalogId;
                itemDelta.Operation = "UPDATED";
                itemDelta.Final = final;
                delta.Instanced.Add(itemDelta);
            }
        }
        foreach (StackedItemUpdate? stackableItemUpdate in req.StackableItemsUpdates)
        {
            Model.StackableItem? item = await Model.StackableItem.RetrieveFromDatabase(Guid.Parse(stackableItemUpdate.InstanceId));
            EnsureOwned(item, stackableItemUpdate.InstanceId, ConnectionHandler);
            Packets.StackableItem init = item.ToPacket();
            StackableDelta itemDelta = new()
            {
                Initial = init
            };
            long amount = long.Parse(stackableItemUpdate.NewAmount);
            await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
            {
                item = await Model.StackableItem.Modify(connection, item.InstanceId, i => i.Amount = amount);
            }
            Packets.StackableItem final = item.ToPacket();
            segment.Stackables.Add(final);
            itemDelta.CatalogId = item.CatalogId;
            itemDelta.Final = final;
            itemDelta.Operation = "UPDATED";
            delta.Stackables.Add(itemDelta);
        }
        // added in the database, so two updates at once both count
        await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
        {
            await Model.ProfileData.Increment(connection, ConnectionHandler.PlayerId, inventoryVersion: 1);
        }
        // TODO: Send InventoryUpdated notification
        return SpectreWebsocketMessage.From(res);
    }
}