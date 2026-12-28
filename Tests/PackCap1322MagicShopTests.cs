using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22 pack cap, Magic Shop accessories: the questions come before payment; a buy whose item or replaced piece has no
/// room is refused, nothing paid. An accessory for an empty slot needs no room. A wear that fails for another reason
/// (a cursed piece worn) still goes to the pack when there is room, and is refused with that reason when there is not.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322MagicShopTests
{
    private static async Task<(Screen s, Equipment item)> Buy(Character hero, string category, Func<Equipment, bool> pick, params string[] lines)
    {
        var shop = new MagicShopLocation();
        var catType = typeof(MagicShopLocation).GetNestedType("AccessoryCategory", BindingFlags.NonPublic)!;
        var cat = Enum.Parse(catType, category);
        var list = (List<Equipment>)typeof(MagicShopLocation).GetMethod("GetShopItemsForCategory", PI)!.Invoke(shop, new[] { cat })!;
        int idx = list.FindIndex(e => pick(e));
        idx.Should().BeGreaterThanOrEqualTo(0, "the shop sells a matching accessory");
        var s = At(shop, hero, lines);
        int perPage = (int)typeof(MagicShopLocation).GetField("AccessoryItemsPerPage", PS | BindingFlags.Public)!.GetValue(null)!;
        typeof(MagicShopLocation).GetField("_accessoryPage", PI)!.SetValue(shop, idx / perPage);
        await WithSaves((_, _) => Call(shop, "BuyAccessoryItem", cat, idx % perPage + 1, hero));
        return (s, list[idx]);
    }

    private static bool Wearable(Character hero, Equipment e) => e.MinLevel <= hero.Level;

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Magic_ToInventory(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        long gold = hero.Gold;
        var (s, item) = await Buy(hero, "Necklaces", e => Wearable(hero, e), "Y", "I");
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49)
        {
            Added(hero).Should().ContainSingle().Which.Should().Be(item.Name);
            hero.Gold.Should().BeLessThan(gold);
        }
        else
        {
            hero.Gold.Should().Be(gold);
            s.Flat.Should().Contain(NoRoom(50, 1));
        }
    }

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Magic_AboveTheLevel_GoesToThePack(int pack)
    {
        var hero = Hero();
        hero.Level = 1;   // a level 1 buyer, so the shop has a necklace above its level
        Fill(hero, pack);
        long gold = hero.Gold;
        var (s, _) = await Buy(hero, "Necklaces", e => e.MinLevel > hero.Level, "Y");
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49) hero.Gold.Should().BeLessThan(gold);
        else
        {
            hero.Gold.Should().Be(gold);
            s.Flat.Should().Contain(NoRoom(50, 1));
        }
    }

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Magic_WearOverANecklace(int pack)
    {
        var hero = Hero();
        hero.EquipItem(Piece("Old Neck", EquipmentSlot.Neck), out var m).Should().BeTrue(m);
        Fill(hero, pack);
        long gold = hero.Gold, bought = hero.Statistics.TotalItemsBought;
        var (s, item) = await Buy(hero, "Necklaces", e => Wearable(hero, e), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49)
        {
            hero.GetEquipment(EquipmentSlot.Neck)!.Name.Should().Be(item.Name);
            Added(hero).Should().ContainSingle().Which.Should().Be("Old Neck");
        }
        else
        {
            hero.Gold.Should().Be(gold);
            hero.Statistics.TotalItemsBought.Should().Be(bought, "refused before payment, so no purchase is recorded");
            hero.GetEquipment(EquipmentSlot.Neck)!.Name.Should().Be("Old Neck");
            s.Flat.Should().Contain(Swap(50, 1));
        }
    }

    [Fact]
    public async Task PackCap1322_Magic_EmptySlot_At50_IsNeverRefused()
    {
        var hero = Hero();
        Fill(hero, 50);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, "Necklaces", e => Wearable(hero, e), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        hero.GetEquipment(EquipmentSlot.Neck)!.Name.Should().Be(item.Name);
        hero.Gold.Should().BeLessThan(gold);
    }

    private static void WearCursedNeck(Character hero)
    {
        var cursed = Piece("Cursed Neck", EquipmentSlot.Neck);
        cursed.IsCursed = true;
        hero.EquipItem(cursed, out var m).Should().BeTrue(m);
    }

    [Fact]
    public async Task PackCap1322_Magic_CursedNeckWorn_From49_FallsBackToThePack_AsBefore()
    {
        var hero = Hero();
        WearCursedNeck(hero);
        Fill(hero, 49);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, "Necklaces", e => Wearable(hero, e), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        Added(hero).Should().ContainSingle().Which.Should().Be(item.Name);
        hero.GetEquipment(EquipmentSlot.Neck)!.Name.Should().Be("Cursed Neck");
        hero.Gold.Should().BeLessThan(gold);
    }

    [Fact]
    public async Task PackCap1322_Magic_CursedNeckWorn_At50_IsRefusedWithTheReason_NothingPaid()
    {
        var hero = Hero();
        WearCursedNeck(hero);
        Fill(hero, 50);
        long gold = hero.Gold, bought = hero.Statistics.TotalItemsBought;
        var (s, _) = await Buy(hero, "Necklaces", e => Wearable(hero, e), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        hero.Statistics.TotalItemsBought.Should().Be(bought, "refused before payment, so no purchase is recorded");
        s.Flat.Should().Contain(Squash(Loc.Get("inventory.cannot_remove_cursed")));
    }

    private static void WearTwoRings(Character hero)
    {
        hero.EquipItem(Piece("Old Left", EquipmentSlot.LFinger), EquipmentSlot.LFinger, out var m0).Should().BeTrue(m0);
        hero.EquipItem(Piece("Old Right", EquipmentSlot.RFinger), EquipmentSlot.RFinger, out var m1).Should().BeTrue(m1);
    }

    [Fact]
    public async Task PackCap1322_Magic_RingFingerCancel_From49_EndsAsBefore()
    {
        // Before the cap the finger cancel already handed the gold back and kept the ring; it still does.
        var hero = Hero();
        WearTwoRings(hero);
        Fill(hero, 49);
        long gold = hero.Gold;
        await Buy(hero, "Rings", e => Wearable(hero, e), "Y", "E", "C");
        hero.Inventory.Count.Should().Be(49);
        hero.Gold.Should().Be(gold);
        hero.GetEquipment(EquipmentSlot.LFinger)!.Name.Should().Be("Old Left");
        hero.GetEquipment(EquipmentSlot.RFinger)!.Name.Should().Be("Old Right");
    }

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Magic_RingOverAWornRing(int pack)
    {
        var hero = Hero();
        WearTwoRings(hero);
        Fill(hero, pack);
        long gold = hero.Gold, bought = hero.Statistics.TotalItemsBought;
        var (s, item) = await Buy(hero, "Rings", e => Wearable(hero, e), "Y", "E", "L");
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49) hero.GetEquipment(EquipmentSlot.LFinger)!.Name.Should().Be(item.Name);
        else
        {
            hero.Gold.Should().Be(gold);
            hero.Statistics.TotalItemsBought.Should().Be(bought, "refused before payment, so no purchase is recorded");
            hero.GetEquipment(EquipmentSlot.LFinger)!.Name.Should().Be("Old Left");
            s.Flat.Should().Contain(Swap(50, 1));
        }
    }

    // ---------- a worn ID that does not resolve ----------
    // It never enters the pack, so it needs no room: a full pack buys as a pack with room does. The twin wears a
    // necklace that resolves and is still refused at 50.

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Magic_UnknownWornId_GoesThrough(int pack)
    {
        var hero = Hero();
        WearUnknown(hero, EquipmentSlot.Neck);
        Fill(hero, pack);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, "Necklaces", e => Wearable(hero, e), "Y", "E");
        hero.Inventory.Count.Should().Be(pack, "nothing enters the pack");
        hero.Gold.Should().BeLessThan(gold);
        hero.GetEquipment(EquipmentSlot.Neck)!.Name.Should().Be(item.Name);
    }

    [Fact]
    public async Task PackCap1322_Magic_UnknownWornId_Twin_ResolvedNeck_At50_IsRefused()
    {
        var hero = Hero();
        hero.EquipItem(Piece("Old Neck", EquipmentSlot.Neck), out var m).Should().BeTrue(m);
        Fill(hero, 50);
        long gold = hero.Gold;
        var (s, _) = await Buy(hero, "Necklaces", e => Wearable(hero, e), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        hero.GetEquipment(EquipmentSlot.Neck)!.Name.Should().Be("Old Neck");
        s.Flat.Should().Contain(Swap(50, 1));
    }
}
