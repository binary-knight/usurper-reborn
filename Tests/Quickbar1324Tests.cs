using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.FightA1324;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the two learning screens name what a quickbar place holds, a spell or an ability, and never print its inner
/// id. And a shield is one thing to the check that allows a skill and to the text that says what a skill still needs.
/// </summary>
[Collection("SharedGameSingletons")]
public class Quickbar1324Tests
{
    /// <summary>A class with both spells and abilities, a known spell and a known ability to put in a place.</summary>
    private static (Character hero, SpellSystem.SpellInfo spell, ClassAbilitySystem.ClassAbility ability) Mixed()
    {
        var hero = Hero(cls: CharacterClass.Cleric, level: 100);
        hero.Quickbar = Enumerable.Repeat<string?>(null, 9).ToList();
        var spells = SpellSystem.GetAllSpellsForClass(CharacterClass.Cleric).OrderBy(s => s.Level).ToList();
        while (hero.Spell.Count < 25) hero.Spell.Add(new List<bool> { false, false });
        foreach (var s in spells.Take(3)) hero.Spell[s.Level - 1][0] = true;
        return (hero, spells[0], ClassAbilitySystem.GetAvailableAbilities(hero).First(a => a.Id.Contains('_')));
    }

    private static async Task<string> Screen(bool spells, Character hero, params string[] lines)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(lines.Concat(new[] { "X", "X" })), output);
        if (spells) await SpellLearningSystem.ShowSpellLearningMenu(hero, term);
        else await ClassAbilitySystem.ShowAbilityLearningMenu(hero, term);
        term.StreamWriterInternal!.Flush();
        return Plain(System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task TheSpellScreen_NamesTheAbilityInAPlace(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var (hero, _, ability) = Mixed();
        hero.Quickbar[4] = ability.Id;
        string pick = await Screen(true, hero, "5", "");
        pick.Should().Contain(Loc.GetIn(lang, "spell_learning.slot_has", 5, ability.DisplayName)).And.NotContain(ability.Id);
        string clear = await Screen(true, hero, "C", "5");
        clear.Should().Contain(Loc.GetIn(lang, "spell_learning.removed_slot", ability.DisplayName, 5)).And.NotContain(ability.Id);
        hero.Quickbar[4].Should().BeNull("the place is cleared as before");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task TheAbilityScreen_NamesTheSpellInAPlace(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var (hero, spell, _) = Mixed();
        hero.Quickbar[0] = SpellSystem.GetQuickbarId(spell.Level);
        string pick = await Screen(false, hero, "1", "");
        pick.Should().Contain(Loc.GetIn(lang, "ability.slot_has_pick", 1, spell.DisplayName)).And.NotContain("spell:");
        string clear = await Screen(false, hero, "C", "1");
        clear.Should().Contain(Loc.GetIn(lang, "ability.removed_from_slot", spell.DisplayName, 1)).And.NotContain("spell:");
        hero.Quickbar[0].Should().BeNull("the place is cleared as before");
    }

    /// <summary>Each screen still names its own kind.</summary>
    [Fact]
    public async Task EachScreen_StillNamesItsOwnKind()
    {
        using var language = Loc.RenderLanguage("en");
        var (hero, spell, ability) = Mixed();
        hero.Quickbar[0] = SpellSystem.GetQuickbarId(spell.Level);
        hero.Quickbar[1] = ability.Id;
        (await Screen(true, hero, "1", "")).Should().Contain(Loc.Get("spell_learning.slot_has", 1, spell.DisplayName));
        (await Screen(false, hero, "2", "")).Should().Contain(Loc.Get("ability.slot_has_pick", 2, ability.DisplayName));
    }

    // ---------------------------------------------------------------- the shield

    private static Item PackShield(string name) => new()
    {
        Name = name, Type = ObjType.Shield, ShieldBonus = 4, BlockChance = 12, Armor = 3, IsIdentified = true,
    };

    private static async Task<Character> Wearing(string? shield)
    {
        var hero = Hero(level: 100, hp: 100_000);
        hero.CurrentCombatStamina = 10_000;
        hero.Quickbar = Enumerable.Repeat<string?>(null, 9).ToList();
        hero.Quickbar[0] = "shield_wall";
        if (shield == null) return hero;
        hero.Inventory.Add(PackShield(shield));
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("Y", 6)), new MemoryStream());
        var pack = new InventorySystem(term, hero);
        await (Task)typeof(InventorySystem).GetMethod("EquipFromBackpack", F)!.Invoke(pack, new object?[] { 0, null })!;
        hero.GetEquipment(EquipmentSlot.OffHand)!.Name.Should().Be(shield);
        return hero;
    }

    private static List<(string key, string slotId, string displayName, bool available)> Bar(Rig rig) =>
        (List<(string, string, string, bool)>)rig.Call("GetQuickbarActions", rig.Hero)!;

    private static async Task<string> Refusal(Character hero, bool single, int cooldown)
    {
        var foe = Foe("Wolf");
        var rig = NewRig(hero, new[] { foe });
        if (cooldown > 0) rig.Engine.CooldownsFor(hero)["shield_wall"] = cooldown;
        if (single) await rig.Run("HandleQuickbarActionSingleMonster", hero, "1", foe);
        else await rig.Run("HandleQuickbarAction", hero, "1", new List<Monster> { foe });
        return rig.Text;
    }

    [Theory]
    [InlineData("en", "Leather Shield")]
    [InlineData("en", "Iron Shield")]
    [InlineData("hu", "Iron Shield")]
    [InlineData("en", "Iron Buckler")]
    [InlineData("en", "Tower Shield")]
    public async Task AShieldFromThePack_IsAShieldToTheMenuAndTheRefusal(string lang, string shield)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var hero = await Wearing(shield);
        string needs = Loc.GetIn(lang, "ability.requires_weapon", Loc.GetIn(lang, "weapon_type.shield"));
        var row = Bar(NewRig(hero)).Single();
        row.available.Should().BeTrue();
        row.displayName.Should().NotContain(needs);
        string name = ClassAbilitySystem.GetAbility("shield_wall")!.DisplayName;
        foreach (bool single in new[] { false, true })
            (await Refusal(hero, single, cooldown: 3)).Should()
                .Contain(Loc.GetIn(lang, "combat.ability_cooldown", name, 3)).And.NotContain(needs);
    }

    /// <summary>A shield worn before, with a shield bonus and no weapon type, as an older save may hold it.</summary>
    [Fact]
    public async Task AWornShieldWithNoWeaponType_IsAShieldToTheMenu()
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        var hero = await Wearing(null);
        hero.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(new Equipment
        {
            Name = "Iron Shield", Slot = EquipmentSlot.OffHand, ShieldBonus = 4, IsIdentified = true,
            Handedness = WeaponHandedness.OffHandOnly, WeaponType = WeaponType.None,
        });
        var row = Bar(NewRig(hero)).Single();
        row.available.Should().BeTrue();
        row.displayName.Should().NotContain(Loc.Get("weapon_type.shield") + ")");
    }

    [Theory]
    [InlineData("Leather Shield", WeaponType.Shield)]
    [InlineData("Iron Buckler", WeaponType.Buckler)]
    [InlineData("Tower Shield", WeaponType.TowerShield)]
    public async Task AShieldFromThePack_GetsItsWeaponType(string shield, WeaponType type)
    {
        using var gear = new GearScope1321();
        (await Wearing(shield)).GetEquipment(EquipmentSlot.OffHand)!.WeaponType.Should().Be(type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithNoShield_TheSkillIsStillRefusedForIt(bool dagger)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        var hero = await Wearing(null);
        if (dagger)
            hero.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(new Equipment
            {
                Name = "Dagger", Slot = EquipmentSlot.OffHand, WeaponPower = 5, IsIdentified = true,
                Handedness = WeaponHandedness.OneHanded, WeaponType = WeaponType.Dagger,
            });
        string needs = Loc.Get("ability.requires_weapon", Loc.Get("weapon_type.shield"));
        var row = Bar(NewRig(hero)).Single();
        row.available.Should().BeFalse();
        row.displayName.Should().Contain(needs);
        foreach (bool single in new[] { false, true })
            (await Refusal(hero, single, cooldown: 0)).Should().Contain(needs);
    }
}
