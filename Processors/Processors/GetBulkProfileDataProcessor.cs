using System.Diagnostics.CodeAnalysis;

using Model.Persistence;

using Npgsql;

using Packets;

using Serilog;

namespace Processors.Processors;

public class GetBulkProfileDataProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public GetBulkProfileDataProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnPlayerDataServiceRpc.GetBulkProfileDataClientV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        GetBulkProfileDataMessage req = Packet.GetPayloadAsMessage<GetBulkProfileDataMessage>();
        BulkProfileDataResponse res = new();
        Guid[] ids = [.. req.PlayerIds.Select(Guid.Parse).Distinct()];
        // the ranks are the live ones of the matchmaking data. all the rows of the request come through one connection
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Dictionary<Guid, Model.ProfileData> profiles = (await Model.ProfileData.RetrieveWhere(connection, "player_id = ANY($1)", ids))
            .ToDictionary(profile => profile.PlayerId);
        Dictionary<Guid, Model.PlayerMatchmakingData> matchmakingData = (await Model.PlayerMatchmakingData.RetrieveWhere(connection, "player_id = ANY($1)", ids))
            .ToDictionary(data => data.PlayerId);
        foreach (string playerId in req.PlayerIds)
        {
            Model.ProfileData profileData = profiles[Guid.Parse(playerId)];
            ProfileData packet = new()
            {
                PlayerId = playerId
            };
            DisplayName displayName = new()
            {
                DisplayName_ = profileData.DisplayName.PlayerName,
                Discriminator = profileData.DisplayName.Discriminator
            };
            packet.DisplayName = displayName;
            packet.CrewScore = profileData.CrewScore.ToString();
            if (matchmakingData.TryGetValue(profileData.PlayerId, out Model.PlayerMatchmakingData? matchmaking))
            {
                packet.CurrentSoloRank = matchmaking.CurrentSoloRank;
                packet.HighestTeamRank = matchmaking.HighestTeamRank;
            }
            else
            {
                // like an unresolvable banner, one player without matchmaking data must not blank the other profiles
                Log.Warning("GetBulkProfileData: player {PlayerId} has no matchmaking data, sending rank 0", playerId);
            }
            packet.DivisionType = profileData.DivisionType;
            FlatInstancedItem bannerItem = new()
            {
                ItemInstanceId = profileData.BannerItemId.ToString()
            };
            Model.CustomizedInstancedItem? bannerFullItem = await Model.CustomizedInstancedItem.Retrieve(connection, profileData.BannerItemId);
            if (bannerFullItem == null)
            {
                // one unresolvable banner used to throw and take the whole bulk response with it,
                // blanking every profile in the request
                Log.Warning("GetBulkProfileData: banner instance {InstanceId} for player {PlayerId} not found, sending empty banner",
                    profileData.BannerItemId, playerId);
                bannerItem.ItemInstanceId = "";
            }
            else
            {
                bannerItem.ItemCatalogId = bannerFullItem.CatalogId;
            }
            packet.Banner = bannerItem;
            res.BulkProfileData.Add(packet);
        }
        return SpectreWebsocketMessage.From(res);
    }
}