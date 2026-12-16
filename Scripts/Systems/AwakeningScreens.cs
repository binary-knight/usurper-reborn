using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake.UI;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// v1.1.12: the AWAKENING screen shown when the stage rises. The rise is queued on the session's
    /// OceanPhilosophySystem and shown at the next safe point, the top of a location's loop, so never
    /// mid-fight or mid-dialogue; a fight returns to that loop when it ends.
    /// </summary>
    public static class AwakeningScreens
    {
        /// <summary>The stage name, the same labels as the status screen.</summary>
        public static string StageName(int stage) => stage switch
        {
            1 => Loc.Get("base.awakening_stirring"),
            2 => Loc.Get("base.awakening_aware"),
            3 => Loc.Get("base.awakening_seeking"),
            4 => Loc.Get("base.awakening_illuminated"),
            5 => Loc.Get("base.awakening_transcendent"),
            6 => Loc.Get("base.awakening_enlightened"),
            7 => Loc.Get("base.awakening_awakened"),
            _ => Loc.Get("base.awakening_dormant")
        };

        public const int LoreLinesPerStage = 4;

        public static string FragmentTitle(WaveFragment f) => Loc.Get($"ocean.fragment.{f}.title");
        public static string FragmentText(WaveFragment f) => Loc.Get($"ocean.fragment.{f}.text");
        public static string MomentLabel(AwakeningMoment m) => Loc.Get($"ocean.moment.{m}");

        /// <summary>
        /// v1.1.12: the Ocean Journal section of [P] Progress: the stage and its name, the points toward
        /// the next stage, the fragments found, the moments lived and the active boons.
        /// </summary>
        public static void WriteJournalSummary(TerminalEmulator term)
        {
            var ocean = OceanPhilosophySystem.Instance;
            int stage = ocean.AwakeningLevel;
            term.SetColor("bright_cyan");
            term.WriteLine($"  {Loc.Get("ocean.journal_stage", stage, OceanPhilosophySystem.MaxStage, StageName(stage))}");
            term.SetColor("white");
            if (stage >= OceanPhilosophySystem.MaxStage)
                term.WriteLine($"  {Loc.Get("ocean.journal_awake")}");
            else if (stage == OceanPhilosophySystem.MaxStage - 1 && ocean.Points >= ocean.PointsForNextStage)
                term.WriteLine($"  {Loc.Get("ocean.journal_points_last", ocean.Points)}");
            else
                term.WriteLine($"  {Loc.Get("ocean.journal_points", ocean.Points, ocean.PointsForNextStage)}");
            term.SetColor("gray");
            term.WriteLine($"  {Loc.Get("ocean.journal_fragments", ocean.CollectedFragments.Count, OceanPhilosophySystem.FragmentData.Count)}");
            term.WriteLine($"  {Loc.Get("ocean.journal_moments", ocean.ExperiencedMoments.Count)}");

            var boons = AwakeningBonus.ActiveAt(stage);
            if (boons.Count > 0)
            {
                term.SetColor("bright_green");
                term.WriteLine($"  {Loc.Get("ocean.journal_boons", string.Join(", ", boons))}");
            }
            term.SetColor("yellow");
            term.WriteLine($"  {Loc.Get("ocean.journal_open_key")}");
            term.SetColor("white");
        }

        /// <summary>v1.1.12: the Journal's pages: each fragment found with its lore, then the moments lived.</summary>
        public static async Task ShowJournal(TerminalEmulator term)
        {
            var ocean = OceanPhilosophySystem.Instance;
            term.ClearScreen();
            term.WriteLine("");
            UIHelper.WriteBoxHeader(term, Loc.Get("ocean.journal_header"), "bright_cyan", 64);
            term.WriteLine("");

            term.WriteLine($"  {Loc.Get("ocean.journal_fragments", ocean.CollectedFragments.Count, OceanPhilosophySystem.FragmentData.Count)}", "bright_cyan");
            term.WriteLine("");
            var chapters = OceanPhilosophySystem.FragmentData.Keys.OrderBy(f => (int)f).ToArray();
            void ReadChapter(int number, bool rereading = false)
            {
                var fragment = chapters[number - 1];
                if (!ocean.CollectedFragments.Contains(fragment))
                {
                    term.WriteLine($"  [{number}] ...", "dark_gray");
                    return;
                }
                term.WriteLine($"  [{number}] {FragmentTitle(fragment)}", "bright_white");
                foreach (var line in UIHelper.WordWrap(FragmentText(fragment), 72))
                    term.WriteLine($"    {line}", "cyan");
                if (rereading && fragment == WaveFragment.TheForgetting &&
                    StoryProgressionSystem.Instance?.HasStoryFlag(DiscoverySystem.OverseersLedger) == true)
                {
                    UIHelper.WriteRow(term, "    " + Loc.Get("discovery.sew_overseers_ledger.intro.0"), "gray");
                    UIHelper.WriteRow(term, "    " + Loc.Get("ocean.journal_uphill"), "bright_cyan");
                }
                term.WriteLine("");
            }
            for (int number = 1; number <= chapters.Length; number++) ReadChapter(number);
            int hidden = OceanPhilosophySystem.FragmentData.Count - ocean.CollectedFragments.Count;
            if (hidden > 0)
            {
                term.WriteLine($"  {Loc.Get("ocean.journal_hidden", hidden)}", "dark_gray");
                term.WriteLine("");
            }

            term.WriteLine($"  {Loc.Get("ocean.journal_moments", ocean.ExperiencedMoments.Count)}", "bright_magenta");
            AwakeningMoment? previous = null;
            foreach (var moment in ocean.ExperiencedMoments)
            {
                if (previous == AwakeningMoment.SacrificedForAnother && moment == AwakeningMoment.FirstCompanionDeath)
                    term.WriteLine("");
                previous = moment;
                string label = MomentLabel(moment);
                if (moment == AwakeningMoment.SacrificedForAnother && ocean.FirstRecruit is CompanionId joined
                    && CompanionSystem.Instance.GetCompanion(joined) is Companion recruit)
                    label = Loc.Get("ocean.journal_joined", recruit.Name);
                if (moment == AwakeningMoment.FirstCompanionDeath && ocean.FirstLoss is CompanionId lost
                    && CompanionSystem.Instance.GetCompanion(lost) is Companion fallen)
                    label = Loc.Get("ocean.journal_lost", fallen.Name);
                foreach (var row in UIHelper.WordWrap(label, 73))
                    term.WriteLine($"    - {row}", "magenta");
            }
            if (ocean.ExperiencedMoments.Count == 0)
                term.WriteLine($"    {Loc.Get("ocean.journal_no_moments")}", "dark_gray");
            term.WriteLine("");

            if (ocean.CollectedFragments.Count == 0)
            {
                await term.PressAnyKey();
                return;
            }
            while (int.TryParse(await term.GetInput(Loc.Get("ocean.journal_read_again")), out int page)
                && page >= 1 && page <= chapters.Length)
                ReadChapter(page, rereading: true);
        }

        /// <summary>Show the pending announcement, once. Returns false when nothing was pending.</summary>
        public static async Task<bool> ShowPending(TerminalEmulator term, Character? player)
        {
            var pending = OceanPhilosophySystem.Instance?.TakePendingAnnouncement();
            if (pending == null || term == null) return false;
            var (from, to) = pending.Value;
            player?.RecalculateStats(); // v1.1.12: the new Wisdom, max HP and max mana, at a safe point

            term.ClearScreen();
            term.WriteLine("");
            UIHelper.WriteBoxHeader(term, Loc.Get("ocean.awakening_header"), "bright_cyan", 64);
            term.WriteLine("");
            term.WriteLine($"  {Loc.Get("ocean.awakening_stage", to, OceanPhilosophySystem.MaxStage, StageName(to))}", "bright_white");
            term.WriteLine("");

            for (int i = 1; i <= LoreLinesPerStage; i++)
                term.WriteLine($"  {Loc.Get($"ocean.stage.{to}.lore.{i}")}", "cyan");
            term.WriteLine("");

            for (int stage = Math.Max(1, from + 1); stage <= to; stage++)
            {
                term.WriteLine($"  {Loc.Get("ocean.awakening_gained", AwakeningBonus.GainedAt(stage))}", "bright_green");
                term.WriteLine($"  {Loc.Get("ocean.awakening_opens", Loc.Get($"ocean.stage.{stage}.opens"))}", "yellow");
            }
            term.WriteLine("");

            await term.PressAnyKey();

            if (player != null)
            {
                // 1.3.10: a districts player below the full menu tier is told from which level Progress opens
                string awakeningHint = MainStreetLocation.AwakeningTextKey("hint.awakening.msg", player);
                if (awakeningHint.EndsWith(".early")) HintSystem.Instance.TryShowHintWithMessage(HintSystem.HINT_AWAKENING, awakeningHint, term, player.HintsShown);
                else HintSystem.Instance.TryShowHint(HintSystem.HINT_AWAKENING, term, player);
            }
            return true;
        }
    }
}
