using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Complete Pascal-compatible spell system
/// Handles all spell mechanics from SPELLSU.PAS and CAST.PAS
/// Spells are learned automatically by class and level
/// </summary>
public static class SpellSystem
{
    /// <summary>
    /// Spell casting result
    /// </summary>
    public class SpellResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public int Damage { get; set; }
        public int Healing { get; set; }
        public string SpecialEffect { get; set; } = "";
        public int ProtectionBonus { get; set; }
        public int AttackBonus { get; set; }
        public bool IsMultiTarget { get; set; }
        public int Duration { get; set; } // Combat rounds
        public int ManaCost { get; set; }

        // D20 Training System additions
        public string RollInfo { get; set; } = "";           // Roll details for display
        public float ProficiencyMultiplier { get; set; } = 1.0f;  // Effect power multiplier
        public bool SkillImproved { get; set; }              // Did skill level up?
        public string NewProficiencyLevel { get; set; } = ""; // New level name if improved

        // v1.2.5: the cast's parts as data, so no reader matches the shown (localized) text
        public bool IsCriticalCast { get; set; }             // the roll was a critical success
        public string CastLine { get; set; } = "";           // the incantation line (and the critical tag), without the effect
        public bool CooldownBlocked { get; set; }            // the spell was still recovering; nothing was cast

