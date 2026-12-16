using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class DungeonEventParty1318Tests
{
    private static readonly string[] RecordKeys =
    {
        "feature.lore.002574db9528", "feature.lore.5d9f4b2071b9", "feature.lore.09e271edfb51"
    };

    private void ReadingParty()
    {
        foreach (var session in new[] { lead, scout, healer, retired })
        {
            var context = session.Context!;
            context.Story = new StoryProgressionSystem();
            if (session == lead) continue;
            var ally = Town1310Tests.Hero(hero.Level);
            ally.Name1 = ally.Name2 = session.Username;
            ally.GroupPlayerUsername = session.Username;
            ally.RemoteTerminal = context.Terminal;
            context.Player = ally;
            if (session != retired) dungeon.teammates.Add(ally);
        }
    }

    private sealed class RecordRolls(int fragment) : Random
    {
        public int Picks { get; private set; }
        public override int Next(int max) => max switch
        {
            100 => 0,
            3 when ++Picks == 1 => fragment,
            _ => throw new InvalidOperationException("unexpected second selection")
        };
        public override int Next(int min, int max) =>
            min == 50 && max == 151 ? 100 : throw new InvalidOperationException();
    }

    // Use the real feature picker, then the leader's reward split and localized party queues.
    private async Task ReadRecord(string key, int fragment = 1)
    {
        var random = typeof(FeatureInteractionSystem).GetField("random", Private)!;
        var system = FeatureInteractionSystem.Instance;
        var previous = random.GetValue(system);
        var rolls = new RecordRolls(fragment);
        random.SetValue(system, rolls);
        try
        {
            var feature = new RoomFeature(Loc.Get(key + ".n"), Loc.Get(key + ".d"), FeatureInteraction.Examine)
                { ThemeKey = key };
            await Run("InteractWithFeature", feature);
            rolls.Picks.Should().Be(1);
        }
        finally { random.SetValue(system, previous); }
    }

    [Theory]
    [InlineData("hu", "fr")]
    [InlineData("es", "zh")]
    [InlineData("it", "en")]
    public async Task BattleRecord_FollowersReadTheSamePassageBeforeTheirSingleReward(string first, string second)
    {
        ReadingParty();
        scout.Context!.Language = first;
        healer.Context!.Language = second;
        long before = hero.Experience;
        await ReadRecord("dg.feat.cav.1");
        var xp = (long)(100 * Math.Pow(25, 1.5) / 10 * GameConfig.DungeonFeatureRewardMultiplier);
        (hero.Experience - before).Should().Be(xp);
        Report.Should().Contain(Loc.Get("feature.sense_presence", "Maelketh"));
        foreach (var key in RecordKeys) Report.Should().Contain(Loc.Get(key));
        foreach (var reader in new[] { scout, healer })
        {
            string lang = reader.Context!.Language;
            var shown = Messages(reader);
            shown.Should().HaveCount(2);
            var expected = new[] { Loc.GetIn(lang, "dungeon.examine_bc_examines", hero.Name2, Loc.GetIn(lang, "dg.feat.cav.1.n")),
                Loc.GetIn(lang, "dungeon.examine_crystal_writing") }
                .Concat(RecordKeys.Select(k => Loc.GetIn(lang, k)));
            string Plain(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            Plain(shown[0]).Should().Be(Plain(string.Join(" ", expected)));
            shown[0].Should().NotContain(Loc.GetIn(lang, "feature.sense_presence", "Maelketh"));
            shown[1].Should().Contain(Loc.GetIn(lang, "feature.plus_xp", $"{xp:N0}"));
            reader.Context.Player!.Experience.Should().Be(xp);
            reader.Context.Player.DiscoveredFeatureIds.Should().BeEmpty();
            reader.Context.Story.HasStoryFlag(StoryProgressionSystem.MaelkethBattleRecord).Should().BeTrue();
            reader.Context.Story.HasStoryFlag(StoryProgressionSystem.MaelkethCrystalRecord).Should().BeTrue();
        }
        Messages(retired).Should().BeEmpty();
        retired.Context!.Story.HasStoryFlag(StoryProgressionSystem.MaelkethBattleRecord).Should().BeFalse();
        Messages(lead).Should().BeEmpty();
    }

    [Fact]
    public async Task PoolEcho_OnlyAReaderOfTheCrystalRecognizesTheFaces()
    {
        ReadingParty();
        await ReadRecord("dg.feat.cav.2");
        foreach (var row in UIHelper.MessageRows(Loc.Get("feature.battle_record_pool")))
            Report.Should().NotContain(row);
        lead.Context!.Story.HasStoryFlag(StoryProgressionSystem.MaelkethBattleRecord).Should().BeTrue();
        lead.Context.Story.HasStoryFlag(StoryProgressionSystem.MaelkethCrystalRecord).Should().BeFalse();
        await ReadRecord("dg.feat.cav.1");
        var saved = scout.Context!.Story.ExportStringFlags();
        lead.Context.Story = new StoryProgressionSystem();
        lead.Context.Story.ImportStringFlags(saved);
        await ReadRecord("dg.feat.cav.2");
        foreach (var row in UIHelper.MessageRows(Loc.Get("feature.battle_record_pool")))
            Report.Split(row).Length.Should().Be(2);
        Messages(healer).Should().NotContain(m => m.Contains(Loc.GetIn("fr", "feature.battle_record_pool")));
    }

    [Fact]
    public async Task OtherLore_DoesNotSetTheBattleFlagOrTriggerThePoolMemory()
    {
        ReadingParty();
        await ReadRecord("dg.feat.cav.1", 0);
        foreach (var session in new[] { lead, scout, healer })
            session.Context!.Story.HasStoryFlag(StoryProgressionSystem.MaelkethBattleRecord).Should().BeFalse();
        await ReadRecord("dg.feat.cav.2");
        foreach (var row in UIHelper.MessageRows(Loc.Get("feature.battle_record_pool")))
            Report.Should().NotContain(row);
    }

    [Fact]
    public async Task SharedFlags_CanBeExportedWhileRecordsArriveAndResetBetweenCycles()
    {
        var story = new StoryProgressionSystem();
        var outcome = new FeatureOutcome { IsBattleRecord = true };
        var crystal = new RoomFeature("Cluster", "", FeatureInteraction.Take) { ThemeKey = "dg.feat.cav.1" };
        await Task.WhenAll(Task.Run(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                outcome.RememberRecord(story, crystal);
                story.SetStoryFlag("other" + i, true);
            }
        }), Task.Run(() =>
        {
            for (int i = 0; i < 100; i++) story.ExportStringFlags();
        }));
        story.ExportStringFlags().Count.Should().BeGreaterOrEqualTo(102);
        story.FullReset();
        story.HasStoryFlag(StoryProgressionSystem.MaelkethBattleRecord).Should().BeFalse();
    }
}
