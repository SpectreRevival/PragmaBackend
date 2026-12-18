using System.Diagnostics;
using System.Text;

using FluentAssertions;
using FluentAssertions.Extensions;

using Microsoft.Extensions.Configuration;

using Model.Persistence;

namespace Tests;

[TestClass]
public class TestEnvironment
{
    // a Compose project of its own (see docker-compose.test.yml), so the tests never share a container, port or
    // database with a development setup
    private const string ComposeProject = "pragmabackend-tests";
    private const string BackendContainer = "pragmabackend-tests";
    private const string DatabaseContainer = "pragmabackend-tests-pgdb";
    private const string Compose = $"compose -p {ComposeProject} -f docker-compose.yml -f docker-compose.test.yml";

    /// <summary>Where the backend of the tests answers HTTP requests, such as signing in.</summary>
    public const string BackendHttpUrl = "http://127.0.0.1:31330";
    /// <summary>Where the backend of the tests takes websocket connections and HTTP/2 requests.</summary>
    public const string BackendUrl = "127.0.0.1:31331";

    private static readonly IConfiguration config = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile(Path.Combine("resources", "test.env.json"), optional: false, reloadOnChange: true)
        .Build();
    public static bool BuildImage(string workingDirectory, string imageName, string dockerfilePath, string contextDir, string[]? buildArguments = null)
    {
        string arguments = $"build -t {imageName}:latest -f \"{dockerfilePath}\"";
        if (buildArguments != null && buildArguments.Length != 0)
        {
            arguments += " ";
            foreach (var arg in buildArguments)
            {
                arguments += $"--build-arg {arg}";
            }
        }
        arguments += $" \"{contextDir}\"";
        (int ExitCode, _, _) = RunDockerCommand(arguments, workingDirectory);
        return ExitCode == 0;
    }

    [AssemblyInitialize]
    public static void TestEnvironmentInit(TestContext _)
    {
        // base directory is .../PragmaBackend/Proj/bin/Debug/dotnetver/, just walk all the way back up to PragmaBackend and get the path of that dir
        string slnDir = Directory.GetParent(AppContext.BaseDirectory).Parent.Parent.Parent.Parent.FullName;
        string backendDockerFile = Path.Combine(slnDir, "Backend.dockerfile");
        string pgDockerFile = Path.Combine(slnDir, "Postgres.dockerfile");
        Console.WriteLine("Building the backend image of the tests");
        bool backendBuilt = BuildImage(slnDir, BackendContainer, backendDockerFile, ".", ["BUILD_TYPE=Debug"]);
        if (!backendBuilt)
        {
            throw new Exception("Failed to build the backend image of the tests");
        }
        Console.WriteLine("Building the database image of the tests");
        bool dbBuilt = BuildImage(slnDir, DatabaseContainer, pgDockerFile, ".");
        if (!dbBuilt)
        {
            throw new Exception("Failed to build the database image of the tests");
        }
        Console.WriteLine("Finished building images, tearing down old compose setup");
        RunDockerCommand($"{Compose} down -v", slnDir);
        Console.WriteLine("Setting up new compose environment");
        RunDockerCommand($"{Compose} up -d", slnDir);
        while (true)
        {
            (int _, string Output, string _) = RunDockerCommand($"inspect --format='{{{{.State.Health.Status}}}}' {BackendContainer}");
            if (Output.Contains("healthy"))
            {
                break;
            }
            Console.WriteLine("Backend not healthy yet, waiting...");
        }
        Console.WriteLine("got healthy status, initializing connection to test db");
        PostgresDatabase.InstantiateDatabase(config, Generated.GeneratedDatabase.Schema);
        Console.WriteLine("db connection established, running tests");
        AssertionConfiguration.Current.Equivalency.Modify(options => options
    .Using<DateTimeOffset?>(ctx =>
    {
        if (ctx.Expectation.HasValue)
        {
            ctx.Subject.Should().NotBeNull();
            ctx.Subject!.Value.Should().BeCloseTo(ctx.Expectation.Value, 1.Seconds());
        }
        else
        {
            ctx.Subject.Should().BeNull();
        }
    })
    .WhenTypeIs<DateTimeOffset?>()
);
    }

    [GlobalTestCleanup]
    public static void CleanupEnvironment(TestContext _)
    {
        string slnDir = Directory.GetParent(AppContext.BaseDirectory).Parent.Parent.Parent.Parent.FullName;
        Console.WriteLine("Fetching logs...");
        (int _, string Output, string _) = RunDockerCommand($"logs {BackendContainer}");
        (int ExitCode, string Output, string Error) dblogcmdOutput = RunDockerCommand($"logs {DatabaseContainer}");
        Console.WriteLine("Backend log:");
        Console.WriteLine(Output);
        Console.WriteLine("Database log:");
        Console.WriteLine(dblogcmdOutput.Output);
    }

    [AssemblyCleanup]
    public static void CleanupAssembly(TestContext _)
    {
        if (PostgresDatabase.IsInstantiated())
        {
            Console.WriteLine("Shutting down connection to db");
            PostgresDatabase.Get().ShutdownConnection();
        }
        Console.WriteLine("Tearing down compose...");
        string slnDir = Directory.GetParent(AppContext.BaseDirectory).Parent.Parent.Parent.Parent.FullName;
        RunDockerCommand($"{Compose} down -v", slnDir);
    }

    private static (int ExitCode, string Output, string Error) RunDockerCommand(string arguments, string? workingDir = null)
    {
        ProcessStartInfo psi = new()
        {
            FileName = "docker",
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (!string.IsNullOrEmpty(workingDir))
        {
            psi.WorkingDirectory = workingDir;
        }

        using Process process = new() { StartInfo = psi };

        StringBuilder outputBuilder = new();
        StringBuilder errorBuilder = new();

        process.OutputDataReceived += (s, e) => { if (e.Data != null) { outputBuilder.AppendLine(e.Data); } };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) { errorBuilder.AppendLine(e.Data); } };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        process.WaitForExit();

        return (process.ExitCode, outputBuilder.ToString(), errorBuilder.ToString());
    }
}