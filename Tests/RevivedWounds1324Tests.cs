using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Data;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: a return from death ends the poison, the bleeding and the burning at the five ways back that set the health
/// themselves: a lost arena duel, a fall before a world boss, a defeat by an Old God, a death in one's sleep, and a hero
/// who was saved dead. The other ways are in Deaths1324Tests.
/// </summary>
[Collection("SharedGameSingletons")]
public class RevivedWounds1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance, S = BindingFlags.NonPublic | BindingFlags.Static;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-revived-{Guid.NewGuid():N}.db");
    private readonly SqlSaveBackend _db;
    private readonly bool _pacing = Pacing.Disabled;
    private readonly TerminalEmulator _term = new(new LineStream(new[] { "", "", "", "", "" }), new MemoryStream());

    public RevivedWounds1324Tests() { _db = new SqlSaveBackend(_path); Pacing.Disabled = true; }
    public void Dispose() { Pacing.Disabled = _pacing; SqliteConnection.ClearAllPools(); try { File.Delete(_path); } catch { } }

    internal static Character Wounded(long hp = 0)
    {
        var hero = new Character
        {
            Name1 = "Wounded", Name2 = "Wounded", Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 20, HP = hp, MaxHP = 400, BaseMaxHP = 400,
            Strength = 100, Defence = 100, ArmPow = 40, WeapPow = 50, Dexterity = 30, Gold = 1000, Experience = 500000, Poison = 30, PoisonTurns = 9,
        };
        foreach (var wound in new[] { StatusEffect.Poisoned, StatusEffect.Bleeding, StatusEffect.Burning }) hero.ActiveStatuses[wound] = 50;
        hero.ActiveStatuses[StatusEffect.Regenerating] = 50;      // what helps is not taken
        return hero;
    }

    internal static string Wounds(Character c) =>
        $"hp {c.HP}, poison {c.Poison}/{c.PoisonTurns}, poisoned {c.HasStatus(StatusEffect.Poisoned)}, bleeding {c.HasStatus(StatusEffect.Bleeding)}, burning {c.HasStatus(StatusEffect.Burning)}, regenerating {c.HasStatus(StatusEffect.Regenerating)}";

    private static string Clean(long hp) => $"hp {hp}, poison 0/0, poisoned False, bleeding False, burning False, regenerating True";

    [Fact]
    public async Task ALostArenaDuel()
    {
        var hero = Wounded();
        var arena = new ArenaLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(arena, _term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(arena, hero);
        var lost = new CombatResult { Player = hero, Outcome = CombatOutcome.PlayerDied };
        await (Task)typeof(ArenaLocation).GetMethod("ProcessPvPResult", F)!.Invoke(arena, new object[] { lost, new PlayerSummary { Username = "rival", DisplayName = "Rival", Level = 20 }, _db, 0L })!;
        Wounds(hero).Should().Be(Clean(200));
    }

    [Fact]
    public async Task AFallBeforeAWorldBoss()
    {
        var def = WorldBossDatabase.GetBossById("abyssal_leviathan")!;
        var data = new WorldBossRuntimeData { DefinitionId = def.Id, CurrentPhase = 1, ScaledLevel = 40, ScaledStrength = 50_000, ScaledDefence = 100, ScaledAgility = 80, AttacksPerRound = 2 };
        int id = await _db.SpawnScheduledWorldBoss(def.Name, 40, 200_000, 3, System.Text.Json.JsonSerializer.Serialize(data), def.Id, DateTime.UtcNow, 40, 1);
        var hero = Wounded(400);
        hero.Level = 40;
        hero.ActiveStatuses.Remove(StatusEffect.Regenerating);      // the fight itself counts it down
        var term = new TerminalEmulator(new LineStream(new[] { "A", "A", "A", "A", "A", "A", "" }), new MemoryStream());
        await (Task)typeof(WorldBossSystem).GetMethod("RunWorldBossCombat", F)!.Invoke(new WorldBossSystem(), new object[] { hero, term, _db, (await _db.GetWorldBossById(id))! })!;
        Wounds(hero).Should().Be(Clean(100).Replace("regenerating True", "regenerating False"));
    }

    [Fact]
    public async Task ADefeatByAnOldGod()
    {
        var hero = Wounded();
        var god = OldGodsData.GetGodBossData(OldGodType.Maelketh);
        await (Task)typeof(OldGodBossSystem).GetMethod("HandlePlayerDefeated", F)!.Invoke(OldGodBossSystem.Instance, new object[] { hero, god, _term })!;
        Wounds(hero).Should().Be(Clean(100));
    }

    [Fact]
    public async Task ADeathInOnesSleep()
    {
        var hero = Wounded(400);
        await _db.RegisterSleepingPlayer("wounded", "dormitory", "[]", 0);
        await _db.MarkSleepingPlayerDead("wounded");
        var name = typeof(DoorMode).GetField("_onlineUsername", S)!;
        var was = name.GetValue(null);
        var engine = new GameEngine();
        typeof(GameEngine).GetField("terminal", F)!.SetValue(engine, _term);
        engine.CurrentPlayer = hero;
        name.SetValue(null, "wounded");
        try { (await (Task<string?>)typeof(GameEngine).GetMethod("HandleSleepReport", F)!.Invoke(engine, new object[] { _db })!).Should().Be("dormitory"); }
        finally { name.SetValue(null, was); }
        Wounds(hero).Should().Be(Clean(100));
    }

    /// <summary>The whole login of a save with no health left, in a fresh copy of the game.</summary>
    [Fact]
    public void AHeroSavedDead() => IsolatedGame.Run(nameof(RecruitPoolRuns.LoadAHeroSavedDead), "").Should().EndWith("poison 0/0, poisoned False, bleeding False, burning False, regenerating True; alive");
}

internal static partial class RecruitPoolRuns
{
    public static string LoadAHeroSavedDead(string _)
    {
        var w = new Dissolution1324("no");
        try
        {
            w.StartSinglePlayer(resolved: false).GetAwaiter().GetResult();
            var hero = RevivedWounds1324Tests.Wounded();
            hero.Name1 = hero.Name2 = Dissolution1324.Name;
            hero.AI = CharacterAI.Human;
            Assert.True(SaveSystem.Instance.SaveGame(Dissolution1324.Name, hero).GetAwaiter().GetResult());
            ((Task)typeof(GameEngine).GetMethod("LoadSaveByFileName", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w.Engine, new object[] { Dissolution1324.Name + ".json" })!).GetAwaiter().GetResult();
            var back = w.Engine.CurrentPlayer!;
            return RevivedWounds1324Tests.Wounds(back) + (back.HP > 0 ? "; alive" : "; dead");
        }
        finally { w.Done(); }
    }
}
