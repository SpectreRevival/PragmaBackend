using Generator.Reading;

namespace Generator.Writing;

/// <summary>Writes the database part of a table class. The work itself is done by TableRow in Model.</summary>
public static class TableWriter
{
    public static string KeyTypeOf(ModelMessage message)
    {
        List<ModelField> keys = [.. message.Keys];
        return keys.Count == 1 ? ClassWriter.TypeOf(keys[0]) : message.Name + "Key";
    }

    public static string BaseTypes(ModelMessage message)
    {
        string row = $"{message.Name}, {KeyTypeOf(message)}";
        string syncable = message.DefaultsFile is null ? "IDatabaseSyncable" : "IDatabaseSyncableDefault";
        return $"TableRow<{row}>, ITableRow<{row}>, {syncable}<{row}>, IBulkWriteable";
    }

    public static void Write(CodeWriter code, ModelMessage message, PacketMapping? mapping)
    {
        string key = KeyTypeOf(message);
        List<ModelField> keys = [.. message.Keys];
        code.Line();
        code.Line($"public static Table<{message.Name}, {key}> Table {{ get; }} = new(");
        code.Line($"    \"{message.Table}\",");
        code.Line($"    () => new {message.Name}(Uninitialized.Value),");
        code.Line($"    row => row.GetKey(),");
        code.Line($"    (parameters, key) => {{ {string.Join(" ", keys.Select(k => $"parameters.Add(new Npgsql.NpgsqlParameter<{ClassWriter.TypeOf(k)}> {{ TypedValue = {(keys.Count == 1 ? "key" : "key." + k.Name)} }});"))} }},");
        code.Line($"    [{string.Join(", ", keys.Select(k => Column(message, k)))}],");
        code.Line($"    [");
        foreach (ModelField field in message.Fields.Where(f => !f.IsKey))
        {
            code.Line($"        {Column(message, field)},");
        }
        code.Line($"    ]);");

        code.Line();
        code.Line($"public {message.Name}()");
        code.Line("{");
        code.Line("}");
        code.Line();
        code.Line("// rows read from the database get their values right after this");
        code.Line("#pragma warning disable CS8618");
        code.Line("[System.Diagnostics.CodeAnalysis.SetsRequiredMembers]");
        code.Line($"private {message.Name}(Uninitialized _)");
        code.Line("{");
        code.Line("}");
        code.Line("#pragma warning restore CS8618");

        code.Line();
        using (code.Block($"public {key} GetKey()"))
        {
            code.Line(keys.Count == 1 ? $"return {keys[0].Name};" : $"return new {key}({string.Join(", ", keys.Select(k => k.Name))});");
        }
        code.Line();
        using (code.Block($"public static System.Threading.Tasks.Task<{message.Name}?> RetrieveFromDatabase({key} key)"))
        {
            code.Line("return Retrieve(key);");
        }
        code.Line();
        using (code.Block("public IEnumerable<Npgsql.NpgsqlBatchCommand> CreateBatchSyncCommand()"))
        {
            code.Line("return [CreateUpsertCommand()];");
        }
        code.Line();
        using (code.Block("public static Npgsql.NpgsqlBinaryImporter CreateBulkWriter(Npgsql.NpgsqlConnection connection)"))
        {
            code.Line("return CreateImporter(connection);");
        }
        code.Line();
        using (code.Block("public System.Threading.Tasks.Task WriteToBulkWriter(Npgsql.NpgsqlBinaryImporter importer)"))
        {
            code.Line("return WriteTo(importer);");
        }
        if (message.DefaultsFile != null)
        {
            code.Line();
            code.Line($"/// <summary>A new row with the values from defaults/{message.DefaultsFile}.</summary>");
            using (code.Block($"public static {message.Name} CreateDefault({key} key)"))
            {
                if (message.DefaultsFileIsPacket)
                {
                    code.Line($"{message.Name} row = FromPacket(Defaults.ReadPacket<{mapping!.Packet.ClassName}>(\"{message.DefaultsFile}\"){(PacketWriter.TakesKey(message) ? ", key" : "")});");
                }
                else
                {
                    code.Line($"{message.Name} row = Defaults.Read<{message.Name}>(\"{message.DefaultsFile}\", {string.Join(", ", keys.Select(k => $"\"{k.Name}\""))});");
                }
                foreach (ModelField field in keys)
                {
                    code.Line($"row.{field.Name} = {(keys.Count == 1 ? "key" : "key." + field.Name)};");
                }
                code.Line("return row;");
            }
        }
        WriteIncrement(code, message, key);
    }

    /// <summary>A record for keys of more than one column.</summary>
    public static void WriteKey(CodeWriter code, ModelMessage message)
    {
        if (message.Keys.Count() > 1)
        {
            code.Line();
            code.Line($"public readonly record struct {message.Name}Key({string.Join(", ", message.Keys.Select(k => $"{ClassWriter.TypeOf(k)} {k.Name}"))});");
        }
    }

    private static void WriteIncrement(CodeWriter code, ModelMessage message, string key)
    {
        List<ModelField> counters = [.. message.Fields.Where(f => f.IsCounter)];
        if (counters.Count == 0)
        {
            return;
        }
        string parameters = string.Join(", ", counters.Select(c => $"{ClassWriter.TypeOf(c)} {Parameter(c)} = 0"));
        code.Line();
        code.Line("/// <summary>Adds to the counters in the database, so additions from several places all count. False if there is no such row.</summary>");
        using (code.Block($"public static System.Threading.Tasks.Task<bool> Increment(Npgsql.NpgsqlConnection connection, {key} key, {parameters})"))
        {
            code.Line($"return AddToColumns(connection, key, {string.Join(", ", counters.Select(c => $"(\"{c.Column}\", {Parameter(c)})"))});");
        }
    }

    private static string Parameter(ModelField field)
    {
        string name = Names.ToCamelCase(field.ProtoName);
        return name is "key" or "connection" ? "@" + name : name;
    }

    private static string Column(ModelMessage message, ModelField field)
    {
        string type = ClassWriter.TypeOf(field);
        string dataType = (field.IsMap ? ", \"hstore\"" : "") + (field.IsLastUpdated ? ", setByDatabase: true" : "");
        return $"new Column<{message.Name}, {type}>(\"{field.Column}\", row => row.{field.Name}, (row, value) => row.{field.Name} = value{dataType})";
    }
}
