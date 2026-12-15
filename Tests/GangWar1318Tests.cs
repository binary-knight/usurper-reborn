using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: the gang war in battle rounds (GangWar, after GANGWARS.PAS). Pairing and waiting, engine bouts to the
/// death, no healing between rounds, the player's fall or flight halting the attack once the round is fought out, the war going on with the
/// teammates dead and the player standing, victory when every enemy is dead, the deaths marked for real, the sides
/// up to the cap, and the (F)ast or (D)etailed answer. Full wars are driven with a seeded random and a scripted
/// player's bout; no terminal.
/// </summary>
[Collection("SharedGameSingletons")]
public class GangWar1318Tests
{
    private static NPC Npc(string name, string team, int level = 10, long hp = 200, long str = 20)
        => new()
        {
            ID = "gw1318_" + name.ToLowerInvariant().Replace(' ', '_'), Name1 = name, Name2 = name, Team = team, Level = level,
            HP = hp, MaxHP = hp, BaseMaxHP = hp, Strength = str, BaseStrength = str, Defence = 5, BaseDefence = 5, WeapPow = 10,
            CurrentLocation = "Anchor Road",
        };

    private static Character Hero(long hp = 500) => new()
    {
        Name1 = "War Hero", Name2 = "War Hero", Team = "Hero Gang", Level = 20, HP = hp, MaxHP = hp, Strength = 50, WeapPow = 20,
    };

    private static List<NPC> Gang(string team, int count, int level = 10, long hp = 200, long str = 20)
        => Enumerable.Range(1, count).Select(i => Npc($"{team} {i}", team, level + i, hp, str)).ToList();

    /// <summary>The player's bout: the player wins at once.</summary>
    private static Task<(CombatOutcome, int)> PlayerWins(Character enemy)
    {
        enemy.HP = 0;
        return Task.FromResult((CombatOutcome.Victory, 3));
    }

    private static Action<Character, Character, bool> Record(List<(Character, Character, bool)> deaths) => (n, k, p) => deaths.Add((n, k, p));

    // ---------- pairing ----------

    [Fact]
    public void ThePlayerMeetsTheFirstEnemy_EachMateTheNext_AndTheUnpairedWait()
    {
        var hero = Hero();
        var mates = Gang("Hero Gang", 2);
        var enemies = Gang("Foes", 4);
        var round = GangWar.Pair(1, hero, mates, enemies);
        round.Bouts.Select(b => (b.Mine, (Character)b.Theirs)).Should().Equal(
            (hero, enemies[0]), (mates[0], enemies[1]), (mates[1], enemies[2]));
        round.Bouts[0].IsPlayers.Should().BeTrue();
        round.Waiting.Should().Equal(enemies[3]);

        var many = Gang("Hero Gang", 3);
        var two = Gang("Foes", 2);
        var short_ = GangWar.Pair(1, hero, many, two);
        short_.Bouts.Should().HaveCount(2);
        short_.Waiting.Should().Equal(many[1], many[2]);
    }

    [Fact]
    public void Pairing_SkipsTheDead()
    {
        var hero = Hero();
        var mates = Gang("Hero Gang", 2);
        var enemies = Gang("Foes", 3);
        enemies[0].HP = 0;
        mates[0].HP = 0;
        var round = GangWar.Pair(2, hero, mates, enemies);
        round.Bouts.Select(b => (b.Mine, (Character)b.Theirs)).Should().Equal((hero, enemies[1]), (mates[1], enemies[2]));
        round.Waiting.Should().BeEmpty();
    }

    // ---------- engine bouts ----------

