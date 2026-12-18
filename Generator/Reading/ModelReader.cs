using Generator.Options;

using Google.Protobuf.Reflection;

using FieldType = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Type;

namespace Generator.Reading;

/// <summary>Reads the messages in Model/protos and reports everything the generator cannot handle.</summary>
public sealed class ModelReader(Problems problems)
{
    private const string IdType = ".spectre.Uuid";
    private const string ByteType = ".spectre.Byte";
    private const string TimeType = ".google.protobuf.Timestamp";

    private readonly Dictionary<string, string> messages = [];
    private readonly Dictionary<string, string> enums = [];

    public List<ModelMessage> Messages { get; } = [];
    public List<ModelEnum> Enums { get; } = [];

    public void Read(IReadOnlyList<FileDescriptorProto> files)
    {
        foreach (FileDescriptorProto file in files)
        {
            foreach (DescriptorProto message in file.MessageType)
            {
                messages[$".{file.Package}.{message.Name}"] = message.Name;
            }
            foreach (EnumDescriptorProto type in file.EnumType)
            {
                enums[$".{file.Package}.{type.Name}"] = type.Name;
            }
        }
        foreach (FileDescriptorProto file in files)
        {
            for (int i = 0; i < file.EnumType.Count; i++)
            {
                Enums.Add(ReadEnum(file.EnumType[i], SourceLocation.OfEnum(file, i)));
            }
            for (int i = 0; i < file.MessageType.Count; i++)
            {
                Messages.Add(ReadMessage(file.MessageType[i], SourceLocation.OfMessage(file, i)));
            }
        }
        Messages.ForEach(CheckMessage);
    }

