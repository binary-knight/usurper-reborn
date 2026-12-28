using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ward1321_ThreeEnemyPhasesRegardlessOfFollowerOrder(bool castFirst)
    {
        lead.Context!.InitializeSystems();
        actor.Context!.InitializeSystems();
        follower.HP = follower.MaxHP = 100000;
        follower.Defence = follower.ArmPow = 0;
        var enemy = result.Monsters[0];
        enemy.Strength = 600;
        enemy.Level = 50;
        enemy.HP = enemy.MaxHP = 90000;
        for (int round = 1; round <= 4; round++)
        {
            result.CurrentRound = round;
            engine.AdvancePartyWards(result);
            if (round == 1 && castFirst) CombatEngine.ApplyWardHighestWins(follower, 132, 3);
            await TakeFollowerTurn("D");
            if (round == 1 && !castFirst) CombatEngine.ApplyWardHighestWins(follower, 132, 3);
            Assert.Equal(Math.Max(0, 4 - round), follower.ActiveStatuses.GetValueOrDefault(StatusEffect.Blessed));
            Assert.Equal(round < 4 ? 132 : 0, follower.MagicACBonus);
            int start = Plain(leaderScreen).Length;
            engine.SeedRandomForTests(1318);
            await Combat("MonsterAttacksCompanion", enemy, follower, result, result.Monsters);
            string defense = Loc.Get("combat.damage_vs_defense", "ROLL", 132).Split("ROLL")[1];
            Assert.Equal(round < 4, Plain(leaderScreen)[start..].Contains(defense));
        }
        var all = Plain(screen) + string.Join("", actor.IncomingMessages);
        Assert.Equal(2, all.Split(Loc.GetIn("hu", "status.end_effect_fades", follower.DisplayName, Loc.GetIn("hu", "status.blessed"))).Length);
    }

    [Fact]
    public void Ward1321_SelfAndNpcRenewalsKeepTheLastProtectedTurnAndDoNotDelayPoison()
    {
        var npc = new Character { Name1 = "Ally", Name2 = "Ally", HP = 1000, AI = CharacterAI.Computer };
        result.Teammates.Add(npc);
        foreach (var target in new[] { npc, result.Player })
        {
            target.ApplyStatus(StatusEffect.Poisoned, 2);
            Assert.True(CombatEngine.ApplyWardHighestWins(target, 162, 3));
            target.ProcessStatusEffects(tickWard: false);
            Assert.Equal(1, target.ActiveStatuses[StatusEffect.Poisoned]);
            Assert.True(target.StatusTickDamage > 0);
            Assert.Equal(3, target.ActiveStatuses[StatusEffect.Blessed]);
        }
        engine.AdvancePartyWards(result);
        Assert.True(CombatEngine.ApplyWardHighestWins(result.Player, 162, 3));
        engine.AdvancePartyWards(result);
        Assert.False(CombatEngine.ApplyWardHighestWins(npc, 132, 3));
        npc.ApplyStatus(StatusEffect.Defending, 1);
        npc.ProcessStatusEffects(tickWard: false);
        Assert.Equal(162, npc.MagicACBonus);
        Assert.Equal(1, npc.ActiveStatuses[StatusEffect.Blessed]);
        Assert.False(npc.HasStatus(StatusEffect.Poisoned));
        engine.AdvancePartyWards(result);
        Assert.Equal(0, npc.MagicACBonus);
        Assert.True(CombatEngine.ApplyWardHighestWins(npc, 132, 3));
        Assert.Equal(1, result.Player.ActiveStatuses[StatusEffect.Blessed]);
        engine.AdvancePartyWards(result);
        Assert.Equal(0, result.Player.MagicACBonus);
        Assert.Equal(132, npc.MagicACBonus);
        // PvP and the world boss keep their own per-turn clock.
        npc.ProcessStatusEffects();
        Assert.Equal(1, npc.ActiveStatuses[StatusEffect.Blessed]);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void Weapon1321_BlessingKeepsItsLabelWhileShortBonusesCountDown(string lang)
    {
        using var _ = Loc.RenderLanguage(lang);
        var who = result.Player;
        who.AddSlotBonus(BonusSlot.Attack, "weapon", 22, 999);
        who.AddSlotBonus(BonusSlot.Defense, "brief", 11, 3);
        who.TickSlotBonuses();
        string summary = CombatEngine.BuildPlayerBuffSummary(who);
        Assert.Contains($"+22({Loc.Get("combat.whole_fight")})", summary);
        Assert.Contains("+11(2)", summary);
        Assert.DoesNotContain("998", summary);
        Assert.InRange(TextWidth.Width(summary), 1, 57);
        who.AddSlotBonus(BonusSlot.Attack, "short", 30, 1);
        Assert.Contains("+30(1)", CombatEngine.BuildPlayerBuffSummary(who));
        who.TickSlotBonuses();
        Assert.Contains($"+22({Loc.Get("combat.whole_fight")})", CombatEngine.BuildPlayerBuffSummary(who));
        who.ClearSlotBonusesForFightStart();
        Assert.Equal("", CombatEngine.BuildPlayerBuffSummary(who));
    }
}
