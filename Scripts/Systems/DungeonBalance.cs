using System;
using System.Collections.Generic;
using System.Linq;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Ordinary dungeon rooms and wandering encounters only. Use the floor the party stands on
    /// (stragglers have a lower level), after the room has its final boss, escorts and elites.
    /// No extra random draws, and the encounter does not change when an ally falls or withdraws.
    /// </summary>
    internal static class DungeonBalance
    {
        // Let parties learn cover on the five floors leading up to Maelketh.
        internal const int GuardFloor = 20;
        internal const int LateBossFloor = 70;
        internal const int ThirdBossActionFloor = 85;
        internal const int GuardHealthPercent = 70;
        internal const double GuardianStatusShare = 0.60;

        // MonsterGenerator already eases the first three floors and increases danger
        // past 25. Blend into those curves, using the same interpolation as the generator.
        private static readonly (int Floor, double Help)[] EarlyRelief =
            { (3, 0), (8, 0.8), (12, 1), (24, 0.94), (30, 0) };
        private static readonly (int Floor, double Pressure)[] PartyPressure =
            { (25, 0), (30, 0.6), (37, 4.5), (50, 3), (60, 1.9), (70, 3), (82, 8.5), (100, 8.5) };

        internal static (double Health, double Attack) RoomFactors(int floor, int allies)
        {
            double help = MonsterGenerator.RampFactor(EarlyRelief, floor);
            var (hp, attack) = allies switch
            {
                <= 0 => (0.34, 0.37),
                1 => (0.50, 0.50),
                2 => (0.70, 0.66),
                3 => (0.94, 0.91),
                _ => (1.00, 1.00)
            };
            double pressure = MonsterGenerator.RampFactor(PartyPressure, floor);
            return (1 - help * (1 - hp) + 0.17 * pressure, 1 - help * (1 - attack) + 0.15 * pressure);
        }

        // A heavier suit increases the share covered up to the rating for the floor.
        // Hold the first target through Maelketh.
        private static readonly (int Floor, double Rating)[] GuardArmor =
            { (29, 350), (50, 1000), (65, 2200), (75, 3150), (82, 3900), (100, 4600) };

        internal static int ArmorTarget(int floor) =>
            (int)Math.Ceiling(MonsterGenerator.RampFactor(GuardArmor, floor));

        private static double ArmorFraction(long armor, int floor) =>
            Math.Clamp((double)armor / ArmorTarget(floor), 0, 1);

        internal static long GuardedDamage(int floor, long damage, Character target, Character guard, bool enraged)
        {
            // Keep the first guardian's cover. Over the next 10 floors, transition to
            // the stronger cover for a party that keeps up with both armor targets.
            double depth = Math.Clamp((floor - 25) / 10.0, 0, 1);
            long threshold = Math.Max(1, (long)(target.MaxHP * (15 - 3 * depth) / 100));
            if (damage <= threshold) return damage;
            double defender = ArmorFraction(guard.ArmPow, floor);
            double armor = ArmorFraction(target.ArmPow, floor);
            double initial = defender * (0.50 + 0.40 * armor);
            double full = defender * (0.75 + 0.22 * armor);
            double share = depth == 1 ? full : initial + (full - initial) * depth;
            if (enraged) share *= 2.0 / 3;
            return damage - (long)((damage - threshold) * share);
        }

        internal const int BlastStepPercent = 15;
        internal const int BlastCapPercent = 60;

        // Count scheduled blasts strictly after the deadline. Dispelling enrage clears
        // the god's strength, defense and extra attacks but does not rewind the clock.
        internal static int OvertimeWave(BossCombatContext ctx)
        {
            if (ctx.AoEFrequency <= 0 || ctx.EnrageRound <= 0) return 0;
            return Math.Max(0, ctx.CombatRound / ctx.AoEFrequency - ctx.EnrageRound / ctx.AoEFrequency);
        }

        internal static long BlastDamage(long damage, long maxHP, int wave)
        {
            if (wave <= 1) return damage;
            int percent = Math.Min(BlastCapPercent, (wave - 1) * BlastStepPercent);
            long room = Math.Max(0, maxHP * BlastCapPercent / 100 - damage);
            return damage + Math.Min(maxHP * percent / 100, room);
        }

        internal static void PrepareRoom(int floor, IList<Monster> monsters, List<Character>? teammates)
        {
            int allies = 0;
            if (teammates != null)
            {
                lock (teammates)
                    allies = teammates.Count(t => t != null && !t.IsPet && t.IsAlive && !t.IsDowned && !t.IsWaiting);
            }
            var (health, attack) = RoomFactors(floor, allies);
            // Late boss rooms already add actions and extra boss health. Only apply
            // a fraction of the regular room increase to these packs.
            if (floor >= LateBossFloor && monsters.Any(m => m.IsBoss))
            {
                const double bossPressure = 0.1;
                health = 1 + (health - 1) * bossPressure;
                attack = 1 + (attack - 1) * bossPressure;
            }
            foreach (var m in monsters)
            {
                if (m.RoomFloor != 0) continue;
                m.RoomFloor = floor;
                if (health == 1 && attack == 1) continue;
                // Keep escorts and champions on the normal curve. Only the floor boss
                // has to survive long enough to use its extra actions from round four.
                double hpFactor = m.IsBoss && floor >= LateBossFloor ? health * 1.5 : health;
                m.HP = m.MaxHP = Math.Max(1, (long)Math.Round(m.MaxHP * hpFactor));
                m.Strength = (long)Math.Round(m.Strength * attack);
                m.Punch = (long)Math.Round(m.Punch * attack);
                m.WeapPow = (long)Math.Round(m.WeapPow * attack);
            }
        }
    }
}
