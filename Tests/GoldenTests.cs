using Model;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Tests;

/// <summary>
/// Plays a fixed session with two fresh accounts and compares everything the server sends with the files in
/// Tests/golden. They describe the API the game client sees, so a refactor must leave them unchanged.
/// After an intended change, run with UPDATE_GOLDEN=1 and review the diff of the files.
/// </summary>
[TestClass]
public class GoldenTests
{
    private const string AliceSteamId = "76561199999990000";
    private const string BobSteamId = "76561199999990001";
    private static readonly Guid MatchId = Guid.Parse("a1a1a1a1-0000-4000-8000-000000000001");

    private static readonly bool Update = Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1";

    private readonly Dictionary<Guid, string> ids = [];
    private readonly Dictionary<string, string> text = [];
    private readonly List<string> failures = [];
    private readonly HashSet<string> seen = [];
    private TestPlayer alice = null!;
    private TestPlayer bob = null!;

    [TestMethod]
    public async Task RpcOutputMatchesGoldenFiles()
    {
        await using (alice = await TestPlayer.ConnectAsync(AliceSteamId))
        await using (bob = await TestPlayer.ConnectAsync(BobSteamId))
        {
            ids[alice.PlayerId] = "<alice>";
            ids[bob.PlayerId] = "<bob>";
            text[AliceSteamId] = "<alice-steam-id>";
            text[BobSteamId] = "<bob-steam-id>";

            await PlayerData();
            await Loadouts();
            await Items();
            await Inbox();
            await Social();
            await MatchHistory();
            await Parties();
        }

        foreach (string stale in Directory.EnumerateFiles(GoldenDirectory(), "*.txt").Where(f => !seen.Contains(Path.GetFileName(f))))
        {
            failures.Add($"{Path.GetFileName(stale)} is no longer produced by this test");
        }
        Assert.IsEmpty(failures, string.Join("\n\n", failures));
    }

    private async Task PlayerData()
    {
        JsonObject self = new() { ["playerId"] = alice.PlayerId.ToString() };
        await Step("player-01-login-data", "GameDataRpc.GetLoginDataV3Request", new JsonObject());
        string before = await Step("player-02-all-data", "MtnPlayerDataServiceRpc.GetAllPlayerDataClientV1Request", self);
        await Step("player-03-matchmaking", "MtnPlayerDataServiceRpc.GetMatchmakingDataClientV1Request", self);
        await Step("player-04-legacy", "MtnPlayerDataServiceRpc.GetPlayerLegacyDataV1Request", new JsonObject());
        await Step("player-05-bulk-profiles", "MtnPlayerDataServiceRpc.GetBulkProfileDataClientV1Request",
            new JsonObject { ["playerIds"] = new JsonArray(alice.PlayerId.ToString(), bob.PlayerId.ToString()) });

        // the client reads its data, changes a few settings and sends the same document back
        JsonObject data = JsonNode.Parse(before)!["data"]!.AsObject();
        JsonObject settings = JsonNode.Parse(data["data"]!.GetValue<string>())!.AsObject();
        settings["mouseSensitivity"] = 1.75;
        settings["voiceChatInputAudioDevice"] = "Headset (USB Audio)";
        settings["enabledTextStats"] = new JsonArray("kills", "assists");
        settings["crosshairConfig"]!["version"] = 7;
        JsonObject save = new()
        {
            ["playerId"] = alice.PlayerId.ToString(),
            ["data"] = settings.ToJsonString(),
            ["playerFlags"] = 3,
            ["attackerOutfitLoadoutId"] = data["attackerOutfitLoadoutId"]!.DeepClone(),
            ["banner"] = data["banner"]!.DeepClone(),
            ["preSpray"] = data["preSpray"]!.DeepClone(),
            ["matchSpray"] = data["matchSpray"]!.DeepClone(),
            ["postSpray"] = data["postSpray"]!.DeepClone()
        };
        await Step("player-06-save", "MtnPlayerDataServiceRpc.SavePlayerDataForClientV1Request", save);
        await Step("player-07-all-data-after-save", "MtnPlayerDataServiceRpc.GetAllPlayerDataClientV1Request", self);
    }

