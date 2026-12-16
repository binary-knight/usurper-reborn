using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class DungeonTravel1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly bool pacing = Pacing.Disabled;
    private readonly SessionContext? previous = SessionContext.Current;
    private readonly Character hero = Town1310Tests.Hero(24);
    private readonly SessionContext session = new() { Username = "Traveler" };
    private readonly DungeonLocation dungeon = new();
    private readonly FieldInfo level = typeof(DungeonLocation).GetField("currentDungeonLevel", F)!;
    private int Floor => (int)level.GetValue(dungeon)!;

    public DungeonTravel1318Tests()
    {
        session.Player = hero;
        session.InitializeSystems();
        SessionContext.Current = session;
        Pacing.Disabled = true;
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dungeon, hero);
        typeof(DungeonLocation).GetField("dungeonRandom", F)!.SetValue(dungeon, new Random(1318));
    }

    public void Dispose()
    {
        session.Dispose();
        SessionContext.Current = previous;
        Pacing.Disabled = pacing;
    }

    private async Task<string> Run(int start, string request, string method = "ChangeDungeonLevel")
    {
        level.SetValue(dungeon, start);
        typeof(DungeonLocation).GetField("currentFloor", F)!.SetValue(dungeon, new DungeonFloor { Level = start });
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { request }.Concat(Enumerable.Repeat("", 20))), output);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, terminal);
        await (Task)typeof(DungeonLocation).GetMethod(method, F)!.Invoke(dungeon, null)!;
        return Town1310Tests.Plain(terminal, output);
    }

    private static void InOrder(string text, params string[] fragments)
    {
        int start = 0;
        foreach (var fragment in fragments)
        {
            int found = text.IndexOf(fragment, start, StringComparison.Ordinal);
            found.Should().BeGreaterOrEqualTo(start, $"expected {fragment} in {text}");
            start = found + fragment.Length;
        }
    }

    private static string Reason(string god, int floor) =>
        Loc.Get("dungeon.must_defeat_god_floor", Loc.Get("dungeon.god_name_" + god), floor);

    [Theory]
    [InlineData("25", false)]
    [InlineData("26", true)]
    [InlineData("27", true)]
    [InlineData("+4", true)]
    public async Task Destination_ExplainsOnlyWhenRedirectedAndKeepsTheEncounter(string request, bool blocked)
    {
        string screen = await Run(22, request);
        InOrder(screen, Loc.Get("dungeon.guardian_limit", 32, 8, 25),
            Loc.Get("dungeon.enter_target_level"), Loc.Get("dungeon.level_set_to", 25));
        screen.Should().NotContain(Loc.Get("dungeon.deepest_accessible", 32, 8));
        if (blocked)
            InOrder(screen, Reason("maelketh", 25), Loc.Get("dungeon.level_set_to", 25));
        else
            screen.Should().NotContain(Loc.Get("dungeon.presence_blocks"));
        Floor.Should().Be(25);
        hero.LastDungeonFloor.Should().Be(25);
        hero.ClearedSpecialFloors.Should().NotContain(25);
        session.Story.IsGodResolved(OldGodType.Maelketh).Should().BeFalse();
    }

    [Theory]
    [InlineData("ChangeDungeonLevel")]
    [InlineData("DescendStairs")]
    [InlineData("DescendDeeper")]
    public async Task AtTheGate_ExplainsAndAllowsRetreat(string method)
    {
        (await Run(25, "26", method)).Should().Contain(Reason("maelketh", 25));
        Floor.Should().Be(25);
        (await Run(25, "-1")).Should().Contain(Loc.Get("dungeon.level_set_to", 24))
            .And.NotContain(Loc.Get("dungeon.presence_blocks"));
        Floor.Should().Be(24);
    }

    [Theory]
    [InlineData(GodStatus.Defeated)]
    [InlineData(GodStatus.Saved)]
    [InlineData(GodStatus.Allied)]
    [InlineData(GodStatus.Awakened)]
    [InlineData(GodStatus.Consumed)]
    public async Task Resolved_UnlocksTheLevelAllowance(GodStatus status)
    {
        session.Story.OldGodStates[OldGodType.Maelketh].Status = status;
        (await Run(25, "26")).Should().Contain(Loc.Get("dungeon.deepest_accessible", 32, 8))
            .And.NotContain(Loc.Get("dungeon.presence_blocks"));
        Floor.Should().Be(26);
    }

    [Theory]
    [InlineData("ChangeDungeonLevel")]
    [InlineData("DescendStairs")]
    public async Task LegacyUnlock_WorksOnTheGuardedFloorWithoutAnExtraClearReward(string method)
    {
        hero.ClearedSpecialFloors.Add(25);
        long before = hero.Gold;
        await Run(25, "+1", method);
        Floor.Should().Be(26);
        hero.Gold.Should().Be(before);
        session.Story.IsGodResolved(OldGodType.Maelketh).Should().BeFalse();
    }

    [Fact]
    public async Task SecondGate_NamesTheFirstUnresolvedGuardian()
    {
        session.Story.OldGodStates[OldGodType.Maelketh].Status = GodStatus.Saved;
        hero.Level = 36;
        (await Run(25, "41")).Should().Contain(Reason("veloura", 40)).And.NotContain(Reason("maelketh", 25));
        Floor.Should().Be(40);
    }

    [Fact]
    public async Task TempleGate_PointsToTheTempleOnBothRoutes()
    {
        foreach (int floor in new[] { 25, 40, 55, 70 }) hero.ClearedSpecialFloors.Add(floor);
        hero.Level = 81;
        foreach (string command in new[] { "DescendStairs", "ChangeDungeonLevel" })
        {
            (await Run(85, "86", command)).Should().Contain(Reason("aurelion", 85))
                .And.Contain(Loc.Get("dungeon.aurelion_at_temple_hint"));
            Floor.Should().Be(85);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task LocalizedGate_FitsAndNamesTheGuardian(string language)
    {
        session.Language = language;
        string screen = await Run(25, "26");
        foreach (string message in new[] { Loc.Get("dungeon.guardian_limit", 32, 8, 25), Reason("maelketh", 25) })
        {
            message.Should().NotContain("dungeon.");
            foreach (var row in UIHelper.MessageRows(message)) screen.Should().Contain(row);
        }
        if (language is "en" or "hu")
            screen.Split('\n').Should().OnlyContain(row => row.Length <= 79);
    }

    [Fact]
    public async Task NoDescent_CancellingOrAttemptingToGoDeeperNeverPullsYouUp()
    {
        hero.Level = 5;
        await Run(12, "");
        Floor.Should().Be(12);
        await Run(12, "+1");
        Floor.Should().Be(12);
        await Run(12, "-1");
        Floor.Should().Be(11);
    }
}
