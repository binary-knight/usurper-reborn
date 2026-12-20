using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.UI;

/// <summary>
/// Training System - D&D-style proficiency and roll mechanics
/// Players earn training points on level up and can spend them to improve abilities/spells
/// Each skill has proficiency levels that affect success chance and power
/// </summary>
public static class TrainingSystem
{
    /// <summary>
    /// Proficiency levels for abilities and spells
    /// Each level provides bonuses to rolls and effect power
    /// </summary>
    public enum ProficiencyLevel
    {
        Untrained = 0,   // -2 to rolls, 50% effect power, 25% fail chance
        Poor = 1,        // -1 to rolls, 70% effect power, 15% fail chance
        Average = 2,     // +0 to rolls, 100% effect power, 10% fail chance
        Good = 3,        // +1 to rolls, 115% effect power, 7% fail chance
        Skilled = 4,     // +2 to rolls, 130% effect power, 5% fail chance
        Expert = 5,      // +3 to rolls, 145% effect power, 3% fail chance
        Superb = 6,      // +4 to rolls, 160% effect power, 2% fail chance
        Master = 7,      // +5 to rolls, 180% effect power, 1% fail chance
        Legendary = 8    // +7 to rolls, 200% effect power, 0% fail chance
    }

    /// <summary>
    /// Get the display name for a proficiency level
    /// </summary>
    public static string GetProficiencyName(ProficiencyLevel level)
    {
        return level switch
        {
            ProficiencyLevel.Untrained => Loc.Get("training.prof_untrained"),
            ProficiencyLevel.Poor => Loc.Get("training.prof_poor"),
            ProficiencyLevel.Average => Loc.Get("training.prof_average"),
            ProficiencyLevel.Good => Loc.Get("training.prof_good"),
            ProficiencyLevel.Skilled => Loc.Get("training.prof_skilled"),
            ProficiencyLevel.Expert => Loc.Get("training.prof_expert"),
            ProficiencyLevel.Superb => Loc.Get("training.prof_superb"),
            ProficiencyLevel.Master => Loc.Get("training.prof_master"),
            ProficiencyLevel.Legendary => Loc.Get("training.prof_legendary"),
            _ => Loc.Get("training.prof_unknown")
        };
    }

    /// <summary>
    /// Get color for proficiency level display
    /// </summary>
    public static string GetProficiencyColor(ProficiencyLevel level)
    {
        return level switch
        {
            ProficiencyLevel.Untrained => "dark_gray",
            ProficiencyLevel.Poor => "gray",
            ProficiencyLevel.Average => "white",
            ProficiencyLevel.Good => "green",
            ProficiencyLevel.Skilled => "bright_green",
            ProficiencyLevel.Expert => "cyan",
            ProficiencyLevel.Superb => "bright_cyan",
            ProficiencyLevel.Master => "yellow",
            ProficiencyLevel.Legendary => "bright_magenta",
            _ => "white"
        };
    }

    /// <summary>
    /// Get roll modifier for proficiency level
    /// </summary>
    public static int GetRollModifier(ProficiencyLevel level)
    {
        return level switch
        {
            ProficiencyLevel.Untrained => -2,
            ProficiencyLevel.Poor => -1,
            ProficiencyLevel.Average => 0,
            ProficiencyLevel.Good => 1,
            ProficiencyLevel.Skilled => 2,
            ProficiencyLevel.Expert => 3,
            ProficiencyLevel.Superb => 4,
            ProficiencyLevel.Master => 5,
            ProficiencyLevel.Legendary => 7,
            _ => 0
        };
    }

    /// <summary>
    /// Get effect power multiplier (1.0 = 100%)
    /// </summary>
    public static float GetEffectMultiplier(ProficiencyLevel level)
    {
        return level switch
        {
            ProficiencyLevel.Untrained => 0.50f,
            ProficiencyLevel.Poor => 0.70f,
            ProficiencyLevel.Average => 1.00f,
            ProficiencyLevel.Good => 1.15f,
            ProficiencyLevel.Skilled => 1.30f,
            ProficiencyLevel.Expert => 1.45f,
            ProficiencyLevel.Superb => 1.60f,
            ProficiencyLevel.Master => 1.80f,
            ProficiencyLevel.Legendary => 2.00f,
            _ => 1.00f
        };
    }

    /// <summary>
    /// Get failure chance (0-100%)
    /// </summary>
    public static int GetFailureChance(ProficiencyLevel level)
    {
        return level switch
        {
            ProficiencyLevel.Untrained => 25,
            ProficiencyLevel.Poor => 15,
            ProficiencyLevel.Average => 10,
            ProficiencyLevel.Good => 7,
            ProficiencyLevel.Skilled => 5,
            ProficiencyLevel.Expert => 3,
            ProficiencyLevel.Superb => 2,
            ProficiencyLevel.Master => 1,
            ProficiencyLevel.Legendary => 0,
            _ => 10
        };
    }

    /// <summary>
    /// Training points required to reach next level (progress needed)
    /// </summary>
    public static int GetPointsForNextLevel(ProficiencyLevel currentLevel)
    {
        return currentLevel switch
        {
            ProficiencyLevel.Untrained => 1,   // 1 progress to reach Poor
            ProficiencyLevel.Poor => 2,        // 2 progress to reach Average
            ProficiencyLevel.Average => 3,     // 3 progress to reach Good
            ProficiencyLevel.Good => 4,        // 4 progress to reach Skilled
            ProficiencyLevel.Skilled => 5,     // 5 progress to reach Expert
            ProficiencyLevel.Expert => 7,      // 7 progress to reach Superb
            ProficiencyLevel.Superb => 10,     // 10 progress to reach Master
            ProficiencyLevel.Master => 15,     // 15 progress to reach Legendary
            ProficiencyLevel.Legendary => 999, // Cannot improve further
            _ => 999
        };
    }

    /// <summary>
    /// Cost in training points per 1 progress point (scales with level)
    /// Higher proficiency = more expensive to train
    /// </summary>
    public static int GetTrainingCostPerPoint(ProficiencyLevel currentLevel)
    {
        return currentLevel switch
        {
            ProficiencyLevel.Untrained => 1,   // 1 training point per progress
            ProficiencyLevel.Poor => 1,        // 1 training point per progress
            ProficiencyLevel.Average => 2,     // 2 training points per progress
            ProficiencyLevel.Good => 2,        // 2 training points per progress
            ProficiencyLevel.Skilled => 3,     // 3 training points per progress
            ProficiencyLevel.Expert => 3,      // 3 training points per progress
            ProficiencyLevel.Superb => 4,      // 4 training points per progress
            ProficiencyLevel.Master => 5,      // 5 training points per progress
            ProficiencyLevel.Legendary => 999, // Cannot improve further
            _ => 999
        };
    }

