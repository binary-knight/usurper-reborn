using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace UsurperRemake.Systems;

/// <summary>
/// 1.3.18: a gang war fought in battle rounds, as GANGWARS.PAS fought it. The player's side (the player and the
/// living NPC teammates) meets the enemy team's living members. Each round the player faces the first living enemy,
/// each living teammate takes the next living enemy not yet taken, and the unpaired wait for the next round. The
/// player's bout is fought live (the caller's callback, CombatEngine.PlayerVsPlayer); every other bout is fought here
/// to the death (FightToDeath). Nobody heals between rounds. The player's death or flight halts the attack once that
/// round is fought out (the teammates' bouts of the round are still fought, as in the Pascal). The war is won when every enemy is dead. No terminal here: the caller shows
/// the rounds through the callbacks and marks the deaths.
/// </summary>
public static class GangWar
{
    /// <summary>The exchanges an engine bout may last; then the fighter with the lower share of HP left loses.</summary>
    public const int ExchangeCap = 60;

    /// <summary>Where a gang war is fought: the place its death lines name, the player's kills and the others alike.</summary>
    public const string Place = "Anchor Road";

    public enum Ending { Victory, Halted }

    /// <summary>One strike of an engine bout, for the detailed view.</summary>
    public sealed record Strike(Character Striker, Character Target, long Damage);

    /// <summary>One bout of a round: who met whom, who lost, and in how many rounds (the player's) or exchanges. A
    /// fighter is an NPC or an absent player's loaded copy.</summary>
    public sealed class Bout
    {
        public Character Mine { get; init; } = null!;
        public Character Theirs { get; init; } = null!;
        public bool IsPlayers { get; init; }
        public int Rounds { get; set; }
        public Character? Loser { get; set; }
        public bool ByCap { get; set; }
        public CombatOutcome? PlayerOutcome { get; set; }
        /// <summary>The bout was fought; a pairing after the player fell in that round was not.</summary>
        public bool Fought { get; set; }
    }

    /// <summary>One battle round: its number, the bouts paired (the player's first) and the fighters left waiting.</summary>
    public sealed class Round
    {
        public int Number { get; init; }
        public List<Bout> Bouts { get; } = new();
        public List<Character> Waiting { get; } = new();
    }

    public sealed class Result
    {
        public Ending Ending { get; set; }
        public List<Round> Rounds { get; } = new();
        /// <summary>The enemies who died, in the order they fell.</summary>
        public List<Character> Defeated { get; } = new();
        /// <summary>The player's teammates who died, in the order they fell.</summary>
        public List<Character> Fallen { get; } = new();
    }

    /// <summary>
    /// A gang war death is real: WorldSimulator.MarkNPCDead at the team war permadeath chance, with the killer's name
    /// and Anchor Road. As for a fall in the player's own fight (CombatEngine), the NPC's team and its engaged flag
    /// are set aside for the call, so the player-team and conversation guards (kept for background violence) do
    /// not turn the death into a heal; atPlayersSide, as the player leads the war. A kill in the player's own bout
    /// writes no second death line (the PvP fight wrote one). A spouse of the player who dies for good is grieved,
    /// as CombatEngine grieves a fall at the player's side. With no world simulator the NPC is only marked dead.
    /// </summary>
    public static void MarkDead(NPC fallen, Character killer, bool byPlayer)
    {
        var sim = WorldSimulator.Instance;
        if (sim == null)
        {
            fallen.HP = 0;
            fallen.IsDead = true;
            return;
        }
        bool spouse = RomanceTracker.Instance?.IsPlayerMarriedTo(fallen.ID) == true;
        string team = fallen.Team;
        bool engaged = fallen.IsInConversation;
        fallen.Team = "";
        fallen.IsInConversation = false;
        bool permanent;
        try
        {
            permanent = sim.MarkNPCDead(fallen, GameConfig.PermadeathChanceTeamWar, killer.DisplayName, Place,
                atPlayersSide: true, writeDeathNews: !byPlayer);
        }
        finally
        {
            fallen.Team = team;
            fallen.IsInConversation = engaged;
        }
        if (permanent && spouse)
            GriefSystem.BeginSpouseGrief(GameEngine.Instance?.CurrentPlayer, fallen.ID, fallen.Name2 ?? fallen.Name, DeathType.Combat);
    }

    /// <summary>
    /// A death in the war: an NPC is marked dead for real (MarkDead); an absent player's loaded copy is not, as its
    /// death is written after the war from the result, through the offline loss paths.
    /// </summary>
    public static void OnDeath(Character fallen, Character killer, bool byPlayer)
    {
        if (fallen is NPC npc)
            MarkDead(npc, killer, byPlayer);
    }

