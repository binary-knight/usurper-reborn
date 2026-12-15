using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class GroupNarration1318Tests
{
    private const string Name = "Captain";

    private static (LocRecording recording, string capture) Capture(string source, Action<TerminalEmulator> write)
    {
        using var language = Loc.RenderLanguage(source);
        var term = new TerminalEmulator(Stream.Null, Stream.Null);
        term.StartCapture();
        var rec = Loc.BeginRecording();
        try { write(term); }
        finally { Loc.EndRecording(rec); }
        return (rec, term.StopCapture()!);
    }

    private static string AsReader((LocRecording recording, string capture) source, string lang, string name = Name)
    {
        string result = CombatEngine.CapturedInLanguage(source.recording, source.capture, lang, name);
        foreach (var row in result.Split('\n'))
            UIHelper.VisibleLength(row.TrimEnd('\r')).Should().BeLessThanOrEqualTo(79);
        var plain = UIHelper.StripAnsi(result);
        plain.Should().NotContain("[/]").And.NotContain("[bright_red]").And.NotContain("[bright_cyan]");
        return Regex.Replace(plain, @"\s+", " ").Trim();
    }

    private static string Plain(string value) => Regex.Replace(value, @"\[/?[a-z_]+\]|\[/\]", "");

    [Theory]
    [InlineData("en", "en")]
    [InlineData("en", "hu")]
    [InlineData("hu", "en")]
    [InlineData("fr", "es")]
    [InlineData("es", "it")]
    [InlineData("zh", "fr")]
    [InlineData("it", "zh")]
    public void Attack_TheMonsterAndThePlayerKeepTheirRolesAcrossAllColoredForms(string source, string lang)
    {
        foreach (var tier in Enum.GetValues<CombatMessages.DamageTier>())
        {
            for (int i = 0; i < CombatMessages.FormCount("monster", tier); i++)
            {
                var captured = Capture(source, term =>
                {
                    string action = Loc.Get(CombatMessages.FormKey("monster", tier, i), "bright_red", "Drake");
                    foreach (var row in CombatMessages.Rows(action)) term.WriteLine(row);
                });
                string key = "combat.monster_vs." + tier.ToString().ToLowerInvariant();
                Loc.HasIn(lang, key).Should().BeTrue();
                var expected = Loc.GetIn(lang, key, "bright_red", "Drake", Name);
                AsReader(captured, lang).Should().Be(Plain(expected));
            }
            for (int i = 0; i < CombatMessages.FormCount("player", tier); i++)
            {
                object[] args = tier == CombatMessages.DamageTier.Miss ? new object[] { "Drake" } : new object[] { "Drake", "red", 514 };
                var captured = Capture(source, term =>
                {
                    string action = Loc.Get(CombatMessages.FormKey("player", tier, i), args);
                    foreach (var row in CombatMessages.Rows(action)) term.WriteLine(row);
                });
                var expected = Loc.GetIn(lang, CombatMessages.FormKey("ally", tier, i), args.Prepend(Name).ToArray());
                AsReader(captured, lang).Should().Be(Plain(expected));
            }
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void LongTarget_RejoinsTheColoredRowsBeforeUsingTheReadersOwnWidth(string lang)
    {
        string monster = string.Join(" ", Enumerable.Repeat("Ancient", 9)) + " Drake";
        string leader = new string('A', GameConfig.MaxNameLength);
        var captured = Capture("en", term =>
        {
            string hit = Loc.Get("combat.msg.monster.severe.2", "bright_red", monster);
            foreach (var row in CombatMessages.Rows(hit)) term.WriteLine(row);
            term.WriteLine(Loc.Get("combat.monster_hits", monster, 290));
        });
        UIHelper.StripAnsi(captured.capture).Should().Contain("you!");
        var expected = Plain(Loc.GetIn(lang, "combat.monster_vs.severe", "bright_red", monster, leader));
        AsReader(captured, lang, leader).Should().Contain(expected)
            .And.Contain(Loc.GetIn(lang, "combat.monster_hits_companion", monster, leader, 290));
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData("hu", "en")]
    [InlineData("en", "hu")]
    [InlineData("fr", "zh")]
    [InlineData("it", "es")]
    [InlineData("es", "fr")]
    [InlineData("zh", "it")]
    public void Regeneration_AndOtherStatusChangesNameTheRightCharacter(string source, string lang)
    {
        var keys = new[] { "troll_regen", "shrine_terravok_regen", "blessed_aura", "poison_courses",
            "drug_drain", "equip_hp_regen", "equip_mana_regen", "divine_protection_absorbs" };
        var captured = Capture(source, term =>
        {
            foreach (string key in keys) term.WriteLine(Loc.Get("combat." + key, 23));
            term.WriteLine(Loc.Get("base.poison_cleared"));
            term.WriteLine(Loc.Get("combat.lifedrinker", 1));
            term.WriteLine(Loc.Get("combat.critical_miss"));
        });
        var text = AsReader(captured, lang);
        foreach (string key in keys)
            text.Should().Contain(Loc.GetIn(lang, "combat." + key + "_third", Name, 23));
        text.Should().Contain(Loc.GetIn(lang, "combat.poison_cleared_third", Name));
        text.Should().Contain(Loc.GetIn(lang, "combat.tm_lifedrinker", Name, 1));
        text.Should().Contain(Loc.GetIn(lang, "combat.critical_miss_third", Name));
        if (lang == "en") text.Should().NotContain("You regenerate").And.NotContain("your");
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData("en", "hu")]
    [InlineData("hu", "en")]
    [InlineData("zh", "fr")]
    public void AllySpell_TheCastAndTheCappedGainAgreeOnTheRecipient(string source, string lang)
    {
        var captured = Capture(source, term =>
        {
            var leader = new Character { Name1 = Name, Name2 = Name };
            var target = CombatEngine.TeammateSpellTargetName(leader, leader);
            target.Should().Be(Loc.GetIn(source, "combat.you_lowercase"));
            UIHelper.WriteRow(term, Loc.Get("combat.teammate_casts_on", "Mira", "Cure", target));
            term.WriteLine(Loc.Get("combat.ally_recovers_hp", Name, 248));
            term.WriteLine(Loc.Get("combat.teammate_casts_on", "Mira", "Cure", "Healer"));
        });
        var text = AsReader(captured, lang);
        text.Should().Contain(Loc.GetIn(lang, "combat.teammate_casts_on", "Mira", "Cure", Name))
            .And.Contain(Loc.GetIn(lang, "combat.ally_recovers_hp", Name, 248))
            .And.Contain(Loc.GetIn(lang, "combat.teammate_casts_on", "Mira", "Cure", "Healer"));
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData("en", "hu")]
    [InlineData("hu", "en")]
    [InlineData("es", "it")]
    [InlineData("it", "fr")]
    [InlineData("fr", "zh")]
    [InlineData("zh", "es")]
    public void Ability_TheLeaderIsNamedWhenBurnedButAnotherTargetIsNotReplaced(string source, string lang)
    {
        var captured = Capture(source, term =>
        {
            UIHelper.WriteRow(term, Loc.Get("mability.burn_scorch.you", "Elemental"));
            term.WriteLine(Loc.Get("combat.afflicted_with", CombatEngine.StatusName(StatusEffect.Burning)), "yellow");
            UIHelper.WriteRow(term, Loc.Get("mability.burn_scorch.ally", "Elemental", "Healer"));
        });
        AsReader(captured, lang)
            .Should().Contain(Loc.GetIn(lang, "mability.burn_scorch.ally", "Elemental", Name))
            .And.Contain(Loc.GetIn(lang, "combat.companion_afflicted", Name, Loc.GetIn(lang, "status.burning")))
            .And.Contain(Loc.GetIn(lang, "mability.burn_scorch.ally", "Elemental", "Healer"));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void LongSpell_LeaderPronounAtTheLineBreakUsesTheNameOnlyForTheRecipient(string lang)
    {
        string spell = string.Join(" ", Enumerable.Repeat("Ancient", 9));
        var captured = Capture("en", term =>
        {
            var leader = new Character { Name1 = Name, Name2 = Name };
            var target = CombatEngine.TeammateSpellTargetName(leader, leader);
            UIHelper.WriteRow(term, Loc.Get("combat.teammate_casts_on", "Mira", spell, target));
        });
        AsReader(captured, lang).Should().Be(Loc.GetIn(lang, "combat.teammate_casts_on", "Mira", spell, Name).Trim());
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData("en", "hu")]
    [InlineData("hu", "en")]
    [InlineData("es", "it")]
    [InlineData("it", "fr")]
    [InlineData("fr", "zh")]
    [InlineData("zh", "es")]
    public void AllyHeal_PlayerAndWitnessBothSeeTheActualHealing(string source, string lang)
    {
        var captured = Capture(source, term =>
        {
            CombatEngine.WriteAllyHeal(term, true, Loc.Get("combat.actor_you"), "Scout", 359);
            CombatEngine.WriteAllyHeal(term, false, "Mira", "Scout", 60);
        });
        string direct = UIHelper.StripAnsi(captured.capture);
        direct.Should().Contain(Loc.GetIn(source, "combat.you_heal_target_hp", "Scout", 359));
        if (source == "en") direct.Should().Contain("You heal Scout for 359 HP!");
        string other = AsReader(captured, lang);
        other.Should().Contain(Loc.GetIn(lang, "combat.heals_target_hp", Name, "Scout", 359))
            .And.Contain(Loc.GetIn(lang, "combat.heals_target_hp", "Mira", "Scout", 60));
        if (lang == "en") other.Should().Contain("Captain heals Scout for 359 HP!").And.NotContain("healss");
    }

    [Theory]
    [InlineData("en", "en")]
    [InlineData("hu", "en")]
    [InlineData("en", "hu")]
    [InlineData("es", "it")]
    [InlineData("it", "fr")]
    [InlineData("fr", "zh")]
    [InlineData("zh", "es")]
    public void Taunt_TheNamedPlayerDrawsTheAttackAndTakesTheDamage(string source, string lang)
    {
        const string foe = "Maelketh, The Broken Blade";
        var captured = Capture(source, term =>
        {
            UIHelper.WriteRow(term, Loc.Get("combat.taunt_target", foe));
            UIHelper.WriteRow(term, Loc.Get("combat.taunt_enraged", foe));
            UIHelper.WriteRow(term, Loc.Get("combat.taunt_draw_ire", foe));
            term.WriteLine(Loc.Get("combat.monster_attacks", foe));
            term.WriteLine("  " + Loc.Get("combat.you_take_damage", 951));
        });
        AsReader(captured, lang)
            .Should().Contain(Loc.GetIn(lang, "combat.taunt_target_third", Name, foe))
            .And.Contain(Loc.GetIn(lang, "combat.taunt_enraged_third", Name, foe))
            .And.Contain(Loc.GetIn(lang, "combat.taunt_draw_ire_third", Name, foe))
            .And.Contain(Loc.GetIn(lang, "combat.monster_attacks_companion", foe, Name))
            .And.Contain(Loc.GetIn(lang, "combat.target_takes_damage_flat", Name, 951));
    }
}
