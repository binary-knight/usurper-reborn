using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;

namespace UsurperReborn.Tests;

/// <summary>1.3.26: a dual wielder's off-hand swing follows the ability, also one that deals its damage in its own handler.</summary>
[Collection("SharedGameSingletons")]
public class OffHandAfterSkill1326Tests
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>One use against an Orc with this much life, a Wolf that nothing fells beside it; every swing lands.</summary>
    private static (string Text, long WolfLost, Monster Orc, CombatResult Result) Use(string id, long orcLife)
    {
        bool roll = GameConfig.PlayerHitRollEnabled;
        try
        {
            GameConfig.PlayerHitRollEnabled = false;
            var ability = ClassAbilitySystem.GetAbility(id)!;
            var hero = G.Hero(50_000, 300, 100, ability.AvailableToClasses[0], 30, main: 40, off: 35);
            Assert.True(hero.IsDualWielding);
            var orc = G.Foe("Orc", orcLife, 1);
            var wolf = G.Dummy();
            long before = wolf.HP;
            var rig = G.NewRig(hero, new Random(1326), null, orc, wolf);
            var use = new ClassAbilityResult { Success = true, AbilityUsed = ability, Damage = 500, SpecialEffect = ability.SpecialEffect, Duration = 2 };
            ((Task)typeof(CombatEngine).GetMethod("ApplyAbilityEffectsMultiMonster", F)!
                .Invoke(rig.Engine, new object?[] { hero, orc, rig.Monsters, use, rig.Result })!).GetAwaiter().GetResult();
            return (Regex.Replace(rig.Shown(), "\u001b\\[[0-9;]*m", ""), before - wolf.HP, orc, rig.Result);
        }
        finally { GameConfig.PlayerHitRollEnabled = roll; }
    }

    public static IEnumerable<object[]> OwnDamageSingles() =>
        new[] { "lightning_bolt", "reap", "devour", "entropic_blade", "annihilation", "soul_leech", "consume_soul",
            "fracture_reality", "cycles_end", "wrath_of_the_deep" }.Select(id => new object[] { id });

    [Theory]
    [MemberData(nameof(OwnDamageSingles))]
    [InlineData("power_strike")]
    public void TheAbilityFellsTheFoe_AndTheOffHandGoesToTheNext(string id)
    {
        using var language = Loc.RenderLanguage("en");
        var used = Use(id, 1);
        Assert.Contains("Off-hand strike at Wolf!", used.Text);
        Assert.DoesNotContain("Off-hand strike at Orc!", used.Text);
        Assert.True(used.WolfLost > 0);
        Assert.Equal(0, used.Orc.HP);
        Assert.Single(used.Result.DefeatedMonsters, used.Orc);
    }

    [Theory]
    [MemberData(nameof(OwnDamageSingles))]
    [InlineData("power_strike")]
    public void AStandingFoe_TakesOneOffHandSwing_AfterTheAbility(string id)
    {
        using var language = Loc.RenderLanguage("en");
        var used = Use(id, 1_000_000_000);
        const string swing = "Off-hand strike at Orc!";
        Assert.Equal(1, Regex.Matches(used.Text, "Off-hand strike at ").Count);
        Assert.Contains("Orc", used.Text[..used.Text.IndexOf(swing, StringComparison.Ordinal)], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheListAbove_IsEverySingleTargetAttackWithItsOwnDamageThatGivesASwing()
    {
        var own = ClassAbilitySystem.GetAllAbilities()
            .Where(a => a.Type == ClassAbilitySystem.AbilityType.Attack
                && (CombatEngine.AbilityKinds(a) & CombatEngine.AbilityKind.OwnDamage) != 0
                && CombatEngine.AbilityGivesOffHandSwing(CombatEngine.AbilityKinds(a)))
            .Select(a => a.Id).OrderBy(id => id, StringComparer.Ordinal);
        Assert.Equal(OwnDamageSingles().Select(o => (string)o[0]).OrderBy(id => id, StringComparer.Ordinal), own);
    }
}