    /// <summary>A team the player may challenge: its name, its living NPC members, their power, and whether it holds the town.</summary>
    public sealed record Target(string TeamName, int MemberCount, int TotalPower, bool ControlsTurf);

    /// <summary>
    /// The teams the player may challenge, the strongest first: every other team with a living NPC member, and (v0.57.9,
    /// as GANGWARS.PAS's EasyTownTakeover) a team that holds the town with no living NPC at all, as a "ghost" with 0
    /// members, so the turf is still reachable. 1.3.18: only teams with an NPC member are targets; a team of players
    /// alone cannot be seen holding the town (turf is read from NPCs) and is not listed, whatever else is passed.
    /// </summary>
    public static List<Target> Targets(IEnumerable<Character> roster, string myTeam)
    {
        bool IsNpc(Character c) => c is NPC;
        bool Down(Character c) => c is NPC n && n.IsDead;
        var others = roster.Where(c => IsNpc(c) && !string.IsNullOrEmpty(c.Team) && c.Team != myTeam).ToList();
        var teams = others
            .Where(c => c.IsAlive && !Down(c))
            .GroupBy(c => c.Team)
            .Select(g => new Target(g.Key, g.Count(), g.Sum(m => m.Level + (int)m.Strength + (int)m.Defence), g.Any(m => m.CTurf)))
            .ToList();
        var ghosts = others
            .Where(c => c.CTurf)
            .GroupBy(c => c.Team)
            .Where(g => !teams.Any(t => t.TeamName == g.Key))
            .Select(g => new Target(g.Key, 0, 0, true));
        return teams.Concat(ghosts).OrderByDescending(t => t.TotalPower).ToList();
    }

    /// <summary>1.3.19: the Members column: the living NPC members and every player member; NPCs alone when the players could not be counted.</summary>
    public static int MembersShown(Target team, int? players) => team.MemberCount + (players ?? 0);

    /// <summary>
    /// 1.3.19: the war's end, put on the live NPCs. The war fights the NPCs it found at its start; another player's
    /// login meanwhile restores the roster from the stored copy, as new objects, which know nothing of the war. So
    /// each NPC fighter is looked up by its ID, and only where the live one is another object its end is copied (no
    /// second death line, permadeath roll or grief): the dead are dead, the others have the HP the war left them. One
    /// that left the team, left the roster or died in another way meanwhile is left alone. townWon: every live member of the rival team, the
    /// dead too, loses the town flag and every one of the player's team gets it (v0.57.10: a dead member comes back
    /// later and would bring the old flag along). Returns the roster's generation it was done on.
    /// </summary>
    internal static long Settle(IEnumerable<Character> fighters, string myTeam, string rivalTeam, bool townWon)
    {
        lock (OnlineStateManager.RosterLock)
        {
            var roster = NPCSpawnSystem.Instance.ActiveNPCs;
            foreach (var fought in fighters.OfType<NPC>())
            {
                var live = roster.FirstOrDefault(n => n.ID == fought.ID);
                if (live == null || ReferenceEquals(live, fought) || live.Team != fought.Team) continue;
                if (fought.IsDead)
                {
                    live.HP = 0;
                    live.IsDead = true;
                    live.IsPermaDead = fought.IsPermaDead;
                    live.DeathDate = fought.DeathDate;
                    live.PregnancyDueDate = null;
                    live.PregnancyFatherName = null;
                }
                else if (!live.IsDead)
                    live.HP = Math.Min(fought.HP, live.MaxHP);
            }
            if (townWon)
            {
                foreach (var npc in roster.Where(n => n.Team == rivalTeam)) npc.CTurf = false;
                foreach (var npc in roster.Where(n => n.Team == myTeam)) npc.CTurf = true;
            }
            return OnlineStateManager.RosterGeneration;
        }
    }

    /// <summary>How a chosen war opens: fought, a ghost team taken unopposed, or refused with nobody to fight.</summary>
    public enum Opening { Fight, Ghost, Refused }

