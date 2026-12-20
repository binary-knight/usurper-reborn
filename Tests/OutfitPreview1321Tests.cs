using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using Effect = LootGenerator.SpecialEffect;

namespace UsurperReborn.Tests;

public partial class LootStats1318Tests
{
    private static Equipment Wear1321(Character who, EquipmentSlot slot, string name, int armor = 0,
        int con = 0, bool titan = false, WeaponHandedness hand = WeaponHandedness.None)
    {
        var piece = new Equipment { Slot = slot, Family = name, Name = name, ArmorClass = armor,
            ConstitutionBonus = con, HasTitanResolve = titan, Handedness = hand };
        who.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(piece);
        return piece;
    }

    // A level 37 Cleric with the 5 percent awakening bonuses. Reproduce the
    // four-piece coif trade, including the rounding at both maximums.
    private static (Character, Item) Chain1321()
    {
        var who = new Character { Name1 = "Tester", Name2 = "Tester", Class = CharacterClass.Cleric,
            AI = CharacterAI.Human, Level = 37, AwakeningStage = 4, HP = 1204, Mana = 2698,
            BaseConstitution = 136, BaseMaxHP = 492, BaseMaxMana = 2570, BaseWisdom = 7, BaseIntelligence = 7 };
        Wear1321(who, EquipmentSlot.Body, "Chain Mail", 40);
        Wear1321(who, EquipmentSlot.Hands, "Chain Gauntlets", 25);
        Wear1321(who, EquipmentSlot.Feet, "Chain Boots", 31);
        Wear1321(who, EquipmentSlot.Head, "Chain Coif", 42, con: 4);
        who.RecalculateStats();
        var offer = new Item { Name = "Circlet", Type = ObjType.Head, Armor = 47, Mana = 226,
            LootEffects = new() { ((int)Effect.MagicResist, 37) } };
        who.Inventory.Add(offer);
        return (who, offer);
    }

    private static void Match1321(Character who, Character.OutfitPreview preview)
    {
        Assert.Equal((preview.MaxHP, preview.MaxMana, preview.Armor, preview.Constitution, preview.Titans),
            (who.MaxHP, who.MaxMana, who.ArmPow, who.Constitution, who.EquippedTitanResolveCount()));
        Assert.Equal(preview.Sets, GearSetRegistry.CountEquipped(who));
    }

