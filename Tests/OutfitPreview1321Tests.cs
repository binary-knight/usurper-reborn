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

    private static string SetLine1321(string id, int before, int after) =>
        Flat(Loc.Get("inventory.set_change", Loc.Get($"item.set.{id}.name"), before, after));

    [Theory]
    [InlineData("en", 4, 3)]
    [InlineData("hu", 3, 4)]
    [InlineData("zh", 4, 4)]
    [InlineData("es", 4, 3)]
    [InlineData("it", 3, 4)]
    [InlineData("fr", 4, 4)]
    public async Task OutfitScreens1321_ChainAtDecisionAndDecline(string lang, int before, int after)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var (who, item) = Chain1321();
        if (before == 3)
        {
            Assert.True(InventorySystem.TryEquipFromPack(who, item, InventorySystem.PreviewEquipment(item),
                EquipmentSlot.Head, out var reason), reason);
            item = Assert.Single(who.Inventory);
        }
        else if (after == 4)
            item.Family = "Chain Coif";

        long hp = who.MaxHP, mana = who.MaxMana;
        var equipped = who.EquippedItems.ToArray();
        var count = EquipmentDatabase.GetDynamicEquipment().Count;
        var drop = LootPreview1321(who, item);
        var bag = await Bag(who, "EquipFromBackpack", new object?[] { 0, null }, "N");
        Assert.Equal((1204L, hp, 2698L, mana), (who.HP, who.MaxHP, who.Mana, who.MaxMana));
        Assert.Equal(count, EquipmentDatabase.GetDynamicEquipment().Count);
        Assert.Equal(equipped, who.EquippedItems.ToArray());
        Assert.Same(item, Assert.Single(who.Inventory));
        var accepted = await Bag(who, "EquipFromBackpack", new object?[] { 0, null }, "Y");
        var tier = GearSetRegistry.Sets.Single(s => s.Id == "chain").Tiers.Single(t => t.Pieces == 4);
        string bonuses = Loc.Get("item.set.tier", 4, GearSetRegistry.DescribeTier(tier));
        foreach (var screen in new[] { drop, bag, accepted })
        {
            Fits1321(screen);
            var text = Flat(screen);
            Assert.Contains(SetLine1321("chain", before, after), text);
            Assert.Equal(after < before, text.Contains(Flat(Loc.Get("inventory.set_lost", bonuses))));
            Assert.Equal(after > before, text.Contains(Flat(Loc.Get("inventory.set_gained", bonuses))));
            Assert.Contains(GearChange1321("ui.max_hp", hp, who.MaxHP), text);
            Assert.Contains(GearChange1321("ui.max_mana", mana, who.MaxMana), text);
            Assert.Contains(Loc.Get("ui.stat_mr") + " +37", text);
        }
        Assert.Equal((1204L, 2698L), (who.HP, who.Mana));
        Assert.Equal(after, Assert.Single(GearSetRegistry.CountEquipped(who)).Count);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task OutfitScreens1321_TwoSetsAndTitanAtTheSameTime(string lang)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var who = TeamCornerRig.Hero();
        who.BaseMaxHP = 1000;
        who.BaseArmPow = 5;
        who.BaseConstitution = 123;
        who.BonusArmPow = 7;
        who.Level = 37;
        Wear1321(who, EquipmentSlot.Feet, "Reinforced Boots", 41);
        Wear1321(who, EquipmentSlot.Waist, "Leather Belt", 10);
        Wear1321(who, EquipmentSlot.Body, "Leather Armor", 25, con: 13);
        who.RecalculateStats();
        var hp = who.MaxHP;
        var offer = new Item { Type = ObjType.Body, Family = "Reinforced Leather", Name = "Reinforced Leather", Armor = 45,
            LootEffects = new() { ((int)Effect.TitanResolve, 5) } };
        who.Inventory.Add(offer);
        string titan = Flat(Loc.Get("inventory.titan_change", Loc.Get("item.effect.titan_resolve.name"),
            who.TitanResolveChange(0, true)!.Value.ToString("+#;-#;0")));
        string loot = LootPreview1321(who, offer);
        string accepted = await Bag(who, "EquipFromBackpack", new object?[] { 0, null }, "Y");
        Assert.Equal(111, who.ArmPow);
        foreach (var screen in new[] { loot, accepted })
        {
            Fits1321(screen);
            string text = Flat(screen);
            Assert.Contains(SetLine1321("leather", 2, 1), text);
            Assert.Contains(SetLine1321("reinforced", 1, 2), text);
            Assert.Contains(GearChange1321("inventory.effective_armor", 88, 111), text);
            Assert.Contains(GearChange1321("ui.max_hp", hp, who.MaxHP), text);
            Assert.Contains(titan, text);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task OutfitScreens1321_ArmorTotalsDistinguishItemsAndCover(string lang)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var who = TeamCornerRig.Hero();
        who.BaseMaxHP = 540;
        who.BonusArmPow = 7;
        Wear1321(who, EquipmentSlot.Feet, "Reinforced Boots", 41);
        Wear1321(who, EquipmentSlot.Body, "Reinforced Leather", 45);
        Wear1321(who, EquipmentSlot.OffHand, "Buckler", 9).ShieldBonus = 22;
        who.RecalculateStats();
        Assert.Equal(127, who.ArmPow);
        string expected = Flat(Loc.Get("inventory.armor_totals", Loc.Get("inventory.item_armor_power"), 117, Loc.Get("inventory.effective_armor"), 127));
        Assert.Contains(expected, Flat(await Bag(who, "DisplayStatsSummary", Array.Empty<object?>())));
        foreach (var method in new[] { "DisplayEquipmentTotals", "ShowDetailedGear" })
        {
            using var output = new MemoryStream();
            var term = new TerminalEmulator(new MemoryStream(), output);
            var inn = new InnLocation();
            typeof(BaseLocation).GetField("terminal", Private)!.SetValue(inn, term);
            typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(inn, who);
            typeof(BaseLocation).GetMethod(method, Private)!.Invoke(inn,
                method == "ShowDetailedGear" ? new object[] { who } : null);
            var text = Read(term, output);
            Assert.Contains(expected, Flat(text));
            Fits1321(text);
        }
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("hu", true)]
    [InlineData("en", false)]
    public async Task ShieldLoss1321_PlayerAndAllyLootWarnOnceOnlyForATwoHander(string lang, bool twoHands)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var who = TeamCornerRig.Hero();
        var held = Wear1321(who, EquipmentSlot.MainHand, twoHands ? "Greatsword" : "Dagger",
            hand: twoHands ? WeaponHandedness.TwoHanded : WeaponHandedness.OneHanded);
        var shield = new Item { Name = "Leather Shield", Type = ObjType.Shield, ShieldBonus = 8 };
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "N" }), output);
        var fight = Engine(term, TeamCornerRig.Hero(), who);
        Assert.False(await (Task<bool>)Call(fight, "ConfirmTeammateAutoEquip", who, shield, 10, EquipmentSlot.OffHand)!);
        var warning = Loc.Get("combat.two_handed_unequip_warning").Trim();
        foreach (var screen in new[] { LootPreview1321(who, shield), Read(term, output) })
        {
            Assert.Equal(twoHands ? 1 : 0, screen.Split(warning).Length - 1);
            Fits1321(screen);
        }
        Assert.Same(held, who.GetEquipment(EquipmentSlot.MainHand));
    }

    [Fact]
    public async Task OutfitScreens1321_ShieldOverTwoHanderShowsTheLossBeforeSwapping()
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        var who = TeamCornerRig.Hero();
        who.BaseMaxHP = 500;
        who.BaseConstitution = 10;
        var sword = Wear1321(who, EquipmentSlot.MainHand, "Greatsword", titan: true, hand: WeaponHandedness.TwoHanded);
        who.RecalculateStats();
        var shield = new Item { Type = ObjType.Shield, Name = "Leather Shield", ShieldBonus = 5 };
        who.Inventory.Add(shield);
        string screen = await Bag(who, "EquipFromBackpack", new object?[] { 0, null }, "N");
        Assert.Equal(2, screen.Split(Loc.Get("combat.two_handed_unequip_warning").Trim()).Length);
        Assert.Contains(GearChange1321("ui.max_hp", 525, 500), Flat(screen));
        Assert.Same(sword, who.GetEquipment(EquipmentSlot.MainHand));
        Assert.Same(shield, Assert.Single(who.Inventory));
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
