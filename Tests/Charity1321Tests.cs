using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public sealed partial class AppliedReceipts1318Tests
{
    [Theory]
    [InlineData("G", 990, 5)]
    [InlineData("G", 998, 2)]
    [InlineData("G", 1000, 0)]
    [InlineData("L", 900, 20)]
    [InlineData("L", 995, 5)]
    [InlineData("L", 1000, 0)]
    public async Task Charity1321_BeggarThanksOnceAndReportsOnlyWhatFits(string action, int start, int gain)
    {
        hero.Chivalry = start;
        hero.Darkness = 13;
        int cost = action == "G" ? 10 : 50;
        var result = await Street1321("ProcessBeggarEncounter", action);
        Assert.Equal(2000 - cost, hero.Gold);
        Assert.Equal(cost, result.GoldLost);
        Assert.Equal(start + gain, hero.Chivalry);
        Assert.Equal(13, hero.Darkness);
        string thanks = Loc.Get(action == "G" ? "street_encounter.beggar.thanks" : "street_encounter.beggar.bless_you");
        Assert.Contains(thanks.Trim(), Text());
        Assert.Equal($"(+{gain} Chivalry)", Assert.Single(Text().Split('\n'), row => row.Contains("Chivalry")).Trim());
        Assert.Equal(action == "L", Text().Contains(Loc.Get("street_encounter.beggar.strange_amulet").Trim()));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Charity1321_ThanksHasNoSecondAward(string lang)
    {
        Assert.DoesNotContain("+5", Loc.GetIn(lang, "street_encounter.beggar.thanks"));
        Assert.Contains("+5", Loc.GetIn(lang, "street_encounter.beggar.plus_chivalry", 5));
    }

    [Theory]
    [InlineData("GiveAlms", 1350, 900, 1, 2, 0, 3)]
    [InlineData("FundOrphanage", 5400, 949, 2, 5, 0, 5)]
    [InlineData("TitheHospice", 4050, 1000, 0, 4, 0, 4)]
    [InlineData("GiveAlms", 1350, 1000, 0, 2, int.MaxValue, 0)]
    [InlineData("FundOrphanage", 5400, 1000, 0, 5, int.MaxValue - 2, 2)]
    [InlineData("TitheHospice", 4050, 300, 8, 4, int.MaxValue - 1, 1)]
    public async Task Charity1321_SanctumChecksEachMeterIndependently(
        string method, int cost, int chivalry, int gain, int reduction, int faith, int faithGain)
    {
        hero.Level = 27;
        hero.Chivalry = chivalry;
        hero.Darkness = 30;
        hero.Gold = 6000;
        var standings = FactionSystem.Instance.FactionStanding;
        standings[Faction.TheFaith] = faith;
        int shadows = standings[Faction.TheShadows];
        Screen("Y");
        await Visit(new SanctumLocation(), method);
        Assert.Equal(6000 - cost, hero.Gold);
        Assert.Equal(cost, hero.LifetimeCharityGoldDonated);
        Assert.Equal(1, hero.AlmsGivenToday + hero.OrphanageGiftsToday + hero.HospiceTithesToday);
        Assert.Equal(chivalry + gain, hero.Chivalry);
        Assert.Equal(30 - reduction, hero.Darkness);
        Assert.Equal(faith + faithGain, standings[Faction.TheFaith]);
        Assert.True(standings[Faction.TheShadows] < shadows);
        string receipt = $"Chivalry {gain:+0;-0;0}, Darkness -{reduction}, Faith standing {faithGain:+0;-0;0}";
        Assert.Equal(receipt, Assert.Single(Text().Split('\n'), r => r.Contains("Faith standing")).Trim());
    }

    private async Task TownStory1321(string key, int stage, string answer = "")
    {
        var npc = TownNPCStorySystem.MemorableNPCs[key];
        var part = npc.StoryStages.Single(s => s.StageId == stage);
        Screen(answer, "");
        var location = new HealerLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(location, terminal);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(location, hero);
        await (Task)typeof(BaseLocation).GetMethod("DisplayTownNPCEncounter", F)!
            .Invoke(location, new object[] { npc, part, key })!;
    }

    [Theory]
    [InlineData(949, 80, 12, 25)]
    [InlineData(950, 80, 5, 25)]
    [InlineData(956, 80, 5, 25)]
    [InlineData(976, 113, 5, 25)]
    [InlineData(998, 3, 2, 3)]
    [InlineData(1000, 0, 0, 0)]
    public async Task Charity1321_MarcusShowsTheActualRewardAndTheDarknessRemoved(int light, int dark, int gain, int loss)
    {
        hero.Chivalry = light;
        hero.Darkness = dark;
        int items = hero.Inventory.Count;
        await TownStory1321("Marcus_WoundedSoldier", 3);
        Assert.Equal(light + gain, hero.Chivalry);
        Assert.Equal(dark - loss, hero.Darkness);
        Assert.Equal(items, hero.Inventory.Count);
        Assert.Contains(Movement(gain, -loss), Text());
        Assert.DoesNotContain("+50 Chivalry", Text());
    }

    [Theory]
    [InlineData("1", 2, -12)]
    [InlineData("2", -50, 10)]
    public async Task Charity1321_StoryChoicesShowBothChangesAsWell(string answer, int light, int dark)
    {
        hero.Chivalry = 950;
        hero.Darkness = 950;
        await TownStory1321("Marcus_WoundedSoldier", 2, answer);
        Assert.Equal(950 + light, hero.Chivalry);
        Assert.Equal(950 + dark, hero.Darkness);
        Assert.Contains(Movement(light, dark), Text());
    }
}
