using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private static TemporaryBlessing Pray1321(Character who, PlayerSession session)
    {
        var before = SessionContext.Current;
        try
        {
            SessionContext.Current = session.Context;
            Assert.True(GodRegistry.SetWorshippedGod(who, "Solarius"));
            return Assert.IsType<TemporaryBlessing>(session.Context!.DivineBlessing.GrantPrayerBlessing(who));
        }
        finally { SessionContext.Current = before; }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    public async Task PrayerXP1321_OnlyOwnersSessionBeforePartyAndTraining(bool captain, bool scout, bool expired)
    {
        lead.Context!.InitializeSystems();
        actor.Context!.InitializeSystems();
        observer.Context!.InitializeSystems();
        var other = result.Teammates[1];
        foreach (var who in result.Teammates.Append(result.Player))
        {
            who.Level = 40;
            who.AutoLevelUp = false;
            who.Experience = 0;
        }
        try
        {
            if (captain) Pray1321(result.Player, lead);
            var own = scout ? Pray1321(follower, actor) : null;
            if (expired) own!.ExpiresAt = DateTime.Now.AddMinutes(-1);
            // Even a matching name in the wrong session cannot grant the bonus.
            if (!scout) Pray1321(follower, lead);
            follower.Team = follower.HQLevelsTeam = "Scouts";
            follower.HQTrainingLevel = 2;
            var m = result.Monsters[0];
            m.Level = 40;
            m.Experience = 1537;
            result.DefeatedMonsters.Add(m);
            long xp = WorldEventSystem.Instance.GetAdjustedXP(m.Experience);
            xp = (long)(xp * (DifficultySystem.GetExperienceMultiplier(DifficultySystem.CurrentDifficulty) * GameConfig.XPMultiplier));
            long bonus = own != null && !expired ? (long)(xp * own.XPBonus / 100f) : 0;
            var asLeader = actor.Context.DivineBlessing.GetBlessings(follower);
            Assert.Equal(bonus, asLeader.CombatXPBonus(xp));
            await Combat("DistributeGroupRewards", result, xp, 0L);
            Assert.Equal((long)Math.Round((long)((xp + bonus) * 1.15) * 1.10), follower.Experience);
            Assert.Equal((long)(xp * 1.15), other.Experience);
            string notice = Loc.GetIn("hu", "combat.divine_favor", "Solarius", bonus.ToString());
            var messages = string.Join(" ", actor.IncomingMessages);
            Assert.Equal(bonus > 0, messages.Contains(notice));
            Assert.DoesNotContain("Solarius", string.Join(" ", observer.IncomingMessages));
            Assert.Same(lead.Context, SessionContext.Current);

            // Now lead on the same character and session. The receipt is the increment
            // before the 15% team bonus and personal Training Grounds in either role.
            var victory = new CombatResult { Player = follower, Outcome = CombatOutcome.Victory, Teammates = new() };
            victory.DefeatedMonsters.Add(m);
            follower.RemoteTerminal = null;
            actor.IsGroupFollower = false;
            SessionContext.Current = actor.Context;
            try
            {
                using var output = new MemoryStream();
                var fight = new CombatEngine(new TerminalEmulator(new LineStream(Enumerable.Repeat("P", 30)), output));
                fight.SeedRandomForTests(7);
                typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(fight, follower);
                await (Task)typeof(CombatEngine).GetMethod("HandleVictoryMultiMonster", Private)!
                    .Invoke(fight, new object[] { victory, false })!;
                Assert.Equal((long)Math.Round((xp + bonus) * 1.10), victory.ExperienceGained);
                Assert.Equal(bonus > 0, Plain(output).Contains(notice));
            }
            finally { SessionContext.Current = lead.Context; }
        }
        finally
        {
            GodRegistry.SetWorshippedGod(follower, null);
            GodRegistry.SetWorshippedGod(result.Player, null);
        }
    }

    private async Task<string> TempleScreen1321(string keys, bool status)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new MemoryStream(Encoding.UTF8.GetBytes(keys)), output);
        var temple = new TempleLocation(terminal, null!, GodSystemSingleton.Instance);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(temple, result.Player);
        if (status)
            await (Task)typeof(BaseLocation).GetMethod("ShowStatus", Private)!.Invoke(temple, null)!;
        else
            await (Task)typeof(TempleLocation).GetMethod("ProcessGoldSacrifice", Private)!
                .Invoke(temple, new object[] { GodSystemSingleton.Instance.GetGod("Solarius")!, false })!;
        terminal.StreamWriterInternal?.Flush();
        return Plain(output);
    }

    [Fact]
    public async Task PrayerStatus1321_LoneBuffIncludesEffectsAndMinutesThenDisappears()
    {
        lead.Context!.InitializeSystems();
        try
        {
            var b = Pray1321(result.Player, lead);
            b.ExpiresAt = DateTime.Now.AddMinutes(82.5);
            string keys = new string('\n', 25);
            string shown = await TempleScreen1321(keys, true);
            Assert.Contains(Loc.Get("blessing.timed", b.Name, 83), shown);
            Assert.Contains(Loc.Get("blessing.personal_xp", b.XPBonus), shown);
            Assert.Contains(Loc.Get("blessing.swing_damage", b.DamageBonus), shown);
            Assert.Contains(Loc.Get("blessing.hit_cut", b.DefenseBonus), shown);
            b.ExpiresAt = DateTime.Now.AddSeconds(-1);
            Assert.DoesNotContain(b.Name, await TempleScreen1321(keys, true));
        }
        finally { GodRegistry.SetWorshippedGod(result.Player, null); }
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(100, true)]
    [InlineData(1000, true)]
    public async Task PrayerOffer1321_WarnsOnlyForReplacementBeforeDecline(int amount, bool replaces)
    {
        lead.Context!.InitializeSystems();
        try
        {
            var b = Pray1321(result.Player, lead);
            b.ExpiresAt = DateTime.Now.AddMinutes(81.5);
            result.Player.Gold = 1100;
            string shown = await TempleScreen1321($"{amount}\nN\n", false);
            int warning = shown.IndexOf(b.Name, StringComparison.Ordinal);
            int confirm = shown.IndexOf(Loc.Get("temple.confirm_sacrifice_gold", amount, "Solarius"), StringComparison.Ordinal);
            Assert.True(confirm >= 0, shown);
            Assert.Equal(replaces, warning >= 0 && warning < confirm);
            Assert.Equal(1100, result.Player.Gold);
            var current = DivineBlessingSystem.Instance.GetBlessings(result.Player);
            Assert.Equal(b.ExpiresAt, current.TemporaryBlessingExpires);
            Assert.Equal(b.XPBonus, current.TemporaryXPBonus);
        }
        finally { GodRegistry.SetWorshippedGod(result.Player, null); }
    }
}
