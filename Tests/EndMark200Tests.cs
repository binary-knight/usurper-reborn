using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UsurperConsole;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// After Quit Game the next hero of the same run is saved again when the game is closed. A hero who died for good is not, and
/// online the mark of a session is left alone. The close is the real one (Program.HandleConsoleClose) over a store that notes
/// what it is asked to write; the place the hero walks into is a stand-in that closes the game or quits as told.
/// </summary>
[Collection("SharedGameSingletons")]
public class EndMark200Tests : IDisposable
{
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static, INP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static FieldInfo Of(Type t, string name) => t.GetField(name, SNP) ?? throw new MissingFieldException(t.Name, name);
    private static readonly FieldInfo Mark = Of(typeof(GameEngine), "_staticIsIntentionalExit"), Asked = Of(typeof(Program), "_exitRequested"), Online = Of(typeof(DoorMode), "_onlineMode");
    private static readonly FieldInfo[] Fields = { Mark, Asked, Online, Of(typeof(SaveSystem), "instance"), Of(typeof(DoorMode), "_sessionInfo") };

    private readonly object?[] _old = Fields.Select(f => f.GetValue(null)).ToArray();
    private readonly SessionContext? _session = SessionContext.Current;
    private readonly bool _pacing = Pacing.Disabled;
    private readonly DifficultyMode _difficulty = DifficultySystem.CurrentDifficulty;
    private readonly GameEngine _engine;
    private readonly Character? _heroBefore;
    private readonly bool _goneBefore;
    private readonly Store _store = new();
    private readonly TerminalEmulator _term = new(new MemoryStream(Enumerable.Repeat((byte)10, 400).ToArray()), new MemoryStream());   // Enter, whatever is asked
    private readonly LocationManager _places;
    private readonly Place _place = new();
    private readonly Character _hero = new() { Name1 = "Mark Hero", Name2 = "Mark Hero", Class = CharacterClass.Warrior, Level = 20, HP = 300, MaxHP = 300, AI = CharacterAI.Human };

    public EndMark200Tests()
    {
        SessionContext.Current = null;
        Pacing.Disabled = true;
        Mark.SetValue(null, false); Asked.SetValue(null, false); Online.SetValue(null, false); Fields[4].SetValue(null, null);
        SaveSystem.InitializeWithBackend(_store);
        _engine = GameEngine.Instance;
        (_heroBefore, _goneBefore) = (_engine.CurrentPlayer, _engine.IsPermadeath);
        (_engine.CurrentPlayer, _engine.IsPermadeath) = (_hero, false);
        _places = new LocationManager(_term);
        var all = (Dictionary<GameLocation, BaseLocation>)typeof(LocationManager).GetField("locations", INP)!.GetValue(_places)!;
        all[GameLocation.MainStreet] = all[GameLocation.TheInn] = _place;
    }

    public void Dispose()
    {
        (_engine.CurrentPlayer, _engine.IsPermadeath) = (_heroBefore, _goneBefore);
        DifficultySystem.CurrentDifficulty = _difficulty;
        for (int i = 0; i < Fields.Length; i++) Fields[i].SetValue(null, _old[i]);
        Pacing.Disabled = _pacing;
        SessionContext.Current = _session;
    }

    private static void Close() => typeof(Program).GetMethod("HandleConsoleClose", SNP)!.Invoke(null, new object[] { "a test closes the game", true });
    private Task Walk(Action inPlace) { _place.Then = inPlace; return _places.EnterLocation(GameLocation.MainStreet, _hero); }
    private static void Quit() => throw new LocationExitException(GameLocation.NoWhere);
    private string[] Emergencies => _store.Written.Where(n => n.StartsWith("emergency_Mark Hero_", StringComparison.Ordinal)).ToArray();

    [Fact]
    public async Task AHeroPlayedAfterAQuitGameIsSavedAtTheClose()
    {
        await Walk(Quit);
        Assert.True(GameEngine.IsIntentionalExit);   // at the menu
        await Walk(Close);
        Assert.Single(Emergencies);
    }

    [Fact]
    public async Task AtTheMenuAfterAQuitGameTheCloseWritesNothing()
    {
        await Walk(Quit);
        Close();
        Assert.Empty(_store.Written);
    }

    [Fact]
    public async Task ASecondQuitGameCountsAsTheFirst()
    {
        await Walk(Quit);
        await Walk(Quit);
        Close();
        Assert.Empty(_store.Written);
    }

