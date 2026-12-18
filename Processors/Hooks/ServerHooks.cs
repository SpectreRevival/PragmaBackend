using System.IdentityModel.Tokens.Jwt;
using System.Net;

using Packets;

namespace Processors.Hooks;

/// <summary>Who a connection belongs to: a player, or one of our game servers acting for the players it names.</summary>
public sealed record SessionIdentity(Guid PlayerId, bool IsPartnerSession);

/// <summary>Decides who a connection belongs to, for connections that are not players, such as our game servers.</summary>
public interface ISessionIdentityResolver
{
    /// <summary>
    /// Called with the token of every new connection. Returns who it is for one of our game servers, or null for a
    /// player, whose id is then read from the token's pragmaPlayerId.
    /// </summary>
    SessionIdentity? Resolve(JwtSecurityToken jwt);
}

/// <summary>How a party is sent to a game.</summary>
public interface IMatchmakingHooks
{
    /// <summary>
    /// Called when a party enters matchmaking. Return true if the match is found elsewhere: the party is then only told
    /// it entered matchmaking, and nobody is sent to a game yet.
    /// </summary>
    bool BeginDeferredMatchmaking(Model.Party party, SpectreWebsocket connection);

    /// <summary>Changes the game server a party is sent to, when it is sent at once.</summary>
    void ApplyGameServerOverrides(GameConnectionDetails details);
}

/// <summary>What happens around the life of a connection, besides its requests.</summary>
public interface ISessionLifecycleHooks
{
    /// <summary>Called once the connection is open, before its first request is read.</summary>
    Task OnOpenedAsync(SpectreWebsocket connection);

    /// <summary>
    /// Called after OnOpenedAsync and before each request. Returning true closes the connection, with
    /// PolicyViolation, and the request is not answered.
    /// </summary>
    Task<bool> ShouldCloseAsync(SpectreWebsocket connection);

    /// <summary>Called once the connection has ended, after the server's own cleanup.</summary>
    void OnClosed(SpectreWebsocket connection);
}

/// <summary>Who may log in.</summary>
public interface IAuthenticationHooks
{
    /// <summary>Called once the Steam account is known, before the player is looked up. A reason refuses the login.</summary>
    string? RefuseReason(string steamId64, IPAddress? remoteAddress);
}

/// <summary>What happens to the party of a player who connects.</summary>
public interface IPartyHooks
{
    /// <summary>
    /// Called on the first party sync of a connection, when the player is in a party. Returning false takes the player
    /// out of it, and they are told they are in none.
    /// </summary>
    Task<bool> KeepOnFirstSync(Model.Party party, SpectreWebsocket connection);
}

/// <summary>What a player's inventory shows.</summary>
public interface IInventoryHooks
{
    /// <summary>The sponsors to send, from those the player owns: some may be left out, and others added.</summary>
    IReadOnlyList<Model.SponsorUnlockTrackerItem> Sponsors(IReadOnlyList<Model.SponsorUnlockTrackerItem> owned, SpectreWebsocket connection);
}

/// <summary>
/// Code that is not in this repository plugs in by implementing one of the interfaces above in a class with a
/// constructor without parameters, compiled into Processors. It is found when the server starts; there may be one
/// implementation of each at most.
/// </summary>
public static class ServerHooks
{
    public static ISessionIdentityResolver? SessionIdentity { get; } = Find<ISessionIdentityResolver>();
    public static IMatchmakingHooks? Matchmaking { get; } = Find<IMatchmakingHooks>();
    public static ISessionLifecycleHooks? SessionLifecycle { get; } = Find<ISessionLifecycleHooks>();
    public static IAuthenticationHooks? Authentication { get; } = Find<IAuthenticationHooks>();
    public static IPartyHooks? Parties { get; } = Find<IPartyHooks>();
    public static IInventoryHooks? Inventory { get; } = Find<IInventoryHooks>();

    /// <summary>Which implementations were found, for the log at startup: a missing one does nothing, silently.</summary>
    public static string Describe()
    {
        return $"session identity: {Name(SessionIdentity)}, matchmaking: {Name(Matchmaking)}, session lifecycle: {Name(SessionLifecycle)}, "
            + $"authentication: {Name(Authentication)}, parties: {Name(Parties)}, inventory: {Name(Inventory)}";
    }

    private static string Name(object? hook)
    {
        return hook?.GetType().FullName ?? "none";
    }

    private static T? Find<T>() where T : class
    {
        Type[] implementations = [.. typeof(ServerHooks).Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(T).IsAssignableFrom(t))];
        return implementations.Length switch
        {
            0 => null,
            1 => (T)Activator.CreateInstance(implementations[0])!,
            _ => throw new InvalidOperationException($"{typeof(T).Name} is implemented more than once: {string.Join(", ", implementations.Select(t => t.FullName))}")
        };
    }
}