using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.16: the death count line above the resurrection menu said "(1 deaths this playthrough)".
/// One death now reads in the singular in every language; any other count keeps the plural line.
/// </summary>
[Collection("SharedGameSingletons")]
public class DeathCountOne1316Tests
{
    private static readonly string[] Languages = { "en", "es", "fr", "hu", "it" };

    private static string Plain(string s) => Regex.Replace(s, "\u001b\\[[0-9;]*[A-Za-z]", "");

    private static string MenuCountLine(int deaths)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        var engine = new CombatEngine(term);
        typeof(CombatEngine).GetMethod("ShowDeathCountWarning", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(engine, new object?[] { new Character { Name2 = "Tester", PlaythroughDeaths = deaths } });
        term.StreamWriterInternal?.Flush();
        return Plain(Encoding.UTF8.GetString(output.ToArray()));
    }

    private static void InLanguage(string lang, Action body)
    {
        string saved = GameConfig.Language;
        try { GameConfig.Language = lang; body(); }
        finally { GameConfig.Language = saved; }
    }

    [Fact]
    public void OneDeath_ReadsInTheSingular_InEveryLanguage()
    {
        foreach (var lang in Languages)
            InLanguage(lang, () =>
            {
                string singular = Loc.Get("combat.deaths_this_playthrough_one");
                singular.Should().NotContain("combat.deaths_this_playthrough_one", lang).And.Contain("1", lang);
                string text = MenuCountLine(1);
                text.Should().Contain(singular, lang);
                if (lang != "hu") // Hungarian uses the singular noun after any number, so both lines agree
                    text.Should().NotContain(Loc.Get("combat.deaths_this_playthrough", 1), lang);
            });
    }

    [Fact]
    public void EnglishOneDeath_SaysDeath_NotDeaths()
    {
        InLanguage("en", () =>
        {
            string text = MenuCountLine(1);
            text.Should().Contain("1 death this playthrough").And.NotContain("1 deaths");
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(7)]
    public void OtherCounts_KeepThePluralLine(int deaths)
    {
        foreach (var lang in Languages)
            InLanguage(lang, () =>
            {
                string text = MenuCountLine(deaths);
                text.Should().Contain(Loc.Get("combat.deaths_this_playthrough", deaths), $"{lang} at {deaths}");
                if (lang != "hu")
                    text.Should().NotContain(Loc.Get("combat.deaths_this_playthrough_one"), $"{lang} at {deaths}");
            });
    }
}
