using UsurperRemake.Utils;
using System;
using System.Collections.Generic;

/// <summary>
/// Monster class based directly on Pascal MonsterRec structure from INIT.PAS
/// Maintains compatibility with original Usurper monster system
/// </summary>
public class Monster
{
    // From Pascal MonsterRec structure
    public string Name { get; set; } = "";              // name of creature
    public long WeapNr { get; set; }                    // weapon used, # points to weapon data file
    public long ArmNr { get; set; }                     // armor used, # points to armor data file
    public bool GrabWeap { get; set; }                  // can weapon be taken?
    public bool GrabArm { get; set; }                   // can armor be taken?
    public string Phrase { get; set; } = "";            // intro phrase from monster
    /// <summary>
    /// v1.2.4: when the phrase is localized text, this builds it again in the current language, so a
    /// group member reads the fight's opening line in their own language. Not saved.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    internal Func<string>? PhraseInLanguage;
    // Only a regular dungeon room or wandering pack has this marker. A straggler's level can be lower.
    [System.Text.Json.Serialization.JsonIgnore]
    internal int RoomFloor { get; set; }
    public int MagicRes { get; set; }                   // magic resistance
    public long Strength { get; set; }                  // strength
    public int Defence { get; set; }                    // defence
    public bool WUser { get; set; }                     // weapon user
    public bool AUser { get; set; }                     // armor user
    public long HP { get; set; }                        // hitpoints
    public long Punch { get; set; }                     // punch, temporary battle var
    public bool Poisoned { get; set; }                  // poisoned?, temporary battle var
    // 1.3.6 G8 (X5): poisonous by its own data (CreateMonster's poisoned argument), the one source of the +5 attack;
    // the Poisoned status a hit puts on it adds nothing. Not public: not saved and not in the state dumps.
    internal bool PoisonousByData { get; set; }
    public bool IsBurning { get; set; }                  // burning (fire DoT), temporary battle var
    public int BurnRounds { get; set; } = 0;             // remaining rounds of fire DoT (independent of PoisonRounds)
    public bool Stunned { get; set; }                   // stunned?, temporary battle var
    public bool Distracted { get; set; }                // distracted?, reduced accuracy
    public int DistractedPenalty { get; set; }           // scaled penalty (5 + level/5 + CHA/10)
    public bool Charmed { get; set; }                   // charmed?, may skip attack
    // v1.0.2: how many more rounds the charm lasts. Charming Performance has
    // carried Duration = 3 since it was written, but nothing read it -- Charmed
    // was cleared on the target's very next turn either way, so a level 26
    // ability with a 4-round cooldown delivered one coinflip. 0 means the
    // legacy one-shot behavior, which is what Dominate still wants.
    public int CharmedRounds { get; set; }
    public string Weapon { get; set; } = "";            // name of weapon
    public string Armor { get; set; } = "";             // name of armor
    public bool Disease { get; set; }                   // infected by a disease?
    public int Target { get; set; }                     // target, temporary battle var
    public long WeapPow { get; set; }                   // weapon power
    public long ArmPow { get; set; }                    // armor power
    public int IQ { get; set; }                         // iq
    public int Evil { get; set; }                       // evil (0-100%)
    public byte MagicLevel { get; set; }                // magic level, higher = better magic
    public int Mana { get; set; }                       // mana left
    public int MaxMana { get; set; }                    // max mana
    
    // Monster spells (from Pascal: array[1..global_maxmspells] of boolean)
    public List<bool> Spell { get; set; }               // monster spells
    
    // Additional properties for enhanced functionality
    public int MonsterType { get; set; }                // Type/ID from monster data
    public int DungeonLevel { get; set; }               // What dungeon level this monster appears on
    public bool IsActive { get; set; } = false;        // Is this monster currently active
    public bool IsAlive => HP > 0;                     // Convenience property
    public string Location { get; set; } = "";         // Current location
    public DateTime LastAction { get; set; }           // When monster last acted
    
    // Combat state
    public bool InCombat { get; set; } = false;
    public string CombatTarget { get; set; } = "";
    public int CombatRound { get; set; } = 0;
    
