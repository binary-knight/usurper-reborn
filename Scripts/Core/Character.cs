using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;

/// <summary>
/// Character class based directly on Pascal UserRec structure from INIT.PAS
/// This maintains perfect compatibility with the original game data
/// </summary>
public class Character
{
    // Basic character info - from Pascal UserRec
    public string Name1 { get; set; } = "";        // bbs/real name
    public string Name2 { get; set; } = "";        // game alias (this is the main name used)
    public CharacterAI AI { get; set; }             // (C)omputer or (H)uman
    public CharacterRace Race { get; set; }         // races
    public int Age { get; set; }                    // age
    public long Gold { get; set; }                  // gold in hand
    public long HP { get; set; }                    // hitpoints
    public long Experience { get; set; }            // experience
    public int Level { get; set; } = 1;
    public long BankGold { get; set; }              // gold in bank
    // v0.57.12: Chivalry and Darkness setters clamp to [0, GameConfig.AlignmentCap] — defense in depth
    // against the ~35 direct-mutation sites (Church donations, DarkAlley evil deeds, quest rewards, FeatureInteraction,
    // DormitoryLocation, AnchorRoadLocation, etc.) that do `.Chivalry +=`/`-=` without routing through
    // AlignmentSystem.ChangeAlignment. Pre-v0.57.12 saves could overflow unbounded; on load, GameEngine calls
    // AlignmentSystem.HealOverflow to retroactively apply paired-movement before the setter clamps.
    private long _chivalry;
    public long Chivalry
    {
        get => _chivalry;
        set => _chivalry = Math.Clamp(value, 0L, GameConfig.AlignmentCap);
    }
    private long _darkness;
    public long Darkness
    {
        get => _darkness;
        set => _darkness = Math.Clamp(value, 0L, GameConfig.AlignmentCap);
    }
    public int Fights { get; set; }                 // dungeon fights
    public long Strength { get; set; }              // strength
    public long Defence { get; set; }               // defence
    public long Healing { get; set; }               // healing potions
    public long ManaPotions { get; set; }            // mana potions (bought at Magic Shop)
    public int Antidotes { get; set; }               // antidotes (cure poison)
    public int MaxPotions => 20 + (Level - 1);      // max potions = 20 + (level - 1)
    public int MaxManaPotions => 20 + (Level - 1);   // max mana potions (scales with level like healing potions)
    public int MaxAntidotes => 5 + Level / 10;       // max antidotes (5-15 based on level)
    // Capacity scales with level. The fixed spoilage threshold only applies at maintenance.
    internal long ReceiveHealingPotions(long offered)
    {
        long received = Math.Clamp(offered, 0, Math.Max(0, MaxPotions - Healing));
        Healing += received;
        return received;
    }

    public int PoisonTurns { get; set; }             // remaining turns of poison (0 = not poisoned)
    public bool Allowed { get; set; }               // allowed to play
    public long MaxHP { get; set; }                 // max hitpoints
    public long LastOn { get; set; }                // laston, date
    public int AgePlus { get; set; }                // how soon before getting one year older
    public int DarkNr { get; set; }                 // dark deeds left
    public int ChivNr { get; set; }                 // good deeds left
    public int PFights { get; set; }                // player fights
    public bool King { get; set; }                  // king?
    public int Location { get; set; }               // offline location
    public virtual string CurrentLocation { get; set; } = ""; // current location as string (for display/AI)
    public string Team { get; set; } = "";          // team name
    public string TeamPW { get; set; } = "";        // team password
    public int TeamRec { get; set; }                // team record, days had town
    public int BGuard { get; set; }                 // type of guard
    public bool CTurf { get; set; }                 // is team in control of town
    public long CityTaxEarnedThisWeek { get; set; }  // city-tax revenue earned since last Monday reset (v0.57.10)
    public long CityTaxEarnedLifetime { get; set; }  // total city-tax revenue earned as a turf-controller (v0.57.10)

    // Group dungeon system (v0.45.0) — transient, not serialized
    /// <summary>If set, this character is a grouped player whose combat I/O goes through this terminal.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TerminalEmulator? RemoteTerminal { get; set; }
    /// <summary>True if this character is a grouped player (has a RemoteTerminal assigned).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsGroupedPlayer => RemoteTerminal != null;
    internal readonly object FollowerFightLock = new();
    internal CombatEngine.FollowerFight? ActiveFollowerFight;
    internal void FinishFollowerFight()
    {
        lock (FollowerFightLock) ActiveFollowerFight?.Finish();
    }
    /// <summary>The player's username (for group XP/gold tracking).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? GroupPlayerUsername { get; set; }
    /// <summary>Channel for receiving combat input from the follower's terminal loop.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Threading.Channels.Channel<string>? CombatInputChannel { get; set; }
    /// <summary>True when the combat engine is waiting for this grouped player's input.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsAwaitingCombatInput { get; set; }
    // v1.2 (design item B): killer's name when this grouped follower died in the leader's fight
    // and their own session has not yet resolved the death. Persisted so a disconnect cannot lose it.
    public string? PendingGroupDeath { get; set; }
    // v1.1.15: this grouped follower collapsed (Mental 0) in the leader's fight on a shallow floor; the
    // rescue is already applied, their own session leaves the group and goes to the Healer. Not saved.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PendingMentalRescue { get; set; }
    // 1.2.0: another session changed this player's god boon caches (a player-god's reconfig, domain
    // or recruit); this player's own session applies the boon update at its next safe point (the
    // location loop, the end of a fight). Not saved: the load recalculates and refreshes the boon.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool GodBoonRecalcPending { get; set; }

    public int GnollP { get; set; }                 // gnoll poison, temporary
    public int Mental { get; set; } = GameConfig.MaxMentalStability; // mental health; v1.1.15: a bare Character starts full, not Broken
    // v1.1.15: 0 means a save written before the Mental schema existed; GameEngine restore resets
    // Mental to full and stamps the current schema for those. A fresh Character starts current.
    public int MentalSchema { get; set; } = GameConfig.MentalSchemaCurrent;
    public int WillowDraughts { get; set; }         // v1.1.15: Willow Draughts carried, 0..GameConfig.MaxWillowDraughts
    // v1.1.15: today's Mental recovery sources already used; cleared by MentalSystem.ApplyDailyReset
    public MentalDailySource MentalRecoveryUsedToday { get; set; }
    public bool MentalBroken { get; set; }          // v1.1.15: Broken collapse affliction; persists until therapy or rehab
    public bool MentalHintShown { get; set; }       // v1.1.15: the first drop-below-75 Mental hint has been shown
    public int Addict { get; set; }                 // drug addiction level (0-100)
    public int SteroidDays { get; set; }            // days remaining on steroids
    public int DrugEffectDays { get; set; }         // days remaining on drug effects
    public DrugType ActiveDrug { get; set; }        // currently active drug type
    // v1.1.15: drug tolerance and crash shape (see evidence/v1115-designs/mental-design.md).
    // MentalDrugBoost is the pending high amount that crashes (at twice the boost) when it wears
    // off. MentalDrugUses and MentalLastDrugDay (DailySystemManager.CurrentDay of the last use)
    // together drive the tolerance window: a use within 3 days of the last one gives a smaller
    // high and a bigger crash. The tolerance math itself is a later piece.
    public int MentalDrugBoost { get; set; }
    public int MentalDrugUses { get; set; }
    public int MentalLastDrugDay { get; set; }
    public bool WellWish { get; set; }              // has visited wishing well
    public int Height { get; set; }                 // height
    public int Weight { get; set; }                 // weight
    public int Eyes { get; set; }                   // eye color
    public int Hair { get; set; }                   // hair color
    public int Skin { get; set; }                   // skin color
    public CharacterSex Sex { get; set; }           // sex, male=1 female=2
    public SexualOrientation Orientation { get; set; } = SexualOrientation.Straight; // player sexual orientation
    public long Mana { get; set; }                  // mana, spellcasters only
    public long MaxMana { get; set; }               // maxmana
    public long Stamina { get; set; }               // stamina
    public long Agility { get; set; }               // agility
    public long Charisma { get; set; }              // charisma
    public long Dexterity { get; set; }             // dexterity
    public long Wisdom { get; set; }                // wisdom
    public long Intelligence { get; set; }          // intelligence
    public long Constitution { get; set; }          // constitution  
    public long WeapPow { get; set; }               // weapon power
    public long ArmPow { get; set; }                // armor power
    
    // Disease status
    public bool Blind { get; set; }                 // blind?
    public bool Plague { get; set; }                // plague?
    public bool Smallpox { get; set; }              // smallpox?
    public bool Measles { get; set; }               // measles?
    public bool Leprosy { get; set; }               // leprosy?
    public bool LoversBane { get; set; }            // STD from Love Street
    public int Mercy { get; set; }                  // mercy??
    
    // Inventory - array from Pascal
    public List<int> Item { get; set; } = new List<int>();             // inventory items (item IDs)
    public List<ObjType> ItemType { get; set; } = new List<ObjType>(); // type of items in inventory
    
    // Phrases used in different situations (6 phrases from Pascal)
    public List<string> Phrases { get; set; }       // phr array[1..6]
    /*
     * 1. what to say when being attacked
     * 2. what to say when you have defeated somebody
     * 3. what to say when you have been defeated
     * 4. what to say when you are begging for mercy
     * 5. what to say when you spare opponents life
     * 6. what to say when you don't spare opponents life
     */
    
    public bool DevMenuUsed { get; set; }            // permanently disables Steam achievements
    public bool AutoHeal { get; set; }              // autoheal in battle?
    public CombatSpeed CombatSpeed { get; set; } = CombatSpeed.Normal;  // combat text speed
    public bool SkipIntimateScenes { get; set; }    // skip detailed intimate scenes (fade to black)
    public bool ScreenReaderMode { get; set; }      // simplified text output for screen readers (accessibility)
    public bool CompactMode { get; set; }             // compact menus for mobile/small screen SSH
    public bool AutoLook { get; set; }                // online: auto-redraw the location screen after each action (single-player feel)
    public bool DungeonAutoMap { get; set; }          // render a compact floor map with every dungeon room view
    public bool DisableCharacterMonsterArt { get; set; } // skip race/class portraits, NPC portraits, monster + Old God art (without going full SR mode)
    public string Language { get; set; } = "en";       // player language preference for localization
    public ColorThemeType ColorTheme { get; set; } = ColorThemeType.Default;  // player-selected color theme
    public bool AutoLevelUp { get; set; } = true;  // auto-level when XP threshold met (on by default)
    public bool AutoEquipDisabled { get; set; }      // when true, shop purchases go straight to inventory
    public int AutoCombatHealPercent { get; set; } = GameConfig.AutoCombatHealPercentDefault; // v1.1.13: auto-combat drinks a potion at or below this HP %
    public bool DistrictsMainStreet { get; set; }    // 2.0: Main Street in districts instead of the classic layout (off by default, chosen in Settings)
    public bool ClassicMainStreet => !DistrictsMainStreet; // v1.1.14 save field, now derived: true when the classic layout is shown
    public bool MenuKeysNeedEnter { get; set; } = true; // v1.1.15: single-player console menus wait for Enter (on by default)
    public bool WebMenuKeysNeedEnter { get; set; } = false; // 1.3.9: web client menus wait for Enter; off by default (one-key menus on the web)
    public int ClassicTipDraws { get; set; }         // v1.1.14: district Main Street draws that showed the switch-to-classic tip (stops at 10)
    public int DateFormatPreference { get; set; }    // 0=MM/DD/YYYY, 1=DD/MM/YYYY, 2=YYYY-MM-DD
    public bool AutoRedistributeXP { get; set; } = true; // auto-redistribute XP when teammates die in combat
    public int[] TeamXPPercent { get; set; } = new int[] { 100, 0, 0, 0, 0 };  // per-slot XP percentage (player + 4 teammates, aggregate <= 100)
    public bool TeamXPIsExplicit { get; set; } = false;  // v0.57.2: true once the player has manually set their XP split, so AutoDistributeTeamXP doesn't override intentional 100/0 (keep-all-xp) configs
    public bool TeamXPEvenSplit { get; set; } = false;   // v1.0.4: [E] chosen -- split evenly across whoever is alive in the party each combat, so TeamXPPercent is not consulted
    public CharacterClass Class { get; set; }       // class

    // v0.65.4: class specialization moved from NPC to Character so PLAYERS can specialize too (was
    // NPC-only). Chosen at the Level Master from level 25. Adds additive stat growth on future
    // level-ups and enables the spec's combat passives. AI-behavior fields on the spec definition
    // (HealThreshold, AbilityUseChance) are ignored for human players.
    public ClassSpecialization Specialization { get; set; } = ClassSpecialization.None;

    /// <summary>Display-friendly class name, localized to current session language.
    /// Handles multi-word names like "Mystic Shaman" / "Misztikus Sámán".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ClassName => GameConfig.GetLocalizedClassName(Class);

    public int Loyalty { get; set; }                // loyalty% (0-100)
    public int Haunt { get; set; }                  // how many demons haunt player
    public char Master { get; set; }                // level master player uses
    public int TFights { get; set; }                // team fights left
    public int Thiefs { get; set; }                 // thieveries left
    public int Brawls { get; set; }                 // brawls left
    public int Assa { get; set; }                   // assassinations left
    
    // Player description (4 lines from Pascal)
    public List<string> Description { get; set; }   // desc array[1..4]
    
    public int Poison { get; set; }                 // poison, adds to weapon
    
    // Spells (from Pascal: array[1..global_maxspells, 1..2] of boolean)
    public List<List<bool>> Spell { get; set; }     // spells [spell][known/mastered]

    // Learned combat abilities (non-caster classes)
    public HashSet<string> LearnedAbilities { get; set; } = new();

    /// <summary>
    /// Combat quickbar slots 1-9. Stores spell IDs ("spell:5") or ability IDs ("power_strike").
    /// Only equipped skills are usable in combat. Null = empty slot.
    /// </summary>
    public List<string?> Quickbar { get; set; } = new(new string?[9]);

    // Close combat skills (from Pascal: array[1..global_maxcombat] of int)
    public List<int> Skill { get; set; }            // close combat skills
    
    public int Trains { get; set; }                 // training sessions
    
    // Equipment slots (item pointers from Pascal)
    public int LHand { get; set; }                  // item in left hand
    public int RHand { get; set; }                  // item in right hand
    public int Head { get; set; }                   // head
    public int Body { get; set; }                   // body
    public int Arms { get; set; }                   // arms
    public int LFinger { get; set; }                // left finger
    public int RFinger { get; set; }                // right finger
    public int Legs { get; set; }                   // legs
    public int Feet { get; set; }                   // feet
    public int Waist { get; set; }                  // waist
    public int Neck { get; set; }                   // neck
    public int Neck2 { get; set; }                  // neck2
    public int Face { get; set; }                   // face
    public int Shield { get; set; }                 // shield
    public int Hands { get; set; }                  // hands
    public int ABody { get; set; }                  // around body
    
    public bool Immortal { get; set; }              // never deleted for inactivity
    public string BattleCry { get; set; } = "";     // battle cry
    public int BGuardNr { get; set; }               // number of doorguards

    // Difficulty mode (set at character creation)
    public DifficultyMode Difficulty { get; set; } = DifficultyMode.Normal;

    // v0.65.7 audit F1: the level at which the CURRENT stretch of Nightmare play
    // began (0 = not playing Nightmare / unknown). Set to the creation level when
    // a character is born on Nightmare, and to the current level whenever the
    // Preferences difficulty changer switches INTO Nightmare. The Nightmare
    // achievements compare levels GAINED on Nightmare (Level - NightmareStartLevel)
    // instead of raw Level, so a Lv 50 Easy character can no longer flip to
    // Nightmare for one screen, collect the Diamond Steam achievement, and flip
    // back. Pre-0.65.7 Nightmare saves load with 0 and are healed to 1 at login
    // (grandfathered as legit-from-creation; that was the only way onto Nightmare
    // before the prefs changer existed).
    public int NightmareStartLevel { get; set; } = 0;

    // Player statistics tracking
    public PlayerStatistics Statistics { get; set; } = new PlayerStatistics();

    // Achievement tracking
    public PlayerAchievements Achievements { get; set; } = new PlayerAchievements();

    // Hint system - tracks which contextual hints have been shown to this player
    public HashSet<string> HintsShown { get; set; } = new HashSet<string>();

    // Divine Wrath System - tracks when player angers their god by worshipping another
    public int DivineWrathLevel { get; set; } = 0;           // 0 = none, 1-3 = severity (higher = worse punishment)
    public string AngeredGodName { get; set; } = "";         // The god that was angered
    public string BetrayedForGodName { get; set; } = "";     // The god the player sacrificed to instead
    public bool DivineWrathPending { get; set; } = false;    // Has punishment triggered yet?
    public int DivineWrathTurnsRemaining { get; set; } = 0;  // Turns until wrath fades (if unpunished)

    /// <summary>
    /// Record divine wrath when the player betrays their god
    /// </summary>
    public void RecordDivineWrath(string playerGod, string betrayedForGod, int severity)
    {
        AngeredGodName = playerGod;
        BetrayedForGodName = betrayedForGod;
        DivineWrathLevel = Math.Min(3, DivineWrathLevel + severity);  // Stack up to level 3
        DivineWrathPending = true;
        DivineWrathTurnsRemaining = 50 + (severity * 20);  // Wrath lasts longer for more severe betrayals
    }

    /// <summary>
    /// Clear divine wrath after punishment has been dealt
    /// </summary>
    public void ClearDivineWrath()
    {
        DivineWrathLevel = 0;
        AngeredGodName = "";
        BetrayedForGodName = "";
        DivineWrathPending = false;
        DivineWrathTurnsRemaining = 0;
    }

    /// <summary>
    /// Reduce wrath over time if no punishment occurred
    /// </summary>
    public void TickDivineWrath()
    {
        if (DivineWrathPending && DivineWrathTurnsRemaining > 0)
        {
            DivineWrathTurnsRemaining--;
            if (DivineWrathTurnsRemaining <= 0)
            {
                // Wrath fades naturally over time (the god forgives... eventually)
                DivineWrathLevel = Math.Max(0, DivineWrathLevel - 1);
                if (DivineWrathLevel == 0)
                {
                    ClearDivineWrath();
                }
                else
                {
                    DivineWrathTurnsRemaining = 30;  // Reset timer for next level decay
                }
            }
        }
    }

    // Battle temporary flags
    public bool Casted { get; set; }                // used in battles
    public long Punch { get; set; }                 // player punch, temporary
    public long Absorb { get; set; }                // absorb punch, temporary
    public bool UsedItem { get; set; }              // has used item in battle
    public bool IsDefending { get; set; } = false;
    public bool IsRaging { get; set; } = false;        // Barbarian rage state
    public bool HasOceanMemory { get; set; } = false;  // Ocean's Memory spell - half mana cost
    public int SmiteChargesRemaining { get; set; } = 0; // Paladin daily smite uses left

    // Temporary combat bonuses from abilities. 1.3.6 G4: every write goes through AddSlotBonus, ClearSlotBonus,
    // ClearSlotBonuses or TickSlotBonuses below, which keep each slot equal to its highest live positive entry plus
    // the sum of its live penalties; the Duration is the rounds left on the entry shown. Readers read these four.
    public int TempAttackBonus { get; set; } = 0;
    public int TempAttackBonusDuration { get; set; } = 0;
    public int TempDefenseBonus { get; set; } = 0;
    public int TempDefenseBonusDuration { get; set; } = 0;

    /// <summary>1.3.6 G4: the timed entries behind the attack slot (combat only, not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<SlotBonusEntry> AttackBonusEntries { get; } = new();
    /// <summary>1.3.6 G4: the timed entries behind the defence slot (combat only, not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<SlotBonusEntry> DefenseBonusEntries { get; } = new();

    /// <summary>The source name a value set on the slot fields directly (a test, an older caller) is held under.</summary>
    public const string RawSlotSource = "slot";

    private List<SlotBonusEntry> SlotEntries(BonusSlot slot) => slot == BonusSlot.Attack ? AttackBonusEntries : DefenseBonusEntries;

    /// <summary>
    /// 1.3.6 G4: one bonus or penalty on a slot from one source for <paramref name="rounds"/> round ends (0: until the
    /// next clear, as a slot write with no duration was). The same source again takes the new value only if it is
    /// higher and keeps the longer rounds, so a recast does not stack. A new source is its own entry; the slot shows
    /// the highest positive entry plus every penalty, so a penalty never wipes a bonus.
    /// </summary>
    public void AddSlotBonus(BonusSlot slot, string source, int value, int rounds)
    {
        if (value == 0 || string.IsNullOrEmpty(source)) return;
        AdoptRawSlot(slot);
        var list = SlotEntries(slot);
        rounds = Math.Max(0, rounds);
        var held = list.Find(e => e.Source == source);
        if (held == null)
            list.Add(new SlotBonusEntry { Source = source, Value = value, Rounds = rounds, WholeFight = rounds >= 999 });
        else
        {
            if (value > held.Value) held.Value = value;
            if (rounds >= 999) held.WholeFight = true;
            held.Rounds = held.Rounds == 0 || rounds == 0 ? 0 : Math.Max(held.Rounds, rounds);
        }
        RecomputeSlot(slot);
    }

    /// <summary>1.3.6 G4: the value one source holds on a slot now (0 when it holds none).</summary>
    public int SlotBonusValue(BonusSlot slot, string source)
    {
        AdoptRawSlot(slot);
        return SlotEntries(slot).Find(e => e.Source == source)?.Value ?? 0;
    }

    /// <summary>1.3.6 G4: empties a slot: every entry and the shown value and rounds.</summary>
    public void ClearSlotBonus(BonusSlot slot)
    {
        SlotEntries(slot).Clear();
        RecomputeSlot(slot);
    }

    /// <summary>1.3.6 G4: drops one source's entry from a slot; the next highest shows.</summary>
    public void ClearSlotBonus(BonusSlot slot, string source)
    {
        AdoptRawSlot(slot);
        SlotEntries(slot).RemoveAll(e => e.Source == source);
        RecomputeSlot(slot);
    }

    /// <summary>1.3.6 G4: empties both slots (fight start, fight end, a boss fight's reset).</summary>
    public void ClearSlotBonuses()
    {
        ClearSlotBonus(BonusSlot.Attack);
        ClearSlotBonus(BonusSlot.Defense);
    }

    /// <summary>The source of the attack entry a Warrior or Barbarian takes from a room feature (1.3.7: it lasts into the next fight).</summary>
    public const string FeatureWeaknessSource = "feature_weakness";

    /// <summary>
    /// 1.3.7: the fight start clear. Empties both slots as ClearSlotBonuses does, except the attack entry a room feature
    /// gave for the next fight, which stays untimed until the fight end clear.
    /// </summary>
    public void ClearSlotBonusesForFightStart()
    {
        int carried = SlotBonusValue(BonusSlot.Attack, FeatureWeaknessSource);
        ClearSlotBonuses();
        if (carried > 0) AddSlotBonus(BonusSlot.Attack, FeatureWeaknessSource, carried, 0);
    }

    /// <summary>
    /// 1.3.6 G4: the round-end tick. Each timed entry loses a round and the ones that reach 0 end; untimed entries stay.
    /// The slot then shows the highest live entry again, so an ending short bonus no longer zeroes a longer one.
    /// </summary>
    public void TickSlotBonuses()
    {
        TickSlot(BonusSlot.Attack);
        TickSlot(BonusSlot.Defense);
    }

    private void TickSlot(BonusSlot slot)
    {
        AdoptRawSlot(slot);
        var list = SlotEntries(slot);
        if (list.Count == 0) return;
        list.RemoveAll(e =>
        {
            if (e.Rounds <= 0) return false;   // untimed: until the next clear
            e.Rounds--;
            return e.Rounds == 0;
        });
        RecomputeSlot(slot);
    }

    /// <summary>
    /// A value written on the slot fields directly, with no entry behind it, becomes one entry first, so it ticks and
    /// shows as it always did.
    /// </summary>
    private void AdoptRawSlot(BonusSlot slot)
    {
        var list = SlotEntries(slot);
        if (list.Count > 0) return;
        int value = slot == BonusSlot.Attack ? TempAttackBonus : TempDefenseBonus;
        int rounds = slot == BonusSlot.Attack ? TempAttackBonusDuration : TempDefenseBonusDuration;
        if (value != 0)
            list.Add(new SlotBonusEntry { Source = RawSlotSource, Value = value, Rounds = Math.Max(0, rounds), WholeFight = rounds >= 999 });
    }

    internal bool FightLongAttack { get; private set; }
    internal bool FightLongDefense { get; private set; }

    private void RecomputeSlot(BonusSlot slot)
    {
        var list = SlotEntries(slot);
        SlotBonusEntry? shown = null;
        int penalty = 0, penaltyRounds = 0;
        foreach (var e in list)
        {
            if (e.Value > 0)
            {
                if (shown == null || e.Value > shown.Value || (e.Value == shown.Value && e.Rounds > shown.Rounds))
                    shown = e;
            }
            else
            {
                penalty += e.Value;
                penaltyRounds = Math.Max(penaltyRounds, e.Rounds);
            }
        }
        int value = (shown?.Value ?? 0) + penalty;
        int rounds = shown != null ? shown.Rounds : penaltyRounds;
        if (slot == BonusSlot.Attack)
        {
            TempAttackBonus = value;
            TempAttackBonusDuration = rounds;
            FightLongAttack = shown?.WholeFight == true;
        }
        else
        {
            TempDefenseBonus = value;
            TempDefenseBonusDuration = rounds;
            FightLongDefense = shown?.WholeFight == true;
        }
    }
    public int TempCritChanceBonus { get; set; } = 0;        // v1.1.10: percentage points for this fight (an Old God's dialogue); not saved
    public bool DodgeNextAttack { get; set; } = false;

    // Tank ability transient state (v0.56.0)
    public int TempDamageReductionPercent { get; set; } = 0;    // Shield Wall Formation: % incoming damage reduced
    public int TempDamageReductionDuration { get; set; } = 0;
    public int TempThornReflectPercent { get; set; } = 0;       // Divine Mandate: % melee damage reflected to attacker
    public int TempThornReflectDuration { get; set; } = 0;
    public int TempPercentRegenPerRound { get; set; } = 0;       // Rage Challenge: % MaxHP regenerated per round
    public int TempPercentRegenDuration { get; set; } = 0;
    /// <summary>Tracks hits taken this round for multi-hit damage reduction. Reset each combat round.</summary>
    public int _hitsThisRound = 0;

