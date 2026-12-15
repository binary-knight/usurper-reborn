using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class SupplyQuotes1318Tests : IDisposable
{
    private readonly King? previous = CastleLocation.GetCurrentKing();
    private readonly FactionSaveData factions = FactionSystem.Instance.Serialize();
    private readonly bool pacing = Pacing.Disabled;
    private readonly King ruler = King.CreateNewKing("Ruler", CharacterAI.Human, CharacterSex.Male);

    public SupplyQuotes1318Tests()
    {
        FactionSystem.Instance.Reset();
        Pacing.Disabled = true;
        ruler.KingTaxPercent = 5;
        ruler.CityTaxPercent = 2;
        CastleLocation.SetKing(ruler);
    }

    public void Dispose()
    {
        CastleLocation.SetKing(previous!);
        Pacing.Disabled = pacing;
        FactionSystem.Instance.Reset();
        FactionSystem.Instance.Deserialize(factions);
    }

    [Theory]
    [InlineData(2240, 29, 13)]
    [InlineData(2246, 29, 13)]
    [InlineData(2247, 29, 14)]
    [InlineData(2247, 12, 12)]
    [InlineData(159, 29, 0)]
    [InlineData(160, 29, 1)]
    public void AffordabilityUsesTheTaxOnTheOrder(long gold, int capacity, int expected) =>
        Assert.Equal(expected, HealerLocation.AffordableSupplies(gold, 150, capacity));

    private static async Task<string> Order(Character hero, string method, int count, string confirmation)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var shop = new HealerLocation();
        using var screen = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { count.ToString(), confirmation, "", "" }), screen);
        typeof(BaseLocation).GetField("terminal", flags)!.SetValue(shop, term);
        typeof(BaseLocation).GetField("currentPlayer", flags)!.SetValue(shop, hero);
        await (Task)typeof(HealerLocation).GetMethod(method, flags)!.Invoke(shop, null)!;
        term.StreamWriterInternal?.Flush();
        return Encoding.UTF8.GetString(screen.ToArray());
    }

    [Theory]
    [InlineData("BuyPotions", 10, 14, 2247)]
    [InlineData("BuyManaPotions", 11, 3, 673)]
    [InlineData("BuyAntidotes", 10, 2, 160)]
    public async Task RoundedBatchCanBeDeclinedBeforeDebiting(string method, int level, int quantity, long gold)
    {
        var hero = new Character { Name1 = "Buyer", Name2 = "Buyer", Level = level, Gold = gold, Healing = 0,
            ManaPotions = 0, Antidotes = 0, AI = CharacterAI.Human };
        var output = await Order(hero, method, quantity, "N");
        Assert.Contains(Loc.Get("healer.cost_line", $"{gold:N0}"), output);
        Assert.Contains(Loc.Get("healer.go_ahead_pay").Trim(), output);
        Assert.Equal(gold, hero.Gold);
        Assert.Equal(0, hero.Healing + hero.ManaPotions + hero.Antidotes);
        await Order(hero, method, quantity, "Y");
        Assert.Equal(0, hero.Gold);
        Assert.Equal(quantity, hero.Healing + hero.ManaPotions + hero.Antidotes);
    }

    [Fact]
    public async Task ExactUnitPriceNeedsNoExtraInput()
    {
        var hero = new Character { Name1 = "Buyer", Name2 = "Buyer", Level = 10, Gold = 160, Healing = 0 };
        var output = await Order(hero, "BuyPotions", 1, "N");
        Assert.DoesNotContain(Loc.Get("healer.go_ahead_pay").Trim(), output);
        Assert.Equal(1, hero.Healing);
        Assert.Equal(0, hero.Gold);
    }

    [Fact]
    public async Task CappedRatesMatchTheReceipt()
    {
        ruler.KingTaxPercent = 10;
        ruler.CityTaxPercent = 10;
        var hero = new Character { Name1 = "Buyer", Name2 = "Buyer", Level = 10, Gold = 400, Healing = 0 };
        var output = await Order(hero, "BuyPotions", 2, "Y");
        Assert.Contains($"{Loc.Get("city.total")}: 345 ", output);
        Assert.Equal(55, hero.Gold);
    }
}
