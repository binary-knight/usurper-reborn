using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: one way to work out the healing tax, the bill's. Healing is taxed at 15 percent at most: what the Healer shows
/// as tax and total is what is paid, and the crown and the city get what the buyer paid and no more. Bleeding ends with a
/// full heal and with a night at the inn.
/// </summary>
[Collection("SharedGameSingletons")]
public class HealerTax1324Tests : IDisposable
{
    private readonly King? _kingBefore = CastleLocation.GetCurrentKing();
    private readonly List<NPC> _rosterBefore = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly FactionSaveData _factionsBefore = FactionSystem.Instance.Serialize();
    private readonly string _langBefore = GameConfig.Language;
    private readonly bool _pacingBefore = Pacing.Disabled;
    private readonly NPC _boss;

    public HealerTax1324Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        FactionSystem.Instance.Reset();
        _boss = Wearer("npc_boss", "City Boss");
        _boss.Team = "Rulers";
        _boss.CTurf = true;
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        NPCSpawnSystem.Instance.ActiveNPCs.Add(_boss);
        CityControlSystem.Instance.GetCityControlLeader().Name.Should().Be(_boss.Name, "the city's share has somebody to go to");
    }

    public void Dispose()
    {
        CastleLocation.SetKing(_kingBefore!);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        NPCSpawnSystem.Instance.ActiveNPCs.AddRange(_rosterBefore);
        FactionSystem.Instance.Reset();
        FactionSystem.Instance.Deserialize(_factionsBefore);
        GameConfig.Language = _langBefore;
        Pacing.Disabled = _pacingBefore;
    }

    private static King Taxing(int crown, int city)
    {
        var king = King.CreateNewKing("Tax Ruler", CharacterAI.Human, CharacterSex.Male);
        king.KingTaxPercent = crown;
        king.CityTaxPercent = city;
        CastleLocation.SetKing(king);
        return king;
    }

    private static Character Patient()
    {
        var hero = Hero();
        hero.HP = hero.MaxHP - 500;
        hero.Mental = 50;
        hero.Healing = hero.ManaPotions = 0;
        hero.Antidotes = 0;
        return hero;
    }

    private static long Cure(int baseCost) => (long)(baseCost * (1 + Math.Pow(30, 0.6)));

    /// <summary>The way of each service: its method, the answers, and its price before tax.</summary>
    private static (BaseLocation place, string method, string[] lines, long price) Service(string name, Character hero)
    {
        var healer = new HealerLocation();
        long potion = GameConfig.GetHealingPotionCost(hero.Level), mana = GameConfig.GetManaPotionCost(hero.Level);
        switch (name)
        {
            case "heal_hp": return (healer, "HealHP", new[] { "100" }, 200);
            case "full_heal": return (healer, "FullHeal", new[] { "Y" }, 1000);
            case "potions": return (healer, "BuyPotions", new[] { "7", "Y" }, 7 * potion);
            case "mana": return (healer, "BuyManaPotions", new[] { "7", "Y" }, 7 * mana);
            case "antidotes": return (healer, "BuyAntidotes", new[] { "3", "Y" }, 225);
            case "poison": hero.Poison = hero.PoisonTurns = 5; return (healer, "CurePoison", new[] { "Y" }, Cure(200));
            case "disease_one": hero.Blind = true; return (healer, "CureDisease", new[] { "B", "Y" }, Cure(1500));
            case "disease_all": hero.Blind = hero.Plague = true; return (healer, "CureDisease", new[] { "C", "Y" }, Cure(1500) + Cure(2000));
            case "decurse": hero.RHand = 1; hero.WeaponCursed = true; return (healer, "RemoveCursedItem", new[] { "Y" }, Cure(500));
            case "rehab": hero.Addict = 30; return (healer, "CureAddiction", new[] { "Y" }, GameConfig.RehabBaseCost + 30 * GameConfig.RehabPerAddictionCost);
            case "therapy": return (healer, "TalkTherapy", new[] { "Y" }, MentalSystem.TherapyCost(hero));
            case "willow": return (healer, "BuyWillowDraught", new[] { "Y" }, MentalSystem.WillowDraughtPrice(hero.Level));
            case "stall": return (new SettlementLocation(), "UseMarketService", new[] { "1", "", "0" }, potion);
            default: throw new ArgumentException(name);
        }
    }

    public static IEnumerable<object[]> Services =>
        from s in new[] { "heal_hp", "full_heal", "potions", "mana", "antidotes", "poison", "disease_one", "disease_all", "decurse", "rehab", "therapy", "willow", "stall" }
        from rate in new[] { (5, 2), (20, 10), (3, 0) }
        select new object[] { s, rate.Item1, rate.Item2 };

    /// <summary>5 and 2 percent lie under the cap and were right before; 20 and 10 lie over it.</summary>
    [Theory]
    [MemberData(nameof(Services))]
    public async Task TheCrownAndTheCity_GetWhatTheBuyerPaid_AndTheScreenSaysTheSame(string service, int crown, int city)
    {
        var king = Taxing(crown, city);
        var hero = Patient();
        var (place, method, lines, price) = Service(service, hero);
        var s = At(place, hero, lines);
        long gold = hero.Gold;
        _boss.BankGold = 0;
        await Call(place, method);
        long paid = gold - hero.Gold;
        paid.Should().BeGreaterThan(price, "the tax is charged");
        (paid - price).Should().BeLessThanOrEqualTo(Math.Max(2, price * 15 / 100));
        (king.DailyTaxRevenue + king.DailyCityTaxRevenue).Should().Be(paid - price, "what is handed on is the tax the buyer paid");
        _boss.BankGold.Should().Be(king.DailyCityTaxRevenue);
        if (service != "stall")   // the stall names the taxed price of one piece and shows no parts
            s.Text.Should().Contain($"  {Loc.Get("city.total")}: {paid:N0} ", "the total shown is the total paid");
    }

    /// <summary>
    /// A guard, green before 1.3.24 too: where the total of an order is not the price of one times the count, the total
    /// stands on the screen and is asked about before anything is paid.
    /// </summary>
    [Theory]
    [InlineData("N", false)] [InlineData("Y", true)]
    public async Task AnOrdersTotal_IsShownAndAskedAbout_BeforeThePayment(string answer, bool pays)
    {
        Taxing(5, 2);
        var hero = Patient();
        var healer = new HealerLocation();
        var s = At(healer, hero, "3", answer);
        long gold = hero.Gold;
        await Call(healer, "BuyAntidotes");
        s.Text.Should().Contain(Loc.Get("healer.antidote_price", 79)).And.Contain(Loc.Get("healer.cost_line", "240"));
        (gold - hero.Gold).Should().Be(pays ? 240 : 0);
        hero.Antidotes.Should().Be(pays ? 3 : 0);
    }

    // ---------- bleeding ----------

    private static Character Bleeding()
    {
        var hero = Patient();
        hero.ApplyStatus(StatusEffect.Bleeding, 2);
        hero.ApplyStatus(StatusEffect.Blessed, 5);
        hero.ApplyStatus(StatusEffect.Poisoned, 3);
        return hero;
    }

    private static string NoLonger(Character hero) => Loc.Get("status.end_bleeding", hero.DisplayName);

    private static void OnlyTheBleedingEnded(Character hero)
    {
        hero.HasStatus(StatusEffect.Bleeding).Should().BeFalse();
        hero.HasStatus(StatusEffect.Blessed).Should().BeTrue("a blessing is no wound");
        hero.HasStatus(StatusEffect.Poisoned).Should().BeTrue("poison has its own cure and price");
    }

    [Fact]
    public async Task AFullHeal_StopsTheBleeding()
    {
        Taxing(5, 2);
        var hero = Bleeding();
        var healer = new HealerLocation();
        var s = At(healer, hero, "Y");
        await Call(healer, "FullHeal");
        hero.HP.Should().Be(hero.MaxHP);
        OnlyTheBleedingEnded(hero);
        s.Text.Should().Contain(NoLonger(hero));
    }

    [Fact]
    public async Task AFullHeal_RefusedOrWithoutAWound_SaysNothingOfBleeding()
    {
        Taxing(5, 2);
        var hero = Bleeding();
        var healer = new HealerLocation();
        var s = At(healer, hero, "N");
        await Call(healer, "FullHeal");
        hero.HasStatus(StatusEffect.Bleeding).Should().BeTrue("nothing was bought");
        s.Text.Should().NotContain(NoLonger(hero));

        var sound = Patient();
        s = At(healer, sound, "Y");
        await Call(healer, "FullHeal");
        s.Text.Should().Contain(Loc.Get("healer.completely_healed")).And.NotContain(NoLonger(sound));
    }

    [Fact]
    public async Task SomeHitPoints_DoNotStopTheBleeding()
    {
        Taxing(5, 2);
        var hero = Bleeding();
        var healer = new HealerLocation();
        At(healer, hero, "100");
        await Call(healer, "HealHP");
        hero.HasStatus(StatusEffect.Bleeding).Should().BeTrue();
    }

    /// <summary>
    /// The rented room, online, on a scratch database. The single player's night (SleepAtInn) runs the world until the
    /// morning and is walked by the test after this one up to the moment the hero drifts off.
    /// </summary>
    [Theory]
    [InlineData("Y", false)] [InlineData("N", true)]
    public async Task ARentedRoom_StopsTheBleeding(string answer, bool bleedsOn)
    {
        await TeamCornerRig.Online(async (_, _) =>
        {
            var hero = Bleeding();
            var inn = new InnLocation();
            var s = At(inn, hero, "D", answer);
            try { await Call(inn, "RentRoom"); }
            catch (LocationExitException) when (!bleedsOn) { }
            hero.HasStatus(StatusEffect.Bleeding).Should().Be(bleedsOn);
            if (bleedsOn) s.Text.Should().NotContain(NoLonger(hero));
            else
            {
                OnlyTheBleedingEnded(hero);
                s.Text.Should().Contain(NoLonger(hero));
            }
        });
    }

    private sealed class DriftedOff : Exception { }

    /// <summary>The words of drifting off come after the healing and before the world runs on; the output stops the night there.</summary>
    private sealed class UntilDriftingOff : MemoryStream
    {
        private readonly string _words = Loc.Get("inn.sleep_drift_off");
        public override void Write(byte[] buffer, int offset, int count) { base.Write(buffer, offset, count); Check(); }
        public override void Write(ReadOnlySpan<byte> buffer) { base.Write(buffer); Check(); }
        public string Text => System.Text.Encoding.UTF8.GetString(ToArray());
        private bool _done;
        private void Check() { if (!_done && Text.Contains(_words)) { _done = true; throw new DriftedOff(); } }
    }

    [Fact]
    public async Task TheSinglePlayersNightAtTheInn_StopsTheBleeding()
    {
        DoorMode.IsOnlineMode.Should().BeFalse();
        var hero = Bleeding();
        hero.GameTimeMinutes = 23 * 60;
        var inn = new InnLocation();
        At(inn, hero);
        var output = new UntilDriftingOff();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 20)), output);
        typeof(BaseLocation).GetField("terminal", PI)!.SetValue(inn, term);
        string end = "the night went on";
        try { await Call(inn, "SleepAtInn"); }
        catch (DriftedOff) { end = "drifted off"; }
        end.Should().Be("drifted off", "the test ends before the world runs on");
        OnlyTheBleedingEnded(hero);
        output.Text.Should().Contain(NoLonger(hero));
    }
}
