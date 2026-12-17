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
using static UsurperReborn.Tests.MentalRecovery1115Tests;
using static UsurperReborn.Tests.MentalRecoveryB1115Tests;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.19: a login online leaves the shared court alone: the copy in the player's own save is not put on the ruler every
/// session shares, the stored court is loaded as it stands (the ruler's AI and sex, and its empty lists), and the NPCs'
/// reload keeps the court of the ruler who still reigns. A character with prison days left starts in the cell, and an
/// arrest comes before any entry encounter.
/// </summary>
[Collection("SharedGameSingletons")]
public class LoginCourt1319Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags SF = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo Online = typeof(DoorMode).GetField("_onlineMode", SF)!;
    private static readonly FieldInfo FallbackInstance = typeof(OnlineStateManager).GetField("_fallbackInstance", SF)!;
    private static readonly FieldInfo EncounterCounter = typeof(StreetEncounterSystem).GetField("_consequenceLocationChanges", SF)!;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, IncludeFields = true };

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-login-court-{Guid.NewGuid():N}.db");
    private readonly SqlSaveBackend _db;
    private readonly bool _online = (bool)Online.GetValue(null)!;
    private readonly object? _instance = FallbackInstance.GetValue(null);
    private readonly King? _king = CastleLocation.GetCurrentKing();
    private readonly List<MonarchRecord> _history = CastleLocation.GetMonarchHistory().ToList();
    private readonly long? _version = OnlineStateManager.RoyalCourtVersion;
    private readonly bool _loaded = CastleLocation.RoyalCourtLoadedFromShared;
    private readonly List<NPC> _roster = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly bool _pacing = Pacing.Disabled;
    private static readonly FieldInfo HighWater = typeof(NPCSpawnSystem).GetField("_rosterHighWaterMark", F)!;
    private readonly object? _highWater = HighWater.GetValue(NPCSpawnSystem.Instance);

    public LoginCourt1319Tests()
    {
        _db = new SqlSaveBackend(_path);
        Pacing.Disabled = true;
        Online.SetValue(null, true);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        OnlineStateManager.NoteRosterRestored(null);
        FallbackInstance.SetValue(null, Activator.CreateInstance(typeof(OnlineStateManager), F, null, new object[] { _db, "login" }, null));
    }

    public void Dispose()
    {
        Online.SetValue(null, _online);
        FallbackInstance.SetValue(null, _instance);
        CastleLocation.SetKing(_king!);
        CastleLocation.SetMonarchHistory(_history);
        CastleLocation.RoyalCourtLoadedFromShared = _loaded;
        OnlineStateManager.NoteRoyalCourtVersion(_version);
        OnlineStateManager.NoteRosterRestored(null);
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        roster.Clear();
        roster.AddRange(_roster);
        HighWater.SetValue(NPCSpawnSystem.Instance, _highWater);
        WorldEditLog.OwnerOverride = null;
        Pacing.Disabled = _pacing;
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    // ---------- helpers ----------

    private const string Ruler = "Login Ruler";

    private static RoyalCourtSaveData Court(CharacterAI ai, CharacterSex sex, long treasury, params string[] prisoners)
    {
        var king = King.CreateNewKing(Ruler, ai, sex);
        king.Treasury = treasury;
        king.Guards.Clear();
        king.Prisoners.Clear();
        king.LastProclamation = "";
        var court = OnlineStateManager.CourtData(king);
        foreach (var name in prisoners) court.Prisoners.Add(CastleLocation.PrisonerRecord(name, 9, "test"));
        return court;
    }

    private static void Npc(string name, CharacterSex sex)
    {
        var npc = new NPC { ID = "npc_" + name, Id = "npc_" + name, Name1 = name, Name2 = name, Sex = sex, Level = 20, HP = 300, MaxHP = 300 };
        npc.EnsureSystemsInitialized();
        NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
    }

    /// <summary>The world as the server holds it: the court stored and in memory, the NPCs stored.</summary>
    private async Task World(RoyalCourtSaveData stored)
    {
        await _db.SaveWorldState("royal_court", JsonSerializer.Serialize(stored, Json));
        CastleLocation.SetKing(null!);
        await OnlineStateManager.Instance!.LoadRoyalCourtFromWorldState();
        await _db.SaveWorldState(OnlineStateManager.KEY_NPCS, JsonSerializer.Serialize(OnlineStateManager.SerializeCurrentNPCs(), Json));
    }

    private static string InMemory() => JsonSerializer.Serialize(OnlineStateManager.CourtData(CastleLocation.GetCurrentKing()!), Json);

    /// <summary>The shared part of a login (LoadSaveByFileName): the NPCs, the save's story systems, the stored court.</summary>
    private static async Task Login(RoyalCourtSaveData inTheSave, Action? between = null)
    {
        var osm = OnlineStateManager.Instance!;
        var npcs = await osm.LoadSharedNPCs();
        if (npcs is { Count: > 0 }) await GameEngine.Instance.RestoreNPCs(npcs, osm.NpcsVersion);
        SaveSystem.Instance.RestoreStorySystems(new StorySystemsData { RoyalCourt = inTheSave });
        between?.Invoke();
        await osm.LoadRoyalCourtFromWorldState();
    }

    // ---------- A1, A2: the ruler's mark ----------

    [Fact]
    public async Task APlayerRuler_StaysAPlayer_AfterALoginWithAnOlderSave()
    {
        Npc("Login Townsman", CharacterSex.Male);
        await World(Court(CharacterAI.Human, CharacterSex.Female, 5000));

        await Login(Court(CharacterAI.Computer, CharacterSex.Male, 70, "Login Old Prisoner"));

        var king = CastleLocation.GetCurrentKing()!;
        king.Name.Should().Be(Ruler);
        king.AI.Should().Be(CharacterAI.Human);
        king.Sex.Should().Be(CharacterSex.Female);
        king.Treasury.Should().Be(5000);
        king.Prisoners.Should().BeEmpty("the prisoner of the save's old court was freed long ago");
    }

    [Fact]
    public async Task AnNpcRuler_StaysAnNpc_AfterALoginWithAnOlderSave()
    {
        Npc(Ruler, CharacterSex.Female);
        await World(Court(CharacterAI.Computer, CharacterSex.Female, 5000));

        await Login(Court(CharacterAI.Human, CharacterSex.Male, 70, "Login Old Prisoner"));

        var king = CastleLocation.GetCurrentKing()!;
        king.AI.Should().Be(CharacterAI.Computer);
        king.Sex.Should().Be(CharacterSex.Female);
        king.Treasury.Should().Be(5000);
        king.Prisoners.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSharedCourt_IsNeverAnotherOne_WhileALoginRuns(bool npcRuler)
    {
        Npc(npcRuler ? Ruler : "Login Townsman", CharacterSex.Male);
        await World(Court(npcRuler ? CharacterAI.Computer : CharacterAI.Human, CharacterSex.Male, 5000, "Login Prisoner"));
        string before = InMemory();

        string? during = null;
        await Login(Court(CharacterAI.Computer, CharacterSex.Male, 70), () => during = InMemory());

        during.Should().Be(before, "another session may store the shared court at that moment");
        InMemory().Should().Be(before);
    }

    [Fact]
    public async Task AWrongMarkInMemory_IsTheStoredOneAfterALoad_AndARecordWithoutAMarkChangesNothing()
    {
        await World(Court(CharacterAI.Human, CharacterSex.Female, 10));
        var king = CastleLocation.GetCurrentKing()!;
        king.AI = CharacterAI.Computer;
        king.Sex = CharacterSex.Male;
        await OnlineStateManager.Instance!.LoadRoyalCourtFromWorldState();
        CastleLocation.GetCurrentKing().Should().BeSameAs(king);
        king.AI.Should().Be(CharacterAI.Human);
        king.Sex.Should().Be(CharacterSex.Female);

        var unmarked = Court(CharacterAI.Human, CharacterSex.Female, 20);
        unmarked.KingAI = 1;
        unmarked.KingSex = 0;
        await _db.SaveWorldState("royal_court", JsonSerializer.Serialize(unmarked, Json));
        await OnlineStateManager.Instance!.LoadRoyalCourtFromWorldState();
        king.Treasury.Should().Be(20);
        king.AI.Should().Be(CharacterAI.Human);
        king.Sex.Should().Be(CharacterSex.Female);
    }

    [Fact]
    public async Task AStoredCourtWithEmptyLists_EmptiesTheOnesInMemory()
    {
        await World(Court(CharacterAI.Human, CharacterSex.Male, 10, "Login Freed"));
        CastleLocation.GetCurrentKing()!.Prisoners.Should().ContainKey("Login Freed");

        // another process frees the last prisoner
        await _db.SaveWorldState("royal_court", JsonSerializer.Serialize(Court(CharacterAI.Human, CharacterSex.Male, 10), Json));
        await OnlineStateManager.Instance!.LoadRoyalCourtFromWorldState();

        CastleLocation.GetCurrentKing()!.Prisoners.Should().BeEmpty();
    }

    /// <summary>A record from before a list was stored has no such list: it reads as an empty one, and establishments keep their defaults.</summary>
    [Theory]
    [InlineData(true)]    // the server has just started: nothing in memory to lose
    [InlineData(false)]   // the same ruler in memory, with a prisoner and a proclamation
    public async Task AnOlderRecordWithoutTheLists_LoadsAsEmptyOnes(bool justStarted)
    {
        var record = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(Court(CharacterAI.Human, CharacterSex.Female, 5000), Json))!.AsObject();
        foreach (var key in new[] { "guards", "monsterGuards", "prisoners", "orphans", "establishmentStatus", "lastProclamation", "lastProclamationDate" })
            record.Remove(key).Should().BeTrue(key);
        var defaults = King.CreateNewKing(Ruler, CharacterAI.Human, CharacterSex.Female).EstablishmentStatus;

        await World(Court(CharacterAI.Human, CharacterSex.Female, 70, "Login Prisoner"));
        var before = CastleLocation.GetCurrentKing()!;
        before.LastProclamation = "Old words";
        before.Prisoners.Should().HaveCount(1);
        if (justStarted) CastleLocation.SetKing(null!);
        await _db.SaveWorldState("royal_court", record.ToJsonString());
        await OnlineStateManager.Instance!.LoadRoyalCourtFromWorldState();

        var king = CastleLocation.GetCurrentKing()!;
        king.Name.Should().Be(Ruler);
        king.Treasury.Should().Be(5000);
        king.Guards.Should().BeEmpty();
        king.MonsterGuards.Should().BeEmpty();
        king.Prisoners.Should().BeEmpty();
        king.Orphans.Should().BeEmpty();
        king.LastProclamation.Should().BeEmpty();
        if (!justStarted) king.EstablishmentStatus.Should().Equal(defaults);
    }

    [Fact]
    public void InSinglePlayer_TheSaveStillBringsItsCourt()
    {
        Online.SetValue(null, false);
        CastleLocation.SetKing(King.CreateNewKing(Ruler, CharacterAI.Computer, CharacterSex.Male));

        SaveSystem.Instance.RestoreStorySystems(new StorySystemsData { RoyalCourt = Court(CharacterAI.Human, CharacterSex.Female, 777, "Login Cellmate") });

        var king = CastleLocation.GetCurrentKing()!;
        king.AI.Should().Be(CharacterAI.Human);
        king.Sex.Should().Be(CharacterSex.Female);
        king.Treasury.Should().Be(777);
        king.Prisoners.Should().ContainKey("Login Cellmate");
    }

    [Fact]
    public void ANewRuler_StillGetsANewCourt()
    {
        var old = King.CreateNewKing("Login Former", CharacterAI.Human, CharacterSex.Male);
        old.Treasury = 123456;
        CastleLocation.SetKing(old);
        Npc(Ruler, CharacterSex.Female);

        CastleLocation.SetCurrentKing(NPCSpawnSystem.Instance.ActiveNPCs.Single(n => n.Name == Ruler));

        var king = CastleLocation.GetCurrentKing()!;
        king.Should().NotBeSameAs(old);
        king.Name.Should().Be(Ruler);
        king.AI.Should().Be(CharacterAI.Computer);
        king.Treasury.Should().NotBe(123456);
    }

    [Fact]
    public async Task WithNoCourtStored_TheRulerInMemoryStays()
    {
        var king = King.CreateNewKing(Ruler, CharacterAI.Human, CharacterSex.Female);
        king.Treasury = 4321;
        CastleLocation.SetKing(king);
        string before = InMemory();

        await Login(Court(CharacterAI.Computer, CharacterSex.Male, 70));

        CastleLocation.GetCurrentKing().Should().BeSameAs(king);
        InMemory().Should().Be(before);
    }

    // ---------- A3: a mark that is already wrong ----------

    /// <summary>A whole roster without the ruler, so that a missing NPC is a real miss.</summary>
    private static void Townsfolk(int count = 30)
    {
        HighWater.SetValue(NPCSpawnSystem.Instance, 0);
        for (int i = 0; i < count; i++) Npc($"Login Townsman {i}", CharacterSex.Male);
    }

    private async Task Player(string login, string name, CharacterSex sex) =>
        (await _db.WriteGameData(login, new SaveGameData { Version = GameConfig.SaveVersion, Player = new PlayerData { Name1 = login, Name2 = name, Level = 20, Sex = (char)(int)sex } })).Should().BeTrue();

    private async Task<(CharacterAI AI, CharacterSex Sex, long Version)> Stored()
    {
        var court = JsonSerializer.Deserialize<RoyalCourtSaveData>((await _db.LoadWorldState("royal_court"))!, Json)!;
        return ((CharacterAI)court.KingAI, (CharacterSex)court.KingSex, _db.GetWorldStateVersion("royal_court"));
    }

    private void Exec(string sql)
    {
        using var conn = new SqliteConnection($"Data Source={_path}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private void SimLoads(bool owner = true, SqlSaveBackend? db = null)
    {
        WorldEditLog.OwnerOverride = owner;
        new WorldSimService(db ?? _db).LoadRoyalCourtFromWorldState();
    }

    [Fact]
    public async Task APlayerRulerMarkedAsAnNpc_IsPutRight_AndStaysRightAtTheNextLogin()
    {
        Townsfolk();
        await Player("login_a", Ruler, CharacterSex.Female);
        await World(Court(CharacterAI.Computer, CharacterSex.Male, 5000));
        long version = (await Stored()).Version;

        SimLoads();

        (await Stored()).Should().Be((CharacterAI.Human, CharacterSex.Female, version + 1));
        await Login(Court(CharacterAI.Computer, CharacterSex.Male, 70));
        var king = CastleLocation.GetCurrentKing()!;
        (king.AI, king.Sex, king.Treasury).Should().Be((CharacterAI.Human, CharacterSex.Female, 5000L));
    }

    [Fact]
    public async Task AnNpcRulerMarkedAsAPlayer_IsPutRight_AndALoginNameAloneIsNoCharacter()
    {
        Townsfolk();
        Npc(Ruler, CharacterSex.Female);
        await Player(Ruler.ToLowerInvariant(), "Login Somebody", CharacterSex.Male);   // the ruler's name as a login name only
        await World(Court(CharacterAI.Human, CharacterSex.Male, 5000));

        SimLoads();

        var stored = await Stored();
        (stored.AI, stored.Sex).Should().Be((CharacterAI.Computer, CharacterSex.Female));
    }

    [Theory]
    [InlineData("right")]        // nothing to put right
    [InlineData("npc and player")]
    [InlineData("two players")]
    [InlineData("nobody")]
    [InlineData("small roster")] // a missing NPC proves nothing
    [InlineData("not the owner")]
    public async Task InDoubt_OrWhenItIsRight_NothingIsWritten(string how)
    {
        Townsfolk(how == "small roster" ? 3 : 30);
        if (how == "npc and player") Npc(Ruler, CharacterSex.Female);
        if (how != "nobody") await Player("login_a", Ruler, CharacterSex.Female);
        if (how == "two players")
        {
            await Player("login_b", "Login Second", CharacterSex.Male);
            Exec($"UPDATE players SET player_data = json_set(player_data, '$.player.name2', '{Ruler}') WHERE username = 'login_b';");
            _db.CharactersNamed(Ruler).Should().HaveCount(2);
        }
        await World(how == "right" ? Court(CharacterAI.Human, CharacterSex.Female, 1) : Court(CharacterAI.Computer, CharacterSex.Male, 1));
        var before = await Stored();

        SimLoads(owner: how != "not the owner");

        (await Stored()).Should().Be(before);
    }

    [Fact]
    public async Task AFailedLookup_WritesNothing()
    {
        Townsfolk();
        Npc(Ruler, CharacterSex.Female);   // with an empty answer this would be an NPC ruler
        await World(Court(CharacterAI.Human, CharacterSex.Male, 1));
        var before = await Stored();
        Exec("ALTER TABLE players RENAME TO players_gone;");

        SimLoads();

        (await Stored()).Should().Be(before);
    }

    // ---------- C: the jailed player ----------

    [Theory]
    [InlineData(3, false, GameLocation.MainStreet, GameLocation.Prison)]
    [InlineData(3, false, GameLocation.TheInn, GameLocation.Prison)]
    [InlineData(3, false, GameLocation.Temple, GameLocation.Prison)]   // a death resolved at the login comes first
    [InlineData(3, true, GameLocation.Pantheon, GameLocation.Pantheon)]
    [InlineData(0, false, GameLocation.TheInn, GameLocation.TheInn)]
    public void ACharacterWithDaysLeft_StartsInTheCell(int days, bool immortal, GameLocation start, GameLocation expected) =>
        GameEngine.JailedStart(new Character { DaysInPrison = (byte)days, IsImmortal = immortal }, start).Should().Be(expected);

    [Fact]
    public void BothStartPaths_AskForTheCell_AfterADeath_AndBeforeTheRelease()
    {
        var engine = Src("Core", "GameEngine.cs").Replace("\r\n", "\n");
        const string jailed = "startLocation = JailedStart(currentPlayer, startLocation);";
        int first = engine.IndexOf(jailed, StringComparison.Ordinal), second = engine.LastIndexOf(jailed, StringComparison.Ordinal);
        second.Should().BeGreaterThan(first);
        foreach (int at in new[] { first, second })
            engine.Substring(at, 400).Should().Contain("startLocation = await ReleaseIfServedAway(startLocation);");
        engine.LastIndexOf("GroupFollowerDeath.Resolve(", first, StringComparison.Ordinal).Should().BeGreaterThan(0);
        engine.LastIndexOf("engine.void_release", first, StringComparison.Ordinal).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task AnImmortalWithDaysLeft_MeetsNoArrestAtThePantheon()
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "nothing", "Q" }), output);
        var god = Hero("Login Immortal");
        god.IsImmortal = true;
        god.DivineName = "Login Divinity";
        god.DivineDomain = GodDomain.War.ToString();
        god.DaysInPrison = 4;

        var exit = await Assert.ThrowsAsync<LocationExitException>(() => new PantheonLocation().EnterLocation(god, term));

        exit.DestinationLocation.Should().Be(GameLocation.NoWhere, "the god left by the menu");
        god.DaysInPrison.Should().Be(4);
        term.StreamWriterInternal?.Flush();
        Text(output).Should().NotContain(Loc.Get("base.under_arrest"));
    }

    [Fact]
    public async Task AnArrest_ComesBeforeAnyEntryEncounter()
    {
        var street = new MainStreetLocation();
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "", "", "", "" }), output);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(street, term);
        var hero = Hero("Login Arrested");
        hero.DaysInPrison = 2;
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(street, hero);

        int before = (int)EncounterCounter.GetValue(null)!;
        var loop = (Task)typeof(BaseLocation).GetMethod("LocationLoop", F)!.Invoke(street, null)!;
        (await Task.WhenAny(loop, Task.Delay(15000))).Should().BeSameAs(loop, "the guards end the entry at once");
        try { await loop; } catch (LocationExitException exit) { exit.DestinationLocation.Should().Be(GameLocation.Prison); }

        ((int)EncounterCounter.GetValue(null)!).Should().Be(before, "no encounter is rolled for a player under arrest");
        term.StreamWriterInternal?.Flush();
        Text(output).Should().Contain(Loc.Get("base.under_arrest"));
    }
}
