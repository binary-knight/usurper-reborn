using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using static UsurperReborn.Tests.FightA1324;
using Effect = LootGenerator.SpecialEffect;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the comparison of a find and of a piece from the pack tells every bonus the gear screen tells; the card of a
/// one-handed find measures it against the hand it fills; Equip Best says what went to the off hand.
/// </summary>
[Collection("SharedGameSingletons")]
public class GearText1324Tests
{
    private static Equipment Blade(string name, int power, EquipmentSlot slot = EquipmentSlot.MainHand,
        WeaponHandedness hands = WeaponHandedness.OneHanded, WeaponType type = WeaponType.Dagger) => new()
    {
        Name = name, Slot = slot, WeaponPower = power, Handedness = hands, WeaponType = type, IsIdentified = true,
    };

    private static void Wear(Character c, EquipmentSlot slot, Equipment e) => c.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(e);

    private static string Card(Character wearer, Item offer)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new MemoryStream(), output);
        CombatEngine.ShowEquipmentComparison(term, offer, wearer);
        term.StreamWriterInternal!.Flush();
        return Plain(System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }

    private static async Task<string> Pack(Character hero, params string[] answers)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(answers), output);
        await (Task)typeof(InventorySystem).GetMethod("EquipFromBackpack", F)!
            .Invoke(new InventorySystem(term, hero), new object?[] { 0, null })!;
        term.StreamWriterInternal!.Flush();
        return Plain(System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }

    private static Item Find(string name, int attack, params (Effect effect, int value)[] effects)
    {
        var item = new Item { Name = name, Type = ObjType.Weapon, Attack = attack, IsIdentified = true };
        foreach (var (effect, value) in effects) item.LootEffects.Add(((int)effect, value));
        return item;
    }

    // ---------------------------------------------------------------- the bonuses

    /// <summary>Every bonus of the gear screen's second line, one by one, on the "New bonuses" side.</summary>
    private static readonly (string key, string? value, System.Action<Equipment> set)[] BonusRows =
        {
            ("base.gear_sp_poison_value", "114", e => e.PoisonDamage = 114),
            ("base.gear_sp_critdmg", "21", e => e.CriticalDamageBonus = 21),
            ("base.gear_sp_manasteal", "6", e => e.ManaSteal = 6),
            ("base.gear_sp_armorpen", "9", e => e.ArmorPiercing = 9),
            ("base.gear_sp_thorns", "13", e => e.Thorns = 13),
            ("base.gear_sp_hpregen", "1.5", e => e.HPRegen = 15),
            ("base.gear_sp_mpregen", "2.5", e => e.ManaRegen = 25),
            ("base.gear_sp_fire", null, e => e.HasFireEnchant = true),
            ("base.gear_sp_frost", null, e => e.HasFrostEnchant = true),
            ("base.gear_sp_lightning", null, e => e.HasLightningEnchant = true),
            ("base.gear_sp_poison", null, e => e.HasPoisonEnchant = true),
            ("base.gear_sp_holy", null, e => e.HasHolyEnchant = true),
            ("base.gear_sp_shadow", null, e => e.HasShadowEnchant = true),
        };

    /// <summary>By language and key alone: a case that carries code is listed once however often it runs, and the count of all tests fails.</summary>
    public static IEnumerable<object[]> Bonuses() =>
        from lang in new[] { "en", "hu" }
        from row in BonusRows
        select new object[] { lang, row.key };

    /// <summary>The comparison itself, as the pack and the find both call it; the card around it is not walked.</summary>
    [Theory]
    [MemberData(nameof(Bonuses))]
    public void TheComparison_TellsEveryBonusOnTheSideItIsOn(string lang, string key)
    {
        var (_, value, set) = BonusRows.Single(b => b.key == key);
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        var with = Blade("Venomous Flail", 30);
        set(with);
        string word = value == null ? Loc.GetIn(lang, key) : Loc.GetIn(lang, key, value);
        Side(Blade("Dagger", 7), with).Should().Be((false, true));
        Side(with, Blade("Dagger", 7)).Should().Be((true, false));

        (bool before, bool after) Side(Equipment current, Equipment next)
        {
            using var output = new MemoryStream();
            var term = new TerminalEmulator(new MemoryStream(), output);
            EquipmentComparison.Write(term, hero, EquipmentSlot.MainHand, current, next);
            term.StreamWriterInternal!.Flush();
            string text = Plain(System.Text.Encoding.UTF8.GetString(output.ToArray()));
            text.Split('\n').Should().OnlyContain(l => UIHelper.VisibleLength(l) <= 79);
            var split = Flat(text).Split(Flat(Loc.Get("combat.new_bonuses", "")));
            if (split.Length < 2) return (split[0].Contains(word), false);
            return (split[0].Contains(word), split[1].Contains(word));
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task PoisonOnAWeapon_IsInTheCardAndInThePack(string lang)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var hero = TeamCornerRig.Hero();
        Wear(hero, EquipmentSlot.MainHand, Blade("Dagger", 7));
        Wear(hero, EquipmentSlot.OffHand, Blade("Dagger", 6, EquipmentSlot.OffHand));
        hero.RecalculateStats();
        var offer = Find("Venomous Flail", 60, (Effect.PoisonDamage, 114));
        hero.Inventory.Add(offer);
        string word = Loc.GetIn(lang, "base.gear_sp_poison_value", 114);
        Flat(Card(hero, offer)).Should().Contain(word);
        Flat(await Pack(hero, "M", "N", "")).Should().Contain(word);
    }

    [Fact]
    public void APlainWeapon_StillHasNoBonuses()
    {
        using var gear = new GearScope1321();
        EquipmentComparison.BonusesIn("en", Blade("Dagger", 7)).Should().BeEmpty();
    }

    // ---------------------------------------------------------------- Equip Best

    private static async Task<(string text, NPC npc)> EquipBest(params Item[] pack)
    {
        var npc = TeamCornerRig.Npc("npc-1324-best", "Friend", "");
        Wear(npc, EquipmentSlot.MainHand, Blade("Dagger", 7));
        var hero = TeamCornerRig.Hero();
        hero.Inventory.AddRange(pack);
        BaseLocation.GearSaveHookForTests = _ => Task.CompletedTask;
        try { return (await new TeamCornerRig(hero, new[] { "Y" }).Run("RunEquipBestGear", npc), npc); }
        finally { BaseLocation.GearSaveHookForTests = null; }
    }

    private static string Row(string key, EquipmentSlot slot, params object[] rest) =>
        Loc.Get(key, new object[] { slot.GetDisplayName() }.Concat(rest).ToArray());

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task EquipBest_NamesTheWeaponThatWentToTheOffHand(string lang)
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage(lang);
        var (text, npc) = await EquipBest(Find("Longsword", 30));
        npc.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be("Longsword");
        npc.GetEquipment(EquipmentSlot.OffHand)!.Name.Should().Be("Dagger");
        text.Should().Contain(Row("inn.equip_best_equipped", EquipmentSlot.OffHand, ItemNames.Display(npc.GetEquipment(EquipmentSlot.OffHand)!)));
        text.Should().NotContain(Row("inn.equip_best_no_upgrade", EquipmentSlot.OffHand));
        text.Should().Contain(Loc.Get("inn.equip_best_done", 1, npc.DisplayName), "one piece was given, the moved one is not counted");
    }

    [Fact]
    public async Task EquipBest_WithNothingForTheHands_StillSaysSo()
    {
        using var gear = new GearScope1321();
        using var language = Loc.RenderLanguage("en");
        var (text, npc) = await EquipBest(new Item { Name = "Iron Helm", Type = ObjType.Head, Armor = 5, IsIdentified = true });
        npc.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
        text.Should().Contain(Row("inn.equip_best_no_upgrade", EquipmentSlot.OffHand));
        text.Should().Contain(Row("inn.equip_best_no_upgrade", EquipmentSlot.MainHand));
    }
}
