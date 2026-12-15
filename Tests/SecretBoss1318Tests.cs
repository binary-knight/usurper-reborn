using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Locations;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class SecretBoss1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo OceanField = typeof(OceanPhilosophySystem).GetField("_fallbackInstance",
        BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? oldOcean = OceanField.GetValue(null);
    private readonly SessionContext? oldSession = SessionContext.Current;
    private readonly MudServer? oldServer = MudServer.Instance;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly string oldLanguage = GameConfig.Language;
    private readonly MudServer server = new(0, ":memory:");
    private readonly OceanPhilosophySystem ocean = new();
    private readonly SecretBossManager manager = SecretBossManager.Instance;

    public SecretBoss1318Tests()
    {
        SessionContext.Current = null;
        GameConfig.Language = "en";
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        OceanField.SetValue(null, oldOcean);
        typeof(MudServer).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, oldServer);
        Pacing.Disabled = oldPacing;
        SessionContext.Current = oldSession;
        GameConfig.Language = oldLanguage;
    }

    private static Character Traveler() => new()
    {
        Name1 = "pilgrim", Name2 = "Pilgrim", Level = 21, Class = CharacterClass.Cleric, Race = CharacterRace.Dwarf,
        AI = CharacterAI.Human, BaseMaxHP = 591, HP = 591, MaxHP = 591, Gold = 50,
        BaseMaxMana = 500, MaxMana = 500, Mana = 500
    };

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Farewell_TheWordsAreSharedAndPersonalMemoriesStayPrivate(string lang)
    {
        using var scope = Loc.RenderLanguage(lang);
        foreach (var (type, lastWords, fragmentRow) in new[]
        {
            (SecretBossType.TheFirstWave, 2, 11),
            (SecretBossType.TheForgottenEighth, 9, 14),
            (SecretBossType.EchoOfSelf, 4, 20),
            (SecretBossType.TheOceanSpeaks, 18, 20)
        })
        {
            var boss = manager.GetBoss(type)!;
            string[] heard = boss.WitnessFarewell().ToArray();
            string[] victory = boss.LocVictory();
            Assert.Contains(Loc.GetIn(lang, $"secretboss.{boss.LocKey}.victory.{lastWords}"), heard);
            Assert.DoesNotContain(victory[fragmentRow], heard);
            Assert.DoesNotContain(heard, string.IsNullOrWhiteSpace);
            var known = new HashSet<WaveFragment> { boss.GrantsFragment!.Value };
            string[] memory = boss.VictoryFor(known);
            Assert.Equal(Loc.Get("secretboss.fragment_recalled", AwakeningScreens.FragmentTitle(boss.GrantsFragment.Value)), memory[fragmentRow]);
            Assert.Equal(victory.Where((_, i) => i != fragmentRow), memory.Where((_, i) => i != fragmentRow));
            Assert.Equal(victory, boss.VictoryFor(new HashSet<WaveFragment>()));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recall_TheOwnerKeepsOneFragmentAndReceivesTheVictoryReward(bool known)
    {
        var hero = Traveler();
        var boss = manager.GetBoss(SecretBossType.TheFirstWave)!;
        if (known) ocean.CollectFragment(WaveFragment.FirstSeparation);
        var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { "" }), output);
        await manager.HandleVictory(boss.Type, hero, terminal);
        var text = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
        string recalled = Loc.Get("secretboss.fragment_recalled", AwakeningScreens.FragmentTitle(WaveFragment.FirstSeparation));
        Assert.Contains(boss.LocVictory()[2], text);
        Assert.Contains(known ? recalled : boss.LocVictory()[11], text);
        Assert.DoesNotContain(known ? boss.LocVictory()[11] : recalled, text);
        Assert.Equal(WaveFragment.FirstSeparation, Assert.Single(ocean.CollectedFragments));
        Assert.Equal(50 + boss.RewardGold, hero.Gold);
        Assert.Equal(TeamHQBonus.ApplyXP(hero, boss.RewardXP), hero.Experience);
    }

    [Theory]
    [InlineData("en", true, true)]
    [InlineData("hu", true, true)]
    [InlineData("fr", false, true)]
    [InlineData("es", true, false)]
    [InlineData("it", false, false)]
    [InlineData("zh", true, true)]
    public void Share_TheFollowerHearsTheFarewellAndOnlyRealLevelGains(string lang, bool automatic, bool enough)
    {
        var session = new PlayerSession("pilgrim", "Web", null!, Stream.Null, null!, server, default);
        server.ActiveSessions[session.Username] = session;
        typeof(PlayerSession).GetProperty("Context")!.SetValue(session, new SessionContext { Username = "pilgrim", Language = lang });
        var mate = Traveler();
        foreach (var achievement in AchievementSystem.GetAllAchievements()) mate.Achievements.Unlock(achievement.Id);
        mate.GroupPlayerUsername = session.Username;
        mate.RemoteTerminal = new TerminalEmulator(Stream.Null, Stream.Null);
        mate.AutoLevelUp = automatic;
        long amount = enough ? LevelMasterLocation.GetExperienceForLevel(22) - 1 : 0;
        mate.Experience = amount;
        var boss = manager.GetBoss(SecretBossType.TheFirstWave)!;
        long xp = TeamHQBonus.ApplyXP(mate, boss.RewardXP);
        var dungeon = new DungeonLocation();
        typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(dungeon, 25);
        typeof(DungeonLocation).GetMethod("RewardSecretBossParticipant", Private)!
            .Invoke(dungeon, new object[] { mate, boss.Type, "cache" });
        Assert.True(mate.DungeonFloorStates[25].RoomStates["cache"].SecretBossDefeated);
        Assert.Equal(50 + boss.RewardGold, mate.Gold);
        Assert.Equal(amount + xp, mate.Experience);
        Assert.Equal(automatic && enough ? 22 : 21, mate.Level);
        Assert.Empty(ocean.CollectedFragments);
        string message = UIHelper.StripAnsi(Assert.Single(session.IncomingMessages));
        Assert.All(message.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
        string farewell = Loc.GetIn(lang, "secretboss.first_wave.victory.2");
        Assert.Contains(farewell, message);
        Assert.DoesNotContain(Loc.GetIn(lang, "secretboss.first_wave.victory.11"), message);
        string receipt = Loc.GetIn(lang, "secretboss.group_share", MonsterNames.DisplayIn(lang, boss.Name), xp, boss.RewardGold);
        Assert.Contains(UIHelper.StripAnsi(UIHelper.AnsiRows("", "  " + receipt)), message);
        Assert.True(message.IndexOf(farewell, StringComparison.Ordinal) < message.IndexOf(xp.ToString(), StringComparison.Ordinal));
        Assert.Equal(automatic && enough, message.Contains(Loc.GetIn(lang, "combat.group_level_up", 22)));
        Assert.Equal(automatic && enough, message.Contains(Loc.GetIn(lang, "combat.group_levelup_restored")));
        if (lang == "en") Assert.DoesNotContain("chamber is cleared", message);
        Assert.Equal("en", GameConfig.Language);
    }

    [Fact]
    public void Names_TheArticleBelongsToTheBoss()
    {
        Assert.Equal("Loot from The First Wave.", Loc.Get("combat.loot_found_on_corpse", "The First Wave"));
        Assert.Equal("Pilgrim has defeated The First Wave!", Loc.Get("combat.boss_defeated_broadcast", "Pilgrim", "The First Wave"));
    }

    [Theory]
    [InlineData("revived")]
    [InlineData("retreated")]
    [InlineData("left")]
    public async Task Survivors_OnlyFightersStillPresentReceiveTheChamberAndReward(string reason)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 20)), output);
        var hero = Traveler();
        var dungeon = new DungeonLocation();
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(dungeon, hero);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, term);
        typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(dungeon, 75);
        var away = Traveler();
        var present = Traveler();
        var late = Traveler();
        foreach (var mate in new[] { away, present, late })
        {
            mate.RemoteTerminal = term;
            mate.AutoLevelUp = false;
            mate.Experience = mate.Gold = 0;
        }
        var start = new List<Character> { present, away };
        var fight = new CombatResult { Player = hero, Outcome = CombatOutcome.Victory, Teammates = start.ToList() };
        fight.Teammates.Add(late);
        if (reason != "left") fight.Teammates.Remove(away);
        if (reason != "retreated") away.RemoteTerminal = null;
        if (reason == "revived")
        {
            away.Location = (int)GameLocation.Temple;
            away.HP = away.MaxHP / 2;
        }
        var room = new DungeonRoom { Id = "vault", HasSecretBoss = true, SecretBossType = SecretBossType.EchoOfSelf };
        var foe = new Monster { Name = "Echo", HP = 0, MaxHP = 500 };
        await (Task)typeof(DungeonLocation).GetMethod("FinishSecretBoss", Private)!
            .Invoke(dungeon, new object[] { room, SecretBossType.EchoOfSelf, hero, foe, fight, start })!;

        var echo = manager.GetBoss(SecretBossType.EchoOfSelf)!;
        Assert.True(room.SecretBossDefeated);
        Assert.True(present.DungeonFloorStates[75].RoomStates["vault"].SecretBossDefeated);
        Assert.Equal(1, present.Statistics.TotalSecretsFound);
        Assert.Equal(echo.RewardGold, present.Gold);
        Assert.Equal(TeamHQBonus.ApplyXP(present, echo.RewardXP), present.Experience);
        foreach (var excluded in new[] { away, late })
        {
            Assert.Empty(excluded.DungeonFloorStates);
            Assert.Equal(0, excluded.Statistics.TotalSecretsFound);
            Assert.Equal(0, excluded.Gold);
            Assert.Equal(0, excluded.Experience);
        }
    }
}
