using Generator.Options;
using Generator.Reading;
using System.Globalization;
using System.Text.Json;

namespace Generator.Writing;

/// <summary>Writes ToPacket and FromPacket.</summary>
public static class PacketWriter
{
    public static void Write(CodeWriter code, ModelMessage message, PacketMapping mapping)
    {
        code.Line();
        using (code.Block($"public {mapping.Packet.ClassName} ToPacket()"))
        {
            WriteToPacket(code, mapping);
        }
        code.Line();
        using (code.Block($"public static {message.Name} FromPacket({mapping.Packet.ClassName} packet)"))
        {
            WriteFromPacket(code, message, mapping);
        }
    }

    private static void WriteToPacket(CodeWriter code, PacketMapping mapping)
    {
        code.Line($"{mapping.Packet.ClassName} packet = new();");
        IEnumerable<PacketParent> parents = mapping.Fields.SelectMany(f => f.Location.Parents).Concat(mapping.Constants.SelectMany(c => c.Location.Parents));
        foreach (PacketParent parent in parents.DistinctBy(p => p.Path))
        {
            code.Line($"{parent.Type.ClassName} {Variable(parent.Path)} = new();");
            code.Line($"{Variable(ParentPath(parent.Path))}.{parent.Property} = {Variable(parent.Path)};");
        }
        foreach (MappedField mapped in mapping.Fields)
        {
            ModelField field = mapped.Field;
            string target = $"{Target(mapped.Location)}.{mapped.Location.Property}";
            if (field.IsMap)
            {
                code.Line($"{target}.Add({field.Name});");
            }
            else if (field.IsRepeated)
            {
                code.Line($"{target}.AddRange({ConvertAll(field.Name, mapped.Conversion.ToPacket)});");
            }
            else if (field.IsOptional)
            {
                string value = Names.ToCamelCase(field.Column) + "Value";
                using (code.Block($"if ({field.Name} is {{ }} {value})"))
                {
                    code.Line($"{target} = {Convert(value, mapped.Conversion.ToPacket)};");
                }
            }
            else
            {
                code.Line($"{target} = {Convert(field.Name, mapped.Conversion.ToPacket)};");
            }
        }
        foreach (MappedConstant constant in mapping.Constants)
        {
            code.Line($"{Target(constant.Location)}.{constant.Location.Property} = {Literal(constant.Constant)};");
        }
        code.Line("return packet;");
    }

    private static void WriteFromPacket(CodeWriter code, ModelMessage message, PacketMapping mapping)
    {
        foreach (PacketParent parent in mapping.Fields.SelectMany(f => f.Location.Parents).DistinctBy(p => p.Path))
        {
            code.Line($"{parent.Type.ClassName} {Variable(parent.Path)} = {Variable(ParentPath(parent.Path))}.{parent.Property} ?? new();");
        }
        using (code.Block($"return new {message.Name}", "};"))
        {
            foreach (MappedField mapped in mapping.Fields)
            {
                code.Line($"{mapped.Field.Name} = {ReadValue(mapped)},");
            }
            // fields that are not in the packet still need a value, the caller has to fill them in
            foreach (ModelField field in message.Fields.Where(f => f.PacketPath == null && !f.IsOptional))
            {
                code.Line($"{field.Name} = {EmptyValue(field)},");
            }
        }
    }

    private static string ReadValue(MappedField mapped)
    {
        ModelField field = mapped.Field;
        string source = $"{Target(mapped.Location)}.{mapped.Location.Property}";
        if (field.IsMap)
        {
            return $"new({source})";
        }
        if (field.IsRepeated)
        {
            return $"[.. {ConvertAll(source, mapped.Conversion.FromPacket)}]";
        }
        bool isMessage = mapped.Location.Field.TypeName.Length > 0 && field.Kind == ValueKind.Message;
        if (field.IsOptional)
        {
            string isSet = isMessage ? $"{source} != null" : $"{Target(mapped.Location)}.Has{mapped.Location.Property}";
            return $"{isSet} ? {Convert(source, mapped.Conversion.FromPacket)} : null";
        }
        // a nested message that was left out means the same as an empty one
        return Convert(isMessage ? $"{source} ?? new()" : source, mapped.Conversion.FromPacket);
    }

    private static string EmptyValue(ModelField field)
    {
        return field.IsRepeated ? "[]" : field.IsMap ? "new()" : field.Kind switch
        {
            ValueKind.Text => "\"\"",
            ValueKind.Message => "null!",
            _ => "default"
        };
    }

    private static string Convert(string value, string conversion)
    {
        return string.Format(CultureInfo.InvariantCulture, conversion, value);
    }

    private static string ConvertAll(string values, string conversion)
    {
        return conversion == "{0}" ? values : $"{values}.Select(item => {Convert("item", conversion)})";
    }

    private static string Literal(PacketConstant constant)
    {
        return constant.ValueCase switch
        {
            PacketConstant.ValueOneofCase.Text => JsonSerializer.Serialize(constant.Text),
            PacketConstant.ValueOneofCase.Flag => constant.Flag ? "true" : "false",
            _ => constant.Number.ToString("R", CultureInfo.InvariantCulture)
        };
    }

    private static string Target(PacketLocation location)
    {
        return location.Parents.Count == 0 ? "packet" : Variable(location.Parents[^1].Path);
    }

    private static string ParentPath(string path)
    {
        int dot = path.LastIndexOf('.');
        return dot < 0 ? "" : path[..dot];
    }

    // ext.details to extDetailsPacket
    private static string Variable(string path)
    {
        return path.Length == 0 ? "packet" : string.Concat(path.Split('.').Select((part, i) => i == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..])) + "Packet";
    }
}
