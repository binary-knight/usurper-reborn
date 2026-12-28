using System;
using System.Collections.Generic;
using System.Linq;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Main save game data structure
    /// </summary>
    public class SaveGameData
    {
        public int Version { get; set; }
        public DateTime SaveTime { get; set; }
        public DateTime LastDailyReset { get; set; }
        public int CurrentDay { get; set; }
        public DailyCycleMode DailyCycleMode { get; set; }
        public PlayerData Player { get; set; } = new();
        public List<NPCData> NPCs { get; set; } = new();
        public WorldStateData WorldState { get; set; } = new();
        public DailySettings Settings { get; set; } = new();

        // Story systems
        public StorySystemsData StorySystems { get; set; } = new();

    }

    /// <summary>
    /// Data for all story/narrative systems
    /// </summary>
    public class StorySystemsData
    {
        // Ocean Philosophy
        public int AwakeningLevel { get; set; }
        public List<int> CollectedFragments { get; set; } = new();
        public CompanionId? FirstRecruit { get; set; }
        public CompanionId? FirstLoss { get; set; }
        public List<int> ExperiencedMoments { get; set; } = new();
        public List<string> OceanInsightIds { get; set; } = new(); // v1.1.12: distinct insights, by source id

        // 1.2.5: moral paradoxes already answered, by paradox id (an old save has none)
        public List<string> CompletedParadoxIds { get; set; } = new();

        // 1.2.5: how often each kind of moral answer was chosen (an old save has all four at zero)
        public int MoralUtilitarianChoices { get; set; }
        public int MoralDeontologicalChoices { get; set; }
        public int MoralVirtueChoices { get; set; }
        public int MoralNihilistChoices { get; set; }

        // Seven Seals
        public List<int> CollectedSeals { get; set; } = new();

        // Companions (story characters like Lyris, Kael, Mira, Vex)
        public List<CompanionSaveInfo> Companions { get; set; } = new();
        public List<int> ActiveCompanionIds { get; set; } = new();
        public List<CompanionDeathInfo> FallenCompanions { get; set; } = new();

        // Dungeon party NPCs (spouses, team members, lovers added via party management)
        public List<string> DungeonPartyNPCIds { get; set; } = new();

        // Dungeon party player echoes (recruited via Team Corner)
        public List<string> DungeonPartyPlayerNames { get; set; } = new();

        // Grief state - full grief system data (supports multiple griefs)
        public int GriefStage { get; set; }  // Legacy field for backwards compatibility
        public int GriefDaysRemaining { get; set; }  // Legacy
        public string GriefCompanionName { get; set; } = "";  // Legacy
        public List<GriefStateSaveData> ActiveGriefs { get; set; } = new();  // Full grief states
        public List<GriefStateSaveData> ActiveNpcGriefs { get; set; } = new();  // NPC teammate grief
        public List<GriefMemorySaveData> GriefMemories { get; set; } = new();  // Memories of fallen

        // Story progression flags
        public Dictionary<string, bool> StoryFlags { get; set; } = new();
        public int CurrentCycle { get; set; } = 1;
        public List<int> CompletedEndings { get; set; } = new();

        // Collected artifacts (ArtifactType as int)
        public List<int> CollectedArtifacts { get; set; } = new();

        // Old God defeat states - OldGodType (int) -> GodStatus (int)
        // Tracks which Old Gods have been defeated, saved, allied, etc.
        public Dictionary<int, int> OldGodStates { get; set; } = new();
        // v0.57.2 — per-god "has the player actually met this one" flag, separate from Status so
        // players in non-terminal states (e.g. Maelketh starts Corrupted) still get proper
        // encountered-tracking on the Main Street [P] Progress screen. List of god-type ints.
        public List<int>? OldGodsEncountered { get; set; }

        // 1.3.10: the story chapter (StoryChapter as int), the StoryFlag bits and the major choices. An old save
        // has none of them and loads at the first chapter with no bits and no choices.
        public int CurrentChapter { get; set; }
        public int StoryFlagBits { get; set; }
        public List<MajorChoiceSaveData> MajorChoices { get; set; } = new();

        // God worship - player name -> god name
        public Dictionary<string, string> PlayerGods { get; set; } = new();

        // Family system - children
        public List<ChildData> Children { get; set; } = new();

        // Jungian Archetype tracking
        public ArchetypeTrackerData? ArchetypeTracker { get; set; }

        // Royal Court Political Systems
        public RoyalCourtSaveData? RoyalCourt { get; set; }

        // Relationship System - all character relationships
        public List<RelationshipSaveData> Relationships { get; set; } = new();

        // ===== NEW NARRATIVE SYSTEMS =====

        // Stranger/Noctura Encounter System
        public StrangerEncounterData? StrangerEncounters { get; set; }

        // Faction System
        public FactionSaveData? Factions { get; set; }

        // Town NPC Story System (memorable NPCs with arcs)
        public TownNPCStorySaveData? TownNPCStories { get; set; }

        // Dream System
        public DreamSaveData? Dreams { get; set; }

        // NPC Marriage System - tracks NPC-to-NPC marriages
        public List<NPCMarriageSaveData> NPCMarriages { get; set; } = new();

        // Affairs System - tracks player affairs with married NPCs
        public List<AffairSaveData> Affairs { get; set; } = new();

        // Social emergence - cultural memes (v0.42.0)
        public CulturalMemeSaveData? CulturalMemes { get; set; }

        // Amnesia System
        public AmnesiaData? Amnesia { get; set; }

        // 1.2.8: Betrayal System; null in a save written before 1.2.8
        public BetrayalSaveData? Betrayal { get; set; }
    }

    /// <summary>
    /// 1.2.8: the betrayal state of one character: each betrayer's profile, the betrayal records and
    /// the companion who left after a team betrayal. Enums are stored as numbers.
    /// </summary>
    public class BetrayalSaveData
    {
        public List<BetrayalProfileSaveData> Profiles { get; set; } = new();
        public List<ActiveBetrayalSaveData> Records { get; set; } = new();
        public int? DepartedCompanionId { get; set; }
    }

    public class BetrayalProfileSaveData
    {
        public string NPCId { get; set; } = "";
        public int BetrayalPoints { get; set; }
        public bool IsPendingBetrayal { get; set; }
        public string TriggerReason { get; set; } = "";
        public bool HasBetrayed { get; set; }
        public bool WasForgiven { get; set; }
        public int BetrayalDay { get; set; }
        public bool WarningShown { get; set; }
        public List<KindnessAct> ActsOfKindness { get; set; } = new();
    }

    public class ActiveBetrayalSaveData
    {
        public string NPCId { get; set; } = "";
        public int Type { get; set; }
        public int Day { get; set; }
        public bool IsSacrifice { get; set; }
        public bool CanBeResolved { get; set; }
        public bool IsResolved { get; set; }
        public int Resolution { get; set; }
    }

    /// <summary>
    /// Save data for an NPC-to-NPC marriage
    /// </summary>
    public class NPCMarriageSaveData
    {
        public string Npc1Id { get; set; } = "";
        public string Npc2Id { get; set; } = "";
    }

    /// <summary>
    /// Save data for a player's affair with a married NPC
    /// </summary>
    public class AffairSaveData
    {
        public string MarriedNpcId { get; set; } = "";
        public string SeducerId { get; set; } = "";
        public int AffairProgress { get; set; }
        public int SecretMeetings { get; set; }
        public int SpouseSuspicion { get; set; }
        public bool IsActive { get; set; }
        public DateTime LastInteraction { get; set; }
    }


    /// <summary>1.3.10: one major story choice as saved (StoryProgressionSystem.MajorChoices).</summary>
    public class MajorChoiceSaveData
    {
        public string ChoiceId { get; set; } = "";
        public string SelectedOption { get; set; } = "";
        public int AlignmentImpact { get; set; }
    }

    public class CompanionSaveInfo
    {
        public int Id { get; set; }
        public bool IsRecruited { get; set; }
        public bool IsActive { get; set; }
        public bool IsDead { get; set; }
        public int LoyaltyLevel { get; set; }
        public int TrustLevel { get; set; }
        public int RomanceLevel { get; set; }
        public bool PersonalQuestStarted { get; set; }
        public bool PersonalQuestCompleted { get; set; }
        public bool PersonalQuestSuccess { get; set; }
        public int PersonalQuestBeat { get; set; }  // v0.65.4: quest-chain beat progress (0-2)
        public int RecruitedDay { get; set; }
        public List<CompanionEvent> History { get; set; } = new();
        public DeathType? DeathType { get; set; }
        public int HealingPotions { get; set; }
        public int ManaPotions { get; set; }
        public int? CurrentHP { get; set; }
        public long? CurrentMana { get; set; }

        // Level and experience
        public int Level { get; set; }
        public long Experience { get; set; }

        // Base stats (to preserve level-up gains)
        public int BaseStatsHP { get; set; }
        public int BaseStatsAttack { get; set; }
        public int BaseStatsDefense { get; set; }
        public int BaseStatsMagicPower { get; set; }
        public int BaseStatsSpeed { get; set; }
        public int BaseStatsHealingPower { get; set; }

        // Secondary stats
        public int Constitution { get; set; } = 10;
        public int Intelligence { get; set; } = 10;
        public int Wisdom { get; set; } = 10;
        public int Charisma { get; set; } = 10;
        public int Dexterity { get; set; } = 10;
        public int Agility { get; set; } = 10;

        // Equipment (slot enum int -> equipment database ID)
        public Dictionary<int, int> EquippedItemsSave { get; set; } = new();

        // Disabled ability IDs
        public List<string> DisabledAbilities { get; set; } = new();

        // 1.3.8: disabled spell names and the recruit time (MinValue when a save has none)
        public List<string> DisabledSpells { get; set; } = new();
        public DateTime RecruitedDate { get; set; } = DateTime.MinValue;

        // Skill proficiency (stored as int values of TrainingSystem.ProficiencyLevel)
        public Dictionary<string, int> SkillProficiencies { get; set; } = new();
        public Dictionary<string, int> SkillTrainingProgress { get; set; } = new();

        // Companion's personal inventory ("bag"). Items transferred via combat loot,
        // Home/Team Corner/dungeon Party Inventory viewer. v0.57.3+.
        public List<InventoryItemData> Inventory { get; set; } = new();
    }

    public class CompanionDeathInfo
    {
        public int CompanionId { get; set; }
        public int DeathType { get; set; }
        public string Circumstance { get; set; } = "";
        public string LastWords { get; set; } = "";
        public int DeathDay { get; set; }
        public int PlayerLevel { get; set; }
    }

    // Keep the amounts until the next menu, even if the player disconnects mid-action.
    public sealed record TeamWageReceipt(int Hires, long Due, long Paid, long Remaining);

    /// <summary>
    /// Player data for save system
    /// </summary>
    public class PlayerData
    {
        // Unique player identifier (critical for romance/family systems)
        public string Id { get; set; } = "";

        // Basic info
        public string Name1 { get; set; } = "";
        public string Name2 { get; set; } = "";
        public string RealName { get; set; } = "";
        
        // Core stats
        public int Level { get; set; }
        public long Experience { get; set; }
        public long HP { get; set; }
        public long MaxHP { get; set; }
        public long Gold { get; set; }
        public long BankGold { get; set; }
        public bool BankGuard { get; set; }
        public long BankWage { get; set; }
        public long BankLoan { get; set; }
        public long BankInterest { get; set; }
        public int BankRobberyAttempts { get; set; }
        // v1.1.1: daily counters that lived only in memory, so a relog refilled them
        public int MarryActions { get; set; }
        public int WolfFeed { get; set; }
        public int RoyalAdoptions { get; set; }
        public int Wrestlings { get; set; }
        // v1.2 (design item C): haggling attempts and shop bars were memory-only (refilled by relog)
        public byte WeapHag { get; set; } = 3;
        public byte ArmHag { get; set; } = 3;
        public int WeaponShopBarredUntilDay { get; set; }
        public int ArmorShopBarredUntilDay { get; set; }
        public byte MagicHag { get; set; } = 3; // v1.2.4: magic shop haggling
        public int MagicShopBarredUntilDay { get; set; }
        public string? PendingGroupDeath { get; set; } // v1.2 (design item B)
        public int GymSessions { get; set; }
        public int PickPocketAttempts { get; set; }
        public int Massage { get; set; }
        public int UmanBearTries { get; set; }
        public int TempleResurrectionsUsed { get; set; }

        // Resurrection & Church
        public int Resurrections { get; set; }
        public int ResurrectionsUsed { get; set; }
        public int MaxResurrections { get; set; } = 3;
        // v0.60.0 beta: total deaths this playthrough (resets on NG+).
        public int PlaythroughDeaths { get; set; }
        public int PresentDays { get; set; } // v1.2 (design item F)
        public List<string> PendingSpouseLetters { get; set; } = new(); // v1.2.4 (design item F): neglect letters not yet shown
        public bool BannedFromChurch { get; set; }
        public int BlessingsReceived { get; set; }
        public long ChurchDonations { get; set; }
        public int SacrificesMade { get; set; }
        public int HealingsReceived { get; set; }
        public bool HasHolyWater { get; set; }
        public int BardSongsLeft { get; set; }

        // Kingdom & Crime
        public int DaysInPower { get; set; }
        public long Thievery { get; set; }
        public int WantedLvl { get; set; }
        public bool TaxRelief { get; set; }
        public long RoyTaxPaid { get; set; }
        public int KingVotePoll { get; set; }
        public int KingLastVote { get; set; }
        public bool ThroneChallengedToday { get; set; }
        public int TotalExecutions { get; set; }
        public int ExecutionsToday { get; set; }
        public bool PlayerImprisonedToday { get; set; }
        public int NPCsImprisonedToday { get; set; }

        // Family & Misc
        public int Kids { get; set; }
        public int DisRes { get; set; }
        public int AgePlus { get; set; }

        // Attributes
        public long Strength { get; set; }
        public long Defence { get; set; }
        public long Stamina { get; set; }
        public long Agility { get; set; }
        public long Charisma { get; set; }
        public long Dexterity { get; set; }
        public long Wisdom { get; set; }
        public long Intelligence { get; set; }
        public long Constitution { get; set; }
        public long Mana { get; set; }
        public long MaxMana { get; set; }

        // Equipment and items
        public long Healing { get; set; }  // CRITICAL: Healing potions count
        public long ManaPotions { get; set; }  // Mana potions (bought at Magic Shop)
        public int Antidotes { get; set; }  // Antidote potions
        public long WeapPow { get; set; }  // CRITICAL: Weapon power
        public long ArmPow { get; set; }   // CRITICAL: Armor power
        
        // Character details
        public CharacterRace Race { get; set; }
        public CharacterClass Class { get; set; }
        public char Sex { get; set; }
        public int Orientation { get; set; } // SexualOrientation enum
        public int Age { get; set; }
        public DifficultyMode Difficulty { get; set; } = DifficultyMode.Normal;
        public int NightmareStartLevel { get; set; } = 0; // v0.65.7 audit F1: Nightmare achievement anchor
        
        // Game state
        public string CurrentLocation { get; set; } = "";
        public int TurnCount { get; set; }  // World simulation turn counter (counts up from 0)
        public int TurnsRemaining { get; set; }  // Legacy: now just stores manual override
        public int GameTimeMinutes { get; set; }  // Single-player time-of-day: minutes since midnight (0-1439)
        public int DaysInPrison { get; set; }
        public DateTime PrisonCountedAt { get; set; }  // 1.3.18: UTC, when DaysInPrison was last right (PrisonSentence)
        public bool IsMurderConvict { get; set; }  // Maximum security — no escape/bail/rescue
        public bool CellDoorOpen { get; set; }  // Has been rescued
        public string RescuedBy { get; set; } = "";  // Name of rescuer
        public int PrisonEscapes { get; set; }  // Escape attempts remaining
        
        // Daily limits
        public int Fights { get; set; }
        public int PFights { get; set; }
        public int TFights { get; set; }
        public int Thiefs { get; set; }
        public int Brawls { get; set; }
        public int Assa { get; set; }
        public int DarkNr { get; set; }  // Dark deeds remaining today
        public int ChivNr { get; set; }  // Chivalry deeds remaining today
        
        // Items and equipment
        public int[] Items { get; set; } = new int[0];
        public int[] ItemTypes { get; set; } = new int[0];

        // NEW: Modern RPG Equipment System
        public Dictionary<int, int> EquippedItems { get; set; } = new(); // EquipmentSlot -> Equipment ID

        // Curse status for equipped items
        public bool WeaponCursed { get; set; }
        public bool ArmorCursed { get; set; }
        public bool ShieldCursed { get; set; }

        // Player inventory (dungeon loot, etc.)
        public List<InventoryItemData> Inventory { get; set; } = new();

        // Dynamic equipment (items equipped from inventory/dungeon loot that need to be restored)
        public List<DynamicEquipmentData> DynamicEquipment { get; set; } = new();

        // Base stats (without equipment bonuses)
        public long BaseStrength { get; set; }
        public long BaseDexterity { get; set; }
        public long BaseConstitution { get; set; }
        public long BaseIntelligence { get; set; }
        public long BaseWisdom { get; set; }
        public long BaseCharisma { get; set; }
        public long BaseMaxHP { get; set; }
        public long BaseMaxMana { get; set; }
        public long BaseDefence { get; set; }
        public long BaseStamina { get; set; }
        public long BaseAgility { get; set; }

        // Ruler status
        public bool King { get; set; }  // Is the player the current ruler?

        // Social/Team
        public string Team { get; set; } = "";
        public string TeamPassword { get; set; } = "";
        public bool IsTeamLeader { get; set; }
        public int TeamRec { get; set; }  // Team record, days had town
        public int BGuard { get; set; }   // Type of guard
        public long CityTaxEarnedThisWeek { get; set; }  // v0.57.10: weekly city-tax income
        public long CityTaxEarnedLifetime { get; set; }  // v0.57.10: lifetime city-tax income

        // Status
        public long Chivalry { get; set; }
        public long Darkness { get; set; }
        public int Fame { get; set; }
        public int Mental { get; set; }
        public int MentalSchema { get; set; }  // v1.1.15: 0 = a save written before Mental existed; old saves read 0
        public int MentalStrainRemainder { get; set; }  // v1.1.15: dungeon strain toward the next Mental point
        public int WillowDraughts { get; set; }  // v1.1.15: Willow Draughts carried, 0..GameConfig.MaxWillowDraughts
        public int MentalRecoveryUsedToday { get; set; }  // v1.1.15: MentalDailySource flags already used today
        public bool MentalBroken { get; set; }  // v1.1.15: Broken collapse affliction
        public bool MentalHintShown { get; set; }  // v1.1.15: first drop-below-75 Mental hint already shown
        public int MentalDrugBoost { get; set; }  // v1.1.15: pending drug-high Mental boost to crash later
        public int MentalDrugUses { get; set; }  // v1.1.15: drug uses within the tolerance window
        public int MentalLastDrugDay { get; set; }  // v1.1.15: DailySystemManager.CurrentDay of the last drug use
        public int Poison { get; set; }
        public int PoisonTurns { get; set; }  // Remaining turns of poison

        // Active status effects (StatusEffect -> remaining duration in rounds)
        public Dictionary<int, int> ActiveStatuses { get; set; } = new();
        public int GnollP { get; set; }  // Gnoll poison (temporary)
        public int Addict { get; set; }  // Drug addiction level
        public int SteroidDays { get; set; }  // Days remaining on steroids
        public int DrugEffectDays { get; set; }  // Days remaining on drug effects
        public int ActiveDrug { get; set; }  // Currently active drug type (DrugType enum)
        public int Mercy { get; set; }   // Mercy counter

        // Disease status
        public bool Blind { get; set; }
        public bool Plague { get; set; }
        public bool Smallpox { get; set; }
        public bool Measles { get; set; }
        public bool Leprosy { get; set; }
        public bool LoversBane { get; set; }  // STD from Love Street

        // Divine Wrath System - punishment for betraying your god
        public int DivineWrathLevel { get; set; }           // 0 = none, 1-3 = severity
        public string AngeredGodName { get; set; } = "";    // The god that was angered
        public string BetrayedForGodName { get; set; } = ""; // The god player sacrificed to instead
        public bool DivineWrathPending { get; set; }        // Has punishment triggered yet?
        public int DivineWrathTurnsRemaining { get; set; }  // Turns until wrath fades

        // Royal Loan (from the Crown)
        public long RoyalLoanAmount { get; set; }
        public int RoyalLoanDueDay { get; set; }
        public bool RoyalLoanBountyPosted { get; set; }

        // Noble Title (knighthood from king)
        public string? NobleTitle { get; set; }
        public bool IsKnighted { get; set; }

        // v0.65.1: family surname chosen at marriage (display-only; Name2 stays the key)
        public string FamilySurname { get; set; } = "";

        // v0.65.1: per-teammate AI combat-skill toggles (non-companion dungeon teammates)
        public Dictionary<string, List<string>> TeammateDisabledAbilities { get; set; } = new();
        public Dictionary<string, int> TeammateStances { get; set; } = new(); // v1.1.3
        public bool SharedPotionBelt { get; set; } // v1.1.3
        public Dictionary<string, List<string>> TeammateDisabledSpells { get; set; } = new();

        // v0.60.11: Anchor Road Gauntlet champion tier (0=None .. 5=GrandChampion).
        public int ArenaChampionTier { get; set; }

        // Royal Mercenaries (hired bodyguards for king's dungeon party)
        public List<RoyalMercenarySaveData>? RoyalMercenaries { get; set; }

        // Blood Price / Murder Weight System (v0.42.0)
        public float MurderWeight { get; set; }
        public List<string> PermakillLog { get; set; } = new();
        public DateTime LastMurderWeightDecay { get; set; } = DateTime.MinValue;

        // Dev menu flag - permanently disables Steam achievements
        public bool DevMenuUsed { get; set; }

        // Character settings
        public bool AutoHeal { get; set; }  // Auto-heal in battle
        public CombatSpeed CombatSpeed { get; set; } = CombatSpeed.Normal;  // Combat text speed
        public bool SkipIntimateScenes { get; set; }  // Skip detailed intimate scenes (fade to black)
        public bool ScreenReaderMode { get; set; }  // Simplified text for screen readers (accessibility)
        public bool CompactMode { get; set; }  // Compact menus for mobile/small screen SSH
        public bool AutoLook { get; set; }  // Online/MUD: auto-redraw location screen after each action
        public bool DungeonAutoMap { get; set; }  // Compact floor map rendered with every dungeon room view
        public bool DisableCharacterMonsterArt { get; set; }  // Skip portrait + monster + Old God art (without going full SR)
        public string Language { get; set; } = "en";  // Player language preference
        public ColorThemeType ColorTheme { get; set; } = ColorThemeType.Default;  // Player-selected color theme
        public bool AutoLevelUp { get; set; } = true;  // Auto-level on XP threshold (default on)
        public bool AutoEquipDisabled { get; set; }  // Shop purchases go to inventory
        public int AutoCombatHealPercent { get; set; } = 50;  // v1.1.13: auto-combat potion threshold, HP %; old saves read 50
        public bool ClassicMainStreet { get; set; }  // v1.1.14: true when the classic layout is shown; still written for older builds, no longer read for the layout
        public bool DistrictsMainStreet { get; set; }  // 2.0: districts Main Street layout; old saves read false (classic)
        public bool MenuKeysNeedEnter { get; set; } = true;  // v1.1.15: console menus wait for Enter; old saves read true
        public bool WebMenuKeysNeedEnter { get; set; } = false;  // 1.3.9: web client menus wait for Enter; old saves read false (one key)
        public int ClassicTipDraws { get; set; }  // v1.1.14: switch-to-classic tip draws so far; old saves read 0
        public int DateFormatPreference { get; set; }  // 0=MM/DD, 1=DD/MM, 2=YYYY-MM-DD
        public bool AutoRedistributeXP { get; set; } = true; // Auto-redistribute XP when teammates die
        public int Specialization { get; set; }  // v0.65.4: player class specialization (ClassSpecialization as int; 0 = None)
        public int[]? TeamXPPercent { get; set; }  // Per-slot XP percentage distribution (player + 4 teammates)
        public bool TeamXPIsExplicit { get; set; }  // v0.57.2: player has explicitly set their XP split, so auto-distribute won't override it
        public bool TeamXPEvenSplit { get; set; }   // v1.0.4: even split that follows party changes (see CombatEngine.ResolveTeamXPShares)
        public int Loyalty { get; set; }    // Loyalty percentage (0-100)
        public int Haunt { get; set; }      // How many demons haunt player
        public char Master { get; set; }    // Level master player uses
        public bool WellWish { get; set; }  // Has visited wishing well

        // Physical appearance
        public int Height { get; set; }
        public int Weight { get; set; }
        public int Eyes { get; set; }
        public int Hair { get; set; }
        public int Skin { get; set; }

        // Character flavor text
        public List<string> Phrases { get; set; } = new();      // Combat phrases (6 phrases)
        public List<string> Description { get; set; } = new();  // Character description (4 lines)
        
        // Relationships
        public Dictionary<string, float> Relationships { get; set; } = new();

        // Romance Tracker Data
        public RomanceTrackerData RomanceData { get; set; } = new();

        // Quests
        public List<QuestData> ActiveQuests { get; set; } = new();
        
        // Achievements
        public Dictionary<string, bool> Achievements { get; set; } = new();

        // Learned combat abilities (non-caster classes)
        public List<string> LearnedAbilities { get; set; } = new();

        // Combat quickbar slots 1-9 (spell IDs like "spell:5" or ability IDs like "power_strike")
        public List<string?> Quickbar { get; set; } = new();

        // Training system
        public int Trains { get; set; }  // Training sessions available
        public int TrainingPoints { get; set; }
        public Dictionary<string, int> SkillProficiencies { get; set; } = new();  // Skill name -> proficiency level
        public Dictionary<string, int> SkillTrainingProgress { get; set; } = new();  // Skill name -> progress

        // v0.57.14: Per-channel chat mutes (gossip, shout, guild, tell). Persisted as a
        // List<string> for simple JSON serialization; loaded into Character.MutedChannels
        // (HashSet<string>) via SaveSystem on save/load.
        public List<string> MutedChannels { get; set; } = new();

        // Gold-based stat training (v0.30.9)
        public Dictionary<string, int> StatTrainingCounts { get; set; } = new();

        // NPC team wage tracking (v0.30.9)
        public Dictionary<string, int> UnpaidWageDays { get; set; } = new();

        // Crafting Materials (v0.30.9)
        public Dictionary<string, int> CraftingMaterials { get; set; } = new();

        // Spells array: [spellIndex][0=known, 1=mastered]
        public List<List<bool>> Spells { get; set; } = new();

        // Combat skills array
        public List<int> Skills { get; set; } = new();

        // Legacy equipment slots (for backwards compatibility)
        public int LHand { get; set; }
        public int RHand { get; set; }
        public int Head { get; set; }
        public int Body { get; set; }
        public int Arms { get; set; }
        public int LFinger { get; set; }
        public int RFinger { get; set; }
        public int Legs { get; set; }
        public int Feet { get; set; }
        public int Waist { get; set; }
        public int Neck { get; set; }
        public int Neck2 { get; set; }
        public int Face { get; set; }
        public int Shield { get; set; }
        public int Hands { get; set; }
        public int ABody { get; set; }

        // Combat flags
        public bool Immortal { get; set; }
        public string BattleCry { get; set; } = "";
        public int BGuardNr { get; set; }  // Number of door guards

        // Kill statistics
        public int MKills { get; set; }   // Monster kills
        public int MDefeats { get; set; } // Monster defeats
        public int PKills { get; set; }   // Player kills
        public int PDefeats { get; set; } // Player defeats

        // Timestamps
        public DateTime LastLogin { get; set; }
        public DateTime AccountCreated { get; set; }

        // Note: Gym removed - these fields kept for save compatibility but unused
        public DateTime LastStrengthTraining { get; set; }
        public DateTime LastDexterityTraining { get; set; }
        public DateTime LastTugOfWar { get; set; }
        public DateTime LastWrestling { get; set; }

        // Player statistics
        public PlayerStatistics? Statistics { get; set; }

        // Player achievements
        public PlayerAchievementsData? AchievementsData { get; set; }

        // Home Upgrade System (v0.44.0 overhaul)
        public int HomeLevel { get; set; } = 0;
        public int ChestLevel { get; set; } = 0;
        public int TrainingRoomLevel { get; set; } = 0;
        public int GardenLevel { get; set; } = 0;
        public int BedLevel { get; set; } = 0;
        public int HearthLevel { get; set; } = 0;
        public bool HasTrophyRoom { get; set; } = false;
        public bool HasTeleportCircle { get; set; } = false;
        public bool HasLegendaryArmory { get; set; } = false;
        public bool HasVitalityFountain { get; set; } = false;
        public bool HasStudy { get; set; } = false;
        public bool HasServants { get; set; } = false;
        public bool HasReinforcedDoor { get; set; } = false;
        public int PermanentDamageBonus { get; set; } = 0;
        public int PermanentDefenseBonus { get; set; } = 0;
        public long BonusMaxHP { get; set; } = 0;
        public long BonusWeapPow { get; set; } = 0;
        public long BonusArmPow { get; set; } = 0;
        public int HomeRestsToday { get; set; } = 0;
        public int HerbsGatheredToday { get; set; } = 0;
        public int WellRestedCombats { get; set; } = 0;
        public float WellRestedBonus { get; set; } = 0f;
        public int Fatigue { get; set; } = 0;
        public int LoversBlissCombats { get; set; } = 0;
        public float LoversBlissBonus { get; set; } = 0f;
        public float CycleExpMultiplier { get; set; } = 1.0f;
        public List<InventoryItemData>? ChestContents { get; set; }

        // Herb pouch inventory (v0.48.5)
        public int HerbHealing { get; set; }
        public int HerbIronbark { get; set; }
        public int HerbFirebloom { get; set; }
        public int HerbSwiftthistle { get; set; }
        public int HerbStarbloom { get; set; }
        public int HerbBuffType { get; set; }
        public int HerbBuffCombats { get; set; }
        public float HerbBuffValue { get; set; }
        public int HerbExtraAttacks { get; set; }

        // God Slayer buff (post-Old God victory, v0.49.3)
        public int GodSlayerCombats { get; set; }
        public float GodSlayerDamageBonus { get; set; }
        public float GodSlayerDefenseBonus { get; set; }

        // Song buff properties (Music Shop performances)
        public int SongBuffType { get; set; }
        public int SongBuffCombats { get; set; }
        public float SongBuffValue { get; set; }
        public float SongBuffValue2 { get; set; }
        public List<int> HeardLoreSongs { get; set; } = new();

        // Food buff properties (Inn meals, v0.54.2)
        public int FoodBuffType { get; set; }
        public int FoodBuffCombats { get; set; }
        public float FoodBuffValue { get; set; }
        public int MealsToday { get; set; }
        public int InnDuelsToday { get; set; }
        public bool TavernStrangerTalkedToday { get; set; }

        // Dungeon Settlements & Wilderness (v0.49.4)
        public List<string> VisitedSettlements { get; set; } = new();
        public List<string> SettlementLoreRead { get; set; } = new();
        public int WildernessExplorationsToday { get; set; }
        public int WildernessRevisitsToday { get; set; }
        public List<string> WildernessDiscoveries { get; set; } = new();

        // Dark Pact & Evil Deed tracking (v0.49.4)
        public int DarkPactCombats { get; set; }
        public float DarkPactDamageBonus { get; set; }
        public bool HasShatteredSealFragment { get; set; }
        public bool HasTouchedTheVoid { get; set; }

        // NPC Settlement buffs (v0.49.5)
        public int SettlementBuffType { get; set; }
        public int SettlementBuffCombats { get; set; }
        public float SettlementBuffValue { get; set; }
        public int SmugglersCachePurchases { get; set; }   // 1.3.10 (P6)
        public bool SettlementGoldClaimedToday { get; set; }
        public bool SettlementHerbClaimedToday { get; set; }
        public bool SettlementShrineUsedToday { get; set; }
        public bool JailbreakAttemptedToday { get; set; }   // 1.3.2: absent in an older save, which loads false
        public bool SettlementCircleUsedToday { get; set; }
        public bool SettlementWorkshopUsedToday { get; set; }
        public int WorkshopBuffCombats { get; set; } = 0;

        // Faction consumable properties (v0.40.2)
        public int PoisonCoatingCombats { get; set; }
        public int ActivePoisonType { get; set; }   // PoisonType enum cast to int
        public int PoisonVials { get; set; }
        public int SmokeBombs { get; set; }
        public int InnerSanctumLastDay { get; set; }

        // Daily tracking (real-world-date based, online mode)
        public DateTime LastDailyResetBoundary { get; set; }
        public int SmiteChargesRemaining { get; set; }
        public TeamWageReceipt[]? PendingWageReceipts { get; set; }
        public DateTime LastPrayerRealDate { get; set; }
        public DateTime LastInnerSanctumRealDate { get; set; }
        public DateTime LastBindingOfSoulsRealDate { get; set; }
        public int SethFightsToday { get; set; }
        public int ArmWrestlesToday { get; set; }
        public int SethDefeatsTotal { get; set; }   // Lifetime Seth Able defeats (persistent)
        public int RoyQuestsToday { get; set; }
        public int Quests { get; set; }            // total completed missions/quests
        public long RoyQuests { get; set; }        // royal quests accomplished

        // Dark Alley Overhaul (v0.41.0)
        public int GroggoShadowBlessingDex { get; set; }
        public List<TimedStatBuffData> TimedStatBuffs { get; set; } = new();   // 1.2.0
        public bool ArtifactStatsApplied { get; set; }   // 1.2.0: false in older saves, so the login restore runs once
        public bool CycleStatBonusApplied { get; set; }  // 1.2.0: false in older saves, so the NG+ backfill runs once
        public bool VoidreaverConstitutionApplied { get; set; }  // 1.3.7: false in older saves, so the Voidreaver top-up runs once
        public int SteroidShopPurchases { get; set; }
        public int AlchemistINTBoosts { get; set; }
        public int GamblingRoundsToday { get; set; }
        public int PitFightsToday { get; set; }
        public int DesecrationsToday { get; set; }
        public int ConfessionsToday { get; set; }
        public int MurdersToday { get; set; }
        public int ReforgesToday { get; set; }   // v1.1.7
        public int SparesToday { get; set; }
        public int TeamWarsToday { get; set; }
        public int DrinkingGamesToday { get; set; }
        public int LoveStreetVisitsToday { get; set; }
        public int IntimateEncountersToday { get; set; }
        public int GauntletRunsToday { get; set; }
        public bool MarshToadAntidoteClaimedToday { get; set; }
        public int TributeDemandsToday { get; set; }            // v0.62.x Phase 3 (Dread reward loop)
        public bool FreeBlessingClaimedToday { get; set; }      // v0.62.x Phase 3 (Renown reward loop)
        // v0.62.x Phase 4 (Mercenary board)
        public int MercContractsCompleted { get; set; }
        public int MercContractsClaimedToday { get; set; }
        public DateTime LastMercBoardRefreshUtc { get; set; }
        public Dictionary<int, int> DailyMercStandingGain { get; set; } = new();
        // v0.62.x Phase 5 (Black Market rotation)
        public int BlackMarketStockSeed { get; set; }
        public DateTime LastBlackMarketRefreshUtc { get; set; }
        public List<InventoryItemData>? BlackMarketStock { get; set; } // v1.1.1: the rotation itself; relog used to re-roll it. Null = legacy save (re-roll); empty = sold out today
        // v0.62.x Phase 6 (Sanctum -- Light activity hub)
        public int AlmsGivenToday { get; set; }
        public int OrphanageGiftsToday { get; set; }
        public int HospiceTithesToday { get; set; }
        public long LifetimeCharityGoldDonated { get; set; }
        // v0.61.0 Druid's Shrines
        public string AttunedShrineId { get; set; } = "";
        public DateTime AttunedShrineExpiresUtc { get; set; } = DateTime.MinValue;
        // v0.61.3: single-player game-day expiration. See Character.AttunedShrineExpiresGameDay.
        public int AttunedShrineExpiresGameDay { get; set; } = 0;
        public Dictionary<string, int> ShrineFavor { get; set; } = new();
        // v0.62.0 Dungeon Discoveries: ids of one-time discoveries already found.
        public List<string> DiscoveredFeatureIds { get; set; } = new();
        // v0.63.0 slice 2 (relationship completion): adult-child NPCs whose recognition
        // moment has already fired. Persists across logins so the cinematic plays once
        // per child per cycle. NG+ resets via CreateNewGame's relationship reset path.
        public List<string> RecognizedChildren { get; set; } = new();
        // v0.63.0 slice 3: locked once the inheritance cinematic has fired (prevents
        // double-distribution on a malformed save). Resets on NG+.
        public bool PermadeathInheritanceClaimed { get; set; } = false;
        // v0.63.0 slice 3 D5: lifetime family arcs counter. Survives NG+ via explicit
        // carryover in CreateNewGame (mirrors MercContractsCompleted pattern). Each
        // completed arc grants +5 starting CHA at next character creation (cap +25).
        public int CompletedFamilyArcs { get; set; } = 0;
        public List<string> CompletedArcChildNames { get; set; } = new();
        // v0.61.0 Beast Taming
        public List<PetSaveData> PetRoster { get; set; } = new();
        public string ActivePetId { get; set; } = "";
        public DateTime LastPartnerBondingUtc { get; set; }
        public DateTime LastRiteOfReturnUtc { get; set; } // v0.65.6 Temple Rite of Return wall-clock cooldown
        public List<DyingMessageSaveData> DyingMessages { get; set; } = new();   // 1.3.10: dying wish messages to deliver
        public long LoanAmount { get; set; }
        public int LoanDaysRemaining { get; set; }
        public long LoanInterestAccrued { get; set; }
        public int DarkAlleyReputation { get; set; }
        public Dictionary<int, int>? DrugTolerance { get; set; }
        public bool SafeHouseResting { get; set; }

        // Daily Login Streak (v0.52.0)
        public int LoginStreak { get; set; }
        public int LongestLoginStreak { get; set; }
        public string LastLoginDate { get; set; } = "";

        // Blood Moon Event (v0.52.0)
        public int BloodMoonDay { get; set; }
        public bool IsBloodMoon { get; set; }

        // Weekly Power Rankings (v0.52.0)
        public int WeeklyRank { get; set; }
        public int PreviousWeeklyRank { get; set; }
        public string RivalName { get; set; } = "";
        public int RivalLevel { get; set; }

        // Recurring Duelist Rival
        public DuelistData? RecurringDuelist { get; set; }

        // Dungeon progression - tracks which boss/seal floors have been cleared
        public HashSet<int> ClearedSpecialFloors { get; set; } = new();

        // Dungeon floor persistence - tracks room state, respawn timers, etc.
        public Dictionary<int, DungeonFloorStateData> DungeonFloorStates { get; set; } = new();

        // Last dungeon floor the player was on (resume-where-you-left-off on re-entry).
        public int LastDungeonFloor { get; set; } = 0;

        // Hint system - tracks which contextual hints have been shown to the player
        public HashSet<string> HintsShown { get; set; } = new();

        // Immortal Ascension System (v0.45.0)
        public bool IsImmortal { get; set; }
        public string DivineName { get; set; } = "";
        public int GodLevel { get; set; }
        public long GodExperience { get; set; }
        public int DeedsLeft { get; set; }
        public string GodAlignment { get; set; } = "";
        public DateTime AscensionDate { get; set; }
        public bool HasEarnedAltSlot { get; set; }  // Account has earned the alt character slot
        public string WorshippedGod { get; set; } = "";  // Mortal worship: DivineName of an immortal player-god
        public int GodFavor { get; set; }  // 1.2.0: Favor 0..100 with the worshipped god
        public string GodFavorGod { get; set; } = "";  // 1.2.0: the god GodFavor belongs to
        public int GodFavorSchema { get; set; }  // 1.2.0: 0 = a save from before Favor; old saves read 0
        public Dictionary<string, int> GodFavorDayGains { get; set; } = new();  // 1.2.0: FavorSource name -> Favor gained today
        public int DaysSinceDevotion { get; set; }  // 1.2.0: daily resets since the last devotion
        public int DaysSinceSpellCast { get; set; }  // 1.2.0: daily resets since the last spell cast; old saves read 0
        public int LastGodSwitchDay { get; set; } = -1;  // 1.2.0: game day of the last god left by choice; old saves read -1 (never)
        public bool MiracleUsedToday { get; set; }  // 1.2.0: today's Miracle is spent; old saves read false (ready)
        public List<string> ChastisedToday { get; set; } = new();  // 1.2.0 piece 5b, an immortal: followers chastised today; old saves read none
        public Dictionary<string, int> GodStandingPenalties { get; set; } = new();  // 1.2.0 single-player: god -> standing lost to desecration this week
        public int GodStandingPenaltyWeek { get; set; } = -1;  // 1.2.0: the week those penalties belong to; old saves read -1 (none)
        public int WeeklyGodWeek { get; set; } = -1;  // 1.2.0 single-player: the week the strongest god was picked for; old saves read -1 (not yet)
        public string WeeklyGod { get; set; } = "";  // 1.2.0 single-player: that week's strongest god ("" none)
        public string DivineDomain { get; set; } = "";  // 1.2.0: an immortal's god domain (GodDomain name); old saves read ""
        public int DivineBlessingCombats { get; set; }
        public float DivineBlessingBonus { get; set; }
        public string DivineBoonConfig { get; set; } = "";  // Gods: comma-separated "boonId:tier" boon configuration

        // MUD title — free-form string shown in /who (set via /title command, ANSI codes allowed)
        public string MudTitle { get; set; } = "";

        // Daily counters (v0.53.12)
        public int DrinksLeft { get; set; }
        public int PrisonsLeft { get; set; }
        public int ExecuteLeft { get; set; }
        public int QuestsLeft { get; set; }
        public int PrisonActivitiesToday { get; set; }
    }

    /// <summary>
    /// 1.2.0: a saved temporary stat buff (Character.TimedStatBuffs). Stat and EndsOn are the enum
    /// values as ints; a row with an unknown value is dropped on load.
    /// </summary>
    public class TimedStatBuffData
    {
        public string Source { get; set; } = "";
        public int Stat { get; set; }
        public int Amount { get; set; }
        public int EndsOn { get; set; }
        public int CombatsLeft { get; set; }

        public static List<TimedStatBuffData> FromBuffs(IEnumerable<TimedStatBuff>? buffs) =>
            (buffs ?? Enumerable.Empty<TimedStatBuff>()).Select(b => new TimedStatBuffData
            {
                Source = b.Source,
                Stat = (int)b.Stat,
                Amount = b.Amount,
                EndsOn = (int)b.EndsOn,
                CombatsLeft = b.CombatsLeft
            }).ToList();

        public static List<TimedStatBuff> ToBuffs(IEnumerable<TimedStatBuffData>? rows) =>
            (rows ?? Enumerable.Empty<TimedStatBuffData>())
                .Where(r => r != null && Enum.IsDefined(typeof(StatKind), r.Stat) && Enum.IsDefined(typeof(StatBuffEnd), r.EndsOn))
                .Select(r => new TimedStatBuff
                {
                    Source = r.Source ?? "",
                    Stat = (StatKind)r.Stat,
                    Amount = r.Amount,
                    EndsOn = (StatBuffEnd)r.EndsOn,
                    CombatsLeft = r.CombatsLeft
                }).ToList();
    }

    /// <summary>
    /// 1.3.10: a dying wish message the player promised to deliver (NPCPetitionSystem): talking to the recipient
    /// delivers it and pays the elder's savings. An old save has none.
    /// </summary>
    public class DyingMessageSaveData
    {
        public string Recipient { get; set; } = "";   // the recipient NPC's Name2
        public string Elder { get; set; } = "";       // the elder who asked
        public long Gold { get; set; }                // the elder's savings, paid on delivery
    }

    /// <summary>
    /// v0.61.0 Beast Taming. Persistent pet roster entry. The BeastDefinition is
    /// looked up at runtime from BeastData by Id; only player-specific state lives
    /// on the save (level, XP, custom name, tame date).
    /// </summary>
    public class PetSaveData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public DateTime TamedAtUtc { get; set; } = DateTime.MinValue;
        public int Level { get; set; } = 1;
        public long Experience { get; set; } = 0;
    }

    /// <summary>
    /// Player achievements data for save system
    /// </summary>
    public class PlayerAchievementsData
    {
        public HashSet<string> UnlockedAchievements { get; set; } = new();
        public Dictionary<string, DateTime> UnlockDates { get; set; } = new();
    }

    /// <summary>
    /// Recurring duelist rival data for save system
    /// </summary>
    public class DuelistData
    {
        public string Name { get; set; } = "";
        public string Weapon { get; set; } = "Dueling Blade";
        public int Level { get; set; } = 1;
        public int TimesEncountered { get; set; } = 0;
        public int PlayerWins { get; set; } = 0;
        public int PlayerLosses { get; set; } = 0;
        public bool WasInsulted { get; set; } = false;
        public bool IsDead { get; set; } = false;
    }

    /// <summary>
    /// NPC data for save system
    /// </summary>
    public class NPCData
    {
        public string Id { get; set; } = "";
        public string CharacterID { get; set; } = "";  // The Character.ID property (name-based identifier used by RomanceTracker)
        public string Name { get; set; } = "";
        public string Archetype { get; set; } = "citizen";  // NPC archetype (citizen, thug, merchant, etc.)
        public int Level { get; set; }
        public long HP { get; set; }
        public long MaxHP { get; set; }
        public long BaseMaxHP { get; set; }  // Base HP before equipment bonuses
        public long BaseMaxMana { get; set; }  // Base Mana before equipment bonuses
        public string Location { get; set; } = "";
        public long Gold { get; set; }
        public long BankGold { get; set; }
        public int[] Items { get; set; } = new int[0];

        // Character stats
        public long Experience { get; set; }
        public long Strength { get; set; }
        public long Defence { get; set; }
        public long Agility { get; set; }
        public long Dexterity { get; set; }
        public long Mana { get; set; }
        public long MaxMana { get; set; }
        public long WeapPow { get; set; }
        public long ArmPow { get; set; }

        // Base stats (without equipment bonuses) - for RecalculateStats
        public long BaseStrength { get; set; }
        public long BaseDefence { get; set; }
        public long BaseDexterity { get; set; }
        public long BaseAgility { get; set; }
        public long BaseStamina { get; set; }
        public long BaseConstitution { get; set; }
        public long BaseIntelligence { get; set; }
        public long BaseWisdom { get; set; }
        public long BaseCharisma { get; set; }
        // v0.63.2 Fix B: intrinsic gear power (NPCs don't equip items).
        public long BaseWeapPow { get; set; }
        public long BaseArmPow { get; set; }

        // Class and race
        public CharacterClass Class { get; set; }
        public CharacterRace Race { get; set; }
        public char Sex { get; set; }

        // Team and political status
        public string Team { get; set; } = "";
        public bool IsTeamLeader { get; set; }
        public bool IsKing { get; set; }

        // v0.61.3: Potion counts. NPCs spawn with role-scaled potion counts
        // (NPCSpawnSystem.cs:601-607) and the AI consumes them mid-combat
        // at <30% HP. Pre-fix these were never persisted -- on the next
        // world-sim reload or save load they reset to 0. Round-trip
        // restored at GameEngine.RestoreNPCs / WorldSimService.RestoreNPCsFromData.
        public int HealingPotions { get; set; }
        public int ManaPotions { get; set; }

        // Death status - permanent death tracking
        public bool IsDead { get; set; }

        // Lifecycle - aging and natural death
        public int Age { get; set; }
        public DateTime BirthDate { get; set; } = DateTime.MinValue;
        public bool IsAgedDeath { get; set; }
        public bool IsPermaDead { get; set; }  // Permanent combat death (v0.42.0)
        public DateTime? DeathDate { get; set; }  // v0.65.5: prune grace window for permanent deaths
        public DateTime? LastOnPlayerTeamAt { get; set; }  // v1.2.8 (H2): null on older saves (never on a player's team)
        public DateTime? PregnancyDueDate { get; set; }
        public string? PregnancyFatherName { get; set; }

        // Dialogue tracking - prevents repetition across sessions
        public List<string>? RecentDialogueIds { get; set; }

        // Social emergence (v0.42.0)
        public string EmergentRole { get; set; } = "";
        public int RoleStabilityTicks { get; set; }

        // Marriage status
        public bool IsMarried { get; set; }
        public bool Married { get; set; }
        public string SpouseName { get; set; } = "";
        public int MarriedTimes { get; set; }

        // Faction affiliation (nullable - -1 means no faction)
        public int NPCFaction { get; set; } = -1;

        // Divine worship - which immortal player-god this NPC follows
        public string WorshippedGod { get; set; } = "";

        // Alignment
        public long Chivalry { get; set; }
        public long Darkness { get; set; }

        // AI state
        public PersonalityData? PersonalityProfile { get; set; }
        public List<MemoryData> Memories { get; set; } = new();
        public bool MemoryTimesKept { get; set; }   // v1.1.13: the memory times are the real ones (restore keeps them)
        public List<GoalData> CurrentGoals { get; set; } = new();
        public EmotionalStateData? EmotionalState { get; set; }

        // Relationships
        public Dictionary<string, float> Relationships { get; set; } = new();

        // Enemy list (NPC IDs of rivals)
        public List<string> Enemies { get; set; } = new();

        // Marketplace inventory - items NPC has to sell
        public List<MarketItemData> MarketInventory { get; set; } = new();

        // Personal bag — items transferred to this NPC via the combat [T] prompt,
        // Home / Team Corner / dungeon Party Inventory viewer. Separate from
        // MarketInventory (shop stock) and EquippedItems (worn gear). Added
        // v0.57.4 — same structural fix as CompanionSaveInfo.Inventory; pre-fix,
        // items handed to NPC teammates evaporated on save/reload because there
        // was no field to persist them through.
        public List<InventoryItemData> Inventory { get; set; } = new();

        // Modern RPG Equipment System - equipped items on this NPC
        public Dictionary<int, int> EquippedItems { get; set; } = new(); // EquipmentSlot -> Equipment ID

        // Dynamic equipment that this NPC has equipped (dungeon loot, etc.)
        public List<DynamicEquipmentData> DynamicEquipment { get; set; } = new();

        // Skill proficiency (stored as int values of TrainingSystem.ProficiencyLevel)
        public Dictionary<string, int> SkillProficiencies { get; set; } = new();
        public Dictionary<string, int> SkillTrainingProgress { get; set; } = new();

        // Hostility, social graph, and gang affiliation
        public bool IsHostile { get; set; }
        public List<string> KnownCharacters { get; set; } = new();
        public string GangId { get; set; } = "";

        // Class specialization
        public ClassSpecialization Specialization { get; set; }

        // Lineage (v0.63.0 -- relationship completion slice 1). Populated when
        // a Child graduates via FamilySystem.ConvertChildToNPC or a RoyalOrphan
        // graduates via WorldSimulator.OrphanBecomesNPC. Pre-v0.63.0 saves
        // restore as empty strings / 0 / false -- a save migration pass on load
        // (GameEngine.RestoreNPCs) backfills these by walking the Child registry
        // for any Deleted child whose Name + BirthDate match a living NPC.
        public string MotherName { get; set; } = "";
        public string FatherName { get; set; } = "";
        public string MotherID { get; set; } = "";
        public string FatherID { get; set; } = "";
        public string OriginalMotherName { get; set; } = "";
        public string OriginalFatherName { get; set; } = "";
        public int SoulAtGraduation { get; set; } = 0;
        public bool WasRaisedByPlayer { get; set; } = false;

        // v0.64.0 Brain v2 Slice 1: cohort flag for the goal-driven AI replacement.
        // When true, WorldSimulator.SimulateStep routes this NPC's per-tick decision
        // through NPCBrain.DecideNextAction; when false, the legacy weighted-Markov
        // picker drives. New immigrants and child graduations default true so the
        // cohort grows organically. Pre-v0.64.0 saves restore as false (legacy
        // behavior preserved). Round-trips via the 5-site NPC save path.
        public bool IsAIDriven { get; set; } = false;

        // 1.3.7: the one-time Voidreaver Constitution top-up has run; false in older saves, so it runs once on load
        public bool VoidreaverConstitutionApplied { get; set; }
    }

    /// <summary>
    /// Marketplace item data for serialization
    /// </summary>
    public class MarketItemData
    {
        public string ItemName { get; set; } = "";
        public long ItemValue { get; set; }
        public global::ObjType ItemType { get; set; }
        public int Attack { get; set; }
        public int Armor { get; set; }
        public int Strength { get; set; }
        public int Defence { get; set; }
        public bool IsCursed { get; set; }

        /// <summary>
        /// v1.0.7: the full item record. The eight legacy fields above were the whole
        /// record, so an item that went through an NPC's market stock or a marketplace
        /// listing came back stripped: rarity, level requirement, loot effects,
        /// identification, shield bonus, and the secondary stats were all lost.
        /// New saves carry the complete InventoryItemData here; the legacy fields are
        /// still written so an older binary reads the same save. Null on old saves.
        /// </summary>
        public InventoryItemData? Detail { get; set; }

        public static MarketItemData FromItem(Item item) => new MarketItemData
        {
            ItemName = item.Name,
            ItemValue = item.Value,
            ItemType = item.Type,
            Attack = item.Attack,
            Armor = item.Armor,
            Strength = item.Strength,
            Defence = item.Defence,
            IsCursed = item.IsCursed,
            Detail = InventoryItemData.FromItem(item)
        };

        public Item ToItem()
        {
            if (Detail != null) return Detail.ToItem();
            return new Item
            {
                Name = ItemName,
                Value = ItemValue,
                Type = ItemType,
                Attack = Attack,
                Armor = Armor,
                Strength = Strength,
                Defence = Defence,
                IsCursed = IsCursed
            };
        }
    }

    /// <summary>
    /// Player inventory item data for serialization (dungeon loot, etc.)
    /// </summary>
    public class InventoryItemData
    {
        public string Name { get; set; } = "";
        public long Value { get; set; }
        public global::ObjType Type { get; set; }
        public int Attack { get; set; }
        public int Armor { get; set; }
        public int Strength { get; set; }
        public int Dexterity { get; set; }
        public int Wisdom { get; set; }
        public int Defence { get; set; }
        public int ShieldBonus { get; set; }
        public int BlockChance { get; set; }
        public int HP { get; set; }
        public int Mana { get; set; }
        public int Charisma { get; set; }
        public int Agility { get; set; }
        public int Stamina { get; set; }
        public int MinLevel { get; set; }
        public int Rarity { get; set; }  // EquipmentRarity enum as int (issue #112: carry rarity through save/load + trades)
        public string Family { get; set; } = "";  // v1.1: English template name (set membership)
        public bool IsCursed { get; set; }
        // Cursed is now an alias for IsCursed for backwards compatibility
        public bool Cursed
        {
            get => IsCursed;
            set => IsCursed = value;
        }
        public bool IsIdentified { get; set; } = true;  // Defaults to true for backwards compat
        public bool Shop { get; set; }
        public bool Dungeon { get; set; }
        public List<string> Description { get; set; } = new();
        public List<LootEffectData>? LootEffects { get; set; }
        public string? EnchantMarkers { get; set; }   // v1.1.7: enchant count and kinds, carried through the bag
        public string? EnchantBase { get; set; }      // v1.2.5: pre-enchant form (Equipment.EnchantBase), carried through the bag

        /// <summary>
        /// Full Item -> DTO conversion: every stat field, MinLevel, the cursed/identified flags,
        /// and LootEffects (enchants, procs, and the negative cursed-stat entries). Single source
        /// of truth so trades carry an item exactly as it is.
        /// issue #111: the trade flow used a hand-built 10-field subset that dropped
        /// Wisdom/Charisma/Agility/Stamina/ShieldBonus/BlockChance/MinLevel, the cursed/identified
        /// flags, and all LootEffects, so traded items arrived with missing stats (including the
        /// negative cursed-stat entries, which is why a cursed item kept its name but lost its bite).
        /// </summary>
        public static InventoryItemData FromItem(Item item) => new InventoryItemData
        {
            Name = item.Name,
            Value = item.Value,
            Type = item.Type,
            Attack = item.Attack,
            Armor = item.Armor,
            Strength = item.Strength,
            Dexterity = item.Dexterity,
            Wisdom = item.Wisdom,
            Defence = item.Defence,
            BlockChance = item.BlockChance,
            ShieldBonus = item.ShieldBonus,
            HP = item.HP,
            Mana = item.Mana,
            Charisma = item.Charisma,
            Agility = item.Agility,
            Stamina = item.Stamina,
            MinLevel = item.MinLevel,
            EnchantMarkers = string.IsNullOrEmpty(item.EnchantMarkers) ? null : item.EnchantMarkers,
            Rarity = (int)item.Rarity, // issue #112
            Family = item.Family ?? "",
            EnchantBase = item.EnchantBase ?? "",   // v1.2.5: the pre-enchant form, for full removal
            // IsCursed (the flag decurse/warnings/loot checks read) is authoritative; Item also
            // carries a legacy Cursed bool, so OR them to never drop a curse in transit.
            IsCursed = item.IsCursed || item.Cursed,
            IsIdentified = item.IsIdentified,
            Shop = item.Shop,
            Dungeon = item.Dungeon,
            Description = item.Description?.ToList() ?? new List<string>(),
            LootEffects = item.LootEffects?.Count > 0
                ? item.LootEffects.Select(e => new LootEffectData { EffectType = e.EffectType, Value = e.Value }).ToList()
                : null
        };

        /// <summary>
        /// Full DTO -> Item reconstruction, the inverse of <see cref="FromItem"/>.
        /// </summary>
        public Item ToItem()
        {
            var item = new Item
            {
                Name = Name ?? "Unknown",
                Value = Value,
                Type = Type,
                Attack = Attack,
                Armor = Armor,
                Strength = Strength,
                Dexterity = Dexterity,
                Wisdom = Wisdom,
                Defence = Defence,
                BlockChance = BlockChance,
                ShieldBonus = ShieldBonus,
                HP = HP,
                Mana = Mana,
                Charisma = Charisma,
                Agility = Agility,
                Stamina = Stamina,
                MinLevel = MinLevel,
                EnchantMarkers = EnchantMarkers ?? "",
                Rarity = (EquipmentRarity)Rarity, // issue #112
                Family = Family ?? "",
                EnchantBase = this.EnchantBase ?? "",   // v1.2.5: the pre-enchant form, for full removal
                IsCursed = IsCursed,
                Cursed = IsCursed, // keep Item's legacy curse bool consistent with IsCursed
                IsIdentified = IsIdentified,
                Shop = Shop,
                Dungeon = Dungeon,
                Description = Description?.ToList() ?? new List<string>()
            };
            if (LootEffects != null && LootEffects.Count > 0)
                item.LootEffects = LootEffects.Select(e => (e.EffectType, e.Value)).ToList();
            ItemLimits.Heal(item, "saved item");   // v1.1.7: heal inflated items wherever they were stored
            return item;
        }
    }

    /// <summary>
    /// Serializable loot effect (CON/INT/AllStats stored on inventory items)
    /// </summary>
    public class LootEffectData
    {
        public int EffectType { get; set; }
        public int Value { get; set; }
    }

    /// <summary>
    /// Dynamic equipment data for serialization (equipped items from dungeon loot)
    /// </summary>
    public class DynamicEquipmentData
    {
        public int Id { get; set; }  // The dynamic ID assigned by EquipmentDatabase
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public int Slot { get; set; }  // EquipmentSlot enum as int
        public int WeaponPower { get; set; }
        public int ArmorClass { get; set; }
        public int ShieldBonus { get; set; }
        public int BlockChance { get; set; }
        public int StrengthBonus { get; set; }
        public int DexterityBonus { get; set; }
        public int ConstitutionBonus { get; set; }
        public int IntelligenceBonus { get; set; }
        public int WisdomBonus { get; set; }
        public int CharismaBonus { get; set; }
        public int MaxHPBonus { get; set; }
        public int MaxManaBonus { get; set; }
        public int DefenceBonus { get; set; }
        public int MinLevel { get; set; }
        public long Value { get; set; }
        public bool IsCursed { get; set; }
        public int Rarity { get; set; }  // EquipmentRarity enum as int
        public string Family { get; set; } = "";  // v1.1: English template name (set membership)
        public int WeaponType { get; set; }  // WeaponType enum as int
        public int Handedness { get; set; }  // WeaponHandedness enum as int
        public int ArmorType { get; set; }  // ArmorType enum as int

        // Secondary stats (v0.40.1)
        public int StaminaBonus { get; set; }
        public int AgilityBonus { get; set; }

        // Special properties (v0.40.1)
        public int CriticalChanceBonus { get; set; }
        public int CriticalDamageBonus { get; set; }
        public int MagicResistance { get; set; }
        public int PoisonDamage { get; set; }
        public int LifeSteal { get; set; }

        // Elemental enchant flags (v0.30.9+)
        public bool HasFireEnchant { get; set; }
        public bool HasFrostEnchant { get; set; }
        public bool HasLightningEnchant { get; set; }
        public bool HasPoisonEnchant { get; set; }
        public bool HasHolyEnchant { get; set; }
        public bool HasShadowEnchant { get; set; }

        // Proc-based enchantments (v0.40.5)
        public int ManaSteal { get; set; }
        public int ArmorPiercing { get; set; }
        public int Thorns { get; set; }
        public int HPRegen { get; set; }
        public int ManaRegen { get; set; }

        // Equipment restrictions and special effects (v0.54.0)
        public int WeightClass { get; set; }
        public int StrengthRequired { get; set; }
        public bool RequiresGood { get; set; }
        public bool RequiresEvil { get; set; }
        public List<int>? ClassRestrictions { get; set; }
        public bool IsUnique { get; set; }
        public bool HasBossSlayer { get; set; }
        public bool HasTitanResolve { get; set; }
        public bool IsIdentified { get; set; } = true;
        /// <summary>v1.2.5: the item before its first Magic Shop enchant (Equipment.EnchantBase, JSON), "" or null for none.</summary>
        public string? EnchantBase { get; set; }
    }

    /// <summary>
    /// Marketplace listing data for persistence
    /// </summary>
    public class MarketListingData
    {
        public MarketItemData Item { get; set; } = new();
        public string Seller { get; set; } = "";
        public bool IsNPCSeller { get; set; }
        public string SellerNPCId { get; set; } = "";
        public long Price { get; set; }
        public DateTime Posted { get; set; }
    }

    /// <summary>
    /// World state data
    /// </summary>
    public class WorldStateData
    {
        // Economic state
        public int BankInterestRate { get; set; }
        public long BankVaultReserve { get; set; } = GameConfig.BankVaultInitial; // v1.2: single-player robbery reserve; online lives in world_state
        public int BankRobberiesToday { get; set; }        // 1.2.4: single-player robbery attempts counter; online lives in world_state
        public string BankRobberiesDate { get; set; } = ""; // 1.2.4: the day BankRobberiesToday belongs to (yyyy-MM-dd)
        public int TownPotValue { get; set; }   // 1.3.10 (P14): the town pot is gone; kept so old saves and the editor read it, never written

        // Political state
        public string? CurrentRuler { get; set; }

        // World events
        public List<WorldEventData> ActiveEvents { get; set; } = new();

        // Active quests
        public List<QuestData> ActiveQuests { get; set; } = new();

        // Shop inventories
        public Dictionary<string, ShopInventoryData> ShopInventories { get; set; } = new();

        // News and history
        public List<NewsEntryData> RecentNews { get; set; } = new();

        // Marketplace listings
        public List<MarketListingData> MarketplaceListings { get; set; } = new();

        // NPC Settlement state (v0.49.5)
        public UsurperRemake.Systems.SettlementSaveData? Settlement { get; set; }

        // v1.0.4: every display name ever given to an NPC (see NPCNameRegistry)
        public List<string> UsedNPCNames { get; set; } = new();
    }

    /// <summary>
    /// Daily cycle settings
    /// </summary>
    public class DailySettings
    {
        public DailyCycleMode Mode { get; set; }
        public DateTime LastResetTime { get; set; }
        public bool AutoSaveEnabled { get; set; }
        public TimeSpan AutoSaveInterval { get; set; }
    }

    /// <summary>
    /// Save file information for UI
    /// </summary>
    public class SaveInfo
    {
        public string PlayerName { get; set; } = "";
        public string ClassName { get; set; } = "";
        public DateTime SaveTime { get; set; }
        public int Level { get; set; }
        public int CurrentDay { get; set; }
        public int TurnsRemaining { get; set; }
        public string FileName { get; set; } = "";
        public bool IsAutosave { get; set; }
        public string SaveType { get; set; } = "Manual Save";

        // v0.57.18 — set true when the slot was constructed via filename-fallback
        // because the JSON deserialize threw (bloated save, malformed JSON, etc.).
        // Lets the load menu render a "[Recovery]" tag and the player knows they're
        // about to enter the recovery flow when they click the slot.
        public bool IsRecovered { get; set; }
        // True when the only thing on disk for this character is an emergency_*.json
        // (regular save was lost or never written). UI surfaces this distinctly so
        // the player knows what they're loading.
        public bool IsEmergency { get; set; }
    }

    /// <summary>
    /// Quest data for save system - matches Quest class structure
    /// </summary>
    public class QuestData
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Initiator { get; set; } = "";
        public string Comment { get; set; } = "";
        // v0.61.3: localization keys for viewer-language quest rendering.
        // Empty for legacy quests (falls back to Title/Initiator/Comment).
        public string TitleKey { get; set; } = "";
        public List<string> TitleArgs { get; set; } = new();
        public string CommentKey { get; set; } = "";
        public List<string> CommentArgs { get; set; } = new();
        public string InitiatorKey { get; set; } = "";
        public QuestStatus Status { get; set; }
        public DateTime StartTime { get; set; }
        public int QuestType { get; set; }
        public int QuestTarget { get; set; }
        public int Difficulty { get; set; }
        public string Occupier { get; set; } = "";
        public int OccupiedDays { get; set; }
        public int DaysToComplete { get; set; }
        public int MinLevel { get; set; }
        public int MaxLevel { get; set; }
        public int Reward { get; set; }
        public int RewardType { get; set; }
        public int Penalty { get; set; }
        public int PenaltyType { get; set; }
        public string OfferedTo { get; set; } = "";
        public bool Forced { get; set; }
        public string TargetNPCName { get; set; } = "";
        public bool IsPlayerBounty { get; set; }   // v1.1.11
        public long BountyGold { get; set; }   // v1.1.11: a player bounty's posted gold (0 on legacy rows)
        public List<QuestObjectiveData> Objectives { get; set; } = new();
        public List<QuestMonsterData> Monsters { get; set; } = new();
        // v0.62.x Phase 4 (Mercenary board): faction-issued freelance contract fields.
        // Serialized as int (-1 = none) matching FactionSaveData.PlayerFaction pattern.
        public bool IsMercContract { get; set; }
        public int IssuingFaction { get; set; } = -1;
        public int MercContractTier { get; set; } = 1;
    }

    /// <summary>
    /// Quest objective data for save system
    /// </summary>
    public class QuestObjectiveData
    {
        public string Id { get; set; } = "";
        public string Description { get; set; } = "";
        // v0.61.3: localization key for viewer-language objective text.
        public string DescriptionKey { get; set; } = "";
        public List<string> DescriptionArgs { get; set; } = new();
        public int ObjectiveType { get; set; }
        public string TargetId { get; set; } = "";
        public string TargetName { get; set; } = "";
        public int RequiredProgress { get; set; }
        public int CurrentProgress { get; set; }
        public bool IsOptional { get; set; }
        public int BonusReward { get; set; }
        // 1.3.10: the dungeon floor a placed quest target waits on; 0 (and every save before 1.3.10) for none
        public int TargetFloor { get; set; }
    }

    /// <summary>
    /// Quest monster data for save system
    /// </summary>
    public class QuestMonsterData
    {
        public int MonsterType { get; set; }
        public int Count { get; set; }
        public string MonsterName { get; set; } = "";
    }

    /// <summary>
    /// Personality data for NPCs
    /// </summary>
    public class PersonalityData
    {
        // Core traits
        public float Aggression { get; set; }
        public float Loyalty { get; set; }
        public float Intelligence { get; set; }
        public float Greed { get; set; }
        public float Compassion { get; set; }
        public float Courage { get; set; }
        public float Honesty { get; set; }
        public float Ambition { get; set; }
        public float Vengefulness { get; set; }
        public float Impulsiveness { get; set; }
        public float Caution { get; set; }
        public float Mysticism { get; set; }
        public float Patience { get; set; }

        // Romance/Intimacy traits
        public GenderIdentity Gender { get; set; } = GenderIdentity.Male;
        public SexualOrientation Orientation { get; set; } = SexualOrientation.Bisexual;
        public RomanceStyle IntimateStyle { get; set; } = RomanceStyle.Switch;
        public RelationshipPreference RelationshipPref { get; set; } = RelationshipPreference.Undecided;
        public float Romanticism { get; set; }
        public float Sensuality { get; set; }
        public float Jealousy { get; set; }
        public float Commitment { get; set; }
        public float Adventurousness { get; set; }
        public float Exhibitionism { get; set; }
        public float Voyeurism { get; set; }
        public float Flirtatiousness { get; set; }
        public float Passion { get; set; }
        public float Tenderness { get; set; }
    }

    /// <summary>
    /// Memory data for NPCs
    /// </summary>
    public class MemoryData
    {
        public string Id { get; set; } = "";
        public string Type { get; set; } = "";  // String representation of MemoryType enum
        public string Description { get; set; } = "";
        public string InvolvedCharacter { get; set; } = "";
        public DateTime Timestamp { get; set; }
        public float Importance { get; set; }
        public float EmotionalImpact { get; set; }
        public Dictionary<string, object> Details { get; set; } = new();
    }

    /// <summary>
    /// Goal data for NPCs
    /// </summary>
    public class GoalData
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";  // String representation of GoalType enum
        public float Priority { get; set; }
        public float Progress { get; set; }
        public bool IsActive { get; set; }
        public float TargetValue { get; set; }
        public float CurrentValue { get; set; }
        public DateTime CreatedTime { get; set; }
        public DateTime? CompletionTime { get; set; }
        public Dictionary<string, object> Parameters { get; set; } = new();
        // v0.64.1 audit fix: TargetCharacter became load-bearing in v0.64.1
        // (Slice 13 target steering, Slice 14b/19 goal-aware greetings/hails,
        // Slice 20 NPC-issued quests, Slice 3 revenge completion detection all
        // read it). Without round-trip, a restored in-flight Avenge goal had
        // TargetCharacter=null -- a zombie that could never complete and
        // silently killed the target-keyed features after any reload.
        // Additive field; pre-v0.64.1 saves default to "" (old behavior).
        public string TargetCharacter { get; set; } = "";
    }

    /// <summary>
    /// Emotional state data for NPCs
    /// </summary>
    public class EmotionalStateData
    {
        public float Happiness { get; set; }
        public float Anger { get; set; }
        public float Fear { get; set; }
        public float Trust { get; set; }
        // Extended emotions (v0.29.1)
        public float Confidence { get; set; }
        public float Sadness { get; set; }
        public float Greed { get; set; }
        public float Loneliness { get; set; }
        public float Envy { get; set; }
        public float Pride { get; set; }
        public float Hope { get; set; }
        public float Peace { get; set; }
    }

    /// <summary>
    /// World event data
    /// </summary>
    public class WorldEventData
    {
        public string Id { get; set; } = "";
        public string Type { get; set; } = "";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public DateTime StartTime { get; set; }
        public DateTime? EndTime { get; set; }
        public Dictionary<string, object> Parameters { get; set; } = new();
        public List<string> AffectedLocations { get; set; } = new();
        public List<string> AffectedNPCs { get; set; } = new();
    }

    /// <summary>
    /// Shop inventory data
    /// </summary>
    public class ShopInventoryData
    {
        public string ShopId { get; set; } = "";
        public DateTime LastRestock { get; set; }
        public Dictionary<string, ShopItemData> Items { get; set; } = new();
        public float PriceModifier { get; set; } = 1.0f;
    }

    /// <summary>
    /// Shop item data
    /// </summary>
    public class ShopItemData
    {
        public string ItemId { get; set; } = "";
        public int Quantity { get; set; }
        public int Price { get; set; }
        public DateTime LastSold { get; set; }
    }

    /// <summary>
    /// News entry data
    /// </summary>
    public class NewsEntryData
    {
        public string Id { get; set; } = "";
        public string Category { get; set; } = "";
        public string Title { get; set; } = "";
        public string Content { get; set; } = "";
        public DateTime Timestamp { get; set; }
        public string Author { get; set; } = "";
        public List<string> Tags { get; set; } = new();
    }

    /// <summary>
    /// Daily cycle modes
    /// </summary>
    public enum DailyCycleMode
    {
        SessionBased,    // New day when turns depleted
        RealTime24Hour,  // Classic midnight reset
        Accelerated4Hour,
        Accelerated8Hour,
        Accelerated12Hour,
        Endless         // No turn limits
    }

    /// <summary>
    /// Quest status enumeration
    /// </summary>
    public enum QuestStatus
    {
        Active,
        Completed,
        Failed,
        Abandoned
    }

    /// <summary>
    /// Memory event types for NPCs
    /// </summary>
    public enum MemoryEventType
    {
        FirstMeeting,
        WasHelped,
        WasHarmed,
        WitnessedCombat,
        ReceivedGift,
        WasRobbed,
        SawDeath,
        SharedMeal,
        Conversation,
        Trade,
        Romance,
        Betrayal,
        Alliance,
        Rivalry
    }

    /// <summary>
    /// Goal types for NPCs
    /// </summary>
    public enum GoalType
    {
        Survival,
        Wealth,
        Power,
        Love,
        Revenge,
        Knowledge,
        Protection,
        Exploration,
        Social,
        Religious
    }

    /// <summary>
    /// Goal status enumeration
    /// </summary>
    public enum GoalStatus
    {
        Active,
        Completed,
        Failed,
        Paused,
        Abandoned
    }

    /// <summary>
    /// Romance tracker data for save system
    /// </summary>
    public class RomanceTrackerData
    {
        public List<LoverData> CurrentLovers { get; set; } = new();
        public List<SpouseData> Spouses { get; set; } = new();
        public List<string> FriendsWithBenefits { get; set; } = new();
        public List<string> Exes { get; set; } = new();
        public List<ExSpouseData> ExSpouses { get; set; } = new();  // Detailed ex-spouse records
        public List<IntimateEncounterData> EncounterHistory { get; set; } = new();
        public Dictionary<string, int> JealousyLevels { get; set; } = new();
        public Dictionary<string, int> AgreedStructures { get; set; } = new(); // RelationshipStructure enum as int
        public List<CuckoldArrangementData> CuckArrangements { get; set; } = new();
        public List<PolyNetworkData> PolyNetworks { get; set; } = new();
        public List<ConversationStateData> ConversationStates { get; set; } = new(); // Flirt progress per NPC
    }

    /// <summary>
    /// Lover data for save system
    /// </summary>
    public class LoverData
    {
        public string NPCId { get; set; } = "";
        public string NPCName { get; set; } = "";
        public int LoveLevel { get; set; }
        public bool IsExclusive { get; set; }
        public bool KnowsAboutOthers { get; set; }
        public List<string> MetamorsList { get; set; } = new();
        public DateTime RelationshipStart { get; set; }
        public DateTime? LastIntimateDate { get; set; }
    }

    /// <summary>
    /// Spouse data for save system
    /// </summary>
    public class SpouseData
    {
        public string NPCId { get; set; } = "";
        public string NPCName { get; set; } = "";
        public DateTime MarriedDate { get; set; }
        public int MarriedGameDay { get; set; }
        public int LoveLevel { get; set; }
        public bool AcceptsPolyamory { get; set; }
        public bool KnowsAboutOthers { get; set; }
        public int Children { get; set; }
        public DateTime? LastIntimateDate { get; set; }
    }

    /// <summary>
    /// Ex-spouse data for save system - preserves marriage history after divorce
    /// </summary>
    public class ExSpouseData
    {
        public string NPCId { get; set; } = "";
        public string NPCName { get; set; } = "";
        public DateTime MarriedDate { get; set; }
        public int MarriedGameDay { get; set; }
        public DateTime DivorceDate { get; set; }
        public int DivorceGameDay { get; set; }
        public int ChildrenTogether { get; set; }
        public string DivorceReason { get; set; } = "";
        public bool PlayerInitiated { get; set; }
    }

    /// <summary>
    /// Intimate encounter data for save system
    /// </summary>
    public class IntimateEncounterData
    {
        public DateTime Date { get; set; }
        public string Location { get; set; } = "";
        public List<string> PartnerIds { get; set; } = new();
        public List<string> PartnerNames { get; set; } = new();
        public int Type { get; set; } // EncounterType enum as int
        public int Mood { get; set; } // IntimacyMood enum as int
        public bool IsFirstTime { get; set; }
        public List<string> WatcherIds { get; set; } = new();
        public string Notes { get; set; } = "";
    }

    /// <summary>
    /// Cuckold arrangement data for save system
    /// </summary>
    public class CuckoldArrangementData
    {
        public string PrimaryPartnerId { get; set; } = "";
        public string PrimaryPartnerName { get; set; } = "";
        public string ThirdPartyId { get; set; } = "";
        public string ThirdPartyName { get; set; } = "";
        public bool PlayerIsWatching { get; set; }
        public DateTime ConsentedDate { get; set; }
        public int EncounterCount { get; set; }
    }

    /// <summary>
    /// Poly network data for save system
    /// </summary>
    public class PolyNetworkData
    {
        public string NetworkName { get; set; } = "";
        public List<string> MemberIds { get; set; } = new();
        public List<string> MemberNames { get; set; } = new();
        public DateTime EstablishedDate { get; set; }
    }

    /// <summary>
    /// Child data for save system
    /// </summary>
    public class ChildData
    {
        public string Name { get; set; } = "";
        public string Mother { get; set; } = "";
        public string Father { get; set; } = "";
        public string MotherID { get; set; } = "";
        public string FatherID { get; set; } = "";
        public string OriginalMother { get; set; } = "";
        public string OriginalFather { get; set; } = "";
        public int Sex { get; set; } // CharacterSex enum as int
        public int Age { get; set; }
        public DateTime BirthDate { get; set; }
        public bool Named { get; set; }
        public int Location { get; set; }
        public int Health { get; set; }
        public int Soul { get; set; }
        public bool MotherAccess { get; set; }
        public bool FatherAccess { get; set; }
        public bool Kidnapped { get; set; }
        public string KidnapperName { get; set; } = "";
        public long RansomDemanded { get; set; }
        public string CursedByGod { get; set; } = "";
        public int Royal { get; set; }
        public int LastParentingDay { get; set; }         // game day of the last interaction (single player)
        public DateTime LastParentingTime { get; set; }   // v0.57.7: wall-clock cooldown
    }

    /// <summary>
    /// Conversation state data for save system (tracks flirt progress per NPC)
    /// </summary>
    public class ConversationStateData
    {
        public string NPCId { get; set; } = "";
        public int FlirtSuccessCount { get; set; }
        public bool LastFlirtWasPositive { get; set; }
        public int TotalConversations { get; set; }
        public int PersonalQuestionsAsked { get; set; }
        public bool HasConfessed { get; set; }
        public bool ConfessionAccepted { get; set; }
        public List<string> TopicsDiscussed { get; set; } = new();
        public DateTime LastConversationDate { get; set; }
    }

    /// <summary>
    /// Persistent dungeon floor state - tracks room exploration, clears, and respawn timing
    /// </summary>
    public class DungeonFloorStateData
    {
        public int FloorLevel { get; set; }
        public DateTime LastClearedAt { get; set; }          // When floor was fully cleared
        public DateTime LastVisitedAt { get; set; }          // When player last visited
        public bool EverCleared { get; set; } = false;              // Has this floor ever been fully cleared?
        public bool IsPermanentlyClear { get; set; } = false;       // Boss/seal floors stay cleared forever
        public bool BossDefeated { get; set; } = false;             // True if the actual boss room boss was defeated
        public bool CompletionBonusAwarded { get; set; } = false;   // Completion XP/gold bonus already paid out
        public bool RestedOnThisFloor { get; set; } = false;        // v1.1.12: the one rest per floor is spent
        public string CurrentRoomId { get; set; } = "";      // Where player left off
        public List<DungeonRoomStateData> Rooms { get; set; } = new();
    }

    /// <summary>
    /// Persistent room state within a dungeon floor
    /// </summary>
    public class DungeonRoomStateData
    {
        public string RoomId { get; set; } = "";
        public bool IsExplored { get; set; }
        public bool IsCleared { get; set; }
        public bool TreasureLooted { get; set; }
        public bool TrapTriggered { get; set; }
        public bool EventCompleted { get; set; }
        public bool PuzzleSolved { get; set; }
        public bool RiddleAnswered { get; set; }
        public bool LoreCollected { get; set; }
        public bool InsightGranted { get; set; }
        public bool MemoryTriggered { get; set; }
        public bool SecretBossDefeated { get; set; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? ExaminedFeatures { get; set; }
    }

    /// <summary>
    /// Save data for a single grief state (companion or NPC)
    /// </summary>
    public class GriefStateSaveData
    {
        public int CompanionId { get; set; }  // For companion grief (cast to CompanionId enum)
        public string? NpcId { get; set; }  // For NPC grief
        public string CompanionName { get; set; } = "";
        public int DeathType { get; set; }  // Cast to DeathType enum
        public int CurrentStage { get; set; }  // Cast to GriefStage enum
        public int StageStartDay { get; set; }
        public int GriefStartDay { get; set; }
        public int ResurrectionAttempts { get; set; }
        public bool IsComplete { get; set; }
    }

    /// <summary>
    /// Save data for grief memory
    /// </summary>
    public class GriefMemorySaveData
    {
        public int CompanionId { get; set; }  // For companion memories
        public string? NpcId { get; set; }  // For NPC memories
        public string CompanionName { get; set; } = "";
        public string MemoryText { get; set; } = "";
        public int CreatedDay { get; set; }
    }

    /// <summary>
    /// Save data for the entire royal court political system
    /// </summary>
    public class RoyalCourtSaveData
    {
        public string KingName { get; set; } = "";
        /// <summary>v1.1.11: the throne was deliberately left empty; every loader clears its king. Absent (false) changes nothing.</summary>
        public bool ThroneVacant { get; set; }
        public long Treasury { get; set; }
        public long TaxRate { get; set; }
        public long TotalReign { get; set; }
        /// <summary>v1.1.13: null only when absent from the stored record (an older save): the loaders then use 5 and 2. A stored 0 is 0.</summary>
        public int? KingTaxPercent { get; set; }
        public int? CityTaxPercent { get; set; }
        public string DesignatedHeir { get; set; } = "";
        public int KingAI { get; set; } = 1; // CharacterAI: 0=Human, 1=Computer
        public int KingSex { get; set; } = 0; // CharacterSex

        // New in Phase 1 — coronation, tax alignment, monarch history
        public string CoronationDate { get; set; } = "";  // ISO 8601 string
        public int TaxAlignment { get; set; } = 0;        // GameConfig.TaxAlignment enum
        public List<MonarchRecordSaveData> MonarchHistory { get; set; } = new();

        public List<CourtMemberSaveData> CourtMembers { get; set; } = new();
        public List<RoyalHeirSaveData> Heirs { get; set; } = new();
        public RoyalSpouseSaveData? Spouse { get; set; }
        public List<CourtIntrigueSaveData> ActivePlots { get; set; } = new();
        public List<RoyalGuardSaveData> Guards { get; set; } = new();
        public List<MonsterGuardSaveData> MonsterGuards { get; set; } = new();

        // Phase 2 — previously unserialized King fields
        public List<PrisonRecordSaveData> Prisoners { get; set; } = new();
        public List<RoyalOrphanSaveData> Orphans { get; set; } = new();
        public long MagicBudget { get; set; } = 10000;
        public Dictionary<string, bool> EstablishmentStatus { get; set; } = new();
        public string LastProclamation { get; set; } = "";
        public string LastProclamationDate { get; set; } = "";  // ISO 8601
    }

    /// <summary>
    /// Save data for historical monarch record
    /// </summary>
    public class MonarchRecordSaveData
    {
        public string Name { get; set; } = "";
        public string Title { get; set; } = "";
        public int DaysReigned { get; set; }
        public string CoronationDate { get; set; } = ""; // ISO 8601
        public string EndReason { get; set; } = "";
    }

    /// <summary>
    /// Save data for a prison record
    /// </summary>
    public class PrisonRecordSaveData
    {
        public string CharacterName { get; set; } = "";
        public string Crime { get; set; } = "";
        public int Sentence { get; set; }
        public int DaysServed { get; set; }
        public string ImprisonmentDate { get; set; } = "";  // ISO 8601
        public long BailAmount { get; set; }
    }

    /// <summary>
    /// Save data for a royal orphan
    /// </summary>
    public class RoyalOrphanSaveData
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public int Sex { get; set; }
        public string ArrivalDate { get; set; } = "";  // ISO 8601
        public string BackgroundStory { get; set; } = "";
        public int Happiness { get; set; }

        // New fields (defaults are backwards-compatible with old saves)
        public string? MotherName { get; set; }
        public string? FatherName { get; set; }
        public string? MotherID { get; set; }
        public string? FatherID { get; set; }
        public int Race { get; set; } = 0;             // CharacterRace as int
        public string BirthDate { get; set; } = "";    // ISO 8601
        public int Soul { get; set; } = 0;
        public bool IsRealOrphan { get; set; } = false;
    }

    /// <summary>
    /// Save data for a royal NPC guard
    /// </summary>
    public class RoyalGuardSaveData
    {
        public string Name { get; set; } = "";
        public int AI { get; set; }
        public int Sex { get; set; }
        public long DailySalary { get; set; }
        public int Loyalty { get; set; } = 100;
        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// Save data for a moat monster guard
    /// </summary>
    public class MonsterGuardSaveData
    {
        public string Name { get; set; } = "";
        public int Level { get; set; }
        public long HP { get; set; }
        public long MaxHP { get; set; }
        public long Strength { get; set; }
        public long Defence { get; set; }
        public long WeapPow { get; set; }
        public long ArmPow { get; set; }
        public string MonsterType { get; set; } = "";
        public long PurchaseCost { get; set; }
        public long DailyFeedingCost { get; set; }
    }

    /// <summary>
    /// Save data for a court member
    /// </summary>
    public class CourtMemberSaveData
    {
        public string Name { get; set; } = "";
        public int Faction { get; set; }
        public int Influence { get; set; }
        public int LoyaltyToKing { get; set; }
        public string Role { get; set; } = "";
        public bool IsPlotting { get; set; }
    }

    /// <summary>
    /// Save data for a royal heir
    /// </summary>
    public class RoyalHeirSaveData
    {
        public string Name { get; set; } = "";
        public int Age { get; set; }
        public int ClaimStrength { get; set; }
        public string ParentName { get; set; } = "";
        public int Sex { get; set; }
        public bool IsDesignated { get; set; }
    }

    /// <summary>
    /// Save data for royal spouse
    /// </summary>
    public class RoyalSpouseSaveData
    {
        public string Name { get; set; } = "";
        public int Sex { get; set; }
        public int OriginalFaction { get; set; }
        public long Dowry { get; set; }
        public int Happiness { get; set; }
    }

    /// <summary>
    /// Save data for court intrigue/plot
    /// </summary>
    public class CourtIntrigueSaveData
    {
        public string PlotType { get; set; } = "";
        public List<string> Conspirators { get; set; } = new();
        public string Target { get; set; } = "";
        public int Progress { get; set; }
        public bool IsDiscovered { get; set; }
        public int DaysDiscovered { get; set; }   // 1.3.10: an old save reads 0, so its discovered plot lapses 7 days after the load
    }

    /// <summary>
    /// Save data for royal mercenaries (hired bodyguards for king's dungeon party)
    /// </summary>
    public class RoyalMercenarySaveData
    {
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        public int ClassId { get; set; }
        public int Sex { get; set; }
        public int Level { get; set; }
        public long HP { get; set; }
        public long MaxHP { get; set; }
        public long Mana { get; set; }
        public long MaxMana { get; set; }
        public long Strength { get; set; }
        public long Defence { get; set; }
        public long WeapPow { get; set; }
        public long ArmPow { get; set; }
        public long Agility { get; set; }
        public long Dexterity { get; set; }
        public long Wisdom { get; set; }
        public long Intelligence { get; set; }
        public long Constitution { get; set; }
        public long Healing { get; set; }
    }

    /// <summary>
    /// Save data for character relationships (from RelationshipSystem)
    /// </summary>
    public class RelationshipSaveData
    {
        public string Name1 { get; set; } = "";  // First character name
        public string Name2 { get; set; } = "";  // Second character name
        public string IdTag1 { get; set; } = ""; // First character unique ID
        public string IdTag2 { get; set; } = ""; // Second character unique ID
        public int Relation1 { get; set; }       // Character 1's relation to Character 2
        public int Relation2 { get; set; }       // Character 2's relation to Character 1
        public int MarriedDays { get; set; }     // Days married (0 if not married)
        public bool Deleted { get; set; }
        public DateTime LastUpdated { get; set; }
        public int CreatedOnGameDay { get; set; } // In-game day when relationship started (v0.26)
        public int LastPlayerContactDay { get; set; } // v1.2 (design item F)
        public int NeglectLetterSentDay { get; set; } // v1.2.4 (design item F): day the spouse's neglect letter was sent; 0 on old saves
        public bool BannedMarry { get; set; }    // Banned from marriage by King
        public int MarriedTimes { get; set; }    // Times married
        public int Kids { get; set; }            // Children produced
        public int KilledBy1 { get; set; }       // Name2 killed by Name1 count
        public int KilledBy2 { get; set; }       // Name1 killed by Name2 count
    }

} 