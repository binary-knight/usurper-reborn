using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// A townsperson's goals after a save and a load, by both writers (the game's own save and the shared roster) and
/// both loaders (the game and the world simulator). A personal goal grows more urgent by one percent an hour. No
/// save carries the time of a goal, so a loaded one is held from the load on; read as year 1, it outweighed all.
/// </summary>
[Collection("SharedGameSingletons")]
public class GoalAge1325Tests : IDisposable
{
    private const string Wish = "Test Wish", Bond = "Test Bond";
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-goals-{Guid.NewGuid():N}.db");
    private readonly SqlSaveBackend _db;
    private readonly List<NPC> _rosterBefore;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, IncludeFields = true };

    public GoalAge1325Tests()
    {
        _db = new SqlSaveBackend(_path);
        _rosterBefore = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        OnlineStateManager.NoteRosterRestored(null);
    }

    public void Dispose()
    {
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        roster.Clear();
        roster.AddRange(_rosterBefore);
        OnlineStateManager.NoteRosterRestored(null);
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    /// <summary>One townsperson with a weak personal goal and a strong social one, both held for the given hours.</summary>
    private static NPC Person(double hours)
    {
        var npc = new NPC { ID = "npc_goal", Id = "npc_goal", Name1 = "Holder", Name2 = "Holder", Level = 10, HP = 100, MaxHP = 100 };
        npc.EnsureSystemsInitialized();
        var goals = npc.Brain!.Goals!;
        goals.AllGoals.Clear();
        goals.AddGoal(new Goal(Wish, GoalType.Personal, 0.4f) { CreatedTime = DateTime.Now.AddHours(-hours) });
        goals.AddGoal(new Goal(Bond, GoalType.Social, 0.9f) { CreatedTime = DateTime.Now.AddHours(-hours) });
        NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
        return npc;
    }

    private static async Task<List<NPCData>> Written(string writer) => writer == "own save"
        ? await (Task<List<NPCData>>)typeof(SaveSystem).GetMethod("SerializeNPCs", F)!.Invoke(SaveSystem.Instance, null)!
        : OnlineStateManager.SerializeCurrentNPCs();

    /// <summary>Through the text of a save; change may alter the record of each goal in it.</summary>
    private static List<NPCData> Stored(List<NPCData> data, Action<JsonObject>? change = null)
    {
        var text = JsonNode.Parse(JsonSerializer.Serialize(data, Json))!;
        if (change != null)
            foreach (var goal in text.AsArray().Single()!["currentGoals"]!.AsArray()) change(goal!.AsObject());
        return JsonSerializer.Deserialize<List<NPCData>>(text.ToJsonString(), Json)!;
    }

    private async Task Load(string loader, List<NPCData> data)
    {
        if (loader == "game") await GameEngine.Instance.RestoreNPCs(data);
        else typeof(WorldSimService).GetMethod("RestoreNPCsFromData", F)!.Invoke(new WorldSimService(_db), new object[] { data });
    }

    private static Goal Held(string name) =>
        NPCSpawnSystem.Instance.ActiveNPCs.Single(n => n.Name2 == "Holder").Brain!.Goals!.AllGoals.Single(g => g.Name == name);

    private static void HeldFor(double hours)
    {
        foreach (var name in new[] { Wish, Bond })
            (DateTime.Now - Held(name).CreatedTime).TotalHours.Should().BeApproximately(hours, 0.05, name);
    }

    [Theory]
    [InlineData("own save", "game"), InlineData("own save", "world"), InlineData("roster", "game"), InlineData("roster", "world")]
    public async Task TheGoals_ComeBack_WithTheirKindAndStrength(string writer, string loader)
    {
        Person(0);
        await Load(loader, Stored(await Written(writer)));
        Held(Wish).Type.Should().Be(GoalType.Personal);
        Held(Wish).Priority.Should().BeApproximately(0.4f, 0.001f);
        Held(Bond).Type.Should().Be(GoalType.Social);
        Held(Bond).Priority.Should().BeApproximately(0.9f, 0.001f);
    }

    [Theory]
    [InlineData("own save", "game"), InlineData("own save", "world"), InlineData("roster", "game"), InlineData("roster", "world")]
    public async Task TheStrongerGoal_StaysTheStronger_AfterALoad(string writer, string loader)
    {
        Person(0);
        Held(Bond).GetEffectivePriority().Should().BeGreaterThan(Held(Wish).GetEffectivePriority(), "so it was before the save");
        await Load(loader, Stored(await Written(writer)));
        Held(Bond).GetEffectivePriority().Should().BeGreaterThan(Held(Wish).GetEffectivePriority());
    }

    [Theory]
    [InlineData("own save", "game"), InlineData("own save", "world"), InlineData("roster", "game"), InlineData("roster", "world")]
    public async Task ALoadedGoal_IsHeldFromTheLoadOn(string writer, string loader)
    {
        Person(10);
        await Load(loader, Stored(await Written(writer)));
        HeldFor(0);
    }

    [Theory]
    [InlineData("game"), InlineData("world")]
    public async Task ATimeThatStandsInASave_IsNotUsed(string loader)
    {
        Person(0);
        await Load(loader, Stored(await Written("roster"), g => g["createdTime"] = DateTime.Now.AddDays(-30)));
        HeldFor(0);
    }

    /// <summary>A PIN of today's behaviour, not a wish: the loaded person's new brain already has its starting goals, and a saved goal of the same name is refused.</summary>
    [Theory]
    [InlineData("game"), InlineData("world")]
    public async Task Pin_ASavedStartingGoal_GivesWayToTheNewOne(string loader)
    {
        Person(0).Brain!.Goals!.AddGoal(new Goal("Survive", GoalType.Personal, 0.2f));
        await Load(loader, Stored(await Written("roster")));
        Held("Survive").Priority.Should().BeApproximately(0.6f, 0.001f, "the brain starts with it at that strength");
    }

    [Theory]
    [InlineData(1.0), InlineData(300.0)]   // after 300 hours the wish weighs more than the bond, so the roster lists them the other way round
    public void TimeAlone_IsNoChange_ToTheSharedRoster(double hours)
    {
        var npc = Person(0);
        var session = (OnlineStateManager)Activator.CreateInstance(typeof(OnlineStateManager), F, null, new object[] { _db, "door_a" }, null)!;
        session.NoteNpcBaseline();
        foreach (var g in npc.Brain!.Goals!.AllGoals) g.CreatedTime = g.CreatedTime.AddHours(-hours);
        session.SessionChangedKeys(OnlineStateManager.SerializeCurrentNPCs()).Should().BeEmpty();
        Held(Bond).Priority = 0.8f;
        session.SessionChangedKeys(OnlineStateManager.SerializeCurrentNPCs()).Should().ContainSingle("a goal that did change is still seen");
    }
}