    // Special monster flags
    public bool IsBoss { get; set; } = false;
    public bool IsMiniBoss { get; set; } = false;       // Champion/elite monsters (10% random encounters)
    /// <summary>1.2.8: an elite of a regular dungeon group (MonsterGenerator.PromoteElite). Run time only, never
    /// saved. An elite is not a mini-boss: fear, stun and loot rules treat it as a regular monster.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsElite { get; set; } = false;
    /// <summary>1.2.8: the elite's affixes as MonsterGenerator.EliteAffixIds ids ("frenzied"), the outermost
    /// word of its name first; one, or two from GameConfig.EliteSecondAffixFloor. Empty for every other
    /// monster. Run time only, never saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<string> EliteAffixes { get; set; } = new List<string>();
    /// <summary>1.2.8: the state of an elite's affixes in a fight (UsurperRemake.Systems.EliteAffixes). A
    /// Frenzied elite has had its one Strength rise; a Commanding elite's line has been shown; a Mending
    /// elite may mend again from this round. Run time only, never saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EliteFrenzyUsed { get; set; } = false;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EliteCommandShown { get; set; } = false;
    [System.Text.Json.Serialization.JsonIgnore]
    public int EliteMendReadyRound { get; set; } = 0;
    public bool IsUnique { get; set; } = false;
    public bool CanSpeak { get; set; } = false;         // From Pascal mon_talk setting
    public bool IsProperName { get; set; } = false;     // Named NPCs (no "The" prefix)
    public bool CallerPaysReward { get; set; } = false; // 1.2.8: the caller pays a flat reward; the engine pays no XP, gold or loot

    /// <summary>
    /// Returns name with appropriate article: "The Drake" for generic monsters, "Dahlia Coldstream" for named NPCs
    /// v1.2.4: a name that already starts with "The" ("The First Wave") gets no second article.
    /// The article is the same English "The" in every language.
    /// </summary>
    public string TheNameOrName => IsProperName || Name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? Name : $"The {Name}";

    // Taunt mechanic — forced targeting
    public string? TauntedBy { get; set; }              // DisplayName of character who taunted this monster
    public int TauntRoundsLeft { get; set; }            // Rounds remaining (decremented each monster round)
    public int TauntStickChance { get; set; } = 100;    // 0-100 chance per round that the taunt actually forces target. 100 = hard taunt (basic [T] action, Eternal Vigil). 75 = soft AoE class-ability taunt — keeps the tank threatening without making them an absolute aggro lock for the whole duration.
    
    // Additional properties for API compatibility
    public int Armour { get; set; }
    public int Special { get; set; }
    public int Undead { get; set; }
    
    // Additional properties for API compatibility
    public string WeaponName { get; set; } = "";
    public int WeaponId { get; set; }
    public string ArmorName { get; set; } = "";
    public int ArmorId { get; set; }
    public int Level { get; set; } = 1;
    
    // Combat properties
    public long WeaponPower { get; set; }       // Weapon power (settable)
    public long Gold { get; set; }              // Gold carried by monster
    public bool CanGrabWeapon { get; set; } = false;  // Can steal weapons
    public bool CanGrabArmor { get; set; } = false;   // Can steal armor
    
    // Additional missing properties for API compatibility
    public long Experience { get; set; }        // Experience points given when defeated
    public long ArmorPower { get; set; }        // Armor power (settable)
    public long MaxHP { get; set; }             // Maximum hit points
    
    // Simple status counters for combat effects
    public int PoisonRounds { get; set; } = 0;
    public int StunRounds { get; set; } = 0;
    public int WeakenRounds { get; set; } = 0;

    // Spell effect status flags
    public bool IsSleeping { get; set; } = false;
    public int SleepDuration { get; set; } = 0;
    public bool IsFeared { get; set; } = false;
    public int FearDuration { get; set; } = 0;
    public bool IsStunned { get; set; } = false;
    public int StunDuration { get; set; } = 0;
    public int StunImmunityRounds { get; set; } = 0;  // Prevents re-stun immediately after recovery

    // v0.61.2 (player report: "The monster becoming incorporeal combat ability
    // doesn't really have any effect"). Pre-fix, Incorporeal / Phase / PhaseShift
    // / TreeMeld / Vanish / Flight / Invisibility set AvoidAllDamage or EvasionBonus on
    // the per-call AbilityResult, but nothing in CombatEngine ever read those flags --
    // the buffs were strictly cosmetic flavor text. EvasionRounds + EvasionMissChance
    // persist the buff onto the monster so player attacks during the buff window can
    // miss. EvasionRounds ticks down once per monster-action cycle (same place as
    // WeakenRounds--), so a 2-round buff covers the player's next 2 swings.
    public int EvasionRounds { get; set; } = 0;
    public int EvasionMissChance { get; set; } = 0;  // 0-100 percent

