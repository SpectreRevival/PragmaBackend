namespace Model;

public partial class CrewData
{
    /// <summary>The crew as the legacy data of the game. It has no rules of the division, as the recorded data has none.</summary>
    public Packets.CrewLegacyData ToLegacyPacket(CrewLeagueInfo? league)
    {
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
            CrewInfo = ToCrewInfo().ToPacket(),
            LeagueInfo = league?.ToPacket()
        };
    }

    /// <summary>The part of the crew that the game is sent as CrewInfo.</summary>
    public CrewInfo ToCrewInfo()
    {
        return new CrewInfo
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
    }
}
