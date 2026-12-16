using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: Divine Favor saving a Faith member with the enemy still alive ends the fight as an escape. It set no outcome
/// before, and an unset outcome reads as a victory: the room was cleared, an Old God counted as beaten and the callers
/// paid. The rooms are in FloorFlush128Tests; here the engine, an Old God, a fight outside the dungeon and the
/// harassed woman, whose thanks asked only that the player lived.
/// </summary>
[Collection("SharedGameSingletons")]
public class DivineFavor1318Tests
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    /// <summary>The session's player in the Faith at a rank whose favor never fails, put back on Dispose.</summary>
    internal sealed class CertainFavor : IDisposable
    {
        private readonly FactionSystem _factions = FactionSystem.Instance;
        private readonly object? _faction, _rank;
        private static PropertyInfo Prop(string name) => typeof(FactionSystem).GetProperty(name, F)!;
        public CertainFavor()
        {
            _faction = Prop("PlayerFaction").GetValue(_factions);
            _rank = Prop("FactionRank").GetValue(_factions);
            Prop("PlayerFaction").SetValue(_factions, Faction.TheFaith);
            Prop("FactionRank").SetValue(_factions, 80);
            _factions.GetDivineFavorChance().Should().BeGreaterThan(1f);
        }
        public void Dispose()
        {
            Prop("PlayerFaction").SetValue(_factions, _faction);
            Prop("FactionRank").SetValue(_factions, _rank);
        }
    }

    /// <summary>A hero who can neither win a fight nor survive it.</summary>
    internal static Character Doomed(string name = "Favored") => new()
    {
        Name1 = name, Name2 = name, AI = CharacterAI.Human, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
        Level = 1, HP = 2, MaxHP = 30, BaseMaxHP = 30, Strength = 1, BaseStrength = 1, Defence = 0, BaseDefence = 0,
        Dexterity = 1, BaseDexterity = 1, Agility = 1, BaseAgility = 1, Constitution = 1, BaseConstitution = 1,
        Stamina = 1, BaseStamina = 1, Mental = 100, AutoHeal = false, CombatSpeed = CombatSpeed.Instant, Resurrections = 3,
    };

    private static (TerminalEmulator Term, MemoryStream Output) Terminal(params string[] first)
    {
        var output = new MemoryStream();
        var lines = first.Concat(Enumerable.Range(0, 120).SelectMany(_ => new[] { "A", "" }))
            .Concat(Enumerable.Range(0, 60).SelectMany(_ => new[] { "P", "N" })).Concat(Enumerable.Repeat("", 40));   // a drop is passed on, then plain keys
        return (new TerminalEmulator(new LineStream(lines), output), output);
    }

    private static string Text(TerminalEmulator term, MemoryStream output)
    {
        term.StreamWriterInternal?.Flush();
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static async Task<(CombatResult Result, Character Hero)> Rescued()
    {
        var hero = Doomed();
        var (term, _) = Terminal();
        var brute = new Monster { Name = "Brute A", Level = 8, HP = 5000, MaxHP = 5000, Strength = 400, Defence = 5, Experience = 900, Gold = 900, IsActive = true, FamilyName = "Undead" };
        var result = await new CombatEngine(term).PlayerVsMonster(hero, brute, null, false);
        hero.DivineFavorTriggeredThisCombat.Should().BeTrue("the rescue ended the fight");
        brute.HP.Should().BeGreaterThan(0);
        return (result, hero);
    }

    [Fact]
    public async Task TheRescue_EndsTheFightAsAnEscape_WithNothingWon()
    {
        using var faith = new CertainFavor();
        var (result, hero) = await Rescued();
        result.Outcome.Should().Be(CombatOutcome.PlayerEscaped);
        result.DefeatedMonsters.Should().BeEmpty();
        hero.HP.Should().Be(Math.Max(1, hero.MaxHP / 10));
        (hero.Experience, hero.Gold, hero.Resurrections).Should().Be((0L, 0L, 3), "nothing is won and no resurrection is spent");
    }

    [Fact]
    public async Task AnOldGod_IsNotBeaten_ByTheRescue()
    {
        using var faith = new CertainFavor();
        var (fight, hero) = await Rescued();
        var story = StoryProgressionSystem.Instance;
        var before = story.OldGodStates[OldGodType.Maelketh].Status;
        int artifacts = ArtifactSystem.Instance.GetCollectedCount();
        var boss = OldGodsData.GetGodBossData(OldGodType.Maelketh);
        var (term, output) = Terminal("");
        var result = await (Task<BossEncounterResult>)typeof(OldGodBossSystem).GetMethod("ConvertToBossResult", F)!
            .Invoke(OldGodBossSystem.Instance, new object[] { fight, boss, false, term })!;
        result.Outcome.Should().Be(BossOutcome.Fled);
        result.Success.Should().BeFalse();

        var dungeon = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dungeon, hero);
        await (Task)typeof(DungeonLocation).GetMethod("HandleGodEncounterResult", F)!.Invoke(dungeon, new object[] { result, hero, term })!;
        Text(term, output).Should().NotContain(Loc.Get("dungeon.god_fallen"));
        story.OldGodStates[OldGodType.Maelketh].Status.Should().Be(before, "the god is as it was");
        ArtifactSystem.Instance.GetCollectedCount().Should().Be(artifacts);
        (hero.Experience, hero.Gold, hero.GodSlayerCombats).Should().Be((0L, 0L, 0));
    }

    [Fact]
    public async Task InTheWilderness_TheRescue_PaysNoBonus()
    {
        using var faith = new CertainFavor();
        var (fight, hero) = await Rescued();
        var wilds = new WildernessLocation();
        var (term, output) = Terminal();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(wilds, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(wilds, hero);
        wilds.ApplyCombatResult(fight, WildernessData.Regions[0]);
        hero.Gold.Should().Be(0);
        wilds.ApplyCombatResult(new CombatResult { Player = hero, Outcome = CombatOutcome.Victory }, WildernessData.Regions[0]);
        hero.Gold.Should().BeGreaterThan(0, "a win does pay it");
    }

    private static async Task<(Character Hero, string Text)> Damsel(Character hero)
    {
        var (term, output) = Terminal("H");
        var dungeon = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dungeon, hero);
        typeof(DungeonLocation).GetField("currentDungeonLevel", F)!.SetValue(dungeon, 40);
        typeof(DungeonLocation).GetField("dungeonRandom", F)!.SetValue(dungeon, new Random(7));
        await (Task)typeof(DungeonLocation).GetMethod("HarassedWomanEncounter", F)!.Invoke(dungeon, Array.Empty<object>())!;
        return (hero, Text(term, output));
    }

    [Fact]
    public async Task TheHarassedWoman_ThanksAWinner_AndNotOneWhoGotAway()
    {
        using (new CertainFavor())
        {
            var (saved, text) = await Damsel(Doomed());
            saved.HP.Should().BeGreaterThan(0);
            saved.DivineFavorTriggeredThisCombat.Should().BeTrue();
            text.Should().NotContain(Loc.Get("dungeon.damsel_thanks"));
            (saved.Gold, saved.Chivalry).Should().Be((0L, 0L));
        }
        var strong = Doomed("Winner");
        strong.Level = 30;
        strong.HP = strong.MaxHP = strong.BaseMaxHP = 9000;
        strong.Strength = strong.BaseStrength = 900;
        strong.Dexterity = strong.BaseDexterity = 200;
        strong.Defence = strong.BaseDefence = 300;
        var (winner, won) = await Damsel(strong);
        won.Should().Contain(Loc.Get("dungeon.damsel_thanks"));
        winner.Gold.Should().BeGreaterThan(0);
    }
}
