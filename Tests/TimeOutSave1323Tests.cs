using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.23: a game that ends by itself, after no input, at the end of a door's time or with a lost connection, saves under the
/// account and not under the hero's shown name. The database is real; the process is ended by no test, so the caller is read.
/// </summary>
[Collection("SharedGameSingletons")]
public class TimeOutSave1323Tests : IDisposable
{
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;

    private readonly (FieldInfo Field, object? Old)[] _old = new[] { SaveField, DoorField, OnlineField }.Select(f => (f, f.GetValue(null))).ToArray();
    private readonly SessionContext? _session = SessionContext.Current;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "time-out-" + Guid.NewGuid().ToString("N"));

    public TimeOutSave1323Tests()
    {
        SessionContext.Current = null;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        foreach (var (f, v) in _old) f.SetValue(null, v);
        SessionContext.Current = _session;
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    private static Character Hero(string account, string name) => new() { Name1 = account, Name2 = name, Class = CharacterClass.Warrior, Level = 20, HP = 300, MaxHP = 300, AI = CharacterAI.Human };

    [Theory]
    [InlineData(DropFileType.Door32Sys)]   // a BBS door
    [InlineData(DropFileType.None)]        // --online, one process for each player
    public async Task ATimeOutSavesUnderTheAccountAndLeavesTheOther(DropFileType source)
    {
        var db = new SqlSaveBackend(Path.Combine(_dir, "game.db"));
        SaveSystem.InitializeWithBackend(db);
        DoorField.SetValue(null, new BBSSessionInfo { SourceType = source, BBSName = "Board", UserName = "al", UserAlias = "al" });
        OnlineField.SetValue(null, true);
        var mine = Hero("al", "Alaric");
        Assert.True(await SaveSystem.Instance.SaveGame("al", mine));
        Assert.True(await SaveSystem.Instance.SaveGame("alaric", Hero("alaric", "Zed")));

        mine.Level = 21;
        Assert.Equal("ui.game_saved", (await TerminalEmulator.SaveBeforeLeaving(mine)).Said);

        var (own, other) = ((await db.ReadGameData("al"))!.Player, (await db.ReadGameData("alaric"))!.Player);
        Assert.Equal("al: Alaric 21, alaric: Zed 20", $"al: {own.Name2} {own.Level}, alaric: {other.Name2} {other.Level}");
    }

    [Fact]
    public void TheEndOfTheGameTakesThatSave()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "usurper-reloaded.csproj"))) dir = Path.GetDirectoryName(dir);
        string all = File.ReadAllText(Path.Combine(dir!, "Scripts", "UI", "TerminalEmulator.cs"));
        string leaving = all[all.IndexOf("private async Task AutoSaveAndExit(", StringComparison.Ordinal)..];
        leaving = leaving[..leaving.IndexOf("Environment.Exit(0);", StringComparison.Ordinal)];
        Assert.Contains("await SaveBeforeLeaving(engine.CurrentPlayer);", leaving);
        Assert.DoesNotContain("SaveGame(", leaving);
    }
}
