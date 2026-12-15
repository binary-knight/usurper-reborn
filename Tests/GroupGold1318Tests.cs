using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class GroupGold1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly MudServer? oldServer = MudServer.Instance;
    private readonly string oldLanguage = GameConfig.Language;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly float oldGold = GameConfig.GoldMultiplier;
    private readonly DifficultyMode oldMode = DifficultySystem.CurrentDifficulty;
    private readonly Action<string?, Func<string, string>>? oldSink = CombatEngine.GroupBroadcastSink;
    private static readonly FieldInfo QuestTable = typeof(QuestSystem).GetField("questDatabase", BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? oldQuests = QuestTable.GetValue(null);

    public GroupGold1318Tests()
    {
        QuestTable.SetValue(null, new List<Quest>());
        Pacing.Disabled = true;
        GameConfig.GoldMultiplier = 1;
        DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
        CombatEngine.GroupBroadcastSink = (_, _) => { };
    }

    public void Dispose()
    {
        QuestTable.SetValue(null, oldQuests);
        typeof(MudServer).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, oldServer);
        GameConfig.Language = oldLanguage;
        Pacing.Disabled = oldPacing;
        GameConfig.GoldMultiplier = oldGold;
        DifficultySystem.CurrentDifficulty = oldMode;
        CombatEngine.GroupBroadcastSink = oldSink;
    }

    private static Character Hero(string name, bool remote = false) => new()
    {
        Name1 = name, Name2 = name, AI = CharacterAI.Human, Level = 40,
        Race = CharacterRace.Human, Class = CharacterClass.Warrior,
        HP = 3000, MaxHP = 3000, Gold = 200, MKills = 20, AutoLevelUp = false,
        CombatSpeed = CombatSpeed.Instant, GroupPlayerUsername = name,
        RemoteTerminal = remote ? new TerminalEmulator(new MemoryStream(), new MemoryStream()) : null
    };

    private static Quest Track(string name)
    {
        var q = new Quest { Occupier = name, Title = "Gold test" };
        q.Objectives.Add(new QuestObjective(QuestObjectiveType.CollectGold, "Collect gold", 50000));
        QuestSystem.AddQuestToDatabase(q);
        return q;
    }

    private sealed class FixedPurse : Random
    {
        public FixedPurse() : base(1318) { }
        public override int Next(int min, int max) => min == 0 && max == 100 ? 0 : base.Next(min, max);
    }

    private sealed record Receipt(CombatResult Fight, string LeaderPage, string FollowerPage, long Total);

    private static async Task<Receipt> Win(string lang = "en", bool grouped = true, bool boss = false, bool callerPays = false, bool fortune = false, bool leaderFortune = false)
    {
        GameConfig.Language = lang;
        // An in-memory message queue only. No socket, listener or save backend.
        var server = new MudServer(0, ":memory:");
        var session = new PlayerSession("sharefriend", "Web", null!, Stream.Null, null!, server, default);
        server.ActiveSessions[session.Username] = session;
        var hero = Hero("shareleader");
        // Isolate the monster purse. A level 40 character would normally have these
        // achievements already. Other test classes can leave the reward table loaded.
        foreach (var achievement in AchievementSystem.GetAllAchievements())
            hero.Achievements.Unlock(achievement.Id);
        var member = Hero("sharefriend", true);
        member.CachedBoonEffects = new ActiveBoonEffects { GoldPercent = .25f };
        void Fortune(Character target)
        {
            target.SongBuffType = 3;
            target.SongBuffCombats = 1;
            target.SongBuffValue = GameConfig.SongFortuneBonus;
        }
        if (fortune) Fortune(member);
        if (leaderFortune) Fortune(hero);
        var friend = Hero("shareally", true);
        var hire = new NPC { Name1 = "Helper", Name2 = "Helper", HP = 3000, MaxHP = 3000, Level = 40, Gold = 200 };
        var monster = new Monster { Name = "Ogre", Level = 40, HP = 0, MaxHP = 600, Experience = 500, Gold = 201,
            IsBoss = boss, CallerPaysReward = callerPays };
        var result = new CombatResult { Player = hero, Outcome = CombatOutcome.Victory, Monster = monster,
            Teammates = grouped ? new List<Character> { member, friend, hire } : new List<Character> { hire } };
        result.DefeatedMonsters.Add(monster);
        var output = new MemoryStream();
        var engine = new CombatEngine(new TerminalEmulator(new LineStream(Enumerable.Repeat("P", 60)), output));
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(engine, hero);
        typeof(CombatEngine).GetField("random", Private)!.SetValue(engine, new FixedPurse());
        await (Task)typeof(CombatEngine).GetMethod("HandleVictoryMultiMonster", Private)!
            .Invoke(engine, new object[] { result, false })!;
        long total = WorldEventSystem.Instance.GetAdjustedGold(callerPays ? 0 : monster.Gold);
        if (grouped) total += (long)(total * .15);
        return new(result, Encoding.UTF8.GetString(output.ToArray()), string.Join("\n", session.IncomingMessages), total);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("fr")]
    [InlineData("zh")]
    public async Task Leader_SeesThePoolAndTheAmountTheyKept(string lang)
    {
        var r = await Win(lang);
        long share = r.Total / 4;
        r.Fight.GoldGained.Should().Be(share);
        r.Fight.Player.Gold.Should().Be(200 + share);
        r.Fight.Teammates.Last().Gold.Should().Be(200 + share);
        r.LeaderPage.Should().Contain(Loc.GetIn(lang, "combat.gold_before_split", r.Total.ToString("N0")))
            .And.Contain(Loc.GetIn(lang, "combat.gold_label", share.ToString("N0")))
            .And.NotContain(Loc.GetIn(lang, "combat.gold_label", r.Total.ToString("N0")));
        Loc.GetIn(lang, "combat.gold_before_split", long.MaxValue.ToString("N0")).Length.Should().BeLessOrEqualTo(79);
    }

    [Fact]
    public async Task Peak_ExcludesTheFollowersShares()
    {
        var r = await Win();
        r.Fight.Player.Statistics.HighestGoldHeld.Should().Be(200 + r.Fight.GoldGained);
    }

    [Fact]
    public async Task Quest_CreditsWhatEachRecipientKept()
    {
        var owner = Track("shareleader");
        var member = Track("sharefriend");
        var r = await Win();
        owner.Objectives.Single().CurrentProgress.Should().Be((int)r.Fight.GoldGained);
        member.Objectives.Single().CurrentProgress.Should().Be((int)(r.Fight.Teammates[0].Gold - 200));
    }

    [Fact]
    public async Task Boss_EarningsMatchThePersonalReceipt()
    {
        var r = await Win(boss: true);
        r.LeaderPage.Should().Contain(Loc.Get("combat.boss_summary_earned",
            r.Fight.ExperienceGained.ToString("N0"), r.Fight.GoldGained.ToString("N0")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fortune_OnlyPaysTheSongOnceAndKeepsTheOtherShares(bool leader)
    {
        var r = await Win(fortune: true, leaderFortune: leader);
        long pool = r.Total + (leader ? (long)(r.Total * GameConfig.SongFortuneBonus) : 0);
        long share = pool / 4;
        r.Fight.Player.Gold.Should().Be(200 + share);
        r.Fight.Teammates.Last().Gold.Should().Be(200 + share);
        long withSong = share + (leader ? 0 : (long)(share * GameConfig.SongFortuneBonus));
        long personal = withSong + (long)(withSong * .25f);
        r.Fight.Teammates[0].Gold.Should().Be(200 + personal);
        r.FollowerPage.Should().Contain(Loc.Get("combat.gold_label", personal.ToString("N0")));
    }

    [Fact]
    public async Task Follower_SeesTheBoonInTheirOwnReceipt()
    {
        var r = await Win();
        long paid = r.Fight.Teammates[0].Gold - 200;
        paid.Should().Be(r.Total / 4 + r.Total / 4 / 4);
        r.FollowerPage.Should().Contain(Loc.Get("combat.gold_label", paid.ToString("N0")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnNpcAloneDoesNotSplitGoldOrAddASecondReceipt(bool callerPays)
    {
        var r = await Win(grouped: false, callerPays: callerPays);
        r.Fight.GoldGained.Should().Be(r.Total);
        r.LeaderPage.Should().NotContain(Loc.Get("combat.gold_before_split", r.Total.ToString("N0")));
        r.LeaderPage.Contains(Loc.Get("combat.gold_label", r.Total.ToString("N0"))).Should().Be(!callerPays);
    }
}
