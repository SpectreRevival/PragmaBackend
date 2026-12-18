using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

using Model.Persistence;

using Npgsql;

namespace Tests;

/// <summary>
/// Runs the scenarios in Tests/scenarios. Every folder is one test: a session of two new players that sends the
/// requests from the step files in order of file name and checks everything the server sends back. The files describe
/// the API the game client sees, so a refactor must leave them unchanged.
/// <para>To add a step, write a file with "player" and "request" and run the test. It adds what the server sent as
/// "response" and "notifications". From then on they are checked and never overwritten. After an intended change,
/// delete those two fields from the file and run the test again to record them anew.</para>
/// <para>A folder can have a setup.sql for data that no RPC can create. It may use placeholders too.</para>
/// </summary>
[TestClass]
public class ScenarioTests
{
    private const int PlayersPerScenario = 2;
    private const long FirstSteamId = 76561199999990100;
    private const string SchemaFile = "step.schema.json";

    // a recording made on a build server would be thrown away without anyone having looked at it
    private static readonly bool IsBuildServer = Environment.GetEnvironmentVariable("CI") != null || Environment.GetEnvironmentVariable("JENKINS_URL") != null;

    public static IEnumerable<object[]> GetScenarios()
    {
        return Directory.EnumerateDirectories(ScenarioDirectory())
            .Select(folder => Path.GetFileName(folder)!)
            .Order(StringComparer.Ordinal)
            .Select((name, index) => new object[] { name, index });
    }

    public static string GetCustomTestName(MethodInfo methodInfo, object[] data)
    {
        return $"{methodInfo.Name}_{data[0]}";
    }

    [TestMethod]
    [DynamicData(nameof(GetScenarios), DynamicDataDisplayName = nameof(GetCustomTestName))]
    public async Task RunScenario(string name, int index)
    {
        string folder = Path.Combine(ScenarioDirectory(), name);
        string[] files = [.. Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal)];
        Assert.IsNotEmpty(files, $"{name} has no steps");