    /// <summary>
    /// Calculate total training points needed to reach next level from current progress
    /// </summary>
    public static int GetTotalCostToNextLevel(ProficiencyLevel currentLevel, int currentProgress)
    {
        int progressNeeded = GetPointsForNextLevel(currentLevel) - currentProgress;
        int costPerPoint = GetTrainingCostPerPoint(currentLevel);
        return progressNeeded * costPerPoint;
    }

    /// <summary>
    /// Calculate training points earned per level
    /// Based on character class and Intelligence/Wisdom
    /// </summary>
    public static int CalculateTrainingPointsPerLevel(Character character)
    {
        // Base: 3 points per level
        int basePoints = 3;

        // Class bonuses
        int classBonus = character.Class switch
        {
            CharacterClass.Sage => 3,        // Scholars learn fastest
            CharacterClass.Magician => 2,    // Mages are quick learners
            CharacterClass.Cleric => 2,      // Divine training
            CharacterClass.Alchemist => 2,   // Studious types
            CharacterClass.Bard => 1,        // Jack of all trades
            CharacterClass.Ranger => 1,      // Wilderness training
            CharacterClass.Assassin => 1,    // Specialized training
            CharacterClass.Paladin => 1,     // Disciplined
            CharacterClass.Warrior => 0,     // Standard
            CharacterClass.Barbarian => 0,   // Instinct over training
            CharacterClass.Jester => 0,      // Learns by doing
            CharacterClass.MysticShaman => 2, // Spiritual training
            CharacterClass.Tidesworn => 1,   // Ocean discipline
            CharacterClass.Wavecaller => 2,  // Harmonic study
            CharacterClass.Cyclebreaker => 2, // Temporal mastery
            CharacterClass.Abysswarden => 1, // Prison warden training
            CharacterClass.Voidreaver => 2,  // Void mastery
            _ => 0
        };

        // Stat bonuses (every 20 points of Int or Wis gives +1)
        int statBonus = (int)((character.Intelligence + character.Wisdom) / 40);

        return basePoints + classBonus + statBonus;
    }

    /// <summary>
    /// Chance to improve a skill through combat use (0-100%)
    /// Lower proficiency = higher chance to learn
    /// </summary>
    public static int GetCombatImprovementChance(ProficiencyLevel level)
    {
        return level switch
        {
            ProficiencyLevel.Untrained => 15,  // 15% chance per use
            ProficiencyLevel.Poor => 10,       // 10% chance
            ProficiencyLevel.Average => 7,     // 7% chance
            ProficiencyLevel.Good => 5,        // 5% chance
            ProficiencyLevel.Skilled => 3,     // 3% chance
            ProficiencyLevel.Expert => 2,      // 2% chance
            ProficiencyLevel.Superb => 1,      // 1% chance
            ProficiencyLevel.Master => 0,      // Cannot improve through use
            ProficiencyLevel.Legendary => 0,   // Cannot improve through use
            _ => 0
        };
    }

    /// <summary>
    /// Roll a D20 with modifiers - core combat mechanic
    /// </summary>
    public static RollResult RollD20(int modifier, int targetDC, Random? random = null)
    {
        random ??= Random.Shared;
        int roll = random.Next(1, 21); // 1-20
        int total = roll + modifier;

        return new RollResult
        {
            NaturalRoll = roll,
            Modifier = modifier,
            Total = total,
            TargetDC = targetDC,
            Success = total >= targetDC,
            IsCriticalSuccess = roll == 20,
            IsCriticalFailure = roll == 1
        };
    }

    /// <summary>
    /// Roll for ability/spell success
    /// </summary>
    public static RollResult RollAbilityCheck(
        Character caster,
        string skillId,
        int baseDC,
        Random? random = null)
    {
        random ??= Random.Shared;

        // Get proficiency
        var proficiency = GetSkillProficiency(caster, skillId);

        // Calculate modifier
        int rollMod = GetRollModifier(proficiency);

        // Add stat modifier based on skill type
        int statMod = 0;
        if (IsSpell(skillId))
        {
            // Spells use Int or Wis
            if (caster.Class == CharacterClass.Magician)
                statMod = (int)((caster.Intelligence - 10) / 2);
            else if (caster.Class == CharacterClass.Cleric)
                statMod = (int)((caster.Wisdom - 10) / 2);
            else
                statMod = (int)(((caster.Intelligence + caster.Wisdom) / 2 - 10) / 2);
        }
        else
        {
            // Physical abilities use Str or Dex
            var ability = ClassAbilitySystem.GetAbility(skillId);
            if (ability != null && ability.Type == ClassAbilitySystem.AbilityType.Attack)
                statMod = (int)((caster.Strength - 10) / 2);
            else if (ability != null && ability.Type == ClassAbilitySystem.AbilityType.Defense)
                statMod = (int)((caster.Dexterity - 10) / 2);
            else
                statMod = (int)(((caster.Strength + caster.Dexterity) / 2 - 10) / 2);
        }

        // Level bonus (small)
        int levelMod = caster.Level / 10;

        int totalMod = rollMod + statMod + levelMod;

        // Check for flat failure chance first
        int failChance = GetFailureChance(proficiency);
        if (random.Next(100) < failChance)
        {
            // Automatic failure due to inexperience
            return new RollResult
            {
                NaturalRoll = 0,
                Modifier = totalMod,
                Total = totalMod,
                TargetDC = baseDC,
                Success = false,
                IsCriticalFailure = true,
                FailureReason = Loc.Get("training.skill_fumble")
            };
        }

        return RollD20(totalMod, baseDC, random);
    }

    /// <summary>
    /// Roll for attack success (player attacking monster)
    /// </summary>
    public static RollResult RollAttack(
        Character attacker,
        int targetAC,
        bool isAbility = false,
        string? abilityId = null,
        Random? random = null)
    {
        random ??= Random.Shared;

        // Base modifier from Strength (v0.41.4: reduced from /2 to /3 to slow hit scaling)
        int statMod = (int)((attacker.Strength - 10) / 3);

        // Proficiency modifier if using trained ability
        int profMod = 0;
        if (isAbility && !string.IsNullOrEmpty(abilityId))
        {
            var proficiency = GetSkillProficiency(attacker, abilityId);
            profMod = GetRollModifier(proficiency);
        }
        else
        {
            // Basic attack - check weapon proficiency
            profMod = GetRollModifier(GetSkillProficiency(attacker, "basic_attack"));
        }

        // Level bonus
        int levelMod = attacker.Level / 5;

        // Equipment bonus (weapon quality)
        int equipMod = (int)(attacker.WeapPow / 20);

        int rawMod = statMod + profMod + levelMod + equipMod;

        // Diminishing returns: full value up to +6, third rate above that (v0.41.4: was /2).
        // Keeps hit chance meaningful across 100 levels instead of auto-hitting by level 8.
        // Raw +6 → +6, Raw +12 → +8, Raw +36 → +16, Raw +51 → +21
        int totalMod = rawMod <= 6 ? rawMod : 6 + (rawMod - 6) / 3;

        return RollD20(totalMod, targetAC, random);
    }

