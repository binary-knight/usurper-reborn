using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24, the Magic Shop's money: a love spell that would change nothing takes no gold and no mana and does not say it
/// worked; the crown and the city get no tax from an enchantment, which is charged without one.
/// </summary>
[Collection("SharedGameSingletons")]
public class MagicMoney1324Tests : IDisposable
{
    private const string Fondness = "1", Attraction = "2", Desire = "3", Binding = "4";

    private readonly King? _kingBefore = CastleLocation.GetCurrentKing();
    private readonly List<NPC> _rosterBefore = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly HashSet<object> _relationsBefore = KeysOf("_instanceRelationships"), _gainsBefore = KeysOf("_instanceDailyGains");
    private readonly string _langBefore = GameConfig.Language;
    private readonly bool _pacingBefore = Pacing.Disabled;
    private readonly HashSet<string> _boundBefore;
    private readonly King _king;
    private readonly NPC _npc;

    private static IDictionary Table(string field) =>
        (IDictionary)typeof(RelationshipSystem).GetField(field, PI)!.GetValue(RelationshipSystem.Instance)!;
    private static HashSet<object> KeysOf(string field) => Table(field).Keys.Cast<object>().ToHashSet();
    private static HashSet<string> Bound => (HashSet<string>)typeof(MagicShopLocation).GetField("_bindingOfSoulsUsedToday", PS)!.GetValue(null)!;

