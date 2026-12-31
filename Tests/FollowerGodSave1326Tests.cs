using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>In a group the leader alone decides whether an Old God is saved.</summary>
public partial class GroupCombat1318Tests
{
    private Monster GodToSave1326()
    {
        lead.Context!.InitializeSystems();
        actor.Context!.InitializeSystems();
        StoryProgressionSystem.Instance.CollectArtifact(ArtifactType.SoulweaversLoom);
        follower.Chivalry = result.Player.Chivalry = 1000;
        follower.Darkness = result.Player.Darkness = 0;
        engine.SeedRandomForTests(1326);
        engine.BossContext = new BossCombatContext
        {
            GodType = OldGodType.Veloura, BossData = OldGodsData.GetGodBossData(OldGodType.Veloura),
            AttacksPerRound = 1, CanSave = true
        };
        var god = new Monster { Name = "Veloura", Level = 40, HP = 400, MaxHP = 1000, IsBoss = true, IsActive = true };
        result.Monsters = new List<Monster> { god };
        return god;
    }

    [Theory]
    [InlineData("V")]
    [InlineData(" v ")]
    public async Task FollowerGodSave1326_TheKeyNeitherSavesNorAttacks_AndTheTurnStaysOpen(string key)
    {
        var god = GodToSave1326();
        var turn = Turn();
        Assert.True(follower.IsAwaitingCombatInput);
        Assert.True(follower.CombatInputChannel!.Writer.TryWrite(key));
        // the channel holds one line: this one is taken only once the first was read
        await follower.CombatInputChannel.Writer.WriteAsync("D").AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(engine.BossContext!.BossSaved, Plain(screen));
        Assert.Equal(400, god.HP);
        Assert.Contains(Loc.GetIn("hu", "combat.invalid_action"), Plain(screen));
        Assert.True(follower.IsDefending, "the second key, defend, is the follower's action of this turn");
    }

    [Fact]
    public void FollowerGodSave1326_TheKeyIsNoSaveInAFollowersInput()
    {
        GodToSave1326();
        Assert.NotEqual(CombatActionType.BossSave, TurnChoice1321("V").Type);
    }

    [Theory]
    [InlineData("ShowDungeonCombatMenuBBS", "combat.save_label", " [V]")]
    [InlineData("ShowDungeonCombatMenuScreenReader", "combat.menu_save_boss", "")]
    [InlineData("ShowDungeonCombatMenuStandard", "combat.save_boss_short", "[V] ")]
    public void FollowerGodSave1326_TheMenuNamesTheKeyToTheLeaderAlone(string method, string label, string key)
    {
        GodToSave1326();
        string Menu(Character who, bool isFollower)
        {
            leaderScreen.SetLength(0);
            typeof(CombatEngine).GetMethod(method, Private)!.Invoke(engine, new object[]
                { who, false, false, new List<(string key, string name, bool available)>(), isFollower, GodDomain.None });
            return Plain(leaderScreen);
        }
        string line = key + Loc.GetIn("en", label);
        Assert.Contains(line, Menu(result.Player, false));
        Assert.DoesNotContain(line, Menu(follower, true));
    }

    [Fact]
    public async Task FollowerGodSave1326_TheLeaderStillSavesTheGod()
    {
        var god = GodToSave1326();
        var hero = result.Player;
        typeof(CombatEngine).GetField("terminal", Private)!.SetValue(engine,
            new TerminalEmulator(new MemoryStream(Encoding.UTF8.GetBytes("V\n")), leaderScreen));
        var asked = (Task<(CombatAction action, bool enableAutoCombat)>)Combat("GetPlayerActionMultiMonster", hero, result.Monsters, result);
        var (action, _) = await asked.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(CombatActionType.BossSave, action.Type);
        await Combat("ProcessPlayerActionMultiMonster", action, hero, result.Monsters, result);
        Assert.True(engine.BossContext!.BossSaved, Plain(leaderScreen));
        Assert.Equal(0, god.HP);
    }
}
