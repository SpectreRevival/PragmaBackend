using Model;
using Model.Persistence;
using Npgsql;

namespace Tests;

/// <summary>Creates accounts the way the game does. Every test uses its own Steam ids, so each sign-in is a first one.</summary>
[TestClass]
public class SignupTests
{
    private const long FirstSteamId = 76561199999990000;

    private static string SteamId(int index)
    {
        return (FirstSteamId + index).ToString();
    }

    private static async Task<Guid> SignUp(int index)
    {
        return TestPlayer.PlayerIdFromToken(await TestPlayer.SignInAsync(SteamId(index)));
    }

    [TestMethod]
    public async Task ManySignupsDoNotRunOutOfConnections()
    {
        // each signup used to leak four connections out of a pool of 100
        for (int i = 2; i < 32; i++)
        {
            await SignUp(i);
        }
    }

    [TestMethod]
    public async Task SimultaneousSignupsGetTheirOwnItems()
    {
        Guid[] players = await Task.WhenAll(Enumerable.Range(32, 5).Select(SignUp));
        foreach (Guid player in players)
        {
            await AssertHasExactlyTheDefaultItems(player);
            Assert.AreEqual(0L, await Count(WeaponSlotsNotOwned, player), $"{player} has weapon slots pointing at items they do not own");
        }
    }

    [TestMethod]
    public async Task SigningUpTwiceAtOnceCreatesOneSetOfItems()
    {
        Guid[] players = await Task.WhenAll(SignUp(37), SignUp(37), SignUp(37));
        Assert.HasCount(1, players.Distinct());
        await AssertHasExactlyTheDefaultItems(players[0]);
        Assert.AreEqual(2L, await Count("SELECT count(*) FROM weapon_loadouts WHERE player_id = @player", players[0]));
        Assert.AreEqual(2L, await Count("SELECT count(*) FROM outfit_loadouts WHERE player_id = @player", players[0]));
    }

    private static async Task AssertHasExactlyTheDefaultItems(Guid player)
    {
        DefaultInventory defaults = DefaultInventory.Get();
        foreach ((string table, int expected) in new[]
        {
            ("stackable_items", defaults.StackableItems.Length),
            ("customized_instanced_items", defaults.CustomizedInstancedItems.Length),
            ("progression_tracking_items", defaults.ProgresionTrackingItems.Length),
            ("sponsor_tracker_items", defaults.SponsorUnlockItems.Length)
        })
        {
            Assert.AreEqual(expected, await Count($"SELECT count(*) FROM {table} WHERE owning_player_id = @player", player), $"{table} for {player}");
        }
    }

    private static async Task<long> Count(string sql, Guid player)
    {
        await using NpgsqlCommand cmd = PostgresDatabase.CreateCommand(sql);
        cmd.Parameters.AddWithValue("player", player);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private const string WeaponSlotsNotOwned = """
        SELECT count(*)
        FROM weapon_loadouts l
        CROSS JOIN LATERAL (VALUES
            (l.semi_auto_pistol), (l.suppressed_pistol), (l.auto_pistol), (l.highcal_pistol), (l.heavy_shotgun),
            (l.auto_shotgun), (l.tactical_smg), (l.rapidfire_smg), (l.suppressed_smg), (l.standard_ar),
            (l.semi_auto_ar), (l.burst_ar), (l.tactical_ar), (l.suppressed_ar), (l.heavy_ar),
            (l.highcal_mg), (l.rapidfire_mg), (l.semi_auto_sniper), (l.bolt_action_sniper), (l.melee)) AS slot (weapon)
        LEFT JOIN customized_instanced_items i
            ON i.instance_id = (slot.weapon).item_instance_id AND i.owning_player_id = l.player_id
        WHERE l.player_id = @player AND i.instance_id IS NULL
        """;
}