    private async Task Loadouts()
    {
        JsonObject self = new() { ["playerId"] = alice.PlayerId.ToString() };
        string outfits = await Step("loadout-01-outfits", "MtnLoadoutServiceRpc.FetchPlayerOutfitLoadoutsV1Request", self);
        string weapons = await Step("loadout-02-weapons", "MtnLoadoutServiceRpc.FetchPlayerWeaponLoadoutsV1Request", self);

        JsonArray allOutfits = JsonNode.Parse(outfits)!["loadouts"]!.AsArray();
        JsonObject outfit = allOutfits.OrderBy(o => o!["headData"]!["itemCatalogId"]!.GetValue<string>(), StringComparer.Ordinal).First()!.DeepClone().AsObject();
        outfit["headData"] = new JsonObject { ["itemInstanceId"] = "" };
        await Step("loadout-03-save-outfit", "MtnLoadoutServiceRpc.SaveOutfitLoadoutV1Request", outfit);
        await Step("loadout-04-outfits-after-save", "MtnLoadoutServiceRpc.FetchPlayerOutfitLoadoutsV1Request", self);

        JsonObject weapon = JsonNode.Parse(weapons)!["weaponLoadoutData"]!.AsArray()[0]!.DeepClone().AsObject();
        weapon["meleeData"]!["alterationData"] = new JsonArray(new JsonObject { ["channelId"] = "Color", ["alterationId"] = "Option1" });
        await Step("loadout-05-save-weapon", "MtnLoadoutServiceRpc.SaveWeaponLoadoutV1Request", new JsonObject { ["weaponLoadoutData"] = weapon });
        await Step("loadout-06-weapons-after-save", "MtnLoadoutServiceRpc.FetchPlayerWeaponLoadoutsV1Request", self);
    }

    private async Task Items()
    {
        string inventory = await Step("items-01-inventory", "InventoryRpc.GetInventoryV2Request", new JsonObject());
        JsonNode full = JsonNode.Parse(inventory)!["full"]!;
        string stackable = FirstInstance(full["stackables"]!.AsArray());
        string instanced = FirstInstance(new JsonArray(full["instanced"]!.AsArray()
            .Where(i => i!["ext"]!["instancedCustomizationData"] is JsonObject).Select(i => i!.DeepClone()).ToArray()));

        await Step("items-02-set-amount", "InventoryRpc.UpdateItemsV0Request", new JsonObject
        {
            ["stackableItemsUpdates"] = new JsonArray(new JsonObject { ["instanceId"] = stackable, ["newAmount"] = "1234" })
        });
        await Step("items-03-set-viewed", "InventoryRpc.UpdateItemsV0Request", new JsonObject
        {
            ["instancedItemUpdates"] = new JsonArray(new JsonObject { ["instanceId"] = instanced, ["ext"] = new JsonObject { ["setViewed"] = true } })
        });
        await Step("items-04-inventory-after", "InventoryRpc.GetInventoryV2Request", new JsonObject());
    }

    private static string FirstInstance(JsonArray items)
    {
        return items.OrderBy(i => i!["catalogId"]!.GetValue<string>(), StringComparer.Ordinal).First()!["instanceId"]!.GetValue<string>();
    }

    private async Task Inbox()
    {
        string messages = await Step("inbox-01-messages", "MtnInboxServiceRpc.GetMessagesClientV1Request", new JsonObject());
        string messageId = JsonNode.Parse(messages)!["messages"]!.AsArray()[0]!["messageId"]!.GetValue<string>();
        await Step("inbox-02-mark-read", "MtnInboxServiceRpc.MarkMessageAsReadClientV1Request", new JsonObject { ["messageId"] = messageId });
        await Step("inbox-03-messages-after", "MtnInboxServiceRpc.GetMessagesClientV1Request", new JsonObject());
    }

