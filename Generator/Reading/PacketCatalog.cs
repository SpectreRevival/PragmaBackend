using Google.Protobuf.Reflection;
using Label = Google.Protobuf.Reflection.FieldDescriptorProto.Types.Label;

namespace Generator.Reading;

/// <summary>The messages the game sends and expects, which we have to match exactly.</summary>
public sealed class PacketCatalog
{
    private readonly Dictionary<string, PacketMessage> messages = [];

    public PacketCatalog(IEnumerable<FileDescriptorProto> files)
    {
        foreach (FileDescriptorProto file in files)
        {
            string classPrefix = string.IsNullOrEmpty(file.Options?.CsharpNamespace) ? string.Join('.', file.Package.Split('.').Select(part => Names.PacketProperty(part, ""))) : file.Options.CsharpNamespace;
            AddAll(file.MessageType, $".{file.Package}", classPrefix);
            AddEnums(file.EnumType, $".{file.Package}", classPrefix);
        }
    }

    public Dictionary<string, string> EnumClasses { get; } = [];

    public PacketMessage? Find(string name)
    {
        return messages.Values.FirstOrDefault(message => message.Name == name);
    }

    public PacketMessage? MessageOf(FieldDescriptorProto field)
    {
        return messages.GetValueOrDefault(field.TypeName);
    }

    private void AddAll(IEnumerable<DescriptorProto> types, string protoPrefix, string classPrefix)
    {
        foreach (DescriptorProto type in types)
        {
            string protoName = $"{protoPrefix}.{type.Name}";
            string className = $"{classPrefix}.{type.Name}";
            messages[protoName] = new PacketMessage(type, className);
            AddAll(type.NestedType, protoName, className + ".Types");
            AddEnums(type.EnumType, protoName, className + ".Types");
        }
    }

    private void AddEnums(IEnumerable<EnumDescriptorProto> types, string protoPrefix, string classPrefix)
    {
        foreach (EnumDescriptorProto type in types)
        {
            EnumClasses[$"{protoPrefix}.{type.Name}"] = $"{classPrefix}.{type.Name}";
        }
    }
}

public sealed record PacketMessage(DescriptorProto Descriptor, string ClassName)
{
    public string Name => Descriptor.Name;

    public FieldDescriptorProto? Field(string name)
    {
        return Descriptor.Field.FirstOrDefault(f => f.Name == name);
    }

    public bool IsMap(FieldDescriptorProto field)
    {
        return Descriptor.NestedType.Any(nested => nested.Options?.MapEntry == true && field.TypeName.EndsWith($".{Name}.{nested.Name}"));
    }

    public bool IsRepeated(FieldDescriptorProto field)
    {
        return field.Label == Label.Repeated && !IsMap(field);
    }
}
