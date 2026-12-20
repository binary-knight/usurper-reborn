using System.Text.RegularExpressions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public sealed partial class CompanionDrops1318Tests
{
    private Character Leather1321()
    {
        var ally = Ally(CompanionId.Vex);
        foreach (var (slot, name) in new[] { (EquipmentSlot.Arms, "Leather Bracers"), (EquipmentSlot.Legs, "Leather Leggings") })
        {
            var worn = new Equipment { Slot = slot, Family = name, Name = name, ArmorClass = 16 };
            ally.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(worn);
        }
        ally.RecalculateStats();
        ally.HP = ally.MaxHP;
        system.SyncCompanionState(ally);
        owner.Inventory.Add(new Item { Name = "Reinforced Leggings", Family = "Reinforced Leggings", Type = ObjType.Legs, Armor = 31 });
        owner.Inventory.Add(new Item { Name = "Leather Belt", Family = "Leather Belt", Type = ObjType.Waist, Armor = 10 });
        owner.Inventory.Add(new Item { Name = "Cloth Cap", Family = "Cloth Cap", Type = ObjType.Head, Armor = 5,
            LootEffects = new() { ((int)LootGenerator.SpecialEffect.Constitution, 1) } });
        return ally;
    }

    private static string Flat1321(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    [Fact]
    public async Task ShieldLoss1321_CompanionListWarnsBeforeChoosingAndLeavesTheWeaponAlone()
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("hu");
        var ally = Ally(CompanionId.Vex);
        var weapon = new Equipment { Name = "Greatsword", Slot = EquipmentSlot.MainHand, Handedness = WeaponHandedness.TwoHanded };
        ally.EquippedItems[weapon.Slot] = EquipmentDatabase.RegisterDynamic(weapon);
        owner.Inventory.Add(new Item { Name = "Leather Shield", Type = ObjType.Shield, ShieldBonus = 8 });
        var (location, method) = GearMenu("Inn");
        var preview = await Menu(location, method, ally, "2", "0", "Q");
        string warning = Loc.Get("combat.two_handed_unequip_warning").Trim();
        Assert.Equal(2, preview.Split(warning).Length);
        Assert.True(preview.IndexOf(warning, StringComparison.Ordinal) <
            preview.IndexOf(Loc.Get("inn.select_item").Trim(), StringComparison.Ordinal), preview);
        Assert.Same(weapon, ally.GetEquipment(EquipmentSlot.MainHand));
        Assert.Empty(writes);
    }

    [Theory]
    [InlineData("Home", "en")]
    [InlineData("Inn", "hu")]
    [InlineData("Dungeon", "fr")]
    [InlineData("Team", "zh")]
    public async Task CompanionPreview1321_InspectingASetLossLeavesGearPoolsAndCatalogAlone(string route, string lang)
    {
        using var scope = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var ally = Leather1321();
        var health = ally.MaxHP;
        var pools = (ally.HP, ally.MaxHP, ally.Mana, ally.MaxMana);
        var catalog = EquipmentDatabase.GetDynamicEquipment().Count;
        var (loc, method) = GearMenu(route);
        string preview = Flat1321(await Menu(loc, method, ally, "7", "0", "Q"));
        string change = Flat1321(Loc.Get("inventory.compare_property", Loc.Get("ui.max_hp"), health, health - 10, "-10"));
        Assert.Contains(change, preview);
        Assert.Contains(Flat1321(Loc.Get("inventory.set_change", Loc.Get("item.set.leather.name"), 2, 1)), preview);
        string key = route switch
        {
            "Home" => "home.select_item_cancel", "Inn" => "inn.select_item",
            "Team" => "team.select_item", _ => "dungeon.item_number_prompt"
        };
        Assert.True(preview.IndexOf(change, StringComparison.Ordinal) < preview.IndexOf(Flat1321(Loc.Get(key)), StringComparison.Ordinal));
        Assert.Equal(pools, (ally.HP, ally.MaxHP, ally.Mana, ally.MaxMana));
        Assert.Equal("Leather Leggings", ally.GetEquipment(EquipmentSlot.Legs)?.Name);
        Assert.Equal(3, owner.Inventory.Count);
        Assert.Equal(catalog, EquipmentDatabase.GetDynamicEquipment().Count);
        Assert.Empty(writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompanionPreview1321_OnlyLosingTheTierCanClampCurrentHealth(bool beltFirst)
    {
        using var scope = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        var ally = Leather1321();
        var health = ally.MaxHP;
        var catalog = EquipmentDatabase.GetDynamicEquipment().Count;
        Task<string> Equip(string slot) => Menu(new InnLocation(), "CompanionEquipItemToCharacter", ally, slot, "1", "Q");
        if (beltFirst) await Equip("9");
        string legs = Flat1321(await Equip("7"));
        Assert.Equal(beltFirst ? health : health - 10, ally.HP);
        Assert.Equal(ally.HP, ally.MaxHP);
        Assert.Equal(!beltFirst, legs.Contains(Flat1321(Loc.Get("inventory.set_change", Loc.Get("item.set.leather.name"), 2, 1))));
        await Equip("3");
        if (!beltFirst) await Equip("9");
        foreach (var character in new[] { ally, Rebuild() })
        {
            Assert.Equal(health + 3, character.MaxHP);
            Assert.Equal(beltFirst ? health : health - 10, character.HP);
            Assert.Equal("Reinforced Leggings", character.GetEquipment(EquipmentSlot.Legs)?.Name);
        }
        Assert.Equal(catalog + 3, EquipmentDatabase.GetDynamicEquipment().Count);
    }

    [Fact]
    public async Task CompanionPreview1321_PartyOfferShowsTheAllysSetLossBeforeApproval()
    {
        using var scope = new GearScope1321();
        using var language = Loc.RenderLanguage("hu");
        var ally = Leather1321();
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "N" }), output);
        var combat = new CombatEngine(term);
        var call = typeof(CombatEngine).GetMethod("ConfirmTeammateAutoEquip", Hidden)!;
        bool accepted = await (Task<bool>)call.Invoke(combat, new object[] { ally, owner.Inventory[0], 40, EquipmentSlot.Legs })!;
        Assert.False(accepted);
        var text = Flat1321(Plain(term, output));
        var change = Flat1321(Loc.Get("inventory.compare_property", Loc.Get("ui.max_hp"), ally.MaxHP, ally.MaxHP - 10, "-10"));
        Assert.Contains(change, text);
        Assert.True(text.IndexOf(change, StringComparison.Ordinal) <
            text.IndexOf(Flat1321(Loc.Get("combat.loot_ally_confirm_prompt", ally.DisplayName)), StringComparison.Ordinal));
        Assert.Equal(ally.MaxHP, ally.HP);
    }

    [Fact]
    public async Task CompanionPreview1321_UnidentifiedItemsDoNotDiscloseSetOrPoolChanges()
    {
        using var scope = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        var ally = Leather1321();
        owner.Inventory[0].IsIdentified = false;
        var screen = Flat1321(await Menu(new InnLocation(), "CompanionEquipItemToCharacter", ally, "7", "0", "Q"));
        Assert.DoesNotContain(Flat1321(Loc.Get("inventory.set_change", Loc.Get("item.set.leather.name"), 2, 1)), screen);
        Assert.DoesNotContain(Flat1321(Loc.Get("inventory.compare_property", Loc.Get("ui.max_hp"), ally.MaxHP, ally.MaxHP - 10, "-10")), screen);
        Assert.DoesNotContain("Reinforced Leggings", screen);
        Assert.Equal(ally.MaxHP, ally.HP);
    }

    [Fact]
    public async Task CompanionPreview1321_AutoEquipRegistersJustTheChosenPiece()
    {
        using var scope = new GearScope1321();
        var ally = Ally(CompanionId.Vex);
        owner.Inventory.Add(new Item { Name = "Cloth Leggings", Type = ObjType.Legs, Armor = 6 });
        owner.Inventory.Add(new Item { Name = "Reinforced Leggings", Type = ObjType.Legs, Armor = 31 });
        var catalog = EquipmentDatabase.GetDynamicEquipment().Count;
        var (loc, method) = GearMenu("Best");
        await Menu(loc, method, ally, "Y");
        Assert.Equal("Reinforced Leggings", Rebuild().GetEquipment(EquipmentSlot.Legs)?.Name);
        Assert.Equal("Cloth Leggings", Assert.Single(owner.Inventory).Name);
        Assert.Equal(catalog + 1, EquipmentDatabase.GetDynamicEquipment().Count);
    }
}
