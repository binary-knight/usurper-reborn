using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class GuardianPacing1318Tests
{
    // Bring the artifacts already earned on the first descent. Both fights
    // keep the same HP with a smaller group and the same enrage deadline.
    [Theory]
    [InlineData(OldGodType.Veloura, 1, 100000, 247500)]
    [InlineData(OldGodType.Thorgrim, 2, 200000, 540000)]
    public void EarlierGuardiansKeepTheirDeadlines(OldGodType god, int artifacts, long hp, long combatHp)
    {
        var data = OldGodsData.GetGodBossData(god);
        Assert.Equal(hp, data.HP);
        Assert.Equal(hp, data.MaxHP);
        foreach (int fighters in new[] { 3, 5 })
        {
            var fight = OldGodBossSystem.BuildBossFight(data, artifacts, BossDialogue.None, OldGodBuild134Support.Hero(), fighters);
            Assert.Equal(combatHp, fight.Monster.HP);
            Assert.Equal(combatHp, fight.Monster.MaxHP);
            Assert.Equal(35, fight.Context.EnrageRound);
        }
    }

    [Fact]
    public void TheSoloTrialUsesTheFirstFourArtifactsAndKeepsItsArmorAndDeadline()
    {
        var data = OldGodsData.GetGodBossData(OldGodType.Aurelion);
        Assert.Equal(36000, data.HP);
        Assert.Equal(data.HP, data.MaxHP);
        var hero = OldGodBuild134Support.Hero();
        hero.Level = 85;
        var fight = OldGodBossSystem.BuildBossFight(data, 4, BossDialogue.None, hero, 1);
        var foe = fight.Monster;
        var ctx = fight.Context;
        Assert.Equal(113400, foe.HP);
        Assert.Equal(foe.HP, foe.MaxHP);
        Assert.Equal(513, foe.Strength);
        Assert.Equal(513, foe.WeapPow);
        Assert.Equal(2, ctx.AttacksPerRound);
        Assert.Equal(0.25, ctx.DivineArmorReduction);
        Assert.Equal(28, ctx.EnrageRound);
        Assert.Equal(4, ctx.ChannelFrequency);
        Assert.Equal(3, ctx.DoomRounds);
    }

    [Fact]
    public void TerravokBlastsEveryOtherRoundWithHisUsualChannelAndWarning()
    {
        var ctx = OldGodBossSystem.BuildBossFight(OldGodType.Terravok, 5, BossDialogue.None, OldGodBuild134Support.Hero(), 5).Context;
        Assert.Equal(2, ctx.AoEFrequency);
        Assert.Equal(1200, ctx.AoEDamage);
        Assert.Equal(4, ctx.ChannelFrequency);
        Assert.Equal(25, ctx.EnrageRound);
        ctx.CombatRound = 26;
        Assert.Equal(1, DungeonBalance.OvertimeWave(ctx));
        ctx.CombatRound = 28;
        Assert.Equal(2, DungeonBalance.OvertimeWave(ctx));
    }
}
