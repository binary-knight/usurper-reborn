using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.16: three lines ran past 79 columns or out of line: the quick start defaults hint (127 columns),
/// overheard NPC talk on a street (94 columns with two long names), and the fastfinge credits line
/// (one column wider than the other contributors).
/// </summary>
[Collection("SharedGameSingletons")]
public class WideLines1316Tests
{
    private static readonly string[] Languages = { "en", "es", "fr", "hu", "it" };
    private static readonly string[] Contributors =
        { "fastfinge", "maxsond", "djlunacy", "xykier", "lowleveljavacoder", "coosh", "testingbytes", "billkinggithub", "snowblind350", "evanofficial", "mysticfil" };

    private static string Plain(string s) => Regex.Replace(s, "\u001b\\[[0-9;]*[A-Za-z]", "");

    private static string[] Rows(Action<TerminalEmulator> draw)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        draw(term);
        term.StreamWriterInternal?.Flush();
        return Plain(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "").Split('\n');
    }

    private static string Source(string rel)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "usurper-reloaded.csproj"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, rel));
    }

    [Fact]
    public void ContributorCredits_PutTheDashInOneColumn_InEveryLanguage()
    {
        foreach (var lang in Languages)
        {
            var columns = Contributors.Select(c => Loc.GetIn(lang, $"engine.credits_{c}").IndexOf(" - ", StringComparison.Ordinal)).ToList();
            columns.Should().NotContain(-1, lang);
            columns.Distinct().Should().HaveCount(1, $"{lang}: {string.Join(",", columns)}");
        }
    }

    [Fact]
    public void QuickStartHint_FitsInSeventyNineColumns_InEveryLanguage()
    {
        foreach (var lang in Languages)
        {
            string hint = Loc.GetIn(lang, "creation.qs_defaults_hint");
            var rows = Rows(t => UIHelper.WriteWrapped(t, hint, "  ")).Where(r => r.Length > 0).ToList();
            rows.Should().OnlyContain(r => TextWidth.Width(r) <= UIHelper.WrapWidth, lang);
            string.Join(" ", rows.Select(r => r.Trim())).Should().Be(hint, lang);
        }
        Source("Scripts/Systems/CharacterCreationSystem.cs").Should()
            .Contain("UIHelper.WriteWrapped(terminal, Loc.Get(\"creation.qs_defaults_hint\"), \"  \")")
            .And.NotContain("terminal.WriteLine($\"  {Loc.Get(\"creation.qs_defaults_hint\")}\")");
    }

    [Fact]
    public void OverheardTalk_WithTwoLongNames_FitsInSeventyNineColumns()
    {
        const string a = "Celeste Nettlefold the Unbroken", b = "Mord the Necromancer of the Vale";
        foreach (var lang in Languages)
            foreach (var key in new[] { "street", "inn", "temple", "healer", "default" }
                         .SelectMany(place => Enumerable.Range(1, 5).Select(i => $"base.overhear_{place}_{i}")))
            {
                string line = Loc.GetIn(lang, key, a, b);
                if (line == key) continue; // that place has fewer templates
                var rows = Rows(t => UIHelper.WriteWrapped(t, line, "  ")).Where(r => r.Length > 0).ToList();
                rows.Should().OnlyContain(r => TextWidth.Width(r) <= UIHelper.WrapWidth, $"{lang} {key}");
            }
        string src = Source("Scripts/Locations/BaseLocation.cs");
        src.Should().Contain("UIHelper.WriteWrapped(terminal, overheard, \"  \")")
            .And.Contain("UIHelper.WriteWrapped(terminal, worldFlavor, \"  \")")
            .And.NotContain("terminal.WriteLine($\"  {overheard}\")")
            .And.NotContain("terminal.WriteLine($\"  {worldFlavor}\")");
    }
}
