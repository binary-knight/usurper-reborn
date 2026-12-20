using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed partial class AppliedReceipts1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly List<(FieldInfo Field, object? Previous)> systems = new();
    private readonly CompanionSystem companions;
    private readonly bool pacing = Pacing.Disabled;
    private readonly string language = GameConfig.Language;
    private readonly DifficultyMode difficulty = DifficultySystem.CurrentDifficulty;
    private readonly MemoryStream output = new();
    private readonly Character hero = new() { Name1 = "Hero", Name2 = "Hero", HP = 600, MaxHP = 600, Level = 20,
        Mental = 0, Gold = 2000, ChivNr = 3, Class = CharacterClass.Warrior, CombatSpeed = CombatSpeed.Instant };
    private TerminalEmulator terminal = null!;

    public AppliedReceipts1318Tests()
    {
        // Gift purchases can reduce team grievances. Use fresh records for the entire receipt.
        foreach (var type in new[] { typeof(CompanionSystem), typeof(BetrayalSystem), typeof(StoryProgressionSystem),
                     typeof(AlignmentSystem), typeof(FactionSystem), typeof(TownNPCStorySystem), typeof(OceanPhilosophySystem) })
        {
            var field = type.GetField("_fallbackInstance", BindingFlags.Static | BindingFlags.NonPublic)!;
            systems.Add((field, field.GetValue(null)));
            field.SetValue(null, null);
        }
        companions = CompanionSystem.Instance;
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        Screen();
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        GameConfig.Language = language;
        DifficultySystem.CurrentDifficulty = difficulty;
        foreach (var (field, previous) in systems) field.SetValue(null, previous);
        output.Dispose();
    }

    private void Screen(params string[] lines) =>
        terminal = new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 20))), output);

    private string Text()
    {
        terminal.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
    }

    private Task Visit(BaseLocation location, string method, params object[] args)
    {
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(location, terminal);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(location, hero);
        return (Task)location.GetType().GetMethod(method, F)!.Invoke(location, args)!;
    }

    private static string Movement(long chivalry, long darkness, string lang = "en") =>
        Loc.GetIn(lang, "quest.reward_alignment", chivalry.ToString("+0;-0;0"), darkness.ToString("+0;-0;0")).Trim();

    [Theory]
    [InlineData(0, 8)]
    [InlineData(499, 8)]
    [InlineData(500, 6)]
    [InlineData(699, 6)]
    [InlineData(700, 4)]
    [InlineData(849, 4)]
    [InlineData(850, 2)]
    [InlineData(852, 2)]
    [InlineData(949, 2)]
    [InlineData(950, 1)]
    [InlineData(999, 1)]
    [InlineData(1000, 0)]
    public void Discovery_RespectsBothMetersAndThresholds(long before, long gain)
    {
        var apply = typeof(DiscoverySystem).GetMethod("ApplyEffect", F)!;
        foreach (bool good in new[] { true, false })
        {
            hero.Chivalry = good ? before : 2;
            hero.Darkness = good ? 12 : before;
            var effect = new DiscEffect { Type = DiscEffectType.Alignment, A = 8, Good = good };
            apply.Invoke(DiscoverySystem.Instance, new object[] { "test", effect, hero, 16, terminal, new FeatureOutcome(), new List<Character>() });
            Assert.Equal(good ? before + gain : 0, hero.Chivalry);
            Assert.Equal(good ? 8 : before + gain, hero.Darkness);
            Assert.Contains(good ? Movement(gain, -4) : Movement(-2, gain), Text());
        }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(-20)]
    public async Task Moral_UsesActualAlignment(int shift)
    {
        hero.Chivalry = hero.Darkness = 850;
        var choice = new MoralOption { AlignmentShift = shift, IsLight = shift > 0, ResultText = "test" };
        await (Task)typeof(FeatureInteractionSystem).GetMethod("ApplyMoralChoice", F)!
            .Invoke(new FeatureInteractionSystem(), new object[] { hero, choice, terminal, new FeatureOutcome(), 16 })!;
        Assert.Contains(shift > 0 ? Movement(5, -10) : Movement(-10, 5), Text());
    }

    [Theory]
    [InlineData(70, false)]
    [InlineData(85, true)]
    public async Task Lore_UsesActualAlignment(int level, bool good)
    {
        hero.Chivalry = hero.Darkness = 970;
        await (Task)typeof(FeatureInteractionSystem).GetMethod("HandleLoreDiscovery", F)!
            .Invoke(new FeatureInteractionSystem(), new object[] { new RoomFeature("Pool", "Records", FeatureInteraction.Examine),
                hero, level, default(DungeonTheme), terminal, new FeatureOutcome() })!;
        Assert.True(good ? hero.Chivalry > 970 : hero.Darkness > 970);
        Assert.Contains(Movement(hero.Chivalry - 970, hero.Darkness - 970), Text());
    }

    [Theory]
    [InlineData("H")]
    [InlineData("R")]
    public async Task Wounded_ReportsRewardAndPairedLoss(string input)
    {
        Screen(input);
        hero.Healing = 1;
        hero.Chivalry = hero.Darkness = 1000;
        await Visit(new DungeonLocation(), "WoundedManEncounter");
        Assert.Equal(input == "H" ? 0 : 1, hero.Healing);
        Assert.True(hero.Gold >= 2000);
        Assert.True(input == "H" ? hero.Darkness < 1000 : hero.Chivalry < 1000);
        Assert.Contains(Movement(hero.Chivalry - 1000, hero.Darkness - 1000), Text());
    }

    [Theory]
    [InlineData(true, "hu")]
    [InlineData(false, "en")]
    public void Merchant_UsesRecipientsLanguageAndTotals(bool grouped, string lang)
    {
        hero.Chivalry = 3;
        hero.Darkness = 1000;
        DungeonLocation.ReportMerchantAttack(hero, terminal, lang, grouped);
        Assert.Equal(0, hero.Chivalry);
        Assert.Equal(1000, hero.Darkness);
        Assert.Contains(Movement(-3, 0, lang), Text());
        Assert.Contains(Loc.GetIn(lang, "dungeon.merchant_darkness"), Text());
        Assert.DoesNotContain("+10", Text());
        Assert.Equal("en", GameConfig.Language);
    }

    [Fact]
    public async Task Mercy_ReportsActualAlignmentAtTheCap()
    {
        hero.Chivalry = 999;
        hero.Darkness = 45;
        var result = new BossEncounterResult { Success = true, God = OldGodType.Manwe, Outcome = BossOutcome.Spared };
        await Visit(new DungeonLocation(), "HandleGodEncounterResult", result, hero, terminal);
        Assert.Equal(1000, hero.Chivalry);
        Assert.Equal(8, hero.Darkness);
        Assert.Contains(Movement(1, -37), Text());
        Assert.DoesNotContain("+75", Text());
    }

    [Theory]
    [InlineData("1", 1000)]
    [InlineData("2", 1000)]
    [InlineData("3", 1000)]
    [InlineData("3", 999)]
    public async Task Deeds_StillCostGoldAndActionsAtTheCap(string input, int chivalry)
    {
        hero.Chivalry = chivalry;
        hero.Darkness = 11;
        await Visit(new MainStreetLocation(), "ProcessGoodDeed", input);
        Assert.Equal(2, hero.ChivNr);
        Assert.Equal(2000 - (input == "1" ? MainStreetLocation.AlmsCost(hero) : 0), hero.Gold);
        Assert.Equal(1000, hero.Chivalry);
        Assert.Equal(6, hero.Darkness);
        Assert.Contains(Movement(1000 - chivalry, -5), Text());
        Assert.DoesNotContain("You gain chivalry", Text());
    }

    [Theory]
    [InlineData(1000, 172)]
    [InlineData(999, 172)]
    [InlineData(420, 3)]
    [InlineData(1000, 0)]
    public async Task Confession_ReportsAppliedChivalryAndDarkness(int chivalry, int darkness)
    {
        Screen("Y");
        hero.Chivalry = chivalry;
        hero.Darkness = darkness;
        await Visit(new ChurchLocation(), "ProcessConfession");
        if (darkness == 0)
        {
            Assert.Equal(2000, hero.Gold);
            Assert.Contains(Loc.Get("church.confess_pure"), Text());
            return;
        }
        Assert.Equal(2000 - GameConfig.ConfessionBaseCost - darkness * GameConfig.ConfessionCostPerDarkness, hero.Gold);
        Assert.InRange(darkness - hero.Darkness, Math.Min(5, darkness), Math.Min(10, darkness));
        Assert.InRange(hero.Chivalry - chivalry, Math.Min(2, 1000 - chivalry), Math.Min(5, 1000 - chivalry));
        Assert.Contains(Loc.Get("church.confess_darkness_decrease", darkness - hero.Darkness), Text());
        Assert.Contains(chivalry == 1000 ? Loc.Get("church.donate_chivalry_capped") :
            Loc.Get("church.confess_chivalry_increase", hero.Chivalry - chivalry), Text());
    }

    [Theory]
    [InlineData("1", "simple", 50, DifficultyMode.Normal, 99, 1)]
    [InlineData("2", "fine", 200, DifficultyMode.Hard, 55, 6)]
    [InlineData("3", "rare", 500, DifficultyMode.Easy, 55, 22)]
    [InlineData("3", "rare", 500, DifficultyMode.Nightmare, 55, 7)]
    [InlineData("1", "simple", 50, DifficultyMode.Normal, 100, 0)]
    [InlineData("3", "rare", 500, DifficultyMode.Normal, 55, 15)]
    public async Task Gift_QuotesAndReceiptsMatchActualLoyalty(string input, string key, int cost, DifficultyMode mode, int before, int gain)
    {
        Screen(input);
        DifficultySystem.CurrentDifficulty = mode;
        var member = companions.GetCompanion(CompanionId.Mira)!;
        member.IsRecruited = true;
        member.LoyaltyLevel = before;
        await Visit(new InnLocation(), "HandleGiveGift", member);
        Assert.Equal(before + gain, member.LoyaltyLevel);
        Assert.Equal(2000 - cost, hero.Gold);
        Assert.Contains(Loc.Get("inn.gift_" + key, cost, gain), Text());
        Assert.Contains(Loc.Get("inn.gift_smile", member.Name, gain), Text());
        var history = Assert.Single(member.History);
        if (input == "1")
        {
            GameConfig.Language = "hu";
            Assert.Equal(Loc.Get("inn.gift_history", Loc.Get("inn.gift_trinket")), CompanionSystem.HistoryLabel(member, history));
        }
    }

    [Theory]
    [InlineData(49, "1")]
    [InlineData(199, "2")]
    [InlineData(499, "3")]
    [InlineData(500, "0")]
    public async Task Gift_CancelOrShortPaymentLeavesStateAlone(int gold, string input)
    {
        Screen(input);
        hero.Gold = gold;
        var member = companions.GetCompanion(CompanionId.Mira)!;
        member.IsRecruited = true;
        member.LoyaltyLevel = 77;
        await Visit(new InnLocation(), "HandleGiveGift", member);
        Assert.Equal(77, member.LoyaltyLevel);
        Assert.Equal(gold, hero.Gold);
        Assert.Empty(member.History);
    }

    [Theory]
    [InlineData("en", 19)]
    [InlineData("en", 20)]
    [InlineData("hu", 19)]
    [InlineData("hu", 20)]
    public async Task Brawl_QuotesPriceAndRiskBeforeTheDrink(string lang, int gold)
    {
        GameConfig.Language = lang;
        string beforeChoice = "";
        terminal = new TerminalEmulator(new LineStream(new[] { "B", "", "", "" }, i =>
        {
            if (i == 0) beforeChoice = Text();
        }), output);
        hero.Gold = gold;
        var street = new StreetEncounterSystem();
        var result = new EncounterResult();
        await (Task)typeof(StreetEncounterSystem).GetMethod("ProcessBrawlEncounter", F)!
            .Invoke(street, new object[] { hero, result, terminal })!;
        Assert.Contains("[B]" + Loc.Get("street_encounter.brawl.opt_buy_drink", 20), beforeChoice);
        Assert.Equal(gold < 20, beforeChoice.Contains(Loc.Get("street_encounter.brawl.short_warning")));
        Assert.Equal(gold < 20, street.LastFightMonster != null);
        Assert.Equal(gold < 20 ? 19 : 0, hero.Gold);
        Assert.Equal(gold < 20 ? 0 : 20, result.GoldLost);
        Assert.All(beforeChoice.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Quotes_AreLocalizedAndFit(string lang)
    {
        foreach (var key in new[] { "inn.gift_simple", "inn.gift_fine", "inn.gift_rare" })
        {
            string text = Loc.GetIn(lang, key, 500, 22);
            Assert.Contains("500", text);
            Assert.Contains("22", text);
            Assert.True(UIHelper.VisibleLength(text) + 6 <= 79);
        }
        Assert.Contains("20", Loc.GetIn(lang, "street_encounter.brawl.opt_buy_drink", 20));
        Assert.True(UIHelper.VisibleLength(Loc.GetIn(lang, "street_encounter.brawl.short_warning")) <= 79);
        Assert.True(UIHelper.VisibleLength(Loc.GetIn(lang, "church.donate_chivalry_capped")) <= 79);
        Assert.True(UIHelper.VisibleLength(Movement(-1000, 1000, lang)) <= 79);
    }
}

public partial class CA140Carries
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Receipts1318_GodAlignmentPreservesBothSeparateAwards(bool returning)
    {
        FreshProcess();
        var before = Pacing.Disabled;
        try
        {
            Pacing.Disabled = true;
            var hero = RecoveryLeader();
            hero.Chivalry = 970;
            hero.Darkness = 100;
            var output = new MemoryStream();
            var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 40)), output);
            var system = new OldGodBossSystem();
            var result = returning
                ? await system.CompleteSaveQuest(hero, OldGodType.Veloura, term)
                : await (Task<BossEncounterResult>)typeof(OldGodBossSystem).GetMethod("HandleBossSaved", INP)!
                    .Invoke(system, new object[] { hero, UsurperRemake.Data.OldGodsData.GetGodBossData(OldGodType.Manwe), term, false })!;
            Assert.Equal(BossOutcome.Saved, result.Outcome);
            Assert.Equal(980, hero.Chivalry);
            Assert.Equal(50, hero.Darkness);
            if (!returning)
            {
                // Manwe has no return-to-town sequence.
                var room = RecoveryRoom(hero);
                await (Task)typeof(DungeonLocation).GetMethod("HandleGodEncounterResult", INP)!
                    .Invoke(room, new object[] { result, hero, term })!;
                Assert.Equal(995, hero.Chivalry);
                Assert.Equal(0, hero.Darkness);
            }
            term.StreamWriterInternal!.Flush();
            string text = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
            Assert.Contains(Loc.Get("quest.reward_alignment", "+10", "-50").Trim(), text);
            if (!returning) Assert.Contains(Loc.Get("quest.reward_alignment", "+15", "-50").Trim(), text);
        }
        finally { Pacing.Disabled = before; }
    }
}
