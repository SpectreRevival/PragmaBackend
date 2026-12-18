using FluentAssertions;

using Model;
using Model.Persistence;

using Npgsql;

namespace Tests;

/// <summary>
/// A match is stored in three tables, and the generated classes only read and write their own row, so the whole match is
/// written and read by hand.
/// </summary>
[TestClass]
public class MatchHistoryTest
{
    private static MatchHistoryData CreateMatch(Guid[] teamIds, Guid[] playerIds, DateTimeOffset date)
    {
        MatchHistoryData match = (MatchHistoryData)DatabaseSyncTest.CreateFromConstructor(typeof(MatchHistoryData));
        // the database stores microseconds, and the game is sent milliseconds
        match.MatchDate = DateTimeOffset.FromUnixTimeMilliseconds(date.ToUnixTimeMilliseconds());
        List<MatchHistoryTeamData> teams = [];
        for (int teamNumber = 0; teamNumber < teamIds.Length; teamNumber++)
        {
            MatchHistoryTeamData team = (MatchHistoryTeamData)DatabaseSyncTest.CreateFromConstructor(typeof(MatchHistoryTeamData));
            team.MatchId = match.MatchId;
            team.TeamNumber = teamNumber;
            team.TeamId = teamIds[teamNumber];
            team.RoundsPlayed = 3;
            team.RoundsWon = 4;
            team.XpPerRound = 5;
            team.XpPerRoundWon = 6;
            List<MatchHistoryPlayerData> players = [];
            for (int index = 0; index < 2; index++)
            {
                MatchHistoryPlayerData player = (MatchHistoryPlayerData)DatabaseSyncTest.CreateFromConstructor(typeof(MatchHistoryPlayerData));
                player.MatchId = match.MatchId;
                player.TeamNumber = teamNumber;
                player.TeammateIndex = index;
                player.SponsorGameId = "Sponsor.Guardian";
                player.PlayerId = playerIds[(teamNumber * 2) + index];
                players.Add(player);
            }
            team.SetPlayerData([.. players]);
            teams.Add(team);
        }
        match.SetTeamData([.. teams]);
        return match;
    }

    private static Guid[] NewIds(int count)
    {
        return [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];
    }

    [TestMethod]
    public async Task TestMatchIsWrittenAndReadWithItsTeamsAndPlayers()
    {
        MatchHistoryData match = CreateMatch(NewIds(2), NewIds(4), DateTimeOffset.UtcNow);
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        await match.SaveWithTeams(connection);

        MatchHistoryData? fetched = await MatchHistoryData.RetrieveWithTeams(connection, match.MatchId);

        fetched.Should().BeEquivalentTo(match);
        fetched!.TeamData.Should().HaveCount(2);
        fetched.TeamData.Should().OnlyContain(team => team.PlayerData.Length == 2);
    }

    [TestMethod]
    public async Task TestMatchOfOtherIdIsNotFound()
    {
        (await MatchHistoryData.RetrieveWithTeams(Guid.NewGuid())).Should().BeNull();
    }

    [TestMethod]
    public void TestMatchIsSentAsJsonAndReadBack()
    {
        MatchHistoryData match = CreateMatch(NewIds(2), NewIds(4), DateTimeOffset.UtcNow);

        Packets.MatchData packet = match.ToPacket();
        MatchHistoryData recreated = MatchHistoryData.FromPacket(packet);

        packet.MatchId.Should().Be(match.MatchId.ToString());
        packet.MatchDate.Should().Be(match.MatchDate.ToUnixTimeMilliseconds().ToString());
        recreated.Should().BeEquivalentTo(match);
        // the sponsor of a player is not in sponsorGameId, but in selectedSponsor, which is the last of the player
        packet.MatchData_.Should().Contain("\"sponsorGameId\":null");
        packet.MatchData_.Should().Contain($"\"selectedSponsor\":{{\"tagName\":\"Sponsor.Guardian\"}}}}");
    }

    [TestMethod]
    public async Task TestMatchesOfAPlayerAreTheLatestFirstWithinTheLimit()
    {
        Guid[] playerIds = NewIds(4);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        MatchHistoryData oldest = CreateMatch(NewIds(2), playerIds, now.AddDays(-3));
        MatchHistoryData latest = CreateMatch(NewIds(2), playerIds, now.AddDays(-1));
        MatchHistoryData middle = CreateMatch(NewIds(2), playerIds, now.AddDays(-2));
        MatchHistoryData other = CreateMatch(NewIds(2), NewIds(4), now.AddDays(-1));
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        foreach (MatchHistoryData match in new[] { oldest, latest, middle, other })
        {
            await match.SaveWithTeams(connection);
        }

        MatchHistoryData[] all = await MatchHistoryData.GetMatchesForPlayer(playerIds[3], 10, now.AddDays(-10), now);
        MatchHistoryData[] limited = await MatchHistoryData.GetMatchesForPlayer(playerIds[3], 2, now.AddDays(-10), now);
        MatchHistoryData[] later = await MatchHistoryData.GetMatchesForPlayer(playerIds[3], 10, now.AddDays(-2).AddHours(-1), now);

        all.Select(match => match.MatchId).Should().Equal(latest.MatchId, middle.MatchId, oldest.MatchId);
        all[0].Should().BeEquivalentTo(latest);
        limited.Select(match => match.MatchId).Should().Equal(latest.MatchId, middle.MatchId);
        later.Select(match => match.MatchId).Should().Equal(latest.MatchId, middle.MatchId);
    }

    [TestMethod]
    public async Task TestMatchOfATeamIsFoundOnceWhenBothTeamsHaveTheSameId()
    {
        Guid teamId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        MatchHistoryData match = CreateMatch([teamId, teamId], NewIds(4), now.AddDays(-1));
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        await match.SaveWithTeams(connection);

        MatchHistoryData[] found = await MatchHistoryData.GetMatchesForTeam(teamId, 10, now.AddDays(-2), now);

        found.Select(m => m.MatchId).Should().Equal(match.MatchId);
        found[0].TeamData.Should().HaveCount(2);
    }
}