    // Ability-applied combat state flags (combat-transient, not serialized)
    public bool HasBloodlust { get; set; } = false;      // Barbarian: heal on kill
    public bool HasStatusImmunity { get; set; } = false;  // Immune to debuffs
    public int StatusLifestealPercent { get; set; } = 0;  // Lifesteal % from abilities (e.g. 10, 25)

    /// <summary>1.3.6 G11 (rule 1): Living Waters' heal a Regenerating tick gives while FlatRegenRounds last, in place
    /// of the status's 1d6 (combat only, not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal int FlatRegenAmount { get; set; }
    /// <summary>1.3.6 G11 (rule 1): the Regenerating ticks left that heal FlatRegenAmount (combat only, not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal int FlatRegenRounds { get; set; }

    /// <summary>1.3.6 G11: clears the combat only state of the prestige singles (Living Waters' flat regen, Apotheosis
    /// of Ruin's area swings, Empathic Link), at a fight's start and end with the other transient buffs.</summary>
    internal void ClearPrestigeCombatState()
    {
        FlatRegenAmount = 0; FlatRegenRounds = 0;
        AreaSwingRounds = 0;
        EmpathicLinkCaster = null; EmpathicLinkRounds = 0;
    }

    /// <summary>1.3.6 G11 (rule 2): the Wavecaller whose Empathic Link holds this ally; while EmpathicLinkRounds last,
    /// half of a monster's hit on this ally goes to the caster (combat only, not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Character? EmpathicLinkCaster { get; set; }
    /// <summary>1.3.6 G11 (rule 2): the rounds left on the link (combat only, not saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal int EmpathicLinkRounds { get; set; }

    /// <summary>1.3.6 G11 (rule 6): Apotheosis of Ruin's rounds in which this character's basic swings hit every living
    /// enemy (combat only, not saved). Counts down at round end with the attack and defence entries.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal int AreaSwingRounds { get; set; }

    /// <summary>1.3.6 G11: the round end tick of the prestige singles' rounds, beside TickSlotBonuses.</summary>
    internal void TickPrestigeRounds()
    {
        if (AreaSwingRounds > 0) AreaSwingRounds--;
        if (EmpathicLinkRounds > 0 && --EmpathicLinkRounds == 0) EmpathicLinkCaster = null;
    }
    public bool DeathsEmbraceActive { get; set; } = false; // Voidreaver: revive on death once (combat-transient)
    public int StatusImmunityDuration { get; set; } = 0;

    // v0.64.1 Brain v2 Slice 18: PvP NPC surrender mechanic. When a player
    // brings an NPC to 0 HP in PvP combat, the NPC may beg for mercy instead
    // of dying outright. A courage/aggression heuristic picks fight-to-the-death vs beg based on
    // Courage / Aggression / Vengefulness. Beg path lets the player choose
    // [1] Spare (NPC reduced to 1 HP, walks away, alignment + relationship
    // swing) or [2] Finish (standard kill). HasSurrenderedThisCombat tracks
    // one-shot so an NPC can't keep begging if the player chose Finish then
    // dealt another killing blow. HpAtRoundStart captured at top of every
    // PvP round and used by the threshold check (NPC must have entered the
    // round with > 35% HP to be eligible -- prevents end-of-fight nibble
    // kills from triggering surrender). All transient (JsonIgnore via not
    // being on the serializer path -- combat-only state).
    public bool HasSurrenderedThisCombat { get; set; } = false;
    public long HpAtRoundStart { get; set; } = 0;

    // Boss fight party mechanics (v0.52.1 — combat-transient, not serialized)
    public int CorruptionStacks { get; set; } = 0;        // Stacking DoT from boss abilities (only healers cleanse)
    public int DoomCountdown { get; set; } = 0;           // Rounds until Doom kills (0 = no Doom, healer dispel or Deep Temple Defend)
    public int PotionCooldownRounds { get; set; } = 0;    // Rounds until potion can be used again (boss fights)

    // Companion system integration
    public bool IsCompanion { get; set; } = false;
    public UsurperRemake.Systems.CompanionId? CompanionId { get; set; } = null;

    // Player echo (loaded from DB for cooperative dungeons)
    public bool IsEcho { get; set; } = false;
    /// <summary>v1.1.12: an echo's save key (players.username), the entry the recruit list keeps. Runtime only.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string EchoSaveKey { get; set; } = "";

    // Royal mercenary (hired bodyguard for king's dungeon party)
    public bool IsMercenary { get; set; } = false;

    // v0.61.0 Beast Taming: tamed beast (Pet) appearing as the 5th party slot in
    // combat. Skipped by social / relationship / NPC flows. Cannot permadie -- HP
    // is restored to MaxHP at combat end.
    public bool IsPet { get; set; } = false;
    // v1.2.5: a hired sleep guard's combat stand-in (HeadlessCombatResolver.CreateGuardCharacter). Name2 is the
    // guard's English name; DisplayName shows it in the reader's language (InnLocation.GuardName).
    public bool IsSleepGuard { get; set; } = false;
    // v0.61.2: species id (e.g. "storm_eagle", "dire_wolf") on combat-pet wrappers
    // so species-specific behavior (Storm Eagle lightning + stun proc) can fire
    // regardless of what the player named the pet. AddActivePetToParty sets this
    // from the underlying Pet.Id when building the wrapper.
    public string PetSpeciesId { get; set; } = "";
    public string MercenaryName { get; set; } = ""; // For syncing death back to RoyalMercenaries list

    // Whether this class uses Mana (spellcasters) vs Stamina (ability users)
    public bool IsManaClass => Class == CharacterClass.Cleric || Class == CharacterClass.Magician ||
        Class == CharacterClass.Sage || Class == CharacterClass.Tidesworn ||
        Class == CharacterClass.Wavecaller || Class == CharacterClass.Cyclebreaker ||
        Class == CharacterClass.Abysswarden || Class == CharacterClass.Voidreaver ||
        Class == CharacterClass.MysticShaman;

    // Combat Stamina System - resource for special abilities
    // Formula: MaxCombatStamina = 50 + (Stamina stat * 2) + (Level * 3) + armor weight bonus
    /// <summary>1.3.10 (C5): the line "A life was spent. Lives left: N of M." from the last death, shown once by the
    /// Temple's hall, where a death lands; run time only, never saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PendingLifeNotice { get; set; }
    internal TeamWageReceipt[]? PendingWageReceipts { get; set; }

    // 1.3.10 (G6): the fight stamina is not saved, and it started at a fixed 100 on every new or loaded character,
    // above the maximum of a low level character (100/78 on the status line). Until something sets it, it is now the
    // maximum; RecalculateStats lowers it to a maximum that dropped (level, Stamina, armor).
    private long? _currentCombatStamina;
    public long CurrentCombatStamina
    {
        get => _currentCombatStamina ?? MaxCombatStamina;
        set => _currentCombatStamina = value;
    }

    /// <summary>1.3.10 (G6): lowers the fight stamina to the maximum when the maximum is below it.</summary>
    public void ClampCombatStamina()
    {
        if (_currentCombatStamina is long v && v > MaxCombatStamina) _currentCombatStamina = MaxCombatStamina;
    }
    public long MaxCombatStamina
    {
        get
        {
            int armorBonus = GetArmorWeightTier() switch
            {
                ArmorWeightClass.Light => GameConfig.LightArmorStaminaBonus,
                ArmorWeightClass.Medium => GameConfig.MediumArmorStaminaBonus,
                _ => GameConfig.HeavyArmorStaminaBonus
            };
            return 50 + (Stamina * 2) + (Level * 3) + armorBonus;
        }
    }

    /// <summary>
    /// Get the heaviest armor weight class among all equipped armor pieces.
    /// Unarmored characters count as Light (no penalty).
    /// </summary>
    public ArmorWeightClass GetArmorWeightTier()
    {
        var heaviest = ArmorWeightClass.None;
        if (EquippedItems == null || EquippedItems.Count == 0) return ArmorWeightClass.Light;

        foreach (var kvp in EquippedItems)
        {
            if (kvp.Value <= 0) continue;
            if (!kvp.Key.IsArmorSlot()) continue;
            var equip = EquipmentDatabase.GetById(kvp.Value);
            if (equip != null && equip.WeightClass > heaviest)
                heaviest = equip.WeightClass;
        }
        return heaviest == ArmorWeightClass.None ? ArmorWeightClass.Light : heaviest;
    }

    /// <summary>
    /// Initialize combat stamina to full at start of combat
    /// </summary>
    public void InitializeCombatStamina()
    {
        CurrentCombatStamina = MaxCombatStamina;
    }

    internal long RestoreRallyStamina()
    {
        long gained = Math.Clamp(MaxCombatStamina - CurrentCombatStamina, 0, 50);
        CurrentCombatStamina += gained;
        return gained;
    }

    /// <summary>
    /// Regenerate stamina per combat round
    /// Base regen: 5 + (Stamina stat / 10) + armor weight bonus
    /// </summary>
    public int RegenerateCombatStamina()
    {
        int armorRegenBonus = GetArmorWeightTier() switch
        {
            ArmorWeightClass.Light => GameConfig.LightArmorStaminaRegen,
            ArmorWeightClass.Medium => GameConfig.MediumArmorStaminaRegen,
            _ => GameConfig.HeavyArmorStaminaRegen
        };
        // v0.56.1: Reduced stamina regen so abilities feel like a real resource.
        // Was `5 + Stamina/10 + armor`; now `3 + Stamina/15 + armor`.
        int regen = 3 + (int)(Stamina / 15) + armorRegenBonus;
        long oldStamina = CurrentCombatStamina;
        CurrentCombatStamina = Math.Min(CurrentCombatStamina + regen, MaxCombatStamina);
        return (int)(CurrentCombatStamina - oldStamina);
    }

    /// <summary>
    /// Check if character has enough stamina for an ability
    /// </summary>
    public bool HasEnoughStamina(int cost)
    {
        return CurrentCombatStamina >= cost;
    }

    /// <summary>
    /// Spend stamina on an ability, returns true if successful
    /// </summary>
    public bool SpendStamina(int cost)
    {
        if (CurrentCombatStamina < cost) return false;
        CurrentCombatStamina -= cost;
        return true;
    }

    // Magical combat buffs
    public int MagicACBonus { get; set; } = 0;          // Flat AC bonus from spells like Shield/Prismatic Cage
    public int DamageAbsorptionPool { get; set; } = 0;  // Remaining damage Stoneskin can absorb

    // Cursed equipment flags
    public bool WeaponCursed { get; set; } = false;     // Weapon is cursed
    public bool ArmorCursed { get; set; } = false;      // Armor is cursed
    public bool ShieldCursed { get; set; } = false;     // Shield is cursed

    // NEW: Modern RPG Equipment System
    // Dictionary mapping each slot to equipment ID (0 = empty)
    public Dictionary<EquipmentSlot, int> EquippedItems { get; set; } = new();

    // Base stats (without equipment bonuses) - for recalculation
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

    // v0.63.2 Fix B: intrinsic gear power for NPCs who don't actually equip
    // items. RecalculateStats() resets WeapPow/ArmPow to 0 and rebuilds from
    // EquippedItems; since NPCs don't equip anything, they ended up at 0
    // forever which made world-sim combat impossible to win. These two
    // fields are the floor that RecalculateStats() preserves; equipment
    // bonuses still stack on top for players who actually wear gear.
    public long BaseWeapPow { get; set; }
    public long BaseArmPow { get; set; }

    // Training System - D&D style proficiency
    public int TrainingPoints { get; set; } = 0;
    public Dictionary<string, TrainingSystem.ProficiencyLevel> SkillProficiencies { get; set; } = new();
    public Dictionary<string, int> SkillTrainingProgress { get; set; } = new();

    // v0.57.14: Per-channel chat mutes for online/MUD play. Channel keys are short
    // strings: "gossip", "shout", "guild", "tell". Toggled by typing /gos, /shout, /gc,
    // /tell with no message. Broadcast filter skips recipients whose set contains the
    // channel key. Persisted across logins via PlayerData.MutedChannels.
    public HashSet<string> MutedChannels { get; set; } = new();

    // Gold-based Stat Training (v0.30.9) - separate from TrainingPoints system
    public Dictionary<string, int> StatTrainingCounts { get; set; } = new();

    // NPC Team Wage Tracking (v0.30.9) - tracks consecutive unpaid days per NPC
    public Dictionary<string, int> UnpaidWageDays { get; set; } = new();

    // Crafting Materials (v0.30.9) - rare lore-themed materials for high-tier enchantments and training
    public Dictionary<string, int> CraftingMaterials { get; set; } = new();

    public bool HasMaterial(string materialId, int count = 1)
    {
        return CraftingMaterials.TryGetValue(materialId, out int owned) && owned >= count;
    }

    public bool ConsumeMaterial(string materialId, int count = 1)
    {
        if (!HasMaterial(materialId, count)) return false;
        CraftingMaterials[materialId] -= count;
        if (CraftingMaterials[materialId] <= 0)
            CraftingMaterials.Remove(materialId);
        return true;
    }

    public void AddMaterial(string materialId, int count = 1)
    {
        if (!CraftingMaterials.ContainsKey(materialId))
            CraftingMaterials[materialId] = 0;
        CraftingMaterials[materialId] += count;
    }

    // Home Upgrade System - Gold sinks (v0.44.0 overhaul)
    public int HomeLevel { get; set; } = 0;       // Living Quarters tier 0-5
    public int ChestLevel { get; set; } = 0;       // Storage Chest tier 0-5
    public int TrainingRoomLevel { get; set; } = 0; // Training Room 0-10
    public int GardenLevel { get; set; } = 0;       // Herb Garden tier 0-5
    public int BedLevel { get; set; } = 0;           // Bed tier 0-5
    public int HearthLevel { get; set; } = 0;        // Hearth tier 0-5
    public bool HasTrophyRoom { get; set; } = false;
    public bool HasTeleportCircle { get; set; } = false; // Legacy, no longer purchasable
    public bool HasLegendaryArmory { get; set; } = false;
    public bool HasVitalityFountain { get; set; } = false;
    public bool HasStudy { get; set; } = false;       // +5% XP bonus
    public bool HasServants { get; set; } = false;     // Daily gold income
    public bool HasReinforcedDoor { get; set; } = false; // Safe sleep at home (online)
    public int PermanentDamageBonus { get; set; } = 0;
    public int PermanentDefenseBonus { get; set; } = 0;
    public long BonusMaxHP { get; set; } = 0;
    public long BonusWeapPow { get; set; } = 0;  // Permanent weapon power bonus (Infernal Forge, artifacts, etc.)
    public long BonusArmPow { get; set; } = 0;   // Permanent armor power bonus (Ring of Protection, artifacts, etc.)
    public int HomeRestsToday { get; set; } = 0;       // Daily rest counter
    public int HerbsGatheredToday { get; set; } = 0;   // Daily herb counter
    public int WellRestedCombats { get; set; } = 0;    // Combats remaining with Well-Rested buff
    public float WellRestedBonus { get; set; } = 0f;   // Damage/defense % bonus from hearth
    public int LoversBlissCombats { get; set; } = 0;   // Combats remaining with Lover's Bliss buff
    public float LoversBlissBonus { get; set; } = 0f;  // Damage/defense % bonus from perfect intimacy
    public float CycleExpMultiplier { get; set; } = 1.0f; // NG+ XP multiplier (scales with cycle)

    // Fatigue system (v0.49.1) — single-player only
    public int Fatigue { get; set; } = 0; // 0-100, accumulates from combat/exploration, reset on sleep

    /// <summary>Get fatigue tier label and color for display. Returns empty strings for Normal tier.</summary>
    public (string label, string color) GetFatigueTier()
    {
        if (Fatigue < GameConfig.FatigueFreshThreshold)
            return (Loc.Get("status.fatigue_rested"), "bright_green");
        if (Fatigue < GameConfig.FatigueTiredThreshold)
            return ("", ""); // Normal — no display
        if (Fatigue < GameConfig.FatigueExhaustedThreshold)
            return (Loc.Get("status.fatigue_tired"), "yellow");
        return (Loc.Get("status.fatigue_exhausted"), "bright_red");
    }

    /// <summary>Get Mental band label and color for display (v1.1.15). Unlike GetFatigueTier,
    /// every band including Stable returns a label, since the status sheet always shows one.</summary>
    public (string label, string color) GetMentalTier()
    {
        return MentalSystem.GetBand(Mental) switch
        {
            MentalBand.Stable => (Loc.Get("status.mental_stable"), "bright_green"),
            MentalBand.Strained => (Loc.Get("status.mental_strained"), "yellow"),
            MentalBand.Shaken => (Loc.Get("status.mental_shaken"), "bright_yellow"),
            MentalBand.Breaking => (Loc.Get("status.mental_breaking"), "red"),
            _ => (Loc.Get("status.mental_broken"), "bright_red"),
        };
    }

    // Session XP pacing (v0.54.0) — transient, resets on login, NOT serialized
    /// <summary>Total XP earned this session. Used for diminishing returns in online mode.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long SessionXPEarned { get; set; }
    /// <summary>Combats fought this session. Used to throttle diminishing-returns messages.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int SessionCombatCount { get; set; }
    /// <summary>v1.1.15: dungeon strain carried toward the next Mental point, in hundredths of a
    /// per mille (100_000 = 1 point). Saved through the five sites; see MentalSystem.AddStrain.</summary>
    public int MentalStrainRemainder { get; set; }

    // Team HQ upgrade levels (v0.52.8) — cached from DB on login, not serialized
    public int HQArmoryLevel { get; set; }    // +5% attack per level
    public int HQBarracksLevel { get; set; }  // +5% defense per level
    public int HQTrainingLevel { get; set; }  // +5% XP per level
    public int HQInfirmaryLevel { get; set; } // +10% healing per level
    /// <summary>v1.1.11: the team the HQ levels above were read for; they count only while it is still the character's team (TeamHQBonus).</summary>
    public string HQLevelsTeam { get; set; } = "";
    /// <summary>v1.1.11: when the HQ levels were read (run time only); TeamHQBonus reads them again when old.</summary>
    public DateTime HQLevelsReadAt { get; set; } = DateTime.MinValue;
    /// <summary>v1.1.11: built from a real player's save (PlayerCharacterLoader), not a hired guard or an echo. Run time only.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsLoadedPlayer { get; set; }
    /// <summary>v1.1.12: this player's own awakening stage, stamped by their session (-1 = not stamped). Run time only.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int AwakeningStage { get; set; } = -1;
    /// <summary>1.3.1: the Wisdom of this player's own completed companion griefs, stamped by their own session at
    /// every recalculation (-1 = not stamped). Run time only, like AwakeningStage: it travels with a grouped
    /// follower into the leader's session, whose own griefs never reach the follower.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int GriefWisdom { get; set; } = -1;

    // Herb pouch inventory (v0.48.5)
    public int HerbHealing { get; set; }        // Healing Herbs (garden lv1)
    public int HerbIronbark { get; set; }       // Ironbark Root (garden lv2)
    public int HerbFirebloom { get; set; }      // Firebloom Petal (garden lv3)
    public int HerbSwiftthistle { get; set; }   // Swiftthistle (garden lv4)
    public int HerbStarbloom { get; set; }      // Starbloom Essence (garden lv5)
    // Active herb buff tracking
    public int HerbBuffType { get; set; }       // 0=none, 2=Ironbark, 3=Firebloom, 4=Swiftthistle, 5=Starbloom
    public int HerbBuffCombats { get; set; }    // Remaining combats for active herb buff
    public float HerbBuffValue { get; set; }    // Buff multiplier (0.15 = 15%)
    public int HerbExtraAttacks { get; set; }   // Extra attacks from Swiftthistle

    public int GetHerbCount(HerbType type) => type switch
    {
        HerbType.HealingHerb => HerbHealing,
        HerbType.IronbarkRoot => HerbIronbark,
        HerbType.FirebloomPetal => HerbFirebloom,
        HerbType.Swiftthistle => HerbSwiftthistle,
        HerbType.StarbloomEssence => HerbStarbloom,
        _ => 0
    };

    public bool ConsumeHerb(HerbType type)
    {
        if (GetHerbCount(type) <= 0) return false;
        switch (type)
        {
            case HerbType.HealingHerb: HerbHealing--; break;
            case HerbType.IronbarkRoot: HerbIronbark--; break;
            case HerbType.FirebloomPetal: HerbFirebloom--; break;
            case HerbType.Swiftthistle: HerbSwiftthistle--; break;
            case HerbType.StarbloomEssence: HerbStarbloom--; break;
            default: return false;
        }
        return true;
    }

    public bool AddHerb(HerbType type)
    {
        int max = GameConfig.HerbMaxCarry[(int)type];
        if (GetHerbCount(type) >= max) return false;
        switch (type)
        {
            case HerbType.HealingHerb: HerbHealing++; break;
            case HerbType.IronbarkRoot: HerbIronbark++; break;
            case HerbType.FirebloomPetal: HerbFirebloom++; break;
            case HerbType.Swiftthistle: HerbSwiftthistle++; break;
            case HerbType.StarbloomEssence: HerbStarbloom++; break;
            default: return false;
        }
        return true;
    }

    public int TotalHerbCount => HerbHealing + HerbIronbark + HerbFirebloom + HerbSwiftthistle + HerbStarbloom;
    public bool HasActiveHerbBuff => HerbBuffType > 0 && HerbBuffCombats > 0;

    // God Slayer buff (post-Old God victory, v0.49.3)
    public int GodSlayerCombats { get; set; } = 0;       // Remaining combats with divine power buff
    public float GodSlayerDamageBonus { get; set; } = 0f; // +damage% while buff active
    public float GodSlayerDefenseBonus { get; set; } = 0f; // +defense% while buff active
    public bool HasGodSlayerBuff => GodSlayerCombats > 0;

    // Calm Waters debuff shield (Wavecaller ability, v0.52.13)
    public int CalmWatersRounds { get; set; } = 0;             // Rounds remaining with debuff resistance shield

    // Mystic Shaman totem state (transient, per-combat)
    public int ActiveTotemType { get; set; }        // 0 = none, 1-5 = totem type
    public int ActiveTotemRounds { get; set; }       // Rounds remaining
    public int ActiveTotemPower { get; set; }         // Totem strength (scales with INT)

    // Mystic Shaman weapon enchantment state (transient, per-combat)
    public int ShamanEnchantType { get; set; }       // 0 = none, 1=fire, 2=frost, 3=earth, 4=storm
    public int ShamanEnchantRounds { get; set; }     // Rounds remaining
    public int ShamanEnchantPower { get; set; }       // Enchant strength (scales with INT)

    // Spell cooldowns (transient, per-combat)
    public int UnmakingCooldown { get; set; }
    public int DelugeCooldown { get; set; }

    // Dark Pact buff (Evil Deeds ritual, v0.49.4)
    public int DarkPactCombats { get; set; }
    public float DarkPactDamageBonus { get; set; }
    public bool HasDarkPactBuff => DarkPactCombats > 0;

    // Evil deed tracking (v0.49.4)
    public bool HasShatteredSealFragment { get; set; }  // once per cycle
    public bool HasTouchedTheVoid { get; set; }          // once per cycle (awakening grant)

    // Song buff tracking (Music Shop performances)
    public int SongBuffType { get; set; }       // 0=none, 1=WarMarch, 2=IronLullaby, 3=Fortune, 4=BattleHymn
    public int SongBuffCombats { get; set; }    // Remaining combats for active song buff
    public float SongBuffValue { get; set; }    // Primary buff multiplier
    public float SongBuffValue2 { get; set; }   // Secondary (for BattleHymn defense component)
    public bool HasActiveSongBuff => SongBuffType > 0 && SongBuffCombats > 0;

    // Old God lore songs heard (for awakening tracking)
    public HashSet<int> HeardLoreSongs { get; set; } = new();

    // Dungeon settlements (v0.49.4)
    public HashSet<string> VisitedSettlements { get; set; } = new();
    public HashSet<string> SettlementLoreRead { get; set; } = new();

    // NPC Settlement buffs (v0.49.5) — The Outskirts
    public int SettlementBuffType { get; set; }       // 0=None, 1=XPBonus, 2=DefenseBonus
    public int SettlementBuffCombats { get; set; }    // Remaining combats
    public float SettlementBuffValue { get; set; }    // Buff multiplier
    public int SmugglersCachePurchases { get; set; }  // 1.3.10 (P6): Smugglers' Cache purchases left at the discount
    public bool HasSettlementBuff => SettlementBuffType > 0 && SettlementBuffCombats > 0;
    public bool SettlementGoldClaimedToday { get; set; }
    public bool SettlementHerbClaimedToday { get; set; }
    public bool SettlementShrineUsedToday { get; set; }
    public bool JailbreakAttemptedToday { get; set; }   // 1.3.2: one jailbreak at the prison grounds a day; cleared by the daily reset
    public bool SettlementCircleUsedToday { get; set; }
    public bool SettlementWorkshopUsedToday { get; set; }
    public bool ThroneChallengedToday { get; set; }
    public bool TavernStrangerTalkedToday { get; set; }
    public int WorkshopBuffCombats { get; set; } = 0;  // Combats remaining with Workshop weapon sharpening buff

    // Wilderness exploration (v0.49.4)
    public int WildernessExplorationsToday { get; set; } = 0;
    public int WildernessRevisitsToday { get; set; } = 0;
    public HashSet<string> WildernessDiscoveries { get; set; } = new();

    // Faction consumable properties (v0.40.2)
    public int PoisonCoatingCombats { get; set; } = 0;  // Combats remaining with poison coating
    public PoisonType ActivePoisonType { get; set; } = PoisonType.None; // Which poison is coating the blade
    public int PoisonVials { get; set; } = 0;            // Poison vials in inventory (max 10)
    public int SmokeBombs { get; set; } = 0;             // Guaranteed escape items (max 3)
    public int InnerSanctumLastDay { get; set; } = 0;    // Last day Inner Sanctum was used (legacy, single-player)

