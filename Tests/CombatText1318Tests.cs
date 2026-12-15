using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class CombatText1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly string previous = GameConfig.Language;
    private readonly bool pacing = Pacing.Disabled;

    public CombatText1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        GameConfig.Language = previous;
        Pacing.Disabled = pacing;
    }

    private static Character Cleric(int slot)
    {
        var caster = new Character
        {
            Name1 = "Medic", Name2 = "Medic", AI = CharacterAI.Human, Class = CharacterClass.Cleric,
            Level = 40, HP = 999, MaxHP = 1000, Mana = 1500, MaxMana = 1500, Wisdom = 100, Intelligence = 100,
            CombatSpeed = CombatSpeed.Instant,
            Spell = Enumerable.Range(1, slot).Select(i => new List<bool> { i == slot }).ToList()
        };
        caster.SkillProficiencies[TrainingSystem.GetSpellSkillId(caster.Class, slot)] = TrainingSystem.ProficiencyLevel.Legendary;
        return caster;
    }

    private static string Read(TerminalEmulator term, MemoryStream output)
    {
        term.StreamWriterInternal?.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    private static async Task<string> ArenaCast(Character caster, int slot)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        var engine = new CombatEngine(term);
        typeof(CombatEngine).GetField("currentPlayer", F)!.SetValue(engine, caster);
        var action = new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = slot };
        var foe = new Character { Name2 = "Rival", HP = 200, MaxHP = 200 };
        await (Task)typeof(CombatEngine).GetMethod("ExecutePvPSpell", F)!.Invoke(engine,
            new object[] { caster, foe, action, new CombatResult { Player = caster } })!;
        return Read(term, output);
    }

    [Fact]
    public async Task ArenaWard_ShowsTheCasterAndTheAppliedWard()
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var caster = Cleric(2);
            string text = await ArenaCast(caster, 2);
            if (caster.MagicACBonus == 0) continue;
            text.Should().Contain(Loc.Get("combat.caster_protected", caster.DisplayName, caster.MagicACBonus, Loc.Get("combat.whole_fight")));
            return;
        }
        throw new InvalidOperationException("No successful Divine Shield cast");
    }

    [Fact]
    public async Task ArenaHealing_PrintsTheActualIncrease()
    {
        var caster = Cleric(1);
        string text = await ArenaCast(caster, 1);
        caster.HP.Should().Be(caster.MaxHP);
        text.Should().Contain(Loc.Get("combat.you_recover_hp", 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Cure_LeavesTheAmountForTheApplicationMessage(int slot)
    {
        var caster = Cleric(slot);
        var result = SpellSystem.CastSpell(caster, slot);
        result.Healing.Should().BeGreaterThan(1);
        result.CastLine.Should().NotBeEmpty();
        result.Message.Should().Be(result.CastLine);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        typeof(CombatEngine).GetMethod("ApplySpellEffects", F)!.Invoke(new CombatEngine(term),
            new object?[] { caster, null, result, null, null, null });
        caster.HP.Should().Be(1000);
        Read(term, output).Should().Contain(Loc.Get("combat.heals_hitpoints", caster.DisplayName, 1));
    }

    [Fact]
    public void Blessing_StaysFightLongAfterTicksAndCanBeReplacedWithAShortWard()
    {
        var p = Cleric(2);
        p.ApplyStatus(StatusEffect.Blessed, 999);
        p.ProcessStatusEffects();
        p.ActiveStatuses[StatusEffect.Blessed].Should().Be(998);
        var lines = CombatEngine.BuildPlayerStatusEntries(p).Select(e => e.text);
        lines.Should().Contain("BLS (" + Loc.Get("combat.whole_fight") + ")");
        p.ApplyStatus(StatusEffect.Blessed, 3);
        CombatEngine.BuildPlayerStatusEntries(p).Select(e => e.text).Should().Contain(Loc.Get("combat.status_turns", "BLS", 3));
    }

    [Theory]
    [InlineData(35, -35, "ATK+35(4)", "DEF-35(4)")]
    [InlineData(-12, 12, "ATK-12(4)", "DEF+12(4)")]
    public void Rage_BonusesHaveOneSignAndMatchTheActionsRemaining(int attack, int defense, string atk, string def)
    {
        var hero = new Character { TempAttackBonus = attack, TempDefenseBonus = defense,
            TempAttackBonusDuration = 4, TempDefenseBonusDuration = 4 };
        hero.ApplyStatus(StatusEffect.Raging, 5);
        CombatEngine.BuildPlayerBuffSummary(hero).Should().Contain(atk).And.Contain(def);
        CombatEngine.BuildPlayerStatusEntries(hero).Select(e => e.text).Should().Contain(Loc.Get("combat.status_turns", "RAG", 4));
        hero.ActiveStatuses[StatusEffect.Raging].Should().Be(5);
    }

    [Fact]
    public void Evasion_DoesNotAttributeAnAllysMissToTheReader()
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        var target = new Monster { Name = "Wolf", EvasionRounds = 1, EvasionMissChance = 100 };
        typeof(CombatEngine).GetMethod("MonsterEvades", F)!.Invoke(new CombatEngine(term), new object[] { target });
        Read(term, output).Should().Contain("The attack passes harmlessly through").And.NotContain("Your attack");
    }
}
