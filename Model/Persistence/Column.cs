using Npgsql;

namespace Model.Persistence;

/// <summary>A column of a generated table, and how to move its value between a row object and the database.</summary>
public abstract class Column<TRow>(string name, string? dataTypeName, bool setByDatabase)
{
    public string Name { get; } = name;

    /// <summary>A trigger sets it on every update, so Update leaves it alone.</summary>
    public bool IsSetByDatabase { get; } = setByDatabase;

    /// <summary>Only set where Npgsql cannot tell the type from the C# value, such as hstore.</summary>
    public string? DataTypeName { get; } = dataTypeName;

    public abstract NpgsqlParameter Parameter(TRow row);
    public abstract Task Read(TRow row, NpgsqlDataReader reader, int ordinal);
    public abstract Task Write(TRow row, NpgsqlBinaryImporter importer);
    public abstract bool Same(TRow first, TRow second);
    public abstract void CopyValue(TRow from, TRow to);
}

public sealed class Column<TRow, TValue>(string name, Func<TRow, TValue> get, Action<TRow, TValue> set, string? dataTypeName = null, bool setByDatabase = false)
    : Column<TRow>(name, dataTypeName, setByDatabase)
{
    public override NpgsqlParameter Parameter(TRow row)
    {
        NpgsqlParameter<TValue> parameter = new() { TypedValue = get(row) };
        if (DataTypeName != null)
        {
            parameter.DataTypeName = DataTypeName;
        }
        return parameter;
    }

    public override async Task Read(TRow row, NpgsqlDataReader reader, int ordinal)
    {
        set(row, await reader.IsDBNullAsync(ordinal) ? default! : await reader.GetFieldValueAsync<TValue>(ordinal));
    }

    public override async Task Write(TRow row, NpgsqlBinaryImporter importer)
    {
        TValue value = get(row);
        if (value is null)
        {
            await importer.WriteNullAsync();
        }
        else if (DataTypeName != null)
        {
            await importer.WriteAsync(value, DataTypeName);
        }
        else
        {
            await importer.WriteAsync(value);
        }
    }

    public override bool Same(TRow first, TRow second)
    {
        return ValueEquality.Same(get(first), get(second));
    }

    public override void CopyValue(TRow from, TRow to)
    {
        set(to, ValueEquality.Copy(get(from)));
    }
}
