using System.Reflection;
using FluentAssertions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class AwakeningUnlock1318Tests
{
    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public void AwareAnnouncement_NamesTheShopOptionAndItsSeparateLevelGate(string lang)
    {
        var table = typeof(MagicShopLocation).GetField("EnchantTiers", BindingFlags.NonPublic | BindingFlags.Static)!;
        var tiers = ((string name, int, long, int, int minLevel, string)[])table.GetValue(null)!;
        var touch = tiers[5];
        touch.name.Should().Be("magic_shop.tier_oceans_touch");
        string offer = Loc.GetIn(lang, "ocean.stage.2.opens");
        offer.Should().Contain(Loc.GetIn(lang, touch.name)).And.Contain("6").And.Contain(touch.minLevel.ToString());
        string row = "  " + Loc.GetIn(lang, "ocean.awakening_opens", offer);
        row.Length.Should().BeLessThanOrEqualTo(79);
    }
}
