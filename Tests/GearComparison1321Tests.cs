using Xunit;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Effect = LootGenerator.SpecialEffect;

namespace UsurperReborn.Tests;

public partial class LootStats1318Tests
{
    private static string LootPreview1321(Character wearer, Item offer)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new MemoryStream(), output);
        CombatEngine.ShowEquipmentComparison(terminal, offer, wearer);
        return Read(terminal, output);
    }

    private static void Fits1321(string text) =>
        Assert.All(text.Split('\n'), line => Assert.True(UIHelper.VisibleLength(line) <= 79, line));

    private static string GearChange1321(string key, long before, long after) =>
        Flat(Loc.Get("inventory.compare_property", Loc.Get(key), before, after, (after - before).ToString("+#;-#;0")));

    [Theory]
    [InlineData("en", false, 0)]
    [InlineData("hu", false, 9)]
    [InlineData("fr", true, 0)]
    [InlineData("zh", false, 0)]
    public async Task Shield1321_ItemPowerIncludesBothArmorAndShieldBonus(string lang, bool weapon, int oldArmor)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        var old = new Equipment
        {
            Name = weapon ? "Dagger" : "Buckler", Slot = EquipmentSlot.OffHand, IsIdentified = true,
            Handedness = weapon ? WeaponHandedness.OneHanded : WeaponHandedness.OffHandOnly,
            ArmorClass = oldArmor, MagicResistance = 20, WeaponPower = weapon ? 7 : 0,
            ShieldBonus = weapon ? 0 : 3, BlockChance = weapon ? 0 : 14
        };
        hero.EquippedItems[old.Slot] = EquipmentDatabase.RegisterDynamic(old);
        hero.RecalculateStats();
        long armor = hero.ArmPow;
        var offer = new Item { Name = "Iron Buckler", Type = ObjType.Shield,
            Armor = 9, ShieldBonus = 22, BlockChance = 32, IsIdentified = true };
        hero.Inventory.Add(offer);
        var drop = LootPreview1321(hero, offer);
        var pack = await Bag(hero, "EquipFromBackpack", new object?[] { 0, null }, "Y");
        foreach (var screen in new[] { drop, pack })
        {
            Fits1321(screen);
            string text = Flat(screen);
            Assert.Contains(Flat(Loc.Get("combat.compare_armor", oldArmor, 9)), text);
            Assert.Contains(GearChange1321("magic_shop.shield_bonus", old.ShieldBonus, 22), text);
            Assert.Contains(GearChange1321("ui.shield_rating", old.BlockChance, 32), text);
            Assert.Contains(GearChange1321("inventory.item_armor_power", oldArmor + old.ShieldBonus, 31), text);
            Assert.Contains(Loc.Get("ui.stat_mr") + " +20", text);
        }
        Assert.Equal(armor - oldArmor - old.ShieldBonus + 31, hero.ArmPow);
        Assert.Equal(0, hero.GetEquipmentMagicResistance());
        Assert.Equal(32, hero.GetEquipment(old.Slot)!.BlockChance);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Shield1321_RatingIsShownAsAbilityPowerAcrossItemViews(string lang)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        var item = new Equipment { Name = "Iron Buckler", Slot = EquipmentSlot.OffHand, IsIdentified = true,
            ShieldBonus = 22, BlockChance = 32, ArmorClass = 9, Handedness = WeaponHandedness.OffHandOnly };
        hero.EquippedItems[item.Slot] = EquipmentDatabase.RegisterDynamic(item);
        string bag = await Bag(hero, "ManageSlot", new object?[] { item.Slot }, "Q");
        foreach (var view in new[] { bag, InnGear1321(hero, item, false), InnGear1321(hero, item, true), item.GetDisplayString() })
        {
            var text = Flat(view).Replace(": ", ":");
            Assert.Contains(Loc.Get("magic_shop.shield_bonus") + ":22", text);
            Assert.Contains(Loc.Get("ui.shield_rating") + ":32", text);
            Assert.DoesNotContain("32%", text);
        }
        string offer = Loc.Get("combat.loot_block_chance", 32);
        Assert.Contains(Loc.Get("ui.shield_rating"), offer);
        Assert.DoesNotContain("%", offer);
        var replacement = new Item { Name = "Greatsword", Type = ObjType.Weapon, Attack = 30 };
        Assert.Contains(GearChange1321("inventory.item_armor_power", 31, 0), Flat(LootPreview1321(hero, replacement)));
    }

    [Theory]
    [InlineData("en", ObjType.Body, 20, 0)]
    [InlineData("hu", ObjType.Body, 0, 20)]
    [InlineData("es", ObjType.Neck, 20, 0)]
    [InlineData("fr", ObjType.Neck, -4, 20)]
    [InlineData("zh", ObjType.Body, 0, 0)]
    [InlineData("it", ObjType.Body, 20, 0)]
    public async Task Ward1321_ComparisonKeepsSignedRatingsOnTheRightSide(string lang, ObjType type, int current, int offered)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        var slot = type == ObjType.Body ? EquipmentSlot.Body : EquipmentSlot.Neck;
        hero.BaseConstitution = 10;
        hero.BaseMaxHP = 487;
        hero.EquippedItems[EquipmentSlot.Head] = EquipmentDatabase.RegisterDynamic(new Equipment
            { Name = "Iron Helm", Slot = EquipmentSlot.Head, HasTitanResolve = true });
        hero.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(new Equipment
        {
            Name = "Warded", Slot = slot, ArmorClass = 20, MagicResistance = current,
            HasTitanResolve = true, DefenceBonus = 17
        });
        hero.RecalculateStats();
        var offer = new Item { Type = type, Name = "Replacement", Armor = 52, Charisma = 42, HP = 40 };
        if (offered > 0) offer.LootEffects.Add(((int)Effect.MagicResist, offered));
        hero.Inventory.Add(offer);
        var drop = LootPreview1321(hero, offer);
        var bag = await Bag(hero, "EquipFromBackpack", new object?[] { 0, null }, "N");
        foreach (var text in new[] { drop, bag })
        {
            Fits1321(text);
            var split = Flat(text).Split(Flat(Loc.Get("combat.new_bonuses", "")), StringSplitOptions.None);
            Assert.Equal(2, split.Length);
            string mr = Loc.Get("ui.stat_mr");
            Check(split[0], current);
            Check(split[1], offered);
            void Check(string side, int value)
            {
                if (value == 0) Assert.DoesNotContain(mr + " ", side);
                else Assert.Contains($"{mr} {value:+#;-#}", side);
            }
            if (slot == EquipmentSlot.Neck)
                Assert.Contains(Flat(Loc.Get("combat.compare_stat_total", 17, 82)), Flat(text));
            Assert.Contains(Flat(Loc.Get("inventory.titan_change", Loc.Get("item.effect.titan_resolve.name"), "0")), Flat(text));
        }
        Assert.Equal(current, hero.GetEquipmentMagicResistance());
        Assert.Equal(511, hero.MaxHP);
        Assert.Same(offer, Assert.Single(hero.Inventory));
    }

    private static string InnGear1321(Character hero, Equipment item, bool equipped)
    {
        var inn = new InnLocation();
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(inn, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(inn, hero);
        if (equipped) Call(inn, "CompanionDisplayEquipmentSlot", hero, item.Slot, "Slot");
        else Call(inn, "WriteEquipmentStatSummary", item);
        return Read(term, output);
    }

    [Theory]
    [InlineData("inn")]
    [InlineData("list")]
    [InlineData("offer")]
    public async Task Ward1321_AllyRatingsStaySignedWithoutAPercentSign(string screen)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        var hero = TeamCornerRig.Hero();
        var item = new Equipment { Name = "Buckler", Slot = EquipmentSlot.OffHand,
            MagicResistance = -4, ShieldBonus = 3, IsIdentified = true, Handedness = WeaponHandedness.OffHandOnly };
        hero.EquippedItems[item.Slot] = EquipmentDatabase.RegisterDynamic(item);
        string text;
        if (screen == "offer")
        {
            using var output = new MemoryStream();
            var term = new TerminalEmulator(new LineStream(new[] { "N" }), output);
            var engine = Engine(term, TeamCornerRig.Hero(), hero);
            var offer = new Item { Name = "Shield", Type = ObjType.Shield, ShieldBonus = 8 };
            Assert.False(await (Task<bool>)Call(engine, "ConfirmTeammateAutoEquip", hero, offer, 10, item.Slot)!);
            text = Read(term, output);
        }
        else text = InnGear1321(hero, item, screen == "inn");
        Assert.Contains("MR:-4", text);
        Assert.DoesNotContain("MR:-4%", text);
        Fits1321(text);
    }

    [Fact]
    public void Ward1321_TwoHandsAlsoCostTheWardOnTheDisplacedShield()
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("hu");
        var hero = TeamCornerRig.Hero();
        hero.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(new Equipment
        {
            Name = "Buckler", Slot = EquipmentSlot.OffHand, MagicResistance = 20, ShieldBonus = 3,
            Handedness = WeaponHandedness.OffHandOnly
        });
        string screen = LootPreview1321(hero, new Item { Name = "Greatsword", Type = ObjType.Weapon, Attack = 22 });
        Assert.Contains($"{Loc.Get("ui.stat_mr")} +20 ({Loc.Get("inventory.slot_off_hand")})", Flat(screen));
        Fits1321(screen);
    }
}
