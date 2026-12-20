using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using Effect = LootGenerator.SpecialEffect;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public partial class LootStats1318Tests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static object? Call(object target, string method, params object?[] args) =>
        target.GetType().GetMethod(method, Private)!.Invoke(target, args);

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Read(TerminalEmulator term, MemoryStream output)
    {
        term.StreamWriterInternal!.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    private static async Task<string> Bag(Character hero, string method, object?[] args, params string[] choices)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(choices), output);
        if (Call(new InventorySystem(term, hero), method, args) is Task task) await task;
        return Read(term, output);
    }

    private static CombatEngine Engine(TerminalEmulator term, Character hero, params Character[] allies)
    {
        var combat = new CombatEngine(term);
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(combat, hero);
        typeof(CombatEngine).GetField("currentTeammates", Private)!.SetValue(combat, allies.ToList());
        return combat;
    }

    private static Item Perfection(ObjType type, int con, int all)
    {
        var item = new Item { Type = type, Name = type == ObjType.Fingers ? "Ring of Charm of Perfection" : "Reinforced Belt of Perfection" };
        typeof(LootGenerator).GetMethod("ApplyEffectsToItem", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { item, new List<(Effect, int)> { (Effect.Constitution, con), (Effect.AllStats, all) }, false });
        return item;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task TitanArmor_ShowsTheReversibleChangeFromTheFirstPieceOnly(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        hero.BaseConstitution = 10;
        hero.BaseMaxHP = 487;
        hero.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Leather Armor", Family = "Leather Armor", Slot = EquipmentSlot.Body, ArmorClass = 12 });
        hero.RecalculateStats();
        hero.MaxHP.Should().Be(487);
        var item = new Item { Type = ObjType.Body, Name = "Leather Armor of the Colossus", Family = "Leather Armor",
            Armor = 15, Agility = 4, Defence = 2, LootEffects = new() { ((int)Effect.TitanResolve, 5) } };
        hero.Inventory.Add(item);
        var name = Loc.Get("item.effect.titan_resolve.name");
        string text = await Bag(hero, "ManageBackpackItem", new object?[] { 1, null }, "E", "Y");
        Flat(text).Should().Contain(Flat(Loc.Get("inventory.titan_bonus", name, 5)))
            .And.Contain(Flat(Loc.Get("inventory.titan_change", name, "+24")));
        hero.MaxHP.Should().Be(511);
        text = await Bag(hero, "EquipFromBackpack", new object?[] { 0, null }, "Y");
        Flat(text).Should().Contain(Flat(Loc.Get("inventory.titan_change", name, "-24")));
        hero.MaxHP.Should().Be(487);
        hero.EquippedItems[EquipmentSlot.Head] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Iron Helm", Slot = EquipmentSlot.Head, HasTitanResolve = true });
        hero.RecalculateStats();
        text = await Bag(hero, "EquipFromBackpack", new object?[] { 0, null }, "Y");
        Flat(text).Should().Contain(Flat(Loc.Get("inventory.titan_change", name, "0")));
        hero.MaxHP.Should().Be(511);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Ring_ArmorAndAllStatsMatchAcrossOfferPackAndRightFinger(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        hero.EquippedItems[EquipmentSlot.RFinger] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Ring of Protection", Slot = EquipmentSlot.LFinger, ArmorClass = 11, DefenceBonus = 1 });
        hero.EquippedItems[EquipmentSlot.LFinger] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Ring of Wisdom", Slot = EquipmentSlot.LFinger, ArmorClass = 15 });
        var ring = Perfection(ObjType.Fingers, 3, 2);
        hero.Inventory.Add(ring);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        CombatEngine.ShowEquipmentComparison(term, ring, hero);
        string drop = Read(term, output);
        string pack = await Bag(hero, "ManageBackpackItem", new object?[] { 1, null }, "E", "R", "Y");
        foreach (string text in new[] { drop, pack })
        {
            Flat(text).Should().Contain(Flat(Loc.Get("combat.compare_armor", 11, 0)))
                .And.Contain(Flat(Loc.Get("combat.compare_stat_total", 1, 17)))
                .And.Contain(Loc.Get("ui.stat_con") + " +5").And.Contain(Loc.Get("ui.stat_int") + " +2");
            foreach (var row in text.Split('\n')) row.Length.Should().BeLessOrEqualTo(79, "{0}", row);
        }
        string details = await Bag(hero, "ManageSlot", new object?[] { EquipmentSlot.RFinger }, "Q");
        foreach (string text in new[] { pack, details })
        {
            text.Should().Contain(Loc.Get("ui.stat_constitution") + ": +5")
                .And.Contain(Loc.Get("ui.stat_intelligence") + ": +2");
        }
        details.Should().Contain(Loc.Get("inventory.slot_right_ring"));
        hero.GetEquipment(EquipmentSlot.RFinger)!.Name.Should().Be(ring.Name);
        hero.GetEquipment(EquipmentSlot.LFinger)!.ArmorClass.Should().Be(15);
    }

    [Fact]
    public async Task RightRing_WornInANonNaturalSlot_ShowsTheActualFinger()
    {
        var hero = TeamCornerRig.Hero();
        hero.EquippedItems[EquipmentSlot.RFinger] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Ring of Wisdom", Slot = EquipmentSlot.LFinger, ArmorClass = 15 });
        var detail = await Bag(hero, "ManageSlot", new object?[] { EquipmentSlot.RFinger }, "Q");
        detail.Should().Contain(Loc.Get("inventory.slot_right_ring")).And.NotContain(Loc.Get("inventory.slot_left_ring"));
    }

    [Fact]
    public async Task Backpack_RespectsTheChosenRightRingWhenLeftIsEmpty()
    {
        var hero = TeamCornerRig.Hero();
        hero.EquippedItems[EquipmentSlot.RFinger] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Ring of Wisdom", Slot = EquipmentSlot.LFinger, ArmorClass = 15 });
        var ring = Perfection(ObjType.Fingers, 3, 2);
        hero.Inventory.Add(ring);
        var text = await Bag(hero, "ManageBackpackItem", new object?[] { 1, null }, "E", "R", "Y");
        text.Should().Contain(Loc.Get("combat.compare_armor", 15, 0));
        hero.GetEquipment(EquipmentSlot.LFinger).Should().BeNull();
        hero.GetEquipment(EquipmentSlot.RFinger)!.Name.Should().Be(ring.Name);
        hero.Inventory.Should().ContainSingle().Which.Armor.Should().Be(15);
    }

    [Fact]
    public async Task CursedFinger_AnExplicitChoiceCannotEraseTheRingOrConsumeTheReplacement()
    {
        var hero = TeamCornerRig.Hero();
        var bound = new Equipment { Name = "Bound Ring", Slot = EquipmentSlot.LFinger, ArmorClass = 12, IsCursed = true };
        hero.EquippedItems[EquipmentSlot.LFinger] = EquipmentDatabase.RegisterDynamic(bound);
        var replacement = Perfection(ObjType.Fingers, 3, 2);
        hero.Inventory.Add(replacement);
        string text = await Bag(hero, "ManageBackpackItem", new object?[] { 1, null }, "E", "L", "Y");
        Flat(text).Should().Contain(Loc.Get("inventory.cannot_remove_cursed"));
        hero.GetEquipment(EquipmentSlot.LFinger).Should().BeSameAs(bound);
        hero.GetEquipment(EquipmentSlot.RFinger).Should().BeNull();
        hero.Inventory.Should().ContainSingle().Which.Should().BeSameAs(replacement);
    }

    [Fact]
    public async Task CursedRoll_AnUpgradeForTheWeakerFingerStaysInTheWinnersPack()
    {
        var hero = TeamCornerRig.Hero();
        var left = new Equipment { Name = "Strong Ring", Slot = EquipmentSlot.LFinger, ArmorClass = 40 };
        var right = new Equipment { Name = "Bound Ring", Slot = EquipmentSlot.LFinger, ArmorClass = 5, IsCursed = true };
        hero.EquippedItems[EquipmentSlot.LFinger] = EquipmentDatabase.RegisterDynamic(left);
        hero.EquippedItems[EquipmentSlot.RFinger] = EquipmentDatabase.RegisterDynamic(right);
        var ring = Perfection(ObjType.Fingers, 3, 2);
        ring.Armor = 15;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "E" }), output);
        await (Task)Call(Engine(term, hero), "PromptLootWinner", ring, new Monster { Name = "Kobold" }, hero, term)!;
        Flat(Read(term, output)).Should().Contain(Loc.Get("inventory.cannot_remove_cursed"));
        hero.GetEquipment(EquipmentSlot.LFinger).Should().BeSameAs(left);
        hero.GetEquipment(EquipmentSlot.RFinger).Should().BeSameAs(right);
        hero.Inventory.Should().ContainSingle().Which.Should().BeSameAs(ring);
    }

    [Fact]
    public void CursedHands_AWeaponCannotBeMovedAsideAndAShieldCannotDisplaceABoundBow()
    {
        var hero = TeamCornerRig.Hero();
        var weapon = Equipment.CreateWeapon(0, "Bound Blade", WeaponHandedness.OneHanded, WeaponType.Sword, 12, 50);
        var replacement = Equipment.CreateWeapon(0, "Sword", WeaponHandedness.OneHanded, WeaponType.Sword, 25, 50);
        var shield = new Equipment { Name = "Buckler", Handedness = WeaponHandedness.OffHandOnly, Slot = EquipmentSlot.OffHand, ShieldBonus = 2 };
        weapon.IsCursed = true;
        hero.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(weapon);
        EquipmentDatabase.RegisterDynamic(replacement);
        EquipmentDatabase.RegisterDynamic(shield);
        hero.EquipItem(replacement, out var reason).Should().BeFalse();
        reason.Should().Be(Loc.Get("inventory.cannot_remove_cursed"));
        hero.GetEquipment(EquipmentSlot.MainHand).Should().BeSameAs(weapon);
        hero.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
        var bow = Equipment.CreateWeapon(0, "Bound Bow", WeaponHandedness.TwoHanded, WeaponType.Bow, 12, 50);
        bow.IsCursed = true;
        hero.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(bow);
        hero.EquipItem(shield, out reason).Should().BeFalse();
        reason.Should().Be(Loc.Get("inventory.cannot_remove_cursed"));
        hero.GetEquipment(EquipmentSlot.MainHand).Should().BeSameAs(bow);
        hero.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
        hero.Inventory.Should().BeEmpty();
    }

    [Fact]
    public void CursedPickup_AWeakBoundOffHandIsNotAnUpgradeDestination()
    {
        var ally = TeamCornerRig.Hero("Scout");
        DualWield(ally, 45, 7);
        ally.Class = CharacterClass.Assassin;
        var off = ally.GetEquipment(EquipmentSlot.OffHand)!;
        var combat = Engine(new TerminalEmulator(Stream.Null, Stream.Null), TeamCornerRig.Hero(), ally);
        var dagger = new Item { Name = "Dagger", Type = ObjType.Weapon, Attack = 31 };
        var upgrade = ((Character, int, EquipmentSlot))Call(combat, "TryTeammatePickupItem", dagger)!;
        upgrade.Item3.Should().Be(EquipmentSlot.OffHand);
        off.IsCursed = true;
        Call(combat, "TryTeammatePickupItem", dagger).Should().BeNull();
        ally.GetEquipment(EquipmentSlot.OffHand).Should().BeSameAs(off);
    }

    [Fact]
    public async Task RollWinner_ComparesAndReplacesTheWeakerRingWithArmorIntact()
    {
        var hero = TeamCornerRig.Hero();
        hero.EquippedItems[EquipmentSlot.LFinger] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Left Ring", Slot = EquipmentSlot.LFinger, ArmorClass = 30 });
        hero.EquippedItems[EquipmentSlot.RFinger] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Right Ring", Slot = EquipmentSlot.LFinger, ArmorClass = 11 });
        var ring = Perfection(ObjType.Fingers, 3, 2);
        ring.Armor = 15;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "E" }), output);
        await (Task)Call(Engine(term, hero), "PromptLootWinner", ring, new Monster { Name = "Kobold" }, hero, term)!;
        Read(term, output).Should().Contain(Loc.Get("combat.compare_armor", 11, 15));
        hero.GetEquipment(EquipmentSlot.LFinger)!.ArmorClass.Should().Be(30);
        hero.GetEquipment(EquipmentSlot.RFinger)!.ArmorClass.Should().Be(15);
        hero.Inventory.Should().ContainSingle().Which.Armor.Should().Be(11);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Belt_AllStatsSurviveWrappedRowsBeforeAndAfterEquipping(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        var belt = Perfection(ObjType.Waist, 1, 3);
        hero.Inventory.Add(belt);
        string pack = await Bag(hero, "DisplayBackpack", new object?[] { null });
        var text = await Bag(hero, "ManageBackpackItem", new object?[] { 1, null }, "E");
        text.Should().Contain(Loc.Get("ui.stat_constitution") + ": +4")
            .And.Contain(Loc.Get("ui.stat_intelligence") + ": +3");
        var equipped = await Bag(hero, "DisplayEquipmentOverview", Array.Empty<object?>());
        foreach (string view in new[] { pack, equipped })
        {
            view.Should().Contain(Loc.Get("ui.stat_con") + ":+4").And.Contain(Loc.Get("ui.stat_int") + ":+3")
                .And.Contain(Loc.Get("ui.stat_cha") + ":+3");
            foreach (var row in view.Split('\n')) row.Length.Should().BeLessOrEqualTo(79, "{0}", row);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Cloak_UsesLocalizedTypeInThePack(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        hero.Inventory.Add(new Item { Type = ObjType.Abody, Name = "Reinforced Cloak of Immunity" });
        var view = await Bag(hero, "ManageBackpackItem", new object?[] { 1, null }, "Q");
        view.Should().Contain(Loc.Get("inventory.type") + ": " + Loc.Get("base.item_type_cloak")).And.NotContain("Abody");
    }

    [Fact]
    public async Task CancelledComparison_IsDetachedAndDoesNotRegisterTheItem()
    {
        var hero = TeamCornerRig.Hero();
        hero.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Leather Armor", Slot = EquipmentSlot.Body, ArmorClass = 12 });
        var item = new Item { Name = "Preview Body 1318", Type = ObjType.Body, Armor = 23 };
        hero.Inventory.Add(item);
        var equipped = hero.EquippedItems.ToArray();
        var hp = hero.HP;
        await Bag(hero, "EquipFromBackpack", new object?[] { 0, null }, "N");
        EquipmentDatabase.GetByName(item.Name).Should().BeNull();
        hero.Inventory.Should().ContainSingle().Which.Should().BeSameAs(item);
        hero.EquippedItems.ToArray().Should().Equal(equipped);
        hero.HP.Should().Be(hp);
    }

    [Fact]
    public async Task DirectDrop_RingKeepsArmorAndFlatAndRolledBonusesOnceAfterBagRoundTrip()
    {
        var hero = TeamCornerRig.Hero();
        var item = Perfection(ObjType.Fingers, 3, 2);
        item.Armor = 11;
        item.Attack = 4;
        item.HP = 5;
        item.Mana = 6;
        item.LootEffects.Add(((int)Effect.MaxHP, 13));
        item.LootEffects.Add(((int)Effect.MaxMana, 14));
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "E" }), output);
        await (Task)Call(Engine(term, hero), "DisplayEquipmentDrop", item, new Monster { Name = "Kobold" }, hero)!;
        Read(term, output).Should().Contain(Loc.Get("combat.loot_armor_power", 11));
        var worn = hero.GetEquipment(EquipmentSlot.LFinger)!;
        var bag = ItemJson.ReadStore(ItemJson.WriteStore(hero.ConvertEquipmentToLegacyItem(worn)))!;
        foreach (var gear in new[] { worn, CombatEngine.ConvertLootItemToEquipment(item), InventorySystem.PreviewEquipment(bag) })
        {
            gear.ArmorClass.Should().Be(11);
            gear.WeaponPower.Should().Be(4);
            gear.MaxHPBonus.Should().Be(18);
            gear.MaxManaBonus.Should().Be(20);
            gear.ConstitutionBonus.Should().Be(5);
            gear.IntelligenceBonus.Should().Be(2);
            gear.CharismaBonus.Should().Be(2);
        }
    }

    private static void DualWield(Character who, int main, int off)
    {
        who.Class = CharacterClass.Ranger;
        who.Level = 60;
        who.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(
            Equipment.CreateWeapon(0, "First Dagger", WeaponHandedness.OneHanded, WeaponType.Dagger, main, 50));
        who.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(
            Equipment.CreateWeapon(0, "Second Club", WeaponHandedness.OneHanded, WeaponType.Mace, off, 50));
    }

    [Fact]
    public void GeneratedBow_PreservesItsFamilyAndRolledStatsThroughBothConversions()
    {
        var template = ("Short Bow", new[] { "All" }, 1, 30, 8f);
        var drop = (Item)typeof(LootGenerator).GetMethod("CreateWeaponFromTemplate", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { template, 18, LootGenerator.ItemRarity.Uncommon })!;
        var offered = CombatEngine.ConvertLootItemToEquipment(drop);
        offered.Family.Should().Be("Short Bow");
        offered.WeaponType.Should().Be(WeaponType.Bow);
        offered.Handedness.Should().Be(WeaponHandedness.TwoHanded);
        offered.WeaponPower.Should().Be(drop.Attack);
        var pack = TeamCornerRig.Hero().ConvertEquipmentToLegacyItem(offered);
        var rebuilt = InventorySystem.PreviewEquipment(pack);
        rebuilt.Family.Should().Be(offered.Family);
        rebuilt.Handedness.Should().Be(offered.Handedness);
        rebuilt.DexterityBonus.Should().Be(offered.DexterityBonus);
    }

    [Theory]
    [InlineData("Keen Short Bow", "", true)]
    [InlineData("Short Bow", "", false)]
    [InlineData("Blazing Longbow of the Phoenix", "", false)]
    [InlineData("Rövid íj", "Short Bow", false)]
    public void Bows_UseBothHandsEvenWithStaleNameLookup(string name, string family, bool stale)
    {
        if (stale)
            EquipmentDatabase.RegisterDynamic(Equipment.CreateWeapon(0, name, WeaponHandedness.OneHanded, WeaponType.Sword, 1, 1));
        var item = new Item { Name = name, Family = family, Type = ObjType.Weapon, Attack = 47 };
        var weapon = CombatEngine.ConvertLootItemToEquipment(item);
        weapon.WeaponType.Should().Be(WeaponType.Bow);
        weapon.Handedness.Should().Be(WeaponHandedness.TwoHanded);
        Character.RequiresSlotSelection(weapon).Should().BeFalse();
        weapon.Id.Should().Be(0);
        var saved = JsonSerializer.Deserialize<Equipment>(JsonSerializer.Serialize(weapon))!;
        saved.Handedness.Should().Be(WeaponHandedness.TwoHanded);
    }

    [Fact]
    public async Task Bow_CyclingToACompanionComparesAndReturnsBothOfHerWeaponsOnce()
    {
        var fallback = typeof(CompanionSystem).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = fallback.GetValue(null);
        try
        {
            var companions = new CompanionSystem();
            var c = companions.GetCompanion(CompanionId.Lyris)!;
            c.IsRecruited = true;
            c.Level = 60;
            var hero = TeamCornerRig.Hero();
            DualWield(hero, 17, 13);
            companions.SetActiveCompanions(new List<CompanionId> { c.Id }).Should().BeTrue();
            var ally = companions.GetCompanionsAsCharacters().Single();
            DualWield(ally, 30, 41);
            var bow = new Item { Name = "Keen Short Bow 1318", Type = ObjType.Weapon, Attack = 47 };
            EquipmentDatabase.RegisterDynamic(Equipment.CreateWeapon(0, bow.Name, WeaponHandedness.OneHanded, WeaponType.Sword, 1, 1));
            using var output = new MemoryStream();
            var term = new TerminalEmulator(new LineStream(new[] { ">", "E", "M" }), output);
            await (Task)Call(Engine(term, hero, ally), "DisplayEquipmentDrop", bow, new Monster { Name = "Kobold" }, hero)!;
            var text = Flat(Read(term, output));
            text.Should().Contain(Flat(Loc.Get("combat.compare_attack", 30, 47)))
                .And.Contain(Flat(Loc.Get("combat.compare_attack", 71, 47)))
                .And.Contain(Flat(Loc.Get("combat.downgrade", -24)))
                .And.Contain(Flat(Loc.Get("inventory.offhand_comes_off", "Second Club", 41)))
                .And.NotContain(Flat(Loc.Get("combat.one_handed_where")));
            hero.Inventory.Select(i => i.Name).Should().BeEquivalentTo(new[] { "First Dagger", "Second Club" });
            hero.IsDualWielding.Should().BeTrue();
            ally.IsTwoHanding.Should().BeTrue();
            ally.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
            var reloaded = new CompanionSystem();
            reloaded.Deserialize(JsonSerializer.Deserialize<CompanionSystemData>(JsonSerializer.Serialize(companions.Serialize()))!);
            var restored = CompanionSystem.BuildCombatCharacter(reloaded.GetCompanion(c.Id)!);
            restored.GetEquipment(EquipmentSlot.MainHand)!.WeaponType.Should().Be(WeaponType.Bow);
            restored.IsTwoHanding.Should().BeTrue();
            restored.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
        }
        finally { fallback.SetValue(null, previous); }
    }

    [Fact]
    public void Bow_AutoPickupChecksBothHandsAndNeverPicksTheWeakerHand()
    {
        var ally = TeamCornerRig.Hero("Scout");
        DualWield(ally, 41, 30);
        var combat = Engine(new TerminalEmulator(new MemoryStream(), new MemoryStream()), TeamCornerRig.Hero(), ally);
        var bow = new Item { Type = ObjType.Weapon, Name = "Keen Short Bow", Attack = 47 };
        Call(combat, "TryTeammatePickupItem", bow).Should().BeNull();
        bow.Attack = 142;
        ally.Level = 100;
        var upgrade = ((Character, int, EquipmentSlot))Call(combat, "TryTeammatePickupItem", bow)!;
        upgrade.Should().Be((ally, 100, EquipmentSlot.MainHand));
    }
}
