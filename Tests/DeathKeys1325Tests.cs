using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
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
/// A key pressed before the question after a death stands is no answer to it, on the local console. A session over a
/// stream keeps the line typed at the pause, as at every other pause. The waiting key is laid into the terminal's kept
/// line: the real console's own key queue is out of reach here, since a test's input is redirected.
/// </summary>
[Collection("SharedGameSingletons")]
public class DeathKeys1325Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo LmField = typeof(LocationManager).GetField("_fallbackInstance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;
    private static readonly FieldInfo Kept = typeof(TerminalEmulator).GetField("_pendingLine", F)!;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"usurper-dk-{Guid.NewGuid():N}");
    private readonly object? _saveBefore = SaveField.GetValue(null), _lmBefore = LmField.GetValue(null);
    private readonly object? _doorBefore = DoorField.GetValue(null), _onlineBefore = OnlineField.GetValue(null);
    private readonly bool _pacing = Pacing.Disabled, _sr = GameConfig.ScreenReaderMode, _compact = GameConfig.CompactMode;
    private readonly bool _permadeath = GameConfig.OnlinePermadeathEnabled, _needEnter = GameConfig.MenuKeysNeedEnter;
    private readonly DifficultyMode _difficulty = DifficultySystem.CurrentDifficulty;
    private readonly string _lang = GameConfig.Language;
    private readonly SessionContext? _ctx = SessionContext.Current;
    private readonly Func<ConsoleKeyInfo> _seam = TerminalEmulator.ConsoleReadKey;
    private readonly TextReader _in = Console.In;
    private readonly TextWriter _outBefore = Console.Out;
    private SessionContext? _session;

    public DeathKeys1325Tests()
    {
        Directory.CreateDirectory(_dir);
        Pacing.Disabled = true;
        SessionContext.Current = null;
        GameConfig.Language = "en";
        GameConfig.ScreenReaderMode = false;
        GameConfig.CompactMode = false;
        GameConfig.OnlinePermadeathEnabled = false;
        DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
        DoorField.SetValue(null, null);
        OnlineField.SetValue(null, false);
        SaveSystem.InitializeWithBackend(new SqlSaveBackend(Path.Combine(_dir, "game.db")));
        LmField.SetValue(null, new LocationManager(new TerminalEmulator(new MemoryStream(), new MemoryStream())));
    }

    public void Dispose()
    {
        Console.SetIn(_in);
        Console.SetOut(_outBefore);
        TerminalEmulator.ConsoleReadKey = _seam;
        _session?.Dispose();
        SessionContext.Current = _ctx;
        Pacing.Disabled = _pacing;
        GameConfig.Language = _lang;
        GameConfig.ScreenReaderMode = _sr;
        GameConfig.CompactMode = _compact;
        GameConfig.OnlinePermadeathEnabled = _permadeath;
        GameConfig.MenuKeysNeedEnter = _needEnter;
        DifficultySystem.CurrentDifficulty = _difficulty;
        SaveField.SetValue(null, _saveBefore);
        LmField.SetValue(null, _lmBefore);
        DoorField.SetValue(null, _doorBefore);
        OnlineField.SetValue(null, _onlineBefore);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>Keeps what the console was given, and calls back after every piece.</summary>
    private sealed class Screen : StringWriter
    {
        public Action<string>? After;
        public override void Write(char c) { base.Write(c); After?.Invoke(ToString()); }
        public override void Write(string? s) { base.Write(s); After?.Invoke(ToString()); }
        public override void WriteLine(string? s) { base.WriteLine(s); After?.Invoke(ToString()); }
    }

    /// <summary>The local console: no streams, no door. A menu key needs Enter, so the question reads a line.</summary>
    private static (TerminalEmulator term, Screen screen) Local(string typed)
    {
        GameConfig.MenuKeysNeedEnter = true;
        TerminalEmulator.ConsoleReadKey = () => new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false);
        Console.SetIn(new StringReader(typed + string.Concat(Enumerable.Repeat("\n", 60))));
        var screen = new Screen();
        Console.SetOut(screen);
        return (new TerminalEmulator(), screen);
    }

    private CombatResult Death()
    {
        var hero = new Character
        {
            Name1 = "Keytester", Name2 = "Keytester", ID = "dk1325", AI = CharacterAI.Human, Class = CharacterClass.Warrior,
            Race = CharacterRace.Human, Level = 5, HP = 0, MaxHP = 900, BaseMaxHP = 900, Strength = 90, BaseStrength = 90,
            Defence = 30, BaseDefence = 30, Resurrections = 2, Gold = 2000, Location = (int)GameLocation.Dungeons,
            CombatSpeed = CombatSpeed.Instant,
        };
        _session = new SessionContext { Username = "keytester", Language = "en", Player = hero };
        _session.InitializeSystems();
        SessionContext.Current = _session;
        return new CombatResult { Player = hero, Outcome = CombatOutcome.PlayerDied, Monster = new Monster { Name = "Rival", Level = 8, HP = 80, MaxHP = 80 } };
    }

    private static Task Run(TerminalEmulator term, string method, CombatResult result) =>
        (Task)typeof(CombatEngine).GetMethod(method, F)!.Invoke(new CombatEngine(term), new object[] { result })!;

    [Fact]
    public async Task AKeyThatWaited_DoesNotAnswerTheQuestion()
    {
        var result = Death();
        var (term, screen) = Local("1\n");      // the gods, typed at the question
        Kept.SetValue(term, "2");               // the temple, pressed before it
        await Run(term, "PresentResurrectionChoices", result);
        screen.ToString().Should().Contain(Loc.Get("death.your_choice"));
        result.Player.Gold.Should().Be(2000, "the temple was not chosen at the question");
        result.Player.Resurrections.Should().Be(1, "the gods were");
    }

    [Fact]
    public async Task AKeyThatWaited_IsGoneWhenTheDeathStoryBegins()
    {
        var result = Death();
        var (term, screen) = Local("\n1\n");
        Kept.SetValue(term, "2");
        bool? waiting = null;
        string title = Loc.Get("combat.death_story_title");
        screen.After = all => { if (waiting == null && all.Contains(title)) waiting = term.HasPendingLine; };
        await Run(term, "HandlePlayerDeath", result);
        waiting.Should().NotBeNull("the death story was told");
        waiting.Should().BeFalse("a key of the last round does not reach the story's pause");
    }

    [Fact]
    public async Task ASessionOverAStream_KeepsItsLine()
    {
        var result = Death();
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "", "1" }.Concat(Enumerable.Repeat("", 60))), output);
        Kept.SetValue(term, "2");
        await Run(term, "HandlePlayerDeath", result);
        term.StreamWriterInternal?.Flush();
        Encoding.UTF8.GetString(output.ToArray()).Should().Contain(Loc.Get("death.your_choice"));
        result.Player.Gold.Should().Be(1000, "the line typed ahead chose the temple, as today");
        result.Player.Resurrections.Should().Be(2);
    }

    /// <summary>A pin of the order in the source, no proof of the play: the wait itself needs a real console.</summary>
    [Fact]
    public void Pin_TheKeysAreDroppedAtThePauseAndAtTheQuestion()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Scripts", "Systems", "CombatEngine.cs"))) dir = dir.Parent;
        dir.Should().NotBeNull();
        string code = File.ReadAllText(Path.Combine(dir!.FullName, "Scripts", "Systems", "CombatEngine.cs"));
        int At(string piece, int from)
        {
            int at = code.IndexOf(piece, from, StringComparison.Ordinal);
            at.Should().BeGreaterThan(-1, piece);
            return at;
        }

        int story = At("await ShowDeathSummary(result);", 0);
        int flush = code.LastIndexOf("if (!terminal.PauseNeedsEnter) terminal.FlushPendingInput();", story, StringComparison.Ordinal);
        flush.Should().BeGreaterThan(-1);
        code[flush..story].Split('\n').Should().HaveCount(2, "nothing stands between the flush and the story");

        int question = At("Write($\"{Loc.Get(\"death.your_choice\")} \");", 0);
        int drop = At("if (!terminal.PauseNeedsEnter) await terminal.DropKeysUntilQuiet(700);", question);
        int asked = At("await terminal.GetCharAsync()", question);
        drop.Should().BeLessThan(asked, "the keys are dropped before the first one is read");
    }
}
