using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class FallenLeader1318Tests : IDisposable
{
    private readonly bool priorPacing = Pacing.Disabled;
    private readonly DifficultyMode priorDifficulty = DifficultySystem.CurrentDifficulty;
    private readonly SessionContext? priorContext = SessionContext.Current;
    private readonly Action<string?, Func<string, string>>? priorBroadcast = CombatEngine.GroupBroadcastSink;
    private readonly MemoryStream output = new();
    private readonly List<string> messages = new();
    private readonly Character owner = Hero("Captain");
    private readonly Character follower = Hero("Healer");
    private readonly SessionContext session;
    private int turns;

    public FallenLeader1318Tests()
    {
        Pacing.Disabled = true;
        DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
        session = new SessionContext { Engine = new GameEngine(), Player = owner, Username = "captain", OutputStream = output };
        SessionContext.Current = session;
        session.InitializeSystems();
        GameConfig.Language = "en";
        follower.GroupPlayerUsername = "healer";
        follower.RemoteTerminal = new TerminalEmulator(Stream.Null, Stream.Null);
        follower.CombatInputChannel = Channel.CreateBounded<string>(1);
        follower.BaseMaxHP = follower.MaxHP = follower.HP = 100000;
        follower.Strength = follower.BaseStrength = 600;
        follower.Dexterity = follower.BaseDexterity = 600;
        owner.HP = 1;
        owner.MKills = 10;
        owner.Resurrections = 1;
    }

    public void Dispose()
    {
        CombatEngine.GroupBroadcastSink = priorBroadcast;
        follower.CombatInputChannel?.Writer.TryComplete();
        session.Dispose();
        SessionContext.Current = priorContext;
        DifficultySystem.CurrentDifficulty = priorDifficulty;
        Pacing.Disabled = priorPacing;
    }

    private static Character Hero(string name)
    {
        var hero = new Character
        {
            Name1 = name, Name2 = name, AI = CharacterAI.Human, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
            Level = 24, BaseMaxHP = 400, HP = 400, MaxHP = 400, Gold = 200, Mental = 80,
            BaseStrength = 80, BaseDefence = 40, BaseDexterity = 50, BaseAgility = 35, BaseConstitution = 20,
            CombatSpeed = CombatSpeed.Instant, AutoLevelUp = false, Location = (int)GameLocation.Dungeons
        };
        foreach (var achievement in AchievementSystem.GetAllAchievements())
            hero.Achievements.Unlock(achievement.Id);
        return hero;
    }

    private static Monster Enemy() => new()
    {
        Name = "Sentry", IsBoss = true, Strength = 1, Level = 20, MaxHP = 1, HP = 1, Experience = 200,
        Gold = 0, IsActive = true
    };

    private async Task<CombatResult> Fight(Monster enemy, bool poisoned, bool withFollower, Character? ally = null, string resurrection = "1")
    {
        if (poisoned) { owner.Poison = 25; owner.PoisonTurns = 2; }
        var keys = new[] { "", resurrection, "", "" }.Concat(Enumerable.Repeat("T", 20));
        var stream = new LineStream(poisoned ? keys : keys.Prepend("D"));
        var engine = new CombatEngine(new TerminalEmulator(stream, output))
        {
            BossContext = new BossCombatContext
            {
                BossData = OldGodsData.GetGodBossData(OldGodType.Maelketh),
                GodType = OldGodType.Maelketh, AttacksPerRound = 2
            }
        };
        engine.SeedRandomForTests(1318);
        CombatEngine.GroupBroadcastSink = (_, build) =>
        {
            string text = UIHelper.StripAnsi(build("en"));
            messages.Add(text);
            if (!text.Contains(Loc.Get("combat.group_leader_turn", follower.DisplayName))) return;
            ++turns;
            if (turns > 12) throw new InvalidOperationException("The surviving party cannot finish.");
            if (turns == 1 && !poisoned)
            {
                // Deterministic lethal hit during the first round. The next
                // round must reach the follower's actual combat input path.
                owner.HP = 0;
                owner.Measles = true;
                follower.CombatInputChannel!.Writer.TryWrite("D");
            }
            else follower.CombatInputChannel!.Writer.TryWrite("A");
        };
        var party = withFollower ? new List<Character> { follower } : new List<Character>();
        if (ally != null) party.Add(ally);
        return await engine.PlayerVsMonsters(owner, new List<Monster> { enemy }, party,
            offerMonkEncounter: false).WaitAsync(TimeSpan.FromSeconds(8));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Carry_TheFollowerFinishesAndTheLeaderPaysForOneDeath(bool poison)
    {
        var enemy = Enemy();
        var result = await Fight(enemy, poison, true);
        Assert.False(enemy.IsAlive);
        Assert.True(turns >= (poison ? 1 : 2));
        Assert.True(follower.IsAlive);
        Assert.True(follower.Experience > 0);
        Assert.Equal(1, follower.MKills);
        Assert.Single(result.DefeatedMonsters);
        Assert.DoesNotContain(result.CombatLog, m => m.StartsWith("Disease damage:"));
        Assert.Equal(0, owner.Resurrections);
        Assert.True(owner.IsAlive);
        Assert.Equal(1, owner.PlaythroughDeaths);
        Assert.Single(messages.Where(m => m.Contains("party fights on", StringComparison.OrdinalIgnoreCase)));
        Assert.Single(messages.Where(m => m.Contains(Loc.Get("combat.group_fell_prevails", owner.DisplayName))));
        string transcript = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
        Assert.Equal(poison ? 1 : 0, transcript.Split(Loc.Get("combat.succumb_wounds")).Length - 1);
    }

    [Theory]
    [InlineData(25, 1, false)]
    [InlineData(26, 1, true)]
    [InlineData(50, 80, false)]
    public async Task Strain_TheFightFloorSurvivesTheLeadersPaidReturn(int floor, int mental, bool lethal)
    {
        owner.Gold = 5000;
        owner.LastDungeonFloor = floor;
        follower.Mental = mental;
        var result = await Fight(Enemy(), true, true, resurrection: "2");
        Assert.True(result.ShouldReturnToTemple);
        Assert.Equal((int)GameLocation.Temple, owner.Location);
        Assert.Equal(floor * GameConfig.MentalFightStrainPerFloor * 100, owner.MentalStrainRemainder);
        Assert.Equal(floor * GameConfig.MentalFightStrainPerFloor * 100, follower.MentalStrainRemainder);
        Assert.Equal(lethal, !follower.IsAlive);
        Assert.Equal(lethal, follower.PendingGroupDeath != null);
        Assert.Equal(mental == 1 && !lethal, follower.PendingMentalRescue);
    }

    [Fact]
    public async Task LastFollower_NoNpcWinAfterTheLastHumanFallsToPoison()
    {
        var ally = Hero("Guard");
        ally.AI = CharacterAI.Computer;
        ally.Strength = ally.BaseStrength = 600;
        ally.Dexterity = ally.BaseDexterity = 600;
        // If the NPC gets a turn, poison ticks even when its attack would miss.
        ally.ApplyStatus(StatusEffect.Poisoned, 3);
        long initial = ally.HP;
        follower.HP = 1;
        follower.ApplyStatus(StatusEffect.Poisoned, 3);
        var enemy = Enemy();
        var result = await Fight(enemy, true, true, ally);
        Assert.True(ally.IsAlive);
        Assert.Equal(initial, ally.HP);
        Assert.False(follower.IsAlive);
        Assert.True(enemy.IsAlive);
        Assert.Empty(result.DefeatedMonsters);
        Assert.Equal(1, owner.PlaythroughDeaths);
    }

    [Fact]
    public async Task Solo_NoFollowerCannotTurnADeathIntoAVictory()
    {
        var enemy = Enemy();
        var result = await Fight(enemy, true, false);
        Assert.True(enemy.IsAlive);
        Assert.Equal(0, turns);
        Assert.Empty(result.DefeatedMonsters);
        Assert.Equal(0, owner.Resurrections);
        Assert.Equal(1, owner.PlaythroughDeaths);
        Assert.DoesNotContain(messages, m => m.Contains("party fights on", StringComparison.OrdinalIgnoreCase));
    }
}
