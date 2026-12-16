using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public partial class CavernMemory1318Tests : IDisposable
{
    private readonly SessionContext? prior = SessionContext.Current;
    private readonly SessionContext session = new() { Username = "test-cavern", Language = "en" };
    private readonly Character hero = new() { Name1 = "TestCave", HP = 100, MaxHP = 100, Level = 23 };
    private readonly bool pacing = Pacing.Disabled;

    public CavernMemory1318Tests()
    {
        SessionContext.Current = session;
        session.InitializeSystems();
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        session.Dispose();
        SessionContext.Current = prior;
        Pacing.Disabled = pacing;
    }

    private sealed class LowSkillHighRisk : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
        public override int Next(int maxValue) => maxValue - 1;
    }

    private async Task<(string Screen, FeatureOutcome Outcome)> Read(string id, string choice = "1", int floor = 23, string room = "room_4")
    {
        // Each call runs a fresh appearance of the feature after room generation.
        var system = new DiscoverySystem();
        typeof(DiscoverySystem).GetField("random", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(system, new LowSkillHighRisk());
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { choice, "", "" }), output);
        var outcome = await system.RunDiscovery(DiscoveryCatalog.ById(id)!, hero, floor, term, roomId: room);
        term.StreamWriterInternal!.Flush();
        // Dialogue and outcomes wrap independently in the terminal.
        string screen = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
        return (string.Join(" ", screen.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), outcome);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("2", false)]
    [InlineData("3", false)]
    [InlineData("0", false)]
    public async Task Wheel_OnlyTracingOpensTheMemoryInEitherOrder(string choice, bool traced)
    {
        const string id = "cav_cycle_mural";
        string traveler = Loc.Get("discovery.mural_traveler");
        Assert.DoesNotContain(traveler, (await Read(id, choice)).Screen);
        Assert.Equal(traced, session.Story.HasStoryFlag("mural_traced_wheel"));
        session.Dreams.ExperienceDream("dream_old_road");
        Assert.Equal(traced, (await Read(id, choice)).Screen.Contains(traveler));
    }

    [Fact]
    public async Task Crystal_OneAcheAtTheSameSpotAfterAnActualFailure()
    {
        const string id = "cav_singing_crystal";
        string ache = Loc.Get("discovery.crystal_ache");
        hero.Wisdom = 50;
        Assert.False((await Read(id)).Outcome.Success);
        var saved = session.Story.ExportStringFlags();
        session.Story = new StoryProgressionSystem();
        session.Story.ImportStringFlags(saved);
        hero.Wisdom = 400;
        Assert.DoesNotContain(ache, (await Read(id, "0")).Screen);
        Assert.DoesNotContain(ache, (await Read(id, floor: 24)).Screen);
        Assert.DoesNotContain(ache, (await Read(id, room: "room_3")).Screen);
        var success = await Read(id);
        Assert.True(success.Outcome.Success);
        Assert.Contains(ache, success.Screen);
        Assert.True(success.Screen.IndexOf(ache, StringComparison.Ordinal) <
            success.Screen.IndexOf(Loc.Get("discovery.cav_singing_crystal.test.success.0"), StringComparison.Ordinal));
        Assert.DoesNotContain(ache, (await Read(id)).Screen);
    }

    [Fact]
    public async Task Reflection_TheSilentWordReturnsOnlyWhenTheNoteIsHeard()
    {
        const string id = "cav_singing_crystal";
        string lips = Loc.Get("discovery.crystal_reflection");
        hero.Wisdom = 400;
        Assert.DoesNotContain(lips, (await Read(id, room: "room_1")).Screen);
        var reflection = await Read("cav_underground_pool", "2", room: "room_5");
        Assert.True(reflection.Outcome.ChoiceMade);
        Assert.Contains(Loc.Get("discovery.cav_underground_pool.choice2.result.0"), reflection.Screen);
        hero.Wisdom = 50;
        Assert.DoesNotContain(lips, (await Read(id, room: "room_2")).Screen);
        hero.Wisdom = 400;
        Assert.Contains(lips, (await Read(id, room: "room_3")).Screen);
    }

    [Fact]
    public async Task Fish_OnlyAnActualInjuryCanReturnInTheDream()
    {
        const string id = "cav_blind_fish_shoal";
        await Read(id, "N");
        Assert.False(session.Story.HasStoryFlag("cav_fish_bite"));
        hero.HP = 1;
        await Read(id, "Y");
        Assert.False(session.Story.HasStoryFlag("cav_fish_bite"));
        hero.HP = 100;
        await Read(id, "Y");
        Assert.True(hero.HP < 100);
        Assert.True(session.Story.HasStoryFlag("cav_fish_bite"));
    }

    [Fact]
    public async Task Handprint_KeepsTheMemoryAndRewardButSkipsTheSecondDescription()
    {
        hero.Intelligence = 400;
        var print = await Read("cav_handprint_seam");
        Assert.True(print.Outcome.MemoryTriggered);
        Assert.True(hero.Experience > 0);
        Assert.Contains(Loc.Get("discovery.cav_handprint_seam.test.success.0"), print.Screen);
        Assert.DoesNotContain(Loc.Get("discovery.effect.memory"), print.Screen);
        Assert.Contains(Loc.Get("discovery.effect.memory"), (await Read("cat_grave_candle", floor: 5)).Screen);
    }
}
