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

/// <summary>
/// 1.3.24: the word the abdication question names between quotes is the word it takes, in all six languages. The word
/// is read out of the question and typed at CastleLocation.AttemptAbdication, in a fresh single-player copy of the
/// game (IsolatedGame) without other people, so the throne is left empty.
/// </summary>
[Collection("SharedGameSingletons")]
public class AbdicateWord1324Tests
{
    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void TheAbdicationQuestion_TakesTheWordItNames(string lang) =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.AbdicateByTheNamedWord), lang).Should().Be("the crown is laid down");
}

internal static partial class RecruitPoolRuns
{
    public static string AbdicateByTheNamedWord(string lang)
    {
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        Pacing.Disabled = true;
        SilenceNews();
        GameConfig.Language = lang;
        var words = Regex.Matches(Loc.Get("castle.abdicate_confirm_prompt"), @"'(\p{L}+)'");
        words.Should().HaveCount(1, "the question names one word between quotes");
        string word = words[0].Groups[1].Value;

        var hero = new Character
        {
            Name1 = "Word King", Name2 = "Word King", Class = CharacterClass.Warrior, Level = 30, HP = 300, MaxHP = 300,
            AI = CharacterAI.Human, King = true, NobleTitle = "King",
        };
        CastleLocation.SetKing(King.CreateNewKing(hero.DisplayName, CharacterAI.Human, CharacterSex.Male));
        var output = new MemoryStream();
        var castle = new CastleLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(castle, new TerminalEmulator(new LineStream(new[] { word }), output));
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(castle, hero);

        try { ((Task<bool>)typeof(CastleLocation).GetMethod("AttemptAbdication", F)!.Invoke(castle, null)!).GetAwaiter().GetResult(); }
        catch (LocationExitException) { /* out of the castle, to Main Street */ }

        if (!hero.King) return "the crown is laid down";
        return Encoding.UTF8.GetString(output.ToArray()).Contains(Loc.Get("castle.kingdom_relief"))
            ? $"'{word}' was asked for and not taken" : "neither taken nor refused";
    }
}
