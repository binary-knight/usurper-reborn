using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Locations;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class DuelAndFollower1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo Online = typeof(DoorMode).GetField("_onlineMode", BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? oldOnline = Online.GetValue(null);
    private readonly bool oldRule = GameConfig.OnlinePermadeathEnabled;
    private readonly SessionContext? oldSession = SessionContext.Current;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly MemoryStream screen = new(), wire = new();

    public DuelAndFollower1318Tests() => Pacing.Disabled = true;

    public void Dispose()
    {
        SessionContext.Current = oldSession;
        GameConfig.OnlinePermadeathEnabled = oldRule;
        Online.SetValue(null, oldOnline);
        Pacing.Disabled = oldPacing;
    }

    private string Screen(TerminalEmulator term)
    {
        term.StreamWriterInternal?.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(screen.ToArray())).Replace("\r", "");
    }

    private static Character Hero()
    {
        var hero = new Character
        {
            Name1 = "dueltest", Name2 = "Duel Tester", AI = CharacterAI.Human,
            Class = CharacterClass.Paladin, Race = CharacterRace.Human, Level = 18,
            HP = 5000, MaxHP = 5000, BaseMaxHP = 5000, Strength = 2000, BaseStrength = 2000,
            Defence = 500, BaseDefence = 500, Dexterity = 300, BaseDexterity = 300,
            Agility = 200, BaseAgility = 200, Stamina = 200, BaseStamina = 200,
            WeapPow = 2000, Mental = 80, CombatSpeed = CombatSpeed.Instant
        };
        hero.Quickbar[0] = "divine_smite";
        hero.HintsShown.Add("aldric_quest_active");
        AchievementSystem.Initialize();
        foreach (var a in AchievementSystem.GetAllAchievements()) hero.Achievements.Unlock(a.Id);
        return hero;
    }

    private TerminalEmulator Script(params string[] first) => new(new LineStream(first
        .Concat(Enumerable.Repeat("A", 12)).Concat(Enumerable.Range(0, 60).Select(i => i % 2 == 0 ? "P" : "N"))), screen);

    private static T Place<T>(T location, Character hero, TerminalEmulator term) where T : BaseLocation
    {
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(location, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(location, hero);
        return location;
    }

    [Theory]
    [InlineData("en", "Only the leader")]
    [InlineData("es", "Solo el líder")]
    [InlineData("fr", "Seul le chef")]
    [InlineData("hu", "Csak a vezető")]
    [InlineData("it", "Solo il capo")]
    [InlineData("zh", "只有队长")]
    public void Invitation_MentionsPersonalSealsBeforeEntry(string lang, string warning)
    {
        string message = DungeonLocation.FollowerMessage(l => $"  {Loc.GetIn(l, "dungeon.grp_go_join")}")(lang);
        Assert.Contains(warning, message);
        Assert.All(message.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
    }

    [Theory]
    [InlineData("A", 0)]
    [InlineData("I", 1)]
    public async Task StreetChallenge_SmiteReportsTheActualOutcome(string answer, int kills)
    {
        var hero = Hero();
        var rival = new NPC
        {
            ID = "npc_duel_test", Name1 = "Test Rival", Name2 = "Test Rival", Level = 18, HP = 7,
            MaxHP = 10, BaseMaxHP = 10, Strength = 10, Defence = 1, CurrentLocation = "Main Street"
        };
        var term = Script(answer, "1", "");
        using var session = new SessionContext
        {
            Username = hero.Name1, CharacterKey = hero.Name1, Player = hero, Engine = new GameEngine(),
            Terminal = term, ConnectionType = "MUD", GmcpEnabled = true, OutputStream = wire
        };
        SessionContext.Current = session;
        session.InitializeSystems();
        // The active session reads the MUD snapshot. Set up and restore that same list.
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        var saved = roster.ToList();
        var quest = new Quest { Title = "Test", Initiator = "A Patron", Occupier = hero.Name2, Date = DateTime.Now, DaysToComplete = 30 };
        quest.Objectives.Add(new QuestObjective(QuestObjectiveType.KillMonsters, "Test", 2, "", ""));
        QuestSystem.AddQuestToDatabase(quest);
        try
        {
            roster.Clear();
            roster.Add(rival);
            var result = new EncounterResult();
            await (Task)typeof(StreetEncounterSystem).GetMethod("ProcessChallengeEncounter", Private)!
                .Invoke(StreetEncounterSystem.Instance, new object[] { hero, GameLocation.MainStreet, result, term })!;
            string text = Screen(term);
            Assert.True(result.Victory, text);
            var smite = ClassAbilitySystem.GetAbility("divine_smite")!;
            Assert.Contains(Loc.Get("combat.ability_use", hero.Name2, smite.DisplayName, ClassAbilitySystem.GetEffectiveStaminaCost(smite)), text);
            string slain = Loc.Get("combat.ability_target_slain", rival.Name);
            string count = Loc.Get("combat.defeated_count", "1");
            string surrender = Loc.Get("combat.duel_yield", rival.Name);
            if (answer == "A")
            {
                Assert.DoesNotContain(slain, text);
                Assert.DoesNotContain(count, text);
                Assert.True(text.Split(surrender).Length == 2, surrender + "\n" + text);
                Assert.Contains(result.Message, text);
                Assert.Equal(7, rival.HP);
                Assert.Equal(15, hero.Fame);
                Assert.True(result.ExperienceGained > 0 && result.GoldGained > 0);
                Assert.Equal(result.ExperienceGained, hero.Statistics.TotalExperienceEarned);
                Assert.Equal(result.GoldGained, hero.Statistics.TotalGoldEarned);
                Assert.Equal(0, hero.Statistics.ExperienceFromMonsters);
                Assert.DoesNotContain("quest_scout_kill_monster", hero.HintsShown);
            }
            else
            {
                Assert.Contains(slain, text);
                Assert.Contains(count, text);
                Assert.DoesNotContain(surrender, text);
                Assert.Equal(0, rival.HP);
                Assert.Contains("quest_scout_kill_monster", hero.HintsShown);
            }
            Assert.Equal(1, hero.Statistics.TotalCombatsWon);
            Assert.Equal(kills, hero.MKills);
            Assert.Equal(kills, hero.Statistics.TotalMonstersKilled);
            Assert.Equal(kills, quest.Objectives[0].CurrentProgress);
            var frames = WebMenu200Tests.Frames(wire.ToArray()).ToList();
            Assert.Equal(kills, frames.Count(f => f.Package == "Char.Combat.Killed"));
            var end = frames.Single(f => f.Package == "Char.Combat.End").Json;
            Assert.Equal(kills, end.GetProperty("kills").GetInt32());
            Assert.Equal("Victory", end.GetProperty("outcome").GetString());
        }
        finally
        {
            quest.Deleted = true;
            roster.Clear();
            roster.AddRange(saved);
        }
    }

    [Fact]
    public async Task InnChallenge_OrdinaryHitSparesThePatronAndKeepsTheDailyWin()
    {
        var hero = Hero();
        var rival = new NPC { Name1 = "Test Patron", Name2 = "Test Patron", Darkness = 500, HP = 9, MaxHP = 10, Level = 18 };
        var term = Script("Y");
        var inn = Place(new InnLocation(), hero, term);
        NewsSystem.Instance.SetCatchUpBuffer(new List<string>());
        try
        {
            await (Task)typeof(InnLocation).GetMethod("ChallengeNPC", Private)!.Invoke(inn, new object[] { rival })!;
        }
        finally { NewsSystem.Instance.ClearCatchUpBuffer(); }
        string text = Screen(term);
        Assert.Contains(Loc.Get("combat.duel_yield", rival.Name2), text);
        Assert.DoesNotContain(Loc.Get("combat.defeated_count", "1"), text);
        Assert.Equal(9, rival.HP);
        Assert.Equal(1, hero.InnDuelsToday);
        Assert.Equal(1, hero.PKills);
        Assert.Equal(0, hero.MKills);
    }

    [Fact]
    public async Task Seth_KnockoutKeepsFlatPrizesAndUniqueOpponentFame()
    {
        var hero = Hero();
        long startGold = hero.Gold, startXP = hero.Experience, startFame = hero.Fame;
        var term = Script("Y");
        var inn = Place(new InnLocation(), hero, term);
        await (Task)typeof(InnLocation).GetMethod("ChallengeSethAble", Private)!.Invoke(inn, null)!;
        string text = Screen(term);
        Assert.Contains(Loc.Get("combat.duel_knockout", "Seth Able"), text);
        Assert.Equal(1, hero.SethDefeatsTotal);
        Assert.Equal(0, hero.MKills);
        Assert.Equal(0, hero.Statistics.TotalUniquesKilled);
        Assert.Equal(12, hero.Fame - startFame);
        Assert.Equal(TeamHQBonus.ApplyXP(hero, hero.Level * 200L), hero.Experience - startXP);
        Assert.Equal(50 + hero.Level * 5L, hero.Gold - startGold);
    }

    [Theory]
    [InlineData("A", false)]
    [InlineData("I", true)]
    public async Task DungeonDuelist_OnlyAnInsultTurnsTheChallengeLethal(string choice, bool lethal)
    {
        var hero = Hero();
        hero.HP = hero.MaxHP = hero.BaseMaxHP = 150;
        hero.Defence = hero.BaseDefence = 50000;
        long gold = hero.Gold, xp = hero.Experience;
        var term = Script(choice, "1");
        var dungeon = Place(new DungeonLocation(), hero, term);
        var field = typeof(DungeonLocation).GetField("_playerDuelists", BindingFlags.Static | BindingFlags.NonPublic)!;
        var saved = field.GetValue(null);
        try
        {
            field.SetValue(null, Activator.CreateInstance(field.FieldType));
            var rival = typeof(DungeonLocation).GetMethod("GetOrCreateRecurringDuelist", Private)!.Invoke(dungeon, new object[] { hero })!;
            string name = (string)rival.GetType().GetProperty("Name")!.GetValue(rival)!;
            await (Task)typeof(DungeonLocation).GetMethod("ChallengingDuelistEncounter", Private)!.Invoke(dungeon, null)!;
            string text = Screen(term);
            Assert.True((int)rival.GetType().GetProperty("PlayerWins")!.GetValue(rival)! == 1, text);
            Assert.Equal(lethal, (bool)rival.GetType().GetProperty("IsDead")!.GetValue(rival)!);
            Assert.Contains(Loc.Get(lethal ? "dungeon.duelist_slain" : "dungeon.duelist_win1_1", name), text);
            Assert.Equal(!lethal, text.Contains(Loc.Get("combat.duel_yield", name)));
            Assert.Equal(lethal ? 1 : 0, hero.MKills);
            if (!lethal)
            {
                // First meeting on floor one. The rival's prize is additional to normal combat earnings.
                long prize = TeamHQBonus.ApplyXP(hero, 22);
                Assert.Equal(24, hero.Gold - gold - hero.Statistics.TotalGoldEarned);
                Assert.Equal(prize, hero.Experience - xp - hero.Statistics.TotalExperienceEarned);
                Assert.Contains(Loc.Get("dungeon.duelist_rewards", 24, prize), text);
            }
        }
        finally { field.SetValue(null, saved); }
    }

    [Fact]
    public async Task DuelVictory_LogNamesTheDuelAndCountsNoMonster()
    {
        var hero = Hero();
        var term = Script();
        var engine = new CombatEngine(term) { DuelResult = CombatEngine.NpcDuelResult.Yield };
        engine.SeedRandomForTests(24);
        var rival = new Monster { Name = "Test Rival", HP = 10, MaxHP = 10, Level = 18, IsActive = true };
        var fight = await engine.PlayerVsMonster(hero, rival, offerMonkEncounter: false);
        Assert.Contains(fight.CombatLog, line => line.Contains("duel with Test Rival"));
        Assert.DoesNotContain(fight.CombatLog, line => line.Contains("from 1 monsters"));
        static string Plain(string row) => Regex.Replace(row, @"\[/?[a-z_]*\]", "");
        var text = Plain(Screen(term));
        for (int index = 1; index <= 4; index++)
            Assert.DoesNotContain(Plain(Loc.Get($"combat.death_msg_{index}", rival.MonsterColor, rival.Name)), text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PoisonTick_StillEndsTheFightButOnlyReportsADeathOutsideADuel(bool duel)
    {
        var term = Script();
        var engine = new CombatEngine(term)
        {
            DuelResult = duel ? CombatEngine.NpcDuelResult.Yield : CombatEngine.NpcDuelResult.None
        };
        var rival = new Monster { Name = "Test Rival", HP = 1, MaxHP = 10, IsActive = true, PoisonRounds = 1 };
        var result = new CombatResult { Player = Hero(), Monster = rival };
        await (Task)typeof(CombatEngine).GetMethod("ProcessMonsterAction", Private)!
            .Invoke(engine, new object[] { rival, result.Player, result, result.Monsters })!;
        Assert.Same(rival, Assert.Single(result.DefeatedMonsters));
        Assert.Equal(!duel, Screen(term).Contains(Loc.Get("combat.monster_poison_death", rival.Name)));
    }

    [Theory]
    [InlineData(false, "en")]
    [InlineData(false, "es")]
    [InlineData(false, "fr")]
    [InlineData(false, "it")]
    [InlineData(false, "zh")]
    [InlineData(false, "hu")]
    [InlineData(true, "en")]
    public async Task Follower_SeesTheServerRuleOnJoinAndPaysOnlyUnderPermadeath(bool permadeath, string lang)
    {
        Online.SetValue(null, true);
        GameConfig.OnlinePermadeathEnabled = permadeath;
        var hero = new Character { Name1 = "scout", Name2 = "Scout", HP = 808, MaxHP = 808, Gold = 8000, Resurrections = 2, MaxResurrections = 3 };
        var term = Script("Q");
        var follower = new PlayerSession("scout", "MUD", null!, Stream.Null, null!, null!, default) { IsGroupFollower = true };
        var leader = new PlayerSession("captain", "MUD", null!, Stream.Null, null!, null!, default);
        typeof(PlayerSession).GetProperty("Context")!.SetValue(leader, new SessionContext { Username = "captain" });
        SessionContext.Current = new SessionContext { Username = "scout", Language = lang, Player = hero, Terminal = term };
        var dungeon = new DungeonLocation();
        await (Task)typeof(DungeonLocation).GetMethod("GroupFollowerLoop", Private)!.Invoke(dungeon,
            new object[] { hero, term, new DungeonGroup("captain"), follower, leader, dungeon })!;
        var join = Screen(term);
        static string Compact(string row) => Regex.Replace(row, @"\s+", "");
        var clue = Compact(Loc.GetIn(lang, "group.follower_seals"));
        Assert.Contains(clue, Compact(join));
        Assert.Equal(2, Compact(join).Split(clue).Length);
        string rule = Loc.GetIn(lang, "group.follower_revive_rule");
        Assert.Equal(!permadeath, Compact(join).Contains(Compact(rule)));
        Assert.All(join.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
        hero.HP = 0;
        GroupFollowerDeath.Mark(hero, "Ogre");
        Assert.Equal(0, hero.PlaythroughDeaths);
        Assert.Equal(2, hero.Resurrections);
        Assert.True(await GroupFollowerDeath.Resolve(hero, term, hero.PendingGroupDeath!));
        string revived = Compact(Screen(term));
        Assert.Equal(!permadeath, revived.Contains(Compact(Loc.GetIn(lang, "death.free_restore", 808, 808))));
        Assert.Equal(permadeath, revived.Contains(Compact(Loc.GetIn(lang, "death.divine_restore", 404, 808))));
        Assert.Equal(permadeath ? 404 : 808, hero.HP);
        Assert.Equal(permadeath ? 1 : 2, hero.Resurrections);
        Assert.Equal(8000, hero.Gold);
        Assert.Equal(1, hero.PlaythroughDeaths);
        Assert.Equal((int)GameLocation.Temple, hero.Location);
        Assert.Null(hero.PendingGroupDeath);
    }
}
