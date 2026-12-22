using System;
using System.IO;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22: a BBS door ended at login with a fatal error in sqlite3_step under CharactersNamed, which the embedded
/// world sim runs as it starts. The lookup had SQLite call the ulower function in .NET for each row, as the orphan
/// prune did before 1.3.13. The game now gives SQLite no callback at all: this lookup and the four other queries
/// that called ulower fold the names in C# and answer as before. Synthetic names only.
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
    public void TheGame_GivesSqliteNoCallback()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Scripts"))) dir = dir.Parent;
        int files = 0;
        foreach (var folder in new[] { "Scripts", "Console" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!.FullName, folder), "*.cs", SearchOption.AllDirectories))
            {
                files++;
                var source = File.ReadAllText(file);
                foreach (var callback in new[] { ".CreateFunction(", ".CreateCollation(", ".CreateAggregate(", "ulower(" })
                    source.Contains(callback, StringComparison.Ordinal).Should().BeFalse($"SQLite must not call back into .NET ({callback} in {Path.GetFileName(file)})");
            }
        files.Should().BeGreaterThan(100);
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

    // ---------- the four other queries that called ulower ----------

    private void Exec(string sql)
    {
        using var c = new SqliteConnection($"Data Source={_path}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private string Column(string sql)
    {
        using var c = new SqliteConnection($"Data Source={_path}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var values = new System.Collections.Generic.List<string>();
        while (reader.Read()) values.Add(reader.GetString(0));
        return string.Join("|", values);
    }

    [Fact]
    public void RememberedLogins_AreRevokedInAnyCase_AndNobodyElses()
    {
        int n = 0;
        foreach (var user in new[] { "\u00e9lan", "\u00c9LAN", "\u00c9LAN", "elan" })
            Exec($"INSERT INTO login_tokens (selector, verifier_hash, username, pw_stamp, created_at, expires_at, client_label) VALUES ('s{n++}', 'v', '{user}', 'p', 'c', '9999', 'l');");

        _db.RevokeLoginTokens("\u00c9lan").Should().Be(3);
        Column("SELECT username FROM login_tokens;").Should().Be("elan");
        _db.RevokeLoginTokens("\u00c9lan").Should().Be(0);
    }

    [Fact]
    public async Task ATeamName_IsTakenInAnyCase()
    {
        _db.IsTeamNameTaken("\u00c9lite").Should().BeFalse();
        (await _db.CreatePlayerTeam("\u00c9lite", "x", "a")).Should().BeTrue();
        _db.IsTeamNameTaken("\u00e9LITE").Should().BeTrue();
        _db.IsTeamNameTaken("Elite").Should().BeFalse();
        (await _db.CreatePlayerTeam("\u00e9LITE", "x", "b")).Should().BeFalse();
        (await _db.CreatePlayerTeam("Elite", "x", "b")).Should().BeTrue();
        Column("SELECT team_name FROM player_teams ORDER BY rowid;").Should().Be("\u00c9lite|Elite");
    }

    [Fact]
    public async Task ATeamMadeWhileAnotherSessionHoldsTheLock_IsSeenByTheCheck()
    {
        using var other = new SqliteConnection($"Data Source={_path}");
        other.Open();
        Task<bool> second;
        using (var tx = other.BeginTransaction(deferred: false))
        {
            using var cmd = other.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO player_teams (team_name, password_hash, created_by) VALUES ('\u00c9lite', 'x', 'a');";
            cmd.ExecuteNonQuery();
            second = _db.CreatePlayerTeam("\u00e9lite", "x", "b");
            await Task.Delay(1000);   // long enough for a check made before the lock to have found nothing
            second.IsCompleted.Should().BeFalse("it waits for the lock");
            tx.Commit();
        }
        (await second).Should().BeFalse("the name was taken by the time it held the lock");
        Column("SELECT team_name FROM player_teams;").Should().Be("\u00c9lite");
    }

    [Fact]
    public async Task ANewTeam_StartsWithoutAnOldTeamsUpgradesAndVault_InAnyCase()
    {
        foreach (var team in new[] { "\u00c9lite", "\u00e9LITE", "Elite" })
        {
            Exec($"INSERT INTO team_upgrades (team_name, upgrade_type, level) VALUES ('{team}', 'armory', 3);");
            Exec($"INSERT INTO team_vault (team_name, gold) VALUES ('{team}', 500);");
        }
        (await _db.CreatePlayerTeam("\u00e9lite", "x", "a")).Should().BeTrue();
        Column("SELECT team_name FROM team_upgrades;").Should().Be("Elite");
        Column("SELECT team_name FROM team_vault;").Should().Be("Elite");
    }

    [Fact]
    public async Task ALeaderKey_MatchesAPlayerInAnyCase_AndItsBequestsAreCounted()
    {
        Player("\u00e9lan", "Elan Shown", Named("Elan Shown"));
        Exec("INSERT INTO player_teams (team_name, password_hash, created_by) VALUES ('Led', 'x', '\u00c9LAN'), ('Zeta', 'x', 'nobody'), ('Lost', 'x', '\u00c9mile');");
        Exec("INSERT INTO pending_inheritance (player_username, source_npc_name, item_json) VALUES ('\u00e9mile', 'n', '{}'), ('\u00c9MILE', 'n', '{}'), ('emile', 'n', '{}');");

        var teams = await _db.GetTeamsWithUnknownLeader();

        string.Join("|", teams.ConvertAll(t => $"{t.TeamName},{t.OldKey},{t.QueuedBequests}")).Should().Be("Lost,\u00c9mile,2|Zeta,nobody,0");
    }
}