    // Real-world-date daily tracking (online mode — survives logout/login)
    public DateTime LastDailyResetBoundary { get; set; } = DateTime.MinValue;
    public DateTime LastPrayerRealDate { get; set; } = DateTime.MinValue;
    public DateTime LastInnerSanctumRealDate { get; set; } = DateTime.MinValue;
    public DateTime LastBindingOfSoulsRealDate { get; set; } = DateTime.MinValue;
    public int SethFightsToday { get; set; } = 0;
    public int ArmWrestlesToday { get; set; } = 0;
    public int SethDefeatsTotal { get; set; } = 0;   // Lifetime times player has beaten Seth Able (persistent)
    public int InnDuelsToday { get; set; } = 0;       // Daily NPC duel counter (transient, resets daily, max 3)
    public int MealsToday { get; set; } = 0;          // Daily meal counter (transient, resets daily, max 3)
    public bool DivineFavorTriggeredThisCombat { get; set; } = false; // Transient: reset each combat

    // Food buff tracking (Inn meals, v0.53.14)
    public int FoodBuffType { get; set; }       // 0=none, 1=DragonSteak(+dmg), 2=HoneyBread(+def), 3=IronRations(+maxHP), 4=MushroomSoup(+spell), 5=FoodPoisoning(-stats)
    public int FoodBuffCombats { get; set; }    // Remaining combats for active food buff
    public float FoodBuffValue { get; set; }    // Buff multiplier (e.g. 0.10 = 10%)
    public bool HasActiveFoodBuff => FoodBuffType > 0 && FoodBuffCombats > 0;

    // 1.2.1: Iron Rations raises MaxHP only while a fight is running. The combat engine opens and
    // closes the fight (BeginIronRationsFight, EndIronRationsFight); RecalculateStats adds the bonus
    // while the fight is open, so a recalc in the middle of a fight keeps it. Fields, never saved.
    private bool _ironRationsFightOpen;
    private long _ironRationsApplied;
    /// <summary>1.2.1: true between BeginIronRationsFight and EndIronRationsFight. Not saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IronRationsFightOpen => _ironRationsFightOpen;

    /// <summary>1.2.1: the Iron Rations max HP bonus for the given max HP, or 0 when the food buff is not an active Iron Rations.</summary>
    private long IronRationsBonusFor(long maxHP)
        => FoodBuffType == 3 && FoodBuffCombats > 0 ? (long)(maxHP * FoodBuffValue) : 0;

    /// <summary>
    /// 1.2.1: a fight starts. With an active Iron Rations buff, MaxHP and HP rise by the bonus
    /// (a share of the current MaxHP, as before). Other stats are left alone.
    /// </summary>
    public void BeginIronRationsFight()
    {
        if (_ironRationsFightOpen) EndIronRationsFight();
        _ironRationsFightOpen = true;
        long bonus = IronRationsBonusFor(MaxHP);
        _ironRationsApplied = bonus;
        if (bonus <= 0) return;
        MaxHP += bonus;
        HP += bonus;
    }

    /// <summary>
    /// 1.2.1: a fight ends. Removes exactly the bonus the last grant or recalc put into MaxHP and
    /// clamps HP to the new MaxHP. Safe to call more than once and when no fight is open.
    /// </summary>
    public void EndIronRationsFight()
    {
        if (!_ironRationsFightOpen) return;
        _ironRationsFightOpen = false;
        long bonus = _ironRationsApplied;
        _ironRationsApplied = 0;
        if (bonus <= 0) return;
        MaxHP = Math.Max(1, MaxHP - bonus);
        if (HP > MaxHP) HP = MaxHP;
    }

    // Dark Alley Overhaul (v0.41.0)
    public int GroggoShadowBlessingDex { get; set; } = 0;      // Active Groggo DEX buff (removed on rest)
    // 1.2.0: temporary stat buffs (Inn ale, the evil alignment event, the settlement lockpick and smoke
    // bomb). Applied inside RecalculateStats, ended by OnRest or by the combat countdown. Empty for NPCs.
    public List<TimedStatBuff> TimedStatBuffs { get; set; } = new();
    // 1.2.0: the one-time login restore of artifact stats has run (or was never needed). True for every
    // character made on this version; only an older save, which lacks the field, loads it as false.
    public bool ArtifactStatsApplied { get; set; } = true;
    // 1.2.0: the one-time login backfill of the NG+ cycle stat bonus has run (or was never needed); as above.
    public bool CycleStatBonusApplied { get; set; } = true;
    // 1.3.7: the one-time Voidreaver Constitution top-up has run (or was never needed); as above, a player or an NPC.
    public bool VoidreaverConstitutionApplied { get; set; } = true;
    public int SteroidShopPurchases { get; set; } = 0;          // Lifetime steroid purchases (cap 3)
    public int AlchemistINTBoosts { get; set; } = 0;            // Lifetime alchemist INT boosts (cap 3)
    public int GamblingRoundsToday { get; set; } = 0;           // Daily gambling counter (max 10)
    public int PitFightsToday { get; set; } = 0;                // Daily pit fight counter (max 3)
    public int DesecrationsToday { get; set; } = 0;             // Daily desecration counter (max 2)
    public int ConfessionsToday { get; set; } = 0;              // v0.57.0: Daily confession counter (max 2, matches desecration cadence)
    public int MurdersToday { get; set; } = 0;                  // v0.57.6: Daily non-bounty NPC-murder counter (cap: GameConfig.MaxMurdersPerDay)
    public int ReforgesToday { get; set; } = 0;                 // v1.1.7: daily reforge counter (cap: GameConfig.MaxReforgesPerDay)
    public int SparesToday { get; set; } = 0;                   // v0.64.1: Daily PvP-spare counter; alignment reward only for first MaxAlignedSparesPerDay spares
    public int TeamWarsToday { get; set; } = 0;                 // v0.57.17: Team Corner team-war daily counter (cap: GameConfig.MaxTeamWarsPerDay). Plugs the "find a beatable team, spam wars for free 2x wager gold" exploit reported by a Lv.100 Barbarian.
    public int DrinkingGamesToday { get; set; } = 0;            // v0.57.17: Inn drinking-game daily counter (cap: GameConfig.MaxDrinkingGamesPerDay). Player report: high STR/CON = consistent wins for level*700 XP per ~30s, no limit, free leveling.
    public int LoveStreetVisitsToday { get; set; } = 0;         // v0.60.10: Love Street paid-encounter daily counter (cap: GameConfig.MaxLoveStreetVisitsPerDay). Counts both Courtesan and Gigolo visits.
    public int IntimateEncountersToday { get; set; } = 0;       // v0.61.x: bedroom / spouse / lover intimate-scene daily counter (cap: GameConfig.MaxIntimateEncountersPerDay). LoveStreet has its own separate counter.
    public int GauntletRunsToday { get; set; } = 0;             // v0.60.11 hotfix: Anchor Road Gauntlet daily counter (cap: GameConfig.MaxGauntletRunsPerDay).
    public bool MarshToadAntidoteClaimedToday { get; set; } = false; // v0.61.1 Beast Taming: Marsh Toad daily free antidote claimed.
    public int TributeDemandsToday { get; set; } = 0;            // v0.62.x "Light and Dark" Phase 3 (Dread reward loop): Demand Tribute daily counter (cap: GameConfig.MaxTributeDemandsPerDay).
    public bool FreeBlessingClaimedToday { get; set; } = false;  // v0.62.x "Light and Dark" Phase 3 (Renown reward loop): one free Temple blessing per day at Paragon+ Renown.
    // v0.62.x "Light and Dark" Phase 4 (Mercenary/Sellsword job board): the four fields below
    // implement the freelance-merc career track. MercContractsCompleted is the LIFETIME counter
    // that drives the rank ladder (never decays, survives NG+); the others are daily-cap state.
    public int MercContractsCompleted { get; set; } = 0;         // Lifetime contracts completed across all factions. Never decays. Drives merc rank tier.
    public int MercContractsClaimedToday { get; set; } = 0;      // Daily cap counter (cap: GameConfig.MaxMercContractsPerDay).
    public DateTime LastMercBoardRefreshUtc { get; set; } = DateTime.MinValue; // Per-player board refresh timestamp; default forces a refresh on first visit.
    public Dictionary<int, int> DailyMercStandingGain { get; set; } = new();   // Key = (int)Faction, value = standing gained today via merc contracts. Reset daily. Caps per-faction climb via merc work.
    // v0.62.x "Light and Dark" Phase 5 (Dark Alley depth -- rotating Black Market stock).
    // Stock list is computed live from BlackMarketStockSeed each visit (deterministic per seed), so we
    // only need to persist the seed and the last-refresh timestamp. Default seed 0 + Min timestamp force
    // a refresh on first visit. Mirrors the LastMercBoardRefreshUtc daily-refresh pattern from Phase 4.
    public int BlackMarketStockSeed { get; set; } = 0;
    public DateTime LastBlackMarketRefreshUtc { get; set; } = DateTime.MinValue;
    // Transient per-session stock cache for the rotating gear slots. NOT copied into PlayerData
    // (the save system uses an explicit-copy DTO pattern, so anything not enumerated in SaveSystem
    // doesn't persist). This is regenerated on first visit each session OR on day-change refresh.
    // Storing it on Character (not as a static) keeps it per-player in online mode.
    public List<Item>? CachedBlackMarketStock { get; set; } = null;
    // v0.62.x "Light and Dark" Phase 6 (Light activity hub -- "The Sanctum").
    // Three charity verbs daily-capped. Each verb has its own counter so capping one doesn't
    // block the others. LifetimeCharityGoldDonated is a cosmetic milestone counter (parallel to
    // ChurchDonations) for future achievement hooks; not consulted by gameplay in Tier 1.
    public int AlmsGivenToday { get; set; } = 0;             // 0..GameConfig.MaxAlmsPerDay
    public int OrphanageGiftsToday { get; set; } = 0;        // 0..GameConfig.MaxOrphanageGiftsPerDay
    public int HospiceTithesToday { get; set; } = 0;         // 0..GameConfig.MaxHospiceTithesPerDay
    public long LifetimeCharityGoldDonated { get; set; } = 0; // running total across all 3 verbs; pure cosmetic / achievement hook

    // v0.61.2 Last-Stand cap: prevents monster / boss / environmental damage from
    // one-shotting a player who started the round above 50% MaxHP. Transient
    // (per-round combat state, not serialized).
    [System.Text.Json.Serialization.JsonIgnore] public long RoundStartHP { get; set; } = 0;
    [System.Text.Json.Serialization.JsonIgnore] public bool LastStandFiredThisRound { get; set; } = false;
    // 1.3.6: Last Stand fires once per fight (reset at the fight's start with DeathsDoorUsedThisCombat)
    [System.Text.Json.Serialization.JsonIgnore] public bool LastStandUsedThisCombat { get; set; } = false;

    // v0.65.6 "Death's Door": once per combat, a burst that would kill the player
    // from above 25% round-start HP leaves them at 1 HP instead. Closes the
    // 25-50% round-start window the Last-Stand cap leaves open -- telemetry showed
    // real deaths were one-round 100%+ MaxHP bursts landing after attrition had
    // pulled the player below the Last-Stand threshold. Transient combat state.
    [System.Text.Json.Serialization.JsonIgnore] public bool DeathsDoorUsedThisCombat { get; set; } = false;
    [System.Text.Json.Serialization.JsonIgnore] public bool DeathsDoorFiredThisRound { get; set; } = false;

    // v0.65.6 renewable resurrections: +1 life granted at each 10th level in
    // online permadeath mode (see RaiseLevel). Pending-announce counter lets the
    // location loop render the grant message regardless of which code path
    // performed the level-up (auto-level, Level Master, grouped combat). Transient.
    [System.Text.Json.Serialization.JsonIgnore] public int PendingResurrectionGrants { get; set; } = 0;

    // v0.65.8 (R3): a failed flee no longer gives the enemies a full free round.
    // Set when the player's retreat attempt fails; monster damage against the
    // player is halved for the remainder of that round (the player is guarded,
    // backing away). Cleared at the top of the next round. Transient combat state.
    [System.Text.Json.Serialization.JsonIgnore] public bool FleeGraceThisRound { get; set; } = false;

    /// <summary>
    /// v0.61.2 Last-Stand cap. Call at the top of each combat round before any
    /// damage can land on the player. Captures the HP value the round-start
    /// check uses, and resets the per-round "did we save them" flag.
    /// </summary>
    public void CaptureRoundStartHP()
    {
        RoundStartHP = HP;
        LastStandFiredThisRound = false;
        DeathsDoorFiredThisRound = false;
        FleeGraceThisRound = false;
    }

    /// <summary>
    /// v0.61.2 Last-Stand cap. Called at the end of a combat round AFTER all
    /// monster damage has landed and BEFORE the death check runs. If the
    /// player died this round but started above 50% MaxHP, rescue them by
    /// setting HP to 1 and flagging LastStandFiredThisRound so the combat
    /// loop can render the flavor line. 1.3.6: the round loop calls this where
    /// it finds the player dead, and the fight goes on with the player at 1 HP
    /// (Last Stand once per fight, LastStandUsedThisCombat; a later killing blow
    /// goes to Death's Door if it qualifies, otherwise to death). A call from
    /// HandlePlayerDeath after the loop still rewrites the outcome to Victory or
    /// PlayerEscaped. End-of-round check (rather than per-
    /// damage clamp) lets us cover all damage sources -- basic attacks,
    /// ability damage, multi-monster pile-on, DoT ticks, boss specials -- in
    /// one place without touching every damage application site.
    ///
    /// Bypassed for:
    ///   * Nightmare difficulty (player opted into the harshest experience)
    ///   * PvP combat (pass isPvP=true; players agreed to PvP rules)
    ///   * Players who started the round already at or below 50% HP (made the
    ///     calculated risk to engage wounded; the rule respects that decision)
    ///
    /// Returns true if the rescue fired this call.
    /// </summary>
    public bool LastStandCheckAndApply(bool isPvP = false)
    {
        if (isPvP) return false;
        if (DifficultySystem.IsPermadeath()) return false;
        if (HP > 0) return false;                 // Not dead; nothing to rescue.

        if (RoundStartHP > MaxHP / 2 && !LastStandUsedThisCombat)
        {
            // Last Stand: started the round healthy; no single round may kill. 1.3.6: once per fight.
            HP = 1;
            LastStandUsedThisCombat = true;
            LastStandFiredThisRound = true;
            return true;
        }

        // v0.65.6 "Death's Door": once per combat, a killing burst against a
        // player who started the round above 25% MaxHP leaves them at 1 HP;
        // 1.3.6: the fight then goes on, as after Last Stand. A later fight can burst-kill for real if the
        // guarantee was already spent. Skipped in exhibition combat (Gauntlet /
        // Tournament of Honor / pit fights) and arrest combat -- exhibition
        // waves are each a fresh combat, so an unguarded Death's Door would
        // reset every wave and bypass the v0.60.11 death-roll / drag-out
        // stakes entirely (combat-reviewer F1). Those surfaces never consume a
        // resurrection anyway. Attrition difficulty is unchanged -- this only
        // removes the no-counterplay one-round deletions.
        if (RoundStartHP > MaxHP / 4 && !DeathsDoorUsedThisCombat
            && !IsExhibitionCombat && !IsArrestCombat)
        {
            HP = 1;
            DeathsDoorUsedThisCombat = true;
            DeathsDoorFiredThisRound = true;
            return true;
        }

        return false; // Started the round at or below 25%; the risk was taken.
    }

    // v0.61.0 Druid's Shrines. One shrine attunement at a time, 24h timer enforces
    // the daily cap. ShrineFavor tracks per-shrine visit count for milestone rewards.
    public string AttunedShrineId { get; set; } = "";
    public DateTime AttunedShrineExpiresUtc { get; set; } = DateTime.MinValue;
    // v0.61.3 (player report, Lv.8 Elf Sage, single-player): "In single player
    // buff from Wilderness pilgrimage lasts for real time 24 hours, not in
    // game time. Is that intentional?" No. Single-player game-time advances
    // through sleep / [Z] Wait / dungeon descent, NOT through wall-clock,
    // so a real-time 24h expiry was inconsistent with how every other timed
    // system in single-player works. Online keeps real-time (server runs 24/7
    // regardless of player presence, real-time is the natural reference).
    // For single-player, this field tracks the in-game day on which the buff
    // expires; the buff is active while `StoryProgressionSystem.CurrentGameDay
    // <= AttunedShrineExpiresGameDay`. Default 0 means no expiration set.
    public int AttunedShrineExpiresGameDay { get; set; } = 0;
    public Dictionary<string, int> ShrineFavor { get; set; } = new();

    // v0.62.0 Dungeon Discoveries: ids of one-time discoveries this character has already found,
    // so a memorable set-piece (a vault, a vision, a permanent boon) does not re-trigger. Minor
    // (repeatable) discoveries are not tracked here. Round-tripped via PlayerData.
    public HashSet<string> DiscoveredFeatureIds { get; set; } = new();

    // v0.63.0 slice 2 (relationship completion): NPC IDs of adult children who have
    // already had their "first encounter" recognition moment fired. The recognition
    // cinematic at BaseLocation.InteractWithNPC opens once per adult child per cycle
    // and never replays. NG+ wipes (mirrors how DiscoveredFeatureIds reset). Round-trip
    // via PlayerData. Bounded by GameConfig.MaxPlayerChildren (~5 entries).
    public HashSet<string> RecognizedChildren { get; set; } = new();

    // v0.63.0 slice 3: Lifetime gold the player has donated to charity at the Sanctum.
    // Slice 3 Inheritance flag carried separately -- see PermadeathInheritanceClaimed.
    // When the player permadies and has at least one living adult child, the eldest
    // adult child receives 50% of the player's current gold + a token of the player's
    // legacy. To prevent a permadied character from "double-inheriting" if the death
    // cinematic re-fires on a malformed save, the flag locks once set.
    public bool PermadeathInheritanceClaimed { get; set; } = false;

    // v0.63.0 slice 3 D5: lifetime counter of "completed family arcs". An arc
    // completes when one of the player's adult children reaches Lv.20 (a
    // milestone implying they survived long enough in the world sim to become
    // a real established person). Lifetime counter -- survives NG+ like
    // MercContractsCompleted and LifetimeCharityGoldDonated. Each arc grants
    // a small starting-CHA bonus on the player's NEXT character creation,
    // capped at +5 arcs = +25 starting Charisma. The previous-life adult-child
    // names that already counted are stored in CompletedArcChildNames so the
    // counter is idempotent: spotting the same adult child at Lv.20 twice
    // (eg via reload) doesn't double-count them.
    public int CompletedFamilyArcs { get; set; } = 0;
    public HashSet<string> CompletedArcChildNames { get; set; } = new();

    // v0.64.0 Brain v2 Slice 1: per-NPC flag selecting which AI drives this NPC's
    // per-tick decisions in WorldSimulator.SimulateStep. When false (default), the
    // legacy weighted-Markov picker in ProcessNPCActivities runs. When true, the
    // NPCBrain.DecideNextAction goal-driven path drives, falling back to the picker
    // only when Brain returns Continue or Idle. Players ignore this field entirely
    // (only consulted on NPC instances). New immigrants and child graduations default
    // to true; existing live NPCs default to false so the cohorts are A/B comparable
    // via the npc_decision_log.is_ai_driven column.
    public bool IsAIDriven { get; set; } = false;

    public bool HasActiveShrineAttunement
    {
        get
        {
            if (string.IsNullOrEmpty(AttunedShrineId)) return false;
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                return AttunedShrineExpiresUtc > DateTime.UtcNow;
            // Single-player: use game-day counter. Buff stays active until
            // the player sleeps / [Z] Waits past the expiration day.
            var story = UsurperRemake.Systems.StoryProgressionSystem.Instance;
            int currentDay = story?.CurrentGameDay ?? 1;
            return AttunedShrineExpiresGameDay > 0 && currentDay <= AttunedShrineExpiresGameDay;
        }
    }
    /// <summary>True if the player is attuned to a specific shrine and the attunement hasn't expired.</summary>
    public bool IsAttunedTo(string shrineId) =>
        HasActiveShrineAttunement && string.Equals(AttunedShrineId, shrineId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// v0.61.3: human-readable "X remaining" label for the shrine attunement,
    /// using the right time unit per game mode. Online: real-time hours
    /// (e.g. "12.5h"). Single-player: game-day count (e.g. "2 days", "1 day",
    /// or "today" if the buff expires this same in-game day).
    /// </summary>
    public string GetShrineTimeRemainingLabel()
    {
        if (!HasActiveShrineAttunement) return "";
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            double hoursLeft = (AttunedShrineExpiresUtc - DateTime.UtcNow).TotalHours;
            return UsurperRemake.Systems.Loc.Get("shrine.time_hours", $"{hoursLeft:F1}");
        }
        int currentDay = UsurperRemake.Systems.StoryProgressionSystem.Instance?.CurrentGameDay ?? 1;
        int daysLeft = AttunedShrineExpiresGameDay - currentDay;
        if (daysLeft <= 0) return UsurperRemake.Systems.Loc.Get("shrine.time_today");
        if (daysLeft == 1) return UsurperRemake.Systems.Loc.Get("shrine.time_one_day");
        return UsurperRemake.Systems.Loc.Get("shrine.time_n_days", daysLeft);
    }

    /// <summary>
    /// v0.61.0 Druid's Shrines: returns the player's effective Charisma including the
    /// Veloura attunement bonus. Use this in romance / dialogue / intimacy / merchant
    /// reputation reads instead of raw Charisma so the buff actually flows through.
    /// Base Charisma stat (used in stat displays and equipment recalculations) is
    /// untouched.
    /// </summary>
    public long GetEffectiveCharisma() =>
        IsAttunedTo("veloura") ? Charisma + GameConfig.ShrineVeloraCharismaBonus : Charisma;

