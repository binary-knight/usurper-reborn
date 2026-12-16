using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class LibraryHistory1318Tests : IDisposable
{
    private readonly bool pacing = Pacing.Disabled;
    private readonly string previous = GameConfig.Language;
    private readonly Character hero = Town1310Tests.Hero(24);

    public LibraryHistory1318Tests()
    {
        Pacing.Disabled = true;
        hero.BaseWisdom = hero.Wisdom = 50;
    }

    public void Dispose()
    {
        GameConfig.Language = previous;
        Pacing.Disabled = pacing;
    }

    private async Task<string> Read(string language, int floor, string choice = "3")
    {
        GameConfig.Language = language;
        using var stream = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { choice, "" }), stream);
        await (Task)typeof(RareEncounters).GetMethod("AncientLibraryEncounter",
            BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { terminal, hero, floor })!;
        var text = Town1310Tests.Plain(terminal, stream);
        if (language is "en" or "hu")
            text.Split('\n').Should().OnlyContain(row => row.Length <= 79);
        return Plain(text);
    }

    private static string Plain(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Theory]
    [InlineData(23, "gate")]
    [InlineData(24, "surgeon")]
    [InlineData(25, "bell")]
    public async Task History_TheWholeAccountPrecedesOneUnchangedReward(int floor, string story)
    {
        foreach (string language in new[] { "en", "es", "fr", "hu", "it", "zh" })
        {
            long xp = hero.Experience, wisdom = hero.BaseWisdom;
            var text = await Read(language, floor);
            string[] lines = Enumerable.Range(1, 3).Select(i => $"encounter.library.{story}.{i}").ToArray();
            lines.Should().OnlyContain(key => Loc.HasIn(language, key));
            var account = string.Join(" ", lines.Select(key => Loc.Get(key)));
            text.Should().Contain(Plain(account + " " + Loc.Get("encounter.library.history_reward", floor * 400)));
            if (language == "en" && floor == 23)
                text.Should().Contain("held the gate").And.Contain("Carried six of them home");
            hero.Experience.Should().Be(xp + floor * 400);
            hero.BaseWisdom.Should().Be(wisdom + 2);
        }
    }

    [Fact]
    public async Task Leave_DoesNotReadOrPayForTheHistoryShelf()
    {
        long xp = hero.Experience;
        (await Read("en", 23, "L")).Should().NotContain("held the gate");
        hero.Experience.Should().Be(xp);
        hero.BaseWisdom.Should().Be(50);
    }
}
