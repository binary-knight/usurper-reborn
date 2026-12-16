using System;
using System.Collections.Generic;
using System.Linq;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// The Ocean Philosophy System tracks the player's spiritual awakening
    /// to the core truth: "You are not a wave fighting the ocean. You ARE
    /// the ocean, dreaming of being a wave."
    ///
    /// This system is subtle at first, becoming explicit only near the ending.
    /// The player is a fragment of Manwe, sent to experience mortality.
    /// </summary>
    public class OceanPhilosophySystem
    {
        private static OceanPhilosophySystem? _fallbackInstance;
        public static OceanPhilosophySystem Instance
        {
            get
            {
                var ctx = UsurperRemake.Server.SessionContext.Current;
                if (ctx != null) return ctx.Ocean;
                return _fallbackInstance ??= new OceanPhilosophySystem();
            }
        }

        /// <summary>
        /// Awakening Level (0-7): How close the player is to understanding the truth
        /// </summary>
        public int AwakeningLevel { get; private set; } = 0;

        // v1.1.12: the points model. A moment is worth 3, a Wave Fragment 2, each distinct insight 1.
        // Stage N needs StageThresholds[N] points. Expected pacing:
        //   1 (4):  levels 1-10. The first companion (3) plus one early insight (the wave_self room
        //           feature, the mirror dream, a catacomb discovery), or sparing a beaten foe.
        //   2 (12): about level 20-30. A few more moments (a spared foe, a lore song, a companion's
        //           death), the first fragments and a handful of dreams, discoveries and visions.
        //           dream_ocean_first and the Magic Shop's sixth tier open here.
        //   3 (22): the mid game, the first Old Gods and their fragments.
        //   4 (34), 5 (48), 6 (62): the later Old Gods, the seals, the deep visions and dreams.
        //   7: the stage 6 points plus TrueIdentityRevealed or AllSealsCollected.
        //      TrueIdentityRevealed alone still grants 7 at once.
        // The level never falls: a save restores at least the level it was saved with.
        public const int PointsPerMoment = 3;
        public const int PointsPerFragment = 2;
        public const int PointsPerInsight = 1;
        public static readonly int[] StageThresholds = { 0, 4, 12, 22, 34, 48, 62 };
        public const int MaxStage = 7;

        /// <summary>v1.1.12: the distinct insights gained, by source id. Saved.</summary>
        public HashSet<string> InsightIds { get; private set; } = new();

        /// <summary>v1.1.12: the highest stage risen to and not yet announced (0 = none).</summary>
        public int PendingAnnouncementStage { get; private set; }
        /// <summary>v1.1.12: the stage the pending rise started from.</summary>
        public int PendingAnnouncementFromStage { get; private set; }

        // v1.1.12: set while a save is replayed, so a restore never queues an announcement
        private bool _restoring;

        /// <summary>v1.1.12: the awakening points from moments, fragments and insights.</summary>
        public int Points =>
            ExperiencedMoments.Count * PointsPerMoment
            + CollectedFragments.Count * PointsPerFragment
            + InsightIds.Count * PointsPerInsight;

        /// <summary>v1.1.12: the points the next stage needs, or -1 at the last stage.</summary>
        public int PointsForNextStage =>
            AwakeningLevel + 1 < StageThresholds.Length ? StageThresholds[AwakeningLevel + 1]
            : AwakeningLevel < MaxStage ? StageThresholds[StageThresholds.Length - 1]
            : -1;

        public CompanionId? FirstRecruit { get; private set; }
        public CompanionId? FirstLoss { get; private set; }

        /// <summary>
        /// Wave Fragments: Cryptic lore pieces found throughout the game
        /// </summary>
        public HashSet<WaveFragment> CollectedFragments { get; private set; } = new();

        /// <summary>
        /// Ocean Insights: Major revelations triggered by key events
        /// </summary>
        public List<OceanInsight> Insights { get; private set; } = new();

        // At most one entry for each of the fifteen moments. Keep the save's order
        // explicitly so the journal can tell a loss before a recruitment from one after it.
        private readonly List<AwakeningMoment> experiencedMoments = new();
        public IReadOnlyList<AwakeningMoment> ExperiencedMoments => experiencedMoments;

        /// <summary>
        /// The ambient wisdom phrases that NPCs might say based on awakening level.
        /// v1.2.5: three per level (0 to 7), under ocean.wisdom.{level}.{n} in the reader's language.
        /// </summary>
        internal const int WisdomPhrasesPerLevel = 3;

        internal static string WisdomKey(int level, int n) => $"ocean.wisdom.{level}.{n}";

        /// <summary>
        /// Wave Fragment lore texts - these reveal the philosophy piece by piece
        /// </summary>
        public static readonly Dictionary<WaveFragment, WaveFragmentData> FragmentData = new()
        {
            [WaveFragment.Origin] = new WaveFragmentData(WaveFragment.Origin, 1),
            [WaveFragment.FirstSeparation] = new WaveFragmentData(WaveFragment.FirstSeparation, 2),
            [WaveFragment.TheForgetting] = new WaveFragmentData(WaveFragment.TheForgetting, 3),
            [WaveFragment.ManwesChoice] = new WaveFragmentData(WaveFragment.ManwesChoice, 4),
            [WaveFragment.TheSevenDrops] = new WaveFragmentData(WaveFragment.TheSevenDrops, 4),
            [WaveFragment.TheCorruption] = new WaveFragmentData(WaveFragment.TheCorruption, 5),
            [WaveFragment.TheCycle] = new WaveFragmentData(WaveFragment.TheCycle, 6),
            [WaveFragment.TheReturn] = new WaveFragmentData(WaveFragment.TheReturn, 6),
            [WaveFragment.TheTruth] = new WaveFragmentData(WaveFragment.TheTruth, 7),
            [WaveFragment.TheChoice] = new WaveFragmentData(WaveFragment.TheChoice, 7)
        };

        public OceanPhilosophySystem()
        {
            _fallbackInstance = this;
        }

        /// <summary>
        /// Collect a wave fragment lore piece
        /// </summary>
        public void CollectFragment(WaveFragment fragment)
        {
            if (CollectedFragments.Add(fragment))
            {
                var data = FragmentData[fragment];
                // GD.Print($"[Ocean] Collected fragment: {data.Title}");

                // Fragments contribute to awakening
                CheckAwakeningProgress();
            }
        }

        /// <summary>
        /// Record that the player experienced a key awakening moment
        /// </summary>
        public void ExperienceMoment(AwakeningMoment moment, CompanionId? companion = null)
        {
            if (!experiencedMoments.Contains(moment))
            {
                experiencedMoments.Add(moment);
                // Recruits and losses after the first must not rename an earlier memory.
                if (moment == AwakeningMoment.SacrificedForAnother) FirstRecruit = companion;
                if (moment == AwakeningMoment.FirstCompanionDeath) FirstLoss = companion;

                // Add insight based on moment
                var insight = CreateInsightForMoment(moment);
                if (insight != null)
                {
                    Insights.Add(insight);
                }

                CheckAwakeningProgress();
            }
        }

        /// <summary>
        /// v1.1.12: gain an insight. Each distinct source id counts once toward the awakening.
        /// Used for dreams, visions, discoveries, room features, riddles, songs and choices.
        /// </summary>
        public void GainInsight(string insightId) => RecordInsight(insightId, GameEngine.Instance?.CurrentPlayer);

        internal enum InsightResult { Gained, Familiar, Blocked }

        // The narration and the group notice must agree with the saved set of distinct sources.
        internal InsightResult RecordInsight(string insightId, Character? player)
        {
            if (string.IsNullOrEmpty(insightId) || player?.MurderWeight > GameConfig.MurderWeightAwakeningBlock)
                return InsightResult.Blocked;

            if (!InsightIds.Add(insightId))
                return InsightResult.Familiar;

            CheckAwakeningProgress();
            return InsightResult.Gained;
        }

        /// <summary>
        /// Check if player qualifies for higher awakening level
        /// </summary>
        private void CheckAwakeningProgress()
        {
            int newLevel = CalculateAwakeningLevel();
            if (newLevel > AwakeningLevel)
            {
                int oldLevel = AwakeningLevel;
                AwakeningLevel = newLevel;
                StampPlayer();
                OnStageRose(oldLevel, newLevel);
            }
        }

        // v1.1.12: the session's player carries their stage, so it counts in another session's party too
        private void StampPlayer() => AwakeningBonus.Stamp(GameEngine.Instance?.CurrentPlayer, AwakeningLevel);

        /// <summary>
        /// v1.1.12: a stage rise queues its announcement for the next safe point, which also
        /// recalculates the player's stats (never mid-fight). A restore queues nothing: the stages
        /// were announced when they happened.
        /// </summary>
        private void OnStageRose(int oldLevel, int newLevel)
        {
            if (_restoring) return;
            if (PendingAnnouncementStage == 0) PendingAnnouncementFromStage = oldLevel;
            PendingAnnouncementStage = Math.Max(PendingAnnouncementStage, newLevel);
        }

        /// <summary>
        /// v1.1.12: take the pending announcement, once. Returns (from, to) or null.
        /// </summary>
        public (int From, int To)? TakePendingAnnouncement()
        {
            if (PendingAnnouncementStage == 0) return null;
            var result = (PendingAnnouncementFromStage, PendingAnnouncementStage);
            PendingAnnouncementStage = 0;
            PendingAnnouncementFromStage = 0;
            return result;
        }

        /// <summary>
        /// v1.1.12: the stage the points and moments reach. Stages 1-6 by points; stage 7 needs the
        /// stage 6 points and AllSealsCollected, or TrueIdentityRevealed alone.
        /// </summary>
        private int CalculateAwakeningLevel() => StageFor(experiencedMoments, CollectedFragments.Count, InsightIds.Count);

        /// <summary>v1.1.12: the points function, without the session's state: the stage the distinct moments,
        /// the fragment count and the distinct insight count reach (also a loaded save, AwakeningBonus.StageFromSave).</summary>
        public static int StageFor(ICollection<AwakeningMoment> moments, int fragments, int insights)
        {
            if (moments.Contains(AwakeningMoment.TrueIdentityRevealed)) return MaxStage;

            int points = moments.Count * PointsPerMoment + fragments * PointsPerFragment + insights * PointsPerInsight;
            int level = 0;
            for (int stage = 1; stage < StageThresholds.Length; stage++)
                if (points >= StageThresholds[stage]) level = stage;

            if (level == StageThresholds.Length - 1 && moments.Contains(AwakeningMoment.AllSealsCollected))
                level = MaxStage;

            return level;
        }

        /// <summary>
        /// v1.1.12: replay a save. Nothing is announced, and the level is at least the saved level.
        /// </summary>
        public void RestoreFromSave(IEnumerable<WaveFragment> fragments, IEnumerable<AwakeningMoment> moments,
            IEnumerable<string>? insightIds, int savedLevel, CompanionId? firstRecruit = null, CompanionId? firstLoss = null)
        {
            _restoring = true;
            try
            {
                foreach (var f in fragments) CollectFragment(f);
                foreach (var m in moments)
                    ExperienceMoment(m, m switch
                    {
                        AwakeningMoment.SacrificedForAnother => firstRecruit,
                        AwakeningMoment.FirstCompanionDeath => firstLoss,
                        _ => null
                    });
                if (insightIds != null)
                    foreach (var id in insightIds)
                        if (!string.IsNullOrEmpty(id) && InsightIds.Add(id)) CheckAwakeningProgress();
                int floor = Math.Clamp(savedLevel, 0, MaxStage);
                if (floor > AwakeningLevel) AwakeningLevel = floor;
                StampPlayer();
            }
            finally { _restoring = false; }
        }

        /// <summary>
        /// Create an insight for an awakening moment
        /// </summary>
        private OceanInsight? CreateInsightForMoment(AwakeningMoment moment)
        {
            return moment switch
            {
                AwakeningMoment.FirstCompanionDeath => new OceanInsight(
                    "The Wave Breaks",
                    "Watching them fall, you feel something crack inside. " +
                    "Not just grief - recognition. You have felt this before. " +
                    "Many times. An echo of ancient sorrow...",
                    2
                ),
                // v1.1.12: recorded when a companion joins you; the enum name stays for old saves
                AwakeningMoment.SacrificedForAnother => new OceanInsight(
                    "Water Joins Water",
                    "Another chose to walk your road. " +
                    "For a moment, there was no 'you' and 'them' - two currents in one stream. " +
                    "Is this what the Ocean feels?",
                    3
                ),
                AwakeningMoment.SparedAnEnemy => new OceanInsight(
                    "The Wave Recognizes Itself",
                    "Looking into their eyes, you saw... yourself. " +
                    "Not a metaphor. A literal recognition. " +
                    "We are made of the same water.",
                    3
                ),
                AwakeningMoment.MetManwe => new OceanInsight(
                    "The Dreamer Dreams the Dream",
                    "His eyes held exhaustion older than the world. " +
                    "And something else - recognition. He knew you. " +
                    "Or rather... he knew what you are.",
                    5
                ),
                AwakeningMoment.AllSealsCollected => new OceanInsight(
                    "The Story Completes",
                    "Seven seals, seven truths. Together they form a mirror. " +
                    "In it, you see not your face - but the face of the Ocean. " +
                    "You have always known. You chose to forget.",
                    6
                ),
                AwakeningMoment.MemoriesRecovered => new OceanInsight(
                    "The Veil Thins",
                    "They come flooding back - not memories of a life, " +
                    "but memories of being the source of all lives. " +
                    "You remember creating worlds. You remember being alone.",
                    6
                ),
                AwakeningMoment.TrueIdentityRevealed => new OceanInsight(
                    "I AM",
                    "The wave remembers it is water. " +
                    "You are not a fragment of Manwe. " +
                    "You ARE Manwe. You ARE the Ocean. " +
                    "You are everything that has ever loved.",
                    7
                ),
                AwakeningMoment.LetGoOfPower => new OceanInsight(
                    "Open Hands",
                    "Power flows through open hands, not clenched fists. " +
                    "In releasing your grip, you felt the current of something " +
                    "far greater than any throne or weapon could contain.",
                    3
                ),
                AwakeningMoment.AcceptedDeath => new OceanInsight(
                    "The Still Water",
                    "You looked into the void and did not flinch. " +
                    "Death is not the opposite of life -- it is the shore " +
                    "where every wave finally rests.",
                    4
                ),
                AwakeningMoment.CompanionSacrifice => new OceanInsight(
                    "The Gift of Depth",
                    "They gave everything so you could continue. " +
                    "In their sacrifice, the boundary between self and other " +
                    "dissolved entirely. Love is not a transaction -- it is water " +
                    "pouring itself into water.",
                    4
                ),
                AwakeningMoment.ForgaveBetrayerMercy => new OceanInsight(
                    "The River Forgives the Stone",
                    "To forgive is to remember that the one who hurt you " +
                    "is also hurting. Every wave crashes against every other wave, " +
                    "but beneath the surface, they are the same water.",
                    3
                ),
                AwakeningMoment.AcceptedGrief => new OceanInsight(
                    "The Tide Returns",
                    "Grief is not a wound to heal -- it is the ocean mourning " +
                    "a wave that has returned home. You carried the weight " +
                    "until it became wisdom.",
                    4
                ),
                AwakeningMoment.RejectedParadise => new OceanInsight(
                    "The Dreamer Stays Awake",
                    "You were offered a perfect dream, and chose the imperfect truth. " +
                    "The ocean does not hide from its storms. " +
                    "Only in accepting all of it does the water become whole.",
                    5
                ),
                AwakeningMoment.AbsorbedDarkness => new OceanInsight(
                    "The Deep Accepts All",
                    "You took the world's shadow into yourself. " +
                    "The ocean does not reject its deepest trenches. " +
                    "Light and dark are both water, seen from different angles.",
                    5
                ),
                AwakeningMoment.HeardOldGodLoreSong => new OceanInsight(
                    "The Song Beneath",
                    "The melody carried truths older than words. " +
                    "For a moment, you heard the sound the ocean makes " +
                    "when it remembers what it lost.",
                    2
                ),
                _ => null
            };
        }

        /// <summary>
        /// Get a random ambient wisdom phrase for the current awakening level
        /// </summary>
        public string GetAmbientWisdom()
        {
            if (AwakeningLevel >= 0 && AwakeningLevel <= MaxStage)
            {
                return Loc.Get(WisdomKey(AwakeningLevel, Random.Shared.Next(WisdomPhrasesPerLevel)));
            }
            return "";
        }

        /// <summary>
        /// Get wisdom for a specific NPC interaction based on their perception
        /// </summary>
        public string GetNPCWisdom(bool isWise = false, bool isOldGod = false)
        {
            // Wise NPCs can perceive one level higher
            int effectiveLevel = isWise ? Math.Min(7, AwakeningLevel + 1) : AwakeningLevel;

            // Old Gods always perceive the truth
            if (isOldGod && AwakeningLevel >= 4)
            {
                effectiveLevel = Math.Max(effectiveLevel, 5);
            }

            if (effectiveLevel >= 0 && effectiveLevel <= MaxStage)
            {
                return Loc.Get(WisdomKey(effectiveLevel, Random.Shared.Next(WisdomPhrasesPerLevel)));
            }
            return "";
        }

        /// <summary>
        /// Check if player is ready for the True Ending
        /// </summary>
        public bool IsReadyForTrueEnding()
        {
            return AwakeningLevel >= 7 &&
                   ExperiencedMoments.Contains(AwakeningMoment.FirstCompanionDeath) &&
                   CollectedFragments.Count >= 8;
        }

        /// <summary>
        /// Serialize state for saving
        /// </summary>
        public OceanPhilosophyData Serialize()
        {
            return new OceanPhilosophyData
            {
                AwakeningLevel = AwakeningLevel,
                CollectedFragments = CollectedFragments.ToList(),
                ExperiencedMoments = ExperiencedMoments.ToList(),
                FirstRecruit = FirstRecruit,
                FirstLoss = FirstLoss,
                Insights = Insights.ToList()
            };
        }

        /// <summary>
        /// Restore state from save data
        /// </summary>
        public void Deserialize(OceanPhilosophyData data)
        {
            if (data == null) return;

            AwakeningLevel = data.AwakeningLevel;
            CollectedFragments = new HashSet<WaveFragment>(data.CollectedFragments);
            experiencedMoments.Clear();
            foreach (var moment in data.ExperiencedMoments)
                if (!experiencedMoments.Contains(moment)) experiencedMoments.Add(moment);
            FirstRecruit = data.FirstRecruit;
            FirstLoss = data.FirstLoss;
            Insights = data.Insights?.ToList() ?? new List<OceanInsight>();
            StampPlayer();
        }

        /// <summary>
        /// Reset all state for a new game
        /// </summary>
        public void Reset()
        {
            AwakeningLevel = 0;
            CollectedFragments = new HashSet<WaveFragment>();
            experiencedMoments.Clear();
            FirstRecruit = null;
            FirstLoss = null;
            Insights = new List<OceanInsight>();
            InsightIds = new HashSet<string>();
            PendingAnnouncementStage = 0;
            PendingAnnouncementFromStage = 0;
            StampPlayer();
        }
    }

    #region Enums and Data Classes

    /// <summary>
    /// Wave Fragments - collectible lore pieces that reveal the philosophy
    /// </summary>
    public enum WaveFragment
    {
        Origin,             // The beginning - the undivided Ocean
        FirstSeparation,    // The Ocean dreams of waves
        TheForgetting,      // Waves must forget to feel separate
        ManwesChoice,       // The first and greatest wave
        TheSevenDrops,      // The Old Gods as fragments
        TheCorruption,      // How separation becomes pain
        TheCycle,           // Why Manwe sends fragments of himself
        TheReturn,          // Death is returning home
        TheTruth,           // The final understanding
        TheChoice           // The dreamer can choose
    }

    /// <summary>
    /// Key moments that trigger awakening
    /// </summary>
    public enum AwakeningMoment
    {
        FirstCompanionDeath,    // Losing someone you cared about
        SacrificedForAnother,   // v1.1.12: a companion joined you (name kept for old saves)
        SparedAnEnemy,          // Showing mercy when you could destroy
        MetManwe,               // Encountering the Creator
        AllSealsCollected,      // Understanding the full history
        MemoriesRecovered,      // The amnesia lifts
        TrueIdentityRevealed,   // The final revelation
        LetGoOfPower,           // Choosing not to consume gods
        AcceptedDeath,          // Facing mortality without fear
        CompanionSacrifice,     // A companion sacrifices themselves for you
        ForgaveBetrayerMercy,   // Chose to forgive someone who betrayed you
        AcceptedGrief,          // Completed the grief cycle with wisdom
        RejectedParadise,       // Refused to create a false utopia
        AbsorbedDarkness,       // Took on the world's darkness to save it
        HeardOldGodLoreSong     // Heard a lore song about an Old God at the Music Shop
    }

    /// <summary>
    /// Data for a wave fragment lore piece
    /// </summary>
    public class WaveFragmentData
    {
        /// <summary>v1.2.5: the stored id; the title and text are looked up by it in the reader's language.</summary>
        public WaveFragment Fragment { get; }
        public string Title => AwakeningScreens.FragmentTitle(Fragment);
        public string Text => AwakeningScreens.FragmentText(Fragment);
        public int RequiredAwakening { get; }

        public WaveFragmentData(WaveFragment fragment, int requiredAwakening)
        {
            Fragment = fragment;
            RequiredAwakening = requiredAwakening;
        }
    }

    /// <summary>
    /// An insight gained from experiencing a key moment
    /// </summary>
    public class OceanInsight
    {
        public string Title { get; set; } = "";
        public string Text { get; set; } = "";
        public int AwakeningContribution { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;

        public OceanInsight() { }

        public OceanInsight(string title, string text, int contribution)
        {
            Title = title;
            Text = text;
            AwakeningContribution = contribution;
            Timestamp = DateTime.Now;
        }
    }

    /// <summary>
    /// Serializable data for save/load
    /// </summary>
    public class OceanPhilosophyData
    {
        public int AwakeningLevel { get; set; }
        public List<WaveFragment> CollectedFragments { get; set; } = new();
        public CompanionId? FirstRecruit { get; set; }
        public CompanionId? FirstLoss { get; set; }
        public List<AwakeningMoment> ExperiencedMoments { get; set; } = new();
        public List<OceanInsight> Insights { get; set; } = new();
    }

    #endregion
}