    /// <summary>
    /// 1.3.18: the war is fought when a free enemy NPC (alive, out of prison) or an absent enemy player who may fight
    /// stands. With neither, a team that holds the town and has no player member who counts (a jailed player, or one
    /// dead in its sleep, does not; GangWarAbsent) is a ghost: all dead or in prison, as GANGWARS.PAS took it without
    /// bloodshed, and it is taken unopposed; any other
    /// is refused (no Victory, no plunder, no turf), as when every member left is a player who sits out. A team's
    /// member list that could not be read (either side) refuses the war too: the reads fail closed.
    /// </summary>
    public static Opening Open(int livingNpcs, int playerMembers, int playerFighters, bool controlsTurf, bool readFailed = false)
    {
        if (readFailed) return Opening.Refused;
        if (livingNpcs > 0 || playerFighters > 0) return Opening.Fight;
        if (playerMembers == 0 && controlsTurf) return Opening.Ghost;
        return Opening.Refused;
    }

    /// <summary>
    /// 1.3.18: an NPC who can fight for its team: alive and out of prison (GANGWARS.PAS left out the jailed,
    /// location = offloc_prison, when it gathered the fighters).
    /// </summary>
    public static bool Free(NPC n) => n.IsAlive && !n.IsDead && n.DaysInPrison == 0;

    /// <summary>The team's NPCs who can fight (Free), the weakest first: all dead or jailed is none.</summary>
    public static List<NPC> FreeMembers(IEnumerable<NPC> roster, string team) =>
        roster.Where(n => n.Team == team && Free(n)).OrderBy(n => n.Level).ToList();

    /// <summary>
    /// The two sides from the roster (NPCs only, never another player's character): up to the cap less one (the
    /// player is the first of the side) living NPC teammates, the strongest first, and up to the cap of the rival
    /// team's living members, the weakest first. 1.3.18: a jailed NPC fights on neither side.
    /// </summary>
    public static (List<NPC> Mates, List<NPC> Enemies) Sides(IEnumerable<NPC> roster, string myTeam, string theirTeam)
    {
        var all = roster.Where(n => !string.IsNullOrEmpty(n.Team) && n.IsAlive && !n.IsDead && n.DaysInPrison == 0).ToList();
        var mates = all.Where(n => n.Team == myTeam).OrderByDescending(n => n.Level).Take(GameConfig.MaxTeamMembers - 1).ToList();
        var enemies = all.Where(n => n.Team == theirTeam).OrderBy(n => n.Level).Take(GameConfig.MaxTeamMembers).ToList();
        return (mates, enemies);
    }

