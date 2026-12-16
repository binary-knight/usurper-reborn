using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using UsurperRemake.Utils;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: a player's prison sentence online runs down with the world's days, played or not (PrisonSentence): the rule
/// and its edges, the time noted by an arrest and by a ruler's write to an absent player's save, saves from before the
/// rule, the daily reset serving every day away, the cell at 7 PM, the release given once at login, and the gang war
/// reading the days left now. Single-player keeps its game days.
/// </summary>
[Collection("SharedGameSingletons")]
public class PrisonSentence1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private const BindingFlags SF = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private static readonly FieldInfo Online = typeof(DoorMode).GetField("_onlineMode", SF)!;
    private static readonly FieldInfo EngineTerminal = typeof(GameEngine).GetField("terminal", F)!;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-sentence-{Guid.NewGuid():N}.db");
    private readonly Economy1310Tests.SharedState _shared = new();
    private readonly bool _online = (bool)Online.GetValue(null)!;
    private readonly bool _pacing = Pacing.Disabled;
    private readonly Character? _player = GameEngine.Instance.CurrentPlayer;
    private readonly object? _terminal = EngineTerminal.GetValue(GameEngine.Instance);
    private readonly King? _king = CastleLocation.GetCurrentKing();

    public PrisonSentence1318Tests()
    {
        Pacing.Disabled = true;
        typeof(DailySystemManager).GetField("autoSaveEnabled", F)!.SetValue(DailySystemManager.Instance, false);
        CastleLocation.SetKing(King.CreateNewKing("Sentence King", CharacterAI.Computer, CharacterSex.Male));
    }

    public void Dispose()
    {
        _shared.Restore();
        Online.SetValue(null, _online);
        Pacing.Disabled = _pacing;
        GameEngine.Instance.CurrentPlayer = _player!;
        EngineTerminal.SetValue(GameEngine.Instance, _terminal);
        CastleLocation.SetKing(_king!);
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    // ---------- helpers ----------

    private static DateTime Z(string time) => DateTime.Parse(time, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);

    /// <summary>A time in the middle of the world day that many days before this one.</summary>
    private static DateTime WorldDaysAgo(int days) => DailySystemManager.ResetBoundaryAt(DateTime.UtcNow).AddDays(-days).AddHours(days == 0 ? 0 : 12);

    private static Character Hero(int days = 0, DateTime? countedAt = null, long hp = 100)
    {
        var c = new Character
        {
            Name1 = "Cellmate", Name2 = "Cellmate", Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 10,
            HP = hp, MaxHP = 500, BaseMaxHP = 500, Darkness = 200, AI = CharacterAI.Human, DaysInPrison = (byte)days,
        };
        if (countedAt != null) c.PrisonCountedAt = countedAt.Value;
        return c;
    }

    private static PlayerData Save(Character c)
    {
        var data = (PlayerData)typeof(SaveSystem).GetMethod("SerializePlayer", F)!.Invoke(SaveSystem.Instance, new object[] { c })!;
        return JsonSerializer.Deserialize<PlayerData>(JsonSerializer.Serialize(data))!;
    }

    private static Character Load(PlayerData data) =>
        (Character)typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", F)!.Invoke(GameEngine.Instance, new object[] { data })!;

    private static async Task Call(object o, string method, params object[] args)
    {
        try { await (Task)o.GetType().GetMethod(method, F)!.Invoke(o, args)!; }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    private static (TerminalEmulator Term, Func<string> Text) Terminal()
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 40)), output);
        return (term, () =>
        {
            term.StreamWriterInternal?.Flush();
            return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");
        });
    }

    private static int Count(string text, string part) => Regex.Matches(text, Regex.Escape(part)).Count;

    /// <summary>The part of a login that meets a sentence: restore, note it, the reset that was missed, the start place.</summary>
    private static async Task<(Character Player, GameLocation Start, string Text)> Login(PlayerData save, GameLocation start = GameLocation.MainStreet)
    {
        Online.SetValue(null, true);
        var engine = GameEngine.Instance;
        var (term, text) = Terminal();
        EngineTerminal.SetValue(engine, term);
        var player = Load(save);
        engine.CurrentPlayer = player;
        typeof(GameEngine).GetMethod("NoteSentenceAtLogin", F)!.Invoke(engine, new object[] { save });
        await DailySystemManager.Instance.CheckDailyReset();
        var at = await (Task<GameLocation>)typeof(GameEngine).GetMethod("ReleaseIfServedAway", F)!.Invoke(engine, new object[] { start })!;
        return (player, at, text());
    }

    // ---------- the rule ----------

    [Theory]
    [InlineData(7, "2026-12-01T12:00:00Z", "2026-12-01T23:59:00Z", 7)]   // the same world day
    [InlineData(7, "2026-12-01T12:00:00Z", "2026-12-02T00:00:00Z", 6)]   // 7 PM Eastern in winter
    [InlineData(1, "2026-12-01T23:59:59Z", "2026-12-02T00:00:00Z", 0)]   // jailed just before 7 PM
    [InlineData(7, "2026-12-01T12:00:00Z", "2026-12-04T12:00:00Z", 4)]
    [InlineData(7, "2026-12-01T12:00:00Z", "2026-12-08T12:00:00Z", 0)]
    [InlineData(7, "2026-12-01T12:00:00Z", "2027-12-01T12:00:00Z", 0)]   // never below 0
    [InlineData(3, "2026-07-01T12:00:00Z", "2026-07-01T23:00:00Z", 2)]   // 7 PM Eastern in summer
    [InlineData(5, "2026-10-31T12:00:00Z", "2026-11-02T12:00:00Z", 3)]   // over the clock change in autumn
    [InlineData(5, "2027-03-13T12:00:00Z", "2027-03-15T12:00:00Z", 3)]   // and in spring
    [InlineData(4, "2026-12-05T12:00:00Z", "2026-12-01T12:00:00Z", 4)]   // a clock that went backwards
    [InlineData(255, "2026-12-01T12:00:00Z", "2026-12-02T12:00:00Z", 254)]
    [InlineData(0, "2026-12-01T12:00:00Z", "2026-12-04T12:00:00Z", 0)]
    public void DaysLeft_AreTheSavedDays_LessTheWorldDaysSince(int saved, string counted, string now, int left) =>
        PrisonSentence.DaysLeft(saved, Z(counted), Z(now)).Should().Be(left);

    [Fact]
    public void DaysLeft_WithNoKnownTime_AreTheSavedDays() =>
        PrisonSentence.DaysLeft(4, default, Z("2026-12-04T12:00:00Z")).Should().Be(4);

    [Fact]
    public void DaysLeft_LoseOneDay_AtEachWorldDay_ForAYear()
    {
        var start = Z("2026-12-01T12:00:00Z");
        for (int d = 0; d <= 365; d++)
            PrisonSentence.DaysLeft(400, start, start.AddDays(d)).Should().Be(400 - d, $"day {d}");
    }

    // ---------- when a sentence begins ----------

    [Fact]
    public void ANewSentence_NotesItsTime_AnExtensionKeepsIt_AndAReleaseThenANewArrest_NotesANewOne()
    {
        var c = Hero();
        c.PrisonCountedAt = WorldDaysAgo(9);
        c.DaysInPrison = 2;
        c.PrisonCountedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        var earlier = WorldDaysAgo(1);
        c.PrisonCountedAt = earlier;
        c.DaysInPrison++;   // a failed escape
        c.PrisonCountedAt.Should().Be(earlier, "the day before it is still to be counted");

        c.DaysInPrison = 0;   // a pardon, bail or an escape
        c.DaysInPrison = 3;
        c.PrisonCountedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        PrisonSentence.Serve(c, DateTime.UtcNow).Should().Be(0);
        c.DaysInPrison.Should().Be(3);
    }

    [Fact]
    public void TheTime_IsSavedAndLoaded_AsUtc_AndLoadingDoesNotStartTheSentenceAgain()
    {
        var counted = WorldDaysAgo(2);
        var loaded = Load(Save(Hero(6, counted)));
        loaded.DaysInPrison.Should().Be(6);
        loaded.PrisonCountedAt.Should().Be(counted);
        loaded.PrisonCountedAt.Kind.Should().Be(DateTimeKind.Utc);

        var tooMany = Save(Hero(6, counted));
        tooMany.DaysInPrison = 256;
        Load(tooMany).DaysInPrison.Should().Be(255, "a stored number past the limit is held, not wrapped to 0");
    }

    private async Task<SqlSaveBackend> Stored(PlayerData player)
    {
        var db = new SqlSaveBackend(_path);
        (await db.WriteGameData("cellmate", new SaveGameData { Version = GameConfig.SaveVersion, Player = player })).Should().BeTrue();
        return db;
    }

    [Fact]
    public async Task ARulersSentence_ForAnAbsentPlayer_AgreesWithTheCourtsRecord_DayByDay()
    {
        var away = Save(Hero());
        away.LastDailyResetBoundary = WorldDaysAgo(30);
        var db = await Stored(away);
        await db.ImprisonPlayer("Cellmate", 5);
        var court = new RoyalCourtSaveData { KingName = "Sentence King" };
        court.Prisoners.Add(CastleLocation.PrisonerRecord("Cellmate", 5, "Theft"));

        var save = (await db.ReadGameData("cellmate"))!.Player!;
        save.PrisonCountedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        var noon = DailySystemManager.ResetBoundaryAt(save.PrisonCountedAt).AddHours(12);
        for (int day = 0; day <= 6; day++)
        {
            var record = court.Prisoners.SingleOrDefault();
            int byCourt = record == null ? 0 : record.Sentence - record.DaysServed;
            PrisonSentence.DaysLeft(save, noon.AddDays(day)).Should().Be(byCourt, $"day {day}");
            King.ApplyDailyActivities(court);
        }
        court.Prisoners.Should().BeEmpty();

        await db.ImprisonPlayer("Cellmate", 0);
        var freed = (await db.ReadGameData("cellmate"))!.Player!;
        freed.DaysInPrison.Should().Be(0);
        freed.PrisonCountedAt.Should().Be(default, "a pardon clears both");
    }

    // ---------- saves from before the rule ----------

    private static PlayerData OldSave(int days, DateTime lastReset)
    {
        var save = Save(Hero(days));
        save.PrisonCountedAt = default;
        save.LastDailyResetBoundary = lastReset;
        return save;
    }

    [Fact]
    public void AnOldSave_CountsFromTheLastReset_OrTheCourtsDate_WhicheverIsLater()
    {
        var now = DateTime.UtcNow;
        PrisonSentence.DaysLeft(OldSave(7, WorldDaysAgo(3)), now).Should().Be(4, "an arrest in play, three days away");
        PrisonSentence.DaysLeft(OldSave(7, default), now).Should().Be(7, "nothing known");

        var prisoners = CastleLocation.GetCurrentKing()!.Prisoners;
        prisoners["Cellmate"] = new PrisonRecord { CharacterName = "Cellmate", Sentence = 7, ImprisonmentDate = WorldDaysAgo(1) };
        PrisonSentence.DaysLeft(OldSave(7, WorldDaysAgo(30)), now).Should().Be(6, "jailed by the ruler yesterday, last seen a month ago");
        PrisonSentence.DaysLeft(OldSave(7, WorldDaysAgo(0)), now).Should().Be(7, "the later of the two");

        prisoners.Clear();
        prisoners["Cellmate Stone"] = new PrisonRecord { CharacterName = "Cellmate Stone", Sentence = 7, ImprisonmentDate = WorldDaysAgo(1) };
        PrisonSentence.DaysLeft(OldSave(7, WorldDaysAgo(30)), now).Should().Be(0, "another name");
        PrisonSentence.DaysLeft(OldSave(7, WorldDaysAgo(30)), now, "cellmate", "Cellmate Stone").Should().Be(6, "the name the court knows");

        var kept = Save(Hero(7, WorldDaysAgo(2)));
        prisoners["Cellmate"] = new PrisonRecord { CharacterName = "Cellmate", Sentence = 7, ImprisonmentDate = WorldDaysAgo(0) };
        PrisonSentence.DaysLeft(kept, now).Should().Be(5, "a save with its own time uses that alone");
    }

    [Fact]
    public void TheCourtsDate_IsReadAsTheLocalTimeItIs()
    {
        string? zone = Environment.GetEnvironmentVariable("TZ");
        try
        {
            Environment.SetEnvironmentVariable("TZ", "Asia/Tokyo");
            TimeZoneInfo.ClearCachedData();
            // 8:30 in Tokyo on 3 December is 23:30 UTC on the 2nd, before 7 PM Eastern; 8:30 UTC would be after it
            var stored = DateTime.Parse("2026-12-03T08:30:00.0000000+09:00");
            stored.Kind.Should().Be(DateTimeKind.Local);
            stored.Hour.Should().Be(8, "the test runs in Tokyo's time");
            CastleLocation.GetCurrentKing()!.Prisoners["Cellmate"] = new PrisonRecord { CharacterName = "Cellmate", Sentence = 7, ImprisonmentDate = stored };
            PrisonSentence.DaysLeft(OldSave(7, Z("2026-11-01T12:00:00Z")), Z("2026-12-03T12:00:00Z")).Should().Be(6);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TZ", zone);
            TimeZoneInfo.ClearCachedData();
        }
    }

    // ---------- the daily reset ----------

    [Theory]
    [InlineData(7, 1, 6, 1)]
    [InlineData(7, 2, 5, 2)]
    [InlineData(7, 5, 2, 3)]    // escapes: one a day served, up to three
    [InlineData(2, 10, 0, 2)]
    [InlineData(3, 0, 3, 0)]    // jailed by a ruler this evening, the reset of the day still to run
    public async Task TheDailyReset_ServesEveryDayAway_Once(int days, int ago, int left, int escapes)
    {
        Online.SetValue(null, true);
        var c = Hero(days, WorldDaysAgo(ago));
        GameEngine.Instance.CurrentPlayer = c;
        await Call(DailySystemManager.Instance, "ProcessPlayerDailyEvents");
        c.DaysInPrison.Should().Be((byte)left);
        c.PrisonEscapes.Should().Be((byte)escapes);
        await Call(DailySystemManager.Instance, "ProcessPlayerDailyEvents");
        c.DaysInPrison.Should().Be((byte)left, "a day is served once");
        c.PrisonEscapes.Should().Be((byte)escapes);
    }

    [Fact]
    public async Task AMurderConvict_GetsNoEscapesBack_AndTheMarkEndsWithTheSentence()
    {
        Online.SetValue(null, true);
        var c = Hero(5, WorldDaysAgo(2));
        c.IsMurderConvict = true;
        GameEngine.Instance.CurrentPlayer = c;
        await Call(DailySystemManager.Instance, "ProcessPlayerDailyEvents");
        (c.DaysInPrison, c.IsMurderConvict, c.PrisonEscapes).Should().Be(((byte)3, true, (byte)0));
        c.PrisonCountedAt = WorldDaysAgo(4);
        await Call(DailySystemManager.Instance, "ProcessPlayerDailyEvents");
        (c.DaysInPrison, c.IsMurderConvict, c.PrisonEscapes).Should().Be(((byte)0, false, (byte)0));
    }

    [Fact]
    public async Task SinglePlayer_StillServesOneGameDay_AtEachReset()
    {
        Online.SetValue(null, false);
        var c = Hero(7, WorldDaysAgo(5));
        GameEngine.Instance.CurrentPlayer = c;
        await Call(DailySystemManager.Instance, "ProcessDailyEvents");
        c.DaysInPrison.Should().Be(6);
    }

    // ---------- the cell and the release ----------

    [Fact]
    public async Task ADayThatTurns_WhileThePlayerWaitsInTheCell_IsCounted_AndFreesThem()
    {
        Online.SetValue(null, true);
        var c = Hero(1, WorldDaysAgo(1));
        c.LastDailyResetBoundary = WorldDaysAgo(1);
        GameEngine.Instance.CurrentPlayer = c;
        var (term, text) = Terminal();
        var prison = new PrisonLocation(GameEngine.Instance, term);
        (await Assert.ThrowsAsync<LocationExitException>(() => Call(prison, "ShowPrisonInterface", c)))
            .DestinationLocation.Should().Be(GameLocation.MainStreet);
        c.DaysInPrison.Should().Be(0);
        Count(text(), Loc.Get("prison.you_are_free")).Should().Be(1);
    }

    [Fact]
    public async Task ASentenceServedAway_IsReleasedAtLogin_InTown_Once()
    {
        var c = Hero(3, WorldDaysAgo(8));
        c.LastDailyResetBoundary = WorldDaysAgo(8);
        c.Location = (int)GameLocation.Prison;
        c.CellDoorOpen = true;
        c.RescuedBy = "Someone";
        var (player, start, text) = await Login(Save(c), GameLocation.Prison);   // quit in the cell: the saved place is the prison
        start.Should().Be(GameLocation.MainStreet);
        Count(text, Loc.Get("prison.sentence_served")).Should().Be(1);
        text.Should().NotContain(Loc.Get("prison.not_imprisoned"));
        (player.DaysInPrison, player.HP, player.Darkness, player.CellDoorOpen, player.RescuedBy).Should().Be(((byte)0, player.MaxHP / 2, 125L, false, ""));
        player.HP.Should().BeGreaterThan(100);

        player.HP = 10;
        var again = await Login(Save(player));
        again.Start.Should().Be(GameLocation.MainStreet);
        again.Text.Should().NotContain(Loc.Get("prison.sentence_served"));
        (again.Player.HP, again.Player.Darkness).Should().Be((10L, 125L), "the release is given once");
    }

    [Fact]
    public async Task ASentencePartlyServedAway_GoesOn_AndAFreePlayer_SeesNoRelease()
    {
        var c = Hero(7, WorldDaysAgo(3));
        c.LastDailyResetBoundary = WorldDaysAgo(3);
        var (player, start, text) = await Login(Save(c), GameLocation.Prison);
        player.DaysInPrison.Should().Be(4);
        start.Should().Be(GameLocation.Prison);
        text.Should().NotContain(Loc.Get("prison.sentence_served"));

        var free = Hero();
        free.LastDailyResetBoundary = WorldDaysAgo(3);
        var login = await Login(Save(free), GameLocation.TheInn);
        login.Start.Should().Be(GameLocation.TheInn);
        login.Text.Should().NotContain(Loc.Get("prison.sentence_served"));
    }

    [Fact]
    public async Task AnOldSave_OfARulersFreshPrisoner_IsStillInPrison_AtLogin()
    {
        CastleLocation.GetCurrentKing()!.Prisoners["Cellmate"] = new PrisonRecord { CharacterName = "Cellmate", Sentence = 7, ImprisonmentDate = DateTime.Now };
        var (player, _, _) = await Login(OldSave(7, WorldDaysAgo(20)));
        player.DaysInPrison.Should().Be(7);
    }

    [Theory]
    [InlineData(GameLocation.Pantheon)]
    [InlineData(GameLocation.Temple)]
    public async Task TheRelease_LeavesAnImmortalAndTheDead_WhereTheyStart(GameLocation place)
    {
        var (player, start, _) = await Login(Save(Hero(1, WorldDaysAgo(3))), place);
        player.DaysInPrison.Should().Be(0);
        start.Should().Be(place);
    }

    [Fact]
    public void BothLogins_NoteTheSentenceBeforeTheReset_AndReleaseAfterTheStartPlaceIsChosen()
    {
        string engine = File.ReadAllText(Path.Combine(Root(), "Scripts", "Core", "GameEngine.cs")).Replace("\r\n", "\n");
        Count(engine, "NoteSentenceAtLogin(saveData.Player);\n").Should().Be(2);
        Regex.Matches(engine, @"NoteSentenceAtLogin\(saveData\.Player\);\n\s*await dailyManager\.CheckDailyReset\(\);").Count.Should().Be(2);
        Regex.Matches(engine, @"startLocation = await ReleaseIfServedAway\(startLocation\);\n[\s\S]{0,260}?EnterLocation\(startLocation, currentPlayer\)").Count.Should().Be(2);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Scripts", "Core"))) dir = dir.Parent;
        return dir!.FullName;
    }

    // ---------- the gang war ----------

    [Fact]
    public async Task TheGangWar_ReadsTheDaysLeftNow()
    {
        foreach (var (key, days, ago) in new[] { ("served", 3, 4), ("serving", 3, 1) })
        {
            var hero = Hero(days, WorldDaysAgo(ago));
            hero.Name1 = hero.Name2 = key;
            hero.Team = "Sentence Foes";
            var db = new SqlSaveBackend(_path);
            (await db.WriteGameData(key, new SaveGameData { Version = GameConfig.SaveVersion, Player = Save(hero) })).Should().BeTrue();
        }
        var store = new GangWarAbsent.SqlStore(new SqlSaveBackend(_path), () => Array.Empty<string>());
        var g = await GangWarAbsent.Gather(store, "gwleader", "Sentence Heroes", "Sentence Foes");
        try { g.Enemies.Select(a => a.Username).Should().Equal("served"); }
        finally { g.Release(); }
    }

    // ---------- the admin console ----------

    [Fact]
    public void TheAdminConsole_ShowsTheDaysLeftNow()
    {
        string console = File.ReadAllText(Path.Combine(Root(), "Scripts", "Systems", "SysOpConsoleManager.cs"));
        Count(console, "PrisonSentence.DaysLeft(saveData.Player, DateTime.UtcNow").Should().Be(2);
        console.Should().NotContain("Prison: {saveData.Player.DaysInPrison}");
    }
}
