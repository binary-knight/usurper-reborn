using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22 pack cap, Armor Shop: a list buy is refused before payment when the piece (to the pack) or the worn piece it
/// replaces does not fit; auto-buy goes piece by piece and skips, unpaid, each piece whose worn one has no room.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322ArmorShopTests
{
    private static List<Equipment> ForSlot(ArmorShopLocation shop, EquipmentSlot slot) =>
        (List<Equipment>)typeof(ArmorShopLocation).GetMethod("GetShopArmorForSlot", PI)!.Invoke(shop, new object[] { slot })!;

    private static bool Usable(Character hero, Equipment a) =>
        ArmorShopLocation.MeetsClass(hero.Class, a) && a.MinLevel <= hero.Level && !a.RequiresGood && !a.RequiresEvil && a.CanEquip(hero, out _);

    private static async Task<(Screen s, Equipment item)> Buy(Character hero, EquipmentSlot slot, Func<Equipment, bool> pick, params string[] lines)
    {
        var shop = new ArmorShopLocation();
        var list = ForSlot(shop, slot);
        int idx = list.FindIndex(a => pick(a));
        idx.Should().BeGreaterThanOrEqualTo(0, "the shop sells a matching piece");
        var s = At(shop, hero, lines);
        await WithSaves((_, _) => Call(shop, "BuyItem", slot, idx + 1));
        return (s, list[idx]);
    }

    private static void WearAll(Character hero)
    {
        foreach (var slot in ArmorSlots)
            hero.EquipItem(Piece($"Old {slot}", slot), out var m).Should().BeTrue(m);
    }

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Armor_ToInventory(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        long gold = hero.Gold;
        var (s, item) = await Buy(hero, EquipmentSlot.Body, a => Usable(hero, a), "Y", "I");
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
    public async Task PackCap1322_Armor_AboveTheLevel_GoesToThePack(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        long gold = hero.Gold;
        var (s, _) = await Buy(hero, EquipmentSlot.Body, a => a.MinLevel > hero.Level && !a.RequiresGood && !a.RequiresEvil, "Y");
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49) hero.Gold.Should().BeLessThan(gold);
        else
        {
            hero.Gold.Should().Be(gold);
            s.Flat.Should().Contain(NoRoom(50, 1));
        }
    }

    /// <summary>
    /// A cursed piece worn in the slot: the equip fails for that reason. From 49 the bought piece falls back to the pack
    /// as before, paid; at 50 the buy is refused before payment with the reason, and no purchase is recorded.
    /// </summary>
    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Armor_CursedPieceWorn(int pack)
    {
        var hero = Hero();
        var cursed = Piece("Cursed Body", EquipmentSlot.Body);
        cursed.IsCursed = true;
        hero.EquipItem(cursed, out var m).Should().BeTrue(m);
        Fill(hero, pack);
        long gold = hero.Gold, bought = hero.Statistics.TotalItemsBought;
        var (s, item) = await Buy(hero, EquipmentSlot.Body, a => Usable(hero, a), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be("Cursed Body");
        if (pack == 49)
        {
            Added(hero).Should().ContainSingle().Which.Should().Be(item.Name);
            hero.Gold.Should().BeLessThan(gold);
            hero.Statistics.TotalItemsBought.Should().Be(bought + 1);
        }
        else
        {
            hero.Gold.Should().Be(gold);
            hero.Statistics.TotalItemsBought.Should().Be(bought, "refused before payment, so no purchase is recorded");
            s.Flat.Should().Contain(Squash(Loc.Get("inventory.cannot_remove_cursed")));
        }
    }

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Armor_EquipOverAWornPiece(int pack)
    {
        var hero = Hero();
        hero.EquipItem(Piece("Old Body", EquipmentSlot.Body), out var m).Should().BeTrue(m);
        Fill(hero, pack);
        long gold = hero.Gold, bought = hero.Statistics.TotalItemsBought;
        var (s, item) = await Buy(hero, EquipmentSlot.Body, a => Usable(hero, a), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49)
        {
            hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be(item.Name);
            Added(hero).Should().ContainSingle().Which.Should().Be("Old Body");
        }
        else
        {
            hero.Gold.Should().Be(gold);
            hero.Statistics.TotalItemsBought.Should().Be(bought, "refused before payment, so no purchase is recorded");
            hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be("Old Body");
            s.Flat.Should().Contain(Swap(50, 1));
        }
    }

    [Fact]
    public async Task PackCap1322_Armor_AutoBuy_NineWorn_From48_BuysTwo_RefusesTheRest()
    {
        var hero = Hero();
        WearAll(hero);
        Fill(hero, 48);
        long gold = hero.Gold;
        var shop = new ArmorShopLocation();
        var s = At(shop, hero, "Y", "");
        var plan = shop.PlanAutoBuy();
        plan.Count.Should().BeGreaterThan(2, "more upgrades than free spaces");
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        hero.Inventory.Count.Should().Be(50);
        ArmorSlots.Count(slot => hero.GetEquipment(slot)!.Name != $"Old {slot}").Should().Be(2);
        hero.GetEquipment(plan[0].Slot)!.Name.Should().Be(plan[0].Armor.Name);
        hero.GetEquipment(plan[1].Slot)!.Name.Should().Be(plan[1].Armor.Name);
        (gold - hero.Gold).Should().Be(plan[0].Total + plan[1].Total);
        s.Flat.Should().Contain(Swap(50, 1));
    }

    [Fact]
    public async Task PackCap1322_Armor_AutoBuy_At60_TellsOverCap_NothingPaid()
    {
        var hero = Hero();
        WearAll(hero);
        Fill(hero, 60);
        long gold = hero.Gold;
        var shop = new ArmorShopLocation();
        var s = At(shop, hero, "Y", "");
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        hero.Inventory.Count.Should().Be(60);
        hero.Gold.Should().Be(gold);
        ArmorSlots.All(slot => hero.GetEquipment(slot)!.Name == $"Old {slot}").Should().BeTrue();
        s.Flat.Should().Contain(OverCap(60));
    }

    [Fact]
    public async Task PackCap1322_Armor_AutoBuyPerSlot_At50_IsRefused_NothingPaid()
    {
        var hero = Hero();
        WearAll(hero);
        Fill(hero, 50);
        long gold = hero.Gold;
        var shop = new ArmorShopLocation();
        var s = At(shop, hero, "P", "Y", "C", "");
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        ArmorSlots.All(slot => hero.GetEquipment(slot)!.Name == $"Old {slot}").Should().BeTrue();
        s.Flat.Should().Contain(Swap(50, 1));
    }

    // ---------- a worn ID that does not resolve ----------
    // It never enters the pack, so it needs no room: a full pack buys as a pack with room does. Each twin wears a piece
    // that resolves in the same slot and is still refused at 50, nothing paid for it.

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Armor_UnknownWornId_GoesThrough(int pack)
    {
        var hero = Hero();
        WearUnknown(hero, EquipmentSlot.Body);
        Fill(hero, pack);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, EquipmentSlot.Body, a => Usable(hero, a), "Y", "E");
        hero.Inventory.Count.Should().Be(pack, "nothing enters the pack");
        hero.Gold.Should().BeLessThan(gold);
        hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be(item.Name);
    }

    [Fact]
    public async Task PackCap1322_Armor_UnknownWornId_Twin_ResolvedBody_At50_IsRefused()
    {
        var hero = Hero();
        hero.EquipItem(Piece("Old Body", EquipmentSlot.Body), out var m).Should().BeTrue(m);
        Fill(hero, 50);
        long gold = hero.Gold, bought = hero.Statistics.TotalItemsBought;
        var (s, _) = await Buy(hero, EquipmentSlot.Body, a => Usable(hero, a), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        hero.Statistics.TotalItemsBought.Should().Be(bought);
        hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be("Old Body");
        s.Flat.Should().Contain(Swap(50, 1));
    }

    /// <summary>
    /// Only the body slot is worn; every other planned piece goes into an empty slot and needs no room. The unresolved
    /// rows are a guard, not a fail-first test: auto-buy let them through before the 1.3.22 room check too, and must still.
    /// The resolved twin at 50 is refused.
    /// </summary>
    [Theory]
    [InlineData(49, false)]
    [InlineData(50, false)]
    [InlineData(50, true)]
    public async Task PackCap1322_Armor_UnknownWornId_AutoBuy_StillGoesThrough(int pack, bool twinResolvedBody)
    {
        var hero = Hero();
        if (twinResolvedBody) hero.EquipItem(Piece("Old Body", EquipmentSlot.Body), out var m).Should().BeTrue(m);
        else WearUnknown(hero, EquipmentSlot.Body);
        Fill(hero, pack);
        long gold = hero.Gold;
        var shop = new ArmorShopLocation();
        var s = At(shop, hero, "Y", "");
        var plan = shop.PlanAutoBuy();
        var body = plan.Single(p => p.Slot == EquipmentSlot.Body);
        long all = plan.Sum(p => p.Total);
        await WithSaves((_, _) => Call(shop, "AutoBuyBestArmor"));
        hero.Inventory.Count.Should().Be(pack, "nothing enters the pack");
        if (!twinResolvedBody)
        {
            hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be(body.Armor.Name);
            (gold - hero.Gold).Should().Be(all);
        }
        else
        {
            hero.GetEquipment(EquipmentSlot.Body)!.Name.Should().Be("Old Body");
            (gold - hero.Gold).Should().Be(all - body.Total, "the body piece is refused, nothing paid for it");
            s.Flat.Should().Contain(Swap(50, 1));
        }
    }
}