    // 1.3.2: the Thorns ability persists on the monster as the evasion buff does. While ThornsRounds
    // is above 0, a melee hit on the monster costs the attacker ThornsPercent of the damage it dealt
    // (at least 1, never below 1 HP); spells and ranged hits are exempt. ThornsRounds counts down once
    // per monster-action cycle. In memory only, not saved.
    public int ThornsRounds { get; set; } = 0;
    public int ThornsPercent { get; set; } = 0;  // 0-100 percent

    // 1.3.4: the Cyclebreaker's Probability Shift. While ProbabilityShiftActive is set the monster's
    // attacks never crit, and an attack that hit misses 30 percent of the time. ProbabilityShiftRounds
    // counts down once a round at the monster's first action, which sets ProbabilityShiftActive for
    // that round's attacks. In memory only, not saved. Internal: engine state, not part of the
    // monster's public shape.
    internal int ProbabilityShiftRounds { get; set; } = 0;
    internal bool ProbabilityShiftActive { get; set; } = false;

    // 1.3.6 G11 (rule 4): Prison Warden's Command. While DominatedRounds is above 0 the monster's attack power and every
    // defence value a hit takes off are cut by DominatedCutPercent (50, or 25 on a boss or a mini boss); no base stat is
    // edited. It counts down once a round at the round's end, so a cast covers the monster's attacks and the party's
    // hits of its own round and the next two. A recast sets the rounds and the cut again; it never compounds. In memory
    // only, not saved; internal, as Probability Shift's.
    [System.Text.Json.Serialization.JsonIgnore]
    internal int DominatedRounds { get; set; } = 0;
    [System.Text.Json.Serialization.JsonIgnore]
    internal int DominatedCutPercent { get; set; } = 0;

    private long DominatedCut(long value) =>
        DominatedRounds > 0 && DominatedCutPercent > 0 ? value - value * DominatedCutPercent / 100 : value;

    // v0.60.0 stun-lock audit: diminishing-returns tracking. Each successful stun
    // application increments RecentStunCount and resets RoundsSinceLastStun. The
    // DR window in GameConfig.StunDRWindowRounds gradually decays the count back to
    // zero so stuns are usable again after the monster has had a few free turns.
    // CombatEngine.TryStunMonster reads these fields to scale duration (1st = 100%,
    // 2nd = 50%, 3rd = 25%, 4th+ = full immunity until the window resets).
    public int RecentStunCount { get; set; } = 0;
    public int RoundsSinceLastStun { get; set; } = 0;

    // v1.1.15: the shared hold budget. Every hold that lands this fight (stun, web, freeze,
    // sleep) counts here; it never decays, so CombatEngine.TryHoldMonster gives a freeze or
    // sleep full, half, then quarter duration, and after three holds the monster is immune
    // to them for the rest of the fight.
    public int HoldsThisFight { get; set; } = 0;

    /// <summary>v1.1.15: held in any way (stun, web, freeze, sleep); no new hold lands on top.</summary>
    public bool IsHeld => IsStunned || Stunned || StunRounds > 0 || IsFrozen || IsSleeping;
    public bool IsSlowed { get; set; } = false;
    public int SlowDuration { get; set; } = 0;

    // v1.1.15: Slumber Mist. The HP the monster had when the slumber landed; any damage since
    // (a hit or a damage over time tick) wakes it at its next turn. -1 when no slumber is on it.
    public long SlumberHpMark { get; set; } = -1;

    // v1.1.15: Psychic Scream. Distracted is spent on the next attack roll; while DistractedRounds
    // is above 0 it is armed again once a round with DistractedRoundsPenalty.
    public int DistractedRounds { get; set; } = 0;
    public int DistractedRoundsPenalty { get; set; } = 0;

