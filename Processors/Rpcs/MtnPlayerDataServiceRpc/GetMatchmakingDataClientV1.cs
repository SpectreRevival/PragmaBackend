using Packets;

namespace Processors.Rpcs.MtnPlayerDataServiceRpc;

public sealed partial class GetMatchmakingDataClientV1Processor
{
    protected override async Task<PlayerMatchmakingDataResponse> Process(FetchLoadoutsRequest request, RpcContext context)
    {
        Guid playerId = Guid.Parse(request.PlayerId);
        Model.PlayerMatchmakingData data = await Model.PlayerMatchmakingData.Retrieve(await context.Database(), playerId)
            ?? throw new InvalidDataException($"No matchmaking data for player {playerId}");

        // unlike the matchmaking data in other packets, this one leaves the location fields empty
        PlayerMatchmakingData packet = data.ToPacket();
        // sent back exactly as the client wrote it, upper or lower case
        packet.PlayerId = request.PlayerId;
        packet.Country = "";
        packet.Subdivision = "";
        packet.PrimaryGeographicRegion = "";
        packet.SecondaryGeographicRegion = "";
        packet.Address = "";
        return new PlayerMatchmakingDataResponse { Data = packet };
    }
}
