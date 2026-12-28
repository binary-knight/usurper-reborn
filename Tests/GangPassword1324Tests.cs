using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: single player asks for no gang password, neither when founding a gang nor when joining one. The gang still
/// carries one inside, since other code compares it. Online both questions stay. Through the Team Corner screens.
/// </summary>
[Collection("SharedGameSingletons")]
public class GangPassword1324Tests : IDisposable
{
    private readonly TownRig1324 _town = new();
    private readonly Character _hero = TownRig1324.Hero();

    public void Dispose()
    {
        foreach (var t in new[] { "Quiet Owls", "Loud Owls", "Join Hawks" }) WorldSimulator.UnregisterPlayerTeam(t);
        _town.Dispose();
    }

    private Task<string> Corner(string method, params string[] answers) => TownRig1324.Show(new TeamCornerLocation(), _hero, method, null, answers);

    [Fact]
    public async Task Founding_SinglePlayer_AsksForNoPassword()
    {
        long gold = _hero.Gold;
        string shown = await Corner("CreateTeam", "Quiet Owls");
        shown.Should().NotContain(Loc.Get("team.enter_gang_password").Trim()).And.NotContain(Loc.Get("team.invalid_password"));
        shown.Should().Contain(Loc.Get("team.gang_created", "Quiet Owls"));
        _hero.Team.Should().Be("Quiet Owls");
        _hero.Gold.Should().BeLessThan(gold, "the fee is paid as before");
        _hero.TeamPW.Should().NotBeNullOrEmpty();
        _hero.TeamPW.Length.Should().BeLessThanOrEqualTo(20);
    }

    [Fact]
    public async Task Founding_Online_StillAsks_AndTurnsAnEmptyOneAway()
    {
        await TeamCornerRig.Online(async (db, path) =>
        {
            string shown = await Corner("CreateTeam", "Loud Owls", "");
            shown.Should().Contain(Loc.Get("team.enter_gang_password").Trim()).And.Contain(Loc.Get("team.invalid_password"));
            _hero.Team.Should().BeEmpty();
            await Corner("CreateTeam", "Loud Owls", "hoot");
            _hero.TeamPW.Should().Be("hoot");
            (await db.VerifyPlayerTeam("Loud Owls", "hoot")).passwordCorrect.Should().BeTrue();
        });
    }

    [Theory] [InlineData("pw")] [InlineData("")]
    public async Task Joining_SinglePlayer_AsksForNoPassword(string gangsOwn)
    {
        TownRig1324.Townsperson("Hawk One", "Join Hawks").TeamPW = gangsOwn;
        string shown = await Corner("JoinTeam", "Join Hawks");
        shown.Should().NotContain(Loc.Get("team.enter_password").Trim()).And.NotContain(Loc.Get("team.wrong_password"));
        shown.Should().NotContain(Loc.Get("team.joined_team", "Join Hawks"), "that line answers a password");
        shown.Should().Contain(Loc.Get("street_encounter.gang.msg_joined", "Join Hawks"));
        _hero.Team.Should().Be("Join Hawks");
        _hero.TeamPW.Should().NotBeNullOrEmpty();
        if (gangsOwn != "") _hero.TeamPW.Should().Be(gangsOwn);
    }

    [Fact]
    public async Task Joining_SinglePlayer_AFullGang_StaysShut()
    {
        for (int i = 0; i < GameConfig.MaxTeamMembers; i++) TownRig1324.Townsperson($"Hawk{i}", "Join Hawks");
        (await Corner("JoinTeam", "Join Hawks")).Should().Contain(Loc.Get("team.join_team_full", "Join Hawks", GameConfig.MaxTeamMembers));
        _hero.Team.Should().BeEmpty();
    }

    [Theory] [InlineData("nope", false)] [InlineData("pw", true)]
    public async Task Joining_Online_AGangOfTownspeople_StillAsks(string typed, bool joins)
    {
        await TeamCornerRig.Online(async (db, path) =>
        {
            TownRig1324.Townsperson("Hawk One", "Join Hawks");
            string shown = await Corner("JoinTeam", "Join Hawks", typed, typed);   // asked once for a players' gang of that name, then for the townspeople's
            shown.Should().Contain(Loc.Get("team.enter_password").Trim());
            shown.Should().Contain(joins ? Loc.Get("team.joined_team", "Join Hawks") : Loc.Get("team.wrong_password"));
            _hero.Team.Should().Be(joins ? "Join Hawks" : "");
        });
    }
}
