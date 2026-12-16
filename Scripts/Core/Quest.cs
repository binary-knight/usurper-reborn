using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Quest Record - Pascal-compatible quest structure based on QuestRec
/// </summary>
public partial class Quest
{
    // Primary Quest Data (Pascal QuestRec fields)
    public string Id { get; set; } = "";
    public string Initiator { get; set; } = "";
    public DateTime Date { get; set; }
    public QuestType QuestType { get; set; }
    public QuestTarget QuestTarget { get; set; }
    public byte Difficulty { get; set; }
    public bool Deleted { get; set; } = false;
    public bool IsAbandoned { get; set; } = false;
    public string Comment { get; set; } = "";
    
    // Quest Occupancy
    public string Occupier { get; set; } = "";
    public CharacterRace OccupierRace { get; set; }
    public byte OccupierSex { get; set; }
    public int OccupiedDays { get; set; } = 0;
    public int DaysToComplete { get; set; }
    
    // Quest Requirements
    public int MinLevel { get; set; } = 1;
    public int MaxLevel { get; set; } = 9999;
    
    // Quest Rewards
    public byte Reward { get; set; } = 0;
    public QuestRewardType RewardType { get; set; }
    public long BountyGold { get; set; } = 0;  // Direct gold bounty (for king bounties — bypasses byte Reward limit)

    // Quest Penalties (for failure)
    public byte Penalty { get; set; } = 0;
    public QuestRewardType PenaltyType { get; set; } = QuestRewardType.Nothing;

    // Quest Offering (for targeted quests)
    public string OfferedTo { get; set; } = "";
    public bool Forced { get; set; } = false;

    // Display title used in mails / UI (not part of original Pascal structure but referenced by systems)
    public string Title { get; set; } = "(unnamed quest)";

    // v0.61.3: localization-aware fields. When a key is non-empty, the
    // display layer renders Loc.Get(...) in the viewer's session language
    // instead of returning the static string. Pre-fix, every quest's text
    // got rendered to English at world-bootstrap (when no player session was
    // active) and then never re-translated for non-English players.
    public string TitleKey { get; set; } = "";
    public List<string> TitleArgs { get; set; } = new();
    public string CommentKey { get; set; } = "";
    /// <summary>v1.1.11: a Crown bounty posted on a player (PostBountyOnPlayer), not on an NPC.</summary>
    public bool IsPlayerBounty { get; set; }
    public List<string> CommentArgs { get; set; } = new();
    public string InitiatorKey { get; set; } = "";

    // v0.62.x "Light and Dark" Phase 4 (Mercenary/Sellsword board): three additive fields that
    // let the existing Quest type express a faction-issued freelance contract. Composes with the
    // existing Quest pipeline (objectives / save / display / claim / turn-in) instead of
    // introducing a parallel type. `IsMercContract` is the filter discriminator; `IssuingFaction`
    // routes the standing cascade on completion; `MercContractTier` controls payout scaling +
    // visibility (a Recruit-tier player only sees tier-1 contracts; higher ranks unlock higher tiers).
    public bool IsMercContract { get; set; } = false;
    public UsurperRemake.Systems.Faction? IssuingFaction { get; set; } = null;
    public int MercContractTier { get; set; } = 1;

