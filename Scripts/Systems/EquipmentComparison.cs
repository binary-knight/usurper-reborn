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

    internal static bool ReplacesOffHand(Character wearer, Equipment next) =>
        next.Handedness == WeaponHandedness.TwoHanded && wearer.GetEquipment(EquipmentSlot.OffHand) != null;

    internal static void Write(TerminalEmulator terminal, Character wearer, EquipmentSlot slot, Equipment? current, Equipment next)
    {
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
                if (current.WeaponPower > 0)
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

        int lost = (current?.HasTitanResolve == true ? 1 : 0) + (removed?.HasTitanResolve == true ? 1 : 0);
        if ((lost > 0 || next.HasTitanResolve) && wearer.TitanResolveChange(lost, next.HasTitanResolve) is long change)
            UIHelper.WriteRow(terminal, Loc.Get("inventory.titan_change", Loc.Get("item.effect.titan_resolve.name"),
                change.ToString("+#;-#;0")), "cyan");
    }
}
