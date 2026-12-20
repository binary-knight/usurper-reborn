using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class CompanionGear1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Fallback = typeof(CompanionSystem).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? previous = Fallback.GetValue(null);
    private readonly string language = GameConfig.Language;
    private readonly CompanionSystem companions = new();
    private readonly Character player = TeamCornerRig.Hero();

    public void Dispose()
    {
        Fallback.SetValue(null, previous);
        GameConfig.Language = language;
        BaseLocation.GearSaveHookForTests = null;
    }

    private static object? Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Private)!.Invoke(target, args);

    private static string Read(TerminalEmulator terminal, MemoryStream output)
    {
        terminal.StreamWriterInternal?.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;]*[A-Za-z]", "").Replace("\r", "");
    }

    private async Task<string> Inn(string method, object arg, params string[] input)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(input), output);
        var inn = new InnLocation();
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(inn, terminal);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(inn, player);
        await (Task)Call(inn, method, arg)!;
        return Read(terminal, output);
    }

    private static Character Wrapper(Companion companion) =>
        (Character)Call(new InnLocation(), "CreateCompanionCharacterWrapper", companion)!;

    private static Equipment Blade(string name, bool cursed = false)
    {
        var blade = new Equipment { Name = name, Slot = EquipmentSlot.MainHand, WeaponType = WeaponType.Dagger,
            Handedness = WeaponHandedness.OneHanded, WeaponPower = 8, IsCursed = cursed };
        EquipmentDatabase.RegisterDynamic(blade);
        return blade;
    }

    [Fact]
    public void ScaledVex_InnAndDungeonAgreeAcrossAChangeOfBootsAndAnInjury()
    {
        var thief = companions.GetCompanion(CompanionId.Vex)!;
        thief.Level = 30;
        thief.BaseStats.Speed = 79;
        thief.BaseStats.HealingPower = 0;
        thief.BaseStats.HP = 795;
        thief.BaseStats.Attack = 93;
        thief.BaseStats.Defense = 44;
        thief.Dexterity = 184;
        thief.Agility = 126;
        thief.Wisdom = 10;
        thief.Constitution = 40;
        thief.EquippedItems.Clear();

        void Wear(EquipmentSlot slot, string family, int dex = 0, int agi = 0, int con = 0, int def = 0, int str = 0)
        {
            var piece = new Equipment { Name = "Vex " + family, Family = family, Slot = slot, DexterityBonus = dex,
                AgilityBonus = agi, ConstitutionBonus = con, DefenceBonus = def, StrengthBonus = str };
            thief.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(piece);
        }

        Wear(EquipmentSlot.MainHand, "Trick Blade", dex: 1);
        Wear(EquipmentSlot.OffHand, "Steel Buckler", dex: 15, con: 13, str: 8);
        Wear(EquipmentSlot.Head, "Steel Helm", con: 2);
        Wear(EquipmentSlot.Body, "War Paint Armor", con: 2, def: 7, str: 10);
        Wear(EquipmentSlot.Hands, "Leather Gloves", dex: 1, agi: 1, def: 1);
        Wear(EquipmentSlot.Legs, "Iron Greaves", con: 2, def: 3);
        Wear(EquipmentSlot.Feet, "Leather Boots", dex: 2, agi: 1, def: 1);
        Wear(EquipmentSlot.Waist, "Leather Belt", dex: 1, agi: 1, def: 1);
        Wear(EquipmentSlot.Cloak, "Traveler's Cloak", dex: 1, agi: 1, def: 5);

        Character Dungeon()
        {
            var sheet = CompanionSystem.BuildCombatCharacter(thief);
            sheet.IsCompanion = true;
            sheet.CompanionId = CompanionId.Vex;
            sheet.HP = companions.GetCompanionHP(CompanionId.Vex);
            return sheet;
        }

        var injured = Dungeon();
        injured.HP = 1036;
        companions.SyncCompanionHP(injured);
        foreach (var sheet in new[] { injured, Wrapper(thief), Dungeon() })
        {
            sheet.Dexterity.Should().Be(205);
            sheet.Agility.Should().Be(130);
            sheet.Wisdom.Should().Be(10);
            sheet.Defence.Should().Be(102);
            sheet.HP.Should().Be(1036);
            sheet.MaxHP.Should().Be(1042);
        }

        Wear(EquipmentSlot.Feet, "Leather Boots", dex: 7, agi: 4, def: 2);
        var inn = Wrapper(thief);
        var back = Dungeon();
        inn.Dexterity.Should().Be(210);
        inn.Agility.Should().Be(133);
        inn.Dexterity.Should().Be(back.Dexterity);
        inn.Agility.Should().Be(back.Agility);
        inn.Defence.Should().Be(back.Defence);
        inn.HP.Should().Be(1036);
        back.HP.Should().Be(1036);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InnBowSwap_ReturnsEachWeaponOnceAndReopensWithBothHandsReserved(bool occupied)
    {
        var c = companions.GetCompanion(CompanionId.Lyris)!;
        c.IsRecruited = true;
        c.Level = 20;
        c.EquippedItems[EquipmentSlot.MainHand] = Blade("Alchemist's Blade").Id;
        if (occupied) c.EquippedItems[EquipmentSlot.OffHand] = Blade("Second Dagger").Id;
        c.Inventory.Add(new Item { Name = "Keepsake" });
        var bow = new Item { Name = "Short Bow of Devastation", Type = ObjType.Weapon, Attack = 22 };
        player.Inventory.Add(bow);
        var saved = new List<string[]>();
        BaseLocation.GearSaveHookForTests = step =>
        {
            if (step == "player")
                saved.Add(player.Inventory.Concat(c.Inventory).Select(i => i.Name).ToArray());
            return Task.CompletedTask;
        };
        var target = Wrapper(c);
        target.Inventory.Should().BeSameAs(c.Inventory);
        await Inn("CompanionEquipItemToCharacter", target, "1", "1", "Q");
        var displaced = occupied ? new[] { "Alchemist's Blade", "Second Dagger" } : new[] { "Alchemist's Blade" };
        player.Inventory.Select(i => i.Name).Should().BeEquivalentTo(displaced);
        c.Inventory.Should().ContainSingle().Which.Name.Should().Be("Keepsake");
        saved.Should().NotBeEmpty();
        foreach (var contents in saved) contents.Should().BeEquivalentTo(displaced.Append("Keepsake"));

        string json = JsonSerializer.Serialize(companions.Serialize());
        var restored = new CompanionSystem();
        restored.Deserialize(JsonSerializer.Deserialize<CompanionSystemData>(json)!);
        var reopened = Wrapper(restored.GetCompanion(c.Id)!);
        var worn = reopened.GetEquipment(EquipmentSlot.MainHand)!;
        worn.Name.Should().Be(bow.Name);
        worn.Handedness.Should().Be(WeaponHandedness.TwoHanded);
        reopened.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
        reopened.IsDualWielding.Should().BeFalse();
        var blade = Blade("Replacement Dagger");
        reopened.EquipItem(blade, EquipmentSlot.OffHand, out _).Should().BeFalse();
        reopened.EquipItem(blade, EquipmentSlot.MainHand, out _).Should().BeTrue();
        reopened.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
        reopened.Inventory.Should().ContainSingle(i => i.Name == bow.Name);
    }

    [Fact]
    public void PackSlotPicker_InfersTwoHandsBeforeRegisteringTheBow()
    {
        var item = new Item { Type = ObjType.Weapon, Name = "Celestial Bow of Devastation" };
        InventorySystem.GetHandedness(item, out var hands, out var type);
        type.Should().Be(WeaponType.Bow);
        hands.Should().Be(WeaponHandedness.TwoHanded);
    }

    [Fact]
    public void SavedBow_WithLegacyOneHandedFlag_UsesBothHands()
    {
        var bow = new Equipment { WeaponType = WeaponType.Bow, Handedness = WeaponHandedness.OneHanded };
        bow.Handedness.Should().Be(WeaponHandedness.TwoHanded);
        Character.RequiresSlotSelection(bow).Should().BeFalse();
    }

    [Theory]
    [InlineData(false, EquipmentSlot.OffHand)]
    [InlineData(true, EquipmentSlot.MainHand)]
    public void RejectedTwoHandedSwap_LeavesBothItemsInPlace(bool cursed, EquipmentSlot slot)
    {
        var hero = TeamCornerRig.Hero();
        var main = Blade("First Dagger");
        var off = Blade("Other Dagger", cursed);
        hero.EquippedItems[EquipmentSlot.MainHand] = main.Id;
        hero.EquippedItems[EquipmentSlot.OffHand] = off.Id;
        var bow = new Equipment { Name = "War Bow", Slot = EquipmentSlot.MainHand, WeaponType = WeaponType.Bow,
            Handedness = WeaponHandedness.TwoHanded };
        EquipmentDatabase.RegisterDynamic(bow);
        hero.EquipItem(bow, slot, out _).Should().BeFalse();
        hero.GetEquipment(EquipmentSlot.MainHand).Should().BeSameAs(main);
        hero.GetEquipment(EquipmentSlot.OffHand).Should().BeSameAs(off);
        hero.Inventory.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompanionDetail_UsesCombatMaximumWithScaledConstitution(bool geared)
    {
        var c = companions.GetCompanion(CompanionId.Aldric)!;
        c.Level = 15;
        c.Constitution = 80;
        if (geared) c.EquippedItems[EquipmentSlot.Body] = Armor();
        var fighter = CompanionSystem.BuildCombatCharacter(c);
        var text = await Inn("TalkToRecruitedCompanion", c, "0");
        text.Should().Contain(Loc.Get("inn.hp_atk_def", $"{fighter.MaxHP}/{fighter.MaxHP}", fighter.Strength, fighter.Defence));
        companions.GetCompanionMaxHP(c).Should().Be((int)fighter.MaxHP);
    }

    private static int Armor() => EquipmentDatabase.RegisterDynamic(new Equipment
    {
        Name = "Vitality Armor", Slot = EquipmentSlot.Body, MaxHPBonus = 58, ConstitutionBonus = 7
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task GearMenu_ShowsTrackedInjuryWithoutHealing(bool active, bool geared)
    {
        var c = companions.GetCompanion(CompanionId.Lyris)!;
        c.IsRecruited = true;
        c.Level = 20;
        if (active) companions.SetActiveCompanions(new List<CompanionId> { c.Id }).Should().BeTrue();
        if (geared) c.EquippedItems[EquipmentSlot.Body] = Armor();
        int max = companions.GetCompanionMaxHP(c);
        companions.DamageCompanion(c.Id, 139, out _).Should().BeFalse();
        var target = Wrapper(c);
        target.HP.Should().Be(max - 139);
        target.HP = target.MaxHP;
        var text = await Inn("ManageCompanionCharacterEquipment", target, "Q");
        text.Should().Contain(Loc.Get("inn.npc_hp_mp_line", max - 139, max, target.Mana, target.MaxMana));
        companions.GetCompanionHP(c.Id).Should().Be(max - 139);
    }

    [Theory]
    [InlineData(CompanionId.Aldric, CharacterClass.Warrior)]
    [InlineData(CompanionId.Lyris, CharacterClass.Ranger)]
    [InlineData(CompanionId.Vex, CharacterClass.Assassin)]
    [InlineData(CompanionId.Mira, CharacterClass.Cleric)]
    [InlineData(CompanionId.Melodia, CharacterClass.Bard)]
    public async Task RecruitmentPreview_ShowsTheClassAbilitiesAtTheStartingLevel(CompanionId id, CharacterClass role)
    {
        var c = companions.GetCompanion(id)!;
        var abilities = ClassAbilitySystem.GetAvailableAbilities(new Character { Class = role, Level = c.RecruitLevel + 5 });
        string names = string.Join(", ", abilities.Select(a => a.DisplayName));
        var preview = await Inn("AttemptCompanionRecruitment", c, "0", "");
        Regex.Replace(preview, @"\s+", " ").Should().Contain(names);
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { "" }), output);
        await (Task)Call(companions, "DisplayRecruitmentScene", c, terminal)!;
        Regex.Replace(Read(terminal, output), @"\s+", " ").Should().Contain(names);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task History_OneQuestAcceptanceAndCurrentLoyalty_PreservesTheSavedEvents(string lang)
    {
        GameConfig.Language = lang;
        var c = companions.GetCompanion(CompanionId.Aldric)!;
        c.LoyaltyLevel = 50;
        companions.StartPersonalQuest(c.Id).Should().BeTrue();
        companions.ModifyLoyalty(c.Id, 10, "accepted_personal_quest");
        var text = await Inn("ShowCompanionHistory", c, "");
        text.Should().NotContain("accepted_personal_quest");
        Regex.Replace(text, @"\s+", " ").Split(Loc.Get("companion.history_quest_started", c.LocQuestName)).Length.Should().Be(2);
        text.Should().Contain(Loc.Get("inn.loyalty_label").TrimStart() + c.LoyaltyLevel + "%");
        c.History.Should().HaveCount(2);
        c.History.Last().Description.Should().Be("accepted_personal_quest");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task LootOffer_AndComparison_ShowEquippedCriticalChanceAndLifeSteal(string lang)
    {
        GameConfig.Language = lang;
        var old = Blade("Old Dagger");
        old.CriticalChanceBonus = 7;
        old.LifeSteal = 3;
        player.EquippedItems[EquipmentSlot.MainHand] = old.Id;
        var loot = new Item { Name = "Piercing Iron Greatsword", Type = ObjType.Weapon, Attack = 35, Dexterity = 4,
            LootEffects = new() { ((int)LootGenerator.SpecialEffect.CriticalStrike, 17),
                ((int)LootGenerator.SpecialEffect.CriticalStrike, 6), ((int)LootGenerator.SpecialEffect.LifeSteal, 12) } };
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new MemoryStream(), output);
        var lines = new CombatEngine.LocalizedLines();
        await (Task)Call(new CombatEngine(terminal), "RenderEquipment", loot, new Monster { Name = "Kobold", Level = 3 }, player, lines)!;
        var text = Read(terminal, output);
        string crit = Loc.Get("ui.crit_chance"), leech = Loc.Get("ui.life_steal");
        text.Should().Contain($"{crit} 7%").And.Contain($"{leech} 3%");
        text.Split($"{crit} 17%").Length.Should().Be(3);
        text.Split($"{leech} 12%").Length.Should().Be(3);
        text.Should().Contain(Loc.Get("ui.stat_dex") + " +4").And.NotContain($"{crit} 23%");
        lines.Render(lang).Should().Contain($"{crit} 17%").And.Contain($"{leech} 12%");
        foreach (string row in text.Split('\n')) row.Length.Should().BeLessThanOrEqualTo(79, row);
    }
}
