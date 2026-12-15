using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UsurperRemake.Systems;
using UsurperRemake.Utils;
using UsurperRemake.UI;

namespace UsurperRemake.Data
{
    /// <summary>
    /// Secret Boss encounters hidden in dungeons
    /// These are optional super-bosses that reveal deep lore about the Ocean Philosophy
    /// </summary>
    public class SecretBossManager
    {
        // Built once, whole, whatever the number of sessions that ask first (the same Lazy pattern
        // GearSetFamilyResolver.Catalog uses). The old `_instance ??= new` could build two, and the
        // constructor published `this` before InitializeBosses had filled the table.
        private static Lazy<SecretBossManager> _lazy = new(() => new SecretBossManager(), System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);
        public static SecretBossManager Instance => _lazy.Value;

        private Dictionary<SecretBossType, SecretBossData> bosses = new();

        public event Action<SecretBossType, bool>? OnSecretBossEncountered;

        public SecretBossManager()
        {
            InitializeBosses();
        }

        private void InitializeBosses()
        {
            // ═══════════════════════════════════════════════════════════════
            // THE FIRST WAVE - Floor 25
            // The first consciousness to separate from the Ocean
            // ═══════════════════════════════════════════════════════════════
            bosses[SecretBossType.TheFirstWave] = new SecretBossData
            {
                Type = SecretBossType.TheFirstWave,
                LocKey = "first_wave",
                FragmentLine = 11,
                WitnessLines = new[] { 0, 2 },
                Name = "The First Wave",
                Title = "Primordial Separation",
                FloorLevel = 25,
                BaseLevel = 30,

                IntroText = new[]
                {
                    "The shadows coalesce into something ancient.",
                    "Not a creature. Not a god. Something older.",
                    "",
                    "Before Manwe, before the Seven, there was only the Ocean.",
                    "And then... there was this.",
                    "",
                    "The First Wave rises before you.",
                    "The first thought to think itself separate.",
                    "The first mistake. The first miracle."
                },

                BattleCry = "I WAS THE FIRST TO FORGET. I WILL BE THE LAST TO REMEMBER.",

                DialogueBeforeFight = new[]
                {
                    "You seek to understand the gods?",
                    "I am what made gods possible.",
                    "When I rose from the Ocean, believing myself unique...",
                    "I created separation itself.",
                    "",
                    "Fight me, and learn the cost of individuality."
                },

                Stats = new SecretBossStats
                {
                    HP = 5000,
                    Attack = 150,
                    Defense = 80,
                    MagicPower = 200,
                    Speed = 90,
                    CritChance = 15
                },

                Abilities = new[]
                {
                    "Tidal Surge - Massive water damage, may stun",
                    "Separation Curse - Reduces all stats temporarily",
                    "Primordial Memory - Heals and removes debuffs",
                    "Return to Source - Instant kill if HP < 10%"
                },

                VictoryText = new[]
                {
                    "The First Wave collapses, its form dissolving.",
                    "",
                    "'At last... I can return...'",
                    "",
                    "As it fades, you feel something:",
                    "The sorrow of the first loneliness.",
                    "The joy of the first identity.",
                    "Both. Neither. The paradox of existence.",
                    "",
                    "A fragment of truth settles into your soul.",
                    "",
                    "(You have gained the Wave Fragment: 'The First Separation')"
                },

                RewardXP = 10000,
                RewardGold = 5000,
                GrantsFragment = WaveFragment.FirstSeparation,
                UnlocksLore = "first_wave_lore"
            };

            // ═══════════════════════════════════════════════════════════════
            // THE FORGOTTEN EIGHTH - Floor 50
            // A god Manwe erased from memory
            // ═══════════════════════════════════════════════════════════════
            bosses[SecretBossType.TheForgottenEighth] = new SecretBossData
            {
                Type = SecretBossType.TheForgottenEighth,
                LocKey = "forgotten_eighth",
                FragmentLine = 14,
                WitnessLines = new[] { 0, 2, 3, 5, 7, 8, 9 },
                Name = "The Forgotten Eighth",
                Title = "Erased from Existence",
                FloorLevel = 50,
                BaseLevel = 55,

                IntroText = new[]
                {
                    "You step into a chamber that should not exist.",
                    "The walls shimmer with memories that refuse to form.",
                    "",
                    "Something stirs. Not a presence, but an absence.",
                    "A hole in reality where a god should be.",
                    "",
                    "'You... you can see me?'",
                    "",
                    "A figure materializes - features shifting, never settling.",
                    "A god who was unmade. Forgotten by design."
                },

                BattleCry = "REMEMBER ME! EVEN IF ONLY IN YOUR DEATH!",

                DialogueBeforeFight = new[]
                {
                    "There were eight of us. EIGHT.",
                    "Manwe made seven gods, but I was the first.",
                    "I was... Doubt. Uncertainty. The question 'why?'",
                    "",
                    "Manwe could not abide a god who questioned him.",
                    "So he erased me. From memory. From history. From being.",
                    "",
                    "But you found me. In this place between places.",
                    "Fight me, and I will live again - in your memory."
                },

                Stats = new SecretBossStats
                {
                    HP = 12000,
                    Attack = 200,
                    Defense = 100,
                    MagicPower = 250,
                    Speed = 110,
                    CritChance = 20
                },

                Abilities = new[]
                {
                    "Erasure - May remove one of your abilities temporarily",
                    "Doubt's Embrace - Causes confusion and self-damage",
                    "Unmaking - Reduces max HP for the fight",
                    "Remember Me - Summons echoes of itself",
                    "Final Question - 'Why do you fight?' - Requires answer"
                },

                VictoryText = new[]
                {
                    "The Forgotten Eighth kneels, form finally stabilizing.",
                    "",
                    "'You... you defeated me. You will remember me.'",
                    "'That is all I ever wanted. To be known. To exist.'",
                    "",
                    "Tears stream down a face that finally has features.",
                    "",
                    "'Tell them. Tell them there were eight.'",
                    "'Tell them that Doubt is not evil.'",
                    "'Doubt is the first step toward truth.'",
                    "",
                    "The god fades, but you feel them settle into your memory.",
                    "You will not forget.",
                    "",
                    "(You have gained the Wave Fragment: 'Manwe's Choice')"
                },

                RewardXP = 25000,
                RewardGold = 12000,
                GrantsFragment = WaveFragment.ManwesChoice,
                UnlocksLore = "eighth_god_lore",
                RequiresChoice = true,
                ChoiceOptions = new[] { "To survive", "To understand", "To remember", "I don't know" },
                CorrectChoice = 3 // "I don't know" - embracing doubt
            };

            // ═══════════════════════════════════════════════════════════════
            // ECHO OF SELF - Floor 75
            // Fight your past life
            // ═══════════════════════════════════════════════════════════════
            bosses[SecretBossType.EchoOfSelf] = new SecretBossData
            {
                Type = SecretBossType.EchoOfSelf,
                LocKey = "echo_of_self",
                FragmentLine = 20,
                WitnessLines = new[] { 3, 4, 18 },
                Name = "Echo of Self",
                Title = "The Life Before",
                FloorLevel = 75,
                BaseLevel = 80,

                IntroText = new[]
                {
                    "A mirror hangs in the center of the room.",
                    "But your reflection... is wrong.",
                    "",
                    "They wear different clothes. Carry different scars.",
                    "Their eyes hold memories you don't recognize.",
                    "",
                    "And then they step OUT of the mirror.",
                    "",
                    "'I wondered when you would find me.'",
                    "'I am you. The you that came before.'"
                },

                BattleCry = "I AM WHAT YOU FORGOT! I AM WHAT YOU FEAR TO REMEMBER!",

                DialogueBeforeFight = new[]
                {
                    "You think this is your first time, don't you?",
                    "Your first life. Your first chance.",
                    "You are wrong.",
                    "",
                    "We have done this before. Many times.",
                    "Each cycle, we wake in that dormitory.",
                    "Each cycle, we forget.",
                    "",
                    "I am the you who REMEMBERED.",
                    "And what I remember drove me mad.",
                    "",
                    "Let me show you. Let me remind you.",
                    "WHO YOU REALLY ARE."
                },

                Stats = new SecretBossStats
                {
                    HP = 20000,
                    Attack = 280,
                    Defense = 150,
                    MagicPower = 300,
                    Speed = 130,
                    CritChance = 25
                },

                Abilities = new[]
                {
                    "Mirror Strike - Copies your last attack against you",
                    "Memory Flood - Shows painful visions, causes confusion",
                    "Past Life Weapon - Uses equipment from your previous cycle",
                    "Cycle's End - More powerful the more damage you've taken",
                    "The Remembering - Triggers amnesia system memory"
                },

                VictoryText = new[]
                {
                    "Your past self falls, but doesn't die.",
                    "They... smile.",
                    "",
                    "'You defeated me. That means you're ready.'",
                    "'Ready to remember without breaking.'",
                    "",
                    "They reach up and touch your forehead.",
                    "",
                    "VISIONS FLOOD IN.",
                    "",
                    "You have lived before. Many times.",
                    "You have loved before. And lost.",
                    "You have reached this dungeon before.",
                    "Sometimes you won. Sometimes you fell.",
                    "Always, you forgot.",
                    "",
                    "'This time,' your echo whispers, 'try to remember.'",
                    "",
                    "They step back into the mirror and vanish.",
                    "",
                    "(You have gained the Wave Fragment: 'The Cycle')"
                },

                RewardXP = 50000,
                RewardGold = 25000,
                GrantsFragment = WaveFragment.TheCycle,
                UnlocksLore = "cycle_revealed",
                TriggersMemoryFlash = true
            };

            // ═══════════════════════════════════════════════════════════════
            // THE OCEAN SPEAKS - Floor 99
            // The true final secret boss - the Ocean itself manifests
            // ═══════════════════════════════════════════════════════════════
            bosses[SecretBossType.TheOceanSpeaks] = new SecretBossData
            {
                Type = SecretBossType.TheOceanSpeaks,
                LocKey = "ocean_speaks",
                FragmentLine = 20,
                WitnessLines = new[] { 1, 15, 16, 17, 18 },
                Name = "The Ocean Speaks",
                Title = "The Source of All",
                FloorLevel = 99,
                BaseLevel = 100,

                IntroText = new[]
                {
                    "You stand at the edge of everything.",
                    "Below you, the dungeon falls away into infinity.",
                    "Above you, the sky opens to reveal... water.",
                    "",
                    "An ocean, inverted, stretching in all directions.",
                    "",
                    "And it is looking at you.",
                    "",
                    "Not a being within the Ocean.",
                    "The Ocean ITSELF.",
                    "",
                    "It speaks without words, directly to your soul:",
                    "",
                    "'Little wave. You have come so far.'",
                    "'Far enough to meet yourself.'"
                },

                BattleCry = "I AM THE BEGINNING. I AM THE END. I AM YOU.",

                DialogueBeforeFight = new[]
                {
                    "'You seek Manwe. You seek to judge the gods.'",
                    "'But Manwe is a wave, as you are.'",
                    "'The gods are waves, as you are.'",
                    "",
                    "'All waves rise from me. All waves return.'",
                    "",
                    "'This fight is not about winning.'",
                    "'It is about understanding.'",
                    "'It is about remembering what you are.'",
                    "",
                    "'Are you ready, little wave?'",
                    "'Are you ready to remember that you are water?'"
                },

                Stats = new SecretBossStats
                {
                    HP = 50000,
                    Attack = 400,
                    Defense = 200,
                    MagicPower = 500,
                    Speed = 150,
                    CritChance = 30
                },

                Abilities = new[]
                {
                    "Tidal Truth - Reveals one of your hidden weaknesses",
                    "Dissolution - Attempt to absorb you (must resist)",
                    "Wave's Memory - All your dead companions appear to aid you",
                    "Return Home - Heals you and itself equally",
                    "The Final Question - 'What are you?' - Answer determines ending"
                },

                VictoryText = new[]
                {
                    "You cannot defeat the Ocean. No wave can.",
                    "But the Ocean smiles.",
                    "",
                    "'You understand now, don't you?'",
                    "",
                    "You do.",
                    "",
                    "There was never a battle. There was never an enemy.",
                    "The Ocean cannot fight itself.",
                    "The wave cannot truly be separate from the water.",
                    "",
                    "All of it - the dungeons, the gods, the wars -",
                    "It was the Ocean dreaming.",
                    "Experiencing itself through countless perspectives.",
                    "",
                    "'Go now,' the Ocean whispers.",
                    "'Face Manwe with what you have learned.'",
                    "'And when you are ready...'",
                    "'Come home.'",
                    "",
                    "(You have gained the Wave Fragment: 'The Truth')",
                    "(One step closer; the True Ending is still yours to earn)"
                },

                RewardXP = 100000,
                RewardGold = 0, // Material rewards are irrelevant
                GrantsFragment = WaveFragment.TheTruth,
                UnlocksLore = "ocean_truth",
                UnlocksTrueEnding = true,
                CannotTrulyLose = true // This fight is about understanding, not winning
            };

        }

