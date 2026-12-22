namespace Model;

public partial class CrewData
{
    /// <summary>The crew as the legacy data of the game. It has no rules of the division, as the recorded data has none.</summary>
    public Packets.CrewLegacyData ToLegacyPacket(CrewLeagueInfo? league)
    {
        CrewInfo info = new()
        {
            CrewId = CrewId,
            Status = Status,
            HomeTurf = HomeTurf,
            SpotlightStartHour = SpotlightStartHour,
            SpotlightDurationTimeMinutes = SpotlightDurationTimeMinutes,
            CreatedDate = CreatedDate,
            UpdatedDate = UpdatedDate,
            CompetitionCount = CompetitionCount
        };
        return new Packets.CrewLegacyData
        {
            CrewId = CrewId.ToString(),
            BestFinish = BestFinish?.ToPacket(),
            WorstFinish = WorstFinish?.ToPacket(),
            CompetitionCount = CompetitionCount,
            RecordScore = RecordScore,
            LeagueChampionCount = LeagueChampionCount,
            FirstPlaceCount = FirstPlaceCount,
            LastPlaceCount = LastPlaceCount,
            LifetimeScore = LifetimeScore,
            HighestWeeklyPlayerContribution = HighestWeeklyPlayerContribution?.ToPacket(),
            HighestLifetimePlayerContribution = HighestLifetimePlayerContribution?.ToPacket(),
            PromotionCount = PromotionsCount,
            RelegationCount = RelegationsCount,
            CrewInfo = info.ToPacket(),
            LeagueInfo = league?.ToPacket()
        };
    }
}
