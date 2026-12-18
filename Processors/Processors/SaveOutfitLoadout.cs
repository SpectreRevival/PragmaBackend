using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;

using Model.Persistence;

using Npgsql;

using Serilog;

namespace Processors.Processors;

public class SaveOutfitLoadout : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public SaveOutfitLoadout(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnLoadoutServiceRpc.SaveOutfitLoadoutV1Request");
    }

    // an unset slot arrives with an empty instance id, which Model.OutfitData cannot parse
    private static Packets.OutfitData NormalizeSlot(Packets.OutfitData? slot)
    {
        slot ??= new Packets.OutfitData();
        if (string.IsNullOrEmpty(slot.ItemInstanceId))
        {
            slot.ItemInstanceId = Guid.Empty.ToString();
        }
        return slot;
    }

    // the client saves slots by instance id and never sends a catalog id, which left every
    // stored slot with an empty catalog; resolve it from the owned item instead
    private static async Task<bool> ResolveSlot(NpgsqlConnection connection, Packets.OutfitData slot, Guid playerId)
    {
        if (!Guid.TryParse(slot.ItemInstanceId, out Guid instanceId) || instanceId == Guid.Empty)
        {
            return true;
        }

        Model.CustomizedInstancedItem? item = await Model.CustomizedInstancedItem.Retrieve(connection, instanceId);
        if (item is null || item.OwningPlayerId != playerId)
        {
            Log.Warning("SaveOutfitLoadout: player {PlayerId} tried to equip instance {InstanceId} they do not own", playerId, instanceId);
            return false;
        }

        slot.ItemCatalogId = item.CatalogId;
        return true;
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        Packets.OutfitLoadout req = Packet.GetPayloadAsMessage<Packets.OutfitLoadout>();
        Guid playerId = ConnectionHandler.ResolveActingPlayer(req.PlayerId);
        req.PlayerId = playerId.ToString();
        if (string.IsNullOrEmpty(req.LoadoutId))
        {
            req.LoadoutId = Guid.NewGuid().ToString();
        }
        req.HeadData = NormalizeSlot(req.HeadData);
        req.HairData = NormalizeSlot(req.HairData);
        req.FaceStyleData = NormalizeSlot(req.FaceStyleData);
        req.FaceAccessoryData = NormalizeSlot(req.FaceAccessoryData);
        req.OutfitData = NormalizeSlot(req.OutfitData);

        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        foreach (Packets.OutfitData slot in new[] { req.HeadData, req.HairData, req.FaceStyleData, req.FaceAccessoryData, req.OutfitData })
        {
            if (!await ResolveSlot(connection, slot, playerId))
            {
                return SpectreWebsocketMessage.From("{\"success\":false}");
            }
        }

        Model.OutfitLoadout saved = Model.OutfitLoadout.FromPacket(req);
        Model.OutfitLoadout? existing = await Model.OutfitLoadout.Retrieve(connection, saved.LoadoutId);
        if (existing is not null && existing.PlayerId != playerId)
        {
            Log.Warning("SaveOutfitLoadout: player {PlayerId} tried to overwrite loadout {LoadoutId} they do not own", playerId, saved.LoadoutId);
            return SpectreWebsocketMessage.From("{\"success\":false}");
        }
        await saved.Upsert(connection);
        Log.Information("SaveOutfitLoadout: saved loadout {LoadoutId} for {PlayerId}", saved.LoadoutId, playerId);
        JsonObject resJson = new()
        {
            ["success"] = true,
            ["savedLoadoutId"] = saved.LoadoutId.ToString()
        };
        return SpectreWebsocketMessage.From(resJson);
    }
}