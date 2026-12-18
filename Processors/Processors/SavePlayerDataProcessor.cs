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
    private static async Task<Guid?> ResolveCosmeticSlot(NpgsqlConnection connection, FlatInstancedItem item, Guid playerId, string slotName)
    {
        if (!Guid.TryParse(item.ItemInstanceId, out Guid instanceId) || instanceId == Guid.Empty)
        {
            return null;
        }

        CustomizedInstancedItem? owned = await CustomizedInstancedItem.Retrieve(connection, instanceId);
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

    private static async Task SendPartyToOtherMembers(Guid partyId, Guid playerId)
    {
        try
        {
            // a new version, or the game keeps the party it has
            Model.Party party = await Parties.PartyStore.Change(partyId, p => p.Version++);
            await Parties.PartyJson.NotifyOtherMembersBestEffort(party, playerId, await Parties.PartyJson.BuildPartyJson(party));
        }
        catch (Exception ex)
        {
            Log.Warning("SavePlayerData: could not send the new banner of {PlayerId} to party {PartyId}: {Message}", playerId, partyId, ex.Message);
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
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        // the slots are checked first, since Modify can't wait; an empty or unknown slot keeps what is stored
        Guid? banner = await ResolveCosmeticSlot(connection, packetData.Banner, playerId, "Banner");
        Guid? preSpray = await ResolveCosmeticSlot(connection, packetData.PreSpray, playerId, "PreSpray");
        Guid? matchSpray = await ResolveCosmeticSlot(connection, packetData.MatchSpray, playerId, "MatchSpray");
        Guid? postSpray = await ResolveCosmeticSlot(connection, packetData.PostSpray, playerId, "PostSpray");
        Guid? attackerOutfit = packetData.AttackerOutfitLoadoutId != "" ? Guid.Parse(packetData.AttackerOutfitLoadoutId) : null;
        Guid? attackerWeapon = packetData.AttackerWeaponLoadoutId != "" ? Guid.Parse(packetData.AttackerWeaponLoadoutId) : null;
        Guid? defenderOutfit = packetData.DefenderOutfitLoadoutId != "" ? Guid.Parse(packetData.DefenderOutfitLoadoutId) : null;
        Guid? defenderWeapon = packetData.DefenderWeaponLoadoutId != "" ? Guid.Parse(packetData.DefenderWeaponLoadoutId) : null;
        int playerFlags = (int)Math.Round(packetData.PlayerFlags);

        // UnlockAllPlayModes unlocks ranked, so it is up to the server. the client always sends it back, modified or not.
        // Modify keeps the stored value, which also can't overwrite a change of it made while this runs, and a player
        // without a stored config starts with it off.
        Model.PlayerConfig fromClient = Model.PlayerConfig.FromPacket(packetData.Data, playerId);
        await Model.PlayerConfig.Modify(connection, playerId, stored =>
        {
            bool unlockAllPlayModes = stored.UnlockAllPlayModes;
            foreach (Column<Model.PlayerConfig> column in Model.PlayerConfig.Table.Values)
            {
                column.CopyValue(fromClient, stored);
            }
            stored.UnlockAllPlayModes = unlockAllPlayModes;
        }, () =>
        {
            Model.PlayerConfig created = Model.PlayerConfig.FromPacket(packetData.Data, playerId);
            created.UnlockAllPlayModes = false;
            return created;
        });
        await Model.CrosshairConfig.FromPacket(packetData.Data.CrosshairConfig, playerId).Upsert(connection);
        await Model.SubtitleUserSettings.FromPacket(packetData.Data.SubtitleUserSettings, playerId).Upsert(connection);
        await Model.ColorVisionConfig.FromPacket(packetData.Data.ColorVisionConfig, playerId).Upsert(connection);
        await Model.GamepadConfig.FromPacket(packetData.Data.GamepadConfig, playerId).Upsert(connection);

        // the game and the game server can both save at once; Modify applies this on top of whatever the other wrote
        bool bannerChanged = false;
        await Model.ProfileData.Modify(connection, playerId, profile =>
        {
            bannerChanged = banner is Guid newBanner && newBanner != profile.BannerItemId;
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

        // the other members of the party show the banner
        if (bannerChanged && await Parties.PartyStore.FindPartyOf(connection, playerId) is Guid partyId)
        {
            await SendPartyToOtherMembers(partyId, playerId);
        }

        Log.Information("SavePlayerData: saved for {PlayerId}", playerId);
        return SpectreWebsocketMessage.From("{\"success\":true}");
    }
}