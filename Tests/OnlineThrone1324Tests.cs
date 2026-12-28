using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the load of a save puts its ruling hero back on the throne (CastleLocation.ReturnHeroToThrone), but never where
/// the game is online with its state manager: there one throne is shared by every session and the stored court fills it.
/// OwnerProcessConflictTests names that method as a loader; these cases hold what the name rests on.
/// </summary>
[Collection("SharedGameSingletons")]
public class OnlineThrone1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags SF = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo Online = typeof(DoorMode).GetField("_onlineMode", SF)!;
    private static readonly FieldInfo Manager = typeof(OnlineStateManager).GetField("_fallbackInstance", SF)!;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-online-throne-{Guid.NewGuid():N}.db");
    private readonly object? _online = Online.GetValue(null);
    private readonly object? _manager = Manager.GetValue(null);
    private readonly King? _king = CastleLocation.GetCurrentKing();
    private readonly Character? _hero = GameEngine.Instance.CurrentPlayer;

    public void Dispose()
    {
        Online.SetValue(null, _online);
        Manager.SetValue(null, _manager);
        CastleLocation.SetKing(_king!);
        GameEngine.Instance.CurrentPlayer = _hero!;
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    /// <summary>The save's own part of a load: a hero who rules in the save, while somebody else reigns in memory.</summary>
    [Theory]
    [InlineData(true)]     // online with the state manager: the shared ruler stays, the same object with the same values
    [InlineData(false)]    // single player: the hero of the save rules again
    public void TheRulerInMemory_StaysOnline_AndMakesWayInSinglePlayer(bool online)
    {
        Online.SetValue(null, online);
        Manager.SetValue(null, online
            ? Activator.CreateInstance(typeof(OnlineStateManager), F, null, new object[] { new SqlSaveBackend(_path), "throne" }, null)
            : null);
        var hero = new Player { Name1 = "Throne Hero", Name2 = "Throne Hero", AI = CharacterAI.Human, Sex = CharacterSex.Female, King = true, Level = 20, HP = 100, MaxHP = 100 };
        GameEngine.Instance.CurrentPlayer = hero;
        var saved = King.CreateNewKing("Throne Hero", CharacterAI.Human, CharacterSex.Female);
        saved.Treasury = 70;
        var court = OnlineStateManager.CourtData(saved);
        var other = King.CreateNewKing("Throne Other", CharacterAI.Human, CharacterSex.Male);
        other.Treasury = 5000;
        CastleLocation.SetKing(other);

        SaveSystem.Instance.RestoreStorySystems(new StorySystemsData { RoyalCourt = court });

        var now = CastleLocation.GetCurrentKing()!;
        if (online)
        {
            now.Should().BeSameAs(other, "every session shares this ruler");
            now.Name.Should().Be("Throne Other");
            now.Treasury.Should().Be(5000);
        }
        else
        {
            now.Name.Should().Be("Throne Hero");
            now.Treasury.Should().Be(70);
        }
    }

    /// <summary>One caller in the whole game, and it is the first step behind the condition that keeps a save's court off the shared throne.</summary>
    [Fact]
    public void OnlyTheSaveLoader_ReturnsAHeroToTheThrone_BehindItsCondition()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Scripts"))) dir = dir.Parent;
        var root = dir!.FullName;
        var uses = new[] { "Scripts", "Console" }
            .SelectMany(d => Directory.GetFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .SelectMany(p => File.ReadAllLines(p).Where(l => !l.TrimStart().StartsWith("//")).SelectMany(l => Regex.Matches(l, "ReturnHeroToThrone").Select(_ => Path.GetFileName(p) + ": " + l.Trim())))
            .ToList();
        uses.Should().HaveCount(2, "the method itself and its one caller").And.ContainSingle(u => u.StartsWith("SaveSystem.cs: "))
            .And.ContainSingle(u => u.StartsWith("CastleLocation.cs: internal static void ReturnHeroToThrone("));
        Regex.IsMatch(File.ReadAllText(Path.Combine(root, "Scripts", "Systems", "SaveSystem.cs")),
            @"if \(data\.RoyalCourt != null && !\(UsurperRemake\.BBS\.DoorMode\.IsOnlineMode && OnlineStateManager\.Instance != null\)\)\s*\{\s*global::CastleLocation\.ReturnHeroToThrone\(")
            .Should().BeTrue("the call stands right behind the condition");
    }
}
