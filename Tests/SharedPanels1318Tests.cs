using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class DungeonEventParty1318Tests
{
    // Choose a four-panel cavern puzzle and a different variant for each
    // adjacent inscription. Extra rolls would make a follower see a new riddle.
    private sealed class PanelRolls : Random
    {
        private readonly Queue<int> order = new(new[] { 2, 0, 4, 3, 1, 5 });
        private readonly Queue<int> variants = new(new[] { 1, 0, 2, 0 });
        public override int Next() => order.Dequeue();
        public override int Next(int maxValue) => maxValue switch
        {
            5 => 1,
            3 => variants.Dequeue(),
            _ => throw new ArgumentOutOfRangeException(nameof(maxValue))
        };
    }

    private static string Compact(string value) =>
        string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private async Task PlayPanels(bool solve)
    {
        var saved = typeof(PuzzleSystem).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previous = saved.GetValue(null);
        try
        {
            var puzzles = new PuzzleSystem();
            typeof(PuzzleSystem).GetField("random", Private)!.SetValue(puzzles, new PanelRolls());
            Set("currentDungeonLevel", 23);
            Set("currentFloor", new DungeonFloor { Level = 23, Theme = DungeonTheme.Caverns });
            var answers = solve ? new[] { "pool", "stalactite,pool,crystal,gem", "" } :
                Enumerable.Repeat("pool", 7).Append("");
            var terminal = new TerminalEmulator(new LineStream(answers), output);
            lead.Context!.Terminal = terminal;
            typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, terminal);
            foreach (var session in new[] { scout, healer })
            {
                var member = Town1310Tests.Hero(hero.Level);
                member.Gold = member.Experience = 0;
                member.GroupPlayerUsername = session.Username;
                member.RemoteTerminal = session.Context!.Terminal;
                session.Context.Player = member;
                dungeon.teammates.Add(member);
            }
            await Run("FullPuzzleEncounter", hero);
            puzzles.IsPuzzleSolved(23, Loc.Get("dungeon.puzzle_title_symbol")).Should().Be(solve);
        }
        finally { saved.SetValue(null, previous); }
    }

    [Theory]
    [InlineData("hu", "fr")]
    [InlineData("es", "zh")]
    [InlineData("it", "en")]
    public async Task PanelReaders_GetTheSameFourInscriptionsOnceAndTheEndingBeforeRewards(string a, string b)
    {
        scout.Context!.Language = a;
        healer.Context!.Language = b;
        long before = hero.Gold;
        await PlayPanels(true);
        const int gold = 460, xp = 2647;
        (hero.Gold - before).Should().Be(gold);
        Report.Should().Contain(Loc.Get("dungeon.puzzle_gain_gold_xp", gold, xp));
        Report.Split(Loc.Get("dungeon.symbol_enter", 4)).Length.Should().Be(3);
        Report.Split(Loc.Get("puzzle.sym_riddle.stalactite.1")).Length.Should().Be(3);
        foreach (var member in new[] { scout, healer })
        {
            string lang = member.Context!.Language;
            var lines = Messages(member);
            lines.Should().HaveCount(3);
            string Clue(string label, string key) =>
                Loc.GetIn(lang, "puzzle.sym_clue_line", label, Loc.GetIn(lang, "puzzle.sym_riddle." + key));
            string expected = string.Join(" ", Loc.GetIn(lang, "puzzle.sym_intro.Caverns"),
                Clue("I", "stalactite.1"), Clue("II", "pool.0"), Clue("III", "crystal.2"), Clue("IV", "gem.0"));
            Compact(lines[0]).Should().Be(Compact(expected));
            // A hard wrap in an unspaced Chinese sentence is not a word boundary.
            var ending = Loc.GetIn(lang, "puzzle.sym_finish_drop");
            if (lang == "zh") string.Concat(lines[1].Split('\n').Select(l => l.Trim())).Should().Be(ending);
            else Compact(lines[1]).Should().Be(Compact(ending));
            lines[2].Should().Contain(Loc.GetIn(lang, "feature.reward_gold_plus", $"{gold:N0}"))
                .And.Contain(Loc.GetIn(lang, "feature.plus_xp", $"{xp:N0}"));
            member.Context.Player!.Experience.Should().Be(xp);
            member.Context.Player.Gold.Should().Be(gold);
            string.Join(" ", lines).Should().NotContain(Loc.GetIn(lang, "dungeon.symbol_enter", 4));
            lines.SelectMany(s => s.Split('\n')).Should().OnlyContain(s => s.Length <= 79);
        }
        Messages(lead).Should().BeEmpty();
        Messages(retired).Should().BeEmpty();
    }

    [Fact]
    public async Task FailedPanels_NoSolutionOrRewardGoesToFollowers()
    {
        long before = hero.Gold;
        await PlayPanels(false);
        hero.Gold.Should().Be(before);
        var lines = Messages(scout);
        lines.Should().HaveCount(2);
        lines[1].Should().Be(Loc.GetIn("hu", "dungeon.puzzle_failed"));
        scout.Context!.Player!.Experience.Should().Be(0);
    }

    [Fact]
    public void DifferentInscription_DoesNotDescribeAnUnseenGemOrCrystal()
    {
        var puzzle = new PuzzleInstance { Theme = DungeonTheme.Caverns, Solution = new() { "stalactite", "pool", "gem", "crystal" } };
        PuzzleSystem.SymbolEnding(puzzle).Should().Be("puzzle.sym_finish_quiet");
        puzzle.Theme = DungeonTheme.Sewers;
        PuzzleSystem.SymbolEnding(puzzle).Should().Be("puzzle.sym_finish");
    }
}
