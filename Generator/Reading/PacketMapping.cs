using Generator.Options;

using Google.Protobuf.Reflection;

using FieldType = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Type;

namespace Generator.Reading;

public sealed record MappedField(ModelField Field, PacketLocation Location, Conversion Conversion);

public sealed record MappedConstant(PacketConstant Constant, PacketLocation Location);

/// <summary>A field in a packet, and the messages it is inside of.</summary>
public sealed record PacketLocation(IReadOnlyList<PacketParent> Parents, PacketMessage Message, FieldDescriptorProto Field)
{
    public string Property => Names.PacketProperty(Field.Name, Message.Name);
}

/// <summary>A nested message on the way to a field. The path is the one from the packet, such as ext.details.</summary>
public sealed record PacketParent(string Path, string Property, PacketMessage Type);

/// <summary>
/// Matches one of our messages with its packet. The packet is a contract with the game, so every field in it has to be
/// accounted for: by one of our fields, a constant, or packet_unused. Anything else is reported as a problem.
/// </summary>
public sealed class PacketMapping
{
    private readonly Problems problems;
    private readonly PacketCatalog packets;
    private readonly ModelMessage message;
    private readonly HashSet<string> covered = [];

    private PacketMapping(ModelMessage message, PacketMessage packet, PacketCatalog packets, IReadOnlyList<ModelMessage> model, Problems problems)
    {
        this.message = message;
        this.packets = packets;
        this.problems = problems;
        Packet = packet;

        foreach (ModelField field in message.Fields.Where(f => f.PacketPath != null))
        {
            if (Locate(field.PacketPath!, field.Location, $"{message.Name}.{field.ProtoName}") is PacketLocation location
                && MapField(field, location, model) is MappedField mapped)
            {
                Fields.Add(mapped);
            }
        }
        foreach (PacketConstant constant in message.PacketConstants)
        {
            if (Locate(constant.Name, message.Location, $"{message.Name} packet_constant") is PacketLocation location)
            {
                CheckConstant(constant, location);
                Constants.Add(new MappedConstant(constant, location));
            }
        }
        foreach (ModelField field in message.Fields.Where(f => f.CustomPacketFields.Count > 0))
        {
            foreach (string path in field.CustomPacketFields)
            {
                Locate(path, field.Location, $"{message.Name}.{field.ProtoName} custom");
            }
            CustomFields.Add(field);
        }
        foreach (string unused in message.PacketUnused)
        {
            Locate(unused, message.Location, $"{message.Name} packet_unused");
        }
        ReportMissing(packet, "");
    }

    public PacketMessage Packet { get; }
    public List<MappedField> Fields { get; } = [];
    public List<MappedConstant> Constants { get; } = [];

    /// <summary>Fields converted by hand-written methods.</summary>
    public List<ModelField> CustomFields { get; } = [];

    public static PacketMapping? Create(ModelMessage message, PacketCatalog packets, IReadOnlyList<ModelMessage> model, Problems problems)
    {
        if (message.PacketName is null)
        {
            return null;
        }
        if (packets.Find(message.PacketName) is not PacketMessage packet)
        {
            problems.Add(message.Location, $"there is no packet called {message.PacketName}. Set option (packet_message) if it has another name, or option (no_packet) = true if it is never sent");
            return null;
        }
        return new PacketMapping(message, packet, packets, model, problems);
    }

    private PacketLocation? Locate(string path, SourceLocation source, string what)
    {
        List<PacketParent> parents = [];
        PacketMessage current = Packet;
        string[] parts = path.Split('.');
        for (int i = 0; i < parts.Length; i++)
        {
            if (current.Field(parts[i]) is not FieldDescriptorProto field)
            {
                problems.Add(source, $"{what}: packet {current.Name} has no field '{parts[i]}'. It has {string.Join(", ", current.Descriptor.Field.Select(f => f.Name))}");
                return null;
            }
            if (i == parts.Length - 1)
            {
                if (!covered.Add(path))
                {
                    problems.Add(source, $"{what}: packet field '{path}' is used more than once");
                }
                return new PacketLocation(parents, current, field);
            }
            if (packets.MessageOf(field) is not PacketMessage next || current.IsRepeated(field) || current.IsMap(field))
            {
                problems.Add(source, $"{what}: packet field '{parts[i]}' is not a nested message, so '{path}' does not exist");
                return null;
            }
            parents.Add(new PacketParent(string.Join('.', parts[..(i + 1)]), Names.PacketProperty(field.Name, current.Name), next));
            current = next;
        }
        return null;
    }

    private MappedField? MapField(ModelField field, PacketLocation location, IReadOnlyList<ModelMessage> model)
    {
        FieldDescriptorProto packetField = location.Field;
        bool sameShape = field.IsRepeated == location.Message.IsRepeated(packetField) && field.IsMap == location.Message.IsMap(packetField);
        Conversion? conversion = field.IsMap ? new Conversion("{0}", "{0}") : Conversion.Find(field, packetField, packets, model);
        if (!sameShape || conversion is null)
        {
            problems.Add(field.Location, $"{message.Name}.{field.ProtoName} is {Describe(field)}, which cannot be sent as {Describe(location)} in packet field '{field.PacketPath}'");
            return null;
        }
        if (field.IsOptional && packetField.Type != FieldType.Message && !packetField.Proto3Optional)
        {
            problems.Add(field.Location, $"{message.Name}.{field.ProtoName} is optional, but packet field '{field.PacketPath}' always has a value");
            return null;
        }
        return new MappedField(field, location, conversion);
    }

    private void CheckConstant(PacketConstant constant, PacketLocation location)
    {
        bool matches = !location.Message.IsRepeated(location.Field) && constant.ValueCase switch
        {
            PacketConstant.ValueOneofCase.Text => location.Field.Type == FieldType.String,
            PacketConstant.ValueOneofCase.Number => location.Field.Type is FieldType.Double or FieldType.Int32 or FieldType.Int64 or FieldType.Uint32,
            PacketConstant.ValueOneofCase.Flag => location.Field.Type == FieldType.Bool,
            _ => false
        };
        if (!matches)
        {
            problems.Add(message.Location, $"{message.Name}: packet_constant '{constant.Name}' needs a value that fits {Describe(location)}");
        }
    }

    private void ReportMissing(PacketMessage packet, string prefix)
    {
        foreach (FieldDescriptorProto field in packet.Descriptor.Field)
        {
            string path = prefix + field.Name;
            if (covered.Contains(path))
            {
                continue;
            }
            if (covered.Any(other => other.StartsWith(path + ".")) && packets.MessageOf(field) is PacketMessage nested)
            {
                ReportMissing(nested, path + ".");
                continue;
            }
            problems.Add(message.Location, $"{message.Name}: packet field '{path}' is not accounted for. Add a field for it, a packet_constant, or packet_unused if we don't need it");
        }
    }

    private static string Describe(ModelField field)
    {
        string type = field.IsMap ? "a map" : field.TypeName ?? field.Kind.ToString().ToLowerInvariant();
        return field.IsRepeated ? $"a list of {type}" : type;
    }

    private static string Describe(PacketLocation location)
    {
        string type = location.Field.TypeName.Length > 0 ? location.Field.TypeName.Split('.')[^1] : location.Field.Type.ToString().ToLowerInvariant();
        return location.Message.IsMap(location.Field) ? "a map" : location.Message.IsRepeated(location.Field) ? $"a list of {type}" : type;
    }
}