    /// <summary>
    /// Resolves any arg with the `loc:` prefix to its localized form at display
    /// time. The release notes for v0.61.2 quest localization called out a
    /// known limitation: when a creator did `Loc.Get(innerKey)` and stuffed the
    /// resolved English into TitleArgs, non-English viewers got the wrapper
    /// translated but the embedded sub-string stayed in bootstrap language.
    /// The `loc:` prefix is the fix: an arg of "loc:quest.foo.bandit_leader"
    /// resolves to the bandit-leader name in the VIEWER's language at render
    /// time. Plain string args (NPC names, numbers) pass through unchanged.
    /// </summary>
    private static object[] ResolveLocArgs(List<string> args)
    {
        if (args == null || args.Count == 0) return System.Array.Empty<object>();
        var result = new object[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i] ?? "";
            if (a.StartsWith("loc:", StringComparison.Ordinal))
            {
                result[i] = Loc.Get(a.Substring(4));
            }
            else
            {
                result[i] = a;
            }
        }
        return result;
    }

    /// <summary>
    /// v0.61.3: returns the title in the current viewer's language by rendering
    /// TitleKey at display time. Falls back to Title for legacy quests.
    /// </summary>
    public string GetDisplayTitle()
    {
        // The objective is the source of the floor number in every viewer's language.
        if (QuestTarget == QuestTarget.ClearFloor && QuestSystem.IsRoyalCommission(this) &&
            Objectives.FirstOrDefault(o => o.ObjectiveType == QuestObjectiveType.ClearDungeonFloor) is { } clear &&
            int.TryParse(clear.TargetId, out int floor))
            return Loc.Get(QuestSystem.RoyalCommissionTitleKey, Loc.Get("quest.title.clear_floor", floor));

        if (!string.IsNullOrEmpty(TitleKey))
        {
            return TitleArgs.Count > 0
                ? Loc.Get(TitleKey, QuestSystem.ShowMonsterArgs(ResolveLocArgs(TitleArgs), Objectives.FirstOrDefault(o => o.ObjectiveType == QuestObjectiveType.KillBoss)))   // v1.2.5
                : Loc.Get(TitleKey);
        }
        return Title;
    }

    /// <summary>v0.61.3: viewer-language Comment.</summary>
    public string GetDisplayComment()
    {
        if (!string.IsNullOrEmpty(CommentKey))
        {
            // A shared board entry keeps its generic key, including across saves.
            if (CommentKey == "quest.dungeon_quest_comment" && Initiator == QuestSystem.BountyBoardInitiator
                && QuestTarget == QuestTarget.ClearFloor && RewardType == QuestRewardType.Darkness)
                return Loc.Get("quest.dark_clear_floor", ResolveLocArgs(CommentArgs));

            return CommentArgs.Count > 0
                ? Loc.Get(CommentKey, ResolveLocArgs(CommentArgs))
                : Loc.Get(CommentKey);
        }
        return Comment;
    }

    /// <summary>v0.61.3: viewer-language Initiator (e.g. "Royal Council").</summary>
    public string GetDisplayInitiator()
    {
        if (!string.IsNullOrEmpty(InitiatorKey))
            return Loc.Get(InitiatorKey);
        // v1.2.5: the bounty board's stored English initiator (compared in QuestSystem) shown in the player's language
        if (Initiator == QuestSystem.BountyBoardInitiator)
            return Loc.Get("quest.initiator.bounty_board");
        return Initiator;
    }

    // Target NPC name for bounty/assassination quests
    public string TargetNPCName { get; set; } = "";

    // Objective Tracking (for modern quest progress)
    public List<QuestObjective> Objectives { get; set; } = new();
    
    // Quest Monsters
    public List<QuestMonster> Monsters { get; set; } = new();
    
    // Status Properties
    public bool IsActive => !Deleted && !string.IsNullOrEmpty(Occupier);
    public bool IsAvailable => !Deleted && string.IsNullOrEmpty(Occupier);
    public int DaysRemaining => Math.Max(0, DaysToComplete - OccupiedDays);
    
    public Quest()
    {
        Id = $"Q{Guid.NewGuid():N}";
        Date = DateTime.Now;
        DaysToComplete = 7; // Default 7 days
        Monsters = new List<QuestMonster>();
    }
    
    /// <summary>
    /// Get quest difficulty description
    /// </summary>
    public string GetDifficultyString()
    {
        return Difficulty switch
        {
            1 => Loc.Get("quest.difficulty.easy"),
            2 => Loc.Get("quest.difficulty.medium"),
            3 => Loc.Get("quest.difficulty.hard"),
            4 => Loc.Get("quest.difficulty.extreme"),
            _ => Loc.Get("quest.difficulty.unknown")
        };
    }
    
    /// <summary>
    /// Get quest target description
    /// </summary>
    public string GetTargetDescription()
    {
        return QuestTarget switch
        {
            QuestTarget.Monster => Loc.Get("quest.target.monster"),
            QuestTarget.Assassin => Loc.Get("quest.target.assassin"),
            QuestTarget.Seduce => Loc.Get("quest.target.seduce"),
            QuestTarget.ClaimTown => Loc.Get("quest.target.claim_town"),
            QuestTarget.GangWar => Loc.Get("quest.target.gang_war"),
            QuestTarget.ClearBoss => Loc.Get("quest.target.clear_boss"),
            QuestTarget.ReachFloor => Loc.Get("quest.target.reach_floor"),
            QuestTarget.ClearFloor => Loc.Get("quest.target.clear_floor"),
            QuestTarget.SurviveDungeon => Loc.Get("quest.target.survive_dungeon"),
            QuestTarget.DefeatNPC => Loc.Get("quest.target.defeat_npc"),
            QuestTarget.BuyWeapon => Loc.Get("quest.target.buy_weapon"),
            QuestTarget.BuyArmor => Loc.Get("quest.target.buy_armor"),
            QuestTarget.BuyAccessory => Loc.Get("quest.target.buy_accessory"),
            QuestTarget.BuyShield => Loc.Get("quest.target.buy_shield"),
            _ => Loc.Get("quest.target.unknown")
        };
    }
    
    /// <summary>
    /// Calculate reward amount based on player level
    /// </summary>
    public long CalculateReward(int playerLevel)
    {
        if (Reward == 0) return 0;

        // 1.3.2: a Crown monster bounty stores its tier doubled (2, 4 or 6, QuestSystem.CreateGenericBounty), which
        // the tiers below do not know. It pays twice the gold and XP of its base tier.
        if (IsCrownMonsterBounty)
        {
            long basePay = PayForTier(CrownBaseTier, playerLevel);
            return RewardType is QuestRewardType.Money or QuestRewardType.Experience ? basePay * 2 : basePay;
        }
        return PayForTier(Reward, playerLevel);
    }

    /// <summary>1.3.2: a Crown bounty to slay monsters (not one on an NPC or a player, which pay their own way).</summary>
    private bool IsCrownMonsterBounty => Initiator == QuestSystem.CrownInitiator && QuestTarget == QuestTarget.Monster && !IsMercContract;

    /// <summary>1.3.2: the base tier of a Crown monster bounty, its stored doubled tier halved back (1 to 3).</summary>
    private int CrownBaseTier => Math.Clamp((Reward + 1) / 2, 1, 3);

    private long PayForTier(int tier, int playerLevel)
    {
        return RewardType switch
        {
            QuestRewardType.Experience => tier switch
            {
                1 => playerLevel * 100,   // Low exp
                2 => playerLevel * 500,   // Medium exp
                3 => playerLevel * 1000,  // High exp
                _ => 0
            },
            QuestRewardType.Money => tier switch
            {
                1 => playerLevel * 150,   // Low gold (~5-10 monster kills)
                2 => playerLevel * 500,   // Medium gold (~15-25 monster kills)
                3 => playerLevel * 1000,  // High gold (~30-50 monster kills)
                _ => 0
            },
            QuestRewardType.Potions => tier switch
            {
                1 => 50,   // Low potions
                2 => 100,  // Medium potions
                3 => 200,  // High potions
                _ => 0
            },
            QuestRewardType.Darkness or QuestRewardType.Chivalry => tier switch
            {
                1 => 25,   // Low points
                2 => 75,   // Medium points
                3 => 110,  // High points
                _ => 0
            },
            _ => 0
        };
    }
    
    /// <summary>
    /// Get full quest display information (Pascal quest display)
    /// </summary>
    public string GetDisplayInfo()
    {
        var status = IsActive ? Loc.Get("quest.status.claimed_by", Occupier) : Loc.Get("quest.status.available");
        var timeInfo = IsActive ? Loc.Get("quest.status.days_left", DaysRemaining) : Loc.Get("quest.status.days_to_complete", DaysToComplete);

        return $"{GetTargetDescription()} | {GetDifficultyString()} | {GetRewardDescription()} | {status} | {timeInfo}";
    }

    /// <summary>
    /// Check if a player can claim this quest (Pascal: Quest claim validation)
    /// </summary>
    public QuestClaimResult CanPlayerClaim(Character player)
    {
        // Quest already deleted
        if (Deleted) return QuestClaimResult.QuestDeleted;

        // Quest already claimed by someone
        if (!string.IsNullOrEmpty(Occupier)) return QuestClaimResult.AlreadyClaimed;

        // Royals cannot take quests (they create them)
        if (player.King) return QuestClaimResult.RoyalsNotAllowed;

        // Cannot take your own quest
        if (Initiator == player.Name2) return QuestClaimResult.OwnQuest;

        // Level requirements
        if (player.Level < MinLevel) return QuestClaimResult.LevelTooLow;
        if (player.Level > MaxLevel) return QuestClaimResult.LevelTooHigh;

        // Daily limit check
        if (player.RoyQuestsToday >= GameConfig.MaxQuestsPerDay) return QuestClaimResult.DailyLimitReached;

        // If quest is offered to specific player, only they can claim (unless forced)
        if (!string.IsNullOrEmpty(OfferedTo) && OfferedTo != player.Name2 && !Forced)
        {
            return QuestClaimResult.AlreadyClaimed; // Reuse this result for "not offered to you"
        }

        return QuestClaimResult.CanClaim;
    }

    /// <summary>
    /// Get objective completion progress as percentage
    /// </summary>
    public float GetObjectiveProgress()
    {
        if (Objectives == null || Objectives.Count == 0) return 0f;

        int completed = Objectives.Count(o => o.IsComplete);
        return (float)completed / Objectives.Count;
    }

    /// <summary>
    /// Check if all required (non-optional) objectives are complete
    /// Optional objectives don't block quest completion
    /// </summary>
    public bool AreAllObjectivesComplete()
    {
        if (Objectives == null || Objectives.Count == 0) return true;
        // All required (non-optional) objectives must be complete
        // Optional objectives are tracked but don't block completion
        return Objectives.Where(o => !o.IsOptional).All(o => o.IsComplete);
    }

    /// <summary>
    /// Check if ALL objectives (including optional) are complete
    /// </summary>
    public bool AreAllObjectivesIncludingOptionalComplete()
    {
        if (Objectives == null || Objectives.Count == 0) return true;
        return Objectives.All(o => o.IsComplete);
    }

    /// <summary>
    /// Update progress on a specific objective type
    /// </summary>
    public void UpdateObjectiveProgress(QuestObjectiveType type, int amount = 1, string targetId = "")
    {
        foreach (var objective in Objectives.Where(o => o.ObjectiveType == type && !o.IsComplete))
        {
            // If both caller and objective specify targetIds, they must match.
            // Empty objective TargetId means "match any target of this type".
            if (!string.IsNullOrEmpty(targetId) && !string.IsNullOrEmpty(objective.TargetId)
                && !objective.TargetId.Equals(targetId, StringComparison.OrdinalIgnoreCase)) continue;

            objective.CurrentProgress += amount;
            if (objective.CurrentProgress >= objective.RequiredProgress)
            {
                objective.CurrentProgress = objective.RequiredProgress;
            }
        }
    }

    /// <summary>
    /// Update progress for one event that answers to two target ids (a monster's name and its base tier).
    /// An objective is ticked once when it names either id or names no target, and never twice.
    /// An empty altTargetId is ignored; an empty targetId matches every objective of the type.
    /// </summary>
    public void UpdateObjectiveProgress(QuestObjectiveType type, int amount, string targetId, string altTargetId)
    {
        foreach (var objective in Objectives.Where(o => o.ObjectiveType == type && !o.IsComplete))
        {
            bool matchesAny = string.IsNullOrEmpty(objective.TargetId) || string.IsNullOrEmpty(targetId);
            bool matchesId = string.Equals(objective.TargetId, targetId, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(altTargetId) && string.Equals(objective.TargetId, altTargetId, StringComparison.OrdinalIgnoreCase));
            if (!matchesAny && !matchesId) continue;

            objective.CurrentProgress += amount;
            if (objective.CurrentProgress >= objective.RequiredProgress)
            {
                objective.CurrentProgress = objective.RequiredProgress;
            }
        }
    }

    /// <summary>
    /// Update progress only for objectives that name this target. An objective with no target is not
    /// ticked, and an empty targetId ticks nothing.
    /// </summary>
    public void UpdateTargetedObjectiveProgress(QuestObjectiveType type, int amount, string targetId)
    {
        if (string.IsNullOrEmpty(targetId)) return;
        foreach (var objective in Objectives.Where(o => o.ObjectiveType == type && !o.IsComplete))
        {
            if (!string.Equals(objective.TargetId, targetId, StringComparison.OrdinalIgnoreCase)) continue;

            objective.CurrentProgress += amount;
            if (objective.CurrentProgress >= objective.RequiredProgress)
            {
                objective.CurrentProgress = objective.RequiredProgress;
            }
        }
    }

    /// <summary>
    /// Human-readable reward description string – e.g. "High Gold", "Medium Experience".
    /// </summary>
    public string GetRewardDescription()
    {
        // 1.3.10: a quest with a named target (a bounty on an NPC or a player) pays a set sum of gold when the target
        // is beaten; the tier text read it as "Unknown Gold", and a player bounty (no tier stored) as "No reward"
        if (!string.IsNullOrEmpty(TargetNPCName) && !IsMercContract)
            return Loc.Get("quest.reward.gold_sum", QuestSystem.DefeatPayout(this).ToString("N0"));

        if (Reward == 0 || RewardType == QuestRewardType.Nothing)
            return Loc.Get("quest.reward.none");

        string level = (IsCrownMonsterBounty ? CrownBaseTier : Reward) switch
        {
            1 => Loc.Get("quest.reward.low"),
            2 => Loc.Get("quest.reward.medium"),
            3 => Loc.Get("quest.reward.high"),
            _ => Loc.Get("quest.reward.unknown")
        };

        string rewardTypeName = RewardType switch
        {
            QuestRewardType.Experience => Loc.Get("quest.reward_type.experience"),
            QuestRewardType.Money => Loc.Get("quest.reward_type.money"),
            QuestRewardType.Potions => Loc.Get("quest.reward_type.potions"),
            QuestRewardType.Darkness => Loc.Get("quest.reward_type.darkness"),
            QuestRewardType.Chivalry => Loc.Get("quest.reward_type.chivalry"),
            _ => Loc.Get("quest.reward_type.unknown")
        };
        return $"{level} {rewardTypeName}";
    }
}

