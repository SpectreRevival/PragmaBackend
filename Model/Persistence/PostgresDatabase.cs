using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Configuration;

using Npgsql;

using Serilog;

namespace Model.Persistence;

public class PostgresDatabase : IAsyncDisposable, IDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private static PostgresDatabase? inst;
    private static readonly ConcurrentDictionary<string, string> CommandTextCache = new();
    private readonly IConfiguration config;

    public PostgresDatabase(IConfiguration config, IReadOnlyList<GeneratedSchema> generatedSchemas)
    {
        string host = config["DB_HOST"] ?? "localhost";
        int port = int.Parse(config["DB_PORT"] ?? "5432");
        string user = config["DB_USERNAME"] ?? throw new InvalidDataException("No username for db provided");
        string password = config["DB_PASSWORD"] ?? throw new InvalidDataException("No password for db provided");
        _ = config["DB_DATABASE"] ?? throw new InvalidDataException("No db name provided");
        this.config = config;
        PreloadCommandTextCache();

        NpgsqlConnectionStringBuilder ConnStr = new()
        {
            Host = host,
            Port = port,
            Username = user,
            Password = password,
            Pooling = true,
            IncludeErrorDetail = config["SENSITIVE_LOGGING"] == "true"
        };
        int connectTimeout = int.Parse(config.GetRequiredSection("DB_CONNECT_TIMEOUT_S").Value);

        // We have to do the type initialization before so when NpgsqlDataSourceBuilder is created the types are correct (it fetches them into a local cache on creation)
        using (NpgsqlConnection conn = new(ConnStr.ConnectionString))
        {
            if (connectTimeout == 0)
            {
                conn.Open();
            }
            else
            {
                CancellationTokenSource src = new(TimeSpan.FromSeconds(connectTimeout));
                conn.OpenAsync(src.Token).GetAwaiter().GetResult();
            }
            // before the scripts, so they can use generated types. a mistake here has to stop the server.
            foreach (GeneratedSchema schema in generatedSchemas)
            {
                using NpgsqlCommand createSchema = new(schema.Sql, conn);
                createSchema.ExecuteNonQuery();
            }
            int currentScriptInitializationLevel = 0;
            string nextDirPath = Path.Combine(AppContext.BaseDirectory, "commands", "init", currentScriptInitializationLevel.ToString());
            while (Directory.Exists(nextDirPath))
            {
                Log.Information($"Beginning script initialization level {currentScriptInitializationLevel}");
                foreach (string filepath in Directory.EnumerateFiles(nextDirPath))
                {
                    Log.Information($"Executing sql script from {filepath}");
                    string sqlScript = File.ReadAllText(filepath);
                    try
                    {
                        new NpgsqlCommand(sqlScript, conn).ExecuteNonQuery();
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"Exception thrown while executing sql script at {filepath}: {ex.Message}");
                    }
                }
                currentScriptInitializationLevel++;
                nextDirPath = Path.Combine(AppContext.BaseDirectory, "commands", "init", currentScriptInitializationLevel.ToString());
            }
        }
        NpgsqlDataSourceBuilder builder = new(ConnStr.ConnectionString);
        foreach (GeneratedSchema schema in generatedSchemas)
        {
            schema.RegisterTypes(builder);
        }
        _dataSource = builder.Build();
    }

    public NpgsqlDataSource GetRaw()
    {
        return _dataSource;
    }

    public static PostgresDatabase Get()
    {
        return inst;
    }

    private static readonly AsyncLocal<string?> ConnectionOwner = new();

    /// <summary>
    /// From here on, in this call and everything it awaits, opening another connection throws. The code has one of its
    /// own, such as an RPC's context.Database(): a second one would not see its uncommitted changes, could wait forever
    /// on rows it locked, and takes two connections from the pool per request.
    /// </summary>
    public static void UseOnlyTheConnectionOf(string owner)
    {
        ConnectionOwner.Value = owner;
    }

    /// <summary>Opens the one connection that code limited by UseOnlyTheConnectionOf may use.</summary>
    public static ValueTask<NpgsqlConnection> OpenOwnConnectionAsync()
    {
        return Get().GetRaw().OpenConnectionAsync();
    }

    private static NpgsqlDataSource Source()
    {
        if (ConnectionOwner.Value is string owner)
        {
            throw new InvalidOperationException($"{owner} has a connection of its own (context.Database()); use it instead of opening another");
        }
        return Get().GetRaw();
    }

    public static NpgsqlBatch CreateBatch()
    {
        return Source().CreateBatch();
    }

    /// <param name="generatedSchemas">Tables and types of generated classes from other projects, such as tests.</param>
    public static void InstantiateDatabase(IConfiguration config, params GeneratedSchema[] generatedSchemas)
    {
        inst = new(config, [GeneratedDatabase.Schema, .. generatedSchemas]);
    }

    public static bool IsInstantiated()
    {
        return inst != null;
    }

    /** 
     * @brief Loads a SQL command from a path relative to the commands base directory
     */

    public static string LoadCommandAsString(string relPath)
    {
        string normalizedPath = NormalizeCommandPath(relPath);
        if (!CommandTextCache.TryGetValue(normalizedPath, out string? sqlCommandText))
        {
            string fullPath = Path.Combine(Path.Combine(AppContext.BaseDirectory, "commands"), normalizedPath);
            sqlCommandText = File.ReadAllText(fullPath);
            CacheCommandText(normalizedPath, sqlCommandText);
        }
        return sqlCommandText;
    }

    /// <summary>Starts a bulk import. Disposing the importer does not close the connection, so the caller has to.</summary>
    public static NpgsqlBinaryImporter LoadBinaryImporter(NpgsqlConnection connection, string relPath)
    {
        return connection.BeginBinaryImport(LoadCommandAsString(relPath));
    }

    public static ValueTask<NpgsqlConnection> OpenConnectionAsync()
    {
        return Source().OpenConnectionAsync();
    }

    public static NpgsqlCommand LoadCommandFromFile(string relPath)
    {
        return Source().CreateCommand(LoadCommandAsString(relPath));
    }

    public static NpgsqlBatchCommand LoadBatchCommandFromFile(string relPath)
    {
        return new NpgsqlBatchCommand(LoadCommandAsString(relPath));
    }

    private static void PreloadCommandTextCache()
    {
        string commandsPath = Path.Combine(AppContext.BaseDirectory, "commands");
        if (!Directory.Exists(commandsPath))
        {
            Log.Warning("SQL commands directory not found at {CommandsPath}", commandsPath);
            return;
        }

        int loaded = 0;
        foreach (string fullPath in Directory.EnumerateFiles(commandsPath, "*.sql", SearchOption.AllDirectories))
        {
            string relPath = Path.GetRelativePath(commandsPath, fullPath);
            CacheCommandText(relPath, File.ReadAllText(fullPath));
            loaded++;
        }

        Log.Information("Preloaded {CommandCount} SQL command files", loaded);
    }

    private static void CacheCommandText(string relPath, string sqlCommandText)
    {
        string normalizedPath = NormalizeCommandPath(relPath);
        CommandTextCache[normalizedPath] = sqlCommandText;
        CommandTextCache[normalizedPath.Replace('\\', '/')] = sqlCommandText;
        CommandTextCache[normalizedPath.Replace('/', '\\')] = sqlCommandText;
    }

    private static string NormalizeCommandPath(string relPath)
    {
        return relPath
            .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);
    }

    public static NpgsqlCommand CreateCommand(string cmd)
    {
        return Source().CreateCommand(cmd);
    }

    public async ValueTask DisposeAsync()
    {
        if (_dataSource != null)
        {
            await _dataSource.DisposeAsync();
        }
        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        ValueTaskAwaiter awaiter = DisposeAsync().GetAwaiter();
        while (!awaiter.IsCompleted)
        {

        }
    }

    public void ShutdownConnection()
    {
        Dispose();
        inst = null;
    }

    public IConfiguration GetConfiguration()
    {
        return config;
    }
}