    [Fact]
    public void AnEngineBout_EndsWithExactlyOneLoser_AtZeroHp()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var rng = new Random(seed);
            var a = Npc("A", "x", rng.Next(1, 60), rng.Next(50, 2000), rng.Next(0, 300));
            var b = Npc("B", "y", rng.Next(1, 60), rng.Next(50, 2000), rng.Next(0, 300));
            var (loser, exchanges, _) = GangWar.FightToDeath(a, b, rng);
            loser.HP.Should().Be(0);
            var winner = ReferenceEquals(loser, a) ? b : a;
            winner.HP.Should().BeGreaterThan(0, "one loser, one survivor (seed {0})", seed);
            exchanges.Should().BeInRange(1, GangWar.ExchangeCap);
        }
    }

    [Fact]
    public void AtTheExchangeCap_TheLowerShareOfHpLoses()
    {
        var tough = Npc("Tough", "x", level: 1, hp: 2_000_000_000, str: 0);
        var tougher = Npc("Tougher", "y", level: 1, hp: 4_000_000_000, str: 0);
        tough.WeapPow = 0; tougher.WeapPow = 0;
        var (loser, exchanges, byCap) = GangWar.FightToDeath(tough, tougher, new Random(1));
        byCap.Should().BeTrue();
        exchanges.Should().Be(GangWar.ExchangeCap);
        loser.Should().BeSameAs(tough, "the same damage is a larger share of the smaller HP");
        loser.HP.Should().Be(0);
        tougher.HP.Should().BeGreaterThan(0);
    }

    [Fact]
    public void AnEngineBout_UsesTheWorldSimFormula_WithTheLevelFloor()
    {
        var weak = Npc("Weak", "x", level: 30, hp: 10_000, str: 0);
        weak.WeapPow = 0;
        var target = Npc("Target", "y", level: 1, hp: 10_000, str: 0);
        target.Defence = 1000;
        var strikes = new List<GangWar.Strike>();
        GangWar.FightToDeath(weak, target, new Random(2), strikes.Add);
        var first = strikes.First(s => ReferenceEquals(s.Striker, weak));
        first.Damage.Should().Be(30 * 3 + 1, "Level x 3 when Strength + weapon - Defence is less, plus 1 to a third of no weapon");
    }

    [Fact]
    public void ABoutWithinReach_IsFoughtToTheDeath_NotDecidedByTheCap()
    {
        var a = Npc("Reach A", "x", level: 10, hp: 500, str: 50);
        var b = Npc("Reach B", "y", level: 10, hp: 500, str: 40);
        var (loser, exchanges, byCap) = GangWar.FightToDeath(a, b, new Random(11));
        byCap.Should().BeFalse("blows end a bout of this size well inside the cap");
        exchanges.Should().BeGreaterThan(1);
        loser.HP.Should().Be(0);
    }

    // ---------- whole wars ----------

    [Fact]
    public async Task AFallenEnemy_TheWorldSimBringsBack_IsNotFoughtOrPaidForAgain()
    {
        var hero = Hero();
        var enemies = Gang("Foes", 3);
        var result = await GangWar.Fight(hero, new List<Character>(), enemies, new Random(12), PlayerWins, (_, _, _) => { },
            onRoundEnd: r =>
            {
                // the respawn timer runs out while the first round's results wait for a key
                if (r.Number == 1) { enemies[0].HP = enemies[0].MaxHP; enemies[0].IsDead = false; }
                return Task.CompletedTask;
            });
        result.Ending.Should().Be(GangWar.Ending.Victory);
        result.Defeated.Should().OnlyHaveUniqueItems().And.HaveCount(3);
        result.Rounds.Should().HaveCount(3);
    }

    [Fact]
    public async Task NpcFighters_StartAtFullHp_ThePlayerDoesNot()
    {
        var hero = Hero(hp: 500);
        hero.HP = 123;
        var mates = Gang("Hero Gang", 1);
        var enemies = Gang("Foes", 2);
        mates[0].HP = 1; enemies[1].HP = 7;
        long mateAtStart = -1, enemyAtStart = -1;
        await GangWar.Fight(hero, mates, enemies, new Random(3), PlayerWins, (_, _, _) => { },
            onPaired: r => { if (r.Number == 1) { mateAtStart = mates[0].HP; enemyAtStart = enemies[1].HP; } return Task.CompletedTask; });
        mateAtStart.Should().Be(mates[0].MaxHP);
        enemyAtStart.Should().Be(enemies[1].MaxHP);
        hero.HP.Should().Be(123, "the player fights with the HP the player has");
    }

    [Fact]
    public async Task NobodyHeals_BetweenRounds()
    {
        var hero = Hero();
        var mates = new List<NPC> { Npc("Brute", "Hero Gang", level: 40, hp: 5000, str: 200) };
        var enemies = Gang("Foes", 4, level: 5, hp: 1500, str: 60);
        var afterRound = new Dictionary<int, long>();
        var atPairing = new Dictionary<int, long>();
        var result = await GangWar.Fight(hero, mates, enemies, new Random(4), PlayerWins, (_, _, _) => { },
            onPaired: r => { atPairing[r.Number] = mates[0].HP; return Task.CompletedTask; },
            onRoundEnd: r => { afterRound[r.Number] = mates[0].HP; return Task.CompletedTask; });
        result.Ending.Should().Be(GangWar.Ending.Victory);
        afterRound[1].Should().BeLessThan(mates[0].MaxHP, "the brute took damage in round 1");
        atPairing[2].Should().Be(afterRound[1], "and starts round 2, its second bout, with it");
        result.Rounds[1].Bouts.Should().Contain(b => ReferenceEquals(b.Mine, mates[0]), "the brute fights in round 2 as well");
    }

    [Fact]
    public async Task ThePlayersFall_HaltsTheAttack_OnceTheRoundIsFoughtOut()
    {
        var hero = Hero();
        var mates = Gang("Hero Gang", 3, level: 40, hp: 5000, str: 400);
        var enemies = Gang("Foes", 5);
        var deaths = new List<(Character, Character, bool)>();
        var result = await GangWar.Fight(hero, mates, enemies, new Random(5),
            _ => { hero.HP = 0; return Task.FromResult((CombatOutcome.PlayerDied, 4)); }, Record(deaths));
        result.Ending.Should().Be(GangWar.Ending.Halted);
        result.Rounds.Should().HaveCount(1, "no round follows the leader's fall");
        result.Rounds[0].Bouts[0].Loser.Should().BeSameAs(hero);
        result.Rounds[0].Bouts.Should().OnlyContain(b => b.Fought, "as GANGWARS.PAS, the teammates' bouts of that round are still fought");
        result.Rounds[0].Bouts.Should().HaveCount(4);
        deaths.Should().HaveCount(3, "each teammate's bout ends in a death");
        enemies[4].HP.Should().Be(enemies[4].MaxHP, "the unpaired enemy waited and nobody fights it after the halt");
    }

    [Fact]
    public async Task ThePlayersFlight_HaltsTheAttack()
    {
        var hero = Hero();
        var enemies = Gang("Foes", 2);
        var result = await GangWar.Fight(hero, new List<Character>(), enemies, new Random(6),
            _ => Task.FromResult((CombatOutcome.PlayerEscaped, 2)), (_, _, _) => { });
        result.Ending.Should().Be(GangWar.Ending.Halted);
        result.Defeated.Should().BeEmpty();
        hero.HP.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task WithEveryMateDead_AndThePlayerStanding_TheWarGoesOn_ToVictory()
    {
        var hero = Hero();
        var mates = Gang("Hero Gang", 2, level: 1, hp: 10, str: 0);
        var enemies = Gang("Foes", 5, level: 30, hp: 3000, str: 300);
        var deaths = new List<(Character Fallen, Character Killer, bool ByPlayer)>();
        var result = await GangWar.Fight(hero, mates, enemies, new Random(7), PlayerWins, (n, k, p) => deaths.Add((n, k, p)));
        result.Fallen.Should().BeEquivalentTo(mates, "both mates fall in round 1");
        result.Ending.Should().Be(GangWar.Ending.Victory, "the player still stands, so the war goes on");
        result.Rounds.Count.Should().BeGreaterThan(1);
        enemies.Should().OnlyContain(e => e.HP <= 0);
        deaths.Where(d => d.ByPlayer).Select(d => d.Fallen).Should().HaveCount(5);
    }

    [Fact]
    public async Task Victory_WhenEveryEnemyIsDead_AndNotBefore()
    {
        var hero = Hero();
        var mates = Gang("Hero Gang", 1, level: 50, hp: 9000, str: 900);
        var enemies = Gang("Foes", 4);
        int roundsSeen = 0;
        var result = await GangWar.Fight(hero, mates, enemies, new Random(8), PlayerWins, (_, _, _) => { },
            onRoundEnd: r =>
            {
                roundsSeen++;
                if (r.Number == 1) enemies.Count(e => e.HP > 0).Should().Be(2, "two fell in round 1 and the war goes on");
                return Task.CompletedTask;
            });
        result.Ending.Should().Be(GangWar.Ending.Victory);
        result.Defeated.Should().BeEquivalentTo(enemies);
        roundsSeen.Should().Be(2);
    }

    [Fact]
    public async Task EveryFallenNpc_IsReportedOnce_WithItsKiller()
    {
        var hero = Hero();
        var mates = Gang("Hero Gang", 2, level: 50, hp: 9000, str: 900);
        var enemies = Gang("Foes", 3);
        var deaths = new List<(Character Fallen, Character Killer, bool ByPlayer)>();
        await GangWar.Fight(hero, mates, enemies, new Random(9), PlayerWins, (n, k, p) => deaths.Add((n, k, p)));
        deaths.Select(d => d.Fallen).Should().BeEquivalentTo(enemies).And.OnlyHaveUniqueItems();
        deaths.Single(d => d.Fallen == enemies[0]).Should().Be(((Character)enemies[0], (Character)hero, true));
        deaths.Single(d => d.Fallen == enemies[1]).Should().Be(((Character)enemies[1], (Character)mates[0], false));
    }

    // ---------- the deaths, for real ----------

    [Fact]
    public void AFallenTeammate_OnAPlayerTeam_ReallyDies_AndKeepsItsTeam()
    {
        const string team = "Gang War Real Team";
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        var saved = roster.ToList();
        var instanceField = typeof(WorldSimulator).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        var instanceBefore = instanceField.GetValue(null);
        var news = new List<string>();
        var mate = Npc("Real Mate", team);
        var foe = Npc("Real Foe", "Real Foes");
        mate.IsInConversation = true;
        roster.Clear();
        roster.AddRange(new[] { mate, foe });
        WorldSimulator.RegisterPlayerTeam(team);
        NewsSystem.Instance.SetCatchUpBuffer(news);
        try
        {
            _ = new WorldSimulator();
            mate.HP = 0;
            GangWar.MarkDead(mate, foe, byPlayer: false);
            mate.IsDead.Should().BeTrue("the player-team guard would have healed it");
            mate.HP.Should().Be(0);
            mate.Team.Should().Be(team, "the team is set aside only for the call");
            mate.IsInConversation.Should().BeTrue();

            news.Clear();
            foe.HP = 0;
            GangWar.MarkDead(foe, Hero(), byPlayer: true);
            foe.IsDead.Should().BeTrue();
            string deathLine = Loc.Get("news.death", foe.Name, "War Hero", "Anchor Road");
            news.Should().NotContain(s => s.Contains(deathLine), "the player's PvP fight wrote the death line already");
        }
        finally
        {
            NewsSystem.Instance.ClearCatchUpBuffer();
            WorldSimulator.UnregisterPlayerTeam(team);
            instanceField.SetValue(null, instanceBefore);
            roster.Clear();
            roster.AddRange(saved);
        }
    }

    // ---------- sides and the prompt ----------

    [Fact]
    public void TheSides_AreNpcsUpToTheCap_StrongestMates_WeakestEnemies()
    {
        var mates = Gang("Side Mine", 15);
        var foes = Gang("Side Theirs", 15);
        mates[14].HP = 0;
        foes[0].IsDead = true; foes[0].HP = 0;
        var (m, e) = GangWar.Sides(mates.Concat(foes), "Side Mine", "Side Theirs");
        m.Should().HaveCount(GameConfig.MaxTeamMembers - 1, "the player is the tenth of the side");
        m.Should().Equal(mates.Take(14).OrderByDescending(n => n.Level).Take(9));
        e.Should().HaveCount(GameConfig.MaxTeamMembers);
        e.Should().Equal(foes.Skip(1).Take(10));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("F", true)]
    [InlineData("f", true)]
    [InlineData(" D ", false)]
    [InlineData("d", false)]
    [InlineData("x", null)]
    public void TheSpeedAnswer_EnterOrF_IsFast(string? input, bool? fast)
    {
        GangWar.ParseFast(input).Should().Be(fast);
    }

    [Fact]
    public void StartGangWar_AsksTheSpeed_AndFightsInRounds()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "usurper-reloaded.csproj"))) dir = dir.Parent;
        string src = File.ReadAllText(Path.Combine(dir!.FullName, "Scripts", "Locations", "AnchorRoadLocation.cs"));
        int start = src.IndexOf("private async Task StartGangWar()");
        string body = src.Substring(start, src.IndexOf("private async Task<bool> AskGangWarSpeed()") - start);
        body.Should().Contain("await AskGangWarSpeed()").And.Contain("GangWar.Fight(").And.Contain("GangWar.Sides(")
            .And.Contain("allowSurrender: false").And.Contain("onDeath: GangWar.OnDeath")
            .And.Contain("new CombatEngine(terminal) { PvpDeathNewsPlace = GangWar.Place }", "the player's kills are in the news at Anchor Road");
        body.Should().NotContain("breath_recover", "no healing between fights");
        body.IndexOf("await AskGangWarSpeed()").Should().BeGreaterThan(body.IndexOf("ghost_takeover"), "the unopposed takeover asks nothing");
    }

    /// <summary>The PvP fight's outcome step (where PlayerVsPlayer writes its death line), on the given engine.</summary>
    private static Task PvPOutcome(CombatEngine engine, Character player, NPC opponent) =>
        (Task)typeof(CombatEngine).GetMethod("DeterminePvPOutcome", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(engine, new object[] { new CombatResult { Player = player, Opponent = opponent, Outcome = CombatOutcome.Victory } })!;

    private static CombatEngine Engine() => new(new TerminalEmulator(new MemoryStream(), new MemoryStream()));

    /// <summary>
    /// The player's own kill in the gang war is in the news at Anchor Road, the place GangWar.MarkDead gives its
    /// other deaths, wherever the enemy last stood; an engine without the place (every other duel) names the
    /// opponent's own location, as before.
    /// </summary>
    [Fact]
    public async Task ThePlayersKill_IsInTheNews_AtAnchorRoad_AndOtherDuels_KeepTheOpponentsPlace()
    {
        var news = new List<string>();
        var hero = Hero();
        var foe = Npc("News Foe", "News Foes");
        var other = Npc("Duel Foe", "News Foes");
        foe.CurrentLocation = "Inn";
        other.CurrentLocation = "Inn";
        NewsSystem.Instance.SetCatchUpBuffer(news);
        try
        {
            GangWar.Place.Should().Be("Anchor Road");
            foe.HP = 0;
            await PvPOutcome(new CombatEngine(new TerminalEmulator(new MemoryStream(), new MemoryStream())) { PvpDeathNewsPlace = GangWar.Place }, hero, foe);
            news.Should().Contain(s => s.Contains(Loc.Get("news.death", foe.Name, hero.DisplayName, GangWar.Place)));
            news.Should().NotContain(s => s.Contains(Loc.Get("news.death", foe.Name, hero.DisplayName, "Inn")));
            foe.CurrentLocation.Should().Be("Inn", "the enemy's own location is not touched");

            other.HP = 0;
            await PvPOutcome(Engine(), hero, other);
            news.Should().Contain(s => s.Contains(Loc.Get("news.death", other.Name, hero.DisplayName, "Inn")), "any other duel is unchanged");
        }
        finally { NewsSystem.Instance.ClearCatchUpBuffer(); }
    }

    // ---------- absent players as fighters ----------

    /// <summary>An absent player's loaded copy, as PlayerCharacterLoader gives it: a Character, not an NPC.</summary>
    private static Character Absent(string name, string team, int level = 5, long hp = 40, long str = 1) => new()
    {
        Name1 = name, Name2 = name, Team = team, Level = level, HP = hp, MaxHP = hp, Strength = str, WeapPow = 1,
        IsLoadedPlayer = true,
    };

    /// <summary>
    /// A player's copy that loses an engine bout, on either side, is a loser like any NPC: the war goes on, and it is
    /// in the result's Defeated or Fallen. The old (NPC)loser cast threw here.
    /// </summary>
    [Fact]
    public async Task APlayerLoser_DoesNotBreakTheWar_OnEitherSide()
    {
        var hero = Hero();
        var strongMate = Npc("Strong Mate", "Hero Gang", level: 50, hp: 9000, str: 900);
        var weakMate = Absent("Weak Absent Mate", "Hero Gang");
        var strongFoe = Npc("Strong Foe", "Foes", level: 50, hp: 9000, str: 900);
        var weakFoe = Absent("Weak Absent Foe", "Foes");
        var enemies = new List<Character> { Npc("Lead Foe", "Foes"), weakFoe, strongFoe };
        var mates = new List<Character> { strongMate, weakMate };
        var deaths = new List<(Character Fallen, Character Killer, bool ByPlayer)>();
        var result = await GangWar.Fight(hero, mates, enemies, new Random(21), PlayerWins, (n, k, p) => deaths.Add((n, k, p)));
        result.Defeated.Should().Contain(weakFoe, "the strong mate kills the absent foe in round 1");
        result.Fallen.Should().Contain(weakMate, "the strong foe kills the absent mate in round 1");
        result.Rounds.Count.Should().BeGreaterThan(1, "the war went on after a player's copy fell");
        deaths.Should().Contain(d => ReferenceEquals(d.Fallen, weakFoe)).And.Contain(d => ReferenceEquals(d.Fallen, weakMate));
    }

    /// <summary>
    /// GangWar.OnDeath sends a fallen NPC to MarkDead (with no world simulator: HP 0 and IsDead) and leaves an absent
    /// player's copy alone: its death is written after the war, through the offline loss paths.
    /// </summary>
    [Fact]
    public void NpcDeaths_StillGoThroughMarkDead_APlayersCopyIsNotMarked()
    {
        var instanceField = typeof(WorldSimulator).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!;
        var instanceBefore = instanceField.GetValue(null);
        instanceField.SetValue(null, null);
        try
        {
            var foe = Npc("Dispatch Foe", "Foes");
            foe.HP = 0;
            GangWar.OnDeath(foe, Hero(), byPlayer: false);
            foe.IsDead.Should().BeTrue("an NPC's death is real");

            var copy = Absent("Dispatch Absent", "Foes");
            copy.HP = 0;
            GangWar.OnDeath(copy, Hero(), byPlayer: true);
            copy.HP.Should().Be(0);
        }
        finally { instanceField.SetValue(null, instanceBefore); }
    }
}