/// <summary>
/// Quest Monster data
/// </summary>
public class QuestMonster
{
    public int MonsterType { get; set; }
    public int Count { get; set; }
    public string MonsterName { get; set; } = "";
    
    public QuestMonster(int type, int count, string name = "")
    {
        MonsterType = type;
        Count = count;
        MonsterName = name;
    }
}

/// <summary>
/// Quest Types - Pascal QuestTypes enumeration
/// </summary>
public enum QuestType
{
    SingleQuest = 0,
    TeamQuest = 1
}

/// <summary>
/// Quest Targets - Pascal QuestTargets enumeration with dungeon extensions
/// </summary>
public enum QuestTarget
{
    // Original Pascal quest types
    Monster = 0,
    Assassin = 1,
    Seduce = 2,
    ClaimTown = 3,
    GangWar = 4,

    // Dungeon-specific quest types
    ClearBoss = 10,             // Kill a specific dungeon boss
    FindArtifact = 11,          // Find and retrieve an artifact from dungeon
    ReachFloor = 12,            // Reach a specific floor in the dungeon
    ClearFloor = 13,            // Clear all monsters on a dungeon floor
    RescueNPC = 14,             // Rescue an NPC trapped in the dungeon
    SurviveDungeon = 15,        // Survive X floors without returning to town

