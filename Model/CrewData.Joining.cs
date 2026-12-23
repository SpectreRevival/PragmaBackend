namespace Model;

public partial class CrewData
{
    public const int MaxRosterSize = 60;

    /// <summary>Whether a player of this platform, such as CROSS_PLAY_PLATFORM_PC, may be in the crew.</summary>
    public bool Admits(string crossplayPlatformKind)
    {
        return EligibilityKey?.Platform switch
        {
            null or CrossplayPlatform.AnyCrossPlayPlatform => true,
            CrossplayPlatform.CrossPlayPlatformPc => crossplayPlatformKind == "CROSS_PLAY_PLATFORM_PC",
            CrossplayPlatform.CrossPlayPlatformXbox => crossplayPlatformKind == "CROSS_PLAY_PLATFORM_XBOX",
            CrossplayPlatform.CrossPlayPlatformPlaystation => crossplayPlatformKind == "CROSS_PLAY_PLATFORM_PLAYSTATION",
            CrossplayPlatform.CrossPlayPlatformConsole => crossplayPlatformKind is "CROSS_PLAY_PLATFORM_CONSOLE"
                or "CROSS_PLAY_PLATFORM_XBOX" or "CROSS_PLAY_PLATFORM_PLAYSTATION",
            _ => false
        };
    }
}