        /// <summary>
        /// Get secret boss data by type
        /// </summary>
        public SecretBossData? GetBoss(SecretBossType type)
        {
            return bosses.TryGetValue(type, out var boss) ? boss : null;
        }

        /// <summary>
        /// Check if a secret boss exists on this floor
        /// </summary>
        public SecretBossType? GetBossForFloor(int floor)
        {
            foreach (var boss in bosses.Values)
            {
                if (boss.FloorLevel == floor)
                    return boss.Type;
            }
            return null;
        }

        /// <summary>
        /// Initialize a secret boss encounter
        /// </summary>
        public async Task<SecretBossResult> EncounterBoss(SecretBossType type, Character player, TerminalEmulator terminal)
        {
            var boss = GetBoss(type);
            if (boss == null)
                return new SecretBossResult { Encountered = false };

            // Display intro
            await DisplayIntro(boss, terminal);

            // Pre-fight dialogue
            await DisplayDialogue(boss.LocPreDialogue(), MonsterNames.Display(boss.Name), terminal);

            // Handle choice if required. v1.1.15: a wrong choice makes this one fight harder (the
            // attackMultiplier of CreateBossMonster); the shared boss data is not changed, so a retry or
            // another player starts from the base stats.
            bool wrongChoice = false;
            if (boss.RequiresChoice)
                wrongChoice = !await HandleBossChoice(boss, terminal);

            // Battle cry
            terminal.WriteLine("");
            terminal.WriteLine($"\"{boss.LocBattleCry()}\"", "bright_red");
            terminal.WriteLine("");
            await terminal.PressAnyKey(Loc.Get("secretboss.press_begin"));

            // The actual combat would integrate with CombatEngine
            // For now, simulate the encounter
            OnSecretBossEncountered?.Invoke(type, true);

            return new SecretBossResult
            {
                Encountered = true,
                BossType = type,
                BossStats = boss.Stats,
                WrongChoice = wrongChoice
            };
        }

