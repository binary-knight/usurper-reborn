using System.Text.Json;
using System.Text.RegularExpressions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public sealed partial class CompanionDrops1318Tests
{
    [Theory]
    [InlineData("Cloth Leggings", "", ObjType.Legs, "7", false)]
    [InlineData("Titan's Cloth Leggings", "Cloth Leggings", ObjType.Legs, "7", false)]
    [InlineData("Titan's Cloth Leggings", "", ObjType.Legs, "7", false)]
    [InlineData("Titan's Cloth Leggings (Warded)", "", ObjType.Legs, "7", false)]
    [InlineData("Cloth Leggings of the Colossus", "", ObjType.Legs, "7", false)]
    [InlineData("Titan's Legplates", "", ObjType.Legs, "7", true)]
    [InlineData("Titan's Greathelm", "", ObjType.Head, "3", true)]
    [InlineData("Iron Gauntlets", "", ObjType.Hands, "6", true)]
    [InlineData("Titan's Belt", "", ObjType.Waist, "9", true)]
    public async Task ArmorWeight1321_InnPreviewAndDecisionAfterBagReload(string name, string family, ObjType type,
        string slot, bool heavy)
    {
        using var gear = new GearScope1321();
        var ally = Ally(CompanionId.Vex);
        var item = new Item { Name = name, Family = family, Armor = 6, Type = type, Value = 50 };
        bool titan = name.Contains("Cloth Leggings") && name != "Cloth Leggings";
        if (titan) item.LootEffects.Add(((int)LootGenerator.SpecialEffect.TitanResolve, 5));
        var saved = JsonSerializer.Serialize(InventoryItemData.FromItem(item));
        var pack = JsonSerializer.Deserialize<InventoryItemData>(saved)!.ToItem();
        Assert.Equal(family, pack.Family);
        owner.Inventory.Add(pack);
        string text = await Menu(new InnLocation(), "CompanionEquipItemToCharacter", ally, slot, "1", "Q");
        string reason = Loc.Get("equip.companion_weight", ally.DisplayName, Loc.Get("equip.weight.heavy"));
        Assert.Equal(heavy, Regex.Replace(text, @"\s+", " ").Contains(reason));
        var location = InventorySystem.InferSlotFromItem(pack);
        if (heavy)
        {
            Assert.Same(pack, Assert.Single(owner.Inventory));
            Assert.Null(ally.GetEquipment(location));
            return;
        }
        Assert.Empty(owner.Inventory);
        foreach (var who in new[] { ally, Rebuild() })
        {
            var worn = who.GetEquipment(location)!;
            Assert.Equal(name, worn.Name);
            Assert.Equal(titan, worn.HasTitanResolve);
            Assert.Equal(ArmorWeightClass.Light, worn.WeightClass);
        }
    }

    [Theory]
    [InlineData("Titan's Cloth Leggings", "Cloth Leggings", ArmorWeightClass.Light)]
    [InlineData("Titan's Cloth Leggings", "", ArmorWeightClass.Light)]
    [InlineData("Cloth Leggings of the Colossus", "", ArmorWeightClass.Light)]
    [InlineData("Titan's Reinforced Leggings", "", ArmorWeightClass.Medium)]
    [InlineData("Titan's Legplates", "", ArmorWeightClass.Heavy)]
    [InlineData("Titan's Cloth Leggings", "Titan's Legplates", ArmorWeightClass.Heavy)]
    public void ArmorWeight1321_GroupDropUsesTemplateFirst(string name, string family, ArmorWeightClass expected)
    {
        using var gear = new GearScope1321();
        var ally = Ally(CompanionId.Vex);
        var item = new Item { Name = name, Family = family, Type = ObjType.Legs, Armor = 6 };
        var offer = CombatEngine.ConvertLootItemToEquipment(item);
        Assert.Equal(expected, offer.WeightClass);
        Assert.Equal(expected != ArmorWeightClass.Heavy, offer.CanEquip(ally, out _));
        Assert.Equal(family, offer.Family);
        Assert.Equal(name, offer.Name);
    }
}
