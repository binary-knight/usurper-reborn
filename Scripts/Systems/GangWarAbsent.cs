using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace UsurperRemake.Systems;

/// <summary>
/// 1.3.18: absent players as engine fighters in the gang war, as GANGWARS.PAS let a gang's offline members fight.
/// The offline members of both teams (the war's leader's own team and the target) are gathered before round 1; each
/// one fights as a loaded copy of its save (PlayerCharacterLoader, full HP, Gold zeroed so the engine takes none).
/// A member sits out when online (heartbeat or session), when it is the leader or one of the leader's characters,
/// sleeping at home or resting in the Safe House, shielded by a PvP loss, already dead in its sleep, already in
/// another war, or when its save cannot be read. After the war, each absent player who fell gets the offline loss:
/// the PvP log row, the sleeper's death mark and war entry, a mail and a news line; one who came online meanwhile gets the mail
/// only. Nothing else is written to an absent player: no HP, no save, no gold.
/// </summary>
public static class GangWarAbsent
{
    /// <summary>One absent player in the war: the save key, the name shown and the loaded copy that fights.</summary>
    public sealed class Absentee
    {
        public string Username { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public Character Fighter { get; init; } = null!;
        /// <summary>On the war leader's side (a teammate of the leader), else on the target's.</summary>
        public bool LeadersSide { get; init; }
    }

    /// <summary>The reads and the writes the war uses, so the rules can be tested without a server.</summary>
    public interface IStore
    {
        Task<List<PlayerSummary>> TeamMembers(string team);
        Task<bool> HeartbeatOnline(string key);
        IReadOnlyCollection<string> SessionNames();
        Task<SleepingPlayerInfo?> SleeperInfo(string key);
        bool IsShielded(string key);
        Task<SaveGameData?> Read(string key);
        Task LogPvP(string attacker, string defender, int attackerLevel, int defenderLevel, string winner, long attackerHp, int rounds);
        Task MarkSleeperDead(string key);
        Task AppendSleepLog(string key, string jsonEntry);
        Task Mail(string from, string key, Func<string, string> textIn);
        void DeathNews(string fallen, string killer);
    }

    /// <summary>The store on the game's own backend and paths: the existing reads, and the offline loss writes.</summary>
    public sealed class SqlStore : IStore
    {
        private readonly SqlSaveBackend backend;
        private readonly Func<IReadOnlyCollection<string>> sessions;

        public SqlStore(SqlSaveBackend backend, Func<IReadOnlyCollection<string>>? sessions = null)
        {
            this.backend = backend;
            this.sessions = sessions ?? (() => (IReadOnlyCollection<string>?)UsurperRemake.Server.MudServer.Instance?.GetOnlinePlayerNames() ?? Array.Empty<string>());
        }

        // the throwing read: a failure must refuse the war, not read as a team with no players (a ghost takeover)
        public Task<List<PlayerSummary>> TeamMembers(string team) => backend.ReadPlayerTeamMembers(team);
        public Task<bool> HeartbeatOnline(string key) => backend.IsPlayerOnline(key);
        public IReadOnlyCollection<string> SessionNames() => sessions();
        public Task<SleepingPlayerInfo?> SleeperInfo(string key) => backend.GetSleepingPlayerInfo(key);
        public bool IsShielded(string key) => backend.IsDefenderShielded(key);
        public Task<SaveGameData?> Read(string key) => backend.ReadGameData(key);
        public Task LogPvP(string attacker, string defender, int attackerLevel, int defenderLevel, string winner, long attackerHp, int rounds) =>
            backend.LogPvPCombat(attacker, defender, attackerLevel, defenderLevel, winner, 0, 0, attackerHp, rounds);
        public Task MarkSleeperDead(string key) => backend.MarkSleepingPlayerDead(key);
        public Task AppendSleepLog(string key, string jsonEntry) => backend.AppendSleepAttackLog(key, jsonEntry);
        public Task Mail(string from, string key, Func<string, string> textIn) => backend.SendMessageToKeyLocalized(from, key, "gang_war", textIn);
        public void DeathNews(string fallen, string killer) => NewsSystem.Instance?.WriteDeathNews(fallen, killer, GangWar.Place);
    }

