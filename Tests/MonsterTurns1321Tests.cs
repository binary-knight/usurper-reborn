using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    // Force the 30 + level/5 ability check without inflating enemy stats.
    private sealed class AbilityRoll1321 : Random
    {
        public AbilityRoll1321() : base(1321) { }
        public override int Next(int maxValue) => maxValue == 100 ? 0 : base.Next(maxValue);
    }

    // A 30 passes this level 31 monster's ability check without forcing a dodge.
    private sealed class SummonRoll1321 : Random
    {
        public SummonRoll1321() : base(1321) { }
        public override int Next(int maxValue) => maxValue == 100 ? 30 : base.Next(maxValue);
        public override int Next(int minValue, int maxValue) =>
            minValue == 1 && maxValue == 21 ? 20 : base.Next(minValue, maxValue);
    }

    private Monster Caster1321(string move, string aim, int count)
    {
        lead.Context!.InitializeSystems();
        var npc = new NPC { Name1 = "Guard", Name2 = "Guard", HP = 1000, MaxHP = 1000 };
        if (aim == "npc") result.Teammates.Add(npc);
        var target = aim == "npc" ? npc : aim == "follower" ? follower : result.Player;
        var caster = new Monster
        {
            Name = move == "Heal" ? "Angel" : "Slime", Level = 31, HP = 29, MaxHP = 3450, IsActive = true,
            TauntedBy = target.DisplayName, TauntRoundsLeft = 3, TauntStickChance = 100, SpecialAbilities = new() { move },
            IsElite = true, EliteAffixes = { "swift" }
        };
        result.Monsters.Clear();
        result.Monsters.Add(caster);
        for (int i = 1; i < count; i++)
            result.Monsters.Add(new Monster { Name = "Slime", Level = 31, HP = 500, MaxHP = 500, IsActive = true });
        return caster;
    }

    private async Task OpeningMove1321()
    {
        var keys = new LineStream(new[] { "D" }, _ => throw new IOException("first prompt"));
        var term = new TerminalEmulator(keys, leaderScreen);
        var fight = new CombatEngine(term);
        typeof(CombatEngine).GetField("random", Private)!.SetValue(fight, new AbilityRoll1321());
        bool tactics = GameConfig.MonsterTacticsEnabled;
        try
        {
            GameConfig.MonsterTacticsEnabled = false;
            var end = await Assert.ThrowsAsync<IOException>(() =>
                fight.PlayerVsMonsters(result.Player, result.Monsters, result.Teammates, offerMonkEncounter: false)
                    .WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("first prompt", end.Message);
        }
        finally { GameConfig.MonsterTacticsEnabled = tactics; }
    }

    private IEnumerable<(string lang, string view)> Audiences1321()
    {
        yield return ("en", ClearText1321(Plain(leaderScreen)));
        yield return ("hu", ClearText1321(string.Join(" ", actor.IncomingMessages)));
        yield return ("fr", ClearText1321(string.Join(" ", observer.IncomingMessages)));
    }

    [Theory]
    [InlineData("leader")]
    [InlineData("follower")]
    [InlineData("npc")]
    public async Task AngelHeal1321_OneNamedHealBeforeRoundOneForEveryTarget(string aim)
    {
        var angel = Caster1321("Heal", aim, 1);
        await OpeningMove1321();
        Assert.Equal(891, angel.HP);
        foreach (var (lang, view) in Audiences1321())
        {
            string msg = Loc.GetIn(lang, "mability.heal", MonsterNames.DisplayIn(lang, angel), 862);
            Assert.True(view.Split(msg).Length == 2, view);
            Assert.True(view.IndexOf(msg, StringComparison.Ordinal) <
                view.IndexOf(Loc.GetIn(lang, "combat.round_label", 1), StringComparison.Ordinal), view);
        }
    }

    [Theory]
    [InlineData("leader", 3)]
    [InlineData("follower", 3)]
    [InlineData("follower", 5)]
    public async Task OpeningSplit1321_NewTargetInTheLiveListWithoutAnExtraAmbush(string aim, int count)
    {
        var slime = Caster1321("Split", aim, count);
        var before = result.Monsters.ToArray();
        await OpeningMove1321();
        bool room = count < 5;
        Assert.Equal(room ? 4 : 5, result.Monsters.Count);
        Assert.Equal(before, result.Monsters.Take(count));
        if (room)
        {
            var thrall = result.Monsters.Last();
            Assert.Equal(133, thrall.HP);
            Assert.Equal(23, thrall.Level);
            Assert.Equal(0, thrall.TauntRoundsLeft);
            Assert.DoesNotContain(Loc.Get("combat.monster_attacks", MonsterNames.Display(thrall)), Plain(leaderScreen));
        }
        foreach (var (lang, view) in Audiences1321())
        {
            string msg = Loc.GetIn(lang, "mability.splits", MonsterNames.DisplayIn(lang, slime));
            Assert.True(view.Split(msg).Length - 1 == (room ? 1 : 0), view);
            string arrivals = Loc.GetIn(lang, "combat.reinforcements_arrive", 1);
            Assert.True(view.Split(arrivals).Length - 1 == (room ? 1 : 0), view);
        }
    }

    [Theory]
    [InlineData("leader", 5, true)]
    [InlineData("follower", 5, false)]
    [InlineData("leader", 0, false)]
    [InlineData("follower", 0, true)]
    [InlineData("leader", 4, true)]
    [InlineData("follower", 4, false)]
    public async Task SummonTurn1321_AttacksOnlyIfNoOneArrives(string aim, int liveCount, bool tactics)
    {
        var slime = Caster1321("Split", aim, Math.Max(1, liveCount));
        slime.Strength = 100;
        var target = aim == "leader" ? result.Player : follower;
        long hp = target.HP;
        bool previous = GameConfig.MonsterTacticsEnabled;
        try
        {
            GameConfig.MonsterTacticsEnabled = tactics;
            typeof(CombatEngine).GetField("random", Private)!.SetValue(engine, new SummonRoll1321());
            await Combat("ProcessMonsterAction", slime, result.Player, result, liveCount == 0 ? null! : result.Monsters);
        }
        finally { GameConfig.MonsterTacticsEnabled = previous; }

        bool arrived = liveCount == 4;
        Assert.Equal(liveCount == 0 ? 1 : 5, result.Monsters.Count);
        Assert.Equal(arrived, Plain(leaderScreen).Contains(Loc.Get("mability.splits", MonsterNames.Display(slime))));
        if (arrived) Assert.Equal(hp, target.HP);
        else Assert.True(target.HP < hp, Plain(leaderScreen));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalSplit1321_CountEachArrivalOnceEvenWhenListsAreShared(bool shared)
    {
        var slime = Caster1321("Split", "follower", 3);
        var live = shared ? result.Monsters : result.Monsters.ToList();
        result.CurrentRound = 2;
        bool tactics = GameConfig.MonsterTacticsEnabled;
        try
        {
            GameConfig.MonsterTacticsEnabled = false;
            typeof(CombatEngine).GetField("random", Private)!.SetValue(engine, new AbilityRoll1321());
            for (int i = 0; i < 3; i++) await Combat("MonsterAttacksCompanion", slime, follower, result, live);
        }
        finally { GameConfig.MonsterTacticsEnabled = tactics; }
        Assert.Equal(5, live.Count);
        Assert.Equal(5, result.Monsters.Distinct().Count());
        Assert.Equal(live.ToArray(), result.Monsters.ToArray());
        foreach (var (lang, view) in Audiences1321())
            Assert.Equal(2, view.Split(Loc.GetIn(lang, "combat.reinforcements_arrive", 1)).Length - 1);
    }

    [Theory]
    [InlineData("leader")]
    [InlineData("follower")]
    public async Task SplitVictory1321_AmbushArrivalCountsOnceForVictoryKillsAndRewards(string aim)
    {
        Caster1321("Split", aim, 3);
        var party = result.Teammates.Append(result.Player).ToList();
        foreach (var member in party)
        {
            member.AutoLevelUp = false;
            member.MKills = 50;
            member.Experience = 0;
        }
        // At the first player action finish all targets together. The real outcome
        // sweep and reward code must include the newcomer only once.
        var keys = new LineStream(new[] { "D" }.Concat(Enumerable.Repeat("T", 40)), i =>
        {
            if (i != 0) return;
            foreach (var enemy in result.Monsters)
            {
                enemy.HP = 0;
                enemy.Experience = 100;
            }
        });
        var fight = new CombatEngine(new TerminalEmulator(keys, leaderScreen));
        typeof(CombatEngine).GetField("random", Private)!.SetValue(fight, new AbilityRoll1321());
        bool tactics = GameConfig.MonsterTacticsEnabled;
        try
        {
            GameConfig.MonsterTacticsEnabled = false;
            var end = await fight.PlayerVsMonsters(result.Player, result.Monsters, result.Teammates, offerMonkEncounter: false)
                .WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Equal(CombatOutcome.Victory, end.Outcome);
            Assert.Equal(4, end.Monsters.Count);
            Assert.Equal(4, end.DefeatedMonsters.Distinct().Count());
            Assert.Equal(400, end.DefeatedMonsters.Sum(m => m.Experience));
            Assert.All(party, who =>
            {
                Assert.Equal(54, who.MKills);
                Assert.True(who.Experience > 0);
            });
        }
        finally { GameConfig.MonsterTacticsEnabled = tactics; }
    }

    [Fact]
    public async Task PartyThorns1321_HitThenReflectionOnceForWearerAndObservers()
    {
        using var scope = new GearScope1321();
        follower.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(
            new Equipment { Name = "Coat", Slot = EquipmentSlot.Body, Thorns = 25 });
        var m = result.Monsters[0];
        m.Strength = 180;
        follower.ArmPow = follower.Defence = 0;
        engine.SeedRandomForTests(1321);
        await Combat("MonsterAttacksCompanion", m, follower, result, result.Monsters);
        long lost = 310 - follower.HP;
        Assert.Equal(lost / 4, 1000 - m.HP);
        foreach (var (lang, view) in Audiences1321())
        {
            string name = MonsterNames.DisplayIn(lang, m);
            string hit = lang switch
            {
                "hu" => Loc.GetIn(lang, "combat.group_hits_you", name, lost, follower.HP, follower.MaxHP),
                "fr" => Loc.GetIn(lang, "combat.group_hits_ally", name, follower.DisplayName, lost),
                _ => Loc.Get("combat.monster_hits_companion_hp", lost, follower.DisplayName, follower.HP, follower.MaxHP)
            };
            string reflected = Loc.GetIn(lang, "combat.thorns_reflect", lost / 4, name);
            Assert.True(view.Split(hit.Trim()).Length == 2, view);
            Assert.True(view.Split(reflected.Trim()).Length == 2, view);
            Assert.True(view.IndexOf(hit.Trim(), StringComparison.Ordinal) < view.IndexOf(reflected.Trim(), StringComparison.Ordinal));
        }
    }
}