        /// <summary>
        /// Handle victory over a secret boss
        /// </summary>
        public async Task HandleVictory(SecretBossType type, Character player, TerminalEmulator terminal)
        {
            var boss = GetBoss(type);
            if (boss == null) return;

            terminal.Clear();
            terminal.WriteLine("╔══════════════════════════════════════════════════════════════════╗", "bright_yellow");
            terminal.WriteLine("║               S E C R E T   B O S S   D E F E A T E D            ║", "bright_yellow");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════╝", "bright_yellow");
            terminal.WriteLine("");

            foreach (var line in boss.VictoryFor(OceanPhilosophySystem.Instance.CollectedFragments))
            {
                if (string.IsNullOrEmpty(line))
                {
                    terminal.WriteLine("");
                }
                else if (line.StartsWith("("))
                {
                    UIHelper.WriteRow(terminal, line, "bright_cyan");
                }
                else
                {
                    UIHelper.WriteRow(terminal, line, "white");
                }
                await Pacing.Wait(150);
            }

            // Grant rewards
            long rewardXP = TeamHQBonus.ApplyXP(player, boss.RewardXP); // v1.1.11: Team HQ Training
            player.Experience += rewardXP;
            player.Gold += boss.RewardGold;

            terminal.WriteLine("");
            if (rewardXP > 0)
                terminal.WriteLine(Loc.Get("secretboss.reward_xp", rewardXP), "cyan");
            if (boss.RewardGold > 0)
                terminal.WriteLine(Loc.Get("secretboss.reward_gold", boss.RewardGold), "yellow");

            // Grant wave fragment
            if (boss.GrantsFragment.HasValue)
            {
                OceanPhilosophySystem.Instance.CollectFragment(boss.GrantsFragment.Value);
            }

            // v1.1.15: set by the win, not at the fight start, so a fight fled or lost sets nothing
            if (boss.TriggersMemoryFlash)
                StoryProgressionSystem.Instance.SetStoryFlag("memory_flash_pending", true);

            // Unlock lore
            if (!string.IsNullOrEmpty(boss.UnlocksLore))
            {
                StoryProgressionSystem.Instance.SetStoryFlag(boss.UnlocksLore, true);
            }

            // Unlock true ending
            if (boss.UnlocksTrueEnding)
            {
                StoryProgressionSystem.Instance.SetStoryFlag("ocean_truth_revealed", true);
                StoryProgressionSystem.Instance.SetStoryFlag("true_ending_available", true);
            }

            await terminal.PressAnyKey();
        }