    // v0.61.0 Beast Taming. Permanent pet roster (cap BeastData.MaxRosterSize) and
    // currently-active pet (single slot). Combat pets occupy the 5th party slot;
    // passive pets ride along quietly and apply their bonus globally.
    public List<UsurperRemake.Data.Pet> PetRoster { get; set; } = new();
    public string ActivePetId { get; set; } = "";
    /// <summary>Returns the currently-active pet, or null if none / not found.</summary>
    public UsurperRemake.Data.Pet? GetActivePet()
    {
        if (string.IsNullOrEmpty(ActivePetId)) return null;
        return PetRoster.FirstOrDefault(p => string.Equals(p.Id, ActivePetId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>True if the player's currently-active pet is the named beast id.</summary>
    public bool HasActivePet(string beastId) =>
        !string.IsNullOrEmpty(ActivePetId) && string.Equals(ActivePetId, beastId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// v0.61.1 Beast Taming: Marsh Toad active pet = 25% chance to fully resist
    /// an incoming poison application. Returns true if the resist fired -- caller
    /// should skip the poison application in that case.
    /// </summary>
    public bool TryResistPoison(Random? rolls = null)
    {
        if (!HasActivePet("marsh_toad")) return false;
        return (rolls ?? Random.Shared).Next(100) < 25;
    }
    public DateTime LastPartnerBondingUtc { get; set; } = DateTime.MinValue;  // v0.57.7: Wall-clock gate on Home "quality time with partner" rewards (XP/HP/Mana). Shared across dinner/walk/cuddle — one bonding event per 20 real hours. Rage reported "romantic dinner is infinite XP" — was looping Level*50 with no cooldown.
    public List<DyingMessageSaveData> DyingMessages { get; set; } = new();   // 1.3.10: dying wish messages the player promised to deliver (NPCPetitionSystem)
    public DateTime LastRiteOfReturnUtc { get; set; } = DateTime.MinValue;   // v0.65.6: Wall-clock gate on the Temple's Rite of Return (gold-priced resurrection refill, online permadeath mode). One rite per GameConfig.RiteOfReturnCooldownHours real hours. Wall-clock beats day-counter in MUD mode (v0.57.6 lesson).
    public long LoanAmount { get; set; } = 0;                   // Active loan balance (principal + interest)
    public int LoanDaysRemaining { get; set; } = 0;             // Days until enforcer attack
    public long LoanInterestAccrued { get; set; } = 0;          // Total interest accrued
    public int DarkAlleyReputation { get; set; } = 0;           // Underground reputation (0-1000)
    public Dictionary<int, int> DrugTolerance { get; set; } = new(); // DrugType(int) -> tolerance level
    public bool SafeHouseResting { get; set; } = false;        // Shadows members resting here are hidden from PvP

    // Daily Login Streak (v0.52.0)
    public int LoginStreak { get; set; } = 0;                  // Current consecutive login days
    public int LongestLoginStreak { get; set; } = 0;           // All-time best streak
    public string LastLoginDate { get; set; } = "";            // ISO date string of last login (yyyy-MM-dd)

    // Blood Moon Event (v0.52.0)
    public int BloodMoonDay { get; set; } = 0;                 // Current game day counter for blood moon cycle
    public bool IsBloodMoon { get; set; } = false;             // Whether blood moon is currently active

    // Weekly Power Rankings (v0.52.0)
    public int WeeklyRank { get; set; } = 0;                   // Current week's rank (0 = unranked)
    public int PreviousWeeklyRank { get; set; } = 0;           // Last week's rank
    public string RivalName { get; set; } = "";                // Auto-assigned rival display name
    public int RivalLevel { get; set; } = 0;                   // Rival's level at last check

    // Weapon configuration detection
    public bool IsDualWielding =>
        EquippedItems.TryGetValue(EquipmentSlot.MainHand, out var mainId) && mainId > 0 &&
        EquippedItems.TryGetValue(EquipmentSlot.OffHand, out var offId) && offId > 0 &&
        EquipmentDatabase.GetById(mainId)?.Handedness == WeaponHandedness.OneHanded &&
        EquipmentDatabase.GetById(offId)?.Handedness == WeaponHandedness.OneHanded &&
        !HasShieldEquipped; // Shield + weapon is sword-and-board, not dual wielding

    // True when the off-hand holds a shield. Defense-in-depth detection (issue #86 pattern):
    // a shield is recognized by its WeaponType, OR by carrying shield stats (ShieldBonus /
    // BlockChance), OR by its name looking like a shield. This guards against a shield/buckler
    // whose WeaponType got mangled into a one-handed weapon (e.g. a looted buckler routed through
    // the weapon path, or a pre-fix save), which would otherwise let IsDualWielding fire off-hand
    // strikes with the shield. Player report: "I have a buckler but I do off-hand strikes."
    public bool HasShieldEquipped
    {
        get
        {
            if (!EquippedItems.TryGetValue(EquipmentSlot.OffHand, out var offId) || offId <= 0)
                return false;
            var off = EquipmentDatabase.GetById(offId);
            if (off == null) return false;
            return off.WeaponType == WeaponType.Shield
                || off.WeaponType == WeaponType.Buckler
                || off.WeaponType == WeaponType.TowerShield
                || off.ShieldBonus > 0
                || off.BlockChance > 0
                || ShopItemGenerator.LooksLikeShieldByName(off.Name);
        }
    }

    public bool IsTwoHanding =>
        EquippedItems.TryGetValue(EquipmentSlot.MainHand, out var mainId) && mainId > 0 &&
        (EquipmentDatabase.GetById(mainId)?.Handedness == WeaponHandedness.TwoHanded
         || EquipmentDatabase.GetById(mainId)?.WeaponType == WeaponType.Bow
         || EquipmentDatabase.GetById(mainId)?.WeaponType == WeaponType.Staff
         || EquipmentDatabase.GetById(mainId)?.WeaponType == WeaponType.Maul
         || EquipmentDatabase.GetById(mainId)?.WeaponType == WeaponType.Polearm);

    /// <summary>
    /// Get the equipment in a specific slot
    /// </summary>
    public Equipment? GetEquipment(EquipmentSlot slot)
    {
        if (EquippedItems.TryGetValue(slot, out var id) && id > 0)
            return EquipmentDatabase.GetById(id);
        return null;
    }

    // 1.2.8: dual-wield per hand. WeapPow sums every equipped item, so a dual-wielder used to swing
    // both weapons on every swing. Each swing now reads its own hand's weapon; abilities read the
    // main hand plus half the off hand. Everything that is not a hand item (base, bonus, sets,
    // artifacts, other gear) is shared by both hands. Not dual-wielding, every helper is WeapPow.

    /// <summary>1.2.8: the WeaponPower of the item in that hand (0 when empty, never below 0).</summary>
    public long HandWeapPow(EquipmentSlot slot) => Math.Max(0, (long)(GetEquipment(slot)?.WeaponPower ?? 0));

    /// <summary>1.2.8: the weapon power both hands share when dual-wielding: WeapPow less the two hand items.</summary>
    public long SharedWeapPow =>
        IsDualWielding ? Math.Max(0, WeapPow - HandWeapPow(EquipmentSlot.MainHand) - HandWeapPow(EquipmentSlot.OffHand)) : WeapPow;

    /// <summary>1.2.8: the weapon power one swing reads: the shared power plus that hand's item.</summary>
    public long SwingWeapPow(bool offHand)
    {
        if (!IsDualWielding) return WeapPow;
        long main = HandWeapPow(EquipmentSlot.MainHand), off = HandWeapPow(EquipmentSlot.OffHand);
        long hand = offHand ? off : main;
        // Something that cut WeapPow itself below the two items (a PvP disarm halves it) cuts each
        // hand by the same share, so the cut still bites a dual-wielder.
        if (WeapPow < main + off)
            return main + off > 0 ? Math.Max(0, WeapPow) * hand / (main + off) : 0;
        return SharedWeapPow + hand;
    }

    /// <summary>1.2.8: the weapon power an ability reads: the shared power, the main hand and half the off hand.</summary>
    public long AbilityWeapPow
    {
        get
        {
            if (!IsDualWielding) return WeapPow;
            long main = HandWeapPow(EquipmentSlot.MainHand), off = HandWeapPow(EquipmentSlot.OffHand);
            if (WeapPow < main + off)
                return main + off > 0 ? Math.Max(0, WeapPow) * (main + off / 2) / (main + off) : 0;
            return SharedWeapPow + main + off / 2;
        }
    }

    /// <summary>
    /// Check if an item requires the player to choose which slot to equip it in.
    /// Returns true for one-handed weapons (can go in MainHand or OffHand for dual wielding).
    /// </summary>
    public static bool RequiresSlotSelection(Equipment item)
    {
        if (item == null) return false;
        // Only one-handed weapons can be equipped in either hand
        return item.Handedness == WeaponHandedness.OneHanded;
    }

    /// <summary>
    /// Equip an item to the appropriate slot (auto-determines slot)
    /// If there's an existing item in the slot, it will be moved to inventory
    /// </summary>
    public bool EquipItem(Equipment item, out string message)
    {
        return EquipItem(item, null, out message);
    }

    /// <summary>
    /// Equip an item to a specific slot (or auto-determine if targetSlot is null)
    /// If there's an existing item in the slot, it will be moved to inventory (or off-hand if applicable)
    /// For one-handed weapons, caller should prompt user and pass targetSlot explicitly.
    /// </summary>
    public bool EquipItem(Equipment item, EquipmentSlot? targetSlot, out string message)
    {
        int titanBefore = EquippedTitanResolveCount();
        bool equipped = EquipItemCore(item, targetSlot, out message);
        RecalculateIfTitanChanged(titanBefore);
        return equipped;
    }

    // Removing the old item temporarily lowers the limits. Apply only the limits of
    // the completed outfit, after set bonuses, Constitution and mana are known.
    internal bool EquipAndRecalculate(Equipment item, EquipmentSlot? slot, out string message)
    {
        var (hp, mana) = (HP, Mana);
        if (!EquipItemCore(item, slot, out message)) return false;
        (HP, Mana) = (hp, mana);
        RecalculateStats();
        return true;
    }

    /// <summary>
    /// 1.3.7: Titan's Resolve is applied by RecalculateStats alone, not by the per-item apply and remove, so
    /// an equip or unequip that changes whether any worn item carries it runs the game's own recalculation
    /// at once. The shown max HP is then right without waiting for the next fight start or load.
    /// </summary>
    private void RecalculateIfTitanChanged(int titanBefore)
    {
        if ((titanBefore > 0) != (EquippedTitanResolveCount() > 0)) RecalculateStats();
    }

    // UnequipSlotCore returns null both for an empty slot and a bound item.
    // Refuse a swap before overwriting its ID or moving it to the other hand.
    internal bool IsCursedDestination(EquipmentSlot slot) =>
        GetEquipment(slot)?.IsCursed == true ||
        (slot == EquipmentSlot.OffHand && IsTwoHanding && GetEquipment(EquipmentSlot.MainHand)?.IsCursed == true);

    // Validate before taking the source item, and count the pieces that will actually
    // enter the owner's pack. An item already in that pack frees one space when given.
    internal bool CanEquipWithRoom(Equipment item, EquipmentSlot? targetSlot, int packCount, out string message)
    {
        if (!TryPlanEquip(item, targetSlot, out var slot, out var extra, out var shiftMain, out message))
            return false;

        // A temporarily unresolved ID is still somebody's equipment.
        int UnknownId(EquipmentSlot destination) =>
            EquippedItems.TryGetValue(destination, out var id) && id > 0 && GetEquipment(destination) == null ? id : 0;
        int unknown = UnknownId(slot);
        if (unknown == 0 && extra.HasValue) unknown = UnknownId(extra.Value);
        if (unknown == 0 && shiftMain) unknown = UnknownId(EquipmentSlot.OffHand);
        if (unknown > 0)
        {
            message = Loc.Get("item.unknown_id", unknown);
            return false;
        }

        int needed = PiecesToPack(slot, extra, shiftMain);
        if (needed == 0 || packCount + needed <= GameConfig.MaxInventoryItems) return true;
        message = Loc.Get("equip.swap_space", needed, Math.Max(0, GameConfig.MaxInventoryItems - packCount));
        return false;
    }

    /// <summary>The worn pieces an equip moves to the pack; an ID that does not resolve never gets there and is not counted.</summary>
    private int PiecesToPack(EquipmentSlot slot, EquipmentSlot? extra, bool shiftMain)
    {
        int needed = shiftMain || GetEquipment(slot) == null ? 0 : 1;
        if (extra.HasValue && GetEquipment(extra.Value) != null) needed++;
        return needed;
    }

    /// <summary>1.3.24: whether putting this one-handed weapon on moves the worn one to the empty off hand.</summary>
    internal bool MovesMainToOffHand(Equipment item) =>
        TryPlanEquip(item, EquipmentSlot.MainHand, out _, out _, out var shiftMain, out _) && shiftMain;

    private bool TryPlanEquip(Equipment item, EquipmentSlot? targetSlot, out EquipmentSlot slot,
        out EquipmentSlot? extra, out bool shiftMain, out string message)
    {
        slot = EquipmentSlot.None;
        extra = null;
        shiftMain = false;
        message = "";

        if (item == null)
        {
            message = "No item to equip";
            return false;
        }

        // Check if character can equip this item
        if (!item.CanEquip(this, out string reason))
        {
            message = reason;
            return false;
        }

        // Handle two-handed weapons - must unequip BOTH main hand and off-hand
        if (item.Handedness == WeaponHandedness.TwoHanded)
        {
            // Refuse before moving either item. UnequipSlotCore cannot remove a cursed item.
            if (targetSlot.HasValue && targetSlot != EquipmentSlot.MainHand)
            {
                message = Loc.Get("equip.two_handed_must_mh");
                return false;
            }
            if (GetEquipment(EquipmentSlot.MainHand)?.IsCursed == true ||
                GetEquipment(EquipmentSlot.OffHand)?.IsCursed == true)
            {
                message = Loc.Get("inventory.cannot_remove_cursed");
                return false;
            }

            extra = EquipmentSlot.OffHand;
        }

        if (targetSlot.HasValue)
        {
            // Use the explicitly specified slot
            slot = targetSlot.Value;

            // Validate the target slot is appropriate for this item
            if (item.Handedness == WeaponHandedness.OneHanded)
            {
                // One-handed weapons can go in either hand
                if (slot != EquipmentSlot.MainHand && slot != EquipmentSlot.OffHand)
                {
                    message = Loc.Get("equip.one_handed_only_mh_oh");
                    return false;
                }
            }
            else if (item.Handedness == WeaponHandedness.OffHandOnly)
            {
                if (slot != EquipmentSlot.OffHand)
                {
                    message = Loc.Get("equip.shields_must_oh");
                    return false;
                }
            }
            else if (item.Handedness != WeaponHandedness.TwoHanded)
            {
                // v0.60.0 beta: non-weapon items (Handedness == None) must go in
                // their NATURAL slot. Without this check, a Chain Shirt (Body)
                // could be slammed into MainHand if some upstream path passed
                // the wrong slot. Player report: Vex's MainHand had a Chain
                // Shirt and the auto-equip prompt offered to "replace" it
                // with a Mace at 1800% upgrade.
                //
                // v0.60.3: rings are the multi-slot exception -- a ring's natural
                // Slot is stored as LFinger, but it's perfectly legal to wear it
                // on either finger. Without this carve-out, the loot-prompt's
                // "(R) Right Finger" branch was rejecting every ring with the
                // misleading "This item belongs in the LFinger slot, not RFinger"
                // error. Mirrors the existing weapon multi-slot handling above.
                bool isRingItem = item.Slot == EquipmentSlot.LFinger
                    || item.Slot == EquipmentSlot.RFinger;
                if (isRingItem)
                {
                    if (slot != EquipmentSlot.LFinger && slot != EquipmentSlot.RFinger)
                    {
                        message = Loc.Get("equip.rings_finger_only", GameConfig.GetLocalizedSlotName(slot));
                        return false;
                    }
                }
                else if (slot != item.Slot)
                {
                    message = Loc.Get("equip.item_belongs_in", GameConfig.GetLocalizedSlotName(item.Slot), GameConfig.GetLocalizedSlotName(slot));
                    return false;
                }
            }
        }
        else
        {
            // Auto-determine slot based on item type
            slot = item.Slot;

            // For weapons, determine the correct slot
            if (item.Handedness == WeaponHandedness.OneHanded || item.Handedness == WeaponHandedness.TwoHanded)
                slot = EquipmentSlot.MainHand;
            else if (item.Handedness == WeaponHandedness.OffHandOnly)
                slot = EquipmentSlot.OffHand;

            // Smart ring slot selection: if the chosen slot is occupied, try the other
            // But respect the player's explicit choice when both are empty
            if (slot == EquipmentSlot.LFinger || slot == EquipmentSlot.RFinger)
            {
                var chosenRing = GetEquipment(slot);
                var otherSlot = slot == EquipmentSlot.LFinger ? EquipmentSlot.RFinger : EquipmentSlot.LFinger;
                var otherRing = GetEquipment(otherSlot);

                if (chosenRing == null)
                { } // Chosen slot is empty — use it as-is
                else if (otherRing == null)
                    slot = otherSlot; // Chosen slot full, other is empty — use other
                // else both full — keep original slot (caller should prompt)
            }
        }

        if (IsCursedDestination(slot))
        {
            message = Loc.Get("inventory.cannot_remove_cursed");
            return false;
        }

        if (slot == EquipmentSlot.OffHand && IsTwoHanding)
        {
            // A shield replaces the two-hander. Putting a dagger beside it is illegal.
            if (item.Handedness == WeaponHandedness.OneHanded)
            {
                var twoHandItem = GetEquipment(EquipmentSlot.MainHand);
                string twoHandName = twoHandItem != null ? ItemNames.Display(twoHandItem) : Loc.Get("equip.your_2h_weapon");
                message = Loc.Get("equip.cannot_offhand_with_2h", ItemNames.Display(item), twoHandName);
                return false;
            }
            extra = EquipmentSlot.MainHand;
        }

        shiftMain = slot == EquipmentSlot.MainHand && item.Handedness == WeaponHandedness.OneHanded &&
            GetEquipment(EquipmentSlot.MainHand)?.Handedness == WeaponHandedness.OneHanded &&
            GetEquipment(EquipmentSlot.OffHand) == null;
        return true;
    }

    private bool EquipItemCore(Equipment item, EquipmentSlot? targetSlot, out string message)
    {
        if (!TryPlanEquip(item, targetSlot, out var slot, out var extra, out var shiftMain, out message))
            return false;

        string ReturnToPack(EquipmentSlot from)
        {
            var old = UnequipSlotCore(from);
            if (old == null) return "";
            Inventory.Add(ConvertEquipmentToItem(old));
            return Loc.Get("equip.moved_to_inventory", ItemNames.Display(old)) + " ";
        }

        if (shiftMain)
        {
            var main = GetEquipment(slot)!;
            EquippedItems[EquipmentSlot.OffHand] = main.Id;
            message = Loc.Get("equip.moved_to_offhand", ItemNames.Display(main)) + " ";
        }
        else
        {
            // Return the main hand first, including when putting on a shield over a two-hander.
            if (extra == EquipmentSlot.MainHand) message += ReturnToPack(extra.Value);
            message += ReturnToPack(slot);
            if (extra == EquipmentSlot.OffHand) message += ReturnToPack(extra.Value);

            // Guard against the same equipment ID appearing in multiple slots.
            foreach (var existingSlot in EquippedItems.Keys.ToList())
            {
                if (existingSlot != slot && EquippedItems[existingSlot] == item.Id)
                    EquippedItems.Remove(existingSlot);
            }
        }
        EquippedItems[slot] = item.Id;

        // Apply stats
        item.ApplyToCharacter(this);

        message += Loc.Get("equip.equipped_in_slot", ItemNames.Display(item), GameConfig.GetLocalizedSlotName(slot));
        return true;
    }

    /// <summary>
    /// Convert Equipment to legacy Item for inventory storage
    /// </summary>
    /// <summary>
    /// Public accessor for converting Equipment back to a legacy Item (for backpack storage).
    /// </summary>
    public global::Item ConvertEquipmentToLegacyItem(Equipment equipment) => ConvertEquipmentToItem(equipment);

    private global::Item ConvertEquipmentToItem(Equipment equipment)
    {
        // Determine the item type based on handedness/weapon type first, then slot
        global::ObjType itemType;

        // Check if it's a weapon (has weapon power and is not a shield)
        if (equipment.Handedness == WeaponHandedness.OneHanded ||
            equipment.Handedness == WeaponHandedness.TwoHanded)
        {
            itemType = global::ObjType.Weapon;
        }
        else if (equipment.Handedness == WeaponHandedness.OffHandOnly ||
                 equipment.ShieldBonus > 0)
        {
            itemType = global::ObjType.Shield;
        }
        else
        {
            // Use slot to determine type for non-weapons
            itemType = equipment.Slot switch
            {
                EquipmentSlot.MainHand => global::ObjType.Weapon,
                EquipmentSlot.OffHand => global::ObjType.Shield,
                EquipmentSlot.Body => global::ObjType.Body,
                EquipmentSlot.Head => global::ObjType.Head,
                EquipmentSlot.Arms => global::ObjType.Arms,
                EquipmentSlot.Hands => global::ObjType.Hands,
                EquipmentSlot.Legs => global::ObjType.Legs,
                EquipmentSlot.Feet => global::ObjType.Feet,
                EquipmentSlot.LFinger => global::ObjType.Fingers,
                EquipmentSlot.RFinger => global::ObjType.Fingers,
                EquipmentSlot.Neck or EquipmentSlot.Neck2 => global::ObjType.Neck,
                EquipmentSlot.Face => global::ObjType.Face,
                EquipmentSlot.Waist => global::ObjType.Waist,
                _ => global::ObjType.Abody
            };
        }

        var item = new global::Item
        {
            Name = equipment.Name,
            Type = itemType,
            Attack = equipment.WeaponPower,
            // 1.3.5: a shield's own armour class (an enchant's AC) rides in Armor beside its ShieldBonus.
            Armor = equipment.ArmorClass,
            ShieldBonus = equipment.ShieldBonus,
            BlockChance = equipment.BlockChance,
            Value = equipment.Value,
            Strength = equipment.StrengthBonus,
            Dexterity = equipment.DexterityBonus,
            Wisdom = equipment.WisdomBonus,
            Charisma = equipment.CharismaBonus,
            Agility = equipment.AgilityBonus,
            Stamina = equipment.StaminaBonus,
            HP = equipment.MaxHPBonus,
            Mana = equipment.MaxManaBonus,
            Defence = equipment.DefenceBonus,
            IsCursed = equipment.IsCursed,
            Cursed = equipment.IsCursed,
            MinLevel = equipment.MinLevel,
            Rarity = equipment.Rarity, // issue #112: carry rarity so re-equip doesn't reset reforged quality
            Family = equipment.Family ?? "",
            EnchantBase = equipment.EnchantBase ?? ""   // v1.2.5: the pre-enchant form, for full removal
        };

        // 1.3.7: the loot effect line (Description[0], the line GetFullDescription shows) goes with the item
        var effectLine = equipment.GetEffectLine();
        if (effectLine.Length > 0 && item.Description.Count > 0) item.Description[0] = effectLine;

        // Preserve CON/INT as LootEffects for re-equip
        if (equipment.ConstitutionBonus != 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.Constitution, equipment.ConstitutionBonus));
        if (equipment.IntelligenceBonus != 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.Intelligence, equipment.IntelligenceBonus));

        // Preserve enchantments as LootEffects
        if (equipment.HasFireEnchant)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.FireDamage, 1));
        if (equipment.HasFrostEnchant)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.IceDamage, 1));
        if (equipment.HasLightningEnchant)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.LightningDamage, 1));
        if (equipment.HasPoisonEnchant)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.PoisonDamage, equipment.PoisonDamage));
        if (equipment.HasHolyEnchant)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.HolyDamage, 1));
        if (equipment.HasShadowEnchant)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.ShadowDamage, 1));

        // Preserve proc effects as LootEffects
        if (equipment.LifeSteal > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.LifeSteal, equipment.LifeSteal));
        if (equipment.ManaSteal > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.ManaSteal, equipment.ManaSteal));
        if (equipment.CriticalChanceBonus > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.CriticalStrike, equipment.CriticalChanceBonus));
        if (equipment.CriticalDamageBonus > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.CriticalDamage, equipment.CriticalDamageBonus));
        if (equipment.ArmorPiercing > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.ArmorPiercing, equipment.ArmorPiercing));
        if (equipment.Thorns > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.Thorns, equipment.Thorns));
        if (equipment.HPRegen > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.Regeneration, equipment.HPRegen));
        if (equipment.ManaRegen > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.ManaRegen, equipment.ManaRegen));
        if (equipment.MagicResistance > 0)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.MagicResist, equipment.MagicResistance));

        // Preserve world boss exclusive effects
        if (equipment.HasBossSlayer)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.BossSlayer, 10));
        if (equipment.HasTitanResolve)
            item.LootEffects.Add(((int)LootGenerator.SpecialEffect.TitanResolve, 5));

        item.EnchantMarkers = equipment.ExtractEnchantMarkers();   // v1.1.7: the enchant count survives the bag
        item.ClampStats();   // v1.1.7
        return item;
    }

    /// <summary>
    /// Inverse of <see cref="ConvertEquipmentToItem"/>: build an Equipment from a backpack Item.
    /// SINGLE SOURCE OF TRUTH for every "put an item back on" path (player inventory equip, Home,
    /// Magic Shop enchant view, the shared location equip helper) so the field map + LootEffects
    /// transfer cannot drift between copies. Three separate field-loss bugs landed because this
    /// logic was duplicated: v0.57.7 (enchants dropped on re-equip), #112 (BlockChance / Stamina /
    /// Rarity dropped), and #112 (a shield's block value read from the wrong field). This helper
    /// exists so the next field added to Item is carried everywhere automatically.
    /// Callers determine slot / handedness / weaponType / weightClass for their UI context and pass
    /// them in, then register the result via EquipmentDatabase.RegisterDynamic when an ID is needed.
    /// </summary>
    public static Equipment BuildEquipmentFromItem(global::Item item, EquipmentSlot slot,
        WeaponHandedness handedness, WeaponType weaponType, ArmorWeightClass weightClass = ArmorWeightClass.None)
    {
        bool isShield = item.Type == global::ObjType.Shield;
        var equipment = new Equipment
        {
            Name = item.Name,
            Slot = slot,
            Handedness = handedness,
            WeaponType = weaponType,
            WeightClass = weightClass,
            WeaponPower = item.Attack,
            // A shield's defensive value lives in ShieldBonus. 1.3.5: with a ShieldBonus, item.Armor is the
            // shield's own armour class (an enchant's AC) and is kept. A legacy shield (saved before 0.52.14)
            // has ShieldBonus 0 and its block value in item.Armor, and still reads it as ShieldBonus.
            // Non-shields keep ArmorClass = item.Armor.
            ArmorClass = isShield ? (item.ShieldBonus > 0 ? item.Armor : 0) : item.Armor,
            ShieldBonus = isShield ? (item.ShieldBonus > 0 ? item.ShieldBonus : item.Armor) : 0,
            BlockChance = item.BlockChance,
            DefenceBonus = item.Defence,
            StrengthBonus = item.Strength,
            DexterityBonus = item.Dexterity,
            AgilityBonus = item.Agility,
            StaminaBonus = item.Stamina,
            WisdomBonus = item.Wisdom,
            CharismaBonus = item.Charisma,
            MaxHPBonus = item.HP,
            MaxManaBonus = item.Mana,
            Value = item.Value,
            IsCursed = item.IsCursed,
            IsIdentified = item.IsIdentified,
            MinLevel = item.MinLevel,
            Rarity = item.Rarity,
            Family = item.Family ?? "",
            EnchantBase = item.EnchantBase ?? ""   // v1.2.5: the pre-enchant form, for full removal
        };
        ApplyItemLootEffectsToEquipment(item, equipment);
        equipment.RestoreEnchantMarkers(item.EnchantMarkers);   // v1.1.7
        equipment.ClampStats();   // v1.1.7
        return equipment;
    }

    /// <summary>
    /// Transfer an Item's LootEffects (enchants, procs, bonus stats, world-boss flags) onto an Equipment.
    /// Public so the CombatEngine loot-equip paths share this one switch instead of keeping their own
    /// copies (two of which had drifted to drop the BossSlayer / TitanResolve world-boss flags).
    /// </summary>
    public static void ApplyItemLootEffectsToEquipment(global::Item item, Equipment equipment)
    {
        // 1.3.7: the item's effect line (Description[0]) rides on the equipment, so converting back keeps it
        if (item.Description != null && item.Description.Count > 0 && !string.IsNullOrEmpty(item.Description[0]))
            equipment.SetEffectLine(item.Description[0]);
        if (item.LootEffects == null) return;
        foreach (var (effectType, value) in item.LootEffects)
        {
            switch ((LootGenerator.SpecialEffect)effectType)
            {
                case LootGenerator.SpecialEffect.FireDamage: equipment.HasFireEnchant = true; break;
                case LootGenerator.SpecialEffect.IceDamage: equipment.HasFrostEnchant = true; break;
                case LootGenerator.SpecialEffect.LightningDamage: equipment.HasLightningEnchant = true; break;
                case LootGenerator.SpecialEffect.PoisonDamage:
                    equipment.HasPoisonEnchant = true;
                    equipment.PoisonDamage = Math.Max(equipment.PoisonDamage, value);
                    break;
                case LootGenerator.SpecialEffect.HolyDamage: equipment.HasHolyEnchant = true; break;
                case LootGenerator.SpecialEffect.ShadowDamage: equipment.HasShadowEnchant = true; break;
                // 1.3.5: read back exactly as written (the item shows this number, and ConvertEquipmentToItem
                // writes the worn value here), so a 3 stays 3 and a 20 stays 20 through any number of bag trips.
                case LootGenerator.SpecialEffect.LifeSteal: equipment.LifeSteal = Math.Max(equipment.LifeSteal, value); break;
                case LootGenerator.SpecialEffect.ManaSteal: equipment.ManaSteal = Math.Max(equipment.ManaSteal, value); break;
                case LootGenerator.SpecialEffect.CriticalStrike: equipment.CriticalChanceBonus = Math.Max(equipment.CriticalChanceBonus, value); break;
                case LootGenerator.SpecialEffect.CriticalDamage: equipment.CriticalDamageBonus = Math.Max(equipment.CriticalDamageBonus, value); break;
                case LootGenerator.SpecialEffect.ArmorPiercing: equipment.ArmorPiercing = Math.Max(equipment.ArmorPiercing, value); break;
                case LootGenerator.SpecialEffect.Thorns: equipment.Thorns = Math.Max(equipment.Thorns, value); break;
                case LootGenerator.SpecialEffect.Regeneration: equipment.HPRegen = Math.Max(equipment.HPRegen, value); break;
                case LootGenerator.SpecialEffect.ManaRegen: equipment.ManaRegen = Math.Max(equipment.ManaRegen, value); break;
                case LootGenerator.SpecialEffect.MagicResist: equipment.MagicResistance = Math.Max(equipment.MagicResistance, value); break;
                case LootGenerator.SpecialEffect.Constitution: equipment.ConstitutionBonus += value; break;
                case LootGenerator.SpecialEffect.Intelligence: equipment.IntelligenceBonus += value; break;
                // 1.3.5: the loot generator leaves Max HP and Max Mana to this switch; the item shows "+X".
                // ConvertEquipmentToItem then carries them in Item.HP and Item.Mana, not as an effect.
                case LootGenerator.SpecialEffect.MaxHP: equipment.MaxHPBonus += value; break;
                case LootGenerator.SpecialEffect.MaxMana: equipment.MaxManaBonus += value; break;
                case LootGenerator.SpecialEffect.AllStats:
                    // 1.3.5: the loot generator puts Strength, Dexterity, Agility, Wisdom and Charisma on the
                    // item itself; only Constitution and Intelligence come from the effect, so Charisma counts once.
                    equipment.ConstitutionBonus += value;
                    equipment.IntelligenceBonus += value;
                    break;
                case LootGenerator.SpecialEffect.BossSlayer: equipment.HasBossSlayer = true; break;
                case LootGenerator.SpecialEffect.TitanResolve: equipment.HasTitanResolve = true; break;
            }
        }
    }

    /// <summary>
    /// issue #112: the equipped item in a slot as this character's own copy. A weapon bought at the
    /// shop and equipped at the counter carries the shop's shared template ID; anything that
    /// rewrites its stats (the reforge) would rewrite the template for every player in the process
    /// and be lost on restart, because template IDs are never saved as dynamic equipment. This
    /// clones the template into a dynamic copy and re-points the slot, once. Loot already has its
    /// own copy and is returned as is.
    /// </summary>
    public Equipment? EnsureOwnEquipmentCopy(EquipmentSlot slot)
    {
        if (!EquippedItems.TryGetValue(slot, out var id) || id <= 0) return null;
        var current = EquipmentDatabase.GetById(id);
        if (current == null) return null;
        if (EquipmentDatabase.IsDynamic(id)) return current;
        var copy = current.Clone();
        EquipmentDatabase.RegisterDynamic(copy);
        EquippedItems[slot] = copy.Id;
        return copy;
    }

    /// <summary>
    /// Unequip item from a specific slot
    /// </summary>
    public Equipment? UnequipSlot(EquipmentSlot slot)
    {
        int titanBefore = EquippedTitanResolveCount();
        var removed = UnequipSlotCore(slot);
        RecalculateIfTitanChanged(titanBefore);
        return removed;
    }

    private Equipment? UnequipSlotCore(EquipmentSlot slot)
    {
        if (!EquippedItems.TryGetValue(slot, out var id) || id == 0)
            return null;

        var item = EquipmentDatabase.GetById(id);
        if (item != null)
        {
            // Check if cursed
            if (item.IsCursed)
                return null; // Can't unequip cursed items

            // Remove stats
            item.RemoveFromCharacter(this);
        }

        EquippedItems.Remove(slot);
        return item;
    }

    /// <summary>
    /// 1.3.1: the grief Wisdom that applies to this character. Only a player has griefs: an NPC gets none.
    /// The session's own player reads its own GriefSystem and stamps the number; any other character
    /// (a grouped follower in the leader's session) keeps its stamp; an unstamped one (a companion, an
    /// echo, a PvP or group snapshot) gets none.
    /// </summary>
    private int GriefWisdomNow(Character wearer)
    {
        if (this is NPC) return 0;
        if (ReferenceEquals(wearer, GameEngine.Instance?.CurrentPlayer))
            GriefWisdom = UsurperRemake.Systems.GriefSystem.Instance.CompletedGriefWisdom;
        return Math.Max(0, GriefWisdom);
    }

    /// <summary>
    /// Recalculate all stats from base values plus equipment bonuses
    /// Now applies stat-based bonuses from the StatEffectsSystem
    /// </summary>
    public void RecalculateStats()
    {
        // Guard: detect and fix equipment corruption (same ID in multiple slots)
        var worn = new List<Equipment>(EquippedItems.Count);
        var seenIds = new HashSet<int>();
        foreach (var slot in EquippedItems.Keys.ToList())
        {
            int id = EquippedItems[slot];
            if (id <= 0) continue;
            if (!seenIds.Add(id))
            {
                EquippedItems.Remove(slot);
                DebugLogger.Instance?.LogWarning("EQUIP", $"Removed duplicate equipment ID {id} from slot {slot} on {DisplayName}");
            }
            else if (EquipmentDatabase.GetById(id) is { } piece) worn.Add(piece);
        }

        CalculateOutfitStats(this, worn, GearSetRegistry.CountPieces(worn));
    }

    internal sealed record OutfitPreview(long MaxHP, long MaxMana, long Armor, long Constitution,
        int Titans, IReadOnlyList<(GearSet Set, int Count)> Sets);

    internal OutfitPreview? PreviewEquip(Equipment item, EquipmentSlot target)
    {
        if (!TryPlanEquip(item, target, out var slot, out var extra, out var shiftMain, out _))
            return null;

        // A first one-hander can move to the other hand and keep its bonuses.
        // A two-hander, or a shield replacing one, can displace a second piece.
        var worn = new List<Equipment>(EquippedItems.Count + 1);
        var seen = new HashSet<int>();
        foreach (var (at, id) in EquippedItems)
        {
            if ((!shiftMain && at == slot) || at == extra || id <= 0 || id == item.Id || !seen.Add(id)) continue;
            if (EquipmentDatabase.GetById(id) is { } piece) worn.Add(piece);
        }
        worn.Add(item);
        var sets = GearSetRegistry.CountPieces(worn);

        // Only scalar stat fields on the copy are written. The outfit is local
        // and the original identity selects the session's own player bonuses.
        var copy = (Character)MemberwiseClone();
        copy.CalculateOutfitStats(this, worn, sets);
        return new(copy.MaxHP, copy.MaxMana, copy.ArmPow, copy.Constitution, copy._boonTailTitanItems, sets);
    }

    private void CalculateOutfitStats(Character wearer, List<Equipment> worn, List<(GearSet Set, int Count)> sets)
    {
        // Save current HP/Mana before recalculation, ApplyToCharacter() clamps
        // HP/Mana on each call, but MaxHP isn't final until after Constitution bonus,
        // King bonus, etc. are applied. Without this, HP gets incorrectly clamped to
        // BaseMaxHP + equipment bonuses (missing the Constitution HP bonus).
        var savedHP = HP;
        var savedMana = Mana;

        // Start from base values
        Strength = BaseStrength;
        Dexterity = BaseDexterity;
        Constitution = BaseConstitution;
        Intelligence = BaseIntelligence;
        Wisdom = BaseWisdom;
        Charisma = BaseCharisma;
        MaxHP = BaseMaxHP;
        MaxMana = BaseMaxMana;
        Defence = BaseDefence;
        Stamina = BaseStamina;
        Agility = BaseAgility;
        // v0.63.2 Fix B: WeapPow/ArmPow start from BaseWeapPow/BaseArmPow
        // (intrinsic gear power for NPCs who don't equip items) instead of
        // 0. Equipment bonuses from EquippedItems still stack on top via
        // the ApplyToCharacter calls below, so players who wear gear get
        // the full sum.
        WeapPow = BaseWeapPow;
        ArmPow = BaseArmPow;

        foreach (var piece in worn)
            piece.ApplyToCharacter(this);

        // v1.1: gear set bonuses, for every character. NPCs, companions, echoes and PvP
        // snapshots wear the same families and get the same bonuses (maintainer decision,
        // 2026-09-03). Placed before the CON-to-HP line so a set CON bonus flows into MaxHP.
        GearSetRegistry.ApplyTiers(this, sets);

        // 1.2.0: temporary stat buffs, after gear so a buff flows into HP and mana the way gear does.
        // Groggo's Shadow Blessing keeps its own saved field and is added here; a rest clears it.
        if (GroggoShadowBlessingDex > 0) Dexterity += GroggoShadowBlessingDex;
        ApplyTimedStatBuffs();

        // v1.1.12: the awakening's Wisdom, added like gear Wisdom so it flows into mana; never stored
        int awakeningStage = UsurperRemake.Systems.AwakeningBonus.StageOf(wearer);
        Wisdom += UsurperRemake.Systems.AwakeningBonus.WisdomAt(awakeningStage);

        // 1.3.1: the Wisdom of completed companion griefs, added the same way; never stored
        Wisdom += GriefWisdomNow(wearer);

        // 1.3.10: the New Game+ stat unlock (Ocean's Blessing, +15 percent to all stats), the player's only,
        // before the stats feed HP, mana and defence; never stored
        if (IsPlayer)
        {
            if (!IsGroupedPlayer || ReferenceEquals(wearer, GameEngine.InstanceIfAny?.CurrentPlayer))
                StampMetaStatMultiplier();
            ApplyMetaStatMultiplier(_metaStatMultiplier);
        }

        // Apply stat-based bonuses AFTER equipment (stats may have been modified)
        // Constitution bonus to HP
        MaxHP += StatEffectsSystem.GetConstitutionHPBonus(Constitution, Level);

        // Non-mana classes have no mana (handles migration for old Paladin/Bard/Alchemist saves)
        if (!IsManaClass)
        {
            MaxMana = 0;
            savedMana = 0;
        }

        // Intelligence and Wisdom bonus to Mana (for casters)
        if (MaxMana > 0)
        {
            MaxMana += StatEffectsSystem.GetIntelligenceManaBonus(Intelligence, Level);
            MaxMana += StatEffectsSystem.GetWisdomManaBonus(Wisdom);
        }

        // Agility bonus to Defense (evasion component)
        Defence += StatEffectsSystem.GetAgilityDefenseBonus(Agility);

        // Apply child bonuses (family provides stat boosts)
        UsurperRemake.Systems.FamilySystem.Instance?.ApplyChildBonuses(this);

        // Apply Royal Authority HP bonus (+5% max HP while player is king)
        if (King)
        {
            MaxHP = (long)(MaxHP * GameConfig.KingCombatHPBonus);
        }

        // The divine boons (the player-god's configured MaxHP and MaxMana percent), the awakening's
        // max HP and max mana percent (v1.1.12) and Terran's max HP boon (1.2.0), in that order.
        // 1.2.0: the segment's input and output are recorded, so a god boon change can update
        // MaxHP and MaxMana alone (RecalculateBoonShare) without resetting the other stats.
        double awakeningHP = UsurperRemake.Systems.AwakeningBonus.HPAt(awakeningStage);
        double awakeningMana = UsurperRemake.Systems.AwakeningBonus.ManaAt(awakeningStage);
        _boonPreMaxHP = MaxHP;
        _boonPreMaxMana = MaxMana;
        _boonAwakeningHP = awakeningHP;
        _boonAwakeningMana = awakeningMana;
        MaxHP = BoonSegmentMaxHP(_boonPreMaxHP, awakeningHP);
        MaxMana = BoonSegmentMaxMana(_boonPreMaxMana, awakeningMana);
        _boonOutMaxHP = MaxHP;
        _boonOutMaxMana = MaxMana;
        _boonRecorded = true;

        // Apply the flat bonus HP and (1.3.10, P11) the Fountain of Vitality's 10 percent, then (1.3.6) Titan's Resolve.
        // The inputs are recorded so RecalculateBoonShare carries a boon change through the same steps.
        _boonTailBonusMaxHP = BonusMaxHP;
        _boonTailFountain = HasVitalityFountain;
        _boonTailTitanItems = worn.Count(piece => piece.HasTitanResolve);
        MaxHP = AfterBoonSegmentMaxHP(MaxHP, _boonTailBonusMaxHP, _boonTailFountain, _boonTailTitanItems);

        // Apply permanent weapon/armor power bonuses (Infernal Forge, artifacts, etc.)
        if (BonusWeapPow > 0)
        {
            WeapPow += BonusWeapPow;
        }
        if (BonusArmPow > 0)
        {
            ArmPow += BonusArmPow;
        }

        // Floor the pools. Stacked penalties (cursed-gear Constitution drain feeding
        // GetConstitutionHPBonus's (con-10)*3 term on a low-level character) could push
        // MaxHP to zero or below. Negative MaxHP inverts every "HP >= MaxHP" full-health
        // gate (healer refuses to heal) and makes the Last Stand rescue fire every round
        // (RoundStartHP > MaxHP/2 is always true), so combat can never be won or lost.
        MaxHP = Math.Max(1, MaxHP);
        if (MaxMana < 0) MaxMana = 0;

        // 1.2.1: Iron Rations, last so it is a share of the finished MaxHP (the same size the fight
        // start grants), and only while a fight is open
        _ironRationsApplied = _ironRationsFightOpen ? IronRationsBonusFor(MaxHP) : 0;
        MaxHP += _ironRationsApplied;

        // Restore saved HP/Mana and clamp to final MaxHP/MaxMana
        // (the per-item ApplyToCharacter clamps were premature since MaxHP wasn't complete)
        if (!ReferenceEquals(this, wearer)) return; // A preview has no current pools to clamp.
        HP = savedHP;
        Mana = savedMana;
        var hpBefore = HP;
        HP = Math.Min(HP, MaxHP);
        // Log if HP was clamped (helps debug HP not saving correctly)
        if (HP != hpBefore)
        {
            UsurperRemake.Systems.DebugLogger.Instance.LogDebug("STATS", $"HP clamped: {hpBefore} -> {HP} (MaxHP={MaxHP}, BaseMaxHP={BaseMaxHP})");
        }
        Mana = Math.Min(Mana, MaxMana);
        ClampCombatStamina();   // 1.3.10 (G6): a maximum that dropped (level, Stamina, armor) lowers the fight stamina too
    }

    // 1.3.18: a follower takes their own cycle and account bonus into the leader's
    // session. This runtime value never becomes part of the saved base stats.
    private float _metaStatMultiplier = 1f;
    internal void StampMetaStatMultiplier() =>
        _metaStatMultiplier = UsurperRemake.Systems.MetaProgressionSystem.Instance.GetStatMultiplier();

    /// <summary>1.3.10: the New Game+ stat unlock on the nine attributes, inside RecalculateStats.</summary>
    private void ApplyMetaStatMultiplier(float multiplier)
    {
        if (multiplier <= 1.0f) return;
        long Up(long v) => (long)Math.Round(v * (double)multiplier);   // rounded: 1.15f is a hair under 1.15
        Strength = Up(Strength); Dexterity = Up(Dexterity); Constitution = Up(Constitution);
        Intelligence = Up(Intelligence); Wisdom = Up(Wisdom); Charisma = Up(Charisma);
        Defence = Up(Defence); Stamina = Up(Stamina); Agility = Up(Agility);
    }

    // 1.2.0: what the last RecalculateStats put in and got out of the god boon segment. Runtime
    // only (fields, so never serialized): every load runs RecalculateStats, which records them again.
    private long _boonPreMaxHP, _boonPreMaxMana, _boonOutMaxHP, _boonOutMaxMana;
    private double _boonAwakeningHP, _boonAwakeningMana;
    private bool _boonRecorded;
    // 1.3.6: the inputs of the steps after the boon segment (Fountain bonus, Titan's Resolve items)
    private long _boonTailBonusMaxHP;
    private bool _boonTailFountain;
    private int _boonTailTitanItems;

    /// <summary>1.3.6: Titan's Resolve gives 5 percent more max HP, once however many equipped items carry it.</summary>
    public const double TitanResolveMaxHPMultiplier = 1.05;

    /// <summary>1.3.6: how many equipped items carry Titan's Resolve (the bonus applies once when any does).</summary>
    internal int EquippedTitanResolveCount() =>
        EquippedItems.Values.Count(id => id > 0 && EquipmentDatabase.GetById(id)?.HasTitanResolve == true);

    // The change from Titan's Resolve alone, at current stats. Use the recorded inputs
    // for both directions since reversing a rounded 5 percent by division loses HP.
    internal long? TitanResolveChange(int removed, bool added)
    {
        int before = EquippedTitanResolveCount();
        int after = before - removed + (added ? 1 : 0);
        if ((before > 0) == (after > 0)) return 0;
        if (!_boonRecorded) return null;
        long WithTitanCount(int count) => Math.Max(1,
            AfterBoonSegmentMaxHP(_boonOutMaxHP, _boonTailBonusMaxHP, _boonTailFountain, count));
        long current = WithTitanCount(before);
        if (current + _ironRationsApplied != MaxHP) return null;
        return WithTitanCount(after) - current;
    }

    /// <summary>1.3.10 (P11): the Fountain of Vitality gives 10 percent more max HP, at every level.</summary>
    public const double VitalityFountainMaxHPMultiplier = 1.10;

    /// <summary>
    /// 1.3.6: max HP after the boon segment, before the floor of 1: the flat bonus, the Fountain of Vitality (1.3.10: a
    /// 10 percent multiplier; it was a flat snapshot in BonusMaxHP), then Titan's Resolve.
    /// </summary>
    private static long AfterBoonSegmentMaxHP(long boonOut, long bonusMaxHP, bool fountain, int titanItems)
    {
        long hp = boonOut;
        if (bonusMaxHP > 0) hp += bonusMaxHP;
        if (fountain) hp = (long)(hp * VitalityFountainMaxHPMultiplier);
        if (titanItems > 0) hp = (long)(hp * TitanResolveMaxHPMultiplier);
        return hp;
    }

    /// <summary>
    /// 1.3.10 (P11): a save from before 1.3.10 holds the Fountain of Vitality as a flat snapshot in BonusMaxHP, and the
    /// fountain was the only thing that wrote BonusMaxHP; with the fountain now a multiplier that snapshot is dropped on
    /// load, so the old bonus is not counted twice. Both load paths (single player and online) call this.
    /// </summary>
    public static long MigratedBonusMaxHP(bool hasVitalityFountain, long savedBonusMaxHP) =>
        hasVitalityFountain ? 0 : savedBonusMaxHP;

    /// <summary>1.2.0: max HP after the configured boon, the awakening and Terran, from the pre-boon max HP.</summary>
    private long BoonSegmentMaxHP(long pre, double awakeningHP)
    {
        long hp = pre;
        // Apply divine boon MaxHP bonus (from worshipped player-god's configured boons)
        if (CachedBoonEffects?.MaxHPPercent > 0) hp += (long)(hp * CachedBoonEffects.MaxHPPercent);
        if (awakeningHP > 0) hp += (long)(hp * awakeningHP);
        // 1.2.0 Temple gods piece 2: Terran's boon on max HP (players only; NPCs never reach the registry)
        if (!IsNPC) hp += UsurperRemake.Systems.GodBoonSystem.MaxHpBonus(this, hp);
        return hp;
    }

    /// <summary>1.2.0: max mana after the configured boon and the awakening, from the pre-boon max mana.</summary>
    private long BoonSegmentMaxMana(long pre, double awakeningMana)
    {
        long mana = pre;
        if (CachedBoonEffects?.MaxManaPercent > 0 && mana > 0) mana += (long)(mana * CachedBoonEffects.MaxManaPercent);
        if (awakeningMana > 0 && mana > 0) mana += (long)(mana * awakeningMana);
        return mana;
    }

    /// <summary>
    /// 1.2.0: after a god boon's input changed (the god, the Favor tier, the configured boons, a
    /// player-god's domain or scale), updates only the boons' share of MaxHP and MaxMana: the
    /// segment is recomputed from the pre-boon values the last RecalculateStats recorded, in the
    /// same order, and the difference is applied. Every other stat is left alone, so gains written
    /// straight into the derived stats are kept. HP and mana
    /// are only clamped down. A character never recalculated has no record and gets a full
    /// RecalculateStats (production players always have one: the load recalculates).
    /// </summary>
    public void RecalculateBoonShare()
    {
        if (!_boonRecorded)
        {
            RecalculateStats();
            return;
        }
        long hp = BoonSegmentMaxHP(_boonPreMaxHP, _boonAwakeningHP);
        long mana = BoonSegmentMaxMana(_boonPreMaxMana, _boonAwakeningMana);
        // 1.3.6: the difference is taken after the Fountain bonus and Titan's Resolve, as a full recalculation applies them
        MaxHP = Math.Max(1, MaxHP + AfterBoonSegmentMaxHP(hp, _boonTailBonusMaxHP, _boonTailFountain, _boonTailTitanItems) - AfterBoonSegmentMaxHP(_boonOutMaxHP, _boonTailBonusMaxHP, _boonTailFountain, _boonTailTitanItems));
        MaxMana = Math.Max(0, MaxMana + mana - _boonOutMaxMana);
        _boonOutMaxHP = hp;
        _boonOutMaxMana = mana;
        HP = Math.Min(HP, MaxHP);
        Mana = Math.Min(Mana, MaxMana);
    }

    /// <summary>
    /// 1.2.0: a lasting stat change (a shrine, a purchase, a story reward, a penalty). Adds
    /// <paramref name="amount"/> (may be negative) to the matching Base* field, which is what
    /// RecalculateStats rebuilds from, so the change survives the fight-start recalc, equipment
    /// changes, level-ups and a save round trip. The derived stat is never written directly.
    /// Floors: 1 for the nine attributes, 10 for MaxHP, 0 for MaxMana. <paramref name="cap"/>,
    /// when given, limits the Base field; a positive grant never lowers a Base already above the
    /// cap, it only adds nothing. <paramref name="raisePool"/> adds the amount to HP (MaxHP) or
    /// Mana (MaxMana) after the recalc, clamped to the new maximum. Side effects of the normal
    /// pipeline apply: a Constitution grant also raises MaxHP through the CON bonus, and a MaxHP
    /// grant is scaled by the King, boon and awakening percentages. Works on NPCs unchanged.
    /// </summary>
    public void GrantPermanentStat(StatKind stat, long amount, long? cap = null, bool raisePool = false)
    {
        ApplyPermanentToBase(stat, amount, cap);
        RecalculateStats();
        if (raisePool) RaisePoolAfterGrant(stat, amount);
    }

    /// <summary>1.2.0: several lasting stat changes with a single recalc (for example STR and STA together).</summary>
    public void GrantPermanentStats(params (StatKind stat, long amount)[] grants)
    {
        foreach (var (stat, amount) in grants) ApplyPermanentToBase(stat, amount, null);
        RecalculateStats();
    }

    /// <summary>
    /// 1.2.0: a temporary stat buff. A buff with the same source and stat is replaced (refreshed),
    /// never stacked. <paramref name="endsOn"/> Rest ends it at the next rest (OnRest); Combats ends
    /// it after <paramref name="combats"/> fights (at least 1), counted down at the end of each fight.
    /// The buff is applied inside RecalculateStats, so it survives the fight-start recalc and a save.
    /// </summary>
    public void AddTimedStatBuff(string source, StatKind stat, int amount, StatBuffEnd endsOn, int combats = 0)
    {
        TimedStatBuffs.RemoveAll(b => b.Source == source && b.Stat == stat);
        TimedStatBuffs.Add(new TimedStatBuff
        {
            Source = source,
            Stat = stat,
            Amount = amount,
            EndsOn = endsOn,
            CombatsLeft = endsOn == StatBuffEnd.Combats ? Math.Max(1, combats) : 0
        });
        RecalculateStats();
    }

    /// <summary>
    /// 1.2.0: a rest ends every Rest buff and Groggo's Shadow Blessing. Called from every rest entry
    /// point (the night's sleep through DailySystemManager.RestAndAdvanceToMorning). Does nothing
    /// when no buff ends, so a second call in the same rest is harmless. A pool that was full
    /// before stays full.
    /// </summary>
    public void OnRest()
    {
        bool changed = TimedStatBuffs.RemoveAll(b => b.EndsOn == StatBuffEnd.Rest) > 0;
        if (GroggoShadowBlessingDex != 0)
        {
            GroggoShadowBlessingDex = 0;
            changed = true;
        }
        if (!changed) return;
        RecalculateKeepingFullPools();
    }

    /// <summary>1.2.0: the end of a fight counts down every Combats buff; one at 0 ends.</summary>
    public void TickTimedStatBuffsAfterCombat()
    {
        foreach (var b in TimedStatBuffs)
            if (b.EndsOn == StatBuffEnd.Combats) b.CombatsLeft--;
        bool changed = TimedStatBuffs.RemoveAll(b => b.EndsOn == StatBuffEnd.Combats && b.CombatsLeft <= 0) > 0;
        if (changed) RecalculateStats();
    }

    private void RecalculateKeepingFullPools()
    {
        bool hpFull = HP >= MaxHP;
        bool manaFull = Mana >= MaxMana;
        RecalculateStats();
        if (hpFull) HP = MaxHP;
        if (manaFull) Mana = MaxMana;
    }

    private void ApplyTimedStatBuffs()
    {
        if (TimedStatBuffs == null || TimedStatBuffs.Count == 0) return;
        foreach (var b in TimedStatBuffs)
        {
            long floor = PermanentStatFloor(b.Stat);
            switch (b.Stat)
            {
                case StatKind.Strength: Strength = Math.Max(floor, Strength + b.Amount); break;
                case StatKind.Dexterity: Dexterity = Math.Max(floor, Dexterity + b.Amount); break;
                case StatKind.Constitution: Constitution = Math.Max(floor, Constitution + b.Amount); break;
                case StatKind.Intelligence: Intelligence = Math.Max(floor, Intelligence + b.Amount); break;
                case StatKind.Wisdom: Wisdom = Math.Max(floor, Wisdom + b.Amount); break;
                case StatKind.Charisma: Charisma = Math.Max(floor, Charisma + b.Amount); break;
                case StatKind.Defence: Defence = Math.Max(floor, Defence + b.Amount); break;
                case StatKind.Stamina: Stamina = Math.Max(floor, Stamina + b.Amount); break;
                case StatKind.Agility: Agility = Math.Max(floor, Agility + b.Amount); break;
                case StatKind.MaxHP: MaxHP = Math.Max(floor, MaxHP + b.Amount); break;
                case StatKind.MaxMana: MaxMana = Math.Max(floor, MaxMana + b.Amount); break;
            }
        }
    }

    /// <summary>1.2.0: the lowest value each Base field may reach through GrantPermanentStat.</summary>
    public static long PermanentStatFloor(StatKind stat) => stat switch
    {
        StatKind.MaxHP => 10,
        StatKind.MaxMana => 0,
        _ => 1
    };

    private void ApplyPermanentToBase(StatKind stat, long amount, long? cap)
    {
        long old = GetBaseStat(stat);
        long next = old + amount;
        if (cap.HasValue) next = Math.Min(next, Math.Max(cap.Value, old));
        next = Math.Max(PermanentStatFloor(stat), next);
        SetBaseStat(stat, next);
    }

    private void RaisePoolAfterGrant(StatKind stat, long amount)
    {
        if (amount <= 0) return;
        if (stat == StatKind.MaxHP) HP = Math.Min(MaxHP, HP + amount);
        else if (stat == StatKind.MaxMana) Mana = Math.Min(MaxMana, Mana + amount);
    }

    /// <summary>1.2.0: the Base* field behind a StatKind.</summary>
    public long GetBaseStat(StatKind stat) => stat switch
    {
        StatKind.Strength => BaseStrength,
        StatKind.Dexterity => BaseDexterity,
        StatKind.Constitution => BaseConstitution,
        StatKind.Intelligence => BaseIntelligence,
        StatKind.Wisdom => BaseWisdom,
        StatKind.Charisma => BaseCharisma,
        StatKind.Defence => BaseDefence,
        StatKind.Stamina => BaseStamina,
        StatKind.Agility => BaseAgility,
        StatKind.MaxHP => BaseMaxHP,
        StatKind.MaxMana => BaseMaxMana,
        _ => throw new ArgumentOutOfRangeException(nameof(stat))
    };

    private void SetBaseStat(StatKind stat, long value)
    {
        switch (stat)
        {
            case StatKind.Strength: BaseStrength = value; break;
            case StatKind.Dexterity: BaseDexterity = value; break;
            case StatKind.Constitution: BaseConstitution = value; break;
            case StatKind.Intelligence: BaseIntelligence = value; break;
            case StatKind.Wisdom: BaseWisdom = value; break;
            case StatKind.Charisma: BaseCharisma = value; break;
            case StatKind.Defence: BaseDefence = value; break;
            case StatKind.Stamina: BaseStamina = value; break;
            case StatKind.Agility: BaseAgility = value; break;
            case StatKind.MaxHP: BaseMaxHP = value; break;
            case StatKind.MaxMana: BaseMaxMana = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(stat));
        }
    }

    /// <summary>
    /// Initialize base stats from current values (call when creating character or loading old save)
    /// </summary>
    public void InitializeBaseStats()
    {
        BaseStrength = Strength;
        BaseDexterity = Dexterity;
        BaseConstitution = Constitution;
        BaseIntelligence = Intelligence;
        BaseWisdom = Wisdom;
        BaseCharisma = Charisma;
        BaseMaxHP = MaxHP;
        BaseMaxMana = MaxMana;
        BaseDefence = Defence;
        BaseStamina = Stamina;
        BaseAgility = Agility;
    }

    /// <summary>
    /// Get total equipment value (for sell price calculation)
    /// </summary>
    public long GetTotalEquipmentValue()
    {
        long total = 0;
        foreach (var kvp in EquippedItems)
        {
            if (kvp.Value <= 0) continue;
            var item = EquipmentDatabase.GetById(kvp.Value);
            if (item != null) total += item.Value;
        }
        return total;
    }

    /// <summary>
    /// Sum a specific special property across all equipped items.
    /// Used for enchant bonuses like crit chance, lifesteal, magic resist that
    /// aren't transferred to Character stats via ApplyToCharacter.
    /// </summary>
    private int SumEquipmentProperty(Func<Equipment, int> selector)
    {
        int total = 0;
        foreach (var kvp in EquippedItems)
        {
            if (kvp.Value <= 0) continue;
            var item = EquipmentDatabase.GetById(kvp.Value);
            if (item != null) total += selector(item);
        }
        return total;
    }

    public int GetEquipmentCritChanceBonus() => SumEquipmentProperty(e => e.CriticalChanceBonus);
    public int GetEquipmentCritDamageBonus() => SumEquipmentProperty(e => e.CriticalDamageBonus);
    // v0.60.0: cap stacked Lifedrinker. Pre-fix, summing LifeSteal from every slot
    // with no ceiling let stacked enchants exceed 100% lifesteal (player report:
    // 14,571 HP drained from 11,873 damage). Cap at 60% so even fully-stacked
    // builds heal at most ~60% of damage from equipment alone; the total
    // per-attack cap in ApplyPostHitEnchantments enforces the across-sources limit.
    public int GetEquipmentLifeSteal() => Math.Min(GameConfig.MaxEquipmentLifeStealPercent, SumEquipmentProperty(e => e.LifeSteal));

    // v0.61.7 (player report: Lifedrinker no longer procced despite a high gear-wide enchant total).
    // The Lifedrinker (LifeSteal) and Siphon (ManaSteal) enchants are applicable to EVERY
    // equipment slot -- weapon, shield, all armor, and accessories -- and were always designed
    // to stack across gear. The v0.60.10 cross-hand-leak pass lumped them in with the
    // intrinsically-weapon-bound elemental enchants and made combat read only the SWINGING
    // weapon's value, which silently zeroed every Lifedrinker/Siphon on armor/rings/shield.
    // These helpers restore the gear-wide sum while keeping the one legitimate per-hand rule:
    // when dual-wielding, the OTHER hand's weapon is excluded so its leech procs on its own
    // swing (not this one). A shield or empty off-hand is passive gear and always counts.
    private static EquipmentSlot LeechOpposingWeaponSlot(EquipmentSlot weaponSlot) =>
        weaponSlot == EquipmentSlot.OffHand ? EquipmentSlot.MainHand : EquipmentSlot.OffHand;

    public int GetEffectiveLifeStealPercent(EquipmentSlot weaponSlot)
    {
        int total = SumEquipmentProperty(e => e.LifeSteal);
        if (IsDualWielding)
            total -= GetEquipment(LeechOpposingWeaponSlot(weaponSlot))?.LifeSteal ?? 0;
        return Math.Clamp(total, 0, GameConfig.MaxEquipmentLifeStealPercent);
    }

    public int GetEffectiveManaStealPercent(EquipmentSlot weaponSlot)
    {
        int total = SumEquipmentProperty(e => e.ManaSteal);
        if (IsDualWielding)
            total -= GetEquipment(LeechOpposingWeaponSlot(weaponSlot))?.ManaSteal ?? 0;
        return Math.Max(0, total);
    }
    public int GetEquipmentMagicResistance() => SumEquipmentProperty(e => e.MagicResistance);
    public int GetEquipmentManaSteal() => SumEquipmentProperty(e => e.ManaSteal);
    public int GetEquipmentArmorPiercing() => Math.Min(GameConfig.MaxArmorPiercingPercent, SumEquipmentProperty(e => e.ArmorPiercing));
    public int GetEquipmentThorns() => SumEquipmentProperty(e => e.Thorns);
    public int GetEquipmentHPRegen() => SumEquipmentProperty(e => e.HPRegen);
    public int GetEquipmentManaRegen() => SumEquipmentProperty(e => e.ManaRegen);

    /// <summary>
    /// Get equipment summary for display
    /// </summary>
    public string GetEquipmentSummary()
    {
        var lines = new List<string>();

        void AddSlot(string label, EquipmentSlot slot)
        {
            var item = GetEquipment(slot);
            lines.Add($"{label}: {(item != null ? ItemNames.Display(item) : Loc.Get("ui.none"))}");
        }

        AddSlot(Loc.Get("ui.main_hand"), EquipmentSlot.MainHand);
        AddSlot(Loc.Get("ui.off_hand"), EquipmentSlot.OffHand);
        AddSlot(Loc.Get("ui.head"), EquipmentSlot.Head);
        AddSlot(Loc.Get("ui.body"), EquipmentSlot.Body);
        AddSlot(Loc.Get("ui.arms"), EquipmentSlot.Arms);
        AddSlot(Loc.Get("ui.hands"), EquipmentSlot.Hands);
        AddSlot(Loc.Get("ui.legs"), EquipmentSlot.Legs);
        AddSlot(Loc.Get("ui.feet"), EquipmentSlot.Feet);
        AddSlot(Loc.Get("ui.waist"), EquipmentSlot.Waist);
        AddSlot(Loc.Get("ui.cloak"), EquipmentSlot.Cloak);
        AddSlot(Loc.Get("ui.neck"), EquipmentSlot.Neck);
        AddSlot(Loc.Get("ui.neck_2"), EquipmentSlot.Neck2);
        AddSlot(Loc.Get("ui.face"), EquipmentSlot.Face);
        AddSlot(Loc.Get("ui.left_ring"), EquipmentSlot.LFinger);
        AddSlot(Loc.Get("ui.right_ring"), EquipmentSlot.RFinger);

        return string.Join("\n", lines);
    }

    // Kill statistics
    public long MKills { get; set; }                // monster kills
    public long MDefeats { get; set; }              // monster defeats
    public long PKills { get; set; }                // player kills
    public long PDefeats { get; set; }              // player defeats
    
    // New for version 0.08+
    public long Interest { get; set; }              // accumulated bank interest
    public bool Expert { get; set; }                // expert menus ON/OFF
    public int MaxTime { get; set; }                // max minutes per session
    public byte Ear { get; set; }                   // internode message handling
    public char CastIn { get; set; }                // casting flag
    public int Weapon { get; set; }                 // OLD mode weapon
    public int Armor { get; set; }                  // OLD mode armor
    public int APow { get; set; }                   // OLD mode armor power
    public int WPow { get; set; }                   // OLD mode weapon power
    public byte DisRes { get; set; }                // disease resistance
    public bool AMember { get; set; }               // alchemist society member
    
    // Medals (from Pascal: array[1..20] of boolean)
    public List<bool> Medal { get; set; }           // medals earned
    
    public bool BankGuard { get; set; }             // bank guard?
    public long BankWage { get; set; }              // salary from bank
    public long Loan { get; set; }                  // outstanding bank loan
    public byte WeapHag { get; set; } = 3;          // weapon shop haggling attempts left
    public byte ArmHag { get; set; } = 3;           // armor shop haggling attempts left
    public byte MagicHag { get; set; } = 3;         // v1.2.4: magic shop haggling attempts left
    // v1.2 (design item C): being thrown out for bad haggling used to be "attempts == 0",
    // which barred the shop the moment the third attempt was spent. The bar is its own
    // day-stamped field now; attempts and the bar both persist.
    public int WeaponShopBarredUntilDay { get; set; }
    public int ArmorShopBarredUntilDay { get; set; }
    public int MagicShopBarredUntilDay { get; set; }
    public bool IsBarredFromWeaponShop(int currentDay) => WeaponShopBarredUntilDay > currentDay;
    public bool IsBarredFromArmorShop(int currentDay) => ArmorShopBarredUntilDay > currentDay;
    public bool IsBarredFromMagicShop(int currentDay) => MagicShopBarredUntilDay > currentDay;
    public int RecNr { get; set; }                  // file record number

    // New for version 0.14+
    public int Quests { get; set; }                 // completed missions/quests
    public bool Deleted { get; set; }               // is record deleted
    // 1.2.0 Temple gods: the Pascal "God" field is gone; an NPC's god is WorshippedGod (NpcFaithSystem)
    public long RoyQuests { get; set; }             // royal quests accomplished
    
    // New for version 0.17+
    public long RoyTaxPaid { get; set; }            // royal taxes paid
    public byte Wrestlings { get; set; }            // wrestling matches left
    public byte DrinksLeft { get; set; }            // drinks left today
    /// <summary>Days left in prison. 1.3.18: a new sentence (from 0) notes when it began, in PrisonCountedAt.</summary>
    public byte DaysInPrison
    {
        get => _daysInPrison;
        set
        {
            if (_daysInPrison == 0 && value > 0) PrisonCountedAt = DateTime.UtcNow;
            _daysInPrison = value;
        }
    }
    private byte _daysInPrison;
    /// <summary>1.3.18: when DaysInPrison was last right (UTC); online the world days since then are served (PrisonSentence).</summary>
    public DateTime PrisonCountedAt { get; set; }
    public bool IsMurderConvict { get; set; }         // maximum security — no escape, no bail, no rescue
    public bool CellDoorOpen { get; set; }            // has someone unlocked the cell door (rescued)?
    public string RescuedBy { get; set; } = "";       // name of the rescuer

    // New for version 0.18+
    public byte UmanBearTries { get; set; }         // bear taming attempts
    public byte Massage { get; set; }               // massages today

    // Note: Gym removed - stat training doesn't fit single-player endless format
    // Legacy gym fields kept for save compatibility but unused
    public byte GymSessions { get; set; }           // UNUSED
    public byte GymOwner { get; set; }              // UNUSED
    public byte GymCard { get; set; }               // UNUSED
    public DateTime LastStrengthTraining { get; set; } = DateTime.MinValue;  // UNUSED
    public DateTime LastDexterityTraining { get; set; } = DateTime.MinValue; // UNUSED
    public DateTime LastTugOfWar { get; set; } = DateTime.MinValue;          // UNUSED
    public DateTime LastWrestling { get; set; } = DateTime.MinValue;         // UNUSED

    public int RoyQuestsToday { get; set; }         // royal quests today
    public byte KingVotePoll { get; set; }          // days since king vote
    public byte KingLastVote { get; set; }          // last vote value

    // Dungeon progression - tracks which boss/seal floors have been cleared
    public HashSet<int> ClearedSpecialFloors { get; set; } = new HashSet<int>();

    // Dungeon floor persistence - tracks room state per floor for respawn system
    public Dictionary<int, DungeonFloorState> DungeonFloorStates { get; set; } = new Dictionary<int, DungeonFloorState>();

    // Last dungeon floor the player was actively on when they left. Used so that
    // re-entering the dungeon resumes where they left off instead of snapping to
    // the player's character level. 0 = never entered (fall back to char level).
    // Player report: left at floor 40, came back, dungeon auto-set to char level
    // 50, got one-shot. Re-entry now resumes the remembered floor.
    public int LastDungeonFloor { get; set; } = 0;

    // Marriage and family
    public bool Married { get; set; }               // is married?
    public int Kids { get; set; }                   // number of children
    public int IntimacyActs { get; set; }           // intimacy acts left today
    public byte Pregnancy { get; set; }             // pregnancy days (0=not pregnant)
    // NOTE: FatherID was historically declared here but never read. As of
    // v0.63.0 (relationship completion slice 1), lineage lives on NPC where
    // it actually matters -- NPC.MotherName/FatherName/MotherID/FatherID
    // /OriginalMotherName/OriginalFatherName get populated by
    // FamilySystem.ConvertChildToNPC and WorldSimulator.OrphanBecomesNPC.
    // Players don't need a parent record on Character because the Child
    // registry (FamilySystem._children) is the canonical store for any
    // adult-NPC -> player-parent lookup.
    public string ID { get; set; } = "";            // unique player ID
    public bool TaxRelief { get; set; }             // free from tax
    
    public int MarriedTimes { get; set; }           // marriage counter
    public int BardSongsLeft { get; set; }          // bard songs left
    public byte PrisonEscapes { get; set; }         // escape attempts allowed
    public byte FileType { get; set; }              // file type (1=player, 2=npc)
    public int Resurrections { get; set; }          // resurrections left

    // v0.60.0 beta: total deaths this playthrough (resets on NG+), kept for stats and shown on the
    // death menu. 1.3.15: it erases no one; the only erase on death is online with
    // OnlinePermadeathEnabled on and no Resurrections left (CombatEngine, HandleExcessiveDeathsPermadeath).
    public int PlaythroughDeaths { get; set; }
    // v1.2 (design item F): days this player experienced a daily reset while logged in. Absence
    // adds nothing, so neglect is measured in time the player could have spent.
    public int PresentDays { get; set; }
    // v1.2.4 (design item F): spouses whose neglect letter has been sent but not yet shown on
    // screen; saved, so a quit before the next location redraw shows it at the next login.
    public List<string> PendingSpouseLetters { get; set; } = new();

    // v0.60.0 beta: transient flag set by ApplyMurderConsequences before the
    // Royal Guard arrest-combat. When true, CombatEngine.HandlePlayerDeath
    // short-circuits: HP set to 1, no resurrection consumed, no permadeath.
    // The guards "subdue" the player and the murder-consequences flow then
    // hauls them to prison. Cleared after the fight. Not serialized.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsArrestCombat { get; set; }

    // v0.60.8: transient flag set by paid-arena surfaces (The Gauntlet at
    // AnchorRoad, the Dark Alley pit fight) before the combat call. When
    // true, CombatEngine.HandlePlayerDeath short-circuits the same way
    // arrest combat does -- HP set to 1, no resurrection consumed, no
    // permadeath, no death cinematic. The player still loses the entry
    // fee, the daily fight slot, and any unearned wave/pit rewards, so
    // the loss still has bite, but it doesn't burn a resurrection on top
    // of the existing penalties. Cleared in the caller's finally block.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsExhibitionCombat { get; set; }
    
    // New for version 0.20+
    public int PickPocketAttempts { get; set; }     // pick pocket attempts
    public int BankRobberyAttempts { get; set; }    // bank robbery attempts
    
    // Religious and Divine Properties (Pascal UserRec fields)
    public bool IsMarried { get; set; } = false;       // Marriage status
    public string SpouseName { get; set; } = "";       // Name of spouse
    public int MarriageAttempts { get; set; } = 0;     // Daily marriage attempts used
    public bool BannedFromChurch { get; set; } = false; // Banned from religious services
    public DateTime LastResurrection { get; set; } = DateTime.MinValue; // Last time resurrected
    public int ResurrectionsUsed { get; set; } = 0;    // Total resurrections used
    public int MaxResurrections { get; set; } = 3;     // Maximum resurrections allowed
    public int TempleResurrectionsUsed { get; set; } = 0; // Temple resurrections used (max 3 per life)
    
    // Divine favor and religious standing  
    public int DivineBlessing { get; set; } = 0;       // Divine blessing duration (days)
    public bool HasHolyWater { get; set; } = false;    // Carrying holy water
    public DateTime LastConfession { get; set; } = DateTime.MinValue; // Last confession
    public int SacrificesMade { get; set; } = 0;       // Total sacrifices to gods
    
    // Church-related statistics
    public long ChurchDonations { get; set; } = 0;     // Total amount donated to church
    public int BlessingsReceived { get; set; } = 0;    // Number of blessings received
    public int HealingsReceived { get; set; } = 0;     // Number of healings received

    // Blood Price / Murder Weight System (v0.42.0)
    // Tracks the weight of the player's conscience from causing permanent NPC deaths
    public float MurderWeight { get; set; } = 0f;                              // Accumulated guilt (affects dreams, rest, endings)
    public List<string> PermakillLog { get; set; } = new();                    // Names of permanently killed NPCs (cap 20)
    public DateTime LastMurderWeightDecay { get; set; } = DateTime.MinValue;   // When weight last decayed naturally

    // Immortal Ascension System (v0.45.0) — player becomes a worshippable god
    public bool IsImmortal { get; set; }                                       // Has ascended to godhood
    public string DivineName { get; set; } = "";                               // Chosen god alias
    public int GodLevel { get; set; }                                          // 1-9 rank (Lesser Spirit → God)
    public long GodExperience { get; set; }                                    // Power points for leveling
    public int DeedsLeft { get; set; }                                         // Daily divine actions remaining
    public string GodAlignment { get; set; } = "";                             // "Light" / "Dark" / "Balance"
    public DateTime AscensionDate { get; set; }                                // When they became immortal

    public bool HasEarnedAltSlot { get; set; }                                  // Account has earned the alt character slot (persists through renounce)

    // Mortal worship field — which immortal player-god this character follows
    public string WorshippedGod { get; set; } = "";                            // DivineName of their chosen immortal god

    // 1.2.0 Temple gods piece 1: Favor 0..100 with the worshipped god (canon or player-god, see
    // GodRegistry and FavorSystem). GodFavorGod names the god the Favor belongs to, so a switch by
    // any path starts the new god at 0. GodFavorSchema 0 is a save from before Favor; the load
    // (GodRegistry.ApplyLoad) gives it GameConfig.GodFavorLegacyStart with its current god.
    public int GodFavor { get; set; }
    public string GodFavorGod { get; set; } = "";
    public int GodFavorSchema { get; set; } = GameConfig.GodFavorSchemaCurrent;
    public Dictionary<string, int> GodFavorDayGains { get; set; } = new();       // FavorSource name -> Favor gained today; cleared at the daily reset
    public int DaysSinceDevotion { get; set; }                                   // Daily resets since the last prayer or fitting deed (neglect)
    public int DaysSinceSpellCast { get; set; }                                  // 1.2.0 Temple gods: daily resets since the last spell cast (Arcanus taboo)
    public int LastGodSwitchDay { get; set; } = -1;                              // 1.2.0 Temple gods piece 4: game day the character last left a god by choice (-1 never)
    public bool MiracleUsedToday { get; set; }                                   // 1.2.0 Temple gods piece 5: today's Miracle is spent (MiracleSystem); cleared by the daily reset
    public List<string> ChastisedToday { get; set; } = new();                    // 1.2.0 piece 5b, an immortal: followers chastised today (ImmortalDeedSystem.ChastiseKey); cleared with the deeds
    [System.Text.Json.Serialization.JsonIgnore] public bool MiracleCritPending { get; set; }   // 1.2.0: Valorian's Miracle, the next swing is a critical hit (transient)
    [System.Text.Json.Serialization.JsonIgnore] public bool IsMiracleAlly { get; set; }        // 1.2.0: Sylvana's beast, a teammate for one fight only (transient)
    [System.Text.Json.Serialization.JsonIgnore] public bool IsSettlementMilitia { get; set; }  // 1.3.10 (P6): the Barracks militia, a teammate for one fight only (transient)
    // 1.2.0 Temple gods piece 4, single-player: standing lost by each god to desecration this week
    // (GodStandingPenalty). Kept for the week GodStandingPenaltyWeek only; online it is in SQL.
    public Dictionary<string, int> GodStandingPenalties { get; set; } = new();
    public int GodStandingPenaltyWeek { get; set; } = -1;
    // 1.2.0 Temple gods piece 6, single-player: the week's strongest god (WeeklyGodSystem), picked once
    // for WeeklyGodWeek ("" when no god had standing); online it is in world_state.
    public int WeeklyGodWeek { get; set; } = -1;
    public string WeeklyGod { get; set; } = "";

    // 1.2.0 Temple gods piece 2: an immortal's god domain (a GodDomain name, "" until chosen; saved).
    public string DivineDomain { get; set; } = "";
    // Runtime only (not saved): the boon of the player-god this character follows, cached at login
    // and at the Temple by GodBoonSystem.RefreshPlayerGodBoonAsync. It counts only while it names
    // the god worshipped now.
    public string PlayerGodBoonGod { get; set; } = "";
    public UsurperRemake.Systems.GodDomain PlayerGodBoonDomain { get; set; }
    public int PlayerGodBoonScalePct { get; set; }

    // Divine Blessing buff (granted by an immortal god's Bless deed)
    public int DivineBlessingCombats { get; set; }                             // Combats remaining with blessing
    public float DivineBlessingBonus { get; set; }                             // Damage/defense % bonus (0.10 = 10%)

    // Divine Boon System — gods configure boons, mortals receive passive effects
    public string DivineBoonConfig { get; set; } = "";                         // Gods: comma-separated "boonId:tier" config
    public ActiveBoonEffects CachedBoonEffects { get; set; }                   // Mortals: runtime-only cache (not serialized)
    
    // Additional compatibility properties
    public int QuestsLeft { get; set; } = 5;
    public List<Quest> ActiveQuests { get; set; } = new();
    public int DrinkslLeft { get; set; } = 5;
    public long WeaponPower { get; set; }
    public long ArmorClass { get; set; }
    public int WantedLvl { get; set; } = 0;  // Wanted level for crime tracking
    
    // Missing inventory system
    public List<Item> Inventory { get; set; } = new();
    public bool IsInventoryFull => Inventory.Count >= GameConfig.MaxInventoryItems;

    /// <summary>1.3.22: free pack spaces; 0 for a pack already over the cap.</summary>
    internal int PackFree => Math.Max(0, GameConfig.MaxInventoryItems - Inventory.Count);

    /// <summary>
    /// 1.3.22: true when <paramref name="pieces"/> more items fit in the pack. Otherwise the message says why: a pack above
    /// the cap is told to sell or store first, a full pack how many spaces are needed, a pack with some room how much.
    /// </summary>
    internal bool HasPackRoom(int pieces, out string message)
    {
        message = "";
        if (pieces <= PackFree) return true;
        message = PackRoomMessage(pieces);
        return false;
    }

    internal string PackRoomMessage(int pieces)
    {
        if (Inventory.Count > GameConfig.MaxInventoryItems)
            return Loc.Get("pack.over_cap", Inventory.Count, GameConfig.MaxInventoryItems);
        if (PackFree == 0)
            return Loc.Get(pieces == 1 ? "pack.full_needs_one" : "pack.full_needs", pieces);
        return Loc.Get("pack.no_room", pieces, PackFree);
    }

    /// <summary>
    /// 1.3.22: the equip plan and the room in this pack, for a purchase put on at once. <paramref name="noRoom"/> is
    /// true only when the item could be worn but what comes off does not fit; a pack above the cap is then told so.
    /// </summary>
    /// <remarks>
    /// Only the room is checked here beyond the equip plan itself. A worn ID that does not resolve is not refused (unlike
    /// CanEquipWithRoom) and needs no space, as it never enters the pack, so a full pack buys as a pack with room does.
    /// </remarks>
    internal bool CanEquipIntoPack(Equipment item, EquipmentSlot? targetSlot, out string message, out bool noRoom)
    {
        noRoom = false;
        if (!TryPlanEquip(item, targetSlot, out var slot, out var extra, out var shiftMain, out message)) return false;
        int needed = PiecesToPack(slot, extra, shiftMain);
        if (needed <= PackFree) return true;
        noRoom = true;
        message = Inventory.Count > GameConfig.MaxInventoryItems
            ? Loc.Get("pack.over_cap", Inventory.Count, GameConfig.MaxInventoryItems)
            : Loc.Get("equip.swap_space", needed, PackFree);
        return false;
    }

    // Current values (convenience properties)
    public long CurrentHP 
    { 
        get => HP; 
        set => HP = value; 
    }
    
    public long CurrentMana 
    { 
        get => Mana; 
        set => Mana = value; 
    }
    
    // Additional properties for API compatibility
    // TurnCount - counts UP from 0, drives world simulation (single-player persistent system)
    public int TurnCount { get; set; } = 0;

    // Single-player time-of-day: minutes since midnight (0-1439). Default 480 = 8:00 AM.
    public int GameTimeMinutes { get; set; } = GameConfig.NewGameStartHour * 60;

    // Legacy properties for compatibility (no longer used for limiting gameplay)
    private int? _manualTurnsRemaining;
    public int TurnsRemaining
    {
        get => _manualTurnsRemaining ?? TurnCount; // Now returns turn count for save compatibility
        set => _manualTurnsRemaining = value;
    }
    public int PrisonsLeft { get; set; } = 0; // Prison sentences remaining
    public int ExecuteLeft { get; set; } = 0; // Execution attempts remaining
    public int ExecutionsToday { get; set; } = 0; // Daily execution counter
    public bool PlayerImprisonedToday { get; set; } = false; // Max 1 player imprisonment per day
    public int NPCsImprisonedToday { get; set; } = 0; // Max 5 NPC imprisonments per day
    public int PrisonActivitiesToday { get; set; } = 0; // Max 3 prison activities per day
    public int TotalExecutions { get; set; } = 0; // Total executions as king (rebellion at 10)
    public int MarryActions { get; set; } = 0; // Marriage actions remaining
    public int WolfFeed { get; set; } = 0; // Wolf feeding actions
    public int RoyalAdoptions { get; set; } = 0; // Royal adoption actions
    public int DaysInPower { get; set; } = 0; // Days as king/ruler
    public int Fame { get; set; } = 0; // Fame/reputation level
    public string? NobleTitle { get; set; } = null; // Noble title (Sir, Dame, Lord, Lady, etc.)

    // v0.65.1: optional family surname chosen at marriage (adopt spouse's surname or a
    // new family name). DISPLAY ONLY -- it rides on DisplayName so the player shows as
    // "Hera Ashwick" everywhere, while the identity key (Name2) stays "Hera" so NOTHING
    // that keys on the player's name (children/parent matching, quests, worship,
    // relationships) is disturbed. Only ever set on the human player; NPCs leave it "".
    public string FamilySurname { get; set; } = "";

    // v0.65.1: per-teammate AI combat-skill toggles for the player's NON-companion dungeon
    // teammates (Team Corner NPCs, spouses, echoes), so they stop using "trash" moves --
    // the same control companions already have at the Inn. Stored on the PLAYER (keyed by
    // the teammate's GetSkillToggleKey) rather than on each NPC, so it covers transient
    // echoes too and needs no NPC save round-trip. Companions keep their own
    // Companion.DisabledAbilities/DisabledSpells (edited at the Inn). Combat reads these
    // live via the controlling player. Values are disabled ability ids / spell names.
    public Dictionary<string, List<string>> TeammateDisabledAbilities { get; set; } = new();
    public Dictionary<string, List<string>> TeammateDisabledSpells { get; set; } = new();
    // v1.1.3: per-teammate tactics (TeammateStance as int, append-only), keyed like the toggles
    // above; a missing entry is Balanced. See TeammateStances.
    public Dictionary<string, int> TeammateStances { get; set; } = new();
    // v1.1.3 (council ruling 4): allies out of potions may drink from the player's, two per fight
    public bool SharedPotionBelt { get; set; }

    /// <summary>
    /// v0.65.1: stable key for the owner's per-teammate skill-toggle dicts. Prefers the
    /// stable Character.ID (NPCs/spouses), falls back to Name2 (echoes carry the source
    /// player's name). Lowercased for case-insensitive lookup. If the key ever drifts the
    /// player just re-sets the toggle -- it's a cosmetic AI preference, no data at risk.
    /// </summary>
    public string GetSkillToggleKey()
        => (!string.IsNullOrEmpty(ID) ? ID : (Name2 ?? Name1 ?? "")).ToLowerInvariant();
    public bool IsKnighted { get; set; } // True only when knighted at the Castle by the King
    // v0.60.11: Anchor Road Gauntlet completion tier. Set when the player full-clears the
    // 10-fight Gauntlet (3 warmup + 7 Old God champions). Tier is gated on player level at
    // moment of clear: Hopeful (Lv 5-19), Veteran (20-39), Master (40-59), Champion (60-79),
    // GrandChampion (80-100). Highest-ever tier is displayed as a prefix in /who and the
    // Main Street citizen list, replacing the knighthood Sir/Dame prefix when present.
    // Knighthood combat bonus still applies via IsKnighted. GrandChampion grants its own
    // permanent +3% damage / +3% defense passive (see GameConfig.GrandChampion* constants).
    public int ArenaChampionTier { get; set; } = 0; // 0=None, 1=Hopeful, 2=Veteran, 3=Master, 4=Champion, 5=GrandChampion
    public string MudTitle { get; set; } = ""; // Custom /who title (set via /title command, ANSI codes allowed)
    public long RoyalLoanAmount { get; set; } = 0; // Outstanding loan from the king
    public int RoyalLoanDueDay { get; set; } = 0; // Day number when loan is due (0 = no loan)
    public bool RoyalLoanBountyPosted { get; set; } = false; // Has bounty been posted for overdue loan?

    // Royal Mercenaries (hired bodyguards for king's dungeon party)
    public List<RoyalMercenary> RoyalMercenaries { get; set; } = new();

    public DateTime LastLogin { get; set; }
    
    // Generic status effects (duration in rounds)
    public Dictionary<StatusEffect, int> ActiveStatuses { get; set; } = new();

    public bool HasStatus(StatusEffect s) => ActiveStatuses.ContainsKey(s);

    /// <summary>
    /// Check for status effect by string name (for spell effects like "evasion", "invisible")
    /// </summary>
    public bool HasStatusEffect(string effectName)
    {
        // Check if there's a matching StatusEffect enum
        if (Enum.TryParse<StatusEffect>(effectName, true, out var effect))
        {
            return HasStatus(effect);
        }

        // Check special string-based effects stored in combat buffs
        return effectName.ToLower() switch
        {
            "evasion" => HasStatus(StatusEffect.Blur) || HasStatus(StatusEffect.Haste),
            "invisible" => HasStatus(StatusEffect.Hidden), // Hidden acts like invisible
            "haste" => HasStatus(StatusEffect.Haste),
            _ => false
        };
    }

    /// <summary>
    /// v1.1.13: the damage one tick of a damage-over-time status does, lowest and highest, from the
    /// formulas in ProcessStatusEffects below (keep the two in step); null for a status that does none.
    /// </summary>
    public static (int min, int max)? StatusDamagePerTurn(StatusEffect status, long level) => status switch
    {
        StatusEffect.Poisoned => (2 + (int)(level / 10), 5 + (int)(level / 10)),
        StatusEffect.Bleeding => (1 + (int)(level / 5), 6 + (int)(level / 5)),
        StatusEffect.Burning => (2 + (int)(level / 4), 8 + (int)(level / 4)),
        StatusEffect.Frozen => (1 + (int)(level / 8), 3 + (int)(level / 8)),
        StatusEffect.Cursed => (1 + (int)(level / 10), 2 + (int)(level / 10)),
        StatusEffect.Diseased => (1 + (int)(level / 15), 1 + (int)(level / 15)),
        _ => null
    };

    // For display only. The turn counter ticks down even for a fight-long ward.
    internal bool FightLongBlessing { get; private set; }

    public void ApplyStatus(StatusEffect status, int duration)
    {
        if (status == StatusEffect.None) return;
        if (status == StatusEffect.Blessed) FightLongBlessing = duration >= 999;
        ActiveStatuses[status] = duration;
    }

    /// <summary>1.2.6: the damage the last ProcessStatusEffects call dealt by its ticks (poison, bleed,
    /// burn, frost, curse, disease); regeneration is not counted. Not saved.</summary>
    internal long StatusTickDamage { get; private set; }

    /// <summary>
    /// Tick status durations and apply per-round effects (poison damage, etc.).
    /// Should be called once per combat round.
    /// Returns a list of status effect messages to display.
    /// </summary>
    public List<(string message, string color)> ProcessStatusEffects(bool tickWard = true)
    {
        var messages = new List<(string message, string color)>();
        StatusTickDamage = 0;   // 1.2.6: read by the combat event stream after each call
        if (ActiveStatuses.Count == 0) return messages;

        var toRemove = new List<StatusEffect>();
        var rnd = Random.Shared;

        foreach (var kvp in ActiveStatuses.ToList())
        {
            if (!tickWard && kvp.Key == StatusEffect.Blessed) continue;
            int dmg = 0;
            switch (kvp.Key)
            {
                case StatusEffect.Poisoned:
                    // Poison scales with level: 2-5 base + 1 per 10 levels
                    dmg = rnd.Next(2, 6) + (int)(Level / 10);
                    HP = Math.Max(0, HP - dmg); StatusTickDamage += dmg;
                    messages.Add((Loc.Get("status.tick_poison", DisplayName, dmg), "green"));
                    break;

                case StatusEffect.Bleeding:
                    dmg = rnd.Next(1, 7) + (int)(Level / 5); // 1d6 + level scaling
                    HP = Math.Max(0, HP - dmg); StatusTickDamage += dmg;
                    messages.Add((Loc.Get("status.tick_bleed", DisplayName, dmg), "red"));
                    break;

                case StatusEffect.Burning:
                    dmg = rnd.Next(2, 9) + (int)(Level / 4); // 2d4 + level scaling
                    HP = Math.Max(0, HP - dmg); StatusTickDamage += dmg;
                    messages.Add((Loc.Get("status.tick_burn", DisplayName, dmg), "bright_red"));
                    break;

                case StatusEffect.Frozen:
                    dmg = rnd.Next(1, 4) + (int)(Level / 8); // 1d3 + level scaling
                    HP = Math.Max(0, HP - dmg); StatusTickDamage += dmg;
                    messages.Add((Loc.Get("status.tick_frost", DisplayName, dmg), "bright_cyan"));
                    break;

                case StatusEffect.Cursed:
                    dmg = rnd.Next(1, 3) + (int)(Level / 10); // 1d2 + level scaling
                    HP = Math.Max(0, HP - dmg); StatusTickDamage += dmg;
                    messages.Add((Loc.Get("status.tick_curse", DisplayName, dmg), "magenta"));
                    break;

                case StatusEffect.Diseased:
                    dmg = 1 + (int)(Level / 15); // scales slightly with level
                    HP = Math.Max(0, HP - dmg); StatusTickDamage += dmg;
                    messages.Add((Loc.Get("status.tick_disease", DisplayName, dmg), "yellow"));
                    break;

                case StatusEffect.Regenerating:
                    // 1.3.6 G11 (rule 1): Living Waters' flat amount for its own rounds; any other source keeps its 1d6
                    var heal = FlatRegenRounds > 0 ? FlatRegenAmount : rnd.Next(1, 7); // 1d6
                    if (FlatRegenRounds > 0 && --FlatRegenRounds == 0) FlatRegenAmount = 0;
                    HP = Math.Min(HP + heal, MaxHP);
                    messages.Add((Loc.Get("status.tick_regen", DisplayName, heal), "bright_green"));
                    break;

                case StatusEffect.Reflecting:
                    // Handled during damage calculation, just remind
                    break;

                case StatusEffect.Lifesteal:
                    // Handled during damage calculation
                    break;
            }

            // Decrement duration (some effects like Stoneskin don't expire by time)
            if (kvp.Key != StatusEffect.Stoneskin && kvp.Key != StatusEffect.Shielded)
            {
                ActiveStatuses[kvp.Key] = kvp.Value - 1;
                if (ActiveStatuses[kvp.Key] <= 0)
                    toRemove.Add(kvp.Key);
            }
        }

        foreach (var s in toRemove)
        {
            ActiveStatuses.Remove(s);
            string effectName = CombatEngine.StatusName(s);   // 1.3.24: the full name; the bar keeps the short code

            switch (s)
            {
                case StatusEffect.Blessed:
                case StatusEffect.Defending:
                case StatusEffect.Protected:
                    if (!HasStatus(StatusEffect.Blessed)) MagicACBonus = 0;
                    messages.Add((Loc.Get("status.end_effect_fades", DisplayName, effectName), ColorRole.Notice));
                    break;
                case StatusEffect.Stoneskin:
                    DamageAbsorptionPool = 0;
                    messages.Add((Loc.Get("status.end_stoneskin", DisplayName), ColorRole.Notice));
                    break;
                case StatusEffect.Raging:
                    IsRaging = false;
                    messages.Add((Loc.Get("status.end_rage", DisplayName), ColorRole.Notice));
                    break;
                case StatusEffect.Haste:
                    messages.Add((Loc.Get("status.end_haste", DisplayName), ColorRole.Notice));
                    break;
                case StatusEffect.Slow:
                    messages.Add((Loc.Get("status.end_slow", DisplayName), ColorRole.Success));
                    break;
                case StatusEffect.Stunned:
                case StatusEffect.Paralyzed:
                    messages.Add((Loc.Get("status.end_stun", DisplayName), "white"));
                    break;
                case StatusEffect.Silenced:
                    messages.Add((Loc.Get("status.end_silence", DisplayName), "bright_cyan"));
                    break;
                case StatusEffect.Blinded:
                    messages.Add((Loc.Get("status.end_blind", DisplayName), "white"));
                    break;
                case StatusEffect.Sleeping:
                    messages.Add((Loc.Get("status.end_sleep", DisplayName), "white"));
                    break;
                case StatusEffect.Poisoned:
                case StatusEffect.Bleeding:
                case StatusEffect.Burning:
                case StatusEffect.Frozen:
                case StatusEffect.Cursed:
                case StatusEffect.Diseased:
                    messages.Add((Loc.Get($"status.end_{s.ToString().ToLowerInvariant()}", DisplayName), ColorRole.Success));
                    break;
                case StatusEffect.Lifesteal:
                    StatusLifestealPercent = 0;
                    messages.Add((Loc.Get("status.end_lifesteal", DisplayName), ColorRole.Notice));
                    break;
                case StatusEffect.Regenerating:
                    FlatRegenAmount = 0; FlatRegenRounds = 0;   // 1.3.6 G11: the flat regen ends with the status
                    messages.Add((Loc.Get("status.end_wears_off", DisplayName, effectName), ColorRole.Notice));
                    break;
                default:
                    messages.Add((Loc.Get("status.end_wears_off", DisplayName, effectName), ColorRole.Notice));
                    break;
            }
        }

        return messages;
    }

    /// <summary>
    /// Check if the character can take actions this turn
    /// </summary>
    public bool CanAct()
    {
        foreach (var status in ActiveStatuses.Keys)
        {
            if (status.PreventsAction())
                return false;
        }
        return true;
    }

    /// <summary>
    /// Check if the character can cast spells
    /// </summary>
    public bool CanCastSpells()
    {
        foreach (var status in ActiveStatuses.Keys)
        {
            if (status.PreventsSpellcasting())
                return false;
        }
        return true;
    }

    /// <summary>
    /// Get accuracy modifier from status effects and diseases
    /// </summary>
    public float GetAccuracyModifier()
    {
        float modifier = 1.0f;
        // Check both the disease flag (Blind) and the status effect (Blinded)
        if (Blind || HasStatus(StatusEffect.Blinded)) modifier *= 0.5f;
        if (HasStatus(StatusEffect.PowerStance)) modifier *= 0.75f;
        if (HasStatus(StatusEffect.Frozen)) modifier *= 0.75f;
        return modifier;
    }

    /// <summary>
    /// Get damage dealt modifier from status effects
    /// </summary>
    public float GetDamageDealtModifier()
    {
        float modifier = 1.0f;
        if (HasStatus(StatusEffect.Raging) || IsRaging) modifier *= 2.0f;
        if (HasStatus(StatusEffect.PowerStance)) modifier *= 1.5f;
        if (HasStatus(StatusEffect.Berserk)) modifier *= 1.5f;
        if (HasStatus(StatusEffect.Exhausted)) modifier *= 0.75f;
        if (HasStatus(StatusEffect.Empowered)) modifier *= 1.5f; // For spells
        if (HasStatus(StatusEffect.Hidden)) modifier *= 1.5f; // Stealth bonus
        return modifier;
    }

    /// <summary>
    /// Get damage taken modifier from status effects
    /// </summary>
    public float GetDamageTakenModifier()
    {
        float modifier = 1.0f;
        if (HasStatus(StatusEffect.Defending)) modifier *= 0.5f;
        if (HasStatus(StatusEffect.Vulnerable)) modifier *= 1.25f;
        if (HasStatus(StatusEffect.Invulnerable)) modifier = 0f;
        return modifier;
    }

    /// <summary>
    /// Get number of attacks this round based on status effects
    /// </summary>
    public int GetAttackCountModifier(int baseAttacks)
    {
        int attacks = baseAttacks;
        if (HasStatus(StatusEffect.Haste)) attacks *= 2;
        if (HasStatus(StatusEffect.Slow)) attacks = Math.Max(1, attacks / 2);
        if (HasStatus(StatusEffect.Frozen)) attacks = Math.Max(1, attacks / 2);
        return attacks;
    }

    /// <summary>
    /// Remove a status effect
    /// </summary>
    public void RemoveStatus(StatusEffect effect)
    {
        if (ActiveStatuses.ContainsKey(effect))
        {
            ActiveStatuses.Remove(effect);

            // Clean up associated state
            switch (effect)
            {
                case StatusEffect.Raging:
                    IsRaging = false;
                    break;
                case StatusEffect.Stoneskin:
                    DamageAbsorptionPool = 0;
                    break;
                case StatusEffect.Blessed:
                case StatusEffect.Defending:
                case StatusEffect.Protected:
                    if (!HasStatus(StatusEffect.Blessed)) MagicACBonus = 0;
                    break;
            }
        }
    }

    /// <summary>1.3.24: a return from death ends the poison, the bleeding and the burning; every other status stays.</summary>
    internal void ClearWoundsOnRevival()
    {
        Poison = 0;
        PoisonTurns = 0;
        RemoveStatus(StatusEffect.Poisoned);
        RemoveStatus(StatusEffect.Bleeding);
        RemoveStatus(StatusEffect.Burning);
    }

    /// <summary>
    /// Clear all status effects (e.g., after combat)
    /// </summary>
    public void ClearAllStatuses()
    {
        ActiveStatuses.Clear();
        IsRaging = false;
        IsDefending = false;
        HasOceanMemory = false;
        DamageAbsorptionPool = 0;
        MagicACBonus = 0;
        HasBloodlust = false;
        HasStatusImmunity = false;
        StatusImmunityDuration = 0;
    }

    /// <summary>
    /// Get a formatted string of active status effects for display
    /// </summary>
    public string GetStatusDisplayString()
    {
        if (ActiveStatuses.Count == 0) return "";

        var parts = new List<string>();
        foreach (var kvp in ActiveStatuses)
        {
            string shortName = kvp.Key.GetShortName();
            parts.Add($"{shortName}({kvp.Value})");
        }
        return string.Join(" ", parts);
    }
    
    // Constructor to initialize lists
    public Character()
    {
        // Initialize empty lists with capacity - don't pre-fill with default values
        // This prevents confusion between empty slots (Count check) and actual items
        Item = new List<int>(GameConfig.MaxItem);
        ItemType = new List<ObjType>(GameConfig.MaxItem);
        Phrases = new List<string>(6);
        Description = new List<string>(4);

        // Initialize spells array [maxspells][2] - spells need to track known/enabled state
        Spell = new List<List<bool>>();
        for (int i = 0; i < GameConfig.MaxSpells; i++)
        {
            Spell.Add(new List<bool> { false, false });
        }

        // Initialize combat skills with capacity
        Skill = new List<int>(GameConfig.MaxCombat);

        // Initialize medals - these need defaults since we check by index
        Medal = new List<bool>(new bool[20]);
    }
    
    // Helper properties for commonly used calculations
    public bool IsAlive => HP > 0;
    /// <summary>1.3.3 party survival: a story companion or NPC ally at 0 HP inside a fight is Downed, not
    /// dead. It stays in the party until a Rescue lifts it, a finisher ends it, or the fight's end brings
    /// it back up at half HP. Combat only; no save carries it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public AllyLifecycle Lifecycle { get; set; } = AllyLifecycle.Active;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDowned => Lifecycle == AllyLifecycle.Downed;
    public bool IsPlayer => AI == CharacterAI.Human;
    public bool IsNPC => AI == CharacterAI.Computer;
    // v0.65.1: append the optional family surname (set only on the player, via the
    // marriage ceremony). Name2 stays the stable identity key; this is the display layer.
    // v1.2.5: a tamed pet's combat wrapper (IsPet) is named by Pet.Name, stored English; shown through MonsterNames.
    public string DisplayName => IsPet ? MonsterNames.Display(!string.IsNullOrEmpty(Name2) ? Name2 : Name1)
        : IsSleepGuard ? InnLocation.GuardName(null, Name2)
        : string.IsNullOrEmpty(FamilySurname)
        ? (!string.IsNullOrEmpty(Name2) ? Name2 : Name1)
        : $"{(!string.IsNullOrEmpty(Name2) ? Name2 : Name1)} {FamilySurname}";

    /// <summary>1.3.8 wait here: the floor and room an ally was told to wait in, null when it is with the
    /// party. Runtime only, never saved: leaving the floor, leaving the dungeon or ending the session ends it.
    /// A waiting ally keeps its party slot but no fight's list holds it (CombatEngine.PlayerVsMonsters).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public WaitMark? WaitingAt { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsWaiting => WaitingAt != null;

    // TurnsLeft - now just returns TurnCount for backward compatibility (no limits in single-player)
    public int TurnsLeft => TurnCount;
    
    // Combat-related properties
    public long WeaponValue => WeapPow;
    public long ArmorValue => ArmPow;
    public string WeaponName => GetEquippedItemName(RHand); // Right hand weapon
    public string ArmorName => GetEquippedItemName(Body);   // Body armor
    
    // Status properties
    public bool Poisoned => Poison > 0;
    public int PoisonLevel => Poison;
    public bool OnSteroids => SteroidDays > 0;
    public int DrugDays => DrugEffectDays;
    public bool OnDrugs => DrugEffectDays > 0 && ActiveDrug != DrugType.None;
    public bool IsAddicted => Addict >= 25; // Addiction threshold
    
    // Social properties
    public string TeamName => Team;
    public bool IsTeamLeader => CTurf;
    public int Children => Kids;
    
    /// <summary>
    /// Compatibility property that maps to CTurf for API consistency
    /// </summary>
    public bool ControlsTurf 
    { 
        get => CTurf; 
        set => CTurf = value; 
    }
    
    /// <summary>
    /// Compatibility property that maps to TeamPW for API consistency
    /// </summary>
    public string TeamPassword 
    { 
        get => TeamPW; 
        set => TeamPW = value; 
    }
    
    /// <summary>
    /// Compatibility property that maps to TeamRec for API consistency
    /// </summary>
    public int TeamRecord 
    { 
        get => TeamRec; 
        set => TeamRec = value; 
    }
    
    /// <summary>The stored name of the item worn in a slot. v1.2.5: kept as stored, not shown through ItemNames:
    /// CombatEngine's PvP salvage compares it and looks it up by name (EquipmentDatabase.GetByName), and shows
    /// it through ItemNames itself.</summary>
    private string GetEquippedItemName(int itemId)
    {
        if (itemId == 0) return Loc.Get("ui.none");
        // Look up equipment from game data
        var equipment = EquipmentDatabase.GetById(itemId);
        return equipment?.Name ?? Loc.Get("item.unknown_id", itemId);
    }
    
    // Pascal-compatible string access for names
    public string Name => Name2; // Main game name
    public string RealName => Name1; // BBS name
    public string KingName => King ? DisplayName : "";
    
    public DateTime Created { get; set; } = DateTime.Now;

    // Alias American spelling used by some systems
    public long Defense
    {
        get => Defence;
        set => Defence = value;
    }

    // Simplified thievery skill placeholder
    public long Thievery { get; set; }

    // Simple level-up event hook for UI/system code expecting it
    public event Action<Character>? OnLevelUp;

    public void RaiseLevel(int newLevel)
    {
        if (newLevel > Level)
        {
            Level = newLevel;

            // 1.3.18: the class and alignment gains were computed at the previous level.
            // Refresh the level terms in HP and mana before observers and the full refill.
            RecalculateStats();

            // v0.65.6 renewable resurrections: every 10th level restores one lost
            // life (capped at MaxResurrections). Online permadeath mode only --
            // single-player death uses the Veil-of-Death penalty menu and never
            // consults the Resurrections counter. Human players only; NPC teammate
            // leveling goes through separate paths but the gate is defense in depth.
            // RaiseLevel is the single Level++ chokepoint (Level Master manual +
            // CheckAutoLevelUp), so every decade crossing lands here exactly once.
            if (newLevel % 10 == 0
                && AI == CharacterAI.Human
                && UsurperRemake.BBS.DoorMode.IsOnlineMode
                && GameConfig.OnlinePermadeathEnabled
                && Resurrections < Math.Max(1, MaxResurrections))
            {
                Resurrections++;
                PendingResurrectionGrants++;
                UsurperRemake.Systems.DebugLogger.Instance.LogInfo("LIVES",
                    $"{Name2 ?? Name1} regained a resurrection at level {newLevel} ({Resurrections}/{MaxResurrections}).");
            }

            OnLevelUp?.Invoke(this);
        }
    }

    /// <summary>
    /// Returns a CombatModifiers object describing bonuses and abilities granted by this character's class.
    /// The numbers largely mirror classic Usurper balance but are open to tuning.
    /// </summary>
    public CombatModifiers GetClassCombatModifiers()
    {
        return Class switch
        {
            CharacterClass.Warrior => new CombatModifiers { AttackBonus = Level / 5, ExtraAttacks = Math.Min(3, Level / 10) },
            CharacterClass.Assassin => new CombatModifiers { BackstabMultiplier = 3.0f, PoisonChance = 5 },   // 1.3.2: 5 (15 and 10 measured too strong in boss rooms)
            CharacterClass.Barbarian => new CombatModifiers { DamageReduction = 2, RageAvailable = true },
            CharacterClass.Paladin => new CombatModifiers { SmiteCharges = 1 + Level / 10, AuraBonus = 2 },
            CharacterClass.Ranger => new CombatModifiers { RangedBonus = 4, Tracking = true },
            // v0.57.13: Shaman was the only class with no intrinsic combat modifier — totems and
            // weapon enchants were treated as "the kit". After the Tier A enchant nerfs, adding a
            // small +2 flat damage reduction (matches Barbarian's value) keeps the class viable as
            // a melee-caster hybrid and rewards the armor-restriction tradeoff (medium, not light).
            CharacterClass.MysticShaman => new CombatModifiers { DamageReduction = 2 },
            _ => new CombatModifiers()
        };
    }
}

