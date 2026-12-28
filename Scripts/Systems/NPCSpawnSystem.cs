using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UsurperRemake.Data;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// NPC Spawn System - Creates and manages classic Usurper NPCs in the game world.
    /// Thread-safe: uses ReaderWriterLockSlim for concurrent MUD mode access where
    /// WorldSim writes (add/remove/clear) and multiple player sessions read.
    /// </summary>
    public class NPCSpawnSystem
    {
        private static NPCSpawnSystem? instance;
        public static NPCSpawnSystem Instance => instance ??= new NPCSpawnSystem();

        /// <summary>
        /// v0.63.2: single source of truth for the per-class mana baseline used
        /// across NPC spawn (immigrant + class rebalance) and the save-restore
        /// heal path. Pre-v0.63.2 this formula lived inline in three different
        /// switches that disagreed -- the immigrant switch only knew Magician /
        /// Sage / Cleric / Paladin, so Bards and MysticShamans and all five
        /// prestige classes spawned with baseMaxMana = 0 and their spells
        /// fizzled forever. Live sweep on the v0.63.2 server found 10 Bards
        /// and 1 Voidreaver in that state. Returns 0 for non-caster classes
        /// (Warrior / Barbarian / Ranger / Assassin / Jester / Alchemist).
        /// </summary>
        public static long GetBaseMaxManaForClass(CharacterClass cls, int level)
        {
            return cls switch
            {
                CharacterClass.Magician or CharacterClass.Sage => 50 + (level * 25),
                CharacterClass.Cleric or CharacterClass.Paladin => 40 + (level * 20),
                CharacterClass.Bard => 40 + (level * 18),
                CharacterClass.MysticShaman => 45 + (level * 22),
                CharacterClass.Tidesworn or CharacterClass.Wavecaller or CharacterClass.Cyclebreaker
                    or CharacterClass.Abysswarden or CharacterClass.Voidreaver => 50 + (level * 22),
                _ => 0
            };
        }

        private List<NPC> spawnedNPCs = new();
        private Random random = Random.Shared;
        private bool npcsInitialized = false;

        /// <summary>
        /// Lock for thread-safe access to the NPC list.
        /// WorldSim takes write lock for add/remove/clear.
        /// Player sessions take read lock for iteration/queries.
        /// In single-player/BBS mode this is uncontended (no overhead).
        /// </summary>
        private readonly ReaderWriterLockSlim _npcLock = new(LockRecursionPolicy.SupportsRecursion);

        // Cached snapshot for read access — invalidated when list mutates
        private List<NPC>? _cachedSnapshot;
        private int _snapshotVersion;
        private int _listVersion;

        /// <summary>
        /// True while the roster is being torn down and rebuilt (ClearAllNPCs
        /// followed by many AddRestoredNPC calls).
        ///
        /// v1.0.2 (relationship-reviewer finding B1/B2). The rebuild is NOT
        /// atomic: ClearAllNPCs takes and releases the write lock, then each
        /// NPC is added under its own separate lock acquisition. Because this
        /// singleton is process-wide and shared by every MUD session plus the
        /// in-process world sim, a concurrent reader can observe a perfectly
        /// valid but PARTIALLY FILLED roster -- Count walks 1, 2, 3 ... 151
        /// during the rebuild.
        ///
        /// That was harmless while callers only read the roster. It stopped
        /// being harmless when login healing began making DESTRUCTIVE
        /// decisions from a missing lookup ("spouse not found, therefore dead,
        /// therefore widow this player"), which has no undo path. Any code
        /// that deletes or retires state on the basis of an NPC being absent
        /// MUST consult IsRosterTrustworthy first.
        /// </summary>
        public volatile bool IsRebuilding;

        /// <summary>Largest roster size seen this process; the plausibility baseline.</summary>
        private volatile int _rosterHighWaterMark;

        /// <summary>Absolute floor below which a roster is never authoritative for deletions.</summary>
        private const int RosterPlausibilityFloor = 25;

        /// <summary>
        /// True when the roster can be trusted to answer "this NPC does not
        /// exist" for a DESTRUCTIVE decision. Requires that no rebuild is in
        /// flight and that the roster is at a plausible size (at least half of
        /// the high-water mark, and above a hard floor). Read-only callers do
        /// not need this; only callers that delete state on a miss do.
        /// </summary>
        public bool IsRosterTrustworthy => !IsRebuilding && IsCountPlausible(ActiveNPCs?.Count ?? 0);

        /// <summary>
        /// Is a roster of this size plausibly complete enough to prove absence?
        ///
        /// Callers that hold their OWN snapshot must pass its count here rather
        /// than relying on IsRosterTrustworthy, which measures the live
        /// singleton. The two can legitimately disagree -- the caller's snapshot
        /// was taken at some earlier instant -- and the judgement has to be
        /// about the data the decision is actually made from.
        /// </summary>
        public bool IsCountPlausible(int count)
        {
            if (count > _rosterHighWaterMark) _rosterHighWaterMark = count;
            if (count < RosterPlausibilityFloor) return false;
            return count >= _rosterHighWaterMark / 2;
        }

        /// <summary>
        /// Get all active NPCs. In MUD mode, returns a cached snapshot for safe
        /// concurrent iteration (invalidated when the list is mutated).
        /// </summary>
        public List<NPC> ActiveNPCs
        {
            get
            {
                // Fast path: if not in MUD mode, return the list directly (no contention possible)
                if (!UsurperRemake.Server.SessionContext.IsActive &&
                    UsurperRemake.Server.MudServer.Instance == null)
                    return spawnedNPCs;

                _npcLock.EnterReadLock();
                try
                {
                    if (_cachedSnapshot == null || _snapshotVersion != _listVersion)
                    {
                        _cachedSnapshot = new List<NPC>(spawnedNPCs);
                        _snapshotVersion = _listVersion;
                    }
                    return _cachedSnapshot;
                }
                finally
                {
                    _npcLock.ExitReadLock();
                }
            }
        }

        /// <summary>
        /// Resolve a romantic-partner NPC (spouse/lover/ex) from a stored RomanceTracker record.
        /// Matches the live NPC's Character.ID against the record's NPCId first; if that fails,
        /// falls back to a case-insensitive display-name match (preferring a living NPC).
        ///
        /// The name fallback fixes spouses/lovers that became permanently unreachable because
        /// their stored NPCId no longer equals any live NPC's Character.ID:
        ///  - Love Corner marriages whose target wasn't in ActiveNPCs at the moment of the
        ///    ceremony stored the raw display NAME into NPCId (LoveCornerLocation fallback).
        ///  - Legacy saves whose CharacterID was empty restored the NPC as "npc_&lt;name&gt;",
        ///    diverging from the random immigrant/child id the marriage recorded.
        /// Both stored values are tried as name candidates (NPCName, then NPCId itself) so a
        /// raw-name id still resolves. ID match always wins, so this never overrides a correct
        /// match; it only rescues a record that would otherwise drop the partner entirely.
        /// </summary>
        public NPC? ResolvePartnerNpc(string npcId, string npcName)
            => ResolvePartnerNpc(ActiveNPCs, npcId, npcName);

        public static NPC? ResolvePartnerNpc(IEnumerable<NPC>? pool, string npcId, string npcName)
        {
            if (pool == null) return null;
            var list = pool as IList<NPC> ?? pool.ToList();

            if (!string.IsNullOrEmpty(npcId))
            {
                var byId = list.FirstOrDefault(n => n.ID == npcId);
                if (byId != null) return byId;
            }

            foreach (var candidate in new[] { npcName, npcId })
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                bool Matches(NPC n) =>
                    string.Equals(n.Name2, candidate, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n.Name1, candidate, StringComparison.OrdinalIgnoreCase);
                var byName = list.FirstOrDefault(n => !n.IsDead && Matches(n))
                          ?? list.FirstOrDefault(Matches);
                if (byName != null) return byName;
            }
            return null;
        }

        /// <summary>
        /// Initialize all classic Usurper NPCs and spawn them into the world
        /// </summary>
        public async Task InitializeClassicNPCs()
        {
            // Check both the flag AND the actual count to be safe
            // This handles cases where the flag is set but NPCs weren't actually created
            if (npcsInitialized && spawnedNPCs.Count > 0)
            {
                return;
            }

            _npcLock.EnterWriteLock();
            try
            {
                var npcTemplates = ClassicNPCs.GetClassicNPCs();
                spawnedNPCs.Clear();

                foreach (var template in npcTemplates)
                {
                    var npc = CreateNPCFromTemplate(template);
                    NpcFaithSystem.EnsureAssigned(npc);   // 1.2.0 Temple gods: townsfolk worship a god
                    spawnedNPCs.Add(npc);
                    NPCNameRegistry.Reserve(npc.Name2);
                }

                // Ensure minimum orientation diversity for viable romance options
                EnsureOrientationDiversity();

                // Distribute NPCs across locations
                DistributeNPCsAcrossWorld();

                npcsInitialized = true;
                _listVersion++;
            }
            finally
            {
                _npcLock.ExitWriteLock();
            }

            await Task.CompletedTask;
        }

        /// <summary>
        /// Force re-initialization of NPCs (for loading saves or debugging)
        /// </summary>
        public async Task ForceReinitializeNPCs()
        {
            _npcLock.EnterWriteLock();
            try
            {
                npcsInitialized = false;
                spawnedNPCs.Clear();
                _listVersion++;
            }
            finally
            {
                _npcLock.ExitWriteLock();
            }
            await InitializeClassicNPCs();
        }

        /// <summary>
        /// Create an NPC from a template
        /// </summary>
        private NPC CreateNPCFromTemplate(NPCTemplate template)
        {
            // Map GenderIdentity to CharacterSex
            CharacterSex sex = template.Gender switch
            {
                GenderIdentity.Female => CharacterSex.Female,
                GenderIdentity.TransFemale => CharacterSex.Female,
                GenderIdentity.Male => CharacterSex.Male,
                GenderIdentity.TransMale => CharacterSex.Male,
                GenderIdentity.NonBinary => random.Next(2) == 0 ? CharacterSex.Male : CharacterSex.Female,
                GenderIdentity.Genderfluid => random.Next(2) == 0 ? CharacterSex.Male : CharacterSex.Female,
                _ => random.Next(2) == 0 ? CharacterSex.Male : CharacterSex.Female
            };

            // Spread NPC levels across 1-80 so the world feels established from day one.
            // Use the template's StartLevel as a base but randomize widely.
            // This gives a healthy mix of low, mid, and high-level NPCs.
            // Applied to BOTH single-player and online mode so that if NPCs are ever
            // regenerated fresh, the world doesn't start with every NPC at level 5-10.
            int startLevel = template.StartLevel;
            {
                // ~20% levels 1-15, ~30% levels 15-40, ~30% levels 40-65, ~20% levels 65-80
                int roll = random.Next(100);
                if (roll < 20) startLevel = random.Next(1, 16);
                else if (roll < 50) startLevel = random.Next(15, 41);
                else if (roll < 80) startLevel = random.Next(40, 66);
                else startLevel = random.Next(65, 81);
            }

            var npc = new NPC
            {
                Name1 = template.Name,
                Name2 = template.Name,
                ID = $"npc_{template.Name.ToLower().Replace(" ", "_")}",  // Generate unique ID from name
                Class = template.Class,
                Race = template.Race,
                Level = startLevel,
                Age = random.Next(18, 50),
                Sex = sex,
                AI = CharacterAI.Computer,
                // Copy story role info - story NPCs have special narrative roles
                StoryRole = template.StoryRole ?? "",
                LoreNote = template.LoreNote ?? ""
            };

            // Generate stats based on level and class
            GenerateNPCStats(npc, template);

            // Set personality and alignment (including romance traits from template)
            SetNPCPersonality(npc, template);

            // Give starting equipment
            GiveStartingEquipment(npc);

            // Set random starting location
            npc.CurrentLocation = GetRandomStartLocation();

            // Assign faction based on class, personality, alignment, and story role
            npc.NPCFaction = DetermineFactionForNPC(template);

            // Give NPCs starting market inventory so the auction house has items from day one
            // Higher level NPCs get more items; ~50% of NPCs get at least 1 item
            if (npc.Level >= 5 && random.NextDouble() < 0.5)
            {
                int itemCount = npc.Level >= 15 ? random.Next(2, 4) : random.Next(1, 3);
                npc.MarketInventory = NPCItemGenerator.GenerateStartingInventory(npc, itemCount);
            }

            return npc;
        }

        /// <summary>
        /// Determine the faction affiliation for an NPC based on their template
        /// Not all NPCs belong to factions - many are just ordinary adventurers
        /// </summary>
        private Faction? DetermineFactionForNPC(NPCTemplate template)
        {
            // Story NPCs have specific faction ties
            if (!string.IsNullOrEmpty(template.StoryRole))
            {
                switch (template.StoryRole)
                {
                    case "HighPriest":      // Archpriest Aldwyn
                    case "OceanOracle":     // The Wavespeaker
                        return Faction.TheFaith;
                    case "ShadowAgent":     // Whisperwind
                    case "Mordecai":        // Mordecai Voidborne
                        return Faction.TheShadows;
                    case "Lysandra":        // Lysandra Dawnwhisper
                    case "FallenPaladin":   // Sir Darius the Lost
                    case "MaelkethChampion": // Skarn - warriors often align with Crown
                        return Faction.TheCrown;
                    case "TheStranger":     // Noctura in disguise - purposefully unaffiliated
                    case "Sylvana":         // Neutral romance option
                    case "SealScholar":     // Sera the Seeker - independent scholar
                        return null;        // Unaffiliated
                }
            }

            string personality = template.Personality.ToLower();
            string alignment = template.Alignment.ToLower();

            // Clerics are strongly associated with The Faith
            if (template.Class == CharacterClass.Cleric)
            {
                // Only evil clerics wouldn't be Faith
                if (alignment != "evil")
                    return Faction.TheFaith;
            }

            // Assassins are associated with The Shadows
            if (template.Class == CharacterClass.Assassin)
            {
                // Most assassins are Shadows members
                if (random.Next(100) < 80) // 80% chance
                    return Faction.TheShadows;
            }

            // Good-aligned Paladins are either Crown or Faith
            if (template.Class == CharacterClass.Paladin && alignment == "good")
            {
                // Paladins split between Crown (martial) and Faith (religious)
                return random.Next(2) == 0 ? Faction.TheCrown : Faction.TheFaith;
            }

            // Personality-based faction assignment
            switch (personality)
            {
                // Faith personalities
                case "pious":
                case "devout":
                case "compassionate":
                case "gentle":
                case "kind":
                    return Faction.TheFaith;

                // Crown personalities
                case "honorable":
                case "noble":
                case "righteous":
                case "loyal":
                case "resolute":
                case "zealous":
                    if (alignment == "good")
                        return Faction.TheCrown;
                    break;

                // Shadows personalities
                case "cunning":
                case "scheming":
                case "sneaky":
                case "secretive":
                case "greedy":
                case "cold":
                case "professional":
                    return Faction.TheShadows;
            }

            // Evil-aligned characters lean toward Shadows
            if (alignment == "evil" && random.Next(100) < 40)
                return Faction.TheShadows;

            // Good-aligned warriors/barbarians may be Crown
            if (alignment == "good" &&
                (template.Class == CharacterClass.Warrior || template.Class == CharacterClass.Barbarian))
            {
                if (random.Next(100) < 30) // 30% chance
                    return Faction.TheCrown;
            }

            // Most NPCs remain unaffiliated
            return null;
        }

        /// <summary>
        /// Determine faction for an NPC based on its actual properties (class, alignment, personality).
        /// Used for immigrant NPCs and children-turned-adults that don't have NPCTemplates.
        /// </summary>
        public Faction? DetermineFactionForNPC(NPC npc)
        {
            string alignment = npc.Chivalry > npc.Darkness ? "good" : (npc.Darkness > npc.Chivalry ? "evil" : "neutral");

            // Clerics → Faith (unless evil)
            if (npc.Class == CharacterClass.Cleric && alignment != "evil")
                return Faction.TheFaith;

            // Assassins → Shadows (80%)
            if (npc.Class == CharacterClass.Assassin && random.Next(100) < 80)
                return Faction.TheShadows;

            // Good Paladins → Crown or Faith
            if (npc.Class == CharacterClass.Paladin && alignment == "good")
                return random.Next(2) == 0 ? Faction.TheCrown : Faction.TheFaith;

            // Personality-float heuristics (immigrants/children use float traits, not string keywords)
            var p = npc.Personality;
            if (p != null)
            {
                // High tenderness + low aggression → Faith
                if (p.Tenderness > 0.6f && p.Aggression < 0.4f)
                    return Faction.TheFaith;
                // High aggression + low greed + good alignment → Crown
                if (p.Aggression > 0.5f && p.Greed < 0.4f && alignment == "good")
                    return Faction.TheCrown;
                // High greed or high aggression + evil → Shadows
                if ((p.Greed > 0.6f || (p.Aggression > 0.6f && alignment == "evil")))
                    return Faction.TheShadows;
            }

            // Evil → Shadows (40%)
            if (alignment == "evil" && random.Next(100) < 40)
                return Faction.TheShadows;

            // Good warriors/barbarians → Crown (30%)
            if (alignment == "good" &&
                (npc.Class == CharacterClass.Warrior || npc.Class == CharacterClass.Barbarian) &&
                random.Next(100) < 30)
                return Faction.TheCrown;

            return null;
        }

        /// <summary>
        /// Generate stats for NPC based on level and class
        /// </summary>
        private void GenerateNPCStats(NPC npc, NPCTemplate template)
        {
            var level = npc.Level;

            // Base stats increase with level
            npc.Strength = 10 + (level * 5) + random.Next(-5, 6);
            npc.Defence = 10 + (level * 3) + random.Next(-3, 4);
            npc.Stamina = 10 + (level * 4) + random.Next(-4, 5);
            npc.Agility = 10 + (level * 3) + random.Next(-3, 4);
            npc.Charisma = 10 + random.Next(-5, 6);
            npc.Dexterity = 10 + (level * 2) + random.Next(-3, 4);
            npc.Wisdom = 10 + (level * 2) + random.Next(-3, 4);
            npc.Intelligence = 10 + (level * 2) + random.Next(-3, 4);

            // Class-specific stat bonuses
            switch (npc.Class)
            {
                case CharacterClass.Warrior:
                case CharacterClass.Barbarian:
                    npc.Strength += level * 2;
                    npc.HP = 100 + (level * 50);
                    break;
                case CharacterClass.Magician:
                    npc.Intelligence += level * 3;
                    npc.Mana = 50 + (level * 30);
                    npc.HP = 50 + (level * 25);
                    break;
                case CharacterClass.Cleric:
                case CharacterClass.Paladin:
                    npc.Wisdom += level * 2;
                    npc.HP = 80 + (level * 40);
                    npc.Mana = 40 + (level * 20);
                    break;
                case CharacterClass.Assassin:
                    npc.Dexterity += level * 3;
                    npc.Agility += level * 2;
                    npc.HP = 70 + (level * 35);
                    break;
                case CharacterClass.Sage:
                    npc.Agility += level * 2;
                    npc.Wisdom += level * 2;
                    npc.HP = 90 + (level * 45);
                    break;
                default:
                    npc.HP = 80 + (level * 40);
                    break;
            }

            npc.MaxHP = npc.HP;
            npc.MaxMana = npc.Mana;
            // Use same XP curve as players: level^2.0 * 50 per level
            npc.Experience = GameConfig.GetExperienceForLevel(level);
            npc.Gold = random.Next(level * 100, level * 500);

            // Add Constitution stat (was missing)
            npc.Constitution = 10 + (level * 2) + random.Next(-3, 4);

            // CRITICAL: Initialize base stats from current values
            // This ensures RecalculateStats() works correctly for NPCs
            npc.BaseStrength = npc.Strength;
            npc.BaseDexterity = npc.Dexterity;
            npc.BaseConstitution = npc.Constitution;
            npc.BaseIntelligence = npc.Intelligence;
            npc.BaseWisdom = npc.Wisdom;
            npc.BaseCharisma = npc.Charisma;
            npc.BaseMaxHP = npc.MaxHP;
            npc.BaseMaxMana = npc.MaxMana;
            npc.BaseDefence = npc.Defence;
            npc.BaseStamina = npc.Stamina;
            npc.BaseAgility = npc.Agility;
        }

        /// <summary>
        /// Set NPC personality based on template (including romance traits)
        /// </summary>
        private void SetNPCPersonality(NPC npc, NPCTemplate template)
        {
            string personality = template.Personality;
            string alignment = template.Alignment;

            // Create personality profile with randomized base values
            // These ensure NPCs have varying personalities for team formation
            var profile = new PersonalityProfile
            {
                Archetype = "commoner", // Default archetype, prevents null reference
                // Initialize core traits with random base values (0.3-0.7 range for variety)
                Aggression = 0.3f + (float)(random.NextDouble() * 0.4),
                Greed = 0.3f + (float)(random.NextDouble() * 0.4),
                Courage = 0.4f + (float)(random.NextDouble() * 0.4),
                Loyalty = 0.4f + (float)(random.NextDouble() * 0.4),
                Vengefulness = 0.2f + (float)(random.NextDouble() * 0.4),
                Impulsiveness = 0.3f + (float)(random.NextDouble() * 0.4),
                Sociability = 0.4f + (float)(random.NextDouble() * 0.4),
                Ambition = 0.3f + (float)(random.NextDouble() * 0.5),
                Trustworthiness = 0.4f + (float)(random.NextDouble() * 0.4),
                Caution = 0.3f + (float)(random.NextDouble() * 0.4),
                Intelligence = 0.3f + (float)(random.NextDouble() * 0.4),
                Mysticism = 0.2f + (float)(random.NextDouble() * 0.3),
                Patience = 0.3f + (float)(random.NextDouble() * 0.4)
            };

            // Modify traits based on personality type - these override the base values
            switch (personality.ToLower())
            {
                case "aggressive":
                case "fierce":
                case "brutal":
                    profile.Aggression = 0.7f + (float)(random.NextDouble() * 0.3); // 0.7-1.0
                    profile.Courage = 0.6f + (float)(random.NextDouble() * 0.3);
                    profile.Sociability = 0.5f + (float)(random.NextDouble() * 0.3); // Warriors are social
                    break;
                case "honorable":
                case "noble":
                case "righteous":
                    profile.Trustworthiness = 0.8f + (float)(random.NextDouble() * 0.2);
                    profile.Loyalty = 0.7f + (float)(random.NextDouble() * 0.3);
                    profile.Courage = 0.6f + (float)(random.NextDouble() * 0.3);
                    break;
                case "cunning":
                case "scheming":
                case "sneaky":
                    profile.Intelligence = 0.7f + (float)(random.NextDouble() * 0.3);
                    profile.Greed = 0.6f + (float)(random.NextDouble() * 0.3);
                    profile.Ambition = 0.6f + (float)(random.NextDouble() * 0.3);
                    break;
                case "wise":
                case "eccentric":
                    profile.Intelligence = 0.8f + (float)(random.NextDouble() * 0.2);
                    profile.Impulsiveness = 0.1f + (float)(random.NextDouble() * 0.2);
                    profile.Patience = 0.7f + (float)(random.NextDouble() * 0.3);
                    break;
                case "greedy":
                    profile.Greed = 0.8f + (float)(random.NextDouble() * 0.2);
                    profile.Ambition = 0.6f + (float)(random.NextDouble() * 0.3);
                    break;
                case "kind":
                case "compassionate":
                case "gentle":
                    profile.Sociability = 0.7f + (float)(random.NextDouble() * 0.3);
                    profile.Aggression = 0.1f + (float)(random.NextDouble() * 0.2);
                    profile.Loyalty = 0.6f + (float)(random.NextDouble() * 0.3);
                    break;
                case "cowardly":
                    profile.Courage = 0.1f + (float)(random.NextDouble() * 0.2);
                    profile.Caution = 0.7f + (float)(random.NextDouble() * 0.3);
                    break;
                case "ambitious":
                case "driven":
                    profile.Ambition = 0.7f + (float)(random.NextDouble() * 0.3);
                    profile.Courage = 0.5f + (float)(random.NextDouble() * 0.3);
                    break;
                case "loyal":
                case "steadfast":
                    profile.Loyalty = 0.8f + (float)(random.NextDouble() * 0.2);
                    profile.Sociability = 0.5f + (float)(random.NextDouble() * 0.3);
                    break;
                default:
                    // Neutral personality - keep base random values
                    break;
            }

            // Apply romance traits from template
            profile.Gender = template.Gender;
            profile.Orientation = template.Orientation;
            profile.SyncOrientationToGender(); // reconcile Gay/Lesbian with the just-applied gender
            profile.IntimateStyle = template.IntimateStyle;
            profile.RelationshipPref = template.RelationshipPref;

            // Apply optional romance personality modifiers from template
            if (template.Romanticism.HasValue)
                profile.Romanticism = template.Romanticism.Value;
            else
                profile.Romanticism = 0.5f + (float)(random.NextDouble() * 0.3 - 0.15); // 0.35-0.65

            if (template.Sensuality.HasValue)
                profile.Sensuality = template.Sensuality.Value;
            else
                profile.Sensuality = 0.5f + (float)(random.NextDouble() * 0.3 - 0.15);

            if (template.Passion.HasValue)
                profile.Passion = template.Passion.Value;
            else
                profile.Passion = 0.5f + (float)(random.NextDouble() * 0.3 - 0.15);

            if (template.Adventurousness.HasValue)
                profile.Adventurousness = template.Adventurousness.Value;
            else
                profile.Adventurousness = 0.4f + (float)(random.NextDouble() * 0.3);

            // Generate remaining romance traits randomly based on personality
            profile.Flirtatiousness = profile.Sociability * 0.5f + (float)(random.NextDouble() * 0.3);
            profile.Tenderness = personality.ToLower() switch
            {
                "gentle" or "kind" or "compassionate" => 0.8f + (float)(random.NextDouble() * 0.2),
                "brutal" or "cruel" or "merciless" => 0.1f + (float)(random.NextDouble() * 0.2),
                _ => 0.4f + (float)(random.NextDouble() * 0.3)
            };
            profile.Jealousy = 0.3f + (float)(random.NextDouble() * 0.4);
            profile.Commitment = profile.RelationshipPref == RelationshipPreference.Monogamous ? 0.8f : 0.4f;
            profile.Exhibitionism = (float)(random.NextDouble() * 0.3);
            profile.Voyeurism = (float)(random.NextDouble() * 0.3);

            // Create NPCBrain with the personality profile
            npc.Brain = new NPCBrain(npc, profile);
            npc.Personality = profile;  // Also set direct reference for easy access

            // Adjust based on alignment
            switch (alignment.ToLower())
            {
                case "good":
                    npc.Chivalry = random.Next(500, 1000);
                    npc.Darkness = 0;
                    break;
                case "evil":
                    npc.Darkness = random.Next(500, 1000);
                    npc.Chivalry = 0;
                    break;
                case "neutral":
                    npc.Chivalry = random.Next(0, 300);
                    npc.Darkness = random.Next(0, 300);
                    break;
            }
        }

        /// <summary>
        /// Give starting equipment to NPC using the modern equipment system
        /// Creates actual Equipment objects that will show when equipping teammates
        /// </summary>
        private void GiveStartingEquipment(NPC npc)
        {
            // Ensure EquipmentDatabase is initialized first
            EquipmentDatabase.Initialize();

            // Initialize the EquippedItems dictionary
            if (npc.EquippedItems == null)
                npc.EquippedItems = new Dictionary<EquipmentSlot, int>();

            // Calculate gold budget based on level (NPCs have saved up gold for gear)
            long goldBudget = npc.Level * 500 + random.Next(npc.Level * 100, npc.Level * 300);

            // Equip a weapon appropriate for class and level
            EquipNPCWeapon(npc, goldBudget);

            // Equip armor appropriate for class and level
            EquipNPCArmor(npc, goldBudget);

            // Give some healing potions
            npc.Healing = random.Next(npc.Level, npc.Level * 3);

            // Give mana potions to spellcaster NPCs
            if (ClassAbilitySystem.IsSpellcaster(npc.Class))
            {
                npc.ManaPotions = random.Next(npc.Level / 2, npc.Level * 2);
            }

            // Initialize inventory if needed
            if (npc.Item == null)
                npc.Item = new List<int>();
            if (npc.ItemType == null)
                npc.ItemType = new List<global::ObjType>();

            // Recalculate stats to apply equipment bonuses
            npc.RecalculateStats();
        }

        /// <summary>
        /// Equip an appropriate weapon for the NPC based on class and level
        /// </summary>
        private void EquipNPCWeapon(NPC npc, long goldBudget)
        {
            EquipmentDatabase.Initialize();

            // Determine preferred weapon type based on class
            WeaponHandedness preferredHandedness = npc.Class switch
            {
                CharacterClass.Warrior or CharacterClass.Barbarian => random.Next(2) == 0
                    ? WeaponHandedness.TwoHanded : WeaponHandedness.OneHanded,
                CharacterClass.Magician => WeaponHandedness.TwoHanded, // Staves
                CharacterClass.Cleric => WeaponHandedness.OneHanded, // Maces + shield
                CharacterClass.Paladin => WeaponHandedness.OneHanded, // Sword + shield
                CharacterClass.Assassin => WeaponHandedness.OneHanded, // Daggers
                CharacterClass.Sage => WeaponHandedness.TwoHanded, // Staves
                _ => random.Next(2) == 0 ? WeaponHandedness.TwoHanded : WeaponHandedness.OneHanded
            };

            // Get best weapon within budget
            var weapons = EquipmentDatabase.GetWeaponsByHandedness(preferredHandedness)
                .Where(w => w.Value <= goldBudget * 0.4) // Spend up to 40% of budget on weapon
                .OrderByDescending(w => w.WeaponPower)
                .ToList();

            if (weapons.Count > 0)
            {
                // Pick from top 3 weapons (some randomness)
                var weapon = weapons[Math.Min(random.Next(3), weapons.Count - 1)];
                npc.EquippedItems[EquipmentSlot.MainHand] = weapon.Id;
            }

            // If using one-handed weapon, maybe add a shield
            if (preferredHandedness == WeaponHandedness.OneHanded)
            {
                // Classes that prefer shields
                bool wantsShield = npc.Class switch
                {
                    CharacterClass.Warrior or CharacterClass.Paladin or CharacterClass.Cleric => true,
                    _ => random.Next(3) == 0 // 33% chance for other classes
                };

                if (wantsShield)
                {
                    var shields = EquipmentDatabase.GetShields()
                        .Where(s => s.Value <= goldBudget * 0.2) // Spend up to 20% on shield
                        .OrderByDescending(s => s.ShieldBonus)
                        .ToList();

                    if (shields.Count > 0)
                    {
                        var shield = shields[Math.Min(random.Next(3), shields.Count - 1)];
                        npc.EquippedItems[EquipmentSlot.OffHand] = shield.Id;
                    }
                }
            }
        }

        /// <summary>
        /// Equip appropriate armor for the NPC based on class and level
        /// </summary>
        private void EquipNPCArmor(NPC npc, long goldBudget)
        {
            EquipmentDatabase.Initialize();

            // Armor slots to equip (in order of priority)
            var armorSlots = new[]
            {
                EquipmentSlot.Body,   // Most important
                EquipmentSlot.Head,
                EquipmentSlot.Hands,
                EquipmentSlot.Feet,
                EquipmentSlot.Legs,
                EquipmentSlot.Arms,
                EquipmentSlot.Waist,
                EquipmentSlot.Cloak
            };

            // Budget allocation per slot (higher priority slots get more budget)
            float[] slotBudgetPercent = { 0.20f, 0.12f, 0.08f, 0.08f, 0.10f, 0.08f, 0.06f, 0.08f };

            // v1.1: some NPCs dress as gear-set wearers (GameConfig.NPCSetWearerChance). Pick a
            // set that has an affordable body piece and prefer its pieces in every slot.
            // A wearer is capped at a random tier (2, 4 or 6 armour pieces) so high-level NPCs
            // are not all in full sets: the probe without this put every level-50+ wearer at six.
            // Whether the cap is reached is decided by affordability. The cap counts armour slots
            // only; a matching weapon or off-hand (also drawn from the shop band) counts toward
            // the set in the registry, so a wearer capped at four can show as six.
            GearSet? targetSet = null;
            int targetPieces = 0, setPieces = 0;
            if (random.NextDouble() < GameConfig.NPCSetWearerChance)
            {
                targetPieces = new[] { 2, 4, 6 }[random.Next(3)];
                long bodyBudget = (long)(goldBudget * slotBudgetPercent[0]);
                var candidates = GearSetRegistry.Sets
                    .Where(s => EquipmentDatabase.GetBestAffordableInFamilies(EquipmentSlot.Body, bodyBudget, s.Families) != null)
                    .ToList();
                if (candidates.Count > 0)
                    targetSet = candidates[random.Next(candidates.Count)];
            }

            for (int i = 0; i < armorSlots.Length; i++)
            {
                var slot = armorSlots[i];
                long slotBudget = (long)(goldBudget * slotBudgetPercent[i]);

                Equipment? armor = null;
                if (targetSet != null && setPieces < targetPieces)
                {
                    armor = EquipmentDatabase.GetBestAffordableInFamilies(slot, slotBudget, targetSet.Families);
                    if (armor != null) setPieces++;
                }
                armor ??= EquipmentDatabase.GetBestAffordable(slot, slotBudget);
                if (armor != null)
                {
                    npc.EquippedItems[slot] = armor.Id;
                }
            }

            // Maybe add a ring or amulet for higher-level NPCs
            if (npc.Level >= 5)
            {
                var rings = EquipmentDatabase.GetBySlot(EquipmentSlot.LFinger)
                    .Where(r => r.Value <= goldBudget * 0.05)
                    .OrderByDescending(r => r.Value)
                    .ToList();

                if (rings.Count > 0)
                {
                    npc.EquippedItems[EquipmentSlot.LFinger] = rings[Math.Min(random.Next(3), rings.Count - 1)].Id;
                }
            }

            if (npc.Level >= 10)
            {
                var amulets = EquipmentDatabase.GetBySlot(EquipmentSlot.Neck)
                    .Where(a => a.Value <= goldBudget * 0.05)
                    .OrderByDescending(a => a.Value)
                    .ToList();

                if (amulets.Count > 0)
                {
                    npc.EquippedItems[EquipmentSlot.Neck] = amulets[Math.Min(random.Next(3), amulets.Count - 1)].Id;
                }
            }
        }

        /// <summary>
        /// Get a random starting location for NPCs
        /// </summary>
        private string GetRandomStartLocation()
        {
            // Place NPCs in various town locations with readable names
            // These must match the GetNPCLocationString() mapping in BaseLocation.cs
            var locations = new[]
            {
                "Main Street",
                "Main Street",   // More NPCs on Main Street (high traffic)
                "Auction House",
                "Inn",
                "Inn",           // More NPCs at the Inn
                "Temple",
                "Church",
                "Weapon Shop",
                "Armor Shop",
                "Magic Shop",
                "Castle",
                "Castle",        // More NPCs at Castle
                "Bank",
                "Healer",
                "Dark Alley"     // Some shady characters in the alley
            };

            return locations[random.Next(locations.Length)];
        }

        /// <summary>
        /// Ensure minimum diversity (2 gay males, 2 lesbians, 2 bisexuals) exists
        /// among living NPCs so the romance system always has viable candidates
        /// regardless of how the initial orientation roll fell.
        /// </summary>
        // Diversity floor target: scales with the living population so representation is
        // maintained as the world grows, with an absolute minimum for small/early worlds.
        // ~4% per category (gay-male / lesbian / bisexual) of living NPCs, never below 3.
        private const float OrientationFloorPercent = 0.04f;
        private const int OrientationFloorAbsoluteMin = 3;
        private static int DiversityTarget(int livingCount) =>
            Math.Max(OrientationFloorAbsoluteMin, (int)Math.Ceiling(livingCount * OrientationFloorPercent));

        private void EnsureOrientationDiversity()
        {
            // Only count living NPCs. Dead NPCs shouldn't satisfy diversity requirements.
            var livingNPCs = spawnedNPCs.Where(n => !n.IsDead).ToList();

            int target = DiversityTarget(livingNPCs.Count);
            int minGayMale = target;
            int minLesbianFemale = target;
            int minBisexual = target;

            int gayMaleCount = livingNPCs.Count(n => n.Brain?.Personality?.Orientation == SexualOrientation.Gay);
            int lesbianCount = livingNPCs.Count(n => n.Brain?.Personality?.Orientation == SexualOrientation.Lesbian);
            int bisexualCount = livingNPCs.Count(n => n.Brain?.Personality?.Orientation == SexualOrientation.Bisexual);

            // Split the straight pool by gender so the gay-male loop can't consume
            // females it can't convert (which would then be missing from the lesbian
            // loop). Previous implementation shared a single idx across all three
            // loops, and under an unlucky shuffle order this could leave the function
            // unable to hit its 2/2/2 minimum even when enough candidates existed.
            var straightMales = livingNPCs
                .Where(n => n.Brain?.Personality?.Orientation == SexualOrientation.Straight
                         && n.Brain.Personality.Gender == GenderIdentity.Male)
                .OrderBy(_ => Random.Shared.Next())
                .ToList();
            var straightFemales = livingNPCs
                .Where(n => n.Brain?.Personality?.Orientation == SexualOrientation.Straight
                         && n.Brain.Personality.Gender == GenderIdentity.Female)
                .OrderBy(_ => Random.Shared.Next())
                .ToList();

            for (int i = 0; i < straightMales.Count && gayMaleCount < minGayMale; i++)
            {
                straightMales[i].Brain!.Personality!.Orientation = SexualOrientation.Gay;
                gayMaleCount++;
            }
            for (int i = 0; i < straightFemales.Count && lesbianCount < minLesbianFemale; i++)
            {
                straightFemales[i].Brain!.Personality!.Orientation = SexualOrientation.Lesbian;
                lesbianCount++;
            }

            // Bisexual minimum is gender-agnostic, so re-query for whatever is still
            // straight after the first two loops.
            var remainingStraights = livingNPCs
                .Where(n => n.Brain?.Personality?.Orientation == SexualOrientation.Straight)
                .OrderBy(_ => Random.Shared.Next())
                .ToList();
            for (int i = 0; i < remainingStraights.Count && bisexualCount < minBisexual; i++)
            {
                remainingStraights[i].Brain!.Personality!.Orientation = SexualOrientation.Bisexual;
                bisexualCount++;
            }
        }

        /// <summary>
        /// Nudge a single late-joining NPC's orientation toward filling the diversity
        /// floor. Called from immigrant generation and child-coming-of-age so the
        /// world doesn't dilute back toward straight-only as the initial roster turns
        /// over. EnsureOrientationDiversity only fires at world birth, so without
        /// this hook, every immigrant gets the default ~95/2/3 roll and the
        /// long-running population trends straight as elders die.
        /// </summary>
        public void NudgeLateJoinerOrientation(NPC npc)
        {
            if (npc.Brain?.Personality == null) return;
            // Only consider straights for nudging. If the default roll already
            // produced a non-straight orientation, leave it.
            if (npc.Brain.Personality.Orientation != SexualOrientation.Straight) return;

            const int nudgeChance = 80; // percent chance to fill a gap when one exists

            var living = spawnedNPCs.Where(n => !n.IsDead).ToList();
            int target = DiversityTarget(living.Count);
            int minGayMale = target;
            int minLesbianFemale = target;
            int minBisexual = target;
            int gayMaleCount = living.Count(n => n.Brain?.Personality?.Orientation == SexualOrientation.Gay
                                              && n.Brain.Personality.Gender == GenderIdentity.Male);
            int lesbianCount = living.Count(n => n.Brain?.Personality?.Orientation == SexualOrientation.Lesbian
                                              && n.Brain.Personality.Gender == GenderIdentity.Female);
            int bisexualCount = living.Count(n => n.Brain?.Personality?.Orientation == SexualOrientation.Bisexual);

            var gender = npc.Brain.Personality.Gender;

            if (gender == GenderIdentity.Male && gayMaleCount < minGayMale && Random.Shared.Next(100) < nudgeChance)
            {
                npc.Brain.Personality.Orientation = SexualOrientation.Gay;
            }
            else if (gender == GenderIdentity.Female && lesbianCount < minLesbianFemale && Random.Shared.Next(100) < nudgeChance)
            {
                npc.Brain.Personality.Orientation = SexualOrientation.Lesbian;
            }
            else if (bisexualCount < minBisexual && Random.Shared.Next(100) < nudgeChance)
            {
                npc.Brain.Personality.Orientation = SexualOrientation.Bisexual;
            }
        }

        /// <summary>
        /// Distribute NPCs across the world
        /// </summary>
        private void DistributeNPCsAcrossWorld()
        {
            // Spread NPCs across different locations
            var locationCounts = new Dictionary<string, int>();

            foreach (var npc in spawnedNPCs)
            {
                if (!locationCounts.ContainsKey(npc.CurrentLocation))
                    locationCounts[npc.CurrentLocation] = 0;

                locationCounts[npc.CurrentLocation]++;

                // If too many NPCs in one location, move some
                if (locationCounts[npc.CurrentLocation] > 5)
                {
                    npc.CurrentLocation = GetRandomStartLocation();
                }
            }

            // GD.Print($"[NPCSpawn] NPCs distributed across {locationCounts.Count} locations");
        }

        /// <summary>
        /// Get all NPCs at a specific location (excludes dead NPCs)
        /// </summary>
        public List<NPC> GetNPCsAtLocation(string locationId)
        {
            return ActiveNPCs.Where(npc => npc.CurrentLocation == locationId && !npc.IsDead && npc.DaysInPrison <= 0).ToList();
        }

        /// <summary>
        /// Get an NPC by name (excludes dead NPCs by default)
        /// </summary>
        public NPC? GetNPCByName(string name, bool includeDead = false)
        {
            return ActiveNPCs.FirstOrDefault(npc =>
                npc.Name2.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                (includeDead || !npc.IsDead));
        }

        /// <summary>
        /// Reset all NPCs (for new game)
        /// </summary>
        public void ResetNPCs()
        {
            _npcLock.EnterWriteLock();
            try
            {
                spawnedNPCs.Clear();
                npcsInitialized = false;
                _listVersion++;
                NPCNameRegistry.Reset(); // new game / world reset, not a roster rebuild
            }
            finally
            {
                _npcLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Get all NPCs currently in prison
        /// </summary>
        public List<NPC> GetPrisoners()
        {
            return ActiveNPCs.Where(npc => npc.DaysInPrison > 0).ToList();
        }

        /// <summary>
        /// Find a prisoner by partial name match
        /// </summary>
        public NPC? FindPrisoner(string searchName)
        {
            if (string.IsNullOrWhiteSpace(searchName)) return null;

            return ActiveNPCs.FirstOrDefault(npc =>
                npc.DaysInPrison > 0 &&
                npc.Name2.Contains(searchName, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Imprison an NPC for a number of days
        /// </summary>
        public void ImprisonNPC(NPC npc, int days)
        {
            if (npc == null) return;
            npc.DaysInPrison = (byte)Math.Min(255, days);
            npc.CellDoorOpen = false;
            npc.RescuedBy = "";
            npc.CurrentLocation = "Prison";
            // GD.Print($"[NPCSpawn] {npc.Name2} imprisoned for {days} days");
        }

        /// <summary>
        /// 1.3.24: the prison terms of townspeople are kept in the king's record only, so after a load each prisoner of
        /// the king takes the days left from it. A term already running is left as it is.
        /// </summary>
        public void TakePrisonTermsFrom(King? king)
        {
            if (king?.Prisoners == null) return;
            foreach (var record in king.Prisoners.Values.ToList())
            {
                int left = record.Sentence - record.DaysServed;
                if (left <= 0) continue;
                var npc = GetNPCByName(record.CharacterName);
                if (npc == null || npc.DaysInPrison > 0) continue;
                ImprisonNPC(npc, left);
            }
        }

        /// <summary>
        /// Release an NPC from prison
        /// </summary>
        public void ReleaseNPC(NPC npc, string rescuerName = "")
        {
            if (npc == null) return;
            npc.DaysInPrison = 0;
            npc.CellDoorOpen = false;
            npc.RescuedBy = rescuerName;
            npc.HP = npc.MaxHP;
            if (ActiveNPCs.Contains(npc)) WorldSnapshotCounters.NpcRevived(npc);   // O2: a roster NPC back at full HP here, so its next death counts
            npc.CurrentLocation = "Main Street";
            // GD.Print($"[NPCSpawn] {npc.Name2} released from prison" +
            //     (string.IsNullOrEmpty(rescuerName) ? "" : $" by {rescuerName}"));
        }

        /// <summary>
        /// Mark an NPC's cell door as open (rescued)
        /// </summary>
        public void OpenCellDoor(NPC npc, string rescuerName)
        {
            if (npc == null) return;
            npc.CellDoorOpen = true;
            npc.RescuedBy = rescuerName;
            // GD.Print($"[NPCSpawn] Cell door opened for {npc.Name2} by {rescuerName}");
        }

        /// <summary>
        /// Clear all NPCs (for loading saves)
        /// </summary>
        public void ClearAllNPCs()
        {
            _npcLock.EnterWriteLock();
            try
            {
                spawnedNPCs.Clear();
                npcsInitialized = false;
                _listVersion++;
            }
            finally
            {
                _npcLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Remove one NPC from the real roster under the write lock. Callers must use this
        /// rather than ActiveNPCs.Remove: in MUD mode ActiveNPCs is a snapshot copy, so a
        /// Remove on it never reaches the roster. The NPC's name stays retired in
        /// NPCNameRegistry. Returns true when the NPC was in the roster and is now gone.
        /// </summary>
        public bool RemoveNPC(NPC npc)
        {
            if (npc == null) return false;

            _npcLock.EnterWriteLock();
            try
            {
                bool removed = spawnedNPCs.Remove(npc);
                if (removed) _listVersion++;
                return removed;
            }
            finally
            {
                _npcLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Test support: marks the snapshot stale so the next MUD-mode ActiveNPCs read
        /// rebuilds it from the real roster (after a test edits the real list directly).
        /// </summary>
        internal void InvalidateSnapshot()
        {
            _npcLock.EnterWriteLock();
            try
            {
                _listVersion++;
            }
            finally
            {
                _npcLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Add a restored NPC from save data
        /// </summary>
        public void AddRestoredNPC(NPC npc)
        {
            if (npc == null)
                return;

            // v1.0.4: every name that ever enters the roster is retired for good
            NPCNameRegistry.Reserve(npc.Name2);

            // 1.2.0 Temple gods: an NPC with no god is given one (deterministic, so a reload gives the same)
            NpcFaithSystem.EnsureAssigned(npc);

            _npcLock.EnterWriteLock();
            try
            {
                // Check for duplicate by ID or name to prevent double-adding
                bool isDuplicate = spawnedNPCs.Any(existing =>
                    (!string.IsNullOrEmpty(existing.ID) && existing.ID == npc.ID) ||
                    existing.Name2.Equals(npc.Name2, StringComparison.OrdinalIgnoreCase));

                if (!isDuplicate)
                {
                    spawnedNPCs.Add(npc);
                    _listVersion++;
                }
            }
            finally
            {
                _npcLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Mark NPCs as initialized after restoration
        /// </summary>
        public void MarkAsInitialized()
        {
            npcsInitialized = true;
        }

        /// <summary>
        /// 1.3.23: whether this world has its town: the classic people were made, or a save's people were
        /// restored. False from a reset until then, also when a few arrivals already stand in it.
        /// </summary>
        public bool TownReady => npcsInitialized;

        /// <summary>
        /// One-time rebalance pass: reassign NPCs from overrepresented classes to
        /// underrepresented ones. Runs once on server startup (v0.52.1 migration).
        /// </summary>
        public void RebalanceClassDistribution()
        {
            var aliveNPCs = spawnedNPCs.Where(n => n.IsAlive && !n.IsDead && !n.IsPermaDead).ToList();
            if (aliveNPCs.Count < 20) return; // Too few NPCs to rebalance

            int classCount = 11;
            int targetPerClass = aliveNPCs.Count / classCount;
            int minThreshold = Math.Max(3, (targetPerClass * 2) / 3); // Classes below this get donors

            // Count alive NPCs per class (base classes only — prestige/MysticShaman excluded from rebalancing)
            var classCounts = new Dictionary<CharacterClass, int>();
            for (int i = 0; i < classCount; i++)
                classCounts[(CharacterClass)i] = 0;
            foreach (var npc in aliveNPCs)
            {
                if (classCounts.ContainsKey(npc.Class))
                    classCounts[npc.Class]++;
            }

            // Identify underrepresented and overrepresented classes
            // Prioritize healer classes (Cleric, Alchemist) first, then by lowest count
            var healerClasses = new HashSet<CharacterClass> { CharacterClass.Cleric, CharacterClass.Alchemist };
            var needMore = classCounts.Where(kv => kv.Value < minThreshold)
                .OrderByDescending(kv => healerClasses.Contains(kv.Key) ? 1 : 0)
                .ThenBy(kv => kv.Value).Select(kv => kv.Key).ToList();
            var haveExcess = classCounts.Where(kv => kv.Value > targetPerClass + 2)
                .OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();

            if (needMore.Count == 0 || haveExcess.Count == 0)
            {
                DebugLogger.Instance.LogInfo("CLASS_REBALANCE",
                    $"No rebalance needed. Distribution: {string.Join(", ", classCounts.Select(kv => $"{kv.Key}={kv.Value}"))}");
                return;
            }

            DebugLogger.Instance.LogInfo("CLASS_REBALANCE",
                $"Before rebalance: {string.Join(", ", classCounts.Select(kv => $"{kv.Key}={kv.Value}"))}");
            DebugLogger.Instance.LogInfo("CLASS_REBALANCE",
                $"Need more: {string.Join(", ", needMore)}. Have excess: {string.Join(", ", haveExcess)}");

            int totalReassigned = 0;

            foreach (var targetClass in needMore)
            {
                int needed = targetPerClass - classCounts[targetClass];
                if (needed <= 0) continue;

                // Build donor pool: non-special NPCs whose race allows the target class.
                // Don't take from classes that are also underrepresented.
                // Sort by most overrepresented class first so we drain bloated classes.
                int donorFloor = Math.Max(minThreshold, classCounts[targetClass] + 2);
                var donorPool = aliveNPCs
                    .Where(n => n.Class != targetClass
                        && classCounts.ContainsKey(n.Class)
                        && classCounts[n.Class] > donorFloor
                        && string.IsNullOrEmpty(n.Team)
                        && !n.CTurf
                        && n.DaysInPrison <= 0
                        && !(GameConfig.InvalidCombinations.TryGetValue(n.Race, out var inv) && inv.Contains(targetClass)))
                    .OrderByDescending(n => classCounts[n.Class])
                    .ThenBy(_ => random.Next())
                    .ToList();

                foreach (var npc in donorPool)
                {
                    if (needed <= 0) break;
                    // Don't drain donor class below the donor floor
                    if (!classCounts.ContainsKey(npc.Class) || classCounts[npc.Class] <= donorFloor) continue;

                    // Reassign class
                    var oldClass = npc.Class;
                    npc.Class = targetClass;
                    npc.Specialization = ClassSpecialization.None; // Clear invalid spec from old class

                    // Recalculate HP for new class
                    long baseHP = targetClass switch
                    {
                        CharacterClass.Warrior or CharacterClass.Barbarian => 80 + (npc.Level * 38),
                        CharacterClass.Paladin or CharacterClass.Ranger => 70 + (npc.Level * 32),
                        CharacterClass.Assassin or CharacterClass.Alchemist => 60 + (npc.Level * 28),
                        CharacterClass.Cleric or CharacterClass.Bard => 55 + (npc.Level * 25),
                        CharacterClass.Magician or CharacterClass.Sage => 45 + (npc.Level * 20),
                        CharacterClass.Jester => 50 + (npc.Level * 22),
                        _ => 60 + (npc.Level * 25)
                    };
                    npc.MaxHP = baseHP;
                    npc.HP = baseHP;
                    npc.BaseMaxHP = baseHP;

                    // v0.63.2: single source of truth via GetBaseMaxManaForClass.
                    long baseMana = GetBaseMaxManaForClass(targetClass, (int)npc.Level);
                    npc.MaxMana = baseMana;
                    npc.Mana = baseMana;
                    npc.BaseMaxMana = baseMana;

                    classCounts[oldClass]--;
                    classCounts[targetClass]++;
                    needed--;
                    totalReassigned++;

                    DebugLogger.Instance.LogInfo("CLASS_REBALANCE",
                        $"Reassigned {npc.Name2} from {oldClass} to {targetClass} (Level {npc.Level}, {npc.Race})");
                }
            }

            DebugLogger.Instance.LogInfo("CLASS_REBALANCE",
                $"Rebalance complete: {totalReassigned} NPCs reassigned. After: {string.Join(", ", classCounts.Select(kv => $"{kv.Key}={kv.Value}"))}");

            if (totalReassigned > 0)
                _listVersion++;
        }

        // Fantasy name pools for immigrant NPCs and NPC children (FamilySystem reads
        // these). v1.0.4: doubled so NPCNameRegistry rarely has to fall back to a
        // Roman-numeral suffix -- 80 first names x 60 surnames per sex.
        internal static readonly string[] ImmigrantMaleNames = new[]
        {
            "Aldric", "Bram", "Caelum", "Dorin", "Eldric", "Fenris", "Gareth", "Hadwin",
            "Ivar", "Jorund", "Kael", "Leoric", "Magnus", "Noric", "Osric", "Perrin",
            "Quillan", "Rowan", "Soren", "Theron", "Ulric", "Varen", "Wulfric", "Xander",
            "Yorick", "Zephyr", "Alaric", "Brandt", "Cedric", "Darian", "Erland", "Finnian",
            "Gideon", "Halvar", "Iskander", "Jarek", "Korbin", "Lysander", "Malakai", "Nolan",
            "Ansel", "Baldric", "Corwin", "Dathan", "Emeric", "Falk", "Godric", "Hollis",
            "Ingram", "Jasper", "Kendrick", "Lorcan", "Merrick", "Niall", "Orrin", "Piers",
            "Quentin", "Rurik", "Stellan", "Tobias", "Ulf", "Vidar", "Wendel", "Xavier",
            "Yannick", "Zoran", "Ambrose", "Benedek", "Cormac", "Dunstan", "Evander", "Garrick",
            "Hamish", "Idris", "Joran", "Kaspar", "Lucan", "Marek", "Oswin", "Rafe"
        };

        internal static readonly string[] ImmigrantFemaleNames = new[]
        {
            "Aelara", "Brielle", "Calista", "Darina", "Elara", "Freya", "Gwyneth", "Helena",
            "Isolde", "Jocelyn", "Kira", "Lyria", "Mirena", "Nessa", "Orina", "Petra",
            "Rhiannon", "Seraphina", "Thalia", "Ursula", "Vesper", "Wren", "Ysolde", "Zara",
            "Astrid", "Brianna", "Celeste", "Dahlia", "Elowen", "Fiora", "Guinevere", "Hilda",
            "Ingrid", "Juliana", "Katarina", "Lucinda", "Morgana", "Nerissa", "Ondine", "Rosalind",
            "Adela", "Beatrix", "Cassia", "Delphine", "Edith", "Fenna", "Greta", "Hesper",
            "Imogen", "Jessamine", "Kerrin", "Liesel", "Maren", "Nadia", "Oriel", "Philippa",
            "Quenby", "Rosamund", "Sabine", "Tamsin", "Una", "Verity", "Wilhelmina", "Xenia",
            "Yvaine", "Zelda", "Annika", "Bryony", "Clemence", "Delia", "Eirlys", "Faye",
            "Giselle", "Honora", "Ilse", "Josephine", "Kolfinna", "Linnea", "Marisol", "Odalys"
        };

        internal static readonly string[] ImmigrantSurnames = new[]
        {
            "Ashford", "Blackthorn", "Copperfield", "Dunmore", "Everhart",
            "Fairwind", "Greymane", "Holloway", "Ironwood", "Kettleburn",
            "Larkwood", "Mossgrove", "Northgate", "Oakshield", "Pennywhistle",
            "Quickwater", "Ravenswood", "Silverbrook", "Thornbury", "Underhill",
            "Whitmore", "Yarrow", "Ashwick", "Bramblewood", "Coldstream",
            "Dewberry", "Emberglow", "Foxglove", "Greystone", "Hawkridge",
            "Ashcombe", "Brightwater", "Caskwell", "Dunhollow", "Elderbranch",
            "Fernsby", "Goldleaf", "Harrowgate", "Ivorlake", "Jessop",
            "Kirkbride", "Lambourne", "Marchbank", "Nettlefold", "Oakhurst",
            "Pemberly", "Quarrington", "Redfern", "Stonebridge", "Thistlewood",
            "Umberfell", "Vanmere", "Wexley", "Yardley", "Zellerhart",
            "Amberlyn", "Birchwood", "Crestfall", "Duskmere", "Frostvale"
        };

        /// <summary>
        /// Generate an immigrant NPC for a specific race and sex.
        /// Used by the immigration system to replenish extinct/critical races.
        /// v1.2.8 (H2): with forRecruitPool the level is targetLevel as given, the age is 18 to 22 and the
        /// start location is one the hire list reads; without it nothing changed, draw for draw.
        /// </summary>
        public NPC? GenerateImmigrantNPC(CharacterRace race, CharacterSex sex, int targetLevel, bool forRecruitPool = false)
        {
            try
            {
                // v1.0.4: a name no NPC has ever carried (reserved on pick)
                string fullName = PickUnusedImmigrantName(sex);

                // Class selection weighted by current population — underrepresented classes
                // get higher spawn chance to maintain diversity (especially healers)
                CharacterClass npcClass = PickWeightedClass(race);

                // Age 20-35
                // v1.2.8 (H2): a recruit pool arrival is aged RecruitPoolMinAge to RecruitPoolMaxAge (18 to 22)
                int age = forRecruitPool
                    ? GameConfig.RecruitPoolMinAge + random.Next(GameConfig.RecruitPoolMaxAge - GameConfig.RecruitPoolMinAge + 1)
                    : 20 + random.Next(16);

                // Level scaled to average of alive NPCs (±3 variance, min 1)
                // In single-player, ensure immigrants span a wider range (not all low level)
                int level;
                if (forRecruitPool)
                {
                    // v1.2.8 (H2): the caller drew the level inside the pool band; it is taken as given
                    level = Math.Max(1, targetLevel);
                }
                else if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
                {
                    // Single-player: randomize immigrants across 1-60 range so the world stays diverse
                    int floor = Math.Max(targetLevel, 10);
                    level = Math.Max(1, floor + random.Next(21) - 10); // ±10 from floor
                }
                else
                {
                    level = Math.Max(1, targetLevel + random.Next(7) - 3);
                }

                // Compute BirthDate from age using the lifecycle rate
                var birthDate = DateTime.Now.AddHours(-age * GameConfig.NpcLifecycleHoursPerYear);

                // Base stats scaled by level (same formula as ConvertChildToNPC but level-scaled)
                int baseStat = 10 + level * 2;

                var npc = new NPC
                {
                    ID = $"npc_imm_{fullName.Split(' ')[0].ToLower()}_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                    Name1 = fullName,
                    Name2 = fullName,
                    Sex = sex,
                    Age = age,
                    Race = race,
                    Class = npcClass,
                    Level = level,
                    Experience = GameConfig.GetExperienceForLevel(level),
                    Strength = baseStat + random.Next(5),
                    Defence = baseStat + random.Next(5),
                    Agility = baseStat + random.Next(5),
                    Gold = 100 + level * 50,
                    // v1.2.8 (H2): a pool arrival stands where the hire list looks, so it can be hired at once
                    CurrentLocation = forRecruitPool
                        ? TeamSystem.RecruitTownLocations[random.Next(TeamSystem.RecruitTownLocations.Length)]
                        : GetRandomStartLocation(),
                    AI = CharacterAI.Computer,
                    BirthDate = birthDate
                };

                // Set HP based on class (same formula as NPC level-up)
                long baseHP = npcClass switch
                {
                    CharacterClass.Warrior or CharacterClass.Barbarian => 80 + (level * 38),
                    CharacterClass.Paladin or CharacterClass.Ranger => 70 + (level * 32),
                    CharacterClass.Assassin or CharacterClass.Alchemist => 60 + (level * 28),
                    CharacterClass.Cleric or CharacterClass.Bard => 55 + (level * 25),
                    CharacterClass.Magician or CharacterClass.Sage => 45 + (level * 20),
                    CharacterClass.Jester => 50 + (level * 22),
                    _ => 60 + (level * 25)
                };
                npc.MaxHP = baseHP;
                npc.HP = baseHP;
                npc.BaseMaxHP = baseHP;
                npc.BaseStrength = npc.Strength;
                npc.BaseDefence = npc.Defence;
                npc.BaseAgility = npc.Agility;

                // 1.3.24: the other six, live and base. A base left at 0 made the attribute 0 at the first
                // RecalculateStats, until a load repaired it; these are the repair's own values
                // (GameEngine.ValidateAndFixNPCBaseStats), so a newcomer is the same before and after a load.
                npc.Dexterity = npc.BaseDexterity = 10 + level * 2 + (npcClass == CharacterClass.Assassin ? level * 3 : 0);
                npc.Stamina = npc.BaseStamina = 10 + level * 4;
                npc.Constitution = npc.BaseConstitution = 10 + level * 2;
                npc.Intelligence = npc.BaseIntelligence = 10 + level * 2 + (npcClass == CharacterClass.Magician ? level * 3 : 0);
                npc.Wisdom = npc.BaseWisdom = 10 + level * 2 + (npcClass is CharacterClass.Cleric or CharacterClass.Paladin ? level * 2 : 0);
                npc.Charisma = npc.BaseCharisma = 10;

                // v0.63.2: single source of truth via GetBaseMaxManaForClass.
                long baseMana = GetBaseMaxManaForClass(npcClass, (int)level);
                npc.MaxMana = baseMana;
                npc.Mana = baseMana;
                npc.BaseMaxMana = baseMana;

                // v0.63.2 Fix B: Give NPCs baseline gear power so they're not
                // naked in combat. Set BaseWeapPow/BaseArmPow so the value
                // survives RecalculateStats() calls. Live WeapPow/ArmPow set
                // too for immediate use; on next RecalculateStats they'll
                // get rebuilt from the Base values plus any equipment (NPCs
                // have no equipment so the Base values are the final answer).
                npc.BaseWeapPow = level * 5;
                npc.BaseArmPow = level * 4;
                npc.WeapPow = npc.BaseWeapPow;
                npc.ArmPow = npc.BaseArmPow;

                // Random alignment
                if (random.Next(2) == 0)
                {
                    npc.Chivalry = 25 + random.Next(75);
                    npc.Darkness = 0;
                }
                else
                {
                    npc.Chivalry = 0;
                    npc.Darkness = 25 + random.Next(75);
                }

                // Create personality profile
                var personality = PersonalityProfile.GenerateForArchetype("commoner");
                personality.Gender = sex == CharacterSex.Female ? GenderIdentity.Female : GenderIdentity.Male;
                // The archetype roll happened with the default (Male) gender, so a female who
                // rolled the same-sex band is currently mislabeled Gay -- fix it to Lesbian before
                // the nudge (which only acts on straights).
                personality.SyncOrientationToGender();
                npc.Personality = personality;
                npc.Brain = new NPCBrain(npc, personality);

                // Pull the new arrival toward whatever diversity gap currently exists
                // in the living population. The default GenerateForArchetype roll is
                // ~95/2/3, so without this nudge the long-running population trends
                // straight as the diversity-floored initial roster ages out.
                NudgeLateJoinerOrientation(npc);

                // Assign faction based on class, alignment, and personality
                npc.NPCFaction = DetermineFactionForNPC(npc);

                // Give immigrants some market inventory
                if (level >= 5 && random.NextDouble() < 0.5)
                {
                    npc.MarketInventory = NPCItemGenerator.GenerateStartingInventory(npc, random.Next(1, 3));
                }

                // v0.64.0 Brain v2 Slice 1: new immigrants get the goal-driven AI.
                // Existing live NPCs stay on the legacy weighted-Markov picker so
                // the two cohorts are telemetry-comparable via npc_decision_log.is_ai_driven.
                npc.IsAIDriven = true;

                return npc;
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("IMMIGRATION",
                    $"Failed to generate immigrant NPC ({race} {sex}): {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Pick a class weighted by inverse population count so underrepresented classes
        /// (especially healers like Cleric/Alchemist) spawn more often.
        /// Respects race/class restrictions.
        /// </summary>
        private CharacterClass PickWeightedClass(CharacterRace race)
        {
            int baseClassCount = 11; // Alchemist(0) through Warrior(10)

            // MysticShaman (enum 16) is eligible for Troll, Orc, Gnoll
            bool shamanEligible = race == CharacterRace.Troll || race == CharacterRace.Orc || race == CharacterRace.Gnoll;

            // Build the list of class indices to consider
            var classIndices = new List<int>();
            for (int i = 0; i < baseClassCount; i++)
                classIndices.Add(i);
            if (shamanEligible)
                classIndices.Add((int)CharacterClass.MysticShaman);

            // Count alive NPCs per class
            var aliveNPCs = spawnedNPCs.Where(n => n.IsAlive && !n.IsDead && !n.IsPermaDead).ToList();
            var classCounts = new Dictionary<int, int>();
            foreach (var idx in classIndices)
                classCounts[idx] = 0;
            foreach (var npc in aliveNPCs)
            {
                int idx = (int)npc.Class;
                if (classCounts.ContainsKey(idx))
                    classCounts[idx]++;
            }

            // Get valid classes for this race
            GameConfig.InvalidCombinations.TryGetValue(race, out var invalidClasses);

            // Build weighted list: weight = max(1, targetPerClass - currentCount)
            // Target is equal share of the population
            int targetPerClass = Math.Max(3, aliveNPCs.Count / classIndices.Count);
            var weights = new Dictionary<int, double>();
            double totalWeight = 0;

            foreach (var i in classIndices)
            {
                var cls = (CharacterClass)i;
                if (invalidClasses != null && invalidClasses.Contains(cls))
                {
                    weights[i] = 0;
                    continue;
                }

                // Classes below target get boosted weight, classes above get reduced weight
                int deficit = targetPerClass - classCounts[i];
                weights[i] = deficit > 0 ? 1.0 + (deficit * 0.5) : 0.3;
                totalWeight += weights[i];
            }

            // Fallback: if no valid classes (shouldn't happen), pure random from base classes
            if (totalWeight <= 0)
                return (CharacterClass)random.Next(baseClassCount);

            // Weighted random selection
            double roll = random.NextDouble() * totalWeight;
            double cumulative = 0;
            foreach (var i in classIndices)
            {
                cumulative += weights.GetValueOrDefault(i, 0);
                if (roll < cumulative)
                    return (CharacterClass)i;
            }

            return (CharacterClass)random.Next(baseClassCount);
        }

        // v1.1.13: legacy uniqueness suffixes; new names never carry one
        private static readonly HashSet<string> RomanNumeralTokens = new(StringComparer.Ordinal)
        {
            "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"
        };

        internal static bool IsRomanNumeralToken(string token) => RomanNumeralTokens.Contains(token);

        private static string[]? _allSurnames;
        /// <summary>
        /// v1.1.13: every surname a generated name can carry, immigrant and family pools.
        /// Read-only union; FamilySystem.GeneratedSurnames keeps its order for its hash.
        /// </summary>
        internal static string[] AllSurnames => _allSurnames ??=
            ImmigrantSurnames.Concat(FamilySystem.GeneratedSurnames)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        /// <summary>
        /// v1.1.13: drop trailing Roman numeral tokens ("Ansel II VI" becomes "Ansel").
        /// A name made only of numerals comes back unchanged, never empty.
        /// </summary>
        public static string StripRomanNumeralSuffix(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return name;
            var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            while (parts.Count > 1 && IsRomanNumeralToken(parts[^1]))
                parts.RemoveAt(parts.Count - 1);
            if (parts.Count == 1 && IsRomanNumeralToken(parts[0])) return name.Trim();
            return string.Join(" ", parts);
        }

        /// <summary>
        /// Is this display name carried by anyone in the live roster, or has it ever
        /// been reserved in NPCNameRegistry?
        /// </summary>
        public bool IsNameInUse(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return NPCNameRegistry.IsTaken(name)
                || spawnedNPCs.Any(n => n.Name2.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Return a display name no NPC has ever carried, and reserve it. Used by
        /// immigrant generation and child / orphan graduation (v0.63.0).
        /// v1.0.4: checks NPCNameRegistry as well as the live roster, so a permadead
        /// NPC's name stays retired after the corpse is pruned. Pass
        /// <paramref name="alreadyReserved"/> when the candidate was reserved for
        /// this very character at birth (children, royal orphans): the registry hit
        /// is its own, so only the live roster is checked for the exact candidate.
        /// v1.1.13: never appends a numeral. Trailing numerals are stripped; a taken
        /// one-word name gets a surname, a taken surnamed name keeps its first name
        /// with another surname, then other first names are tried. With
        /// <paramref name="keepSurname"/> (children) the family surname stays and the
        /// first name changes, from the <paramref name="sex"/> pool when given.
        /// </summary>
        public string DisambiguateNPCName(string candidate, bool alreadyReserved = false, bool keepSurname = false, CharacterSex? sex = null)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return candidate;

            // v1.1.13: the exact reserved candidate keeps its old behaviour, numeral or not
            if (alreadyReserved
                && !spawnedNPCs.Any(n => n.Name2.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
            {
                NPCNameRegistry.Reserve(candidate);
                return candidate;
            }

            // v1.1.13: no numeral or fragment suffix; strip a legacy one, then try surnames
            string stripped = StripRomanNumeralSuffix(candidate);
            if (!IsNameInUse(stripped))
            {
                NPCNameRegistry.Reserve(stripped);
                return stripped;
            }
            foreach (var option in AlternativeNames(stripped, keepSurname, sex))
            {
                if (!IsNameInUse(option))
                {
                    NPCNameRegistry.Reserve(option);
                    return option;
                }
            }
            // v1.1.13: unreachable in practice, a child alone has 6,400 names per surname
            return stripped;
        }

        /// <summary>
        /// v1.1.13: replacement names for a taken name, nearest first. Pools are shuffled
        /// so namesakes do not all land on the same surname.
        /// </summary>
        private IEnumerable<string> AlternativeNames(string name, bool keepSurname, CharacterSex? sex)
        {
            var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // A name made only of numerals has no given name worth keeping
            bool keepGiven = !parts.All(IsRomanNumeralToken);
            string? currentSurname = parts.Length > 1 ? parts[^1] : null;
            // Everything but the surname: "Sir Borin Hammerhand" keeps "Sir Borin"
            string given = parts.Length > 1 ? string.Join(" ", parts[..^1]) : parts[0];
            bool NotCurrent(string s) => currentSurname == null || !s.Equals(currentSurname, StringComparison.OrdinalIgnoreCase);

            var surnames = AllSurnames.OrderBy(_ => random.Next()).ToArray();
            // Other first names come from the sex pool, else the given name's own pool, else both
            string[] firstPool = sex == CharacterSex.Female ? ImmigrantFemaleNames
                : sex == CharacterSex.Male ? ImmigrantMaleNames
                : ImmigrantFemaleNames.Contains(parts[0], StringComparer.OrdinalIgnoreCase) ? ImmigrantFemaleNames
                : ImmigrantMaleNames.Contains(parts[0], StringComparer.OrdinalIgnoreCase) ? ImmigrantMaleNames
                : ImmigrantMaleNames.Concat(ImmigrantFemaleNames).ToArray();
            var firstNames = firstPool.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(_ => random.Next()).ToArray();

            if (keepGiven && keepSurname && currentSurname != null)
            {
                // v1.1.13: a child keeps the family surname and gets another first name
                foreach (var first in firstNames)
                    if (!first.Equals(given, StringComparison.OrdinalIgnoreCase))
                        yield return $"{first} {currentSurname}";
                // v1.1.13: every first name taken with this surname: two first names, surname last
                foreach (var first in firstNames)
                    foreach (var second in firstNames)
                        if (!first.Equals(second, StringComparison.OrdinalIgnoreCase))
                            yield return $"{first} {second} {currentSurname}";
                yield break;
            }

            // Same given name, another surname
            if (keepGiven)
                foreach (var surname in surnames.Where(NotCurrent))
                    yield return $"{given} {surname}";
            // Pool exhausted for this given name: other first names
            foreach (var first in firstNames)
                foreach (var surname in surnames)
                    yield return $"{first} {surname}";
            // Then two surnames
            foreach (var first in firstNames)
                foreach (var a in surnames)
                    foreach (var b in surnames)
                        if (!a.Equals(b, StringComparison.OrdinalIgnoreCase))
                            yield return $"{first} {a} {b}";
        }

        /// <summary>
        /// v1.0.4: roll immigrant names until one has never been used, then reserve it.
        /// If forty rolls all collide, DisambiguateNPCName picks another combination.
        /// </summary>
        private string PickUnusedImmigrantName(CharacterSex sex)
        {
            var firstNames = sex == CharacterSex.Male ? ImmigrantMaleNames : ImmigrantFemaleNames;
            string candidate = "";
            for (int attempt = 0; attempt < 40; attempt++)
            {
                candidate = $"{firstNames[random.Next(firstNames.Length)]} {ImmigrantSurnames[random.Next(ImmigrantSurnames.Length)]}";
                if (!IsNameInUse(candidate)) break;
            }
            return DisambiguateNPCName(candidate);
        }
    }
}
