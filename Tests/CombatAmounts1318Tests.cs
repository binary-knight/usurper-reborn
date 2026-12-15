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
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class CombatAmounts1318Tests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly bool pacing = Pacing.Disabled;
    private readonly MemoryStream output = new();
    private readonly CombatEngine engine;
    private string Text => UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
    private readonly Character actor = new()
    {
        Name1 = "Bearer", Name2 = "Bearer", Class = CharacterClass.Cleric, Level = 30,
        Wisdom = 100, Intelligence = 100, Strength = 85, HP = 1475, MaxHP = 1475, Stamina = 85,
        Mana = 2000, MaxMana = 2000, AI = CharacterAI.Human, CombatSpeed = CombatSpeed.Instant
    };
    private readonly Character foe = new()
    {
        Name1 = "Opponent", Name2 = "Opponent", Class = CharacterClass.Barbarian, Level = 30,
        HP = 5000, MaxHP = 5000, AI = CharacterAI.Computer, CombatSpeed = CombatSpeed.Instant
    };

    public CombatAmounts1318Tests()
    {
        Pacing.Disabled = true;
        engine = new CombatEngine(new TerminalEmulator(Stream.Null, output));
        engine.SeedRandomForTests(1);
        typeof(CombatEngine).GetField("currentPlayer", Hidden)!.SetValue(engine, actor);
        actor.Spell = Enumerable.Range(1, 6).Select(i => new List<bool> { i == 1 || i == 6 }).ToList();
        TrainingSystem.SetSkillProficiency(actor, TrainingSystem.GetSpellSkillId(actor.Class, 6), TrainingSystem.ProficiencyLevel.Legendary);
    }

    public void Dispose() => Pacing.Disabled = pacing;

    private Task Act(string name, params object[] args) =>
        (Task)typeof(CombatEngine).GetMethod(name, Hidden)!.Invoke(engine, args)!;

    [Theory]
    [InlineData(MonsterClass.Normal, "Ogre")]
    [InlineData(MonsterClass.Undead, "Ghoul")]
    [InlineData(MonsterClass.Demon, "Demon")]
    public async Task TurnUndead_ReportsOnlyTheTargetOutcome(MonsterClass kind, string name)
    {
        using var language = Loc.RenderLanguage("en");
        var target = new Monster { Name = name, MonsterClass = kind, Level = 18, HP = 5000, MaxHP = 5000, ArmPow = 22 };
        var result = new CombatResult { Player = actor, Monsters = new() { target } };
        var action = new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = 6, TargetIndex = 0 };
        await Act("ExecuteSpellMultiMonster", actor, result.Monsters, action, result);
        Assert.Contains("Turn Undead", Text);
        Assert.DoesNotContain("Holy light sears foes", Text);
        long lost = target.MaxHP - target.HP;
        if (kind == MonsterClass.Normal)
        {
            Assert.Equal(0, lost);
            Assert.Contains(Loc.Get("combat.spell_turn_undead_unaffected", name), Text);
            Assert.DoesNotContain("damage!", Text);
        }
        else
        {
            Assert.True(lost > 0);
            Assert.Contains("damage vs 22 defense", Text);
            Assert.Contains($"{name} takes {lost} damage!", Text);
            Assert.Equal(2, Text.Split("damage!").Length);
        }
    }

    [Fact]
    public async Task AllyTurnUndead_OnlyTheUndeadTakesTheNamedHit()
    {
        using var language = Loc.RenderLanguage("en");
        actor.Level = 22;
        var living = new Monster { Name = "Ogre", HP = 40, MaxHP = 40 };
        var dead = new Monster { Name = "Ghoul", MonsterClass = MonsterClass.Undead, HP = 5000, MaxHP = 5000 };
        var result = new CombatResult { Player = foe, Monsters = new() { living, dead } };
        await Act("TryTeammateOffensiveSpell", actor, result.Monsters, result);
        Assert.Equal(40, living.HP);
        Assert.True(dead.HP < 5000);
        Assert.Contains(Loc.Get("combat.target_takes_damage_flat", "Ghoul", 5000 - dead.HP), Text);
        Assert.DoesNotContain("Holy light sears foes", Text);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(10, false)]
    [InlineData(1200, false)]
    [InlineData(0, true)]
    [InlineData(10, true)]
    [InlineData(1200, true)]
    public async Task ShieldSlam_RecoveryIsTheActualGain(int missing, bool defender)
    {
        using var language = Loc.RenderLanguage("en");
        actor.Class = CharacterClass.Paladin;
        actor.Wisdom = 60;
        actor.AI = defender ? CharacterAI.Computer : CharacterAI.Human;
        actor.BaseStamina = actor.Stamina;
        actor.InitializeCombatStamina();
        actor.LearnedAbilities.Add("holy_shield_slam");
        actor.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(new Equipment
        {
            Name = "Buckler", Slot = EquipmentSlot.OffHand, Handedness = WeaponHandedness.OffHandOnly,
            ShieldBonus = 20, BlockChance = 20, MinLevel = 1, IsIdentified = true
        });
        long before = actor.HP -= missing;
        long stamina = actor.CurrentCombatStamina;
        if (defender)
        {
            // The defender otherwise prefers the higher damage Divine Smite.
            var waits = (Dictionary<string, int>)typeof(CombatEngine).GetField("pvpDefenderCooldowns", Hidden)!.GetValue(engine)!;
            waits["divine_smite"] = 2;
            await Act("ProcessComputerPlayerAction", actor, foe, new CombatResult { Player = foe, Opponent = actor });
        }
        else
            await Act("ExecutePvPAbility", actor, foe, new CombatAction { AbilityId = "holy_shield_slam" },
                new CombatResult { Player = actor, Opponent = foe });
        Assert.Equal(35, stamina - actor.CurrentCombatStamina);
        Assert.True(foe.HP < 5000);
        long gained = actor.HP - before;
        if (missing == 1200) Assert.InRange(gained, 11, 1200);
        else Assert.Equal(missing, gained);
        if (gained == 0) Assert.DoesNotContain("recover", Text);
        else Assert.Contains(defender ? Loc.Get("combat.ally_recovers_hp", "Bearer", gained)
                                     : Loc.Get("combat.you_recover_hp", gained), Text);
    }

    [Fact]
    public async Task ArenaSpell_StillCapsTheReceiptAtTheMissingAmount()
    {
        actor.HP -= 10;
        await Act("ExecutePvPSpell", actor, foe, new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = 1 },
            new CombatResult { Player = actor, Opponent = foe });
        Assert.Equal(actor.MaxHP, actor.HP);
        Assert.Contains(Loc.Get("combat.you_recover_hp", 10), Text);
    }
}
