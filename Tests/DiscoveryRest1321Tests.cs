using System.Reflection;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class DungeonEventParty1318Tests
{
    private sealed class Geode1321 : Random
    {
        public override int Next(int maxValue) => 0;
    }

    [Theory]
    [InlineData(true, 0, 0, 8, 3)]
    [InlineData(true, 15, 2, 15, 3)]
    [InlineData(true, 5, 6, 8, 6)]
    [InlineData(true, 15, 4, 15, 4)]
    [InlineData(false, 0, 0, 11, 3)]
    [InlineData(false, 15, 1, 15, 3)]
    [InlineData(false, 8, 5, 11, 5)]
    [InlineData(false, 15, 4, 15, 4)]
    public async Task DiscoveryRest1321_ActualEffectAfterCombining(bool lantern, int existing, int remaining, int percent, int fights)
    {
        lead.Context!.InitializeSystems();
        hero.WellRestedBonus = existing / 100f;
        hero.WellRestedCombats = remaining;
        // Force the lantern's deterministic fallback instead of creating random equipment.
        for (int i = 0; i < 50; i++) hero.Inventory.Add(new Item());
        string id = lantern ? "cav_drowned_lantern" : "cav_marrow_geode";
        var system = new DiscoverySystem();
        typeof(DiscoverySystem).GetField("random", Private)!.SetValue(system, new Geode1321());
        var terminal = new TerminalEmulator(new LineStream([lantern ? "1" : "Y", ""]), output);
        await system.RunDiscovery(DiscoveryCatalog.ById(id), hero, lantern ? 27 : 31, terminal);
        string shown = Compact(Town1310Tests.Plain(terminal, output));
        string story = Loc.Get($"discovery.{id}." + (lantern ? "choice1.result.0" : "risk.success.0"));
        Assert.Contains(story, shown);
        string receipt = Loc.Get("discovery.effect.rested", percent, fights);
        Assert.True(shown.IndexOf(receipt, StringComparison.Ordinal) > shown.IndexOf(story, StringComparison.Ordinal), shown);
        Assert.DoesNotContain("next few fights", shown);
        Assert.Equal(percent / 100f, hero.WellRestedBonus);
        Assert.Equal(fights, hero.WellRestedCombats);
        Assert.Equal(0, hero.TempAttackBonus);
        Assert.Equal(0, hero.TempDefenseBonus);
        foreach (string lang in new[] { "en", "hu" })
            Assert.True(Loc.GetIn(lang, "discovery.effect.rested", 20, 1000).Length <= 77);
    }

    [Fact]
    public async Task RockAttack1321_TwoPlainFeaturesGiveOneBonusForOneFight()
    {
        lead.Context!.InitializeSystems();
        var engine = new CombatEngine(Screen);
        var target = PartySurvival133Harness.Mob();
        var swing = typeof(CombatEngine).GetMethod("ComputePlayerSwingDamage", Private)!;
        hero.Class = CharacterClass.Warrior;
        hero.WeapPow = 20;
        hero.Strength = 55;
        long Damage()
        {
            engine.SeedRandomForTests(34);
            return (long)swing.Invoke(engine, new object[] { hero, target, false, 0, 1 })!;
        }
        long before = Damage(), once = 0;
        for (int i = 1; i <= 2; i++)
        {
            await (Task)typeof(FeatureInteractionSystem).GetMethod("ApplyClassSpecificBonus", Private)!
                .Invoke(FeatureInteractionSystem.Instance, new object?[] { hero, 32, Screen, new FeatureOutcome(), null })!;
            Assert.Equal(8, hero.TempAttackBonus);
            if (i == 1) once = Damage();
        }
        hero.ClearSlotBonusesForFightStart();
        Assert.True(once > before);
        Assert.Equal(once, Damage());
        Assert.Equal(0, hero.WellRestedCombats);
        hero.ClearSlotBonuses();
        Assert.Equal(before, Damage());
    }
}
