namespace Model;

public sealed partial class OutfitLoadout
{
    /// <summary>The attacker outfit of a new player, with an id of its own.</summary>
    public static OutfitLoadout CreateDefault(Guid playerId)
    {
        return CreateFrom("OutfitLoadout.json", playerId);
    }

    public static OutfitLoadout CreateDefaultDefender(Guid playerId)
    {
        return CreateFrom("OutfitLoadout.Defender.json", playerId);
    }

    private static OutfitLoadout CreateFrom(string file, Guid playerId)
    {
        OutfitLoadout loadout = Defaults.Read<OutfitLoadout>(file, nameof(LoadoutId), nameof(PlayerId));
        loadout.LoadoutId = Guid.NewGuid();
        loadout.PlayerId = playerId;
        return loadout;
    }
}

public sealed partial class WeaponLoadout
{
    /// <summary>The weapons of a new player, with an id of its own. Attacker and defender start the same.</summary>
    public static WeaponLoadout CreateDefault(Guid playerId)
    {
        WeaponLoadout loadout = Defaults.Read<WeaponLoadout>("WeaponLoadout.json", nameof(LoadoutId), nameof(PlayerId));
        loadout.LoadoutId = Guid.NewGuid();
        loadout.PlayerId = playerId;
        return loadout;
    }
}
