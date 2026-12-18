using Model.Persistence;
using Npgsql;
using Packets;
using Processors.Party;

namespace Tests;

/// <summary>Who is in which party, kept in parties.members and player_party, which have to agree.</summary>
[TestClass]
public class PartyServiceTests
{
    private static async Task<Guid[]> MembersOf(Guid partyId)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Model.Party? party = await Model.Party.Retrieve(connection, partyId);
        return party is null ? [] : [.. party.Members.Select(m => m.PlayerId)];
    }

    [TestMethod]
    public async Task APlayerJoiningTwoPartiesAtOnceEndsUpInOne()
    {
        Guid leaderA = Guid.NewGuid();
        Guid leaderB = Guid.NewGuid();
        Guid joiner = Guid.NewGuid();
        Model.Party a = await PartyService.CreateParty(new CreatePartyRequest(), leaderA);
        Model.Party b = await PartyService.CreateParty(new CreatePartyRequest(), leaderB);

        // either join may fail, since the player can only be in one party; what matters is what is stored afterwards
        await Task.WhenAll(
            Task.Run(async () => { try { await PartyService.JoinPartyById(a.PartyId, joiner, new JoinRequest()); } catch (PostgresException) { } }),
            Task.Run(async () => { try { await PartyService.JoinPartyById(b.PartyId, joiner, new JoinRequest()); } catch (PostgresException) { } }));

        Guid? stored = await PartyService.FindPartyOf(joiner);
        Assert.IsNotNull(stored);
        bool inA = (await MembersOf(a.PartyId)).Contains(joiner);
        bool inB = (await MembersOf(b.PartyId)).Contains(joiner);
        Assert.IsTrue(inA ^ inB, "in exactly one party");
        Assert.AreEqual(inA ? a.PartyId : b.PartyId, stored);
    }

    [TestMethod]
    public async Task TheLastMemberLeavingDeletesThePartyAndItsMemberships()
    {
        Guid leader = Guid.NewGuid();
        Guid member = Guid.NewGuid();
        Model.Party party = await PartyService.CreateParty(new CreatePartyRequest(), leader);
        await PartyService.JoinPartyById(party.PartyId, member, new JoinRequest());

        Assert.IsTrue(await PartyService.RemoveFromParty(leader, party.PartyId));
        CollectionAssert.AreEqual(new[] { member }, await MembersOf(party.PartyId));
        Assert.IsNull(await PartyService.FindPartyOf(leader));

        // a kick from another party finds nothing to remove
        Assert.IsFalse(await PartyService.RemoveFromParty(member, Guid.NewGuid()));

        await PartyService.LeaveCurrentParty(member);
        Assert.AreEqual(0, (await MembersOf(party.PartyId)).Length);
        Assert.IsNull(await PartyService.FindPartyOf(member));
    }

    [TestMethod]
    public async Task CreatingAPartyLeavesTheOldOne()
    {
        Guid player = Guid.NewGuid();
        Model.Party first = await PartyService.CreateParty(new CreatePartyRequest(), player);
        Model.Party second = await PartyService.CreateParty(new CreatePartyRequest(), player);

        Assert.AreEqual(0, (await MembersOf(first.PartyId)).Length, "the first party had only this player, so it is gone");
        Assert.AreEqual(second.PartyId, await PartyService.FindPartyOf(player));
    }

    private static Model.Party NewParty(long version, params Guid[] members)
    {
        return new Model.Party
        {
            PartyId = Guid.NewGuid(),
            Members = [.. members.Select((player, index) => new Model.PartyMember
            {
                PlayerId = player, IsReady = false, IsLeader = index == 0, PreferredTeam = "TEAM0", RankedModeUnlocked = false,
                PartyMemberVersion = 0, Region = ""
            })],
            InviteCode = "", QueuePool = "", LobbyMode = "", ChatId = "", UseTeamMmr = false, Version = version, PartyExtVersion = "",
            Region = "", Tag = "", Profile = "", HasAcceptableRegion = true, PreferredGameServerZones = [], Standard = [], CustomJson = "",
            CrossplayPlatform = ""
        };
    }

    [TestMethod]
    public async Task TheStartupRepairMakesPartiesAndMembershipsAgree()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid(), d = Guid.NewGuid();
        // as data from before player_party could be: b in two parties, c pointing at the wrong one, d at one without them
        Model.Party older = NewParty(1, a, b);
        Model.Party newer = NewParty(5, b, c);
        await using (NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync())
        {
            await older.Insert(connection);
            await newer.Insert(connection);
            await new Model.PlayerParty { PlayerId = a, PartyId = older.PartyId }.Insert(connection);
            await new Model.PlayerParty { PlayerId = c, PartyId = older.PartyId }.Insert(connection);
            await new Model.PlayerParty { PlayerId = d, PartyId = newer.PartyId }.Insert(connection);
        }

        Assert.IsTrue(await PartyStartup.RepairAsync() >= 5);

        // b had no membership, so the party changed most recently keeps them
        CollectionAssert.AreEqual(new[] { a }, await MembersOf(older.PartyId));
        CollectionAssert.AreEqual(new[] { b, c }, await MembersOf(newer.PartyId));
        Assert.AreEqual(older.PartyId, await PartyService.FindPartyOf(a));
        Assert.AreEqual(newer.PartyId, await PartyService.FindPartyOf(b));
        Assert.AreEqual(newer.PartyId, await PartyService.FindPartyOf(c));
        Assert.IsNull(await PartyService.FindPartyOf(d));
        Assert.AreEqual(0, await PartyStartup.RepairAsync(), "a second run finds nothing");
    }
}
