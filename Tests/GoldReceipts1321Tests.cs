using System.Reflection;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class DungeonEventParty1318Tests
{
    private sealed class EventGoldRoll1321(bool rain) : Random
    {
        public override int Next(int maxValue) => maxValue == 500 ? 137 : rain ? 4 : 3;
    }

    [Theory]
    [InlineData("R", "dungeon.rob_explorer_gold", "dungeon.bc_explorer_robbed", 5000)]
    [InlineData("G", "dungeon.explorer_reward", "dungeon.bc_explorer_rescued", 3750)]
    [InlineData("", "dungeon.gather_gold", "dungeon.bc_gold_rain", 2637)]
    public async Task EventGold1321_AnnouncesWholeFindAndPaysOneSharePerPlayer(
        string key, string receipt, string announcement, int pool)
    {
        ReadingParty();
        lead.Context!.InitializeSystems();
        lead.Context.Terminal = new TerminalEmulator(new LineStream(new[] { key, "" }), output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, Screen);
        bool rain = key == "";
        Set("dungeonRandom", new EventGoldRoll1321(rain));
        var members = new[] { lead, scout, healer };
        var before = members.Select(s => s.Context!.Player!.Gold).ToArray();
        await Run(rain ? "MysteryEventEncounter" : "NPCEncounter");

        long share = pool / members.Length;
        Assert.Contains(Loc.Get(receipt, share), Report);
        for (int i = 0; i < members.Length; ++i)
        {
            var context = members[i].Context!;
            Assert.Equal(share, context.Player!.Gold - before[i]);
            if (i == 0) continue;
            var messages = Messages(members[i]);
            Assert.Contains(messages, m => m.Contains(Loc.GetIn(context.Language, "feature.reward_gold_plus", $"{share:N0}")));
            Assert.Single(messages, m => m.Contains(Loc.GetIn(context.Language, announcement, hero.Name2, pool)));
        }
        Assert.Empty(Messages(retired));
    }

    private sealed class FindGold1321 : Random
    {
        private int rolls;
        public override int Next(int maxValue) => rolls++ == 0 ? 85 : 0;
        public override int Next(int minValue, int maxValue) => (minValue, maxValue) switch
        {
            (90, 181) => 170,
            (260, 461) => 405,
            (110, 191) => 173,
            (200, 501) => 327,
            (1, 21) => 20,
            _ => minValue
        };
    }

    [Theory]
    [InlineData("sew_lamplighters_corpse", 20, 3040, 0, false)]
    [InlineData("sew_lamplighters_corpse", 20, 3040, 0, true)]
    [InlineData("cav_collapsed_vault", 31, 13980, 5970, true)]
    [InlineData("", 31, 11288, 0, true)]
    [InlineData("", 31, 11288, 0, false)]
    public async Task FeatureGold1321_ReceiptPrecedesContinue(string id, int floor, long pool, long xp, bool grouped)
    {
        if (grouped) ReadingParty();
        lead.Context!.InitializeSystems();
        foreach (var entry in AchievementSystem.GetAllAchievements()) hero.Achievements.Unlock(entry.Id);
        var npc = TeamCornerRig.Npc("gold_test", "Guide", "", hero.Level);
        dungeon.teammates.Add(npc);
        Set("currentDungeonLevel", floor);
        long share = grouped ? pool / 3 : pool;
        long gold = hero.Gold, before = hero.Experience, wallet = npc.Gold;
        var others = dungeon.teammates.Where(p => p.IsGroupedPlayer)
            .Select(p => (p, p.Gold, p.Experience)).ToArray();
        bool risk = id.Length == 0;
        string oldLine = Loc.Get(risk ? "feature.plus_gold" : "discovery.effect.gold", pool);
        string expected = grouped ? Loc.Get("dungeon.shared_find", pool, share) : oldLine;
        string atKey = "";
        var keys = new LineStream([risk ? "Y" : "1", ""], i =>
        {
            if (i == 1) atKey = Report;
        });
        lead.Context.Terminal = new TerminalEmulator(keys, output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, Screen);
        object system = risk ? FeatureInteractionSystem.Instance : DiscoverySystem.Instance;
        var field = system.GetType().GetField("random", Private)!;
        var old = field.GetValue(system);
        try
        {
            field.SetValue(system, new FindGold1321());
            var feature = new RoomFeature("Rock", "", FeatureInteraction.Examine) { DiscoveryId = id };
            await Run("InteractWithFeature", feature);
        }
        finally { field.SetValue(system, old); }

        Assert.Equal(share, hero.Gold - gold);
        Assert.Equal(xp, hero.Experience - before);
        Assert.Equal(wallet, npc.Gold);
        Assert.Contains(expected, atKey);
        Assert.Equal(2, Report.Split(expected).Length);
        if (!grouped) return;
        Assert.DoesNotContain(oldLine, Report);
        Assert.Equal(2, others.Length);
        foreach (var (p, start, previous) in others)
        {
            Assert.Equal(share, p.Gold - start);
            Assert.Equal(xp, p.Experience - previous);
        }
        Assert.Contains(Messages(scout), m => m.Contains(Loc.GetIn("hu", "feature.reward_gold_plus", $"{share:N0}")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RiddleGold1321_PrintsPersonalGoldAndTheFullXP(bool grouped)
    {
        if (grouped) ReadingParty();
        lead.Context!.InitializeSystems();
        long gold = hero.Gold, before = hero.Experience;
        long share = grouped ? 750 : 2250;
        await SolveRiddle1321();
        Assert.Equal(share, hero.Gold - gold);
        Assert.Equal(3750, hero.Experience - before);
        Assert.Equal(grouped, Report.Contains(Loc.Get("dungeon.shared_pool", 2250, 3)));
        Assert.Contains(Loc.Get("dungeon.puzzle_gold_xp", share, 3750), Report);
        if (grouped) Assert.DoesNotContain(Loc.Get("dungeon.puzzle_gold_xp", 2250, 3750), Report);
    }
}