    /// <summary>The absent players gathered for one war, and the keys it holds until Release.</summary>
    public sealed class Gathered
    {
        public List<Absentee> Mates { get; } = new();
        public List<Absentee> Enemies { get; } = new();
        /// <summary>
        /// The target team's player members who count against a ghost takeover: every member but those jailed or
        /// dead in their sleep (GANGWARS.PAS: "all dead or in prison"). One who sits out for any other reason (online,
        /// at home, in the Safe House, shielded, in another war, an unreadable save) still counts.
        /// </summary>
        public int EnemyPlayerMembers { get; set; }
        /// <summary>A team's member list could not be read, on either side: the war is refused (fail closed).</summary>
        public bool ReadFailed { get; set; }
        internal HashSet<string> Held { get; } = new(StringComparer.OrdinalIgnoreCase);

        public static Gathered None() => new();

        /// <summary>Lets go of every player this war holds, so another war may take them. Called in a finally.</summary>
        public void Release()
        {
            lock (InWarLock)
            {
                foreach (var key in Held) InWarKeys.Remove(key);
            }
            Held.Clear();
        }

        /// <summary>Lets go of the absentees not in the sides chosen (the cap left them out).</summary>
        public void Keep(IEnumerable<Character> mates, IEnumerable<Character> enemies)
        {
            var chosen = new HashSet<Character>(mates.Concat(enemies), ReferenceEqualityComparer.Instance);
            foreach (var list in new[] { Mates, Enemies })
            {
                foreach (var gone in list.Where(a => !chosen.Contains(a.Fighter)).ToList())
                {
                    list.Remove(gone);
                    lock (InWarLock) InWarKeys.Remove(gone.Username);
                    Held.Remove(gone.Username);
                }
            }
        }

        public Absentee? Of(Character fighter) =>
            Mates.Concat(Enemies).FirstOrDefault(a => ReferenceEquals(a.Fighter, fighter));
    }

    // The players in a war now, across every session of this server (an in-memory set, held for the war's length).
    private static readonly object InWarLock = new();
    private static readonly HashSet<string> InWarKeys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True while a war holds the player.</summary>
    public static bool InWar(string key)
    {
        lock (InWarLock) return InWarKeys.Contains(key);
    }

    private static bool TryHold(string key)
    {
        lock (InWarLock) return InWarKeys.Add(key);
    }

    private static void Free(string key)
    {
        lock (InWarLock) InWarKeys.Remove(key);
    }

    /// <summary>The account a save key belongs to: an alt's key less its suffix, lower case.</summary>
    private static string Account(string key) => SqlSaveBackend.GetAccountUsername(key).ToLowerInvariant();

    /// <summary>
    /// Online by the session list or the heartbeat, for the character's own key or its account (a session is kept
    /// under the account name, so an account playing its alt counts for both).
    /// </summary>
    public static async Task<bool> IsOnline(IStore store, string key, bool summaryOnline = false)
    {
        if (summaryOnline) return true;
        var sessions = new HashSet<string>(store.SessionNames(), StringComparer.OrdinalIgnoreCase);
        if (sessions.Contains(key) || sessions.Contains(Account(key))) return true;
        try
        {
            if (await store.HeartbeatOnline(key)) return true;
            if (!string.Equals(Account(key), key, StringComparison.OrdinalIgnoreCase) && await store.HeartbeatOnline(Account(key))) return true;
        }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogError("GANGWAR", $"Heartbeat read failed for {key}, taken as online: {ex.Message}");
            return true;
        }
        return false;
    }

