using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperConsole;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the save when the game is closed without its menu says "completed" only when the store answered in time that it was
/// written. Program.EmergencySave runs over a store that answers yes, no, never, or breaks off. That the closing itself
/// prints what this method gives back is read from the source, since the closing can happen once in a process.
/// </summary>
[Collection("SharedGameSingletons")]
public class EndSaveTold200Tests : IDisposable
{
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30), Short = TimeSpan.FromSeconds(2);

    private readonly (FieldInfo Field, object? Old)[] _old = new[] { SaveField, DoorField, OnlineField }.Select(f => (f, f.GetValue(null))).ToArray();
    private readonly SessionContext? _session = SessionContext.Current;
    private readonly Store _store = new();

    public EndSaveTold200Tests()
    {
        SessionContext.Current = null;
        DoorField.SetValue(null, null);
        OnlineField.SetValue(null, false);
        SaveSystem.InitializeWithBackend(_store);
    }

    public void Dispose()
    {
        _store.Never.TrySetResult(false);
        foreach (var (f, v) in _old) f.SetValue(null, v);
        SessionContext.Current = _session;
    }

    private static Character Hero() => new() { Name1 = "End Hero", Name2 = "End Hero", Class = CharacterClass.Warrior, Level = 20, HP = 300, MaxHP = 300, AI = CharacterAI.Human };

    private static void Failed((ConsoleColor Color, string[] Said) end)
    {
        Assert.Equal(new[] { "  Emergency save failed - progress may be lost." }, end.Said);
        Assert.Equal(ConsoleColor.Red, end.Color);
    }

    [Fact]
    public void AWrittenSaveIsToldAsWritten()
    {
        var (color, said) = Program.EmergencySave(Hero(), Long);
        Assert.Equal("  Emergency save completed!", said[0]);
        Assert.Contains("'End Hero'", said[1]);
        Assert.Equal(ConsoleColor.Green, color);
        Assert.Matches(@"^emergency_End Hero_\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d$", Assert.Single(_store.Written));
    }

    [Fact]
    public void ASaveTheStoreRefusedIsToldAsFailed()
    {
        _store.Answer = () => Task.FromResult(false);
        Failed(Program.EmergencySave(Hero(), Long));
        Assert.Single(_store.Written);
    }

    [Fact]
    public void ASaveThatIsNotReadyInTimeIsToldAsFailed()
    {
        _store.Answer = () => _store.Never.Task;
        Failed(Program.EmergencySave(Hero(), Short));
        Assert.Single(_store.Written);
    }

    [Fact]
    public void ASaveThatBreaksOffIsToldAsFailed()
    {
        _store.Answer = () => throw new IOException("the disk is full");
        Failed(Program.EmergencySave(Hero(), Long));
        Assert.Single(_store.Written);
    }

    /// <summary>The log is written by a timer, and the process ends right after this save. Here the logger has no timer: what stands in its file was put there by the save at the end itself.</summary>
    [Theory]
    [InlineData("refused", "The save at the end was not written\n")]
    [InlineData("late", "The save at the end was not written in time\n")]
    [InlineData("broken", "the disk is full")]
    public void TheReasonStandsInTheLogFileWhenTheSaveIsOver(string how, string said)
    {
        _store.Answer = how switch { "refused" => () => Task.FromResult(false), "late" => () => _store.Never.Task, _ => () => throw new IOException("the disk is full") };
        string dir = Path.Combine(Path.GetTempPath(), "end-log-" + Guid.NewGuid().ToString("N")), file = Path.Combine(dir, "debug.log");
        const BindingFlags np = BindingFlags.NonPublic | BindingFlags.Instance;
        var logger = (DebugLogger)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DebugLogger));
        foreach (var (name, value) in new (string, object)[] { ("logQueue", new System.Collections.Concurrent.ConcurrentQueue<string>()), ("writeLock", new object()), ("logDirectory", dir), ("logFilePath", file), ("isEnabled", true), ("minimumLevel", DebugLogger.LogLevel.Info) })
            typeof(DebugLogger).GetField(name, np)!.SetValue(logger, value);
        var instance = typeof(DebugLogger).GetField("_instance", SNP)!;
        object? before = instance.GetValue(null);
        Directory.CreateDirectory(dir);
        try
        {
            instance.SetValue(null, logger);
            Failed(Program.EmergencySave(Hero(), how == "late" ? Short : Long));
            Assert.True(File.Exists(file), "nothing was written to the log's file");
            Assert.Contains(said, File.ReadAllText(file).ReplaceLineEndings("\n"));
        }
        finally
        {
            instance.SetValue(null, before);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void WithoutAHeroNothingIsWritten()
    {
        Assert.Equal(new[] { "  No active game session to save." }, Program.EmergencySave(null, Long).Said);
        Assert.Empty(_store.Written);
    }

    [Fact]
    public void TheClosingPrintsWhatTheSaveGaveBack()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "usurper-reloaded.csproj"))) dir = Path.GetDirectoryName(dir);
        string all = File.ReadAllText(Path.Combine(dir!, "Console", "Bootstrap", "Program.cs"));
        string closing = all[all.IndexOf("private static void HandleConsoleClose(", StringComparison.Ordinal)..];
        Assert.Matches(new Regex(@"var \(color, said\) = EmergencySave\(GameEngine\.Instance\?\.CurrentPlayer, TimeSpan\.FromSeconds\(3\)\);\s+Console\.ForegroundColor = color;\s+foreach \(var line in said\) Console\.WriteLine\(line\);"), closing);
        Assert.DoesNotContain("Emergency save completed", closing);
        Assert.DoesNotContain("SaveSystem", closing);
    }

    /// <summary>A store that notes what it is asked to write and answers as told; it writes nothing.</summary>
    private sealed class Store : ISaveBackend
    {
        public readonly List<string> Written = new();
        public readonly TaskCompletionSource<bool> Never = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
