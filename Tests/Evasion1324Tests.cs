using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.FightA1324;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: a spell at one foe that passes through it tells no damage; one that lands tells it as before.</summary>
[Collection("SharedGameSingletons")]
public class Evasion1324Tests
{
    private const int HolySmite = 9;

    private static Character Caster()
    {
        var c = Hero("Caster", CharacterClass.Cleric, hp: 1000, level: 80);
        c.Spell = Enumerable.Range(0, 30).Select(i => new List<bool> { true, false }).ToList();
        c.Mana = c.MaxMana = 100_000;
        c.Wisdom = c.Intelligence = 60;
        c.SkillProficiencies[TrainingSystem.GetSpellSkillId(c.Class, HolySmite)] = TrainingSystem.ProficiencyLevel.Legendary;
        return c;
    }

    /// <summary>The first cast that is no fumble (the cast's own roll is not the fight's random).</summary>
    private static async Task<(string text, long lost, string cast)> Cast(string lang, int missChance)
    {
        for (int i = 0; i < 200; i++)
        {
            var hero = Caster();
            var foe = Foe("Spark", "Fire", hp: 100_000);
            foe.MaxHP = 100_000;
            foe.EvasionRounds = 2; foe.EvasionMissChance = missChance;
            var rig = NewRig(hero, new[] { foe });
            await rig.Run("ExecuteSpellMultiMonster", hero, rig.Result.Monsters,
                new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = HolySmite, TargetIndex = 0 }, rig.Result);
            string text = Flat(rig.Text);
            if (text.Contains(Loc.GetIn(lang, "combat.spell_no_effect"))) continue;
            return (text, 100_000 - foe.HP, Loc.GetIn(lang, "combat.spell_utters", "Caster", SpellSystem.GetSpellInfo(hero.Class, HolySmite)!.MagicWords));
        }
        throw new Xunit.Sdk.XunitException("no cast landed");
    }

    /// <summary>The spell's own effect line with any number.</summary>
    private static string Strikes(string lang) =>
        Regex.Escape(Loc.GetIn(lang, "combat.spell_holy_smite", Loc.GetIn(lang, "combat.sage_the_enemy"), 12321)).Replace("12321", "[0-9]+");

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task ASpellThatPassesThrough_TellsNoDamage(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var (text, lost, cast) = await Cast(lang, 100);
        lost.Should().Be(0);
        text.Should().Contain(cast).And.Contain(Flat(Loc.GetIn(lang, "combat.evasion_miss", MonsterNames.DisplayIn(lang, Foe("Spark", "Fire")))));
        text.Should().NotMatchRegex(Strikes(lang), "nothing was struck");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task ASpellThatLands_StillTellsItsDamage(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var (text, lost, cast) = await Cast(lang, 0);
        lost.Should().BeGreaterThan(0);
        text.Should().Contain(cast).And.MatchRegex(Strikes(lang));
        text.Should().NotContain(Flat(Loc.GetIn(lang, "combat.evasion_miss", MonsterNames.DisplayIn(lang, Foe("Spark", "Fire")))));
    }
}
