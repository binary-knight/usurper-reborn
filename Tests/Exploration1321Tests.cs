using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class DungeonEventParty1318Tests
{
    private async Task SolveRiddle1321()
    {
        var slot = typeof(RiddleDatabase).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        var old = slot.GetValue(null);
        try
        {
            var roll = typeof(RiddleDatabase).GetField("random", Private)!;
            var probe = new RiddleDatabase();
            roll.SetValue(probe, new Random(3));
            string answer = probe.GetRandomRiddle(2, null).LocAnswer();
            var db = new RiddleDatabase();
            roll.SetValue(db, new Random(3));
            lead.Context!.Terminal = new TerminalEmulator(new LineStream([answer, "", ""]), output);
            typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, Screen);
            await Run("RiddleEncounter", hero);
        }
        finally { slot.SetValue(null, old); }
    }

    private void Feature1321(long xp, long gold)
    {
        hero.Experience += xp;
        hero.Gold += gold;
        var feature = new RoomFeature("Stone", "", FeatureInteraction.Examine);
        var reward = new FeatureOutcome { ExperienceGained = xp, GoldGained = gold };
        typeof(DungeonLocation).GetMethod("SplitFeatureOutcome", Private)!
            .Invoke(dungeon, new object[] { hero, feature, reward });
    }

    [Theory]
    [InlineData("riddle", -1, true)]
    [InlineData("riddle", 0, true)]
    [InlineData("riddle", 765, true)]
    [InlineData("riddle", 0, false)]
    [InlineData("feature", -1, true)]
    [InlineData("feature", 0, true)]
    [InlineData("feature", 690, true)]
    [InlineData("feature", 690, false)]
    [InlineData("treasure", 0, true)]
    [InlineData("treasure", 1, false)]
    [InlineData("chest", 0, true)]
    [InlineData("floor", 0, true)]
    [InlineData("boss", 0, true)]
    public async Task Exploration1321_BeforeNextEncounter(string source, int excess, bool auto)
    {
        ReadingParty();
        var member = dungeon.teammates[0];
        var manual = dungeon.teammates[1];
        long xp = source switch { "riddle" => 3750, "feature" => 4460, _ => 1000 };
        long goal = GameConfig.GetExperienceForLevel(32) + excess;
        foreach (var session in new[] { lead, scout, healer })
        {
            session.Context!.InitializeSystems();
            var who = session.Context.Player!;
            // Keep achievement XP separate from the measured share at this threshold.
            foreach (var entry in AchievementSystem.GetAllAchievements()) who.Achievements.Unlock(entry.Id);
            who.Level = 31;
            who.Class = CharacterClass.Cleric;
            who.AutoLevelUp = auto && who != manual;
            who.Experience = goal - xp;
            who.HP = who.Mana = 1;
            who.BaseConstitution = who.BaseWisdom = who.BaseIntelligence = 15;
            who.BaseMaxHP = who.MaxHP;
            who.BaseMaxMana = who.MaxMana = 100;
            Assert.Equal(8, SpellSystem.GetMaxSpellLevel(who));
        }

        switch (source)
        {
            case "riddle": await SolveRiddle1321(); break;
            case "feature": Feature1321(xp, 0); break;
            default: PayDungeonBonus(source switch
            {
                "treasure" => "dungeon.bbs_treasure",
                "chest" => "dungeon.reward_src_treasure_chest",
                "floor" => "dungeon.reward_src_floor_cleared",
                _ => "dungeon.reward_src_boss_defeated"
            }, source == "boss"); break;
        }

        Assert.Same(lead.Context, SessionContext.Current);
        foreach (var who in new[] { hero, member, manual })
        {
            bool gained = excess >= 0 && auto && who != manual;
            Assert.Equal(goal, who.Experience);
            Assert.Equal(gained ? 32 : 31, who.Level);
            Assert.Equal(gained ? who.MaxHP : 1, who.HP);
            Assert.Equal(gained ? who.MaxMana : 1, who.Mana);
            Assert.Equal(gained, who.BaseMaxHP > 300);
            if (gained)
                Assert.Equal(who.BaseMaxHP + StatEffectsSystem.GetConstitutionHPBonus(who.Constitution, 32), who.MaxHP);
            Assert.Equal(gained, who.TrainingPoints > 0);
            Assert.Equal(gained ? 9 : 8, SpellSystem.GetMaxSpellLevel(who));
        }
        bool up = excess >= 0 && auto;
        Assert.Equal(up, Report.Contains(Loc.Get("base.level_up", 32).Trim()));
        Assert.Equal(up ? 1 : 0, Messages(scout).Count(m => m.Contains(Loc.GetIn("hu", "combat.group_level_up", 32))));
        Assert.DoesNotContain(Messages(healer), m => m.Contains(Loc.GetIn("fr", "combat.group_level_up", 32)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Exploration1321_SoloReceivesTheSameCheck(bool feature)
    {
        lead.Context!.InitializeSystems();
        hero.Level = 31;
        hero.Experience = GameConfig.GetExperienceForLevel(32) - 1;
        if (feature) Feature1321(1, 0);
        else await SolveRiddle1321();
        hero.Level.Should().Be(32);
    }
}
