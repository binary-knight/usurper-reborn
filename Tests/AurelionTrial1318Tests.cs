using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class AurelionTrial1318Tests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static Character Hero(string name) => new()
    {
        Name1 = name, Name2 = name, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
        Level = 85, HP = 10000, MaxHP = 10000, BaseMaxHP = 10000,
        Strength = 400, BaseStrength = 400, Defence = 200, BaseDefence = 200,
        Dexterity = 100, BaseDexterity = 100, Agility = 100, BaseAgility = 100,
        Constitution = 150, BaseConstitution = 150, Mental = 80, Stamina = 100,
        CombatSpeed = CombatSpeed.Instant, MKills = 5
    };

    private static CombatEngine Engine(OldGodType god, MemoryStream output)
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("A\n", 20))));
        var engine = new CombatEngine(new TerminalEmulator(input, output));
        engine.SeedRandomForTests(1310);
        engine.BossContext = new BossCombatContext
        {
            GodType = god, BossData = OldGodsData.GetGodBossData(god), AttacksPerRound = 1
        };
        return engine;
    }

    [Theory]
    [InlineData(OldGodType.Aurelion, SettlementBuffType.Militia, 3)]
    [InlineData(OldGodType.Aurelion, SettlementBuffType.DamageBonus, 2)]
    [InlineData(OldGodType.Terravok, SettlementBuffType.Militia, 2)]
    public async Task OnlyAurelionLeavesTheRosterOutsideAndPreservesPaidMilitia(
        OldGodType god, SettlementBuffType buff, int remaining)
    {
        var hero = Hero("Pilgrim");
        hero.SettlementBuffType = (int)buff;
        hero.SettlementBuffCombats = 3;
        var ally = Hero("Escort");
        var party = new List<Character> { ally };
        var output = new MemoryStream();
        var engine = Engine(god, output);
        var foe = new Monster { Name = "Sentinel", Level = 1, MaxHP = 1, HP = 1, Strength = 1 };
        var result = await engine.PlayerVsMonsters(hero, new() { foe }, party, offerMonkEncounter: false);
        Assert.Equal(CombatOutcome.Victory, result.Outcome);
        Assert.Same(ally, Assert.Single(party));
        string text = Encoding.UTF8.GetString(output.ToArray());
        if (god == OldGodType.Aurelion)
        {
            Assert.Empty(result.Teammates);
            Assert.DoesNotContain(Loc.Get("settlement.militia_name"), text);
        }
        else
        {
            Assert.Same(ally, Assert.Single(result.Teammates));
            Assert.Contains(Loc.Get("settlement.militia_name"), text);
        }
        Assert.Equal(remaining, hero.SettlementBuffCombats);
    }

    [Theory]
    [InlineData(OldGodType.Aurelion, "Sylvana", GodDomain.None)]
    [InlineData(OldGodType.Terravok, "Sylvana", GodDomain.Nature)]
    [InlineData(OldGodType.Aurelion, "Judicar", GodDomain.Law)]
    public async Task TheTrialWithholdsOnlyTheBeastAndKeepsItsDailyUse(OldGodType god, string patron, GodDomain expected)
    {
        var hero = Hero("Devotee");
        Assert.True(GodRegistry.SetWorshippedGod(hero, patron));
        hero.GodFavor = 80;
        FavorSystem.Bind(hero);
        hero.MiracleUsedToday = false;
        var engine = Engine(god, new MemoryStream());
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(engine, hero);
        var foe = new Monster { Name = "Guardian", Level = 85, MaxHP = 100000, HP = 100000, IsBoss = true };
        var result = new CombatResult { Player = hero, Monsters = new() { foe }, Teammates = new() };
        var offer = typeof(CombatEngine).GetMethod("MiracleOffered", Private)!;
        Assert.Equal(expected, offer.Invoke(engine, new object[] { hero, result.Monsters, result }));
        var action = new CombatAction { Type = CombatActionType.Miracle };
        await (Task)typeof(CombatEngine).GetMethod("ExecuteMiracle", Private)!
            .Invoke(engine, new object[] { hero, result.Monsters, action, result })!;
        Assert.Equal(expected != GodDomain.None, hero.MiracleUsedToday);
        Assert.Equal(expected == GodDomain.Nature, result.Teammates.Any(t => t.IsMiracleAlly));
    }
}
