using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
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
/// 1.3.24: a hero dissolved by the typed word is not saved again. The game goes back to the menu instead of on to
/// Main Street, and a connection that drops at the last pause saves nobody. A player who does not type the word gets
/// the ending and goes on as before. Each run is made in a fresh copy of the game (IsolatedGame) with real save files
/// in a folder of its own, or a real database for the online ones.
/// </summary>
[Collection("SharedGameSingletons")]
public class Dissolution1324Tests
{
    private const string Gone = "main file gone; written after no; hero in hand no; in town no";
    private const string GoesOn = "main file there; written after yes; hero in hand yes; in town yes";

    private static string Run(string scenario, string word) => IsolatedGame.Run(scenario, word);

    // the resume at login: GameEngine.LoadSaveByFileName with a save whose last god is resolved
    [Fact] public void AtLogin_TheDissolvedHeroIsNotSavedAgain() => Run(nameof(RecruitPoolRuns.DissolveAtLogin), "DISSOLVE").Should().Be(Gone + "; load error no");
    // here the answers end on Main Street, and the closed connection ends the load
    [Fact] public void AtLogin_WithoutTheWord_TheGameGoesOn() => Run(nameof(RecruitPoolRuns.DissolveAtLogin), "no").Should().Be(GoesOn + "; load error yes");

    // the last god's room: DungeonLocation.TryOldGodBossEncounter on floor 100, then the location manager's own step
    [Fact] public void InTheDungeon_TheDissolvedHeroIsNotSavedAgain() => Run(nameof(RecruitPoolRuns.DissolveInTheDungeon), "DISSOLVE").Should().Be("to NoWhere; " + Gone);
    [Fact] public void InTheDungeon_WithoutTheWord_TheGameGoesOn() => Run(nameof(RecruitPoolRuns.DissolveInTheDungeon), "no").Should().Be("to MainStreet; " + GoesOn);

    // online: the connection drops at the pause after the ending, or at the question; then the session's own last step
    [Fact] public void Online_ADropAfterTheWord_SavesNobody() => Run(nameof(RecruitPoolRuns.DissolveOnlineDrop), "DISSOLVE").Should().Be("row empty; sleeper no");
    [Fact] public void Online_ADropBeforeTheWord_SavesTheHero() => Run(nameof(RecruitPoolRuns.DissolveOnlineDrop), "").Should().Be("row there; sleeper yes");
}

/// <summary>Input that is asked for one line at a time and answered from what the screen shows; null closes the connection.</summary>
internal sealed class Answers1324 : Stream
{
    private readonly Func<string?> _next;
    private byte[] _line = Array.Empty<byte>();
    private int _pos;
    public Answers1324(Func<string?> next) { _next = next; }
    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_pos >= _line.Length)
        {
            var next = _next();
            if (next == null) return 0;
            _line = Encoding.UTF8.GetBytes(next + "\n");
            _pos = 0;
        }
        int n = Math.Min(count, _line.Length - _pos);
        Array.Copy(_line, _pos, buffer, offset, n);
        _pos += n;
        return n;
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(Read(buffer, offset, count));
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var tmp = new byte[buffer.Length];
        int n = Read(tmp, 0, tmp.Length);
        tmp.AsMemory(0, n).CopyTo(buffer);
        return ValueTask.FromResult(n);
    }
    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
    public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
}

internal static partial class RecruitPoolRuns
{
    private sealed class Dissolution1324
    {
        private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;
        public const string Name = "Wave Hero";

        public readonly string Dir = Path.Combine(Path.GetTempPath(), $"usurper-dissolve-{Guid.NewGuid():N}");
        public readonly MemoryStream Out = new();
        public readonly GameEngine Engine = new();
        public readonly TerminalEmulator Term;
        public LocationManager Manager = null!;
        public Character Hero = null!;
        public bool DropAtThePause;
        /// <summary>The caller's own answers, by the end of the screen; without it the answers of the dissolution's tests.</summary>
        public Func<string, string?>? Answer;
        /// <summary>The ending the hero has earned; any other than the Dissolution is had in the second cycle.</summary>
        public EndingType Ending = EndingType.Secret;
        private readonly string _word;
        private bool _typed;
        private string? _filesAtTheWord;
        private int _after, _all;

