using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake.UI;
using UsurperRemake.Utils;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Artifact System - Manages the seven divine artifacts needed to defeat the Old Gods
    /// Each artifact grants unique powers and is required for specific endings
    /// </summary>
    public class ArtifactSystem
    {
        private static ArtifactSystem? instance;
        public static ArtifactSystem Instance => instance ??= new ArtifactSystem();

        private Dictionary<ArtifactType, ArtifactData> artifacts = new();

        public event Action<ArtifactType>? OnArtifactCollected;
        public event Action? OnAllArtifactsCollected;

        public ArtifactSystem()
        {
            InitializeArtifacts();
        }

        /// <summary>
        /// Initialize all artifact data
        /// </summary>
        private void InitializeArtifacts()
        {
            // The Creator's Eye - Dropped by Maelketh (or found after defeating him)
            artifacts[ArtifactType.CreatorsEye] = new ArtifactData
            {
                Type = ArtifactType.CreatorsEye,
                Name = "The Creator's Eye",
                Description = "A crystalline orb that sees through all illusions and reveals hidden truths.",
                LoreText = new[]
                {
                    "Forged from the first light of creation, this artifact",
                    "was Manwe's gift to mortals - the ability to perceive truth.",
                    "It was corrupted by Maelketh, who used it to anticipate",
                    "every attack, every strategy, every hope of his enemies.",
                    "",
                    "Now cleansed, it grants the bearer insight beyond mortal ken."
                },
                ObtainedFrom = "Maelketh, God of War",
                DungeonFloor = 25,
                RequiredLevel = 30,
                StatBonuses = new Dictionary<string, int>
                {
                    { "Wisdom", 25 },
                    { "Intelligence", 20 },
                    { "Dexterity", 15 }
                },
                SpecialAbility = $"True Sight adds up to {GameConfig.CreatorsEyeCritBonus} percentage points to your critical hit chance. The bonus doubles against Manwe if you have the Void Key.",
                IconColor = "bright_yellow"
            };

            // The Soulweaver's Loom - Can save Veloura
            artifacts[ArtifactType.SoulweaversLoom] = new ArtifactData
            {
                Type = ArtifactType.SoulweaversLoom,
                Name = "The Soulweaver's Loom",
                Description = "A delicate device that can untangle even the most corrupted souls.",
                LoreText = new[]
                {
                    "Before time had meaning, the Soulweaver's Loom shaped",
                    "the very essence of being. With it, destinies were written",
                    "and rewritten, souls crafted and refined.",
                    "",
                    "Veloura found it in the ruins of a forgotten age and",
                    "tried to use it to heal her own fractured heart. But the",
                    "Loom's power is a double-edged thread -- it bound her",
                    "corruption even deeper, trapping her in an endless loop",
                    "of longing. Only by freeing her could the Loom be claimed."
                },
                ObtainedFrom = "Veloura's Domain (Floor 40)",
                DungeonFloor = 40,
                RequiredLevel = 45,
                StatBonuses = new Dictionary<string, int>
                {
                    { "Charisma", 30 },
                    { "Wisdom", 20 },
                    { "MaxMana", 100 }
                },
                SpecialAbility = "Soul Mending - Can attempt to save corrupted gods instead of destroying them. Heals 25% HP after each battle.",
                IconColor = "bright_magenta"
            };

            // The Scales of Absolute Law - From Thorgrim
            artifacts[ArtifactType.ScalesOfLaw] = new ArtifactData
            {
                Type = ArtifactType.ScalesOfLaw,
                Name = "The Scales of Absolute Law",
                Description = "Perfect balance made manifest. Weighs all actions against cosmic justice.",
                LoreText = new[]
                {
                    "Thorgrim carried these scales for ten thousand years,",
                    "using them to judge all who stood before him.",
                    "But the scales were never meant for a god.",
                    "",
                    "In mortal hands, they restore the original purpose:",
                    "to ensure that power serves justice, not the reverse.",
                    "With them, even the mightiest must answer for their deeds."
                },
                ObtainedFrom = "Thorgrim, God of Law",
                DungeonFloor = 50,
                RequiredLevel = 55,
                StatBonuses = new Dictionary<string, int>
                {
                    { "Defence", 25 },
                    { "Wisdom", 15 },
                    { "Stamina", 20 }
                },
                SpecialAbility = "Karmic Balance - Enemies deal reduced damage based on their 'evil' level. Reflects 15% of damage taken.",
                IconColor = "gray"
            };

            // The Shadow Crown - From Noctura (if allied) or her defeat
            artifacts[ArtifactType.ShadowCrown] = new ArtifactData
            {
                Type = ArtifactType.ShadowCrown,
                Name = "The Shadow Crown",
                Description = "A crown of living darkness that grants dominion over shadow.",
                LoreText = new[]
                {
                    "Noctura wove this crown from the spaces between stars,",
                    "from the darkness that existed before light was born.",
                    "It grants its wearer power over shadow itself.",
                    "",
                    "But beware: the crown does not distinguish between",
                    "the shadows outside and the shadows within.",
                    "Wear it long enough, and the darkness becomes you."
                },
                ObtainedFrom = "Noctura, Goddess of Shadows",
                DungeonFloor = 60,
                RequiredLevel = 65,
                StatBonuses = new Dictionary<string, int>
                {
                    { "Agility", 30 },
                    { "Dexterity", 25 },
                    { "Darkness", 100 }
                },
                SpecialAbility = "Shadow Step - 30% chance to dodge any attack. Can strike twice per round. -50 Chivalry cap.",
                IconColor = "dark_magenta"
            };

            // The Sunforged Blade - From Aurelion
            artifacts[ArtifactType.SunforgedBlade] = new ArtifactData
            {
                Type = ArtifactType.SunforgedBlade,
                Name = "The Sunforged Blade",
                Description = "A weapon of pure radiance, burning with the light of creation.",
                LoreText = new[]
                {
                    "Aurelion forged this blade from captured sunlight,",
                    "intending it to be a beacon of hope in dark times.",
                    "But Manwe twisted its purpose, making it a weapon",
                    "of blinding, merciless judgment.",
                    "",
                    "Freed from corruption, the blade remembers its purpose:",
                    "to illuminate, to protect, to inspire."
                },
                ObtainedFrom = "Aurelion, God of Light",
                DungeonFloor = 70,
                RequiredLevel = 75,
                StatBonuses = new Dictionary<string, int>
                {
                    { "Strength", 35 },
                    { "Chivalry", 100 },
                    { "WeapPow", 50 }
                },
                SpecialAbility = "Radiant Strike - +100% damage vs undead and demons. Attacks cannot miss. Heals allies for 10% of damage dealt.",
                IconColor = "bright_yellow"
            };

            // The Worldstone - From Terravok
            artifacts[ArtifactType.Worldstone] = new ArtifactData
            {
                Type = ArtifactType.Worldstone,
                Name = "The Worldstone",
                Description = "The heart of the earth itself, pulsing with primordial power.",
                LoreText = new[]
                {
                    "When the world was young, Terravok placed his heart",
                    "at the core of creation, giving life to stone and soil.",
                    "The Worldstone is that heart, given form.",
                    "",
                    "With it, one commands the very earth.",
                    "Mountains bow. Chasms open. The land itself fights",
                    "for the one who holds the Worldstone."
                },
                ObtainedFrom = "Terravok, God of Earth",
                DungeonFloor = 80,
                RequiredLevel = 85,
                StatBonuses = new Dictionary<string, int>
                {
                    { "Stamina", 50 },
                    { "Defence", 40 },
                    { "MaxHP", 500 }
                },
                SpecialAbility = "Earth's Embrace: Take 50% reduced damage (75% against Manwe while you hold the Void Key). Manwe's Creation's End deals heavy damage instead of killing you outright.",
                IconColor = "dark_green"
            };

            // The Void Key - Required to face Manwe
            artifacts[ArtifactType.VoidKey] = new ArtifactData
            {
                Type = ArtifactType.VoidKey,
                Name = "The Void Key",
                Description = "The final artifact. Opens the way to the Creator's prison.",
                LoreText = new[]
                {
                    "This key was forged from the moment before existence,",
                    "from the void that preceded all creation.",
                    "It unlocks not doors, but possibilities.",
                    "",
                    "Only when all six other artifacts are gathered,",
                    "only when all six Old Gods have been faced,",
                    "will the Void Key reveal itself.",
                    "",
                    "And then... you may challenge the Creator himself."
                },
                ObtainedFrom = "Appears when all other artifacts are collected",
                DungeonFloor = 100,
                RequiredLevel = 95,
                StatBonuses = new Dictionary<string, int>
                {
                    { "AllStats", 20 }
                },
                SpecialAbility = "Void Gate - Grants access to Manwe's Prison. All other artifact powers are doubled during the final battle.",
                IconColor = "white"
            };

            // GD.Print($"[Artifacts] Initialized {artifacts.Count} divine artifacts");
        }

        /// <summary>
        /// Get artifact data by type
        /// </summary>
        public ArtifactData? GetArtifact(ArtifactType type)
        {
            return artifacts.TryGetValue(type, out var artifact) ? artifact : null;
        }

        /// <summary>
        /// Get all artifacts
        /// </summary>
        public IEnumerable<ArtifactData> GetAllArtifacts()
        {
            return artifacts.Values;
        }

        /// <summary>
        /// Collect an artifact for the player
        /// </summary>
        public async Task<bool> CollectArtifact(Character player, ArtifactType type, TerminalEmulator terminal)
        {
            if (!artifacts.TryGetValue(type, out var artifact))
            {
                return false;
            }

            var story = StoryProgressionSystem.Instance;

            if (story.CollectedArtifacts.Contains(type))
            {
                terminal.WriteLine(Loc.Get("artifact.already_possess", artifact.LocName()), "yellow");
                return false;
            }

            // Display artifact collection sequence
            await DisplayArtifactCollection(artifact, terminal);

            // Add to story progression
            story.CollectArtifact(type);

            // Track archetype - Artifacts are Explorer/Sage items
            ArchetypeTracker.Instance.RecordArtifactCollected();

            // Apply stat bonuses
            ApplyArtifactBonuses(player, artifact);

            OnArtifactCollected?.Invoke(type);

            // Check if all artifacts collected
            if (story.CollectedArtifacts.Count >= 6 && !story.CollectedArtifacts.Contains(ArtifactType.VoidKey))
            {
                // Trigger Void Key appearance
                await TriggerVoidKeyAppearance(player, terminal);
            }

            if (story.CollectedArtifacts.Count >= 7)
            {
                OnAllArtifactsCollected?.Invoke();
            }

            return true;
        }

        /// <summary>
        /// Display the artifact collection sequence
        /// </summary>
        private async Task DisplayArtifactCollection(ArtifactData artifact, TerminalEmulator terminal)
        {
            terminal.Clear();
            terminal.WriteLine("");
            UIHelper.WriteBoxHeader(terminal, Loc.Get("artifact.header_acquired"), artifact.IconColor, 67);
            terminal.WriteLine("");

            await Pacing.Wait(500);

            terminal.WriteLine($"  {artifact.LocName()}", "bright_white");
            terminal.WriteLine("");

            await Pacing.Wait(300);

            // v1.2.5: the text through artifact.{id}.* keys, each row wrapped to fit 79 columns
            foreach (var row in UIHelper.WordWrap($"\"{artifact.LocDescription()}\"", 77))
                terminal.WriteLine($"  {row}", "cyan");
            terminal.WriteLine("");

            await Pacing.Wait(500);

            terminal.WriteLine($"  --- {Loc.Get("artifact.lore")} ---", "dark_cyan");
            foreach (var line in artifact.LocLore())
            {
                foreach (var row in line.Length == 0 ? new List<string> { "" } : UIHelper.WordWrap(line, 77))
                    terminal.WriteLine(row.Length == 0 ? "" : $"  {row}", "white");
                await Pacing.Wait(100);
            }
            terminal.WriteLine("");

            await Pacing.Wait(500);

            terminal.WriteLine($"  --- {Loc.Get("artifact.powers_granted")} ---", "bright_green");
            foreach (var (stat, amount) in DisplayGrants(artifact, MetaProgressionSystem.Instance.GetArtifactMultiplier()))
            {
                UIHelper.WriteRow(terminal, $"  {amount:+#;-#;0} {ArtifactData.StatLabel(stat)}", "green");
                await Pacing.Wait(100);
            }
            terminal.WriteLine("");
            foreach (var row in UIHelper.WordWrap($"{Loc.Get("artifact.special")}: {artifact.LocAbility()}", 77))
                terminal.WriteLine($"  {row}", "bright_yellow");
            terminal.WriteLine("");

            await terminal.PressAnyKey();
        }

        /// <summary>
        /// Apply artifact stat bonuses to player. 1.2.0: the stats are lasting grants to the Base
        /// fields (GrantPermanentStats), so they survive the fight-start recalc, equipment changes,
        /// level-ups and a save. Weapon power, Chivalry and Darkness were always kept.
        /// </summary>
        private void ApplyArtifactBonuses(Character player, ArtifactData artifact)
        {
            // Artifact Hunter NG+ perk: +50% artifact stat bonuses
            float artifactMult = MetaProgressionSystem.Instance.GetArtifactMultiplier();

            var grants = ArtifactStatGrants(artifact, artifactMult);
            if (grants.Length > 0) player.GrantPermanentStats(grants);
            // The Max HP and Max Mana an artifact grants also fill the pools by the same amount
            foreach (var (stat, amount) in grants)
            {
                if (stat == StatKind.MaxHP) player.HP = Math.Min(player.MaxHP, player.HP + amount);
                else if (stat == StatKind.MaxMana) player.Mana = Math.Min(player.MaxMana, player.Mana + amount);
            }

            foreach (var bonus in artifact.StatBonuses)
            {
                int scaledValue = (int)(bonus.Value * artifactMult);
                switch (bonus.Key.ToLower())
                {
                    case "weappow":
                        player.BonusWeapPow += scaledValue;
                        break;
                    case "chivalry":
                        player.Chivalry += scaledValue;
                        break;
                    case "darkness":
                        player.Darkness += scaledValue;
                        break;
                }
            }

            player.RecalculateStats();
        }

        /// <summary>
        /// 1.2.0: the stat part of an artifact's bonuses as lasting grants, scaled by
        /// <paramref name="mult"/>. Intelligence is split into Wisdom and Dexterity halves and
        /// AllStats covers seven attributes, as the collection code always intended. Weapon power,
        /// Chivalry and Darkness are not stats here; they are saved fields that were never lost.
        /// </summary>
        // Show each final stat once, after the same per-source rounding and
        // conversion used by the award and the one-time save migration.
        internal static IEnumerable<(string Stat, long Amount)> DisplayGrants(ArtifactData artifact, float mult)
        {
            foreach (var group in ArtifactStatGrants(artifact, mult).GroupBy(grant => grant.stat))
                yield return (group.Key.ToString(), group.Sum(grant => grant.amount));

            // These three are awarded separately from permanent stats.
            foreach (var (key, value) in artifact.StatBonuses)
                if (key is "WeapPow" or "Chivalry" or "Darkness")
                    yield return (key, (int)(value * mult));
        }

        internal static (StatKind stat, long amount)[] ArtifactStatGrants(ArtifactData artifact, float mult)
        {
            var grants = new List<(StatKind, long)>();
            foreach (var bonus in artifact.StatBonuses)
            {
                int v = (int)(bonus.Value * mult);
                switch (bonus.Key.ToLower())
                {
                    case "strength": grants.Add((StatKind.Strength, v)); break;
                    case "defence": grants.Add((StatKind.Defence, v)); break;
                    case "stamina": grants.Add((StatKind.Stamina, v)); break;
                    case "agility": grants.Add((StatKind.Agility, v)); break;
                    case "charisma": grants.Add((StatKind.Charisma, v)); break;
                    case "dexterity": grants.Add((StatKind.Dexterity, v)); break;
                    case "wisdom": grants.Add((StatKind.Wisdom, v)); break;
                    case "intelligence":
                        grants.Add((StatKind.Wisdom, v / 2));
                        grants.Add((StatKind.Dexterity, v / 2));
                        break;
                    case "maxhp": grants.Add((StatKind.MaxHP, v)); break;
                    case "maxmana": grants.Add((StatKind.MaxMana, v)); break;
                    case "allstats":
                        foreach (var s in new[] { StatKind.Strength, StatKind.Defence, StatKind.Stamina, StatKind.Agility,
                                                  StatKind.Charisma, StatKind.Dexterity, StatKind.Wisdom })
                            grants.Add((s, v));
                        break;
                }
            }
            return grants.ToArray();
        }

        /// <summary>
        /// 1.2.0: collects an artifact without the collection screen (the Old God defeat result) and
        /// grants its bonuses the same way as every other way of collecting. Nothing happens when the
        /// artifact is already held, so a second call never grants twice.
        /// </summary>
        public bool GrantArtifactIfMissing(Character player, ArtifactType type)
        {
            if (!artifacts.TryGetValue(type, out var artifact)) return false;
            var story = StoryProgressionSystem.Instance;
            if (story.CollectedArtifacts.Contains(type)) return false;
            story.CollectArtifact(type);
            ApplyArtifactBonuses(player, artifact);
            OnArtifactCollected?.Invoke(type);
            return true;
        }

        /// <summary>
        /// 1.3.2 one-time load grant. Before 1.3.2 an alliance with Noctura handed over no artifact, so a
        /// save allied with her lacks the Shadow Crown. Read from the save being loaded: with noctura_ally
        /// set and the Crown not in its collected list, the Crown is granted with GrantArtifactIfMissing
        /// (the list and its lasting stats, no screen). The next save holds the Crown, so a second load
        /// grants nothing. Returns true when it granted.
        /// </summary>
        public static bool GrantNocturaAllianceCrown(Character player, StorySystemsData? savedStory)
        {
            if (player == null || savedStory == null) return false;
            if (savedStory.StoryFlags == null || !savedStory.StoryFlags.TryGetValue("noctura_ally", out bool allied) || !allied)
                return false;
            if (savedStory.CollectedArtifacts != null && savedStory.CollectedArtifacts.Contains((int)ArtifactType.ShadowCrown))
                return false;
            return Instance.GrantArtifactIfMissing(player, ArtifactType.ShadowCrown);
        }

        /// <summary>
        /// 1.2.0 one-time login restore. Before 1.2.0 an artifact's stats were wiped by the
        /// recalculation at the end of ApplyArtifactBonuses, so no save holds them. For a character
        /// loaded from such a save (ArtifactStatsApplied false) this grants the stats of every artifact
        /// in the saved collected list once, then sets the flag. Weapon power, Chivalry, Darkness and
        /// the pools are not touched: those were kept at collection. Returns true when it ran.
        /// </summary>
        public static bool RestoreMissingArtifactStats(Character player, IEnumerable<int>? savedCollected, float? multOverride = null)
        {
            if (player == null || player.ArtifactStatsApplied) return false;
            float mult = multOverride ?? MetaProgressionSystem.Instance.GetArtifactMultiplier();
            var grants = new List<(StatKind, long)>();
            foreach (var type in (savedCollected ?? Enumerable.Empty<int>()).Distinct().Select(i => (ArtifactType)i))
            {
                var artifact = Instance.GetArtifact(type);
                if (artifact != null) grants.AddRange(ArtifactStatGrants(artifact, mult));
            }
            if (grants.Count > 0)
            {
                long hp = player.HP, mana = player.Mana;
                player.GrantPermanentStats(grants.ToArray());
                player.HP = Math.Min(hp, player.MaxHP);
                player.Mana = Math.Min(mana, player.MaxMana);
            }
            player.ArtifactStatsApplied = true;
            return true;
        }

        /// <summary>
        /// 1.3.2: run at every location entry. With six or more artifacts and no Void Key (an allied
        /// save given the Shadow Crown at load, which shows no screen) the Void Key appears on this
        /// terminal. Stateless: the held Void Key stops it from running again. Reads only this
        /// session's story. Returns true when it ran.
        /// </summary>
        public async Task<bool> CheckVoidKeyOnEntry(Character player, TerminalEmulator terminal)
        {
            if (player == null || terminal == null) return false;
            var story = StoryProgressionSystem.Instance;
            if (story.CollectedArtifacts.Count < 6 || story.CollectedArtifacts.Contains(ArtifactType.VoidKey)) return false;
            await TriggerVoidKeyAppearance(player, terminal);
            return true;
        }

        /// <summary>
        /// Trigger the appearance of the Void Key
        /// </summary>
        private async Task TriggerVoidKeyAppearance(Character player, TerminalEmulator terminal)
        {
            terminal.Clear();
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("artifact.stirs_depths"), "dark_magenta");
            await Pacing.Wait(2000);

            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("artifact.artifacts_resonate"), "bright_cyan");
            await Pacing.Wait(1500);

            terminal.WriteLine(Loc.Get("artifact.light_shadow_dance"), "white");
            await Pacing.Wait(1500);

            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("artifact.tear_opens"), "bright_magenta");
            await Pacing.Wait(2000);

            terminal.WriteLine("");
            UIHelper.WriteBoxHeader(terminal, Loc.Get("artifact.header_void_key"), "white", 67);
            terminal.WriteLine("");

            await Pacing.Wait(1000);

            terminal.WriteLine(Loc.Get("artifact.void_key_desc1"), "white");
            terminal.WriteLine(Loc.Get("artifact.void_key_desc2"), "white");
            terminal.WriteLine(Loc.Get("artifact.void_key_desc3"), "white");
            terminal.WriteLine("");

            terminal.WriteLine(Loc.Get("artifact.way_is_open"), "bright_yellow");
            terminal.WriteLine(Loc.Get("artifact.voice_whispers"), "gray");
            terminal.WriteLine("");

            terminal.WriteLine(Loc.Get("artifact.seek_prison"), "bright_yellow");
            terminal.WriteLine(Loc.Get("artifact.journey_end"), "bright_yellow");
            terminal.WriteLine("");

            // Collect the Void Key
            StoryProgressionSystem.Instance.CollectArtifact(ArtifactType.VoidKey);
            ApplyArtifactBonuses(player, artifacts[ArtifactType.VoidKey]);

            StoryProgressionSystem.Instance.SetStoryFlag("void_key_obtained", true);
            StoryProgressionSystem.Instance.AdvanceChapter(StoryChapter.TheFinalConfrontation);

            await terminal.PressAnyKey();
        }

        /// <summary>
        /// Check if player has a specific artifact
        /// </summary>
        public bool HasArtifact(ArtifactType type)
        {
            return StoryProgressionSystem.Instance.CollectedArtifacts.Contains(type);
        }

        /// <summary>
        /// Get the number of collected artifacts
        /// </summary>
        public int GetCollectedCount()
        {
            return StoryProgressionSystem.Instance.CollectedArtifacts.Count;
        }

        /// <summary>
        /// Get artifact power level (for combat calculations)
        /// </summary>
        public int GetTotalArtifactPower()
        {
            int power = 0;
            foreach (var type in StoryProgressionSystem.Instance.CollectedArtifacts)
            {
                if (artifacts.TryGetValue(type, out var artifact))
                {
                    power += artifact.StatBonuses.Values.Sum();
                }
            }
            return power;
        }

        // ==================== COMBAT QUERY HELPERS ====================

        /// <summary>Quick checks for combat code — avoids verbose HasArtifact(ArtifactType.X) everywhere</summary>
        public bool HasCreatorsEye() => HasArtifact(ArtifactType.CreatorsEye);
        public bool HasSoulweaversLoom() => HasArtifact(ArtifactType.SoulweaversLoom);
        public bool HasScalesOfLaw() => HasArtifact(ArtifactType.ScalesOfLaw);
        public bool HasShadowCrown() => HasArtifact(ArtifactType.ShadowCrown);
        public bool HasSunforgedBlade() => HasArtifact(ArtifactType.SunforgedBlade);
        public bool HasWorldstone() => HasArtifact(ArtifactType.Worldstone);
        public bool HasVoidKey() => HasArtifact(ArtifactType.VoidKey);

        /// <summary>
        /// Get special ability text for display
        /// </summary>
        public List<string> GetActiveArtifactAbilities()
        {
            var abilities = new List<string>();
            foreach (var type in StoryProgressionSystem.Instance.CollectedArtifacts)
            {
                if (artifacts.TryGetValue(type, out var artifact))
                {
                    abilities.Add($"{artifact.LocName()}: {artifact.LocAbility()}");   // v1.2.5: shown text
                }
            }
            return abilities;
        }
    }

    /// <summary>
    /// Data class for artifact information
    /// </summary>
    public class ArtifactData
    {
        public ArtifactType Type { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string[] LoreText { get; set; } = Array.Empty<string>();
        public string ObtainedFrom { get; set; } = "";
        public int DungeonFloor { get; set; }
        public int RequiredLevel { get; set; }
        public Dictionary<string, int> StatBonuses { get; set; } = new();
        public string SpecialAbility { get; set; } = "";
        public string IconColor { get; set; } = "white";

        // v1.2.5: the shown text, in the reader's language, through artifact.{id}.* keys (id: the type in
        // snake case). The English fields stay the source and fallback; an artifact is stored by its Type
        // (StoryProgressionSystem.CollectedArtifacts), so no name or text here is saved or compared.
        private string KeyId => System.Text.RegularExpressions.Regex.Replace(Type.ToString(), "([a-z])([A-Z])", "$1_$2").ToLowerInvariant();

        private string Keyed(string field, string english, params object[] args) =>
            Loc.HasIn("en", $"artifact.{KeyId}.{field}") && Loc.GetIn("en", $"artifact.{KeyId}.{field}", args) == english
                ? Loc.Get($"artifact.{KeyId}.{field}", args) : english;

        public string LocName() => Keyed("name", Name);
        public string LocDescription() => Keyed("desc", Description);
        public string LocAbility() => Type == ArtifactType.CreatorsEye
            ? Keyed("ability", SpecialAbility, GameConfig.CreatorsEyeCritBonus)
            : Keyed("ability", SpecialAbility);

        /// <summary>The lore as shown: each paragraph of LoreText (rows split by a blank row) through
        /// artifact.{id}.lore.{n}, whose text keeps its own line breaks; blank rows stay.</summary>
        public string[] LocLore()
        {
            var rows = new List<string>();
            var paragraph = new List<string>();
            int n = 0;
            void Flush()
            {
                if (paragraph.Count == 0) return;
                string english = string.Join("\n", paragraph);
                rows.AddRange(Keyed($"lore.{n}", english).Split('\n'));
                paragraph.Clear();
                n++;
            }
            foreach (var line in LoreText)
            {
                if (line.Length == 0) { Flush(); rows.Add(""); }
                else paragraph.Add(line);
            }
            Flush();
            return rows.ToArray();
        }

        /// <summary>A stat bonus key ("Wisdom", "MaxMana") as shown, through artifact.stat.{key}. The keys stay
        /// English: ApplyArtifactBonuses and ArtifactStatGrants read them.</summary>
        public static string StatLabel(string statKey)
        {
            string key = "artifact.stat." + statKey.ToLowerInvariant();
            return Loc.HasIn("en", key) ? Loc.Get(key) : statKey;
        }
    }
}
