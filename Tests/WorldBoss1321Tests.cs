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

    [Theory]
    [InlineData("en", false)]
    [InlineData("hu", false)]
    [InlineData("en", true)]
    [InlineData("hu", true)]
    public void BossMenu1321_ListAndResponseFitTheScreen(string lang, bool reader)
    {
        bool previous = GameConfig.ScreenReaderMode;
        try
        {
            GameConfig.Language = lang;
            GameConfig.ScreenReaderMode = reader;
            using var output = new MemoryStream();
            Invoke("ShowWorldBossActionMenu", new TerminalEmulator(Stream.Null, output), Hero(),
                WorldBossSystem.FindAbility(_def, "Shadow Strike")!);
            var text = Text(output);
            Assert.All(text.Split('\n'), row => Assert.True(row.Length <= 79, row));
            var flat = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            Assert.Contains(Loc.Get(reader ? "world_boss.menu_ability_sr" : "world_boss.menu_ability").Trim(), flat);
            Assert.Contains(Loc.Get("world_boss.menu_brace"), flat);
        }
        finally { GameConfig.ScreenReaderMode = previous; }
    }

    [Theory]
    [InlineData("L")]
    [InlineData("1")]
    [InlineData("9")]
    public async Task BossList1321_NumberOpensAllAbilitiesAndAllowsElevenDespiteReassignedBar(string key)
    {
        var hero = Hero();
        hero.Class = CharacterClass.Paladin;
        hero.Quickbar[0] = "rally";
        hero.Quickbar[8] = "rally";
        var available = ClassAbilitySystem.GetAvailableAbilities(hero);
        var eleven = available[10];
        Assert.True(eleven.Cooldown > 0);
        var state = new WorldBossCombatState();
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream("11\n"u8.ToArray()), output);
        Invoke("ShowWorldBossActionMenu", term, hero, null!);
        await (Task<long>)Invoke("ProcessPlayerAction", key, hero, term, _def, new WorldBossRuntimeData(), new Random(33), state)!;
        var shown = Text(output);
        Assert.Contains("open the ability list", string.Join(" ", shown.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Contains($"[11] {eleven.DisplayName}", shown);
        Assert.Equal(eleven.Cooldown, state.AbilityCooldowns[eleven.Id]);
        Assert.DoesNotContain("rally", state.AbilityCooldowns.Keys);
        Assert.Equal("rally", hero.Quickbar[8]);
    }

    [Theory]
    [InlineData("C6", "world_boss.cast_hint")]
    [InlineData("C6T2", "world_boss.cast_hint")]
    [InlineData("Atack", "ui.invalid_choice_retry")]
    [InlineData("0", "ui.invalid_choice_retry")]
    [InlineData("X", "ui.invalid_choice_retry")]
    public async Task BossCommand1321_TypoDoesNotAttackOrSpendTheRound(string command, string hint)
    {
        var hero = Hero();
        var boss = await Spawn();
        string text = await Fight(hero, boss, WorldKeys(command, "R", ""));
        Assert.Contains(Loc.Get(hint), text);
        Assert.DoesNotContain("You strike", text);
        Assert.DoesNotContain(Loc.Get("world_boss.round", 2), text);
        Assert.Equal(255, hero.HP);
        Assert.Equal(500, hero.Mana);
        Assert.Equal(boss.MaxHP, (await Db.GetWorldBossById(boss.Id))!.CurrentHP);
    }

    [Theory]
    [InlineData("C", "0")]
    [InlineData("C", "Q")]
    [InlineData("L", "999")]
    [InlineData("L", "Q")]
    [InlineData("9", "")]
    public async Task BossListExit1321_CancelAndInvalidNumbersKeepTheAction(string command, string pick)
    {
        var hero = Hero();
        var boss = await Spawn();
        string text = await Fight(hero, boss, WorldKeys(command, pick, "R", ""));
        Assert.DoesNotContain(Loc.Get("world_boss.round", 2), text);
        Assert.Equal(255, hero.HP);
        Assert.Equal(500, hero.Mana);
        Assert.Equal(boss.MaxHP, (await Db.GetWorldBossById(boss.Id))!.CurrentHP);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    public async Task BossAttack1321_EnterAndAStillStrikeOnce(string key)
    {
        var hero = Hero();
        hero.HP = hero.MaxHP = 10000;
        var boss = await Spawn();
        string shown = await Fight(hero, boss, WorldKeys(key, "R", ""));
        Assert.Equal(1, shown.Split("You strike").Length - 1);
        Assert.True((await Db.GetWorldBossById(boss.Id))!.CurrentHP < boss.MaxHP);
    }

    [Fact]
    public async Task BossCast1321_TwoStepCastAfterMistypedCommandSpendsOnlyOneRound()
    {
        var hero = Hero();
        hero.HP = hero.MaxHP = 10000;
        while (hero.Spell.Count < 6) hero.Spell.Add(new() { true, false });
        var boss = await Spawn();
        string shown = await Fight(hero, boss, WorldKeys("C6", "C", "6", "R", ""));
        Assert.True(hero.Mana < 500, shown);
        Assert.DoesNotContain("You strike", shown);
        Assert.Contains(Loc.Get("world_boss.round", 2), shown);
        Assert.DoesNotContain(Loc.Get("world_boss.round", 3), shown);
    }

    [Theory]
    [InlineData("C6")]
    [InlineData("9")]
    public async Task BossRetry1321_StillGuardsTheEncounterWhenTheBossDies(string key)
    {
        var hero = Hero();
        var boss = await Spawn();
        var keys = new Input(1, () => Db.RecordWorldBossDamage(boss.Id, "ally", boss.MaxHP, 35), key, "1", "R", "");
        var shown = await Fight(hero, boss, keys);
        Assert.Contains(Loc.Get("world_boss.already_defeated", _def.Name), shown);
        Assert.Contains(Loc.Get("world_boss.rounds_fought", 0), shown);
        Assert.Equal(255, hero.HP);
        Assert.Equal(500, hero.Mana);
    }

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