    // NPC-related quest types
    DefeatNPC = 20,             // Defeat a specific NPC (bounty system)

    // Equipment purchase quests
    BuyWeapon = 30,             // Purchase a specific weapon from shops
    BuyArmor = 31,              // Purchase a specific armor piece from shops
    BuyAccessory = 32,          // Purchase a specific accessory (ring, amulet) from shops
    BuyShield = 33              // Purchase a specific shield from shops
}

/// <summary>
/// Quest Reward Types - Pascal QRewardTypes enumeration
/// </summary>
public enum QuestRewardType
{
    Nothing = 0,
    Experience = 1,
    Money = 2,
    Potions = 3,
    Darkness = 4,
    Chivalry = 5
}

/// <summary>
/// Quest Claim Results - Validation results for quest claiming
/// </summary>
public enum QuestClaimResult
{
    CanClaim = 0,                                                // Player can claim quest
    QuestDeleted = 1,                                            // Quest no longer exists
    AlreadyClaimed = 2,                                          // Quest already claimed
    RoyalsNotAllowed = 3,                                        // Royals cannot take quests
    OwnQuest = 4,                                                // Cannot take own quest
    LevelTooLow = 5,                                             // Player level too low
    LevelTooHigh = 6,                                            // Player level too high
    DailyLimitReached = 7                                        // Daily quest limit reached
}

