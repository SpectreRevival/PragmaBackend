namespace Tests;

/// <summary>Creates accounts the way the game does. Every test uses its own Steam ids, so each sign-in is a first one.</summary>
[TestClass]
public class SignupTests
{
    private const long FirstSteamId = 76561199999990000;

    private static string SteamId(int index)
    {
        return (FirstSteamId + index).ToString();
    }

    private static async Task<Guid> SignUp(int index)
    {
        return TestPlayer.PlayerIdFromToken(await TestPlayer.SignInAsync(SteamId(index)));
    }

    [TestMethod]
    public async Task ManySignupsDoNotRunOutOfConnections()
    {
        // each signup used to leak four connections out of a pool of 100
        for (int i = 2; i < 32; i++)
        {
            await SignUp(i);
        }
    }
}
