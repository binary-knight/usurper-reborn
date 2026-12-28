using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: an ally of the saved dungeon party who cannot come along (dead, jailed, or no room) stays in the saved party
/// when the party changes meanwhile, so the next trip says why they are missing or brings them back; one sent away by
/// hand is gone from it. And a townsperson in the royal prison is still a prisoner after a load: the king's record
/// holds the term, and the townsperson takes it from there, single player and online.
/// </summary>
[Collection("SharedGameSingletons")]
public class AbsentAlly1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags SF = BindingFlags.NonPublic | BindingFlags.Static;
    private const string Crew = "Absent Crew";
    private static readonly FieldInfo Online = typeof(DoorMode).GetField("_onlineMode", SF)!;
    private static readonly FieldInfo FallbackInstance = typeof(OnlineStateManager).GetField("_fallbackInstance", SF)!;
    private static readonly FieldInfo HighWater = typeof(NPCSpawnSystem).GetField("_rosterHighWaterMark", F)!;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, IncludeFields = true };

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-absent-{Guid.NewGuid():N}.db");
    private readonly SqlSaveBackend _db;
    private readonly bool _online = (bool)Online.GetValue(null)!;
    private readonly object? _instance = FallbackInstance.GetValue(null);
    private readonly King? _king = CastleLocation.GetCurrentKing();
    private readonly List<MonarchRecord> _history = CastleLocation.GetMonarchHistory().ToList();
    private readonly long? _version = OnlineStateManager.RoyalCourtVersion;
    private readonly bool _loaded = CastleLocation.RoyalCourtLoadedFromShared;
    private readonly List<NPC> _roster = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly object? _highWater = HighWater.GetValue(NPCSpawnSystem.Instance);
    private readonly List<string> _party = GameEngine.Instance.DungeonPartyNPCIds.ToList();
    private readonly List<string> _echoes = GameEngine.Instance.DungeonPartyPlayerNames.ToList();
    private readonly SessionContext? _ctx = SessionContext.Current;
    private readonly bool _pacing = Pacing.Disabled;
    private readonly string _lang = GameConfig.Language;

    public AbsentAlly1324Tests()
    {
        _db = new SqlSaveBackend(_path);
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        Online.SetValue(null, false);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
    }

    public void Dispose()
    {
        SessionContext.Current = _ctx;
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
        NPCSpawnSystem.Instance.InvalidateSnapshot();   // nor is a copy of these people left to the next class
        HighWater.SetValue(NPCSpawnSystem.Instance, _highWater);
        GameEngine.Instance.SetDungeonPartyNPCs(_party);
        GameEngine.Instance.SetDungeonPartyPlayers(_echoes);
        Pacing.Disabled = _pacing;
        GameConfig.Language = _lang;
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    private static NPC Npc(string name, string team = Crew)
    {
        var npc = new NPC
        {
            ID = "aa_" + name, Id = "aa_" + name, Name1 = "Absent " + name, Name2 = "Absent " + name, Class = CharacterClass.Warrior,
            Race = CharacterRace.Human, Level = 20, HP = 500, MaxHP = 500, BaseMaxHP = 500, Team = team, CurrentLocation = "Main Street",
        };
        npc.EnsureSystemsInitialized();
        NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
        NPCSpawnSystem.Instance.InvalidateSnapshot();   // a session reads a copy, and an earlier class may have left an empty one
        return npc;
    }

    private static List<string> Saved => GameEngine.Instance.DungeonPartyNPCIds;

    // ---------------------------------------------------------------- the saved party

    private sealed class Trip
    {
        public readonly DungeonLocation D = new();
        private readonly MemoryStream _out = new();
        public string Text => Regex.Replace(Encoding.UTF8.GetString(_out.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
        public List<string> Party => D.teammates.Select(t => t.ID).ToList();

        /// <summary>The part of walking into the dungeon that brings the saved party back.</summary>
        public static async Task<Trip> Enter()
        {
            var trip = new Trip();
            var hero = new Character { Name1 = "Absent Hero", Name2 = "Absent Hero", Team = Crew, Level = 20, HP = 300, MaxHP = 300 };
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(trip.D, hero);
            await trip.Do("RestoreNPCTeammates", true);
            return trip;
        }

        public async Task Do(string method, bool passTerminal, params string[] lines)
        {
            _out.SetLength(0);
            var term = new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 20))), _out);
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(D, term);
            await (Task)typeof(DungeonLocation).GetMethod(method, F)!.Invoke(D, passTerminal ? new object[] { term } : null)!;
        }

        /// <summary>The party screen's "add", with this ally as the only one offered.</summary>
        public async Task TakeAlong(NPC npc)
        {
            var term = new TerminalEmulator(new LineStream(new[] { "1" }.Concat(Enumerable.Repeat("", 20))), _out);
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(D, term);
            await (Task)typeof(DungeonLocation).GetMethod("AddTeammateToParty", F)!.Invoke(D, new object[] { new List<NPC> { npc } })!;
        }

        /// <summary>The party screen's "remove", with the party number asked for (2 is the first ally).</summary>
        public Task SendAway(int number) => Do("RemoveTeammateFromParty", false, number.ToString());
    }

    [Theory]
    [InlineData("dead")]
    [InlineData("jailed")]
    public async Task AnAllyWhoCannotCome_IsStillExpected_AfterThePartyChanged(string why)
    {
        var here = Npc("Here"); var other = Npc("Other"); var away = Npc("Away");
        if (why == "dead") away.HP = 0; else away.DaysInPrison = 3;
        GameEngine.Instance.SetDungeonPartyNPCs(new[] { here.ID, other.ID, away.ID });
        var trip = await Trip.Enter();
        string word = Loc.Get(why == "dead" ? "dungeon.teammate_dead" : "dungeon.teammate_arrested", away.DisplayName);
        trip.Text.Should().Contain(word);
        trip.Party.Should().BeEquivalentTo(here.ID, other.ID);

        await trip.SendAway(2);
        trip.Party.Should().BeEquivalentTo(other.ID);
        Saved.Should().BeEquivalentTo(new[] { other.ID, away.ID }, "the one sent away is gone, the absent one is still expected");

        (await Trip.Enter()).Text.Should().Contain(word, "the next trip says it again");
        away.HP = 500; away.DaysInPrison = 0;
        (await Trip.Enter()).Party.Should().Contain(away.ID, "and brings the ally back once free and well");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAllyDeadForGood_IsNotExpectedForEver(bool ofAge)
    {
        var here = Npc("Here"); var other = Npc("Other"); var gone = Npc("Gone");
        gone.HP = 0; gone.IsDead = true; gone.IsAgedDeath = ofAge; gone.IsPermaDead = !ofAge;
        GameEngine.Instance.SetDungeonPartyNPCs(new[] { here.ID, other.ID, gone.ID });
        var trip = await Trip.Enter();
        trip.Text.Should().Contain(Loc.Get("dungeon.teammate_dead", gone.DisplayName));
        await trip.SendAway(2);
        Saved.Should().BeEquivalentTo(other.ID);
    }

    [Fact]
    public async Task AnAllyWithoutRoom_StaysExpected_UntilSentAwayByHand()
    {
        var all = Enumerable.Range(1, 5).Select(i => Npc("Mate" + i)).ToList();
        GameEngine.Instance.SetDungeonPartyNPCs(all.Select(n => n.ID));
        var trip = await Trip.Enter();
        trip.Party.Should().HaveCount(4).And.NotContain(all[4].ID);
        trip.Text.Should().Contain(Loc.Get("dungeon.allies_skipped", all[4].DisplayName, 4));

        await trip.SendAway(2);
        Saved.Should().BeEquivalentTo(all.Skip(1).Select(n => n.ID));
        await trip.TakeAlong(all[4]);
        trip.Party.Should().BeEquivalentTo(all.Skip(1).Select(n => n.ID), "there is room now");

        await trip.SendAway(5);
        trip.Party.Should().NotContain(all[4].ID);
        Saved.Should().BeEquivalentTo(all.Skip(1).Take(3).Select(n => n.ID), "sent away by hand");
        (await Trip.Enter()).Party.Should().NotContain(all[4].ID).And.NotContain(all[0].ID);
    }

    // ---------------------------------------------------------------- the royal prison

    private const string Ruler = "Absent Ruler";

    private static RoyalCourtSaveData Court(params (string Name, int Sentence, int Served)[] prisoners)
    {
        var king = King.CreateNewKing(Ruler, CharacterAI.Human, CharacterSex.Male);
        king.Guards.Clear();
        king.Prisoners.Clear();
        var court = OnlineStateManager.CourtData(king);
        foreach (var (name, sentence, served) in prisoners)
        {
            var record = CastleLocation.PrisonerRecord(name, sentence, "test");
            record.DaysServed = served;
            court.Prisoners.Add(record);
        }
        return court;
    }

    private static NPC Now(string name) => NPCSpawnSystem.Instance.ActiveNPCs.Single(n => n.Name2 == "Absent " + name);

    private static readonly (string, int, int)[] Jailed = { ("Absent Thief", 9, 4), ("Absent Done", 5, 5), ("Absent Nobody", 9, 0) };

    private static void TheThiefAloneSits()
    {
        Now("Thief").DaysInPrison.Should().Be(5, "nine days less the four served");
        Now("Thief").CurrentLocation.Should().Be("Prison");
        Now("Done").DaysInPrison.Should().Be(0, "that term is served");
        Now("Free").DaysInPrison.Should().Be(0);
        Now("Free").CurrentLocation.Should().NotBe("Prison");
        NPCSpawnSystem.Instance.GetPrisoners().Select(n => n.Name2).Should().Equal("Absent Thief");
    }

    [Fact]
    public async Task SinglePlayer_APrisonerIsStillOne_AfterALoad_AndDoesNotJoinTheParty()
    {
        Npc("Thief"); Npc("Done"); Npc("Free");
        using var session = new SessionContext { Username = "absent", Language = "en" };
        session.InitializeSystems();
        SessionContext.Current = session;
        var stored = JsonSerializer.Deserialize<List<NPCData>>(JsonSerializer.Serialize(OnlineStateManager.SerializeCurrentNPCs(), Json), Json)!;
        // the load's own steps: the townspeople, then the story with the king's record
        await GameEngine.Instance.RestoreNPCs(stored);
        CastleLocation.SetKing(King.CreateNewKing(Ruler, CharacterAI.Human, CharacterSex.Male));
        SaveSystem.Instance.RestoreStorySystems(new StorySystemsData { RoyalCourt = Court(Jailed) });
        SessionContext.Current = null;
        TheThiefAloneSits();

        GameEngine.Instance.SetDungeonPartyNPCs(new[] { "aa_Thief", "aa_Free" });
        var trip = await Trip.Enter();
        trip.Party.Should().Equal("aa_Free");
        trip.Text.Should().Contain(Loc.Get("dungeon.teammate_arrested", "Absent Thief"));
    }

    private async Task Stored(RoyalCourtSaveData court)
    {
        Online.SetValue(null, true);
        OnlineStateManager.NoteRosterRestored(null);
        FallbackInstance.SetValue(null, Activator.CreateInstance(typeof(OnlineStateManager), F, null, new object[] { _db, "absent" }, null));
        await _db.SaveWorldState("royal_court", JsonSerializer.Serialize(court, Json));
        await _db.SaveWorldState(OnlineStateManager.KEY_NPCS, JsonSerializer.Serialize(OnlineStateManager.SerializeCurrentNPCs(), Json));
    }

    [Fact]
    public async Task Online_APrisonerIsStillOne_WhenTheCourtIsLoadedAfterTheTownspeople()
    {
        Npc("Thief"); Npc("Done"); Npc("Free");
        await Stored(Court(Jailed));
        CastleLocation.SetKing(null!);
        var osm = OnlineStateManager.Instance!;
        await GameEngine.Instance.RestoreNPCs((await osm.LoadSharedNPCs())!, osm.NpcsVersion);
        await osm.LoadRoyalCourtFromWorldState();
        TheThiefAloneSits();
    }

    [Theory]
    [InlineData(false)]   // a player logs in
    [InlineData(true)]    // the world simulation reads its townspeople again
    public async Task Online_APrisonerIsStillOne_WhenTheTownspeopleAreReadUnderTheKing(bool simulation)
    {
        Npc("Thief"); Npc("Done"); Npc("Free");
        await Stored(Court(Jailed));
        var osm = OnlineStateManager.Instance!;
        CastleLocation.SetKing(null!);
        await osm.LoadRoyalCourtFromWorldState();
        var npcs = (await osm.LoadSharedNPCs())!;
        if (simulation) typeof(WorldSimService).GetMethod("RestoreNPCsFromData", F)!.Invoke(new WorldSimService(_db), new object[] { npcs });
        else await GameEngine.Instance.RestoreNPCs(npcs, osm.NpcsVersion);
        TheThiefAloneSits();
    }

    /// <summary>The two ways out that leave the court aside: an immortal's deed and a wizard's pardon.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneFreedOutsideTheCourt_IsNotJailedAgain_ByALoad(bool deed)
    {
        var thief = Npc("Thief"); Npc("Done"); Npc("Free");
        await Stored(Court(Jailed));
        CastleLocation.SetKing(null!);
        var osm = OnlineStateManager.Instance!;
        await osm.LoadRoyalCourtFromWorldState();
        thief.DaysInPrison.Should().Be(5);

        var term = new TerminalEmulator(new LineStream(new[] { "1" }.Concat(Enumerable.Repeat("", 20))), new MemoryStream());
        if (deed)
        {
            var place = new PantheonLocation();
            var god = new Character { Name1 = "Absent God", Name2 = "Absent God", IsImmortal = true, DeedsLeft = 3, Level = 100, HP = 10, MaxHP = 10 };
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(place, term);
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(place, god);
            await (Task)typeof(PantheonLocation).GetMethod("DeedFreePrisoner", F)!.Invoke(place, null)!;
        }
        else
            await (Task)typeof(WizardCommandSystem).GetMethod("HandlePardon", SF)!.Invoke(null, new object[] { "absent", "Absent Thief", term })!;
        thief.DaysInPrison.Should().Be(0);

        await osm.LoadRoyalCourtFromWorldState();
        thief.DaysInPrison.Should().Be(0);
        CastleLocation.GetCurrentKing()!.Prisoners.Should().NotContainKey("Absent Thief").And.ContainKey("Absent Nobody");
    }

    [Fact]
    public async Task AShorterTermAlreadyRunning_IsNotMadeLonger()
    {
        var thief = Npc("Thief"); Npc("Done"); Npc("Free");
        thief.DaysInPrison = 2;
        await Stored(Court(Jailed));
        CastleLocation.SetKing(null!);
        await OnlineStateManager.Instance!.LoadRoyalCourtFromWorldState();
        thief.DaysInPrison.Should().Be(2);
    }
}
