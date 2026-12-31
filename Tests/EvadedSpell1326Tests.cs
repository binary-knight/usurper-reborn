using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.FightA1324;

namespace UsurperReborn.Tests;

/// <summary>1.3.26: a spell that passes harmlessly through its foe leaves no mark on it (no second hit, no burn, stun, fear or cut) and gives its caster nothing.</summary>
[Collection("SharedGameSingletons")]
public class EvadedSpell1326Tests
{
    /// <summary>Every attack spell at one foe, of every class.</summary>
    public static IEnumerable<object[]> Spells() =>
        from cls in Enum.GetValues<CharacterClass>()
        from level in Enumerable.Range(1, GameConfig.MaxSpellLevel)
        let info = SpellSystem.GetSpellInfo(cls, level)
        where info != null && info.SpellType == "Attack" && !info.IsMultiTarget
        select new object[] { cls, level, info.DefaultName };

    /// <summary>All that can be read of the foe but its evasion.</summary>
    private static List<string> Marks(Monster m) =>
        typeof(Monster).GetProperties().Where(p => p.GetIndexParameters().Length == 0 && !p.Name.StartsWith("Evasion")
                && (p.PropertyType.IsPrimitive || p.PropertyType.IsEnum || p.PropertyType == typeof(string)))
            .Select(p => $"{p.Name}={p.GetValue(m)}").ToList();

    /// <summary>What the first cast that is no fumble changed on an undead foe at a tenth of its life.</summary>
    private static async Task<(List<string> Changed, string Text, long HP)> Cast(CharacterClass cls, int level, int missChance, int seed = 1326)
    {
        for (int i = 0; i < 200; i++)
        {
            var hero = Hero("Caster", cls, hp: 1000, level: 100);
            hero.Spell = Enumerable.Range(0, 30).Select(_ => new List<bool> { true, false }).ToList();
            hero.Mana = hero.MaxMana = 100_000;
            hero.HP = 500; hero.Wisdom = hero.Intelligence = 60;
            hero.SkillProficiencies[TrainingSystem.GetSpellSkillId(cls, level)] = TrainingSystem.ProficiencyLevel.Legendary;
            if (SpellSystem.GetSpellWeaponRequirement(cls) != null)
                hero.EquippedItems[EquipmentSlot.MainHand] = HitRoll128Golden.Weapon(10, WeaponType.Staff, WeaponHandedness.TwoHanded);
            var foe = Foe("Shade", "Undead", hp: 1_000_000);
            foe.MaxHP = 10_000_000; foe.ArmPow = 40; foe.MonsterClass = MonsterClass.Undead;
            foe.EvasionRounds = 2; foe.EvasionMissChance = missChance;
            var rig = NewRig(hero, new[] { foe }, random: new Random(seed + i));
            rig.Result.TotalDamageDealt = 10_000;
            var before = Marks(foe);
            await rig.Run("ExecuteSpellMultiMonster", hero, rig.Result.Monsters,
                new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = level, TargetIndex = 0 }, rig.Result);
            string text = Flat(rig.Text);
            if (text.Contains(Loc.Get("combat.spell_no_effect"))) continue;
            Assert.Contains(SpellSystem.GetSpellInfo(cls, level)!.MagicWords, text);
            return (Marks(foe).Except(before).ToList(), text, hero.HP);
        }
        throw new Xunit.Sdk.XunitException("no cast landed");
    }

    [Theory]
    [MemberData(nameof(Spells))]
    public async Task ASpellThatPassesThrough_LeavesNoMark(CharacterClass cls, int level, string name)
    {
        using var language = Loc.RenderLanguage("en");
        for (int seed = 0; seed < 40; seed++)   // some effects come with a chance
        {
            var (changed, text, hp) = await Cast(cls, level, 100, 1000 * seed);
            Assert.Contains("The attack passes harmlessly through", text);
            Assert.True(changed.Count == 0, $"{name}: {string.Join(", ", changed)}");
            Assert.True(hp <= 500, $"{name} healed its caster to {hp}");   // some cost life, none gives it
        }
    }

    [Theory]
    [MemberData(nameof(Spells))]
    public async Task ASpellThatLands_StillHurts(CharacterClass cls, int level, string name)
    {
        using var language = Loc.RenderLanguage("en");
        var (changed, text, _) = await Cast(cls, level, 0);
        Assert.DoesNotContain("The attack passes harmlessly through", text);
        Assert.True(changed.Any(c => c.StartsWith("HP=")), name);
    }

    [Theory]
    [InlineData(CharacterClass.Magician, 9, "IsBurning=")]
    [InlineData(CharacterClass.Magician, 5, "IsSlowed=")]
    [InlineData(CharacterClass.Magician, 16, "ArmPow=")]
    public async Task ASpellThatLands_StillLeavesItsMark(CharacterClass cls, int level, string mark)
    {
        using var language = Loc.RenderLanguage("en");
        var (changed, _, _) = await Cast(cls, level, 0);
        Assert.Contains(changed, c => c.StartsWith(mark));
    }

    /// <summary>Prison Siphon, Devour Essence and Manwe's Creation heal by their damage, when they land.</summary>
    [Theory]
    [InlineData(CharacterClass.Abysswarden, 1)]
    [InlineData(CharacterClass.Abysswarden, 4)]
    [InlineData(CharacterClass.Magician, 22)]
    public async Task ASpellThatHealsByItsDamage_HealsOnlyWhenItLands(CharacterClass cls, int level)
    {
        using var language = Loc.RenderLanguage("en");
        Assert.Equal(500, (await Cast(cls, level, 100)).HP);
        Assert.True((await Cast(cls, level, 0)).HP > 500);
    }
}
