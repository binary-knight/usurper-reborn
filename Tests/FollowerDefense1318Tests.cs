using System.Collections.Generic;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(2, 0, false, 110)]
    [InlineData(4, 0, false, 120)]
    [InlineData(1, 0, false, 100)]
    [InlineData(0, 2, false, 110)]
    [InlineData(0, 5, false, 95)]
    [InlineData(0, 0, true, 110)]
    [InlineData(4, 2, true, 145)]
    public async Task SongDefense_ApplyAFollowersOwnEffectsToTheHit(int song, int food, bool rested, int defense)
    {
        follower.MaxHP = follower.HP = 100000;
        follower.Defence = follower.ArmPow = 0;
        follower.MagicACBonus = 100;
        follower.SongBuffCombats = 1;
        follower.SongBuffType = song;
        follower.SongBuffValue = .10f;
        follower.SongBuffValue2 = .20f;
        follower.FoodBuffCombats = 1;
        follower.FoodBuffType = food;
        follower.FoodBuffValue = food == 5 ? -.05f : .10f;
        follower.WellRestedCombats = rested ? 1 : 0;
        follower.WellRestedBonus = .10f;
        var enemy = new Monster { Name = "Drake", Level = 50, HP = 50000, MaxHP = 50000, Strength = 600, IsActive = true };
        engine.SeedRandomForTests(1318);
        await Combat("MonsterAttacksCompanion", enemy, follower, result, new List<Monster> { enemy });
        Assert.Contains(Loc.Get("combat.damage_vs_defense", "ATTACK", defense).Split("ATTACK")[1], Plain(leaderScreen));
        Assert.True(follower.HP < follower.MaxHP);
    }
}
