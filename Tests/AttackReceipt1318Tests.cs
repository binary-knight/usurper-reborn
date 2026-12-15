using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class AttackReceipt1318Tests : IDisposable
{
    private readonly bool rolls = GameConfig.PlayerHitRollEnabled;
    private readonly string language = GameConfig.Language;
    private readonly bool pacing = Pacing.Disabled;

    public AttackReceipt1318Tests()
    {
        GameConfig.PlayerHitRollEnabled = false;
        GameConfig.Language = "en";
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        GameConfig.PlayerHitRollEnabled = rolls;
        GameConfig.Language = language;
        Pacing.Disabled = pacing;
    }

    private static async Task<(string Text, long Lost)> Strike(string method, bool evade = false)
    {
        var hero = G.Hero(strength: 300, level: 60, dexterity: 60);
        hero.SmiteChargesRemaining = 1;
        if (method == "RangedAttack")
        {
            hero.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(new Equipment
            {
                Name = "Archer bow", Slot = EquipmentSlot.MainHand, WeaponType = WeaponType.Bow,
                Handedness = WeaponHandedness.TwoHanded, WeaponPower = 150, MinLevel = 1
            });
            hero.RecalculateStats();
        }
        hero.CurrentCombatStamina = 500;
        var foe = G.Dummy(defence: 15, armour: 31);
        if (evade) { foe.EvasionRounds = 1; foe.EvasionMissChance = 100; }
        long before = foe.HP;
        var rig = G.NewRig(hero, new Random(1318), null, foe);
        var fn = typeof(CombatEngine).GetMethod($"Execute{method}MultiMonster", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)fn.Invoke(rig.Engine, new object?[] { hero, rig.Monsters, 0, rig.Result })!;
        return (Regex.Replace(rig.Shown(), "\u001b\\[[0-9;?]*[A-Za-z]", ""), before - foe.HP);
    }

    [Theory]
    [InlineData("PowerAttack", "combat.power_attack_hit", false)]
    [InlineData("PreciseStrike", "combat.precise_strike_hit", false)]
    [InlineData("RangedAttack", "combat.ranged_hit", false)]
    [InlineData("Smite", "combat.smite_damage", true)]
    [InlineData("SoulStrike", "combat.soul_strike_damage", true)]
    public async Task Landed_OneNamedHitMatchesTheTargetsActualLoss(string method, string key, bool damageFirst)
    {
        var (text, lost) = await Strike(method);
        lost.Should().BeGreaterThan(0);
        string expected = damageFirst ? Loc.Get(key, lost, "Wolf") : Loc.Get(key, "Wolf", lost);
        text.Should().Contain(expected);
        text.Split('\n').Count(line => line.Contains(" damage") && line.TrimEnd().EndsWith("!")).Should().Be(1, text);
    }

    [Fact]
    public async Task Evaded_PowerAttackNeverAnnouncesAHit()
    {
        var (text, lost) = await Strike("PowerAttack", true);
        lost.Should().Be(0);
        text.Should().NotContain("POWER ATTACK hits");
    }
}
