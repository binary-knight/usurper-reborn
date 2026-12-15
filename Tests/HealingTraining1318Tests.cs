using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using Tier = TrainingSystem.ProficiencyLevel;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class HealingTraining1318Tests
{
    private static Character Student(CharacterClass role, int slot) => new()
    {
        Name1 = "Student", Name2 = "Student", Class = role, AI = CharacterAI.Human, Level = 100,
        HP = 100, MaxHP = 200, Mana = 2003, MaxMana = 2003, Wisdom = 199, TrainingPoints = 100,
        Spell = Enumerable.Range(1, slot).Select(i => new List<bool> { i == slot }).ToList()
    };

    private static async Task<string> Preview(Character hero, int slot, Tier tier)
    {
        var skill = TrainingSystem.GetSpellSkillId(hero.Class, slot);
        TrainingSystem.SetSkillProficiency(hero, skill, tier);
        var entry = TrainingSystem.GetTrainableSkills(hero).Single(row => row.skillId == skill);
        var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { "Q" }), output);
        await (Task)typeof(TrainingSystem).GetMethod("TrainSkill", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { hero, skill, entry.skillName, terminal })!;
        Assert.Equal(100, hero.TrainingPoints);
        Assert.Equal(tier, TrainingSystem.GetSkillProficiency(hero, skill));
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
    }

    [Theory]
    [InlineData("en", Tier.Average)]
    [InlineData("hu", Tier.Good)]
    [InlineData("es", Tier.Skilled)]
    [InlineData("fr", Tier.Average)]
    [InlineData("it", Tier.Good)]
    [InlineData("zh", Tier.Skilled)]
    public async Task CureCritical_PreviewsTheGuaranteedCastAndBothEffects(string language, Tier tier)
    {
        using var lang = Loc.RenderLanguage(language);
        var student = Student(CharacterClass.Cleric, 8);
        string text = await Preview(student, 8, tier);
        Assert.Contains(Loc.Get("training.heal_no_fizzle"), text);
        Assert.Contains(Loc.Get("training.heal_tier_now", TrainingSystem.GetProficiencyName(tier),
            $"{TrainingSystem.GetEffectMultiplier(tier):0.00}"), text);
        Assert.Contains(Loc.Get("training.heal_tier_next", TrainingSystem.GetProficiencyName(tier + 1),
            $"{TrainingSystem.GetEffectMultiplier(tier + 1):0.00}"), text);
        Assert.DoesNotContain($"{TrainingSystem.GetFailureChance(tier)}%", text);
        var cost = SpellSystem.CalculateManaCost(SpellSystem.GetSpellInfo(student.Class, 8), student);
        var cast = SpellSystem.CastSpell(student, 8);
        Assert.True(cast.Success);
        Assert.True(cast.Healing > 0);
        float effect = TrainingSystem.GetEffectMultiplier(tier);
        Assert.Contains(cast.ProficiencyMultiplier, new[] { effect, effect * 1.25f, effect * 1.5f });
        Assert.Equal(2003 - cost, student.Mana);
        student.Mana = 0;
        Assert.False(SpellSystem.CastSpell(student, 8).Success);
    }

    [Theory]
    [InlineData(CharacterClass.Cleric, 3)]
    [InlineData(CharacterClass.Tidesworn, 5)]
    [InlineData(CharacterClass.Sage, 11)]
    [InlineData(CharacterClass.Abysswarden, 1)]
    [InlineData(CharacterClass.Abysswarden, 4)]
    [InlineData(CharacterClass.Voidreaver, 4)]
    [InlineData(CharacterClass.Cyclebreaker, 4)]
    public async Task ProtectedSpells_UseTheCombatExceptionEvenWhenCurrentlyUnavailable(CharacterClass role, int slot)
    {
        using var lang = Loc.RenderLanguage("en");
        var hero = Student(role, slot);
        hero.Mana = 0;
        string text = await Preview(hero, slot, Tier.Good);
        Assert.Contains(Loc.Get("training.heal_no_fizzle"), text);
        Assert.DoesNotContain("% fizzle", text);
        Assert.False(SpellSystem.CanCastSpell(hero, slot));
    }

    [Fact]
    public async Task TurnUndead_StillDisplaysBothFizzleChances()
    {
        using var lang = Loc.RenderLanguage("en");
        string text = await Preview(Student(CharacterClass.Cleric, 6), 6, Tier.Average);
        Assert.Contains("10% fizzle", text);
        Assert.Contains("7% fizzle", text);
        Assert.DoesNotContain(Loc.Get("training.heal_no_fizzle"), text);
    }
}
