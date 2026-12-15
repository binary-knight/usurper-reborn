using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: the world sim trims a team over the cap of 10. Random NPC members leave until the team's slots
/// (TeamCornerLocation.CountTeamSlots) are at the cap; players never leave; a team at the cap is not touched;
/// one news line for each team trimmed; the members who stay keep the team's turf. All in memory.
/// </summary>
[Collection("SharedGameSingletons")]
public class TeamTrim1318Tests
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags SF = BindingFlags.Static | BindingFlags.NonPublic;

    private sealed class CountingRandom : Random
    {
        public int Draws;
        public CountingRandom(int seed) : base(seed) { }
        public override int Next(int maxValue) { Draws++; return base.Next(maxValue); }
        public override int Next(int minValue, int maxValue) { Draws++; return base.Next(minValue, maxValue); }
        public override int Next() { Draws++; return base.Next(); }
        public override double NextDouble() { Draws++; return base.NextDouble(); }
    }

    private static List<NPC> Team(string team, int count, bool turf = false) => Enumerable.Range(1, count).Select(i => new NPC
    {
        ID = $"trim1318_{team.Replace(' ', '_')}_{i}", Name1 = $"{team} {i}", Name2 = $"{team} {i}", Level = 10,
        HP = 100, MaxHP = 100, Team = team, TeamPW = "pw", CTurf = turf, Loyalty = 100, CurrentLocation = "Main Street",
    }).ToList();

    private static List<(string Team, List<NPC> Leavers)> Trim(IEnumerable<NPC> roster, Func<string, int?> players, Random rng) =>
        WorldSimulator.TrimOverCapTeams(roster, players, rng);

    [Fact]
    public void ATeamOf32_LosesTwentyTwo_AndTheLeaversAreCleared()
    {
        var team = Team("Trim Leviathans", 32);
        var result = Trim(team, _ => 0, new Random(1));
        result.Should().ContainSingle().Which.Team.Should().Be("Trim Leviathans");
        var leavers = result[0].Leavers;
        leavers.Should().HaveCount(22).And.OnlyHaveUniqueItems();
        foreach (var n in leavers)
        {
            n.Team.Should().BeEmpty();
            n.TeamPW.Should().BeEmpty();
            n.CTurf.Should().BeFalse();
        }
        team.Count(n => n.Team == "Trim Leviathans").Should().Be(10);
        TeamCornerLocation.CountTeamSlots(team, "Trim Leviathans", 0).Should().Be(GameConfig.MaxTeamMembers);
    }

    [Fact]
    public void TheLeavers_AreRandom_BySeed()
    {
        string Picked(int seed)
        {
            var team = Team("Trim Seeds", 14);
            return string.Join(",", Trim(team, _ => 0, new Random(seed))[0].Leavers.Select(n => n.ID));
        }
        Picked(7).Should().Be(Picked(7));
        new[] { 1, 2, 3, 4, 5 }.Select(Picked).Distinct().Count().Should().BeGreaterThan(1, "the leavers are drawn, not the last in the list");
    }

    [Fact]
    public void PlayerMembers_HoldSlots_AndNeverLeave()
    {
        var team = Team("Trim Mixed", 10);
        var result = Trim(team, t => t == "Trim Mixed" ? 3 : 0, new Random(2));
        result.Should().ContainSingle();
        result[0].Leavers.Should().HaveCount(3, "ten NPCs and three players are thirteen slots of ten");
        team.Count(n => n.Team == "Trim Mixed").Should().Be(7);
    }

    [Fact]
    public void ATeamAtTheCap_IsNotTouched_AndNothingIsDrawn()
    {
        var atCap = Team("Trim Full", 10);
        var under = Team("Trim Small", 4);
        var rng = new CountingRandom(3);
        Trim(atCap.Concat(under), _ => 0, rng).Should().BeEmpty();
        rng.Draws.Should().Be(0);
        atCap.Concat(under).Should().OnlyContain(n => n.Team != "" && n.TeamPW == "pw");
    }

    [Fact]
    public void AFailedPlayerCount_LeavesTheTeamAlone()
    {
        var team = Team("Trim Unread", 15);
        Trim(team, _ => null, new Random(4)).Should().BeEmpty();
        team.Should().OnlyContain(n => n.Team == "Trim Unread");
    }

    [Fact]
    public void TheDeadHoldTheirSlots_ThePermadeadDoNot_AndNeverLeave()
    {
        var team = Team("Trim Fallen", 12);
        team[0].HP = 0; team[0].IsDead = true;                       // comes back: holds a slot
        team[1].IsPermaDead = true; team[1].HP = 0; team[1].IsDead = true;   // never comes back
        var result = Trim(team, _ => 0, new Random(5));
        result[0].Leavers.Should().HaveCount(1, "eleven slots of ten: the permadead member holds none");
        result[0].Leavers.Should().NotContain(team[1]);
        team[1].Team.Should().Be("Trim Fallen");
    }

    [Fact]
    public void ATrimmedTeamThatHoldsTheTown_KeepsIt()
    {
        var team = Team("Trim Turf", 13, turf: true);
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        var saved = roster.ToList();
        var player = GameEngine.Instance?.CurrentPlayer;
        bool playerTurf = player?.CTurf ?? false;
        roster.Clear();
        roster.AddRange(team);
        if (player != null) player.CTurf = false;
        try
        {
            var leavers = Trim(team, _ => 0, new Random(6))[0].Leavers;
            leavers.Should().HaveCount(3).And.OnlyContain(n => !n.CTurf);
            team.Where(n => n.Team == "Trim Turf").Should().HaveCount(10).And.OnlyContain(n => n.CTurf, "the members who stay keep the turf");
            CityControlSystem.Instance.GetControllingTeam().Should().Be("Trim Turf");
        }
        finally
        {
            if (player != null) player.CTurf = playerTurf;
            roster.Clear();
            roster.AddRange(saved);
        }
    }

    [Fact]
    public void TheTeamRecord_LosesTheLeavers()
    {
        var team = Team("Trim Record", 12);
        var teams = WorldInitializerSystem.Instance.ActiveTeams;
        var record = new WorldInitializerSystem.TeamRecord { Name = "Trim Record", MemberNames = team.Select(n => n.Name).ToList() };
        teams.Add(record);
        try
        {
            var leavers = Trim(team, _ => 0, new Random(8))[0].Leavers;
            record.MemberNames.Should().HaveCount(10).And.NotContain(leavers.Select(n => n.Name));
        }
        finally { teams.Remove(record); }
    }

    [Fact]
    public void TheTeamTick_TrimsTheTeam_WithOneNewsLine()
    {
        var big = Team("Trim Tick", 14);
        var fits = Team("Trim Fits", 6);
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        var saved = roster.ToList();
        var news = new List<string>();
        var instanceField = typeof(WorldSimulator).GetField("_instance", SF)!;
        var instanceBefore = instanceField.GetValue(null);
        var langBefore = GameConfig.Language;
        roster.Clear();
        roster.AddRange(big.Concat(fits));
        WorldSimulator.UnregisterPlayerTeam("Trim Tick");
        NewsSystem.Instance.SetCatchUpBuffer(news);
        try
        {
            GameConfig.Language = "en";
            var sim = new WorldSimulator();
            typeof(WorldSimulator).GetMethod("ProcessTeamDynamics", F)!.Invoke(sim, null);
            big.Count(n => n.Team == "Trim Tick").Should().Be(10);
            fits.Should().OnlyContain(n => n.Team == "Trim Fits");
            string line = Loc.Get("worldsim.news_team_over_cap", 4, "Trim Tick", GameConfig.MaxTeamMembers);
            line.Should().NotBe("worldsim.news_team_over_cap");
            news.Count(s => s.Contains(line)).Should().Be(1, "one line for the team, not one for each member");
            news.Should().NotContain(s => s.Contains("Trim Fits"));
        }
        finally
        {
            GameConfig.Language = langBefore;
            NewsSystem.Instance.ClearCatchUpBuffer();
            instanceField.SetValue(null, instanceBefore);
            roster.Clear();
            roster.AddRange(saved);
        }
    }
}