    public MagicMoney1324Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        _boundBefore = Bound.ToHashSet();
        _king = King.CreateNewKing("Tax Ruler", CharacterAI.Human, CharacterSex.Male);
        _king.KingTaxPercent = 5;
        _king.CityTaxPercent = 2;
        CastleLocation.SetKing(_king);
        _npc = Wearer("npc_loved", "Loved 1324");
        _npc.BirthDate = DateTime.Now.AddHours(-30 * GameConfig.NpcLifecycleHoursPerYear);
        _npc.Team = "Rulers";
        _npc.CTurf = true;
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        NPCSpawnSystem.Instance.ActiveNPCs.Add(_npc);
    }

    public void Dispose()
    {
        CastleLocation.SetKing(_kingBefore!);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        NPCSpawnSystem.Instance.ActiveNPCs.AddRange(_rosterBefore);
        foreach (var k in KeysOf("_instanceRelationships").Where(k => !_relationsBefore.Contains(k))) Table("_instanceRelationships").Remove(k);
        foreach (var k in KeysOf("_instanceDailyGains").Where(k => !_gainsBefore.Contains(k))) Table("_instanceDailyGains").Remove(k);
        Bound.Clear();
        Bound.UnionWith(_boundBefore);
        GameConfig.Language = _langBefore;
        Pacing.Disabled = _pacingBefore;
    }

    private Character Lover(int relation, int gainedToday)
    {
        var hero = Hero();
        hero.Name1 = hero.Name2 = "Lover1324";
        hero.Level = 40;
        hero.MaxMana = hero.Mana = 500;
        if (gainedToday > 0) RelationshipSystem.UpdateRelationship(hero, _npc, 1, gainedToday);
        var record = RelationshipSystem.GetOrCreateRelationship(hero, _npc);
        record.Relation1 = record.Relation2 = relation;
        RelationshipSystem.GetRelationshipLevel(hero, _npc).Should().Be(relation);
        return hero;
    }

    private static async Task<string> Cast(Character hero, string spell)
    {
        var shop = new MagicShopLocation();
        var s = At(shop, hero, spell, "1", "Y");
        await Call(shop, "CastLoveSpell", hero);
        return s.Text;
    }

    private string Improved => Loc.Get("magic_shop.love_improved", _npc.Name1);

    /// <summary>The day's gain is used up, or the feeling is as high as this spell reaches.</summary>
    [Theory]
    [InlineData(Fondness, GameConfig.RelationNormal, 2)]
    [InlineData(Attraction, GameConfig.RelationNormal, 2)]
    [InlineData(Desire, GameConfig.RelationRespect, 2)]
    [InlineData(Attraction, GameConfig.RelationFriendship, 0)]
    [InlineData(Desire, GameConfig.RelationPassion, 0)]
    public async Task ALoveSpell_ThatWouldChangeNothing_TakesNothing_AndDoesNotSayItWorked(string spell, int relation, int gainedToday)
    {
        foreach (var lang in new[] { "en", "hu" })
        {
            GameConfig.Language = lang;
            var hero = Lover(relation, lang == "en" ? gainedToday : 0);
            hero.SmugglersCachePurchases = 2;
            var before = (hero.Gold, hero.Mana, hero.SmugglersCachePurchases, hero.Statistics.TotalLoveSpellsCast, _npc.BankGold);
            string text = await Cast(hero, spell);
            RelationshipSystem.GetRelationshipLevel(hero, _npc).Should().Be(relation);
            (hero.Gold, hero.Mana, hero.SmugglersCachePurchases, hero.Statistics.TotalLoveSpellsCast, _npc.BankGold).Should().Be(before, lang);
            _king.DailyTaxRevenue.Should().Be(0);
            Squash(text).Should().Contain(Loc.Get("magic_shop.love_dissipates")).And.NotContain(Squash(Improved));
            // the rows of the refusal; above them the script's unechoed answers join two rows into one
            var rows = text.Split('\n').SkipWhile(r => !r.Contains(Loc.Get("magic_shop.love_whisper", "").Trim().Split(' ')[0])).ToList();
            rows.Should().HaveCountGreaterThan(1).And.OnlyContain(r => r.Length <= 79);
        }
    }

    /// <summary>What the preview names is what the feeling becomes, also when only one of the spell's steps is left today.</summary>
    [Theory]
    [InlineData(Fondness, GameConfig.RelationNormal, 0, GameConfig.RelationRespect)]
    [InlineData(Attraction, GameConfig.RelationNormal, 0, GameConfig.RelationTrust)]
    [InlineData(Attraction, GameConfig.RelationNormal, 1, GameConfig.RelationRespect)]
    [InlineData(Desire, GameConfig.RelationTrust, 0, GameConfig.RelationFriendship)]
    [InlineData(Binding, GameConfig.RelationNormal, 2, GameConfig.RelationTrust)]
    [InlineData(Binding, GameConfig.RelationFriendship, 2, GameConfig.RelationLove)]
    public async Task ALoveSpell_ThatWorks_IsPaid_AndEndsWhereThePreviewSaid(string spell, int relation, int gainedToday, int after)
    {
        var hero = Lover(relation, gainedToday);
        var (gold, mana) = (hero.Gold, hero.Mana);
        string text = await Cast(hero, spell);
        RelationshipSystem.GetRelationshipLevel(hero, _npc).Should().Be(after);
        hero.Gold.Should().BeLessThan(gold);
        hero.Mana.Should().BeLessThan(mana);
        hero.Statistics.TotalLoveSpellsCast.Should().Be(1);
        Squash(text).Should().Contain(Squash(Improved));
        var ends = Regex.Matches(text, @"--> (.+)").Select(m => m.Groups[1].Value.Replace($" ({Loc.Get("magic_shop.estimated")})", "").Trim()).ToList();
        ends.Should().HaveCount(2, "the preview and the outcome");
        ends[0].Should().Be(ends[1]);
    }

    [Fact]
    public async Task AnEnchantment_IsChargedWithoutTax_SoNobodyGetsOne()
    {
        var hero = Hero(gold: 9_000_000_000);
        hero.Level = 100;
        hero.EquipItem(Piece("Plain Cap", EquipmentSlot.Head), EquipmentSlot.Head, out var m).Should().BeTrue(m);
        long gold = hero.Gold, bank = _npc.BankGold;
        var shop = new MagicShopLocation();
        At(shop, hero, "1", "1", "4", "Y");
        await Call(shop, "EnchantEquipment", hero);
        hero.GetEquipment(EquipmentSlot.Head)!.GetEnchantmentCount().Should().Be(1);
        hero.Gold.Should().BeLessThan(gold);
        (_king.DailyTaxRevenue, _king.DailyCityTaxRevenue, _npc.BankGold - bank).Should().Be((0L, 0L, 0L), "the buyer paid no tax");
    }

    /// <summary>The shop's other sales are charged with tax, and that tax still reaches the crown and the city.</summary>
    [Fact]
    public async Task AHealingPotion_IsChargedWithTax_AndTheTaxIsHandedOn()
    {
        var hero = Hero();
        hero.Healing = 0;
        long gold = hero.Gold, bank = _npc.BankGold;
        var shop = new MagicShopLocation();
        var s = At(shop, hero, "5");
        await Call(shop, "BuyHealingPotions", hero);
        hero.Healing.Should().Be(5, s.Text);
        _king.DailyTaxRevenue.Should().BeGreaterThan(0);
        _king.DailyCityTaxRevenue.Should().BeGreaterThan(0).And.Be(_npc.BankGold - bank);
        (gold - hero.Gold).Should().BeGreaterThan(_king.DailyTaxRevenue + _king.DailyCityTaxRevenue);
    }
}
