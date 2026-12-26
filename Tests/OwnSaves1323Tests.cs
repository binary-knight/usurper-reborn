using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.23: the list of a hero's saves holds that hero's files alone. It went by the beginning of the name, so Bob's list held
/// Bobby's saves, and what deletes "all saves" of Bob deleted Bobby too. The files are real, in a folder of the test's own.
/// </summary>
[Collection("SharedGameSingletons")]
public class OwnSaves1323Tests : IDisposable
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance, SNP = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;

    private readonly (FieldInfo Field, object? Old)[] _old = new[] { SaveField, DoorField, OnlineField }.Select(f => (f, f.GetValue(null))).ToArray();
    private readonly SessionContext? _session = SessionContext.Current;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "own-saves-" + Guid.NewGuid().ToString("N"));
    private readonly FileSaveBackend _files = new();

    public OwnSaves1323Tests()
    {
        SessionContext.Current = null;
        DoorField.SetValue(null, null);
        OnlineField.SetValue(null, false);
        Directory.CreateDirectory(_dir);
        typeof(FileSaveBackend).GetField("baseSaveDirectory", NP)!.SetValue(_files, _dir);
        SaveSystem.InitializeWithBackend(_files);
    }

    public void Dispose()
    {
        foreach (var (f, v) in _old) f.SetValue(null, v);
        SessionContext.Current = _session;
        Directory.Delete(_dir, true);
    }

    private void Put(string file, string hero, int day = 1) =>
        File.WriteAllText(Path.Combine(_files.GetSaveDirectory(), file), $"{{ \"player\": {{ \"name1\": \"{hero}\", \"name2\": \"{hero}\", \"level\": 3 }}, \"saveTime\": \"2026-01-{day:00}T10:00:00\", \"version\": {GameConfig.MinSaveVersion} }}");
    private void Broken(string file) => File.WriteAllText(Path.Combine(_dir, file), "{ \"player\": ");
    private string[] Listed(string hero) => _files.GetPlayerSaves(hero).Select(s => s.FileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
    private static void OnADoor() => DoorField.SetValue(null, new BBSSessionInfo { SourceType = DropFileType.Door32Sys, BBSName = "Board", UserName = "al" });
    private string[] OnDisk() => Directory.GetFiles(_dir).Select(f => Path.GetFileName(f)!).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private void BobAndBobby()
    {
        Put("Bob.json", "Bob"); Put("Bob_autosave_2026-01-01_10-00-00.json", "Bob"); Put("Bob_backup.json", "Bob");
        Put("Bobby.json", "Bobby", 9); Put("Bobby_autosave_2026-01-09_10-00-00.json", "Bobby", 9); Put("Bobby_backup.json", "Bobby", 9);
    }

    private static readonly string[] Bobs = { "Bob.json", "Bob_autosave_2026-01-01_10-00-00.json", "Bob_backup.json" };
    private static readonly string[] Bobbys = { "Bobby.json", "Bobby_autosave_2026-01-09_10-00-00.json", "Bobby_backup.json" };

    [Fact]
    public void AListHoldsTheHerosOwnSavesAlone()
    {
        BobAndBobby();
        Assert.Equal(Bobs, Listed("Bob"));
        Assert.Equal(Bobbys, Listed("Bobby"));
    }

    [Fact]
    public void TheNewestSaveIsTheHerosOwn()
    {
        BobAndBobby();
        Assert.Equal("Bob", _files.GetMostRecentSave("Bob")!.PlayerName);
    }

    [Fact]
    public void DeletingAllSavesOfOneHeroLeavesTheOther()
    {
        BobAndBobby();
        SaveSystem.Instance.DeleteSaves("Bob", SaveSystem.Instance.GetPlayerSaves("Bob"));
        Assert.Equal(Bobbys, OnDisk());
    }

    [Fact]
    public void ANewLifeLeavesTheOtherHero()
    {
        BobAndBobby();
        foreach (var save in SaveSystem.Instance.GetPlayerSaves("Bob"))   // the loop of New Game+, in three places of GameEngine
            SaveSystem.Instance.DeleteSave(Path.GetFileNameWithoutExtension(save.FileName));
        Assert.Equal(Bobbys, OnDisk());
    }

    [Fact]
    public void OnADoorTheFirstHeroOfAnAccountDoesNotHoldTheSecond()
    {
        OnADoor();
        Put("al.json", "Alaric"); Put("al__alt.json", "Al", 9); Put("alan.json", "Alan", 9);
        Assert.Equal(new[] { "al.json" }, Listed("al"));
        Assert.Equal(new[] { "al__alt.json" }, Listed(SqlSaveBackend.GetAltKey("al")));
    }

    [Fact]
    public void OnADoorAHeroNamedLikeAnAccountStaysWithItsOwnAccount()
    {
        OnADoor();
        Put("al.json", "Alaric"); Put("alan.json", "Al", 9); Put("al_smith.json", "Al", 9);
        Assert.Equal(new[] { "al.json" }, Listed("al"));
    }

    [Fact]
    public void ACopyMadeByHandStaysInTheListOfItsHero()
    {
        Put("Bob.json", "Bob"); Put("Bob old.json", "Bob"); Put("Bobby.json", "Bobby");
        Assert.Equal(new[] { "Bob old.json", "Bob.json" }, Listed("Bob"));
    }

    [Fact]
    public void AnUnreadableSaveIsShownUnderItsOwnNameAlone()
    {
        Put("Bob.json", "Bob"); Broken("Bob_backup.json"); Broken("Bob_autosave_2026-01-01_10-00-00.json"); Broken("Bobby.json");
        Assert.Equal(Bobs, Listed("Bob"));
        Assert.Equal(new[] { "Bobby.json" }, Listed("Bobby"));
        Assert.Contains("Bobby", _files.GetAllPlayerNames());
    }
}
