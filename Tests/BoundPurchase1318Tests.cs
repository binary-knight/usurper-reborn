using System.Reflection;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class BoundPurchase1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo FactionField = typeof(FactionSystem).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? oldFaction = FactionField.GetValue(null);
    private readonly King? king = CastleLocation.GetCurrentKing();
    private readonly string language = GameConfig.Language;
    private readonly bool pacing = Pacing.Disabled;
    private const long Gold = 90_000;
    private readonly Character player = TeamCornerRig.Hero(gold: Gold);

    public BoundPurchase1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
        CastleLocation.SetKing(null!);
        var faction = new FactionSystem();
        var data = faction.Serialize();
        data.PlayerFaction = (int)Faction.TheCrown;
        data.FactionRank = 1;
        faction.Deserialize(data);
    }

    public void Dispose()
    {
        FactionField.SetValue(null, oldFaction);
        CastleLocation.SetKing(king!);
        Pacing.Disabled = pacing;
        GameConfig.Language = language;
    }

    private Equipment Bind(EquipmentSlot slot, WeaponHandedness hands = WeaponHandedness.None)
    {
        var item = new Equipment { Name = "Bound fixture", Slot = slot, Handedness = hands, IsCursed = true };
        player.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(item);
        return item;
    }

    private async Task<string> Run(BaseLocation shop, string method, string[] lines, params object[] args)
    {
        var rig = new TeamCornerRig(player, lines);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(shop, rig.Term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(shop, player);
        await (Task)shop.GetType().GetMethod(method, Private)!.Invoke(shop, args)!;
        return rig.Shown();
    }

    private void NoSale()
    {
        Assert.Equal(Gold, player.Gold);
        Assert.Equal(0, player.Statistics.TotalGoldSpent);
        Assert.Equal(0, player.Statistics.TotalItemsBought);
        Assert.Equal(0, player.Statistics.MostExpensivePurchase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BardWithBoundHandGetsTheInstrumentOrKeepsThePrice(bool full)
    {
        player.Class = CharacterClass.Bard;
        var bound = Bind(EquipmentSlot.MainHand, WeaponHandedness.OneHanded);
        var instrument = new Equipment { Name = "Test Lute", WeaponType = WeaponType.Instrument,
            Slot = EquipmentSlot.MainHand, Handedness = WeaponHandedness.OneHanded, Value = 450,
            CharismaBonus = 7, WeaponPower = 11 };
        if (full)
            for (int i = 0; i < GameConfig.MaxInventoryItems; i++) player.Inventory.Add(new Item());

        string text = await Run(new MusicShopLocation(), "PurchaseInstrument", new[] { "Y", "" }, instrument);
        Assert.Same(bound, player.GetEquipment(EquipmentSlot.MainHand));
        Assert.Null(player.GetEquipment(EquipmentSlot.OffHand));
        if (full)
        {
            NoSale();
            Assert.Equal(GameConfig.MaxInventoryItems, player.Inventory.Count);
            Assert.Contains(Loc.Get("party_inv.player_inventory_full"), text);
            Assert.DoesNotContain(Loc.Get("shop.purchased_inventory_alt", instrument.Name), text);
            return;
        }

        var stored = Assert.Single(player.Inventory);
        Assert.Equal((instrument.Name, 7, 11), (stored.Name, stored.Charisma, stored.Attack));
        Assert.Equal(Gold - instrument.Value, player.Gold);
        Assert.Equal(instrument.Value, player.Statistics.TotalGoldSpent);
        Assert.Equal(1, player.Statistics.TotalItemsBought);
        Assert.Contains(Loc.Get("shop.purchased_inventory_alt", instrument.Name), text);
    }

    [Theory]
    [InlineData("1", "Crown Blade", EquipmentSlot.MainHand, WeaponHandedness.OneHanded)]
    [InlineData("2", "Royal Guard Plate", EquipmentSlot.Body, WeaponHandedness.None)]
    [InlineData("3", "Crown Shield", EquipmentSlot.MainHand, WeaponHandedness.TwoHanded)]
    [InlineData("4", "Royal Signet Ring", EquipmentSlot.LFinger, WeaponHandedness.None)]
    public async Task ArmoryRejectsUndeliverablePurchases(string choice, string name, EquipmentSlot slot, WeaponHandedness hands)
    {
        var bound = Bind(slot, hands);
        if (slot == EquipmentSlot.LFinger) Bind(EquipmentSlot.RFinger);
        int Registered() => EquipmentDatabase.GetDynamicEquipment().Count(item => item.Name == name);
        int before = Registered();
        string text = await Run(new CastleLocation(), "VisitRoyalArmory", new[] { choice, "" });
        NoSale();
        Assert.Equal(before, Registered());
        Assert.Same(bound, player.GetEquipment(slot));
        Assert.Empty(player.Inventory);
        Assert.Contains(Loc.Get("inventory.cannot_remove_cursed"), text);
        Assert.DoesNotContain(Loc.Get("castle.armory_wear_honor"), text);
    }

    [Fact]
    public async Task ArmoryUsesTheEmptyFingerWhenOnlyTheLeftIsBound()
    {
        var bound = Bind(EquipmentSlot.LFinger);
        await Run(new CastleLocation(), "VisitRoyalArmory", new[] { "4", "" });
        Assert.Same(bound, player.GetEquipment(EquipmentSlot.LFinger));
        Assert.Equal("Royal Signet Ring", player.GetEquipment(EquipmentSlot.RFinger)?.Name);
        long price = 25_000 + player.Level * 200;
        Assert.Equal(Gold - price, player.Gold);
        Assert.Equal(price, player.Statistics.TotalGoldSpent);
        Assert.Equal(1, player.Statistics.TotalItemsBought);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AutoBuyDoesNotCountARefusedUpgrade(bool weapon)
    {
        var slot = weapon ? EquipmentSlot.MainHand : EquipmentSlot.Head;
        var bound = Bind(slot, weapon ? WeaponHandedness.OneHanded : WeaponHandedness.None);
        string text = weapon
            ? await Run(new WeaponShopLocation(), "AutoBuyBestWeapon", new[] { "Y", "M", "" })
            : await Run(new ArmorShopLocation(), "AutoBuyPerSlot", new[] { "Y", "C", "" });
        Assert.Contains(Loc.Get("inventory.cannot_remove_cursed"), text);
        Assert.Same(bound, player.GetEquipment(slot));
        NoSale();
    }
}
