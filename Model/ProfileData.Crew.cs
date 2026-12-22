namespace Model;

public partial class ProfileData
{
    /// <summary>
    /// The matches a player has to play outside of a crew before joining one. A new profile starts with this many
    /// remaining, see Model/defaults/ProfileData.json.
    /// </summary>
    public const int GamesRequiredToJoinCrew = 3;
}
