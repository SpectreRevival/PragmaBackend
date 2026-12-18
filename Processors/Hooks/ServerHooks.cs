using Packets;
using System.IdentityModel.Tokens.Jwt;

namespace Processors.Hooks;

/// <summary>Decides who a connection belongs to, for connections that are not players, such as our game servers.</summary>
public interface ISessionIdentityResolver
{
    /// <summary>
    /// Called with the token of every new connection. For one of our game servers, set isPartnerSession to true and
    /// playerId as needed; for a player, change nothing, and the player id is read from the token's pragmaPlayerId.
    /// </summary>
    void Resolve(JwtSecurityToken jwt, ref Guid playerId, ref bool isPartnerSession);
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

/// <summary>
/// Code that is not in this repository plugs in by implementing one of the interfaces above in a class with a
/// constructor without parameters, compiled into Processors. It is found when the server starts; there may be one
/// implementation of each at most.
/// </summary>
public static class ServerHooks
{
    public static ISessionIdentityResolver? SessionIdentity { get; } = Find<ISessionIdentityResolver>();
    public static IMatchmakingHooks? Matchmaking { get; } = Find<IMatchmakingHooks>();

    /// <summary>Which implementations were found, for the log at startup: a missing one does nothing, silently.</summary>
    public static string Describe()
    {
        return $"session identity: {SessionIdentity?.GetType().FullName ?? "none"}, matchmaking: {Matchmaking?.GetType().FullName ?? "none"}";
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
