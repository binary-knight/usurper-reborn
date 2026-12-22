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
/// 1.3.22 pack cap, Weapon Shop: a list buy asks its questions before payment and is refused, nothing paid, when what
/// it would put in the pack does not fit; a player with room ends each flow as before. Auto-buy is refused before it
/// equips when the weapon it replaces does not fit.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322WeaponShopTests
{
    private static List<Equipment> Category(WeaponShopLocation shop, int category)
    {
        var enumType = typeof(WeaponShopLocation).GetNestedType("WeaponCategory", BindingFlags.NonPublic)!;
        return (List<Equipment>)typeof(WeaponShopLocation).GetMethod("GetShopItemsForCategory", PI)!
            .Invoke(shop, new[] { Enum.ToObject(enumType, category) })!;
    }

    private static object CategoryValue(int category) =>
        Enum.ToObject(typeof(WeaponShopLocation).GetNestedType("WeaponCategory", BindingFlags.NonPublic)!, category);

    private static bool Usable(Character hero, Equipment w) =>
        WeaponShopLocation.MeetsClass(hero.Class, w) && WeaponShopLocation.MeetsClassList(hero.Class, w) && w.MinLevel <= hero.Level
        && !w.RequiresGood && !w.RequiresEvil && !w.MysticShamanMainHandRefuses(hero.Class);

    /// <summary>Buys item <paramref name="pick"/> of a category through BuyItem, answering the script.</summary>
    private static async Task<(Screen s, Equipment item)> Buy(Character hero, int category, Func<Equipment, bool> pick, params string[] lines)
    {
        var shop = new WeaponShopLocation();
        var list = Category(shop, category);
        int idx = list.FindIndex(w => pick(w));
        idx.Should().BeGreaterThanOrEqualTo(0, "the shop sells a matching weapon");
        var s = At(shop, hero, lines);
        await WithSavesResult(() => Call(shop, "BuyItem", CategoryValue(category), idx + 1));
        return (s, list[idx]);
    }

    private static Task WithSavesResult(Func<Task> body) => WithSaves((_, _) => body());

    private static void WearPair(Character hero)
    {
        hero.EquipItem(Piece("Old Main", EquipmentSlot.MainHand, h: WeaponHandedness.OneHanded), EquipmentSlot.MainHand, out var m0).Should().BeTrue(m0);
        hero.EquipItem(Piece("Old Off", EquipmentSlot.MainHand, h: WeaponHandedness.OneHanded), EquipmentSlot.OffHand, out var m1).Should().BeTrue(m1);
    }

    // ---------- [I]nventory ----------

    [Fact]
    public async Task PackCap1322_Weapon_ToInventory_From49_Buys()
    {
        var hero = Hero();
        Fill(hero, 49);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, 0, w => Usable(hero, w), "Y", "I");
        hero.Inventory.Count.Should().Be(50);
        Added(hero).Should().ContainSingle().Which.Should().Be(item.Name);
        hero.Gold.Should().BeLessThan(gold);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(60)]
    public async Task PackCap1322_Weapon_ToInventory_NoRoom_IsRefused_NothingPaid(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        long gold = hero.Gold;
        var (s, _) = await Buy(hero, 0, w => Usable(hero, w), "Y", "I");
        hero.Inventory.Count.Should().Be(pack);
        hero.Gold.Should().Be(gold);
        s.Flat.Should().Contain(NoRoom(pack, 1));
        if (pack > Cap) s.Flat.Should().Contain(OverCap(pack));
    }

    // ---------- a weapon the player cannot use goes to the pack ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Weapon_ClassRestricted(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        long gold = hero.Gold;
        var shop = new WeaponShopLocation();
        int cat = new[] { 0, 1, 2, 3 }.First(c => Category(shop, c).Any(w => !WeaponShopLocation.MeetsClassList(hero.Class, w)));
        var (s, _) = await Buy(hero, cat, w => !WeaponShopLocation.MeetsClassList(hero.Class, w), "Y");
        if (pack == 49)
        {
            hero.Inventory.Count.Should().Be(50);
            hero.Gold.Should().BeLessThan(gold);
        }
        else
        {
            hero.Inventory.Count.Should().Be(50);
            hero.Gold.Should().Be(gold);
            s.Flat.Should().Contain(NoRoom(50, 1));
        }
    }

    // ---------- equip: what comes off must fit ----------

    [Theory]
    [InlineData(48)]
    [InlineData(49)]
    public async Task PackCap1322_Weapon_TwoHanderOverAPair(int pack)
    {
        var hero = Hero();
        WearPair(hero);
        Fill(hero, pack);
        long gold = hero.Gold;
        var (s, item) = await Buy(hero, 1, w => Usable(hero, w), "Y", "E");
        if (pack == 48)
        {
            hero.Inventory.Count.Should().Be(50, "both old weapons come off into the two free spaces");
            hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be(item.Name);
        }
        else
        {
            hero.Inventory.Count.Should().Be(49, "one free space does not hold the pair");
            hero.Gold.Should().Be(gold);
            hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be("Old Main");
            hero.GetEquipment(EquipmentSlot.OffHand)!.Name.Should().Be("Old Off");
            s.Flat.Should().Contain(Swap(49, 2));
        }
    }

    [Fact]
    public async Task PackCap1322_Weapon_EquipOverTheMainHand_At60_TellsOverCap()
    {
        var hero = Hero();
        WearPair(hero);
        Fill(hero, 60);
        long gold = hero.Gold;
        var (s, _) = await Buy(hero, 0, w => Usable(hero, w), "Y", "E", "M");
        hero.Inventory.Count.Should().Be(60);
        hero.Gold.Should().Be(gold);
        hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be("Old Main");
        s.Flat.Should().Contain(OverCap(60));
    }

    // ---------- the slot prompt cancelled ----------

    [Fact]
    public async Task PackCap1322_Weapon_SlotCancel_From49_ItemToPack_GoldPaid_AsBefore()
    {
        var hero = Hero();
        Fill(hero, 49);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, 0, w => Usable(hero, w), "Y", "E", "C");
        hero.Inventory.Count.Should().Be(50);
        Added(hero).Should().ContainSingle().Which.Should().Be(item.Name);
        hero.Gold.Should().BeLessThan(gold, "a player with room pays and gets the weapon in the pack, as before");
    }

    [Fact]
    public async Task PackCap1322_Weapon_SlotCancel_At50_CancelsThePurchase()
    {
        var hero = Hero();
        Fill(hero, 50);
        long gold = hero.Gold;
        var (s, _) = await Buy(hero, 0, w => Usable(hero, w), "Y", "E", "C");
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        s.Flat.Should().Contain(NoRoom(50, 1));
    }

    // ---------- an equip that fails for another reason ----------

    private static void WearCursedMain(Character hero)
    {
        var cursed = Piece("Cursed Main", EquipmentSlot.MainHand, h: WeaponHandedness.TwoHanded);
        cursed.IsCursed = true;
        hero.EquipItem(cursed, EquipmentSlot.MainHand, out var m).Should().BeTrue(m);
    }

    [Fact]
    public async Task PackCap1322_Weapon_CursedMainWorn_From49_FallsBackToThePack_AsBefore()
    {
        var hero = Hero();
        WearCursedMain(hero);
        Fill(hero, 49);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, 1, w => Usable(hero, w), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        Added(hero).Should().ContainSingle().Which.Should().Be(item.Name);
        hero.Gold.Should().BeLessThan(gold);
    }

    [Fact]
    public async Task PackCap1322_Weapon_CursedMainWorn_At50_IsRefusedWithTheReason_NothingPaid()
    {
        var hero = Hero();
        WearCursedMain(hero);
        Fill(hero, 50);
        long gold = hero.Gold, bought = hero.Statistics.TotalItemsBought;
        var (s, _) = await Buy(hero, 1, w => Usable(hero, w), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        hero.Statistics.TotalItemsBought.Should().Be(bought, "refused before payment, so no purchase is recorded");
        s.Flat.Should().Contain(Squash(Loc.Get("inventory.cannot_remove_cursed")));
    }

    // ---------- auto-buy ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Weapon_AutoBuy(int pack)
    {
        var hero = Hero();
        WearPair(hero);
        Fill(hero, pack);
        long gold = hero.Gold;
        var shop = new WeaponShopLocation();
        var s = At(shop, hero, "Y", "M", "");
        await WithSavesResult(() => Call(shop, "AutoBuyBestWeapon"));
        if (pack == 49)
        {
            hero.Inventory.Count.Should().Be(50);
            hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().NotBe("Old Main");
        }
        else
        {
            hero.Inventory.Count.Should().Be(50);
            hero.Gold.Should().Be(gold);
            hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be("Old Main");
            s.Flat.Should().Contain(Swap(50, 1));
        }
    }

    // ---------- a worn ID that does not resolve ----------
    // It never enters the pack (the equip drops it), so it needs no room: a full pack buys as a pack with room does.
    // Its twin wears a piece that resolves in the same slot and is still refused at 50.

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Weapon_UnknownWornId_TwoHander_GoesThrough(int pack)
    {
        var hero = Hero();
        WearUnknown(hero, EquipmentSlot.MainHand);
        Fill(hero, pack);
        long gold = hero.Gold;
        var (_, item) = await Buy(hero, 1, w => Usable(hero, w), "Y", "E");
        hero.Inventory.Count.Should().Be(pack, "nothing enters the pack");
        hero.Gold.Should().BeLessThan(gold);
        hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be(item.Name);
    }

    [Fact]
    public async Task PackCap1322_Weapon_UnknownWornId_Twin_ResolvedMain_At50_IsRefused()
    {
        var hero = Hero();
        hero.EquipItem(Piece("Old Main", EquipmentSlot.MainHand, h: WeaponHandedness.OneHanded), EquipmentSlot.MainHand, out var m).Should().BeTrue(m);
        Fill(hero, 50);
        long gold = hero.Gold;
        var (s, _) = await Buy(hero, 1, w => Usable(hero, w), "Y", "E");
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be("Old Main");
        s.Flat.Should().Contain(Swap(50, 1));
    }

    /// <summary>A guard, not a fail-first test: auto-buy let this through before the 1.3.22 room check too, and must still.</summary>
    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Weapon_UnknownWornId_AutoBuy_StillGoesThrough(int pack)
    {
        // a resolved off hand, so the main hand cannot shift across and the one-hander lands in the main hand
        var hero = Hero();
        hero.EquipItem(Piece("Old Off", EquipmentSlot.MainHand, h: WeaponHandedness.OneHanded), EquipmentSlot.OffHand, out var m).Should().BeTrue(m);
        WearUnknown(hero, EquipmentSlot.MainHand);
        Fill(hero, pack);
        long gold = hero.Gold;
        var shop = new WeaponShopLocation();
        At(shop, hero, "Y", "M", "");
        await WithSavesResult(() => Call(shop, "AutoBuyBestWeapon"));
        hero.Inventory.Count.Should().Be(pack, "nothing enters the pack");
        hero.Gold.Should().BeLessThan(gold);
        hero.GetEquipment(EquipmentSlot.MainHand).Should().NotBeNull();
        hero.GetEquipment(EquipmentSlot.OffHand)!.Name.Should().Be("Old Off");
    }

    [Fact]
    public async Task PackCap1322_Weapon_UnknownWornId_AutoBuyTwin_ResolvedMain_At50_IsRefused()
    {
        var hero = Hero();
        WearPair(hero);
        Fill(hero, 50);
        long gold = hero.Gold;
        var shop = new WeaponShopLocation();
        var s = At(shop, hero, "Y", "M", "");
        await WithSavesResult(() => Call(shop, "AutoBuyBestWeapon"));
        hero.Inventory.Count.Should().Be(50);
        hero.Gold.Should().Be(gold);
        hero.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be("Old Main");
        s.Flat.Should().Contain(Swap(50, 1));
    }
}
