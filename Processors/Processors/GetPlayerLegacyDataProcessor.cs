using System.Diagnostics.CodeAnalysis;

using Model.Persistence;

using Npgsql;

using Packets;

namespace Processors.Processors;

public class GetPlayerLegacyDataProcessor : WebsocketPacketProcessor, IWebsocketPacketProcessorSingleton
{
    [SetsRequiredMembers]
    public GetPlayerLegacyDataProcessor(SpectreRpcType rpcType) : base(rpcType)
    {
    }

    public static SpectreRpcType GetRpcType()
    {
        return new SpectreRpcType("MtnPlayerDataServiceRpc.GetPlayerLegacyDataV1Request");
    }

    public override async Task<SpectreWebsocketMessage> ProcessPacket(SpectreWebsocketRequest Packet, SpectreWebsocket ConnectionHandler)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        Model.LegacySeasonData seasonData = (await Model.LegacySeasonData.Retrieve(connection, ConnectionHandler.PlayerId))!;
        Model.LegacyStatsData casualData = (await Model.LegacyStatsData.Retrieve(connection, new Model.LegacyStatsDataKey(ConnectionHandler.PlayerId, Model.LegacyStatsType.Casual)))!;
        Model.LegacyStatsData rankedData = (await Model.LegacyStatsData.Retrieve(connection, new Model.LegacyStatsDataKey(ConnectionHandler.PlayerId, Model.LegacyStatsType.Ranked)))!;
        Model.LegacyStatsData teamData = (await Model.LegacyStatsData.Retrieve(connection, new Model.LegacyStatsDataKey(ConnectionHandler.PlayerId, Model.LegacyStatsType.Team)))!;

        LegacyPlayerData res = new();
        LegacySeasonData packetSeason = new()
        {
            CurrentSoloRank = seasonData.CurrentSoloRank,
            SoloRankPoints = seasonData.SoloRankedPoints
        };
        res.SeasonData = packetSeason;
        res.Rank = rankedData.ToPacket();
        res.Casual = casualData.ToPacket();
        res.Team = teamData.ToPacket();
        return SpectreWebsocketMessage.From(res);
    }
}