    /// <summary>
    /// Roll for monster attack success
    /// </summary>
    /// <summary>
    /// Calculate the player's D20 hit-roll AC (what monsters roll against to hit).
    /// This is NOT the same as ArmPow (damage reduction) or Defence stat.
    /// </summary>
    public static int CalculatePlayerHitRollAC(Character target)
    {
        int ac = 10 + (int)((target.Dexterity - 10) / 3) + (int)(target.ArmPow / 25) + (target.Level / 10);

        if (target.MagicACBonus > 0)
            ac += (int)(target.MagicACBonus / 25);

        if (target.HasStatusEffect("evasion"))
            ac += 10;
        if (target.HasStatusEffect("invisible"))
            ac += 5;

        return ac;
    }

    public static RollResult RollMonsterAttack(
        Monster monster,
        Character target,
        Random? random = null,
        int armourClassBonus = 0)
    {
        random ??= Random.Shared;

        // Monster attack modifier (v0.41.4: Level/3 → Level/2 so monsters hit more reliably)
        int monsterMod = monster.Level / 2 + (int)((monster.Strength - 10) / 3);

        // 1.3.2: armourClassBonus is the side's Paladin aura (CombatEngine.SideAuraBonus), before the clamp below
        int playerAC = CalculatePlayerHitRollAC(target) + armourClassBonus;

        // v0.65.0 (1.0-prep B2): bounded accuracy vs at-level threats. Player
        // AC scales with DEX/3 + ArmPow/25 while monster accuracy scales with
        // Level/2 + Str/3 -- and player stat/gear growth so outpaces it that
        // by floor ~30 a geared player's AC exceeds the monster's best
        // possible roll entirely: monsters could ONLY hit on natural 20s.
        // Telemetry flagged this twice (v0.61.5, v0.61.6: "damage taken at
        // floor 30+ is literally 0") and it survived two deferrals; the
        // result was the longest stretch of the game running on autopilot.
        //
        // Fix: clamp the NATURAL ROLL NEEDED, not the stats. Against an
        // at-level monster (within AtLevelAccuracyGap levels of the player),
        // the needed roll is clamped to [MinNeeded, MaxNeeded] -- i.e. an
        // at-level monster always has at least a (21-MaxNeeded)*5% chance to
        // land a swing and never more than (21-MinNeeded)*5%. Weaker monsters
        // (the player descending to farm) keep their natural near-zero hit
        // chance, capped only by the universal MaxNeeded so no monster is
        // ever 100% hopeless beyond nat-20. Early game is untouched: needed
        // rolls there already fall inside the clamp window. Tank gear still
        // matters -- it moves you from the natural needed-roll toward the
        // floor, and the per-hit damage reduction layers are unchanged.
        int needed = playerAC - monsterMod;
        bool atLevelThreat = monster.Level >= target.Level - GameConfig.AtLevelAccuracyGap;
        int maxNeeded = atLevelThreat
            ? GameConfig.MonsterAccuracyMaxNeededAtLevel   // 16 -> at least 25% hit chance
            : GameConfig.MonsterAccuracyMaxNeededWeak;     // 19 -> at least 10% hit chance
        needed = Math.Min(needed, maxNeeded);
        if (atLevelThreat)
            needed = Math.Max(needed, GameConfig.MonsterAccuracyMinNeeded); // 3 -> at most 90%

        // Express the clamp through the effective DC so the roll display
        // (natural + modifier vs DC) stays internally consistent.
        int effectiveAC = monsterMod + needed;

        return RollD20(monsterMod, effectiveAC, random);
    }

    /// <summary>
    /// 1.2.8 difficulty pass: the attack modifier of a player's to-hit roll. It is RollAttack's sum for a basic
    /// attack (Strength, basic attack proficiency, level, weapon power) with Dexterity added inside the same
    /// diminished sum.
    /// </summary>
    public static int PlayerHitModifier(Character attacker)
    {
        int statMod = (int)((attacker.Strength - 10) / 3);
        int dexMod = (int)((attacker.Dexterity - 10) / 4);
        int profMod = GetRollModifier(GetSkillProficiency(attacker, "basic_attack"));
        int levelMod = attacker.Level / 5;
        int equipMod = (int)(attacker.WeapPow / 20);
        int rawMod = statMod + dexMod + profMod + levelMod + equipMod;
        return rawMod <= 6 ? rawMod : 6 + (rawMod - 6) / 3;
    }

    /// <summary>
    /// 1.2.8: the armour class a player's attack rolls against: the monster's level and Defence, the attacker's
    /// rage (+4), power stance (+2), blessing (-2), royal blessing (-2) and blindness (+6), plus acBonus.
    /// </summary>
    public static int PlayerHitTargetAC(Character attacker, Monster target, int acBonus = 0)
    {
        int ac = 10 + (target.Level / 2) + (int)(target.Defence / 10);
        if (attacker.IsRaging) ac += 4;
        if (attacker.HasStatus(StatusEffect.PowerStance)) ac += 2;
        if (attacker.HasStatus(StatusEffect.Blessed)) ac -= 2;
        if (attacker.HasStatus(StatusEffect.RoyalBlessing)) ac -= 2;
        if (attacker.Blind || attacker.HasStatus(StatusEffect.Blinded)) ac += 6;
        return ac + acBonus;
    }

    /// <summary>
    /// 1.2.8: the natural roll a player's attack needs, after the clamp. The window mirrors the monster's
    /// (RollMonsterAttack): at most PlayerHitMaxNeededAtLevel against a target up to AtLevelAccuracyGap levels
    /// above the attacker, at most PlayerHitMaxNeededAbove against a higher one, never below
    /// PlayerHitMinNeeded. acBonus raises the armour class and the top of the window alike; neededBonus is
    /// taken off the clamped roll (Precise Strike).
    /// </summary>
    public static int PlayerHitNeeded(Character attacker, Monster target, int acBonus = 0, int neededBonus = 0)
    {
        int needed = PlayerHitTargetAC(attacker, target, acBonus) - PlayerHitModifier(attacker);
        bool atLevel = target.Level <= attacker.Level + GameConfig.AtLevelAccuracyGap;
        int maxNeeded = (atLevel ? GameConfig.PlayerHitMaxNeededAtLevel : GameConfig.PlayerHitMaxNeededAbove) + acBonus;
        needed = Math.Min(needed, maxNeeded);
        needed -= neededBonus;
        return Math.Max(needed, GameConfig.PlayerHitMinNeeded);
    }