    private async Task Social()
    {
        await Step("social-01-display-name", "AccountRpc.GetDisplayNameForPragmaPlayerIdV1Request", new JsonObject { ["pragmaPlayerId"] = bob.PlayerId.ToString() });
        await Step("social-02-identities", "AccountRpc.GetPlayerIdentitiesByProviderAccountIdsV1Request", new JsonObject
        {
            ["providerAccountIds"] = new JsonArray(
                new JsonObject { ["idProviderType"] = "STEAM", ["providerAccountId"] = BobSteamId },
                new JsonObject { ["idProviderType"] = "STEAM", ["providerAccountId"] = "1" })
        });

        // friend requests are not implemented yet, so make them friends directly
        FriendsList friends = (await FriendsList.RetrieveFromDatabase(alice.PlayerId))!;
        friends.Friends = [bob.PlayerId];
        await friends.SyncToDatabase();

        await Step("social-03-friend-list", "FriendRpc.GetFriendListAndRegisterOnlineV1Request", new JsonObject());
        await Step("social-04-set-presence", "FriendRpc.SetPresenceV1Request", new JsonObject { ["basicPresence"] = "Offline" });
        await Step("social-05-update-presence", "MtnPlayerPresenceServiceRpc.UpdatePresenceForPlayerV1Request", new JsonObject
        {
            ["playerPresence"] = new JsonObject { ["isOnline"] = true, ["mainPresenceId"] = 2, ["presenceContext"] = "In Menu" }
        });
        await Step("social-06-presence-keeps-context", "FriendRpc.SetPresenceV1Request", new JsonObject { ["basicPresence"] = "Online" });
        await Step("social-07-heartbeat", "PlayerSessionRpc.HeartbeatV1Request", new JsonObject());
        await Step("social-08-beacons", "MtnBeaconServiceRpc.GetBeaconEndpointsV1Request", new JsonObject { ["type"] = "hathora" });
        await Step("social-09-crew", "MtnCrewServiceRpc.GetCrewByPlayerIdV1Request", new JsonObject { ["playerId"] = alice.PlayerId.ToString() });
        await Step("social-10-crew-end-of-match", "MtnCrewServiceRpc.GetCrewEndOfMatchDataV2Request", new JsonObject());
    }

    private async Task MatchHistory()
    {
        MatchHistoryTeamData Team(int number, Guid playerId, string name)
        {
            MatchHistoryPlayerData player = (MatchHistoryPlayerData)GoldenValues.Create(typeof(MatchHistoryPlayerData));
            player.MatchId = MatchId;
            player.TeamNumber = number;
            player.PlayerId = playerId;
            player.SavedPlayerName = name;
            MatchHistoryTeamData team = (MatchHistoryTeamData)GoldenValues.Create(typeof(MatchHistoryTeamData));
            team.MatchId = MatchId;
            team.TeamNumber = number;
            team.PlayerData = [player];
            return team;
        }

        MatchHistoryData match = new(MatchId, DateTimeOffset.FromUnixTimeMilliseconds(1740507440512), "ranked", "Standard", "Skyway", true,
            "uscentral-1", true, false, [bob.PlayerId], -1, [Team(0, alice.PlayerId, "Alice \"A\" One"), Team(1, bob.PlayerId, "Bob")]);
        await match.SyncToDatabase();

        await Step("match-01-by-id", "MtnMatchHistoryServiceRpc.GetMatchHistoryByMatchIdClientV1Request", new JsonObject { ["matchId"] = MatchId.ToString() });
        await Step("match-02-by-player", "MtnMatchHistoryServiceRpc.GetMatchHistoryByPlayerIdClientV1Request", new JsonObject
        {
            ["playerId"] = alice.PlayerId.ToString(), ["limit"] = 10, ["startDate"] = "1740000000000", ["endDate"] = "1741000000000"
        });
    }