/// <summary>1.2.0: the stats a lasting grant can change (Character.GrantPermanentStat).</summary>
public enum StatKind
{
    Strength, Dexterity, Constitution, Intelligence, Wisdom,
    Charisma, Defence, Stamina, Agility, MaxHP, MaxMana
}

/// <summary>1.2.0: what ends a temporary stat buff: the next rest, or a number of fights.</summary>
public enum StatBuffEnd
{
    Rest, Combats
}

/// <summary>1.2.0: a temporary stat buff (Character.AddTimedStatBuff), applied in RecalculateStats.</summary>
public class TimedStatBuff
{
    public string Source { get; set; } = "";
    public StatKind Stat { get; set; }
    public int Amount { get; set; }
    public StatBuffEnd EndsOn { get; set; }
    public int CombatsLeft { get; set; }
}

/// <summary>
/// Character AI type from Pascal
/// </summary>
public enum CharacterAI
{
    Computer = 'C',
    Human = 'H',
    Civilian = 'N'
}

/// <summary>1.3.3 party survival: an ally's state inside a fight. Dead stays what it was
/// (Companion.IsDead, NPC.IsDead).</summary>
public enum AllyLifecycle
{
    Active,
    Downed
}

/// <summary>
/// Character sex from Pascal (1=male, 2=female)
/// </summary>
public enum CharacterSex
{
    Male = 1,
    Female = 2
}

