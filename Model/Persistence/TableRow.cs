using Npgsql;

namespace Model.Persistence;

/// <summary>
/// Reading and writing for generated tables. A row remembers what it looked like when it was loaded or last saved, so
/// that Update writes only the columns that changed, and only if nobody else changed those columns in the meantime.
/// Writes to different columns therefore never undo each other.
/// </summary>
public abstract class TableRow<TRow, TKey> where TRow : TableRow<TRow, TKey>, ITableRow<TRow, TKey>
{
    private const int ModifyAttempts = 20;

    private TRow? stored;

    private static Table<TRow, TKey> Table => TRow.Table;

    private TRow This => (TRow)this;

    /// <summary>Whether the row is known to be in the database, because it was loaded or saved.</summary>
    public bool IsStored()
    {
        return stored != null;
    }

    public static Task<TRow?> Retrieve(NpgsqlConnection connection, TKey key)
    {
        return Retrieve(connection, key, Table.SelectSql);
    }

    /// <summary>
    /// Loads the row and locks it until the transaction ends: anyone else locking or changing it waits until then.
    /// Only inside a transaction.
    /// </summary>
    public static Task<TRow?> RetrieveForUpdate(NpgsqlConnection connection, TKey key)
    {
        return Retrieve(connection, key, Table.SelectSql + " FOR UPDATE");
    }