/// <summary>
/// Quest Objective Types - What kind of progress is being tracked
/// </summary>
public enum QuestObjectiveType
{
    // Combat objectives
    KillMonsters = 0,           // Kill X monsters of any type
    KillSpecificMonster = 1,    // Kill X of a specific monster type
    KillBoss = 2,               // Kill a specific boss monster

    // Dungeon objectives
    ReachDungeonFloor = 10,     // Reach floor X in a dungeon
    ClearDungeonFloor = 11,     // Clear all monsters on floor X
    FindArtifact = 12,          // Find a specific artifact in dungeon
    ExploreRooms = 13,          // Explore X rooms in dungeon

    // Collection objectives
    CollectGold = 20,           // Collect X gold
    CollectItems = 21,          // Collect X items
    CollectPotions = 22,        // Collect X potions

    // Social objectives
    TalkToNPC = 30,             // Talk to a specific NPC
    DeliverItem = 31,           // Deliver item to NPC
    Assassinate = 32,           // Assassinate target player
    Seduce = 33,                // Seduce target player
    DefeatNPC = 34,             // Defeat a specific NPC (bounty)

    // Exploration objectives
    VisitLocation = 40,         // Visit a specific location
    SurviveDays = 41,           // Survive X days with quest active

    // Equipment purchase objectives
    PurchaseEquipment = 50      // Purchase a specific piece of equipment
}

