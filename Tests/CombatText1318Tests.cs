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
using UsurperRemake.UI;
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

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(8)]
    public async Task ArenaHealing_PrintsTheActualIncrease(int slot)
    {
        var caster = Cleric(slot);
        string text = await ArenaCast(caster, slot);
        caster.HP.Should().Be(caster.MaxHP);
        text.Should().Contain(Loc.Get("combat.you_recover_hp", 1)).And.NotContain("regains");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(8)]
    public async Task DungeonHealing_ShowsTheIncantationAndOnlyTheCappedGain(int slot)
    {
        var caster = Cleric(slot);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        var engine = new CombatEngine(term);
        typeof(CombatEngine).GetField("currentPlayer", F)!.SetValue(engine, caster);
        var action = new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = slot };
        var fight = new CombatResult { Player = caster, Monsters = new() { new() { HP = 50, MaxHP = 50, Name = "Ogre" } } };
        await (Task)typeof(CombatEngine).GetMethod("ExecuteSpellMultiMonster", F)!.Invoke(engine,
            new object[] { caster, fight.Monsters, action, fight })!;
        string text = Read(term, output);
        caster.HP.Should().Be(1000);
        text.Should().Contain(Loc.Get("combat.spell_utters", caster.Name2, SpellSystem.GetSpellInfo(caster.Class, slot)!.MagicWords))
            .And.Contain(Loc.Get("combat.heals_hitpoints", caster.DisplayName, 1)).And.NotContain("regains");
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
        result.Message.Should().Contain(Loc.Get("combat.spell_healed", caster.Name2, result.Healing));
        result.BeforeApplication.Should().Be(result.CastLine);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        typeof(CombatEngine).GetMethod("ApplySpellEffects", F)!.Invoke(new CombatEngine(term),
            new object?[] { caster, null, result, null, null, null });
        caster.HP.Should().Be(1000);
        Read(term, output).Should().Contain(Loc.Get("combat.heals_hitpoints", caster.DisplayName, 1));
    }

    [Theory]
    [InlineData("en", "1 turn", "4-7 dmg/turn", "no turns lost", "1 turn lost", "2 turns lost")]
    [InlineData("es", "1 turno", "4-7 daño/turno", "no pierdes turnos", "pierdes 1 turno", "pierdes 2 turnos")]
    [InlineData("fr", "1 tour", "4-7 dégâts/tour", "aucun tour perdu", "vous perdez 1 tour", "vous perdez 2 tours")]
    [InlineData("hu", "1 kör", "4-7 sebzés/kör", "egy kör sem marad ki", "1 kör kimarad", "2 kör kimarad")]
    [InlineData("it", "1 turno", "4-7 danni/turno", "non perdi turni", "perdi 1 turno", "perdi 2 turni")]
    [InlineData("zh", "1回合", "每回合4-7伤害", "不损失回合", "失去1回合", "失去2回合")]
    public void StatusCountdown_UsesActualRemainingTurns(string lang, string one, string damage, string noneLost,
        string oneLost, string twoLost)
    {
        GameConfig.Language = lang;
        var hero = Cleric(2);
        hero.Level = 20;
        hero.ApplyStatus(StatusEffect.Blessed, 1);
        hero.ApplyStatus(StatusEffect.Poisoned, 1);
        hero.ApplyStatus(StatusEffect.Raging, 2);
        var entries = CombatEngine.BuildPlayerStatusEntries(hero).Select(e => e.text).ToList();
        entries.Should().Contain("BLS " + one).And.Contain("RAG " + one);
        entries.Should().Contain("PSN " + one + (lang == "zh" ? "，" : ", ") + damage);
        entries.Where(e => e.StartsWith("PSN ")).Should().OnlyContain(e => TextWidth.Width(e) <= 79);
        hero.ActiveStatuses[StatusEffect.Poisoned] = 2;
        CombatEngine.BuildPlayerStatusEntries(hero).Select(e => e.text)
            .Should().Contain(Loc.Get("combat.status_dot", "PSN", 2, "4-7"));

        // A hold ticks before the action. Its cost can differ from the stored duration.
        foreach (var (turns, expected) in new[] { (1, noneLost), (2, oneLost), (3, twoLost) })
        {
            hero.ActiveStatuses[StatusEffect.Stunned] = turns;
            CombatEngine.BuildPlayerStatusEntries(hero).Select(e => e.text)
                .Should().Contain((lang == "zh" ? "STN" : "STN ") + expected);
            hero.ActiveStatuses[StatusEffect.Stunned].Should().Be(turns);
        }
    }

    [Theory]
    [InlineData("en", "1 turn")]
    [InlineData("es", "1 turno")]
    [InlineData("fr", "1 tour")]
    [InlineData("hu", "1 kör")]
    [InlineData("it", "1 turno")]
    [InlineData("zh", "1回合")]
    public void StatusCountdown_ReaderAndCompactMenu(string lang, string one)
    {
        GameConfig.Language = lang;
        var hero = Cleric(2);
        hero.ApplyStatus(StatusEffect.Blessed, 1);
        var monster = new Monster { Name = "Kobold", Level = 3, HP = 10, MaxHP = 10, IsActive = true };
        string Menu(string method)
        {
            using var output = new MemoryStream();
            var term = new TerminalEmulator(new MemoryStream(), output);
            typeof(CombatEngine).GetMethod(method, F)!.Invoke(new CombatEngine(term),
                new object?[] { hero, monster, null, false });
            return Read(term, output);
        }
        string blessed = Loc.Get("status.blessed");
        Menu("ShowCombatMenuStandard").Should().Contain(blessed + "(1)");
        Menu("ShowCombatMenuScreenReader").Split('\n', StringSplitOptions.TrimEntries)
            .Should().Contain(Loc.Get("combat.status_label", blessed + " " + one));
    }

    [Fact]
    public void Blessing_StaysFightLongAfterTicksAndCanBeReplacedWithAShortWard()
    {
        var p = Cleric(2);
        p.ApplyStatus(StatusEffect.Blessed, 999);
        for (int turn = 0; turn <= 8; turn++)
        {
            p.ActiveStatuses[StatusEffect.Blessed].Should().Be(999 - turn);
            CombatEngine.BuildPlayerStatusEntries(p).Select(e => e.text)
                .Should().Contain("BLS (" + Loc.Get("combat.whole_fight") + ")");
            p.ProcessStatusEffects();
        }
        p.ApplyStatus(StatusEffect.Blessed, 3);
        for (int turns = 3; turns > 0; turns--)
        {
            CombatEngine.BuildPlayerStatusEntries(p).Select(e => e.text)
                .Should().Contain(turns == 1 ? "BLS 1 turn" : Loc.Get("combat.status_turns", "BLS", turns));
            p.ProcessStatusEffects();
        }
        p.HasStatus(StatusEffect.Blessed).Should().BeFalse();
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
