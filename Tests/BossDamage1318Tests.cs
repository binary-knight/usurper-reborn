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
public class BossDamage1318Tests : IDisposable
{
    private readonly string language = GameConfig.Language;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    public void Dispose()
    {
        GameConfig.Language = language;
        GameConfig.ScreenReaderMode = reader;
    }

    private static CombatResult Fight(int allies, int rounds)
    {
        var r = new CombatResult
        {
            Player = new Character { Name1 = "hero", Name2 = "Hero", Level = 20, Class = CharacterClass.Cleric },
            Monster = new Monster { Name = "Bone Lord", MaxHP = 2785, HP = 0, IsBoss = true },
            CurrentRound = rounds, TotalDamageDealt = 2951,
            Teammates = Enumerable.Range(0, allies).Select(i => new Character
            {
                Name1 = "member" + i, Name2 = new string((char)('A' + i), 30), Level = 18, HP = 60, MaxHP = 75
            }).ToList()
        };
        r.Tally.OnFightStart(new CombatFightStart(10, 1, 1 + allies, 1, 0));
        return r;
    }

    private static async Task<string> Render(CombatResult fight)
    {
        GameConfig.ScreenReaderMode = true;
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        var engine = new CombatEngine(term);
        var fn = typeof(CombatEngine).GetMethod("ShowBossKillSummary", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)fn.Invoke(engine, new object[] { fight, 50L, 5L })!;
        term.StreamWriterInternal!.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task WholeFight_CreditsBasicAbilitySpellAndThornsWithoutCountingIncomingDamage(string lang)
    {
        GameConfig.Language = lang;
        var r = Fight(4, 5);
        void Hit(CombatSide actor, long n, CombatEventKind kind) => r.Tally.OnEvent(new(actor, CombatSide.Monster, n, kind));
        foreach (var n in new[] { 593, 578, 636, 570 }) Hit(CombatSide.Player, n, CombatEventKind.Ability);
        foreach (var n in new[] { 187, 194, 193 }) Hit(CombatSide.Team, n, CombatEventKind.Ability);
        Hit(CombatSide.Team, 82, CombatEventKind.Basic);
        Hit(CombatSide.Team, 108, CombatEventKind.Spell);
        Hit(CombatSide.Player, 1, CombatEventKind.Basic);
        Hit(CombatSide.Player, 1, CombatEventKind.Basic);
        r.Tally.OnEvent(new(CombatSide.Monster, CombatSide.Player, 100, CombatEventKind.Basic));
        r.Tally.OnFightEnd(400);
        string text = await Render(r);
        text.Should().Contain(Loc.Get("combat.boss_summary_rounds_many", 5, 3143.ToString("N0")));
        text.Should().Contain(Loc.Get("combat.boss_damage_sources", 2379.ToString("N0"), 764.ToString("N0")));
        var lines = text.Split('\n');
        var share = lines.Single(l => l.Contains("#UsurperReborn"));
        share.Should().Contain(3143.ToString("N0")).And.NotContain(2951.ToString("N0"));
        lines.Where(l => !l.Contains("#UsurperReborn")).Should().OnlyContain(l => l.Length <= 79);
        r.TotalDamageDealt.Should().Be(2951);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Singular_AOneRoundWinHasNoFalsePlurals(int allies)
    {
        GameConfig.Language = "en";
        var r = Fight(allies, 1);
        r.Tally.OnEvent(new(CombatSide.Player, CombatSide.Monster, 2800, CombatEventKind.Basic));
        r.Tally.OnFightEnd(500);
        var text = await Render(r);
        text.Should().Contain("Rounds: 1.").And.NotContain("1 rounds").And.NotContain("1 allies");
        if (allies > 0) text.Should().Contain("Allies: 1.");
        text.Should().Contain("2,800");
    }
}