/// <summary>
/// Character races from Pascal races enum
/// </summary>
public enum CharacterRace
{
    Human,      // change RATING.PAS and VARIOUS.PAS when changing # of races
    Hobbit,
    Elf,
    HalfElf,
    Dwarf,
    Troll,
    Orc,
    Gnome,
    Gnoll,
    Mutant
}

/// <summary>
/// Character classes from Pascal classes enum
/// </summary>
public enum CharacterClass
{
    Alchemist,  // change RATING.PAS and VARIOUS.PAS when changing # of classes
    Assassin,
    Barbarian,  // no special ability
    Bard,       // no special ability
    Cleric,
    Jester,     // no special ability
    Magician,
    Paladin,
    Ranger,     // no special ability
    Sage,
    Warrior,    // no special ability

    // NG+ Prestige Classes (alignment-gated, cycle >= 2)
    Tidesworn,    // Holy alignment — divine tank/healer
    Wavecaller,   // Good alignment — support/buffer
    Cyclebreaker, // Neutral alignment — reality manipulator
    Abysswarden,  // Dark alignment — drain/debuff striker
    Voidreaver,   // Evil alignment — glass cannon / self-sacrifice
    MysticShaman  // Tribal caster — totem summoner / weapon enchanter (Troll/Orc/Gnoll only)
}

