using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class AurelionTrial1318Tests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static Character Hero(string name) => new()
    {
        Name1 = name, Name2 = name, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
        Level = 85, HP = 10000, MaxHP = 10000, BaseMaxHP = 10000,
        Strength = 400, BaseStrength = 400, Defence = 200, BaseDefence = 200,
        Dexterity = 100, BaseDexterity = 100, Agility = 100, BaseAgility = 100,
        Constitution = 150, BaseConstitution = 150, Mental = 80, Stamina = 100,
        CombatSpeed = CombatSpeed.Instant, MKills = 5
    };

    private static CombatEngine Engine(OldGodType god, MemoryStream output, string opening = "")
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes(opening + string.Concat(Enumerable.Repeat("A\n", 20)) + "P\nP\n\n"));
        var engine = new CombatEngine(new TerminalEmulator(input, output));
        engine.SeedRandomForTests(1310);
        engine.BossContext = new BossCombatContext
        {
            GodType = god, BossData = OldGodsData.GetGodBossData(god), AttacksPerRound = 1
        };
        return engine;
    }

    [Theory]
    [InlineData(OldGodType.Aurelion, SettlementBuffType.Militia, 3)]
    [InlineData(OldGodType.Aurelion, SettlementBuffType.DamageBonus, 2)]
    [InlineData(OldGodType.Terravok, SettlementBuffType.Militia, 2)]
    public async Task OnlyAurelionLeavesTheRosterOutsideAndPreservesPaidMilitia(
        OldGodType god, SettlementBuffType buff, int remaining)
    {
        var hero = Hero("Pilgrim");
        hero.SettlementBuffType = (int)buff;
        hero.SettlementBuffCombats = 3;
        var ally = Hero("Escort");
        var party = new List<Character> { ally };
        var output = new MemoryStream();
        var engine = Engine(god, output);
        var foe = new Monster { Name = "Sentinel", Level = 1, MaxHP = 1, HP = 1, Strength = 1 };
        var result = await engine.PlayerVsMonsters(hero, new() { foe }, party, offerMonkEncounter: false);
        Assert.Equal(CombatOutcome.Victory, result.Outcome);
        Assert.Same(ally, Assert.Single(party));
        string text = Encoding.UTF8.GetString(output.ToArray());
        if (god == OldGodType.Aurelion)
        {
            Assert.Empty(result.Teammates);
            Assert.DoesNotContain(Loc.Get("settlement.militia_name"), text);
        }
        else
        {
            Assert.Same(ally, Assert.Single(result.Teammates));
            Assert.Contains(Loc.Get("settlement.militia_name"), text);
        }
        Assert.Equal(remaining, hero.SettlementBuffCombats);
    }

    [Theory]
    [InlineData(OldGodType.Aurelion, "Sylvana", GodDomain.None)]
    [InlineData(OldGodType.Terravok, "Sylvana", GodDomain.Nature)]
    [InlineData(OldGodType.Aurelion, "Judicar", GodDomain.Law)]
    public async Task TheTrialWithholdsOnlyTheBeastAndKeepsItsDailyUse(OldGodType god, string patron, GodDomain expected)
    {
        var hero = Hero("Devotee");
        Assert.True(GodRegistry.SetWorshippedGod(hero, patron));
        hero.GodFavor = 80;
        FavorSystem.Bind(hero);
        hero.MiracleUsedToday = false;
        var engine = Engine(god, new MemoryStream());
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(engine, hero);
        var foe = new Monster { Name = "Guardian", Level = 85, MaxHP = 100000, HP = 100000, IsBoss = true };
        var result = new CombatResult { Player = hero, Monsters = new() { foe }, Teammates = new() };
        var offer = typeof(CombatEngine).GetMethod("MiracleOffered", Private)!;
        Assert.Equal(expected, offer.Invoke(engine, new object[] { hero, result.Monsters, result }));
        var action = new CombatAction { Type = CombatActionType.Miracle };
        await (Task)typeof(CombatEngine).GetMethod("ExecuteMiracle", Private)!
            .Invoke(engine, new object[] { hero, result.Monsters, action, result })!;
        Assert.Equal(expected != GodDomain.None, hero.MiracleUsedToday);
        Assert.Equal(expected == GodDomain.Nature, result.Teammates.Any(t => t.IsMiracleAlly));
    }

    [Theory]
    [InlineData(OldGodType.Aurelion, CharacterClass.Warrior)]
    [InlineData(OldGodType.Aurelion, CharacterClass.Magician)]
    [InlineData(OldGodType.Aurelion, CharacterClass.Cleric)]
    [InlineData(OldGodType.Terravok, CharacterClass.Warrior)]
    [InlineData(OldGodType.Manwe, CharacterClass.Cleric)]
    public async Task DefendDispelsOnlyTheTrialsDoom(OldGodType god, CharacterClass role)
    {
        var hero = Hero("Pilgrim");
        hero.Class = role;
        hero.CorruptionStacks = 2;
        var output = new MemoryStream();
        var engine = Engine(god, output);
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(engine, hero);
        var foe = new Monster { Name = "Sentinel", HP = 5000, MaxHP = 5000, IsBoss = true };
        var result = new CombatResult { Player = hero, Monsters = new() { foe }, Teammates = new() };
        var act = typeof(CombatEngine).GetMethod("ProcessPlayerActionMultiMonster", Private)!;
        Task Defend() => (Task)act.Invoke(engine, new object[]
        {
            new CombatAction { Type = CombatActionType.Defend }, hero, result.Monsters, result
        })!;
        string Text() => Encoding.UTF8.GetString(output.ToArray());
        await Defend();
        Assert.DoesNotContain(Loc.Get("combat.boss_doom_cleanse"), Text());
        typeof(CombatEngine).GetMethod("ApplyDoom", Private)!.Invoke(engine, new object[] { hero, 3 });
        Assert.Equal(3, hero.DoomCountdown);
        var tick = typeof(CombatEngine).GetMethod("ProcessDoomTick", Private)!;
        void Turn() => tick.Invoke(engine, new object[] { hero, result });
        Turn();
        Turn();
        Assert.Equal(1, hero.DoomCountdown);
        await Defend();
        Assert.True(hero.IsDefending);
        Assert.Equal(2, hero.CorruptionStacks);
        Assert.Equal(foe.MaxHP, foe.HP);
        bool solo = god == OldGodType.Aurelion;
        Assert.Equal(solo ? 0 : 1, hero.DoomCountdown);
        Assert.Equal(solo, Text().Contains(Loc.Get("combat.trial_doom_warning")));
        Assert.Equal(!solo, Text().Contains(Loc.Get("combat.doom_healer_warning")));
        Assert.Equal(solo, Text().Contains(Loc.Get("combat.boss_doom_cleanse")));
        Turn();
        Assert.Equal(solo, hero.IsAlive);
    }

    [Fact]
    public async Task PreviousMarksCannotReachTheTrialAndTrialMarksCannotLeakOut()
    {
        var hero = Hero("Pilgrim");
        hero.DoomCountdown = 1;
        hero.CorruptionStacks = 5;
        var engine = Engine(OldGodType.Aurelion, new MemoryStream());
        (int, int)? beforeFirstRound = null;
        engine.BossContext!.ApplyPlayerModifiers = c =>
        {
            beforeFirstRound = (c.DoomCountdown, c.CorruptionStacks);
            c.DoomCountdown = 3;
            c.CorruptionStacks = 2;
        };
        var foe = new Monster { Name = "Sentinel", Level = 1, MaxHP = 1, HP = 1, Strength = 1 };
        var result = await engine.PlayerVsMonsters(hero, new() { foe }, offerMonkEncounter: false);
        Assert.Equal(CombatOutcome.Victory, result.Outcome);
        Assert.Equal((0, 0), beforeFirstRound);
        Assert.Equal((0, 0), (hero.DoomCountdown, hero.CorruptionStacks));
    }

    [Theory]
    [InlineData(CharacterClass.Warrior)]
    [InlineData(CharacterClass.Barbarian)]
    [InlineData(CharacterClass.Sage)]
    public async Task NobodyAbsorbsAnAbsentAllysShareInTheTrial(CharacterClass role)
    {
        var hero = Hero("Pilgrim");
        hero.Class = role;
        hero.Defence = 0;
        var output = new MemoryStream();
        var engine = Engine(OldGodType.Aurelion, output);
        engine.BossContext!.TankAbsorptionRate = 0.6;
        engine.BossContext.AoEDamage = 900;
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(engine, hero);
        var foe = new Monster { Name = "Sentinel", HP = 5000, MaxHP = 5000, IsBoss = true };
        var result = new CombatResult { Player = hero, Monsters = new() { foe }, Teammates = new() };
        await (Task)typeof(CombatEngine).GetMethod("ProcessBossAoE", Private)!
            .Invoke(engine, new object[] { foe, hero, result })!;
        Assert.Equal(900, hero.MaxHP - hero.HP);
        string text = Encoding.UTF8.GetString(output.ToArray());
        Assert.DoesNotContain(Loc.Get("combat.tank_absorbs", hero.DisplayName, 60), text);
        Assert.DoesNotContain(Loc.Get("combat.no_tank_aoe"), text);
    }

    [Fact]
    public async Task ARepeatGroupAttemptStartsAndEndsWithoutBossMarks()
    {
        var leader = Hero("Pilgrim");
        var ally = Hero("Escort");
        var waiting = Hero("Lookout");
        waiting.WaitingAt = new WaitMark(95, "hall");
        foreach (var c in new[] { leader, ally, waiting })
        {
            c.DoomCountdown = 1;
            c.CorruptionStacks = 4;
        }
        var engine = Engine(OldGodType.Terravok, new MemoryStream());
        (int, int, int, int)? opening = null;
        engine.BossContext!.ApplyPlayerModifiers = c =>
        {
            opening = (c.DoomCountdown, c.CorruptionStacks, ally.DoomCountdown, ally.CorruptionStacks);
            c.DoomCountdown = ally.DoomCountdown = 3;
            c.CorruptionStacks = ally.CorruptionStacks = 2;
        };
        var foe = new Monster { Name = "Sentinel", Level = 1, MaxHP = 1, HP = 1, Strength = 1 };
        var result = await engine.PlayerVsMonsters(leader, new() { foe }, new() { ally, waiting }, offerMonkEncounter: false);
        Assert.Equal(CombatOutcome.Victory, result.Outcome);
        Assert.Equal((0, 0, 0, 0), opening);
        Assert.Equal((0, 0), (leader.DoomCountdown, leader.CorruptionStacks));
        Assert.Equal((0, 0), (ally.DoomCountdown, ally.CorruptionStacks));
        Assert.Equal((1, 4), (waiting.DoomCountdown, waiting.CorruptionStacks));
    }

    [Fact]
    public void TheFollowerVisitOwnsItsMarks()
    {
        var ally = Hero("Escort");
        ally.DoomCountdown = 1;
        ally.CorruptionStacks = 2;
        var first = new CombatEngine.FollowerFight(ally);
        first.Begin();
        Assert.Equal((0, 0), (ally.DoomCountdown, ally.CorruptionStacks));
        ally.DoomCountdown = 3;
        ally.CorruptionStacks = 1;
        first.Finish();
        Assert.Equal((0, 0), (ally.DoomCountdown, ally.CorruptionStacks));
        var second = new CombatEngine.FollowerFight(ally);
        second.Begin();
        ally.DoomCountdown = 2;
        ally.CorruptionStacks = 5;
        first.Finish();
        Assert.Equal((2, 5), (ally.DoomCountdown, ally.CorruptionStacks));
        second.Finish();
        Assert.Equal((0, 0), (ally.DoomCountdown, ally.CorruptionStacks));
    }

    [Theory]
    [InlineData(OldGodType.Aurelion)]
    [InlineData(OldGodType.Terravok)]
    public async Task OnlyTheTrialPausesAutoCombatForAnAnswer(OldGodType god)
    {
        var actor = Hero("Pilgrim");
        var output = new MemoryStream();
        var engine = Engine(god, output, "O\nD\n");
        engine.BossContext!.ChannelFrequency = 2;
        engine.BossContext.ChannelAbilityName = "Light";
        var foe = new Monster { Name = "Guardian", Level = 1, HP = 3000, MaxHP = 3000, Strength = 1, IsBoss = true };
        var result = await engine.PlayerVsMonsters(actor, new() { foe }, offerMonkEncounter: false);
        string text = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains(Loc.Get("combat.auto_running"), text);
        Assert.True(result.CurrentRound >= 2);
        bool trial = god == OldGodType.Aurelion;
        Assert.Equal(trial, text.Contains(Loc.Get("combat.auto_combat_off")));
        Assert.Equal(trial, text.Contains(Loc.Get("combat.boss_doom_cleanse")));
    }

    [Theory]
    [InlineData(OldGodType.Aurelion, 0)]
    [InlineData(OldGodType.Terravok, 3)]
    [InlineData(OldGodType.Manwe, 2)]
    public async Task OnlyThePartyFightsRollDoomBetweenChannels(OldGodType god, int rounds)
    {
        var actor = Hero("Pilgrim");
        var engine = Engine(god, new MemoryStream());
        engine.BossContext!.CurrentPhase = 3;
        engine.BossContext.DoomRounds = god == OldGodType.Manwe ? 2 : 3;
        engine.SeedRandomForTests(Enumerable.Range(0, 100).First(seed => new Random(seed).NextDouble() < 0.15));
        var foe = new Monster { Name = "Guardian", HP = 100, MaxHP = 1000, IsBoss = true };
        var result = new CombatResult { Player = actor, Monsters = new() { foe }, Teammates = new() };
        await (Task)typeof(CombatEngine).GetMethod("ProcessBossRoundMechanics", Private)!
            .Invoke(engine, new object[] { foe, actor, result, 7 })!;
        Assert.False(foe.IsChanneling);
        Assert.Equal(rounds, actor.DoomCountdown);
    }

    [Theory]
    [InlineData(OldGodType.Aurelion)]
    [InlineData(OldGodType.Terravok)]
    public async Task TheFirstChannelTeachesTheSoloResponse(OldGodType god)
    {
        var actor = Hero("Pilgrim");
        actor.Agility = actor.Dexterity = 1;
        var output = new MemoryStream();
        var engine = Engine(god, output);
        var fight = OldGodBossSystem.BuildBossFight(god, 4, BossDialogue.None, actor);
        engine.BossContext = fight.Context;
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(engine, actor);
        var foe = fight.Monster;
        var result = new CombatResult { Player = actor, Monsters = new() { foe }, Teammates = new() };
        Task Round(int n) => (Task)typeof(CombatEngine).GetMethod("ProcessBossRoundMechanics", Private)!
            .Invoke(engine, new object[] { foe, actor, result, n })!;
        Task Defend() => (Task)typeof(CombatEngine).GetMethod("ProcessPlayerActionMultiMonster", Private)!
            .Invoke(engine, new object[] { new CombatAction { Type = CombatActionType.Defend }, actor, result.Monsters, result })!;
        bool trial = god == OldGodType.Aurelion;
        await Round(3);
        Assert.False(foe.IsChanneling);
        Assert.Equal(0, actor.DoomCountdown);
        await Round(4);
        Assert.True(foe.IsChanneling);
        Assert.Equal(trial ? 3 : 0, actor.DoomCountdown);
        string text = Encoding.UTF8.GetString(output.ToArray());
        Assert.Equal(trial, text.Contains(Loc.Get("combat.trial_doom_warning")));
        Assert.Equal(!trial, text.Contains(Loc.Get("combat.channel_interrupt_hint")));
        await Round(5);
        Assert.True(foe.IsChanneling);
        await Defend();
        Assert.Equal(!trial, foe.IsChanneling);
        Assert.Equal(trial ? 0 : 1, foe.ChannelingRoundsLeft);
        Assert.Equal(0, actor.DoomCountdown);
        if (!trial) return;

        // Miss the interruption on the next channel. There is one turn left
        // to clear Doom, but Defend cannot undo a channel that already landed.
        await Round(8);
        Assert.Equal(3, actor.DoomCountdown);
        await Round(9);
        long before = actor.HP;
        await Round(10);
        Assert.False(foe.IsChanneling);
        Assert.True(actor.HP > 0 && actor.HP < before);
        Assert.Equal(1, actor.DoomCountdown);
        long after = actor.HP;
        await Defend();
        Assert.Equal(0, actor.DoomCountdown);
        Assert.Equal(after, actor.HP);
    }
}