    // Ability-applied status effects
    public bool IsMarked { get; set; } = false;        // Marked for death/hunt - takes bonus damage
    public int MarkedDuration { get; set; } = 0;
    public int MarkedBonusPercent { get; set; } = 0;  // v1.1.15: set at cast by a Sage mark; 0 means the usual GameConfig.MarkedBonusPercent. Combat only, never saved.
    public bool IsFrozen { get; set; } = false;         // Frozen solid - cannot act
    public int FrozenDuration { get; set; } = 0;
    public long PowerSurgeStrength { get; set; } = 0;   // v1.1.10: Strength a boss's power surge added, taken back when it ends
    public int PowerSurgeRounds { get; set; } = 0;      // v1.1.10: boss rounds the surge has left
    public long PowerSurgeBase { get; set; } = 0;       // v1.1.10: Strength when the surge began, to take it back in proportion
    public bool PowerSurgeTickedThisRound { get; set; } // v1.1.10: the surge counts down once a round, on every path
    public bool IsConfused { get; set; } = false;       // Confused - may skip or hit self
    public int ConfusedDuration { get; set; } = 0;

    public bool IsCorroded { get; set; } = false;       // Armor corroded — reduced defence
    public int CorrodedDuration { get; set; } = 0;

    // v0.57.2 — Abysswarden Corrupting Touch DoT. Separate from standard Poisoned so it can
    // heal the caster each tick (per the ability description "Each tick heals you"). Previously
    // the handler tried to hack this with the generic Lifesteal status, which only fires on
    // ATTACKS — so the player saw healing only when they hit the target, not when the DoT ticked.
    public int CorruptingDotRounds { get; set; } = 0;
    public long CorruptingDotTickDamage { get; set; } = 0;

    // 1.3.6: weapon poison over time, set by a poison weapon's proc: the rounds left and the damage of each tick. A
    // state of its own, never the 3 to 5 percent max-HP Poisoned status (PoisonRounds); both can tick on one monster.
    // Internal: the fixture tests list every public Monster property by reflection.
    internal int EnchantPoisonRounds { get; set; } = 0;
    internal long EnchantPoisonTick { get; set; } = 0;

    // Boss end-game party mechanics (v0.52.1)
    public bool IsChanneling { get; set; } = false;        // Boss is charging a devastating ability
    public int ChannelingRoundsLeft { get; set; } = 0;     // Rounds until channel completes
    public string ChannelingAbilityName { get; set; } = ""; // Name of ability being channeled
    public bool IsPhysicalImmune { get; set; } = false;    // Immune to physical damage (phase mechanic)
    public bool IsMagicalImmune { get; set; } = false;     // Immune to magical damage (phase mechanic)
    public int PhaseImmunityRounds { get; set; } = 0;      // Rounds remaining for phase immunity
    public bool IsEnraged { get; set; } = false;           // Boss enrage timer expired — stats doubled
    /// <summary>1.3.2: what the boss enrage (CombatEngine.CheckBossEnrage) changed, so Dispel Evil can take it back:
    /// Strength and Defence before and after it, and the attacks it added. Dispel scales the current values by
    /// before over after, so a cut landed while enraged keeps its share. Combat only, never saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EnrageHeld { get; set; } = false;
    [System.Text.Json.Serialization.JsonIgnore]
    public long EnrageStrengthBefore { get; set; } = 0;
    [System.Text.Json.Serialization.JsonIgnore]
    public long EnrageStrengthAfter { get; set; } = 0;
    [System.Text.Json.Serialization.JsonIgnore]
    public int EnrageDefenceBefore { get; set; } = 0;
    [System.Text.Json.Serialization.JsonIgnore]
    public int EnrageDefenceAfter { get; set; } = 0;
    [System.Text.Json.Serialization.JsonIgnore]
    public int EnrageExtraAttacks { get; set; } = 0;

    // Per-round status tick tracking — prevents boss multi-attacks from ticking statuses multiple times
    public bool StatusTickedThisRound { get; set; } = false;
    // A hold can expire when its first attack is skipped. Later attacks
    // in that same round are still lost, even after the counter reaches zero.
    internal bool HeldThisRound { get; set; }

    // Ability use tracking to prevent infinite stacking
    public bool HasHardenedArmor { get; set; } = false;
    public bool HasEnraged { get; set; } = false;
    public bool HasUsedBackstab { get; set; } = false;
    public bool HasUsedCriticalStrike { get; set; } = false;   // v1.1.14: a goblin's Critical Strike is once per fight

