using System;
using System.IO;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(false, 1, 30)]
    [InlineData(false, 3, 492)]
    [InlineData(true, 1, 30)]
    [InlineData(true, 3, 250)]
    public async Task LeaderAid_OnlyTheReceiptReachesBothFollowersBeforeTheBurn(bool mana, int count, int amount)
    {
        lead.Context!.InitializeSystems();
        var captain = result.Player;
        captain.Healing = mana ? 0 : 43;
        captain.ManaPotions = mana ? 43 : 0;
        captain.Level = 26;
        follower.Healing = follower.ManaPotions = 8;
        follower.Class = CharacterClass.Cleric;
        result.Monsters[0].Level = 1;
        result.Teammates.RemoveAt(1); // The third session watches without acting.
        var input = new LineStream(new[] { "H", "1", "1", count == 1 ? "1" : "F", "D" }, i =>
        {
            if (i == 4) throw new IOException("next round");
            if (i != 0) return;
            follower.MaxHP = 781;
            follower.HP = mana ? 781 : 781 - amount;
            follower.MaxMana = 500;
            follower.Mana = mana ? 500 - amount : 500;
            follower.ApplyStatus(StatusEffect.Burning, 1);
        });
        long burn = 0, hp = 0, mp = 0;
        screen.OnWrite = _ =>
        {
            if (!follower.IsAwaitingCombatInput) return;
            screen.OnWrite = null;
            burn = follower.StatusTickDamage;
            hp = follower.HP;
            mp = follower.Mana;
            follower.CombatInputChannel!.Writer.TryWrite("D");
        };
        var fight = new CombatEngine(new TerminalEmulator(input, leaderScreen));
        fight.SeedRandomForTests(1318);
        var end = await Assert.ThrowsAsync<IOException>(() =>
            fight.PlayerVsMonsters(captain, result.Monsters, result.Teammates, offerMonkEncounter: false));
        Assert.Equal("next round", end.Message);
        Assert.Equal(43 - count, mana ? captain.ManaPotions : captain.Healing);
        Assert.Equal(8, follower.Healing);
        Assert.Equal(8, follower.ManaPotions);
        Assert.True(burn > 0);
        Assert.Equal(781 - burn, hp);
        Assert.Equal(500, mp);
        string recovery = mana ? "combat.aid_recover_mp" : "combat.aid_recover_hp";
        Assert.Contains(Loc.Get(recovery, "scout", amount), Plain(leaderScreen));
        void Check(string text, string lang, string next)
        {
            string gift = count > 1
                ? Loc.GetIn(lang, mana ? "combat.aid_give_mana_potions_third" : "combat.aid_give_heal_potions_third", "captain", count, "scout")
                : Loc.GetIn(lang, mana ? "combat.aid_give_mana_potion_third" : "combat.teammate_gives_potion", "captain", "scout");
            string healed = Loc.GetIn(lang, recovery, "scout", amount);
            int gave = text.IndexOf(gift, StringComparison.Ordinal);
            int restored = text.IndexOf(healed, StringComparison.Ordinal);
            Assert.True(gave >= 0 && gave < restored && restored < text.IndexOf(next, StringComparison.Ordinal), text);
            Assert.Equal(restored, text.LastIndexOf(healed, StringComparison.Ordinal));
            foreach (string key in new[] { "combat.choose_aid", "combat.choose_target", "combat.aid_use_one_potion" })
                Assert.DoesNotContain(Loc.GetIn(lang, key), text);
        }
        Check(Plain(screen), "hu", Loc.GetIn("hu", "status.tick_burn", "scout", burn));
        Check(UIHelper.StripAnsi(string.Join("\n", observer.IncomingMessages)), "fr",
            Loc.GetIn("fr", "combat.group_leader_turn", "scout"));
    }
}