/// <summary>
/// NPC class specializations — 2 per base class, 24 total.
/// Players assign these to NPC teammates to change combat AI and stat growth.
/// </summary>
public enum ClassSpecialization
{
    None = 0,

    // Warrior
    Arms,           // DPS — offensive melee
    Protection,     // Tank — defensive, taunt priority

    // Paladin
    Retribution,    // DPS — holy damage
    Holy,           // Healer — aggressive healing
    Guardian,       // Tank — divine shield tank

    // Ranger
    Marksmanship,   // DPS — ranged precision
    Survival,       // Utility — traps, debuffs

    // Assassin
    Subtlety,       // DPS — burst damage
    Toxicology,     // Debuff — poison focus

    // Barbarian
    Berserker,      // DPS — raw damage
    Juggernaut,     // Tank — high HP, taunt

    // Cleric
    Smite,          // DPS — offensive caster
    Restoration,    // Healer — aggressive healing

    // Magician
    Destruction,    // DPS — spell damage
    Arcane,         // Utility — buffs, debuffs

    // Sage
    Elementalist,   // DPS — elemental damage
    Mystic,         // Healer — healing + buffs

    // Bard
    Virtuoso,       // DPS — performance attacks
    Minstrel,       // Healer — song healing

    // Alchemist
    Demolition,     // DPS — bomb damage
    Apothecary,     // Healer — potion healing

