using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using UsurperConsole;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: a close of the window after an earlier Ctrl+C still saves, since Ctrl+C lets the game go on; and the idle time-out
/// says "saved" only when the store wrote it. The process is ended by no test, so where these are called from is read in the source.
/// </summary>
[Collection("SharedGameSingletons")]
public class Closing200Tests : IDisposable
{
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;
    private static FieldInfo Of(Type t, string name) => t.GetField(name, SNP)!;
    private static readonly FieldInfo[] Fields = { Of(typeof(Program), "_exitRequested"), Of(typeof(Program), "_interrupted"), Of(typeof(SaveSystem), "instance"), Of(typeof(DoorMode), "_sessionInfo"), Of(typeof(DoorMode), "_onlineMode") };
    private static readonly DateTime T = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly object?[] _old = Fields.Select(f => f.GetValue(null)).ToArray();
    private readonly SessionContext? _session = SessionContext.Current;
    private readonly Store _store = new();

    public Closing200Tests()
    {
        SessionContext.Current = null;
        Fields[0].SetValue(null, false); Fields[1].SetValue(null, DateTime.MinValue); Fields[3].SetValue(null, null); Fields[4].SetValue(null, false);
        SaveSystem.InitializeWithBackend(_store);
    }

    public void Dispose()
    {
        for (int i = 0; i < Fields.Length; i++) Fields[i].SetValue(null, _old[i]);
        SessionContext.Current = _session;
    }

    [Fact]
    public void ACloseAfterCtrlCStillCounts()
    {
        Assert.True(Program.ClosingCounts(ends: false, T));
        Assert.True(Program.ClosingCounts(ends: true, T.AddSeconds(1)));
    }

    [Fact]
    public void AnEndCountsOnce()
    {
        Assert.True(Program.ClosingCounts(ends: true, T));
        Assert.False(Program.ClosingCounts(ends: true, T.AddMinutes(1)));
        Assert.False(Program.ClosingCounts(ends: false, T.AddMinutes(2)));
    }

    [Fact]
    public void OneCtrlCToldTwiceCountsOnceAndALaterOneAgain()
    {
        Assert.True(Program.ClosingCounts(ends: false, T));
        Assert.False(Program.ClosingCounts(ends: false, T.AddMilliseconds(5)));
        Assert.True(Program.ClosingCounts(ends: false, T.AddSeconds(3)));
    }

    [Theory]
    [InlineData("yes", "ui.game_saved")]
    [InlineData("no", "engine.save_failed")]
    [InlineData("broken", "engine.save_failed")]
    public async Task TheIdleTimeOutSaysWhatBecameOfTheSave(string how, string said)
    {
        _store.Answer = how switch { "yes" => () => Task.FromResult(true), "no" => () => Task.FromResult(false), _ => () => throw new IOException("the disk is full") };
        var hero = new Character { Name1 = "Idle Hero", Name2 = "Idle Hero", Class = CharacterClass.Warrior, Level = 20, HP = 300, MaxHP = 300, AI = CharacterAI.Human };
        Assert.Equal(said, (await TerminalEmulator.SaveBeforeLeaving(hero)).Said);
        Assert.Equal("Idle Hero", Assert.Single(_store.Written));
    }

    [Theory]
    [InlineData(DropFileType.Door32Sys)]   // a BBS door
    [InlineData(DropFileType.None)]        // --online, one process for each player
    public async Task ATimeOutOnlineSavesUnderTheAccountAndLeavesTheOther(DropFileType source)
    {
        string dir = Path.Combine(Path.GetTempPath(), "closing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new SqlSaveBackend(Path.Combine(dir, "game.db"));
            SaveSystem.InitializeWithBackend(db);
            Fields[3].SetValue(null, new BBSSessionInfo { SourceType = source, BBSName = "Board", UserName = "al", UserAlias = "al" });
            Fields[4].SetValue(null, true);
            Character Hero(string account, string name) => new() { Name1 = account, Name2 = name, Class = CharacterClass.Warrior, Level = 20, HP = 300, MaxHP = 300, AI = CharacterAI.Human };
            var mine = Hero("al", "Alaric");
            Assert.True(await SaveSystem.Instance.SaveGame("al", mine));
            Assert.True(await SaveSystem.Instance.SaveGame("alaric", Hero("alaric", "Zed")));

            mine.Level = 21;
            Assert.Equal("ui.game_saved", (await TerminalEmulator.SaveBeforeLeaving(mine)).Said);

            var (own, other) = ((await db.ReadGameData("al"))!.Player, (await db.ReadGameData("alaric"))!.Player);
            Assert.Equal("al: Alaric 21, alaric: Zed 20", $"al: {own.Name2} {own.Level}, alaric: {other.Name2} {other.Level}");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dir, true);
        }
    }

    private static string Source(params string[] path)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "usurper-reloaded.csproj"))) dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(path.Prepend(dir!).ToArray()));
    }

    [Fact]
    public void BothWaysCtrlCArrivesLetTheGameGoOnAndEveryOtherEndsIt()
    {
        string all = Source("Console", "Bootstrap", "Program.cs");
        var calls = System.Text.RegularExpressions.Regex.Matches(all, @"(?<!void )HandleConsoleClose\((.*)\);").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "\"Ctrl+C detected\", ends: false", "\"Process exit detected\"", "\"Ctrl+C/Break detected\", ends: false", "\"Console window closed\"", "\"System shutdown/logoff\"" }, calls);
        Assert.Contains("if (!ClosingCounts(ends, DateTime.UtcNow)) return;", all);
    }

    [Fact]
    public void TheIdleTimeOutPrintsWhatTheSaveGaveBack()
    {
        string all = Source("Scripts", "UI", "TerminalEmulator.cs");
        string leaving = all[all.IndexOf("private async Task AutoSaveAndExit(", StringComparison.Ordinal)..];
        leaving = leaving[..leaving.IndexOf("Environment.Exit(0);", StringComparison.Ordinal)];
        Assert.Contains("var (said, color) = await SaveBeforeLeaving(engine.CurrentPlayer);", leaving);
        Assert.Contains("WriteLine(Loc.Get(said), color);", leaving);
        Assert.DoesNotContain("ui.game_saved", leaving);
    }

    /// <summary>A store that notes what it is asked to write and answers as told; it writes nothing.</summary>
    private sealed class Store : ISaveBackend
    {
        public readonly List<string> Written = new();
        public Func<Task<bool>> Answer = () => Task.FromResult(true);
        public Task<bool> WriteGameData(string playerName, SaveGameData data) { Written.Add(playerName); return Answer(); }
        public Task<SaveGameData?> ReadGameData(string playerName) => Task.FromResult<SaveGameData?>(null);
        public Task<SaveGameData?> ReadGameDataByFileName(string fileName) => Task.FromResult<SaveGameData?>(null);
        public bool GameDataExists(string playerName) => false;
        public bool DeleteGameData(string playerName) => false;
        public List<SaveInfo> GetAllSaves() => new();
        public List<SaveInfo> GetPlayerSaves(string playerName) => new();
        public SaveInfo? GetMostRecentSave(string playerName) => null;
        public List<string> GetAllPlayerNames() => new();
        public bool IsDisplayNameTaken(string displayName, string excludeUsername) => false;
        public Task<bool> WriteAutoSave(string playerName, SaveGameData data) => Task.FromResult(true);
        public void CreateBackup(string playerName) { }
        public string GetSaveDirectory() => Path.GetTempPath();
    }
}