    // Conversion/Charm effects
    public bool Fled { get; set; } = false;           // Monster has fled from combat
    public bool IsFriendly { get; set; } = false;     // Monster is temporarily friendly (pacified/charmed)
    public bool IsConverted { get; set; } = false;    // Monster is fully converted to fight for player

    // Monster classification
    public MonsterClass MonsterClass { get; set; } = MonsterClass.Normal;

    // Enhanced monster family system properties
    public string FamilyName { get; set; } = "";            // Monster family (Goblinoid, Undead, etc.)
    /// <summary>1.3.11 (N6): the family the picture is drawn from when it is not the monster's own; a floor boss carries its theme's, since its name is the theme's and its family was drawn for its level. Draws nothing else: no rule reads it.</summary>
    internal string ArtFamily { get; set; } = "";
    internal string ArtFamilyName => string.IsNullOrEmpty(ArtFamily) ? FamilyName : ArtFamily;
    [System.Text.Json.Serialization.JsonIgnore]
    public UsurperRemake.Systems.OldGodType? OldGod { get; set; }   // 1.2.0: the Old God this boss is (OldGodBossSystem), for the Old Gods link; run time only
    public string TierName { get; set; } = "";              // Tier name (Goblin, Hobgoblin, etc.)
    public string MonsterColor { get; set; } = "white";     // Color for display
    public string AttackType { get; set; } = "physical";    // Attack type (physical, fire, poison, etc.)
    public List<string> SpecialAbilities { get; set; } = new List<string>();  // Special abilities
    /// <summary>1.2.8: tier-1 signature abilities (MonsterFamilies.MonsterTier.SignatureAbilities). Read only by
    /// MonsterTactics, from monster level 3 and while GameConfig.MonsterTacticsEnabled is on.</summary>
    public List<string> SignatureAbilities { get; set; } = new List<string>();

    /// <summary>
    /// Constructor for creating a monster
    /// </summary>
    public Monster()
    {
        // Initialize spells list
        Spell = new List<bool>(new bool[GameConfig.MaxMSpells]);
        LastAction = DateTime.Now;
        SpecialAbilities = new List<string>();
    }
    
    /// <summary>
    /// Create monster from Pascal data - matches Create_Monster procedure
    /// </summary>
    public static Monster CreateMonster(int nr, string name, long hps, long strength, long defence,
        string phrase, bool grabweap, bool grabarm, string weapon, string armor,
        bool poisoned, bool disease, long punch, long armpow, long weappow)
    {
        var monster = new Monster
        {
            MonsterType = nr,
            Level = Math.Max(1, nr),  // Set Level from nr parameter (used for display)
            Name = name,
            HP = hps,
            MaxHP = hps,  // Set MaxHP to initial HP
            Strength = strength,
            Defence = (int)defence,
            Phrase = phrase,
            GrabWeap = grabweap,
            GrabArm = grabarm,
            Weapon = weapon,
            Armor = armor,
            Poisoned = poisoned,
            PoisonousByData = poisoned,
            Disease = disease,
            Punch = punch,
            ArmPow = armpow,
            WeapPow = weappow,
            IsActive = true
        };
        
        // Set derived properties
        monster.WUser = !string.IsNullOrEmpty(weapon);
        monster.AUser = !string.IsNullOrEmpty(armor);
        monster.CanSpeak = GameConfig.MonsterTalk; // From config
        
        // Generate other stats based on monster type
        monster.GenerateMonsterStats(nr);
        
        return monster;
    }
    
