using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.FightA1324;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the line that ends an effect names it in full in the player's language, never by its three-letter code; the
/// status bar keeps the code. And the line of a buff spell in a duel names the caster, the bonus and the rounds.
/// </summary>
[Collection("SharedGameSingletons")]
public class StatusText1324Tests
{
    public static IEnumerable<object[]> Ends() =>
        from lang in new[] { "en", "es", "fr", "hu", "it", "zh" }
        from s in new[] { StatusEffect.Weakened, StatusEffect.Feared, StatusEffect.Regenerating, StatusEffect.PowerStance, StatusEffect.Protected }
        select new object[] { lang, s };

    /// <summary>The round tick of a fight, on the last round of the effect.</summary>
    [Theory]
    [MemberData(nameof(Ends))]
    public void TheEndOfAnEffect_NamesItInFull(string lang, StatusEffect status)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = Hero();
        hero.ActiveStatuses[status] = 1;
        var lines = hero.ProcessStatusEffects().Select(m => m.message).ToList();
        string name = Loc.GetIn(lang, "status." + status.ToString().ToLowerInvariant());
        string key = status == StatusEffect.Protected ? "status.end_effect_fades" : "status.end_wears_off";
        lines.Should().Contain(Loc.GetIn(lang, key, "Tester", name));
        string.Join("\n", lines).Should().NotContain(status.GetShortName());
        lines.Should().OnlyContain(l => l.Length <= 79);
        hero.HasStatus(status).Should().BeFalse("the effect ends with its line");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void TheStatusBar_KeepsTheCode(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = Hero();
        hero.ActiveStatuses[StatusEffect.Weakened] = 3;
        hero.GetStatusDisplayString().Should().Contain("WEK");
    }

    /// <summary>A follower reads the same line in the follower's own language, the effect's name with it.</summary>
    [Fact]
    public void AFollower_ReadsTheNameInTheirOwnLanguage()
    {
        using var language = Loc.RenderLanguage("en");
        var ally = Hero("Mira");
        ally.ActiveStatuses[StatusEffect.Weakened] = 1;
        var recording = Loc.BeginRecording();
        string line;
        try { line = ally.ProcessStatusEffects().Single().message; }
        finally { Loc.EndRecording(); }
        recording.Render(line, "hu").Should().Be(
            Loc.GetIn("hu", "status.end_wears_off", "Mira", Loc.GetIn("hu", "status.weakened")));
    }

    private static readonly Lazy<(CharacterClass cls, int level)> AttackBuff = new(() =>
    {
        foreach (var cls in Enum.GetValues<CharacterClass>())
            foreach (var spell in SpellSystem.GetAllSpellsForClass(cls))
            {
                var caster = Caster(cls);
                var foe = Hero("Rival");
                var r = SpellSystem.CastSpell(caster, spell.Level, foe);
                if (r.Success && r.AttackBonus > 0 && r.Damage == 0) return (cls, spell.Level);
            }
        throw new InvalidOperationException("no spell gives an attack bonus");
    });

    private static Character Caster(CharacterClass cls)
    {
        var c = Hero("Caster", cls, level: 100);
        c.Mana = c.MaxMana = c.BaseMaxMana = 100_000;
        c.Wisdom = c.Intelligence = 200;
        foreach (var spell in SpellSystem.GetAllSpellsForClass(cls))
        {
            while (c.Spell.Count < spell.Level) c.Spell.Add(new List<bool> { false, false });
            c.Spell[spell.Level - 1][0] = true;
            c.SkillProficiencies[TrainingSystem.GetSpellSkillId(cls, spell.Level)] = TrainingSystem.ProficiencyLevel.Legendary;
        }
        var need = SpellSystem.GetSpellWeaponRequirement(cls);
        if (need != null)
        {
            var staff = new Equipment { Name = "Test Staff", Slot = EquipmentSlot.MainHand, WeaponType = need.Value,
                Handedness = WeaponHandedness.TwoHanded, WeaponPower = 1, IsIdentified = true };
            c.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(staff);
        }
        return c;
    }

    /// <summary>A cast in a duel through its own method; the round around it is not walked.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task ABuffSpellInADuel_NamesTheCasterTheBonusAndTheRounds(string lang)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var (cls, level) = AttackBuff.Value;
        for (int i = 0; i < 40; i++)
        {
            var caster = Caster(cls);
            var foe = Hero("Rival");
            var rig = NewRig(caster);
            await rig.Run("ExecutePvPSpell", caster, foe, new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = level }, rig.Result);
            if (!caster.HasStatus(StatusEffect.PowerStance)) continue;   // a failed cast
            int rounds = caster.ActiveStatuses[StatusEffect.PowerStance];
            string dur = rounds >= 999 ? Loc.GetIn(lang, "combat.whole_fight") : Loc.GetIn(lang, "combat.n_rounds", rounds);
            string pattern = System.Text.RegularExpressions.Regex.Escape(Loc.GetIn(lang, "combat.caster_power_surges", "Caster", "BONUS", dur))
                .Replace("BONUS", "[1-9][0-9]*");
            rig.Text.Should().MatchRegex(pattern);
            rig.Text.Split('\n').Should().OnlyContain(l => l.Length <= 79);
            return;
        }
        Assert.Fail("no cast succeeded");
    }
}
