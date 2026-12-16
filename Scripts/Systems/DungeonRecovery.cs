using System;

namespace UsurperRemake.Systems;

/// <summary>Report the recovery that fits, using the same integer division as the original rest.</summary>
internal static class DungeonRecovery
{
    internal static long Heal(Character player, long amount)
    {
        var before = player.HP;
        player.HP = Math.Min(player.MaxHP, before + amount);
        return Math.Max(0, player.HP - before);
    }

    internal static (long hp, long mana, long stamina) Rest(Character player, bool sanctuary, float efficiency = 1f)
    {
        // Only a camper with a Blood Price suffers the penalty. The division comes first.
        long Amount(long max) => sanctuary ? max / 3 : (long)(max / 4 * efficiency);

        long hp = Heal(player, Amount(player.MaxHP));
        long mana = player.Mana;
        long stamina = player.CurrentCombatStamina;
        player.Mana = Math.Min(player.MaxMana, mana + Amount(player.MaxMana));
        player.CurrentCombatStamina = Math.Min(player.MaxCombatStamina, stamina + Amount(player.MaxCombatStamina));
        if (player.IsCompanion) CompanionSystem.Instance.SyncCompanionVitals(player);
        return (hp, Math.Max(0, player.Mana - mana), Math.Max(0, player.CurrentCombatStamina - stamina));
    }
}
