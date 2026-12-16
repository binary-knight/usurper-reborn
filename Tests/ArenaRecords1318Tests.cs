using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Locations;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class ArenaRecords1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags S = BindingFlags.NonPublic | BindingFlags.Static;
    private const string Key = "captain__alt";
    private readonly string path = Path.Combine(Path.GetTempPath(), $"arena-record-{Guid.NewGuid():N}.db");
    private readonly SessionContext? oldSession = SessionContext.Current;
    private readonly FieldInfo save = typeof(SaveSystem).GetField("instance", S)!;
    private readonly FieldInfo online = typeof(DoorMode).GetField("_onlineMode", S)!;
    private readonly object? previousBackend;
    private readonly bool previousOnline = DoorMode.IsOnlineMode;
    private readonly bool pacing = Pacing.Disabled;
    private readonly SqlSaveBackend db;
    private readonly Character hero = new()
    {
        Name1 = Key, Name2 = "Champion", Level = 14, AI = CharacterAI.Human,
        HP = 100, MaxHP = 100, ScreenReaderMode = true, Mental = 100
    };

    public ArenaRecords1318Tests()
    {
        previousBackend = save.GetValue(null);
        SessionContext.Current = new SessionContext { Username = "captain", CharacterKey = Key, Language = "en" };
        Pacing.Disabled = true;
        db = new SqlSaveBackend(path);
        SaveSystem.InitializeWithBackend(db);
    }

    public void Dispose()
    {
        SessionContext.Current = oldSession;
        Pacing.Disabled = pacing;
        save.SetValue(null, previousBackend);
        online.SetValue(null, previousOnline);
        SqliteConnection.ClearAllPools();
        foreach (string file in new[] { path, path + "-wal", path + "-shm" }) File.Delete(file);
    }

    private async Task<string> Screen(string method, params string[] answers)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(answers.Concat(Enumerable.Repeat("", 20))), output);
        var arena = new ArenaLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(arena, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(arena, hero);
        var type = method == "ShowStatus" ? typeof(BaseLocation) : typeof(ArenaLocation);
        await (Task)type.GetMethod(method, F)!.Invoke(arena, null)!;
        term.StreamWriterInternal!.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task BeforeAttack_ExplainsOfflineCopyHpWithoutRevealingWorship(string lang)
    {
        GameConfig.Language = lang;
        online.SetValue(null, true);
        using (var c = new SqliteConnection($"Data Source={path};Pooling=false"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                INSERT INTO players (username, display_name, player_data)
                VALUES ('rival', 'Rival', '{"player":{"level":14,"hp":90,"maxHP":100}}');
                """;
            cmd.ExecuteNonQuery();
        }

        string text = await Screen("ChooseOpponent", "1", "N");
        string rule = Loc.Get("arena.copy_hp");
        rule.Should().NotBe("arena.copy_hp").And.NotBeNullOrWhiteSpace();
        UIHelper.VisibleLength("  " + rule).Should().BeLessThanOrEqualTo(79);
        int next = 0;
        foreach (var phrase in new[] { "Rival", rule, Loc.Get("arena.warning_damage"),
            Loc.Get("arena.confirm_prompt").Trim(), Loc.Get("arena.step_back") })
        {
            int index = text.IndexOf(phrase, next, StringComparison.Ordinal);
            Assert.True(index >= next, text);
            next = index + phrase.Length;
        }
        db.GetPvPAttacksToday(Key).Should().Be(0);
    }

    private Task Fight(string attacker, string defender, string winner, long gold = 0) =>
        db.LogPvPCombat(attacker, defender, 14, 13, winner, gold, 10, 20, 4);

    private void SaveDisplayName(string username, string name)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=false");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO players (username, display_name, player_data) VALUES (@key, @name, '{}');";
        cmd.Parameters.AddWithValue("@key", username);
        cmd.Parameters.AddWithValue("@name", name);
        cmd.ExecuteNonQuery();
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Stats_IncludeOfflineDefensesAndOnlyThisCharactersArenaFights(string lang)
    {
        GameConfig.Language = lang;
        hero.Statistics.TotalPlayerKills = 75;
        hero.Statistics.TotalPlayerDeaths = 25;
        hero.PKills = 44;
        hero.PDefeats = 55;
        await Fight("captain", "rival", "captain");
        await Fight("rival", Key, "rival");
        string first = await Screen("ShowPvPStats");
        first.Should().Contain(Loc.Get("arena.total_fights", "1")).And.Contain(Loc.Get("arena.pvp_deaths", 1));
        await Fight(Key, "rival", Key);
        await Fight("rival", Key, Key);
        await Fight(Key, "rival", "rival");
        for (int i = 0; i < 12; i++) await Fight("archer", "rival", "archer");
        var record = await db.GetArenaRecord(Key.ToUpperInvariant());
        record.Should().Be((2L, 2L, 2L));
        var line = (await db.GetPvPLeaderboard()).Single(e => e.Username == Key);
        (line.Wins, line.Losses).Should().Be((2, 2));
        string stats = await Screen("ShowPvPStats");
        stats.Should().Contain(Loc.Get("arena.total_fights", "4")).And.Contain(Loc.Get("arena.pvp_kills", 2))
            .And.Contain(Loc.Get("arena.pvp_deaths", 2)).And.Contain(Loc.Get("arena.defenses_included", "2"))
            .And.Contain(Loc.Get("arena.win_rate", $"{50.0:F1}"));
        hero.Statistics.TotalPlayerKills.Should().Be(75);
        hero.PKills.Should().Be(44);
    }

    [Fact]
    public async Task Stats_EmptyLogShowsZeroEvenWithPersonalCounters()
    {
        hero.Statistics.TotalPlayerKills = 6;
        var stats = await Screen("ShowPvPStats");
        stats.Should().Contain(Loc.Get("arena.total_fights", "0")).And.Contain(Loc.Get("arena.win_rate", $"{0.0:F1}"));
        (await db.GetArenaRecord("")).Should().BeNull();
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("en", false)]
    [InlineData("hu", true)]
    [InlineData("hu", false)]
    public async Task Winner_IsTextualAndFitsWithFullLengthDisplayNames(string lang, bool reader)
    {
        GameConfig.Language = lang;
        hero.ScreenReaderMode = reader;
        string first = new string('A', GameConfig.MaxNameLength);
        string second = new string('D', GameConfig.MaxNameLength);
        SaveDisplayName(Key, first);
        SaveDisplayName("rival", second);
        await Fight(Key, "rival", Key, 1200);
        await Fight(Key, "rival", "rival");
        string text = await Screen("ShowRecentFights");
        text.Should().Contain(Loc.Get("arena.attacker_won", first))
            .And.Contain(Loc.Get("arena.defender_won", second))
            .And.Contain(Loc.Get("anchor_road.gold_amount", $"{1200:N0}")).And.NotContain(Key);
        foreach (var row in text.Split('\n')) UIHelper.VisibleLength(row).Should().BeLessThanOrEqualTo(79);
        var incoming = await db.GetPvPAttacksAgainst("rival", DateTime.UnixEpoch);
        incoming.Count(f => f.AttackerWon).Should().Be(1);
        incoming.Count(f => !f.AttackerWon).Should().Be(1);
    }

    [Fact]
    public async Task Winner_AttackerNameCanMatchDefendersSaveKey()
    {
        SaveDisplayName(Key, "rival");
        SaveDisplayName("rival", "Guardian");
        await Fight(Key, "rival", "rival");
        var text = await Screen("ShowRecentFights");
        text.Should().Contain(Loc.Get("arena.defender_won", "Guardian")).And.NotContain(Loc.Get("arena.attacker_won", "rival"));
    }

    [Fact]
    public async Task Winner_WhenBothSavesAreGoneWeStillKnowTheSide()
    {
        await Fight(Key, "rival", Key);
        var text = await Screen("ShowRecentFights");
        text.Should().Contain(Loc.Get("arena.attacker_won", Loc.Get("combat.unknown_name"))).And.NotContain(Key);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Status_ExplainsTheSeparateArenaLogInOnlineGamesOnly(bool playingOnline)
    {
        SessionContext.Current = null;
        online.SetValue(null, playingOnline);
        string text = await Screen("ShowStatus");
        text.Contains(Loc.Get("arena.record_hint")).Should().Be(playingOnline);
    }
}
