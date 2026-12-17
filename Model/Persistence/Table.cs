using Npgsql;

namespace Model.Persistence;

/// <summary>Everything the generic table code needs to know about one generated table.</summary>
public sealed class Table<TRow, TKey>
{
    public Table(string name, Func<TRow> create, Func<TRow, TKey> keyOf, Action<NpgsqlParameterCollection, TKey> addKey, IReadOnlyList<Column<TRow>> keys, IReadOnlyList<Column<TRow>> values)
    {
        Name = name;
        Create = create;
        KeyOf = keyOf;
        AddKey = addKey;
        Keys = keys;
        Values = values;
        Columns = [.. keys, .. values];

        string columns = string.Join(", ", Columns.Select(c => c.Name));
        SelectSql = $"SELECT {columns} FROM {name} WHERE {KeyCondition(1)}";
        InsertSql = $"INSERT INTO {name} ({columns}) VALUES ({string.Join(", ", Columns.Select((_, i) => $"${i + 1}"))})";
        string conflict = $"ON CONFLICT ({string.Join(", ", keys.Select(c => c.Name))})";
        UpsertSql = values.Count == 0
            ? $"{InsertSql} {conflict} DO NOTHING"
            : $"{InsertSql} {conflict} DO UPDATE SET {string.Join(", ", values.Select(c => $"{c.Name} = EXCLUDED.{c.Name}"))}";
        CopySql = $"COPY {name} ({columns}) FROM STDIN (FORMAT BINARY)";
    }

    public string Name { get; }
    public Func<TRow> Create { get; }
    public Func<TRow, TKey> KeyOf { get; }
    public Action<NpgsqlParameterCollection, TKey> AddKey { get; }
    public IReadOnlyList<Column<TRow>> Keys { get; }
    public IReadOnlyList<Column<TRow>> Values { get; }
    public IReadOnlyList<Column<TRow>> Columns { get; }

    public string SelectSql { get; }
    public string InsertSql { get; }
    public string UpsertSql { get; }
    public string CopySql { get; }

    /// <summary>"player_id = $3" for a key starting at parameter 3.</summary>
    public string KeyCondition(int firstParameter)
    {
        return string.Join(" AND ", Keys.Select((column, i) => $"{column.Name} = ${firstParameter + i}"));
    }

    public void AddColumnParameters(NpgsqlParameterCollection parameters, TRow row)
    {
        foreach (Column<TRow> column in Columns)
        {
            parameters.Add(column.Parameter(row));
        }
    }
}

/// <summary>Implemented by every generated table class.</summary>
public interface ITableRow<TRow, TKey> where TRow : TableRow<TRow, TKey>, ITableRow<TRow, TKey>
{
    static abstract Table<TRow, TKey> Table { get; }
}

/// <summary>Thrown when a row was changed by someone else between loading and saving it.</summary>
public sealed class RowConflictException(string message) : Exception(message);