/// <summary>
/// Quest Objective - Trackable progress for quest completion
/// </summary>
public class QuestObjective
{
    public string Id { get; set; } = "";
    public string Description { get; set; } = "";       // Legacy field; English snapshot for backward compat.
    public QuestObjectiveType ObjectiveType { get; set; }
    public string TargetId { get; set; } = "";          // Monster type, NPC name, location, etc.
    public string TargetName { get; set; } = "";        // Display name for target
    public int RequiredProgress { get; set; } = 1;      // How many needed
    public int CurrentProgress { get; set; } = 0;       // Current count
    public bool IsOptional { get; set; } = false;       // Optional bonus objectives
    public int BonusReward { get; set; } = 0;           // Extra reward for optional objectives
    /// <summary>1.3.10: the dungeon floor where this kill objective's named target waits (QuestSystem.PlaceTargets),
    /// set when the quest is taken; 0 for none.</summary>
    public int TargetFloor { get; set; } = 0;

    // v0.61.3: localization-aware fields. When DescriptionKey is non-empty, the
    // display layer renders Loc.Get(DescriptionKey, DescriptionArgs) using the
    // current player session's language, instead of the static Description
    // string (which was rendered ONCE at creation time and locked to whatever
    // language the creator's session was in). Pre-fix every quest's text was
    // locked in English at world-bootstrap because no session was active.
    public string DescriptionKey { get; set; } = "";
    public List<string> DescriptionArgs { get; set; } = new();

