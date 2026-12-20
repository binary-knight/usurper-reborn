using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private static string ClearText1321(string s) =>
        Regex.Replace(UIHelper.StripAnsi(s), @"\s+", " ").Trim();

    [Fact]
    public void PartyIntro1321_BothFollowersSeeTheEntireLivingPartyOnce()
    {
        result.Teammates.Add(new Character { Name2 = "Ally", AI = CharacterAI.Computer, HP = 5 });
        result.Teammates.Add(new Character { Name2 = "Fallen", HP = 0 });
        engine.BroadcastGroupIntroduction(result, result.Monsters);
        foreach (var session in new[] { actor, observer })
        {
            string view = ClearText1321(Assert.Single(session.IncomingMessages));
            string lang = session.Context!.Language;
            Assert.Contains(Loc.GetIn(lang, "combat.party_label"), view);
            Assert.DoesNotContain(Loc.GetIn(lang, "combat.fighting_alongside"), view);
            foreach (string name in new[] { "captain", "scout", "healer", "Ally" })
                Assert.Equal(1, view.Split(name).Length - 1);
            Assert.DoesNotContain("Fallen", view);
        }
    }

    [Theory]
    [InlineData("red", "en", "captain", false)]
    [InlineData("bright_red", "hu", "scout", false)]
    [InlineData("gray", "fr", "captain", true)]
    [InlineData("bright_cyan", "en", "scout", true)]
    public void PartyHit1321_ColoredMonsterAttackNamesTheDefenderIncludingWrappedSpans(string color,
        string lang, string defender, bool wrap)
    {
        var term = lead.Context!.Terminal;
        string monster = wrap ? string.Join(" ", Enumerable.Repeat("Molten Guardian", 6)) : "Fire Elemental";
        term.StartCapture();
        var rec = Loc.BeginRecording();
        try
        {
            term.SetColor(color);
            var hit = Loc.Get("combat.msg.monster.heavy.1", "bright_red", monster);
            foreach (var row in CombatMessages.Rows(hit)) term.WriteLine(row);
        }
        finally { Loc.EndRecording(rec); }
        string captured = term.StopCapture()!;
        Assert.Contains("crushes you", ClearText1321(Plain(leaderScreen)));
        var view = CombatEngine.CapturedInLanguage(rec, captured, lang, defender);
        string expected = Loc.GetIn(lang, "combat.monster_vs.heavy", "bright_red", monster, defender);
        Assert.Equal(Regex.Replace(expected, @"\[/?[a-z_]*\]", ""), ClearText1321(view));
        Assert.All(view.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row.TrimEnd('\r')) <= 79));
    }

    [Fact]
    public async Task PartyRoar1321_RealLeaderAndFollowerBothUseNamedFormsForObservers()
    {
        var (self, seen) = await AbilityViews1321("thundering_roar", result.Player);
        Assert.Contains(Loc.Get("combat.taunt_aoe"), self);
        foreach (var lang in new[] { "hu", "fr" })
            Assert.Contains(Loc.GetIn(lang, "combat.taunt_aoe_npc", "captain"), ClearText1321(seen(lang)));

        follower.Quickbar[0] = "thundering_roar";
        await TakeFollowerTurn("1");
        Assert.Contains(Loc.GetIn("hu", "combat.taunt_aoe"), ClearText1321(Plain(screen)));
        Assert.Contains(Loc.GetIn("en", "combat.taunt_aoe_npc", "scout"), ClearText1321(string.Join(" ", lead.IncomingMessages)));
        Assert.Contains(Loc.GetIn("fr", "combat.taunt_aoe_npc", "scout"), ClearText1321(string.Join(" ", observer.IncomingMessages)));
    }

    [Fact]
    public async Task PartyOrder1321_TwoActionsReachTheLeaderBeforeTheNextActorWithoutReadingKeys()
    {
        lead.Context!.InitializeSystems();
        actor.Context!.InitializeSystems();
        observer.Context!.InitializeSystems();
        var other = result.Teammates[1];
        var second = new Screen();
        other.RemoteTerminal = observer.Context.Terminal = new TerminalEmulator(Stream.Null, second)
        {
            MessageSource = observer.Context.Terminal.MessageSource
        };
        foreach (var mate in result.Teammates)
        {
            mate.Level = 35;
            mate.Quickbar[0] = "rally";
        }
        var captain = result.Player;
        captain.HP = captain.MaxHP = captain.BaseMaxHP = 100000;
        var foe = result.Monsters[0];
        foe.Level = 1;
        foe.HP = foe.MaxHP = 100000;
        string firstAtSecond = "";
        screen.OnWrite = _ =>
        {
            if (!follower.IsAwaitingCombatInput) return;
            screen.OnWrite = null;
            follower.CombatInputChannel!.Writer.TryWrite("1");
        };
        second.OnWrite = _ =>
        {
            if (!other.IsAwaitingCombatInput) return;
            second.OnWrite = null;
            firstAtSecond = Plain(leaderScreen);
            other.CombatInputChannel!.Writer.TryWrite("1");
        };
        int reads = 0;
        var keys = new LineStream(new[] { "D", "A" }, i =>
        {
            reads++;
            if (i == 1) throw new IOException("next round");
        });
        var term = new TerminalEmulator(keys, leaderScreen) { MessageSource = lead.Context.Terminal.MessageSource };
        var fight = new CombatEngine(term);
        fight.SeedRandomForTests(1321);
        var end = await Assert.ThrowsAsync<IOException>(() =>
            fight.PlayerVsMonsters(captain, result.Monsters, result.Teammates, offerMonkEncounter: false)
                .WaitAsync(TimeSpan.FromSeconds(6)));
        Assert.Equal("next round", end.Message);
        Assert.Equal(2, reads);
        string first = Loc.Get("combat.ability_rally_stamina", "scout", 40).Trim();
        string last = Loc.Get("combat.ability_rally_stamina", "healer", 40).Trim();
        string shown = Plain(leaderScreen);
        Assert.Contains(first, firstAtSecond);
        Assert.DoesNotContain(last, firstAtSecond);
        Assert.Equal(1, shown.Split(first).Length - 1);
        Assert.Equal(1, shown.Split(last).Length - 1);
        int at = shown.IndexOf(last, StringComparison.Ordinal);
        Assert.True(shown.IndexOf(first, StringComparison.Ordinal) < at);
        Assert.Contains("Ogre", shown[at..]);
        Assert.Empty(lead.IncomingMessages);
    }
}
