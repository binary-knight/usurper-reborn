using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using UsurperRemake.Utils;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: an autosave that was not written is told to the single player. The redraw of a place says it once and
/// again only after a save has worked in between; the timed autosave says it each time it fails. An autosave whose
/// build breaks off calls a listener and the exception still reaches the caller. Online nothing is said.
/// The redraws run through BaseLocation.LocationLoop with a place that has no encounters of its own; the timed
/// autosave runs through DailySystemManager.PerformAutoSave, without the clock that starts it.
/// </summary>
[Collection("SharedGameSingletons")]
public class AutoSaveTold1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;
    private static readonly FieldInfo EngineField = typeof(GameEngine).GetField("_fallbackInstance", SNP)!;
    private static readonly FieldInfo TermField = typeof(TerminalEmulator).GetField("_fallbackInstance", SNP)!;
    private static readonly FieldInfo CompanionDayField = typeof(BaseLocation).GetField("_lastCompanionDeathCheckDay", SNP)!;
    // read by name, so that this file also builds against the code before the change
    private static readonly FieldInfo? ToldField = typeof(SaveSystem).GetField("AutoSaveFailureTold", SNP);
    private static readonly FieldInfo? BrokeField = typeof(SaveSystem).GetField("AutoSaveBroke", SNP);

    private readonly (FieldInfo Field, object? Old)[] _old;
    private readonly string _language = GameConfig.Language;
    private readonly bool _pacing = Pacing.Disabled;
    private readonly SessionContext? _session = SessionContext.Current;
    private readonly Store _store = new();

    public AutoSaveTold1324Tests()
    {
        _old = new[] { SaveField, DoorField, OnlineField, EngineField, TermField, CompanionDayField, ToldField, BrokeField }
            .Where(f => f != null).Select(f => (f!, f!.GetValue(null))).ToArray();
        SessionContext.Current = null;
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        DoorField.SetValue(null, null);
        OnlineField.SetValue(null, false);
        CompanionDayField.SetValue(null, int.MaxValue);   // no scene of a companion another class left behind
        ToldField?.SetValue(null, false);
        BrokeField?.SetValue(null, null);
        SaveSystem.InitializeWithBackend(_store);
    }

    public void Dispose()
    {
        foreach (var (f, v) in _old) f.SetValue(null, v);
        GameConfig.Language = _language;
        Pacing.Disabled = _pacing;
        SessionContext.Current = _session;
    }

    // ---------- helpers ----------

    /// <summary>A store that answers each autosave from a list (true when the list is empty) and writes nothing.</summary>
    private sealed class Store : ISaveBackend
    {
        public readonly Queue<bool> Answers = new();
        public int AutoSaves;
        public Task<bool> WriteGameData(string playerName, SaveGameData data) => Task.FromResult(true);
        public Task<SaveGameData?> ReadGameData(string playerName) => Task.FromResult<SaveGameData?>(null);
        public Task<SaveGameData?> ReadGameDataByFileName(string fileName) => Task.FromResult<SaveGameData?>(null);
        public bool GameDataExists(string playerName) => false;
        public bool DeleteGameData(string playerName) => false;
        public List<SaveInfo> GetAllSaves() => new();
        public List<SaveInfo> GetPlayerSaves(string playerName) => new();
        public SaveInfo? GetMostRecentSave(string playerName) => null;
        public List<string> GetAllPlayerNames() => new();
        public bool IsDisplayNameTaken(string displayName, string excludeUsername) => false;
        public Task<bool> WriteAutoSave(string playerName, SaveGameData data)
        {
            AutoSaves++;
            return Task.FromResult(Answers.Count == 0 || Answers.Dequeue());
        }
        public void CreateBackup(string playerName) { }
        public string GetSaveDirectory() => Path.GetTempPath();
    }

    /// <summary>A place without encounters. It clears the screen on every redraw, as places do, and notes what each redraw printed.</summary>
    private sealed class Place : BaseLocation
    {
        private readonly MemoryStream _out;
        private readonly int _redraws;
        private long _from;
        public readonly List<string> Shown = new();

        public Place(Character hero, int redraws, MemoryStream output) : base(GameLocation.Home, "The Place", "")
        {
            _out = output;
            _redraws = redraws;
            currentPlayer = hero;
            terminal = new TerminalEmulator(new LineStream(Array.Empty<string>()), output);
        }

        protected override bool ShouldCheckForEncounters() => false;
        protected override Task CheckNarrativeEncounters() => Task.CompletedTask;
        protected override void ShowImmersionText() { }
        protected override void DisplayLocation()
        {
            terminal.ClearScreen();
            _from = _out.Length;   // what stood above is off the screen
            terminal.WriteLine("THE PLACE");
        }

        protected override Task<string> GetUserChoice()
        {
            Shown.Add(Plain(Encoding.UTF8.GetString(_out.ToArray(), (int)_from, (int)(_out.Length - _from))));
            return Task.FromResult("");
        }

        protected override Task<bool> ProcessChoice(string choice) => Task.FromResult(Shown.Count >= _redraws);
        public Task Run() => LocationLoop();
    }

    private static string Plain(string s) => Regex.Replace(s, @"\x1b\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");

    private static Character Hero() => new()
    {
        Name1 = "Told Hero", Name2 = "Told Hero", Class = CharacterClass.Warrior, Level = 20, HP = 300, MaxHP = 300,
        AI = CharacterAI.Human,
    };

    private async Task<List<string>> Redraws(params bool[] answers)
    {
        foreach (var a in answers) _store.Answers.Enqueue(a);
        var place = new Place(Hero(), answers.Length, new MemoryStream());
        await place.Run();
        place.Shown.Should().HaveCount(answers.Length).And.OnlyContain(s => s.Contains("THE PLACE"));
        return place.Shown;
    }

    private const string FirstWords = "The game could not save by itself.";

    private static int[] Told(IEnumerable<string> shown) => shown.Select(s => Regex.Matches(s, Regex.Escape(FirstWords)).Count).ToArray();

    private async Task<string> TimedAutoSave(bool answer)
    {
        _store.Answers.Enqueue(answer);
        var output = new MemoryStream();
        TermField.SetValue(null, new TerminalEmulator(new LineStream(Array.Empty<string>()), output));
        var engine = (GameEngine)RuntimeHelpers.GetUninitializedObject(typeof(GameEngine));
        engine.CurrentPlayer = Hero();
        EngineField.SetValue(null, engine);
        var daily = new DailySystemManager();
        typeof(DailySystemManager).GetField("terminal", F)!.SetValue(daily, new TerminalUI());
        await (Task)typeof(DailySystemManager).GetMethod("PerformAutoSave", F)!.Invoke(daily, null)!;
        return Plain(Encoding.UTF8.GetString(output.ToArray()));
    }

    // ---------- the redraw of a place ----------

    [Fact]
    public async Task AFailedAutosave_IsSaidOnce_AndAgainAfterASaveThatWorked()
    {
        Told(await Redraws(false, false, true, false, false)).Should().Equal(1, 0, 0, 1, 0);
        _store.AutoSaves.Should().Be(5, "every redraw tried");
    }

    [Fact]
    public async Task ASaveByHandThatWorked_CountsAsWell()
    {
        Told(await Redraws(false, false)).Should().Equal(1, 0);
        (await SaveSystem.Instance.SaveGame("Told Hero", Hero())).Should().BeTrue();
        Told(await Redraws(false, false)).Should().Equal(1, 0);
    }

    [Fact]
    public async Task AnAutosaveThatWorked_SaysNothing()
    {
        Told(await Redraws(true, true)).Should().Equal(0, 0);
    }

    [Fact]
    public async Task Online_TheRedrawSaysNothing()
    {
        OnlineField.SetValue(null, true);
        Told(await Redraws(false, false)).Should().Equal(0, 0);
        _store.AutoSaves.Should().Be(2, "both redraws tried and failed");
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task TheLine_IsInEveryLanguage_AndFits79Columns(string lang)
    {
        GameConfig.Language = lang;
        string text = Loc.GetIn(lang, "daily.auto_save_failed");
        text.Should().NotBe("daily.auto_save_failed", "the line exists");
        if (lang != "en") text.Should().NotBe(Loc.GetIn("en", "daily.auto_save_failed"), "it is translated");
        text.Should().NotContainAny("\u2014", "\u2013");
        text.Should().NotContainAny("{", "}");   // it is shown without values, so no language may ask for one

        var rows = (await Redraws(false))[0].Split('\n').ToList();
        rows.RemoveRange(0, rows.IndexOf("THE PLACE") + 1);
        rows.Should().OnlyContain(r => TextWidth.Width(r) <= 79);
        string Joined(string s) => Regex.Replace(s, @"\s", "");
        Joined(string.Concat(rows)).Should().Contain(Joined(text), "the whole line is on the screen");
    }

    // ---------- the timed autosave ----------

    [Fact]
    public async Task TheTimedAutosave_SaysThatItFailed()
    {
        string shown = await TimedAutoSave(false);
        shown.Should().Contain(FirstWords).And.NotContain(Loc.Get("daily.auto_saved"));
    }

    [Fact]
    public async Task Online_TheTimedAutosaveSaysNothing()
    {
        OnlineField.SetValue(null, true);
        (await TimedAutoSave(false)).Trim().Should().BeEmpty();
        _store.AutoSaves.Should().Be(1, "it tried and failed");
    }

    // ---------- an autosave that breaks off before the write ----------

    [Fact]
    public async Task ABuildThatThrows_CallsTheListener_AndTheExceptionStillArrives()
    {
        int calls = 0;
        BrokeField?.SetValue(null, (Action)(() => calls++));
        var hero = Hero();
        hero.Inventory = new List<Item> { null! };   // an entry the save cannot be built from

        Exception? arrived = null;
        try { await SaveSystem.Instance.AutoSave(hero); } catch (Exception ex) { arrived = ex; }

        arrived.Should().BeOfType<NullReferenceException>("the caller sees the fault as before");
        _store.AutoSaves.Should().Be(0, "nothing reached the store");
        calls.Should().Be(1, "the listener is told");
    }

    [Fact]
    public async Task TheListener_IsNotCalled_WhenTheStoreWasReached()
    {
        int calls = 0;
        BrokeField?.SetValue(null, (Action)(() => calls++));
        _store.Answers.Enqueue(true);
        _store.Answers.Enqueue(false);
        (await SaveSystem.Instance.AutoSave(Hero())).Should().BeTrue();
        (await SaveSystem.Instance.AutoSave(Hero())).Should().BeFalse();
        calls.Should().Be(0);
    }
}
