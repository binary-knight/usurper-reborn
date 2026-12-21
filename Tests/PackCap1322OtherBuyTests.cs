using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22 pack cap, the other buys: the dungeon merchant, the Music Shop, the Royal Armory, the single-player Auction
/// House and the online auction. Each is refused before payment when what it puts in the pack has no room; the gold,
/// the listing and the merchant's stock stay as they were.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322OtherBuyTests
{
    // ---------- dungeon merchant ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_DungeonMerchant(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        long gold = hero.Gold;
        var type = typeof(DungeonLocation).GetNestedType("MerchantRareItem", BindingFlags.NonPublic)!;
        var rare = Activator.CreateInstance(type, nonPublic: true)!;
        type.GetProperty("Name")!.SetValue(rare, "Rare Ring");
        type.GetProperty("Price")!.SetValue(rare, 10L);
        type.GetProperty("Type")!.SetValue(rare, "accessory");
        type.GetProperty("LootItem")!.SetValue(rare, new Item { Name = "Rare Ring", Type = ObjType.Fingers, Value = 10, IsIdentified = true });
        var dungeon = new DungeonLocation();
        var s = At(dungeon, hero, "Y");
        await WithSaves((_, _) => Call(dungeon, "PurchaseRareItem", hero, rare));
        hero.Inventory.Count.Should().Be(50);
        bool sold = (bool)type.GetProperty("Sold")!.GetValue(rare)!;
        if (pack == 49)
        {
            sold.Should().BeTrue();
            hero.Gold.Should().Be(gold - 10);
        }
        else
        {
            sold.Should().BeFalse("the merchant keeps the item");
            hero.Gold.Should().Be(gold);
            s.Flat.Should().Contain(NoRoom(50, 1));
        }
    }

    // ---------- Music Shop: an instrument over a main hand and an off hand ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_MusicShop_InstrumentOverAPair(int pack)
    {
        var hero = Hero(CharacterClass.Bard);
        hero.EquipItem(Piece("Old Main", EquipmentSlot.MainHand, h: WeaponHandedness.OneHanded), EquipmentSlot.MainHand, out var m0).Should().BeTrue(m0);
        hero.EquipItem(Piece("Old Off", EquipmentSlot.MainHand, h: WeaponHandedness.OneHanded), EquipmentSlot.OffHand, out var m1).Should().BeTrue(m1);
        Fill(hero, pack);
        long gold = hero.Gold;
        var instrument = EquipmentDatabase.GetShopWeapons(WeaponHandedness.OneHanded)
            .Where(w => w.WeaponType == WeaponType.Instrument && w.MinLevel <= hero.Level).OrderBy(w => w.MinLevel).First();
        var shop = new MusicShopLocation();
        var s = At(shop, hero, "Y");
        await WithSaves((_, _) => Call(shop, "PurchaseInstrument", instrument));
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49) hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be(instrument.Name);
        else
        {
            hero.Gold.Should().Be(gold);
            hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be("Old Main");
            s.Flat.Should().Contain(Swap(50, 1));
        }
    }

    // ---------- Royal Armory: plate over worn body armour ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_RoyalArmory_PlateOverBodyArmour(int pack)
    {
        var hero = Hero();
        hero.EquipItem(Piece("Old Body", EquipmentSlot.Body), out var m0).Should().BeTrue(m0);
        Fill(hero, pack);
        long gold = hero.Gold;
        var faction = typeof(FactionSystem).GetProperty("PlayerFaction")!;
        var was = FactionSystem.Instance.PlayerFaction;
        faction.SetValue(FactionSystem.Instance, Faction.TheCrown);
        try
        {
            var castle = new CastleLocation();
            var s = At(castle, hero, "2");
            await WithSaves((_, _) => Call(castle, "VisitRoyalArmory"));
            hero.Inventory.Count.Should().Be(50);
            if (pack == 49) hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be("Royal Guard Plate");
            else
            {
                hero.Gold.Should().Be(gold);
                hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be("Old Body");
                s.Flat.Should().Contain(Swap(50, 1));
            }
        }
        finally { faction.SetValue(FactionSystem.Instance, was); }
    }

    // ---------- single-player Auction House ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Marketplace_Buy(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        long gold = hero.Gold;
        var listings = MarketplaceSystem.Instance.Listings;
        var saved = listings.ToList();
        listings.Clear();
        var listing = new MarketplaceSystem.MarketListing
        {
            Item = new Item { Name = "Market Charm", Type = ObjType.Neck, Value = 10 },
            Seller = "Some Trader", IsNPCSeller = true, SellerNPCId = "", Price = 10, Posted = DateTime.Now,
        };
        listings.Add(listing);
        try
        {
            var market = new MarketplaceLocation();
            var s = At(market, hero, "", "1");
            await WithSaves((_, _) => Call(market, "BuyItem"));
            hero.Inventory.Count.Should().Be(50);
            if (pack == 49) MarketplaceSystem.Instance.Listings.Should().NotContain(listing);
            else
            {
                hero.Gold.Should().Be(gold);
                MarketplaceSystem.Instance.Listings.Should().Contain(listing, "the listing stays on the board");
                s.Flat.Should().Contain(NoRoom(50, 1));
            }
        }
        finally { listings.Clear(); listings.AddRange(saved); }
    }

    // ---------- online auction buy ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_OnlineAuction_Buy(int pack)
    {
        await WithSaves(async (db, _) =>
        {
            var hero = Hero();
            Fill(hero, pack);
            long gold = hero.Gold;
            var item = new Item { Name = "Auction Charm", Type = ObjType.Neck, Value = 10 };
            int id = await db.CreateAuctionListing("other", item.Name, ItemJson.WriteStore(item), 10);
            var listing = (await db.GetAuctionListing(id))!;
            var loc = new MarketplaceLocation();
            var s = At(loc, hero, "Y", "");
            await Call(loc, "ShowAuctionItemDetails", listing, item, "packer", db);
            hero.Inventory.Count.Should().Be(50);
            var after = (await db.GetAuctionListing(id))!;
            if (pack == 49)
            {
                after.Status.Should().Be("sold");
                hero.Gold.Should().Be(gold - 10);
            }
            else
            {
                after.Status.Should().Be("active", "the listing is not bought");
                hero.Gold.Should().Be(gold);
                s.Flat.Should().Contain(NoRoom(50, 1));
            }
        });
    }
}
