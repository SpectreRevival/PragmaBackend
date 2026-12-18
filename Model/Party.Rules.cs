using Google.Protobuf;

using Packets;

namespace Model;

public static class PartyTeams
{
    /// <summary>How the game writes the team, such as TEAM0.</summary>
    public static string ToText(this PartyTeam team)
    {
        return team switch
        {
            PartyTeam.Team0 => "TEAM0",
            PartyTeam.Team1 => "TEAM1",
            _ => "SPECTATOR"
        };
    }

    /// <summary>The team the game means, or null for an empty or unknown one.</summary>
    public static PartyTeam? Parse(string? text)
    {
        return text switch
        {
            "TEAM0" => PartyTeam.Team0,
            "TEAM1" => PartyTeam.Team1,
            "SPECTATOR" => PartyTeam.Spectator,
            _ => null
        };
    }

    /// <summary>The number of the team in the team assignments of a custom game.</summary>
    public static int ToTeamNumber(this PartyTeam team)
    {
        return team switch
        {
            PartyTeam.Team0 => 0,
            PartyTeam.Team1 => 1,
            _ => -1
        };
    }

    /// <summary>Custom games are 3 against 3, with 2 spectators.</summary>
    public static int Capacity(this PartyTeam team)
    {
        return team == PartyTeam.Spectator ? 2 : 3;
    }
}

/// <summary>The rules for changing a party. Each change raises the version, which tells the game it changed.</summary>
public sealed partial class Party
{
    /// <summary>The pool of a custom game. The pool is otherwise whatever the game sends, such as ranked or a lobby mode.</summary>
    public const string CustomPool = "custom";

    private static readonly JsonFormatter CustomGameFormatter = new(new JsonFormatter.Settings(true)
        .WithFormatDefaultValues(true)
        .WithFormatEnumsAsIntegers(true)
        .WithIndentation("")
        .WithPreserveProtoFieldNames(true));

    public bool IsCustomPool => QueuePool == CustomPool;

    /// <summary>The team a new member joins: team 0 until it is full, then team 1 until it is full, then spectators.</summary>
    public PartyTeam NextOpenTeam()
    {
        foreach (PartyTeam team in new[] { PartyTeam.Team0, PartyTeam.Team1 })
        {
            if (!IsFull(team))
            {
                return team;
            }
        }
        return PartyTeam.Spectator;
    }

    public void AddMember(PartyMember member)
    {
        Members = [.. Members, member];
        Version++;
    }

    /// <summary>
    /// Takes the player out of the party. If they led it, the next member leads. False if they were not in it. The
    /// party may be left empty, for the caller to delete.
    /// </summary>
    public bool RemoveMember(Guid playerId)
    {
        PartyMember? leaving = Array.Find(Members, m => m.PlayerId == playerId);
        if (leaving is null)
        {
            return false;
        }
        PartyMember[] remaining = [.. Members.Where(m => m.PlayerId != playerId)];
        if (leaving.IsLeader && remaining.Length > 0 && !Array.Exists(remaining, m => m.IsLeader))
        {
            remaining[0] = remaining[0] with { IsLeader = true };
        }
        Members = remaining;
        Version++;
        return true;
    }

    public void ApplyUpdate(PartyUpdate update)
    {
        string pool = string.IsNullOrEmpty(update.Pool) && !string.IsNullOrEmpty(update.LobbyMode) ? update.LobbyMode : update.Pool;

        QueuePool = pool;
        LobbyMode = update.LobbyMode;
        PartyExtVersion = string.IsNullOrEmpty(update.Version) ? PartyExtVersion : update.Version;
        Region = update.Region;
        Tag = update.Tag;
        Profile = update.Profile;
        UseTeamMmr = update.UseTeamMmr;
        HasAcceptableRegion = update.AcceptableRegions.Count > 0 || HasAcceptableRegion;

        if (IsCustomPool)
        {
            Standard = [];
            CustomJson = update.Custom is null ? "" : CustomGameFormatter.Format(update.Custom);
        }
        else
        {
            Standard = update.Standard.Count > 0
                ? update.Standard.ToDictionary(entry => entry.Key, entry => entry.Value)
                : StandardModeDefault();
            CustomJson = "";
        }

        Version++;
    }

    /// <summary>The standard settings of a party that was given none.</summary>
    public static Dictionary<string, string> StandardModeDefault()
    {
        return new Dictionary<string, string> { ["mode"] = "Standard" };
    }

    public void ApplyPlayerUpdate(Guid playerId, PartyPlayerUpdateData update)
    {
        int index = Array.FindIndex(Members, m => m.PlayerId == playerId);
        if (index < 0)
        {
            return;
        }
        PartyMember member = Members[index];

        // an empty or unknown team keeps the current one, and so does a full team in a custom game
        PartyTeam team = PartyTeams.Parse(update.PreferredTeam) ?? member.PreferredTeam;
        if (team != member.PreferredTeam && IsCustomPool && IsFull(team))
        {
            team = member.PreferredTeam;
        }

        Members[index] = member with
        {
            PreferredTeam = team,
            PartyMemberVersion = long.TryParse(update.Version, out long version) ? version : member.PartyMemberVersion,
            Region = update.Region
        };
        if (update.PreferredRegions.Count > 0)
        {
            PreferredGameServerZones = [.. update.PreferredRegions];
        }
        Version++;
    }

    public void SetReady(Guid playerId, bool ready)
    {
        int index = Array.FindIndex(Members, m => m.PlayerId == playerId);
        if (index < 0)
        {
            return;
        }
        Members[index] = Members[index] with { IsReady = ready };
        Version++;
    }

    private bool IsFull(PartyTeam team)
    {
        return Members.Count(m => m.PreferredTeam == team) >= team.Capacity();
    }
}