    /// <summary>
    /// Generate additional monster stats based on type
    /// </summary>
    private void GenerateMonsterStats(int monsterType)
    {
        // Scale intelligence (used for initiative) so early monsters do not consistently
        // ambush new players.  We keep high-level IQ the same but drastically lower
        // values for the first few dungeon tiers.
        IQ = monsterType switch
        {
            <= 3 => Random.Shared.Next(4, 9),        // Very low-level monsters (goblins, rats…)
            <= 5 => Random.Shared.Next(8, 15),       // Low-level monsters
            <= 10 => Random.Shared.Next(20, 41),     // Mid-level monsters
            <= 15 => Random.Shared.Next(40, 61),     // High-level monsters
            _ => Random.Shared.Next(60, 81)          // Boss monsters
        };
        
        // Set evil rating
        Evil = monsterType switch
        {
            <= 3 => Random.Shared.Next(20, 51),      // Neutral creatures
            <= 8 => Random.Shared.Next(50, 81),      // Somewhat evil
            _ => Random.Shared.Next(80, 101)          // Very evil
        };
        
        // Set magic resistance
        MagicRes = monsterType / 2 + Random.Shared.Next(0, 21);
        
        // Set magic level and mana for spell-casting monsters
        if (monsterType >= 8)
        {
            MagicLevel = (byte)Random.Shared.Next(1, 7);
            MaxMana = monsterType * 5 + Random.Shared.Next(10, 31);
            Mana = MaxMana;
            
            // Give some spells to magical monsters
            for (int i = 0; i < Math.Min((int)MagicLevel, GameConfig.MaxMSpells); i++)
            {
                if ((float)Random.Shared.NextDouble() < 0.6f) // 60% chance per spell
                {
                    Spell[i] = true;
                }
            }
        }
        
        // Set dungeon level appearance
        DungeonLevel = Math.Max(1, (monsterType / 3) + Random.Shared.Next(-1, 3));
        
        // Check for elite status based on name (for legacy monsters)
        // Note: MonsterGenerator sets IsBoss directly and applies boss multipliers in CalculateMonsterStats
        // Only actual floor bosses in boss rooms should have IsBoss = true
        // Champions, elites, and mini-bosses use IsMiniBoss instead
        if (Name.ToLower().Contains("boss") || Name.ToLower().Contains("lord"))
        {
            IsMiniBoss = true;  // These are elite encounters, not actual floor bosses
            HP = (long)(HP * 1.5f);  // Elites get more HP
            MaxHP = HP;  // Update MaxHP to match boosted HP
            Strength = (long)(Strength * 1.2f);
        }

        // Check for unique status (uniques are special but still not floor bosses)
        if (Name.ToLower().Contains("death knight") || Name.ToLower().Contains("supreme"))
        {
            IsUnique = true;
            IsMiniBoss = true;  // Uniques are elite encounters, not floor bosses
        }
        
        // Reduce the raw punch/extra damage for the weakest ranks so they hit lighter
        if (monsterType <= 3)
        {
            Punch = Math.Max(0, Punch / 2);
            WeapPow = Math.Max(0, WeapPow - 1);
        }

        // Set experience and gold rewards (CRITICAL - without this, monsters give 0 XP/gold!)
        Experience = GetExperienceReward();
        Gold = GetGoldReward();
    }
    
    /// <summary>
    /// Get monster's intro phrase (Pascal compatible)
    /// </summary>
    public string GetIntroPhrase()
    {
        if (!CanSpeak || string.IsNullOrEmpty(Phrase))
        {
            return ""; // Silent monsters
        }
        
        // Special handling for unique monsters
        if (Name.ToLower().Contains("seth able"))
        {
            var phrases = new[]
            {
                "You lookin' at me funny?!",
                "*hiccup* Want to fight?",
                "I can take anyone in this place!"
            };
            return phrases[Random.Shared.Next(0, phrases.Length)];
        }
        
        return Phrase;
    }
    
    /// <summary>
    /// Calculate monster's total attack power (Pascal compatible)
    /// </summary>
    public long GetAttackPower()
    {
        long attack = Strength + WeapPow + Punch;

        // Add bonus for boss monsters (mini-boss stats are already boosted 1.5x during generation)
        if (IsBoss)
        {
            attack = (long)(attack * 1.3f);
        }

        // Add poison damage if poisonous by its own data (1.3.6 G8: never from the Poisoned status a hit puts on it)
        if (PoisonousByData)
        {
            attack += 5;
        }

        // v0.57.1 — Weaken debuff reduces effective attack by 30% for the duration.
        // Previously the "weaken" handler mutated base Strength directly (permanent, never restored).
        // Now it's a transient read on WeakenRounds > 0 so the debuff self-expires with the counter.
        if (WeakenRounds > 0)
        {
            attack = (long)(attack * 0.70f);
        }

        attack = DominatedCut(attack);   // 1.3.6 G11 (rule 4): Prison Warden's Command, timed

        return Math.Max(1, attack);
    }

