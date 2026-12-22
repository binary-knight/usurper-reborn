using System;
using System.IO;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22: a BBS door ended at login with a fatal error in sqlite3_step under CharactersNamed, which the embedded
/// world sim runs as it starts. The lookup had SQLite call the ulower function in .NET for each row, as the orphan
/// prune did before 1.3.13. It now folds the names in C# and answers as before. Synthetic names only.
/// </summary>
[Collection("SharedGameSingletons")]
public class SimStartCrash1322Tests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-simstart1322-{Guid.NewGuid():N}.db");
    private readonly SqlSaveBackend _db;

    public SimStartCrash1322Tests() => _db = new SqlSaveBackend(_path);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    private void Player(string username, string display, string data)
    {
        using var c = new SqliteConnection($"Data Source={_path}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO players (username, display_name, player_data) VALUES (@u, @d, @p);";
        cmd.Parameters.AddWithValue("@u", username);
        cmd.Parameters.AddWithValue("@d", display);
        cmd.Parameters.AddWithValue("@p", data);
        cmd.ExecuteNonQuery();
    }

    private static string Named(string name2) => "{\"player\":{\"name2\":\"" + name2 + "\"}}";

    [Fact]
    public void TheLookup_RunsNoCallbackFromInsideSqlite()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Scripts"))) dir = dir.Parent;
        var source = File.ReadAllText(Path.Combine(dir!.FullName, "Scripts", "Systems", "SqlSaveBackend.cs")).Replace("\r\n", "\n");
        int start = source.IndexOf("internal List<string> CharactersNamed(string name)", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var code = string.Join("\n", Array.FindAll(source.Substring(start, source.IndexOf("\n    }\n", start, StringComparison.Ordinal) - start).Split('\n'),
            line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        code.Should().Contain("cmd.CommandText");
        code.Should().NotContain("ulower(", "SQLite must not call back into .NET for each row as a door starts");
        code.Should().NotContain("OpenConnection()", "OpenConnection registers the ulower callback");
    }

    [Theory]
    [InlineData("\u00c9LAN THE BOLD")]    // a non-ASCII capital, which SQLite's own LOWER leaves alone
    [InlineData("\u00e9lan the bold")]
    public void ADisplayName_OrACharacterName_MatchesInAnyCase(string asked)
    {
        Player("by_display", "\u00c9lan the Bold", Named("Someone Else"));
        _db.CharactersNamed(asked).Should().Equal("by_display");
        Player("by_character", "Other Display", Named("\u00c9lan The BOLD"));
        _db.CharactersNamed(asked).Should().BeEquivalentTo("by_display", "by_character");
    }

    [Fact]
    public void RowsThatAreNoCharacter_AreNotCounted()
    {
        Player("emergency_ruler", "Start Ruler", Named("Start Ruler"));
        Player("empty_save", "Empty Ruler", "{}");
        Player("no_names", "Nameless", "{\"player\":{}}");
        Player("login ruler", "Somebody", Named("Somebody"));   // the login name alone is no character
        _db.CharactersNamed("Start Ruler").Should().BeEmpty();
        _db.CharactersNamed("Empty Ruler").Should().BeEmpty();
        _db.CharactersNamed("Login Ruler").Should().BeEmpty();
    }

    [Fact]
    public void ASaveThatIsNoJson_IsNoError()
    {
        // The indexes on the save's fields refuse such a row; a database can have been made before them.
        var indexes = new System.Collections.Generic.List<string>();
        using (var c = new SqliteConnection($"Data Source={_path}"))
        {
            c.Open();
            using var list = c.CreateCommand();
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'players' AND sql LIKE '%json_extract%';";
            using (var reader = list.ExecuteReader())
                while (reader.Read()) indexes.Add(reader.GetString(0));
            using var drop = c.CreateCommand();
            foreach (var index in indexes) { drop.CommandText = $"DROP INDEX {index};"; drop.ExecuteNonQuery(); }
        }
        Player("broken_save", "Broken Ruler", "not json at all");
        _db.CharactersNamed("Broken Ruler").Should().Equal("broken_save");
    }

    [Fact]
    public void ManyMatches_StopAtTwo()
    {
        for (int i = 0; i < 4; i++) Player($"twin_{i}", $"Twin {i}", Named("Start Ruler"));
        _db.CharactersNamed("Start Ruler").Should().HaveCount(2);
    }

    [Fact]
    public void AFailedRead_Throws_SoItIsNeverTakenForNobody()
    {
        using (var c = new SqliteConnection($"Data Source={_path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "ALTER TABLE players RENAME TO players_gone;";
            cmd.ExecuteNonQuery();
        }
        ((Action)(() => _db.CharactersNamed("Start Ruler"))).Should().Throw<SqliteException>();
    }
}
