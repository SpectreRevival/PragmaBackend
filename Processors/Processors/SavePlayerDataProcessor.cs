using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;

using Model;
using Model.Persistence;

using Npgsql;

using Packets;

using Serilog;

namespace Processors.Processors;

public class SavePlayerDataProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public SavePlayerDataProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnPlayerDataServiceRpc.SavePlayerDataForClientV1Request");
    }

    // the client only ever fills ItemInstanceId on these slots, never ItemCatalogId, so a slot
    // must be accepted on the instance alone or every banner/spray equip is silently dropped.
    // returns null to mean "leave the stored value alone" - an empty slot is what the client
    // sends when it could not resolve the instance locally, not a request to clear the cosmetic.
    private static async Task<Guid?> ResolveCosmeticSlot(FlatInstancedItem item, Guid playerId, string slotName)
    {
        if (!Guid.TryParse(item.ItemInstanceId, out Guid instanceId) || instanceId == Guid.Empty)
        {
            return null;
        }

        CustomizedInstancedItem? owned = await CustomizedInstancedItem.RetrieveFromDatabase(instanceId);
        if (owned is null || owned.OwningPlayerId != playerId)
        {
            Log.Warning("SavePlayerData: player {PlayerId} tried to equip {Slot} instance {InstanceId} they do not own, keeping previous value",
                playerId, slotName, instanceId);
            return null;
        }
        return instanceId;
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        try
        {
            return await ProcessSave(Packet, ConnectionHandler.ResolveActingPlayer(Packet.RequestPayload["playerId"]?.ToString() ?? ""));
        }
        catch (Exception)
        {
            Log.Warning("SAVEDIAG: SavePlayerData raw={Raw}", Packet.RequestPayload.ToJsonString());
            throw;
        }
    }

    /// <summary>Saves for the player named in the packet. Only for trusted callers such as the game server.</summary>
    public static Task<SpectreWebsocketMessage> ProcessSave(SpectreWebsocketRequest Packet)
    {
        return ProcessSave(Packet, Guid.Parse(Packet.RequestPayload["playerId"]!.GetValue<string>()));
    }

    public static async Task<SpectreWebsocketMessage> ProcessSave(SpectreWebsocketRequest Packet, Guid playerId)
    {
        JsonNode dataNode = Packet.RequestPayload["data"] ?? throw new InvalidDataException("SavePlayerData request had no data field");
        string innerJson = dataNode.GetValueKind() == JsonValueKind.String ? dataNode.GetValue<string>() : dataNode.ToJsonString();
        Packet.RequestPayload["data"] = JsonNode.Parse(innerJson);
        PlayerData packetData = Packet.GetPayloadAsMessage<PlayerData>();
        // the slots are checked first, since Modify can't wait; an empty or unknown slot keeps what is stored
        Guid? banner = await ResolveCosmeticSlot(packetData.Banner, playerId, "Banner");
        Guid? preSpray = await ResolveCosmeticSlot(packetData.PreSpray, playerId, "PreSpray");
        Guid? matchSpray = await ResolveCosmeticSlot(packetData.MatchSpray, playerId, "MatchSpray");
        Guid? postSpray = await ResolveCosmeticSlot(packetData.PostSpray, playerId, "PostSpray");
        Guid? attackerOutfit = packetData.AttackerOutfitLoadoutId != "" ? Guid.Parse(packetData.AttackerOutfitLoadoutId) : null;
        Guid? attackerWeapon = packetData.AttackerWeaponLoadoutId != "" ? Guid.Parse(packetData.AttackerWeaponLoadoutId) : null;
        Guid? defenderOutfit = packetData.DefenderOutfitLoadoutId != "" ? Guid.Parse(packetData.DefenderOutfitLoadoutId) : null;
        Guid? defenderWeapon = packetData.DefenderWeaponLoadoutId != "" ? Guid.Parse(packetData.DefenderWeaponLoadoutId) : null;
        int playerFlags = (int)Math.Round(packetData.PlayerFlags);

        Model.PlayerConfig playerCfg = Model.PlayerConfig.FromPacket(packetData.Data, playerId);
        // this unlocks ranked, so it is up to the server. the client always sends it back, modified or not.
        playerCfg.UnlockAllPlayModes = (await Model.PlayerConfig.RetrieveFromDatabase(playerId))?.UnlockAllPlayModes ?? false;
        await playerCfg.SyncToDatabase();
        await Model.CrosshairConfig.FromPacket(packetData.Data.CrosshairConfig, playerId).SyncToDatabase();
        await Model.SubtitleUserSettings.FromPacket(packetData.Data.SubtitleUserSettings, playerId).SyncToDatabase();
        await Model.ColorVisionConfig.FromPacket(packetData.Data.ColorVisionConfig, playerId).SyncToDatabase();
        await Model.GamepadConfig.FromPacket(packetData.Data.GamepadConfig, playerId).SyncToDatabase();

        // the game and the game server can both save at once; Modify applies this on top of whatever the other wrote
        await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
        {
            await Model.ProfileData.Modify(connection, playerId, profile =>
            {
                profile.BannerItemId = banner ?? profile.BannerItemId;
                profile.PreSprayItemId = preSpray ?? profile.PreSprayItemId;
                profile.MatchSprayItemId = matchSpray ?? profile.MatchSprayItemId;
                profile.PostSprayItemId = postSpray ?? profile.PostSprayItemId;
                profile.AttackerOutfitLoadoutId = attackerOutfit ?? profile.AttackerOutfitLoadoutId;
                profile.AttackerWeaponLoadoutId = attackerWeapon ?? profile.AttackerWeaponLoadoutId;
                profile.DefenderOutfitLoadoutId = defenderOutfit ?? profile.DefenderOutfitLoadoutId;
                profile.DefenderWeaponLoadoutId = defenderWeapon ?? profile.DefenderWeaponLoadoutId;
                profile.PlayerFlags = playerFlags;
            });
        }

        Log.Information("SavePlayerData: saved for {PlayerId}", playerId);
        return SpectreWebsocketMessage.From("{\"success\":true}");
    }
}