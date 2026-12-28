using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.23: a single-player new game keeps its 59 classic people. The simulator's own loop ran while the hero was
/// being created, its arrivals filled the empty town, and entering the game then made no classic people.
/// </summary>
[Collection("SharedGameSingletons")]
public class NewGameTown1323Tests
{
    private static void Run(string scenario) => IsolatedGame.Run(scenario, "").Should().Be("ok");

    [Fact] public void TheLoop_HoldsWhileTheHeroIsBeingCreated() => Run(nameof(RecruitPoolRuns.TownLoopHoldsDuringCreation));
    [Fact] public void ATownThatWasNeverMade_IsMadeOnEntering() => Run(nameof(RecruitPoolRuns.TownWithStrangersIsMade));
    [Fact] public void ARestoredTown_IsLeftAlone() => Run(nameof(RecruitPoolRuns.TownRestoredIsKept));
    [Fact] public void Online_NothingChanges() => Run(nameof(RecruitPoolRuns.TownOnlineAsBefore));

    [Fact]
    public void EnteringTheGame_AsksWhetherTheTownMustBeMade()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Scripts", "Core", "GameEngine.cs"))) dir = dir.Parent;
        string code = File.ReadAllText(Path.Combine(dir!.FullName, "Scripts", "Core", "GameEngine.cs"));
        int enter = code.IndexOf("private async Task EnterGameWorld()", StringComparison.Ordinal);
        int make = code.IndexOf("InitializeClassicNPCs();", enter, StringComparison.Ordinal);
        enter.Should().BeGreaterThan(0);
        code.Substring(enter, make - enter).Should().Contain("if (TownMustBeMade())");
    }
}

internal static partial class RecruitPoolRuns
{
    private static int TownClassic()
    {
        var classic = ClassicNPCs.GetClassicNPCs().Select(t => t.Name).ToHashSet();
        return NPCSpawnSystem.Instance.ActiveNPCs.Count(n => classic.Contains(n.Name2) || classic.Contains(n.Name1));
    }

    public static string TownLoopHoldsDuringCreation(string _)
    {
        using var w = Empty(1323, online: false);
        NPCSpawnSystem.Instance.ResetNPCs();                         // as CreateNewGame does before the hero is made
        for (int i = 0; i < 3; i++) w.Sim.SessionLoopStep();         // the hero takes a minute and a half
        w.Npcs.Should().BeEmpty("nobody arrives before the town exists");
        GameEngine.TownMustBeMade().Should().BeTrue();
        NPCSpawnSystem.Instance.InitializeClassicNPCs().GetAwaiter().GetResult();
        TownClassic().Should().Be(ClassicNPCs.GetClassicNPCs().Count);
        int tick = w.Tick;
        w.Sim.SessionLoopStep().Should().BeTrue("the town is there");
        w.Tick.Should().BeGreaterThan(tick);
        return "ok";
    }

    public static string TownWithStrangersIsMade(string _)
    {
        using var w = Empty(1324, online: false);
        NPCSpawnSystem.Instance.ResetNPCs();
        w.Step();                                                    // a step that was already under way at the reset
        w.Npcs.Should().NotBeEmpty();
        TownClassic().Should().Be(0);
        GameEngine.TownMustBeMade().Should().BeTrue("strangers are not the town");
        NPCSpawnSystem.Instance.InitializeClassicNPCs().GetAwaiter().GetResult();
        TownClassic().Should().Be(ClassicNPCs.GetClassicNPCs().Count);
        GameEngine.TownMustBeMade().Should().BeFalse();
        return "ok";
    }

    public static string TownRestoredIsKept(string _)
    {
        using var w = Empty(1325, online: false);
        NPCSpawnSystem.Instance.ClearAllNPCs();                      // as loading a save does
        w.Npcs.Add(Make("Old Friend", CharacterRace.Human, 10));
        w.Sim.SessionLoopStep().Should().BeFalse("the save's people are still being restored");
        NPCSpawnSystem.Instance.MarkAsInitialized();
        GameEngine.TownMustBeMade().Should().BeFalse();
        w.Sim.SessionLoopStep().Should().BeTrue();
        w.Npcs.Should().Contain(n => n.Name2 == "Old Friend");
        return "ok";
    }

    public static string TownOnlineAsBefore(string _)
    {
        using var w = Empty(1326, online: true);
        NPCSpawnSystem.Instance.ResetNPCs();
        GameEngine.TownMustBeMade().Should().BeTrue("an empty shared town");
        NPCSpawnSystem.Instance.AddRestoredNPC(Make("Shared Friend", CharacterRace.Human, 10));
        GameEngine.TownMustBeMade().Should().BeFalse("a shared roster is never made anew while somebody is in it");
        return "ok";
    }
}
