using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Channels;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private void LeaveDungeon()
    {
        var dungeon = new DungeonLocation();
        typeof(DungeonLocation).GetMethod("CleanupGroupFollower", Private)!.Invoke(dungeon,
            new object[] { follower, follower.RemoteTerminal!, actor, lead, dungeon });
    }

    private void TrackVisit()
    {
        lead.Context!.Archetype = new ArchetypeTracker();
        lead.Context.MetaProgression = new MetaProgressionSystem("test-visit-1318");
        lead.Context.Story = new StoryProgressionSystem();
        var fights = (Dictionary<Character, CombatEngine.FollowerFight>)typeof(CombatEngine)
            .GetField("followerFights", Private)!.GetValue(engine)!;
        var original = new CombatEngine.FollowerFight(follower);
        fights.Add(follower, original);
        original.Begin();
    }

    [Fact]
    public async Task QuitDuringLoot_ClearsOnlyTheDepartingFightsTemporaryEffects()
    {
        TrackVisit();
        var first = follower.ActiveFollowerFight!;
        var term = follower.RemoteTerminal;
        result.Player.Class = CharacterClass.Sage;
        engine.ApplySagePartyWard(result.Player, new SpellSystem.SpellResult
        {
            SpecialEffect = "shadow", Duration = 999, ProtectionBonus = 38
        }, result);
        Assert.True(follower.HasStatus(StatusEffect.Blur));
        Assert.True(follower.MagicACBonus > 0);
        follower.HasOceanMemory = true;
        follower.ApplyStatus(StatusEffect.Stunned, 3);
        follower.ApplyStatus(StatusEffect.Poisoned, 4);
        follower.EmpathicLinkCaster = result.Player;
        follower.EmpathicLinkRounds = 2;

        var loop = Follow();
        var offer = Offer(Plate());
        Assert.True(follower.IsAwaitingCombatInput);
        Assert.True(input.Lines.Writer.TryWrite("Q"));
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
        LeaveDungeon();
        Assert.False(await offer.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(follower.HasStatus(StatusEffect.Blur));
        Assert.Equal(0, follower.MagicACBonus);
        Assert.False(follower.HasOceanMemory);
        Assert.False(follower.HasStatus(StatusEffect.Stunned));
        Assert.Null(follower.EmpathicLinkCaster);
        Assert.Equal(4, follower.ActiveStatuses[StatusEffect.Poisoned]);
        Assert.True(result.Player.HasStatus(StatusEffect.Blur));

        follower.RemoteTerminal = term;
        follower.CombatInputChannel = Channel.CreateBounded<string>(1);
        var second = new CombatEngine.FollowerFight(follower);
        second.Begin();
        follower.ApplyStatus(StatusEffect.Blur, 5);
        first.Finish();
        Assert.Equal(5, follower.ActiveStatuses[StatusEffect.Blur]);
        second.Finish();
        Assert.False(follower.HasStatus(StatusEffect.Blur));
    }

    [Fact]
    public void OldBossRounds_DoNotTickOrCloseNextVisitsCooldownAndRations()
    {
        var first = new CombatEngine.FollowerFight(follower);
        first.Begin();
        follower.PotionCooldownRounds = 3;
        first.Tick();
        Assert.Equal(2, follower.PotionCooldownRounds);
        var term = follower.RemoteTerminal;
        LeaveDungeon();
        follower.RemoteTerminal = term;
        follower.CombatInputChannel = Channel.CreateBounded<string>(1);
        var second = new CombatEngine.FollowerFight(follower);
        second.Begin();
        follower.PotionCooldownRounds = 4;
        first.Tick();
        first.EndRations();
        first.Finish();
        Assert.True(follower.IronRationsFightOpen);
        Assert.Equal(4, follower.PotionCooldownRounds);
        second.Finish();
        Assert.False(follower.IronRationsFightOpen);
        Assert.Equal(0, follower.PotionCooldownRounds);
    }

    [Fact]
    public async Task FullReplyQueue_DoesNotBlockQuit()
    {
        follower.IsAwaitingCombatInput = true;
        var channel = follower.CombatInputChannel!;
        Assert.True(channel.Writer.TryWrite("D"));
        var loop = Follow();
        input.Lines.Writer.TryWrite("A");
        input.Lines.Writer.TryWrite("Q");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
        LeaveDungeon();
        Assert.True(channel.Reader.TryRead(out string? answer));
        Assert.Equal("D", answer);
        Assert.False(channel.Reader.TryRead(out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DepartedFollower_IsNeitherANpcNorAPayeeOnReentry(bool rejoin)
    {
        var second = result.Teammates[1];
        var term = follower.RemoteTerminal;
        TrackVisit();
        LeaveDungeon();
        if (rejoin)
        {
            follower.RemoteTerminal = term;
            follower.CombatInputChannel = Channel.CreateBounded<string>(1);
        }
        follower.Gold = follower.Experience = second.Gold = 0;
        result.Player.Gold = 600;
        result.DefeatedMonsters.Add(result.Monsters[0]);
        await Combat("DistributeGroupRewards", result, 300L, 600L);
        Assert.DoesNotContain(follower, result.Teammates);
        Assert.Equal(0, follower.Gold);
        Assert.Equal(0, follower.Experience);
        Assert.Equal(300, second.Gold);
        Assert.Equal(300, result.Player.Gold);
    }

    [Theory]
    [InlineData("turn")]
    [InlineData("primary")]
    [InlineData("winner")]
    public async Task QuitDuringPrompt_CancelsActionAndLoot(string prompt)
    {
        result.Teammates.RemoveAt(1);
        var loop = Follow();
        var task = prompt switch
        {
            "primary" => Combat("DisplayEquipmentDrop", Plate(), result.Monsters[0], follower),
            "winner" => Combat("PromptLootWinner", Plate(), result.Monsters[0], follower, follower.RemoteTerminal!),
            _ => Turn()
        };
        Assert.True(follower.IsAwaitingCombatInput);
        input.Lines.Writer.TryWrite("Q");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
        LeaveDungeon();
        await task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(follower.Inventory);
        Assert.Null(follower.GetEquipment(EquipmentSlot.Body));
        Assert.Equal(1000, result.Monsters[0].HP);
        if (prompt != "winner") Assert.DoesNotContain(follower, result.Teammates);
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.loot_timed_out"), Plain(screen));
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.loot_timed_out_taken"), Plain(screen));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Departure_SettlesOriginalFightBeforeNewBuffsAndCombat(bool died)
    {
        var leader = result.Player;
        using var session = new SessionContext
        {
            Engine = new GameEngine(), Player = leader, Username = lead.Username, OutputStream = leaderScreen
        };
        SessionContext.Current = session;
        session.InitializeSystems();
        leader.BaseMaxHP = leader.MaxHP;
        leader.SmokeBombs = 1;
        follower.FoodBuffType = 3;
        follower.FoodBuffValue = 0.15f;
        follower.FoodBuffCombats = follower.SongBuffCombats = follower.WellRestedCombats = 5;
        follower.SongBuffType = 4;
        var term = follower.RemoteTerminal;
        long baseHP = follower.MaxHP;
        var roster = new List<Character> { follower };
        bool departed = false;
        var lines = new LineStream(Enumerable.Repeat("R", 12), i =>
        {
            if (i != 0) return;
            Assert.True(follower.IronRationsFightOpen);
            Assert.True(follower.MaxHP > baseHP);
            follower.PotionCooldownRounds = 3;
            if (died)
            {
                follower.HP = 0;
                GroupFollowerDeath.Mark(follower, "Ogre");
                Assert.Equal(4, follower.FoodBuffCombats);
                Assert.Equal(0, follower.HP);
            }
            LeaveDungeon();
            roster.Clear();
            Assert.False(follower.IronRationsFightOpen);
            Assert.Equal(baseHP, follower.MaxHP);
            Assert.Equal(4, follower.FoodBuffCombats);
            Assert.Equal(4, follower.SongBuffCombats);
            Assert.Equal(4, follower.WellRestedCombats);
            Assert.Equal(0, follower.PotionCooldownRounds);
            // Reuse the same character and terminal in a new visit.
            follower.HP = baseHP;
            follower.PendingGroupDeath = null;
            follower.RemoteTerminal = term;
            follower.CombatInputChannel = Channel.CreateBounded<string>(1);
            follower.FoodBuffCombats = 6;
            follower.SongBuffCombats = 7;
            follower.WellRestedCombats = 8;
            follower.PotionCooldownRounds = 9;
            follower.BeginIronRationsFight();
            follower.ApplyStatus(StatusEffect.Stunned, 3);
            departed = true;
        });
        var battle = new CombatEngine(new TerminalEmulator(lines, new MemoryStream()));
        battle.SeedRandomForTests(121);
        var ended = await battle.PlayerVsMonsters(leader, result.Monsters, roster, offerMonkEncounter: false)
            .WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(departed);
        Assert.Equal(CombatOutcome.PlayerEscaped, ended.Outcome);
        Assert.DoesNotContain(follower, ended.Teammates);
        Assert.True(follower.IronRationsFightOpen);
        Assert.True(follower.MaxHP > baseHP);
        Assert.Equal(6, follower.FoodBuffCombats);
        Assert.Equal(7, follower.SongBuffCombats);
        Assert.Equal(8, follower.WellRestedCombats);
        Assert.Equal(9, follower.PotionCooldownRounds);
        Assert.True(follower.HasStatus(StatusEffect.Stunned));
    }
}