        public Dissolution1324(string word)
        {
            _word = word;
            Directory.CreateDirectory(Dir);
            Pacing.Disabled = true;
            GameConfig.Language = "en";
            GameConfig.MomentOfSilenceEnabled = false;
            SilenceNews();
            var meta = (MetaProgressionSystem)RuntimeHelpers.GetUninitializedObject(typeof(MetaProgressionSystem));
            typeof(MetaProgressionSystem).GetField("data", F)!.SetValue(meta, new MetaProgressionData());
            typeof(MetaProgressionSystem).GetField("saveFilePath", F)!.SetValue(meta, Path.Combine(Dir, "meta", "meta_progression.json"));
            typeof(MetaProgressionSystem).GetField("_fallbackInstance", SNP)!.SetValue(null, meta);
            Term = new TerminalEmulator(new Answers1324(Next), Out);
            typeof(GameEngine).GetField("_fallbackInstance", SNP)!.SetValue(null, Engine);
            typeof(GameEngine).GetField("terminal", F)!.SetValue(Engine, Term);
        }

        /// <summary>One answer: the word at the dissolution question, the first choice in the dialogue, yes at the god's door, otherwise Enter.</summary>
        private string? Next()
        {
            if (++_all > 400) return null;
            if (Answer != null) return Answer(Tail());
            if (_typed)
            {
                _filesAtTheWord ??= Files();              // the ending has deleted what it deletes, nothing came after it yet
                if (DropAtThePause || ++_after > 12) return null;
                return "";
            }
            string tail = Tail();
            if (tail.EndsWith(Loc.Get("ending.dissolution_confirm").Trim(), StringComparison.Ordinal))
            {
                if (_word.Length == 0) return null;
                _typed = true;
                return _word;
            }
            if (tail.EndsWith(Loc.Get("ui.your_choice").Trim(), StringComparison.Ordinal)) return "1";
            // a pause gets Enter alone: anything typed there would answer the next question
            return tail.EndsWith(">", StringComparison.Ordinal) && tail.Contains("Do you wish to face") ? "Y" : "";
        }

        private string Tail()
        {
            var bytes = Out.ToArray();
            string tail = Encoding.UTF8.GetString(bytes, Math.Max(0, bytes.Length - 400), Math.Min(400, bytes.Length));
            return System.Text.RegularExpressions.Regex.Replace(tail, @"\x1b\[[0-9;?]*[A-Za-z]", "").TrimEnd();
        }

        /// <summary>A hero for whom every condition of the ending holds; for the Dissolution in the third cycle.</summary>
        public void MakeHero(string saveKey, bool resolved)
        {
            Hero = new Character
            {
                Name1 = saveKey, Name2 = Name, Class = CharacterClass.Warrior, Level = 100, HP = 90000, MaxHP = 90000, BaseMaxHP = 90000,
                AI = CharacterAI.Human, Strength = 900, Defence = 900, Stamina = 900, Dexterity = 900,
            };
            Engine.CurrentPlayer = Hero;
            var story = StoryProgressionSystem.Instance;
            story.CurrentCycle = Ending == EndingType.Secret ? 3 : 2;
            story.AddCompletedEnding(EndingType.Savior);
            story.AddCompletedEnding(EndingType.Defiant);
            story.SetStoryFlag("manwe_ally", true);        // the alliance: the last god is met without a fight
            foreach (var god in Enum.GetValues<OldGodType>())      // the six others are done with: the last one can be met
                if (god != OldGodType.Manwe) story.UpdateGodState(god, GodStatus.Defeated);
            if (resolved) story.UpdateGodState(OldGodType.Manwe, GodStatus.Allied);
            OceanPhilosophySystem.Instance.RestoreFromSave(Enum.GetValues<WaveFragment>(), new[] { AwakeningMoment.FirstCompanionDeath }, null, 7);
            typeof(AmnesiaSystem).GetProperty("TruthRevealed")!.SetValue(AmnesiaSystem.Instance, true);
            EndingsSystem.Instance.DetermineEnding(Hero).Should().Be(Ending);
        }

        public async Task StartSinglePlayer(bool resolved)
        {
            var files = new FileSaveBackend();
            typeof(FileSaveBackend).GetField("baseSaveDirectory", F)!.SetValue(files, Dir);
            SaveSystem.InitializeWithBackend(files);
            Manager = new LocationManager(Term);
            typeof(GameEngine).GetField("locationManager", F)!.SetValue(Engine, Manager);
            typeof(GameEngine).GetField("dailyManager", F)!.SetValue(Engine, DailySystemManager.Instance);
            // no chance encounter at the door of Main Street
            var danger = (Dictionary<GameLocation, float>)typeof(StreetEncounterSystem).GetField("LocationDangerLevel", SNP)!.GetValue(null)!;
            danger[GameLocation.MainStreet] = -1f;
            MakeHero(Name, resolved);
            // nor one of the townspeople's stories, some of which are drawn by chance; the save carries it to the login
            foreach (var state in TownNPCStorySystem.Instance.NPCStates.Values) state.CurrentStage = 99;
            (await SaveSystem.Instance.SaveGame(Name, Hero)).Should().BeTrue();
            File.Exists(MainFile).Should().BeTrue();
        }

