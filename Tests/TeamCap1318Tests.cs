using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: one team cap, GameConfig.MaxTeamMembers = 10, for every team, player and NPC. Every team size
/// constant reads it, and an NPC joins a team of nine and not a team of ten. All in memory.
/// </summary>
[Collection("SharedGameSingletons")]
public class TeamCap1318Tests
{
    private const BindingFlags SF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static int Const(Type type, string name) => (int)type.GetField(name, SF)!.GetValue(null)!;

    private static string Source(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "usurper-reloaded.csproj"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName, "Scripts" }.Concat(parts).ToArray()));
    }

    [Fact]
    public void TheCap_IsTen_AndEveryTeamSizeConstantReadsIt()
    {
        GameConfig.MaxTeamMembers.Should().Be(10);
        Const(typeof(TeamCornerLocation), "MaxTeamSize").Should().Be(GameConfig.MaxTeamMembers);
        Const(typeof(WorldSimulator), "MAX_TEAM_SIZE").Should().Be(GameConfig.MaxTeamMembers);
        Const(typeof(EnhancedNPCBehaviorSystem), "GlobalMaxTeamMembers").Should().Be(GameConfig.MaxTeamMembers);
        Const(typeof(TeamSystem), "MaxTeamMembers").Should().Be(GameConfig.MaxTeamMembers);
    }

    [Fact]
    public void WorldCreation_TeamRecruiting_ReadsTheCap()
    {
        string src = Source("Systems", "WorldInitializerSystem.cs");
        src.Should().Contain("teamMembers.Count < GameConfig.MaxTeamMembers");
        src.Should().NotContain("teamMembers.Count < 5");
    }

    private static List<NPC> Team(string team, int count) => Enumerable.Range(1, count).Select(i => new NPC
    {
        ID = $"cap1318_{team}_{i}", Name1 = $"Cap {i}", Name2 = $"Cap {i}", Level = 10, HP = 100, MaxHP = 100, Team = team,
    }).ToList();

    [Fact]
    public void AnNpc_JoinsATeamOfNine_AndNotATeamOfTen()
    {
        const string nine = "Cap Nine Crew", ten = "Cap Ten Crew";
        WorldSimulator.UnregisterPlayerTeam(nine);
        WorldSimulator.UnregisterPlayerTeam(ten);
        var npcs = Team(nine, 9).Concat(Team(ten, 10)).ToList();
        bool joinedNine = false, joinedTen = false;
        TeamCornerLocation.TryNpcJoin(npcs, nine, () => joinedNine = true).Should().BeTrue("a team of nine has a free slot of ten");
        joinedNine.Should().BeTrue();
        TeamCornerLocation.TryNpcJoin(npcs, ten, () => joinedTen = true).Should().BeFalse("a team of ten is full");
        joinedTen.Should().BeFalse();
    }
}
