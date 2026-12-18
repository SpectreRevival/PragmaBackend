using System.Net.WebSockets;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

using Model.Persistence;

using Packets;

using Processors;
using Processors.Processors;

using Serilog;
using Serilog.Sinks.SystemConsole.Themes;

string AppDataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .WriteTo.Console(
    theme: AnsiConsoleTheme.Code,
    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"
    )
    .WriteTo.File(
        path: Path.Combine(AppDataDirectory, "/logs/pragmabackend-log.txt"),
        rollingInterval: RollingInterval.Day,
        shared: true,
        flushToDiskInterval: TimeSpan.FromSeconds(1),
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}"
    )
    .CreateLogger();

Log.Information("Started logging, initializing postgres next");
IConfiguration config = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile(Path.Combine("resources", "env.json"), optional: false, reloadOnChange: true)
        .Build();
PostgresDatabase.InstantiateDatabase(config);

WebApplicationBuilder builder = WebApplication.CreateBuilder();
builder.Configuration.SetBasePath(AppContext.BaseDirectory);
builder.Configuration.AddJsonFile(Path.Combine("resources", "env.json"), optional: false, reloadOnChange: true);
builder.WebHost.ConfigureKestrel(opts =>
{
    opts.Configure(builder.Configuration.GetSection("Kestrel"));
});
WebApplication backendApp = builder.Build();
backendApp.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(30)
});

backendApp.Map("{*path}", async (HttpContext context, string? path) =>
{
    if (context.WebSockets.IsWebSocketRequest)
    {
        Log.Information($"Upgrading websocket request from {context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}");
        using WebSocket ws = await context.WebSockets.AcceptWebSocketAsync();
        SpectreWebsocket spectreWS = new(context, ws);
        await spectreWS.HandleAsync();
        // the response was the websocket; there is nothing more to answer
        return Results.Empty;
    }
    HttpMethod method = new(context.Request.Method);
    string route = $"/{path}";
    HTTPPacketHandler? handler = HTTPPacketHandler.GetHandlerForRoute(method, route);
    if (handler == null)
    {
        Log.Warning($"No request handler for route {route} and method {method.Method}, dropping backend");
        return Results.NotFound("no request handler for route");
    }
    return await handler.HandleAsync(context);
});

// parties outlive a restart: make them consistent now, and give their members time to connect again once they can
await Processors.Parties.PartyStartup.RepairAsync();
backendApp.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
{
    try
    {
        await Processors.Parties.PartyStartup.StartGracePeriodsAsync();
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Could not start the grace period of the party members");
    }
}));
Log.Information("Hooks found: {Hooks}", Processors.Hooks.ServerHooks.Describe());

HTTPPacketHandler.InstantiateSingletons();
WebsocketPacketProcessor.InstantiateSingletons();
StaticHTTPResponder.InstantiateResponders();
StaticWebsocketResponder.InstantiateResponders();
// without Vivox the game is still answered, with a failed chat login, instead of with nothing
if (!VivoxTokenGenerator.LoadConfiguration(PostgresDatabase.Get().GetConfiguration()))
{
    Log.Warning("Vivox is not configured (Vivox:SecretKey/Issuer/Domain/Server); voice and text chat are disabled");
}
WebsocketPacketProcessor.singletons.Add(new LoginToChatProcessor(LoginToChatProcessor.GetRpcType()));

try
{
    backendApp.Run();
}
finally
{
    Log.Information("Shutting down...");
    Log.CloseAndFlush();
}