        private string MainFile => Path.Combine(Dir, Name + ".json");

        private string Files() => string.Join("\n", Directory.GetFiles(Dir, "*.json").OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => Path.GetFileName(p) + " " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))));

        public string Facts()
        {
            _typed.Should().BeTrue("the question was reached: " + Encoding.UTF8.GetString(Out.ToArray()));
            string Say(bool b) => b ? "yes" : "no";
            bool town = typeof(LocationManager).GetField("currentLocation", F)!.GetValue(Manager) is MainStreetLocation;
            return $"main file {(File.Exists(MainFile) ? "there" : "gone")}; written after {Say(Files() != _filesAtTheWord)}; "
                + $"hero in hand {Say(Engine.CurrentPlayer != null)}; in town {Say(town)}";
        }

        public void Done()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(Dir, true); } catch { }
        }
    }

    public static string DissolveAtLogin(string word)
    {
        var w = new Dissolution1324(word);
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            var load = typeof(GameEngine).GetMethod("LoadSaveByFileName", BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((Task)load.Invoke(w.Engine, new object[] { Dissolution1324.Name + ".json" })!).GetAwaiter().GetResult();
            string error = Loc.Get("engine.error_loading").Split("{0}")[0].Trim();
            error.Should().NotBeEmpty();
            return w.Facts() + "; load error " + (Encoding.UTF8.GetString(w.Out.ToArray()).Contains(error) ? "yes" : "no");
        }
        finally { w.Done(); }
    }

    public static string DissolveInTheDungeon(string word)
    {
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        var w = new Dissolution1324(word);
        try
        {
            w.StartSinglePlayer(resolved: false).GetAwaiter().GetResult();
            var dungeon = new DungeonLocation();
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, w.Term);
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dungeon, w.Hero);
            typeof(DungeonLocation).GetField("currentDungeonLevel", F)!.SetValue(dungeon, 100);
            typeof(DungeonLocation).GetField("currentFloor", F)!.SetValue(dungeon, new DungeonFloor { Level = 100 });
            var room = typeof(DungeonLocation).GetMethod("TryOldGodBossEncounter", F)!;

            GameLocation? to = null;
            try { ((Task)room.Invoke(dungeon, new object[] { w.Hero, new DungeonRoom() })!).GetAwaiter().GetResult(); }
            catch (LocationExitException ex) { to = ex.DestinationLocation; }
            // what LocationManager.EnterLocation does with the exception of the place it is in
            if (to is { } next && next != GameLocation.NoWhere)
                try { w.Manager.EnterLocation(next, w.Hero).GetAwaiter().GetResult(); }
                catch (IOException) { /* the end of the answers */ }
            return $"to {to?.ToString() ?? "nowhere given"}; " + w.Facts();
        }
        finally { w.Done(); }
    }

    public static string DissolveOnlineDrop(string word)
    {
        const string key = "aplayer";
        var w = new Dissolution1324(word) { DropAtThePause = true };
        try
        {
            typeof(DoorMode).GetField("_onlineMode", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
            var db = new SqlSaveBackend(Path.Combine(w.Dir, "game.db"));
            SaveSystem.InitializeWithBackend(db);
            w.MakeHero(key, resolved: true);
            SaveSystem.Instance.SaveGame(key, w.Hero).GetAwaiter().GetResult().Should().BeTrue();

            bool dropped = false;
            try { EndingsSystem.Instance.TriggerEnding(w.Hero, EndingType.Secret, w.Term).GetAwaiter().GetResult(); }
            catch (IOException) { dropped = true; }
            dropped.Should().BeTrue("the connection closes on the player");

            var server = (MudServer)RuntimeHelpers.GetUninitializedObject(typeof(MudServer));
            typeof(MudServer).GetField("<ActiveSessions>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(server, new ConcurrentDictionary<string, PlayerSession>());
            var session = new PlayerSession(key, "MUD", new TcpClient(), new MemoryStream(), db, server, CancellationToken.None);
            session.FinishDisconnectPersistAsync(w.Engine).GetAwaiter().GetResult();

            bool there = db.ReadGameData(key).GetAwaiter().GetResult() != null;
            bool sleeper = db.GetSleepingPlayerInfo(key).GetAwaiter().GetResult() != null;
            return $"row {(there ? "there" : "empty")}; sleeper {(sleeper ? "yes" : "no")}";
        }
        finally { w.Done(); }
    }
}