    private async Task Parties()
    {
        JsonObject create = new()
        {
            ["createRequestExt"] = new JsonObject { ["lobbyMode"] = "standard_casual", ["version"] = "200000", ["region"] = "us", ["standard"] = new JsonObject { ["mode"] = "Standard" } },
            ["playerJoinRequestExt"] = new JsonObject { ["version"] = "200000", ["region"] = "us" },
            ["preferredGameServerZones"] = new JsonArray("uscentral-1", "useast-1")
        };
        string party = await Step("party-01-create", "PartyRpc.CreateV1Request", create);
        JsonNode created = JsonNode.Parse(party)!["party"]!;
        string partyId = created["partyId"]!.GetValue<string>();
        string inviteCode = created["inviteCode"]!.GetValue<string>();

        await Step("party-02-update", "PartyRpc.UpdatePartyV1Request", new JsonObject
        {
            ["partyId"] = partyId,
            ["requestExt"] = new JsonObject { ["pool"] = "ranked", ["lobbyMode"] = "standard_ranked", ["version"] = "200001", ["region"] = "eu", ["useTeamMmr"] = true }
        });
        await Step("party-03-update-player", "PartyRpc.UpdatePartyPlayerV1Request", new JsonObject
        {
            ["partyId"] = partyId, ["requestExt"] = new JsonObject { ["preferredTeam"] = "TEAM1", ["version"] = "200002", ["region"] = "eu" }
        });
        await Step("party-04-ready", "PartyRpc.SetReadyStateV1Request", new JsonObject { ["partyId"] = partyId, ["ready"] = true });

        async Task<string> Invite(string name)
        {
            string sent = await Step(name, "PartyRpc.SendInviteV1Request", new JsonObject
            {
                ["partyId"] = partyId, ["inviteePlayerId"] = bob.PlayerId.ToString(), ["extPartyInviteData"] = new JsonObject { ["blob"] = "hello" }
            });
            return JsonNode.Parse(sent)!["inviteId"]!.GetValue<string>();
        }
        await BobStep("party-06-invite-declined", "PartyRpc.RespondToInviteV1Request", new JsonObject { ["inviteId"] = await Invite("party-05-invite"), ["accepted"] = false });
        await BobStep("party-08-invite-accepted", "PartyRpc.RespondToInviteV1Request", new JsonObject { ["inviteId"] = await Invite("party-07-invite-again"), ["accepted"] = true });
        await BobStep("party-09-member-ready", "PartyRpc.SetReadyStateV1Request", new JsonObject { ["partyId"] = partyId, ["ready"] = true });
        await Step("party-10-custom-game", "PartyRpc.UpdatePartyV1Request", new JsonObject
        {
            ["partyId"] = partyId,
            ["requestExt"] = new JsonObject { ["pool"] = "custom", ["lobbyMode"] = "custom", ["custom"] = new JsonObject { ["map"] = "Skyway", ["mode"] = "Standard", ["overtimeType"] = "Default" } }
        });
        await Step("party-11-enter-matchmaking", "PartyRpc.EnterMatchmakingV1Request", new JsonObject { ["partyId"] = partyId });
        await Step("party-12-kick", "PartyRpc.KickV1Request", new JsonObject { ["partyId"] = partyId, ["playerId"] = bob.PlayerId.ToString() });

        // invite codes are random letters, so they are replaced by a label
        text[$"\"{inviteCode}\""] = "\"<invite-code>\"";
        await BobStep("party-13-join-by-code", "PartyRpc.JoinWithInviteCodeV1Request", new JsonObject { ["inviteCode"] = inviteCode });
        await BobStep("party-14-leave", "PartyRpc.LeaveV1Request", new JsonObject());
        await BobStep("party-15-join-by-id", "PartyRpc.JoinWithPartyIdV1Request", new JsonObject { ["partyId"] = partyId });
        await Step("party-16-leader-leaves", "PartyRpc.LeaveV1Request", new JsonObject());
        await BobStep("party-17-last-member-leaves", "PartyRpc.LeaveV1Request", new JsonObject());
        await BobStep("party-18-join-deleted-party", "PartyRpc.JoinWithPartyIdV1Request", new JsonObject { ["partyId"] = partyId });
    }

