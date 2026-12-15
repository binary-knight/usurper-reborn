using System;
using System.Reflection;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class BossHold1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly bool pacing = Pacing.Disabled;
    private readonly string language = GameConfig.Language;
    private readonly Monster boss = G.Dummy(30);
    private readonly G.Rig fight;

    public BossHold1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
        boss.Name = "Maelketh";
        boss.IsBoss = true;
        boss.Strength = 250;
        fight = G.NewRig(G.Hero(hp: 100000, level: 25), new Random(0), null, boss);
        fight.Result.Monsters = fight.Monsters;
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        GameConfig.Language = language;
    }

    private async Task Round(int actions)
    {
        boss.StatusTickedThisRound = false;
        boss.PowerSurgeTickedThisRound = false;
        ++fight.Result.CurrentRound;
        for (int i = 0; i < actions; ++i)
            await (Task)typeof(CombatEngine).GetMethod("ProcessMonsterAction", Private)!
                .Invoke(fight.Engine, new object[] { boss, fight.Hero, fight.Result, fight.Monsters })!;
    }

    private int Lines(string key) => UIHelper.StripAnsi(fight.Shown()).Split(
        Loc.Get(key, MonsterNames.Display(boss)), StringSplitOptions.None).Length - 1;

    [Theory]
    [InlineData("Thunderstrike", "combat.stunned", 2)]
    [InlineData("Stun", "combat.stunned", 3)]
    [InlineData("Legacy", "combat.stunned", 2)]
    [InlineData("Bind", "combat.stunned", 2)]
    [InlineData("Fear", "combat.feared", 3)]
    [InlineData("Sleep", "combat.asleep", 2)]
    [InlineData("Freeze", "combat.frozen", 3)]
    public async Task Held_LastRoundOfControlDeniesAllAttacksThenExpires(string kind, string key, int actions)
    {
        switch (kind)
        {
            case "Thunderstrike":
                Assert.True((bool)typeof(CombatEngine).GetMethod("TryStunMonster", Private)!
                    .Invoke(fight.Engine, new object[] { boss, 1 })!);
                break;
            case "Stun": boss.IsStunned = true; boss.StunDuration = 1; break;
            case "Legacy": boss.Stunned = true; break;
            case "Bind": boss.StunRounds = 1; break;
            case "Fear": boss.IsFeared = true; boss.FearDuration = 1; break;
            case "Sleep": boss.IsSleeping = true; boss.SleepDuration = 1; break;
            case "Freeze": boss.IsFrozen = true; boss.FrozenDuration = 1; break;
        }
        boss.ThornsRounds = 3;
        await Round(actions);
        Assert.Equal(1, Lines(key));
        Assert.Equal(0, Lines("combat.monster_attacks"));
        Assert.Equal(100000, fight.Hero.HP);
        Assert.False(boss.IsHeld || boss.IsFeared);
        Assert.Equal(2, boss.ThornsRounds);
        Assert.Equal(GameConfig.StunImmunityRoundsAfterRecovery, boss.StunImmunityRounds);
        await Round(actions);
        Assert.Equal(1, Lines(key));
        Assert.Equal(actions, Lines("combat.monster_attacks"));
        Assert.Equal(1, boss.ThornsRounds);
        Assert.Equal(GameConfig.StunImmunityRoundsAfterRecovery - 1, boss.StunImmunityRounds);
    }

    [Fact]
    public async Task Slumber_DamageBeforeTheFirstActionStillLetsBothAttacksThrough()
    {
        boss.IsSleeping = true;
        boss.SleepDuration = 1;
        boss.SlumberHpMark = boss.HP;
        boss.HP--;
        await Round(2);
        Assert.Equal(1, Lines("combat.sage_slumber_broken"));
        Assert.Equal(2, Lines("combat.monster_attacks"));
        Assert.False(boss.IsSleeping);
    }

    [Fact]
    public async Task MultiRound_TwoRoundHoldCountsDownOncePerRound()
    {
        boss.IsBoss = false;
        boss.IsStunned = true;
        boss.StunDuration = 2;
        await Round(3);
        Assert.Equal(1, boss.StunDuration);
        await Round(3);
        Assert.Equal(0, boss.StunDuration);
        Assert.Equal(2, Lines("combat.stunned"));
        Assert.Equal(0, Lines("combat.monster_attacks"));
        await Round(1);
        Assert.Equal(1, Lines("combat.monster_attacks"));
    }
}
