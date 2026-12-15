using System;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private async Task TakeFollowerTurn(string key)
    {
        var turn = Turn();
        Assert.True(follower.IsAwaitingCombatInput);
        Assert.True(follower.CombatInputChannel!.Writer.TryWrite(key));
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(follower.IsAwaitingCombatInput);
    }

    private static string PotionPreview(string name, bool mana = false) =>
        Loc.GetIn("hu", "combat.follower_aid_preview", Loc.GetIn("hu", "combat.follower_aid_one",
            Loc.GetIn("hu", mana ? "world_boss.mana_potion" : "world_boss.healing_potion")), name);

    [Theory]
    [InlineData(CharacterClass.Paladin, 953)]
    [InlineData(CharacterClass.Paladin, 952)]
    [InlineData(CharacterClass.Barbarian, 953)]
    [InlineData(CharacterClass.Cleric, 953)]
    public async Task FollowerAid_OnePotionFromGiverToLowestHealthAlly(CharacterClass role, int hp)
    {
        lead.Context!.InitializeSystems();
        follower.Class = role;
        follower.MaxHP = 953;
        follower.HP = hp;
        follower.Healing = 43;
        follower.ManaPotions = 1;
        follower.Mana = follower.MaxMana = 200;
        result.Player.HP = 727;
        result.Player.MaxHP = 1490;
        var patient = result.Teammates[1];
        patient.HP = 189;
        patient.MaxHP = 685;
        patient.Healing = 8;
        await TakeFollowerTurn("h");
        Assert.Contains(PotionPreview("healer"), Plain(screen));
        Assert.Equal(42, follower.Healing);
        Assert.Equal(1, follower.ManaPotions);
        Assert.Equal(200, follower.Mana);
        Assert.Equal(hp, follower.HP);
        Assert.Equal(727, result.Player.HP);
        Assert.Equal(8, patient.Healing);
        Assert.True(patient.HP > 189);
        Assert.Equal(1, follower.Statistics.TotalHealingPotionsUsed);
        Assert.Equal(0, result.Player.Statistics.TotalHealingPotionsUsed);
        Assert.Equal(1000, result.Monsters[0].HP);
        Assert.Contains(Loc.GetIn("fr", "combat.teammate_gives_potion", "scout", "healer"),
            string.Join("\n", observer.IncomingMessages));
    }

    [Fact]
    public async Task FollowerAid_TrainedClericCastsOnTheWoundedAllyEvenWhenMoreWounded()
    {
        lead.Context!.InitializeSystems();
        LearnSupportSpells(follower);
        follower.Spell.Add(new() { false });
        follower.Spell.Add(new() { false });
        follower.Spell.Add(new() { true }); // Cure Wounds
        follower.HP = 10;
        follower.Healing = 43;
        var patient = result.Teammates[1];
        patient.HP = 189;
        patient.MaxHP = 685;
        long cost = SpellSystem.CalculateManaCost(SpellSystem.GetSpellInfo(follower.Class, 5), follower);
        await TakeFollowerTurn("H");
        Assert.DoesNotContain(PotionPreview("healer"), Plain(screen));
        Assert.Equal(43, follower.Healing);
        Assert.Equal(500 - cost, follower.Mana);
        Assert.Equal(10, follower.HP);
        Assert.Equal(310, result.Player.HP);
        Assert.True(patient.HP > 189);
        Assert.Equal(1000, result.Monsters[0].HP);
    }

    [Fact]
    public async Task FollowerAid_ManaPotionReachesTheLeaderWithoutATargetPrompt()
    {
        lead.Context!.InitializeSystems();
        var captain = result.Player;
        captain.MaxMana = 200;
        captain.Mana = 170;
        captain.HP = captain.MaxHP;
        result.Teammates[1].HP = result.Teammates[1].MaxHP;
        follower.Healing = 3;
        follower.ManaPotions = 5;
        follower.MaxMana = 200;
        follower.Mana = 0;
        await TakeFollowerTurn("H");
        Assert.Contains(PotionPreview("captain", true), Plain(screen));
        Assert.Equal(4, follower.ManaPotions);
        Assert.Equal(3, follower.Healing);
        Assert.Equal(0, follower.Mana);
        Assert.Equal(200, captain.Mana);
        Assert.Equal(1000, result.Monsters[0].HP);
        Assert.Contains(Loc.Get("combat.aid_recover_mp", "captain", 30), string.Join("\n", lead.IncomingMessages));
    }

    [Theory]
    [InlineData("self")]
    [InlineData("no supplies")]
    [InlineData("wrong potion")]
    [InlineData("detached")]
    [InlineData("mana lost")]
    public async Task FollowerAid_UnavailableOrChangedOfferRetriesOnTheSameTurn(string reason)
    {
        lead.Context!.InitializeSystems();
        var patient = result.Teammates[1];
        follower.Healing = 3;
        if (reason == "self") patient.HP = result.Player.HP = 400;
        if (reason is "no supplies" or "wrong potion") follower.Healing = 0;
        if (reason == "wrong potion") follower.ManaPotions = 1;
        if (reason == "mana lost") LearnSupportSpells(follower);
        if (reason == "detached")
        {
            TrackVisit();
            // The actor here is the other session. The original target rejoins on a fresh channel.
            patient.Healing = 3;
            follower.HP = 50;
        }
        var actor = reason == "detached" ? patient : follower;
        var turn = Combat("ProcessGroupedPlayerTurn", actor, result.Player, result.Monsters, result);
        Assert.True(actor.IsAwaitingCombatInput);
        if (reason == "detached") LeaveAndRejoin();
        if (reason == "mana lost") follower.Mana = 0;
        var before = (actor.Healing, actor.ManaPotions, actor.Mana, actor.HP, follower.HP);
        var channel = actor.CombatInputChannel!;
        Assert.True(channel.Writer.TryWrite("H"));
        await channel.Writer.WriteAsync("D").AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(actor.IsDefending);
        Assert.Equal(before, (actor.Healing, actor.ManaPotions, actor.Mana, actor.HP, follower.HP));
        Assert.Equal(reason == "self" ? 400 : 310, result.Player.HP);
        Assert.Equal(1000, result.Monsters[0].HP);
        Assert.False(channel.Reader.TryRead(out _));
        if (reason != "detached")
            Assert.Contains(Loc.GetIn("hu", "combat.follower_aid_unavailable"), Plain(screen));
    }
}