    private Task<string> Step(string name, string rpcType, JsonObject request)
    {
        return Run(name, "alice", alice, bob, rpcType, request);
    }

    private Task<string> BobStep(string name, string rpcType, JsonObject request)
    {
        return Run(name, "bob", bob, alice, rpcType, request);
    }

    private async Task<string> Run(string name, string senderName, TestPlayer sender, TestPlayer other, string rpcType, JsonObject request)
    {
        string response = await sender.SendAsync(rpcType, request);
        if (rpcType == "PartyRpc.CreateV1Request")
        {
            text[$"\"{JsonNode.Parse(response)!["party"]!["inviteCode"]!.GetValue<string>()}\""] = "\"<invite-code>\"";
        }

        StringBuilder output = new();
        output.Append($"{senderName} -> {rpcType}\n\nresponse: {Normalize(response)}\n");
        foreach (string notification in await sender.TakeNotificationsAsync())
        {
            output.Append($"\npushed to {senderName}: {Normalize(notification)}\n");
        }
        foreach (string notification in await other.TakeNotificationsAsync())
        {
            output.Append($"\npushed to {(senderName == "alice" ? "bob" : "alice")}: {Normalize(notification)}\n");
        }
        Compare(name, output.ToString());
        return response;
    }

    private string Normalize(string json)
    {
        return GoldenNormalizer.Normalize(json, ids, text);
    }

    private void Compare(string name, string actual)
    {
        string file = Path.Combine(GoldenDirectory(), name + ".txt");
        seen.Add(Path.GetFileName(file));
        if (Update)
        {
            File.WriteAllText(file, actual);
            return;
        }
        if (!File.Exists(file))
        {
            failures.Add($"{name}: no golden file, run with UPDATE_GOLDEN=1 to record it");
            return;
        }
        string[] expectedLines = File.ReadAllText(file).ReplaceLineEndings("\n").Split('\n');
        string[] actualLines = actual.Split('\n');
        int line = expectedLines.Zip(actualLines).TakeWhile(pair => pair.First == pair.Second).Count();
        if (line < expectedLines.Length || line < actualLines.Length)
        {
            failures.Add($"{name} differs at line {line + 1}\n  expected: {expectedLines.ElementAtOrDefault(line)}\n  actual:   {actualLines.ElementAtOrDefault(line)}");
        }
    }

    private static string GoldenDirectory([CallerFilePath] string thisFile = "")
    {
        return Path.Combine(Path.GetDirectoryName(thisFile)!, "golden");
    }
}

/// <summary>Builds objects whose values depend only on the parameter names, so they are the same on every run.</summary>
internal static class GoldenValues
{
    public static object Create(Type type)
    {
        System.Reflection.ConstructorInfo constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        return constructor.Invoke(constructor.GetParameters().Select((p, i) => Value(p.ParameterType, p.Name!, i + 1)).ToArray());
    }

    private static object Value(Type type, string name, int position)
    {
        return type == typeof(Guid) ? new Guid(position, 0, 0, new byte[8])
            : type == typeof(int) ? position
            : type == typeof(bool) ? position % 2 == 0
            : type == typeof(string) ? name
            : type == typeof(string[]) ? new[] { name, name }
            : type.IsArray ? Array.CreateInstance(type.GetElementType()!, 0)
            : throw new NotSupportedException($"{name}: {type}");
    }
}
