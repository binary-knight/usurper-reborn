using System;
using System.IO;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private static void WoundTroll(Character player)
    {
        player.Race = CharacterRace.Troll;
        player.Chivalry = 1000;
        player.Darkness = 0;
        player.BaseConstitution = player.Constitution = 10;
        player.HP = 1145;
        player.BaseMaxHP = player.MaxHP = 1599;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoundOpening_BothTrollsRecoverBeforeTheLeaderChooses(bool gear)
    {
        lead.Context!.InitializeSystems();
        WoundTroll(result.Player);
        WoundTroll(follower);
        if (gear)
        {
            var item = new Equipment { Name = "Regen", Slot = EquipmentSlot.Body, MinLevel = 1, IsIdentified = true, HPRegen = 8 };
            follower.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(item);
        }
        typeof(CombatEngine).GetMethod("RegeneratePartyAtRoundEnd", Private)!.Invoke(engine, new object[] { result.Player });
        long before = gear ? 1157 : 1145;
        Assert.Equal(before, follower.HP);
        var term = new TerminalEmulator(new LineStream(new[] { "D" }, _ => throw new IOException("first prompt")), leaderScreen);
        var fight = new CombatEngine(term);
        fight.SeedRandomForTests(1318);
        var end = await Assert.ThrowsAsync<IOException>(() =>
            fight.PlayerVsMonsters(result.Player, result.Monsters, result.Teammates, offerMonkEncounter: false));
        Assert.Equal("first prompt", end.Message);
        Assert.Equal(1239, result.Player.HP);
        Assert.Equal(before + 94, follower.HP);
        Assert.Contains(Loc.Get("combat.troll_regen_third", "scout", 31), Plain(leaderScreen));
        Assert.Contains(Loc.Get("combat.blessed_aura_third", "scout", 63), Plain(leaderScreen));
        string feed = string.Join("\n", actor.IncomingMessages);
        Assert.Contains(Loc.GetIn("hu", "combat.troll_regen_third", "scout", 31), feed);
        Assert.Contains(Loc.GetIn("hu", "combat.blessed_aura_third", "captain", 63), feed);
    }

    [Fact]
    public void RoundOpening_FollowsTheCharacterThroughASwapAndSkipsNonPlayersAndTheFallen()
    {
        lead.Context!.Alignment = new AlignmentSystem();
        var captain = result.Player;
        WoundTroll(follower);
        var npc = new Character();
        WoundTroll(npc);
        var other = result.Teammates[1];
        WoundTroll(other);
        other.Race = CharacterRace.Human;
        captain.HP = 0;
        engine.RegeneratePlayersAtRoundStart(captain, new() { captain, follower, follower, other, npc });
        Assert.Equal(0, captain.HP);
        Assert.Equal(1239, follower.HP);
        Assert.Equal(1208, other.HP);
        Assert.Equal(1145, npc.HP);

        captain.RemoteTerminal = follower.RemoteTerminal;
        follower.RemoteTerminal = null;
        WoundTroll(captain);
        other.HP = 0;
        engine.RegeneratePlayersAtRoundStart(follower, new() { captain, other });
        Assert.Equal(1333, follower.HP);
        Assert.Equal(1239, captain.HP);
        Assert.Equal(0, other.HP);
        captain.HP = 1567;
        follower.HP = follower.MaxHP;
        engine.RegeneratePlayersAtRoundStart(follower, new() { captain });
        Assert.Equal(1599, captain.HP);
        Assert.Equal(1599, follower.HP);
        Assert.Contains(Loc.Get("combat.blessed_aura_third", "captain", 1), Plain(leaderScreen));
    }

    [Fact]
    public void RoundOpening_SkipsADepartedVisitAndRespectsTheFollowersShrine()
    {
        TrackVisit();
        lead.Context!.Alignment = new AlignmentSystem();
        WoundTroll(follower);
        LeaveAndRejoin();
        var other = result.Teammates[1];
        other.Race = CharacterRace.Human;
        other.AttunedShrineId = "terravok";
        other.AttunedShrineExpiresUtc = DateTime.MaxValue;
        other.AttunedShrineExpiresGameDay = int.MaxValue;
        engine.RegeneratePlayersAtRoundStart(result.Player, new() { follower, other });
        Assert.Equal(1145, follower.HP);
        Assert.Equal(310 + (long)GameConfig.ShrineTerravokHpRegenPerRound, other.HP);
    }
}
