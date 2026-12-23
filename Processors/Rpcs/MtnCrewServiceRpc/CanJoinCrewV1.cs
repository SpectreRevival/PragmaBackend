using Npgsql;

using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class CanJoinCrewV1Processor
{
    protected override async Task<CanJoinCrewV1Response> Process(CanJoinCrewV1Request request, RpcContext context)
    {
        NpgsqlConnection connection = await context.Database();
        Model.CrewData? crew = await Model.CrewData.Retrieve(connection, Guid.Parse(request.CrewId));
        Model.ProfileData profile = await Model.ProfileData.Retrieve(connection, context.PlayerId)
            ?? throw new InvalidOperationException($"player {context.PlayerId} has no profile");
        bool canJoin = crew is { Status: Model.CrewStatus.Open }
            && crew.Admits(profile.CrossplayPlatformKind)
            && profile.GamesRemainingUntilCrewJoin <= 0
            && await Model.CrewPlayer.Retrieve(connection, context.PlayerId) == null
            && (await CrewQueries.Roster(connection, crew.CrewId)).Count < Model.CrewData.MaxRosterSize;
        return new CanJoinCrewV1Response { Success = true, CanJoin = canJoin };
    }
}
