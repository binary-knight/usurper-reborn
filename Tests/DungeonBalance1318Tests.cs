using System;
using System.Collections.Generic;
using System.IO;
using UsurperRemake;
using UsurperRemake.UI;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public class DungeonBalance1318Tests
{
    private static Monster Enemy(int level = 12) => new()
    {
        Level = level, HP = 10_000, MaxHP = 10_000, Strength = 500, Punch = 200, WeapPow = 100,
        Defence = 83, ArmPow = 117, Experience = 1234, Gold = 456
    };

    [Fact]
    public void FirstThreeFloorsKeepTheirExistingProtection()
    {
        for (int floor = 1; floor <= 3; floor++)
            for (int allies = 0; allies <= 5; allies++)
                Assert.Equal((1.0, 1.0), DungeonBalance.RoomFactors(floor, allies));
    }

    [Fact]
    public void GroupsOfTwoToFourGetMoreReliefWithFewerAllies()
    {
        // A fighting beast can join an already full group. It adds no extra difficulty.
        for (int floor = 4; floor < 30; floor++)
        {
            var last = DungeonBalance.RoomFactors(floor, 1);
            for (int allies = 2; allies <= 4; allies++)
            {
                var next = DungeonBalance.RoomFactors(floor, allies);
                Assert.True(last.Health < next.Health && last.Attack < next.Attack);
                last = next;
            }
            Assert.Equal(last, DungeonBalance.RoomFactors(floor, 5));
        }
        for (int floor = 4; floor <= 25; floor++)
            Assert.Equal((1.0, 1.0), DungeonBalance.RoomFactors(floor, 4));
        Assert.Equal((0.70, 0.66), DungeonBalance.RoomFactors(12, 2));
    }

    [Theory]
    [InlineData(6, 7000, 595)]
    [InlineData(11, 13000, 520)]
    [InlineData(24, 14200, 410)]
    [InlineData(25, 15400, 550)]
    [InlineData(26, 16600, 540)]
    [InlineData(27, 17800, 570)]
    [InlineData(28, 19000, 580)]
    [InlineData(29, 20200, 585)]
    [InlineData(30, 21400, 590)]
    [InlineData(35, 19936, 665)]
    [InlineData(37, 19350, 884)]
    public void SoloClimb_RegularRoomsLoseTheHealthDiscountWithoutChangingRewards(
        int floor, long health, long strength)
    {
        var enemy = Enemy();
        enemy.Strength = 1000;
        DungeonBalance.PrepareRoom(floor, new[] { enemy }, null);
        Assert.Equal((health, health, strength), (enemy.HP, enemy.MaxHP, enemy.Strength));
        Assert.Equal((1234L, 456L), (enemy.Experience, enemy.Gold));
    }

    [Theory]
    [InlineData(11, 10000, 470)]
    [InlineData(24, 10000, 435)]
    [InlineData(26, 10204, 460)]
    [InlineData(30, 11020, 485)]
    public void SoloClimb_BossAndEscortsUseTheBossCurve(int floor, long health, long strength)
    {
        var boss = Enemy();
        boss.IsBoss = true;
        var escort = Enemy();
        boss.Strength = escort.Strength = 1000;
        DungeonBalance.PrepareRoom(floor, new[] { escort, boss }, new());
        Assert.Equal((health, strength), (boss.MaxHP, boss.Strength));
        Assert.Equal((health, strength), (escort.MaxHP, escort.Strength));
    }

    [Fact]
    public void LateRoomsUseTheSamePressureRegardlessOfPartySize()
    {
        for (int floor = 30; floor <= 100; floor++)
        {
            var full = DungeonBalance.RoomFactors(floor, 4);
            for (int allies = floor >= 44 ? 0 : 1; allies <= 3; allies++)
                Assert.Equal(full, DungeonBalance.RoomFactors(floor, allies));
            Assert.True(full.Health > 1 && full.Attack > 1);
        }
    }

    [Theory]
    [InlineData(30, 1.102, 1.09)]
    [InlineData(37, 1.935, 1.825)]
    [InlineData(44, 1.969, 1.855)]
    [InlineData(50, 1.765, 1.675)]
    [InlineData(60, 1.374, 1.33)]
    [InlineData(70, 1.595, 1.525)]
    [InlineData(82, 2.785, 2.575)]
    [InlineData(100, 2.785, 2.575)]
    public void RoomPressure_OrdinaryRoomsFollowTheMeasuredCurve(int floor, double hp, double attack)
    {
        var factors = DungeonBalance.RoomFactors(floor, 4);
        Assert.Equal(hp, factors.Health, 6);
        Assert.Equal(attack, factors.Attack, 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllFloorsChangeGraduallyForTheSameParty(bool bossRoom)
    {
        for (int allies = 0; allies <= 4; allies++)
        {
            var previous = DungeonBalance.RoomFactors(1, allies, bossRoom);
            for (int floor = 2; floor <= 100; floor++)
            {
                var next = DungeonBalance.RoomFactors(floor, allies, bossRoom);
                Assert.InRange(Math.Round(Math.Abs(next.Health - previous.Health), 6), 0, 0.12);
                Assert.InRange(Math.Round(Math.Abs(next.Attack - previous.Attack), 6), 0, 0.14);
                previous = next;
            }
        }
    }

    [Fact]
    public void OnlyPresentAlliesCountAndTheirPowerDoesNotSetEnemyStats()
    {
        var team = new List<Character>
        {
            new() { HP = 1, RemoteTerminal = new TerminalEmulator(Stream.Null, Stream.Null) },
            new() { HP = 0 },
            new() { HP = 1, IsPet = true },
            new() { HP = 1, Lifecycle = AllyLifecycle.Downed },
            new() { HP = 100, WaitingAt = new WaitMark(12, "hall") }
        };
        var first = Enemy();
        DungeonBalance.PrepareRoom(12, new[] { first }, team);
        Assert.Equal(5000, first.MaxHP);
        Assert.Equal(250, first.Strength);

        team[0] = new Character { HP = 50_000, Level = 100, ArmPow = 9000, IsCompanion = true };
        var second = Enemy();
        DungeonBalance.PrepareRoom(12, new[] { second }, team);
        Assert.Equal(first.MaxHP, second.MaxHP);
        Assert.Equal(first.Strength, second.Strength);
    }

    [Fact]
    public void FinalBossAndEscortsUseTheRealFloorOnceWithoutChangingDefenseOrLoot()
    {
        var boss = Enemy();
        boss.IsBoss = true;
        var straggler = Enemy(5);
        straggler.IsElite = true;
        var pack = new[] { boss, straggler };
        DungeonBalance.PrepareRoom(13, pack, null);
        foreach (var m in pack)
        {
            Assert.Equal(13, m.RoomFloor);
            Assert.Equal((10000L, 10000L, 220L, 88L, 44L), (m.HP, m.MaxHP, m.Strength, m.Punch, m.WeapPow));
            Assert.Equal((83L, 117L, 1234L, 456L), ((long)m.Defence, m.ArmPow, m.Experience, m.Gold));
        }
        Assert.True(boss.IsBoss);
        Assert.True(straggler.IsElite);
        Assert.Equal(5, straggler.Level);
        boss.HP = 50;
        DungeonBalance.PrepareRoom(13, pack, new() { new() { HP = 10 } });
        Assert.Equal(50, boss.HP);
        Assert.Equal(10000, boss.MaxHP);
        Assert.Equal(220, straggler.Strength);
    }

    [Theory]
    [InlineData(69, 10000)]
    [InlineData(70, 15000)]
    [InlineData(100, 15000)]
    public void BossHealth_NeutralRoomPressureStillAllowsTheLateBonus(int floor, long expected)
    {
        var boss = Enemy();
        boss.IsBoss = true;
        var escort = Enemy();
        var pack = new[] { boss, escort };
        DungeonBalance.ApplyRoomFactors(floor, pack, 1, 1);
        Assert.Equal((expected, expected), (boss.HP, boss.MaxHP));
        Assert.Equal(10000, escort.MaxHP);
        Assert.Equal(500, boss.Strength);
        Assert.Equal(floor, escort.RoomFloor);
        boss.HP = 5;
        DungeonBalance.ApplyRoomFactors(floor, pack, 1, 1);
        Assert.Equal((5L, expected), (boss.HP, boss.MaxHP));
    }

    [Fact]
    public void DeepFloorBossHealth_OnlyTheBossGetsExtraHealthFromFloor70()
    {
        foreach (int floor in new[] { 69, 70, 84, 85, 99 })
        {
            var boss = Enemy(60);
            boss.IsBoss = true;
            var escort = Enemy(99);
            escort.IsMiniBoss = true;
            DungeonBalance.PrepareRoom(floor, new[] { boss, escort }, null);
            var ordinary = DungeonBalance.RoomFactors(floor, 0);
            double pressure = floor >= 70 ? 0.1 : 1;
            double hp = 1 + (ordinary.Health - 1) * pressure;
            Assert.Equal((long)Math.Round(10_000 * (floor >= 70 ? hp * 1.5 : hp)), boss.MaxHP);
            Assert.Equal(boss.MaxHP, boss.HP);
            Assert.Equal((long)Math.Round(10_000 * hp), escort.MaxHP);
            Assert.Equal((long)Math.Round(500 * (1 + (ordinary.Attack - 1) * pressure)), boss.Strength);
            Assert.Equal((escort.Strength, escort.Punch, escort.WeapPow), (boss.Strength, boss.Punch, boss.WeapPow));
            Assert.Equal((1234L, 456L), (boss.Experience, boss.Gold));
        }
    }

    [Fact]
    public void LateRoomsUseTheRealFloorForGuarding()
    {
        var pack = new[] { Enemy(95) };
        DungeonBalance.PrepareRoom(100, pack, null);
        Assert.Equal(100, pack[0].RoomFloor);
        Assert.Equal(27_850, pack[0].MaxHP);
        Assert.Equal(1_288, pack[0].Strength);
        Assert.Equal(0, Enemy(100).RoomFloor);
    }
}
