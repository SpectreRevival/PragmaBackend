namespace Model;

public sealed partial class MatchHistoryTeamData
{
    /// <summary>The players of the team, in the order of their teammate index. They are stored in a table of their own.</summary>
    public MatchHistoryPlayerData[] PlayerData { get; private set; } = [];

    public int XpGained => XpPerRoundWon * RoundsWon + XpPerRound * RoundsPlayed;

    public int FansGained => FansPerRoundWon * RoundsWon + FansPerRound * RoundsPlayed;

    public void SetPlayerData(MatchHistoryPlayerData[] players)
    {
        PlayerData = players;
    }
}
