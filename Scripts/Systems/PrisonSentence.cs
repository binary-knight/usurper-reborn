using System;
using System.Collections.Generic;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// 1.3.18: a player's prison sentence online runs down with the world's days (the 7 PM Eastern boundaries of
    /// DailySystemManager.WorldDayAt), played or not. The save keeps the days and the time they were last right
    /// (PrisonCountedAt); the days left now are worked out from the two, so nothing writes into the save of a player
    /// who is away. The login, the daily reset and every reader of another player's save use this one rule.
    /// Single-player days are game days and are counted by the daily reset alone.
    /// </summary>
    public static class PrisonSentence
    {
        /// <summary>
        /// The days left at nowUtc of a sentence that had savedDays left at countedAt. An unknown countedAt leaves the
        /// days as saved, and a clock that went backwards counts no day.
        /// </summary>
        public static int DaysLeft(int savedDays, DateTime countedAt, DateTime nowUtc) =>
            savedDays <= 0 ? 0 : Math.Max(0, savedDays - DaysSince(countedAt, nowUtc));

        /// <summary>The days left of the sentence in another player's save; names are what the court may know them by.</summary>
        public static int DaysLeft(PlayerData save, DateTime nowUtc, params string?[] names) =>
            save.DaysInPrison <= 0 ? 0 : DaysLeft(save.DaysInPrison, CountedAt(save, names), nowUtc);

        /// <summary>
        /// When the saved days were last right. A save from before 1.3.18 has no such time: it is then the later of the
        /// player's last daily reset and the date the court's record has for the jailing (a ruler can jail a player who
        /// is away). default when neither is known.
        /// </summary>
        public static DateTime CountedAt(PlayerData save, params string?[] names)
        {
            if (save.PrisonCountedAt != default) return Utc(save.PrisonCountedAt);
            var counted = save.LastDailyResetBoundary == default ? default : Utc(save.LastDailyResetBoundary);
            var records = CastleLocation.GetCurrentKing()?.Prisoners;
            if (records == null) return counted;
            foreach (var record in new List<PrisonRecord>(records.Values))
            {
                if (!IsFor(record.CharacterName, save, names) || record.ImprisonmentDate == default) continue;
                var jailed = Utc(record.ImprisonmentDate);
                if (jailed > counted) counted = jailed;
            }
            return counted;
        }

        /// <summary>
        /// Takes the world days since the sentence was last counted off an online player's sentence and returns how many
        /// were served. A second call on the same world day takes none. With no known time, one day is served.
        /// </summary>
        public static int Serve(Character player, DateTime nowUtc)
        {
            if (player.DaysInPrison <= 0) return 0;
            int days = player.PrisonCountedAt == default ? 1 : DaysSince(player.PrisonCountedAt, nowUtc);
            if (days <= 0) return 0;
            int served = Math.Min(days, player.DaysInPrison);
            player.DaysInPrison = (byte)(player.DaysInPrison - served);
            player.PrisonCountedAt = nowUtc;
            return served;
        }

        private static int DaysSince(DateTime countedAt, DateTime nowUtc) =>
            countedAt == default ? 0 : Math.Max(0, DailySystemManager.WorldDayAt(nowUtc) - DailySystemManager.WorldDayAt(Utc(countedAt)));

        // the court's dates are local times, and WorldDayAt reads whatever it is given as UTC
        private static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);

        private static bool IsFor(string recorded, PlayerData save, string?[] names)
        {
            bool Same(string? name) => !string.IsNullOrEmpty(name) && string.Equals(recorded, name, StringComparison.OrdinalIgnoreCase);
            return Same(save.Name2) || Same(save.Name1) || Array.Exists(names, Same);
        }
    }
}
