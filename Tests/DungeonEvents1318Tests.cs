using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class DungeonEvents1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly string oldLanguage = GameConfig.Language;

    public DungeonEvents1318Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
    }

    public void Dispose()
    {
        Pacing.Disabled = oldPacing;
        GameConfig.Language = oldLanguage;
    }

    private sealed class RivalAndMatchingDice : Random
    {
        public override int Next(int maxValue) => 2;
        public override int Next(int minValue, int maxValue) => 3;
    }

    private static async Task<string> Visit(Character hero, string method, params string[] input)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(input), output);
        var room = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(room, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(room, hero);
        typeof(DungeonLocation).GetField("currentDungeonLevel", F)!.SetValue(room, 7);
        typeof(DungeonLocation).GetField("dungeonRandom", F)!.SetValue(room, new RivalAndMatchingDice());
        await (Task)typeof(DungeonLocation).GetMethod(method, F)!.Invoke(room, null)!;
        term.StreamWriterInternal?.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    [Theory]
    [InlineData("N", 1400, 0)]
    [InlineData("N", 1399, 1399)]
    [InlineData("L", 1400, 1400)]
    public async Task Rival_PricePrecedesChoiceAndMatchesTheCharge(string choice, long before, long after)
    {
        var hero = new Character { Gold = before };
        string shown = await Visit(hero, "NPCEncounter", choice, "");
        var prompt = Loc.Get("dungeon.rival_fight_prompt", 1400);
        shown.Should().Contain(prompt);
        prompt.Should().Contain("1400");
        hero.Gold.Should().Be(after);
        if (after == 0)
            shown.IndexOf(Loc.Get("dungeon.rival_bribe", 1400), StringComparison.Ordinal)
                .Should().BeGreaterThan(shown.IndexOf(prompt, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(99)]
    [InlineData(100)]
    [InlineData(199)]
    public async Task GhostWallet_NoImpossibleBetPrompt(long gold)
    {
        var hero = new Character { Gold = gold };
        string text = await Visit(hero, "GamblingGhostEncounter", "", "");
        text.Should().Contain(Loc.Get("dungeon.ghost_no_gold", 200)).And.NotContain(Loc.Get("dungeon.ghost_bet_prompt"));
        text.Split(Loc.Get("dungeon.ghost_fades_disappointed")).Length.Should().Be(2);
        hero.Gold.Should().Be(gold);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("50", true)]
    [InlineData("151", true)]
    [InlineData("oops", true)]
    public async Task GhostBet_ShowsLimitsOnceAndDistinguishesDeclining(string bet, bool invalid)
    {
        var hero = new Character { Gold = 301 };
        string text = await Visit(hero, "GamblingGhostEncounter", bet, "");
        foreach (var key in new[] { "ghost_appears", "ghost_bet_prompt", "ghost_fades" })
            text.Split(Loc.Get("dungeon." + key)).Length.Should().Be(2);
        text.Should().Contain(Loc.Get("dungeon.ghost_place_bet", 100, 150));
        text.Contains(Loc.Get("dungeon.ghost_invalid_bet")).Should().Be(invalid);
        hero.Gold.Should().Be(301);
    }

    [Fact]
    public async Task GhostTie_FirstPlayableBalanceAcceptsMinimumAndShowsOneResult()
    {
        var hero = new Character { Gold = 200 };
        string text = await Visit(hero, "GamblingGhostEncounter", "100", "");
        text.Should().Contain(Loc.Get("dungeon.ghost_you_bet", 100));
        text.Split(Loc.Get("dungeon.ghost_tie")).Length.Should().Be(2);
        hero.Gold.Should().Be(200);
    }
}
