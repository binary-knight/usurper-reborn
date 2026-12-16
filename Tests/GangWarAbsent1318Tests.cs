using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: absent players as engine fighters in the gang war (GangWarAbsent). Who sits out (online, the leader and
/// the leader's alts, home sleepers and the Safe House, the shielded, players already in another war, a failed read),
/// the leader's own absent teammates fighting, no gold taken by the engine, the writes after the war for a fallen
/// absent player (death mark, mail, news, PvP log row) and none for a survivor, a login during the war leaving a mail
/// only, the target list of teams with an NPC, and a war with nobody to fight refused. A fake store for the rules, a
/// scratch SQLite backend for the writes.
/// </summary>
[Collection("SharedGameSingletons")]
public class GangWarAbsent1318Tests : IDisposable
{
    private const string MyTeam = "Absent Heroes";
    private const string TheirTeam = "Absent Foes";
    private const string Leader = "gwleader";

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-gangwar-{Guid.NewGuid():N}.db");
    public void Dispose() { SqliteConnection.ClearAllPools(); try { File.Delete(_path); } catch { } }

    private static SaveGameData Save(string name, string team, long gold = 100, long hp = 300, int level = 10, bool safeHouse = false, int daysInPrison = 0) => new()
    {
        Version = GameConfig.SaveVersion,
        Player = new PlayerData
        {
            Name1 = name, Name2 = name, Team = team, Level = level, HP = hp, MaxHP = hp, BaseMaxHP = hp, Gold = gold,
            Strength = 20, BaseStrength = 20, SafeHouseResting = safeHouse, DaysInPrison = daysInPrison,
        },
    };

    private sealed class FakeStore : GangWarAbsent.IStore
    {
        public readonly Dictionary<string, List<PlayerSummary>> Teams = new();
        public readonly HashSet<string> Sessions = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Heartbeat = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Shielded = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, SleepingPlayerInfo> Sleepers = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, SaveGameData?> Saves = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> ReadThrows = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> TeamThrows = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Writes = new();

        public void Member(string team, string key, bool online = false, SaveGameData? save = null)
        {
            if (!Teams.TryGetValue(team, out var list)) Teams[team] = list = new();
            list.Add(new PlayerSummary { Username = key, DisplayName = key.ToUpperInvariant(), IsOnline = online, Level = 10 });
            Saves[key] = save ?? Save(key.ToUpperInvariant(), team);
        }

        public Task<List<PlayerSummary>> TeamMembers(string team)
        {
            if (TeamThrows.Contains(team)) throw new InvalidOperationException("team read failed");
            return Task.FromResult(Teams.TryGetValue(team, out var l) ? l.ToList() : new List<PlayerSummary>());
        }
        public Task<bool> HeartbeatOnline(string key) => Task.FromResult(Heartbeat.Contains(key));
        public IReadOnlyCollection<string> SessionNames() => Sessions.ToList();
        public Task<SleepingPlayerInfo?> SleeperInfo(string key) => Task.FromResult(Sleepers.TryGetValue(key, out var s) ? s : null);
        public bool IsShielded(string key) => Shielded.Contains(key);
        public Task<SaveGameData?> Read(string key)
        {
            if (ReadThrows.Contains(key)) throw new InvalidOperationException("read failed");
            return Task.FromResult(Saves.TryGetValue(key, out var s) ? s : null);
        }
        public Task LogPvP(string attacker, string defender, int attackerLevel, int defenderLevel, string winner, long attackerHp, int rounds)
        { Writes.Add($"log:{attacker}:{defender}:{winner}"); return Task.CompletedTask; }
        public Task MarkSleeperDead(string key) { Writes.Add($"dead:{key}"); return Task.CompletedTask; }
        public Task AppendSleepLog(string key, string jsonEntry) { Writes.Add($"sleeplog:{key}:{jsonEntry}"); return Task.CompletedTask; }
        public Task Mail(string from, string key, Func<string, string> textIn) { Writes.Add($"mail:{key}:{textIn("en")}"); return Task.CompletedTask; }
        public void DeathNews(string fallen, string killer) => Writes.Add($"news:{fallen}:{killer}");
    }

    private static IEnumerable<string> Keys(IEnumerable<GangWarAbsent.Absentee> list) => list.Select(a => a.Username);

    private static NPC Npc(string name, string team, int level = 10, long hp = 200, long str = 20) => new()
    {
        ID = "gwa1318_" + name.ToLowerInvariant().Replace(' ', '_'), Name1 = name, Name2 = name, Team = team, Level = level,
        HP = hp, MaxHP = hp, BaseMaxHP = hp, Strength = str, BaseStrength = str, Defence = 5, BaseDefence = 5, WeapPow = 10,
    };

    private static Character LeaderChar() => new() { Name1 = "Leader", Name2 = "Leader", Team = MyTeam, Level = 20, HP = 500, MaxHP = 500 };

    /// <summary>A war result of one round, with the given engine bouts (mine, theirs, loser).</summary>
    private static GangWar.Result War(params (Character Mine, Character Theirs, Character Loser)[] bouts)
    {
        var round = new GangWar.Round { Number = 1 };
        foreach (var (mine, theirs, loser) in bouts)
            round.Bouts.Add(new GangWar.Bout { Mine = mine, Theirs = theirs, Loser = loser, Fought = true, Rounds = 4 });
        var result = new GangWar.Result { Ending = GangWar.Ending.Victory };
        result.Rounds.Add(round);
        return result;
    }

    // ---------- who sits out ----------

    [Fact]
    public async Task AnOnlinePlayer_NeverFights_ByHeartbeatOrSession()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "on_summary", online: true);
        store.Member(TheirTeam, "on_session");
        store.Member(TheirTeam, "on_beat");
        store.Member(TheirTeam, "on_alt__alt");
        store.Member(TheirTeam, "away");
        store.Sessions.Add("on_session");
        store.Sessions.Add("on_alt");   // the session is kept under the account name while it plays its alt
        store.Heartbeat.Add("on_beat");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try { Keys(g.Enemies).Should().Equal("away"); }
        finally { g.Release(); }
    }

    [Fact]
    public async Task TheLeader_AndTheLeadersAlts_NeverFight()
    {
        var store = new FakeStore();
        store.Member(MyTeam, Leader);
        store.Member(MyTeam, Leader + GameConfig.AltCharacterSuffix);
        store.Member(TheirTeam, Leader + GameConfig.AltCharacterSuffix + "x");   // a different account that only starts alike
        store.Member(MyTeam, "mate");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            Keys(g.Mates).Should().Equal("mate");
            Keys(g.Enemies).Should().HaveCount(1);
        }
        finally { g.Release(); }

        // and when the leader plays the alt, the main stays out
        var g2 = await GangWarAbsent.Gather(store, Leader + GameConfig.AltCharacterSuffix, MyTeam, TheirTeam);
        try { Keys(g2.Mates).Should().Equal("mate"); }
        finally { g2.Release(); }
    }

    [Fact]
    public async Task AHomeSleeper_OrSafeHouseRester_NeverFights()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "homer");
        store.Member(TheirTeam, "hider", save: Save("HIDER", TheirTeam, safeHouse: true));
        store.Member(TheirTeam, "innie");
        store.Sleepers["homer"] = new SleepingPlayerInfo { Username = "homer", SleepLocation = "home" };
        store.Sleepers["innie"] = new SleepingPlayerInfo { Username = "innie", SleepLocation = "inn" };
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            Keys(g.Enemies).Should().Equal("innie");
            GangWarAbsent.InWar("hider").Should().BeFalse("a player who sits out after the read is not held");
        }
        finally { g.Release(); }
    }

    [Fact]
    public async Task AShieldedPlayer_NeverFights()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "shielded");
        store.Member(TheirTeam, "open");
        store.Shielded.Add("shielded");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try { Keys(g.Enemies).Should().Equal("open"); }
        finally { g.Release(); }
    }

    [Fact]
    public async Task APlayerInAnotherWar_SitsOut_AndIsFreeAgainAfterIt()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "busy");
        var first = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        GangWarAbsent.Gathered? second = null, third = null;
        try
        {
            Keys(first.Enemies).Should().Equal("busy");
            GangWarAbsent.InWar("busy").Should().BeTrue();
            second = await GangWarAbsent.Gather(store, "otherleader", MyTeam, TheirTeam);
            Keys(second.Enemies).Should().BeEmpty("the first war holds busy");
        }
        finally { first.Release(); second?.Release(); }

        GangWarAbsent.InWar("busy").Should().BeFalse("the war let busy go");
        try
        {
            third = await GangWarAbsent.Gather(store, "otherleader", MyTeam, TheirTeam);
            Keys(third.Enemies).Should().Equal("busy");
        }
        finally { third?.Release(); }

        // the cap's leftovers are let go at once, and the war's finally lets go of the rest
        var store2 = new FakeStore();
        for (int i = 0; i < 3; i++) store2.Member(TheirTeam, $"capped{i}");
        var g = await GangWarAbsent.Gather(store2, Leader, MyTeam, TheirTeam);
        try
        {
            var side = GangWarAbsent.Side(Array.Empty<NPC>(), g.Enemies, 2, strongestFirst: false);
            g.Keep(Array.Empty<Character>(), side);
            g.Enemies.Should().HaveCount(2);
            Enumerable.Range(0, 3).Count(i => GangWarAbsent.InWar($"capped{i}")).Should().Be(2);
        }
        finally { g.Release(); }
        Enumerable.Range(0, 3).Should().OnlyContain(i => !GangWarAbsent.InWar($"capped{i}"));

        string body = StartGangWarBody();
        body.Should().MatchRegex(@"finally\s*\{\s*absent\.Release\(\);", "the war lets its players go in a finally");
    }

    [Fact]
    public async Task AFailedRead_MeansThatPlayerSitsOut()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "missing");
        store.Member(TheirTeam, "broken");
        store.Member(TheirTeam, "fine");
        store.Saves["missing"] = null;
        store.ReadThrows.Add("broken");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            Keys(g.Enemies).Should().Equal("fine");
            GangWarAbsent.InWar("missing").Should().BeFalse();
            GangWarAbsent.InWar("broken").Should().BeFalse();
        }
        finally { g.Release(); }
    }

    // ---------- who fights ----------

    [Fact]
    public async Task TheLeadersAbsentTeammates_FightOnTheLeadersSide()
    {
        var store = new FakeStore();
        store.Member(MyTeam, "teammate");
        store.Member(TheirTeam, "foe");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            Keys(g.Mates).Should().Equal("teammate");
            g.Mates[0].LeadersSide.Should().BeTrue();
            Keys(g.Enemies).Should().Equal("foe");
            var npcMate = Npc("Npc Mate", MyTeam, level: 30);
            var mates = GangWarAbsent.Side(new[] { npcMate }, g.Mates, GameConfig.MaxTeamMembers - 1, strongestFirst: true);
            mates.Should().Equal(npcMate, g.Mates[0].Fighter);
            g.Mates[0].Fighter.HP.Should().Be(g.Mates[0].Fighter.MaxHP, "a copy fights at full HP");
        }
        finally { g.Release(); }
    }

    /// <summary>The engine takes half the opponent's gold on a PvP win; the copy has none, whatever the save holds.</summary>
    [Fact]
    public async Task NoGold_IsMintedFromAnAbsentPlayer()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "rich", save: Save("RICH", TheirTeam, gold: 10_000_000));
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            var copy = g.Enemies.Single().Fighter;
            copy.Gold.Should().Be(0);
            var hero = LeaderChar();
            hero.Gold = 0;
            copy.HP = 0;
            var engine = new CombatEngine(new TerminalEmulator(new MemoryStream(), new MemoryStream())) { PvpDeathNewsPlace = GangWar.Place };
            var news = new List<string>();
            NewsSystem.Instance.SetCatchUpBuffer(news);
            try
            {
                await (Task)typeof(CombatEngine).GetMethod("DeterminePvPOutcome", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(engine, new object[] { new CombatResult { Player = hero, Opponent = copy, Outcome = CombatOutcome.Victory } })!;
            }
            finally { NewsSystem.Instance.ClearCatchUpBuffer(); }
            hero.Gold.Should().BeLessThan(5_000_000, "half of the save's gold is not paid out");
            store.Writes.Should().BeEmpty("nothing is written for a war's fight itself");
        }
        finally { g.Release(); }
    }

    // ---------- after the war ----------

    [Fact]
    public async Task ALoginDuringTheWar_VoidsTheWrites_AndSendsOnlyAMail()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "returner");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            var copy = g.Enemies.Single().Fighter;
            var mate = Npc("Login Mate", MyTeam);
            store.Sessions.Add("returner");   // logged in while the war was fought
            await GangWarAbsent.WriteBack(store, g, War((mate, copy, copy)), LeaderChar(), Leader, MyTeam, TheirTeam);
            store.Writes.Should().ContainSingle().Which.Should().StartWith("mail:returner:")
                .And.Contain(Loc.GetIn("en", "anchor_road.mail_war_spared", MyTeam, TheirTeam));
        }
        finally { g.Release(); }
    }

    /// <summary>
    /// The writes, on a scratch database through the game's own paths: the fallen absent player gets the sleeper's
    /// death mark, a mail, a death line at Anchor Road and a PvP log row; its saved HP and gold are not touched.
    /// </summary>
    [Fact]
    public async Task AFallenAbsentPlayer_GetsTheDeathMark_Mail_News_AndLogRow()
    {
        var db = new SqlSaveBackend(_path);
        (await db.WriteGameData("fallen", Save("Fallen", TheirTeam, gold: 777, hp: 321))).Should().BeTrue();
        await db.RegisterSleepingPlayer("fallen", "inn", "[]", 0);
        var store = new GangWarAbsent.SqlStore(db, () => Array.Empty<string>());
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        var news = new List<string>();
        NewsSystem.Instance.SetCatchUpBuffer(news);
        try
        {
            var copy = g.Enemies.Single().Fighter;
            var mate = Npc("Killer Mate", MyTeam);
            copy.HP = 0;
            await GangWarAbsent.WriteBack(store, g, War((mate, copy, copy)), LeaderChar(), Leader, MyTeam, TheirTeam);
        }
        finally { NewsSystem.Instance.ClearCatchUpBuffer(); g.Release(); }

        (await db.GetSleepingPlayerInfo("fallen"))!.IsDead.Should().BeTrue("the sleeper's death mark");
        Scalar("SELECT COUNT(*) FROM messages WHERE to_player = 'Fallen' AND message_type = 'gang_war'").Should().Be(1);
        Scalar($"SELECT COUNT(*) FROM pvp_log WHERE defender = 'fallen' AND attacker = '{Leader}' AND winner = '{Leader}'").Should().Be(1);
        news.Should().Contain(s => s.Contains(Loc.Get("news.death", "Fallen", "Killer Mate", GangWar.Place)));
        Scalar("SELECT CAST(json_extract(player_data,'$.player.hp') AS INTEGER) FROM players WHERE username='fallen'").Should().Be(321);
        Scalar("SELECT CAST(json_extract(player_data,'$.player.gold') AS INTEGER) FROM players WHERE username='fallen'").Should().Be(777);
    }

    [Fact]
    public async Task AnAbsentSurvivor_GetsNoWrite_ItsHpIsNotSaved()
    {
        var db = new SqlSaveBackend(_path);
        (await db.WriteGameData("survivor", Save("Survivor", TheirTeam, gold: 555, hp: 432))).Should().BeTrue();
        await db.RegisterSleepingPlayer("survivor", "inn", "[]", 0);
        var store = new GangWarAbsent.SqlStore(db, () => Array.Empty<string>());
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            var copy = g.Enemies.Single().Fighter;
            var mate = Npc("Beaten Mate", MyTeam);
            copy.HP = 12;   // the copy ends the war hurt
            mate.HP = 0;
            await GangWarAbsent.WriteBack(store, g, War((mate, copy, mate)), LeaderChar(), Leader, MyTeam, TheirTeam);
        }
        finally { g.Release(); }

        (await db.GetSleepingPlayerInfo("survivor"))!.IsDead.Should().BeFalse();
        Scalar("SELECT COUNT(*) FROM messages WHERE to_player = 'Survivor'").Should().Be(0);
        Scalar("SELECT COUNT(*) FROM pvp_log").Should().Be(0);
        Scalar("SELECT CAST(json_extract(player_data,'$.player.hp') AS INTEGER) FROM players WHERE username='survivor'").Should().Be(432);
        Scalar("SELECT CAST(json_extract(player_data,'$.player.gold') AS INTEGER) FROM players WHERE username='survivor'").Should().Be(555);
    }

    private long Scalar(string sql)
    {
        using var c = new SqliteConnection($"Data Source={_path}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    // ---------- the target list and the empty side ----------

    [Fact]
    public void TeamsWithoutAnNpc_AreNotListedAsTargets()
    {
        var roster = new List<Character>
        {
            Npc("Listed One", "Npc Team"),
            Npc("Mixed One", "Mixed Team"),
            new Character { Name1 = "Absent", Name2 = "Absent", Team = "Players Only", Level = 50, HP = 100, MaxHP = 100, IsLoadedPlayer = true },
            new Character { Name1 = "Absent Two", Name2 = "Absent Two", Team = "Mixed Team", Level = 50, HP = 100, MaxHP = 100, IsLoadedPlayer = true },
            Npc("Mine", MyTeam),
        };
        var targets = GangWar.Targets(roster, MyTeam);
        targets.Select(t => t.TeamName).Should().BeEquivalentTo(new[] { "Npc Team", "Mixed Team" });
        targets.Single(t => t.TeamName == "Mixed Team").MemberCount.Should().Be(1, "the NPC members only");
    }

    [Fact]
    public async Task AWarWithNobodyToFight_IsRefused_NoVictoryPlunderOrTurf()
    {
        GangWar.Open(livingNpcs: 0, playerMembers: 2, playerFighters: 0, controlsTurf: true).Should().Be(GangWar.Opening.Refused,
            "every member left is a player who sits out");
        GangWar.Open(0, 2, 0, false).Should().Be(GangWar.Opening.Refused);
        GangWar.Open(0, 0, 0, false).Should().Be(GangWar.Opening.Refused);
        GangWar.Open(0, 0, 0, true).Should().Be(GangWar.Opening.Ghost, "a ghost team is still taken unopposed");
        GangWar.Open(0, 2, 1, true).Should().Be(GangWar.Opening.Fight);
        GangWar.Open(3, 0, 0, false).Should().Be(GangWar.Opening.Fight);

        // fought with nobody, the war would be a Victory at once: the refusal is what keeps it from paying
        var empty = await GangWar.Fight(LeaderChar(), new List<Character>(), new List<Character>(), new Random(1),
            _ => Task.FromResult((CombatOutcome.Victory, 1)), (_, _, _) => { });
        empty.Ending.Should().Be(GangWar.Ending.Victory);

        string body = StartGangWarBody();
        int refused = body.IndexOf("opening == GangWar.Opening.Refused");
        refused.Should().BeGreaterThan(0);
        int back = body.IndexOf("return;", refused);
        back.Should().BeLessThan(body.IndexOf("currentPlayer.TFights--"), "a refused war spends no team fight");
        back.Should().BeLessThan(body.IndexOf("GangWar.Fight("));
        back.Should().BeLessThan(body.IndexOf("anchor_road.ghost_takeover"));
    }

    // ---------- the three fixes: a failed team read, the log row's names, the war in the sleep report ----------

    /// <summary>A team list that cannot be read, on either side, refuses the war; a ghost takeover is never the result.</summary>
    [Fact]
    public async Task AFailedTeamRead_OnEitherSide_RefusesTheWar()
    {
        foreach (var failing in new[] { TheirTeam, MyTeam })
        {
            var store = new FakeStore();
            store.Member(MyTeam, "steady_mate");
            store.TeamThrows.Add(failing);
            var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
            try
            {
                g.ReadFailed.Should().BeTrue("the {0} list failed", failing);
                GangWar.Open(livingNpcs: 0, g.EnemyPlayerMembers, g.Enemies.Count, controlsTurf: true, g.ReadFailed)
                    .Should().Be(GangWar.Opening.Refused, "not a ghost takeover");
                GangWar.Open(livingNpcs: 3, g.EnemyPlayerMembers, g.Enemies.Count, controlsTurf: true, g.ReadFailed)
                    .Should().Be(GangWar.Opening.Refused, "nor a war with the team half read");
            }
            finally { g.Release(); }
        }

        var fine = new FakeStore();
        var ok = await GangWarAbsent.Gather(fine, Leader, MyTeam, TheirTeam);
        ok.ReadFailed.Should().BeFalse("an empty list read cleanly is no failure");
        GangWar.Open(0, ok.EnemyPlayerMembers, 0, true, ok.ReadFailed).Should().Be(GangWar.Opening.Ghost);
        StartGangWarBody().Should().Contain("absent.ReadFailed", "StartGangWar passes the failure to GangWar.Open");
    }

    /// <summary>On the game's backend the read that fails throws (ReadPlayerTeamMembers), so it is seen as failed.</summary>
    [Fact]
    public async Task AFailedTeamRead_OnTheDatabase_IsSeenAsFailed()
    {
        var db = new SqlSaveBackend(_path);
        (await db.WriteGameData("member", Save("Member", TheirTeam))).Should().BeTrue();
        using (var c = new SqliteConnection($"Data Source={_path}"))
        {
            c.Open();
            using var drop = c.CreateCommand();
            drop.CommandText = "DROP TABLE online_players;";
            drop.ExecuteNonQuery();
        }
        var g = await GangWarAbsent.Gather(new GangWarAbsent.SqlStore(db, () => Array.Empty<string>()), Leader, MyTeam, TheirTeam);
        try
        {
            g.ReadFailed.Should().BeTrue();
            g.Enemies.Should().BeEmpty();
        }
        finally { g.Release(); }
    }

    /// <summary>Every row names the war's leader as attacker and winner, whoever struck the blow, on either side.</summary>
    [Fact]
    public async Task TheLogRow_NamesTheLeader_AsAttackerAndWinner()
    {
        var store = new FakeStore();
        store.Member(TheirTeam, "npc_victim");
        store.Member(MyTeam, "fallen_mate");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            var victim = g.Enemies.Single().Fighter;
            var mateCopy = g.Mates.Single().Fighter;
            var npcMate = Npc("Row Mate", MyTeam);
            var npcFoe = Npc("Row Foe", TheirTeam);
            await GangWarAbsent.WriteBack(store, g, War((npcMate, victim, victim), (mateCopy, npcFoe, mateCopy)), LeaderChar(), Leader, MyTeam, TheirTeam);
            store.Writes.Where(w => w.StartsWith("log:")).Should().BeEquivalentTo(
                $"log:{Leader}:npc_victim:{Leader}", $"log:{Leader}:fallen_mate:{Leader}");
        }
        finally { g.Release(); }
    }

    /// <summary>
    /// The death mark comes with a gang war entry in the sleeper's attack log (the Inn's path), and the next login's
    /// report then words the death as the war, not as the Inn's killing; an Inn killing keeps its own lines.
    /// </summary>
    [Fact]
    public async Task AFallenSleeper_GetsAWarEntry_AndTheReportTellsTheWar()
    {
        var db = new SqlSaveBackend(_path);
        (await db.WriteGameData("sleeper", Save("Sleeper", TheirTeam))).Should().BeTrue();
        await db.RegisterSleepingPlayer("sleeper", "inn", "[]", 0);
        var store = new GangWarAbsent.SqlStore(db, () => Array.Empty<string>());
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        var news = new List<string>();
        NewsSystem.Instance.SetCatchUpBuffer(news);
        try
        {
            var copy = g.Enemies.Single().Fighter;
            await GangWarAbsent.WriteBack(store, g, War((Npc("Blow Mate", MyTeam), copy, copy)), LeaderChar(), Leader, MyTeam, TheirTeam);
        }
        finally { NewsSystem.Instance.ClearCatchUpBuffer(); g.Release(); }

        var info = (await db.GetSleepingPlayerInfo("sleeper"))!;
        info.IsDead.Should().BeTrue();
        var log = System.Text.Json.Nodes.JsonNode.Parse(info.AttackLogJson)!.AsArray().Select(n => n!).ToList();
        log.Should().ContainSingle();
        GameEngine.SleepResult(log[0]).Should().Be(GangWarAbsent.SleepResultGangWar);
        GameEngine.SleepAttackerName(log[0]).Should().Be("Leader");
        log[0]["killer"]!.GetValue<string>().Should().Be("Blow Mate");
        GameEngine.SleepDeathKeys(log).Should().Be(("engine.killed_gang_war", "engine.wake_temple_war"));

        var inn = System.Text.Json.Nodes.JsonNode.Parse("{\"attacker\":\"Thief\",\"type\":\"player\",\"result\":\"attacker_won\"}")!;
        GameEngine.SleepDeathKeys(new[] { inn }).Should().Be(("engine.killed_sleeping", "engine.wake_temple"));
        GameEngine.SleepDeathKeys(new[] { log[0], inn }).Should().Be(("engine.killed_sleeping", "engine.wake_temple"), "robbed at the Inn as well");
        foreach (var key in new[] { "engine.gang_war_fell", "engine.killed_gang_war", "engine.wake_temple_war" })
            Loc.Get(key).Should().NotBe(key);
    }

    // ---------- prisoners (GANGWARS.PAS: the jailed sit out; "all dead or in prison" loses the town) ----------

    [Fact]
    public void AJailedNpc_FightsOnNeitherSide()
    {
        var mates = new List<NPC> { Npc("Free Mate", MyTeam), Npc("Jailed Mate", MyTeam) };
        var foes = new List<NPC> { Npc("Free Foe", TheirTeam), Npc("Jailed Foe", TheirTeam) };
        mates[1].DaysInPrison = 2;
        foes[1].DaysInPrison = 5;
        var (m, e) = GangWar.Sides(mates.Concat(foes), MyTeam, TheirTeam);
        m.Should().Equal(mates[0]);
        e.Should().Equal(foes[0]);
        GangWar.FreeMembers(foes, TheirTeam).Should().Equal(foes[0]);
    }

    [Fact]
    public void StartGangWar_CountsOnlyFreeEnemyNpcs_AsLiving()
    {
        StartGangWarBody().Should().Contain("var enemyTeamMembers = GangWar.FreeMembers(allNPCs, targetTeam.TeamName);",
            "an all-jailed NPC team counts 0 living when the war opens");
    }

    [Fact]
    public async Task AJailedAbsentPlayer_SitsOut_OnEitherSide()
    {
        var store = new FakeStore();
        store.Member(MyTeam, "jailed_mate", save: Save("JAILED_MATE", MyTeam, daysInPrison: 3));
        store.Member(TheirTeam, "jailed_foe", save: Save("JAILED_FOE", TheirTeam, daysInPrison: 1));
        store.Member(TheirTeam, "free_foe");
        var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
        try
        {
            g.Mates.Should().BeEmpty();
            Keys(g.Enemies).Should().Equal("free_foe");
            GangWarAbsent.InWar("jailed_foe").Should().BeFalse();
        }
        finally { g.Release(); }
    }

    /// <summary>
    /// A turf team whose members are all dead or jailed (NPCs and players, a player dead in its sleep counting as
    /// dead) opens as a ghost and is taken unopposed. One online player member blocks it: the war is refused, and
    /// so does a member who sits out for any other reason (here asleep at home).
    /// </summary>
    [Fact]
    public async Task ATurfTeam_AllDeadOrJailed_IsAGhost_ButAnOnlinePlayerRefusesIt()
    {
        var deadNpc = Npc("Dead Holder", TheirTeam);
        deadNpc.HP = 0; deadNpc.IsDead = true;
        var jailedNpc = Npc("Jailed Holder", TheirTeam);
        jailedNpc.DaysInPrison = 4;
        var roster = new[] { deadNpc, jailedNpc };
        int freeNpcs = GangWar.FreeMembers(roster, TheirTeam).Count;
        freeNpcs.Should().Be(0);

        async Task<GangWar.Opening> OpenWith(Action<FakeStore> extra)
        {
            var store = new FakeStore();
            store.Member(TheirTeam, "jailed_holder", save: Save("JAILED_HOLDER", TheirTeam, daysInPrison: 2));
            store.Member(TheirTeam, "dead_sleeper");
            store.Sleepers["dead_sleeper"] = new SleepingPlayerInfo { Username = "dead_sleeper", SleepLocation = "inn", IsDead = true };
            extra(store);
            var g = await GangWarAbsent.Gather(store, Leader, MyTeam, TheirTeam);
            try { return GangWar.Open(freeNpcs, g.EnemyPlayerMembers, g.Enemies.Count, controlsTurf: true, g.ReadFailed); }
            finally { g.Release(); }
        }

        (await OpenWith(_ => { })).Should().Be(GangWar.Opening.Ghost, "all dead or in prison");
        (await OpenWith(s => { s.Member(TheirTeam, "online_holder"); s.Sessions.Add("online_holder"); }))
            .Should().Be(GangWar.Opening.Refused, "a member online blocks the takeover");
        (await OpenWith(s => { s.Member(TheirTeam, "home_holder"); s.Sleepers["home_holder"] = new SleepingPlayerInfo { Username = "home_holder", SleepLocation = "home" }; }))
            .Should().Be(GangWar.Opening.Refused, "a member who sits out for another reason still counts");
    }

    private static string StartGangWarBody()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "usurper-reloaded.csproj"))) dir = dir.Parent;
        string src = File.ReadAllText(Path.Combine(dir!.FullName, "Scripts", "Locations", "AnchorRoadLocation.cs"));
        int start = src.IndexOf("private async Task StartGangWar()");
        return src.Substring(start, src.IndexOf("private async Task<bool> AskGangWarSpeed()") - start);
    }
}
