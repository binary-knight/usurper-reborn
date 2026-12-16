using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class CA140Carries
{
    private const string PoolId = "cav_underground_pool";
    private const string LedgerId = "sew_overseers_ledger";
    private const string LampId = "sew_lamplighters_corpse";

    private static async Task<(string Screen, FeatureOutcome Result)> WaterScene(string id, Character hero, string reply = "")
    {
        FeatureOutcome result = null!;
        var screen = await RoadScreen(async term =>
        {
            result = await DiscoverySystem.Instance.RunDiscovery(DiscoveryCatalog.ById(id), hero,
                id == PoolId ? 23 : 17, term);
        }, reply);
        return (screen, result);
    }

    [Theory]
    [InlineData("1", 5, true)]
    [InlineData("2", 0, true)]
    [InlineData("3", 0, false)]
    [InlineData("", 0, false)]
    [InlineData("4", 0, false)]
    public async Task Wages1318_TheWatchPaysForFindingHimOnlyIfYouReturnThePacket(string reply, int light, bool paid)
    {
        FreshProcess();
        var hero = new Character { HP = 100, MaxHP = 100, Gold = 14 };
        var (screen, result) = await WaterScene(LampId, hero, reply);
        Assert.Contains("still sealed", screen);
        Assert.Equal(reply == "1", screen.Contains("That's my brother."));
        Assert.Equal(reply == "2", screen.Contains("You break the seal."));
        Assert.Equal(reply == "3", screen.Contains("above the waterline"));
        Assert.Equal(light, hero.Chivalry);
        Assert.Equal(0, hero.Darkness);
        Assert.Equal(hero.Gold - 14, result.GoldGained);
        long Scaled(int value) => (long)((long)(value * (Math.Pow(17, 1.5) / 10)) * GameConfig.DungeonFeatureRewardMultiplier);
        if (paid) Assert.InRange(result.GoldGained, Scaled(90), Scaled(180));
        else Assert.Equal(0, result.GoldGained);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ledger1318_OnlyRereadingTheForgettingAfterBothFindsAddsTheMargin(bool ledgerFirst)
    {
        FreshProcess();
        var hero = new Character { HP = 100, MaxHP = 100 };
        var ocean = OceanPhilosophySystem.Instance;
        const string note = "Then why is the water coming back up?";
        const string entry = "Closed both sluices myself.";
        var chapter = WaveFragment.TheForgetting;
        if (ledgerFirst) Assert.Contains(entry, (await WaterScene(LedgerId, hero)).Screen);
        else ocean.CollectFragment(chapter);
        var one = await RoadScreen(AwakeningScreens.ShowJournal, "3", "");
        Assert.DoesNotContain(entry, one);
        Assert.DoesNotContain(note, one);
        if (ledgerFirst) ocean.CollectFragment(chapter);
        else Assert.Contains(entry, (await WaterScene(LedgerId, hero)).Screen);
        ocean.CollectFragment(WaveFragment.Origin);
        var other = await RoadScreen(AwakeningScreens.ShowJournal, "1", "");
        Assert.DoesNotContain(note, other);
        var before = (hero.Experience, ocean.CollectedFragments.Count, ocean.AwakeningLevel);
        var reading = await RoadScreen(AwakeningScreens.ShowJournal, "3", "");
        Assert.Equal(2, reading.Split(note).Length);
        Assert.Equal(2, reading.Split(entry).Length);
        Assert.True(reading.IndexOf(entry) < reading.IndexOf(note));
        Assert.Equal(before, (hero.Experience, ocean.CollectedFragments.Count, ocean.AwakeningLevel));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SilentWord1318_DreamAndReflectionMeetInEitherOrderAndSurviveReload(bool dreamFirst)
    {
        FreshProcess();
        var hero = new Character { HP = 70, MaxHP = 100, Mana = 0, MaxMana = 100 };
        var memory = AmnesiaSystem.Instance;
        const string reply = "I mouth the word 'home'";
        if (dreamFirst) memory.ExperiencedDreams.Add(DreamSequence.Drowning);
        var staring = await WaterScene(PoolId, hero, "2");
        Assert.DoesNotContain(reply, staring.Screen);
        Assert.Contains("mouths a word", staring.Screen);
        Assert.Equal(15, hero.Mana);
        if (!dreamFirst)
        {
            DreamSystem.Instance.ExperienceDream("dream_drowning");
            Assert.DoesNotContain(reply, (await WaterScene(PoolId, hero, "4")).Screen);
            memory.ExperiencedDreams.Add(DreamSequence.Drowning);
        }
        var data = SaveSystem.Instance.SerializeStorySystemsPublic();
        FreshProcess();
        SaveSystem.Instance.RestoreStorySystems(data);
        var before = (hero.Experience, hero.Gold, hero.HP, hero.Mana, OceanPhilosophySystem.Instance.AwakeningLevel);
        var (screen, answer) = await WaterScene(PoolId, hero, "4");
        Assert.Contains("[4] " + reply, screen);
        Assert.Contains("shakes its head", string.Join(" ", screen.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.True(answer.ChoiceMade);
        Assert.False(answer.OceanInsightGained);
        Assert.Equal(before, (hero.Experience, hero.Gold, hero.HP, hero.Mana, OceanPhilosophySystem.Instance.AwakeningLevel));
        Assert.DoesNotContain(reply, (await WaterScene(LampId, hero, "4")).Screen);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("")]
    public async Task PoolChoice1318_OnlyStaringTeachesTheWord(string choice)
    {
        FreshProcess();
        AmnesiaSystem.Instance.ExperiencedDreams.Add(DreamSequence.Drowning);
        var hero = new Character { HP = 70, MaxHP = 100 };
        var (screen, _) = await WaterScene(PoolId, hero, choice);
        Assert.Equal(choice == "1", hero.HP > 70);
        Assert.DoesNotContain("shakes its head", string.Join(" ", screen.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.DoesNotContain("I mouth the word", (await WaterScene(PoolId, hero, "4")).Screen);
    }

    [Fact]
    public void DiscoveryWords1318_ExportMatchesTheEnglishCatalog()
    {
        var exported = DiscoverySystem.ExportLocKeys();
        foreach (var pair in exported.Where(p => p.Key.StartsWith("discovery." + LampId + ".")
                 || p.Key.StartsWith("discovery." + LedgerId + ".")))
            Assert.Equal(pair.Value, Loc.GetIn("en", pair.Key));
    }
}
