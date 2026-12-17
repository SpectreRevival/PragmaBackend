using Model.Persistence;
using Npgsql;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Model;

public record class LegacySeasonData : IDatabaseSyncableDefault<LegacySeasonData, Guid>, IEquatable<LegacySeasonData>, IInterchangeableKeyed<LegacySeasonData, Packets.LegacySeasonData, Guid>, IBulkWriteable
{
    private static readonly LegacySeasonData defaultData = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "defaults", "LegacySeasonData.json")))
        .Deserialize<LegacySeasonData>(new JsonSerializerOptions()
        {
            PropertyNameCaseInsensitive = true
        });

    [SetsRequiredMembers]
    public LegacySeasonData(Guid playerId, long soloRankedPoints, long currentSoloRank)
    {
        PlayerId = playerId;
        SoloRankedPoints = soloRankedPoints;
        CurrentSoloRank = currentSoloRank;
    }

    public required Guid PlayerId { get; set; }
    public required long SoloRankedPoints { get; set; }
    public required long CurrentSoloRank { get; set; } // TODO make enum

    public static async Task<LegacySeasonData?> RetrieveFromDatabase(Guid key)
    {
        NpgsqlCommand cmd = PostgresDatabase.LoadCommandFromFile("query/legacy_season_data.sql");
        cmd.Parameters.AddWithValue("player_id", key);
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SingleRow);
        return !await reader.ReadAsync()
            ? null
            : new LegacySeasonData(
            await reader.GetFieldValueAsync<Guid>(0),
            await reader.GetFieldValueAsync<long>(1),
            await reader.GetFieldValueAsync<long>(2)
        );
    }

    public Guid GetKey()
    {
        return PlayerId;
    }

    public async Task SyncToDatabase()
    {
        NpgsqlCommand cmd = PostgresDatabase.LoadCommandFromFile("save/legacy_season_data.sql");
        cmd.Parameters.AddWithValue("player_id", PlayerId);
        cmd.Parameters.AddWithValue("solo_ranked_points", SoloRankedPoints);
        cmd.Parameters.AddWithValue("current_solo_rank", CurrentSoloRank);
        await cmd.ExecuteNonQueryAsync();
    }

    public virtual bool Equals(LegacySeasonData? other)
    {
        return other is not null && (ReferenceEquals(this, other) || (PlayerId == other.PlayerId && SoloRankedPoints == other.SoloRankedPoints && CurrentSoloRank == other.CurrentSoloRank));
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(PlayerId);
        hash.Add(SoloRankedPoints);
        hash.Add(CurrentSoloRank);
        return hash.ToHashCode();
    }

    public static LegacySeasonData CreateDefault(Guid playerId)
    {
        return defaultData with { PlayerId = playerId };
    }

    public static LegacySeasonData FromPacket(Packets.LegacySeasonData inst, Guid id)
    {
        return new LegacySeasonData(id, (long)inst.SoloRankPoints, (long)inst.CurrentSoloRank);
    }

    public Packets.LegacySeasonData ToPacket()
    {
        return new Packets.LegacySeasonData()
        {
            SoloRankPoints = SoloRankedPoints,
            CurrentSoloRank = CurrentSoloRank
        };
    }

    public IEnumerable<NpgsqlBatchCommand> CreateBatchSyncCommand()
    {
        NpgsqlBatchCommand cmd = PostgresDatabase.LoadBatchCommandFromFile("save/legacy_season_data.sql");
        cmd.Parameters.AddWithValue("player_id", PlayerId);
        cmd.Parameters.AddWithValue("solo_ranked_points", SoloRankedPoints);
        cmd.Parameters.AddWithValue("current_solo_rank", CurrentSoloRank);
        return new[] { cmd };
    }

    public async Task WriteToBulkWriter(NpgsqlBinaryImporter importer)
    {
        await importer.StartRowAsync();
        await importer.WriteAsync(PlayerId);
        await importer.WriteAsync(SoloRankedPoints);
        await importer.WriteAsync(CurrentSoloRank);
    }

    public static NpgsqlBinaryImporter CreateBulkWriter(NpgsqlConnection connection)
    {
        return PostgresDatabase.LoadBinaryImporter(connection, "binarywriter/legacy_season_data.sql");
    }
}