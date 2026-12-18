using Google.Protobuf.Reflection;

namespace Generator.Reading;

/// <summary>Where something is in a .proto file: the path protobuf uses to look up line numbers.</summary>
public sealed record SourceLocation(FileDescriptorProto File, int[] Path)
{
    // field numbers in descriptor.proto
    private const int MessageInFile = 4;
    private const int EnumInFile = 5;
    private const int ServiceInFile = 6;
    private const int MethodInService = 2;
    private const int FieldInMessage = 2;

    public static SourceLocation OfMessage(FileDescriptorProto file, int index)
    {
        return new SourceLocation(file, [MessageInFile, index]);
    }

    public static SourceLocation OfEnum(FileDescriptorProto file, int index)
    {
        return new SourceLocation(file, [EnumInFile, index]);
    }

    public static SourceLocation OfMethod(FileDescriptorProto file, int service, int method)
    {
        return new SourceLocation(file, [ServiceInFile, service, MethodInService, method]);
    }

    public SourceLocation Field(int index)
    {
        return this with { Path = [.. Path, FieldInMessage, index] };
    }
}

/// <summary>Collects mistakes in the .proto files, so one build shows all of them.</summary>
public sealed class Problems
{
    private readonly List<string> lines = [];

    public bool Any => lines.Count > 0;

    public void Add(SourceLocation location, string message)
    {
        IList<int>? span = location.File.SourceCodeInfo?.Location.FirstOrDefault(l => l.Path.SequenceEqual(location.Path))?.Span;
        string position = span is null ? "" : $"({span[0] + 1},{span[1] + 1})";
        lines.Add($"{location.File.Name}{position}: error SPECTRE: {message}");
    }

    /// <summary>In the format msbuild understands, so editors can jump to the line.</summary>
    public void WriteTo(TextWriter output)
    {
        lines.ForEach(output.WriteLine);
    }
}
