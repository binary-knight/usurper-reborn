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

    private static string BossPick(Character hero, string id) =>
        (ClassAbilitySystem.GetAvailableAbilities(hero).FindIndex(a => a.Id == id) + 1).ToString();

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public async Task BossStamina1321_RealVisitStartsFullChargesAndRegeneratesOnce(int previous)
    {
        var hero = Hero();
        hero.Class = CharacterClass.Paladin;
        hero.HP = hero.MaxHP = 20000;
        hero.Stamina = 30;
        hero.CurrentCombatStamina = Math.Min(previous, hero.MaxCombatStamina);
        long full = hero.MaxCombatStamina;
        var probe = Hero();
        probe.Class = hero.Class;
        probe.Stamina = hero.Stamina;
        probe.InitializeCombatStamina();
        var ability = ClassAbilitySystem.GetAbility("holy_avenger")!;
        int cost = ClassAbilitySystem.GetEffectiveStaminaCost(ability);
        Assert.True(probe.SpendStamina(cost));
        int recovery = probe.RegenerateCombatStamina();
        string pick = BossPick(hero, ability.Id);
        string text = await Fight(hero, await Spawn(), WorldKeys("L", pick, "L", pick, "L", "Q", "R", ""));
        Assert.Contains(Loc.Get("combat.ability_stamina", full, full).Trim(), text);
        Assert.Contains(Loc.Get("ability.cost_st", cost), text);
        Assert.Equal(1, text.Split(Loc.Get("combat.stamina_spent", cost, full - cost, full)).Length - 1);
        Assert.Contains(Loc.Get("combat.ability_tag_cooldown", ability.Cooldown - 1).Trim(), text);
        Assert.Contains(Loc.Get("combat.ability_stamina", full - cost + recovery, full).Trim(), text);
        Assert.Equal(probe.CurrentCombatStamina, hero.CurrentCombatStamina);
        Assert.DoesNotContain(Loc.Get("world_boss.round", 3), text);
    }

    [Theory]
    [InlineData(0, 40)]
    [InlineData(7, 47)]
    [InlineData(26, 50)]
    public async Task BossRally1321_SpendsBeforeRestoringOnlyWhatFits(int missing, int actual)
    {
        var hero = Hero();
        hero.CurrentCombatStamina = hero.MaxCombatStamina - missing;
        using var output = new MemoryStream();
        string pick = BossPick(hero, "rally");
        var term = new TerminalEmulator(WorldKeys(pick), output);
        var state = new WorldBossCombatState();
        await (Task<long>)Invoke("ProcessPlayerAction", "L", hero, term, _def, new WorldBossRuntimeData(), new Random(33), state)!;
        Assert.Equal(hero.MaxCombatStamina - missing - 40 + actual, hero.CurrentCombatStamina);
        Assert.Contains(Loc.Get("combat.rally_self", actual), Text(output));
        Assert.Contains("rally", state.AbilityCooldowns.Keys);
    }

    [Fact]
    public async Task BossMana1321_NoAffordableAbilityDoesNotReadAnotherKey()
    {
        var hero = Hero();
        hero.Class = CharacterClass.MysticShaman;
        hero.Mana = hero.CurrentCombatStamina = 0;
        var state = new WorldBossCombatState();
        using var output = new MemoryStream();
        var input = new Input(0, () => throw new IOException("read past an empty list"), "A");
        var term = new TerminalEmulator(input, output);
        long damage = await (Task<long>)Invoke("ProcessPlayerAction", "L", hero, term, _def, new WorldBossRuntimeData(), new Random(33), state)!;
        Assert.True(damage < 0);
        Assert.Contains(Loc.Get("world_boss.all_on_cooldown"), Text(output));
        Assert.DoesNotContain(Loc.Get("world_boss.use_which_ability"), Text(output));
    }

    [Theory]
    [InlineData("healing_totem", "en")]
    [InlineData("lightning_bolt", "hu")]
    public async Task BossMana1321_SuccessSpendsEachListedResourceOnce(string id, string lang)
    {
        GameConfig.Language = lang;
        var hero = Hero();
        hero.Class = CharacterClass.MysticShaman;
        var ability = ClassAbilitySystem.GetAbility(id)!;
        int stamina = ClassAbilitySystem.GetEffectiveStaminaCost(ability);
        hero.Mana = ability.ManaCost;
        var state = new WorldBossCombatState();
        using var output = new MemoryStream();
        var term = new TerminalEmulator(WorldKeys(BossPick(hero, id)), output);
        long damage = await (Task<long>)Invoke("ProcessPlayerAction", "L", hero, term, _def, new WorldBossRuntimeData(), new Random(33), state)!;
        Assert.True(damage >= 0, Text(output));
        Assert.Equal(0, hero.Mana);
        Assert.Equal(500 - stamina, hero.CurrentCombatStamina);
        Assert.Equal(ability.Cooldown, state.AbilityCooldowns[id]);
        string shown = Text(output);
        Assert.Contains(Loc.Get("ability.cost_mp", ability.ManaCost), shown);
        if (stamina > 0) Assert.Contains(Loc.Get("ability.cost_st", stamina), shown);
        Assert.Equal(2, shown.Split(Loc.Get("combat.shaman_mana_cost", ability.ManaCost, 0, hero.MaxMana).Trim()).Length);
        Assert.All(shown.Split('\n'), row => Assert.True(row.Length <= 79, row));
    }

    [Theory]
    [InlineData("healing_totem", false)]
    [InlineData("lightning_bolt", false)]
    [InlineData("lightning_bolt", true)]
    public async Task BossMana1321_ShortBeforeOrDuringChoiceRetainsTheTurn(string id, bool during)
    {
        var hero = Hero();
        hero.Class = CharacterClass.MysticShaman;
        int cost = ClassAbilitySystem.GetAbility(id)!.ManaCost;
        hero.Mana = during ? cost : cost - 1;
        var state = new WorldBossCombatState();
        using var output = new MemoryStream();
        var input = new Input(during ? 0 : -1, () =>
        {
            hero.Mana--;
            return Task.CompletedTask;
        }, BossPick(hero, id));
        var term = new TerminalEmulator(input, output);
        long damage = await (Task<long>)Invoke("ProcessPlayerAction", "L", hero, term, _def, new WorldBossRuntimeData(), new Random(33), state)!;
        Assert.True(damage < 0, Text(output));
        Assert.Equal(cost - 1, hero.Mana);
        Assert.Equal(500, hero.CurrentCombatStamina);
        Assert.Equal(0, hero.Statistics.TotalAbilitiesUsed);
        Assert.Empty(state.AbilityCooldowns);
        string reason = during ? "combat.shaman_not_enough_mana" : "combat.ability_tag_need_mana_have";
        Assert.Contains(Loc.Get(reason, cost, cost - 1).Trim(), Text(output));
    }

    [Theory]
    [InlineData("cooldown")]
    [InlineData("empty")]
    [InlineData("cancel")]
    public async Task BossNoCharge1321_UnusableOrCancelledAbilityCostsNothing(string reason)
    {
        var hero = Hero();
        hero.CurrentCombatStamina = reason == "empty" ? 0 : 100;
        long start = hero.CurrentCombatStamina;
        var state = new WorldBossCombatState();
        if (reason == "cooldown") state.AbilityCooldowns["rally"] = 2;
        using var output = new MemoryStream();
        string pick = reason == "cancel" ? "Q" : BossPick(hero, "rally");
        var term = new TerminalEmulator(WorldKeys(pick), output);
        long damage = await (Task<long>)Invoke("ProcessPlayerAction", "L", hero, term, _def, new WorldBossRuntimeData(), new Random(33), state)!;
        Assert.True(damage < 0);
        Assert.Equal(start, hero.CurrentCombatStamina);
        Assert.Equal(255, hero.HP);
        Assert.Equal(500, hero.Mana);
        Assert.Equal(reason == "cooldown" ? 1 : 0, state.AbilityCooldowns.Count);
    }

    [Fact]
    public async Task BossNoCharge1321_KilledDuringSelectionDoesNotCharge()
    {
        var hero = Hero();
        hero.CurrentCombatStamina = 0;
        var boss = await Spawn();
        var input = new Input(1, () => Db.RecordWorldBossDamage(boss.Id, "ally", boss.MaxHP, 35),
            "L", BossPick(hero, "rally"), "");
        string shown = await Fight(hero, boss, input);
        Assert.Contains(Loc.Get("world_boss.rounds_fought", 0), shown);
        Assert.Equal(hero.MaxCombatStamina, hero.CurrentCombatStamina);
        Assert.DoesNotContain(Loc.Get("combat.rally_self", 40), shown);
        Assert.Equal(255, hero.HP);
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
