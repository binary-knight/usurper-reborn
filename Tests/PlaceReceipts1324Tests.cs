using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Locations;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the roadside shrine and the traveler's food in the wilds tell what was really restored, and a champion of
/// the Tournament of Honor leaves the kind of thing its name says: a blade, a pendant, a mask.
/// </summary>
[Collection("SharedGameSingletons")]
public class PlaceReceipts1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly bool _pacing = Pacing.Disabled, _sr = GameConfig.ScreenReaderMode;
    private readonly string _lang = GameConfig.Language;
    private readonly SessionContext? _ctx = SessionContext.Current;
    private readonly SessionContext _session = new() { Username = "receipts", Language = "en" };
    private readonly MemoryStream _out = new();

    public PlaceReceipts1324Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        GameConfig.ScreenReaderMode = false;
        _session.InitializeSystems();
        SessionContext.Current = _session;
    }

    public void Dispose()
    {
        _session.Dispose();
        SessionContext.Current = _ctx;
        Pacing.Disabled = _pacing;
        GameConfig.ScreenReaderMode = _sr;
        GameConfig.Language = _lang;
    }

    private async Task<string> Visit(BaseLocation place, string method, Character hero, string[] lines, params object[] args)
    {
        _out.SetLength(0);
        var term = new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 60))), _out);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(place, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(place, hero);
        await (Task)place.GetType().GetMethod(method, F)!.Invoke(place, args)!;
        return Regex.Replace(Encoding.UTF8.GetString(_out.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    /// <summary>The meeting again and again until its healing comes up (3 in 10 a visit, so 200 visits always hold one).</summary>
    private async Task<(string Text, long Hp, long Mana)> UntilHealed(string method, string key, string sign, long hp, long mana)
    {
        for (int i = 0; i < 200; i++)
        {
            var hero = new Character
            {
                Name1 = "Receipts", Name2 = "Receipts", Class = CharacterClass.Magician, Race = CharacterRace.Human, Level = 10,
                HP = hp, MaxHP = 1000, BaseMaxHP = 1000, Mana = mana, MaxMana = 800, BaseMaxMana = 800, Mental = 100,
            };
            string text = await Visit(new WildernessLocation(), method, hero, new[] { key }, WildernessData.Regions[0]);
            if (Regex.IsMatch(text, sign)) return (text, hero.HP, hero.Mana);
        }
        throw new InvalidOperationException("no healing in 200 visits");
    }

    private Task<(string Text, long Hp, long Mana)> Shrine(long hp, long mana) =>
        UntilHealed("ShrineEncounter", "P", Regex.Escape(Loc.Get("wilderness.shrine_warm_light")), hp, mana);

    [Theory]
    [InlineData(1000, 800, null, null)]
    [InlineData(990, 800, "+10 HP", null)]
    [InlineData(1000, 795, null, "+5 Mana")]
    [InlineData(100, 100, "+250 HP", "+200 Mana")]
    public async Task TheShrine_TellsWhatItRestored(long hp, long mana, string? hpRow, string? manaRow)
    {
        var (text, hpAfter, manaAfter) = await Shrine(hp, mana);
        hpAfter.Should().Be(hpRow == null ? 1000 : Math.Min(1000, hp + 250));
        manaAfter.Should().Be(manaRow == null ? 800 : Math.Min(800, mana + 200));
        var rows = text.Split('\n').Select(r => r.Trim()).ToList();
        rows.Where(r => Regex.IsMatch(r, "^\\+\\d+ HP$")).Should().Equal(hpRow == null ? Array.Empty<string>() : new[] { hpRow });
        rows.Where(r => Regex.IsMatch(r, "^\\+\\d+ Mana$")).Should().Equal(manaRow == null ? Array.Empty<string>() : new[] { manaRow });
        rows.Contains(Loc.Get("settlement.already_full_hp")).Should().Be(hpRow == null && manaRow == null, "a visit that restores nothing says so");
    }

    [Theory]
    [InlineData(1000, 0)]
    [InlineData(997, 3)]
    [InlineData(100, 125)]
    public async Task TheTravelersFood_TellsWhatItRestored(long hp, long restored)
    {
        string full = Loc.Get("wilderness.already_healthy");
        string food = Regex.Escape(Loc.Get("wilderness.traveler_shares_food", "@@", "##")).Replace("@@", ".+").Replace("\\#\\#", "(\\d+)").Replace("##", "(\\d+)");
        var (text, hpAfter, _) = await UntilHealed("TravelerEncounter", "T", food + "|" + Regex.Escape(full), hp, 800);
        hpAfter.Should().Be(hp + restored);
        if (restored == 0) text.Should().Contain(full).And.NotMatchRegex(food);
        else Regex.Match(text, food).Groups[1].Value.Should().Be(restored.ToString());
    }

    // ---------------------------------------------------------------- the Sanctum's champions

    [Fact]
    public async Task EachChampionsPrize_IsTheThingItsNameSays()
    {
        for (int run = 0; run < 5; run++)
        {
            var hero = new Character
            {
                Name1 = "Receipts", Name2 = "Receipts", ID = "receipts1324", AI = CharacterAI.Human, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
                Level = 40, HP = 50_000_000, MaxHP = 50_000_000, BaseMaxHP = 50_000_000, Strength = 5_000_000, BaseStrength = 5_000_000,
                Defence = 5_000_000, BaseDefence = 5_000_000, Dexterity = 900, BaseDexterity = 900, Agility = 900, BaseAgility = 900,
                Constitution = 900, BaseConstitution = 900, Stamina = 900, BaseStamina = 900, Mental = 100, Gold = 10_000_000, PFights = 5,
                CombatSpeed = CombatSpeed.Instant, AutoHeal = false,
            };
            hero.Healing = hero.MaxPotions; hero.ManaPotions = hero.MaxManaPotions;   // so no monk comes to sell potions after a fight
            string text = await Visit(new SanctumLocation(), "StartHonorTournament", hero, new[] { "Y" }.Concat(Enumerable.Repeat(new[] { "A", "", "P" }, 300).SelectMany(x => x)).ToArray());
            text.Should().Contain(Loc.Get("tournament.full_clear_intro"));
            var champions = HonorTournamentData.Champions;
            Item Prize(int i) => hero.Inventory.Single(x => x.Name == champions[i].Drop.ItemName);
            Prize(0).Type.Should().Be(ObjType.Weapon, champions[0].Drop.ItemName);
            Prize(1).Type.Should().Be(ObjType.Neck, champions[1].Drop.ItemName);
            Prize(2).Type.Should().Be(ObjType.Face, champions[2].Drop.ItemName);
            foreach (int i in new[] { 0, 1, 2 }) (Prize(i).Attack + Prize(i).Armor + Prize(i).Value).Should().BeGreaterThan(0);
        }
    }
}
