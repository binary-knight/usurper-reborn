using System;
using System.Collections.Generic;
using System.Threading.Channels;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private void LeaveAndRejoin()
    {
        var term = follower.RemoteTerminal;
        LeaveDungeon();
        follower.RemoteTerminal = term;
        follower.CombatInputChannel = Channel.CreateBounded<string>(1);
    }

    private void LeaveOnLastRead(params string[] keys)
    {
        TrackVisit();
        var stream = new LineStream(keys, i => { if (i == keys.Length - 1) LeaveAndRejoin(); });
        typeof(CombatEngine).GetField("terminal", Private)!.SetValue(engine, new TerminalEmulator(stream, leaderScreen));
    }

    private static void LearnSupportSpells(Character caster)
    {
        caster.Class = CharacterClass.Cleric;
        caster.Mana = caster.MaxMana = 500;
        caster.Wisdom = 60;
        caster.Spell = new List<List<bool>> { new() { true }, new() { true } };
        foreach (int level in new[] { 1, 2 })
            caster.SkillProficiencies[TrainingSystem.GetSpellSkillId(caster.Class, level)] = TrainingSystem.ProficiencyLevel.Legendary;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Quickbar_TargetKeepsIdentityWhenEarlierSlotLeaves(int spell)
    {
        var hero = result.Player;
        LearnSupportSpells(hero);
        hero.Quickbar[0] = SpellSystem.GetQuickbarId(spell);
        var chosen = result.Teammates[1];
        var next = new Character { Name2 = "Third", HP = 310, MaxHP = 400 };
        result.Teammates.Add(next);
        LeaveOnLastRead("1", "2");
        var pick = (Task<(CombatAction, bool)>)Combat("GetPlayerActionMultiMonster", hero, result.Monsters, result);
        var (action, _) = await pick.WaitAsync(TimeSpan.FromSeconds(3));
        typeof(CombatEngine).GetMethod("PruneDetachedFollowers", Private)!.Invoke(engine, null);
        await Combat("ExecuteSpellMultiMonster", hero, result.Monsters, action, result);
        if (spell == 1) Assert.True(chosen.HP > 310);
        else Assert.True(chosen.MagicACBonus > 0);
        Assert.Equal(310, next.HP);
        Assert.Equal(0, next.MagicACBonus);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task FollowerSpell_CannotReachANewVisitOrTheNextSlot(int spell)
    {
        TrackVisit();
        var caster = result.Teammates[1];
        LearnSupportSpells(caster);
        var next = new Character { Name2 = "Third", HP = 310, MaxHP = 400 };
        result.Teammates.Add(next);
        var turn = Combat("ProcessGroupedPlayerTurn", caster, result.Player, result.Monsters, result);
        Assert.True(caster.IsAwaitingCombatInput);
        LeaveAndRejoin();
        caster.CombatInputChannel!.Writer.TryWrite($"C{spell}T3");
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(310, follower.HP);
        Assert.Equal(0, follower.MagicACBonus);
        Assert.Equal(310, next.HP);
        Assert.Equal(0, next.MagicACBonus);
        if (spell == 1) Assert.True(caster.HP > 310);
        else Assert.True(caster.MagicACBonus > 0);
    }

    [Theory]
    [InlineData("health")]
    [InlineData("mana")]
    [InlineData("spell")]
    public async Task AidMenu_QuittingBeforeConfirmationCancelsCost(string method)
    {
        var hero = result.Player;
        if (method == "spell") LearnSupportSpells(hero);
        hero.Healing = method == "health" ? 1 : 0;
        hero.ManaPotions = method == "mana" ? 1 : 0;
        follower.MaxMana = 100;
        follower.Mana = 0;
        var before = (hero.Healing, hero.ManaPotions, hero.Mana);
        LeaveOnLastRead("1", "1", "1");
        var aid = (Task<CombatAction?>)Combat("HandleHealAlly", hero, result.Monsters);
        Assert.Null(await aid.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(before, (hero.Healing, hero.ManaPotions, hero.Mana));
        Assert.Equal(310, follower.HP);
        Assert.Equal(0, follower.Mana);
        Assert.Null(follower.ActiveFollowerFight);
    }

    [Fact]
    public async Task HealingElixir_RechecksSelectionAfterTheRead()
    {
        LeaveOnLastRead("1");
        var elixir = new ClassAbilityResult { AbilityUsed = ClassAbilitySystem.GetAbility("healing_elixir"), Healing = 30 };
        await Combat("ApplyAbilityEffectsMultiMonster", result.Player, result.Monsters[0], result.Monsters, elixir, result);
        Assert.Equal(310, follower.HP);
        Assert.Equal(340, result.Player.HP);
    }

    [Fact]
    public void ExistingEmpathicLink_CannotDamageADepartedCaster()
    {
        TrackVisit();
        var hero = result.Player;
        hero.EmpathicLinkCaster = follower;
        hero.EmpathicLinkRounds = 4;
        LeaveAndRejoin();
        Assert.Equal(50, engine.ShareLinkedHit(hero, 50, result, CombatEventKind.Ability));
        Assert.Equal(310, follower.HP);
    }

    [Fact]
    public async Task LethalBossHit_HandsDeathToFollowerBeforeTheDisplayPause()
    {
        TrackVisit();
        follower.HP = 1;
        engine.BossContext = new BossCombatContext { AoEFrequency = 2, AoEDamage = 50 };
        result.Player.CombatSpeed = CombatSpeed.Fast;
        Pacing.Disabled = false;
        try
        {
            var round = Combat("ProcessBossRoundMechanics", result.Monsters[0], result.Player, result, 2);
            bool marked = follower.PendingGroupDeath != null;
            await round;
            Assert.True(marked);
            Assert.False(follower.IsDowned);
            Assert.Null(follower.ActiveFollowerFight);
        }
        finally { Pacing.Disabled = true; }
    }

    [Fact]
    public async Task BossRound_QuittingDuringPhaseDialogueSkipsDamageAndDoom()
    {
        TrackVisit();
        LeaveAndRejoin();
        follower.DoomCountdown = 2;
        engine.BossContext = new BossCombatContext { AoEFrequency = 2, AoEDamage = 50 };
        await Combat("ProcessBossRoundMechanics", result.Monsters[0], result.Player, result, 2);
        Assert.True(result.Player.HP < 310);
        Assert.Equal(310, follower.HP);
        Assert.Equal(2, follower.DoomCountdown);
    }
}
