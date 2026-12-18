using Generator.Options;

namespace Generator.Reading;

public enum ValueKind
{
    Bool,
    Int32,
    Int64,
    Double,
    Text,
    Id,
    Byte,
    Time,
    Message,
    Enum
}

/// <summary>One of our classes, as described by a message in Model/protos.</summary>
public sealed record ModelMessage
{
    public required string Name { get; init; }
    public required SourceLocation Location { get; init; }
    public required string? Table { get; init; }
    public required string? Composite { get; init; }

    /// <summary>Name of the message in Packets, or null if it is never sent.</summary>
    public required string? PacketName { get; init; }
    public required IReadOnlyList<PacketConstant> PacketConstants { get; init; }
    public required IReadOnlyList<string> PacketUnused { get; init; }
    public required string? DefaultsFile { get; init; }
    public required bool DefaultsFileIsPacket { get; init; }
    public required IReadOnlyList<Generator.Options.Index> Indexes { get; init; }
    public required IReadOnlyList<ModelField> Fields { get; init; }

    public bool IsStored => Table != null || Composite != null;
    public IEnumerable<ModelField> Keys => Fields.Where(f => f.IsKey);
}

public sealed record ModelField
{
    /// <summary>Name of the C# property.</summary>
    public required string Name { get; init; }

    /// <summary>Name in the .proto file.</summary>
    public required string ProtoName { get; init; }

    /// <summary>Name of the column, or of the attribute in a composite.</summary>
    public required string Column { get; init; }
    public required SourceLocation Location { get; init; }
    public required ValueKind Kind { get; init; }

    /// <summary>Name of the message or enum, for those kinds.</summary>
    public required string? TypeName { get; init; }
    public required bool IsRepeated { get; init; }

    /// <summary>A map from text to text.</summary>
    public required bool IsMap { get; init; }
    public required bool IsOptional { get; init; }

    /// <summary>A list whose column may be null.</summary>
    public required bool IsNullable { get; init; }
    public required bool IsKey { get; init; }
    public required bool IsCounter { get; init; }

    /// <summary>Set by a trigger on every update.</summary>
    public required bool IsLastUpdated { get; init; }

    /// <summary>Packet fields that hand-written methods convert this field to and from.</summary>
    public required IReadOnlyList<string> CustomPacketFields { get; init; }

    /// <summary>Where it is in the packet, or null if it is not sent or converted by hand.</summary>
    public required string? PacketPath { get; init; }
    public required bool IsLenient { get; init; }
}

public sealed record ModelEnum
{
    public required string Name { get; init; }
    public required SourceLocation Location { get; init; }
    public required string? DbName { get; init; }
    /// <summary>C# name, number, and label in the database.</summary>
    public required IReadOnlyList<(string Name, int Number, string Label)> Values { get; init; }
}