    [Fact]
    public async Task ANightmareDeathIsNotWrittenAgain()
    {
        DifficultySystem.CurrentDifficulty = DifficultyMode.Nightmare;
        _hero.HP = 0;
        var result = new CombatResult { Player = _hero, Outcome = CombatOutcome.PlayerDied, Monster = new Monster { Name = "Rat", Level = 1, HP = 5, MaxHP = 5 } };
        await (Task)typeof(CombatEngine).GetMethod("HandlePlayerDeath", INP)!.Invoke(new CombatEngine(_term), new object[] { result })!;
        Assert.True(result.IsPermadeath);
        _store.Written.Clear();
        await Walk(() => { });   // the way out of the fight can still lead through a place
        _store.Written.Clear();
        Close();
        Assert.Empty(_store.Written);
    }

    [Fact]
    public void AHeroWhoseLifeWasTakenIsNotWrittenAgain()
    {
        GameEngine.HeroIsGone();
        Close();
        Assert.Empty(_store.Written);
    }

    [Fact]
    public async Task OnlineTheMarkOfASessionStays()
    {
        Online.SetValue(null, true);
        using var output = new MemoryStream();
        SessionContext.Current = new SessionContext { Username = "marked", OutputStream = output, IsIntentionalExit = true, Engine = _engine };
        Mark.SetValue(null, true);
        await Walk(() => { });
        Assert.True(SessionContext.Current.IsIntentionalExit);
        Assert.True((bool)Mark.GetValue(null)!);
        SessionContext.Current.IsIntentionalExit = false;
        Mark.SetValue(null, false);
        GameEngine.HeroIsGone();
        Assert.False(SessionContext.Current.IsIntentionalExit);
        Assert.False((bool)Mark.GetValue(null)!);
    }

    [Fact]
    public void OnlineWithoutASessionTheMarkStaysToo()
    {
        Online.SetValue(null, true);
        Mark.SetValue(null, true);
        GameEngine.HeroInPlay();
        Assert.True((bool)Mark.GetValue(null)!);
        Mark.SetValue(null, false);
        GameEngine.HeroIsGone();
        Assert.False((bool)Mark.GetValue(null)!);
    }

    [Theory]
    [InlineData("Systems", "CombatEngine.cs", "SaveSystem.Instance.DeleteEmergencySavesOf(result.Player);")]
    [InlineData("Locations", "CastleLocation.cs", "SaveSystem.Instance.DeleteEmergencySavesOf(currentPlayer);")]
    public void BothEndsThatDeleteTheSavesSayTheHeroIsGone(string folder, string file, string deletes)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "usurper-reloaded.csproj"))) dir = Path.GetDirectoryName(dir);
        string all = File.ReadAllText(Path.Combine(dir!, "Scripts", folder, file));
        int at = all.IndexOf(deletes, StringComparison.Ordinal);
        Assert.True(at > 0 && all.IndexOf(deletes, at + 1, StringComparison.Ordinal) < 0);
        Assert.StartsWith("GameEngine.HeroIsGone();", all[(at + deletes.Length)..].TrimStart());
    }

    private sealed class Place : BaseLocation
    {
        public Action Then = () => { };
        public Place() : base(GameLocation.MainStreet, "A stand-in") { }
        public override Task EnterLocation(Character player, TerminalEmulator term) { Then(); return Task.CompletedTask; }
    }

    /// <summary>A store that notes what it is asked to write; it writes nothing.</summary>
    private sealed class Store : ISaveBackend
    {
        public readonly List<string> Written = new();
        public Task<bool> WriteGameData(string playerName, SaveGameData data) { Written.Add(playerName); return Task.FromResult(true); }
        public Task<SaveGameData?> ReadGameData(string playerName) => Task.FromResult<SaveGameData?>(null);
        public Task<SaveGameData?> ReadGameDataByFileName(string fileName) => Task.FromResult<SaveGameData?>(null);
        public bool GameDataExists(string playerName) => false;
        public bool DeleteGameData(string playerName) => false;
        public List<SaveInfo> GetAllSaves() => new();
        public List<SaveInfo> GetPlayerSaves(string playerName) => new();
        public SaveInfo? GetMostRecentSave(string playerName) => null;
        public List<string> GetAllPlayerNames() => new();
        public bool IsDisplayNameTaken(string displayName, string excludeUsername) => false;
        public Task<bool> WriteAutoSave(string playerName, SaveGameData data) { Written.Add("auto " + playerName); return Task.FromResult(true); }
        public void CreateBackup(string playerName) { }
        public string GetSaveDirectory() => Path.GetTempPath();
    }
}