        // Preserve the complete spell result for other readers. On a pure heal, combat
        // reports each recipient and the actual HP gain after bonuses and the cap.
        internal string BeforeApplication => Success && Healing > 0 && Damage == 0 && ProtectionBonus == 0
            && string.IsNullOrEmpty(SpecialEffect) && CastLine.Length > 0 ? CastLine : Message;
    }
    
    /// <summary>
    /// Spell information
    /// </summary>
    public class SpellInfo
    {
        public int Level { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public int ManaCost { get; set; }
        public int LevelRequired { get; set; }
        public string MagicWords { get; set; } = "";
        public bool IsMultiTarget { get; set; }
        public string SpellType { get; set; } = ""; // Attack, Heal, Buff, Debuff
        
        public SpellInfo(int level, string name, string description, int manaCost, int levelRequired, string magicWords, bool isMultiTarget = false, string spellType = "")
        {
            Level = level;
            Name = name;
            Description = description;
            ManaCost = manaCost;
            LevelRequired = levelRequired;
            MagicWords = magicWords;
            IsMultiTarget = isMultiTarget;
            SpellType = spellType;
            DefaultName = name;
            DefaultDescription = description;
        }

        // v1.1.15: Name stays the English identifier (disabled-spell lists, overrides, code checks).
        // What the player sees comes from spell.<class>.<level>.name / .desc when that key exists
        // and the name or description was not overridden by the server.
        public string DefaultName { get; }
        public string DefaultDescription { get; }
        public string LocKeyBase { get; set; } = "";

        public string DisplayName =>
            LocKeyBase.Length > 0 && Name == DefaultName && Loc.Has(LocKeyBase + ".name") ? Loc.Get(LocKeyBase + ".name") : Name;

        public string DisplayDescription =>
            LocKeyBase.Length > 0 && Description == DefaultDescription && Loc.Has(LocKeyBase + ".desc") ? Loc.Get(LocKeyBase + ".desc") : Description;
    }

    /// <summary>
    /// v1.2.5: a spell message as screen rows: each of its lines wrapped at `width` columns (whole words),
    /// keeping the line's indent. A line that fits is one row, unchanged.
    /// </summary>
    internal static List<string> MessageRows(string message, int width = 79)
    {
        var rows = new List<string>();
        foreach (var line in (message ?? "").Split('\n'))
        {
            string body = line.TrimStart(' ');
            string indent = line.Substring(0, line.Length - body.Length);
            foreach (var row in CombatMessages.Rows(body, Math.Max(20, width - indent.Length)))
                rows.Add(indent + row);
        }
        return rows;
    }

    static SpellSystem()
    {
        foreach (var cls in SpellBook)
            foreach (var spell in cls.Value)
                spell.Value.LocKeyBase = $"spell.{cls.Key.ToString().ToLowerInvariant()}.{spell.Key}";
    }
    
    // Expanded spell system - 25 spells per class spread across 100 levels
    // Thematically based on game lore: Old Gods, Ocean Philosophy, The Sundering
    private static readonly Dictionary<CharacterClass, Dictionary<int, SpellInfo>> SpellBook = new()
    {
        // ═══════════════════════════════════════════════════════════════════════════════
        // CLERIC SPELLS - Divine magic, healing, holy power
        // Themed around the New Pantheon and Light vs Shadow conflict
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Cleric] = new Dictionary<int, SpellInfo>
        {
            // --- EARLY TIER (Levels 1-25) - Basic Divine Magic ---
            [1] = new SpellInfo(1, "Cure Light", "A gentle prayer heals minor wounds. Effect: 12-22 hp, scales with WIS. Duration: 1 turn.", 5, 1, "Sularahamasturie", false, "Heal"),
            [2] = new SpellInfo(2, "Divine Shield", "Call upon the gods for protection. Protection: +8, scales with level and INT. Duration: whole fight.", 8, 2, "Exmaddurie", false, "Buff"),
            [3] = new SpellInfo(3, "Purify", "Cleanse disease and minor poisons from the body. Cures minor afflictions.", 12, 3, "Purimasarie", false, "Heal"),
            [4] = new SpellInfo(4, "Bless Weapon", "Imbue your weapon with holy power. Attack: +12, scales with level. Duration: whole fight.", 15, 4, "Sanctiweaparie", false, "Buff"),
            [5] = new SpellInfo(5, "Cure Wounds", "A stronger healing prayer. Effect: 25-40 hp, scales with WIS. Duration: 1 turn.", 18, 5, "Aduexusmarie", false, "Heal"),
            [6] = new SpellInfo(6, "Turn Undead", "Holy light sears the walking dead. Damage: 35-50, scales with level, INT and WIS. Affects ONLY undead and demons; living enemies are unaffected.", 22, 6, "Exorcismarie", false, "Attack"),
            [7] = new SpellInfo(7, "Sanctuary", "Create a holy ward that makes enemies hesitate. Protection: +18, scales with level and INT. Duration: 3 rounds.", 25, 7, "Sanctuarie", false, "Buff"),

            // --- MID TIER (Levels 26-50) - Advanced Divine Arts ---
            [8] = new SpellInfo(8, "Cure Critical", "Powerful divine healing with chivalry blessing. Effect: 50-75 hp, scales with WIS. Removes up to 10 Darkness; with no Darkness, +10 Chivalry.", 30, 8, "Majorhealarie", false, "Heal"),
            [9] = new SpellInfo(9, "Holy Smite", "Call down righteous fury. Damage: 45-65, scales with level, INT and WIS. +50% damage vs undead and demons.", 35, 9, "Adrealitarieum", false, "Attack"),
            [10] = new SpellInfo(10, "Armor of Faith", "Divine armor surrounds the faithful. Protection: +28, scales with level and INT. Duration: whole fight.", 40, 10, "Faitharmarie", false, "Buff"),
            [11] = new SpellInfo(11, "Dispel Evil", "Banish dark enchantments and weaken evil creatures. Removes enemy buffs.", 45, 11, "Dispeldarkie", false, "Debuff"),
            [12] = new SpellInfo(12, "Mass Cure", "Heal yourself and allies. Effect: 35-55 hp to all, scales with WIS. Duration: 1 turn.", 50, 12, "Masshealarie", true, "Heal"),
            [13] = new SpellInfo(13, "Holy Explosion", "A burst of holy energy strikes all foes. Damage: 55-80 to the first foe, then 75%, 50% and 25% to the next; scales with level, INT and WIS.", 55, 13, "Holyburstarie", true, "Attack"),
            [14] = new SpellInfo(14, "Prayer of Fortitude", "Strengthen body and spirit. Protection: +25, scales with level and INT. Duration: whole fight.", 60, 14, "Fortitudarie", false, "Buff"),

            // --- HIGH TIER (Levels 51-75) - Greater Divine Powers ---
            [15] = new SpellInfo(15, "Invisibility", "Cloak yourself in divine light, unseen by mortal eyes. Protection: +45, scales with level and INT. Duration: whole fight.", 70, 15, "Exsuamarie", false, "Buff"),
            [16] = new SpellInfo(16, "Summon Angel", "Call a celestial warrior to your aid. Attack: +55, scales with level. Dodge next attack. Duration: whole fight.", 80, 16, "Admoriasumumarie", false, "Summon"),
            [17] = new SpellInfo(17, "Divine Lightning", "Channel Aurelion's wrath as lightning. Damage: 90-120, scales with level, INT and WIS. Duration: 1 turn.", 90, 17, "Exdahabarie", false, "Attack"),
            [18] = new SpellInfo(18, "Restoration", "Full divine healing restores body and soul. Effect: 160-220 hp, scales with WIS. Duration: 1 turn.", 100, 18, "Exmasumarie", false, "Heal"),
            [19] = new SpellInfo(19, "Holy Word", "Speak a word of power that wounds the unholy. Damage: 110-145, scales with level, INT and WIS. +50% damage vs undead and demons.", 110, 19, "Sanctuverbum", false, "Attack"),
            [20] = new SpellInfo(20, "Divine Intervention", "The gods themselves protect you. Protection: +85, scales with level and INT. Duration: 5 rounds.", 120, 20, "Divineprotarie", false, "Buff"),

            // --- LEGENDARY TIER (Levels 76-100) - Godlike Powers ---
            [21] = new SpellInfo(21, "Aurelion's Radiance", "Channel the Sun God's blinding light. Damage: 160-220 to the first, then 75%, 50%, 25%; scales with level, INT and WIS. Undead and demons also take half the full roll.", 140, 21, "Aurelionluxarie", true, "Attack"),
            [22] = new SpellInfo(22, "Resurrection Prayer", "Call back the nearly dead. Effect: 320-450 hp, scales with WIS. Duration: 1 turn.", 160, 22, "Resurrectarie", false, "Heal"),
            [23] = new SpellInfo(23, "Divine Avatar", "Become a vessel of divine power. ATK and DEF +55, scales with level; DEF also with INT. Duration: whole fight.", 180, 23, "Avatardivinarie", false, "Buff"),
            [24] = new SpellInfo(24, "Judgment", "Divine judgment on the wicked. Damage: 220-320, scales with level, INT and WIS. Undead and demons take half again. Removes up to 30 Darkness; with no Darkness, +30 Chivalry.", 200, 24, "Judiciumarie", false, "Attack"),
            [25] = new SpellInfo(25, "God's Finger", "The ultimate strike from the heavens. Damage: 320-450 to the first, then 75%, 50%, 25%; scales with level, INT and WIS. Undead and demons also take half the full roll.", 250, 25, "Umbarakahstahx", true, "Attack")
        },

        // ═══════════════════════════════════════════════════════════════════════════════
        // MAGICIAN SPELLS - Arcane magic, elemental power, reality manipulation
        // Themed around the Old God Manwe (Creation) and the primal elements
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Magician] = new Dictionary<int, SpellInfo>
        {
            // --- EARLY TIER (Levels 1-25) - Apprentice Magic ---
            [1] = new SpellInfo(1, "Magic Missile", "Steel arrows of force strike the target. Damage: 18-28. Duration: 1 turn.", 4, 1, "Exmamarie", false, "Attack"),
            [2] = new SpellInfo(2, "Arcane Shield", "A shimmering barrier deflects attacks. Protection: +10, scales with level and INT. Duration: whole fight.", 7, 2, "Exmasumarie", false, "Buff"),
            [3] = new SpellInfo(3, "Spark", "A jolt of electricity damages the target. Damage: 28-40. Duration: 1 turn.", 8, 3, "Sparkarie", false, "Attack"),
            [4] = new SpellInfo(4, "Sleep", "Lull the target into magical slumber. Effect: target cannot act. Duration: varies.", 12, 4, "Exdamarie", false, "Debuff"),
            [5] = new SpellInfo(5, "Frost Touch", "Chill your enemy to the bone. Damage: 40-58. Duration: 1 turn.", 14, 5, "Frostarie", false, "Attack"),
            [6] = new SpellInfo(6, "Web", "Conjure sticky strands to trap your foe. Effect: cannot act, at most 3 rounds (a boss resists half the time, held 1 round). Duration: varies.", 22, 6, "Exmasesamamarie", false, "Debuff"),
            [7] = new SpellInfo(7, "Haste", "Accelerate time around yourself. Two doubled turns; a recast refreshes them.", 25, 7, "Quicksilvarie", false, "Buff"),

            // --- MID TIER (Levels 26-50) - Journeyman Sorcery ---
            [8] = new SpellInfo(8, "Power Hat", "Regenerate health and bolster defenses. Effect: 50-75 hp, at least 20% of max HP (+1.2% a level above 75, 50% at L100) + protection. Duration: whole fight.", 30, 8, "Excadammarie", false, "Heal"),
            [9] = new SpellInfo(9, "Fireball", "A sphere of flame engulfs your enemy. Damage: 55-75. Duration: 1 turn.", 35, 9, "Exammmarie", false, "Attack"),
            [10] = new SpellInfo(10, "Fear", "Project terror into your enemy's mind. Effect: it loses its turns (a boss resists half the time, held 1 round). Duration: varies.", 40, 10, "Examasumarie", false, "Debuff"),
            [11] = new SpellInfo(11, "Lightning Bolt", "A crackling bolt of electricity. Damage: 60-80. Duration: 1 turn.", 45, 11, "Exmasesaexmarie", false, "Attack"),
            [12] = new SpellInfo(12, "Mirror Image", "Create illusory duplicates of yourself. Protection: +35. Duration: whole fight.", 50, 12, "Mirrorimarie", false, "Buff"),
            [13] = new SpellInfo(13, "Ice Storm", "Razor shards of ice assault all enemies. Damage: 50-70 to all. Duration: 1 turn.", 55, 13, "Icestormarie", true, "Attack"),
            [14] = new SpellInfo(14, "Prismatic Shield", "A cage of light protects you. Protection: +45. Duration: whole fight.", 60, 14, "Exmasummasumarie", false, "Buff"),

            // --- HIGH TIER (Levels 51-75) - Master Wizardry ---
            [15] = new SpellInfo(15, "Chain Lightning", "Lightning arcs between multiple foes. Damage: 80-105 to all. Duration: 1 turn.", 75, 15, "Chainlightarie", true, "Attack"),
            [16] = new SpellInfo(16, "Disintegrate", "Unravel the target's physical form. Damage: 110-150. Duration: 1 turn.", 85, 16, "Disintegrarie", false, "Attack"),
            [17] = new SpellInfo(17, "Pillar of Fire", "A column of flame that penetrates all armor. Damage: 120-160. Duration: 1 turn.", 95, 17, "Exdammasumarie", false, "Attack"),
            [18] = new SpellInfo(18, "Time Stop", "Time halts 2 rounds: +35 ATK and protection, up with level; dodge next attack.", 110, 18, "Timestoparie", false, "Buff"),
            [19] = new SpellInfo(19, "Meteor Swarm", "Call down flaming rocks from the sky. Damage: 130-180 to all. Duration: 1 turn.", 125, 19, "Meteorarie", true, "Attack"),
            [20] = new SpellInfo(20, "Arcane Immunity", "Become immune to status effects. Protection: +65, scales with level and INT. Duration: whole fight.", 140, 20, "Immunemagarie", false, "Buff"),

            // --- LEGENDARY TIER (Levels 76-100) - Archmage Powers ---
            [21] = new SpellInfo(21, "Power Word: Stun", "A single word paralyzes your enemy. Effect: cannot act 3 rounds (a boss resists half the time, held 1 round). Duration: 3 rounds.", 160, 21, "Stunverbum", false, "Debuff"),
            [22] = new SpellInfo(22, "Manwe's Creation", "Channel the Creator's power to reshape reality. Damage: 200-280. Duration: 1 turn.", 180, 22, "Manwecreatie", false, "Attack"),
            [23] = new SpellInfo(23, "Summon Demon", "Call a demon from the abyss. Attack: +100, scales with level. Dodge next attack. Duration: whole fight.", 200, 23, "Excadexsumarie", false, "Summon"),
            [24] = new SpellInfo(24, "Power Word: Kill", "The ultimate death magic. Damage: 280-380; a foe under 20% HP that is not a boss or mini boss dies 30% of the time. Duration: 1 turn.", 230, 24, "Mattravidduzzievh", false, "Attack"),
            [25] = new SpellInfo(25, "Wish", "Bend reality to your will. Adds your Strength to attack and your Defense to defense. Duration: whole fight.", 300, 25, "Ultimawisharie", false, "Buff")
        },

        // ═══════════════════════════════════════════════════════════════════════════════
        // SAGE SPELLS - Mind magic, nature, shadow arts, forbidden knowledge
        // Themed around Ocean Philosophy, balance, and the wisdom of ages
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Sage] = new Dictionary<int, SpellInfo>
        {
            // --- EARLY TIER (Levels 1-25) - First Awakening (Shore Walker) ---
            [1] = new SpellInfo(1, "Fog of War", "Mist hides the whole party from the enemy. All allies: protection +5, scales with level. Duration: whole fight.", 5, 1, "Exadmasaxmarie", true, "Buff"),
            [2] = new SpellInfo(2, "Poison Touch", "Inflict magical toxins on your enemy. Damage over time. Duration: varies.", 8, 2, "Exadlimmarie", false, "Debuff"),
            [3] = new SpellInfo(3, "Mind Spike", "A psychic attack that damages and disorients. Damage: 12-22. Duration: 1 turn.", 10, 3, "Mindspikearie", false, "Attack"),
            [4] = new SpellInfo(4, "Freeze", "Encase the target in ice. Effect: cannot move. Duration: varies.", 15, 4, "Excadaliemarie", false, "Debuff"),
            [5] = new SpellInfo(5, "Dulling Mist", "A grey mist dulls every enemy. Effect: all enemies slowed. Duration: 2 rounds.", 18, 5, "Exmassesumarie", true, "Debuff"),
            [6] = new SpellInfo(6, "Scholar's Mark", "Reveal one foe's weak points. Effect: it takes +30% damage from every ally, or +45% while Library study sharpens the mark. Duration: 3 rounds.", 22, 6, "Exdamseaxmarie", false, "Debuff"),
            [7] = new SpellInfo(7, "Confusion", "Muddle your enemy's thoughts. Effect: may attack self. Duration: varies.", 25, 7, "Confusarie", false, "Debuff"),

            // --- MID TIER (Levels 26-50) - Second Awakening (Tide Reader) ---
            [8] = new SpellInfo(8, "Hit Self", "Force the target to strike itself. Damage: 45-65. Duration: 1 turn.", 30, 8, "Exadliemasumarie", false, "Attack"),
            [9] = new SpellInfo(9, "Escape", "Vanish from battle. Certain against most foes; against a boss or Old God it rolls the flee chance, and on Nightmare there is no escape. Effect: ends combat.", 35, 9, "Exemarie", false, "Escape"),
            [10] = new SpellInfo(10, "Slumber Mist", "A drowsy mist settles on the enemy. Effect: all enemies asleep, any damage wakes them, bosses immune. Duration: 2 rounds.", 40, 10, "Excadmassumarie", true, "Debuff"),
            [11] = new SpellInfo(11, "Steal Life", "Drain the enemy's vitality. Damage: 40-60, heals half. Duration: 1 turn.", 45, 11, "Steallifearie", false, "Attack"),
            [12] = new SpellInfo(12, "Psychic Scream", "A mental blast assaults all enemies. Damage: 45-65 to the first, then 75%, 50%, 25%, and their accuracy drops. Duration: 2 rounds.", 50, 12, "Psychscrearie", true, "Attack"),
            [13] = new SpellInfo(13, "Shadow Cloak", "Wrap the whole party in living shadow. All allies: protection +38, scales with level and INT, and Blur. Duration: whole fight.", 55, 13, "Shadowcloakarie", true, "Buff"),
            [14] = new SpellInfo(14, "Compel", "Bend every enemy's will toward your tank. Effect: all enemies taunted and weakened; Old Gods resist. Duration: 2 rounds.", 60, 14, "Dominatarie", true, "Debuff"),

            // --- HIGH TIER (Levels 51-75) - Third Awakening (Wave Dancer) ---
            [15] = new SpellInfo(15, "Energy Drain", "Force victim to channel energy into their own destruction. Damage: 95-130, heals half. Duration: 1 turn.", 75, 15, "Examdammasaxmarie", false, "Attack"),
            [16] = new SpellInfo(16, "Mind Blank", "Seal every ally's mind. All allies: protection +55, scales with level and INT, and immune to status effects. Duration: whole fight.", 85, 16, "Mindblankarie", true, "Buff"),
            [17] = new SpellInfo(17, "Shadow Step", "Teleport through shadows to strike. Damage: 85-115, ignores defense. Duration: 1 turn.", 95, 17, "Shadowsteparie", false, "Attack"),
            [18] = new SpellInfo(18, "Unveil the Pattern", "Lay bare the weak points of the whole enemy line. Effect: all enemies marked, +30% damage from every ally, or +45% while Library study sharpens the mark. Duration: 2 rounds.", 110, 18, "Edujnomed", true, "Debuff"),
            [19] = new SpellInfo(19, "Mass Confusion", "Drive all enemies mad with visions. Effect: all enemies confused. Duration: varies.", 125, 19, "Massconfusarie", true, "Debuff"),
            [20] = new SpellInfo(20, "Noctura's Veil", "The Shadow Goddess shelters your party. All allies: protection +75, scales with level and INT, and Blur. Duration: whole fight.", 140, 20, "Nocturaveilarie", true, "Buff"),

            // --- LEGENDARY TIER (Levels 76-100) - Deep Awakening (Abyss Gazer) ---
            [21] = new SpellInfo(21, "Soul Rend", "Tear the very soul from your enemy. Damage: 170-240; the target is feared for 2 rounds and loses 25% of its armor. Duration: 1 turn.", 160, 21, "Soulrendarie", false, "Attack"),
            [22] = new SpellInfo(22, "Ocean's Memory", "Tap into the infinite wisdom. All allies: spells cost half mana. Duration: whole fight.", 180, 22, "Oceanmemarie", true, "Buff"),
            [23] = new SpellInfo(23, "Temporal Paradox", "Trap the enemy in a time loop. Damage: 200-280; stuns for 2 rounds (a boss resists half the time and is held 1 round). Duration: 1 turn.", 200, 23, "Temporalarie", false, "Attack"),
            [24] = new SpellInfo(24, "Veloura's Embrace", "Channel the lost Goddess of Love. All allies: heal 240-320, scales with WIS, and protection +85, scales with level and INT. Duration: whole fight.", 230, 24, "Velouralovearie", true, "Heal"),
            [25] = new SpellInfo(25, "Death Kiss", "The ultimate death magic. Damage: 300-420; a foe under 20% HP that is not a boss or mini boss dies 30% of the time. Duration: 1 turn.", 300, 25, "Exmasdamliemasumarie", false, "Attack")
        },

        // ═══════════════════════════════════════════════════════════════════════════════
        // TIDESWORN SPELLS (NG+ Holy) - Ocean's divine power, holy water magic
        // The Ocean's immune response against corruption
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Tidesworn] = new Dictionary<int, SpellInfo>
        {
            [1] = new SpellInfo(1, "Alethia's Ward", "Invoke the grace of Aurelion's lost beloved. Protection: +15 + 2 per level, reflects 15% melee damage. Duration: whole fight.", 20, 1, "Alethiavardarie", false, "Buff"),
            [2] = new SpellInfo(2, "Purifying Surge", "A wave of sacred water cleanses and mends. Effect: 40-60 hp + removes poison/disease. Duration: 1 turn.", 35, 5, "Surgiapurarie", false, "Heal"),
            [3] = new SpellInfo(3, "Ocean's Rebuke", "Call forth a crashing wave of consecrated water. Damage: 70-95. Extra vs undead/evil. Duration: 1 turn.", 60, 10, "Oceanrebuquarie", false, "Attack"),
            [4] = new SpellInfo(4, "Covenant of the Deep", "The Ocean itself shields the faithful. All allies: +40 protection, +20 attack. Duration: whole fight.", 100, 17, "Covendeepmarie", true, "Buff"),
            [5] = new SpellInfo(5, "Deluge of Sanctity", "Unleash the Ocean's full wrath as a holy flood. Damage: 200-280 to all enemies. Heals self 100 hp. Duration: 1 turn.", 180, 23, "Diluviasanctarie", true, "Attack")
        },

        // ═══════════════════════════════════════════════════════════════════════════════
        // WAVECALLER SPELLS (NG+ Good) - Ocean harmonics, party support, crowd control
        // Conductors of the Ocean's voice
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Wavecaller] = new Dictionary<int, SpellInfo>
        {
            [1] = new SpellInfo(1, "Harmonic Resonance", "Attune to an ally's rhythm. Target ally: +15 attack, +10 defense. Duration: whole fight.", 15, 1, "Harmonresarie", false, "Buff"),
            [2] = new SpellInfo(2, "Tidecall Barrier", "Surround all allies with shimmering wave-light. All allies: +25 protection. Duration: whole fight.", 40, 6, "Tidabarriarie", true, "Buff"),
            [3] = new SpellInfo(3, "Siren's Lament", "Sing the Ocean's grief, sapping enemy will. All enemies: -30% attack, -20% defense. Duration: 4 rounds.", 55, 11, "Sirenlamentarie", true, "Debuff"),
            [4] = new SpellInfo(4, "Alethia's Grace", "Channel the healing light of Aurelion's beloved. Effect: 80-120 hp to all allies. Duration: 1 turn.", 90, 16, "Alethiagratarie", true, "Heal"),
            [5] = new SpellInfo(5, "Symphony of the Depths", "The Ocean's full harmony. All allies: +60 attack and +40 defense (grow with level; defense with CHA too), next hit crits. Costs half your max HP. Duration: whole fight.", 160, 22, "Symphodeptarie", true, "Buff")
        },

        // ═══════════════════════════════════════════════════════════════════════════════
        // CYCLEBREAKER SPELLS (NG+ Neutral) - Reality manipulation, time/probability
        // Those who perceive the cycle's machinery
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Cyclebreaker] = new Dictionary<int, SpellInfo>
        {
            [1] = new SpellInfo(1, "Deja Vu", "Glimpse a fragment of a past cycle. Dodge the next incoming attack completely. Duration: 1 attack.", 15, 1, "Dejavuarie", false, "Buff"),
            [2] = new SpellInfo(2, "Probability Shift", "Twist fate against your enemy. Target: crit chance = 0%, miss chance +30%. Duration: 3 rounds.", 40, 7, "Probashiftarie", false, "Debuff"),
            [3] = new SpellInfo(3, "Echo of Tomorrow", "Strike with damage from a future timeline. Damage: 80-110. Ignores 50% of defense. Duration: 1 turn.", 65, 12, "Echomorrarie", false, "Attack"),
            [4] = new SpellInfo(4, "Cycle Rewind", "Revert your body to an earlier state. Restores 30% max HP and cures disease. Duration: 1 turn.", 100, 18, "Cyclewindarie", false, "Heal"),
            [5] = new SpellInfo(5, "Paradox Collapse", "Collapse multiple timelines onto the target. Damage: 250-350, plus 10% of all damage you have dealt this fight. Duration: 1 turn.", 200, 24, "Paradoxcollarie", false, "Attack")
        },

        // ═══════════════════════════════════════════════════════════════════════════════
        // ABYSSWARDEN SPELLS (NG+ Dark) - Old God prison energy, corruption, life drain
        // Wardens who siphon divine prison power
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Abysswarden] = new Dictionary<int, SpellInfo>
        {
            [1] = new SpellInfo(1, "Prison Siphon", "Draw power from the nearest sealed God-prison. Damage: 12-18. Heals self 50% of damage. Duration: 1 turn.", 15, 1, "Prisonsipharie", false, "Attack"),
            [2] = new SpellInfo(2, "Noctura's Whisper", "Invoke the Shadow Goddess's paranoia. Target weakened: -30% attack, -20% defense. Duration: 3 rounds.", 35, 6, "Nocturwhisparie", false, "Debuff"),
            [3] = new SpellInfo(3, "Abyssal Chains", "Bind the target with chains from the Old Gods' prison. Damage: 65-85. Target immobilized 2 rounds. Duration: 1 turn.", 60, 11, "Abysschainarie", false, "Attack"),
            [4] = new SpellInfo(4, "Devour Essence", "Consume the target's life force. Damage: 100-140. Heals 75%. Restores 20 mana. Duration: 1 turn.", 90, 17, "Devouressarie", false, "Attack"),
            [5] = new SpellInfo(5, "Maelketh's Prison Break", "Crack the War God's seal, releasing imprisoned fury. Damage: 220-300. Self takes 10% as backlash. Duration: 1 turn.", 180, 23, "Maelbreakarie", false, "Attack")
        },

        // ═══════════════════════════════════════════════════════════════════════════════
        // VOIDREAVER SPELLS (NG+ Evil) - Void energy, self-sacrifice, annihilation
        // What happens when a mortal decides to eat a god
        // ═══════════════════════════════════════════════════════════════════════════════
        [CharacterClass.Voidreaver] = new Dictionary<int, SpellInfo>
        {
            [1] = new SpellInfo(1, "Soul Shred", "Tear at the target's soul. Damage: 15-22 + 5% of your current HP as bonus. Duration: 1 turn.", 10, 1, "Soulshredarie", false, "Attack"),
            [2] = new SpellInfo(2, "Blood Pact", "Sacrifice 20% of max HP. Gain +50 attack for the fight and guaranteed critical strike on next hit. Cannot be dispelled.", 30, 5, "Bloodpactarie", false, "Buff"),
            [3] = new SpellInfo(3, "Void Bolt", "Fire a bolt of annihilating nothingness. Damage: 90-120. Ignores all defense. Duration: 1 turn.", 55, 10, "Voidboltarie", false, "Attack"),
            [4] = new SpellInfo(4, "Consume the Fallen", "Devour residual energy from the fallen. Heals 25% of max HP (min 100). Duration: 1 turn.", 80, 16, "Consumfallarie", false, "Heal"),
            [5] = new SpellInfo(5, "Unmaking", "Erase the target from reality. Damage: 200-280. Costs 10% current HP. If kills: restore all HP and mana. Duration: 1 turn.", 250, 24, "Unmakingarie", false, "Attack")
        }
    };
    
    /// <summary>
    /// Calculate mana cost for a given spell and caster.
    /// Uses StatEffectsSystem for Wisdom-based mana cost reduction.
    ///
    /// BALANCE: Spells have a higher base cost (10 + level*5) to ensure they always
    /// cost meaningful mana even with high Wisdom. This prevents "free" spell spam.
    /// The minimum cost also scales with spell level to keep low-level spells
    /// from becoming trivially cheap at high character levels.
    /// </summary>
    public static int CalculateManaCost(SpellInfo spell, Character caster)
    {
        if (spell == null || caster == null) return 0;

        // Base cost: 10 + (spell level * 5)
        // Level 1 spell = 15 base cost
        // Level 10 spell = 60 base cost
        // Level 25 spell = 135 base cost
        int baseCost = BaseManaCost(spell.Level);

        // Apply Wisdom-based mana cost reduction from StatEffectsSystem (max 50%)
        int reductionPercent = StatEffectsSystem.GetManaCostReduction(caster.Wisdom);
        int cost = baseCost - (baseCost * reductionPercent / 100);

        // Minimum cost scales with spell level to prevent low-level spell spam
        // Level 1 = min 5 mana, Level 10 = min 10 mana, Level 25 = min 15 mana
        int minimumCost = 5 + (spell.Level / 5);

        int finalCost = Math.Max(minimumCost, cost);

        // Ocean's Memory spell effect - halves all mana costs
        if (caster.HasOceanMemory)
        {
            finalCost = Math.Max(1, finalCost / 2);
        }

        return finalCost;
    }
    
    /// <summary>
    /// Get spell cost for character class and spell level
    /// </summary>
    public static int GetSpellCost(CharacterClass characterClass, int spellLevel)
    {
        if (spellLevel < 1 || spellLevel > GameConfig.MaxSpellLevel)
            return 0;
            
        return GameConfig.BaseSpellManaCost + ((spellLevel - 1) * GameConfig.ManaPerSpellLevel);
    }
    
    /// <summary>
    /// Get level requirement for spell - 25 spells spread across 100 levels
    /// Early spells (1-7): Levels 1-25 (every ~3-4 levels)
    /// Mid spells (8-14): Levels 26-50 (every ~3-4 levels)
    /// High spells (15-20): Levels 51-75 (every ~4-5 levels)
    /// Legendary spells (21-25): Levels 76-100 (every ~5 levels)
    /// </summary>
    public static int GetLevelRequired(CharacterClass characterClass, int spellLevel)
    {
        // Two sources of truth historically disagreed:
        //   1. The hardcoded table below — slow ramp tuned for 25-spell classes
        //      (Cleric/Magician/Sage), where SpellInfo.LevelRequired is just set
        //      equal to the spell's index (5, 6, 7, …) and is meaningless. The
        //      table's `5 => 16` is the real intent.
        //   2. SpellInfo.LevelRequired — meaningful for prestige 5-spell classes
        //      (Wavecaller: 1, 6, 11, 16, 22) where each value reflects the
        //      class's intended ramp. The table's universal `5 => 16` would
        //      under-gate Symphony of the Depths (intended Lv.22).
        //
        // Player report: "I do not see Symphony of the Depths on the list of
        // skills to train." Lv.18 Wavecaller. The spell library used the table
        // (16) and let them learn Symphony at Lv.16; the training menu used
        // `GetAvailableSpells` which read SpellInfo.LevelRequired (22) and
        // refused to show it. Two thresholds, one confused player.
        //
        // Fix: take the stricter of the two — `Math.Max(table, SpellInfo)`. For
        // 25-spell classes the table wins (table 16 > SpellInfo 5). For prestige
        // 5-spell classes SpellInfo wins when it's stricter (SpellInfo 22 > table
        // 16 for Symphony). Single source of truth from the caller's perspective:
        // the value returned by this function.
        int tableLevel = TableLevelRequired(spellLevel);
        if (SpellBook.TryGetValue(characterClass, out var classSpells)
            && classSpells.TryGetValue(spellLevel, out var spellInfo))
        {
            return LevelGate(spellLevel, spellInfo.LevelRequired);
        }
        return tableLevel;
    }

    /// <summary>
    /// v1.2.8: the character level that opens a spell: the higher of its slot's level and the level listed on
    /// the spell. GetLevelRequired applies it to the spell book; the wiki export applies it to the built-in values.
    /// </summary>
    internal static int LevelGate(int spellLevel, int listedLevel) => Math.Max(TableLevelRequired(spellLevel), listedLevel);

    /// <summary>
    /// v1.2.8: what a cast of this slot costs before the caster's Wisdom lowers it: 10 + 5 per slot. The
    /// first step of CalculateManaCost, and the mana value of the wiki export.
    /// </summary>
    internal static int BaseManaCost(int spellLevel) => 10 + (spellLevel * 5);

    private static int TableLevelRequired(int spellLevel)
    {
        return spellLevel switch
        {
            // EARLY TIER - Levels 1-25
            1 => 1,    // Starting spell
            2 => 4,    // Basic protection
            3 => 8,    // First utility
            4 => 12,   // Enhanced basics
            5 => 16,   // Stronger attacks
            6 => 20,   // Mid-early power
            7 => 25,   // Gateway to mid-tier

            // MID TIER - Levels 26-50
            8 => 28,   // Mid-tier entry
            9 => 32,   // Core damage
            10 => 36,  // Strong buffs
            11 => 40,  // Advanced debuffs
            12 => 44,  // Multi-target
            13 => 47,  // AoE damage
            14 => 50,  // Gateway to high tier

            // HIGH TIER - Levels 51-75
            15 => 54,  // High-tier entry
            16 => 58,  // Summons/major power
            17 => 62,  // Heavy damage
            18 => 66,  // Major healing/utility
            19 => 70,  // Powerful AoE
            20 => 75,  // Gateway to legendary

            // LEGENDARY TIER - Levels 76-100
            21 => 80,  // Legendary entry
            22 => 85,  // Ancient powers
            23 => 90,  // Near-divine
            24 => 95,  // Ultimate power
            25 => 100, // Transcendent mastery

            _ => 100   // Failsafe for unknown spells
        };
    }
    
    /// <summary>
    /// Get spell information for character class and spell level
    /// </summary>
    /// <summary>v1.2 (design item H2): is there a built-in spell at this class and level.</summary>
    public static bool HasSpell(CharacterClass characterClass, int level) =>
        SpellBook.TryGetValue(characterClass, out var spells) && spells.ContainsKey(level);

    /// <summary>v1.2 (design item H2): apply validated overrides; returns how many changed.</summary>
    public static int ApplyOverrides(IEnumerable<UsurperRemake.Data.SpellOverride> overrides)
    {
        int applied = 0;
        foreach (var o in overrides)
        {
            if (!SpellBook.TryGetValue(o.Class, out var spells) || !spells.TryGetValue(o.Level, out var s)) continue;
            if (o.Name != null) s.Name = o.Name;
            if (o.Description != null) s.Description = o.Description;
            if (o.ManaCost.HasValue) s.ManaCost = o.ManaCost.Value;
            if (o.LevelRequired.HasValue) s.LevelRequired = o.LevelRequired.Value;
            if (o.MagicWords != null) s.MagicWords = o.MagicWords;
            applied++;
        }
        return applied;
    }

    /// <summary>Built-in spell values captured at type initialization, before any override can apply.
    /// Declared after SpellBook so the field initializer sees it filled.</summary>
    private static readonly List<UsurperRemake.Data.SpellOverride> BuiltInValues = ExportOverrideTemplate();

    /// <summary>Every built-in spell with its shipped values, ignoring spells.json overrides.</summary>
    public static List<UsurperRemake.Data.SpellOverride> BuiltInTemplate() => BuiltInValues.Select(x => new UsurperRemake.Data.SpellOverride
    {
        Class = x.Class, Level = x.Level, Name = x.Name, Description = x.Description,
        ManaCost = x.ManaCost, LevelRequired = x.LevelRequired, MagicWords = x.MagicWords,
    }).ToList();

    /// <summary>v1.2 (design item H2): every built-in spell with its current values.</summary>
    public static List<UsurperRemake.Data.SpellOverride> ExportOverrideTemplate() =>
        SpellBook.OrderBy(kv => kv.Key).SelectMany(kv => kv.Value.OrderBy(x => x.Key).Select(x => new UsurperRemake.Data.SpellOverride
        {
            Class = kv.Key, Level = x.Key, Name = x.Value.Name, Description = x.Value.Description,
            ManaCost = x.Value.ManaCost, LevelRequired = x.Value.LevelRequired, MagicWords = x.Value.MagicWords,
        })).ToList();

    public static SpellInfo GetSpellInfo(CharacterClass characterClass, int spellLevel)
    {
        if (SpellBook.TryGetValue(characterClass, out var classSpells) &&
            classSpells.TryGetValue(spellLevel, out var spellInfo))
        {
            return spellInfo;
        }
        
        return null;
    }

    /// <summary>v1.1.15: the Sage spells renamed this release, old name to slot.</summary>
    private static readonly (string oldName, int slot)[] LegacySageSpellSlots =
    {
        ("Duplicate", 5), ("Roast", 6), ("Giant Form", 10), ("Dominate", 14), ("Summon Demon", 18),
    };

    /// <summary>
    /// v1.1.15: a Sage teammate's disabled-spell list is kept by spell name, so an entry under a
    /// renamed spell's old name is moved to the slot's current name. Sage only: the Magician's
    /// Summon Demon keeps its name. Changes the list in place; true when anything moved.
    /// </summary>
    public static bool RemapLegacySageDisabledSpells(Character teammate, ICollection<string> names)
    {
        if (teammate == null || teammate.Class != CharacterClass.Sage || names == null || names.Count == 0) return false;
        bool changed = false;
        foreach (var (oldName, slot) in LegacySageSpellSlots)
        {
            if (!names.Contains(oldName)) continue;
            string newName = GetSpellInfo(CharacterClass.Sage, slot)?.Name;
            if (string.IsNullOrEmpty(newName) || newName == oldName) continue;
            names.Remove(oldName);
            if (!names.Contains(newName)) names.Add(newName);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Get all available spells for character
    /// Only returns spells that have been learned (Spell[level-1][0] == true)
    /// </summary>
    public static List<SpellInfo> GetAvailableSpells(Character character)
    {
        var availableSpells = new List<SpellInfo>();

        if (character == null)
            return availableSpells;

        if (!SpellBook.TryGetValue(character.Class, out var classSpells))
            return availableSpells;

        foreach (var spell in classSpells.Values)
        {
            // Check level requirement — route through GetLevelRequired so the
            // training menu and spell library use the same threshold. Reading
            // spell.LevelRequired directly was wrong: for 25-spell classes that
            // field equals the spell index (5, 6, 7…) and dramatically under-
            // gates them; for prestige 5-spell classes it correctly enforces
            // the steeper ramp. GetLevelRequired takes the stricter of the two.
            if (character.Level < GetLevelRequired(character.Class, spell.Level))
                continue;

            // Check if spell has been learned (Spell array holds learned status)
            // Spell[spellLevel-1][0] = true means the spell is learned
            int spellIndex = spell.Level - 1;
            if (character.Spell != null &&
                spellIndex >= 0 &&
                spellIndex < character.Spell.Count &&
                character.Spell[spellIndex].Count > 0 &&
                character.Spell[spellIndex][0])
            {
                availableSpells.Add(spell);
            }
        }

        return availableSpells;
    }

    /// <summary>
    /// Convert a spell level to a quickbar slot ID (e.g. 3 -> "spell:3")
    /// </summary>
    public static string GetQuickbarId(int spellLevel) => $"spell:{spellLevel}";

    /// <summary>
    /// Parse a quickbar ID back to a spell level. Returns null if not a spell ID.
    /// </summary>
    public static int? ParseQuickbarSpellLevel(string? quickbarId)
    {
        if (quickbarId != null && quickbarId.StartsWith("spell:") &&
            int.TryParse(quickbarId.AsSpan(6), out int level))
            return level;
        return null;
    }

    /// <summary>
    /// Get ALL spells for a class (for learning menu - shows all spells regardless of learned status)
    /// </summary>
    public static List<SpellInfo> GetAllSpellsForClass(CharacterClass characterClass)
    {
        if (SpellBook.TryGetValue(characterClass, out var classSpells))
        {
            return classSpells.Values.ToList();
        }
        return new List<SpellInfo>();
    }

    /// <summary>
    /// 1.3.2: whether this spell restores hit points when cast as a heal. A spell is typed "Heal"
    /// for other reasons too (it never fails its roll, it may be aimed at an ally), so the type
    /// alone does not say that a cast heals. The Cleric's Purify (slot 3) is typed "Heal" and
    /// sets no healing amount: it only cleanses. Anything that picks a heal for an injured party
    /// member asks here. A test casts every "Heal" spell of every class and compares the healing
    /// it sets with this answer, so a new such spell cannot slip through.
    /// </summary>
    public static bool RestoresHitPoints(CharacterClass characterClass, SpellInfo? spell)
    {
        if (spell == null || spell.SpellType != "Heal") return false;
        if (IsPurify(characterClass, spell)) return false;
        return true;
    }

    /// <summary>1.3.2: the Cleric's Purify (slot 3), by class and slot so a server rename cannot hide it.</summary>
    public static bool IsPurify(CharacterClass characterClass, SpellInfo? spell) =>
        spell != null && characterClass == CharacterClass.Cleric && spell.Level == 3;

    /// <summary>1.3.6 G6 (CP10): a spell that acts on the caster alone, as its text says: the Cyclebreaker's Cycle
    /// Rewind (slot 4, "your body") and the Voidreaver's Blood Pact (slot 2, the caster's own HP for the caster's
    /// attack). By class and slot, as IsPurify. No prompt offers an ally for it and no cast lands on one.</summary>
    public static bool IsCasterOnly(CharacterClass characterClass, SpellInfo? spell) =>
        spell != null && ((characterClass == CharacterClass.Cyclebreaker && spell.Level == 4)
                          || (characterClass == CharacterClass.Voidreaver && spell.Level == 2));

    /// <summary>
    /// Check if character can cast specific spell
    /// </summary>
    public static bool CanCastSpell(Character character, int spellLevel)
    {
        if (character == null)
            return false;

        if (spellLevel < 1 || spellLevel > GameConfig.MaxSpellLevel)
            return false;

        // Must be magic-using class
        if (!HasSpells(character))
            return false;

        // Check weapon requirement for spell casting
        if (!HasRequiredSpellWeapon(character))
            return false;

        // Level requirement
        if (character.Level < GetLevelRequired(character.Class, spellLevel))
            return false;
            
        var info = GetSpellInfo(character.Class, spellLevel);
        if (info == null) return false;

        var manaCost = CalculateManaCost(info, character);

        // Drug ManaBonus adds to effective mana for casting checks (e.g., ManaBoost: +50)
        var drugEffects = DrugSystem.GetDrugEffects(character);
        long effectiveMana = character.Mana + drugEffects.ManaBonus;

        return effectiveMana >= manaCost;
    }
    
    /// <summary>
    /// Get the weapon type required for a class to cast spells (null = no requirement)
    /// </summary>
    public static WeaponType? GetSpellWeaponRequirement(CharacterClass cls) => cls switch
    {
        CharacterClass.Magician => WeaponType.Staff,
        CharacterClass.Sage => WeaponType.Staff,
        _ => null,  // Cleric: divine magic (no weapon needed), prestige classes: no requirement
    };

    /// <summary>
    /// Check if a character has the required weapon equipped to cast spells
    /// </summary>
    public static bool HasRequiredSpellWeapon(Character character)
    {
        var required = GetSpellWeaponRequirement(character.Class);
        if (required == null) return true;
        var mainHand = character.GetEquipment(EquipmentSlot.MainHand);
        return mainHand != null && mainHand.WeaponType == required.Value;
    }

    /// <summary>
    /// Cast spell - main spell casting function (Pascal CAST.PAS recreation)
    /// </summary>
    public static SpellResult CastSpell(Character caster, int spellLevel, Character? target = null, List<Character>? allTargets = null)
    {
        var result = new SpellResult();
        var random = Random.Shared;

        if (!CanCastSpell(caster, spellLevel))
        {
            result.Success = false;
            result.Message = Loc.Get("combat.spell_cannot_cast");
            return result;
        }

        var spellInfo = GetSpellInfo(caster.Class, spellLevel);
        if (spellInfo == null)
        {
            result.Success = false;
            result.Message = Loc.Get("combat.spell_unknown");
            return result;
        }

        // === D20 TRAINING SYSTEM INTEGRATION ===
        // Get spell skill ID for this spell level
        string skillId = TrainingSystem.GetSpellSkillId(caster.Class, spellLevel);
        var proficiency = TrainingSystem.GetSkillProficiency(caster, skillId);

        // Calculate DC based on spell level (higher level spells are harder)
        int baseDC = 8 + spellLevel;

        // Roll for spell success using training system
        var rollResult = TrainingSystem.RollAbilityCheck(caster, skillId, baseDC, random);

        // Store roll info in result message
        result.RollInfo = Loc.Get("combat.spell_roll_info", rollResult.NaturalRoll, rollResult.Modifier, rollResult.Total, baseDC);

        // Deduct mana cost regardless of success (casting attempt uses mana)
        var manaCost = CalculateManaCost(spellInfo, caster);
        result.ManaCost = manaCost;
        caster.Mana = Math.Max(0, caster.Mana - manaCost); // v1.1.1: a drug mana bonus can make the cast legal above real mana

        // v0.60.0 alpha audit: track spell casts. Stat field existed since
        // forever but no code ever incremented it -- entire alpha cohort
        // showed totalSpellsCast=0 including Lv.100 wizards.
        caster.Statistics?.RecordSpellCast();
        GodDeedSystem.MarkSpellCast(caster);   // 1.2.0 Temple gods: the Magic week-without-casting count starts over

        // Check for spell failure
        // Spells don't auto-fail on natural 1 (unlike melee attacks) — only the flat fumble
        // chance from inexperience and failing to beat the DC cause failure. This follows
        // D&D 5e rules where nat 1/20 only apply to attack rolls, not ability checks.
        // v0.56.0: Healing spells never fizzle — dying because a heal fizzled is strictly bad UX.
        // Also protect hybrid attack+heal spells where players rely on the healing component
        // (e.g. Deluge of Sanctity is SpellType=Attack but heals self 100 HP).
        bool isHealSpell = spellInfo.SpellType == "Heal"
                        || spellInfo.Name == "Deluge of Sanctity"  // hybrid AoE damage + self-heal
                        || spellInfo.Name == "Steal Life"           // Sage lifesteal — half-damage heal intent
                        || spellInfo.Name == "Prison Siphon"        // Abysswarden lifesteal — reliable heal intent
                        || spellInfo.Name == "Devour Essence"        // Abysswarden lifesteal
                        || spellInfo.Name == "Consume the Fallen"    // Voidreaver %MaxHP heal
                        || spellInfo.Name == "Cycle Rewind";         // Cyclebreaker restore
        bool spellFailed = !isHealSpell && (
                           (rollResult.IsCriticalFailure && rollResult.NaturalRoll == 0) || // Flat fumble from inexperience
                           (!rollResult.Success && !rollResult.IsCriticalSuccess));           // Didn't beat DC (nat 1 with high mod can still succeed)
        if (spellFailed)
        {
            result.Success = false;
            if (rollResult.NaturalRoll == 0)
            {
                // Flat fumble from inexperience
                result.Message = Loc.Get("combat.spell_fumble", caster.Name2);
                result.Message += $"\n  {Loc.Get("combat.spell_miscast_hint")}";
                result.SpecialEffect = "fizzle";
            }
            else
            {
                result.Message = Loc.Get("combat.spell_utters_fails", caster.Name2, spellInfo.MagicWords);
                result.Message += $"\n  {result.RollInfo}";
                result.SpecialEffect = "fail";
            }

            // Can still learn from failure — combat use improves up to Good; past Good requires manual training
            int spellProfCap = Math.Min(TrainingSystem.GetProficiencyCapForCharacter(caster), 3); // 3 = ProficiencyLevel.Good — past Good requires manual training
            if (TrainingSystem.TryImproveFromUse(caster, skillId, random, spellProfCap))
            {
                var newLevel = TrainingSystem.GetSkillProficiency(caster, skillId);
                result.SkillImproved = true;
                result.NewProficiencyLevel = TrainingSystem.GetProficiencyName(newLevel);
            }

            return result;
        }

        result.Success = true;
        result.Message = Loc.Get("combat.spell_utters", caster.Name2, spellInfo.MagicWords);
        result.IsMultiTarget = spellInfo.IsMultiTarget;

        // Track archetype - Magician for spell casting
        bool isTransformative = spellInfo.SpellType == "Buff" || spellInfo.SpellType == "Transform";
        ArchetypeTracker.Instance.RecordSpellCast(isTransformative);

        // Store proficiency multiplier for damage/healing scaling
        result.ProficiencyMultiplier = TrainingSystem.GetEffectMultiplier(proficiency);

        // Apply roll quality bonus (critical success = extra power)
        if (rollResult.IsCriticalSuccess)
        {
            result.ProficiencyMultiplier *= 1.5f; // 50% bonus on critical
            result.Message += " " + Loc.Get("combat.spell_critical_cast");
            result.IsCriticalCast = true;
        }
        else if (rollResult.Total >= baseDC + 10)
        {
            result.ProficiencyMultiplier *= 1.25f; // 25% bonus on great roll
        }

        result.CastLine = result.Message;

        // Execute spell effects based on class and level
        ExecuteSpellEffect(caster, spellLevel, target, allTargets, result);

        // Chance to improve spell proficiency from use (capped for NPCs/companions)
        int spellProfCapSuccess = TrainingSystem.GetProficiencyCapForCharacter(caster);
        if (TrainingSystem.TryImproveFromUse(caster, skillId, random, spellProfCapSuccess))
        {
            var newLevel = TrainingSystem.GetSkillProficiency(caster, skillId);
            result.SkillImproved = true;
            result.NewProficiencyLevel = TrainingSystem.GetProficiencyName(newLevel);
        }

        return result;
    }
    
    /// <summary>
    /// Execute specific spell effects (Pascal CAST.PAS implementation)
    /// Now with level-based scaling for damage and healing!
    /// </summary>
    private static void ExecuteSpellEffect(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result)
    {
        var random = Random.Shared;

        // Get proficiency multiplier (stored in result by CastSpell)
        float profMult = result.ProficiencyMultiplier;

        switch (caster.Class)
        {
            case CharacterClass.Cleric:
                ExecuteClericSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            case CharacterClass.Magician:
                ExecuteMagicianSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            case CharacterClass.Sage:
                ExecuteSageSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            case CharacterClass.Tidesworn:
                ExecuteTideswornSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            case CharacterClass.Wavecaller:
                ExecuteWavecallerSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            case CharacterClass.Cyclebreaker:
                ExecuteCyclebreakerSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            case CharacterClass.Abysswarden:
                ExecuteAbysswardenSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            case CharacterClass.Voidreaver:
                ExecuteVoidreaverSpell(caster, spellLevel, target, allTargets, result, random, profMult);
                break;
            default:
                // Classes without spells (MysticShaman, etc.) should not reach here — HasSpells() gates entry
                break;
        }
    }

    /// <summary>
    /// Calculate level-scaled spell damage/healing
    /// Base damage is multiplied by a scaling factor based on caster level
    /// Level 1: 1.0x, Level 50: 2.5x, Level 100: 4.0x
    /// Now also applies proficiency multiplier from training system!
    /// Uses StatEffectsSystem for consistent stat-based bonuses.
    /// </summary>
    private static int ScaleSpellEffect(int baseEffect, Character caster, Random random, float proficiencyMult = 1.0f)
    {
        // Level scaling: starts at 1.0x, grows to 4.0x at level 100
        // Formula: 1.0 + (level * 0.03) gives 1.0 at level 0, 4.0 at level 100
        double levelMultiplier = 1.0 + (caster.Level * 0.03);

        // Use StatEffectsSystem for stat-based spell damage multiplier
        // Wavecaller uses CHA (performance-based magic), others use INT
        long spellStat = caster.Class == CharacterClass.Wavecaller ? caster.Charisma : caster.Intelligence;
        double statBonus = StatEffectsSystem.GetSpellDamageMultiplier(spellStat);

        // Wisdom adds a smaller bonus for hybrid casters
        if (caster.Class == CharacterClass.Cleric || caster.Class == CharacterClass.Sage)
        {
            statBonus += (caster.Wisdom - 10) * 0.01; // +1% per Wisdom above 10
        }

        // Magician Arcane Mastery: +15% spell damage (unique class passive)
        if (caster.Class == CharacterClass.Magician)
        {
            statBonus *= GameConfig.MagicianArcaneSpellBonus;
        }

        // StatEffectsSystem already applies soft cap at 8.0x with diminishing returns above INT 85

        // Add some variance (±10%)
        double variance = 0.9 + (random.NextDouble() * 0.2);

        // Check for spell critical (from primary casting stat)
        if (StatEffectsSystem.GetSpellCriticalChance(spellStat) > random.Next(100))
        {
            proficiencyMult *= 1.5f; // 50% bonus on spell crit
        }

        // Apply drug SpellPowerBonus (e.g., ManaBoost: +20% spell power)
        var drugEffects = DrugSystem.GetDrugEffects(caster);
        double drugSpellMult = 1.0 + drugEffects.SpellPowerBonus / 100.0;

        // Starbloom Essence herb spell damage bonus
        double herbSpellMult = 1.0;
        if (caster.HerbBuffType == (int)HerbType.StarbloomEssence && caster.HerbBuffCombats > 0)
            herbSpellMult = 1.0 + caster.HerbBuffValue;

        // Mystic Mushroom Soup food buff: +15% spell damage
        double foodSpellMult = 1.0;
        if (caster.FoodBuffCombats > 0 && caster.FoodBuffType == 4)
            foodSpellMult = 1.0 + caster.FoodBuffValue;

        // Calculate final effect including proficiency bonus
        double scaledEffect = baseEffect * levelMultiplier * statBonus * variance * proficiencyMult * drugSpellMult * herbSpellMult * foodSpellMult;

        // 1.2.0 Temple gods piece 2: Arcanus's boon on spell damage
        int spellDamage = Math.Max(1, (int)scaledEffect);
        return (int)Math.Min(UsurperRemake.Systems.GodBoonSystem.SpellDamage(caster, spellDamage), int.MaxValue);
    }

    /// <summary>
    /// Scale protection/AC bonuses from spells with level and INT.
    /// More conservative than damage scaling but enough to stay relevant.
    /// Level 1: 1.0x, Level 50: 2.0x, Level 100: 3.0x (level component)
    /// INT adds up to 2.5x multiplier with soft cap above INT 60.
    /// </summary>
    private static int ScaleProtectionEffect(int baseProtection, Character caster, float proficiencyMult = 1.0f)
    {
        // Level scaling: 2% per level (damage is 3%, healing is 2.5%)
        double levelMultiplier = 1.0 + (caster.Level * 0.02);

        // Stat scaling for protection: 1.5% per point above 10, soft cap above 60
        // Wavecaller uses CHA (performance-based magic), others use INT
        // Max ~2.5x (much less than damage's 8.0x)
        double intBonus = 1.0;
        long effectiveInt = caster.Class == CharacterClass.Wavecaller ? caster.Charisma : caster.Intelligence;
        if (effectiveInt > 10)
        {
            if (effectiveInt <= 60)
            {
                intBonus = 1.0 + (effectiveInt - 10) * 0.015;
            }
            else
            {
                // Full scaling to 60, then diminishing (0.005 per point above)
                intBonus = 1.0 + (50 * 0.015) + (effectiveInt - 60) * 0.005;
            }
            intBonus = Math.Min(intBonus, 2.5);
        }

        double scaled = baseProtection * levelMultiplier * intBonus * proficiencyMult;
        return Math.Max(1, (int)scaled);
    }

    /// <summary>
    /// Calculate level-scaled healing (balanced with damage scaling)
    /// Level 1: 1.0x, Level 50: 2.25x, Level 100: 3.5x
    /// Now also applies proficiency multiplier from training system!
    /// Uses StatEffectsSystem for Wisdom-based healing bonus.
    /// </summary>
    private static int ScaleHealingEffect(int baseHealing, Character caster, Random random, float proficiencyMult = 1.0f)
    {
        // Healing scales slightly slower than damage but still meaningful
        // 2.5% per level (damage is 3%) gives good progression
        double levelMultiplier = 1.0 + (caster.Level * 0.025);

        // Use StatEffectsSystem for Wisdom-based healing multiplier
        // Drug WisdomBonus adds to effective Wisdom for healing (e.g., ThirdEye: +15)
        var drugEffects = DrugSystem.GetDrugEffects(caster);
        long effectiveWisdom = caster.Wisdom + drugEffects.WisdomBonus;
        double wisdomBonus = StatEffectsSystem.GetHealingMultiplier(effectiveWisdom);

        double variance = 0.95 + (random.NextDouble() * 0.1);

        // Include proficiency bonus from training
        double scaledHealing = baseHealing * levelMultiplier * wisdomBonus * variance * proficiencyMult;

        // Cleric Divine Grace: +25% healing from spells
        if (caster.Class == CharacterClass.Cleric)
            scaledHealing *= (1.0 + GameConfig.ClericDivineGraceBonus);

        return Math.Max(1, (int)scaledHealing);
    }
    
    /// <summary>
    /// Execute Cleric spells (healing and divine magic)
    /// 25 spells spread across levels 1-100, themed around the New Pantheon
    /// </summary>
    private static void ExecuteClericSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            // --- EARLY TIER (Levels 1-25) ---
            case 1: // Cure Light - Base: 12-22 hp
                int baseHeal1 = 12 + random.Next(11);
                result.Healing = ScaleHealingEffect(baseHeal1, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_healed", caster.Name2, result.Healing)}";
                break;

            case 2: // Divine Shield - Protection +8
                result.ProtectionBonus = ScaleProtectionEffect(8 + (caster.Level / 12), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_protected", caster.Name2, result.ProtectionBonus)}";
                break;

            case 3: // Purify - Cure disease
                result.SpecialEffect = "cure_disease";
                result.Message += $" {Loc.Get("combat.spell_cleansed", caster.Name2)}";
                break;

            case 4: // Bless Weapon - Attack +12
                int baseAttack4 = (int)((12 + (caster.Level / 10)) * profMult);
                result.AttackBonus = baseAttack4;
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_bless_weapon", caster.Name2, result.AttackBonus)}";
                break;

            case 5: // Cure Wounds - Base: 25-40 hp
                int baseHeal5 = 25 + random.Next(16);
                result.Healing = ScaleHealingEffect(baseHeal5, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_healed", caster.Name2, result.Healing)}";
                break;

            case 6: // Turn Undead - Damage ONLY vs undead/demons (issue #85)
                int baseDamage6 = 35 + random.Next(16);
                result.Damage = ScaleSpellEffect(baseDamage6, caster, random, profMult);
                result.SpecialEffect = "turn_undead";
                result.Message += $" {Loc.Get("combat.spell_holy_damage", result.Damage)}";
                break;

            case 7: // Sanctuary - Protection +18
                result.ProtectionBonus = ScaleProtectionEffect(18 + (caster.Level / 7), caster, profMult);
                result.Duration = 3;
                result.Message += $" {Loc.Get("combat.spell_protected", caster.Name2, result.ProtectionBonus)}";
                break;

            // --- MID TIER (Levels 26-50) ---
            case 8: // Cure Critical - Base: 50-75 hp
                int baseHeal8 = 50 + random.Next(26);
                result.Healing = ScaleHealingEffect(baseHeal8, caster, random, profMult);
                if (caster.Darkness > 0) caster.Darkness = Math.Max(0, caster.Darkness - 10);
                else caster.Chivalry += 10;
                result.Message += $" {Loc.Get("combat.spell_blessed_heal", caster.Name2, result.Healing)}";
                break;

            case 9: // Holy Smite - Base: 45-65 damage
                int baseDamage9 = 45 + random.Next(21);
                result.Damage = ScaleSpellEffect(baseDamage9, caster, random, profMult);
                result.SpecialEffect = "holy";
                result.Message += $" {Loc.Get("combat.spell_holy_smite", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"), result.Damage)}";
                break;

            case 10: // Armor of Faith - Protection +28
                result.ProtectionBonus = ScaleProtectionEffect(28 + (caster.Level / 5), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_protected", caster.Name2, result.ProtectionBonus)}";
                break;

            case 11: // Dispel Evil - Remove enemy buffs
                result.SpecialEffect = "dispel";
                result.Message += $" {Loc.Get("combat.spell_dispel")}";
                break;

            case 12: // Mass Cure - Base: 35-55 hp to all
                int baseHeal12 = 35 + random.Next(21);
                result.Healing = ScaleHealingEffect(baseHeal12, caster, random, profMult);
                result.IsMultiTarget = true;
                result.Message += $" {Loc.Get("combat.spell_mass_heal", result.Healing)}";
                break;

            case 13: // Holy Explosion - Base: 55-80 damage to all
                int baseDamage13 = 55 + random.Next(26);
                result.Damage = ScaleSpellEffect(baseDamage13, caster, random, profMult);
                result.IsMultiTarget = true;
                result.Message += $" {Loc.Get("combat.spell_holy_explosion", result.Damage)}";
                break;

            case 14: // Prayer of Fortitude - +25 all defenses
                result.ProtectionBonus = ScaleProtectionEffect(25 + (caster.Level / 5), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_fortitude", result.ProtectionBonus)}";
                break;

            // --- HIGH TIER (Levels 51-75) ---
            case 15: // Invisibility - Protection +45
                result.ProtectionBonus = ScaleProtectionEffect(45 + (caster.Level / 4), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "invisible";
                result.Message += $" {Loc.Get("combat.spell_invisible", caster.Name2, result.ProtectionBonus)}";
                break;

            case 16: // Summon Angel - Attack +55
                int baseAttack16 = (int)((55 + (caster.Level)) * profMult);
                result.AttackBonus = baseAttack16;
                result.Duration = 999;
                result.SpecialEffect = "angel";
                result.Message += $" {Loc.Get("combat.spell_summon_angel", result.AttackBonus)}";
                break;

            case 17: // Divine Lightning - Base: 90-120 damage
                int baseDamage17 = 90 + random.Next(31);
                result.Damage = ScaleSpellEffect(baseDamage17, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_divine_lightning", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"), result.Damage)}";
                break;

            case 18: // Restoration - Base: 160-220 hp
                int baseHeal18 = 160 + random.Next(61);
                result.Healing = ScaleHealingEffect(baseHeal18, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_restoration", caster.Name2, result.Healing)}";
                break;

            case 19: // Holy Word - Base: 110-145 damage
                int baseDamage19 = 110 + random.Next(36);
                result.Damage = ScaleSpellEffect(baseDamage19, caster, random, profMult);
                result.SpecialEffect = "holy";
                result.Message += $" {Loc.Get("combat.spell_holy_word", result.Damage)}";
                break;

            case 20: // Divine Intervention - Protection +85
                result.ProtectionBonus = ScaleProtectionEffect(85 + (caster.Level / 2), caster, profMult);
                result.Duration = 5;
                result.SpecialEffect = "divination";
                result.Message += $" {Loc.Get("combat.spell_divine_intervention", caster.Name2, result.ProtectionBonus)}";
                break;

            // --- LEGENDARY TIER (Levels 76-100) ---
            case 21: // Aurelion's Radiance - Base: 160-220 damage to all
                int baseDamage21 = 160 + random.Next(61);
                result.Damage = ScaleSpellEffect(baseDamage21, caster, random, profMult);
                result.IsMultiTarget = true;
                result.SpecialEffect = "holy";
                result.Message += $" {Loc.Get("combat.spell_aurelion_radiance", result.Damage)}";
                break;

            case 22: // Resurrection Prayer - Base: 320-450 hp
                int baseHeal22 = 320 + random.Next(131);
                result.Healing = ScaleHealingEffect(baseHeal22, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_resurrection_prayer", caster.Name2, result.Healing)}";
                break;

            case 23: // Divine Avatar - All stats +55
                int baseBonus23 = (int)((55 + (caster.Level)) * profMult);
                result.AttackBonus = baseBonus23;
                result.ProtectionBonus = ScaleProtectionEffect(55 + caster.Level, caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "avatar";
                result.Message += $" {Loc.Get("combat.spell_divine_avatar", caster.Name2, result.AttackBonus, result.ProtectionBonus)}";
                break;

            case 24: // Judgment - Base: 220-320 damage
                int baseDamage24 = 220 + random.Next(101);
                result.Damage = ScaleSpellEffect(baseDamage24, caster, random, profMult);
                result.SpecialEffect = "holy";
                if (caster.Darkness > 0) caster.Darkness = Math.Max(0, caster.Darkness - 30);
                else caster.Chivalry += 30;
                result.Message += $" {Loc.Get("combat.spell_judgment", result.Damage)}";
                break;

            case 25: // God's Finger - Base: 320-450 damage to all
                int baseDamage25 = 320 + random.Next(131);
                result.Damage = ScaleSpellEffect(baseDamage25, caster, random, profMult);
                result.IsMultiTarget = true;
                result.SpecialEffect = "holy";
                result.Message += $" {Loc.Get("combat.spell_gods_finger", result.Damage)}";
                break;
        }
    }
    
    /// <summary>
    /// Execute Magician spells (elemental and arcane magic)
    /// 25 spells spread across levels 1-100, themed around Manwe and primal elements
    /// </summary>
    private static void ExecuteMagicianSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            // --- EARLY TIER (Levels 1-25) ---
            case 1: // Magic Missile - Base: 18-28 damage
                int baseDamage1 = 18 + random.Next(11);
                result.Damage = ScaleSpellEffect(baseDamage1, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_magic_missile_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 2: // Arcane Shield - Protection +10
                result.ProtectionBonus = ScaleProtectionEffect(10 + (caster.Level / 10), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_arcane_shield_cast", caster.Name2, result.ProtectionBonus)}";
                break;

            case 3: // Spark - Base: 28-40 damage
                int baseDamage3 = 28 + random.Next(13);
                result.Damage = ScaleSpellEffect(baseDamage3, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_spark_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 4: // Sleep
                result.SpecialEffect = "sleep";
                result.Duration = (int)((random.Next(5) + 3 + (caster.Level / 20)) * profMult);
                // v1.1.15: the hold can be resisted, so the cast line does not claim it landed
                result.Message += $" {Loc.Get("combat.spell_sleep_cast")}";
                break;

            case 5: // Frost Touch - Base: 40-58 damage
                int baseDamage5 = 40 + random.Next(19);
                result.Damage = ScaleSpellEffect(baseDamage5, caster, random, profMult);
                result.SpecialEffect = "frost";
                result.Message += $" {Loc.Get("combat.spell_frost_touch_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 6: // Web
                result.SpecialEffect = "web";
                result.Duration = (int)((random.Next(4) + 2 + (caster.Level / 20)) * profMult);
                result.Message += $" {Loc.Get("combat.spell_web_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"))}";
                break;

            case 7: // Haste - Attack bonus
                int baseAttack7 = (int)((18 + (caster.Level / 5)) * profMult);
                result.AttackBonus = baseAttack7;
                result.Duration = 3;   // 1.3.6 G4 (Q12): the bonus lasts the Haste status's 2 doubled turns
                result.SpecialEffect = "haste";
                result.Message += $" {Loc.Get("combat.spell_haste_cast", caster.Name2, result.AttackBonus)}";
                break;

            // --- MID TIER (Levels 26-50) ---
            case 8: // Power Hat - Base: 50-75 hp + protection
                int baseHeal8 = 50 + random.Next(26);
                result.Healing = ScaleHealingEffect(baseHeal8, caster, random, profMult);
                // 1.3.7 MG: the heal is at least PowerHatMinHealFraction of max HP, plus PowerHatHealPerLevelAbove75 a level above L75
                // (50 percent at L100). The same case serves the player, a teammate and a companion (one CastSpell path).
                result.Healing = Math.Max(result.Healing, (int)(caster.MaxHP * (GameConfig.PowerHatMinHealFraction
                    + GameConfig.PowerHatHealPerLevelAbove75 * Math.Max(0, caster.Level - 75))));
                result.ProtectionBonus = ScaleProtectionEffect(12 + (caster.Level / 8), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_power_hat_cast", caster.Name2, result.Healing, result.ProtectionBonus)}";
                break;

            case 9: // Fireball - Base: 55-75 damage
                int baseDamage9 = 55 + random.Next(21);
                result.Damage = ScaleSpellEffect(baseDamage9, caster, random, profMult);
                result.SpecialEffect = "fire";
                result.Message += $" {Loc.Get("combat.spell_fireball_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 10: // Fear
                result.SpecialEffect = "fear";
                result.Duration = (int)((random.Next(6) + 2 + (caster.Level / 15)) * profMult);
                result.Message += $" {Loc.Get("combat.spell_fear_cast", target?.Name2 ?? Loc.Get("combat.spell_the_enemy_cap"))}";
                break;

            case 11: // Lightning Bolt - Base: 60-80 damage
                int baseDamage11 = 60 + random.Next(21);
                result.Damage = ScaleSpellEffect(baseDamage11, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_lightning_bolt_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 12: // Mirror Image - Protection +35
                result.ProtectionBonus = ScaleProtectionEffect(35 + (caster.Level / 4), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "mirror";
                result.Message += $" {Loc.Get("combat.spell_mirror_image_cast", result.ProtectionBonus)}";
                break;

            case 13: // Ice Storm - Base: 50-70 damage to all
                int baseDamage13 = 50 + random.Next(21);
                result.Damage = ScaleSpellEffect(baseDamage13, caster, random, profMult);
                result.IsMultiTarget = true;
                result.SpecialEffect = "frost";
                result.Message += $" {Loc.Get("combat.spell_ice_storm_cast", result.Damage)}";
                break;

            case 14: // Prismatic Shield - Protection +45
                result.ProtectionBonus = ScaleProtectionEffect(45 + (caster.Level / 4), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_prismatic_shield_cast", caster.Name2, result.ProtectionBonus)}";
                break;

            // --- HIGH TIER (Levels 51-75) ---
            case 15: // Chain Lightning - Base: 80-105 damage to all
                int baseDamage15 = 80 + random.Next(26);
                result.Damage = ScaleSpellEffect(baseDamage15, caster, random, profMult);
                result.IsMultiTarget = true;
                result.Message += $" {Loc.Get("combat.spell_chain_lightning_cast", result.Damage)}";
                break;

            case 16: // Disintegrate - Base: 110-150 damage
                int baseDamage16 = 110 + random.Next(41);
                result.Damage = ScaleSpellEffect(baseDamage16, caster, random, profMult);
                result.SpecialEffect = "disintegrate";
                result.Message += $" {Loc.Get("combat.spell_disintegrate_cast", target?.Name2 ?? Loc.Get("combat.spell_the_target_cap"), result.Damage)}";
                break;

            case 17: // Pillar of Fire - Base: 120-160 damage, penetrates armor
                int baseDamage17 = 120 + random.Next(41);
                result.Damage = ScaleSpellEffect(baseDamage17, caster, random, profMult);
                result.SpecialEffect = "piercing_fire";
                result.Message += $" {Loc.Get("combat.spell_pillar_of_fire_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 18: // Time Stop - Extra turn
                int baseBonus18 = (int)((35 + (caster.Level / 3)) * profMult);
                result.AttackBonus = baseBonus18;
                result.ProtectionBonus = ScaleProtectionEffect(35 + (caster.Level / 3), caster, profMult);
                result.Duration = 2;   // 1.3.6 G4: 1 ended at the round end it was cast in, before any swing
                result.SpecialEffect = "timestop";
                result.Message += $" {Loc.Get("combat.spell_time_stop_cast", result.AttackBonus, result.ProtectionBonus)}";
                break;

            case 19: // Meteor Swarm - Base: 130-180 damage to all
                int baseDamage19 = 130 + random.Next(51);
                result.Damage = ScaleSpellEffect(baseDamage19, caster, random, profMult);
                result.IsMultiTarget = true;
                result.SpecialEffect = "fire";
                result.Message += $" {Loc.Get("combat.spell_meteor_swarm_cast", result.Damage)}";
                break;

            case 20: // Arcane Immunity - Protection +65
                result.ProtectionBonus = ScaleProtectionEffect(65 + (caster.Level / 2), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "immunity";
                result.Message += $" {Loc.Get("combat.spell_arcane_immunity_cast", caster.Name2, result.ProtectionBonus)}";
                break;

            // --- LEGENDARY TIER (Levels 76-100) ---
            case 21: // Power Word: Stun
                result.SpecialEffect = "stun";
                result.Duration = 3;
                result.Message += $" {Loc.Get("combat.spell_power_word_stun_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"))}";
                break;

            case 22: // Manwe's Creation - Base: 200-280 damage
                int baseDamage22 = 200 + random.Next(81);
                result.Damage = ScaleSpellEffect(baseDamage22, caster, random, profMult);
                result.SpecialEffect = "creation";
                result.Message += $" {Loc.Get("combat.spell_manwes_creation_cast", result.Damage)}";
                break;

            case 23: // Summon Demon - Attack +100
                int baseAttack23 = (int)((100 + (caster.Level)) * profMult);
                result.AttackBonus = baseAttack23;
                result.Duration = 999;
                result.SpecialEffect = "demon";
                result.Message += $" {Loc.Get("combat.spell_summon_demon_cast", result.AttackBonus)}";
                break;

            case 24: // Power Word: Kill - Base: 280-380 damage
                int baseDamage24 = 280 + random.Next(101);
                result.Damage = ScaleSpellEffect(baseDamage24, caster, random, profMult);
                result.SpecialEffect = "death";
                result.Message += $" {Loc.Get("combat.spell_power_word_kill_cast", result.Damage)}";
                break;

            case 25: // Wish - All stats doubled (stat doubling applied by handler)
                result.Duration = 999;
                result.SpecialEffect = "wish";
                result.Message += $" {Loc.Get("combat.spell_wish_cast", caster.Name2)}";
                break;
        }
    }
    
    /// <summary>
    /// Execute Sage spells (mind and nature magic)
    /// 25 spells spread across levels 1-100, themed around Ocean Philosophy
    /// </summary>
    private static void ExecuteSageSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            // --- EARLY TIER (Levels 1-25) - First Awakening ---
            case 1: // Fog of War
                // v1.1.15: now reaches the whole party, so smaller (was 7 + Level/12)
                result.ProtectionBonus = ScaleProtectionEffect(5 + (caster.Level / 15), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "fog";
                result.Message += $" {Loc.Get("combat.sage_fog_cast", result.ProtectionBonus)}";
                break;

            case 2: // Poison Touch - DoT
                result.SpecialEffect = "poison";
                result.Duration = (int)((random.Next(6) + 3 + (caster.Level / 20)) * profMult);
                result.Message += $" {Loc.Get("combat.sage_poison_touch_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"))}";
                break;

            case 3: // Mind Spike - Base: 12-22 damage
                int baseDamage3 = 12 + random.Next(11);
                result.Damage = ScaleSpellEffect(baseDamage3, caster, random, profMult);
                result.SpecialEffect = "psychic";
                result.Message += $" {Loc.Get("combat.sage_mind_spike_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 4: // Freeze
                result.SpecialEffect = "freeze";
                // v1.1.15: 1-2 rounds plus one per 40 levels; the hold budget caps it at 3 (1 on a boss)
                result.Duration = 1 + random.Next(2) + (caster.Level / 40);
                result.Message += $" {Loc.Get("combat.spell_freeze_cast")}";
                break;

            case 5: // Dulling Mist
                // v1.1.15: all enemies slowed 2 rounds (bosses 1 round, and they resist a quarter of the time)
                result.SpecialEffect = "dulling_mist";
                result.IsMultiTarget = true;
                result.Duration = 2;
                result.Message += $" {Loc.Get("combat.sage_dulling_mist_cast")}";
                break;

            case 6: // Scholar's Mark
                // v1.1.15: one target takes +30% damage from every ally for 3 rounds
                result.SpecialEffect = "scholars_mark";
                result.Duration = 3;
                result.Message += $" {Loc.Get("combat.sage_scholars_mark_cast")}";
                break;

            case 7: // Confusion
                result.SpecialEffect = "confusion";
                result.Duration = (int)((random.Next(4) + 2 + (caster.Level / 20)) * profMult);
                result.Message += $" {Loc.Get("combat.sage_confusion_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"))}";
                break;

            // --- MID TIER (Levels 26-50) - Second Awakening ---
            case 8: // Hit Self - Base: 45-65 damage
                int baseDamage8 = 45 + random.Next(21);
                result.Damage = ScaleSpellEffect(baseDamage8, caster, random, profMult);
                result.SpecialEffect = "psychic";
                result.Message += $" {Loc.Get("combat.sage_hit_self_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 9: // Escape
                result.SpecialEffect = "escape";
                result.Message += $" {Loc.Get("combat.sage_escape_cast", caster.Name2)}";
                break;

            case 10: // Slumber Mist
                // v1.1.15: all enemies asleep 2 rounds through the hold rules; any damage wakes; bosses immune
                result.SpecialEffect = "slumber_mist";
                result.IsMultiTarget = true;
                result.Duration = 2;
                result.Message += $" {Loc.Get("combat.sage_slumber_mist_cast")}";
                break;

            case 11: // Steal Life - Base: 40-60 damage, heals half (via drain handler)
                int baseDamage11 = 40 + random.Next(21);
                result.Damage = ScaleSpellEffect(baseDamage11, caster, random, profMult);
                result.SpecialEffect = "drain";
                result.Message += $" {Loc.Get("combat.sage_steal_life_cast", result.Damage)}";
                break;

            case 12: // Psychic Scream - Base: 45-65 damage to all
                int baseDamage12 = 45 + random.Next(21);
                result.Damage = ScaleSpellEffect(baseDamage12, caster, random, profMult);
                result.IsMultiTarget = true;
                // v1.1.15: the damage stays; every enemy hit is also distracted for 2 rounds
                result.SpecialEffect = "psychic_scream";
                result.Duration = 2;
                result.Message += $" {Loc.Get("combat.sage_psychic_scream_cast", result.Damage)}";
                break;

            case 13: // Shadow Cloak: party protection and Blur (v1.1.15)
                result.ProtectionBonus = ScaleProtectionEffect(38 + (caster.Level / 5), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "shadow";
                result.Message += $" {Loc.Get("combat.sage_shadow_cloak_cast", caster.Name2, result.ProtectionBonus)}";
                break;

            case 14: // Compel
                // v1.1.15: all enemies taunted onto the party's tank and weakened, 2 rounds; Old Gods resist
                result.SpecialEffect = "compel";
                result.IsMultiTarget = true;
                result.Duration = 2;
                result.Message += $" {Loc.Get("combat.sage_compel_cast")}";
                break;

            // --- HIGH TIER (Levels 51-75) - Third Awakening ---
            case 15: // Energy Drain - Base: 95-130 damage
                int baseDamage15 = 95 + random.Next(36);
                result.Damage = ScaleSpellEffect(baseDamage15, caster, random, profMult);
                result.SpecialEffect = "drain";
                result.Message += $" {Loc.Get("combat.sage_energy_drain_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 16: // Mind Blank: party protection and status immunity (v1.1.15)
                result.ProtectionBonus = ScaleProtectionEffect(55 + (caster.Level / 3), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "mindblank";
                result.Message += $" {Loc.Get("combat.sage_mind_blank_cast", caster.Name2, result.ProtectionBonus)}";
                break;

            case 17: // Shadow Step - Base: 85-115 damage, ignores defense
                int baseDamage17 = 85 + random.Next(31);
                result.Damage = ScaleSpellEffect(baseDamage17, caster, random, profMult);
                result.SpecialEffect = "shadowstep";
                result.Message += $" {Loc.Get("combat.sage_shadow_step_cast", caster.Name2, result.Damage)}";
                break;

            case 18: // Unveil the Pattern
                // v1.1.15: every enemy marked for 2 rounds (+30% damage from every ally)
                result.SpecialEffect = "unveil_pattern";
                result.IsMultiTarget = true;
                result.Duration = 2;
                result.Message += $" {Loc.Get("combat.sage_unveil_cast")}";
                break;

            case 19: // Mass Confusion - All enemies confused
                result.SpecialEffect = "mass_confusion";
                result.IsMultiTarget = true;
                result.Duration = (int)((random.Next(3) + 2 + (caster.Level / 30)) * profMult);
                result.Message += $" {Loc.Get("combat.sage_mass_confusion_cast")}";
                break;

            case 20: // Noctura's Veil: party protection and Blur (v1.1.15)
                result.ProtectionBonus = ScaleProtectionEffect(75 + (caster.Level / 2), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "shadow";
                result.Message += $" {Loc.Get("combat.sage_noctura_veil_cast", caster.Name2, result.ProtectionBonus)}";
                break;

            // --- LEGENDARY TIER (Levels 76-100) - Deep Awakening ---
            case 21: // Soul Rend - Base: 170-240 damage
                int baseDamage21 = 170 + random.Next(71);
                result.Damage = ScaleSpellEffect(baseDamage21, caster, random, profMult);
                result.SpecialEffect = "soul";
                result.Message += $" {Loc.Get("combat.sage_soul_rend_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 22: // Ocean's Memory: half mana cost for the party (v1.1.15)
                result.SpecialEffect = "ocean_memory";
                result.Duration = 999;
                caster.HasOceanMemory = true;  // Set flag for half mana cost
                result.Message += $" {Loc.Get("combat.sage_ocean_memory_cast", caster.Name2)}";
                break;

            case 23: // Temporal Paradox - Base: 200-280 damage
                int baseDamage23 = 200 + random.Next(81);
                result.Damage = ScaleSpellEffect(baseDamage23, caster, random, profMult);
                result.SpecialEffect = "temporal";
                result.Message += $" {Loc.Get("combat.sage_temporal_paradox_cast", target?.Name2 ?? Loc.Get("combat.sage_the_target"), result.Damage)}";
                break;

            case 24: // Veloura's Embrace: party heal and protection (v1.1.15)
                int baseHeal24 = 240 + random.Next(81);
                result.Healing = ScaleHealingEffect(baseHeal24, caster, random, profMult);
                result.ProtectionBonus = ScaleProtectionEffect(85 + (caster.Level / 2), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.sage_veloura_embrace_cast", result.Healing, result.ProtectionBonus)}";
                break;

            case 25: // Death Kiss - Base: 300-420 damage
                int baseDamage25 = 300 + random.Next(121);
                result.Damage = ScaleSpellEffect(baseDamage25, caster, random, profMult);
                result.SpecialEffect = "death";
                result.Message += $" {Loc.Get("combat.sage_death_kiss_cast", result.Damage)}";
                break;
        }
    }
    
    /// <summary>
    /// Get magic words for spell (Pascal SPELLSU.PAS recreation)
    /// </summary>
    public static string GetMagicWords(CharacterClass characterClass, int spellLevel)
    {
        var spellInfo = GetSpellInfo(characterClass, spellLevel);
        return spellInfo?.MagicWords ?? "Abracadabra";
    }
    
    /// <summary>
    /// Check if character has any spells available
    /// </summary>
    public static bool HasSpells(Character character)
    {
        return character.Class == CharacterClass.Cleric ||
               character.Class == CharacterClass.Magician ||
               character.Class == CharacterClass.Sage ||
               character.Class == CharacterClass.Tidesworn ||
               character.Class == CharacterClass.Wavecaller ||
               character.Class == CharacterClass.Cyclebreaker ||
               character.Class == CharacterClass.Abysswarden ||
               character.Class == CharacterClass.Voidreaver;
    }
    
    /// <summary>
    /// Get highest spell level character can cast
    /// </summary>
    public static int GetMaxSpellLevel(Character character)
    {
        if (!HasSpells(character))
            return 0;
            
        for (int level = GameConfig.MaxSpellLevel; level >= 1; level--)
        {
            if (character.Level >= GetLevelRequired(character.Class, level))
            {
                return level;
            }
        }
        
        return 0;
    }

    // ═══════════════════════════════════════════════════════════════════════════════
    // PRESTIGE CLASS SPELL IMPLEMENTATIONS
    // ═══════════════════════════════════════════════════════════════════════════════

    /// <summary>1.3.6 G11 (Q20): Alethia's Ward's one reflect, the Reflecting status's 15 percent of a melee hit
    /// (CombatEngine's Reflecting read in ProcessMonsterAction), as its cast line states it.</summary>
    internal const int AlethiasWardReflectPercent = 15;

    private static void ExecuteTideswornSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            case 1: // Alethia's Ward - Protection (scales with level) + the Reflecting status's reflect
                // v0.56.0 rework: scaling protection (was +20 flat, now +15 + Level*2).
                // 1.3.6 G11 (Q20, "One reflect"): the one reflect is the Reflecting status that tidal_reflect gives, 15
                // percent of a melee hit; the thorn reflect (10 percent + INT/10) this case also set is gone.
                result.ProtectionBonus = ScaleProtectionEffect(15 + (caster.Level * 2), caster, profMult);
                result.Duration = 999;
                result.SpecialEffect = "tidal_reflect";
                result.Message += $" {Loc.Get("combat.spell_alethias_ward_cast", caster.Name2, result.ProtectionBonus, AlethiasWardReflectPercent)}";
                break;
            case 2: // Purifying Surge - 40-60 heal + cure disease/poison
                int tideHeal2 = 40 + random.Next(21);
                result.Healing = ScaleHealingEffect(tideHeal2, caster, random, profMult);
                result.SpecialEffect = "cure_disease";
                result.Message += $" {Loc.Get("combat.spell_purifying_surge_cast", caster.Name2, result.Healing)}";
                break;
            case 3: // Ocean's Rebuke - 70-95 damage
                int tideDmg3 = 70 + random.Next(26);
                result.Damage = ScaleSpellEffect(tideDmg3, caster, random, profMult);
                result.SpecialEffect = "holy";
                result.Message += $" {Loc.Get("combat.spell_oceans_rebuke_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"), result.Damage)}";
                break;
            case 4: // Covenant of the Deep - All allies +40 protection, +20 attack
                result.ProtectionBonus = ScaleProtectionEffect(40 + (caster.Level / 5), caster, profMult);
                result.AttackBonus = (int)((20 + (caster.Level / 8)) * profMult);
                result.Duration = 999;
                result.IsMultiTarget = true;
                result.Message += $" {Loc.Get("combat.spell_covenant_deep_cast", result.ProtectionBonus, result.AttackBonus)}";
                break;
            case 5: // Deluge of Sanctity - 200-280 AoE damage + heal self 100 (2-round cooldown)
                int tideDmg5 = 200 + random.Next(81);
                result.Damage = ScaleSpellEffect(tideDmg5, caster, random, profMult);
                result.Healing = ScaleHealingEffect(100, caster, random, profMult);
                result.IsMultiTarget = true;
                result.Message += $" {Loc.Get("combat.spell_deluge_cast", result.Damage, caster.Name2, result.Healing)}";
                caster.DelugeCooldown = 3; // Ticks down each round, castable again after 2 rounds
                break;
        }
    }

    private static void ExecuteWavecallerSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            case 1: // Harmonic Resonance - +15 attack, +10 defense
                result.AttackBonus = (int)((15 + (caster.Level / 10)) * profMult);
                result.ProtectionBonus = ScaleProtectionEffect(10 + (caster.Level / 12), caster, profMult);
                result.Duration = 999;
                result.Message += $" {Loc.Get("combat.spell_harmonic_resonance_cast", result.AttackBonus, result.ProtectionBonus)}";
                break;
            case 2: // Tidecall Barrier - All allies +25 protection
                result.ProtectionBonus = ScaleProtectionEffect(25 + (caster.Level / 6), caster, profMult);
                result.Duration = 999;
                result.IsMultiTarget = true;
                result.Message += $" {Loc.Get("combat.spell_tidecall_barrier_cast", result.ProtectionBonus)}";
                break;
            case 3: // Siren's Lament - All enemies debuffed + base damage (crit = double duration + bonus damage)
                result.SpecialEffect = "weaken";
                bool sirenCrit = result.IsCriticalCast;
                result.Duration = sirenCrit ? 8 : 4;
                int sirenBaseDmg = 25 + random.Next(15) + (caster.Level / 2);
                result.Damage = sirenCrit
                    ? ScaleSpellEffect(40 + random.Next(20) + sirenBaseDmg, caster, random, profMult)
                    : ScaleSpellEffect(sirenBaseDmg, caster, random, profMult);
                result.IsMultiTarget = true;
                if (sirenCrit)
                    result.Message += $" {Loc.Get("combat.spell_sirens_lament_crit_cast", result.Duration, result.Damage)}";
                else
                    result.Message += $" {Loc.Get("combat.spell_sirens_lament_cast", result.Damage, result.Duration)}";
                break;
            case 4: // Alethia's Grace - 80-120 heal to all allies
                int waveHeal4 = 80 + random.Next(41);
                result.Healing = ScaleHealingEffect(waveHeal4, caster, random, profMult);
                result.IsMultiTarget = true;
                result.Message += $" {Loc.Get("combat.spell_alethias_grace_cast", result.Healing)}";
                break;
            case 5: // Symphony of the Depths - Massive buff + guaranteed crit, costs 50% HP
                result.AttackBonus = (int)((60 + (caster.Level / 3)) * profMult);
                result.ProtectionBonus = ScaleProtectionEffect(40 + (caster.Level / 4), caster, profMult);
                result.Duration = 999;
                result.IsMultiTarget = true;
                // Guaranteed crit on next attack via Hidden status (auto-crit mechanic from v0.53.8).
                // Player report: "the 'Hid' status seems to wear off before I can choose the next
                // action after casting the spell." Root: ProcessStatusEffects fires at the start
                // of the next round (and before each player action prompt in single-monster combat)
                // and decrements Hidden from 1 → 0, removing it before the player can attack to
                // consume the auto-crit. Setting it to 2 lets the status survive that one tick so
                // the player's next attack actually fires the crit. Matches the `shadow` ability
                // pattern at CombatEngine.cs:13068 / :20225 which already used 2.
                if (!caster.ActiveStatuses.ContainsKey(StatusEffect.Hidden))
                    caster.ActiveStatuses[StatusEffect.Hidden] = 2;
                int hpCost = (int)(caster.MaxHP * 0.50);
                caster.HP = Math.Max(1, caster.HP - hpCost);
                result.Message += $" {Loc.Get("combat.spell_symphony_cast", result.AttackBonus, result.ProtectionBonus, caster.Name2, hpCost)}";
                break;
        }
    }

    private static void ExecuteCyclebreakerSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            case 1: // Deja Vu - Dodge next attack
                result.SpecialEffect = "dodge_next";
                result.Duration = 1;
                result.Message += $" {Loc.Get("combat.spell_deja_vu_cast", caster.Name2)}";
                break;
            case 2: // Probability Shift - Target crit=0%, miss+30% for 3 rounds
                result.SpecialEffect = "probability_shift";
                result.Duration = 3;
                result.Message += $" {Loc.Get("combat.spell_probability_shift_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"))}";
                break;
            case 3: // Echo of Tomorrow - 80-110 damage, ignores 50% defense
                int cbDmg3 = 80 + random.Next(31);
                result.Damage = ScaleSpellEffect(cbDmg3, caster, random, profMult);
                result.SpecialEffect = "ignore_half_defense";
                result.Message += $" {Loc.Get("combat.spell_echo_tomorrow_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"), result.Damage)}";
                break;
            case 4: // Cycle Rewind - Heal exactly 30% of the caster's max HP (no level, Wisdom or variance scaling)
                result.Healing = (int)(caster.MaxHP * 0.30);
                result.SpecialEffect = "cure_disease";
                result.Message += $" {Loc.Get("combat.spell_cycle_rewind_cast", caster.Name2, result.Healing)}";
                break;
            case 5: // Paradox Collapse - 250-350 damage + 10% of all damage dealt this fight
                int cbDmg5 = 250 + random.Next(101);
                result.Damage = ScaleSpellEffect(cbDmg5, caster, random, profMult);
                result.SpecialEffect = "paradox_collapse";
                result.Message += $" {Loc.Get("combat.spell_paradox_collapse_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"), result.Damage)}";
                break;
        }
    }

    private static void ExecuteAbysswardenSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            case 1: // Prison Siphon - 12-18 damage, heal 50%
                int abDmg1 = 12 + random.Next(7);
                result.Damage = ScaleSpellEffect(abDmg1, caster, random, profMult);
                result.Healing = result.Damage / 2;
                result.Message += $" {Loc.Get("combat.spell_prison_siphon_cast", caster.Name2, result.Damage, result.Healing)}";
                break;
            case 2: // Noctura's Whisper - Debuff: -25% attack, -25% defense, 20% skip
                result.SpecialEffect = "weaken";
                result.Duration = 3;
                result.Message += $" {Loc.Get("combat.spell_nocturas_whisper_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"))}";
                break;
            case 3: // Abyssal Chains - 65-85 damage, immobilize 2 rounds
                int abDmg3 = 65 + random.Next(21);
                result.Damage = ScaleSpellEffect(abDmg3, caster, random, profMult);
                result.SpecialEffect = "stun";
                result.Duration = 2;
                result.Message += $" {Loc.Get("combat.spell_abyssal_chains_cast", target?.Name2 ?? Loc.Get("combat.sage_the_enemy"), result.Damage)}";
                break;
            case 4: // Devour Essence - 100-140 damage, heal 75%, restore 20 mana
                int abDmg4 = 100 + random.Next(41);
                result.Damage = ScaleSpellEffect(abDmg4, caster, random, profMult);
                result.Healing = (int)(result.Damage * 0.75);
                caster.Mana = Math.Min(caster.MaxMana, caster.Mana + 20);
                result.Message += $" {Loc.Get("combat.spell_devour_essence_cast", caster.Name2, result.Damage, result.Healing)}";
                break;
            case 5: // Maelketh's Prison Break - 220-300 damage, 10% backlash
                int abDmg5 = 220 + random.Next(81);
                result.Damage = ScaleSpellEffect(abDmg5, caster, random, profMult);
                int backlash = (int)(result.Damage * 0.10);
                caster.HP = Math.Max(1, caster.HP - backlash);
                result.Message += $" {Loc.Get("combat.spell_prison_break_cast", result.Damage, backlash, caster.Name2)}";
                break;
        }
    }

    private static void ExecuteVoidreaverSpell(Character caster, int spellLevel, Character target, List<Character> allTargets, SpellResult result, Random random, float profMult = 1.0f)
    {
        switch (spellLevel)
        {
            case 1: // Soul Shred - 15-22 + 5% current HP
                int vrDmg1 = 15 + random.Next(8) + (int)(caster.HP * 0.05);
                result.Damage = ScaleSpellEffect(vrDmg1, caster, random, profMult);
                result.Message += $" {Loc.Get("combat.spell_soul_shred_cast", caster.Name2, result.Damage)}";
                break;
            case 2: // Blood Pact - Sacrifice 20% max HP, gain attack bonus + guaranteed crit
                int sacrifice = (int)(caster.MaxHP * 0.20);
                caster.HP = Math.Max(1, caster.HP - sacrifice);
                result.AttackBonus = (int)((50 + (caster.Level / 3)) * profMult);
                result.Duration = 999;
                // Grant guaranteed critical strike on next hit via Hidden status (auto-crit mechanic).
                // Hidden = 2 so it survives the next-round status tick (see Symphony of the
                // Depths fix); 1 was decremented to 0 by ProcessStatusEffects before the
                // player got their next attack.
                if (!caster.ActiveStatuses.ContainsKey(StatusEffect.Hidden))
                    caster.ActiveStatuses[StatusEffect.Hidden] = 2;
                result.Message += $" {Loc.Get("combat.spell_blood_pact_cast", caster.Name2, sacrifice, result.AttackBonus)}";
                break;
            case 3: // Void Bolt - 90-120 damage, ignores all defense
                int vrDmg3 = 90 + random.Next(31);
                result.Damage = ScaleSpellEffect(vrDmg3, caster, random, profMult);
                result.SpecialEffect = "ignore_defense";
                result.Message += $" {Loc.Get("combat.spell_void_bolt_cast", result.Damage)}";
                break;
            case 4: // Consume the Fallen - Heal 100+ HP (simplified from "50% of last killed")
                // 1.3.6 G11 (Q14, "Flat 25 percent"): exactly 25 percent of max HP, at least 100, with no level, Wisdom
                // or variance scaling, as Cycle Rewind
                result.Healing = Math.Max(100, (int)(caster.MaxHP * 0.25));
                result.Message += $" {Loc.Get("combat.spell_consume_fallen_cast", caster.Name2, result.Healing)}";
                break;
            case 5: // Unmaking - 200-280 damage, costs 10% current HP (1.3.7: was 25%; damage reduced from 350-450)
                // 1-round cooldown — can't spam the most powerful spell every round
                if (caster.UnmakingCooldown > 0)
                {
                    result.Success = false;
                    result.Message += $" {Loc.Get("combat.spell_unmaking_recovering")}";
                    result.SpecialEffect = "fail";
                    result.CooldownBlocked = true;
                    // Refund mana since we blocked the cast
                    caster.Mana += result.ManaCost;
                    break;
                }
                int unmakeCost = (int)(caster.HP * 0.10);   // 1.3.7: was 0.25
                caster.HP = Math.Max(1, caster.HP - unmakeCost);
                int vrDmg5 = 200 + random.Next(81);
                result.Damage = ScaleSpellEffect(vrDmg5, caster, random, profMult);
                result.SpecialEffect = "unmaking";
                result.Message += $" {Loc.Get("combat.spell_unmaking_cast", caster.Name2, result.Damage, unmakeCost)}";
                caster.UnmakingCooldown = 2; // Ticks down each round, castable again after 1 round
                break;
        }
    }
}
