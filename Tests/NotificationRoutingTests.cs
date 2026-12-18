using System.Text.Json.Nodes;

namespace Tests;

/// <summary>
/// The game opens two sockets per player, one for GAME and one for SOCIAL. A notification has to arrive once, on the
/// socket of the backend its service lives on, and a newer socket of the same backend replaces the older.
/// </summary>
[TestClass]
public class NotificationRoutingTests
{
    private const string LeaderSteamId = "76561199999990190";
    private const string MemberSteamId = "76561199999990191";

    [TestMethod]
    public async Task APartyNotificationArrivesOnlyOnThePartySocket()
    {
        await using TestPlayer leader = await TestPlayer.ConnectAsync(LeaderSteamId);
        await using TestPlayer memberGame = await TestPlayer.ConnectAsync(MemberSteamId);
        await using TestPlayer memberSocial = await TestPlayer.ConnectAsync(MemberSteamId, social: true);
        Assert.AreEqual(memberGame.PlayerId, memberSocial.PlayerId, "two sockets of one player");

        await memberSocial.SendAsync("FriendRpc.GetFriendListAndRegisterOnlineV1Request", new JsonObject());
        JsonNode party = JsonNode.Parse(await leader.SendAsync("PartyRpc.CreateV1Request", new JsonObject()))!["party"]!;
        string partyId = party["partyId"]!.GetValue<string>();
        try
        {
            await memberGame.SendAsync("PartyRpc.JoinWithInviteCodeV1Request", new JsonObject { ["inviteCode"] = party["inviteCode"]!.GetValue<string>() });
            await memberGame.TakeNotificationsAsync();
            await memberSocial.TakeNotificationsAsync();

            await leader.SendAsync("PartyRpc.SetReadyStateV1Request", new JsonObject { ["partyId"] = partyId, ["ready"] = true });
            await leader.TakeNotificationsAsync();

            List<string> onGame = await memberGame.TakeNotificationsAsync();
            List<string> onSocial = await memberSocial.TakeNotificationsAsync();
            Assert.AreEqual(1, onGame.Count(n => n.Contains("PartyRpc.PartyDetailsV1Notification")), string.Join("\n", onGame));
            Assert.AreEqual(0, onSocial.Count(n => n.Contains("PartyRpc.")), string.Join("\n", onSocial));
        }
        finally
        {
            await memberGame.SendAsync("PartyRpc.LeaveV1Request", new JsonObject());
            await leader.SendAsync("PartyRpc.LeaveV1Request", new JsonObject());
        }
    }

    [TestMethod]
    public async Task ASecondGameSocketReplacesTheFirst()
    {
        await using TestPlayer stale = await TestPlayer.ConnectAsync(LeaderSteamId);
        await stale.SendAsync("PlayerSessionRpc.HeartbeatV1Request", new JsonObject());
        await using TestPlayer fresh = await TestPlayer.ConnectAsync(LeaderSteamId);

        await fresh.SendAsync("PlayerSessionRpc.HeartbeatV1Request", new JsonObject());
        await Assert.ThrowsAsync<System.Net.WebSockets.WebSocketException>(async () => await stale.SendAsync("PlayerSessionRpc.HeartbeatV1Request", new JsonObject()));
    }

    [TestMethod]
    public async Task AnInviteToAnOfflinePlayerArrivesWhenTheyConnect()
    {
        Guid invitee = TestPlayer.PlayerIdFromToken(await TestPlayer.SignInAsync(MemberSteamId));
        await using TestPlayer leader = await TestPlayer.ConnectAsync(LeaderSteamId);
        JsonNode party = JsonNode.Parse(await leader.SendAsync("PartyRpc.CreateV1Request", new JsonObject()))!["party"]!;
        try
        {
            JsonNode sent = JsonNode.Parse(await leader.SendAsync("PartyRpc.SendInviteV1Request", new JsonObject
            {
                ["partyId"] = party["partyId"]!.GetValue<string>(),
                ["inviteePlayerId"] = invitee.ToString()
            }))!;
            string inviteId = sent["inviteId"]!.GetValue<string>();

            await using TestPlayer member = await TestPlayer.ConnectAsync(MemberSteamId);
            // what waited is sent right after connecting, but may come after the answer to the first request
            List<string> received = [];
            for (int i = 0; i < 20 && !received.Any(n => n.Contains(inviteId)); i++)
            {
                received.AddRange(await member.TakeNotificationsAsync());
                await Task.Delay(100);
            }
            Assert.AreEqual(1, received.Count(n => n.Contains("PartyRpc.InviteReceivedV1Notification") && n.Contains(inviteId)), string.Join("\n", received));

            // the stored invitation can still be answered
            JsonNode joined = JsonNode.Parse(await member.SendAsync("PartyRpc.RespondToInviteV1Request", new JsonObject { ["inviteId"] = inviteId, ["accepted"] = true }))!;
            Assert.AreEqual(2, joined["party"]!["partyMembers"]!.AsArray().Count);
            await member.SendAsync("PartyRpc.LeaveV1Request", new JsonObject());
        }
        finally
        {
            await leader.SendAsync("PartyRpc.LeaveV1Request", new JsonObject());
        }
    }
}