    [Fact]
    public void Outfit1321_ChainAndManaUseTheSameRoundingAsEquipping()
    {
        using var gear = new GearScope1321();
        var (who, item) = Chain1321();
        var slots = who.EquippedItems.ToArray();
        var count = EquipmentDatabase.GetDynamicEquipment().Count;
        var candidate = InventorySystem.PreviewEquipment(item);
        var preview = who.PreviewEquip(candidate, EquipmentSlot.Head)!;
        Assert.Equal((1204L, 1306L, 2698L, 2698L, 143L), (who.HP, who.MaxHP, who.Mana, who.MaxMana, who.Constitution));
        Assert.Equal((1263L, 2935L, 136L, 3), (preview.MaxHP, preview.MaxMana, preview.Constitution, Assert.Single(preview.Sets).Count));
        Assert.Equal(slots, who.EquippedItems.ToArray());
        Assert.Equal(count, EquipmentDatabase.GetDynamicEquipment().Count);
        Assert.Same(item, Assert.Single(who.Inventory));
        Assert.True(InventorySystem.TryEquipFromPack(who, item, candidate, EquipmentSlot.Head, out var reason), reason);
        Match1321(who, preview);
        Assert.Equal((1204L, 2698L), (who.HP, who.Mana));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Outfit1321_ShieldsAndTwoHandersDisplaceEveryAffectedSlot(bool putOnShield)
    {
        using var gear = new GearScope1321();
        var who = TeamCornerRig.Hero();
        who.BaseConstitution = 10;
        who.BaseMaxHP = who.HP = 600;
        Wear1321(who, EquipmentSlot.Body, "Leather Armor", 20);
        Wear1321(who, EquipmentSlot.MainHand, "Sword", titan: true,
            hand: putOnShield ? WeaponHandedness.TwoHanded : WeaponHandedness.OneHanded);
        if (!putOnShield)
            Wear1321(who, EquipmentSlot.OffHand, "Leather Shield", hand: WeaponHandedness.OffHandOnly);
        who.RecalculateStats();
        var next = InventorySystem.PreviewEquipment(putOnShield
            ? new Item { Name = "Leather Shield", Family = "Leather Shield", Type = ObjType.Shield, ShieldBonus = 8 }
            : new Item { Name = "Greatsword", Type = ObjType.Weapon, Attack = 21 });
        var preview = who.PreviewEquip(next, next.Slot)!;
        Assert.Equal(putOnShield ? 610 : 600, preview.MaxHP);
        Assert.Equal(0, preview.Titans);
        EquipmentDatabase.RegisterDynamic(next);
        Assert.True(who.EquipAndRecalculate(next, next.Slot, out var reason), reason);
        Match1321(who, preview);
    }

    [Fact]
    public void Outfit1321_MovingTheMainHandPreservesItsTitanAndSetAndCannotBypassACurse()
    {
        using var gear = new GearScope1321();
        var who = TeamCornerRig.Hero();
        who.BaseConstitution = 10;
        who.BaseMaxHP = 500;
        Wear1321(who, EquipmentSlot.Head, "Shadow Hood");
        var first = Wear1321(who, EquipmentSlot.MainHand, "Shadow Fang", titan: true, hand: WeaponHandedness.OneHanded);
        who.RecalculateStats();
        var next = InventorySystem.PreviewEquipment(new Item { Type = ObjType.Weapon, Name = "Dagger", Attack = 12 });
        first.IsCursed = true;
        Assert.Null(who.PreviewEquip(next, EquipmentSlot.MainHand));
        first.IsCursed = false;
        var preview = who.PreviewEquip(next, EquipmentSlot.MainHand)!;
        Assert.Equal(2, Assert.Single(preview.Sets).Count);
        Assert.Equal(1, preview.Titans);
        EquipmentDatabase.RegisterDynamic(next);
        Assert.True(who.EquipAndRecalculate(next, EquipmentSlot.MainHand, out var reason), reason);
        Match1321(who, preview);
        Assert.Same(first, who.GetEquipment(EquipmentSlot.OffHand));
    }

    [Fact]
    public void Outfit1321_SetArmorAndPermanentArmorDecideWhoGuards()
    {
        using var gear = new GearScope1321();
        var tank = TeamCornerRig.Hero();
        tank.BaseMaxHP = tank.HP = 300;
        tank.BaseConstitution = 10;
        tank.BonusArmPow = 7;
        tank.BaseArmPow = 200;
        Wear1321(tank, EquipmentSlot.Feet, "Reinforced Boots", 41);
        Wear1321(tank, EquipmentSlot.Body, "Old Armor", 40);
        tank.RecalculateStats();
        var other = TeamCornerRig.Hero("Other");
        other.ArmPow = 290;
        var engine = Engine(new TerminalEmulator(new MemoryStream(), new MemoryStream()), tank, other);
        var battle = new CombatResult { Player = tank, Teammates = new() { other }, GuardFloor = 22 };
        Assert.Equal(288, tank.ArmPow);
        Assert.Same(other, engine.ChooseRoundGuard(battle));
        var next = InventorySystem.PreviewEquipment(new Item { Name = "Reinforced Leather",
            Family = "Reinforced Leather", Type = ObjType.Body, Armor = 40 });
        var preview = tank.PreviewEquip(next, next.Slot)!;
        Assert.Equal(291, preview.Armor);
        Assert.Same(other, engine.ChooseRoundGuard(battle));
        EquipmentDatabase.RegisterDynamic(next);
        Assert.True(tank.EquipAndRecalculate(next, next.Slot, out var reason), reason);
        Match1321(tank, preview);
        Assert.Same(tank, engine.ChooseRoundGuard(battle));
    }
}
