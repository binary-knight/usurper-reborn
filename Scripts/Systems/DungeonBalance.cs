using System;
using System.Collections.Generic;
using System.Linq;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// For room, wandering and event fights, use the floor the party stands on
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
            { (25, 0), (30, 0.6), (37, 5.5), (44, 5.7), (50, 4.5),
              (60, 2.2), (70, 3.5), (82, 10.5) };

        // Solo fights keep more HP so that an undivided XP award takes time to earn.
        // Reduce incoming hits instead. The approach to floor 25 boosts ordinary
        // monsters, while a floor boss skips that boost and needs a separate curve.
        // After floor 23, regular HP rises to keep solo XP per round below a
        // trio across floors 25 to 30. It meets the regular group curve at 37.
        private static readonly (int Floor, double Health)[] SoloHealth =
            { (3, 1), (6, 0.7), (11, 1.3), (23, 1.3), (30, 2.14), (37, 1.935) };
        private static readonly (int Floor, double Health)[] SoloBossHealth =
            { (3, 1), (6, 0.7), (11, 1) };
        private static readonly (int Floor, double Attack)[] SoloAttack =
            { (3, 1), (7, 0.46), (11, 0.52), (13, 0.515), (17, 0.545), (20, 0.505), (24, 0.41),
              (25, 0.55), (26, 0.54), (27, 0.57), (28, 0.58), (30, 0.59), (31, 0.565),
              (32, 0.59), (33, 0.58), (35, 0.665), (36, 0.745), (44, 1.855) };
        private static readonly (int Floor, double Attack)[] SoloBossAttack =
            { (3, 1), (7, 0.46), (11, 0.47), (13, 0.44), (15, 0.465), (16, 0.44), (18, 0.455),
              (21, 0.435), (24, 0.435), (25, 0.46), (26, 0.46), (28, 0.48), (30, 0.485), (31, 0.465),
              (32, 0.485), (33, 0.465), (35, 0.61), (44, 1.855) };

        internal static (double Health, double Attack) RoomFactors(int floor, int allies, bool bossRoom = false)
        {
            double pressure = MonsterGenerator.RampFactor(PartyPressure, floor);
            if (allies <= 0 && floor < 44)
            {
                // The HP reduction peaks on floor 6 and is gone by floor 11.
                double health = MonsterGenerator.RampFactor(bossRoom ? SoloBossHealth : SoloHealth, floor);
                if (floor > 25)
                    health = Math.Max(health, 1 + 0.17 * pressure);
                return (health, MonsterGenerator.RampFactor(bossRoom ? SoloBossAttack : SoloAttack, floor));
            }

            double help = MonsterGenerator.RampFactor(EarlyRelief, floor);
            var (hp, attack) = allies switch
            {
                1 => (0.50, 0.50),
                2 => (0.70, 0.66),
                3 => (0.94, 0.91),
                _ => (1.00, 1.00)
            };
            return (1 - help * (1 - hp) + 0.17 * pressure, 1 - help * (1 - attack) + 0.15 * pressure);
        }

        // A heavier suit increases the share covered up to the rating for the floor.
        // Hold the first target through Maelketh.
        private static readonly (int Floor, double Rating)[] GuardArmor =
            { (25, 350), (32, 1300), (38, 1480), (41, 1820), (46, 1880),
              (50, 2100), (60, 2120), (65, 2330), (75, 2570), (82, 3150), (100, 3590) };

        internal static int ArmorTarget(int floor) =>
            (int)Math.Ceiling(MonsterGenerator.RampFactor(GuardArmor, floor));

        private static double ArmorFraction(long armor, int floor) =>
            Math.Clamp((double)armor / ArmorTarget(floor), 0, 1);

        internal static long GuardedDamage(int floor, long damage, Character target, Character guard, bool enraged)
        {
            // Start with partial protection for lighter armor. Over ten floors,
            // a guard meeting the target can absorb more of a heavy hit, while
            // falling short of the target costs a larger share of that protection.
            double depth = Math.Clamp((floor - 25) / 10.0, 0, 1);
            // Deep monsters deal a larger share of the hit even through full cover.
            double hitPercent = 15 - 8 * depth + 6 * Math.Clamp((floor - 50) / 30.0, 0, 1);
            long threshold = Math.Max(1, (long)(target.MaxHP * hitPercent / 100));
            if (damage <= threshold) return damage;
            double defender = ArmorFraction(guard.ArmPow, floor);
            double armor = ArmorFraction(target.ArmPow, floor);
            double initial = defender * (0.50 + 0.40 * armor);
            double full = defender * (0.85 + 0.15 * armor) * (defender * defender);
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

        internal static void PrepareRoom(int floor, IList<Monster> monsters, List<Character>? teammates, Character? owner = null)
        {
            int allies;
            teammates ??= new List<Character>();
            lock (teammates)
            {
                allies = teammates.Count(t => t != null && !t.IsPet && t.IsAlive && !t.IsDowned && !t.IsWaiting);
                // The militia joins the combat snapshot after the room is sized.
                if (SettlementMilitia.CanJoin(owner, teammates)) allies++;
            }
            bool bossRoom = monsters.Any(m => m.IsBoss);
            var (health, attack) = RoomFactors(floor, allies, bossRoom);
            // Late boss rooms already add actions and extra boss health. Only apply
            // a fraction of the regular room increase to these packs.
            if (floor >= LateBossFloor && bossRoom)
            {
                const double bossPressure = 0.1;
                health = 1 + (health - 1) * bossPressure;
                attack = 1 + (attack - 1) * bossPressure;
            }
            ApplyRoomFactors(floor, monsters, health, attack);
        }

        internal static void ApplyRoomFactors(int floor, IList<Monster> monsters, double health, double attack)
        {
            foreach (var m in monsters)
            {
                if (m.RoomFloor != 0) continue;
                m.RoomFloor = floor;
                // The boss keeps its own HP bonus even at neutral room pressure.
                // Escorts and champions get only the pack adjustment.
                double hpFactor = m.IsBoss && floor >= LateBossFloor ? health * 1.5 : health;
                if (hpFactor == 1 && attack == 1) continue;
                m.HP = m.MaxHP = Math.Max(1, (long)Math.Round(m.MaxHP * hpFactor));
                m.Strength = (long)Math.Round(m.Strength * attack);
                m.Punch = (long)Math.Round(m.Punch * attack);
                m.WeapPow = (long)Math.Round(m.WeapPow * attack);
            }
        }
    }
}
