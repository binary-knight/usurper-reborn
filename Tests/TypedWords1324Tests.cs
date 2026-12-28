using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: where a line tells the player which word to type, it is the word the game takes, letter for letter and
/// without a blank inside the quotes, in all six languages. At the bank the named word is also typed.
/// </summary>
[Collection("SharedGameSingletons")]
public class TypedWords1324Tests
{
    /// <summary>The row and the word the code compares with.</summary>
    private static readonly (string Row, string Word)[] Typed =
    {
        ("bank.deposit_prompt", "all"), ("bank.withdraw_prompt", "all"), ("bank.rob_confirm", "ROB"),
        ("base.murder_type_confirm", "MURDER"), ("engine.delete_saves_confirm", "DELETE"),
        ("engine.delete_confirm_prompt", "DELETE"), ("engine.delete_alt_confirm", "DELETE"),
        ("pantheon.renounce_confirm_yes", "YES"),
        ("ending.dissolution_confirm", "DISSOLVE"), ("sysop_location.confirm_delete", "YES"),
        ("sysop_location.final_confirm", "YES"), ("sysop_location.type_reset_game", "RESET GAME"),
        ("base.autolook_disabled", "look"), ("creation.autolook_off", "look"),
        ("puzzle.hint_or_quit", "hint"), ("puzzle.hint_or_quit", "quit"), ("puzzle.enter_number", "submit"),
    };

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void ALineThatNamesAWord_NamesTheOneTheGameTakes(string lang)
    {
        string before = GameConfig.Language;
        try
        {
            GameConfig.Language = lang;
            Typed.Where(t => !Names(Loc.Get(t.Row), t.Word)).Select(t => $"{t.Row}: {t.Word}").Should().BeEmpty();
        }
        finally { GameConfig.Language = before; }
    }

    private static bool Names(string line, string word) =>
        Regex.IsMatch(line, $@"(?<![A-Za-z]){word}(?![A-Za-z]|\s+['""\u201D])");

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void TheBank_TakesTheWordItsLinesName(string lang) =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.BankByTheNamedWord), lang).Should().Be("in 0 and 700, out 700 and 0");
}

internal static partial class RecruitPoolRuns
{
    public static string BankByTheNamedWord(string lang)
    {
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        Pacing.Disabled = true;
        SilenceNews();
        GameConfig.Language = lang;
        var hero = new Character
        {
            Name1 = "Word Saver", Name2 = "Word Saver", Class = CharacterClass.Warrior, Level = 5, HP = 50, MaxHP = 50,
            AI = CharacterAI.Human, Gold = 700,
        };

        string At(string row, string method)
        {
            var words = Regex.Matches(Loc.Get(row), @"'(\p{L}+)'");
            words.Should().HaveCount(1, "the line names one word between quotes");
            var bank = new BankLocation();
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(bank,
                new TerminalEmulator(new LineStream(new[] { words[0].Groups[1].Value, "" }), new MemoryStream()));
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(bank, hero);
            ((Task)typeof(BankLocation).GetMethod(method, F)!.Invoke(bank, null)!).GetAwaiter().GetResult();
            return $"{hero.Gold} and {hero.BankGold}";
        }

        string put = At("bank.deposit_prompt", "DepositGold");
        hero.Gold = 0;
        hero.BankGold = 700;      // the second line is tried whatever came of the first
        return $"in {put}, out {At("bank.withdraw_prompt", "WithdrawGold")}";
    }
}