    /// <summary>
    /// Calculate monster's total defense power (Pascal compatible)
    /// </summary>
    public long GetDefensePower()
    {
        long defense = Defence + ArmPow;

        // Add bonus for boss monsters
        if (IsBoss)
        {
            defense = (long)(defense * 1.2f);
        }
        else if (IsMiniBoss)
        {
            defense = (long)(defense * 1.1f);  // Mini-bosses get 10% defense bonus
        }

        // v0.57.1 — Weaken debuff reduces effective defense by 20% for the duration.
        defense = WeakenDefenceCut(defense);

        return Math.Max(0, defense);
    }

    /// <summary>
    /// 1.3.6 G8 (Q4): the Weaken status's defence cut, 20 percent off a defence value while WeakenRounds > 0. Every
    /// live hit path that takes the monster's Defence or ArmPow off a hit applies it once to what it reads.
    /// 1.3.6 G11 (rule 4): Prison Warden's Command's timed cut is read here too, after Weaken's, so it reaches the same
    /// hit paths.
    /// </summary>
    public long WeakenDefenceCut(long defence) => DominatedCut(WeakenRounds > 0 ? (long)(defence * 0.80f) : defence);
    
    /// <summary>
    /// Take damage (Pascal compatible)
    /// </summary>
    public void TakeDamage(long damage)
    {
        var actualDamage = Math.Max(1, damage - GetDefensePower());
        HP = Math.Max(0, HP - actualDamage);
        
        if (HP <= 0)
        {
            Die();
        }
    }
    
    /// <summary>
    /// Monster dies
    /// </summary>
    private void Die()
    {
        IsActive = false;
        InCombat = false;
        CombatTarget = "";
    }
    
    /// <summary>
    /// Get maximum HP for this monster type
    /// </summary>
    private long GetMaxHP()
    {
        // Calculate based on monster type and stats
        return Strength * 2 + (MonsterType * 10);
    }
    
    /// <summary>
    /// Monster AI decision making (simplified)
    /// </summary>
    public MonsterAction DecideAction(Character target)
    {
        if (!IsAlive)
        {
            return new MonsterAction { Type = MonsterActionType.Death };
        }
        
        // If low on HP and can heal, try to heal
        if (HP < GetMaxHP() / 3 && Mana >= 5 && Spell[0] && (float)Random.Shared.NextDouble() < 0.7f)
        {
            return new MonsterAction { Type = MonsterActionType.CastSpell, SpellIndex = 0 };
        }
        
        // If has offensive spells and mana, sometimes cast spells
        if (Mana >= 10 && MagicLevel > 0 && (float)Random.Shared.NextDouble() < 0.3f)
        {
            for (int i = 1; i < Spell.Count; i++)
            {
                if (Spell[i])
                {
                    return new MonsterAction { Type = MonsterActionType.CastSpell, SpellIndex = i };
                }
            }
        }
        
        // Otherwise, attack
        return new MonsterAction { Type = MonsterActionType.Attack };
    }
    
    /// <summary>
    /// Get experience reward for defeating this monster
    /// Scaled to match the XP requirement curve (level^2.0 * 50)
    /// Difficulty and the sysop multiplier are applied at the win, not here
    /// </summary>
    public long GetExperienceReward()
    {
        // Base XP scales with monster level using level^1.5 curve
        // This matches the progression curve and makes grinding reasonable
        int level = Math.Max(1, Level > 0 ? Level : MonsterType);
        long baseExp = (long)(Math.Pow(level, 1.5) * 15);

        // Add bonus for monster stats (smaller component)
        baseExp += (Strength + Defence + WeapPow + ArmPow) / 8;

        if (IsBoss)
        {
            baseExp = (long)(baseExp * 4.2);  // Floor bosses give 4.2x XP (v0.56.1: 3x -> 4.2x for +40% to match difficulty bump)
        }
        else if (IsMiniBoss)
        {
            baseExp = (long)(baseExp * 1.8);  // Champions give 1.8x XP (v0.56.1: 1.5x -> 1.8x for +20% to match tougher fights)
        }

        if (IsUnique)
        {
            baseExp *= 5;
        }

        return Math.Max(15, baseExp);
    }
    
