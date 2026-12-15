using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class DungeonEventParty1318Tests
{
    private (long xp, long gold) PayDungeonBonus(string source, bool combat = false, long gold = 900)
    {
        return ((long, long))typeof(DungeonLocation).GetMethod("AwardDungeonReward", Private)!
            .Invoke(dungeon, new object[] { 1000L, gold, source, combat })!;
    }

    [Theory]
    [InlineData("dungeon.bbs_treasure", false)]
    [InlineData("dungeon.reward_src_treasure_chest", false)]
    [InlineData("dungeon.reward_src_floor_cleared", false)]
    [InlineData("dungeon.reward_src_boss_defeated", true)]
    public void Shares_FallenAndWaitingMembersCannotTakeAnUnpaidShareOrRaiseTheGap(string source, bool combat)
    {
        ReadingParty();
        var fighter = dungeon.teammates[0];
        var down = dungeon.teammates[1];
        down.Level = 95;
        down.HP = 0;
        var present = TeamCornerRig.Npc("award_mate", "Mate", "", hero.Level);
        var waiting = TeamCornerRig.Npc("award_wait", "Waiting", "", 90);
        waiting.WaitingAt = new WaitMark(1, "hall");
        dungeon.teammates.AddRange([waiting, present]);
        long before = hero.Gold, theirs = fighter.Gold, npc = present.Gold;
        long beforeXP = hero.Experience, theirXP = fighter.Experience, npcXP = present.Experience;
        var excluded = (down.Gold, down.Experience, waiting.Gold, waiting.Experience);

        var paid = PayDungeonBonus(source, combat, 901);
        paid.gold.Should().Be(300);
        (hero.Gold - before, fighter.Gold - theirs, present.Gold - npc).Should().Be((300L, 300L, 300L));
        (hero.Experience - beforeXP).Should().Be(paid.xp);
        paid.xp.Should().Be(combat ? TeamHQBonus.ApplyXP(hero, 1000) : 1000);
        (fighter.Experience - theirXP).Should().Be(combat ? TeamHQBonus.ApplyXP(fighter, 1000) : 1000);
        (present.Experience - npcXP).Should().Be(750);
        (down.Gold, down.Experience, waiting.Gold, waiting.Experience).Should().Be(excluded);
        Assert.Empty(Messages(healer));
        Assert.Contains("300", Assert.Single(Messages(scout)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shares_PartyGoldReachesPursesInsteadOfTemporaryCompanionOrEchoObjects(bool companion)
    {
        ReadingParty();
        var helper = Town1310Tests.Hero(hero.Level);
        helper.IsCompanion = companion;
        helper.IsEcho = !companion;
        dungeon.teammates.Add(helper);
        var wallets = new[] { hero, dungeon.teammates[0], dungeon.teammates[1] };
        long[] before = wallets.Select(c => c.Gold).ToArray();
        long old = helper.Gold;

        var award = PayDungeonBonus("dungeon.reward_src_floor_cleared");
        award.gold.Should().Be(300);
        wallets.Select((c, i) => c.Gold - before[i]).Should().Equal(300, 300, 300);
        helper.Gold.Should().Be(old);
    }

    [Fact]
    public void Shares_WithoutASurvivingFollowerTheLeaderKeepsTheSoloAward()
    {
        ReadingParty();
        dungeon.teammates.ForEach(member => member.HP = 0);
        var mate = TeamCornerRig.Npc("award_only", "Only", "", hero.Level);
        dungeon.teammates.Add(mate);
        var before = (mate.Gold, mate.Experience);
        long funds = hero.Gold;
        PayDungeonBonus("dungeon.bbs_treasure").Should().Be((1000L, 900L));
        (hero.Gold - funds).Should().Be(900);
        (mate.Gold, mate.Experience).Should().Be(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shares_FeatureLevelGapCountsOnlyLivingMembers(bool active)
    {
        ReadingParty();
        var member = dungeon.teammates[0];
        var high = dungeon.teammates[1];
        high.Level = 95;
        if (!active) high.HP = 0;
        long started = member.Experience;
        var feature = new RoomFeature("Stone", "", FeatureInteraction.Examine);
        var outcome = new FeatureOutcome { ExperienceGained = 1000 };
        typeof(DungeonLocation).GetMethod("SplitFeatureOutcome", Private)!
            .Invoke(dungeon, new object[] { hero, feature, outcome });
        long expected = active ? (long)(1000 * GroupSystem.GetGroupXPMultiplier(member.Level, high.Level)) : 1000;
        (member.Experience - started).Should().Be(expected);
        if (active) Assert.True(expected < 1000);
    }
}
