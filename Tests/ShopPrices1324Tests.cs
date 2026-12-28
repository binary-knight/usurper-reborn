using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24, the shops: a list shows the price the counter takes; the armor auto-buy spends the gold on the most armor and
/// leaves out what the pack already holds; Groggo's menu names the price he takes; the auction board keeps the whole tag
/// after a long name. The king taxes sales and the hero is well liked, so the plain value is never the price.
/// </summary>
[Collection("SharedGameSingletons")]
public class ShopPrices1324Tests : IDisposable
{
    private readonly King? _kingBefore = CastleLocation.GetCurrentKing();
    private readonly string _langBefore = GameConfig.Language;
    private readonly bool _pacingBefore = Pacing.Disabled;

    public ShopPrices1324Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        var king = King.CreateNewKing("Tax Ruler", CharacterAI.Human, CharacterSex.Male);
        king.KingTaxPercent = 5;
        king.CityTaxPercent = 2;
        CastleLocation.SetKing(king);
    }

    public void Dispose()
    {
        CastleLocation.SetKing(_kingBefore!);
        GameConfig.Language = _langBefore;
        Pacing.Disabled = _pacingBefore;
    }

    private static Character Liked(long gold = 50_000_000)
    {
        var hero = Hero(gold: gold);
        hero.Chivalry = 1000;
        AlignmentSystem.Instance.GetPriceModifier(hero, isShadyShop: false).Should().BeLessThan(1f);
        return hero;
    }

    // ---------- the lists ----------

    /// <summary>The numbers of row <paramref name="number"/> after its 26 column name ("--" is no level).</summary>
    private static List<string> RowNumbers(string text, int number)
    {
        string row = text.Split('\n').Last(r => Regex.IsMatch(r, $@"^\s*{number}\. "));
        return Regex.Matches(row.Substring(31), @"--|\d[\d,]*").Select(m => m.Value).ToList();
    }

    private static object WeaponCategory(int c) =>
        Enum.ToObject(typeof(WeaponShopLocation).GetNestedType("WeaponCategory", BindingFlags.NonPublic)!, c);

    [Theory]
    [InlineData(0, 2)] [InlineData(1, 2)] [InlineData(2, 2)] [InlineData(3, 3)]
    public async Task TheWeaponList_ShowsThePriceTheCounterTakes(int category, int priceColumn)
    {
        var hero = Liked();
        var shop = new WeaponShopLocation();
        var list = (List<Equipment>)typeof(WeaponShopLocation).GetMethod("GetShopItemsForCategory", PI)!.Invoke(shop, new[] { WeaponCategory(category) })!;
        int number = list.Take(5).ToList().FindIndex(w => w.MinLevel <= hero.Level && w.Value >= 100) + 1;
        number.Should().BeGreaterThan(0);
        var s = At(shop, hero, "Y", "I");
        typeof(WeaponShopLocation).GetMethod("ShowCategoryItems", PI)!.Invoke(shop, new[] { WeaponCategory(category) });
        string shown = RowNumbers(s.Text, number)[priceColumn];
        long gold = hero.Gold;
        await WithSaves((_, _) => Call(shop, "BuyItem", WeaponCategory(category), number));
        hero.Gold.Should().BeLessThan(gold);
        shown.Should().Be($"{gold - hero.Gold:N0}");
    }

    /// <summary>The same list as the client gets it: price and "affordable" are the counter's.</summary>
    [Fact]
    public void TheWeaponListOfTheClient_CarriesThePriceTheCounterTakes()
    {
        var shop = new WeaponShopLocation();
        var first = ((List<Equipment>)typeof(WeaponShopLocation).GetMethod("GetShopItemsForCategory", PI)!.Invoke(shop, new[] { WeaponCategory(0) })!).First();
        long total = ShopPricing.Total(Liked(), first.Value, weaponShop: true);
        total.Should().BeGreaterThan(0).And.NotBe(first.Value);
        bool mode = GameConfig.ElectronMode;
        var console = Console.Out;
        foreach (var purse in new[] { total, total - 1 })
        {
            var output = new System.IO.StringWriter();
            At(shop, Liked(purse));
            try
            {
                GameConfig.ElectronMode = true;
                Console.SetOut(output);
                typeof(WeaponShopLocation).GetMethod("ShowCategoryItems", PI)!.Invoke(shop, new[] { WeaponCategory(0) });
            }
            finally
            {
                Console.SetOut(console);
                GameConfig.ElectronMode = mode;
            }
            var json = Regex.Match(output.ToString(), @"usurper:(\{""e"":""shop_browse"".*?\})\x07").Groups[1].Value;
            json.Should().NotBeEmpty();
            var item = System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("d").GetProperty("items")[0];
            item.GetProperty("price").GetInt64().Should().Be(total);
            item.GetProperty("affordable").GetBoolean().Should().Be(purse >= total);
        }
    }

    [Theory]
    [InlineData(EquipmentSlot.Head)] [InlineData(EquipmentSlot.Body)]
    public async Task TheArmorList_ShowsThePriceTheCounterTakes(EquipmentSlot slot)
    {
        var hero = Liked();
        var shop = new ArmorShopLocation();
        var list = (List<Equipment>)typeof(ArmorShopLocation).GetMethod("GetShopArmorForSlot", PI)!.Invoke(shop, new object[] { slot })!;
        int number = list.Take(5).ToList().FindIndex(a => a.MinLevel <= hero.Level && a.Value >= 100) + 1;
        number.Should().BeGreaterThan(0);
        var s = At(shop, hero, "Y", "I");
        typeof(ArmorShopLocation).GetMethod("ShowSlotItems", PI)!.Invoke(shop, new object[] { slot });
        string shown = RowNumbers(s.Text, number)[2];
        long gold = hero.Gold;
        await WithSaves((_, _) => Call(shop, "BuyItem", slot, number));
        hero.Gold.Should().BeLessThan(gold);
        shown.Should().Be($"{gold - hero.Gold:N0}");
    }

    [Fact]
    public async Task TheMusicList_ShowsThePriceTheCounterTakes()
    {
        var hero = Liked();
        var shop = new MusicShopLocation();
        var s = At(shop, hero, "1", "Y");
        long gold = hero.Gold;
        await WithSaves((_, _) => Call(shop, "BuyInstruments"));
        hero.Gold.Should().BeLessThan(gold);
        RowNumbers(s.Text, 1)[2].Should().Be($"{gold - hero.Gold:N0}");
    }

    /// <summary>A purse between the plain value and the taxed price: the music list greys the row, as the counter refuses it.</summary>
    [Fact]
    public async Task TheMusicList_GreysWhatTheCounterRefuses()
    {
        var item = EquipmentDatabase.GetShopWeapons(WeaponHandedness.OneHanded).Where(w => w.WeaponType == WeaponType.Instrument)
            .OrderBy(i => i.MinLevel).ThenBy(i => i.Value).First();
        long total = CityControlSystem.CalculateTaxedPrice(item.Value).total;
        foreach (var (purse, buys) in new[] { (total - 1, false), (total, true) })
        {
            var hero = Liked(purse);
            var output = new System.IO.MemoryStream();
            var term = new TerminalEmulator(new LineStream(new[] { "1", "Y" }.Concat(Enumerable.Repeat("", 10))), output);
            var shop = new MusicShopLocation();
            At(shop, hero);
            typeof(BaseLocation).GetField("terminal", PI)!.SetValue(shop, term);
            await WithSaves((_, _) => Call(shop, "BuyInstruments"));
            term.StreamWriterInternal?.Flush();
            string raw = System.Text.Encoding.UTF8.GetString(output.ToArray());
            raw.Contains("\u001b[37m" + ItemNames.Column(item, 26)).Should().Be(buys, $"drawn as one the purse of {purse} buys");
            (hero.Gold < purse).Should().Be(buys);
        }
    }

    // ---------- the armor auto-buy ----------

    private static List<Equipment> Offers(ArmorShopLocation shop, Character hero, EquipmentSlot slot) =>
        (List<Equipment>)typeof(ArmorShopLocation).GetMethod("AutoBuyOffers", PI)!.Invoke(shop, new object[] { slot, hero.GetEquipment(slot)?.ArmorClass ?? 0 })!;

    /// <summary>The most armor any walk through the slots gets that leaves some slots out and takes the best piece it can pay in the others.</summary>
    private static int BestWalk(ArmorShopLocation shop, Character hero)
    {
        var offers = ArmorSlots.Select(slot => Offers(shop, hero, slot)
            .Select(a => (a.ArmorClass, Total: ShopPricing.Total(hero, a.Value, weaponShop: false))).ToList()).ToList();
        int best = 0;
        for (int skip = 0; skip < 1 << ArmorSlots.Length; skip++)
        {
            long gold = hero.Gold;
            int gain = 0;
            for (int i = 0; i < ArmorSlots.Length; i++)
            {
                if ((skip >> i & 1) != 0) continue;
                var pick = offers[i].FirstOrDefault(o => o.Total <= gold);
                gain += pick.ArmorClass;
                gold -= pick.Total;
            }
            best = Math.Max(best, gain);
        }
        return best;
    }

    [Theory]
    [InlineData(3_000)] [InlineData(5_285)] [InlineData(20_000)] [InlineData(60_000)]
    public async Task AutoBuy_BuysAtLeastTheArmorOfEveryOtherWalkThroughTheSlots(long gold)
    {
        var hero = Liked(gold);
        var shop = new ArmorShopLocation();
        At(shop, hero, "Y", "");
        int wanted = BestWalk(shop, hero);
        wanted.Should().BeGreaterThan(0);
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        hero.Gold.Should().BeGreaterThanOrEqualTo(0);
        ArmorSlots.Sum(slot => hero.GetEquipment(slot)?.ArmorClass ?? 0).Should().BeGreaterThanOrEqualTo(wanted);
    }

    /// <summary>With gold for everything each slot gets its best piece, as before, and what is paid is what the plan says.</summary>
    [Theory]
    [InlineData(0)] [InlineData(3)]
    public async Task AutoBuy_WithGoldForAll_BuysTheBestOfEverySlot_AtThePlannedPrice(int cachePurchases)
    {
        var hero = Liked();
        hero.SmugglersCachePurchases = cachePurchases;
        var shop = new ArmorShopLocation();
        At(shop, hero, "Y", "");
        var best = ArmorSlots.ToDictionary(slot => slot, slot => Offers(shop, hero, slot).First().ArmorClass);
        long planned = shop.PlanAutoBuy().Sum(p => p.Total), gold = hero.Gold;
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        foreach (var slot in ArmorSlots) hero.GetEquipment(slot)!.ArmorClass.Should().Be(best[slot], slot.ToString());
        (gold - hero.Gold).Should().Be(planned);
        hero.SmugglersCachePurchases.Should().Be(0);
    }

    private static Item Packed(Character hero, Equipment piece)
    {
        var item = hero.ConvertEquipmentToLegacyItem(piece);
        item.IsIdentified = true;
        hero.Inventory.Add(item);
        return item;
    }

    [Theory]
    [InlineData("Y")] [InlineData("P")]
    public async Task AutoBuy_DoesNotSellAPieceThatWaitsInThePack(string way)
    {
        var hero = Liked();
        var shop = new ArmorShopLocation();
        At(shop, hero);
        var helm = Offers(shop, hero, EquipmentSlot.Head).First();
        Packed(hero, helm);
        var s = At(shop, hero, way == "Y" ? new[] { "Y" } : new[] { "P" }.Concat(Enumerable.Repeat("Y", 9)).ToArray());
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        hero.GetEquipment(EquipmentSlot.Head).Should().BeNull("the pack holds the best helm the shop has for this hero");
        hero.GetEquipment(EquipmentSlot.Body).Should().NotBeNull("the other slots are bought");
        if (way == "P") s.Flat.Should().Contain(Squash(Loc.Get("armor_shop.autobuy_already_best", EquipmentSlot.Head.GetDisplayName(), ItemNames.Display(helm))));
    }

    /// <summary>What cannot be put on, is not known, or is weaker than the shop's best does not close the slot.</summary>
    [Theory]
    [InlineData("weaker")] [InlineData("unidentified")] [InlineData("cursed")] [InlineData("above the level")]
    public async Task AutoBuy_StillSells_WhenThePackHoldsNothingAsGoodToWear(string what)
    {
        var hero = Liked();
        var shop = new ArmorShopLocation();
        At(shop, hero);
        var offers = Offers(shop, hero, EquipmentSlot.Head);
        var item = Packed(hero, what == "weaker" ? offers.Last(o => o.ArmorClass < offers[0].ArmorClass) : offers[0]);
        if (what == "unidentified") item.IsIdentified = false;
        if (what == "cursed") item.IsCursed = item.Cursed = true;
        if (what == "above the level") item.MinLevel = hero.Level + 1;
        At(shop, hero, "Y", "");
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        hero.GetEquipment(EquipmentSlot.Head)!.ArmorClass.Should().Be(offers[0].ArmorClass);
    }

    // ---------- Groggo ----------

    [Theory]
    [InlineData("1", 1000, 0)] [InlineData("2", 1000, 0)] [InlineData("3", 1000, 0)]
    [InlineData("1", 0, 1000)] [InlineData("2", 0, 1000)] [InlineData("3", 0, 1000)]
    [InlineData("1", 0, 0)] [InlineData("2", 0, 0)] [InlineData("3", 0, 0)]
    public async Task GroggosMenu_NamesThePriceHeTakes(string choice, long chivalry, long darkness)
    {
        foreach (var lang in new[] { "en", "es", "fr", "hu", "it", "zh" })
        {
            GameConfig.Language = lang;
            var hero = Hero();
            hero.Chivalry = chivalry;
            hero.Darkness = darkness;
            var alley = new DarkAlleyLocation();
            var s = At(alley, hero, choice);
            long gold = hero.Gold;
            await Call(alley, "VisitGroggoMagic");
            string row = s.Text.Split('\n').Single(r => r.StartsWith($"  ({choice}) "));
            hero.Gold.Should().BeLessThan(gold);
            Regex.Match(row, @" - (\d[\d,]*) ").Groups[1].Value.Should().Be($"{gold - hero.Gold:N0}", $"{lang}: {row}");
            TextWidth.Width(row).Should().BeLessThanOrEqualTo(79, $"{lang}: {row}");
        }
    }

    // ---------- the auction board ----------

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task TheAuctionBoard_KeepsTheWholeTagAfterALongName(string lang)
    {
        GameConfig.Language = lang;
        var market = MarketplaceSystem.Instance;
        var saved = market.Listings.ToList();
        market.ClearAllListings();
        try
        {
            const string Long = "Bartholomeus Ironfoot", Short = "Bryn";
            foreach (var (seller, npc) in new[] { (Long, true), (Short, true), (Long, false) })
            {
                market.ListItem(seller, new Item { Name = "Plain Ring", Value = 100 }, 500);
                market.Listings.Last().IsNPCSeller = npc;
            }
            var place = new MarketplaceLocation();
            var s = At(place, Hero(), "");
            await Call(place, "ShowBoard");
            string tag = Loc.Get("marketplace.npc_tag");
            var rows = s.Text.Split('\n').Where(r => r.Contains("Plain Ring")).ToList();
            rows.Should().HaveCount(3).And.OnlyContain(r => TextWidth.Width(r) <= 79);
            rows.Count(r => r.Contains("Bartholome") && r.Contains(" " + tag)).Should().Be(1, string.Join("\n", rows));
            rows.Count(r => r.Contains($"{Short} {tag}")).Should().Be(1);
            rows.Count(r => r.Contains("Bartholomeus Ironf ") && !r.Contains("(") && !r.Contains("（")).Should().Be(1, "a player's name keeps all 18 columns");
        }
        finally
        {
            market.ClearAllListings();
            market.Listings.AddRange(saved);
        }
    }

    // ---------- the partner's gear list ----------

    /// <summary>A guard, green before 1.3.24 too: the refusal note may wrap, the level it names is on the screen all the same.</summary>
    [Fact]
    public void ThePartnersGearList_NamesTheLevelAWeaponAsksFor_HoweverLongItsName()
    {
        var mate = Wearer("npc_low", "Low Mate");
        for (int length = 4; length <= 39; length++)
        {
            var blade = Piece(new string('W', length), EquipmentSlot.MainHand, minLevel: 60, h: WeaponHandedness.OneHanded);
            blade.IsIdentified = true;
            blade.StrengthBonus = 5;
            var home = new HomeLocation();
            var s = At(home, Hero());
            var list = new List<(Equipment item, bool isEquipped, EquipmentSlot? fromSlot, Item? source)> { (blade, false, null, null) };
            typeof(BaseLocation).GetMethod("DisplayEquipmentItemList", PI)!.Invoke(home, new object[] { list, mate, EquipmentSlot.MainHand });
            s.Flat.Should().Contain($"[{Loc.Get("ui.requires_level", 60)}]", $"a name of {length}");
        }
    }
}