    private static ModelEnum ReadEnum(EnumDescriptorProto type, SourceLocation location)
    {
        // protobuf wants values to start with the name of the enum, which would only be noise in C#
        string prefix = string.Concat(type.Name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + c : c.ToString())).ToUpperInvariant() + "_";
        return new ModelEnum
        {
            Name = type.Name,
            Location = location,
            DbName = NullIfEmpty(type.Options?.GetExtension(OptionsExtensions.DbEnum)),
            Values = [.. type.Value.Select(value =>
            {
                string name = Names.ToPascalCase(value.Name.StartsWith(prefix) ? value.Name[prefix.Length..] : value.Name);
                string? label = value.Options?.GetExtension(OptionsExtensions.DbValue);
                return (name, value.Number, string.IsNullOrEmpty(label) ? name : label);
            })]
        };
    }

    private ModelMessage ReadMessage(DescriptorProto message, SourceLocation location)
    {
        MessageOptions options = message.Options ?? new MessageOptions();
        if (message.NestedType.Any(nested => nested.Options?.MapEntry != true) || message.EnumType.Count > 0)
        {
            problems.Add(location, $"{message.Name}: put nested messages and enums at the top level of the file");
        }
        if (message.Field.Any(field => field.HasOneofIndex && !field.Proto3Optional))
        {
            problems.Add(location, $"{message.Name}: oneof is not supported, use optional fields");
        }

        List<ModelField> fields = [];
        for (int i = 0; i < message.Field.Count; i++)
        {
            if (ReadField(message, message.Field[i], location.Field(i)) is ModelField field)
            {
                fields.Add(field);
            }
        }
        return new ModelMessage
        {
            Name = message.Name,
            Location = location,
            Table = NullIfEmpty(options.GetExtension(OptionsExtensions.Table)),
            Composite = NullIfEmpty(options.GetExtension(OptionsExtensions.Composite)),
            PacketName = options.GetExtension(OptionsExtensions.NoPacket) ? null : NullIfEmpty(options.GetExtension(OptionsExtensions.PacketMessage)) ?? message.Name,
            PacketConstants = [.. options.GetExtension(OptionsExtensions.PacketConstant) ?? []],
            PacketUnused = [.. options.GetExtension(OptionsExtensions.PacketUnused) ?? []],
            DefaultsFile = NullIfEmpty(options.GetExtension(OptionsExtensions.DefaultsFile)),
            DefaultsFileIsPacket = options.GetExtension(OptionsExtensions.DefaultsFileIsPacket),
            Indexes = [.. options.GetExtension(OptionsExtensions.Index) ?? []],
            Fields = fields
        };
    }

    private ModelField? ReadField(DescriptorProto message, FieldDescriptorProto field, SourceLocation location)
    {
        bool isMap = message.NestedType.Any(nested => nested.Options?.MapEntry == true && field.TypeName.EndsWith($".{message.Name}.{nested.Name}"));
        (ValueKind Kind, string? TypeName)? type = isMap ? ReadMapType(message, field) : ReadType(field);
        if (type is null)
        {
            problems.Add(location, $"{message.Name}.{field.Name}: {Describe(field, isMap)} is not supported. Use bool, int32, int64, double, string, Byte, Uuid, google.protobuf.Timestamp, map<string, string>, or a message or enum from these files");
            return null;
        }

        Packet packet = field.Options?.GetExtension(OptionsExtensions.Packet) ?? new Packet();
        Db db = field.Options?.GetExtension(OptionsExtensions.Db) ?? new Db();
        return new ModelField
        {
            Name = Names.ToPascalCase(field.Name),
            ProtoName = field.Name,
            Column = NullIfEmpty(db.Column) ?? field.Name,
            Location = location,
            Kind = type.Value.Kind,
            TypeName = type.Value.TypeName,
            IsRepeated = field.Label == FieldDescriptorProto.Types.Label.Repeated && !isMap,
            IsMap = isMap,
            IsOptional = field.Proto3Optional,
            IsNullable = db.Nullable,
            IsKey = db.Key,
            IsCounter = db.Counter,
            IsLastUpdated = db.LastUpdated,
            CustomPacketFields = [.. packet.Custom],
            PacketPath = packet.Omit || packet.Custom.Count > 0 ? null : NullIfEmpty(packet.Name) ?? Names.ToCamelCase(field.Name),
            IsLenient = packet.Lenient
        };
    }

    private (ValueKind, string?)? ReadType(FieldDescriptorProto field)
    {
        return field.Type switch
        {
            FieldType.Bool => (ValueKind.Bool, null),
            FieldType.Int32 => (ValueKind.Int32, null),
            FieldType.Int64 => (ValueKind.Int64, null),
            FieldType.Double => (ValueKind.Double, null),
            FieldType.String => (ValueKind.Text, null),
            FieldType.Message when field.TypeName == IdType => (ValueKind.Id, null),
            FieldType.Message when field.TypeName == ByteType => (ValueKind.Byte, null),
            FieldType.Message when field.TypeName == TimeType => (ValueKind.Time, null),
            FieldType.Message when messages.TryGetValue(field.TypeName, out string? name) => (ValueKind.Message, name),
            FieldType.Enum when enums.TryGetValue(field.TypeName, out string? name) => (ValueKind.Enum, name),
            _ => null
        };
    }

    private static (ValueKind, string?)? ReadMapType(DescriptorProto message, FieldDescriptorProto field)
    {
        DescriptorProto entry = message.NestedType.First(nested => field.TypeName.EndsWith("." + nested.Name));
        return entry.Field.All(part => part.Type == FieldType.String) ? (ValueKind.Text, null) : null;
    }

    private static string Describe(FieldDescriptorProto field, bool isMap)
    {
        return isMap ? "this map" : field.TypeName.Length > 0 ? field.TypeName.TrimStart('.') : field.Type.ToString().ToLowerInvariant();
    }

    private void CheckMessage(ModelMessage message)
    {
        if (message.Table != null && message.Composite != null)
        {
            problems.Add(message.Location, $"{message.Name} cannot be both a table and a composite");
        }
        if (message.Table != null && !message.Keys.Any())
        {
            problems.Add(message.Location, $"{message.Name} is a table, so it needs a field with (db).key = true");
        }
        if (message.Table == null && message.DefaultsFile != null)
        {
            problems.Add(message.Location, $"{message.Name} has defaults_file but is not a table");
        }
        if (message.DefaultsFileIsPacket && (message.DefaultsFile == null || message.PacketName == null))
        {
            problems.Add(message.Location, $"{message.Name} has defaults_file_is_packet, so it needs defaults_file and a packet");
        }
        foreach (Generator.Options.Index index in message.Indexes)
        {
            if (message.Table == null || index.Name.Length == 0 || index.Columns.Count == 0)
            {
                problems.Add(message.Location, $"{message.Name}: an index needs a table, a name and columns");
            }
            foreach (string column in index.Columns.Where(c => message.Fields.All(f => f.Column != c)))
            {
                problems.Add(message.Location, $"{message.Name}: index {index.Name} uses column {column}, which the table does not have");
            }
        }
        foreach (ModelField field in message.Fields)
        {
            CheckField(message, field);
        }
    }

    private void CheckField(ModelMessage message, ModelField field)
    {
        void Problem(string text)
        {
            problems.Add(field.Location, $"{message.Name}.{field.ProtoName}: {text}");
        }

        if (field.ProtoName != field.ProtoName.ToLowerInvariant() || field.Column != field.Column.ToLowerInvariant())
        {
            Problem("write field and column names in snake_case");
        }
        if (message.Table == null && (field.IsKey || field.IsCounter))
        {
            Problem("only fields of a table can be a key or counter");
        }
        if (field.IsKey && (field.IsRepeated || field.IsMap || field.IsOptional))
        {
            Problem("a key has to be a single required value");
        }
        if (field.IsNullable && !field.IsRepeated)
        {
            Problem("nullable is for lists; for a single value use optional");
        }
        if (field.IsLastUpdated && (message.Table == null || field.Kind != ValueKind.Time || field.IsRepeated || field.IsKey))
        {
            Problem("last_updated is for a single timestamp column of a table");
        }
        if (field.IsCounter && (field.IsKey || field.IsRepeated || field.IsMap || field.IsOptional || field.Kind is not (ValueKind.Int32 or ValueKind.Int64 or ValueKind.Double)))
        {
            Problem("a counter has to be a single required number");
        }
        if (message.IsStored && field.Kind == ValueKind.Message && Messages.First(m => m.Name == field.TypeName).Composite == null)
        {
            Problem($"{field.TypeName} is stored here, so it needs option (composite)");
        }
        if (message.IsStored && field.Kind == ValueKind.Enum && Enums.First(e => e.Name == field.TypeName).DbName == null)
        {
            Problem($"{field.TypeName} is stored here, so it needs option (db_enum)");
        }
    }

    private static string? NullIfEmpty(string? text)
    {
        return string.IsNullOrEmpty(text) ? null : text;
    }
}