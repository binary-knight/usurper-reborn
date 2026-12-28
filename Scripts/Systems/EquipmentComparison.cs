using System;
using System.Collections.Generic;
using UsurperRemake.UI;

namespace UsurperRemake.Systems;

/// <summary>Inventory and loot compare the same converted values, without equipping the candidate.</summary>
internal static class EquipmentComparison
{
    internal static string TitanLabel(string lang) => Loc.GetIn(lang, "inventory.titan_bonus",
        Loc.GetIn(lang, "item.effect.titan_resolve.name"), Math.Round((Character.TitanResolveMaxHPMultiplier - 1) * 100));

    internal static int StatTotal(Equipment item) =>
        item.StrengthBonus + item.DexterityBonus + item.AgilityBonus + item.ConstitutionBonus +
        item.IntelligenceBonus + item.WisdomBonus + item.CharismaBonus + item.DefenceBonus +
        item.MaxHPBonus + item.MaxManaBonus + item.StaminaBonus;

    internal static List<string> BonusesIn(string lang, Equipment item)
    {
        var list = new List<string>();
        if (item.StrengthBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_str")} {item.StrengthBonus:+#;-#;0}");
        if (item.DexterityBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_dex")} {item.DexterityBonus:+#;-#;0}");
        if (item.AgilityBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_agi")} {item.AgilityBonus:+#;-#;0}");
        if (item.WisdomBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_wis")} {item.WisdomBonus:+#;-#;0}");
        if (item.CharismaBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_cha")} {item.CharismaBonus:+#;-#;0}");
        if (item.DefenceBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_def")} {item.DefenceBonus:+#;-#;0}");
        if (item.ConstitutionBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_con")} {item.ConstitutionBonus:+#;-#;0}");
        if (item.IntelligenceBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_int")} {item.IntelligenceBonus:+#;-#;0}");
        if (item.MaxHPBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_hp")} {item.MaxHPBonus:+#;-#;0}");
        if (item.MaxManaBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_mana")} {item.MaxManaBonus:+#;-#;0}");
        if (item.StaminaBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_sta")} {item.StaminaBonus:+#;-#;0}");
        if (item.MagicResistance != 0) list.Add($"{Loc.GetIn(lang, "ui.stat_mr")} {item.MagicResistance:+#;-#;0}");
        if (item.CriticalChanceBonus != 0) list.Add($"{Loc.GetIn(lang, "ui.crit_chance")} {item.CriticalChanceBonus}%");
        if (item.LifeSteal != 0) list.Add($"{Loc.GetIn(lang, "ui.life_steal")} {item.LifeSteal}%");
        // 1.3.24: the rest of what the pack's own line shows, through the same keys
        if (item.CriticalDamageBonus > 0) list.Add(Loc.GetIn(lang, "base.gear_sp_critdmg", item.CriticalDamageBonus));
        if (item.ManaSteal > 0) list.Add(Loc.GetIn(lang, "base.gear_sp_manasteal", item.ManaSteal));
        if (item.ArmorPiercing > 0) list.Add(Loc.GetIn(lang, "base.gear_sp_armorpen", item.ArmorPiercing));
        if (item.Thorns > 0) list.Add(Loc.GetIn(lang, "base.gear_sp_thorns", item.Thorns));
        if (item.HPRegen > 0) list.Add(Loc.GetIn(lang, "base.gear_sp_hpregen", LootGenerator.RegenPercentText(item.HPRegen)));
        if (item.ManaRegen > 0) list.Add(Loc.GetIn(lang, "base.gear_sp_mpregen", LootGenerator.RegenPercentText(item.ManaRegen)));
        if (item.PoisonDamage > 0) list.Add(Loc.GetIn(lang, "base.gear_sp_poison_value", item.PoisonDamage));
        else if (item.HasPoisonEnchant) list.Add(Loc.GetIn(lang, "base.gear_sp_poison"));
        if (item.HasFireEnchant) list.Add(Loc.GetIn(lang, "base.gear_sp_fire"));
        if (item.HasFrostEnchant) list.Add(Loc.GetIn(lang, "base.gear_sp_frost"));
        if (item.HasLightningEnchant) list.Add(Loc.GetIn(lang, "base.gear_sp_lightning"));
        if (item.HasHolyEnchant) list.Add(Loc.GetIn(lang, "base.gear_sp_holy"));
        if (item.HasShadowEnchant) list.Add(Loc.GetIn(lang, "base.gear_sp_shadow"));
        if (item.HasTitanResolve) list.Add(TitanLabel(lang));
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    private static void Compare(TerminalEmulator terminal, string key, int current, int next)
    {
        int diff = next - current;
        terminal.SetColor("white");
        terminal.Write(Loc.Get(key, current, next));
        terminal.SetColor(diff > 0 ? "bright_green" : diff < 0 ? "red" : "yellow");
        terminal.WriteLine(diff > 0 ? Loc.Get("combat.upgrade", diff)
            : diff < 0 ? Loc.Get("combat.downgrade", diff) : Loc.Get("combat.same"));
    }

    internal static void AddShieldStats(List<string> stats, Equipment item, bool detail = false)
    {
        string separator = detail ? ": " : ":";
        if (item.ShieldBonus != 0) stats.Add($"{Loc.Get("magic_shop.shield_bonus")}{separator}{item.ShieldBonus}");
        if (item.BlockChance != 0) stats.Add($"{Loc.Get("ui.shield_rating")}{separator}{item.BlockChance}");
    }

    private static bool IsShield(Equipment? item) => item != null &&
        (item.Handedness == WeaponHandedness.OffHandOnly || item.ShieldBonus != 0 || item.BlockChance != 0);

    internal static void WriteArmorTotals(TerminalEmulator terminal, int items, Character wearer) =>
        UIHelper.WriteRow(terminal, Loc.Get("inventory.armor_totals", Loc.Get("inventory.item_armor_power"),
            items, Loc.Get("inventory.effective_armor"), wearer.ArmPow), "bright_cyan");

    private static void Change(TerminalEmulator terminal, string label, long before, long after)
    {
        UIHelper.WriteRow(terminal, Loc.Get("inventory.compare_property", label, before, after,
            (after - before).ToString("+#;-#;0")), after > before ? "bright_green" : after < before ? "red" : "gray");
    }

    // ShieldBonus is armor. BlockChance powers abilities. The normal block roll
    // is separate. Include a shield displaced by a two-handed weapon.
    private static void CompareShield(TerminalEmulator terminal, Equipment? current, Equipment? other, Equipment next)
    {
        if (!IsShield(current) && !IsShield(other) && !IsShield(next)) return;
        int bonus = (current?.ShieldBonus ?? 0) + (other?.ShieldBonus ?? 0);
        int rating = (current?.BlockChance ?? 0) + (other?.BlockChance ?? 0);
        int armor = (current?.ArmorClass ?? 0) + (other?.ArmorClass ?? 0);
        Change(terminal, Loc.Get("magic_shop.shield_bonus"), bonus, next.ShieldBonus);
        Change(terminal, Loc.Get("ui.shield_rating"), rating, next.BlockChance);
        Change(terminal, Loc.Get("inventory.item_armor_power"), armor + bonus, next.ArmorClass + next.ShieldBonus);
    }

    internal static bool ReplacesTwoHander(Character wearer, EquipmentSlot slot, Equipment next) =>
        slot == EquipmentSlot.OffHand && next.Handedness == WeaponHandedness.OffHandOnly && wearer.IsTwoHanding;

    internal static bool ReplacesOffHand(Character wearer, Equipment next) =>
        next.Handedness == WeaponHandedness.TwoHanded && wearer.GetEquipment(EquipmentSlot.OffHand) != null;

    internal static void Write(TerminalEmulator terminal, Character wearer, EquipmentSlot slot, Equipment? current, Equipment next)
    {
        if (ReplacesTwoHander(wearer, slot, next))
            current ??= wearer.GetEquipment(EquipmentSlot.MainHand);
        Equipment? removed = null;
        if (next.Handedness is WeaponHandedness.OneHanded or WeaponHandedness.TwoHanded)
        {
            var (power, off) = InventorySystem.WeaponComparison(wearer, current,
                slot == EquipmentSlot.MainHand && next.Handedness == WeaponHandedness.TwoHanded);
            Compare(terminal, "combat.compare_attack", power, next.WeaponPower);
            if (off != null)
            {
                removed = off;
                UIHelper.WriteRow(terminal, Loc.Get("inventory.offhand_comes_off", ItemNames.Display(off), off.WeaponPower), "yellow");
            }
        }
        else if (current != null)
        {
            if (slot is EquipmentSlot.LFinger or EquipmentSlot.RFinger or EquipmentSlot.Neck)
            {
                if (current.ArmorClass != 0 || next.ArmorClass != 0)
                    Compare(terminal, "combat.compare_armor", current.ArmorClass, next.ArmorClass);
                if (current.WeaponPower != 0 || next.WeaponPower != 0)
                    Compare(terminal, "combat.compare_attack", current.WeaponPower, next.WeaponPower);
                Compare(terminal, "combat.compare_stat_total", StatTotal(current), StatTotal(next));
            }
            else if (next.Handedness == WeaponHandedness.OffHandOnly)
            {
                if (current.WeaponPower > 0 && !wearer.IsTwoHanding)
                    UIHelper.WriteRow(terminal, Loc.Get("combat.offhand_replaced_by_shield", current.WeaponPower, next.ShieldBonus), "yellow");
                else
                    Compare(terminal, "combat.compare_stat_total", StatTotal(current) + current.ShieldBonus + current.BlockChance,
                        StatTotal(next) + next.ShieldBonus + next.BlockChance);
                if (current.ArmorClass != 0 || next.ArmorClass != 0)
                    Compare(terminal, "combat.compare_armor", current.ArmorClass, next.ArmorClass);
            }
            else
                Compare(terminal, "combat.compare_armor", current.ArmorClass, next.ArmorClass);
        }

        CompareShield(terminal, current, removed, next);

        var oldBonuses = current == null ? new List<string>() : BonusesIn(GameConfig.Language, current);
        if (removed != null && removed.MagicResistance != 0)
            oldBonuses.Add($"{Loc.Get("ui.stat_mr")} {removed.MagicResistance:+#;-#;0} ({Loc.Get("inventory.slot_off_hand")})");
        var newBonuses = BonusesIn(GameConfig.Language, next);
        if (oldBonuses.Count > 0 || newBonuses.Count > 0)
        {
            terminal.SetColor("gray");
            UIHelper.WriteRow(terminal, oldBonuses.Count > 0
                ? $"  {Loc.Get("combat.current_bonuses", string.Join(", ", oldBonuses))}"
                : $"  {Loc.Get("combat.current_bonuses_none")}");
            UIHelper.WriteRow(terminal, newBonuses.Count > 0
                ? $"  {Loc.Get("combat.new_bonuses", string.Join(", ", newBonuses))}"
                : $"  {Loc.Get("combat.new_bonuses_none")}");
        }

        WriteOutfit(terminal, wearer, slot, next);
    }

    // Run the exact slot plan before the player commits. Nothing here moves
    // gear, allocates an equipment ID, or changes the wearer's current pools.
    internal static void WriteOutfit(TerminalEmulator terminal, Character wearer, EquipmentSlot slot, Equipment next)
    {
        if (!next.IsIdentified || wearer.PreviewEquip(next, slot) is not { } preview) return;

        if (ReplacesTwoHander(wearer, slot, next))
            UIHelper.WriteRow(terminal, Loc.Get("combat.two_handed_unequip_warning"), "yellow");

        var current = GearSetRegistry.CountEquipped(wearer);
        var offeredSet = GearSetRegistry.ForFamily(GearSetFamilyResolver.FamilyOf(next));
        bool showMaxima = false;
        foreach (var set in GearSetRegistry.Sets)
        {
            int before = current.FirstOrDefault(x => x.Set == set).Count;
            int after = preview.Sets.FirstOrDefault(x => x.Set == set).Count;
            if (before == after && (set != offeredSet || before < set.Tiers[0].Pieces)) continue;

            UIHelper.WriteRow(terminal, Loc.Get("inventory.set_change", GearSetRegistry.SetName(set), before, after), "cyan");
            foreach (var tier in set.Tiers)
            {
                if ((before >= tier.Pieces) == (after >= tier.Pieces)) continue;
                showMaxima = true;
                var bonus = Loc.Get("item.set.tier", tier.Pieces, GearSetRegistry.DescribeTier(tier));
                UIHelper.WriteRow(terminal, after > before ? Loc.Get("inventory.set_gained", bonus)
                    : Loc.Get("inventory.set_lost", bonus), after > before ? "bright_green" : "red");
            }
        }

        int lost = wearer.EquippedTitanResolveCount() + (next.HasTitanResolve ? 1 : 0) - preview.Titans;
        if ((lost > 0 || next.HasTitanResolve) && wearer.TitanResolveChange(lost, next.HasTitanResolve) is long change)
            UIHelper.WriteRow(terminal, Loc.Get("inventory.titan_change", Loc.Get("item.effect.titan_resolve.name"),
                change.ToString("+#;-#;0")), "cyan");

        if (showMaxima || wearer.MaxHP != preview.MaxHP || wearer.MaxMana != preview.MaxMana || lost > 0 || next.HasTitanResolve)
        {
            Change(terminal, Loc.Get("ui.max_hp"), wearer.MaxHP, preview.MaxHP);
            if (wearer.MaxMana != 0 || preview.MaxMana != 0)
                Change(terminal, Loc.Get("ui.max_mana"), wearer.MaxMana, preview.MaxMana);
        }
        if (showMaxima || wearer.ArmPow != preview.Armor || IsShield(next) || IsShield(wearer.GetEquipment(slot)))
            Change(terminal, Loc.Get("inventory.effective_armor"), wearer.ArmPow, preview.Armor);
    }
}
