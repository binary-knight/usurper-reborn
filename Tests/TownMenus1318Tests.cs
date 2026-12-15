using System;
using System.IO;
using System.Linq;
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
public class TownMenus1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string oldLanguage = GameConfig.Language;
    private readonly bool oldReader = GameConfig.ScreenReaderMode;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly MemoryStream output = new();
    private readonly Character player = new()
    {
        Name1 = "reader", Name2 = "Reader", AI = CharacterAI.Human, Level = 14,
        Class = CharacterClass.Cleric, Race = CharacterRace.Dwarf, ScreenReaderMode = true,
        Mental = 100, Loyalty = 52, HP = 123, MaxHP = 234, Gold = 55, BankGold = 6543
    };
    private readonly TerminalEmulator terminal;

    public TownMenus1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
        GameConfig.ScreenReaderMode = true;
        terminal = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 20)), output);
    }

    public void Dispose()
    {
        GameConfig.Language = oldLanguage;
        GameConfig.ScreenReaderMode = oldReader;
        Pacing.Disabled = oldPacing;
    }

    private string Text()
    {
        terminal.StreamWriterInternal!.Flush();
        string text = Encoding.UTF8.GetString(output.ToArray());
        return Regex.Replace(text, "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    private void Bind(BaseLocation location)
    {
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(location, terminal);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(location, player);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Inventory_PunctuationComesFromTheTranslation(string lang)
    {
        GameConfig.Language = lang;
        var inv = new InventorySystem(terminal, player);
        typeof(InventorySystem).GetMethod("DisplayInventoryHeader", Private)!.Invoke(inv, null);
        typeof(InventorySystem).GetMethod("DisplayBackpack", Private)!.Invoke(inv, new object?[] { null });
        var text = Text();
        var label = Loc.Get("inventory.combat_style");
        var line = text.Split('\n').Single(row => row.Contains(label));
        line.Count(c => c is ':' or '：').Should().Be(1);
        text.Split('\n').Select(row => row.Trim()).Should().Contain(Loc.Get("inventory.backpack_empty").Trim());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Status_SeparatesMentalHealthAndAvoidsNestedStandingPunctuation(string lang)
    {
        GameConfig.Language = lang;
        var inn = new InnLocation();
        Bind(inn);
        await (Task)typeof(BaseLocation).GetMethod("ShowStatus", Private)!.Invoke(inn, null)!;
        var text = Text();
        text.Should().Contain("52%\n" + Loc.Get("status.mental_sr_line", Loc.Get("status.mental_stable"), 100, GameConfig.MaxMentalStability));
        text.Should().Contain(Loc.Get("base.stat_faction_standing"));
        text.Split(Loc.Get("base.stat_faction_standing")).Last().Should().NotContain(" ( (");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void Team_OnlyTheViewerGetsTheirLiveValuesEvenWithAnIdenticalName(string lang)
    {
        GameConfig.Language = lang;
        PlayerSummary Row() => new() { DisplayName = "Reader", Level = 14, ClassId = (int)player.Class, IsOnline = true };
        var viewer = Row();
        string Render(PlayerSummary member, PlayerSummary? own) =>
            TeamCornerLocation.TeamPlayerRow(member, own, player, GameLocation.TeamCorner);
        var self = Render(viewer, viewer);
        self.Should().Contain("123/234").And.Contain(Loc.Get("location.name.TeamCorner"));
        self.Length.Should().BeLessOrEqualTo(79);
        foreach (var row in new[] { Render(Row(), viewer), Render(viewer, null) })
        {
            row.Should().NotContain("123/234").And.NotContain(Loc.Get("location.name.TeamCorner"));
            row.Count(ch => ch == '?').Should().Be(2);
        }
        if (lang == "en") Loc.Get("team.total_members", 2, 1, 1).Should().Be("Members: 2 (players: 1, NPCs: 1)");
    }

    [Theory]
    [InlineData("en", "Account Summary")]
    [InlineData("hu", "Számlaösszesítő")]
    [InlineData("es", "Resumen de cuenta")]
    [InlineData("fr", "Résumé du compte")]
    [InlineData("it", "Riepilogo conto")]
    [InlineData("zh", "账户概要")]
    public async Task Bank_TheAKeyNamesTheSummaryItOpens(string lang, string expected)
    {
        GameConfig.Language = lang;
        var bank = new BankLocation();
        Bind(bank);
        typeof(BankLocation).GetMethod("DisplayLocationSR", Private)!.Invoke(bank, null);
        Text().Should().Contain(expected);
        output.SetLength(0);
        typeof(BankLocation).GetMethod("DisplayBankMenu", Private)!.Invoke(bank, null);
        Text().Replace("[A]", lang == "en" ? "A" : "").Should().Contain(expected);
        await (Task)typeof(BankLocation).GetMethod("ShowAccountHistory", Private)!.Invoke(bank, null)!;
        Text().Should().Contain(Loc.Get("bank.account_summary")).And.Contain(player.BankGold.ToString("N0"));
    }
}