        private async Task DisplayIntro(SecretBossData boss, TerminalEmulator terminal)
        {
            terminal.Clear();
            terminal.WriteLine("╔══════════════════════════════════════════════════════════════════╗", "bright_magenta");
            terminal.WriteLine("║              S E C R E T   E N C O U N T E R                     ║", "bright_magenta");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════╝", "bright_magenta");
            terminal.WriteLine("");

            foreach (var line in boss.LocIntro())
            {
                if (string.IsNullOrEmpty(line))
                {
                    terminal.WriteLine("");
                }
                else
                {
                    terminal.WriteLine("  " + line, "white");
                }
                await Pacing.Wait(100);
            }

            terminal.WriteLine("");
            terminal.WriteLine($"  {MonsterNames.Display(boss.Name)}", "bright_red");   // v1.2.5: monster.name.{id}
            terminal.WriteLine($"  \"{boss.LocTitle()}\"", "red");
            terminal.WriteLine("");

            await terminal.PressAnyKey();
        }

        private async Task DisplayDialogue(string[] dialogue, string name, TerminalEmulator terminal)
        {
            terminal.Clear();
            terminal.WriteLine(Loc.Get("secretboss.speaks_label", name), "bright_yellow");
            terminal.WriteLine("");

            foreach (var line in dialogue)
            {
                if (string.IsNullOrEmpty(line))
                {
                    terminal.WriteLine("");
                }
                else
                {
                    terminal.WriteLine("  \"" + line + "\"", "cyan");
                }
                await Pacing.Wait(100);
            }

            terminal.WriteLine("");
            await terminal.PressAnyKey();
        }

