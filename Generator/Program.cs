using Generator.Options;
using Generator.Reading;
using Generator.Writing;

using Google.Protobuf;
using Google.Protobuf.Compiler;
using Google.Protobuf.Reflection;

// A protoc plugin: protoc parses the files, sends them to our standard input, and writes the files we answer with.
// Anything else written to standard output would break that, so problems go to standard error.

ExtensionRegistry registry =
[
    OptionsExtensions.Packet, OptionsExtensions.Db,
    OptionsExtensions.Table, OptionsExtensions.Composite, OptionsExtensions.PacketMessage, OptionsExtensions.NoPacket,
    OptionsExtensions.PacketConstant, OptionsExtensions.PacketUnused, OptionsExtensions.DefaultsFile, OptionsExtensions.DefaultsFileIsPacket, OptionsExtensions.Index,
    OptionsExtensions.DbEnum, OptionsExtensions.DbValue
];
using Stream input = Console.OpenStandardInput();
CodeGeneratorRequest request = CodeGeneratorRequest.Parser.WithExtensionRegistry(registry).ParseFrom(input);

Dictionary<string, string> options = request.Parameter.Split(',', StringSplitOptions.RemoveEmptyEntries)
    .Select(option => option.Split('=', 2))
    .ToDictionary(pair => pair[0], pair => pair[1]);
string classNamespace = options["namespace"];

Problems problems = new();
List<FileDescriptorProto> requested = [.. request.ProtoFile.Where(file => request.FileToGenerate.Contains(file.Name))];
ModelReader model = new(problems);
model.Read([.. requested.Where(file => file.Package == "spectre")]);
PacketCatalog packets = new(requested.Where(file => file.Package != "spectre"));
Dictionary<ModelMessage, PacketMapping?> mappings = model.Messages.ToDictionary(message => message, message => PacketMapping.Create(message, packets, model.Messages, problems));
RpcReader rpcs = new(problems, packets, model.Messages, classNamespace);
rpcs.Read([.. requested.Where(file => file.Package == "spectre")], options.TryGetValue("rpc_names", out string? rpcNames) ? RpcReader.ReadKnownNames(rpcNames) : null);

if (problems.Any)
{
    problems.WriteTo(Console.Error);
    return 1;
}

CodeGeneratorResponse response = new() { SupportedFeatures = (ulong)CodeGeneratorResponse.Types.Feature.Proto3Optional };
void AddFile(string name, string content)
{
    response.File.Add(new CodeGeneratorResponse.Types.File { Name = name, Content = content });
}

HashSet<string> parts = [.. options.GetValueOrDefault("parts", "model").Split('+')];
if (parts.Contains("model"))
{
    ClassWriter classes = new(classNamespace);
    foreach (ModelMessage message in model.Messages)
    {
        AddFile($"{message.Name}.g.cs", classes.Write(message, mappings[message]));
    }
    foreach (ModelEnum type in model.Enums)
    {
        AddFile($"{type.Name}.g.cs", classes.WriteEnum(type));
    }
    AddFile("GeneratedDatabase.g.cs", SchemaWriter.Write(classNamespace, model.Messages, model.Enums));
}
if (parts.Contains("processors"))
{
    string processorNamespace = options["processor_namespace"];
    foreach (RpcDefinition rpc in rpcs.Rpcs)
    {
        AddFile($"{rpc.Service}/{ProcessorWriter.ClassName(rpc)}.g.cs", ProcessorWriter.Write(rpc, processorNamespace));
    }
}

using Stream output = Console.OpenStandardOutput();
response.WriteTo(output);
return 0;