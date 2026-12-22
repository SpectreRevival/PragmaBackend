using Packets;

namespace Processors.Rpcs.MtnCrewServiceRpc;

public sealed partial class GetNoneCrewMatchesPlayedCountV1Processor
{
    protected override async Task<GetNoneCrewMatchesPlayedCountV1Response> Process(GetNoneCrewMatchesPlayedCountV1Request request, RpcContext context)
    {
        Model.ProfileData profile = await Model.ProfileData.Retrieve(await context.Database(), context.PlayerId)
            ?? throw new InvalidOperationException($"player {context.PlayerId} has no profile");
        int required = Model.ProfileData.GamesRequiredToJoinCrew;
        return new GetNoneCrewMatchesPlayedCountV1Response
        {
            Success = true,
            NoneCrewMatchesPlayedCount = Math.Clamp(required - profile.GamesRemainingUntilCrewJoin, 0, required),
            GamesRequiredToJoinCrewCount = required
        };
    }
}