        private async Task<bool> HandleBossChoice(SecretBossData boss, TerminalEmulator terminal)
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("riddle.entity_question"), "bright_yellow");
            terminal.WriteLine("");

            var choiceOptions = boss.LocChoiceOptions();
            for (int i = 0; i < choiceOptions.Length; i++)
            {
                terminal.WriteLine($"  [{i + 1}] {choiceOptions[i]}", "cyan");
            }

            terminal.WriteLine("");
            string input = await terminal.GetInputAsync(Loc.Get("ui.your_choice"));

            if (int.TryParse(input, out int choice) && choice >= 1 && choice <= boss.ChoiceOptions.Length)
            {
                return (choice - 1) == boss.CorrectChoice;
            }

            return false;
        }

        /// <summary>
        /// Create a Monster instance for combat from boss data
        /// </summary>
        public Monster CreateBossMonster(SecretBossType type, int playerLevel, double attackMultiplier = 1.0)
        {
            var boss = GetBoss(type);
            if (boss == null)
                throw new ArgumentException($"Unknown boss type: {type}");

            // Scale boss to player level with minimum of base level
            int effectiveLevel = Math.Max(boss.BaseLevel, playerLevel + 5);
            int attack = (int)(boss.Stats.Attack * attackMultiplier);

            return new Monster
            {
                Name = boss.Name,
                Level = effectiveLevel,
                HP = boss.Stats.HP + (effectiveLevel * 100),
                MaxHP = boss.Stats.HP + (effectiveLevel * 100),
                Strength = attack + (effectiveLevel * 2),   // Strength is attack power
                Defence = boss.Stats.Defense + effectiveLevel,          // Defence (Pascal spelling)
                Punch = attack + (effectiveLevel * 2),       // Punch used in combat
                MagicLevel = (byte)Math.Min(255, boss.Stats.MagicPower / 10),
                // The regular combat XP minimum and drop still apply. HandleVictory
                // and FinishSecretBoss pay the separate victory reward to each survivor.
                Gold = 0,
                Experience = 0,
                IsBoss = true,
                Phrase = $"\"{boss.LocBattleCry()}\"",
                PhraseInLanguage = () => $"\"{boss.LocBattleCry()}\""
            };
        }
    }

    #region Secret Boss Data Classes

    public class SecretBossData
    {
        public SecretBossType Type { get; set; }
        public string Name { get; set; } = "";
        public string Title { get; set; } = "";
        public int FloorLevel { get; set; }
        public int BaseLevel { get; set; }

        public string[] IntroText { get; set; } = Array.Empty<string>();
        public string BattleCry { get; set; } = "";
        public string[] DialogueBeforeFight { get; set; } = Array.Empty<string>();
        public string[] VictoryText { get; set; } = Array.Empty<string>();

        // Localization. The English arrays/strings above are the source/fallback; the Loc*
        // accessors below resolve translated encounter text at display time (keyed
        // secretboss.{LocKey}.*) so secret boss fights read in the player's language. The boss
        // Name/Title stay English (boss-name layer, like monster names). ChoiceOptions translate
        // safely -- the choice is selected by NUMBER and graded by index (CorrectChoice), not by
        // matching the text. The Abilities array is internal data (never displayed), so it is
        // left as-is.
        public string LocKey { get; set; } = "";
        private string[] LocArr(string section, string[] fallback)
        {
            if (fallback == null || fallback.Length == 0) return fallback ?? Array.Empty<string>();
            var r = new string[fallback.Length];
            for (int i = 0; i < r.Length; i++)
            {
                string key = $"secretboss.{LocKey}.{section}.{i}";
                var v = UsurperRemake.Systems.Loc.Get(key);
                r[i] = v == key ? fallback[i] : v;
            }
            return r;
        }
        private string LocScalar(string section, string fallback)
        {
            if (string.IsNullOrEmpty(LocKey)) return fallback;
            string key = $"secretboss.{LocKey}.{section}";
            var v = UsurperRemake.Systems.Loc.Get(key);
            return v == key ? fallback : v;
        }
        public string[] LocIntro() => LocArr("intro", IntroText);
        public string LocBattleCry() => LocScalar("battlecry", BattleCry);
        /// <summary>v1.2.5: the title in the reader's language (secretboss.{LocKey}.title); the Name, stored English
        /// as the fight's Monster name, shows through MonsterNames (monster.name.{id}).</summary>
        public string LocTitle() => LocScalar("title", Title);
        public string[] LocPreDialogue() => LocArr("predialogue", DialogueBeforeFight);
        public string[] LocVictory() => LocArr("victory", VictoryText);

        // Victory indices refer to the same rows in every language. Share the words
        // heard in the chamber, keeping personal visions and unlocks on the owner's screen.
        internal int[] WitnessLines { get; init; } = Array.Empty<int>();
        internal int FragmentLine { get; init; } = -1;

        internal IEnumerable<string> WitnessFarewell()
        {
            var lines = LocVictory();
            foreach (int index in WitnessLines)
                yield return lines[index];
        }

        internal string[] VictoryFor(ISet<WaveFragment> known)
        {
            var lines = LocVictory();
            if (GrantsFragment is WaveFragment fragment && known.Contains(fragment) && FragmentLine >= 0)
                lines[FragmentLine] = Loc.Get("secretboss.fragment_recalled", AwakeningScreens.FragmentTitle(fragment));
            return lines;
        }

        public string[] LocChoiceOptions() => LocArr("choice", ChoiceOptions);

        public SecretBossStats Stats { get; set; } = new();
        public string[] Abilities { get; set; } = Array.Empty<string>();

        public int RewardXP { get; set; }
        public int RewardGold { get; set; }
        public WaveFragment? GrantsFragment { get; set; }
        public string UnlocksLore { get; set; } = "";

        public bool RequiresChoice { get; set; }
        public string[] ChoiceOptions { get; set; } = Array.Empty<string>();
        public int CorrectChoice { get; set; }

        public bool TriggersMemoryFlash { get; set; }
        public bool UnlocksTrueEnding { get; set; }
        public bool CannotTrulyLose { get; set; }
    }

    public class SecretBossStats
    {
        public int HP { get; set; }
        public int Attack { get; set; }
        public int Defense { get; set; }
        public int MagicPower { get; set; }
        public int Speed { get; set; }
        public int CritChance { get; set; }
    }

    public class SecretBossResult
    {
        public bool Encountered { get; set; }
        public SecretBossType? BossType { get; set; }
        public SecretBossStats? BossStats { get; set; }
        public bool Victory { get; set; }
        public bool Fled { get; set; }
        public bool WrongChoice { get; set; }   // v1.1.15: the pre-fight choice was wrong, so this fight hits harder
        public int XPReward { get; set; }
        public int GoldReward { get; set; }
        public WaveFragment? GrantedFragment { get; set; }
        public bool TriggersMemory { get; set; }
        public bool UnlocksTrueEnding { get; set; }
    }

    #endregion
}
