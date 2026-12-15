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
public class PartyPotionReport1318Tests : IDisposable
{
    private readonly string language = GameConfig.Language;
    private readonly bool pacing = Pacing.Disabled;
    public void Dispose()
    {
        GameConfig.Language = language;
        Pacing.Disabled = pacing;
    }

    [Theory]
    [InlineData("en", 12)]
    [InlineData("hu", 12)]
    [InlineData("en", 0)]
    [InlineData("hu", 0)]
    public async Task Summary_SeparatesManaAndHealingIncludingBorrowedAndWrapsLongRows(string lang, int supply)
    {
        GameConfig.Language = lang;
        Pacing.Disabled = true;
        var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        var engine = new CombatEngine(term);
        engine.SeedRandomForTests(1318);
        var ally = new Character
        {
            Name1 = new string('A', 30), Name2 = new string('A', 30), Level = 28,
            HP = 987, MaxHP = 1131, Mana = 0, MaxMana = 4000, ManaPotions = supply
        };
        var result = new CombatResult { Player = new Character(), CombatLog = new List<string>() };
        var stats = engine.StatsFor(ally);
        stats.PotionsDrunk = 3;
        stats.PotionsFromPlayer = 1;
        var drink = typeof(CombatEngine).GetMethod("TeammateUseManaPotion", BindingFlags.NonPublic | BindingFlags.Instance)!;
        async Task<bool> Drink() => await (Task<bool>)drink.Invoke(engine, new object[] { ally, result })!;
        (await Drink()).Should().Be(supply > 0);
        (await Drink()).Should().BeFalse();
        ally.ManaPotions.Should().Be(0);
        stats.ManaPotionsDrunk.Should().Be(supply);
        stats.PotionsDrunk.Should().Be(3);
        term.StreamWriterInternal!.Flush();
        output.SetLength(0);
        engine.PrintPartyFightSummary(result);
        term.StreamWriterInternal!.Flush();
        string shown = Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
        shown.Split('\n').Max(s => s.Length).Should().BeLessOrEqualTo(79);
        string text = Regex.Replace(shown, @"\s+", " ");
        text.Should().Contain($"3 (1 {Loc.Get("combat.party_summary_yours")})");
        if (lang == "en") text.Should().Contain("healing potions 3");
        text.Contains(Loc.Get("combat.party_summary_mana", supply)).Should().Be(supply > 0);
    }
}
