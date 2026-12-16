using System;
using System.IO;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using Rig = UsurperReborn.Tests.PoisonDot136Rig;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class Guardian1318Tests
{
    private readonly Character leader = new()
    {
        Name1 = "Leader", Name2 = "Leader", Level = 55, Class = CharacterClass.Ranger,
        MaxHP = 5000, HP = 5000, CombatSpeed = CombatSpeed.Instant
    };

    private readonly Character cleric = new()
    {
        Name1 = "Healer", Name2 = "Healer", Level = 55, Class = CharacterClass.Cleric,
        MaxHP = 5000, HP = 5000, Mana = 400, MaxMana = 400, Wisdom = 180, CombatSpeed = CombatSpeed.Instant
    };

    private readonly Monster boss = new()
    {
        Name = "Judge", Level = 55, MaxHP = 100000, HP = 100000, IsBoss = true,
        IsActive = true, IsEnraged = true, EnrageHeld = true, EnrageExtraAttacks = 2
    };

    private CombatResult Party(int floor = 55) => new()
    {
        Player = leader, Teammates = new() { cleric }, Monsters = new() { boss }, GuardFloor = floor
    };

    [Fact]
    public async Task AlliedCleric_SpendsOneTurnAndTheSpellCostAfterSavingAnAllyFromDoom()
    {
        var party = Party();
        var engine = Rig.Engine(leader, party.Teammates, new Random(55));
        engine.BossContext = new BossCombatContext { IsEnraged = true, AttacksPerRound = 4 };
        var spell = SpellSystem.GetSpellInfo(cleric.Class, 11);
        TrainingSystem.SetSkillProficiency(cleric, TrainingSystem.GetSpellSkillId(cleric.Class, spell.Level),
            TrainingSystem.ProficiencyLevel.Legendary);
        int cost = SpellSystem.CalculateManaCost(spell, cleric);
        Task Turn() => (Task)typeof(CombatEngine).GetMethod("ProcessTeammateActionMultiMonster", Rig.F)!
            .Invoke(engine, new object[] { cleric, party.Monsters, party })!;

        leader.DoomCountdown = 1;
        await Turn();
        Assert.Equal(0, leader.DoomCountdown);
        Assert.True(boss.EnrageHeld);
        Assert.Equal(400, cleric.Mana);

        RecruitPoolWorld.SeedSharedRandomOnThisThread(55);
        await Turn();
        Assert.False(boss.EnrageHeld);
        Assert.False(boss.IsEnraged);
        Assert.Equal(2, engine.BossContext.AttacksPerRound);
        Assert.Equal(400 - cost, cleric.Mana);
        Assert.Equal(boss.MaxHP, boss.HP);
        Assert.False(await engine.TryTeammateBossDispel(cleric, party.Monsters, party));
    }

    [Fact]
    public async Task AlliedCleric_SpendsATurnOnEitherPhaseImmunityAndLeavesDivineArmorInPlace()
    {
        var party = Party();
        var engine = Rig.Engine(leader, party.Teammates, new Random(55));
        engine.BossContext = new BossCombatContext { DivineArmorReduction = 0.35 };
        TrainingSystem.SetSkillProficiency(cleric, TrainingSystem.GetSpellSkillId(cleric.Class, 11),
            TrainingSystem.ProficiencyLevel.Legendary);
        boss.EnrageHeld = boss.IsEnraged = false;
        foreach (bool physical in new[] { true, false })
        {
            boss.IsPhysicalImmune = physical;
            boss.IsMagicalImmune = !physical;
            boss.PhaseImmunityRounds = 4;
            RecruitPoolWorld.SeedSharedRandomOnThisThread(55);
            Assert.True(await engine.TryTeammateBossDispel(cleric, party.Monsters, party));
            Assert.False(boss.IsPhysicalImmune || boss.IsMagicalImmune);
            Assert.Equal(0, boss.PhaseImmunityRounds);
            Assert.Equal(0.35, engine.BossContext.DivineArmorReduction);
        }
        Assert.False(await engine.TryTeammateBossDispel(cleric, party.Monsters, party));
    }

    [Fact]
    public async Task AlliedCleric_CannotOverrideSpellTogglesManaSilenceOrAHumanTurn()
    {
        var party = Party();
        var engine = Rig.Engine(leader, party.Teammates, new Random(55));
        Task<bool> Cast() => engine.TryTeammateBossDispel(cleric, party.Monsters, party);
        Assert.False(await Cast());
        engine.BossContext = new BossCombatContext { IsEnraged = true };
        Assert.False(await engine.TryTeammateBossDispel(cleric, party.Monsters, Party(0)));
        leader.TeammateDisabledSpells[cleric.GetSkillToggleKey()] = new() { "Dispel Evil" };
        Assert.False(await Cast());
        leader.TeammateDisabledSpells.Clear();
        cleric.Mana = 0;
        Assert.False(await Cast());
        cleric.Mana = 400;
        cleric.ApplyStatus(StatusEffect.Silenced, 2);
        Assert.False(await Cast());
        cleric.RemoveStatus(StatusEffect.Silenced);
        cleric.RemoteTerminal = new TerminalEmulator(Stream.Null, Stream.Null);
        Assert.False(await Cast());
        Assert.True(boss.EnrageHeld);
        Assert.Equal(400, cleric.Mana);
    }

    [Fact]
    public void GuardianTicks_OnlyTheGodsPercentDamageChanges()
    {
        long Tick(bool god, bool battle, int floor, bool fire, double divine = 0)
        {
            var monster = Rig.Foe();
            monster.IsBoss = god;
            monster.BurnRounds = fire ? 1 : 0;
            monster.PoisonRounds = fire ? 0 : 1;
            monster.EnchantPoisonTick = 100;
            monster.EnchantPoisonRounds = 1;
            var party = new CombatResult { Player = leader, Monsters = new() { monster }, GuardFloor = floor };
            var engine = Rig.Engine(leader, new(), new Rig.ProcRandom());
            if (battle) engine.BossContext = new BossCombatContext { DivineArmorReduction = divine };
            leader.Level = 1; // flat draw is 1, independent of the percentage
            Rig.StatusStep(engine, monster, leader, party);
            return monster.MaxHP - monster.HP;
        }

        Assert.Equal(180101, Tick(true, true, 55, false));
        Assert.Equal(240101, Tick(true, true, 55, true));
        Assert.Equal(90050, Tick(true, true, 55, false, 0.50));
        Assert.Equal(300101, Tick(false, true, 55, false)); // summon
        Assert.Equal(400101, Tick(true, false, 55, true)); // normal floor boss
        Assert.Equal(300101, Tick(true, true, 0, false)); // scripted battle
    }
}
