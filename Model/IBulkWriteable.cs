using Npgsql;

namespace Model;

public interface IBulkWriteable
{
    public static abstract NpgsqlBinaryImporter CreateBulkWriter(NpgsqlConnection connection);
    Task WriteToBulkWriter(NpgsqlBinaryImporter importer);
}