    private static async Task<TRow?> Retrieve(NpgsqlConnection connection, TKey key, string sql)
    {
        await using NpgsqlCommand command = new(sql, connection);
        Table.AddKey(command.Parameters, key);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }
        TRow row = Table.Create();
        for (int i = 0; i < Table.Columns.Count; i++)
        {
            await Table.Columns[i].Read(row, reader, i);
        }
        row.Remember();
        return row;
    }

    /// <summary>
    /// The rows that match a condition, such as RetrieveWhere(connection, "owning_player_id = $1", playerId). The
    /// values are passed as parameters, so never put them into the condition itself.
    /// </summary>
    public static async Task<List<TRow>> RetrieveWhere(NpgsqlConnection connection, string condition, params object[] values)
    {
        string select = Table.SelectSql[..Table.SelectSql.IndexOf(" WHERE ", StringComparison.Ordinal)];
        await using NpgsqlCommand command = new($"{select} WHERE {condition}", connection);
        foreach (object value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        List<TRow> rows = [];
        while (await reader.ReadAsync())
        {
            TRow row = Table.Create();
            for (int i = 0; i < Table.Columns.Count; i++)
            {
                await Table.Columns[i].Read(row, reader, i);
            }
            row.Remember();
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Opens a connection for one read. Inside a request, prefer the overload that takes the connection.</summary>
    public static async Task<TRow?> Retrieve(TKey key)
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        return await Retrieve(connection, key);
    }

    /// <summary>Adds the row. Fails if a row with the same key exists.</summary>
    public async Task Insert(NpgsqlConnection connection)
    {
        await using NpgsqlCommand command = new(Table.InsertSql, connection);
        Table.AddColumnParameters(command.Parameters, This);
        await command.ExecuteNonQueryAsync();
        Remember();
    }

    /// <summary>Adds the row, or replaces every column of the existing one.</summary>
    public async Task Upsert(NpgsqlConnection connection)
    {
        await using NpgsqlCommand command = new(Table.UpsertSql, connection);
        Table.AddColumnParameters(command.Parameters, This);
        await command.ExecuteNonQueryAsync();
        Remember();
    }

    /// <summary>
    /// Writes the columns that changed since the row was loaded. Throws RowConflictException if one of them was
    /// changed by someone else in the meantime; use Modify to retry automatically.
    /// </summary>
    public async Task Update(NpgsqlConnection connection)
    {
        if (stored is null)
        {
            throw new InvalidOperationException($"{typeof(TRow).Name} was never loaded or saved, use Insert or Upsert");
        }
        if (Table.Keys.Any(key => !key.Same(This, stored)))
        {
            throw new InvalidOperationException($"the key of a {typeof(TRow).Name} cannot be changed");
        }
        List<Column<TRow>> changed = [.. Table.Values.Where(column => !column.IsSetByDatabase && !column.Same(This, stored))];
        if (changed.Count == 0)
        {
            return;
        }

        await using NpgsqlCommand command = new() { Connection = connection };
        List<string> assignments = [];
        List<string> unchangedSinceLoaded = [];
        foreach (Column<TRow> column in changed)
        {
            command.Parameters.Add(column.Parameter(This));
            assignments.Add($"{column.Name} = ${command.Parameters.Count}");
            command.Parameters.Add(column.Parameter(stored));
            unchangedSinceLoaded.Add($"{column.Name} IS NOT DISTINCT FROM ${command.Parameters.Count}");
        }
        int firstKey = command.Parameters.Count + 1;
        Table.AddKey(command.Parameters, Table.KeyOf(This));
        command.CommandText = $"UPDATE {Table.Name} SET {string.Join(", ", assignments)} WHERE {Table.KeyCondition(firstKey)} AND {string.Join(" AND ", unchangedSinceLoaded)}";

        if (await command.ExecuteNonQueryAsync() == 0)
        {
            throw new RowConflictException($"{typeof(TRow).Name} {Table.KeyOf(This)} was deleted, or one of {string.Join(", ", changed.Select(c => c.Name))} was changed since it was loaded");
        }
        Remember();
    }

    /// <summary>Loads the row, applies the change and saves it, starting over if someone else changed the same columns.</summary>
    public static Task<TRow> Modify(NpgsqlConnection connection, TKey key, Action<TRow> change)
    {
        return Modify(connection, key, change, null);
    }

    /// <summary>
    /// Like Modify, but a row that does not exist yet is created with createIfMissing, changed, and inserted. If someone
    /// else inserts it first, the change is applied to theirs. Not inside a transaction: Postgres aborts a transaction
    /// whose insert fails, so the retry could not run.
    /// </summary>
    public static async Task<TRow> Modify(NpgsqlConnection connection, TKey key, Action<TRow> change, Func<TRow>? createIfMissing)
    {
        for (int attempt = 1; ; attempt++)
        {
            TRow? stored = await Retrieve(connection, key);
            TRow row = stored ?? createIfMissing?.Invoke() ?? throw new KeyNotFoundException($"there is no {typeof(TRow).Name} {key}");
            change(row);
            try
            {
                await (stored is null ? row.Insert(connection) : row.Update(connection));
                return row;
            }
            catch (Exception conflict) when (attempt < ModifyAttempts && conflict is RowConflictException or PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // writers that collided would otherwise collide again
                await Task.Delay(Random.Shared.Next(attempt * 5));
            }
        }
    }

    /// <summary>Deletes the row with this key. Returns false if there was none.</summary>
    public static async Task<bool> Delete(NpgsqlConnection connection, TKey key)
    {
        await using NpgsqlCommand command = new($"DELETE FROM {Table.Name} WHERE {Table.KeyCondition(1)}", connection);
        Table.AddKey(command.Parameters, key);
        return await command.ExecuteNonQueryAsync() > 0;
    }

    /// <summary>Saves through a connection of its own: updates the row if it was loaded, and upserts it otherwise.</summary>
    public async Task SyncToDatabase()
    {
        await using NpgsqlConnection connection = await PostgresDatabase.OpenConnectionAsync();
        await (IsStored() ? Update(connection) : Upsert(connection));
    }

    public NpgsqlBatchCommand CreateUpsertCommand()
    {
        NpgsqlBatchCommand command = new(Table.UpsertSql);
        Table.AddColumnParameters(command.Parameters, This);
        return command;
    }

    public static NpgsqlBinaryImporter CreateImporter(NpgsqlConnection connection)
    {
        return connection.BeginBinaryImport(Table.CopySql);
    }

    public async Task WriteTo(NpgsqlBinaryImporter importer)
    {
        await importer.StartRowAsync();
        foreach (Column<TRow> column in Table.Columns)
        {
            await column.Write(This, importer);
        }
    }

    /// <summary>Adds to number columns in the database, so additions from several places all count.</summary>
    protected static async Task<bool> AddToColumns(NpgsqlConnection connection, TKey key, params (string Column, object Amount)[] amounts)
    {
        (string Column, object Amount)[] nonZero = [.. amounts.Where(a => Convert.ToDouble(a.Amount) != 0)];
        if (nonZero.Length == 0)
        {
            return true;
        }
        await using NpgsqlCommand command = new() { Connection = connection };
        foreach ((string _, object amount) in nonZero)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = amount });
        }
        int firstKey = command.Parameters.Count + 1;
        Table.AddKey(command.Parameters, key);
        string additions = string.Join(", ", nonZero.Select((a, i) => $"{a.Column} = {a.Column} + ${i + 1}"));
        command.CommandText = $"UPDATE {Table.Name} SET {additions} WHERE {Table.KeyCondition(firstKey)}";
        return await command.ExecuteNonQueryAsync() > 0;
    }

    private void Remember()
    {
        stored = Table.Create();
        foreach (Column<TRow> column in Table.Columns)
        {
            column.CopyValue(This, stored);
        }
    }
}