    /// <summary>The (F)ast or (D)etailed answer: Enter or F is fast (true), D is detailed (false), anything else null.</summary>
    public static bool? ParseFast(string? input)
    {
        string s = (input ?? "").Trim();
        if (s.Length == 0 || s.Equals("F", StringComparison.OrdinalIgnoreCase)) return true;
        if (s.Equals("D", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }

    /// <summary>
    /// The pairings of a round, of the living only: the player meets the first living enemy, then each living
    /// teammate in turn the next living enemy not yet taken. Everyone left over waits. The player's bout is first.
    /// fallen holds the NPCs this war has killed: they stay out though the world sim brings them back meanwhile.
    /// </summary>
    public static Round Pair(int number, Character player, IReadOnlyList<Character> mates, IReadOnlyList<Character> enemies, ISet<Character>? fallen = null)
    {
        bool Stands(Character n) => n.HP > 0 && (fallen == null || !fallen.Contains(n));
        var round = new Round { Number = number };
        var free = enemies.Where(Stands).ToList();
        if (player.HP > 0 && free.Count > 0)
        {
            round.Bouts.Add(new Bout { Mine = player, Theirs = free[0], IsPlayers = true });
            free.RemoveAt(0);
        }
        foreach (var mate in mates.Where(Stands))
        {
            if (free.Count == 0) { round.Waiting.Add(mate); continue; }
            round.Bouts.Add(new Bout { Mine = mate, Theirs = free[0] });
            free.RemoveAt(0);
        }
        round.Waiting.AddRange(free);
        return round;
    }

    /// <summary>
    /// An engine bout to the death, on the world sim's NPC fight formula (WorldSimulator.ExecuteAttack): a strike
    /// does the more of the striker's level x 3 and Strength + weapon power - the target's Defence, plus 1 to a third
    /// of the weapon power; the first fighter strikes first and the two take turns. After ExchangeCap exchanges the
    /// fighter with the lower share of HP left loses (a tie by the draw) and is set to 0 HP, so a bout always ends
    /// with exactly one loser. Returns the loser, the exchanges fought and whether the cap decided it.
    /// </summary>
    public static (Character Loser, int Exchanges, bool ByCap) FightToDeath(Character first, Character second, Random rng, Action<Strike>? onStrike = null)
    {
        int exchanges = 0;
        while (first.HP > 0 && second.HP > 0 && exchanges < ExchangeCap)
        {
            exchanges++;
            Hit(first, second, rng, onStrike);
            if (second.HP <= 0) break;
            Hit(second, first, rng, onStrike);
        }
        if (second.HP <= 0) return (second, exchanges, false);
        if (first.HP <= 0) return (first, exchanges, false);

        double shareFirst = first.MaxHP > 0 ? (double)first.HP / first.MaxHP : 0;
        double shareSecond = second.MaxHP > 0 ? (double)second.HP / second.MaxHP : 0;
        var loser = shareFirst < shareSecond ? first
            : shareSecond < shareFirst ? second
            : rng.Next(2) == 0 ? first : second;
        loser.HP = 0;
        return (loser, exchanges, true);
    }

    private static void Hit(Character striker, Character target, Random rng, Action<Strike>? onStrike)
    {
        long damage = Math.Max((long)striker.Level * 3, striker.Strength + striker.WeapPow - target.Defence);
        damage += rng.Next(1, (int)Math.Min(int.MaxValue, Math.Max(2, striker.WeapPow / 3)));
        target.HP = Math.Max(0, target.HP - damage);
        onStrike?.Invoke(new Strike(striker, target, damage));
    }

    /// <summary>
    /// Fights the war. The other fighters (both sides, not the player; NPCs and absent players' copies) start at full
    /// HP. playerBout fights the player's bout live and gives its outcome and rounds; onDeath is told of each fallen
    /// fighter (the fallen, its killer, true when the player killed it; OnDeath marks an NPC); onPaired and onRoundEnd show a round before and after its bouts; onStrike shows each strike
    /// of the engine bouts (the detailed view). A non-Victory outcome of the player's bout, or a Victory that left
    /// the enemy standing, halts the attack.
    /// </summary>
    public static async Task<Result> Fight(Character player, IReadOnlyList<Character> mates, IReadOnlyList<Character> enemies, Random rng,
        Func<Character, Task<(CombatOutcome Outcome, int Rounds)>> playerBout,
        Action<Character, Character, bool> onDeath,
        Func<Round, Task>? onPaired = null,
        Func<Round, Task>? onRoundEnd = null,
        Action<Strike>? onStrike = null)
    {
        foreach (var fighter in mates.Concat(enemies)) fighter.HP = fighter.MaxHP;

        var result = new Result();
        // the fallen of this war, kept here: a fallen NPC the world sim brings back while a round's results wait for
        // a key is neither paired nor killed (nor paid for) again
        var fallen = new HashSet<Character>(ReferenceEqualityComparer.Instance);
        for (int number = 1; ; number++)
        {
            if (enemies.All(e => fallen.Contains(e) || e.HP <= 0)) { result.Ending = Ending.Victory; return result; }
            var round = Pair(number, player, mates, enemies, fallen);
            // the player stands in every round fought; with no player's bout the attack has no leader
            if (!round.Bouts.Any(b => b.IsPlayers)) { result.Ending = Ending.Halted; return result; }
            result.Rounds.Add(round);
            if (onPaired != null) await onPaired(round);

            bool halted = false;
            foreach (var bout in round.Bouts)
            {
                if (bout.IsPlayers)
                {
                    var (outcome, rounds) = await playerBout(bout.Theirs);
                    bout.Fought = true;
                    bout.PlayerOutcome = outcome;
                    bout.Rounds = rounds;
                    if (outcome == CombatOutcome.Victory && bout.Theirs.HP <= 0)
                    {
                        bout.Loser = bout.Theirs;
                        fallen.Add(bout.Theirs);
                        result.Defeated.Add(bout.Theirs);
                        onDeath(bout.Theirs, player, true);
                    }
                    else
                    {
                        // as GANGWARS.PAS: the round is fought out, then the leader's fall halts the attack
                        if (player.HP <= 0) bout.Loser = player;
                        halted = true;
                    }
                    continue;
                }

                var (loser, exchanges, byCap) = FightToDeath(bout.Mine, bout.Theirs, rng, onStrike);
                bout.Fought = true;
                bout.Loser = loser;
                bout.Rounds = exchanges;
                bout.ByCap = byCap;
                var dead = loser;
                var killer = ReferenceEquals(loser, bout.Mine) ? (Character)bout.Theirs : bout.Mine;
                fallen.Add(dead);
                (ReferenceEquals(loser, bout.Mine) ? result.Fallen : result.Defeated).Add(dead);
                onDeath(dead, killer, false);
            }

            if (onRoundEnd != null) await onRoundEnd(round);
            if (halted) { result.Ending = Ending.Halted; return result; }
        }
    }
}
