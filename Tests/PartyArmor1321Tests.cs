using System;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(290, false, false)]
    [InlineData(350, false, false)]
    [InlineData(0, true, true)]
    [InlineData(290, true, true)]
    [InlineData(350, true, true)]
    public async Task PartyArmor1321_RealStrikeShowsOwnRollAndCoversOnlyHeavyDamage(int armor, bool npc, bool covered)
    {
        var party = GuardParty();
        var guard = party.Player;
        guard.Class = CharacterClass.Warrior;
        guard.Defence = 975;
        party.RoundGuard = guard;
        var target = npc ? new Character { AI = CharacterAI.Computer, Class = CharacterClass.Warrior } : follower;
        party.Teammates[0] = target;
        target.Name2 = "Scout";
        target.HP = target.MaxHP = 5000; // floor 50 cover starts above 350
        target.Defence = 141;
        target.ArmPow = armor;
        target.MagicACBonus = 7;
        target.TempDefenseBonus = 5;
        var enemy = party.Monsters[0];
        enemy.Strength = 660;
        const int seed = 1321;
        engine.SeedRandomForTests(seed);
        var rolls = new Random(seed);
        long attack = DifficultySystem.ApplyMonsterDamageMultiplier(enemy.GetAttackPower() + rolls.Next(10));
        long defense = 141 + 7 + 5;
        if (npc) defense += rolls.Next(141 / 8);
        if (armor > 0)
            defense += npc ? rolls.Next((int)(5 * Math.Sqrt(armor)) + 1) : armor * 3 / 4 + rolls.Next(armor / 4 + 1);
        long raw = attack - defense;
        long expected = DungeonBalance.GuardedDamage(50, raw, target, guard, false);
        Assert.Equal(covered, raw > expected);
        await Combat("MonsterAttacksCompanion", enemy, target, party, party.Monsters);
        Assert.Contains(Loc.Get("combat.damage_vs_defense", attack, defense), Plain(leaderScreen));
        Assert.Equal(expected, target.MaxHP - target.HP);
        Assert.Equal(guard.MaxHP - 90, guard.HP);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(290)]
    [InlineData(350)]
    public void PartyArmor1321_SameRollAcrossRolesAndFreshDrawForEachTarget(int armor)
    {
        var hero = result.Player;
        hero.Defence = follower.Defence = 141;
        hero.ArmPow = follower.ArmPow = armor;
        engine.SeedRandomForTests(41);
        var rolls = new Random(41);
        long Expected(int a) => 141 + (a > 0 ? a * 3 / 4 + rolls.Next(a / 4 + 1) : 0);
        for (int i = 0; i < 32; i++)
        {
            Assert.Equal(Expected(armor), engine.RollPlayerDefense(hero));
            Assert.Equal(Expected(armor), engine.RollPlayerDefense(follower));
        }
        follower.ArmPow = 400;
        Assert.Equal(Expected(400), engine.RollPlayerDefense(follower));
    }
}
