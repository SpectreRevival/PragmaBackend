using System.Globalization;

using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetCrewRosterV2Processor
{
    protected override async Task<GetCrewRosterV2Response> Process(GetCrewRosterV2Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        Model.CrewData? crew = await Model.CrewData.Retrieve(connection, Guid.Parse(request.CrewId));
        if (crew == null)
        {
            return new GetCrewRosterV2Response { Success = false };
        }
        Model.CrewDivisionInfo? division = await CrewQueries.Division(connection, crew);
        GetCrewRosterV2Response response = new()
        {
            Success = true,
            HomeTurf = crew.HomeTurf,
            SpotlightStartHour = crew.SpotlightStartHour,
            SpotlightDurationTimeMinutes = crew.SpotlightDurationTimeMinutes,
            DivsionInfo = division?.ToPacket(),
            DivisionRules = division?.Rules.ToPacket(),
            NextAutomationDate = Model.CrewSchedule.NextAutomationDate(DateTimeOffset.UtcNow),
            LeagueInfo = (await CrewQueries.League(connection, crew))?.ToPacket()
        };
        response.StarPlayers.Add(crew.StarPlayers);

        List<Model.CrewPlayer> roster = await CrewQueries.Roster(connection, crew.CrewId);
        Guid[] ids = [.. roster.Select(player => player.PlayerId)];
        Dictionary<Guid, Model.ProfileData> profiles = (await Model.ProfileData.RetrieveWhere(connection, "player_id = ANY($1)", ids))
            .ToDictionary(profile => profile.PlayerId);
        foreach (Model.CrewPlayer player in roster)
        {
            Model.ProfileData? profile = profiles.GetValueOrDefault(player.PlayerId);
            response.Players.Add(new CrewRosterPlayer
            {
                PlayerId = player.PlayerId.ToString(),
                PlayerPoints = player.WeeklyPoints,
                LifetimePoints = player.LifetimePoints,
                // the game is sent the text "null" when the date is unknown
                LastJoinedCrewDate = player.LastJoinedCrewDate?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) ?? "null",
                SteamIdProviderAccount = profile == null ? null : new SteamIdProviderAccount
                {
                    IdProviderType = profile.AccountIdProvider,
                    AccountId = profile.ProviderAccountId,
                    ProviderDisplayName = profile.DisplayName.ToPacket()
                }
            });
        }
        return response;
    }
}
