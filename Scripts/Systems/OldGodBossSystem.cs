using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UsurperRemake.Utils;
using UsurperRemake.Data;
using UsurperRemake.UI;
using UsurperRemake.BBS;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Old God Boss System - Handles epic multi-phase boss encounters with the Old Gods
    /// Each boss has unique mechanics, dialogue, and can potentially be saved or allied with
    /// </summary>
    public class OldGodBossSystem
    {
        private static OldGodBossSystem? instance;
        public static OldGodBossSystem Instance => instance ??= new OldGodBossSystem();

        private Dictionary<OldGodType, OldGodBossData> bossData = new();
        private OldGodBossData? currentBoss;
        private bool bossDefeated;

        // Dungeon teammates passed from DungeonLocation for boss fights
        private List<Character>? dungeonTeammates;

        // Combat modifiers based on dialogue choices
        private CombatModifiers activeCombatModifiers = new();

        // Prevents concurrent boss encounters from corrupting shared state in MUD mode
        private readonly SemaphoreSlim _bossEncounterLock = new(1, 1);

        // 1.3.4: test seams on RunBossCombat, inert in a normal run (both stay null outside the tests).
        // The first runs after the dialogue has set the modifiers; the second sees the god and its
        // context as the fight is about to receive them. The build tests record and check through them.
        internal static Action<OldGodBossSystem>? DialogueSeamForTests { get; set; }
        internal static Action<Monster, BossCombatContext>? FightSeamForTests { get; set; }

        /// <summary>
        /// Combat modifiers applied based on dialogue choices before boss fight
        /// </summary>
        private class CombatModifiers
        {
            // Player bonuses
            public double DamageMultiplier { get; set; } = 1.0;
            public double DefenseMultiplier { get; set; } = 1.0;
            public int BonusDamage { get; set; } = 0;
            public int BonusDefense { get; set; } = 0;
            public double CriticalChance { get; set; } = 0.05; // 5% base
            public double CriticalMultiplier { get; set; } = 1.5;
            public bool HasRageBoost { get; set; } = false; // Extra attacks
            public bool HasInsight { get; set; } = false; // See boss patterns

            // Boss penalties/bonuses
            public double BossDamageMultiplier { get; set; } = 1.0;
            public double BossDefenseMultiplier { get; set; } = 1.0;
            public bool BossConfused { get; set; } = false; // May miss attacks
            public bool BossWeakened { get; set; } = false; // Reduced stats

            // Special effects
            public string ApproachType { get; set; } = "neutral"; // aggressive, diplomatic, cunning, humble
            public string? SpecialEffect { get; set; } = null;

            public void Reset()
            {
                DamageMultiplier = 1.0;
                DefenseMultiplier = 1.0;
                BonusDamage = 0;
                BonusDefense = 0;
                CriticalChance = 0.05;
                CriticalMultiplier = 1.5;
                HasRageBoost = false;
                HasInsight = false;
                BossDamageMultiplier = 1.0;
                BossDefenseMultiplier = 1.0;
                BossConfused = false;
                BossWeakened = false;
                ApproachType = "neutral";
                SpecialEffect = null;
            }

            /// <summary>1.3.4: these modifiers as a value, for BuildBossFight.</summary>
            public BossDialogue ToDialogue() => new BossDialogue
            {
                DamageMultiplier = DamageMultiplier,
                DefenseMultiplier = DefenseMultiplier,
                BonusDamage = BonusDamage,
                BonusDefense = BonusDefense,
                CriticalChance = CriticalChance,
                CriticalMultiplier = CriticalMultiplier,
                HasRageBoost = HasRageBoost,
                HasInsight = HasInsight,
                BossDamageMultiplier = BossDamageMultiplier,
                BossDefenseMultiplier = BossDefenseMultiplier,
                BossConfused = BossConfused,
                BossWeakened = BossWeakened,
                ApproachType = ApproachType,
                SpecialEffect = SpecialEffect,
            };
        }

        /// <summary>
        /// Check if the current boss was defeated
        /// </summary>
        public bool IsBossDefeated => bossDefeated;

        public event Action<OldGodType>? OnBossDefeated;
        public event Action<OldGodType>? OnBossSaved;

        public OldGodBossSystem()
        {
            LoadBossData();
        }

        /// <summary>
        /// Load boss data from OldGodsData
        /// </summary>
        private void LoadBossData()
        {
            var allBosses = OldGodsData.GetAllOldGods();
            foreach (var boss in allBosses)
            {
                bossData[boss.Type] = boss;
            }
            // GD.Print($"[BossSystem] Loaded {bossData.Count} Old God bosses");
        }

        /// <summary>
        /// Check if player can encounter a specific Old God
        /// </summary>
        public bool CanEncounterBoss(Character player, OldGodType type)
        {
            if (!bossData.TryGetValue(type, out var boss))
                return false;

            var story = StoryProgressionSystem.Instance;

            // Check if already dealt with (defeated, saved, allied, etc.)
            if (story.OldGodStates.TryGetValue(type, out var state))
            {
                // Awakened gods can be re-encountered if player has the required artifact
                // (they were spared via dialogue and player found the artifact to complete the save)
                if (state.Status == GodStatus.Awakened)
                {
                    // Only gods with save quests can be in Awakened state
                    // If a non-saveable god is somehow Awakened, treat as defeated to unblock progression
                    if (!state.CanBeSaved)
                    {
                        state.Status = GodStatus.Defeated;
                        return false;
                    }
                    var requiredArtifact = GetArtifactForSave(type);
                    if (requiredArtifact != null && ArtifactSystem.Instance.HasArtifact(requiredArtifact.Value))
                        return true; // Allow re-encounter to complete the save
                    return false; // No artifact yet, can't re-encounter
                }

                // Gods that have been fully resolved cannot be encountered again
                if (state.Status == GodStatus.Defeated ||
                    state.Status == GodStatus.Saved ||
                    state.Status == GodStatus.Allied ||
                    state.Status == GodStatus.Consumed)
                    return false;
            }

            // Check level requirement based on dungeon floor where god appears, not boss combat level
            // Gods appear on specific floors (25, 40, 55, 70, 85, 95, 100)
            // Player should be within 10 levels of the floor to encounter the boss
            int floorLevel = boss.DungeonFloor;
            if (player.Level < floorLevel - 10) // Allow 10 levels of leeway
                return false;

            // Check prerequisites
            return CheckPrerequisites(type);
        }

        /// <summary>
        /// Get the artifact required to save a specific god via the save quest chain.
        /// Returns null for gods that don't have a save-quest artifact.
        /// </summary>
        private static ArtifactType? GetArtifactForSave(OldGodType type)
        {
            return type switch
            {
                OldGodType.Veloura => ArtifactType.SoulweaversLoom,
                OldGodType.Aurelion => ArtifactType.SunforgedBlade,
                _ => null
            };
        }

        /// <summary>
        /// Complete the save quest for an Awakened god. Called when the player returns
        /// to the god's floor with the required artifact after sparing them via dialogue.
        /// </summary>
        public async Task<BossEncounterResult> CompleteSaveQuest(
            Character player, OldGodType type, TerminalEmulator terminal)
        {
            if (!bossData.TryGetValue(type, out var boss))
                return new BossEncounterResult { Success = false, Outcome = BossOutcome.Fled, God = type };

            var story = StoryProgressionSystem.Instance;
            string godName = boss.LocName();   // v1.2.5: shown only

            // The god remembers the player's promise
            terminal.WriteLine("");
            await Pacing.Wait(1000);
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("old_god.appears_again", godName));
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("old_god.save_came_back"));
            await Pacing.Wait(1500);
            terminal.WriteLine(Loc.Get("old_god.save_brought_it"));
            await Pacing.Wait(1500);
            terminal.WriteLine("");

            terminal.SetColor("bright_white");
            terminal.WriteLine(Loc.Get("old_god.save_artifact_works"));
            await Pacing.Wait(2000);
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("old_god.save_corruption_peels"));
            await Pacing.Wait(1500);
            terminal.WriteLine(Loc.Get("old_god.save_something_clean"));
            await Pacing.Wait(1500);
            terminal.WriteLine("");

            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("old_god.save_staggers", godName));
            await Pacing.Wait(1500);
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("old_god.save_i_remember"));
            await Pacing.Wait(2000);
            terminal.WriteLine("");

            terminal.SetColor("bright_white");
            terminal.WriteLine(Loc.Get("ui.press_enter"));
            await terminal.WaitForKey("");

            // Update god state to fully Saved
            story.UpdateGodState(type, GodStatus.Saved);
            story.SetStoryFlag($"{type.ToString().ToLower()}_saved", true);

            // Award experience and Chivalry — v0.57.12: paired movement
            long xpReward = boss.Level * 1000;
            player.Experience += xpReward;

            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("old_god.save_xp_reward", xpReward));
            terminal.WriteLine(Loc.Get("old_god.save_chivalry"));
            AlignmentSystem.Instance.ChangeAndReport(player, 100, true, "old_god.save", terminal, "bright_green");
            terminal.WriteLine("");

            // Grant Ocean Philosophy fragment
            OceanPhilosophySystem.Instance.CollectFragment(WaveFragment.TheCorruption);

            return new BossEncounterResult
            {
                Success = true,
                Outcome = BossOutcome.Saved,
                God = type,
                ApproachType = "merciful"
            };
        }

        /// <summary>
        /// Check if prerequisites are met for encountering a god
        /// </summary>
        private bool CheckPrerequisites(OldGodType type)
        {
            var story = StoryProgressionSystem.Instance;

            // Count gods that have been resolved in any way (defeated, saved, allied, awakened, consumed)
            int resolvedGods = story.OldGodStates.Values.Count(s =>
                s.Status == GodStatus.Defeated ||
                s.Status == GodStatus.Saved ||
                s.Status == GodStatus.Allied ||
                s.Status == GodStatus.Awakened ||
                s.Status == GodStatus.Consumed);

            switch (type)
            {
                case OldGodType.Maelketh:
                    // First god, no prerequisites
                    return true;

                case OldGodType.Veloura:
                    // Must have resolved Maelketh
                    return resolvedGods >= 1;

                case OldGodType.Thorgrim:
                    // Must have resolved at least one god
                    return resolvedGods >= 1;

                case OldGodType.Noctura:
                    // Must have resolved at least two gods
                    return resolvedGods >= 2;

                case OldGodType.Aurelion:
                    // Must have resolved at least three gods
                    return resolvedGods >= 3;

                case OldGodType.Terravok:
                    // Must have resolved at least four gods
                    return resolvedGods >= 4;

                case OldGodType.Manwe:
                    // Must have resolved all six other gods
                    return resolvedGods >= 6;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Start a boss encounter
        /// </summary>
        /// <param name="player">The player character</param>
        /// <param name="type">Which Old God to fight</param>
        /// <param name="terminal">Terminal for output</param>
        /// <param name="teammates">Optional list of dungeon teammates (NPCs traveling with player)</param>
        public async Task<BossEncounterResult> StartBossEncounter(
            Character player, OldGodType type, TerminalEmulator terminal, List<Character>? teammates = null)
        {
            if (!bossData.TryGetValue(type, out var boss))
            {
                return new BossEncounterResult { Success = false };
            }

            // Serialize boss encounters to prevent concurrent MUD players from corrupting
            // shared singleton state (currentBoss, activeCombatModifiers, etc.)
            await _bossEncounterLock.WaitAsync();
            try
            {
                currentBoss = boss;
                bossDefeated = false;
                dungeonTeammates = teammates;

                // v0.57.2 — mark the god as encountered the moment the player enters the room.
                // Covers cases where the player flees/disconnects before resolution (UpdateGodState
                // would otherwise not fire, leaving the Progress screen showing "????" forever).
                bool returning = false;
                if (StoryProgressionSystem.Instance.OldGodStates.TryGetValue(type, out var encounterState))
                {
                    returning = encounterState.HasBeenEncountered;
                    encounterState.HasBeenEncountered = true;
                }

                // Play introduction
                await PlayBossIntroduction(boss, player, terminal);

                // Companion-specific reactions before dialogue
                await PlayCompanionBossReaction(type, player, terminal);

                // 1.2.0 Temple gods: a Zealot or Chosen of a god echoing this Old God hears one more line
                string? echoLine = OldGodEchoSystem.EncounterLine(player, type);
                if (echoLine != null)
                {
                    terminal.WriteLine("");
                    PrintDialogueLine(terminal, echoLine, boss.ThemeColor);
                    await Pacing.Wait(2000);
                }

                // 1.3.10: the stance of an earlier attempt (a flee or a loss) is cleared, so the modifiers read
                // the one the player picks in this dialogue
                ClearApproachFlags(StoryProgressionSystem.Instance, type);

                // Run dialogue
                var dialogueResult = await DialogueSystem.Instance.StartDialogue(
                    player, $"{type.ToString().ToLower()}_encounter", terminal,
                    openingText: returning && type == OldGodType.Maelketh ? Loc.Get("old_god.maelketh_return") : null);

                // Check if dialogue led to non-combat resolution
                var story = StoryProgressionSystem.Instance;
                if (story.HasStoryFlag($"{type.ToString().ToLower()}_ally"))
                    return await HandleBossAllied(player, boss, terminal);

                if (story.HasStoryFlag($"{type.ToString().ToLower()}_spared"))
                {
                    // Gods now give their artifact directly during the save dialogue
                    // Route through HandleBossSaved for proper state update + artifact grant
                    return await HandleBossSaved(player, boss, terminal);
                }

                // Combat time! Either the player chose a combat path, or said nothing
                if (!story.HasStoryFlag($"{type.ToString().ToLower()}_combat_start"))
                {
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("old_god.say_nothing"), "gray");
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("old_god.god_stares", boss.LocName()), boss.ThemeColor);
                    terminal.WriteLine("");
                    terminal.WriteLine($"\"{(type == OldGodType.Maelketh ? Loc.Get("old_god.maelketh_silence_rage") : Loc.Get("old_god.god_have_it_your_way"))}\"", boss.ThemeColor);
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("old_god.god_attacks"), "bright_red");
                    await Pacing.Wait(2000);
                }

                var combatResult = await RunBossCombat(player, boss, terminal);
                return combatResult;
            }
            finally
            {
                _bossEncounterLock.Release();
            }
        }

        /// <summary>
        /// Play boss introduction sequence
        /// </summary>
        private async Task PlayBossIntroduction(OldGodBossData boss, Character player, TerminalEmulator terminal)
        {
            terminal.Clear();
            terminal.WriteLine("");

            // Build dramatic entrance
            terminal.WriteLine(Loc.Get("old_god.ground_trembles"), "red");
            await Pacing.Wait(800);

            terminal.WriteLine(Loc.Get("old_god.ancient_power_stirs"), "bright_red");
            await Pacing.Wait(800);

            terminal.WriteLine(Loc.Get("old_god.seal_shatters", boss.LocName()), "bright_magenta");
            await Pacing.Wait(1200);

            terminal.WriteLine("");
            if (!GameConfig.ScreenReaderMode)
            {
                terminal.WriteLine($"╔════════════════════════════════════════════════════════════════╗", boss.ThemeColor);
                terminal.WriteLine($"║                                                                ║", boss.ThemeColor);
                terminal.WriteLine($"║     {CenterText(boss.LocName().ToUpper(), 58)}     ║", boss.ThemeColor);
                terminal.WriteLine($"║     {CenterText(boss.LocTitle(), 58)}     ║", boss.ThemeColor);
                terminal.WriteLine($"║                                                                ║", boss.ThemeColor);
                terminal.WriteLine($"╚════════════════════════════════════════════════════════════════╝", boss.ThemeColor);
            }
            else
            {
                terminal.WriteLine($"{boss.LocName().ToUpper()} - {boss.LocTitle()}", boss.ThemeColor);
            }
            terminal.WriteLine("");

            // Show Old God art (skip for screen readers, BBS mode, and art-disabled)
            if (player is Player pp && !pp.ScreenReaderMode && !DoorMode.IsInDoorMode && !GameConfig.DisableCharacterMonsterArt)
            {
                var art = OldGodArtDatabase.GetArtForGod(boss.Type);
                if (art != null)
                {
                    await ANSIArt.DisplayArtAnimated(terminal, art, 80);
                    terminal.WriteLine("");
                }
            }

            await Pacing.Wait(2000);

            // Show boss stats
            terminal.WriteLine($"  {Loc.Get("ui.level")}: {boss.Level}", "gray");
            // BuildBossFight applies the party count and answers after the introduction.
            UIHelper.WriteRow(terminal, $"  {Loc.Get("old_god.initial_hp", FightHP(boss).ToString("N0"))}", "red");

            // Warning for gods with divine armor. 1.3.5 (CT-3): it names the full cut, which reaches every hit, spells
            // included, and the counter that removes it; with that counter on either hand it says the counter breaks it.
            double divineArmor = GetDivineArmorReduction(boss.Type, player);
            bool counterHeld = HoldsCounter(boss.Type, player);
            if (divineArmor > 0 || counterHeld)
            {
                terminal.WriteLine("");
                terminal.SetColor("bright_red");
                string armorName = boss.Type switch
                {
                    OldGodType.Aurelion => Loc.Get("old_god.armor_divine_shield"),
                    OldGodType.Terravok => Loc.Get("old_god.armor_stone_skin"),
                    OldGodType.Manwe => Loc.Get("old_god.armor_creators_ward"),
                    _ => Loc.Get("old_god.armor_divine")
                };
                terminal.WriteLine(Loc.Get("old_god.warning_protected", boss.LocName(), armorName));
                if (counterHeld)
                {
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("old_god.counter_breaks_armour", CounterTierName(boss.Type)));
                }
                else
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("old_god.warning_less_damage", $"{divineArmor * 100:N0}"));
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("old_god.warning_enchant", CounterTierName(boss.Type)));
                }
                // 1.3.7: on Manwe the ward still stops a share of what gear enchantments add, counter held or not
                if (boss.Type == OldGodType.Manwe)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("old_god.ward_on_riders", $"{GameConfig.ManweWardOnRiders * 100:N0}"));
                }
            }

            terminal.WriteLine("");

            await terminal.PressAnyKey(Loc.Get("old_god.press_enter_face"));
        }

        /// <summary>
        /// Apply combat modifiers based on dialogue choices
        /// </summary>
        /// <summary>
        /// 1.3.10: the stance flags each Old God's dialogue sets and its combat modifiers read (the Apply*Modifiers
        /// below). Outcomes (an alliance, a save, a spare) and the Stranger's stance are not in the list.
        /// </summary>
        internal static readonly IReadOnlyDictionary<OldGodType, string[]> ApproachFlags = new Dictionary<OldGodType, string[]>
        {
            [OldGodType.Maelketh] = new[] { "maelketh_combat_start", "maelketh_teaching" },
            [OldGodType.Veloura] = new[] { "veloura_combat_start", "veloura_empathy", "veloura_mercy_kill" },
            [OldGodType.Thorgrim] = new[] { "thorgrim_combat_start", "thorgrim_honorable_combat", "thorgrim_broken_logic" },
            [OldGodType.Noctura] = new[] { "noctura_combat_start", "noctura_teaching_fight", "noctura_enraged" },
            [OldGodType.Aurelion] = new[] { "aurelion_combat_start", "aurelion_defiant", "aurelion_humble" },
            [OldGodType.Terravok] = new[] { "terravok_combat_start", "terravok_destructive", "terravok_respectful" },
            [OldGodType.Manwe] = new[] { "manwe_combat_start", "manwe_compassion", "manwe_righteous" },
        };

        /// <summary>1.3.10: clears one god's stance flags before its dialogue runs again.</summary>
        internal static void ClearApproachFlags(StoryProgressionSystem story, OldGodType type)
        {
            if (!ApproachFlags.TryGetValue(type, out var flags)) return;
            foreach (var flag in flags) story.SetStoryFlag(flag, false);
        }

        private void ApplyDialogueModifiers(OldGodType godType, TerminalEmulator terminal)
        {
            activeCombatModifiers.Reset();
            var story = StoryProgressionSystem.Instance;
            var godName = godType.ToString().ToLower();

            // Check for god-specific dialogue flags and apply modifiers
            switch (godType)
            {
                case OldGodType.Maelketh:
                    ApplyMaelkethModifiers(story, terminal);
                    break;
                case OldGodType.Veloura:
                    ApplyVelouraModifiers(story, terminal);
                    break;
                case OldGodType.Thorgrim:
                    ApplyThorgrimModifiers(story, terminal);
                    break;
                case OldGodType.Noctura:
                    ApplyNocturaModifiers(story, terminal);
                    break;
                case OldGodType.Aurelion:
                    ApplyAurelionModifiers(story, terminal);
                    break;
                case OldGodType.Terravok:
                    ApplyTerravokModifiers(story, terminal);
                    break;
                case OldGodType.Manwe:
                    ApplyManweModifiers(story, terminal);
                    break;
            }
        }

        private void ApplyMaelkethModifiers(StoryProgressionSystem story, TerminalEmulator terminal)
        {
            // A challenge or a rejected offer of peace leads to the same rage boost.
            if (story.HasStoryFlag("maelketh_combat_start") && !story.HasStoryFlag("maelketh_teaching"))
            {
                activeCombatModifiers.ApproachType = "aggressive";
                activeCombatModifiers.HasRageBoost = true;
                activeCombatModifiers.DamageMultiplier = 1.25; // 25% more damage
                activeCombatModifiers.DefenseMultiplier = 0.85; // 15% less defense (reckless)
                activeCombatModifiers.CriticalChance = 0.15;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_fury_bright")}", "bright_red");
                ShowDialogueCritBonus(terminal);
            }
            // Option 3: "Teach me" - Humble approach = Learn his patterns
            else if (story.HasStoryFlag("maelketh_teaching"))
            {
                activeCombatModifiers.ApproachType = "humble";
                activeCombatModifiers.HasInsight = true;
                activeCombatModifiers.DefenseMultiplier = 1.20; // 20% more defense
                activeCombatModifiers.BossDamageMultiplier = 0.85; // Boss does 15% less damage
                terminal.WriteLine($"  {Loc.Get("old_god.mod_maelketh_teachings")}", "cyan");
            }
        }

        /// <summary>
        /// Companion-specific dialogue before an Old God boss encounter.
        /// Fires after the boss introduction but before the player dialogue choices.
        /// </summary>
        private async Task PlayCompanionBossReaction(OldGodType type, Character player, TerminalEmulator terminal)
        {
            var companionSystem = CompanionSystem.Instance;
            if (companionSystem == null) return;

            // Mira reacts to Veloura — her former goddess
            if (type == OldGodType.Veloura && companionSystem.IsCompanionActive(CompanionId.Mira))
            {
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("old_god.mira_steps_forward"), "white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("old_god.mira_veloura"), "bright_cyan");
                await Pacing.Wait(2000);
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("old_god.mira_prayed"), "bright_cyan");
                terminal.WriteLine(Loc.Get("old_god.mira_believed"), "bright_cyan");
                await Pacing.Wait(2500);
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("old_god.mira_temple_burned"), "bright_cyan");
                terminal.WriteLine(Loc.Get("old_god.mira_sister_aldara"), "bright_cyan");
                terminal.WriteLine(Loc.Get("old_god.mira_corruption"), "bright_cyan");
                await Pacing.Wait(3000);
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("old_god.mira_turns_to_you"), "white");
                terminal.WriteLine(Loc.Get("old_god.mira_follow_you"), "bright_cyan");
                terminal.WriteLine(Loc.Get("old_god.mira_not_always_this"), "bright_cyan");
                terminal.WriteLine("");
                await Pacing.Wait(2000);
            }
        }

        private void ApplyVelouraModifiers(StoryProgressionSystem story, TerminalEmulator terminal)
        {
            // Aggressive approach
            if (story.HasStoryFlag("veloura_combat_start") && !story.HasStoryFlag("veloura_empathy") && !story.HasStoryFlag("veloura_mercy_kill"))
            {
                activeCombatModifiers.ApproachType = "aggressive";
                activeCombatModifiers.DamageMultiplier = 1.15;
                activeCombatModifiers.BossDamageMultiplier = 1.10; // She fights harder
                terminal.WriteLine($"  {Loc.Get("old_god.mod_veloura_hostile")}", "red");
            }
            // Empathy shown
            else if (story.HasStoryFlag("veloura_empathy"))
            {
                activeCombatModifiers.ApproachType = "diplomatic";
                activeCombatModifiers.BossWeakened = true;
                activeCombatModifiers.BossDamageMultiplier = 0.80; // She's conflicted
                terminal.WriteLine($"  {Loc.Get("old_god.mod_veloura_empathy")}", "bright_magenta");
            }
            // Mercy kill - she accepts death
            else if (story.HasStoryFlag("veloura_mercy_kill"))
            {
                activeCombatModifiers.ApproachType = "merciful";
                activeCombatModifiers.BossWeakened = true;
                activeCombatModifiers.BossDefenseMultiplier = 0.70; // She doesn't fully resist
                terminal.WriteLine($"  {Loc.Get("old_god.mod_veloura_mercy")}", "bright_cyan");
            }

            // Mira's presence weakens Veloura's resolve — she recognizes her former priestess
            if (CompanionSystem.Instance?.IsCompanionActive(CompanionId.Mira) == true)
            {
                activeCombatModifiers.BossDamageMultiplier *= 0.90; // Veloura hesitates
                terminal.WriteLine($"  {Loc.Get("old_god.veloura_sees_mira")}", "bright_magenta");
                terminal.WriteLine($"  {Loc.Get("old_god.veloura_hesitates")}", "bright_magenta");
            }
        }

        private void ApplyThorgrimModifiers(StoryProgressionSystem story, TerminalEmulator terminal)
        {
            // Defiant approach
            if (story.HasStoryFlag("thorgrim_combat_start") && !story.HasStoryFlag("thorgrim_honorable_combat") && !story.HasStoryFlag("thorgrim_broken_logic"))
            {
                activeCombatModifiers.ApproachType = "defiant";
                activeCombatModifiers.DamageMultiplier = 1.10;
                activeCombatModifiers.BossDamageMultiplier = 1.15; // He judges harshly
                terminal.WriteLine($"  {Loc.Get("old_god.mod_thorgrim_defiant")}", "yellow");
            }
            // Honorable combat via Right of Challenge
            else if (story.HasStoryFlag("thorgrim_honorable_combat"))
            {
                activeCombatModifiers.ApproachType = "honorable";
                activeCombatModifiers.DefenseMultiplier = 1.15;
                activeCombatModifiers.BonusDefense = 20;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_thorgrim_honor")}", "gray");
            }
            // Broken his logic with paradox
            else if (story.HasStoryFlag("thorgrim_broken_logic"))
            {
                activeCombatModifiers.ApproachType = "cunning";
                activeCombatModifiers.BossConfused = true;
                activeCombatModifiers.BossDamageMultiplier = 0.75;
                activeCombatModifiers.BossDefenseMultiplier = 0.85;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_thorgrim_broken")}", "bright_cyan");
            }
        }

        private void ApplyNocturaModifiers(StoryProgressionSystem story, TerminalEmulator terminal)
        {
            int receptivity = StrangerEncounterSystem.Instance.Receptivity;

            // If allied (shouldn't reach combat, but just in case)
            if (story.HasStoryFlag("noctura_ally"))
            {
                activeCombatModifiers.ApproachType = "allied";
                // No combat should occur
                return;
            }

            // Teaching fight: mid receptivity or last chance path
            if (story.HasStoryFlag("noctura_teaching_fight"))
            {
                activeCombatModifiers.ApproachType = "teaching";
                activeCombatModifiers.BossDamageMultiplier = 0.50; // 50% boss power
                activeCombatModifiers.BossDefenseMultiplier = 0.70;
                activeCombatModifiers.DamageMultiplier = 1.15;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_noctura_teaching")}", "dark_magenta");
                terminal.WriteLine($"  {Loc.Get("old_god.mod_noctura_teaching_stats")}", "cyan");
                return;
            }

            // Enraged: negative receptivity, player rejected every teaching
            if (story.HasStoryFlag("noctura_enraged") || receptivity < 0)
            {
                activeCombatModifiers.ApproachType = "enraged";
                activeCombatModifiers.BossDamageMultiplier = 1.25;
                activeCombatModifiers.CriticalChance = 0.03; // Harder to land crits
                terminal.WriteLine($"  {Loc.Get("old_god.mod_noctura_enraged")}", "dark_magenta");
                terminal.WriteLine($"  {Loc.Get("old_god.mod_noctura_enraged_stats")}", "red");
                return;
            }

            // Reluctant fight: receptivity 25+ but took the fight path anyway
            if (receptivity >= 25)
            {
                activeCombatModifiers.ApproachType = "reluctant";
                activeCombatModifiers.BossDamageMultiplier = 0.70;
                activeCombatModifiers.BossDefenseMultiplier = 0.85;
                activeCombatModifiers.DamageMultiplier = 1.10;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_noctura_reluctant")}", "dark_magenta");
                terminal.WriteLine($"  {Loc.Get("old_god.mod_noctura_reluctant_stats")}", "cyan");
                return;
            }

            // Standard fight: low receptivity (0-24), never engaged with teachings
            activeCombatModifiers.ApproachType = "aggressive";
            activeCombatModifiers.DamageMultiplier = 1.10;
            activeCombatModifiers.CriticalChance = 0.03; // Harder to land crits
            terminal.WriteLine($"  {Loc.Get("old_god.mod_noctura_standard")}", "dark_magenta");
        }

        /// <summary>
        /// Queue a Stranger scripted encounter after the first Old God resolution.
        /// </summary>
        private void QueueStrangerOldGodEncounter(StrangerContextEvent eventType)
        {
            StrangerEncounterSystem.Instance.RecordGameEvent(eventType);

            // Only queue AfterFirstOldGod on the very first Old God encounter
            if (!StrangerEncounterSystem.Instance.CompletedScriptedEncounters.Contains(ScriptedEncounterType.AfterFirstOldGod))
            {
                StrangerEncounterSystem.Instance.QueueScriptedEncounter(ScriptedEncounterType.AfterFirstOldGod);
            }
        }

        private void ApplyAurelionModifiers(StoryProgressionSystem story, TerminalEmulator terminal)
        {
            var godName = "aurelion";
            // Check for defiant approach
            if (story.HasStoryFlag($"{godName}_defiant"))
            {
                activeCombatModifiers.ApproachType = "defiant";
                activeCombatModifiers.DamageMultiplier = 1.20;
                activeCombatModifiers.DefenseMultiplier = 0.90;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_aurelion_defiant")}", "bright_yellow");
            }
            // Humble approach
            else if (story.HasStoryFlag($"{godName}_humble"))
            {
                activeCombatModifiers.ApproachType = "humble";
                activeCombatModifiers.BossDamageMultiplier = 0.85;
                activeCombatModifiers.DefenseMultiplier = 1.15;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_aurelion_humble")}", "bright_cyan");
            }
            // Default combat
            else if (story.HasStoryFlag($"{godName}_combat_start"))
            {
                activeCombatModifiers.ApproachType = "neutral";
                terminal.WriteLine($"  {Loc.Get("old_god.mod_aurelion_neutral")}", "bright_yellow");
            }
        }

        private void ApplyTerravokModifiers(StoryProgressionSystem story, TerminalEmulator terminal)
        {
            var godName = "terravok";
            // Aggressive/destructive approach
            if (story.HasStoryFlag($"{godName}_destructive"))
            {
                activeCombatModifiers.ApproachType = "aggressive";
                activeCombatModifiers.DamageMultiplier = 1.30;
                activeCombatModifiers.BossDamageMultiplier = 1.20;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_terravok_destructive")}", "dark_green");
            }
            // Respect for nature
            else if (story.HasStoryFlag($"{godName}_respectful"))
            {
                activeCombatModifiers.ApproachType = "respectful";
                activeCombatModifiers.BossWeakened = true;
                activeCombatModifiers.BossDamageMultiplier = 0.90;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_terravok_respectful")}", "green");
            }
            // Default
            else if (story.HasStoryFlag($"{godName}_combat_start"))
            {
                activeCombatModifiers.ApproachType = "neutral";
                terminal.WriteLine($"  {Loc.Get("old_god.mod_terravok_neutral")}", "dark_green");
            }
        }

        private void ApplyManweModifiers(StoryProgressionSystem story, TerminalEmulator terminal)
        {
            // Dialogue-based modifiers from the Manwe encounter
            if (story.HasStoryFlag("manwe_compassion"))
            {
                activeCombatModifiers.ApproachType = "compassionate";
                activeCombatModifiers.BossDamageMultiplier *= 0.80;
                activeCombatModifiers.BossDefenseMultiplier = 0.85;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_manwe_compassion")}", "bright_cyan");
            }
            else if (story.HasStoryFlag("manwe_righteous"))
            {
                activeCombatModifiers.ApproachType = "righteous";
                activeCombatModifiers.DefenseMultiplier *= 1.15;
                activeCombatModifiers.BossDamageMultiplier *= 0.90;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_manwe_righteous")}", "bright_green");
            }
            else
            {
                // Aggressive path — no special dialogue flag, just manwe_combat_start
                activeCombatModifiers.ApproachType = "aggressive";
                activeCombatModifiers.DamageMultiplier *= 1.25;
                activeCombatModifiers.CriticalChance = Math.Max(activeCombatModifiers.CriticalChance, 0.15);
                activeCombatModifiers.DefenseMultiplier *= 0.85;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_fury_bright")}", "bright_red");
            }

            // Additive bonuses based on choices with previous gods
            int godsSaved = story.OldGodStates.Values.Count(s => s.Status == GodStatus.Saved);
            int godsAllied = story.OldGodStates.Values.Count(s => s.Status == GodStatus.Allied);
            int godsDestroyed = story.OldGodStates.Values.Count(s => s.Status == GodStatus.Defeated);

            if (godsAllied >= 2)
            {
                activeCombatModifiers.DamageMultiplier += 0.20;
                activeCombatModifiers.DefenseMultiplier += 0.20;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_manwe_allies")}", "bright_magenta");
            }
            else if (godsSaved >= 3)
            {
                activeCombatModifiers.BossWeakened = true;
                activeCombatModifiers.BossDamageMultiplier *= 0.85;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_manwe_saved_gods")}", "bright_cyan");
            }
            else if (godsDestroyed >= 5)
            {
                activeCombatModifiers.DamageMultiplier += 0.35;
                activeCombatModifiers.CriticalChance = Math.Max(activeCombatModifiers.CriticalChance, 0.20);
                terminal.WriteLine($"  {Loc.Get("old_god.mod_manwe_destroyed")}", "dark_red");
            }

            // Destroyed gods can replace the aggressive bonus. Report the total once.
            ShowDialogueCritBonus(terminal);

            // Defiant to stranger bonus
            if (story.HasStoryFlag("defiant_to_stranger"))
            {
                activeCombatModifiers.BonusDamage += 50;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_defiant_spirit")}", "bright_red");
            }

            // Willing hero bonus
            if (story.HasStoryFlag("willing_hero"))
            {
                activeCombatModifiers.BonusDefense += 30;
                terminal.WriteLine($"  {Loc.Get("old_god.mod_willing_hero")}", "bright_green");
            }
        }

        /// <summary>
        /// Run the boss combat encounter - delegates to CombatEngine with BossCombatContext
        /// </summary>
        private async Task<BossEncounterResult> RunBossCombat(
            Character player, OldGodBossData boss, TerminalEmulator terminal)
        {
            // Apply combat modifiers based on dialogue choices
            ApplyDialogueModifiers(boss.Type, terminal);
            DialogueSeamForTests?.Invoke(this);
            terminal.WriteLine("");
            await Pacing.Wait(1500);

            // the fight recalculates the player's stats as it starts (dropping, say, a shrine's blessing);
            // the build converts the flat answers against those stats, so recalculate first
            player.RecalculateStats();

            // 1.3.4: the god and its context come from BuildBossFight, the one build the balance
            // simulator calls too; the artifact count and the dialogue's modifiers are passed in.
            // 1.3.5 (B1): and the living fighters, counted once here (the god's HP is not recounted)
            var fight = BuildBossFight(boss, ArtifactSystem.Instance.GetCollectedCount(), activeCombatModifiers.ToDialogue(), player, CountLivingFighters(player, dungeonTeammates));
            var bossMonster = fight.Monster;
            if (AnnounceFightHP(bossMonster, boss, terminal))
                await Pacing.Wait(1500);   // the fight clears the screen as it starts

            var combatEngine = new CombatEngine(terminal);
            combatEngine.BossContext = fight.Context;
            // the one input the build leaves to the caller: whether the god's save artifact is held. 1.3.26: and the
            // Soulweaver's Loom, which the save asks of every god; without it the menu offered a save that only cost the turn
            combatEngine.BossContext.CanSave = boss.CanBeSaved && ArtifactSystem.Instance.HasArtifact(ArtifactType.SoulweaversLoom) && (GetArtifactForSave(boss.Type) == null || ArtifactSystem.Instance.HasArtifact(GetArtifactForSave(boss.Type)!.Value));

            // Set session-scoped flag for Manwe battle
            CombatEngine.IsManweBattle = boss.Type == OldGodType.Manwe;
            combatEngine.ResetManweBossFlags();

            CombatResult combatResult;
            bool wasSaved;
            try
            {
                FightSeamForTests?.Invoke(bossMonster, combatEngine.BossContext);

                // Run combat through the standard engine
                combatResult = await combatEngine.PlayerVsMonsters(
                    player, new List<Monster> { bossMonster }, dungeonTeammates);

                // Capture boss context state before clearing
                wasSaved = combatEngine.BossContext?.BossSaved ?? false;
            }
            finally
            {
                // finally, not fall-through: a mid-fight exception (MUD disconnects
                // throw through PlayerVsMonsters) used to leave the flag stuck set,
                // rerouting later fights through the Manwe ability handler.
                CombatEngine.IsManweBattle = false;
                combatEngine.BossContext = null;
                ClearPlayerModifiers(player);
            }

            // Convert CombatResult to BossEncounterResult
            return await ConvertToBossResult(combatResult, boss, wasSaved, terminal);
        }

        /// <summary>
        /// Create a Monster object from OldGodBossData for use with CombatEngine
        /// </summary>
        /// <summary>
        /// v1.1.10: the HP the god actually fights with: its data HP, the artifact scaling and the
        /// base difficulty scale. The intro screen showed the data HP alone, 55,000 for Maelketh
        /// against the 123,750 of the fight (player report of a god far harder than expected).
        /// </summary>
        internal static long FightHP(OldGodBossData boss) => FightHP(boss, ArtifactSystem.Instance.GetCollectedCount());

        /// <summary>1.3.4: FightHP at a given artifact count (BuildBossFight passes its own).</summary>
        internal static long FightHP(OldGodBossData boss, int artifactCount)
        {
            float hpScale = 1.0f + Math.Min(0.40f, artifactCount * GameConfig.OldGodDivineScalingHPPerArtifact);
            return (long)(boss.HP * hpScale * GameConfig.BaseMonsterDifficultyScale);
        }

        private Monster CreateBossMonster(OldGodBossData boss) => BuildBossMonster(boss, ArtifactSystem.Instance.GetCollectedCount());

        private static Monster BuildBossMonster(OldGodBossData boss, int artifactCount)
        {
            // v0.56.1 Divine Scaling: remaining Old Gods scale up with every artifact the
            // player has collected. Prevents trivialization once geared — feedback explicitly
            // said Veloura onward became easy with a tank+healer plus artifacts.
            float dmgScale = 1.0f + Math.Min(0.20f, artifactCount * GameConfig.OldGodDivineScalingDamagePerArtifact);

            // Post-beta-launch baseline difficulty correction (15%): applied here as
            // well so Old Gods scale alongside regular monsters. Stacks multiplicatively
            // with the artifact-based Divine Scaling above.
            float baseScale = GameConfig.BaseMonsterDifficultyScale;
            long scaledHP = FightHP(boss, artifactCount);
            long scaledStrength = (long)(boss.Strength * dmgScale * baseScale);
            long scaledDefence = (long)(boss.Defence * baseScale);

            // Split scaled Strength into Monster Strength + WeapPow for CombatEngine's damage formula
            long monsterStrength = scaledStrength / 2;
            long monsterWeapPow = scaledStrength / 2;

            // Split boss Defence into Monster Defence + ArmPow
            int monsterDefence = (int)(scaledDefence / 2);
            long monsterArmPow = scaledDefence / 2;

            var monster = new Monster
            {
                Name = boss.Name,
                Level = boss.Level,
                HP = scaledHP,
                MaxHP = scaledHP,
                Strength = monsterStrength,
                WeapPow = monsterWeapPow,
                Defence = monsterDefence,
                ArmPow = monsterArmPow,
                MagicRes = (int)(50 + boss.Wisdom / 10),
                MonsterColor = boss.ThemeColor,
                FamilyName = "OldGod",
                OldGod = boss.Type,
                IsBoss = true,
                IsActive = true,
                CanSpeak = true,
                Phrase = boss.LocIntro().Length > 0 ? boss.LocIntro()[0] : "",
                PhraseInLanguage = () => boss.LocIntro().Length > 0 ? boss.LocIntro()[0] : "",
                // the fight's victory pays this to the whole party; HandleBossDefeated adds the leader's reward
                Experience = boss.Level * 2000,
                Gold = boss.Level * 500,
            };

            // Set special abilities from phase 1 abilities for display
            monster.SpecialAbilities = new List<string>(boss.Phase1Abilities);

            return monster;
        }

        /// <summary>
        /// Apply dialogue-based modifiers to the boss monster's stats
        /// </summary>
        /// <summary>
        /// v1.1.10: how hard the god hits after the dialogue: its own damage answer divided by the
        /// player's defence answer, the harsh side capped at GameConfig.OldGodDialogueBossDamageCap.
        /// Applied to its stats and to the fixed damage of its scheduled AoE and channelled attacks.
        /// </summary>
        private static double DialogueBossDamageFactor(Character player, BossDialogue dialogue)
        {
            long defenceBase = Math.Max(1, player.Defence + player.ArmPow);
            double playerDefence = Math.Max(0.1, dialogue.DefenseMultiplier + (double)dialogue.BonusDefense / defenceBase);
            return Math.Min(dialogue.BossDamageMultiplier / playerDefence, GameConfig.OldGodDialogueBossDamageCap);
        }

        /// <summary>
        /// v1.1.10: the scheduled AoE, the channelled attacks and corruption deal fixed damage set by
        /// ConfigureBossPartyMechanics, not damage from the god's stats, so the dialogue's god-damage
        /// factor is applied to them as well (Codex review).
        /// </summary>
        private void ApplyDialogueToFixedBossDamage(BossCombatContext ctx, Character player) =>
            ApplyDialogueToFixedDamage(ctx, player, activeCombatModifiers.ToDialogue());

        private static void ApplyDialogueToFixedDamage(BossCombatContext ctx, Character player, BossDialogue dialogue)
        {
            double factor = DialogueBossDamageFactor(player, dialogue);
            if (factor == 1.0) return;
            ctx.DialogueDamageFactor = factor;   // what the god summons hits the same way (Codex round 6)
            // every fixed damage figure the context carries (Doom is a countdown to a kill, not damage)
            ctx.AoEDamage = (int)Math.Round(ctx.AoEDamage * factor);
            ctx.ChannelDamage = (int)Math.Round(ctx.ChannelDamage * factor);
            ctx.CorruptionDamagePerStack = (int)Math.Round(ctx.CorruptionDamagePerStack * factor);
        }

        /// <summary>
        /// v1.1.10: the intro shows the god's HP before the dialogue, and a damage answer then lowers it,
        /// so when it has changed, say what the god enters the fight with (supervisor review).
        /// </summary>
        private static bool AnnounceFightHP(Monster bossMonster, OldGodBossData boss, TerminalEmulator terminal)
        {
            if (bossMonster.MaxHP == FightHP(boss)) return false;
            terminal.WriteLine($"  {Loc.Get("old_god.enters_with_hp", boss.LocName(), $"{bossMonster.MaxHP:N0}")}", "red");
            return true;
        }

        private void ApplyModifiersToMonster(Monster monster, Character player)
        {
            // the fight recalculates the player's stats as it starts (dropping, say, a shrine's blessing);
            // the flat answers are converted against those stats, so recalculate first
            player.RecalculateStats();
            ApplyDialogueToMonster(monster, player, activeCombatModifiers.ToDialogue());
        }

        /// <summary>1.3.4: the dialogue's effect on the god; reads the player, writes only the monster.</summary>
        private static void ApplyDialogueToMonster(Monster monster, Character player, BossDialogue dialogue)
        {
            if (dialogue.BossWeakened)
            {
                monster.Strength = (long)(monster.Strength * 0.85);
                monster.WeapPow = (long)(monster.WeapPow * 0.85);
            }

            // v1.1.10: the answer's effect on damage and defence is carried on the god, once, so every
            // attack in the fight follows it; the combat engine has dozens of separate damage paths and a
            // player-side bonus missed many of them (Codex review). The answer's own god-damage change
            // (BossDamageMultiplier, read by nothing before) combines with the player's defence answer:
            // +20% defence is the god hitting 1/1.2 as hard. The harsh side of that product is capped at
            // GameConfig.OldGodDialogueBossDamageCap until the gods are retuned. The player's damage
            // answer shortens the god's HP: +25% damage is the god having 1/1.25 of it. Both reach the
            // whole party, not only the player. The flat answers below are converted against the
            // player's recalculated stats (the caller recalculates before the build).
            double bossDamage = DialogueBossDamageFactor(player, dialogue);
            if (bossDamage != 1.0)
            {
                monster.Strength = (long)(monster.Strength * bossDamage);
                monster.WeapPow = (long)(monster.WeapPow * bossDamage);
            }

            long attackBase = Math.Max(1, player.Strength + player.WeapPow);
            double playerDamage = Math.Max(0.1, dialogue.DamageMultiplier + (double)dialogue.BonusDamage / attackBase);
            if (playerDamage != 1.0)
            {
                monster.MaxHP = Math.Max(1, (long)Math.Round(monster.MaxHP / playerDamage));
                monster.HP = monster.MaxHP;
            }

            if (dialogue.BossDefenseMultiplier != 1.0)
            {
                monster.Defence = (int)(monster.Defence * dialogue.BossDefenseMultiplier);
                monster.ArmPow = (long)(monster.ArmPow * dialogue.BossDefenseMultiplier);
            }

            if (dialogue.BossConfused)
            {
                monster.IsConfused = true;
                monster.ConfusedDuration = 999;
            }
        }

        /// <summary>
        /// Apply dialogue-based bonuses to the player before boss combat
        /// </summary>
        private void ApplyModifiersToPlayer(Character player) => ApplyDialogueToPlayer(player, activeCombatModifiers.ToDialogue());

        private static int DialogueCritPoints(double chance) =>
            (int)Math.Round((chance - BossDialogue.None.CriticalChance) * 100);

        private void ShowDialogueCritBonus(TerminalEmulator terminal)
        {
            int points = DialogueCritPoints(activeCombatModifiers.CriticalChance);
            if (points > 0)
                UIHelper.WriteRow(terminal, Loc.Get("old_god.mod_crit_points", points), "bright_red");
        }

        private static void ApplyDialogueToPlayer(Character player, BossDialogue dialogue)
        {
            // v1.1.10: called by the combat engine after its fight-start reset. The answer's damage and
            // defence are carried on the god (ApplyModifiersToMonster), which every attack reaches;
            // crit chance, bloodlust and insight belong to the player.
            // CriticalChance is written as a total with 5% as the neutral base; the difference is the bonus
            player.TempCritChanceBonus = DialogueCritPoints(dialogue.CriticalChance);

            if (dialogue.HasRageBoost)
            {
                player.HasBloodlust = true;
            }

            if (dialogue.HasInsight)
            {
                player.DodgeNextAttack = true;
            }
        }

        /// <summary>
        /// 1.3.4: the build of an Old God fight, shared by RunBossCombat and the balance simulator: the god as
        /// a Monster and the context the combat engine reads. Pure: it reads no singleton (the artifact count
        /// and the dialogue are arguments) and reads the player without writing it. The caller recalculates
        /// the player's stats first, as the fight does. CanSave is set from the data alone (a god whose save
        /// needs an artifact counts it as not held); RunBossCombat sets it from the artifacts held.
        /// </summary>
        internal static BossFight BuildBossFight(OldGodType type, int artifactCount, BossDialogue dialogue, Character player) =>
            BuildBossFight(OldGodsData.GetGodBossData(type), artifactCount, dialogue, player);

        /// <summary>1.3.5 (B1): BuildBossFight with the living fighters n, counted once by the caller.</summary>
        internal static BossFight BuildBossFight(OldGodType type, int artifactCount, BossDialogue dialogue, Character player, int fighters) =>
            BuildBossFight(OldGodsData.GetGodBossData(type), artifactCount, dialogue, player, fighters);

        /// <summary>1.3.4: BuildBossFight for a boss row (Noctura has two: her own and the betrayal's). One fighter.</summary>
        internal static BossFight BuildBossFight(OldGodBossData boss, int artifactCount, BossDialogue dialogue, Character player) =>
            BuildBossFight(boss, artifactCount, dialogue, player, 1);

        /// <summary>
        /// 1.3.5 (B1): the party HP factor s(n) of a god's fight, n the living fighters (the player and every
        /// teammate, companion or NPC ally) counted once when the fight is built: 1.0 for n of 1 (solo, its own
        /// rule unchanged) and for 5 or more, 1 - 3k for 2, 1 - 2k for 3, 1 - k for 4, k being
        /// GameConfig.MaelkethPartyHpScaleK. 1.0 for every god but GameConfig.MaelkethPartyHpScaleGod.
        /// </summary>
        internal static double PartyHpScale(OldGodType god, int fighters)
        {
            if (god != GameConfig.MaelkethPartyHpScaleGod) return 1.0;
            const double k = GameConfig.MaelkethPartyHpScaleK;
            return fighters switch
            {
                2 => 1.0 - 3 * k,
                3 => 1.0 - 2 * k,
                4 => 1.0 - k,
                _ => 1.0,
            };
        }

        /// <summary>1.3.5 (B1): the living fighters at a fight's start: the player and every living teammate
        /// (companions and NPC allies alike). Read once, when the fight is built. 1.3.8: an ally told to wait
        /// is not in the fight (CombatEngine.PlayerVsMonsters) and is not counted.</summary>
        internal static int CountLivingFighters(Character player, IEnumerable<Character>? teammates) =>
            (player.IsAlive ? 1 : 0) + (teammates?.Count(t => t != null && t.IsAlive && !t.IsWaiting) ?? 0);

        /// <summary>1.3.5 (B1): BuildBossFight with the living fighters n; the god's fight HP is scaled by
        /// PartyHpScale(n) before the dialogue's adjustments. n is not read again during the fight.</summary>
        internal static BossFight BuildBossFight(OldGodBossData boss, int artifactCount, BossDialogue dialogue, Character player, int fighters)
        {
            dialogue ??= BossDialogue.None;

            // Create a Monster from boss data
            var monster = BuildBossMonster(boss, artifactCount);

            // 1.3.5 (B1): the party HP scale, once, from the fighters counted at the build
            double partyScale = PartyHpScale(boss.Type, fighters);
            if (partyScale != 1.0)
            {
                monster.MaxHP = Math.Max(1, (long)(monster.MaxHP * partyScale));
                monster.HP = monster.MaxHP;
            }

            // Apply dialogue-based stat adjustments to the monster
            ApplyDialogueToMonster(monster, player, dialogue);

            // v1.1.10: the player's dialogue bonuses are applied by the combat engine after its
            // fight-start reset (BossCombatContext.ApplyPlayerModifiers). Applied before the
            // fight, the reset wiped every one of them, so no answer ever changed the player's side.
            var ctx = new BossCombatContext
            {
                BossData = boss,
                GodType = boss.Type,
                AttacksPerRound = boss.AttacksPerRound,
                CanSave = boss.CanBeSaved && GetArtifactForSave(boss.Type) == null,
                DamageMultiplier = dialogue.DamageMultiplier,
                DefenseMultiplier = dialogue.DefenseMultiplier,
                BonusDamage = dialogue.BonusDamage,
                BonusDefense = dialogue.BonusDefense,
                CriticalChance = dialogue.CriticalChance,
                HasRageBoost = dialogue.HasRageBoost,
                HasInsight = dialogue.HasInsight,
                BossDamageMultiplier = dialogue.BossDamageMultiplier,
                BossDefenseMultiplier = dialogue.BossDefenseMultiplier,
                BossConfused = dialogue.BossConfused,
                BossWeakened = dialogue.BossWeakened,
                ApplyPlayerModifiers = p => ApplyDialogueToPlayer(p, dialogue),
            };

            // Configure boss-specific party balance mechanics (v0.52.1)
            ConfigurePartyMechanics(ctx, boss.Type);

            ApplyDialogueToFixedDamage(ctx, player, dialogue);

            // Set divine armor reduction on the combat context so CombatEngine applies it
            ctx.DivineArmorReduction = DivineArmorReduction(boss.Type, player);

            // 1.3.5 (CT-2): a held counter records the god's blocked abilities for SelectBossAbility
            if (HoldsCounter(boss.Type, player))
                ctx.CounterBlockedAbilities = CounterBlockedAbilities(boss.Type);

            return new BossFight(monster, ctx);
        }

        /// <summary>
        /// Clear temporary player modifiers after boss combat
        /// </summary>
        private void ClearPlayerModifiers(Character player)
        {
            player.HasBloodlust = false;
            player.DodgeNextAttack = false;
            player.ClearSlotBonuses();   // 1.3.6 G4: the entries with the slots
            player.TempCritChanceBonus = 0;
        }

        /// <summary>
        /// Convert CombatResult from CombatEngine to BossEncounterResult
        /// </summary>
        private async Task<BossEncounterResult> ConvertToBossResult(
            CombatResult combatResult, OldGodBossData boss, bool wasSaved, TerminalEmulator terminal)
        {
            if (combatResult.MentalCollapseNotFought)
            {
                // v1.1.15: the fight was not entered (Mental 0): not fought, not fled; the room stays as it was
                terminal.WriteLine(Loc.Get("mental.collapse_before_fight"), "gray");
                return new BossEncounterResult
                {
                    Success = false,
                    Outcome = BossOutcome.NotFought,
                    God = boss.Type
                };
            }
            else if (combatResult.ShouldReturnToTemple)
            {
                // A resurrection is reported as PlayerEscaped. Keep the paid
                // destination and do not apply a second loss or grant a victory.
                return new BossEncounterResult
                {
                    Outcome = BossOutcome.PlayerDefeated,
                    God = boss.Type,
                    ShouldReturnToTemple = true
                };
            }
            else if (wasSaved)
            {
                return await HandleBossSaved(combatResult.Player, boss, terminal, inCombat: true);
            }
            else if (combatResult.Outcome == CombatOutcome.Victory)
            {
                bossDefeated = true;
                return await HandleBossDefeated(combatResult.Player, boss, terminal);
            }
            else if (combatResult.Outcome == CombatOutcome.PlayerEscaped)
            {
                return new BossEncounterResult
                {
                    Success = false,
                    Outcome = BossOutcome.Fled,
                    God = boss.Type
                };
            }
            else // PlayerDied
            {
                return await HandlePlayerDefeated(combatResult.Player, boss, terminal);
            }
        }

        // NOTE: The following old boss combat methods have been removed as combat now routes
        // through CombatEngine.PlayerVsMonsters() with BossCombatContext:
        // - DisplayCombatStatus (boss version)
        // - CheckPhaseTransition
        // - SpawnSpectralSoldiers
        // - GetPlayerAction
        // - PlayerAttack
        // - PlayerSpecialAttack
        // - GetDivineArmorReduction
        // - PlayerHeal
        // - AttemptToSaveBoss
        // - BossTurn
        // These are now handled by CombatEngine's standard combat loop with boss-specific hooks.

        /// <summary>
        /// 1.3.2: an alliance made in the dialogue. Noctura's alliance also hands over the Shadow Crown,
        /// through the call the saved and the defeated paths use, so the Void Key is reachable whichever
        /// way she is dealt with. Manwe drops no artifact, so his alliance grants none.
        /// </summary>
        private async Task<BossEncounterResult> HandleBossAllied(
            Character player, OldGodBossData boss, TerminalEmulator terminal)
        {
            StoryProgressionSystem.Instance.UpdateGodState(boss.Type, GodStatus.Allied);

            // 1.3.10: an alliance with Manwe is his saving; the objectives read manwe_saved
            if (boss.Type == OldGodType.Manwe)
                StoryProgressionSystem.Instance.SetStoryFlag("manwe_saved", true);

            if (boss.Type == OldGodType.Noctura)
            {
                terminal.WriteLine("");
                foreach (var row in UIHelper.WordWrap(Loc.Get("old_god.ally_gives_crown"), 77))
                    terminal.WriteLine($"  {row}", "bright_magenta");
                await Pacing.Wait(2000);
                await ArtifactSystem.Instance.CollectArtifact(player, boss.ArtifactDropped, terminal);
            }

            return new BossEncounterResult
            {
                Success = true,
                Outcome = BossOutcome.Allied,
                God = boss.Type,
                ApproachType = "allied"
            };
        }

        /// <summary>
        /// Handle boss being saved
        /// </summary>
        private async Task<BossEncounterResult> HandleBossSaved(
            Character player, OldGodBossData boss, TerminalEmulator terminal, bool inCombat = false)
        {
            terminal.Clear();
            terminal.WriteLine("");
            UIHelper.WriteBoxHeader(terminal, Loc.Get("old_god.header_saved", boss.LocName().ToUpper()), "bright_green", 63);
            terminal.WriteLine("");

            await Pacing.Wait(1500);

            terminal.WriteLine(Loc.Get("old_god.saved_darkness_lifts", boss.LocName()), "white");
            terminal.WriteLine($"  {Loc.Get("old_god.saved_seeing_world")}", "white");
            terminal.WriteLine("");

            foreach (var line in boss.LocSave())
            {
                PrintDialogueLine(terminal, line,"bright_cyan");
                await Pacing.Wait(300);
            }

            terminal.WriteLine("");

            // Update story state
            var story = StoryProgressionSystem.Instance;
            story.UpdateGodState(boss.Type, GodStatus.Saved);
            story.SetStoryFlag($"{boss.Type.ToString().ToLower()}_saved", true);

            // Award experience
            long xpReward = boss.Level * 1000;
            // v1.1.11: Team HQ Training only when the save ended a fight, not when spared in dialogue.
            if (inCombat) xpReward = TeamHQBonus.ApplyXP(player, xpReward);
            player.Experience += xpReward;
            terminal.WriteLine(Loc.Get("old_god.saved_xp", $"{xpReward:N0}"), "cyan");

            // Award chivalry — v0.57.12: paired movement
            AlignmentSystem.Instance.ChangeAndReport(player, 100, true, "old_god.saved", terminal, "bright_green");

            // Saved gods give their artifact as a gift (instead of looting from their corpse).
            // 1.3.2: Manwe has none of his own (his ArtifactDropped is unset), so a saved Manwe gives nothing
            if (boss.Type != OldGodType.Manwe)
            {
                terminal.WriteLine("");
                terminal.WriteLine($"  {Loc.Get("old_god.entrusts_relic", boss.LocName())}", "bright_magenta");
                await ArtifactSystem.Instance.CollectArtifact(player, boss.ArtifactDropped, terminal);
            }

            // Award thematic crafting materials (same as defeat)
            var thematicMaterial = GameConfig.CraftingMaterials.FirstOrDefault(
                m => m.ThematicGod == boss.Type.ToString());
            if (thematicMaterial != null)
            {
                player.AddMaterial(thematicMaterial.Id, 2);
                terminal.WriteLine("");
                terminal.SetColor(thematicMaterial.Color);
                UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("old_god.material_left_behind", boss.LocName(), thematicMaterial.LocName, 2));
                terminal.SetColor("gray");
                foreach (var row in thematicMaterial.QuotedDescriptionRows("  ")) terminal.WriteLine(row);
            }
            if (boss.DungeonFloor >= 50)
            {
                player.AddMaterial("heart_of_the_ocean", 1);
                terminal.SetColor("cyan");
                terminal.WriteLine($"  {Loc.Get("old_god.heart_of_ocean")}");
            }

            OnBossSaved?.Invoke(boss.Type);

            // Queue Stranger encounter after first Old God
            QueueStrangerOldGodEncounter(StrangerContextEvent.OldGodSaved);

            await terminal.PressAnyKey();

            // Moment of silence — let the gravity of salvation settle
            await UsurperRemake.UI.UIHelper.MomentOfSilence(terminal, 4000);

            return new BossEncounterResult
            {
                Success = true,
                Outcome = BossOutcome.Saved,
                God = boss.Type,
                XPGained = xpReward,
                ApproachType = activeCombatModifiers.ApproachType
            };
        }

        /// <summary>
        /// Handle boss being defeated
        /// </summary>
        private async Task<BossEncounterResult> HandleBossDefeated(
            Character player, OldGodBossData boss, TerminalEmulator terminal)
        {
            terminal.Clear();
            terminal.WriteLine("");
            UIHelper.WriteBoxHeader(terminal, Loc.Get("old_god.header_defeated", boss.LocName().ToUpper()), "bright_yellow", 63);
            terminal.WriteLine("");

            await Pacing.Wait(1500);

            foreach (var line in boss.LocDefeat())
            {
                PrintDialogueLine(terminal, line,boss.ThemeColor);
                await Pacing.Wait(1500); // Give players time to read each line
            }

            terminal.WriteLine("");
            await terminal.PressAnyKey();
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("old_god.defeated_fades", boss.LocName()), "white");
            terminal.WriteLine("");

            // 1.2.0 Temple gods: a Chosen follower's god, which echoes this Old God, speaks as it falls
            string? echoFall = OldGodEchoSystem.FallLine(player, boss.Type, boss.LocName());
            if (echoFall != null)
            {
                terminal.WriteLine(echoFall, "bright_yellow");
                terminal.WriteLine("");
                await Pacing.Wait(1500);
            }

            // Update story state
            var story = StoryProgressionSystem.Instance;
            story.UpdateGodState(boss.Type, GodStatus.Defeated);
            story.SetStoryFlag($"{boss.Type.ToString().ToLower()}_destroyed", true);

            // Award artifact (Manwe drops none — Void Key auto-triggers when 6 artifacts collected)
            if (boss.Type != OldGodType.Manwe)
            {
                await ArtifactSystem.Instance.CollectArtifact(player, boss.ArtifactDropped, terminal);
            }

            // Award thematic crafting materials
            var thematicMaterial = GameConfig.CraftingMaterials.FirstOrDefault(
                m => m.ThematicGod == boss.Type.ToString());
            if (thematicMaterial != null)
            {
                player.AddMaterial(thematicMaterial.Id, 2);
                terminal.WriteLine("");
                terminal.SetColor(thematicMaterial.Color);
                UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("old_god.defeated_crystallizes", thematicMaterial.LocName, 2));
                terminal.SetColor("gray");
                foreach (var row in thematicMaterial.QuotedDescriptionRows("  ")) terminal.WriteLine(row);
            }
            if (boss.DungeonFloor >= 50)
            {
                player.AddMaterial("heart_of_the_ocean", 1);
                terminal.SetColor("cyan");
                terminal.WriteLine($"  {Loc.Get("old_god.heart_of_ocean")}");
            }
            terminal.WriteLine("");

            // Award experience
            long xpReward = TeamHQBonus.ApplyXP(player, (long)boss.Level * GameConfig.OldGodDefeatXPPerLevel);
            player.Experience += xpReward;
            terminal.WriteLine(Loc.Get("old_god.defeated_xp", $"{xpReward:N0}"), "cyan");

            // Award gold
            int goldReward = boss.Level * GameConfig.OldGodDefeatGoldPerLevel;
            player.Gold += goldReward;
            terminal.WriteLine(Loc.Get("old_god.defeated_gold", $"{goldReward:N0}"), "yellow");

            // Fame from defeating an Old God
            player.Fame += 50;

            OnBossDefeated?.Invoke(boss.Type);

            // Queue Stranger encounter after first Old God
            QueueStrangerOldGodEncounter(StrangerContextEvent.OldGodDefeated);

            await terminal.PressAnyKey();

            // Moment of silence — the weight of a god's fall
            await UsurperRemake.UI.UIHelper.MomentOfSilence(terminal, 4000);

            // === NOCTURA BETRAYAL — Post-Manwe surprise boss fight ===
            if (boss.Type == OldGodType.Manwe && StoryProgressionSystem.Instance.HasStoryFlag("noctura_ally"))
            {
                // v0.57.16: wrap the betrayal in a try/catch. Player report: the betrayal
                // combat NRE'd mid-fight, so HandleNocturaBetrayal never returned, the
                // post-betrayal flags never got set, and the caller never got back to fire
                // the post-Manwe ending sequence. The player ended up immortal-soft-locked:
                // can't NG+, can't retrigger the encounter, no ending flag for the failsafe.
                // Now: any exception here treats the betrayal as "Noctura escaped with power"
                // (the loss outcome) and continues normally so the ending sequence fires.
                bool betrayalResult = false;
                try
                {
                    betrayalResult = await HandleNocturaBetrayal(player, terminal, dungeonTeammates);
                }
                catch (Exception ex)
                {
                    DebugLogger.Instance.LogError("BETRAYAL", $"HandleNocturaBetrayal crashed: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                    terminal.WriteLine("");
                    terminal.SetColor("dark_magenta");
                    terminal.WriteLine($"  {Loc.Get("old_god.noctura_escape_fracture")}");
                    terminal.WriteLine($"  {Loc.Get("old_god.noctura_escape_dissolves")}");
                    terminal.WriteLine($"  {Loc.Get("old_god.noctura_escape_for_now")}");
                    terminal.WriteLine("");
                    await terminal.PressAnyKey();
                    betrayalResult = false; // treat as escape
                }

                // Set story flags regardless of outcome
                story.SetStoryFlag("noctura_betrayed", true);
                story.SetStoryFlag("noctura_ally", false); // Alliance is over

                // Record in MetaProgression (persists across NG+ cycles)
                try { MetaProgressionSystem.Instance.RecordNocturaBetrayal(betrayalResult); }
                catch (Exception ex) { DebugLogger.Instance.LogWarning("BETRAYAL", $"RecordNocturaBetrayal failed: {ex.Message}"); }

                if (betrayalResult)
                {
                    // Player defeated Noctura
                    story.SetStoryFlag("noctura_betrayal_defeated", true);
                    story.UpdateGodState(OldGodType.Noctura, GodStatus.Defeated);
                }
                else
                {
                    // Noctura escaped with power
                    story.SetStoryFlag("noctura_escaped_with_power", true);
                }

                // The hero is gone for good (single player): Manwe fell, but no ending follows; the caller goes back to the first menu.
                if (GameEngine.HeroGoneForGood)
                {
                    return new BossEncounterResult
                    {
                        Success = false,
                        Outcome = BossOutcome.PlayerDefeated,
                        God = boss.Type
                    };
                }
            }

            return new BossEncounterResult
            {
                Success = true,
                Outcome = BossOutcome.Defeated,
                God = boss.Type,
                XPGained = xpReward,
                GoldGained = goldReward,
                ApproachType = activeCombatModifiers.ApproachType
            };
        }

        /// <summary>
        /// Handle the Noctura betrayal boss fight that triggers after defeating Manwe
        /// when the player previously allied with Noctura on floor 70.
        /// Returns true if player won, false if player lost.
        /// </summary>
        private async Task<bool> HandleNocturaBetrayal(Character player, TerminalEmulator terminal, List<Character>? teammates)
        {
            var betrayalData = OldGodsData.GetNocturaBetrayal();

            // Show betrayal intro
            terminal.Clear();
            terminal.WriteLine("");
            foreach (var line in betrayalData.LocIntro())
            {
                if (string.IsNullOrEmpty(line)) { terminal.WriteLine(""); continue; }
                terminal.SetColor(line.StartsWith("NOCTURA:") ? "dark_magenta" : "gray");
                terminal.WriteLine($"  {line}");
                await Pacing.Wait(1500);
            }

            await terminal.PressAnyKey();

            // 1.2.8: the Stranger's betrayal scene, once, before the fight; it catches its own failure
            await BetrayalSystem.Instance.RunStrangerRevelation(player, terminal);

            // Partial heal — Noctura wants a "fair" fight
            long healAmount = (player.MaxHP - player.HP) / 2;
            if (healAmount > 0)
            {
                player.HP += healAmount;
                terminal.SetColor("dark_magenta");
                terminal.WriteLine($"\n  {Loc.Get("old_god.noctura_shadow_heal", healAmount)}");
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("old_god.noctura_fair_fight")}");
                await Pacing.Wait(2000);
            }

            // v1.1.10: built by CreateBossMonster itself. It used to repeat that method's arithmetic
            // line for line (artifact scaling, base difficulty scale, the Strength and Defence
            // splits), which a later edit to one could silently leave behind in the other.
            var noctura = CreateBossMonster(betrayalData);

            // Run combat
            terminal.Clear();
            UIHelper.WriteBoxHeader(terminal, Loc.Get("old_god.noctura_betrayal_title"), "dark_magenta", 63);
            terminal.WriteLine("");

            var combatEngine = new CombatEngine(terminal);
            // v0.57.2: Noctura betrayal is an Old God fight — set BossContext so the
            // 75% teammate damage cap, spell immunity handling, and divine armor
            // protections all apply (same as the main Old God encounters).
            // v0.57.17: BossData = betrayalData was missing — without it, the round-2
            // phase transition (when player burst-damages the boss below 50% HP) hit
            // `ctx.BossData.Phase2Dialogue` → NPE → propagated past the inner
            // try/catch and hit the outermost LoadSaveByFileName handler with "Error
            // loading save: Object reference not set...". The regular boss path at
            // ~line 825 sets BossData; the betrayal path was missing it. Same data
            // reused, same scaling/dialogue/phase logic now applies.
            combatEngine.BossContext = BetrayalContext(betrayalData);
            // v1.1.15: a story fight, fought even at Mental 0 (Manwe's fight can end there): a refusal
            // would be recorded for good as Noctura escaping. The collapse follows it, from the location loop.
            var result = await combatEngine.PlayerVsMonsters(player, new List<Monster> { noctura }, teammates, storyFight: true);
            combatEngine.BossContext = null;

            if (result.Outcome == CombatOutcome.Victory)
            {
                // Show defeat dialogue
                terminal.Clear();
                terminal.WriteLine("");
                UIHelper.WriteBoxHeader(terminal, Loc.Get("old_god.noctura_shadow_falls_title"), "bright_magenta", 63);
                terminal.WriteLine("");

                foreach (var line in betrayalData.LocDefeat())
                {
                    if (string.IsNullOrEmpty(line)) { terminal.WriteLine(""); continue; }
                    terminal.SetColor(line.StartsWith("NOCTURA:") ? "dark_magenta" : "white");
                    terminal.WriteLine($"  {line}");
                    await Pacing.Wait(1500);
                }

                // Rewards
                long xpReward = TeamHQBonus.ApplyXP(player, 300000); // v1.1.11: Team HQ Training
                int goldReward = 100000;
                player.Experience += xpReward;
                player.Gold += goldReward;
                player.Fame += 100;

                terminal.WriteLine("");
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("old_god.noctura_xp_gained", $"{xpReward:N0}")}");
                terminal.SetColor("bright_yellow");
                terminal.WriteLine($"  {Loc.Get("old_god.noctura_gold_found", $"{goldReward:N0}")}");

                await terminal.PressAnyKey();
                return true;
            }
            else
            {
                if (GameEngine.HeroGoneForGood) return false;      // she speaks to one who lives on

                // Player lost — Noctura escapes with power
                terminal.Clear();
                terminal.WriteLine("");

                foreach (var line in betrayalData.LocLoss())
                {
                    if (string.IsNullOrEmpty(line)) { terminal.WriteLine(""); continue; }
                    terminal.SetColor(line.StartsWith("NOCTURA:") ? "dark_magenta" : "gray");
                    terminal.WriteLine($"  {line}");
                    await Pacing.Wait(1500);
                }

                player.HP = Math.Max(1, player.HP);

                await terminal.PressAnyKey();
                return false;
            }
        }

        /// <summary>
        /// 1.3.4: the context of Noctura's betrayal fight. It does not go through ConfigurePartyMechanics,
        /// so it sets its own DoomRounds: 0, as Noctura's own fight (the context's default is 3).
        /// </summary>
        internal static BossCombatContext BetrayalContext(OldGodBossData betrayalData) => new BossCombatContext
        {
            BossData = betrayalData,
            GodType = OldGodType.Noctura,
            AttacksPerRound = 1,
            CanSave = false,
            DoomRounds = 0,
        };

        /// <summary>
        /// Handle player being defeated
        /// </summary>
        private async Task<BossEncounterResult> HandlePlayerDefeated(
            Character player, OldGodBossData boss, TerminalEmulator terminal)
        {
            terminal.Clear();
            terminal.WriteLine("");
            UIHelper.WriteBoxHeader(terminal, Loc.Get("old_god.header_defeat"), "dark_red", 63);
            terminal.WriteLine("");

            await Pacing.Wait(1500);

            terminal.WriteLine(Loc.Get("old_god.defeat_hit_ground", boss.LocName()), "red");
            terminal.WriteLine("");

            terminal.WriteLine(Loc.Get("old_god.defeat_not_good_enough"), boss.ThemeColor);
            terminal.WriteLine("");

            await Pacing.Wait(2000);

            // v0.61.0 hotfix (issue #106): if CombatEngine.HandlePlayerDeath already ran
            // permadeath in this same fight (player was out of resurrections and got
            // erased by ExecutePermadeath), do NOT run the "you wake up battered but
            // alive" recovery. The character has just been deleted from the DB and the
            // session is in IsIntentionalExit mode. Printing the wake-up message and
            // restoring HP directly contradicts the permadeath cinematic the player
            // just saw, and leaves them in a zombie state in the dungeon until logout.
            // Short-circuit straight to the result struct instead.
            // In single player the death for good is the engine's own mark.
            if (UsurperRemake.Server.SessionContext.Current?.IsIntentionalExit == true || GameEngine.HeroGoneForGood)
            {
                return new BossEncounterResult
                {
                    Success = false,
                    Outcome = BossOutcome.PlayerDefeated,
                    God = boss.Type
                };
            }

            // Player doesn't die permanently in boss fights - they're sent back
            terminal.WriteLine($"  {Loc.Get("old_god.defeat_goes_dark")}", "gray");
            terminal.WriteLine($"  {Loc.Get("old_god.defeat_pulls_back")}", "bright_magenta");
            terminal.WriteLine("");
            terminal.WriteLine($"  {Loc.Get("old_god.defeat_wake_up")}", "white");

            player.HP = player.MaxHP / 4;
            player.ClearWoundsOnRevival();   // 1.3.24
            player.Experience = Math.Max(0, player.Experience - (boss.Level * 100));

            await terminal.PressAnyKey();

            return new BossEncounterResult
            {
                Success = false,
                Outcome = BossOutcome.PlayerDefeated,
                God = boss.Type
            };
        }

        #region Helper Methods

        /// <summary>
        /// Configure boss-specific party balance mechanics per Old God.
        /// Earlier bosses (Maelketh, Veloura) have lighter mechanics to teach the player.
        /// Later bosses (Noctura+) have full mechanics requiring balanced parties.
        /// </summary>
        private void ConfigureBossPartyMechanics(BossCombatContext ctx, OldGodType godType) => ConfigurePartyMechanics(ctx, godType);

        private static void ConfigurePartyMechanics(BossCombatContext ctx, OldGodType godType)
        {
            // All bosses get potion cooldown (teaches reliance on healers)
            ctx.PotionCooldownRounds = GameConfig.ModBossPotionCooldownRounds;

            switch (godType)
            {
                case OldGodType.Maelketh: // Floor 25 — Tutorial boss: enrage only
                    ctx.EnrageRound = 40;
                    ctx.DoomRounds = 0; // 1.3.4: Doom starts at Aurelion (the context's default is 3)
                    break;

                case OldGodType.Veloura: // Floor 40 — Introduces AoE (party damage spread)
                    ctx.EnrageRound = 35;
                    ctx.AoEFrequency = 4;
                    ctx.AoEDamage = 300;
                    ctx.AoEAbilityName = "old_god.ability.heartbreak_shatter";
                    ctx.DoomRounds = 0; // 1.3.4: no Doom before Aurelion
                    break;

                case OldGodType.Thorgrim: // Floor 55 — Introduces channeling (needs interrupter)
                    ctx.EnrageRound = 35;
                    ctx.AoEFrequency = 4;
                    ctx.AoEDamage = 500;
                    ctx.AoEAbilityName = "old_god.ability.gavel_of_judgment";
                    ctx.ChannelFrequency = 5;
                    ctx.ChannelAbilityName = "old_god.ability.final_verdict";
                    ctx.ChannelDamage = 1200;
                    ctx.DoomRounds = 0; // 1.3.4: no Doom before Aurelion
                    break;

                case OldGodType.Noctura: // Floor 70 — Introduces corruption (needs healer cleanse)
                    ctx.EnrageRound = 30;
                    ctx.AoEFrequency = 3;
                    ctx.AoEDamage = 700;
                    ctx.AoEAbilityName = "old_god.ability.shadow_tempest";
                    ctx.ChannelFrequency = 4;
                    ctx.ChannelAbilityName = "old_god.ability.manifest_oblivion";
                    ctx.ChannelDamage = 1800;
                    ctx.CorruptionDamagePerStack = 35;
                    ctx.HasPhysicalImmunityPhase = true; // Phase 2: physical immunity
                    ctx.DoomRounds = 0; // 1.3.4: no Doom before Aurelion (her betrayal row too)
                    break;

                case OldGodType.Aurelion: // The solo trial links Doom to each channel.
                    ctx.EnrageRound = 28;
                    ctx.AoEFrequency = 3;
                    ctx.AoEDamage = 900;
                    ctx.AoEAbilityName = "old_god.ability.solar_cataclysm";
                    ctx.ChannelFrequency = 4;
                    ctx.ChannelAbilityName = "old_god.ability.purifying_annihilation";
                    ctx.ChannelDamage = 2500;
                    ctx.CorruptionDamagePerStack = 45;
                    ctx.DoomRounds = 3;
                    ctx.HasMagicalImmunityPhase = true; // Phase 2: magical immunity
                    break;

                case OldGodType.Terravok: // Floor 95 — Full mechanics, tighter timers
                    ctx.EnrageRound = 25;
                    ctx.AoEFrequency = 2;
                    ctx.AoEDamage = 1200;
                    ctx.AoEAbilityName = "old_god.ability.world_breaker";
                    ctx.ChannelFrequency = 4;
                    ctx.ChannelAbilityName = "old_god.ability.tectonic_annihilation";
                    ctx.ChannelDamage = 3000;
                    ctx.CorruptionDamagePerStack = 55;
                    ctx.DoomRounds = 3;
                    ctx.HasPhysicalImmunityPhase = true; // Phase 2: physical immunity
                    break;

                case OldGodType.Manwe: // Floor 100 — Everything at maximum, tightest timers
                    ctx.EnrageRound = 25;
                    ctx.AoEFrequency = 2;
                    ctx.AoEDamage = 1500;
                    ctx.AoEAbilityName = "old_god.ability.creations_end";
                    ctx.ChannelFrequency = 3;
                    ctx.ChannelAbilityName = "old_god.ability.unmake_reality";
                    ctx.ChannelDamage = 4000;
                    ctx.CorruptionDamagePerStack = 70;
                    ctx.DoomRounds = 2; // Only 2 rounds! Must dispel fast
                    ctx.HasPhysicalImmunityPhase = true;
                    ctx.HasMagicalImmunityPhase = true; // Both immunities across phases
                    break;
            }
        }

        /// <summary>
        /// Calculate divine armor damage reduction for late-game Old Gods.
        /// 1.3.5 (CT-3): only the god's own counter enchant on the main or off hand removes it; any other weapon,
        /// enchanted or not, takes the full reduction.
        /// </summary>
        private double GetDivineArmorReduction(OldGodType godType, Character player) => DivineArmorReduction(godType, player);

        /// <summary>1.3.4: the divine armor for BuildBossFight; the instance method above stays for the wiki export, which reaches it by name.</summary>
        private static double DivineArmorReduction(OldGodType godType, Character player)
        {
            double baseReduction = godType switch
            {
                OldGodType.Aurelion => GameConfig.AurelionDivineShield,
                OldGodType.Terravok => GameConfig.TerravokStoneSkin,
                OldGodType.Manwe => GameConfig.ManweCreatorsWard,
                _ => 0
            };
            if (baseReduction <= 0) return 0;

            // 1.3.5 (CT-3): the matching counter removes it; the weapon name bypass and the plain-enchant halving are gone
            return HoldsCounter(godType, player) ? 0 : baseReduction;
        }

        /// <summary>1.3.5 (CT-2): the enchant kind code of a god's counter, "" for a god without one. The shop
        /// writes the same codes (MagicShopLocation.CounterKindCodes); a test pins the two together.</summary>
        internal static string CounterKindCode(OldGodType godType) => godType switch
        {
            OldGodType.Aurelion => "sunbane",
            OldGodType.Terravok => "stonebane",
            OldGodType.Manwe => "godbane",
            _ => ""
        };

        /// <summary>1.3.7: the share of an enchant item rider after a hit that reaches the foe. On Manwe himself the
        /// Creator's Ward stops GameConfig.ManweWardOnRiders of each rider (the weapon procs, Lifedrinker, Siphon, Boss
        /// Slayer, equipment Thorns), with the counter held or not: the counter lifts the ward from the strike only.
        /// 1.0 for every other foe, Manwe's summons and the other gods among them. Read only where the item is present.
        /// The share is rounded to 9 places, so 1.0 - 0.55 is 0.45 and 45 of a 100 point rider reaches him, not 44.</summary>
        internal static double ManweRiderShare(Monster? target) =>
            target != null && target.OldGod == OldGodType.Manwe ? Math.Round(1.0 - GameConfig.ManweWardOnRiders, 9) : 1.0;

        /// <summary>1.3.5 (CT-2): true when the player's main or off hand carries the god's counter code.</summary>
        internal static bool HoldsCounter(OldGodType godType, Character player)
        {
            string code = CounterKindCode(godType);
            if (code.Length == 0 || player == null) return false;
            foreach (var weapon in new[] { player.GetEquipment(EquipmentSlot.MainHand), player.GetEquipment(EquipmentSlot.OffHand) })
                if (weapon != null && weapon.GetEnchantedKinds().Contains(code)) return true;
            return false;
        }

        /// <summary>1.3.5 (CT-2): the abilities a held counter takes out of the god's turns; a drawn one becomes
        /// the god's plain strike.</summary>
        internal static IReadOnlyCollection<string> CounterBlockedAbilities(OldGodType godType) => godType switch
        {
            OldGodType.Aurelion => new[] { "Light's Embrace", "Sacrifice" },
            OldGodType.Terravok => new[] { "Stone Skin", "Entomb" },
            OldGodType.Manwe => new[] { "Word of Creation", "Time Stop" },
            _ => Array.Empty<string>()
        };

        /// <summary>1.3.5 (CT-2): the shop's tier name of a god's counter in the player's language, "" for a god
        /// without one.</summary>
        internal static string CounterTierName(OldGodType godType)
        {
            int i = Array.IndexOf(MagicShopLocation.CounterKindCodes, CounterKindCode(godType));
            return i < 0 ? "" : MagicShopLocation.TierName(MagicShopLocation.CounterTiers[i] - 1);
        }

        private string CenterText(string text, int width)
        {
            if (text.Length >= width) return text;
            int padding = (width - text.Length) / 2;
            return TextWidth.PadLeft(text, padding + text.Length).PadRight(width);
        }

        private string RenderHealthBar(double percent, int width)
        {
            if (GameConfig.ScreenReaderMode)
            {
                return $"{(int)(percent * 100)}%";
            }
            int filled = (int)(percent * width);
            return new string('█', filled) + new string('░', width - filled);
        }

        /// <summary>
        /// Print a single line of Old God dialogue with context-aware formatting.
        /// Lines starting with "GODNAME:" are spoken dialogue — printed as-is in the theme color.
        /// Lines starting with "> [" are player choice prompts — printed in bright_cyan.
        /// Empty lines pass through as blank lines.
        /// All other lines are narration/action — printed in italic *...* style in a softer color.
        /// </summary>
        public void PrintDialogueLine(TerminalEmulator term, string line, string themeColor)
        {
            if (string.IsNullOrEmpty(line))
            {
                term.WriteLine("");
                return;
            }

            // Spoken dialogue: "GODNAME: "..." " or "BOTH: ..." etc.
            bool isSpeech = System.Text.RegularExpressions.Regex.IsMatch(line, @"^[A-Z][A-Z ]+:");
            if (isSpeech)
            {
                term.SetColor(themeColor);
                term.WriteLine($"  {line}");
                return;
            }

            // Player choice prompt lines
            if (line.StartsWith("> ["))
            {
                term.SetColor("bright_cyan");
                term.WriteLine($"  {line}");
                return;
            }

            // Narration / action — wrap in *...* and use a slightly softer color
            term.SetColor("gray");
            term.WriteLine($"  *{line}*");
        }

        #endregion
    }

    #region Boss System Data Classes

    /// <summary>
    /// 1.3.4: the dialogue's combat modifiers as a value (the fields of OldGodBossSystem's CombatModifiers).
    /// None is every field at its default: no modifier.
    /// </summary>
    internal sealed record BossDialogue
    {
        public static readonly BossDialogue None = new();

        public double DamageMultiplier { get; init; } = 1.0;
        public double DefenseMultiplier { get; init; } = 1.0;
        public int BonusDamage { get; init; } = 0;
        public int BonusDefense { get; init; } = 0;
        public double CriticalChance { get; init; } = 0.05;
        public double CriticalMultiplier { get; init; } = 1.5;
        public bool HasRageBoost { get; init; } = false;
        public bool HasInsight { get; init; } = false;
        public double BossDamageMultiplier { get; init; } = 1.0;
        public double BossDefenseMultiplier { get; init; } = 1.0;
        public bool BossConfused { get; init; } = false;
        public bool BossWeakened { get; init; } = false;
        public string ApproachType { get; init; } = "neutral";
        public string? SpecialEffect { get; init; } = null;
    }

    /// <summary>1.3.4: a built Old God fight (OldGodBossSystem.BuildBossFight): the god and the context the engine reads.</summary>
    internal sealed class BossFight
    {
        public BossFight(Monster monster, BossCombatContext context) { Monster = monster; Context = context; }
        public Monster Monster { get; }
        public BossCombatContext Context { get; }
    }

    public enum BossOutcome
    {
        Defeated,
        Saved,
        Allied,
        Spared,
        PlayerDefeated,
        Fled,
        NotFought // v1.1.15: the fight was not entered for a Mental collapse; counts like no encounter
    }

    public class BossEncounterResult
    {
        public bool Success { get; set; }
        public BossOutcome Outcome { get; set; }
        public bool ShouldReturnToTemple { get; set; }
        public OldGodType God { get; set; }
        public long XPGained { get; set; }
        public int GoldGained { get; set; }
        public string ApproachType { get; set; } = "neutral";
    }

    #endregion
}