    public bool IsComplete => CurrentProgress >= RequiredProgress;
    public float ProgressPercent => RequiredProgress > 0 ? (float)CurrentProgress / RequiredProgress : 0f;

    public QuestObjective()
    {
        Id = $"OBJ{Guid.NewGuid():N}";
    }

    public QuestObjective(QuestObjectiveType type, string description, int required, string targetId = "", string targetName = "")
    {
        Id = $"OBJ{Guid.NewGuid():N}";
        ObjectiveType = type;
        Description = description;
        RequiredProgress = required;
        TargetId = targetId;
        TargetName = targetName;
    }

    /// <summary>
    /// v0.61.3: factory for the localization-aware path. Stores the key and
    /// args so display can render in the viewer's language. Description is
    /// still set to the English-rendered text so legacy save readers and
    /// non-localized display sites get something sensible.
    /// </summary>
    public static QuestObjective Localized(QuestObjectiveType type, string descriptionKey, object[] descriptionArgs,
        int required, string targetId = "", string targetName = "")
    {
        var obj = new QuestObjective
        {
            Id = $"OBJ{Guid.NewGuid():N}",
            ObjectiveType = type,
            Description = Loc.Get(descriptionKey, descriptionArgs),
            DescriptionKey = descriptionKey,
            DescriptionArgs = descriptionArgs.Select(a => a?.ToString() ?? "").ToList(),
            RequiredProgress = required,
            TargetId = targetId,
            TargetName = targetName
        };
        return obj;
    }

    /// <summary>
    /// v0.61.3: returns the description in the current viewer's language by
    /// rendering DescriptionKey at display time. Falls back to Description
    /// (English snapshot) when no key is set, so quests created before this
    /// change still render correctly.
    /// </summary>
    public string GetDisplayDescription()
    {
        if (!string.IsNullOrEmpty(DescriptionKey))
        {
            return DescriptionArgs.Count > 0
                ? Loc.Get(DescriptionKey, QuestSystem.ShowMonsterArgs(ResolveLocArgs(DescriptionArgs), this))   // v1.2.5: monster names shown
                : Loc.Get(DescriptionKey);
        }
        // 1.3.10: a royal audience objective stores the English description it was made from; it is shown through
        // castle.quest_type_{index}, in the viewer's language and with the wording that says what completes it
        int royal = System.Array.IndexOf(CastleLocation.RoyalQuestTypes, Description);
        if (royal >= 0) return Loc.Get($"castle.quest_type_{royal}");
        return Description;
    }

    /// <summary>
    /// Mirror of `Quest.ResolveLocArgs` for objective-side args. An arg of
    /// "loc:some.key" resolves via Loc.Get in the viewer's session language;
    /// plain string args pass through unchanged. See Quest.ResolveLocArgs for
    /// the why.
    /// </summary>
    private static object[] ResolveLocArgs(List<string> args)
    {
        if (args == null || args.Count == 0) return System.Array.Empty<object>();
        var result = new object[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i] ?? "";
            if (a.StartsWith("loc:", StringComparison.Ordinal))
                result[i] = Loc.Get(a.Substring(4));
            else
                result[i] = a;
        }
        return result;
    }

    /// <summary>
    /// Get display string for objective status
    /// </summary>
    public string GetDisplayString()
    {
        var status = IsComplete ? Loc.Get("quest.objective.complete") : Loc.Get("quest.objective.progress", CurrentProgress, RequiredProgress);
        var optional = IsOptional ? " " + Loc.Get("quest.objective.optional") : "";
        return $"{status} {GetDisplayDescription()}{optional}";
    }
} 