        List<string> failures = [];
        ScenarioValues values = new();
        List<TestPlayer> players = [];
        try
        {
            for (int i = 0; i < PlayersPerScenario; i++)
            {
                players.Add(await TestPlayer.ConnectAsync((FirstSteamId + (index * PlayersPerScenario) + i).ToString()));
                await values.AddPlayer(i, players[i]);
            }

            string setup = Path.Combine(folder, "setup.sql");
            if (File.Exists(setup))
            {
                await using NpgsqlCommand cmd = PostgresDatabase.CreateCommand(values.Expand(File.ReadAllText(setup)));
                await cmd.ExecuteNonQueryAsync();
            }

            foreach (string file in files)
            {
                await RunStep(file, players, values, failures);
            }
        }
        finally
        {
            foreach (TestPlayer player in players)
            {
                await player.DisposeAsync();
            }
        }
        Assert.IsEmpty(failures, string.Join("\n\n", failures));
    }

    [TestMethod]
    public void SchemaFileMatchesTheCode()
    {
        string file = Path.Combine(ScenarioDirectory(), SchemaFile);
        string schema = ScenarioStep.CreateSchema();
        if (!IsBuildServer && (!File.Exists(file) || File.ReadAllText(file).ReplaceLineEndings("\n") != schema))
        {
            File.WriteAllText(file, schema);
            Console.WriteLine($"Updated {SchemaFile}, commit it with your change");
        }
        Assert.AreEqual(schema, File.ReadAllText(file).ReplaceLineEndings("\n"), $"{SchemaFile} is out of date, run the tests locally and commit it");
    }

    private static async Task RunStep(string file, List<TestPlayer> players, ScenarioValues values, List<string> failures)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        string fileText = File.ReadAllText(file);
        ScenarioStep step;
        try
        {
            step = ScenarioStep.Parse(fileText);
        }
        catch (JsonException ex)
        {
            // later steps may depend on this one, so there is no point in going on
            throw new InvalidDataException($"{name} does not follow {SchemaFile}: {ex.Message}");
        }
        if (step.Player < 0 || step.Player >= players.Count)
        {
            throw new InvalidDataException($"{name}: there is no player {step.Player}, scenarios have {players.Count} players");
        }

        string response;
        try
        {
            response = await players[step.Player].SendAsync(step.Request.Type, values.Expand(step.Request.Payload.GetRawText()));
            foreach ((string variable, string path) in step.Save ?? [])
            {
                values.Save(variable, path, response);
            }
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{name}: {ex.Message}");
        }

        // put together as text so the payloads stay exactly as the server wrote them
        string received = $$"""{"response":{{response}},"notifications":[{{string.Join(',', await TakeNotifications(step.Player, players))}}]}""";
        string actual = values.Normalize(received);

        if (step.Response.ValueKind == JsonValueKind.Undefined || step.Notifications is null)
        {
            if (IsBuildServer)
            {
                failures.Add($"{name} has no recorded response, run the test locally and commit the file");
                return;
            }
            File.WriteAllText(file, WithRecording(fileText, actual));
            Console.WriteLine($"Recorded what the server sent in {Path.GetFileName(Path.GetDirectoryName(file))}/{name}.json, check that it is right");
            return;
        }

        using JsonDocument expectedStep = JsonDocument.Parse(WithoutInput(fileText));
        using JsonDocument actualStep = JsonDocument.Parse(actual);
        List<string> differences = JsonComparer.Compare(expectedStep.RootElement, actualStep.RootElement);
        if (differences.Count > 0)
        {
            string more = differences.Count > 10 ? $"\n  ... and {differences.Count - 10} more" : "";
            failures.Add($"{name} differs\n  {string.Join("\n  ", differences.Take(10))}{more}\n  if this is intended, delete \"response\" and \"notifications\" from the file and run the test again");
        }
    }

    private static async Task<List<string>> TakeNotifications(int sender, List<TestPlayer> players)
    {
        // the sender goes first: once its heartbeat is answered, everything it caused for others has been sent
        List<string> notifications = [];
        foreach (int receiver in Enumerable.Range(0, players.Count).OrderBy(i => i != sender))
        {
            foreach (string notification in await players[receiver].TakeNotificationsAsync())
            {
                using JsonDocument parsed = JsonDocument.Parse(notification);
                string type = parsed.RootElement.GetProperty("type").GetRawText();
                string payload = parsed.RootElement.GetProperty("payload").GetRawText();
                notifications.Add($$"""{"player":{{receiver}},"type":{{type}},"payload":{{payload}}}""");
            }
        }
        return notifications;
    }

    private static bool IsRecorded(JsonProperty property)
    {
        return property.Name is "response" or "notifications";
    }

    private static string WithoutInput(string file)
    {
        using JsonDocument doc = JsonDocument.Parse(file);
        return $"{{{string.Join(',', doc.RootElement.EnumerateObject().Where(IsRecorded).OrderByDescending(p => p.Name).Select(p => p.ToString()))}}}";
    }

    /// <summary>The hand-written part of a step file, followed by what the server sent.</summary>
    private static string WithRecording(string file, string actual)
    {
        using JsonDocument written = JsonDocument.Parse(file);
        using JsonDocument recorded = JsonDocument.Parse(actual);
        IEnumerable<JsonProperty> properties = written.RootElement.EnumerateObject().Where(p => !IsRecorded(p)).Concat(recorded.RootElement.EnumerateObject());
        return ScenarioValues.Format($"{{{string.Join(',', properties.Select(p => p.ToString()))}}}") + "\n";
    }

    private static string ScenarioDirectory([CallerFilePath] string thisFile = "")
    {
        return Path.Combine(Path.GetDirectoryName(thisFile)!, "scenarios");
    }
}