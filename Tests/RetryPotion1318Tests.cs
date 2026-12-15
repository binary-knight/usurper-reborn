using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Fact]
    public async Task RetryFollower_RejectThePotionAndReadDefendInTheSameTurn()
    {
        engine.BossContext = new BossCombatContext();
        follower.Healing = 5;
        follower.PotionCooldownRounds = 1;
        var turn = Turn();
        string notice = Loc.GetIn("hu", "combat.potion_cooldown", 1);
        Assert.Contains(notice, Plain(screen));
        bool defended = false;
        screen.OnWrite = text =>
        {
            if (text.Split(notice).Length < 3) return;
            screen.OnWrite = null;
            defended = follower.IsAwaitingCombatInput && follower.CombatInputChannel!.Writer.TryWrite("D");
        };
        Assert.True(follower.CombatInputChannel!.Writer.TryWrite("i"));
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(defended);
        Assert.True(follower.IsDefending);
        Assert.Equal(310, follower.HP);
        Assert.Equal(5, follower.Healing);
        Assert.Equal(1, follower.PotionCooldownRounds);
        Assert.False(follower.IsAwaitingCombatInput);
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.timed_out_auto"), Plain(screen));
    }

    [Theory]
    [InlineData(0, CombatActionType.UseItem)]
    [InlineData(1, CombatActionType.Defend)]
    public async Task RetryLeader_OnlyAUsablePotionTakesTheTurn(int wait, CombatActionType expected)
    {
        var hero = result.Player;
        hero.Healing = 5;
        hero.PotionCooldownRounds = wait;
        int reads = 0;
        var term = new TerminalEmulator(new LineStream(new[] { "I", "D" }, _ => ++reads), leaderScreen);
        var fight = new CombatEngine(term) { BossContext = new BossCombatContext() };
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(fight, hero);
        typeof(CombatEngine).GetField("currentTeammates", Private)!.SetValue(fight, result.Teammates);
        var task = (Task<(CombatAction, bool)>)typeof(CombatEngine).GetMethod("GetPlayerActionMultiMonster", Private)!
            .Invoke(fight, new object[] { hero, result.Monsters, result })!;
        var (action, _) = await task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(expected, action.Type);
        Assert.Equal(1 + wait, reads);
        Assert.Equal(5, hero.Healing);
        Assert.Equal(wait, hero.PotionCooldownRounds);
    }
}
