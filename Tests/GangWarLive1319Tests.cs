using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.19: a gang war on the live server. Another player's login restores the shared NPCs from the stored copy, as new
/// objects, while the war holds the ones it started with. The town the war won must still change hands.
/// </summary>
[Collection("SharedGameSingletons")]
public class GangWarLive1319Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags SF = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo Online = typeof(DoorMode).GetField("_onlineMode", SF)!;
    private static readonly FieldInfo FallbackInstance = typeof(OnlineStateManager).GetField("_fallbackInstance", SF)!;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, IncludeFields = true };
    private const string Mine = "Live Mine", Theirs = "Live Theirs";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-gangwar-live-{Guid.NewGuid():N}.db");
    private readonly SqlSaveBackend _db;
    private readonly bool _online = (bool)Online.GetValue(null)!;
    private readonly object? _instance = FallbackInstance.GetValue(null);
    private readonly King? _king = CastleLocation.GetCurrentKing();
    private readonly long? _version = OnlineStateManager.RoyalCourtVersion;
    private readonly bool _loaded = CastleLocation.RoyalCourtLoadedFromShared;
    private readonly List<NPC> _roster = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly bool _pacing = Pacing.Disabled;
    private static readonly FieldInfo ServerInstance = typeof(UsurperRemake.Server.MudServer).GetField("_instance", SF)!;
    private readonly object? _server = ServerInstance.GetValue(null);
    private int _logins;

    public GangWarLive1319Tests()
    {
        _db = new SqlSaveBackend(_path);
        Pacing.Disabled = true;
        Online.SetValue(null, true);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        OnlineStateManager.NoteRosterRestored(null);
        ServerInstance.SetValue(null, new UsurperRemake.Server.MudServer(0, ":memory:"));   // as on the server: ActiveNPCs hands out a copy
        FallbackInstance.SetValue(null, Activator.CreateInstance(typeof(OnlineStateManager), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { _db, "login" }, null));
    }

    public void Dispose()
    {
        ServerInstance.SetValue(null, _server);
        Online.SetValue(null, _online);
        FallbackInstance.SetValue(null, _instance);
        CastleLocation.SetKing(_king!);
        CastleLocation.RoyalCourtLoadedFromShared = _loaded;
        OnlineStateManager.NoteRoyalCourtVersion(_version);
        OnlineStateManager.NoteRosterRestored(null);
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        roster.Clear();
        roster.AddRange(_roster);
        Pacing.Disabled = _pacing;
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    private static NPC Npc(string name, string team, bool turf, bool dead = false)
    {
        var npc = new NPC { ID = "npc_" + name, Id = "npc_" + name, Name1 = name, Name2 = name, Sex = CharacterSex.Male, Class = CharacterClass.Warrior,
            Race = CharacterRace.Human, Level = 5, HP = 30, MaxHP = 30, BaseMaxHP = 30, Strength = 5, BaseStrength = 5, Team = team, CTurf = turf };
        npc.EnsureSystemsInitialized();
        if (dead) { npc.HP = 0; npc.IsDead = true; }
        NPCSpawnSystem.Instance.AddRestoredNPC(npc);
        return npc;
    }

    private void Store() =>
        _db.SaveWorldState(OnlineStateManager.KEY_NPCS, JsonSerializer.Serialize(OnlineStateManager.SerializeCurrentNPCs(), Json)).GetAwaiter().GetResult();

    /// <summary>The shared part of another player's login: the stored NPCs become the live roster.</summary>
    private void AnotherLogin()
    {
        var osm = OnlineStateManager.Instance!;
        var npcs = osm.LoadSharedNPCs().GetAwaiter().GetResult();
        npcs.Should().NotBeNullOrEmpty();
        GameEngine.Instance.RestoreNPCs(npcs!, osm.NpcsVersion).GetAwaiter().GetResult();
        _logins++;
    }

    private static NPC Live(string name) => NPCSpawnSystem.Instance.ActiveNPCs.Single(n => n.Name2 == name);

    private static List<string> Holders() =>
        NPCSpawnSystem.Instance.ActiveNPCs.Where(n => n.CTurf).Select(n => n.Team).Distinct().OrderBy(t => t).ToList();

    /// <summary>The real gang war at Anchor Road, with another login before the given answer (0 the challenge, 1 the speed, 2 the fight).</summary>
    private async Task<string> War(int? loginAt, bool won = true, Action<int>? before = null)
    {
        Store();
        AnotherLogin();   // the leader's own
        var hero = MentalRecovery1115Tests.Hero("Live Leader", 100);
        hero.Level = 50; hero.HP = hero.MaxHP = hero.BaseMaxHP = 50000; hero.Strength = hero.BaseStrength = 5000; hero.Dexterity = 500; hero.WeapPow = 5000;
        hero.Team = Mine; hero.TFights = 3;
        var output = new MemoryStream();
        var answers = new[] { "1", "F" }.Concat(Enumerable.Repeat("A", 80));
        var term = new TerminalEmulator(new LineStream(answers, n => { before?.Invoke(n); if (n == loginAt) AnotherLogin(); }), output);
        var road = new AnchorRoadLocation();
        foreach (var (field, value) in new (string, object)[] { ("currentPlayer", hero), ("terminal", term) })
            typeof(BaseLocation).GetField(field, F)!.SetValue(road, value);
        await (Task)typeof(AnchorRoadLocation).GetMethod("StartGangWar", F)!.Invoke(road, null)!;
        hero.CTurf.Should().Be(won, MentalRecovery1115Tests.Text(output));
        _logins.Should().Be(loginAt == null ? 1 : 2);
        return MentalRecovery1115Tests.Text(output);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheTownAWarWon_ChangesHands_ThoughAnotherPlayerLogsInMeanwhile(int? loginAt)
    {
        Npc("Live Mate", Mine, false);
        Npc("Live Foe", Theirs, true);
        await War(loginAt);
        Holders().Should().Equal(new[] { Mine }, "in the live roster");
        AnotherLogin();
        Holders().Should().Equal(new[] { Mine }, "after the next login");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task ATownTakenUnopposed_ChangesHands_ThoughAnotherPlayerLogsInMeanwhile(int? loginAt)
    {
        Npc("Live Mate", Mine, false);
        Npc("Live Foe", Theirs, true, dead: true);
        (await War(loginAt)).Should().Contain(Loc.Get("anchor_road.ghost_takeover", Theirs));
        Holders().Should().Equal(new[] { Mine }, "in the live roster");
        AnotherLogin();
        Holders().Should().Equal(new[] { Mine }, "after the next login");
    }

    // ---------- who is there to fight ----------

    [Fact]
    public async Task AHolder_DeadInTheRosterALoginBrought_IsNotFought()
    {
        Npc("Live Mate", Mine, false);
        Npc("Live Foe", Theirs, true);
        string text = await War(0, before: n =>
        {
            if (n != 0) return;
            var foe = Live("Live Foe");
            foe.IsDead = true;      // in the stored roster only
            Store();
            foe.IsDead = false;
        });
        text.Should().Contain(Loc.Get("anchor_road.ghost_takeover", Theirs));
        Holders().Should().Equal(Mine);
    }

    [Fact]
    public async Task AFoe_InTheRosterALoginBroughtBeforeTheFight_IsFoughtToo()
    {
        Npc("Live Mate", Mine, false);
        Npc("Live Foe", Theirs, true);
        string text = await War(1, before: n => { if (n == 1) { Npc("Live Second", Theirs, true); Store(); } });
        text.Should().Contain(Loc.Get("ui.defeated_all_members", 2, Theirs));
        Live("Live Second").IsDead.Should().BeTrue();
    }

    // ---------- the fallen ----------

    /// <summary>The war with the world simulator's deaths, and the news it wrote.</summary>
    private async Task<List<string>> WarWithNews(int? loginAt, bool won, Action<int>? before = null)
    {
        var field = typeof(WorldSimulator).GetField("_instance", SF)!;
        var instance = field.GetValue(null);
        var news = new List<string>();
        string language = GameConfig.Language;
        NewsSystem.Instance.SetCatchUpBuffer(news);
        try
        {
            GameConfig.Language = "en";
            _ = new WorldSimulator();
            await War(loginAt, won, before);
            return news;
        }
        finally
        {
            GameConfig.Language = language;
            NewsSystem.Instance.ClearCatchUpBuffer();
            field.SetValue(null, instance);
        }
    }

    private static NPC Champion(string name, string team, bool turf)
    {
        var npc = Npc(name, team, turf);
        npc.Level = 60; npc.HP = npc.MaxHP = npc.BaseMaxHP = 5_000_000; npc.Strength = npc.BaseStrength = 500_000; npc.Dexterity = npc.BaseDexterity = 5000;
        return npc;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2)]
    public async Task AKillInALostWar_IsStoredAtOnce(int? loginAt)
    {
        Npc("Live Foe", Theirs, true);
        Champion("Live Champion", Theirs, true);
        var news = await WarWithNews(loginAt, won: false);
        news.Should().Contain(Loc.GetIn("en", "anchor_road.news_gang_war_repelled", Theirs, Mine), string.Join("\n", news));
        Live("Live Foe").IsDead.Should().BeTrue("in the live roster");
        AnotherLogin();   // before any periodic save
        Live("Live Foe").IsDead.Should().BeTrue("after the next login");
        Live("Live Foe").HP.Should().Be(0);
        Live("Live Champion").IsDead.Should().BeFalse();
        Holders().Should().Equal(Theirs);
    }

    [Fact]
    public async Task AFoeKilled_WhileAnotherPlayerLogsIn_IsDeadOnce()
    {
        Npc("Live Mate", Mine, false);
        Npc("Live Foe", Theirs, true);
        NPC? fought = null;
        var news = await WarWithNews(2, won: true, before: n => { if (n == 2) fought = Live("Live Foe"); });
        var live = Live("Live Foe");
        live.Should().NotBeSameAs(fought, "the login made new objects");
        fought!.IsDead.Should().BeTrue();
        live.IsDead.Should().BeTrue();
        live.HP.Should().Be(0);
        live.IsPermaDead.Should().Be(fought.IsPermaDead);
        news.Count(l => l.Contains("Live Foe") && !l.Contains(Theirs)).Should().Be(1, string.Join("\n", news));
        AnotherLogin();
        Live("Live Foe").IsDead.Should().BeTrue();
    }

    [Fact]
    public void Settle_LeavesAlone_WhoCameBack_ChangedTeams_LeftTheRoster_OrDiedOtherwise()
    {
        NPC Fought(string name, string team, long hp, bool dead) =>
            new() { ID = "npc_" + name, Name1 = name, Name2 = name, Team = team, MaxHP = 30, BaseMaxHP = 30, HP = hp, IsDead = dead };
        var back = Npc("Came Back", Theirs, true);          // the same object: revived by the world sim during the war
        Npc("Turned Coat", "Third Team", false);            // was Theirs when it fell
        Npc("Hurt", Theirs, true);
        Npc("Slain Elsewhere", Theirs, true, dead: true);
        var fallen = Npc("Fallen", Theirs, true);
        var gone = Fought("Gone", Theirs, 0, true);
        var killed = Fought("Fallen", Theirs, 0, true);
        killed.IsPermaDead = true; killed.DeathDate = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        Npc("Ours Dead", Mine, false, dead: true);

        GangWar.Settle(new Character[] { back, Fought("Turned Coat", Theirs, 0, true), Fought("Hurt", Theirs, 7, false),
            Fought("Slain Elsewhere", Theirs, 20, false), gone, killed, new() { Name2 = "A Player", Team = Mine } }, Mine, Theirs, townWon: true);

        (back.IsDead, back.HP).Should().Be((false, 30L));
        (Live("Turned Coat").IsDead, Live("Turned Coat").HP, Live("Turned Coat").CTurf).Should().Be((false, 30L, false));
        Live("Hurt").HP.Should().Be(7);
        (Live("Slain Elsewhere").IsDead, Live("Slain Elsewhere").HP).Should().Be((true, 0L));
        NPCSpawnSystem.Instance.ActiveNPCs.Should().NotContain(n => n.Name2 == "Gone");
        (fallen.IsDead, fallen.HP, fallen.IsPermaDead, fallen.DeathDate).Should().Be((true, 0L, true, killed.DeathDate));
        NPCSpawnSystem.Instance.ActiveNPCs.Where(n => n.CTurf).Select(n => n.Name2).Should().Equal(new[] { "Ours Dead" }, "the dead of both teams too");
    }

    [Fact]
    public void Settle_WithoutATown_ChangesNoFlag()
    {
        Npc("Live Mate", Mine, false);
        Npc("Live Foe", Theirs, true);
        GangWar.Settle(Array.Empty<Character>(), Mine, Theirs, townWon: false);
        Holders().Should().Equal(Theirs);
    }

    // ---------- the list ----------

    [Fact]
    public void TheMembersColumn_CountsPlayersToo_AndNpcsAloneWhenTheyCannotBeCounted()
    {
        var team = new GangWar.Target(Theirs, 3, 100, false);
        GangWar.MembersShown(team, 2).Should().Be(5);
        GangWar.MembersShown(team, 0).Should().Be(3);
        GangWar.MembersShown(team, null).Should().Be(3);
        MentalRecovery1115Tests.Src("Locations", "AnchorRoadLocation.cs").Should()
            .Contain("Cell(GangWar.MembersShown(team, WorldSimulator.PlayerMembersOf(team.TeamName)).ToString(), 8)");
    }
}