    /// <summary>
    /// 1.2.8 difficulty pass: a player's (or a teammate's) to-hit roll against a monster. One die from rng: a
    /// natural 1 always misses, a natural 20 always hits, anything else hits when it reaches the needed roll
    /// (PlayerHitNeeded). There are no damage tiers for beating the roll by a margin: the caller deals the
    /// damage it dealt before, and takes the natural 20 as the basic swing's critical hit.
    /// </summary>
    public static PlayerHitRoll RollPlayerHit(Character attacker, Monster target, int acBonus, Random? rng, int neededBonus = 0)
    {
        rng ??= Random.Shared;
        int needed = PlayerHitNeeded(attacker, target, acBonus, neededBonus);
        int natural = rng.Next(1, 21);
        bool hit = natural == 20 || (natural != 1 && natural >= needed);
        return new PlayerHitRoll(natural, needed, hit);
    }

    /// <summary>
    /// Calculate the DC for an ability based on monster level
    /// </summary>
    public static int CalculateAbilityDC(int monsterLevel)
    {
        // Base DC 10, +1 per 5 monster levels
        return 10 + (monsterLevel / 5);
    }

    /// <summary>
    /// Get a character's proficiency in a skill
    /// </summary>
    public static ProficiencyLevel GetSkillProficiency(Character character, string skillId)
    {
        ProficiencyLevel stored = ProficiencyLevel.Untrained;
        bool hasStored = character.SkillProficiencies.TryGetValue(skillId, out var storedVal);
        if (hasStored) stored = storedVal;

        // Class skills: NPCs/companions scale with level (they can't visit the training hall)
        if (IsClassSkill(character.Class, skillId))
        {
            if (character is NPC || character.IsCompanion)
            {
                ProficiencyLevel levelDefault = character.Level switch
                {
                    >= 50 => ProficiencyLevel.Superb,
                    >= 35 => ProficiencyLevel.Expert,
                    >= 20 => ProficiencyLevel.Skilled,
                    >= 10 => ProficiencyLevel.Good,
                    _ => ProficiencyLevel.Average
                };
                return (ProficiencyLevel)Math.Max((int)stored, (int)levelDefault);
            }
            // Players default to Average — they can train at the Level Master
            if (!hasStored) return ProficiencyLevel.Average;
        }

        return stored;
    }

    /// <summary>
    /// Set a character's proficiency in a skill
    /// </summary>
    public static void SetSkillProficiency(Character character, string skillId, ProficiencyLevel level)
    {
        character.SkillProficiencies[skillId] = level;
    }

    /// <summary>
    /// Get accumulated training progress toward next level
    /// </summary>
    public static int GetTrainingProgress(Character character, string skillId)
    {
        if (character.SkillTrainingProgress.TryGetValue(skillId, out var progress))
        {
            return progress;
        }
        return 0;
    }

    /// <summary>
    /// Add training progress to a skill (returns true if level up occurred)
    /// </summary>
    public static bool AddTrainingProgress(Character character, string skillId, int points)
    {
        var currentLevel = GetSkillProficiency(character, skillId);
        if (currentLevel >= ProficiencyLevel.Legendary)
            return false; // Already maxed

        int currentProgress = GetTrainingProgress(character, skillId);
        int requiredPoints = GetPointsForNextLevel(currentLevel);

        currentProgress += points;

        if (currentProgress >= requiredPoints)
        {
            // Level up! v0.57.13: discard overflow instead of carrying it into the next tier.
            // Overflow was paid at the OLD tier's training-point rate but would be refunded by
            // CalculateTotalPointsInvested at the NEW tier's (higher) rate on respec, inflating
            // the refund. No current caller produces overflow (TrainSkill caps progressToAdd at
            // progressToNextLevel; TryImproveFromUse adds 1), so this is purely a latent-bug
            // guard — observable behavior is unchanged.
            var newLevel = (ProficiencyLevel)((int)currentLevel + 1);
            SetSkillProficiency(character, skillId, newLevel);
            character.SkillTrainingProgress[skillId] = 0;
            return true;
        }

        character.SkillTrainingProgress[skillId] = currentProgress;
        return false;
    }

    /// <summary>
    /// Get the proficiency cap for a character based on their type.
    /// Players can reach Legendary, companions Superb, NPCs Expert.
    /// </summary>
    public static int GetProficiencyCapForCharacter(Character character)
    {
        if (character.IsCompanion)
            return GameConfig.CompanionProficiencyCap;
        if (character is NPC)
            return GameConfig.NPCProficiencyCap;
        return (int)ProficiencyLevel.Legendary; // Players have no cap
    }

    /// <summary>
    /// Try to improve skill through combat use
    /// </summary>
    /// <param name="maxLevel">Optional proficiency cap (use GetProficiencyCapForCharacter)</param>
    public static bool TryImproveFromUse(Character character, string skillId, Random? random = null, int maxLevel = (int)ProficiencyLevel.Legendary)
    {
        random ??= Random.Shared;

        var currentLevel = GetSkillProficiency(character, skillId);

        // Enforce proficiency cap
        if ((int)currentLevel >= maxLevel)
            return false;

        int chance = GetCombatImprovementChance(currentLevel);

        if (random.Next(100) < chance)
        {
            // Gained experience! Add 1 training point worth of progress
            return AddTrainingProgress(character, skillId, 1);
        }

        return false;
    }

    /// <summary>
    /// Check if a skill is a spell (vs ability)
    /// </summary>
    public static bool IsSpell(string skillId)
    {
        // Spells are prefixed with class_spell_level format or just "spell_X"
        return skillId.StartsWith("spell_") ||
               skillId.StartsWith("cleric_") ||
               skillId.StartsWith("magician_") ||
               skillId.StartsWith("sage_");
    }

    /// <summary>
    /// Get spell skill ID
    /// </summary>
    public static string GetSpellSkillId(CharacterClass casterClass, int spellLevel)
    {
        string classPrefix = casterClass switch
        {
            CharacterClass.Cleric => "cleric",
            CharacterClass.Magician => "magician",
            CharacterClass.Sage => "sage",
            _ => "spell"
        };
        return $"{classPrefix}_spell_{spellLevel}";
    }