    /// <summary>
    /// Get gold reward for defeating this monster
    /// Scaled to provide meaningful gold progression through endgame
    /// Formula: (level^1.5) * 12 + random(10, 50)
    /// This provides gold that scales with equipment costs across all 100 levels
    /// Difficulty and the sysop multiplier are applied at the win, not here
    /// </summary>
    public long GetGoldReward()
    {
        // Gold scales with level using level^1.5 curve up to Lv.50, then linear above.
        // Pre-tune: level^1.5 * 12 produced ~4,300g at L50, ~12,000g at L100. Combined
        // with multi-monster combat (5-monster fight = 5x), Blood Moon (3x), team-up
        // bonuses, and party-of-NPCs grinding, the gold rate let players hit major
        // sinks (Reinforced Door 250k, full HQ upgrade ~375k) in a single sitting.
        // Halving the base coefficient (12 -> 6) plus soft-capping above L50 brings
        // the rate down to a "should think about purchases" level without affecting
        // existing hoarded gold.
        int level = Math.Max(1, Level > 0 ? Level : MonsterType);
        long baseGold;
        if (level <= 50)
        {
            baseGold = (long)(Math.Pow(level, 1.5) * 6) + Random.Shared.Next(10, 51);
        }
        else
        {
            // Linear above L50: pivot from the L50 value (~2,121) and add a fixed
            // increment per level instead of accelerating quadratically. Lands at
            // L100 ~= 4,000g/kill (was 12,000g/kill).
            const double L50Anchor = 2121.0;        // ~Math.Pow(50, 1.5) * 6
            const double PerLevelAboveCap = 38.0;   // chosen so L100 ~= 4,000
            baseGold = (long)(L50Anchor + (level - 50) * PerLevelAboveCap) + Random.Shared.Next(10, 51);
        }

        if (IsBoss)
        {
            baseGold = (long)(baseGold * 4.2);  // Floor bosses give 4.2x gold (v0.56.1: 3x -> 4.2x)
        }
        else if (IsMiniBoss)
        {
            baseGold = (long)(baseGold * 1.8);  // Champions give 1.8x gold (v0.56.1: 1.5x -> 1.8x)
        }

        if (IsUnique)
        {
            baseGold *= 5; // Unique = 5x gold (stacks with boss)
        }

        return Math.Max(10, baseGold);
    }
    
    /// <summary>
    /// Get display information for terminal
    /// </summary>
    public string GetDisplayInfo()
    {
        // v1.2.5: the name through MonsterNames and the line and its tags through keys, in the reader's language
        var status = "";
        if (IsBoss) status += Tag("monster.tag_boss");
        else if (IsMiniBoss) status += Tag("monster.tag_champion");
        if (IsUnique) status += Tag("monster.tag_unique");
        if (Poisoned) status += Tag("monster.tag_poisoned");
        if (Disease) status += Tag("monster.tag_diseased");

        return UsurperRemake.Systems.Loc.Get("monster.display_info", UsurperRemake.Systems.MonsterNames.Display(this), Level, HP, status);

        static string Tag(string key) => " [" + UsurperRemake.Systems.Loc.Get(key) + "]";
    }
    
    /// <summary>
    /// Reset monster for reuse (Pascal monster recycling)
    /// </summary>
    public void Reset()
    {
        IsActive = false;
        InCombat = false;
        CombatTarget = "";
        CombatRound = 0;
        Poisoned = false;
        IsBurning = false;
        BurnRounds = 0;
        CorruptingDotRounds = 0;
        CorruptingDotTickDamage = 0;
        Disease = false;
        Target = 0;
        Punch = 0;
        Mana = MaxMana;
        LastAction = DateTime.Now;
    }
}

/// <summary>
/// Monster action for AI
/// </summary>
public class MonsterAction
{
    public MonsterActionType Type { get; set; }
    public int SpellIndex { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>
/// Types of actions a monster can take
/// </summary>
public enum MonsterActionType
{
    Attack,
    CastSpell,
    Defend,
    Flee,
    Death
}

/// <summary>
/// Monster classification for type-specific mechanics
/// </summary>
public enum MonsterClass
{
    Normal = 0,         // Standard creatures (goblins, orcs, etc.)
    Beast = 1,          // Animals and beasts
    Undead = 2,         // Zombies, skeletons, vampires
    Demon = 3,          // Demons and devils
    Elemental = 4,      // Fire/Ice/Earth/Air elementals
    Dragon = 5,         // Dragons and dragonkin
    Humanoid = 6,       // Human-like creatures
    Construct = 7,      // Golems, animated objects
    Plant = 8,          // Plant creatures
    Aberration = 9      // Bizarre otherworldly creatures
} 
