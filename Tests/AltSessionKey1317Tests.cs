using FluentAssertions;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using Xunit;

/// <summary>
/// 1.3.17: a loaded character marks its session as in the game by looking the session up in
/// MudServer.ActiveSessions, which files sessions by login account. The lookup used the save key
/// (DoorMode.GetPlayerName), which for an alt is "account__alt", so no alt session was ever marked in
/// the game: a group invite to an alt said it was offline, and broadcasts, notices and the spectate list
/// skipped alts. GameEngine.ActiveSessionKey returns the account for both a main and an alt.
/// </summary>
[Collection("SharedGameSingletons")]
public class AltSessionKey1317Tests
{
    private static string KeyWith(string username, string characterKey)
    {
        var saved = SessionContext.Current;
        try
        {
            SessionContext.Current = new SessionContext { Username = username, CharacterKey = characterKey };
            return GameEngine.ActiveSessionKey();
        }
        finally { SessionContext.Current = saved; }
    }

    [Fact]
    public void Alt_session_is_found_under_the_account()
    {
        KeyWith("salt", "salt__alt").Should().Be("salt");
    }

    [Fact]
    public void Main_session_is_found_under_the_account()
    {
        KeyWith("salt", "salt").Should().Be("salt");
    }

    [Fact]
    public void Key_is_lower_case_like_the_session_list()
    {
        KeyWith("Salt", "salt__alt").Should().Be("salt");
    }

    [Fact]
    public void Save_key_differs_from_the_session_key_for_an_alt()
    {
        // The save key the old lookup used: for an alt it is not the key the session list holds.
        var saved = SessionContext.Current;
        try
        {
            SessionContext.Current = new SessionContext { Username = "salt", CharacterKey = "salt__alt" };
            DoorMode.GetPlayerName().Should().Be("salt__alt");
            GameEngine.ActiveSessionKey().Should().NotBe(DoorMode.GetPlayerName());
        }
        finally { SessionContext.Current = saved; }
    }
}
