using System;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private sealed class DropRoll(bool drop) : Random(1318)
    {
        public override double NextDouble() => drop ? 0 : .999;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task FinishingBlow_PrecedesVictoryGoldAndFirstLootRead(bool drop, bool lastFollowerLeaves)
    {
        lead.Context!.InitializeSystems();
        if (lastFollowerLeaves)
        {
            result.Teammates.RemoveAt(1);
            TrackVisit();
        }
        var enemy = result.Monsters.Single();
        enemy.HP = 1;
        enemy.Gold = 200;
        enemy.Experience = 100;
        result.Player.MKills = 20;
        follower.Strength = 100;
        engine.SeedRandomForTests(1318);
        var turn = Turn();
        Assert.True(follower.CombatInputChannel!.Writer.TryWrite("A"));
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(enemy.IsAlive);
        Assert.Same(enemy, Assert.Single(result.DefeatedMonsters));
        string blow = UIHelper.StripAnsi(Assert.Single(lead.IncomingMessages)).Replace("\r", "").Trim();
        Assert.Contains("Ogre", blow);

        if (lastFollowerLeaves) LeaveDungeon();

        int reads = 0;
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("T", 4), _ => reads++), leaderScreen)
        {
            MessageSource = lead.Context!.Terminal.MessageSource
        };
        typeof(CombatEngine).GetField("terminal", Private)!.SetValue(engine, term);
        typeof(CombatEngine).GetField("random", Private)!.SetValue(engine, new DropRoll(drop));
        result.Outcome = CombatOutcome.Victory;
        await Combat("HandleVictoryMultiMonster", result, false).WaitAsync(TimeSpan.FromSeconds(5));
        if (lastFollowerLeaves)
        {
            Assert.Empty(result.Teammates);
            Assert.Equal(0, follower.Gold);
        }
        string text = Plain(leaderScreen);
        int hit = text.IndexOf(blow, StringComparison.Ordinal);
        int victory = text.IndexOf(Loc.Get("combat.victory_solo"), StringComparison.Ordinal);
        int gold = text.IndexOf(Loc.Get("combat.gold_label", result.GoldGained.ToString("N0")), StringComparison.Ordinal);
        Assert.True(hit >= 0 && hit < victory && victory < gold, text);
        Assert.Equal(hit, text.LastIndexOf(blow, StringComparison.Ordinal));
        Assert.Equal(drop ? 1 : 0, reads);
        Assert.Equal(reads, result.Player.Inventory.Count);
        Assert.Empty(follower.Inventory);
    }
}
