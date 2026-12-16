using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(1)]
    [InlineData(250)]
    public async Task Supplies1318_FollowerGivesOneManaPotionBeforeAnyRoundEnd(int missing)
    {
        var fallback = typeof(CompanionSystem).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = fallback.GetValue(null);
        try
        {
            var system = lead.Context!.Companions = new CompanionSystem();
            var member = system.GetCompanion(CompanionId.Mira)!;
            member.IsRecruited = true;
            member.BaseStats.MagicPower = 83;
            member.Level = 25;
            member.Wisdom = 70;
            member.ManaPotions = 4;
            Assert.True(system.ActivateCompanion(member.Id));
            var ally = Assert.Single(system.GetCompanionsAsCharacters());
            result.Teammates.Add(ally);
            result.Player.HP = result.Player.MaxHP;
            foreach (var mate in result.Teammates) mate.HP = mate.MaxHP;
            follower.ManaPotions = 1;
            ally.Mana = ally.MaxMana - missing;
            long before = ally.Mana;
            system.SyncCompanionVitals(ally);
            await TakeFollowerTurn("H");
            Assert.Equal(0, follower.ManaPotions);
            Assert.Equal(4, member.ManaPotions);
            Assert.Equal(4, ally.ManaPotions);
            Assert.InRange(ally.Mana - before, Math.Min(missing, 85), Math.Min(missing, 104));
            Assert.Equal(ally.Mana, Assert.Single(system.GetCompanionsAsCharacters()).Mana);
            Assert.Contains(PotionPreview(ally.DisplayName, true), Plain(screen));
            Assert.Equal(1000, result.Monsters[0].HP);
        }
        finally { fallback.SetValue(null, previous); }
    }
}

public partial class CA140Carries
{
    private sealed class HighPotionRoll : Random
    {
        public override int Next(int minValue, int maxValue) => maxValue - 1;
    }

    private static async Task<string> SuppliesMenu(DungeonLocation room, Action<int>? onRead, params string[] lines)
    {
        var pacing = Pacing.Disabled;
        using var screen = new MemoryStream();
        try
        {
            Pacing.Disabled = true;
            var terminal = new TerminalEmulator(new LineStream(lines, onRead), screen);
            typeof(BaseLocation).GetField("terminal", INP)!.SetValue(room, terminal);
            typeof(DungeonLocation).GetField("dungeonRandom", INP)!.SetValue(room, new HighPotionRoll());
            await (Task)typeof(DungeonLocation).GetMethod("UsePotions", INP)!.Invoke(room, null)!;
            terminal.StreamWriterInternal!.Flush();
            return UIHelper.StripAnsi(Encoding.UTF8.GetString(screen.ToArray())).Replace("\r", "");
        }
        finally { Pacing.Disabled = pacing; }
    }

    [Theory]
    [InlineData(111, 1, 111)]
    [InlineData(221, 2, 221)]
    [InlineData(430, 3, 357)]
    public async Task Supplies1318_FullRestoreStopsAndCountsOnlySpentPotions(int missing, int used, int amount)
    {
        FreshProcess();
        var member = RecoveryMember();
        var ally = Rebuilt();
        ally.Mana = ally.MaxMana - missing;
        var player = RecoveryLeader();
        player.ManaPotions = 3;
        var room = RecoveryRoom(player, ally);
        var text = await SuppliesMenu(room, null, "G", "1", "F", "Q");
        Assert.Equal(3 - used, player.ManaPotions);
        Assert.Equal(ally.MaxMana - missing + amount, ally.Mana);
        Assert.Equal(ally.Mana, Rebuilt().Mana);
        Assert.Equal(4, member.ManaPotions);
        var receipt = used == 1
            ? Loc.Get("dungeon.give_mana_potion_one", ally.DisplayName, amount, ally.Mana, ally.MaxMana)
            : Loc.Get("dungeon.give_mana_potions_many", used, ally.DisplayName, amount, ally.Mana, ally.MaxMana);
        Assert.Contains(receipt, text);
    }

    [Theory]
    [InlineData("dead")]
    [InlineData("downed")]
    [InlineData("waiting")]
    [InlineData("full")]
    [InlineData("no pool")]
    public async Task Supplies1318_OffersNoManaGiftWithoutAnEligibleRecipient(string reason)
    {
        FreshProcess();
        RecoveryMember();
        var ally = Rebuilt();
        if (reason == "dead") ally.HP = 0;
        if (reason == "downed") ally.Lifecycle = AllyLifecycle.Downed;
        if (reason == "waiting") ally.WaitingAt = new WaitMark(6, "pool");
        if (reason == "full") ally.Mana = ally.MaxMana;
        if (reason == "no pool") ally.MaxMana = ally.Mana = 0;
        var player = RecoveryLeader();
        player.ManaPotions = 3;
        var before = (ally.HP, ally.Mana);
        var text = await SuppliesMenu(RecoveryRoom(player, ally), null, "G", "Q");
        Assert.DoesNotContain(Loc.Get("dungeon.give_mana_teammate", 3), text);
        Assert.Contains(Loc.Get("dungeon.no_teammates_need_mana"), text);
        Assert.Equal(before, (ally.HP, ally.Mana));
        Assert.Equal(3, player.ManaPotions);
    }

    [Theory]
    [InlineData("present", 1)]
    [InlineData("left", 1)]
    [InlineData("left", 2)]
    [InlineData("rejoined", 2)]
    [InlineData("fallen", 2)]
    [InlineData("waiting", 2)]
    [InlineData("full", 2)]
    [InlineData("empty pack", 2)]
    public async Task Supplies1318_RechecksTheRemoteVisitAtEachChoice(string change, int prompt)
    {
        FreshProcess();
        var player = RecoveryLeader();
        player.ManaPotions = 3;
        var remote = RecoveryLeader();
        remote.Name2 = "Friend";
        remote.RemoteTerminal = RecoveryTerminal();
        remote.CombatInputChannel = Channel.CreateBounded<string>(1);
        remote.MaxMana = 200;
        remote.Mana = 12;
        var room = RecoveryRoom(player, remote);
        string menu = await SuppliesMenu(room, index =>
        {
            if (index != prompt) return;
            switch (change)
            {
                case "left": room.teammates.Remove(remote); break;
                case "rejoined": remote.CombatInputChannel = Channel.CreateBounded<string>(1); break;
                case "fallen": remote.HP = 0; break;
                case "waiting": remote.WaitingAt = new WaitMark(6, "pool"); break;
                case "full": remote.Mana = 200; break;
                case "empty pack": player.ManaPotions = 0; break;
            }
        }, "G", "1", "1", "Q");
        Assert.Equal(change != "present", menu.Contains(Loc.Get("combat.follower_aid_unavailable")));
        Assert.Equal(change == "present" ? 131 : change == "full" ? 200 : 12, remote.Mana);
        Assert.Equal(change == "present" ? 2 : change == "empty pack" ? 0 : 3, player.ManaPotions);
    }
}