    // Jester
    Chaos,          // DPS — random damage
    Trickster,      // Debuff — confusion, weaken

    // Mystic Shaman
    Elemental,      // DPS — elemental totem damage
    Spiritwalker    // Healer — spirit healing
}

/// <summary>
/// Object types from Pascal ObjType enum
/// </summary>
public enum ObjType
{
    Head = 1,
    Body = 2,
    Arms = 3,
    Hands = 4,
    Fingers = 5,
    Legs = 6,
    Feet = 7,
    Waist = 8,
    Neck = 9,
    Face = 10,
    Shield = 11,
    Food = 12,
    Drink = 13,
    Weapon = 14,
    Abody = 15,  // around body
    Magic = 16,
    Potion = 17
}

/// <summary>
/// Disease types from Pascal Cures enum
/// </summary>
public enum Cures
{
    Nothing,
    All,
    Blindness,
    Plague,
    Smallpox,
    Measles,
    Leprosy
}

/// <summary>
/// Drug types available in the game - affects stats temporarily
/// </summary>
public enum DrugType
{
    None = 0,

    // Strength enhancers
    Steroids = 1,           // +Str, +Damage, risk of addiction
    BerserkerRage = 2,      // +Str, +Attack, -Defense, short duration

    // Speed enhancers
    Haste = 10,             // +Agi, +Attacks, -HP drain
    QuickSilver = 11,       // +Dex, +Crit chance

    // Magic enhancers
    ManaBoost = 20,         // +Mana, +Spell power
    ThirdEye = 21,          // +Wis, +Magic resist

    // Defensive
    Ironhide = 30,          // +Con, +Defense, -Agi
    Stoneskin = 31,         // +Armor, -Speed

    // Risky/Addictive
    DarkEssence = 40,       // +All stats briefly, high addiction, crashes hard
    DemonBlood = 41         // +Damage, +Darkness, very addictive
}

/// <summary>
/// Drug system helper - calculates drug effects and manages addiction
/// </summary>
public static class DrugSystem
{
    private static Random _random = new();

    /// <summary>
    /// Apply a drug to a character
    /// </summary>
    public static (bool success, string message) UseDrug(Character character, DrugType drug, int potency = 1)
    {
        if (character.OnDrugs && character.ActiveDrug != DrugType.None)
        {
            // Overdose risk when stacking drugs (v0.41.0)
            if (_random.NextDouble() < GameConfig.DrugOverdoseChance)
            {
                long hpLoss = (long)(character.MaxHP * GameConfig.DrugOverdoseHPLoss);
                character.HP = Math.Max(1, character.HP - hpLoss);
                character.Addict = Math.Min(100, (int)(character.Addict * GameConfig.DrugOverdoseAddictionMultiplier) + 10);
                MentalSystem.ApplyOverdose(character);   // v1.1.15: no high, not counted as a use
                return (false, Loc.Get("drugs.overdose", hpLoss));
            }
            // No overdose — replace current drug
            character.ActiveDrug = DrugType.None;
            character.DrugEffectDays = 0;
        }

        character.ActiveDrug = drug;

        // Duration based on drug type and potency
        character.DrugEffectDays = drug switch
        {
            DrugType.Steroids => 3 + potency,
            DrugType.BerserkerRage => 1,
            DrugType.Haste => 2 + potency,
            DrugType.QuickSilver => 2 + potency,
            DrugType.ManaBoost => 3 + potency,
            DrugType.ThirdEye => 3 + potency,
            DrugType.Ironhide => 2 + potency,
            DrugType.Stoneskin => 2 + potency,
            DrugType.DarkEssence => 1,
            DrugType.DemonBlood => 2,
            _ => 1
        };

        // Drug tolerance — reduces duration with repeated use (v0.41.0)
        int drugKey = (int)drug;
        if (character.DrugTolerance == null)
            character.DrugTolerance = new Dictionary<int, int>();
        if (!character.DrugTolerance.ContainsKey(drugKey))
            character.DrugTolerance[drugKey] = 0;
        character.DrugTolerance[drugKey]++;
        int tolerancePenalty = Math.Min(character.DrugEffectDays - 1, character.DrugTolerance[drugKey] - 1);
        character.DrugEffectDays = Math.Max(1, character.DrugEffectDays - tolerancePenalty);

        // Steroids use separate tracking
        if (drug == DrugType.Steroids)
        {
            character.SteroidDays = character.DrugEffectDays;
        }

        // Addiction risk
        int addictionRisk = GetAddictionRisk(drug);
        if (_random.Next(100) < addictionRisk)
        {
            character.Addict = Math.Min(100, character.Addict + _random.Next(5, 15));
        }

        // v1.1.15: the Mental high (may pass the addiction cap until the drug wears off)
        MentalSystem.ApplyDrugHigh(character, drug, DailySystemManager.Instance.CurrentDay);
        GodDeedSystem.Record(character, GodAct.DrugUse);   // 1.2.0 Temple gods: Light taboo

        return (true, Loc.Get("drugs.taken", GetDrugName(drug)));
    }

    /// <summary>v1.1.15: the drug's display name, the Drug Palace's localized names.</summary>
    public static string GetDrugName(DrugType drug) => drug switch
    {
        DrugType.Steroids => Loc.Get("dark_alley.drug_name_steroids"),
        DrugType.BerserkerRage => Loc.Get("dark_alley.drug_name_berserker"),
        DrugType.Haste => Loc.Get("dark_alley.drug_name_haste"),
        DrugType.QuickSilver => Loc.Get("dark_alley.drug_name_quicksilver"),
        DrugType.ManaBoost => Loc.Get("dark_alley.drug_name_mana_boost"),
        DrugType.ThirdEye => Loc.Get("dark_alley.drug_name_third_eye"),
        DrugType.Ironhide => Loc.Get("dark_alley.drug_name_ironhide"),
        DrugType.Stoneskin => Loc.Get("dark_alley.drug_name_stoneskin"),
        DrugType.DarkEssence => Loc.Get("dark_alley.drug_name_dark_essence"),
        DrugType.DemonBlood => Loc.Get("dark_alley.drug_name_demon_blood"),
        _ => drug.ToString()
    };

    /// <summary>
    /// Get stat bonuses from active drug
    /// </summary>
    public static DrugEffects GetDrugEffects(Character character)
    {
        if (!character.OnDrugs) return new DrugEffects();

        return character.ActiveDrug switch
        {
            DrugType.Steroids => new DrugEffects { StrengthBonus = 20, DamageBonus = 15 },
            DrugType.BerserkerRage => new DrugEffects { StrengthBonus = 30, AttackBonus = 25, DefensePenalty = 20 },
            DrugType.Haste => new DrugEffects { AgilityBonus = 25, ExtraAttacks = 1, HPDrain = 5 },
            DrugType.QuickSilver => new DrugEffects { DexterityBonus = 20, CritBonus = 15 },
            DrugType.ManaBoost => new DrugEffects { ManaBonus = 50, SpellPowerBonus = 20 },
            DrugType.ThirdEye => new DrugEffects { WisdomBonus = 15, MagicResistBonus = 25 },
            DrugType.Ironhide => new DrugEffects { ConstitutionBonus = 25, DefenseBonus = 20, AgilityPenalty = 10 },
            DrugType.Stoneskin => new DrugEffects { ArmorBonus = 30, SpeedPenalty = 15 },
            DrugType.DarkEssence => new DrugEffects { StrengthBonus = 15, AgilityBonus = 15, DexterityBonus = 15, ManaBonus = 25 },
            DrugType.DemonBlood => new DrugEffects { DamageBonus = 25, DarknessBonus = 10 },
            _ => new DrugEffects()
        };
    }

    /// <summary>
    /// Process daily drug effects (withdrawal, duration reduction)
    /// </summary>
    public static string ProcessDailyDrugEffects(Character character)
    {
        var messages = new List<string>();

        // Reduce drug duration
        if (character.DrugEffectDays > 0)
        {
            character.DrugEffectDays--;
            if (character.DrugEffectDays == 0)
            {
                // Check drug type BEFORE clearing it for crash effects
                var expiringDrug = character.ActiveDrug;
                messages.Add(Loc.Get("drugs.worn_off", GetDrugName(expiringDrug)));

                // Crash effects for some drugs
                if (expiringDrug == DrugType.DarkEssence)
                {
                    character.HP = Math.Max(1, character.HP - character.MaxHP / 4);
                    messages.Add(Loc.Get("drugs.dark_essence_crash"));
                }

                character.ActiveDrug = DrugType.None;
            }
        }

        // v1.1.15: the Mental crash once no drug is active (the wear-off above, or a boost left
        // pending), taken from the high the daily reset kept
        if (!character.OnDrugs && character.MentalDrugBoost > 0)
        {
            MentalSystem.ApplyDrugCrash(character);
            messages.Add(Loc.Get("drugs.mental_crash"));
        }

        // Reduce steroid duration
        if (character.SteroidDays > 0)
        {
            character.SteroidDays--;
        }

        // Withdrawal effects for addicts
        if (character.IsAddicted && !character.OnDrugs)
        {
            int withdrawalSeverity = character.Addict / 25; // 1-4 severity

            // Stat penalties during withdrawal
            character.Strength = Math.Max(1, character.Strength - withdrawalSeverity);
            character.Agility = Math.Max(1, character.Agility - withdrawalSeverity);
            MentalSystem.ApplyWithdrawal(character, withdrawalSeverity);   // v1.1.15

            if (withdrawalSeverity >= 2)
            {
                messages.Add(Loc.Get("drugs.withdrawal_shakes"));
            }
            if (withdrawalSeverity >= 3)
            {
                messages.Add(Loc.Get("drugs.withdrawal_agony"));
            }

            // Slow addiction recovery if clean
            if (_random.Next(100) < 20)
            {
                character.Addict = Math.Max(0, character.Addict - 1);
            }
        }

        return string.Join(" ", messages);
    }

    /// <summary>
    /// Get addiction risk percentage for a drug
    /// </summary>
    private static int GetAddictionRisk(DrugType drug)
    {
        return drug switch
        {
            DrugType.Steroids => 15,
            DrugType.BerserkerRage => 10,
            DrugType.Haste => 5,
            DrugType.QuickSilver => 5,
            DrugType.ManaBoost => 3,
            DrugType.ThirdEye => 3,
            DrugType.Ironhide => 5,
            DrugType.Stoneskin => 3,
            DrugType.DarkEssence => 40,
            DrugType.DemonBlood => 50,
            _ => 0
        };
    }
}

/// <summary>
/// Stat effects from drugs
/// </summary>
public class DrugEffects
{
    public int StrengthBonus { get; set; }
    public int AgilityBonus { get; set; }
    public int DexterityBonus { get; set; }
    public int ConstitutionBonus { get; set; }
    public int WisdomBonus { get; set; }
    public int DamageBonus { get; set; }
    public int AttackBonus { get; set; }
    public int DefenseBonus { get; set; }
    public int ArmorBonus { get; set; }
    public int ManaBonus { get; set; }
    public int SpellPowerBonus { get; set; }
    public int CritBonus { get; set; }
    public int MagicResistBonus { get; set; }
    public int ExtraAttacks { get; set; }

    // Penalties
    public int DefensePenalty { get; set; }
    public int AgilityPenalty { get; set; }
    public int SpeedPenalty { get; set; }
    public int HPDrain { get; set; }

    // Special
    public int DarknessBonus { get; set; }
}

/// <summary>
/// Royal Mercenary — hired bodyguard for the king's dungeon party.
/// Stored on the player character. Dismissed when dethroned.
/// </summary>
public class RoyalMercenary
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = ""; // Tank, Healer, DPS, Support
    public CharacterClass Class { get; set; }
    public CharacterSex Sex { get; set; }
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
    public long Healing { get; set; } // Potion count
}

/// <summary>
/// Poison types that Assassins unlock at various levels.
/// Each poison has a unique combat effect when coated on a blade.
/// </summary>
public enum HerbType
{
    None = 0,
    HealingHerb = 1,       // Garden Lv1 — Heals 25% MaxHP
    IronbarkRoot = 2,      // Garden Lv2 — +15% defense for 5 combats
    FirebloomPetal = 3,    // Garden Lv3 — +15% damage for 5 combats
    Swiftthistle = 4,      // Garden Lv4 — +1 extra attack for 3 combats
    StarbloomEssence = 5   // Garden Lv5 — 30% mana + 20% spell damage for 5 combats
}

public static class HerbData
{
    // Localization key stem per herb type (e.g. "healing_herb" -> herb.healing_herb.name/.desc).
    private static string GetLocKey(HerbType type) => type switch
    {
        HerbType.HealingHerb => "healing_herb",
        HerbType.IronbarkRoot => "ironbark_root",
        HerbType.FirebloomPetal => "firebloom_petal",
        HerbType.Swiftthistle => "swiftthistle",
        HerbType.StarbloomEssence => "starbloom_essence",
        _ => "unknown"
    };

    public static string GetName(HerbType type) => type switch
    {
        HerbType.HealingHerb => "Healing Herb",
        HerbType.IronbarkRoot => "Ironbark Root",
        HerbType.FirebloomPetal => "Firebloom Petal",
        HerbType.Swiftthistle => "Swiftthistle",
        HerbType.StarbloomEssence => "Starbloom Essence",
        _ => "Unknown"
    };

    /// <summary>Localized herb name. Falls back to the English GetName value via the loc system.</summary>
    public static string LocName(HerbType type) =>
        UsurperRemake.Systems.Loc.Get($"herb.{GetLocKey(type)}.name");

    public static string GetDescription(HerbType type) => type switch
    {
        HerbType.HealingHerb => $"Heals {(int)(GameConfig.HerbHealPercent * 100)}% of max HP",
        HerbType.IronbarkRoot => $"+{(int)(GameConfig.HerbDefenseBonus * 100)}% defense for {GameConfig.HerbBuffDuration} combats",
        HerbType.FirebloomPetal => $"+{(int)(GameConfig.HerbDamageBonus * 100)}% damage for {GameConfig.HerbBuffDuration} combats",
        HerbType.Swiftthistle => $"+{GameConfig.HerbExtraAttackCount} extra attack for {GameConfig.HerbSwiftDuration} combats",
        HerbType.StarbloomEssence => $"Restores {(int)(GameConfig.HerbManaRestorePercent * 100)}% mana, +{(int)(GameConfig.HerbSpellBonus * 100)}% spell damage for {GameConfig.HerbBuffDuration} combats",
        _ => ""
    };

    /// <summary>Localized herb effect description. Numeric bonuses are passed as format args so the
    /// surrounding prose can be reordered per language. Falls back to English via the loc system.</summary>
    public static string LocDescription(HerbType type)
    {
        string key = $"herb.{GetLocKey(type)}.desc";
        return type switch
        {
            HerbType.HealingHerb => UsurperRemake.Systems.Loc.Get(key, (int)(GameConfig.HerbHealPercent * 100)),
            HerbType.IronbarkRoot => UsurperRemake.Systems.Loc.Get(key, (int)(GameConfig.HerbDefenseBonus * 100), GameConfig.HerbBuffDuration),
            HerbType.FirebloomPetal => UsurperRemake.Systems.Loc.Get(key, (int)(GameConfig.HerbDamageBonus * 100), GameConfig.HerbBuffDuration),
            HerbType.Swiftthistle => UsurperRemake.Systems.Loc.Get(key, GameConfig.HerbExtraAttackCount, GameConfig.HerbSwiftDuration),
            HerbType.StarbloomEssence => UsurperRemake.Systems.Loc.Get(key, (int)(GameConfig.HerbManaRestorePercent * 100), (int)(GameConfig.HerbSpellBonus * 100), GameConfig.HerbBuffDuration),
            _ => ""
        };
    }

    public static string GetColor(HerbType type) => type switch
    {
        HerbType.HealingHerb => "bright_green",
        HerbType.IronbarkRoot => "bright_cyan",
        HerbType.FirebloomPetal => "bright_red",
        HerbType.Swiftthistle => "bright_yellow",
        HerbType.StarbloomEssence => "bright_magenta",
        _ => "white"
    };

    public static int GetGardenLevelRequired(HerbType type) => (int)type;
}

public enum PoisonType
{
    None = 0,
    SerpentVenom = 1,       // Level 5  — +20% attack damage
    NightshadeExtract = 2,  // Level 15 — Applies Sleeping (free opening hit)
    HemlockDraught = 3,     // Level 30 — Weakened + Vulnerable
    SiphoningVenom = 4,     // Level 45 — Lifesteal on player
    WidowsKiss = 5,         // Level 60 — Paralyzed
    Deathbane = 6           // Level 80 — Poisoned + Weakened + 30% damage
}

/// <summary>
/// Static data and helpers for the poison vial system.
/// </summary>
public static class PoisonData
{
    public static int GetUnlockLevel(PoisonType type) => type switch
    {
        PoisonType.SerpentVenom => 5,
        PoisonType.NightshadeExtract => 15,
        PoisonType.HemlockDraught => 30,
        PoisonType.SiphoningVenom => 45,
        PoisonType.WidowsKiss => 60,
        PoisonType.Deathbane => 80,
        _ => 999
    };

    public static string GetName(PoisonType type) => type switch
    {
        PoisonType.SerpentVenom => "Serpent Venom",
        PoisonType.NightshadeExtract => "Nightshade Extract",
        PoisonType.HemlockDraught => "Hemlock Draught",
        PoisonType.SiphoningVenom => "Siphoning Venom",
        PoisonType.WidowsKiss => "Widow's Kiss",
        PoisonType.Deathbane => "Deathbane",
        _ => "None"
    };

    public static string GetDescription(PoisonType type) => type switch
    {
        PoisonType.SerpentVenom => "+20% attack damage for 3 combats",
        PoisonType.NightshadeExtract => "Puts enemy to sleep on first hit (2 rounds)",
        PoisonType.HemlockDraught => "Weakens enemy: -4 STR, +25% damage taken (3 rounds)",
        PoisonType.SiphoningVenom => "Drain life: heal 25% of damage dealt (3 rounds)",
        PoisonType.WidowsKiss => "Paralyzes enemy: skip turns, easier to hit (2 rounds)",
        PoisonType.Deathbane => "Deadly: poison DoT + weaken + 30% damage (2 combats)",
        _ => ""
    };

    public static string GetColor(PoisonType type) => type switch
    {
        PoisonType.SerpentVenom => "green",
        PoisonType.NightshadeExtract => "dark_magenta",
        PoisonType.HemlockDraught => "yellow",
        PoisonType.SiphoningVenom => "bright_red",
        PoisonType.WidowsKiss => "cyan",
        PoisonType.Deathbane => "bright_magenta",
        _ => "white"
    };

    public static int GetCoatingCombats(PoisonType type) => type switch
    {
        PoisonType.SerpentVenom => 3,
        PoisonType.NightshadeExtract => 3,
        PoisonType.HemlockDraught => 3,
        PoisonType.SiphoningVenom => 3,
        PoisonType.WidowsKiss => 2,
        PoisonType.Deathbane => 2,
        _ => 0
    };

    public static List<PoisonType> GetAvailablePoisons(int playerLevel)
    {
        var available = new List<PoisonType>();
        foreach (PoisonType pt in Enum.GetValues(typeof(PoisonType)))
        {
            if (pt != PoisonType.None && playerLevel >= GetUnlockLevel(pt))
                available.Add(pt);
        }
        return available;
    }

    /// <summary>
    /// Whether this poison type grants a damage bonus (vs. applying a status effect).
    /// </summary>
    public static bool HasDamageBonus(PoisonType type) =>
        type == PoisonType.SerpentVenom || type == PoisonType.Deathbane;

    /// <summary>
    /// Get the damage bonus multiplier for this poison type.
    /// </summary>
    public static float GetDamageBonus(PoisonType type) => type switch
    {
        PoisonType.SerpentVenom => GameConfig.PoisonCoatingDamageBonus,
        PoisonType.Deathbane => GameConfig.DeathbaneDamageBonus,
        _ => 0f
    };
}

/// <summary>1.3.6 G4: the two bonus slots of a character in a fight.</summary>
public enum BonusSlot { Attack, Defense }

/// <summary>1.3.6 G4: one timed bonus or penalty on a slot (combat only, not saved).</summary>
public sealed class SlotBonusEntry
{
    public string Source { get; set; } = "";
    public int Value { get; set; }
    /// <summary>Round ends left; 0 means until the next clear.</summary>
    public int Rounds { get; set; }
    // Keep the original duration for display as the combat counter ticks down.
    internal bool WholeFight { get; set; }
}

/// <summary>1.3.8 wait here: where an ally waits (Character.WaitingAt). Runtime only.</summary>
public sealed record WaitMark(int Floor, string RoomId);
