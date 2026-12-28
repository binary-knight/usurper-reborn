using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the letter a screen shows beside a word does what the word says, in all six languages. Each test takes
/// the letter from the text on the screen and types it. The screens are entered by their own methods, not from Main
/// Street. The other lines of the same kind are held by MenuLetters1324Tests, from the files.
/// </summary>
[Collection("SharedGameSingletons")]
public class MenuScreens1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly string _language = GameConfig.Language;
    private readonly bool _reader = GameConfig.ScreenReaderMode, _pacing = Pacing.Disabled;
    private readonly King _king = CastleLocation.GetCurrentKing();

    public MenuScreens1324Tests()
    {
        GameConfig.ScreenReaderMode = false;
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        GameConfig.Language = _language;
        GameConfig.ScreenReaderMode = _reader;
        Pacing.Disabled = _pacing;
        CastleLocation.SetKing(_king);
    }

    private readonly MemoryStream _output = new();

    private TerminalEmulator Terminal(params string[] lines) =>
        new(new LineStream(lines.Concat(Enumerable.Repeat("", 12))), _output);

    private string Text(TerminalEmulator term)
    {
        term.StreamWriterInternal?.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(_output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    private static T At<T>(T location, TerminalEmulator term, Character hero) where T : BaseLocation
    {
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(location, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(location, hero);
        return location;
    }

    private static Task Run(object target, string method, params object?[] args) =>
        (Task)target.GetType().GetMethod(method, F)!.Invoke(target, args)!;

    private static Character Hero() => new()
    {
        Name1 = "tester", Name2 = "Tester", Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 20,
        HP = 900, MaxHP = 900, BaseMaxHP = 900, Mental = 100, AI = CharacterAI.Human, Gold = 5_000_000, BankGold = 1234,
    };

    /// <summary>The n-th key the text shows in brackets.</summary>
    private static string Letter(string text, int n) =>
        Regex.Matches(text, @"[\[(（](\p{L})[\])）]")[n].Groups[1].Value;

    /// <summary>The words of a text before its first value.</summary>
    private static string Head(string key) => Loc.Get(key).Split('{')[0];

    private static int Times(string text, string part) => Regex.Matches(text, Regex.Escape(part)).Count;

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task HiddenTavern_TheLastLetterOfTheShortMenu_Leaves(string lang)
    {
        GameConfig.Language = lang;
        string menu = Loc.Get("encounter.tavern.shortcut_menu");
        // an unknown key first: only then the short menu is drawn; the L at the end closes a visit that did not end
        var term = Terminal("X", Letter(menu, 4), "L");
        await (Task)typeof(RareEncounters).GetMethod("HiddenTavernEncounter", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { term, Hero(), 10 })!;
        string text = Text(term);
        Times(text, menu).Should().Be(1, "the shown letter ends the visit, so the menu is not drawn again");
        text.Should().Contain(Loc.Get("encounter.tavern.leave_msg"));
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task SkullAndBones_TheFirstLetter_DrawsATile(string lang)
    {
        GameConfig.Language = lang;
        string row = Loc.Get("inn.sb_hit") + Loc.Get("inn.sb_or") + Loc.Get("inn.sb_stand") + "? ";
        for (int hand = 0; hand < 200; hand++)
        {
            _output.SetLength(0);
            var term = Terminal("10", Letter(row, 0), "S");
            await Run(At(new InnLocation(), term, Hero()), "PlaySkullAndBones");
            string text = Text(term);
            if (!text.Contains(row)) continue;   // 21 with the first two tiles: nothing is asked
            text.Should().Contain(Head("inn.sb_drew"), $"\"{row}\"");
            return;
        }
        Assert.Fail("no hand of 200 asked for a tile");
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task RoyalCourt_TheThirdLetter_AsksWhomToBribe(string lang)
    {
        GameConfig.Language = lang;
        var king = King.CreateNewKing("Tester", CharacterAI.Human, CharacterSex.Male);
        king.CourtMembers.Clear();
        king.CourtMembers.Add(new CourtMember { Name = "Member", Role = "Marshal", Faction = CourtFaction.Loyalists, LoyaltyToKing = 50, Influence = 50 });
        CastleLocation.SetKing(king);
        var hero = Hero();
        hero.King = true;
        var term = Terminal(Letter(Loc.Get("castle.court_menu_visual"), 2), "0", "Q");
        await Run(At(new CastleLocation(), term, hero), "ViewCourtPolitics");
        Text(term).Should().Contain(Loc.Get("castle.bribe_which"));
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task PrisonWalk_TheFirstLetterListsThePrisoners_AndTheLastLeaves(string lang)
    {
        GameConfig.Language = lang;
        string first = Letter(Loc.Get("prison_walk.menu_prisoners"), 0), last = Letter(Loc.Get("prison_walk.menu_return"), 0);
        var term = Terminal(first, last, "R", "R", "R");
        await new PrisonWalkLocation(GameEngine.Instance, term).EnterLocation(Hero());
        string text = Text(term);
        text.Should().Contain(Loc.Get("prison_walk.current_prisoners"));
        Times(text, Loc.Get("prison_walk.menu_return")).Should().Be(2, "once on entering, once after the list, and not after leaving");
        text.Should().Contain(Loc.Get("prison_walk.leave"));
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task Church_TheLetterBesideSmallpox_OffersThatCure(string lang)
    {
        GameConfig.Language = lang;
        var hero = Hero();
        hero.Smallpox = true;
        var term = Terminal(Letter(Loc.Get("church.heal_prompt"), 3), "N");
        await Run(At(new ChurchLocation(), term, hero), "ProcessHealingServices");
        Text(term).Should().Contain(Loc.Get("church.service_smallpox")).And.Contain(Loc.Get("church.heal_cancelled"));
        hero.Smallpox.Should().BeTrue("the offer was declined");
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task Pantheon_TheFirstLetterUnderAList_TurnsThePage(string lang)
    {
        GameConfig.Language = lang;
        var npcs = Enumerable.Range(1, 16).Select(i => new NPC { Name1 = $"Npc{i}", Name2 = $"Npc{i}", Level = i }).ToList();
        var term = Terminal(Letter(Loc.Get("pantheon.page_format"), 0));
        await Run(At(new PantheonLocation(), term, Hero()), "PickNPC", npcs, "List", "white", "?", null);
        Text(term).Should().Contain(Loc.Get("pantheon.page_format", 2, 2, 16)).And.Contain("Npc16");
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task ARing_TheLetterBesideTheRightFinger_PutsItThere_AndEachRowShowsOneLetter(string lang)
    {
        GameConfig.Language = lang;
        var hero = Hero();
        hero.Inventory.Add(new Item { Name = "Plain Band", Type = ObjType.Fingers, Value = 100, IsIdentified = true });
        // the letter comes from the right finger's own text
        string right = Loc.Get("inventory.right_finger"), left = Loc.Get("inventory.left_finger");
        string letter = Regex.IsMatch(right, @"\(\p{L}\)") ? Letter(right, 0) : "R";
        var term = Terminal(letter, "Y", "Y");
        await Run(new InventorySystem(term, hero), "EquipFromBackpack", 0, null);
        foreach (string finger in new[] { left, right })
        {
            string row = Text(term).Split('\n').First(r => r.Contains(finger.Trim()));
            Regex.Matches(row, @"\(\p{L}\)").Count.Should().Be(1, $"\"{row}\"");
        }
        hero.GetEquipment(EquipmentSlot.RFinger).Should().NotBeNull();
        hero.GetEquipment(EquipmentSlot.LFinger).Should().BeNull();
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void Bank_TheRobberyRow_ShowsItsLetterAndAWholeWord(string lang)
    {
        GameConfig.Language = lang;
        var term = Terminal();
        typeof(BankLocation).GetMethod("DisplayBankMenu", F)!.Invoke(At(new BankLocation(), term, Hero()), null);
        string row = Text(term).Split('\n').Single(r => r.Contains("[O]"));
        row.Should().EndWith("[O] " + Loc.Get("bank.menu_robbery").Trim()).And.NotContain("r[O]").And.Contain("[G]").And.Contain("[X]");
        TextWidth.Width(row).Should().BeLessOrEqualTo(79, row);
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task HealthAndGold_ShowOneColonBehindALabel(string lang)
    {
        GameConfig.Language = lang;
        var hero = Hero();
        var term = Terminal();
        var inn = At(new InnLocation(), term, hero);
        await Run(inn, "ShowHealthStatus");
        await Run(inn, "ShowGoldStatus");
        string text = Text(term);
        foreach (var (key, value) in new[]
                 {
                     ("base.fatigue_label", Loc.Get("status.fatigue_rested") + " (0/100)"), ("base.fame_label", Loc.Get("base.fame_nobody") + " (0)"),
                     ("base.gold_on_hand", $"{hero.Gold:N0}"), ("base.bank_balance", $"{hero.BankGold:N0}"), ("base.total_wealth", $"{hero.Gold + hero.BankGold:N0}"),
                 })
            text.Split('\n').Should().Contain($"  {Loc.Get(key).Trim()} {value}", key);
        Regex.IsMatch(text, "[:：][ \u3000]*[:：]").Should().BeFalse();
    }
}
