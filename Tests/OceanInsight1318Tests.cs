using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class OceanInsight1318Tests : IDisposable
{
    private readonly bool pacing = Pacing.Disabled;
    private readonly string language = GameConfig.Language;
    private readonly OceanPhilosophySystem ocean = OceanPhilosophySystem.Instance;
    private readonly Character hero = new() { Name2 = "Hero", HP = 100, MaxHP = 100 };
    private readonly RoomFeature feature = new("Mirror", "A mirror", FeatureInteraction.Search);

    public OceanInsight1318Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        ocean.Reset();
    }

    public void Dispose()
    {
        ocean.Reset();
        Pacing.Disabled = pacing;
        GameConfig.Language = language;
    }

    private sealed class InsightRoll : Random
    {
        public override int Next(int maxValue) => maxValue == 100 ? 86 : 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    private async Task<(FeatureOutcome result, string text)> Examine(bool scripted)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { "" }), output);
        FeatureOutcome result;
        long before = hero.Experience;
        if (scripted)
        {
            var entry = DiscoveryCatalog.All.Single(d => d.Id == "void_drowned_choir");
            result = await DiscoverySystem.Instance.RunDiscovery(entry, hero, 95, terminal);
        }
        else
        {
            var system = new FeatureInteractionSystem();
            typeof(FeatureInteractionSystem).GetField("random", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(system, new InsightRoll());
            result = await system.InteractWithFeature(feature, hero, 1, default, terminal);
        }
        terminal.StreamWriterInternal?.Flush();
        result.ExperienceGained.Should().BePositive();
        (hero.Experience - before).Should().Be(result.ExperienceGained);
        return (result, Encoding.UTF8.GetString(output.ToArray()));
    }

    private void Notice(FeatureOutcome result, bool expected)
    {
        result.OceanInsightGained.Should().Be(expected);
        foreach (string recipient in new[] { "en", "hu" })
        {
            var shown = DungeonLocation.FeatureExamineBroadcast(recipient, "Hero", feature,
                result.LoreDiscovered, result.DamageTaken, result.OceanInsightGained);
            shown.Contains(Loc.GetIn(recipient, "dungeon.examine_bc_insight")).Should().Be(expected);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Discovery_DistinguishesFamiliarFromNewAndKeepsEachGain(bool known, bool deepKnown)
    {
        const string id = "discovery:void_drowned_choir";
        if (known) ocean.GainInsight(id);
        if (deepKnown) ocean.GainInsight(id + ":awaken");
        var (result, text) = await Examine(true);
        ocean.Points.Should().Be(2);
        ocean.InsightIds.Should().BeEquivalentTo(new[] { id, id + ":awaken" });
        Notice(result, !known || !deepKnown);
        text.Contains(Loc.Get("discovery.effect.ocean")).Should().Be(!known);
        text.Contains(Loc.Get("discovery.effect.awakening")).Should().Be(!deepKnown);
        text.Split(Loc.Get("ocean.insight_familiar")).Length.Should().Be(known && deepKnown ? 2 : 1);
        text.Should().NotContain(Loc.Get("ocean.insight_blocked"));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Price_BlocksOnlyAboveThresholdAndDoesNotSpendTheInsight(string language)
    {
        GameConfig.Language = language;
        hero.MurderWeight = GameConfig.MurderWeightAwakeningBlock + 0.5f;
        var (blocked, text) = await Examine(true);
        ocean.Points.Should().Be(0);
        Notice(blocked, false);
        text.Should().Contain(Loc.Get("ocean.insight_blocked")).And.NotContain(Loc.Get("discovery.effect.ocean"))
            .And.NotContain(Loc.Get("discovery.effect.awakening")).And.NotContain(Loc.Get("ocean.insight_familiar"));
        foreach (var key in new[] { "ocean.insight_blocked", "ocean.insight_familiar" })
            Loc.Get(key).Length.Should().BeLessThanOrEqualTo(77);
        text.Split(Loc.Get("ocean.insight_blocked")).Length.Should().Be(2);
        hero.MurderWeight = GameConfig.MurderWeightAwakeningBlock;
        var (unblocked, _) = await Examine(true);
        ocean.Points.Should().Be(2);
        Notice(unblocked, true);
    }

    [Fact]
    public async Task Feature_RepeatAndBloodPriceKeepExperienceWithoutClaimingAnInsight()
    {
        hero.MurderWeight = GameConfig.MurderWeightAwakeningBlock + 1;
        var (blocked, noInsight) = await Examine(false);
        Notice(blocked, false);
        noInsight.Should().Contain(Loc.Get("ocean.insight_blocked")).And.NotContain(Loc.Get("feature.feel_different"));
        ocean.Points.Should().Be(0);
        hero.MurderWeight = 0;
        var (first, gain) = await Examine(false);
        Notice(first, true);
        gain.Should().Contain(Loc.Get("feature.feel_different"));
        var (repeat, echo) = await Examine(false);
        Notice(repeat, false);
        echo.Should().Contain(Loc.Get("ocean.insight_familiar")).And.NotContain(Loc.Get("feature.feel_different"));
        ocean.InsightIds.Should().Equal("feature:wave_self");
        ocean.Points.Should().Be(1);
    }
}
