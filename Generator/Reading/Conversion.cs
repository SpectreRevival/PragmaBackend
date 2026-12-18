using Google.Protobuf.Reflection;
using FieldType = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Type;

namespace Generator.Reading;

/// <summary>C# to convert one value. {0} is the value to convert.</summary>
public sealed record Conversion(string ToPacket, string FromPacket)
{
    private static readonly Conversion Same = new("{0}", "{0}");

    /// <summary>How a value of ours becomes the type the packet has, or null if that is not possible.</summary>
    public static Conversion? Find(ModelField field, FieldDescriptorProto packetField, PacketCatalog packets, IReadOnlyList<ModelMessage> model)
    {
        return (field.Kind, packetField.Type) switch
        {
            (ValueKind.Bool, FieldType.Bool) => Same,
            (ValueKind.Text, FieldType.String) => Same,
            (ValueKind.Double, FieldType.Double) => Same,
            (ValueKind.Int32, FieldType.Int32) => Same,
            (ValueKind.Int64, FieldType.Int64) => Same,
            (ValueKind.Int32, FieldType.Uint32) => new("(uint){0}", "(int){0}"),
            (ValueKind.Byte, FieldType.Uint32) => new("(uint){0}", "(byte){0}"),
            (ValueKind.Byte, FieldType.Int32) => new("(int){0}", "(byte){0}"),
            // versions are stored as int64 but sent as int32
            (ValueKind.Int64, FieldType.Int32) => new("(int){0}", "{0}"),

            // the game sends most numbers as doubles, and large ones as text
            (ValueKind.Int32, FieldType.Double) => new("{0}", "(int){0}"),
            (ValueKind.Int64, FieldType.Double) => new("{0}", "(long){0}"),
            (ValueKind.Int32 or ValueKind.Int64 or ValueKind.Double, FieldType.String) => Text("Number", NumberType(field)),

            (ValueKind.Id, FieldType.String) => Text("Id", null),
            (ValueKind.Time, FieldType.String) => Text("Time", null),

            (ValueKind.Enum, FieldType.Enum) => new($"({packets.EnumClasses[packetField.TypeName]}){{0}}", $"({field.TypeName}){{0}}"),
            (ValueKind.Enum, FieldType.String) => new("{0}.ToString()", $"PacketText.ToEnum<{field.TypeName}>({{0}})"),

            (ValueKind.Message, FieldType.Message) when PacketNameOf(field, model) == packets.MessageOf(packetField)?.Name
                => new("{0}.ToPacket()", $"{field.TypeName}.FromPacket({{0}})"),
            // json inside of a text
            (ValueKind.Message, FieldType.String) when PacketNameOf(field, model) is string name && packets.Find(name) is PacketMessage message
                => new("PacketText.FromMessage({0}.ToPacket())", $"{field.TypeName}.FromPacket(PacketText.ToMessage<{message.ClassName}>({{0}}))"),
            _ => null
        };

        Conversion Text(string type, string? genericType)
        {
            string lenient = field.IsLenient ? "OrDefault" : "";
            string generic = genericType is null ? "" : $"<{genericType}>";
            return new($"PacketText.From{type}({{0}})", $"PacketText.To{type}{lenient}{generic}({{0}})");
        }
    }

    private static string NumberType(ModelField field)
    {
        return field.Kind switch
        {
            ValueKind.Int32 => "int",
            ValueKind.Int64 => "long",
            _ => "double"
        };
    }

    private static string? PacketNameOf(ModelField field, IReadOnlyList<ModelMessage> model)
    {
        return model.FirstOrDefault(message => message.Name == field.TypeName)?.PacketName;
    }
}
