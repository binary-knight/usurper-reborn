using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class WorldBoss1318Tests
{
    private static Input WorldKeys(params string[] keys) => new(-1, () => Task.CompletedTask, keys);

    [Fact]
    public async Task BossBrace1321_TheRecordedAnswerSurvivesAnotherTurnWithoutAskingAgain()
    {
        var boss = await Spawn();
        Assert.True(await Db.IssueWorldBossTelegraph(boss.Id, "Shadow Strike", 1, 90, 0));
        var hero = Hero();
        hero.HP = hero.MaxHP = 50000;
        var shown = await Fight(hero, boss, WorldKeys("B", "D", "R", ""));
        Assert.Equal(1, Db.GetWorldBossPlayerTelegraphState(boss.Id, "hero").AnsweredSeq);
        Assert.Equal(1, shown.Split(Loc.Get("world_boss.menu_brace")).Length - 1);
        Assert.Equal(2, shown.Split(Loc.Get("world_boss.braced_for", "Shadow Strike")).Length - 1);
        Assert.Contains(Loc.Get("world_boss.you_brace", "Shadow Strike"), shown);
    }

    [Theory]
    [InlineData("Shadow Strike", "brace")]
    [InlineData("Dark Pact", "interrupt")]
    public void BossBrace1321_PersonalTimerAndFreshSequence(string attack, string answer)
    {
        var now = DateTime.UtcNow;
        var boss = new WorldBossInfo
        {
            TelegraphSeq = 14, TelegraphId = attack, TelegraphLandsAt = now.AddSeconds(23),
            InterruptsDone = answer == "interrupt" ? 1 : 0, InterruptsNeeded = answer == "interrupt" ? 2 : 0
        };
        var state = new WorldBossCombatState();
        var mine = new WorldBossPlayerTelegraphState(1, 13, 14, answer, 14);
        var saved = WorldBossSystem.TelegraphPrompt(state, boss, _def, mine, now);
        Assert.Null(saved.Response);
        Assert.Contains(Loc.Get("world_boss.lands_in", 23), saved.Line);
        Assert.Contains(Loc.Get(answer == "brace" ? "world_boss.braced_for" : "world_boss.interrupted", attack), saved.Line);
        if (answer == "interrupt") Assert.Contains("1/2", saved.Line);
        var other = mine with { AnsweredSeq = 13 };
        Assert.NotNull(WorldBossSystem.TelegraphPrompt(state, boss, _def, other, now).Response);
        boss.TelegraphSeq++;
        Assert.NotNull(WorldBossSystem.TelegraphPrompt(state, boss, _def, mine, now).Response);
    }

    [Fact]
    public void BossQueued1321_OncePerExpiredSequenceWhileAwaitingServerTick()
    {
        var now = DateTime.UtcNow;
        var state = new WorldBossCombatState();
        var boss = new WorldBossInfo { TelegraphId = "Shadow Strike", TelegraphLandsAt = now, TelegraphSeq = 1 };
        var mine = new WorldBossPlayerTelegraphState(1, 0, 1, "brace", 1);
        string queued = Loc.Get("world_boss.telegraph_landing_now");
        foreach (long seq in new[] { 1L, 2L })
        {
            boss.TelegraphSeq = seq;
            var first = WorldBossSystem.TelegraphPrompt(state, boss, _def, mine, now);
            var second = WorldBossSystem.TelegraphPrompt(state, boss, _def, mine, now.AddSeconds(4));
            Assert.Contains(queued, first.Line);
            Assert.DoesNotContain(queued, second.Line);
            Assert.Null(first.Response);
            Assert.Null(second.Response);
        }
        boss.LastResolvedSeq = 2;
        Assert.Empty(WorldBossSystem.TelegraphPrompt(state, boss, _def, mine, now).Line);
    }
}
