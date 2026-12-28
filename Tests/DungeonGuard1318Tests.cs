using System;
using System.Collections.Generic;
using UsurperRemake.UI;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private CombatResult GuardParty(int floor = 50)
    {
        result.Teammates.RemoveAt(1);
        result.Player.Class = CharacterClass.Ranger;
        result.Player.ArmPow = follower.ArmPow = DungeonBalance.ArmorTarget(floor);
        result.Monsters[0].RoomFloor = floor;
        return new CombatResult
        {
            GuardFloor = engine.GuardFloorFor(result.Monsters, storyFight: false),
            Player = result.Player, Teammates = result.Teammates, Monsters = result.Monsters
        };
    }

    [Fact]
    public async Task DeepFloorBossTurns_OneActionUntilRoundFourThenTwoOrThreeWithAdvanceNotice()
    {
        lead.Context!.InitializeSystems();
        foreach (var (floor, actions) in new[] { (69, 1), (70, 2), (84, 2), (85, 3), (99, 3) })
        {
            var boss = new Monster { Name = "Ogre", Level = 10, HP = 50000, MaxHP = 50000, IsBoss = true, IsActive = true };
            var monsters = new List<Monster> { boss };
            DungeonBalance.PrepareRoom(floor, monsters, null);
            // Combat recalculates MaxHP from base stats. A knockout ends the boss's turn early.
            result.Player.HP = result.Player.MaxHP = result.Player.BaseMaxHP = 50000;
            using var output = new MemoryStream();
            string strike = Loc.Get("combat.monster_attacks", MonsterNames.Display(boss));
            var attacksAtPrompt = new List<int>();
            var prompt = new LineStream(new[] { "D", "D", "D", "D", "D" }, i =>
            {
                attacksAtPrompt.Add(Plain(output).Split(strike).Length - 1);
                if (i == 4) throw new IOException("fifth round");
            });
            var fight = new CombatEngine(new TerminalEmulator(prompt, output));
            fight.SeedRandomForTests(1318);
            var end = await Assert.ThrowsAsync<IOException>(() =>
                fight.PlayerVsMonsters(result.Player, monsters, null, offerMonkEncounter: false));
            Assert.Equal("fifth round", end.Message);
            var text = Plain(output);
            Assert.True(result.Player.HP > 1);
            Assert.Equal(new[] { 0, 1, 2, 3, 3 + actions }, attacksAtPrompt);
            string notice = Loc.Get("combat.floor_boss_actions", 4, actions);
            if (actions > 1)
            {
                Assert.Contains(notice, text);
                Assert.True(text.IndexOf(notice, StringComparison.Ordinal) < text.IndexOf(strike, StringComparison.Ordinal));
            }
            else Assert.DoesNotContain(notice, text);
        }
    }

    [Fact]
    public void DeepFloorBossNotice_OnlyTheRoomBossAndInBothPlayersLanguages()
    {
        var party = GuardParty(85);
        var boss = party.Monsters[0];
        Assert.Null(engine.WarnFloorBoss(party).Boss);
        boss.IsBoss = true;
        boss.RoomFloor = 0;
        Assert.Null(engine.WarnFloorBoss(party).Boss);
        boss.RoomFloor = 85;
        engine.BossContext = new BossCombatContext { GodType = OldGodType.Aurelion };
        Assert.Null(engine.WarnFloorBoss(party).Boss);
        engine.BossContext = null;

        var warning = engine.WarnFloorBoss(party);
        Assert.Same(boss, warning.Boss);
        Assert.Equal(3, warning.Actions);
        string en = Loc.GetIn("en", "combat.floor_boss_actions", 4, 3);
        string hu = Loc.GetIn("hu", "combat.floor_boss_actions", 4, 3);
        Assert.NotEqual(en, hu);
        Assert.InRange(en.Length, 1, 79);
        Assert.InRange(hu.Length, 1, 79);
        Assert.Equal(2, Plain(leaderScreen).Split(en).Length);
        Assert.Equal(2, UIHelper.StripAnsi(string.Join("\n", actor.IncomingMessages)).Split(hu).Length);
    }

    [Theory]
    [InlineData(19, false)]
    [InlineData(20, true)]
    [InlineData(25, true)]
    [InlineData(50, true)]
    public async Task GuardTurn_TheFollowersDefendTakesEffectBeforeTheFirstEnemyAttack(int floor, bool cover)
    {
        lead.Context!.InitializeSystems();
        var party = GuardParty();
        var monster = party.Monsters[0];
        monster.Level = 1;
        monster.RoomFloor = 0;
        DungeonBalance.PrepareRoom(floor, party.Monsters, party.Teammates);
        party.Player.ArmPow = 500;
        follower.Class = CharacterClass.Magician;
        var input = new LineStream(new[] { "D", "D" }, i =>
        {
            if (i == 1) throw new IOException("next round");
        });
        screen.OnWrite = _ =>
        {
            if (!follower.IsAwaitingCombatInput) return;
            screen.OnWrite = null;
            follower.CombatInputChannel!.Writer.TryWrite("D");
        };
        var fight = new CombatEngine(new TerminalEmulator(input, leaderScreen));
        fight.SeedRandomForTests(1318);
        var end = await Assert.ThrowsAsync<IOException>(() =>
            fight.PlayerVsMonsters(party.Player, party.Monsters, party.Teammates, offerMonkEncounter: false));
        Assert.Equal("next round", end.Message);
        var message = Loc.Get("combat.guard_set", follower.DisplayName, DungeonBalance.ArmorTarget(floor));
        if (cover) Assert.Contains(message, Plain(leaderScreen));
        else Assert.DoesNotContain(message, Plain(leaderScreen));
        // The hint is of the first Old God, so it is not shown below his floor.
        Assert.Equal(cover && floor <= 25, HintSystem.Instance.HasSeenHint(HintSystem.HINT_DUNGEON_PARTY, party.Player.HintsShown));
    }

    [Fact]
    public void GuardNotice_AnnouncesChangesOnceInEachPlayersLanguage()
    {
        var party = GuardParty();
        engine.UpdateRoundGuard(party, 1);
        engine.UpdateRoundGuard(party, 2);
        follower.HP = 10;
        engine.UpdateRoundGuard(party, 3);
        engine.UpdateRoundGuard(party, 4);

        void Check(string text, string lang)
        {
            var set = Loc.GetIn(lang, "combat.guard_set", follower.DisplayName, 2100);
            var lost = Loc.GetIn(lang, "combat.guard_missing", DungeonBalance.GuardHealthPercent);
            Assert.Contains(set, text);
            Assert.Contains(lost, text);
            Assert.Equal(2, text.Split(set).Length);
            Assert.Equal(2, text.Split(lost).Length);
            Assert.True(text.IndexOf(set, StringComparison.Ordinal) < text.IndexOf(lost, StringComparison.Ordinal));
        }
        Check(Plain(leaderScreen), "en");
        Check(UIHelper.StripAnsi(string.Join("\n", actor.IncomingMessages)), "hu");
    }

    [Fact]
    public void GuardFloor_OrdinaryRoomsIncludingFloor25AndTheLaterGuardians()
    {
        var enemy = result.Monsters[0];
        enemy.Level = 100;
        Assert.Equal(0, engine.GuardFloorFor(result.Monsters, false));
        enemy.RoomFloor = 19;
        Assert.Equal(0, engine.GuardFloorFor(result.Monsters, false));
        for (int floor = 20; floor <= 25; floor++)
        {
            enemy.RoomFloor = floor;
            Assert.Equal(floor, engine.GuardFloorFor(result.Monsters, false));
            Assert.Equal(0, engine.GuardFloorFor(result.Monsters, true));
        }
        enemy.RoomFloor = 0;
        foreach (var god in OldGodsData.GetAllOldGods())
        {
            engine.BossContext = new BossCombatContext { BossData = god, GodType = god.Type };
            Assert.Equal(god.Type == OldGodType.Maelketh ? 0 : god.DungeonFloor, engine.GuardFloorFor(result.Monsters, false));
        }
        engine.BossContext = OldGodBossSystem.BetrayalContext(OldGodsData.GetNocturaBetrayal());
        Assert.Equal(0, engine.GuardFloorFor(result.Monsters, true));
        Assert.Null(engine.ChooseRoundGuard(result));
    }

    [Fact]
    public void GuardSelection_HealBeforeTheEnemyTurnOrSpendAnActionDefending()
    {
        var party = GuardParty();
        var hero = party.Player;
        follower.HP = 279;
        Assert.Null(engine.ChooseRoundGuard(party));
        follower.HP++;
        Assert.Same(follower, engine.ChooseRoundGuard(party));
        hero.IsDefending = true;
        hero.ArmPow++;
        Assert.Same(hero, engine.ChooseRoundGuard(party));
        hero.IsDefending = false;
        follower.HP = 1;
        follower.Class = CharacterClass.Magician;
        follower.IsDefending = true;
        Assert.Same(follower, engine.ChooseRoundGuard(party));
        follower.IsDefending = false;
        follower.HP = follower.MaxHP;
        Assert.Null(engine.ChooseRoundGuard(party));
        follower.Class = CharacterClass.Tidesworn;
        Assert.Same(follower, engine.ChooseRoundGuard(party));
        hero.HP = 0;
        Assert.Null(engine.ChooseRoundGuard(party));
    }

    [Fact]
    public void GuardBeast_TheWarriorMarkerOnAPetCannotSupplyATankOrASecondFighter()
    {
        var party = GuardParty();
        var pet = new Character { IsPet = true, Class = CharacterClass.Warrior, ArmPow = 1500, HP = 600, MaxHP = 600 };
        party.Teammates.Add(pet);
        Assert.Same(follower, engine.ChooseRoundGuard(party));
        Assert.Null(CombatEngine.AreaGuard(party.Monsters[0], new() { party.Player, pet }));
        follower.HP = 0;
        party.Player.IsDefending = true;
        Assert.Null(engine.ChooseRoundGuard(party));
    }

    [Fact]
    public void GuardArmor_FirstTargetStaysThroughFloor25AndPartialGearStillHelps()
    {
        var party = GuardParty(25);
        for (int floor = 20; floor <= 25; floor++)
            Assert.Equal(350, DungeonBalance.ArmorTarget(floor));
        Assert.Equal(1029, DungeonBalance.ArmorTarget(30));
        Assert.Equal(1707, DungeonBalance.ArmorTarget(40));
        Assert.Equal(2330, DungeonBalance.ArmorTarget(65));
        Assert.Equal(2570, DungeonBalance.ArmorTarget(75));
        Assert.Equal(3150, DungeonBalance.ArmorTarget(82));
        Assert.Equal(3590, DungeonBalance.ArmorTarget(100));

        var hero = party.Player;
        hero.ArmPow = 350;
        follower.ArmPow = 175;
        party.RoundGuard = engine.ChooseRoundGuard(party);
        Assert.Equal(170, engine.ShareLinkedHit(hero, 260, party, CombatEventKind.Basic));
        follower.ArmPow = 350;
        Assert.Equal(80, engine.ShareLinkedHit(hero, 260, party, CombatEventKind.Basic));
    }

    [Fact]
    public void GuardArmor_BothSuitsMatterAndOnlyTheExcessIsReduced()
    {
        var party = GuardParty();
        var hero = party.Player;
        party.RoundGuard = engine.ChooseRoundGuard(party);
        long Hit(long damage) => engine.ShareLinkedHit(hero, damage, party, CombatEventKind.Basic);
        Assert.Equal(2100, DungeonBalance.ArmorTarget(50));
        Assert.Equal(0, Hit(0));
        Assert.Equal(28, Hit(28));
        Assert.Equal(28, Hit(260));
        hero.ArmPow = 0;
        Assert.Equal(63, Hit(260));
        hero.ArmPow = 4200;
        follower.ArmPow = 1050;
        Assert.Equal(231, Hit(260)); // half the target stops one eighth of the excess
        follower.ArmPow = 0;
        Assert.Equal(260, Hit(260));
        follower.ArmPow = 4200;
        Assert.Equal(28, Hit(260));
    }

    [Theory]
    [InlineData(25, 170)]
    [InlineData(30, 122)]
    [InlineData(35, 70)]
    [InlineData(50, 70)]
    [InlineData(65, 100)]
    [InlineData(80, 130)]
    [InlineData(100, 130)]
    public void GuardDepth_HeavyHitsReachEvenTwoFullyArmoredFighters(int floor, long taken)
    {
        var party = GuardParty(floor);
        party.Player.MaxHP = 1000;
        party.RoundGuard = engine.ChooseRoundGuard(party);
        Assert.Equal(taken, engine.ShareLinkedHit(party.Player, 350, party, CombatEventKind.Basic));
    }

    [Fact]
    public void GuardPressure_OnlyDuringAnActiveEnrage()
    {
        var party = GuardParty();
        party.RoundGuard = engine.ChooseRoundGuard(party);
        engine.BossContext = new BossCombatContext { IsEnraged = true };
        var god = party.Monsters[0];
        god.IsBoss = god.EnrageHeld = true;
        long Hit() => engine.ShareLinkedHit(party.Player, 260, party, CombatEventKind.Ability);
        Assert.Equal(106, Hit());
        typeof(CombatEngine).GetMethod("TakeBackEnrage", Private)!.Invoke(engine, new object[] { god });
        Assert.Equal(28, Hit());
    }

    [Fact]
    public void GuardHit_OnceBeforeLinkAndLostWhenTheGuardCannotAct()
    {
        var party = GuardParty();
        var hero = party.Player;
        party.RoundGuard = engine.ChooseRoundGuard(party);
        var caster = new Character { HP = 400, MaxHP = 400 };
        hero.EmpathicLinkCaster = caster;
        hero.EmpathicLinkRounds = 2;
        long Hit() => engine.ShareLinkedHit(hero, 260, party, CombatEventKind.Ability);
        follower.HP = 250;
        Assert.Equal(14, Hit());
        Assert.Equal(386, caster.HP);
        Assert.Null(engine.ChooseRoundGuard(party));
        hero.EmpathicLinkRounds = 0;
        follower.HP = 0;
        Assert.Equal(260, Hit());
        follower.HP = 400;
        follower.ApplyStatus(StatusEffect.Stunned, 2);
        Assert.Equal(260, Hit());
        Assert.Null(engine.ChooseRoundGuard(party));
    }

    [Fact]
    public void OldGodParty_HumanAllyCountsUntilWithdrawalOrDetachment()
    {
        TrackVisit();
        var party = GuardParty();
        Assert.True(follower.IsGroupedPlayer);
        Assert.False(engine.FightingAlone());
        party.CurrentRound = 5;
        engine.BossContext = new BossCombatContext();
        long Strike() => (long)typeof(CombatEngine).GetMethod("ApplyBossAbilityDamageToPlayer", Private)!
            .Invoke(engine, new object[] { party.Monsters[0], party.Player, 100L, "Final Stand", party })!;
        long grouped = Strike();
        Assert.Equal(DifficultySystem.ApplyMonsterDamageMultiplier(100), grouped);
        follower.WaitingAt = new WaitMark(50, "hall");
        Assert.True(engine.FightingAlone());
        Assert.Null(engine.ChooseRoundGuard(party));
        Assert.True(Strike() < grouped);
        follower.WaitingAt = null;
        follower.Lifecycle = AllyLifecycle.Downed;
        Assert.True(engine.FightingAlone());
        follower.Lifecycle = AllyLifecycle.Active;
        party.RoundGuard = engine.ChooseRoundGuard(party);
        Assert.Same(follower, party.RoundGuard);
        LeaveAndRejoin();
        Assert.True(engine.FightingAlone());
        Assert.Null(engine.ChooseRoundGuard(party));
        Assert.Equal(280, engine.ShareLinkedHit(party.Player, 280, party, CombatEventKind.Basic));
    }

    [Fact]
    public async Task GuardBlast_OneWarningThenRisingDamageEvenAfterDispel()
    {
        var party = GuardParty();
        var hero = party.Player;
        hero.Defence = follower.Defence = 0;
        var ctx = new BossCombatContext
        {
            EnrageRound = 25, AoEFrequency = 3, AoEDamage = 40,
            TankAbsorptionRate = 0.5, IsEnraged = true
        };
        engine.BossContext = ctx;
        var boss = party.Monsters[0];
        boss.IsBoss = true;
        boss.EnrageHeld = false; // a Dispel removed enrage, the deadline stands

        async Task<(long, long)> Hit(int round, CombatResult fight)
        {
            ctx.CombatRound = round;
            hero.HP = follower.HP = 400;
            await Combat("ProcessBossAoE", boss, hero, fight);
            return (400 - hero.HP, 400 - follower.HP);
        }

        Assert.Equal((20L, 50L), await Hit(24, party));
        Assert.Equal((20L, 50L), await Hit(27, party));
        Assert.Equal((80L, 110L), await Hit(30, party));
        Assert.Equal((140L, 170L), await Hit(33, party));
        Assert.Equal((240L, 240L), await Hit(60, party));
        Assert.Equal((20L, 50L), await Hit(60, result)); // no room or guardian stamp
        Assert.Equal(290, DungeonBalance.BlastDamage(290, 400, 5)); // no cut to the original hit

        var en = Loc.GetIn("en", "combat.guard_waves", 15, 60);
        var hu = Loc.GetIn("hu", "combat.guard_waves", 15, 60);
        Assert.Equal(2, Plain(leaderScreen).Split(en).Length);
        Assert.Equal(2, UIHelper.StripAnsi(string.Join("\n", actor.IncomingMessages)).Split(hu).Length);
    }

    [Fact]
    public async Task GuardBlast_FollowerScreensLeaderAndAnActiveTauntWins()
    {
        var party = GuardParty();
        var hero = party.Player;
        hero.Defence = follower.Defence = 0;
        engine.BossContext = new BossCombatContext { AoEDamage = 40, TankAbsorptionRate = 0.5 };
        var boss = party.Monsters[0];
        await Combat("ProcessBossAoE", boss, hero, party);
        Assert.Equal(290, hero.HP);
        Assert.Equal(260, follower.HP);
        boss.TauntedBy = hero.DisplayName;
        boss.TauntRoundsLeft = 1;
        await Combat("ProcessBossAoE", boss, hero, party);
        Assert.Equal(240, hero.HP);
        Assert.Equal(240, follower.HP);
        boss.TauntRoundsLeft = 0;
        Assert.Same(follower, CombatEngine.AreaGuard(boss, new() { hero, follower }));
        follower.WaitingAt = new WaitMark(50, "hall");
        await Combat("ProcessBossAoE", boss, hero, party);
        Assert.Equal(200, hero.HP);
        Assert.Equal(240, follower.HP);
    }
}
