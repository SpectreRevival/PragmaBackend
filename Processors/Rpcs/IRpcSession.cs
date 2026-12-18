namespace Processors.Rpcs;

/// <summary>Who sent a request. A websocket in the server, something simpler in tests.</summary>
public interface IRpcSession
{
    Guid PlayerId { get; }

    /// <summary>Our own game servers, which act for the players they name instead of for themselves.</summary>
    bool IsPartnerSession { get; }
}
