using System.Text.Json;

using Google.Protobuf.Reflection;

namespace Generator.Reading;

/// <summary>One RPC, declared as an rpc in a service. Its name on the wire is Service.MethodRequest.</summary>
public sealed record RpcDefinition
{
    public required string Service { get; init; }
    public required string Method { get; init; }
    public required SourceLocation Location { get; init; }

    /// <summary>The C# type the processor receives, and the packet it is read from.</summary>
    public required RpcType Request { get; init; }
    public required RpcType Response { get; init; }

    public string RequestName => $"{Service}.{Method}Request";
    public string ResponseName => $"{Service}.{Method}Response";
}

/// <summary>Either a packet, used as it is, or one of our messages, converted from or to its packet.</summary>
public sealed record RpcType(string ClassName, PacketMessage Packet, ModelMessage? Model);

/// <summary>Reads the services in Model/protos.</summary>
public sealed class RpcReader(Problems problems, PacketCatalog packets, IReadOnlyList<ModelMessage> model, string modelNamespace)
{
    public List<RpcDefinition> Rpcs { get; } = [];

    /// <param name="knownNames">The names in rpctypes.json, or null to not check them.</param>
    public void Read(IReadOnlyList<FileDescriptorProto> files, HashSet<string>? knownNames)
    {
        foreach (FileDescriptorProto file in files)
        {
            for (int s = 0; s < file.Service.Count; s++)
            {
                ServiceDescriptorProto service = file.Service[s];
                for (int m = 0; m < service.Method.Count; m++)
                {
                    if (Read(service, service.Method[m], SourceLocation.OfMethod(file, s, m), knownNames) is RpcDefinition rpc)
                    {
                        Rpcs.Add(rpc);
                    }
                }
            }
        }
    }

    public static HashSet<string> ReadKnownNames(string rpcTypesFile)
    {
        using FileStream file = File.OpenRead(rpcTypesFile);
        return [.. JsonSerializer.Deserialize<Dictionary<string, int>>(file)!.Keys];
    }

    private RpcDefinition? Read(ServiceDescriptorProto service, MethodDescriptorProto method, SourceLocation location, HashSet<string>? knownNames)
    {
        string name = $"{service.Name}.{method.Name}";
        if (method.ClientStreaming || method.ServerStreaming)
        {
            problems.Add(location, $"{name}: streaming is not supported");
            return null;
        }
        RpcType? request = TypeOf(method.InputType, location, name);
        RpcType? response = TypeOf(method.OutputType, location, name);
        RpcDefinition? rpc = request is null || response is null ? null : new RpcDefinition
        {
            Service = service.Name,
            Method = method.Name,
            Location = location,
            Request = request,
            Response = response
        };
        if (rpc != null && knownNames != null)
        {
            foreach (string wireName in new[] { rpc.RequestName, rpc.ResponseName }.Where(n => !knownNames.Contains(n)))
            {
                string? similar = knownNames.Where(n => n.StartsWith(service.Name + ".")).OrderBy(n => Distance(n, wireName)).FirstOrDefault();
                problems.Add(location, $"{wireName} is not in rpctypes.json, so the game does not know it{(similar is null ? "" : $". Did you mean {similar}?")}");
            }
        }
        return rpc;
    }

    private RpcType? TypeOf(string protoName, SourceLocation location, string rpcName)
    {
        if (protoName == ".google.protobuf.Empty")
        {
            // for the many rpcs whose request or response is {}
            return new RpcType("Google.Protobuf.WellKnownTypes.Empty", new PacketMessage(new DescriptorProto { Name = "Empty" }, "Google.Protobuf.WellKnownTypes.Empty"), null);
        }
        if (protoName.StartsWith(".spectre."))
        {
            ModelMessage? message = model.FirstOrDefault(m => m.Name == protoName[".spectre.".Length..]);
            if (message?.PacketName is null || packets.Find(message.PacketName) is not PacketMessage packet)
            {
                problems.Add(location, $"{rpcName}: {protoName.TrimStart('.')} is never sent, so it cannot be used in an rpc");
                return null;
            }
            return new RpcType($"{modelNamespace}.{message.Name}", packet, message);
        }
        if (packets.MessageOf(new FieldDescriptorProto { TypeName = protoName }) is PacketMessage packetType)
        {
            return new RpcType(packetType.ClassName, packetType, null);
        }
        problems.Add(location, $"{rpcName}: {protoName.TrimStart('.')} is neither one of our messages nor a packet");
        return null;
    }

    // to suggest the name that was probably meant
    private static int Distance(string a, string b)
    {
        int[] previous = [.. Enumerable.Range(0, b.Length + 1)];
        for (int i = 1; i <= a.Length; i++)
        {
            int[] current = [i, .. new int[b.Length]];
            for (int j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
            previous = current;
        }
        return previous[b.Length];
    }
}