    /// <summary>
    /// Gathers the absent players of both teams, every read before round 1. leaderKey is the war leader's save key.
    /// A player who may fight is held (InWar) until Release; one who may not is left out, and a failed read leaves
    /// that player out.
    /// </summary>
    public static async Task<Gathered> Gather(IStore store, string leaderKey, string myTeam, string theirTeam)
    {
        var gathered = new Gathered();
        foreach (var (team, leadersSide) in new[] { (myTeam, true), (theirTeam, false) })
        {
            if (string.IsNullOrEmpty(team)) continue;
            List<PlayerSummary>? members;
            try { members = await store.TeamMembers(team); }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("GANGWAR", $"Team members read failed for {team}, the war is refused: {ex.Message}");
                members = null;
            }
            if (members == null)
            {
                gathered.ReadFailed = true;
                continue;
            }
            foreach (var member in members)
            {
                var (absentee, counts) = await Take(store, member, leaderKey, leadersSide);
                if (!leadersSide && counts) gathered.EnemyPlayerMembers++;
                if (absentee == null) continue;
                gathered.Held.Add(absentee.Username);
                (leadersSide ? gathered.Mates : gathered.Enemies).Add(absentee);
            }
        }
        return gathered;
    }

    /// <summary>
    /// One member: the fighter, or null when it sits out; and whether it counts as a member against a ghost
    /// takeover (not when jailed or dead in its sleep; online and every other reason to sit out still count).
    /// </summary>
    private static async Task<(Absentee? Who, bool Counts)> Take(IStore store, PlayerSummary member, string leaderKey, bool leadersSide)
    {
        string key = (member.Username ?? "").ToLowerInvariant();
        if (key.Length == 0) return (null, true);
        // the leader and the leader's own characters (main and alt) never fight as absent players
        if (Account(key) == Account(leaderKey)) return (null, true);
        // online blocks a takeover, jailed or not (GANGWARS.PAS: nobody online)
        if (await IsOnline(store, key, member.IsOnline)) return (null, true);
        bool shielded, atHome;
        try
        {
            shielded = store.IsShielded(key);
            var sleeper = await store.SleeperInfo(key);
            // already killed in its sleep and not yet back: as good as dead, it neither fights nor counts
            if (sleeper != null && sleeper.IsDead) return (null, false);
            atHome = sleeper != null && sleeper.SleepLocation == "home";   // the Reinforced Door
        }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogError("GANGWAR", $"Exemption read failed for {key}, sits out: {ex.Message}");
            return (null, true);
        }

        SaveGameData? save;
        try { save = await store.Read(key); }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogError("GANGWAR", $"Save read failed for {key}, sits out: {ex.Message}");
            return (null, true);
        }
        if (save?.Player == null) return (null, true);
        // in prison, by the days left now and not the days saved: neither fights nor counts
        if (PrisonSentence.DaysLeft(save.Player, DateTime.UtcNow, key, member.DisplayName) > 0) return (null, false);
        if (shielded || atHome || save.Player.SafeHouseResting) return (null, true);

        if (!TryHold(key)) return (null, true);   // already in another war
        try
        {
            var fighter = PlayerCharacterLoader.CreateFromSaveData(save.Player, member.DisplayName, story: save.StorySystems);
            fighter.Gold = 0;   // as the Arena: the engine takes no gold from an absent player
            return (new Absentee { Username = key, DisplayName = member.DisplayName, Fighter = fighter, LeadersSide = leadersSide }, true);
        }
        catch (Exception ex)
        {
            Free(key);
            DebugLogger.Instance.LogError("GANGWAR", $"Save load failed for {key}, sits out: {ex.Message}");
            return (null, true);
        }
    }

    /// <summary>
    /// A side of the war: the NPCs and the absent players together, up to the cap, the strongest first for the
    /// leader's side and the weakest first for the target's (as GangWar.Sides orders the NPCs).
    /// </summary>
    public static List<Character> Side(IEnumerable<NPC> npcs, IEnumerable<Absentee> absent, int cap, bool strongestFirst)
    {
        var all = npcs.Cast<Character>().Concat(absent.Select(a => a.Fighter));
        var ordered = strongestFirst ? all.OrderByDescending(c => c.Level) : all.OrderBy(c => c.Level);
        return ordered.Take(cap).ToList();
    }

    /// <summary>
    /// After the war, for each absent player who fell: online again (session or heartbeat) means a mail and no other
    /// write; else the PvP log row, the sleeper's death mark, a mail and a death line in the news (the leader's own
    /// kill has its line from the PvP fight). The war's leader is the row's attacker and winner. The death mark comes
    /// with a gang war entry in the sleeper's attack log, so the next login's sleep report tells of the war. A write
    /// that fails is logged and the rest go on; an absent survivor gets nothing.
    /// </summary>
    public static async Task WriteBack(IStore store, Gathered gathered, GangWar.Result war, Character leader, string leaderKey,
        string leadersTeam, string targetTeam)
    {
        foreach (var bout in war.Rounds.SelectMany(r => r.Bouts).Where(b => b.Fought && b.Loser != null))
        {
            var fallen = gathered.Of(bout.Loser!);
            if (fallen == null) continue;
            var killer = ReferenceEquals(bout.Loser, bout.Mine) ? bout.Theirs : bout.Mine;
            string killerName = killer.DisplayName;
            string leaderName = leader.DisplayName;

            bool online;
            try { online = await IsOnline(store, fallen.Username); }
            catch { online = true; }
            if (online)
            {
                DebugLogger.Instance.LogInfo("GANGWAR", $"{fallen.Username} came online during the war; mail only");
                await Try($"spared mail to {fallen.Username}", () => store.Mail(GangWar.Place, fallen.Username,
                    lang => Loc.GetIn(lang, "anchor_road.mail_war_spared", leadersTeam, targetTeam)));
                continue;
            }

            // the row names the war's leader as attacker and winner whoever struck the blow (his Arena attack and
            // win, by the owner's choice); it shields the fallen as any PvP loss does
            await Try($"PvP log row for {fallen.Username}", () => store.LogPvP(leaderKey, fallen.Username, leader.Level,
                fallen.Fighter.Level, leaderKey, Math.Max(0, leader.HP), bout.Rounds));
            await Try($"death mark for {fallen.Username}", () => store.MarkSleeperDead(fallen.Username));
            await Try($"sleep report entry for {fallen.Username}", () => store.AppendSleepLog(fallen.Username, SleepLogEntry(leaderName, killerName)));
            string key = fallen.LeadersSide ? "anchor_road.mail_war_fell_attacking" : "anchor_road.mail_war_fell_defending";
            string otherTeam = fallen.LeadersSide ? targetTeam : leadersTeam;
            await Try($"mail to {fallen.Username}", () => store.Mail(killerName, fallen.Username,
                lang => Loc.GetIn(lang, key, leaderName, otherTeam, killerName)));
            if (!bout.IsPlayers)
                await Try($"news for {fallen.Username}", () => { store.DeathNews(fallen.DisplayName, killerName); return Task.CompletedTask; });
        }
    }

    /// <summary>The sleeper's attack log entry for a death in the war: the war's leader and the one who struck the blow.</summary>
    public static string SleepLogEntry(string leaderName, string killerName) =>
        System.Text.Json.JsonSerializer.Serialize(new { attacker = leaderName, killer = killerName, type = "gang_war", result = SleepResultGangWar });

    /// <summary>The attack log result of a death in the war; the sleep report words it as the war.</summary>
    public const string SleepResultGangWar = "gang_war_killed";

    private static async Task Try(string what, Func<Task> write)
    {
        try { await write(); }
        catch (Exception ex) { DebugLogger.Instance.LogError("GANGWAR", $"Write failed ({what}), the others go on: {ex.Message}"); }
    }
}
