using System.Text.Json.Nodes;

using Model;
using Model.Persistence;

using Npgsql;

namespace Tests;

/// <summary>A player must not be able to change someone else's data by putting their ids in a request.</summary>
[TestClass]
public class OwnershipTests
{
    private const string VictimSteamId = "76561199999990038";
    private const string AttackerSteamId = "76561199999990039";

    private static async Task<(TestPlayer Victim, TestPlayer Attacker)> Connect()
    {
        return (await TestPlayer.ConnectAsync(VictimSteamId), await TestPlayer.ConnectAsync(AttackerSteamId));
    }

    private static async Task<Guid> OneId(string sql, Guid player)
    {
        await using NpgsqlCommand cmd = PostgresDatabase.CreateCommand(sql);
        cmd.Parameters.AddWithValue("player", player);
        return (Guid)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<JsonObject> SaveRequest(TestPlayer player, Action<JsonObject> changeSettings)
    {
        string current = await player.SendAsync("MtnPlayerDataServiceRpc.GetAllPlayerDataClientV1Request", new JsonObject { ["playerId"] = player.PlayerId.ToString() });
        JsonObject data = JsonNode.Parse(current)!["data"]!.AsObject();
        JsonObject settings = JsonNode.Parse(data["data"]!.GetValue<string>())!.AsObject();
        changeSettings(settings);
        JsonObject request = new() { ["playerId"] = player.PlayerId.ToString(), ["data"] = settings.ToJsonString() };
        foreach (string slot in new[] { "banner", "preSpray", "matchSpray", "postSpray" })
        {
            request[slot] = data[slot]!.DeepClone();
        }
        return request;
    }

    [TestMethod]
    public async Task SavingPlayerDataOnlyAffectsTheSender()
    {
        (TestPlayer victim, TestPlayer attacker) = await Connect();
        await using TestPlayer v = victim;
        await using TestPlayer a = attacker;
        double before = (await PlayerConfig.RetrieveFromDatabase(victim.PlayerId))!.MouseSensitivity;

        JsonObject request = await SaveRequest(attacker, settings => settings["mouseSensitivity"] = 42.5);
        request["playerId"] = victim.PlayerId.ToString();
        await attacker.SendAsync("MtnPlayerDataServiceRpc.SavePlayerDataForClientV1Request", request);

        Assert.AreEqual(before, (await PlayerConfig.RetrieveFromDatabase(victim.PlayerId))!.MouseSensitivity);
        Assert.AreEqual(42.5, (await PlayerConfig.RetrieveFromDatabase(attacker.PlayerId))!.MouseSensitivity);
    }

    [TestMethod]
    public async Task PlayersCannotUnlockRankedByThemselves()
    {
        (TestPlayer victim, TestPlayer attacker) = await Connect();
        await using TestPlayer v = victim;
        await using TestPlayer a = attacker;

        await attacker.SendAsync("MtnPlayerDataServiceRpc.SavePlayerDataForClientV1Request",
            await SaveRequest(attacker, settings => settings["unlockAllPlayModes"] = true));

        Assert.IsFalse((await PlayerConfig.RetrieveFromDatabase(attacker.PlayerId))!.UnlockAllPlayModes);
    }

    [TestMethod]
    [DataRow("MtnLoadoutServiceRpc.FetchPlayerWeaponLoadoutsV1Request", "weaponLoadoutData", "MtnLoadoutServiceRpc.SaveWeaponLoadoutV1Request", "weapon_loadouts")]
    [DataRow("MtnLoadoutServiceRpc.FetchPlayerOutfitLoadoutsV1Request", "loadouts", "MtnLoadoutServiceRpc.SaveOutfitLoadoutV1Request", "outfit_loadouts")]
    public async Task LoadoutsCannotBeOverwrittenByOthers(string fetchRpc, string listField, string saveRpc, string table)
    {
        (TestPlayer victim, TestPlayer attacker) = await Connect();
        await using TestPlayer v = victim;
        await using TestPlayer a = attacker;
        Guid target = await OneId($"SELECT loadout_id FROM {table} WHERE player_id = @player LIMIT 1", victim.PlayerId);

        foreach (Guid claimedOwner in new[] { attacker.PlayerId, victim.PlayerId })
        {
            string own = await attacker.SendAsync(fetchRpc, new JsonObject { ["playerId"] = attacker.PlayerId.ToString() });
            JsonObject loadout = JsonNode.Parse(own)![listField]!.AsArray()[0]!.DeepClone().AsObject();
            loadout["loadoutId"] = target.ToString();
            loadout["playerId"] = claimedOwner.ToString();
            string response = await attacker.SendAsync(saveRpc, saveRpc.Contains("Weapon") ? new JsonObject { ["weaponLoadoutData"] = loadout } : loadout);

            Assert.IsFalse(JsonNode.Parse(response)!["success"]!.GetValue<bool>(), response);
            Assert.AreEqual(victim.PlayerId, await OneId($"SELECT player_id FROM {table} WHERE loadout_id = @player", target));
        }
    }

    [TestMethod]
    public async Task ItemsOfOthersCannotBeChanged()
    {
        (TestPlayer victim, TestPlayer attacker) = await Connect();
        await using TestPlayer v = victim;
        await using TestPlayer a = attacker;
        Guid item = await OneId("SELECT instance_id FROM stackable_items WHERE owning_player_id = @player LIMIT 1", victim.PlayerId);
        long before = (await StackableItem.RetrieveFromDatabase(item))!.Amount;

        await attacker.SendAsync("InventoryRpc.UpdateItemsV0Request", new JsonObject
        {
            ["stackableItemsUpdates"] = new JsonArray(new JsonObject { ["instanceId"] = item.ToString(), ["newAmount"] = "999999" })
        });

        Assert.AreEqual(before, (await StackableItem.RetrieveFromDatabase(item))!.Amount);
    }

    [TestMethod]
    public async Task MessagesOfOthersCannotBeMarkedAsRead()
    {
        (TestPlayer victim, TestPlayer attacker) = await Connect();
        await using TestPlayer v = victim;
        await using TestPlayer a = attacker;
        Guid message = await OneId("SELECT message_id FROM client_messages WHERE player_id = @player LIMIT 1", victim.PlayerId);
        DateTimeOffset before = (await ClientMessage.RetrieveFromDatabase(message))!.ReadTime;

        await attacker.SendAsync("MtnInboxServiceRpc.MarkMessageAsReadClientV1Request", new JsonObject { ["messageId"] = message.ToString() });

        Assert.AreEqual(before, (await ClientMessage.RetrieveFromDatabase(message))!.ReadTime);
    }
}