    /// <summary>
    /// Check if a skill is a class skill (starts at Average instead of Untrained)
    /// </summary>
    private static bool IsClassSkill(CharacterClass charClass, string skillId)
    {
        // Basic attack is always a class skill
        if (skillId == "basic_attack")
            return true;

        // Check if it's a spell for this class
        if (skillId.StartsWith("cleric_") && charClass == CharacterClass.Cleric)
            return true;
        if (skillId.StartsWith("magician_") && charClass == CharacterClass.Magician)
            return true;
        if (skillId.StartsWith("sage_") && charClass == CharacterClass.Sage)
            return true;

        // 1.3.2: the other casters' spells use the shared id "spell_spell_N" (GetSpellSkillId) and start at
        // Average too. IsSpellcaster is the same list SpellSystem.HasSpells holds, keyed by class.
        if (skillId.StartsWith("spell_spell_") && ClassAbilitySystem.IsSpellcaster(charClass)
            && charClass != CharacterClass.Cleric && charClass != CharacterClass.Magician
            && charClass != CharacterClass.Sage)
            return true;

        // Check class abilities
        var ability = ClassAbilitySystem.GetAbility(skillId);
        if (ability != null && ability.AvailableToClasses.Contains(charClass))
            return true;

        return false;
    }

    /// <summary>
    /// 1.3.2: a saved spell of a class whose "spell_spell_N" spells now start at Average is raised to Average,
    /// with that key's progress cleared. Never lowers, touches no other skill, no points and no gold.
    /// Returns true when a value was raised. Called once when a player is restored from a save.
    /// </summary>
    internal static bool RaiseSavedSpellsToAverage(Character player)
    {
        bool changed = false;
        foreach (var skillId in new List<string>(player.SkillProficiencies.Keys))
        {
            if (!skillId.StartsWith("spell_spell_") || !IsClassSkill(player.Class, skillId))
                continue;
            if (player.SkillProficiencies[skillId] >= ProficiencyLevel.Average)
                continue;
            player.SkillProficiencies[skillId] = ProficiencyLevel.Average;
            player.SkillTrainingProgress.Remove(skillId);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Calculate the gold cost to reset training proficiencies
    /// </summary>
    public static long CalculateRespecGoldCost(Character player)
    {
        return GameConfig.RespecBaseGoldCost + (player.Level * GameConfig.RespecGoldPerLevel);
    }

    /// <summary>
    /// Calculate total training points invested in a skill above its default level.
    /// Class skills default to Average; non-class skills default to Untrained.
    /// </summary>
    public static int CalculateTotalPointsInvested(Character player, string skillId)
    {
        var currentLevel = GetSkillProficiency(player, skillId);
        var currentProgress = GetTrainingProgress(player, skillId);

        // Determine default level (class skills start at Average for free)
        var defaultLevel = IsClassSkill(player.Class, skillId)
            ? ProficiencyLevel.Average
            : ProficiencyLevel.Untrained;

        if (currentLevel <= defaultLevel && currentProgress == 0)
            return 0; // Nothing invested

        int totalCost = 0;

        // Sum cost of each completed tier above default
        for (var tier = defaultLevel; tier < currentLevel; tier++)
        {
            totalCost += GetPointsForNextLevel(tier) * GetTrainingCostPerPoint(tier);
        }

        // Add cost of partial progress at current tier
        if (currentLevel < ProficiencyLevel.Legendary)
        {
            totalCost += currentProgress * GetTrainingCostPerPoint(currentLevel);
        }

        return totalCost;
    }

    /// <summary>
    /// Reset a single skill's proficiency back to its default level.
    /// Returns the number of training points refunded.
    /// </summary>
    public static int ResetSkillProficiency(Character player, string skillId)
    {
        int pointsRefunded = CalculateTotalPointsInvested(player, skillId);
        if (pointsRefunded == 0)
            return 0;

        // Reset to default level
        var defaultLevel = IsClassSkill(player.Class, skillId)
            ? ProficiencyLevel.Average
            : ProficiencyLevel.Untrained;

        player.SkillProficiencies[skillId] = defaultLevel;
        player.SkillTrainingProgress.Remove(skillId);

        return pointsRefunded;
    }

    /// <summary>
    /// Reset ALL skill proficiencies back to defaults.
    /// Returns total training points refunded.
    /// </summary>
    public static int ResetAllProficiencies(Character player)
    {
        int totalRefunded = 0;

        // Iterate over a copy since we're modifying the dictionary
        var skillIds = new List<string>(player.SkillProficiencies.Keys);
        foreach (var skillId in skillIds)
        {
            totalRefunded += ResetSkillProficiency(player, skillId);
        }

        return totalRefunded;
    }

    /// <summary>
    /// Show the reset training submenu
    /// </summary>
    private static async Task ShowResetMenu(Character player, TerminalEmulator terminal)
    {
        long goldCost = CalculateRespecGoldCost(player);

        while (true)
        {
            terminal.ClearScreen();
            UIHelper.WriteSectionHeader(terminal, Loc.Get("training.reset_header"), "bright_yellow");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.reset_lore_1"), "white");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.reset_lore_2"), "bright_cyan");
            terminal.WriteLine(Loc.Get("training.reset_lore_3"), "bright_cyan");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.reset_lore_4"), "white");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.reset_lore_5"), "bright_cyan");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.service_fee", $"{goldCost:N0}"), "yellow");
            terminal.WriteLine(Loc.Get("training.your_gold", $"{player.Gold:N0}"), player.Gold >= goldCost ? "bright_green" : "red");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.reset_single"), "white");
            terminal.WriteLine(Loc.Get("training.reset_all"), "white");
            terminal.WriteLine(Loc.Get("training.cancel"), "yellow");
            terminal.WriteLine("");

            var input = await terminal.GetInput("> ");
            if (string.IsNullOrWhiteSpace(input) || input.Trim().ToUpper() == "X" || input.Trim().ToUpper() == "Q") // v0.64.2: Q backs out everywhere
                return;

            if (input.Trim() == "1")
            {
                await ShowResetSingleSkillMenu(player, terminal, goldCost);
                return;
            }
            else if (input.Trim() == "2")
            {
                await ShowResetAllMenu(player, terminal, goldCost);
                return;
            }
        }
    }

    /// <summary>
    /// Show menu to reset a single skill's proficiency
    /// </summary>
    private static async Task ShowResetSingleSkillMenu(Character player, TerminalEmulator terminal, long goldCost)
    {
        // Find skills that have been trained above default
        var trainedSkills = new List<(string skillId, string skillName, int pointsInvested)>();
        var allSkills = GetTrainableSkills(player);

        foreach (var (skillId, skillName) in allSkills)
        {
            int invested = CalculateTotalPointsInvested(player, skillId);
            if (invested > 0)
            {
                trainedSkills.Add((skillId, skillName, invested));
            }
        }

        if (trainedSkills.Count == 0)
        {
            terminal.WriteLine(Loc.Get("ui.no_trained_skills"), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();
        UIHelper.WriteSectionHeader(terminal, Loc.Get("training.reset_single_header"), "bright_yellow");
        terminal.WriteLine(Loc.Get("training.service_fee", $"{goldCost:N0}"), "yellow");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.reset_col_header"), "cyan");
        UIHelper.WriteDivider(terminal, 61, "cyan");

        int index = 1;
        foreach (var (skillId, skillName, pointsInvested) in trainedSkills)
        {
            var proficiency = GetSkillProficiency(player, skillId);
            string profName = GetProficiencyName(proficiency);
            string profColor = GetProficiencyColor(proficiency);
            terminal.WriteLine(Loc.Get("training.reset_row", $"{index,2}", $"{skillName,-24}", profColor, $"{profName,-13}", pointsInvested));
            index++;
        }

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.reset_skill_prompt"), "yellow");

        var input = await terminal.GetInput("> ");
        if (string.IsNullOrWhiteSpace(input) || input.Trim().ToUpper() == "X" || input.Trim().ToUpper() == "Q") // v0.64.2: Q backs out everywhere
            return;

        if (int.TryParse(input, out int choice) && choice >= 1 && choice <= trainedSkills.Count)
        {
            var (skillId, skillName, pointsInvested) = trainedSkills[choice - 1];

            if (player.Gold < goldCost)
            {
                terminal.WriteLine(Loc.Get("training.need_gold", $"{goldCost:N0}", $"{player.Gold:N0}"), "red");
                await Pacing.Wait(1500);
                return;
            }

            // Confirm
            var defaultLevel = IsClassSkill(player.Class, skillId)
                ? ProficiencyLevel.Average
                : ProficiencyLevel.Untrained;

            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.reset_skill_confirm", skillName, GetProficiencyName(defaultLevel)), "bright_yellow");
            terminal.WriteLine(Loc.Get("training.reset_cost", $"{goldCost:N0}"), "yellow");
            terminal.WriteLine(Loc.Get("training.reset_refund", pointsInvested), "bright_green");
            terminal.WriteLine("");
            if (!await terminal.AskYesNoAsync(Loc.Get("training.confirm_prompt")))
                return;

            // Execute reset with lore flavor
            player.Gold -= goldCost;
            int refunded = ResetSkillProficiency(player, skillId);
            player.TrainingPoints += refunded;

            terminal.ClearScreen();
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_1"), "white");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_2"), "white");
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_3"), "bright_cyan");
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_4"), "white");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_5"), "white");
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_6", skillName.ToLower()), "bright_magenta");
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            // v0.65.5 (T1-3): pass skillName to lore_7 as well. EN keeps the skill name in lore_8
            // ("training in {0} dissolve..."), but Hungarian word order moves it into lore_7
            // ("...A(z) {0} területén..."), so lore_7's hu template references {0}. EN ignores the
            // extra arg; without it the hu line threw FormatException and rendered the raw template.
            terminal.WriteLine(Loc.Get("training.single_reset_lore_7", skillName), "white");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_8", skillName), "white");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_9"), "white");
            terminal.WriteLine(Loc.Get("training.single_reset_lore_10"), "white");
            await Pacing.Wait(2000);
            terminal.WriteLine("");
            UIHelper.WriteSectionHeader(terminal, Loc.Get("training.skill_reset_header"), "bright_yellow");
            terminal.WriteLine(Loc.Get("training.skill_reset_result", skillName, GetProficiencyName(defaultLevel)), "white");
            terminal.WriteLine(Loc.Get("training.gold_spent", $"{goldCost:N0}"), "red");
            terminal.WriteLine(Loc.Get("training.points_refunded", refunded), "bright_green");
            terminal.WriteLine(Loc.Get("training.total_points", player.TrainingPoints), "bright_cyan");

            await SaveSystem.Instance.AutoSave(player);
            await terminal.PressAnyKey();
        }
    }

    /// <summary>
    /// Show menu to reset all skill proficiencies
    /// </summary>
    private static async Task ShowResetAllMenu(Character player, TerminalEmulator terminal, long goldCost)
    {
        // Calculate total refund
        int totalRefund = 0;
        var allSkills = GetTrainableSkills(player);
        foreach (var (skillId, _) in allSkills)
        {
            totalRefund += CalculateTotalPointsInvested(player, skillId);
        }

        // Also check any skills in SkillProficiencies not in the trainable list
        foreach (var skillId in player.SkillProficiencies.Keys)
        {
            if (!allSkills.Any(s => s.skillId == skillId))
            {
                totalRefund += CalculateTotalPointsInvested(player, skillId);
            }
        }

        if (totalRefund == 0)
        {
            terminal.WriteLine(Loc.Get("ui.no_trained_skills"), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        if (player.Gold < goldCost)
        {
            terminal.WriteLine(Loc.Get("training.need_gold", $"{goldCost:N0}", $"{player.Gold:N0}"), "red");
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();
        UIHelper.WriteSectionHeader(terminal, Loc.Get("training.reset_all_header"), "bright_yellow");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.reset_all_desc"), "white");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.reset_cost", $"{goldCost:N0}"), "yellow");
        terminal.WriteLine(Loc.Get("training.reset_refund", totalRefund), "bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("ui.confirm_cannot_undo"), "red");

        if (!await terminal.AskYesNoAsync(Loc.Get("training.confirm_prompt")))
            return;

        // Execute reset with lore flavor
        player.Gold -= goldCost;
        int refunded = ResetAllProficiencies(player);
        player.TrainingPoints += refunded;

        terminal.ClearScreen();
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_1"), "white");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_2"), "white");
        await Pacing.Wait(1500);
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_3"), "bright_cyan");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_4"), "bright_cyan");
        await Pacing.Wait(2000);
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_5"), "white");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_6"), "white");
        await Pacing.Wait(1500);
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_7"), "bright_magenta");
        await Pacing.Wait(1500);
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_8"), "white");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_9"), "white");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_10"), "white");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_11"), "white");
        await Pacing.Wait(2000);
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_12"), "white");
        terminal.WriteLine(Loc.Get("training.all_reset_lore_13"), "bright_cyan");
        await Pacing.Wait(1500);
        terminal.WriteLine("");
        UIHelper.WriteSectionHeader(terminal, Loc.Get("training.reset_all_header"), "bright_yellow");
        terminal.WriteLine(Loc.Get("training.reset_all_result"), "white");
        terminal.WriteLine(Loc.Get("training.gold_spent", $"{goldCost:N0}"), "red");
        terminal.WriteLine(Loc.Get("training.points_refunded", refunded), "bright_green");
        terminal.WriteLine(Loc.Get("training.total_points", player.TrainingPoints), "bright_cyan");

        await SaveSystem.Instance.AutoSave(player);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Display training menu at Level Master
    /// </summary>
    public static async Task ShowTrainingMenu(Character player, TerminalEmulator terminal)
    {
        while (true)
        {
            terminal.ClearScreen();
            UIHelper.WriteSectionHeader(terminal, Loc.Get("training.center_header"), "bright_yellow");
            terminal.WriteLine(Loc.Get("training.available_points", player.TrainingPoints), "bright_cyan");
            terminal.WriteLine("");

            // Get all trainable skills for this class
            var trainableSkills = GetTrainableSkills(player);

            terminal.WriteLine(Loc.Get("training.col_header"), "cyan");
            UIHelper.WriteDivider(terminal, 61, "cyan");

            int index = 1;
            foreach (var (skillId, skillName) in trainableSkills)
            {
                var proficiency = GetSkillProficiency(player, skillId);
                var progress = GetTrainingProgress(player, skillId);
                var needed = GetPointsForNextLevel(proficiency);
                var costPerPoint = GetTrainingCostPerPoint(proficiency);
                string progressStr = proficiency >= ProficiencyLevel.Legendary
                    ? Loc.Get("training.max")
                    : $"{progress}/{needed}";
                string costStr = proficiency >= ProficiencyLevel.Legendary
                    ? "-"
                    : costPerPoint.ToString();

                string profName = GetProficiencyName(proficiency);
                string profColor = GetProficiencyColor(proficiency);

                terminal.WriteLine($" {index,2}  {skillName,-24} [{profColor}]{profName,-12}[/] {progressStr,-9} {costStr}");
                index++;
            }

            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("training.menu_prompt"), "yellow");

            var input = await terminal.GetInput("> ");
            if (string.IsNullOrWhiteSpace(input) || input.Trim().ToUpper() == "X" || input.Trim().ToUpper() == "Q") // v0.64.2: Q backs out everywhere
                break;

            if (input.Trim().ToUpper() == "R")
            {
                await ShowResetMenu(player, terminal);
                continue;
            }

            if (int.TryParse(input, out int choice) && choice >= 1 && choice <= trainableSkills.Count)
            {
                var (skillId, skillName) = trainableSkills[choice - 1];
                await TrainSkill(player, skillId, skillName, terminal);
            }
        }
    }

    /// <summary>
    /// Train a specific skill
    /// </summary>
    private static async Task TrainSkill(Character player, string skillId, string skillName, TerminalEmulator terminal)
    {
        var proficiency = GetSkillProficiency(player, skillId);

        if (proficiency >= ProficiencyLevel.Legendary)
        {
            terminal.WriteLine(Loc.Get("training.already_legendary", skillName), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        // Calculate costs
        var costPerPoint = GetTrainingCostPerPoint(proficiency);

        if (player.TrainingPoints < costPerPoint)
        {
            terminal.WriteLine(Loc.Get("training.need_points", costPerPoint), "red");
            terminal.WriteLine(Loc.Get("training.only_have_points", player.TrainingPoints), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        // Calculate progress needed to reach next level
        var currentProgress = GetTrainingProgress(player, skillId);
        var progressNeeded = GetPointsForNextLevel(proficiency);
        var progressToNextLevel = progressNeeded - currentProgress;
        var totalCostToNextLevel = progressToNextLevel * costPerPoint;

        // Determine how many progress points the player can afford
        int maxProgressAffordable = player.TrainingPoints / costPerPoint;

        // Show options
        int progressToAdd = 1;
        int trainingPointsToSpend = costPerPoint;

        var nextLevel = (ProficiencyLevel)((int)proficiency + 1);
        string nextLevelName = GetProficiencyName(nextLevel);
        string nextLevelColor = GetProficiencyColor(nextLevel);

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("training.training_skill", skillName, GetProficiencyName(proficiency)), "cyan");
        terminal.WriteLine($"{Loc.Get("training.progress_toward", currentProgress, progressNeeded, $"[{nextLevelColor}]{nextLevelName}[/]")}", "white");
        terminal.WriteLine(Loc.Get("training.cost_per_point", costPerPoint), "gray");

        // Training includes learned spells even when they cannot be cast right now.
        bool guaranteed = SpellSystem.GetAllSpellsForClass(player.Class).Any(spell =>
            skillId == GetSpellSkillId(player.Class, spell.Level) && SpellSystem.IgnoresFailureRoll(spell));
        if (guaranteed)
        {
            terminal.WriteLine(Loc.Get("training.heal_tier_now", GetProficiencyName(proficiency),
                $"{GetEffectMultiplier(proficiency):0.00}"), "gray");
            terminal.WriteLine(Loc.Get("training.heal_tier_next", nextLevelName,
                $"{GetEffectMultiplier(nextLevel):0.00}"), "bright_green");
            terminal.WriteLine(Loc.Get("training.heal_no_fizzle"), "gray");
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("training.tier_effect_now", GetProficiencyName(proficiency), $"{GetEffectMultiplier(proficiency):0.00}", GetRollModifier(proficiency).ToString("+0;-0;0"), GetFailureChance(proficiency))}");
            if ((int)nextLevel <= (int)ProficiencyLevel.Legendary)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("training.tier_effect_next", nextLevelName, $"{GetEffectMultiplier(nextLevel):0.00}", GetRollModifier(nextLevel).ToString("+0;-0;0"), GetFailureChance(nextLevel))}");
            }
        }
        terminal.SetColor("white");
        terminal.WriteLine("");

        // Always show option to train 1 point
        terminal.WriteLine(Loc.Get("training.spend_points", costPerPoint), "white");

        bool canAffordNextLevel = player.TrainingPoints >= totalCostToNextLevel;

        if (progressToNextLevel > 1)
        {
            if (canAffordNextLevel)
            {
                // Player can afford to reach next level
                terminal.WriteLine(Loc.Get("training.spend_to_reach", totalCostToNextLevel, nextLevelName, progressToNextLevel), "bright_green");
            }
            else if (maxProgressAffordable > 1)
            {
                // Player can afford multiple progress but not full level
                int maxCost = maxProgressAffordable * costPerPoint;
                terminal.WriteLine(Loc.Get("training.spend_partial", maxCost, maxProgressAffordable, totalCostToNextLevel, nextLevelName), "yellow");
            }
        }

        terminal.WriteLine(Loc.Get("training.cancel"), "yellow");
        terminal.WriteLine("");

        var choice = await terminal.GetInput("> ");
        if (string.IsNullOrWhiteSpace(choice) || choice.Trim().ToUpper() == "X" || choice.Trim().ToUpper() == "Q") // v0.64.2: Q backs out everywhere
        {
            return;
        }

        if (choice.Trim().ToUpper() == "M" && (canAffordNextLevel || maxProgressAffordable > 1))
        {
            if (canAffordNextLevel)
            {
                progressToAdd = progressToNextLevel;
                trainingPointsToSpend = totalCostToNextLevel;
            }
            else
            {
                progressToAdd = maxProgressAffordable;
                trainingPointsToSpend = maxProgressAffordable * costPerPoint;
            }
        }
        else if (choice.Trim() != "1")
        {
            return;
        }

        // Spend training points
        player.TrainingPoints -= trainingPointsToSpend;

        bool leveledUp = AddTrainingProgress(player, skillId, progressToAdd);

        if (leveledUp)
        {
            var newLevel = GetSkillProficiency(player, skillId);
            string color = GetProficiencyColor(newLevel);
            terminal.WriteLine("");
            UIHelper.WriteSectionHeader(terminal, Loc.Get("training.skill_improved"), "bright_yellow");
            terminal.WriteLine($"{Loc.Get("training.now_level", skillName, $"[{color}]{GetProficiencyName(newLevel)}[/]")}", "bright_green");

            // Show new bonuses
            terminal.WriteLine(Loc.Get("training.roll_modifier", $"{GetRollModifier(newLevel):+#;-#;+0}"), "cyan");
            terminal.WriteLine(Loc.Get("training.effect_power", $"{GetEffectMultiplier(newLevel) * 100:F0}"), "cyan");
            terminal.WriteLine(Loc.Get("training.spent_points", trainingPointsToSpend), "gray");
        }
        else
        {
            var progress = GetTrainingProgress(player, skillId);
            var needed = GetPointsForNextLevel(proficiency);
            terminal.WriteLine(Loc.Get("training.progress_update", skillName, progress, needed, trainingPointsToSpend), "green");
        }

        // v1.1.15: a training session eases the mind, once a day (shared Learning day)
        int mentalBeforeTraining = player.Mental;
        MentalUi.ReportGain(terminal, player, mentalBeforeTraining, MentalSystem.ApplyLearning(player));

        // Auto-save after training
        await SaveSystem.Instance.AutoSave(player);

        await Pacing.Wait(1500);
    }

    internal static bool CanTrainAnySkill(Character player)
    {
        if (player.TrainingPoints <= 0) return false;
        foreach (var (id, _) in GetTrainableSkills(player))
        {
            var proficiency = GetSkillProficiency(player, id);
            if (proficiency < ProficiencyLevel.Legendary && player.TrainingPoints >= GetTrainingCostPerPoint(proficiency))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Get all trainable skills for a character
    /// </summary>
    public static List<(string skillId, string skillName)> GetTrainableSkills(Character character)
    {
        var skills = new List<(string, string)>();

        // Basic attack
        skills.Add(("basic_attack", Loc.Get("training.basic_attack")));

        // Class abilities
        var classAbilities = ClassAbilitySystem.GetClassAbilities(character.Class);
        foreach (var ability in classAbilities)
        {
            if (character.Level >= ability.LevelRequired)
            {
                skills.Add((ability.Id, ability.DisplayName));
            }
        }

        // Spells for magic classes — show every spell the player has LEARNED, not
        // just ones they can currently cast. Player report (Lv.18 Wavecaller): "I do
        // not see Symphony of the Depths on the list of skills to train." If the
        // player already learned a spell that's now level-gated above their current
        // level (rare edge case from the v0.57.17 spell-threshold consolidation, or
        // from a prior bug), they should still be able to train its proficiency.
        // The level requirement matters at *cast time* (CanCastSpell enforces it),
        // not at proficiency-training time.
        if (ClassAbilitySystem.IsSpellcaster(character.Class))
        {
            var classSpells = SpellSystem.GetAllSpellsForClass(character.Class);
            foreach (var spell in classSpells)
            {
                int idx = spell.Level - 1;
                bool learned = character.Spell != null
                    && idx >= 0 && idx < character.Spell.Count
                    && character.Spell[idx].Count > 0
                    && character.Spell[idx][0];
                if (!learned) continue;

                string skillId = GetSpellSkillId(character.Class, spell.Level);
                skills.Add((skillId, spell.DisplayName));
            }
        }

        return skills;
    }
}

/// <summary>1.2.8: a player's to-hit roll: the natural roll, the natural roll it needed after the clamp, and
/// whether it hit.</summary>
public readonly record struct PlayerHitRoll(int Natural, int Needed, bool Hit)
{
    public bool IsNatural1 => Natural == 1;
    public bool IsNatural20 => Natural == 20;
}

/// <summary>
/// Result of a D20 roll
/// </summary>
public class RollResult
{
    public int NaturalRoll { get; set; }      // The actual die roll (1-20)
    public int Modifier { get; set; }          // Total modifier applied
    public int Total { get; set; }             // NaturalRoll + Modifier
    public int TargetDC { get; set; }          // What we needed to hit
    public bool Success { get; set; }          // Did we meet/exceed DC?
    public bool IsCriticalSuccess { get; set; } // Natural 20
    public bool IsCriticalFailure { get; set; } // Natural 1 or skill fumble
    public string FailureReason { get; set; } = "";

    /// <summary>
    /// Get damage multiplier based on roll quality
    /// </summary>
    public float GetDamageMultiplier()
    {
        if (IsCriticalSuccess) return 2.0f;  // Crit = double damage
        if (IsCriticalFailure) return 0.0f;  // Fumble = no damage
        if (!Success) return 0.0f;           // Miss = no damage

        // Bonus damage for exceeding DC significantly
        int excess = Total - TargetDC;
        if (excess >= 10) return 1.5f;       // Great hit
        if (excess >= 5) return 1.25f;       // Good hit

        return 1.0f; // Normal hit
    }

    /// <summary>
    /// Get a descriptive message for the roll
    /// </summary>
    public string GetRollDescription()
    {
        if (IsCriticalSuccess) return Loc.Get("training.roll_critical_hit");
        if (IsCriticalFailure) return !string.IsNullOrEmpty(FailureReason) ? FailureReason : Loc.Get("training.roll_critical_miss");
        if (!Success) return Loc.Get("training.roll_miss");

        int excess = Total - TargetDC;
        if (excess >= 10) return Loc.Get("training.roll_devastating");
        if (excess >= 5) return Loc.Get("training.roll_solid_hit");
        return Loc.Get("training.roll_hit");
    }
}
