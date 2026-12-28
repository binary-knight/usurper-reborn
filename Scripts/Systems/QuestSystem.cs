using UsurperRemake.UI;
using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

/// <summary>
/// Quest System - Complete Pascal-compatible quest management engine
/// Based on Pascal PLYQUEST.PAS and RQUESTS.PAS with all quest functionality
/// Handles quest creation, claiming, completion, rewards, and database management
/// </summary>
public partial class QuestSystem
{
    private static List<Quest> questDatabase = new List<Quest>();
    private static Random random = Random.Shared;

    // The MUD shares this list across logins. Protect its membership, including
    // the remove-and-replace step of a login. Quest objects stay live. Readers
    // that call gameplay code work on a snapshot after releasing the lock.
    private static readonly object questListLock = new();

    private static int RemoveQuests(Predicate<Quest> matches)
    {
        lock (questListLock) return questDatabase.RemoveAll(matches);
    }

    /// <summary>
    /// Add a pre-built quest to the database (for systems that create quests externally).
    /// </summary>
    public static void AddQuestToDatabase(Quest quest)
    {
        lock (questListLock) questDatabase.Add(quest);
    }

    /// <summary>
    /// Create new quest (Pascal: Royal quest initiation from RQUESTS.PAS)
    /// </summary>
    public static Quest CreateQuest(Character king, QuestTarget target, byte difficulty,
                                   string comment, QuestType questType = QuestType.SingleQuest,
                                   int targetPlayerLevel = 0)
    {
        // Validate king can create quest
        if (king.QuestsLeft < 1)
        {
            throw new InvalidOperationException("King has no quests left today");
        }

        // Use king's level as fallback for target player level
        int playerLevel = targetPlayerLevel > 0 ? targetPlayerLevel : Math.Max(1, king.Level);

        var quest = new Quest
        {
            Initiator = king.Name2,
            QuestType = questType,
            QuestTarget = target,
            Difficulty = difficulty,
            Comment = comment,
            Date = DateTime.Now,
            MinLevel = 1,
            MaxLevel = 9999,
            DaysToComplete = GameConfig.DefaultQuestDays
        };

        // Generate quest monsters based on target, difficulty, and target player level
        GenerateQuestMonsters(quest, playerLevel);

        // Set default rewards based on difficulty
        SetDefaultRewards(quest);

        lock (questListLock)
        {
            if (questDatabase.Count >= GameConfig.MaxQuestsAllowed)
                throw new InvalidOperationException("Quest database is full");
            questDatabase.Add(quest);
        }

        // Update king's quest count
        king.QuestsLeft--;

        // GD.Print($"[QuestSystem] Quest created by {king.Name2}: {quest.GetTargetDescription()}");

        return quest;
    }
    
    /// <summary>
    /// Claim quest for player (Pascal: Quest claiming from PLYQUEST.PAS)
    /// </summary>
    public static QuestClaimResult ClaimQuest(Player player, Quest questToClaim)
    {
        var foundQuest = GetQuestById(questToClaim.Id);
        if (foundQuest == null) return QuestClaimResult.QuestDeleted;
        
        // Validate player can claim
        var claimResult = foundQuest.CanPlayerClaim(player);
        if (claimResult != QuestClaimResult.CanClaim) return claimResult;
        
        // Claim the quest
        foundQuest.Occupier = player.Name2;
        foundQuest.OccupierRace = player.Race;
                        foundQuest.OccupierSex = (byte)((int)player.Sex);
        foundQuest.OccupiedDays = 0;
        
        // 1.3.10: a champion or Crown bounty's named target is placed on a floor in this player's range
        PlaceTargets(foundQuest, player);

        // Track in player list
        player.ActiveQuests.Add(foundQuest);

        // Count claims against daily limit (not completions)
        player.RoyQuestsToday++;

        // GD.Print($"[QuestSystem] Quest claimed by {player.Name2}: {foundQuest.Id}");

        // Send confirmation mail (Pascal: Quest claim notification)
        MailSystem.SendQuestClaimedMail(player.Name2, foundQuest.GetDisplayTitle());

        return QuestClaimResult.CanClaim;
    }
    
    /// <summary>
    /// Complete quest and give rewards (Pascal: Quest completion from PLYQUEST.PAS)
    /// </summary>
    public static QuestCompletionResult CompleteQuest(Character player, string questId, TerminalEmulator terminal)
    {
        // Look up quest by ID, preferring the one owned by this player (handles duplicate IDs
        // that can occur from concurrent MUD sessions or save/load race conditions)
        var quest = GetAllQuests(includeCompleted: true).FirstOrDefault(q => q.Id == questId &&
            string.Equals(q.Occupier, player.Name2, StringComparison.OrdinalIgnoreCase));
        if (quest == null)
        {
            // Fallback to any quest with this ID
            quest = GetQuestById(questId);
        }
        if (quest == null) return QuestCompletionResult.QuestNotFound;

        if (!string.Equals(quest.Occupier, player.Name2, StringComparison.OrdinalIgnoreCase))
            return QuestCompletionResult.NotYourQuest;
        if (quest.Deleted) return QuestCompletionResult.QuestDeleted;
        // 1.3.10: a Sellsword contract is paid by CompleteMercContract at the Sellsword Hall (its rate, rank and
        // standing), never at Quest Hall rates
        if (quest.IsMercContract) return QuestCompletionResult.QuestNotFound;
        
        // Check if player completed all quest requirements
        if (!ValidateQuestCompletion(player, quest))
        {
            return QuestCompletionResult.RequirementsNotMet;
        }

        // Display completion banner
        terminal.WriteLine("");
        UIHelper.WriteBoxHeader(terminal, Loc.Get("quest.completed_banner"), "bright_yellow", 40);
        terminal.WriteLine("");

        // For equipment purchase quests, remove the purchased item from the player
        // (the quest says "the Merchant Guild needs it", so the item is handed over)
        if (quest.QuestTarget == QuestTarget.BuyWeapon ||
            quest.QuestTarget == QuestTarget.BuyArmor ||
            quest.QuestTarget == QuestTarget.BuyAccessory ||
            quest.QuestTarget == QuestTarget.BuyShield)
        {
            RemoveQuestEquipment(player, quest, terminal);
        }

        // Calculate and give rewards (Pascal reward calculations)
        var rewardAmount = quest.CalculateReward(player.Level);
        ApplyQuestReward(player, quest, rewardAmount, terminal);

        // Mark quest as complete
        quest.Deleted = true;
        quest.Occupier = "";
        
        // Update player statistics
        player.RoyQuests++;
        player.ActiveQuests.Remove(quest);

        // Update global statistics tracking
        player.Statistics.RecordQuestComplete();   // 1.3.24: the hero who did it, not the one loaded last

        // Fame from quest completion
        player.Fame += 5;

        // Track bounty completion separately for achievements
        if (quest.Initiator == KING_BOUNTY_INITIATOR || quest.QuestTarget == QuestTarget.DefeatNPC || quest.QuestTarget == QuestTarget.Assassin)
        {
            player.Statistics.RecordBountyComplete();
            player.Fame += 3; // Extra fame for royal bounties
        }

        // Faction standing boost for faction-initiated quests
        var questFaction = GetFactionFromInitiator(quest.Initiator);
        if (questFaction != null)
        {
            var factionSystem = FactionSystem.Instance;
            if (factionSystem != null)
            {
                factionSystem.AddStanding(questFaction.Value, 50);   // v1.1.14: saturating
                factionSystem.CompletedFactionQuests.Add(quest.Id);
                terminal.WriteLine(Loc.Get("quest.standing_improved", quest.GetDisplayInitiator()), "bright_cyan");
            }
        }

        // Check quest achievements
        CheckQuestAchievements(player);

        // Send completion notification to king (Pascal: King notification)
        SendQuestCompletionMail(player, quest, rewardAmount);

        // News announcement (Pascal: News generation)
        GenerateQuestCompletionNews(player, quest);

        // GD.Print($"[QuestSystem] Quest completed by {player.Name2}: {quest.Id}");

        return QuestCompletionResult.Success;
    }
    
    /// <summary>
    /// Get available quests for player (Pascal: Quest listing)
    /// </summary>
    public static List<Quest> GetAvailableQuests(Character player)
    {
        // At daily limit — no point showing quests that can't be claimed
        if (player.RoyQuestsToday >= GameConfig.MaxQuestsPerDay)
            return new List<Quest>();

        return GetAllQuests(includeCompleted: true).Where(q =>
            !q.Deleted &&
            !q.IsMercContract &&   // 1.3.10: Sellsword contracts are taken and paid at the Sellsword Hall only
            string.IsNullOrEmpty(q.Occupier) &&
            !player.King &&
            q.Initiator != player.Name2 &&
            player.Level >= q.MinLevel &&
            player.Level <= q.MaxLevel
        )
        .GroupBy(q => q.Title)       // Deduplicate by quest title
        .Select(g => g.First())
        .Take(GameConfig.MaxAvailableQuestsShown) // Cap displayed quests
        .ToList();
    }
    
    /// <summary>
    /// Get player's active quests (Pascal: Player quest tracking)
    /// </summary>
    public static List<Quest> GetPlayerQuests(string playerName)
    {
        lock (questListLock)
        {
            return questDatabase.Where(q =>
                !q.Deleted &&
                string.Equals(q.Occupier, playerName, StringComparison.OrdinalIgnoreCase)
            ).ToList();
        }
    }

    /// <summary>
    /// Get active quests for a specific player (alias for GetPlayerQuests)
    /// </summary>
    public static List<Quest> GetActiveQuestsForPlayer(string playerName)
    {
        return GetPlayerQuests(playerName);
    }

    /// <summary>
    /// Get quest by ID
    /// </summary>
    public static Quest GetQuestById(string questId)
    {
        lock (questListLock) return questDatabase.FirstOrDefault(q => q.Id == questId);
    }
    
    /// <summary>
    /// Offer quest to specific player (Pascal: Quest offering system)
    /// </summary>
    public static void OfferQuestToPlayer(Quest quest, string playerName, bool forced = false)
    {
        quest.OfferedTo = playerName;
        quest.Forced = forced;
        
        // Send quest offer mail (Pascal: Quest offer mail)
        MailSystem.SendQuestOfferMail(playerName, quest.GetDisplayTitle());
        
        // GD.Print($"[QuestSystem] Quest offered to {playerName}: {quest.Id}");
    }
    
    /// <summary>
    /// 1.3.10: true in the MUD, where the world reset and every session share one quest list. The world reset ages
    /// each claimed quest once a day there, and a player's own daily reset does not. Elsewhere (single player, a door
    /// session in its own process) the player's reset ages the quests as before.
    /// </summary>
    internal static bool WorldResetAgesQuests =>
        UsurperRemake.BBS.DoorMode.IsOnlineMode && UsurperRemake.Server.MudServer.Instance != null;

    // 1.3.11 (K4): the ids of the quests the world reset failed, with the time it failed them, so a server restart does
    // not hand one back from the player's save before that player's next login. The shared quest list is in memory and
    // the world_state quest record drops a quest once it is past its limit, so neither remembers. The sim keeps this
    // list in world_state under EndedByWorldKey, loaded at start and written after each daily maintenance.
    internal const string EndedByWorldKey = "quest_ended";
    internal const int EndedByWorldKeepDays = 30;   // the same 30 days CleanupOldQuests keeps a deleted quest
    private static readonly Dictionary<string, DateTime> endedByWorld = new();

    internal static void RecordEndedByWorld(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (endedByWorld) endedByWorld[id] = DateTime.Now;
    }

    internal static bool IsEndedByWorld(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        lock (endedByWorld) return endedByWorld.ContainsKey(id);
    }

    /// <summary>The record as JSON (quest id to the time it was failed), without the ones older than the keep days.</summary>
    internal static string SerializeEndedByWorld(DateTime now)
    {
        lock (endedByWorld)
        {
            foreach (var old in endedByWorld.Where(kv => kv.Value < now.AddDays(-EndedByWorldKeepDays)).Select(kv => kv.Key).ToList())
                endedByWorld.Remove(old);
            return JsonSerializer.Serialize(endedByWorld);
        }
    }

    /// <summary>Adds the stored record at start. A missing or unreadable record adds nothing (world state from before this loads).</summary>
    internal static void LoadEndedByWorld(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            var stored = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(json);
            if (stored == null) return;
            lock (endedByWorld)
                foreach (var kv in stored)
                    if (!string.IsNullOrEmpty(kv.Key) && !endedByWorld.ContainsKey(kv.Key)) endedByWorld[kv.Key] = kv.Value;
        }
        catch (JsonException) { }
    }

    /// <summary>
    /// Process daily quest maintenance (Pascal: Quest aging and failure)
    /// </summary>
    public static void ProcessDailyQuestMaintenance()
    {
        var failedQuests = new List<Quest>();
        
        foreach (var quest in GetAllQuests(includeCompleted: true).Where(q => !q.Deleted && !string.IsNullOrEmpty(q.Occupier)))
        {
            quest.OccupiedDays++;
            
            // Check for quest failure (Pascal: Quest time limit)
            if (quest.OccupiedDays > quest.DaysToComplete)
            {
                failedQuests.Add(quest);
            }
        }
        
        // Process failed quests
        foreach (var failedQuest in failedQuests)
        {
            ProcessQuestFailure(failedQuest);
        }
        
        // Clean up old completed quests (keep database manageable)
        CleanupOldQuests();
        
        // GD.Print($"[QuestSystem] Daily maintenance: {failedQuests.Count} quests failed");
    }
    
    /// <summary>
    /// Generate quest monsters based on target and difficulty
    /// Uses MonsterFamilies system for level-appropriate monsters
    /// </summary>
    private static void GenerateQuestMonsters(Quest quest, int playerLevel = 1)
    {
        if (quest.QuestTarget != QuestTarget.Monster) return;

        quest.Monsters.Clear();

        // Number of monster types based on difficulty
        var monsterTypeCount = quest.Difficulty switch
        {
            1 => 1,     // Easy: 1 type
            2 => 2,     // Medium: 2 types
            3 => 3,     // Hard: 3 types
            4 => 4,     // Extreme: 4 types
            _ => 1
        };

        // Track which monster families we've used to avoid duplicates
        var usedFamilies = new HashSet<string>();

        for (int i = 0; i < monsterTypeCount; i++)
        {
            // Get level-appropriate monster based on player level and difficulty
            // Difficulty adjusts the target level: higher difficulty = slightly higher level monsters
            int targetLevel = Math.Max(1, playerLevel + (quest.Difficulty - 2) * 3);

            // Cap to accessible dungeon range (player level ± 10)
            int maxAccessibleLevel = Math.Min(100, playerLevel + 10);
            targetLevel = Math.Min(targetLevel, maxAccessibleLevel);

            // Get a level-appropriate monster from MonsterFamilies
            var (family, tier) = MonsterFamilies.GetMonsterForLevel(targetLevel, random);

            // Try to avoid duplicate families for variety
            int attempts = 0;
            while (usedFamilies.Contains(family.FamilyName) && attempts < 5)
            {
                (family, tier) = MonsterFamilies.GetMonsterForLevel(targetLevel, random);
                attempts++;
            }
            usedFamilies.Add(family.FamilyName);

            var count = quest.Difficulty switch
            {
                1 => random.Next(3, 8),      // Easy: 3-7 monsters
                2 => random.Next(5, 12),     // Medium: 5-11 monsters
                3 => random.Next(8, 16),     // Hard: 8-15 monsters
                4 => random.Next(12, 21),    // Extreme: 12-20 monsters
                _ => 5
            };

            // Use the tier's MinLevel as a pseudo-type identifier for compatibility
            quest.Monsters.Add(new QuestMonster(tier.MinLevel, count, tier.Name));
        }
    }

    /// <summary>
    /// Generate objectives for dungeon quests
    /// Floor targets are capped to player-accessible range (playerLevel ± 10)
    /// </summary>
    private static void GenerateDungeonQuestObjectives(Quest quest, int playerLevel = 10, int deepestFloor = 0)
    {
        quest.Objectives.Clear();

        // Calculate accessible floor range: player level ± 10
        int minAccessibleFloor = Math.Max(1, playerLevel - 10);
        int maxAccessibleFloor = Math.Min(100, playerLevel + 10);

        // Helper to cap floor to accessible range
        int CapFloor(int floor) => Math.Min(Math.Max(floor, minAccessibleFloor), maxAccessibleFloor);

        switch (quest.QuestTarget)
        {
            case QuestTarget.ClearBoss:
                // Kill a specific boss - use level-appropriate monster
                var (family, tier) = MonsterFamilies.GetMonsterForLevel(
                    Math.Min(playerLevel + quest.Difficulty * 3, maxAccessibleFloor), random);
                // Use base tier name as targetId so it matches OnMonsterKilled tierId
                // v1.2.5: stored English (quest.title.champion around the English tier). ShowMonsterArgs shows
                // it as the fight name of that tier's champion, in the reader's language, from the tier in TargetId
                var bossName = Loc.GetIn("en", "quest.title.champion", tier.Name);
                var bossId = tier.Name.ToLower().Replace(" ", "_");
                quest.Objectives.Add(QuestObjective.Localized(
                    QuestObjectiveType.KillBoss,
                    "quest.objective.defeat_boss",
                    new object[] { bossName },
                    1, bossId, bossName));
                quest.Title = Loc.GetIn("en", "quest.title.defeat_boss", bossName);
                quest.TitleKey = "quest.title.defeat_boss";
                quest.TitleArgs = new List<string> { bossName };
                break;

            case QuestTarget.ReachFloor:
                // Reach a specific floor - must be beyond player's deepest cleared floor
                int expeditionFloor = CapFloor(playerLevel + quest.Difficulty * 2 + random.Next(1, 4));
                // Ensure target is at least 1 floor beyond what they've already reached
                if (deepestFloor > 0 && expeditionFloor <= deepestFloor)
                    expeditionFloor = Math.Min(maxAccessibleFloor, deepestFloor + random.Next(1, 4));
                // If still can't go deeper (at max accessible), fall through to a different quest type
                if (expeditionFloor <= deepestFloor && deepestFloor >= maxAccessibleFloor)
                    expeditionFloor = maxAccessibleFloor; // At cap, just use max — kill req still adds challenge
                quest.Objectives.Add(QuestObjective.Localized(
                    QuestObjectiveType.ReachDungeonFloor,
                    "quest.objective.reach_floor",
                    new object[] { expeditionFloor },
                    expeditionFloor, "", $"Floor {expeditionFloor}"));
                // Required: kill monsters on the target floor to prove you fought there
                int expeditionKillCount = 3 + quest.Difficulty * 2;
                quest.Objectives.Add(QuestObjective.Localized(
                    QuestObjectiveType.KillMonsters,
                    "quest.objective.defeat_monsters_expedition",
                    new object[] { expeditionKillCount },
                    expeditionKillCount, "", "Monsters"));
                quest.Title = Loc.Get("quest.title.expedition", expeditionFloor);
                quest.TitleKey = "quest.title.expedition";
                quest.TitleArgs = new List<string> { expeditionFloor.ToString() };
                break;

            case QuestTarget.ClearFloor:
                // Clear all monsters on a specific floor - capped to accessible range
                var clearFloor = CapFloor(playerLevel + quest.Difficulty + random.Next(-1, 3));
                quest.Objectives.Add(QuestObjective.Localized(
                    QuestObjectiveType.ReachDungeonFloor,
                    "quest.objective.descend_floor",
                    new object[] { clearFloor },
                    clearFloor, "", $"Floor {clearFloor}"));
                quest.Objectives.Add(ClearFloorObjective(clearFloor));
                quest.Title = Loc.Get("quest.title.clear_floor", clearFloor);
                quest.TitleKey = "quest.title.clear_floor";
                quest.TitleArgs = new List<string> { clearFloor.ToString() };
                break;

            case QuestTarget.SurviveDungeon:
                // Survive multiple floors - based on difficulty but within reason
                var surviveFloors = Math.Min(quest.Difficulty * 3 + random.Next(2, 5), 15);
                quest.Objectives.Add(QuestObjective.Localized(
                    QuestObjectiveType.ReachDungeonFloor,
                    "quest.objective.survive_floors",
                    new object[] { surviveFloors },
                    surviveFloors, "", "Floors"));
                quest.Objectives.Add(QuestObjective.Localized(
                    QuestObjectiveType.KillMonsters,
                    "quest.objective.defeat_minimum",
                    Array.Empty<object>(),
                    10, "", "Monsters"));
                quest.Title = Loc.Get("quest.title.survive_floors", surviveFloors);
                quest.TitleKey = "quest.title.survive_floors";
                quest.TitleArgs = new List<string> { surviveFloors.ToString() };
                break;
        }
    }

    /// <summary>
    /// v1.2.5: the stored initiator of bounty board quests. It stays English (saved, compared here); Quest.GetDisplayInitiator
    /// shows it through quest.initiator.bounty_board.
    /// </summary>
    public const string BountyBoardInitiator = "Bounty Board";

    /// <summary>
    /// Create a dungeon quest (bounty board style)
    /// </summary>
    public static Quest CreateDungeonQuest(QuestTarget target, byte difficulty, string? dungeonName = null, int playerLevel = 10, int deepestFloor = 0)
    {
        if (target < QuestTarget.ClearBoss || target > QuestTarget.SurviveDungeon)
        {
            throw new ArgumentException("Invalid dungeon quest target type");
        }

        // v1.2.5: the comment is stored as a key and its arguments, shown in each reader's language
        // (GetDisplayComment); Comment keeps the English text. The default dungeon name is a loc: argument.
        bool defaultDungeon = dungeonName == null || dungeonName == Loc.Get("quest.dungeon_name");
        string dungeonArg = defaultDungeon ? "loc:quest.dungeon_name" : dungeonName!;
        var quest = new Quest
        {
            Initiator = BountyBoardInitiator,  // English only: shared quest data
            QuestType = QuestType.SingleQuest,
            QuestTarget = target,
            Difficulty = difficulty,
            Comment = Loc.GetIn("en", "quest.dungeon_quest_comment", defaultDungeon ? Loc.GetIn("en", "quest.dungeon_name") : dungeonName!),
            CommentKey = "quest.dungeon_quest_comment",
            CommentArgs = new List<string> { dungeonArg },
            Date = DateTime.Now,
            MinLevel = Math.Max(1, playerLevel - 5),
            MaxLevel = playerLevel + 15,
            DaysToComplete = GameConfig.DefaultQuestDays + difficulty
        };

        // Generate objectives based on quest type with player level consideration
        GenerateDungeonQuestObjectives(quest, playerLevel, deepestFloor);

        // Set rewards based on difficulty
        SetDefaultRewards(quest);

        // Add to database
        AddQuestToDatabase(quest);

        // GD.Print($"[QuestSystem] Dungeon quest created: {quest.Title}");

        return quest;
    }

    /// <summary>
    /// Get available dungeon quests from the bounty board
    /// </summary>
    public static List<Quest> GetBountyBoardQuests(Character player)
    {
        return GetAllQuests(includeCompleted: true).Where(q =>
            !q.Deleted &&
            string.IsNullOrEmpty(q.Occupier) &&
            q.Initiator == BountyBoardInitiator &&
            player.Level >= q.MinLevel &&
            player.Level <= q.MaxLevel
        ).ToList();
    }

    /// <summary>
    /// Populate the bounty board with available quests (called on new day or when empty)
    /// </summary>
    public static void RefreshBountyBoard(int playerLevel, int deepestFloor = 0)
    {
        // Remove old unclaimed bounty board quests
        RemoveQuests(q => q.Initiator == BountyBoardInitiator && string.IsNullOrEmpty(q.Occupier) && q.Date < DateTime.Now.AddDays(-3));

        // Count existing bounty board quests. 1.3.10: only those this level can take; online the board is shared,
        // and quests filled for a much higher level left a low level player's board empty
        var existingCount = GetAllQuests(includeCompleted: true).Count(q => q.Initiator == BountyBoardInitiator && !q.Deleted && string.IsNullOrEmpty(q.Occupier)
            && playerLevel >= q.MinLevel && playerLevel <= q.MaxLevel);

        // Add quests until we have 5 available
        var targetCount = 5;
        while (existingCount < targetCount)
        {
            // Random difficulty based on player level
            var difficulty = (byte)Math.Min(4, Math.Max(1, (playerLevel / 5) + random.Next(-1, 2)));

            // Random dungeon quest type
            var questTypes = new[] { QuestTarget.ClearBoss, QuestTarget.ReachFloor, QuestTarget.ClearFloor, QuestTarget.SurviveDungeon };
            var questType = questTypes[random.Next(questTypes.Length)];

            CreateDungeonQuest(questType, difficulty, null, playerLevel, deepestFloor);
            existingCount++;
        }

        // GD.Print($"[QuestSystem] Bounty board refreshed with {existingCount} quests");
    }

    // ────────────────────────────────────────────────────────────────────────
    // v0.62.x "Light and Dark" Phase 4 (Mercenary/Sellsword job board).
    // Faction-issued freelance contracts visible at Anchor Road's Sellsword Hall menu.
    // Composes with the existing Quest/QuestObjective pipeline -- contracts ARE Quests with
    // `IsMercContract = true` and an `IssuingFaction` discriminator. RefreshMercBoard mirrors
    // RefreshBountyBoard's "drop unclaimed > N days old, refill to slot count" rhythm.
    // ────────────────────────────────────────────────────────────────────────

    // Issuer sentinel strings for `Quest.Initiator` (English fallback; localized via InitiatorKey).
    public const string MERC_INITIATOR_CROWN = "Crown Steward";
    public const string MERC_INITIATOR_SHADOWS = "Shadow Broker";
    public const string MERC_INITIATOR_FAITH = "Faith Almoner";

    private struct MercTemplate
    {
        public string Id;                    // e.g. "crown_bandit_purge"; drives loc key namespaces
        public UsurperRemake.Systems.Faction Faction;
        public QuestObjectiveType ObjectiveType;
        public string TargetId;              // monster type, location name, or empty for generic
        public int BaseProgress;             // baseline RequiredProgress, scaled by playerLevel at create time
        public float PayoutMultiplier;       // contract-kind multiplier on base gold (0.85 = easy job pays less, 1.25 = harder pays more)
        public int Tier;                     // 1-5; slice 1 ships only tier 1
        public bool FlatProgress;            // 1.3.2: BaseProgress at every level, not scaled by playerLevel
        public int Days;                     // 1.3.2: days to complete; 0 = the default 7
    }

    // Slice 1: 2 contracts per faction at tier 1.
    // v0.65.0 (1.0-prep SR): tier 2 ships -- 2 more per faction, unlocked at
    // Sellsword rank (10 completions; the existing `Tier <= max(1, rankIdx)`
    // visibility gate makes this work with zero new gating code). Payout
    // multipliers 1.40-1.60 vs tier 1's 0.85-1.00, so climbing the ladder
    // visibly pays. Kill targets chosen from mid-band monster names that
    // actually spawn (Orc 5-20, Ghoul 16-30); the harder jobs lean on
    // ExploreRooms / KillMonsters which have no spawn-band dependency.
    // Tiers 3-5 + Legend's Pick stay deferred.
    private static readonly MercTemplate[] MercTemplatesSlice1 = new[]
    {
        new MercTemplate { Id = "crown_bandit_purge",    Faction = UsurperRemake.Systems.Faction.TheCrown,   ObjectiveType = QuestObjectiveType.KillSpecificMonster, TargetId = "Bandit",     BaseProgress = 3, PayoutMultiplier = 1.00f, Tier = 1, FlatProgress = true, Days = 14 },
        new MercTemplate { Id = "crown_guard_relief",    Faction = UsurperRemake.Systems.Faction.TheCrown,   ObjectiveType = QuestObjectiveType.ExploreRooms,        TargetId = "",           BaseProgress = 10, PayoutMultiplier = 0.85f, Tier = 1 },
        new MercTemplate { Id = "shadows_fence_run",     Faction = UsurperRemake.Systems.Faction.TheShadows, ObjectiveType = QuestObjectiveType.VisitLocation,       TargetId = "DarkAlley",  BaseProgress = 1, PayoutMultiplier = 0.90f, Tier = 1 },
        new MercTemplate { Id = "shadows_jailbreak",     Faction = UsurperRemake.Systems.Faction.TheShadows, ObjectiveType = QuestObjectiveType.VisitLocation,       TargetId = "Prison",     BaseProgress = 1, PayoutMultiplier = 0.90f, Tier = 1 },
        new MercTemplate { Id = "faith_purge_undead",    Faction = UsurperRemake.Systems.Faction.TheFaith,   ObjectiveType = QuestObjectiveType.KillSpecificMonster, TargetId = "Zombie",     BaseProgress = 3, PayoutMultiplier = 1.00f, Tier = 1 },
        new MercTemplate { Id = "faith_escort_pilgrim",  Faction = UsurperRemake.Systems.Faction.TheFaith,   ObjectiveType = QuestObjectiveType.KillMonsters,        TargetId = "",           BaseProgress = 5, PayoutMultiplier = 0.95f, Tier = 1 },

        // Tier 2 (Sellsword rank, 10+ completions)
        new MercTemplate { Id = "crown_warband_breaker", Faction = UsurperRemake.Systems.Faction.TheCrown,   ObjectiveType = QuestObjectiveType.KillSpecificMonster, TargetId = "Orc",        BaseProgress = 5, PayoutMultiplier = 1.60f, Tier = 2 },
        new MercTemplate { Id = "crown_deep_survey",     Faction = UsurperRemake.Systems.Faction.TheCrown,   ObjectiveType = QuestObjectiveType.ExploreRooms,        TargetId = "",           BaseProgress = 25, PayoutMultiplier = 1.40f, Tier = 2 },
        new MercTemplate { Id = "shadows_message_job",   Faction = UsurperRemake.Systems.Faction.TheShadows, ObjectiveType = QuestObjectiveType.KillMonsters,        TargetId = "",           BaseProgress = 12, PayoutMultiplier = 1.55f, Tier = 2 },
        new MercTemplate { Id = "shadows_route_scout",   Faction = UsurperRemake.Systems.Faction.TheShadows, ObjectiveType = QuestObjectiveType.ExploreRooms,        TargetId = "",           BaseProgress = 20, PayoutMultiplier = 1.50f, Tier = 2 },
        new MercTemplate { Id = "faith_ghoul_cleansing", Faction = UsurperRemake.Systems.Faction.TheFaith,   ObjectiveType = QuestObjectiveType.KillSpecificMonster, TargetId = "Ghoul",      BaseProgress = 4, PayoutMultiplier = 1.60f, Tier = 2 },
        new MercTemplate { Id = "faith_lantern_vigil",   Faction = UsurperRemake.Systems.Faction.TheFaith,   ObjectiveType = QuestObjectiveType.ExploreRooms,        TargetId = "",           BaseProgress = 20, PayoutMultiplier = 1.45f, Tier = 2 },
    };

    /// <summary>
    /// Refresh the Sellsword Hall board: drop unclaimed stale contracts, refill per-faction
    /// slot count based on the player's merc rank. Called on entry to the Hall and on daily reset.
    /// </summary>
    public static void RefreshMercBoard(Character player)
    {
        if (player == null) return;
        int playerLevel = Math.Max(1, player.Level);

        // Slot count per faction column scales with rank (Recruit=1, Veteran=2, Legend=3). Capped at template-pool size.
        int rankIdx = (int)UsurperRemake.Systems.AlignmentSystem.Instance.GetMercRank(player);
        int slotsPerFaction = rankIdx >= 0 && rankIdx < GameConfig.MercRankSlotsPerFaction.Length
            ? GameConfig.MercRankSlotsPerFaction[rankIdx]
            : 1;

        // Drop unclaimed stale contracts (mirrors RefreshBountyBoard:511).
        var staleCutoff = DateTime.Now.AddDays(-GameConfig.MercContractStaleDays);
        RemoveQuests(q => q.IsMercContract
            && !q.Deleted
            && string.IsNullOrEmpty(q.Occupier)
            && q.Date < staleCutoff);

        // Per-faction refill.
        foreach (var faction in new[] { UsurperRemake.Systems.Faction.TheCrown,
                                        UsurperRemake.Systems.Faction.TheShadows,
                                        UsurperRemake.Systems.Faction.TheFaith })
        {
            // 1.3.10: only contracts this player can take count; online the board is shared, and contracts filled
            // for a much higher level left a low level player's board bare
            int existing = GetAllQuests(includeCompleted: true).Count(q => q.IsMercContract
                && !q.Deleted
                && string.IsNullOrEmpty(q.Occupier)
                && q.IssuingFaction.HasValue
                && q.IssuingFaction.Value == faction
                && playerLevel >= q.MinLevel && playerLevel <= q.MaxLevel);
            int needed = slotsPerFaction - existing;
            if (needed <= 0) continue;

            // Tier-gate visibility by rank: Recruit (rankIdx 1) sees tier-1 only; future tiers gate
            // by Tier <= max(1, rankIdx). Slice 1 templates are all Tier=1 so this is a no-op now.
            int visibleTier = Math.Max(1, rankIdx);
            var pool = MercTemplatesSlice1.Where(t => t.Faction == faction && t.Tier <= visibleTier).ToList();
            if (pool.Count == 0) continue;

            for (int i = 0; i < needed; i++)
            {
                var tpl = pool[random.Next(pool.Count)];
                CreateMercContract(tpl, playerLevel);
            }
        }

        player.LastMercBoardRefreshUtc = DateTime.UtcNow;
    }

    private static Quest CreateMercContract(MercTemplate tpl, int playerLevel)
    {
        // Required progress scales with player level so the contract isn't trivially easy at endgame.
        int required = tpl.FlatProgress ? tpl.BaseProgress : tpl.BaseProgress + (playerLevel / 5);

        // Gold scales on PLAYER LEVEL only (NOT player wealth -- can't compound into a printer).
        long goldReward = (long)(playerLevel * GameConfig.MercContractBaseGoldTier1 * tpl.PayoutMultiplier);

        string issuerName = tpl.Faction switch
        {
            UsurperRemake.Systems.Faction.TheCrown => MERC_INITIATOR_CROWN,
            UsurperRemake.Systems.Faction.TheShadows => MERC_INITIATOR_SHADOWS,
            UsurperRemake.Systems.Faction.TheFaith => MERC_INITIATOR_FAITH,
            _ => "Sellsword Hall"
        };
        string initiatorKey = tpl.Faction switch
        {
            UsurperRemake.Systems.Faction.TheCrown => "merc.issuer.crown",
            UsurperRemake.Systems.Faction.TheShadows => "merc.issuer.shadows",
            UsurperRemake.Systems.Faction.TheFaith => "merc.issuer.faith",
            _ => ""
        };

        var quest = new Quest
        {
            Id = $"merc_{tpl.Id}_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
            Initiator = issuerName,
            InitiatorKey = initiatorKey,
            Title = $"Sellsword Contract: {tpl.Id}",  // English fallback; localized via TitleKey
            TitleKey = $"merc.contract.{tpl.Id}.title",
            TitleArgs = new List<string> { required.ToString() },
            Comment = $"Sellsword Hall posting: {tpl.Id}",
            CommentKey = $"merc.contract.{tpl.Id}.comment",
            CommentArgs = new List<string> { required.ToString() },
            Date = DateTime.Now,
            QuestType = QuestType.SingleQuest,
            QuestTarget = QuestTarget.Monster, // closest legacy target; objectives are the real tracking
            Difficulty = (byte)Math.Max(1, tpl.Tier),
            DaysToComplete = tpl.Days > 0 ? tpl.Days : 7,
            MinLevel = Math.Max(1, playerLevel - 5),
            MaxLevel = playerLevel + 15,
            Reward = GameConfig.QuestRewardMedium,
            BountyGold = goldReward,                   // honest gold payout via BountyGold (bypasses byte Reward cap)
            RewardType = QuestRewardType.Money,
            Penalty = 2,
            PenaltyType = QuestRewardType.Money,
            IsMercContract = true,
            IssuingFaction = tpl.Faction,
            MercContractTier = tpl.Tier
        };

        var obj = new QuestObjective
        {
            Id = $"merc_obj_{tpl.Id}",
            ObjectiveType = tpl.ObjectiveType,
            TargetId = tpl.TargetId,
            TargetName = tpl.TargetId,
            RequiredProgress = required,
            DescriptionKey = $"merc.contract.{tpl.Id}.objective",
            DescriptionArgs = new List<string> { required.ToString(), tpl.TargetId ?? "" }
        };
        quest.Objectives.Add(obj);

        AddQuestToDatabase(quest);
        return quest;
    }

    /// <summary>
    /// Filter the questDatabase for merc contracts visible to this player. Pass faction = null
    /// to get all 3 columns; pass a specific faction for a single column.
    /// </summary>
    public static List<Quest> GetAvailableMercContracts(Character player, UsurperRemake.Systems.Faction? faction = null)
    {
        if (player == null) return new List<Quest>();
        return GetAllQuests(includeCompleted: true).Where(q =>
            q.IsMercContract
            && !q.Deleted
            && string.IsNullOrEmpty(q.Occupier)
            && (faction == null || (q.IssuingFaction.HasValue && q.IssuingFaction.Value == faction.Value))
            && player.Level >= q.MinLevel
            && player.Level <= q.MaxLevel
        ).ToList();
    }

    private static readonly object _mercClaimLock = new();

    /// <summary>
    /// 1.3.10: claim a Sellsword contract for this player if it is still free and in the player's level band. The
    /// check and the claim happen under one lock, so two MUD sessions cannot both claim one contract (the card set
    /// the Occupier with no check, and a later claim overwrote an earlier one). False: someone else has it.
    /// </summary>
    public static bool TryClaimMercContract(Character player, Quest quest)
    {
        if (player == null || quest == null) return false;
        lock (_mercClaimLock)
        {
            if (!quest.IsMercContract || quest.Deleted || !string.IsNullOrEmpty(quest.Occupier)) return false;
            if (player.Level < quest.MinLevel || player.Level > quest.MaxLevel) return false;
            quest.Occupier = player.Name2;
            quest.OccupierRace = player.Race;
            quest.OccupierSex = (byte)player.Sex;
            quest.OccupiedDays = 0;
        }
        player.MercContractsClaimedToday++;
        return true;
    }

    /// <summary>
    /// Get the merc contracts the player has currently CLAIMED (Occupier = player.Name2). Used by
    /// the Hall to show what's in-progress and offer turn-in.
    /// </summary>
    public static List<Quest> GetClaimedMercContracts(Character player)
    {
        if (player == null) return new List<Quest>();
        return GetAllQuests(includeCompleted: true).Where(q =>
            q.IsMercContract
            && !q.Deleted
            && q.Occupier == player.Name2
        ).ToList();
    }

    /// <summary>
    /// v1.2.5: the refusal shown for a CompleteMercContract result code, in the player's language. The codes
    /// stay English (the caller compares them); the turn-in screen printed the bare code ("not_merc").
    /// </summary>
    internal static string MercTurnInReasonLabel(string code) => code switch
    {
        "null" => Loc.Get("merc.turnin_reason_null"),
        "not_merc" => Loc.Get("merc.turnin_reason_not_merc"),
        "not_yours" => Loc.Get("merc.turnin_reason_not_yours"),
        "incomplete" => Loc.Get("merc.turnin_reason_incomplete"),
        _ => code
    };

    /// <summary>
    /// Turn in a completed merc contract: pay gold + Reputation cascade + alignment shift (Faith/Shadows
    /// only; Crown is alignment-neutral by default). Caps faction standing gain via DailyMercStandingGain
    /// to prevent "merc 30 Crown contracts in a row, jump into Crown membership instantly" exploits.
    /// </summary>
    public static (bool ok, long goldAwarded, int standingAwarded, string reason) CompleteMercContract(Character player, Quest quest)
    {
        if (player == null || quest == null) return (false, 0, 0, "null");
        if (!quest.IsMercContract || !quest.IssuingFaction.HasValue) return (false, 0, 0, "not_merc");
        if (quest.Occupier != player.Name2) return (false, 0, 0, "not_yours");
        if (!ValidateQuestCompletion(player, quest)) return (false, 0, 0, "incomplete");

        // Rank-based pay multiplier (Recruit 1.00x -> Legend 1.15x).
        int rankIdx = (int)UsurperRemake.Systems.AlignmentSystem.Instance.GetMercRank(player);
        float rankMul = rankIdx >= 0 && rankIdx < GameConfig.MercRankPayMultiplier.Length
            ? GameConfig.MercRankPayMultiplier[rankIdx]
            : 1.0f;
        long gold = (long)(quest.BountyGold * rankMul);
        player.Gold += gold;

        // Faction standing award, capped per-faction-per-day. Cascade fires inside ModifyReputation.
        var faction = quest.IssuingFaction.Value;
        int factionKey = (int)faction;
        int gainedToday = player.DailyMercStandingGain != null && player.DailyMercStandingGain.TryGetValue(factionKey, out int g) ? g : 0;
        int baseAward = 10 + quest.MercContractTier * 5; // tier-1 = 15; tier-5 = 35
        int allowedAward = Math.Max(0, Math.Min(baseAward, GameConfig.MaxDailyMercStandingGain - gainedToday));
        if (allowedAward > 0)
        {
            UsurperRemake.Systems.FactionSystem.Instance.ModifyReputation(faction, allowedAward);
            if (player.DailyMercStandingGain == null) player.DailyMercStandingGain = new Dictionary<int, int>();
            player.DailyMercStandingGain[factionKey] = gainedToday + allowedAward;
        }

        // Per-faction alignment shift (Faith = chivalry, Shadows = darkness, Crown = neutral by default).
        // Modest amounts so a long career drifts alignment naturally without forcing it on first contract.
        if (faction == UsurperRemake.Systems.Faction.TheFaith)
            UsurperRemake.Systems.AlignmentSystem.Instance.ChangeAlignment(player, 3, isGood: true, "Faith merc contract");
        else if (faction == UsurperRemake.Systems.Faction.TheShadows)
            UsurperRemake.Systems.AlignmentSystem.Instance.ChangeAlignment(player, 3, isGood: false, "Shadows merc contract");

        // Bookkeeping: career counter + mark the quest complete (matches existing Bounty Board pattern).
        player.MercContractsCompleted++;
        quest.Deleted = true;
        player.ActiveQuests?.Remove(quest); // v1.1.1: stale entries accumulated across sessions

        return (true, gold, allowedAward, "ok");
    }

    /// <summary>
    /// Set default rewards based on difficulty
    /// Pascal: Default reward assignment
    /// </summary>
    private static void SetDefaultRewards(Quest quest)
    {
        // Reward level matches difficulty
        quest.Reward = quest.Difficulty switch
        {
            1 => GameConfig.QuestRewardLow,
            2 => GameConfig.QuestRewardMedium,
            3 => GameConfig.QuestRewardHigh,
            4 => GameConfig.QuestRewardHigh,
            _ => GameConfig.QuestRewardLow
        };
        
        // Random reward type (Pascal: Random reward assignment)
        quest.RewardType = (QuestRewardType)random.Next(1, 6); // 1-5 (skip Nothing)
        
        // Set penalty (usually lower than reward)
        quest.Penalty = (byte)Math.Max(1, quest.Reward - 1);
        quest.PenaltyType = QuestRewardType.Money; // Always gold penalty
    }
    
    /// <summary>
    /// Validate quest completion requirements
    /// Uses the modern objective-based system if objectives exist,
    /// otherwise falls back to legacy QuestTarget-based validation
    /// </summary>
    private static bool ValidateQuestCompletion(Character player, Quest quest)
    {
        // If quest has objectives, use modern validation
        if (quest.Objectives != null && quest.Objectives.Count > 0)
        {
            // Check if all required (non-optional) objectives are complete
            return quest.Objectives
                .Where(o => !o.IsOptional)
                .All(o => o.IsComplete);
        }

        // Legacy validation for quests without objectives — these quests
        // should always have objectives, so if we reach here, they're incomplete
        switch (quest.QuestTarget)
        {
            case QuestTarget.Monster:
                // No objectives means no tracking — quest is incomplete
                return false;

            case QuestTarget.Assassin:
                // Must use objective-based tracking, not lifetime stats
                return false;

            case QuestTarget.Seduce:
                // Must use objective-based tracking, not lifetime stats
                return false;

            case QuestTarget.DefeatNPC:
                // NPC defeat quest - check if target NPC was defeated
                if (!string.IsNullOrEmpty(quest.TargetNPCName))
                {
                    // Quest is complete if NPC was marked as defeated (OccupiedDays set by OnNPCDefeated)
                    // Also check if DefeatNPC objectives are complete
                    bool objectivesComplete = quest.Objectives?.Any(o =>
                        o.ObjectiveType == QuestObjectiveType.DefeatNPC && o.IsComplete) ?? false;
                    return quest.OccupiedDays > 0 || objectivesComplete;
                }
                return true;

            default:
                return true; // Other quest types auto-complete for now
        }
    }
    
    /// <summary>
    /// Apply quest reward to player (Pascal: Reward application)
    /// </summary>
    private static void ApplyQuestReward(Character player, Quest quest, long rewardAmount, TerminalEmulator terminal)
    {
        // Fallback: if reward is 0 (e.g. old save data), give a minimum reward
        if (quest.Reward == 0 || rewardAmount == 0)
        {
            quest.Reward = 1;
            if (quest.RewardType == QuestRewardType.Nothing)
                quest.RewardType = QuestRewardType.Money;
            rewardAmount = quest.CalculateReward(player.Level);
            if (rewardAmount == 0)
                rewardAmount = player.Level * 100; // absolute fallback
        }

        switch (quest.RewardType)
        {
            case QuestRewardType.Experience:
                player.Experience += rewardAmount;
                terminal.WriteLine(Loc.Get("quest.reward_xp", rewardAmount), "bright_green");
                break;

            case QuestRewardType.Money:
                player.Gold += rewardAmount;
                player.Statistics?.RecordQuestGoldReward(rewardAmount);
                DebugLogger.Instance.LogInfo("GOLD", $"QUEST REWARD: {player.DisplayName} +{rewardAmount:N0}g from quest '{quest.Title}' (gold now {player.Gold:N0})");
                terminal.WriteLine(Loc.Get("quest.reward_gold", rewardAmount), "bright_yellow");
                break;

            case QuestRewardType.Potions:
                long potionsAwarded = player.ReceiveHealingPotions(rewardAmount);
                if (potionsAwarded < rewardAmount)
                    terminal.WriteLine(Loc.Get("quest.reward_potions_capped", potionsAwarded, player.MaxPotions), "bright_cyan");
                else
                    terminal.WriteLine(Loc.Get("quest.reward_potions", potionsAwarded), "bright_cyan");
                break;

            case QuestRewardType.Darkness:
            case QuestRewardType.Chivalry:
                bool isGood = quest.RewardType == QuestRewardType.Chivalry;
                AlignmentSystem.Instance.ChangeAndReport(player, (int)rewardAmount, isGood, "quest.reward",
                    terminal, isGood ? "bright_white" : "red");
                break;

            default:
                long fallbackGold = player.Level * 100;
                player.Gold += fallbackGold;
                player.Statistics?.RecordQuestGoldReward(fallbackGold);
                terminal.WriteLine(Loc.Get("quest.reward_gold", fallbackGold), "bright_yellow");
                break;
        }
    }
    
    /// <summary>
    /// Remove the purchased equipment from the player when turning in an equipment quest.
    /// Checks equipped slots and inventory for the matching item.
    /// </summary>
    private static void RemoveQuestEquipment(Character player, Quest quest, TerminalEmulator terminal)
    {
        // Find the target equipment name from the quest objectives
        var equipObjective = quest.Objectives.FirstOrDefault(o =>
            o.ObjectiveType == QuestObjectiveType.PurchaseEquipment);
        if (equipObjective == null) return;

        var targetName = equipObjective.TargetName;
        if (string.IsNullOrEmpty(targetName)) return;

        // Check inventory FIRST — prefer removing unequipped copies so player keeps worn gear
        var inventoryItem = player.Inventory?.FirstOrDefault(i =>
            i.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase));
        if (inventoryItem != null)
        {
            player.Inventory.Remove(inventoryItem);
            terminal.WriteLine(Loc.Get("quest.hand_over_item", targetName), "gray");
            return;
        }

        // Only take equipped item if no inventory copy exists
        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            var equipped = player.GetEquipment(slot);
            if (equipped != null && equipped.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase))
            {
                player.UnequipSlot(slot);
                terminal.WriteLine(Loc.Get("quest.hand_over_item", targetName), "gray");
                return;
            }
        }
    }

    /// <summary>
    /// Process quest failure (Pascal: Quest failure handling)
    /// </summary>
    private static void ProcessQuestFailure(Quest quest)
    {
        // Send failure mail to player
        MailSystem.SendQuestFailureMail(quest.Occupier, quest.GetDisplayTitle());

        // Send failure notification to king (in king's language at the time, best-effort)
        var kingName = quest.Initiator;
        MailSystem.SendQuestFailureNotificationMail(kingName, quest.GetDisplayTitle());
        
        // Apply penalty if configured
        ApplyQuestPenalty(quest);
        
        // Mark quest as failed/deleted
        quest.Deleted = true;
        quest.Occupier = "";
        if (WorldResetAgesQuests) RecordEndedByWorld(quest.Id);   // 1.3.11 (K4): a restart must not revive it from a save
        
        // GD.Print($"[QuestSystem] Quest failed: {quest.Id} by {quest.Occupier}");
    }
    
    /// <summary>
    /// Abandon a quest - player voluntarily gives up with no penalty
    /// </summary>
    public static void AbandonQuest(Character player, string questId)
    {
        // Mark ALL matching quests in database (defense against duplicates)
        foreach (var quest in GetAllQuests(includeCompleted: true).Where(q => q.Id == questId))
        {
            quest.Deleted = true;
            quest.IsAbandoned = true;
            // Keep Occupier set so the quest is properly serialized with Abandoned status
            // and doesn't reappear as an unclaimed board quest
        }
        player.ActiveQuests.RemoveAll(q => q.Id == questId);
    }

    /// <summary>
    /// Apply quest failure penalty — fame loss and news announcement.
    /// The quest Penalty/PenaltyType fields are set by SetDefaultRewards.
    /// </summary>
    private static void ApplyQuestPenalty(Quest quest)
    {
        if (quest.Penalty == 0) return;

        string playerName = quest.Occupier;
        if (string.IsNullOrEmpty(playerName)) return;

        // Log the penalty
        DebugLogger.Instance.LogInfo("QUEST", $"QUEST FAILED: {playerName} failed quest '{quest.Title}' (difficulty {quest.Difficulty})");

        // Announce the failure (news rendered to bootstrap language at write time; out of scope for v0.61.3)
        NewsSystem.Instance?.Newsy(true, Loc.Get("quest.failure_news", playerName, quest.GetDisplayTitle()));
    }
    
    /// <summary>
    /// Send quest completion mail to king
    /// </summary>
    private static void SendQuestCompletionMail(Character player, Quest quest, long rewardAmount)
    {
        MailSystem.SendQuestCompletionMail(player.Name2, quest.GetDisplayTitle(), rewardAmount);
    }
    
    /// <summary>
    /// Generate news for quest completion
    /// </summary>
    private static void GenerateQuestCompletionNews(Character player, Quest quest)
    {
        NewsSystem.Instance?.Newsy(true, Loc.Get("quest.completion_news", player.Name2, quest.GetDifficultyString()));
    }
    
    /// <summary>
    /// Clean up old completed quests
    /// </summary>
    private static void CleanupOldQuests()
    {
        lock (questListLock) CleanupOldQuestsLocked();
    }

    private static void CleanupOldQuestsLocked()
    {
        int totalRemoved = 0;

        // Remove deleted quests older than 30 days
        totalRemoved += questDatabase.RemoveAll(q => q.Deleted && q.Date < DateTime.Now.AddDays(-30));

        // Remove unclaimed quests older than 7 days (stale board quests)
        totalRemoved += questDatabase.RemoveAll(q =>
            !q.Deleted &&
            string.IsNullOrEmpty(q.Occupier) &&
            q.Date < DateTime.Now.AddDays(-7));

        // Hard cap: if database still exceeds 200 quests, remove oldest unclaimed first
        if (questDatabase.Count > 200)
        {
            var unclaimed = questDatabase
                .Where(q => string.IsNullOrEmpty(q.Occupier) && !q.Deleted)
                .OrderBy(q => q.Date)
                .ToList();

            int toRemove = questDatabase.Count - 200;
            foreach (var q in unclaimed.Take(toRemove))
            {
                questDatabase.Remove(q);
                totalRemoved++;
            }
        }

        if (totalRemoved > 0)
        {
        }
    }
    
    /// <summary>
    /// Get quest rankings (Pascal: Quest master rankings)
    /// </summary>
    public static List<QuestRanking> GetQuestRankings()
    {
        // In a full implementation, would load all players and rank by quest completions
        // For now, return empty list
        return new List<QuestRanking>();
    }
    
    /// <summary>
    /// Get all quests (for king/admin view)
    /// </summary>
    public static List<Quest> GetAllQuests(bool includeCompleted = false)
    {
        lock (questListLock)
        {
            return includeCompleted ?
                questDatabase.ToList() :
                questDatabase.Where(q => !q.Deleted).ToList();
        }
    }

    private static QuestObjective ClearFloorObjective(int floor) =>
        QuestObjective.Localized(QuestObjectiveType.ClearDungeonFloor, "quest.objective.clear_monsters",
            new object[] { floor }, 1, floor.ToString(), $"Floor {floor}");

    private static QuestObjective RestoreObjective(Quest quest, QuestObjectiveData data)
    {
        var objective = new QuestObjective
        {
            Id = data.Id,
            Description = data.Description,
            DescriptionKey = data.DescriptionKey ?? "",
            DescriptionArgs = data.DescriptionArgs != null ? new List<string>(data.DescriptionArgs) : new List<string>(),
            ObjectiveType = (QuestObjectiveType)data.ObjectiveType,
            TargetId = data.TargetId,
            TargetName = data.TargetName,
            RequiredProgress = data.RequiredProgress,
            CurrentProgress = data.CurrentProgress,
            IsOptional = data.IsOptional,
            BonusReward = data.BonusReward,
            TargetFloor = data.TargetFloor
        };

        // Preserve earned counts. Untouched commissions need the player's
        // story state, which is not loaded yet in any of the quest readers.
        if (IsLegacyRoyalClear(quest, objective) && objective.CurrentProgress > 0)
        {
            objective.DescriptionKey = "quest.objective.counted_clears";
            objective.DescriptionArgs = new List<string> { objective.RequiredProgress.ToString() };
        }
        return objective;
    }

    private static bool IsLegacyRoyalClear(Quest quest, QuestObjective objective) =>
        quest.QuestTarget == QuestTarget.ClearFloor && IsRoyalCommission(quest) &&
        objective.ObjectiveType == QuestObjectiveType.ClearDungeonFloor &&
        string.IsNullOrEmpty(objective.TargetId) && objective.RequiredProgress > 0 &&
        objective.TargetFloor == 0 && objective.TargetName == $"Floor {objective.RequiredProgress}" &&
        string.IsNullOrEmpty(objective.DescriptionKey);

    private static int? RoyalClearFloor(Character player, int requested)
    {
        int limit = ReachableFloor(player);
        int start = Math.Clamp(requested, 1, limit);
        for (int floor = start; floor >= 1; floor--)
            if (DungeonLocation.CanAssignFloorClear(player, floor)) return floor;

        // Normally floor 1 always respawns. An edited save may mark it permanent.
        for (int floor = start + 1; floor <= limit; floor++)
            if (DungeonLocation.CanAssignFloorClear(player, floor)) return floor;
        return null;
    }

    internal static void ResolveRoyalClearFloors(Character player)
    {
        foreach (var quest in GetPlayerQuests(player.Name2))
        {
            if (quest.QuestTarget != QuestTarget.ClearFloor || !IsRoyalCommission(quest)) continue;
            for (int i = 0; i < quest.Objectives.Count; i++)
            {
                var old = quest.Objectives[i];
                if (old.CurrentProgress != 0 || old.ObjectiveType != QuestObjectiveType.ClearDungeonFloor) continue;
                // Also repair an untouched named target from an earlier save.
                int requested;
                if (IsLegacyRoyalClear(quest, old)) requested = old.RequiredProgress;
                else if (old.RequiredProgress != 1 || old.DescriptionKey != "quest.objective.clear_monsters" ||
                         !int.TryParse(old.TargetId, out requested)) continue;

                if (RoyalClearFloor(player, requested) is not int floor) continue;
                if (old.TargetId != floor.ToString())
                {
                    var named = ClearFloorObjective(floor);
                    named.Id = old.Id;
                    named.IsOptional = old.IsOptional;
                    named.BonusReward = old.BonusReward;
                    quest.Objectives[i] = named;
                }
                quest.Title = quest.GetDisplayTitle();
            }
        }
    }

    /// <summary>
    /// Restore quests from save data
    /// </summary>
    public static void RestoreFromSaveData(List<QuestData> savedQuests)
    {
        lock (questListLock) RestoreFromSaveDataLocked(savedQuests);
    }

    private static void RestoreFromSaveDataLocked(List<QuestData> savedQuests)
    {
        // Clear existing quests
        questDatabase.Clear();

        if (savedQuests == null || savedQuests.Count == 0)
        {
            // GD.Print("[QuestSystem] No saved quests to restore");
            return;
        }

        foreach (var questData in savedQuests)
        {
            var quest = new Quest
            {
                Id = questData.Id,
                Title = questData.Title,
                Initiator = questData.Initiator,
                Comment = questData.Comment,
                TitleKey = questData.TitleKey ?? "",
                TitleArgs = questData.TitleArgs != null ? new List<string>(questData.TitleArgs) : new List<string>(),
                CommentKey = questData.CommentKey ?? "",
                CommentArgs = questData.CommentArgs != null ? new List<string>(questData.CommentArgs) : new List<string>(),
                InitiatorKey = questData.InitiatorKey ?? "",
                Date = questData.StartTime,
                QuestType = (QuestType)questData.QuestType,
                QuestTarget = (QuestTarget)questData.QuestTarget,
                Difficulty = (byte)questData.Difficulty,
                Occupier = questData.Occupier,
                OccupiedDays = questData.OccupiedDays,
                DaysToComplete = questData.DaysToComplete,
                MinLevel = questData.MinLevel,
                MaxLevel = questData.MaxLevel,
                Reward = (byte)questData.Reward,
                RewardType = (QuestRewardType)questData.RewardType,
                Penalty = (byte)questData.Penalty,
                PenaltyType = (QuestRewardType)questData.PenaltyType,
                OfferedTo = questData.OfferedTo,
                Forced = questData.Forced,
                TargetNPCName = questData.TargetNPCName ?? "",
                IsPlayerBounty = questData.IsPlayerBounty,
                BountyGold = questData.BountyGold,   // v1.1.11
                Deleted = questData.Status == QuestStatus.Completed || questData.Status == QuestStatus.Failed || questData.Status == QuestStatus.Abandoned,
                IsAbandoned = questData.Status == QuestStatus.Abandoned,
                // v0.62.x Phase 4 (Mercenary board): restore faction-issued freelance contract fields.
                // -1 sentinel in QuestData.IssuingFaction maps back to null Faction?.
                IsMercContract = questData.IsMercContract,
                IssuingFaction = questData.IssuingFaction >= 0
                    ? (UsurperRemake.Systems.Faction?)questData.IssuingFaction
                    : null,
                MercContractTier = questData.MercContractTier > 0 ? questData.MercContractTier : 1
            };

            // Restore objectives
            foreach (var objData in questData.Objectives)
            {
                quest.Objectives.Add(RestoreObjective(quest, objData));
            }

            // Restore monsters
            foreach (var monsterData in questData.Monsters)
            {
                quest.Monsters.Add(new QuestMonster(
                    monsterData.MonsterType,
                    monsterData.Count,
                    monsterData.MonsterName
                ));
            }

            questDatabase.Add(quest);
        }

        // GD.Print($"[QuestSystem] Restored {questDatabase.Count} quests from save data");
    }

    /// <summary>
    /// Merge unclaimed world/board quests into the database without clearing existing player quests.
    /// Used in single-player mode after player quests have already been loaded.
    /// </summary>
    public static void MergeWorldQuests(List<QuestData> savedQuests)
    {
        if (savedQuests == null || savedQuests.Count == 0) return;
        int total;
        lock (questListLock)
        {
            MergeWorldQuestsLocked(savedQuests);
            total = questDatabase.Count;
        }
        DebugLogger.Instance.LogDebug("QUEST", $"Merged {savedQuests.Count} world quests (total: {total})");
    }

    private static void MergeWorldQuestsLocked(List<QuestData> savedQuests)
    {
        // Remove existing unclaimed quests (they'll be replaced by saved data)
        questDatabase.RemoveAll(q => string.IsNullOrEmpty(q.Occupier));

        foreach (var questData in savedQuests)
        {
            // Skip if this quest ID already exists (player quest with same ID)
            if (questDatabase.Any(q => q.Id == questData.Id)) continue;

            var quest = new Quest
            {
                Id = questData.Id,
                Title = questData.Title,
                Initiator = questData.Initiator,
                Comment = questData.Comment,
                TitleKey = questData.TitleKey ?? "",
                TitleArgs = questData.TitleArgs != null ? new List<string>(questData.TitleArgs) : new List<string>(),
                CommentKey = questData.CommentKey ?? "",
                CommentArgs = questData.CommentArgs != null ? new List<string>(questData.CommentArgs) : new List<string>(),
                InitiatorKey = questData.InitiatorKey ?? "",
                Date = questData.StartTime,
                QuestType = (QuestType)questData.QuestType,
                QuestTarget = (QuestTarget)questData.QuestTarget,
                Difficulty = (byte)questData.Difficulty,
                Occupier = questData.Occupier,
                OccupiedDays = questData.OccupiedDays,
                DaysToComplete = questData.DaysToComplete,
                MinLevel = questData.MinLevel,
                MaxLevel = questData.MaxLevel,
                Reward = (byte)questData.Reward,
                RewardType = (QuestRewardType)questData.RewardType,
                Penalty = (byte)questData.Penalty,
                PenaltyType = (QuestRewardType)questData.PenaltyType,
                OfferedTo = questData.OfferedTo,
                Forced = questData.Forced,
                TargetNPCName = questData.TargetNPCName ?? "",
                IsPlayerBounty = questData.IsPlayerBounty,
                BountyGold = questData.BountyGold,   // v1.1.11
                Deleted = questData.Status == QuestStatus.Completed || questData.Status == QuestStatus.Failed || questData.Status == QuestStatus.Abandoned,
                IsAbandoned = questData.Status == QuestStatus.Abandoned,
                // v0.62.x Phase 4 (Mercenary board): restore faction-issued freelance contract fields.
                // -1 sentinel in QuestData.IssuingFaction maps back to null Faction?.
                IsMercContract = questData.IsMercContract,
                IssuingFaction = questData.IssuingFaction >= 0
                    ? (UsurperRemake.Systems.Faction?)questData.IssuingFaction
                    : null,
                MercContractTier = questData.MercContractTier > 0 ? questData.MercContractTier : 1
            };

            foreach (var objData in questData.Objectives)
            {
                quest.Objectives.Add(RestoreObjective(quest, objData));
            }

            foreach (var monsterData in questData.Monsters)
            {
                quest.Monsters.Add(new QuestMonster(
                    monsterData.MonsterType,
                    monsterData.Count,
                    monsterData.MonsterName
                ));
            }

            questDatabase.Add(quest);
        }
    }

    /// <summary>
    /// Merge a player's quests into the shared database without clearing other players' quests.
    /// Used in MUD/online mode where multiple players share the static questDatabase.
    /// Removes any existing quests for this player, then adds back from save data.
    /// </summary>
    /// <summary>
    /// v0.65.0: remove every quest claimed by / offered to a player from the
    /// shared questDatabase. Used at permadeath so a permadied character's
    /// claimed quests don't linger in world_state["quests"] and re-attach by
    /// Occupier name to a same-name recreation (the reported eldruin/Eldruin
    /// quest carry-over). Match is case-insensitive on both Occupier and
    /// OfferedTo, against any of the names the player may have been stored under.
    /// </summary>
    public static int RemovePlayerQuests(params string?[] playerNames)
    {
        var names = (playerNames ?? Array.Empty<string?>())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
        if (names.Count == 0) return 0;
        bool Matches(string? field) =>
            !string.IsNullOrEmpty(field) &&
            names.Any(n => string.Equals(field, n, StringComparison.OrdinalIgnoreCase));
        return RemoveQuests(q => Matches(q.Occupier) || Matches(q.OfferedTo));
    }

    /// <summary>
    /// v1.1.11: remove the King's WANTED bounties posted on a player (PostBountyOnPlayer), so a deleted
    /// character's bounty does not hang over a new character given the same name.
    /// </summary>
    public static int RemoveBountiesOnPlayer(string? playerName) => RemoveBountiesOnPlayer(playerName, null);

    /// <summary>v1.1.11: claimKeys, when given, receives the claim key of every bounty removed.</summary>
    public static int RemoveBountiesOnPlayer(string? playerName, ICollection<string>? claimKeys)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return 0;
        // The old unmarked bounties require an NPC roster lookup. Do that
        // outside the list lock, and only purge those same quest instances.
        var matches = new HashSet<Quest>(GetAllQuests(includeCompleted: true)
            .Where(q => IsBountyOnPlayer(q.Initiator, q.TitleKey, q.TargetNPCName, q.IsPlayerBounty, playerName)),
            ReferenceEqualityComparer.Instance);
        if (matches.Count == 0) return 0;
        var removed = new List<Quest>();
        int count = RemoveQuests(q =>
        {
            if (!matches.Contains(q)) return false;
            removed.Add(q);
            return true;
        });
        if (claimKeys != null)
            foreach (var quest in removed) claimKeys.Add(BountyClaimKey(quest));
        return count;
    }

    /// <summary>
    /// v1.1.11: a Crown bounty posted on a PLAYER (PostBountyOnPlayer), not one on an NPC of the same name.
    /// NPC bounties always carry a TitleKey; player bounties never have (review: a character named after an
    /// NPC removed a bounty on that NPC).
    /// </summary>
    public static bool IsBountyOnPlayer(string? initiator, string? titleKey, string? target, bool isPlayerBounty, string playerName)
    {
        if (initiator != KING_BOUNTY_INITIATOR || string.IsNullOrEmpty(target) || !target.Equals(playerName, StringComparison.OrdinalIgnoreCase))
            return false;
        if (isPlayerBounty) return true;   // marked since v1.1.11
        // A bounty from before the mark: NPC bounties then could lack a TitleKey too, so it counts as a
        // player's only when the NPC roster is complete and no NPC carries the name (review).
        var spawner = NPCSpawnSystem.Instance;
        return string.IsNullOrEmpty(titleKey) && spawner != null && spawner.IsRosterTrustworthy && !IsNPCName(playerName);
    }

    /// <summary>v1.1.11: whether an NPC in the world carries this name.</summary>
    public static bool IsNPCName(string name) =>
        NPCSpawnSystem.Instance?.ActiveNPCs?.ToList().Any(n => n != null &&
            (string.Equals(n.Name2, name, StringComparison.OrdinalIgnoreCase) || string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))) == true;

    /// <summary>
    /// v0.65.0: drop any quest claimed by / offered to playerName whose Id is NOT
    /// in keepIds. Run AFTER MergeWorldQuests during load to close the
    /// re-injection window: MergePlayerQuests purges the dead character's quests
    /// from questDatabase, but MergeWorldQuests then re-adds claimed quests from a
    /// possibly-stale world_state mirror (a permadied character's claimed quests
    /// linger there until the permadeath push lands / for pre-fix permadeaths).
    /// This reasserts that the loading player's claimed set equals exactly their
    /// own save. Returns the number of stale quests removed.
    /// </summary>
    public static int ReconcilePlayerQuests(string playerName, HashSet<string> keepIds)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return 0;
        keepIds ??= new HashSet<string>();
        bool MatchesName(string? field) =>
            !string.IsNullOrEmpty(field) &&
            string.Equals(field, playerName, StringComparison.OrdinalIgnoreCase);
        return RemoveQuests(q =>
            (MatchesName(q.Occupier) || MatchesName(q.OfferedTo)) &&
            !keepIds.Contains(q.Id));
    }

    public static void MergePlayerQuests(string playerName, List<QuestData> savedQuests)
    {
        lock (questListLock) MergePlayerQuestsLocked(playerName, savedQuests);
    }

    private static void MergePlayerQuestsLocked(string playerName, List<QuestData> savedQuests)
    {
        // 1.3.10: in the MUD the world reset aged this player's quests in the shared list while they were away, and
        // failed the ones whose time ran out (with mail). The save holds the days from the last save, so the shared
        // copy's days are kept, and a quest the world failed is not handed back.
        var shared = new Dictionary<string, Quest>();
        if (WorldResetAgesQuests && savedQuests != null)
            foreach (var q in questDatabase)
                if (!string.IsNullOrEmpty(q.Id) && savedQuests.Any(s => s.Id == q.Id)) shared[q.Id] = q;

        // Remove only THIS player's quests from the shared database
        questDatabase.RemoveAll(q =>
            string.Equals(q.Occupier, playerName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(q.OfferedTo, playerName, StringComparison.OrdinalIgnoreCase));

        if (savedQuests == null || savedQuests.Count == 0)
            return;

        // Add back this player's quests from their save data
        foreach (var questData in savedQuests)
        {
            var quest = new Quest
            {
                Id = questData.Id,
                Title = questData.Title,
                Initiator = questData.Initiator,
                Comment = questData.Comment,
                TitleKey = questData.TitleKey ?? "",
                TitleArgs = questData.TitleArgs != null ? new List<string>(questData.TitleArgs) : new List<string>(),
                CommentKey = questData.CommentKey ?? "",
                CommentArgs = questData.CommentArgs != null ? new List<string>(questData.CommentArgs) : new List<string>(),
                InitiatorKey = questData.InitiatorKey ?? "",
                Date = questData.StartTime,
                QuestType = (QuestType)questData.QuestType,
                QuestTarget = (QuestTarget)questData.QuestTarget,
                Difficulty = (byte)questData.Difficulty,
                Occupier = questData.Occupier,
                OccupiedDays = questData.OccupiedDays,
                DaysToComplete = questData.DaysToComplete,
                MinLevel = questData.MinLevel,
                MaxLevel = questData.MaxLevel,
                Reward = (byte)questData.Reward,
                RewardType = (QuestRewardType)questData.RewardType,
                Penalty = (byte)questData.Penalty,
                PenaltyType = (QuestRewardType)questData.PenaltyType,
                OfferedTo = questData.OfferedTo,
                Forced = questData.Forced,
                TargetNPCName = questData.TargetNPCName ?? "",
                IsPlayerBounty = questData.IsPlayerBounty,
                BountyGold = questData.BountyGold,   // v1.1.11
                Deleted = questData.Status == QuestStatus.Completed || questData.Status == QuestStatus.Failed || questData.Status == QuestStatus.Abandoned,
                IsAbandoned = questData.Status == QuestStatus.Abandoned,
                // v0.62.x Phase 4 (Mercenary board): restore faction-issued freelance contract fields.
                // -1 sentinel in QuestData.IssuingFaction maps back to null Faction?.
                IsMercContract = questData.IsMercContract,
                IssuingFaction = questData.IssuingFaction >= 0
                    ? (UsurperRemake.Systems.Faction?)questData.IssuingFaction
                    : null,
                MercContractTier = questData.MercContractTier > 0 ? questData.MercContractTier : 1
            };

            if (shared.TryGetValue(quest.Id, out var sharedCopy) && !quest.Deleted)
            {
                if (sharedCopy.Deleted) continue;   // 1.3.10: failed (or ended) by the world while away
                quest.OccupiedDays = Math.Max(quest.OccupiedDays, sharedCopy.OccupiedDays);
            }
            else if (WorldResetAgesQuests && !quest.Deleted && IsEndedByWorld(quest.Id))
                continue;   // 1.3.11 (K4): the world failed it before a server restart, which emptied the shared list

            foreach (var objData in questData.Objectives)
            {
                quest.Objectives.Add(RestoreObjective(quest, objData));
            }

            foreach (var monsterData in questData.Monsters)
            {
                quest.Monsters.Add(new QuestMonster(
                    monsterData.MonsterType,
                    monsterData.Count,
                    monsterData.MonsterName
                ));
            }

            questDatabase.Add(quest);
        }
    }

    /// <summary>
    /// Clear all quests (for testing or new game)
    /// </summary>
    public static void ClearAllQuests()
    {
        lock (questListLock) questDatabase.Clear();
        // GD.Print("[QuestSystem] Quest database cleared");
    }

    #region Quest Progress Tracking

    /// <summary>
    /// Update quest progress when a monster is killed
    /// Call this from CombatEngine after monster defeat
    /// </summary>
    /// <summary>
    /// v0.62.x Phase 4 (Mercenary board): increment ExploreRooms objectives by 1 when the player
    /// enters a NEW dungeon room. Called once per first-time room entry from `DungeonLocation.MoveToRoom`
    /// (the `targetRoom.IsExplored = true` branch). Auto-completes shadows_fence_run / faith etc. once
    /// the running total of new rooms hits the contract's required count -- so the contract's `RequiredProgress`
    /// is a NEW-rooms-count, not a current-floor-rooms-count. Cheap: bounded by playerQuests count.
    /// </summary>
    public static void OnRoomExplored(Character player)
    {
        if (player == null) return;
        var playerQuests = GetPlayerQuests(player.Name2);
        foreach (var quest in playerQuests)
        {
            quest.UpdateObjectiveProgress(QuestObjectiveType.ExploreRooms, 1);
        }
    }

    /// <summary>
    /// v0.62.x Phase 4 (Mercenary board): increment VisitLocation objectives that match this location
    /// when the player enters it. Called once per location entry from `BaseLocation.EnterLocation`.
    /// Matches case-insensitively against the location's enum name (e.g. "DarkAlley", "Prison") that
    /// merc contracts set as `objective.TargetId`. Auto-completes shadows_fence_run / shadows_jailbreak
    /// on first visit after claiming. Cheap: bounded by playerQuests count.
    /// </summary>
    public static void OnLocationVisited(Character player, GameLocation location)
    {
        if (player == null) return;
        string locId = location.ToString();
        var playerQuests = GetPlayerQuests(player.Name2);
        foreach (var quest in playerQuests)
        {
            // UpdateObjectiveProgress matches TargetId case-insensitively; merc contracts use the
            // bare enum string (e.g. "DarkAlley"). Use a targetId-specific increment so a contract
            // requiring "Prison" doesn't tick when the player visits "DarkAlley".
            quest.UpdateObjectiveProgress(QuestObjectiveType.VisitLocation, 1, locId);
        }
    }

    /// <summary>
    /// 1.3.2: the bandits a player can meet, both in the wilderness. The Sellsword contract "Bandits on the Trade
    /// Road" stores the target "Bandit", which no monster is named; a kill of either counts for that target.
    /// </summary>
    internal static readonly string[] BanditMonsters = { "Bandit Scout", "Mountain Bandit" };
    internal const string BanditTargetId = "bandit";

    /// <summary>
    /// 1.3.10: whether bandits are about for this player: the player holds a quest with a bandit kill objective (the
    /// Sellsword contract "Bandits on the Trade Road", until it is turned in or ends) or a Bandit Raid runs. The
    /// wilderness then meets its bandits 3 times as often (WildernessData.PickMonsterName).
    /// </summary>
    internal static bool BanditsAbout(Character? player)
    {
        if (WorldEventSystem.Instance.GetActiveEvents().Any(e => e.Type == WorldEventSystem.EventType.BanditRaid))
            return true;
        if (player == null) return false;
        return GetPlayerQuests(player.Name2).Any(q => q.Objectives.Any(o => o.ObjectiveType == QuestObjectiveType.KillSpecificMonster
            && string.Equals(o.TargetId, BanditTargetId, StringComparison.OrdinalIgnoreCase)));
    }

    public static void OnMonsterKilled(Character player, string monsterName, bool isBoss = false, string tierName = "", bool isMiniBoss = false)
    {
        bool isBandit = BanditMonsters.Any(b => string.Equals(b, monsterName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(b, tierName, StringComparison.OrdinalIgnoreCase));
        var playerQuests = GetPlayerQuests(player.Name2);
        string nameId = monsterName.ToLower().Replace(" ", "_");
        // TierName is the base monster type (e.g. "Zombie") even for champion variants ("Zombie Champion")
        string tierId = !string.IsNullOrEmpty(tierName) ? tierName.ToLower().Replace(" ", "_") : "";
        if (tierId == "mire_zombie") tierId = "zombie";   // 1.3.10: the swamp's Mire Zombie counts as a zombie

        foreach (var quest in playerQuests)
        {
            // Update kill monster objectives
            quest.UpdateObjectiveProgress(QuestObjectiveType.KillMonsters, 1);
            // The kill counts for an objective that names the monster or its base tier (champion and boss
            // variants count for their tier). One kill ticks each objective once, also one with no target.
            quest.UpdateObjectiveProgress(QuestObjectiveType.KillSpecificMonster, 1, nameId, tierId);
            // An objective naming "bandit" matched neither id above (the bandits' ids are their own names), so this
            // ticks it once and ticks nothing twice.
            if (isBandit)
                quest.UpdateTargetedObjectiveProgress(QuestObjectiveType.KillSpecificMonster, 1, BanditTargetId);

            // Update boss kill objectives
            if (isBoss)
            {
                quest.UpdateObjectiveProgress(QuestObjectiveType.KillBoss, 1, nameId, tierId);
            }
            else if (isMiniBoss)
            {
                // A champion (mini-boss) counts only for a boss objective that names its tier, such as the
                // board quest for that tier's champion. A boss objective with no target needs a floor boss.
                quest.UpdateTargetedObjectiveProgress(QuestObjectiveType.KillBoss, 1, tierId);
            }
        }
    }

    /// <summary>
    /// Update quest progress when player reaches a dungeon floor
    /// Call this from DungeonLocation when entering a floor
    /// </summary>
    public static void OnDungeonFloorReached(Character player, int floorNumber, bool beginVisit = false)
    {
        var playerQuests = GetPlayerQuests(player.Name2);

        foreach (var quest in playerQuests)
        {
            // Update floor objectives - set progress to floor number reached
            foreach (var objective in quest.Objectives.Where(o =>
                o.ObjectiveType == QuestObjectiveType.ReachDungeonFloor && !o.IsComplete))
            {
                if (quest.QuestTarget == QuestTarget.SurviveDungeon)
                {
                    // A different leader can be many floors away from the personal resume point.
                    if (beginVisit) objective.TargetId = floorNumber.ToString();
                    else CountFloorsDescended(objective, floorNumber);
                    continue;
                }
                if (floorNumber >= objective.RequiredProgress)
                {
                    objective.CurrentProgress = objective.RequiredProgress;
                }
                else if (floorNumber > objective.CurrentProgress)
                {
                    objective.CurrentProgress = floorNumber;
                }
            }

        }
    }

    /// <summary>
    /// 1.3.10: a board "Survive N floors" quest counts the floors the player goes down after taking it. It was met
    /// the first time the player stood on floor N or deeper, so a deep player met it on entering the dungeon. The
    /// objective's TargetId holds the last floor the player stood on (empty until the first floor after the claim,
    /// which only sets it); each step deeper than that floor counts.
    /// </summary>
    internal static void CountFloorsDescended(QuestObjective objective, int floorNumber)
    {
        if (int.TryParse(objective.TargetId, out int lastFloor) && floorNumber > lastFloor)
            objective.CurrentProgress = Math.Min(objective.RequiredProgress, objective.CurrentProgress + (floorNumber - lastFloor));
        objective.TargetId = floorNumber.ToString();
    }

    // A contract for one named floor can be checked off before departure.
    // Leave counted objectives on the exit event so a clear never counts twice.
    internal static void OnLastMonsterRoomWon(Character player, int floorNumber)
    {
        string target = floorNumber.ToString();
        foreach (var quest in GetPlayerQuests(player.Name2))
        {
            foreach (var objective in quest.Objectives)
            {
                if (objective.ObjectiveType == QuestObjectiveType.ClearDungeonFloor &&
                    objective.TargetId == target && objective.RequiredProgress == 1 && !objective.IsComplete)
                    objective.CurrentProgress = 1;
            }
        }
    }

    /// <summary>
    /// Update quest progress when a dungeon floor is fully cleared (all monsters defeated)
    /// Call this from DungeonLocation when IsFloorCleared() becomes true
    /// </summary>
    public static void OnDungeonFloorCleared(Character player, int floorNumber)
    {
        var playerQuests = GetPlayerQuests(player.Name2);

        foreach (var quest in playerQuests)
        {
            quest.UpdateObjectiveProgress(QuestObjectiveType.ClearDungeonFloor, 1, floorNumber.ToString());
        }
    }

    /// <summary>
    /// v1.1.11: a Crown bounty posted on a player is paid to whoever beats that player in a duel (the arena,
    /// a sleeping player at the Inn or Dormitory, the Dark Alley, the throne). Nothing paid it before. The
    /// bounty is claimed under the payout lock before it is paid, so it is paid once; a player never
    /// collects the bounty on themselves. Returns the bounties paid, for the caller to show and persist.
    /// </summary>
    public static List<Quest> CollectBountiesOnPlayer(Character winner, Character loser)
    {
        var names = new[] { loser.Name2, loser.DisplayName }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (winner == null || names.Count == 0) return new List<Quest>();
        if (!loser.IsLoadedPlayer) return new List<Quest>();   // v1.1.11: a hired guard or echo named like a player
        // v1.1.11: a married display name another player also uses ("Bob Smith") names their bounty, not the loser's
        if (SaveSystem.Instance?.Backend is SqlSaveBackend sqlNames)
            names = names.Where(n => n.Equals(loser.Name2, StringComparison.OrdinalIgnoreCase) || !sqlNames.IsNameUsedByAnotherCharacter(n, loser.Name2)).ToList();
        if (names.Count == 0) return new List<Quest>();
        // v1.1.11: never the winner's own bounty; the winner is known by Name2, a married display name is cosmetic
        if (ReferenceEquals(winner, loser) || string.Equals(winner.Name2, loser.Name2, StringComparison.OrdinalIgnoreCase))
            return new List<Quest>();
        names = names.Where(n => !n.Equals(winner.Name2, StringComparison.OrdinalIgnoreCase)).ToList();
        if (names.Count == 0) return new List<Quest>();

        List<Quest> claimed;
        lock (_bountyPayoutLock)
        {
            // v1.1.14: a bounty from before the IsPlayerBounty mark is the player's too, by the same test the
            // delete purge uses (IsBountyOnPlayer: no TitleKey, a complete roster, no NPC of that name)
            claimed = GetAllQuests(includeCompleted: true).Where(q => !q.Deleted &&
                names.Any(n => IsBountyOnPlayer(q.Initiator, q.TitleKey, q.TargetNPCName, q.IsPlayerBounty, n))).ToList();
            // v1.1.11: another process may hold the same bounty; only the one whose DB claim lands pays it.
            // A bounty claimed elsewhere is marked Deleted here too, unpaid.
            var found = claimed;
            var outcome = found.Select(q => (Quest: q, Claim: ClaimAcrossProcesses(q, winner.Name2))).ToList();
            claimed = outcome.Where(o => o.Claim == true).Select(o => o.Quest).ToList();
            foreach (var o in outcome) if (o.Claim != null) o.Quest.Deleted = true;   // a failed claim write leaves it unpaid and open
            foreach (var q in claimed) { q.Occupier = winner.Name2; q.OccupiedDays = 1; }
        }

        foreach (var bounty in claimed)
        {
            long reward = DefeatPayout(bounty);
            reward = GodBoonSystem.BountyReward(winner, reward);   // 1.2.0 Temple gods piece 2: Judicar's boon
            winner.Gold += reward;
            long xpReward = TeamHQBonus.ApplyXP(winner, Math.Max(winner.Level * 50, reward / 5));
            winner.Experience += xpReward;
            DebugLogger.Instance.LogInfo("GOLD", $"PLAYER BOUNTY: {winner.DisplayName} +{reward:N0}g for the bounty on {bounty.TargetNPCName}");
            winner.Statistics.RecordBountyComplete();
            NewsSystem.Instance?.Newsy(true, Loc.Get("quest.bounty_collected_news", winner.Name2, bounty.TargetNPCName, reward));
        }
        if (claimed.Count > 0) GodDeedSystem.Record(winner, GodAct.BountyCollected);   // 1.2.0 Temple gods: Law deed
        return claimed;
    }

    public static long BountyReward(Quest q) => q.BountyGold > 0 ? q.BountyGold : Math.Max(500, q.Reward * 100L);

    /// <summary>
    /// 1.3.10: the gold a quest with a named target pays when the target is beaten (AutoCompleteBountyForNPC and
    /// CollectBountiesOnPlayer), before a god's boon: the posted gold, else the stored reward times 100, else 500.
    /// The bounty board shows it (Quest.GetRewardDescription).
    /// </summary>
    public static long DefeatPayout(Quest q)
    {
        long reward = q.BountyGold > 0 ? q.BountyGold : q.Reward * 100L;
        return reward > 0 ? reward : 500;
    }

    /// <summary>
    /// v1.1.11: a player beat an NPC, by any route: a street fight, a duel, the pit, the Inn challenge,
    /// or sparing one who surrendered. Pays any bounty on the NPC and records the Defeat objective.
    /// Only the street fights did this, so a WANTED target beaten anywhere else stayed at 0/1
    /// (player report). Returns the bounty paid.
    /// </summary>
    public static long RecordNPCDefeat(Character player, NPC npc, bool killed)
    {
        if (player == null || npc == null) return 0;
        // a target beaten but left alive does not meet an assassination contract (Codex review)
        long bounty = AutoCompleteBountyForNPC(player, npc.Name ?? npc.Name2 ?? "", includeKillContracts: killed);
        OnNPCDefeated(player, npc, killed);
        return bounty;
    }

    /// <summary>
    /// Update quest progress when player defeats an NPC (bounty system)
    /// Call this from StreetEncounterSystem and BaseLocation.ChallengeNPC when NPC is killed
    /// </summary>
    public static void OnNPCDefeated(Character player, NPC defeatedNPC, bool killed = true)
    {
        if (player == null || defeatedNPC == null) return;

        string npcName = defeatedNPC.Name ?? defeatedNPC.Name2 ?? "";
        string npcNameLower = npcName.ToLower().Replace(" ", "_");

        // First, update any claimed quests for this player
        var playerQuests = GetPlayerQuests(player.Name2);
        foreach (var quest in playerQuests)
        {
            // v1.1.11: a target beaten and left alive does not meet an assassination contract, not even
            // for a manual turn-in (review)
            if (!killed && quest.QuestTarget == QuestTarget.Assassin) continue;
            if (quest.IsPlayerBounty) continue;   // v1.1.11: a bounty on a player, not on this NPC

            // Check if this quest is a bounty targeting this specific NPC
            if (!string.IsNullOrEmpty(quest.TargetNPCName))
            {
                string targetLower = quest.TargetNPCName.ToLower().Replace(" ", "_");
                if (targetLower == npcNameLower || quest.TargetNPCName.Equals(npcName, StringComparison.OrdinalIgnoreCase))
                {
                    // Mark the quest as having activity (for legacy validation)
                    quest.OccupiedDays = Math.Max(1, quest.OccupiedDays);
                }
            }

            // NPC defeat objectives, a bounty's own included: one defeat ticks each objective once
            quest.UpdateObjectiveProgress(QuestObjectiveType.DefeatNPC, 1, npcName);
        }

        // Note: AutoCompleteBountyForNPC should be called by the combat system
        // to show immediate feedback to the player. We just refresh the bounty board here.
        RefreshKingBounties();
    }

    /// <summary>
    /// Auto-complete unclaimed bounties when player kills the target NPC
    /// Gives immediate reward without needing to claim first
    /// Returns the total bounty reward collected (0 if no bounties matched)
    /// </summary>
    // v1.1.11: two sessions beating the same target at once each found the bounty before either marked
    // it done, and both were paid (Codex review). Finding and marking now happen under one lock.
    private static readonly object _bountyPayoutLock = new();

    /// <summary>
    /// v1.1.11: the one-time claim in the shared database, taken before any payout. The in-process lock
    /// covers one process; separate door and world-sim processes each hold their own copy of the bounty.
    /// Without an SQL backend (offline, file saves) the lock is enough. A quest with no id cannot be
    /// claimed by id and is claimed under a key built from its fields (BountyClaimKey).
    /// True: claimed here. False: claimed elsewhere. Null: the claim could not be written (a busy database).
    /// </summary>
    internal static bool? ClaimAcrossProcesses(Quest q, string claimer)
    {
        if (SaveSystem.Instance?.Backend is not SqlSaveBackend sql) return true;
        return sql.TryClaimBountyOrFail(BountyClaimKey(q), claimer);
    }

    /// <summary>
    /// v1.1.11: the key a bounty is claimed under: its id, or for a quest saved without one, "legacy:" and a
    /// SHA-256 of its initiator, target and title, the same in every process that loaded the quest.
    /// </summary>
    internal static string BountyClaimKey(Quest q) => BountyClaimKey(q.Id, q.Initiator, q.TargetNPCName, q.Title);

    /// <summary>v1.1.11: the same key for a stored quest, so the shared record is matched as the claim was.</summary>
    internal static string BountyClaimKey(QuestData q) => BountyClaimKey(q.Id, q.Initiator, q.TargetNPCName, q.Title);

    /// <summary>v1.1.11: the claim key from the fields both quest forms carry.</summary>
    internal static string BountyClaimKey(string? id, string? initiator, string? targetName, string? title)
    {
        if (!string.IsNullOrEmpty(id)) return id!;
        string basis = (initiator ?? "") + "|" + (targetName ?? "") + "|" + (title ?? "");
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(basis));
        return "legacy:" + Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// 1.3.10: a quest claimed by, or offered only to, a player other than this one. Beating its target does not
    /// pay this player or take the quest from its holder.
    /// </summary>
    internal static bool HeldByAnother(Quest q, string? playerName)
    {
        bool Other(string? who) => !string.IsNullOrEmpty(who) && !string.Equals(who, playerName, StringComparison.OrdinalIgnoreCase);
        return Other(q.Occupier) || (Other(q.OfferedTo) && !q.Forced);
    }

    public static long AutoCompleteBountyForNPC(Character player, string npcName, bool includeKillContracts = true)
    {
        if (string.IsNullOrEmpty(npcName)) return 0;

        long totalReward = 0;
        List<Quest> matchingBounties;

        lock (_bountyPayoutLock)
        {
        // Find ALL bounties targeting this NPC (claimed or unclaimed)
        matchingBounties = GetAllQuests(includeCompleted: true).Where(q =>
            !q.Deleted &&
            !string.IsNullOrEmpty(q.TargetNPCName) &&
            q.TargetNPCName.Equals(npcName, StringComparison.OrdinalIgnoreCase) &&
            !q.IsPlayerBounty &&   // v1.1.11: beating an NPC never pays a bounty on a player of that name (review)
            (includeKillContracts || q.QuestTarget != QuestTarget.Assassin) &&
            !HeldByAnother(q, player?.Name2)   // 1.3.10: another player's claimed (or offered) quest stays theirs
        ).ToList();
        // v1.1.11: another process may hold the same bounty; only the one whose DB claim lands pays it.
        // A bounty claimed elsewhere is marked Deleted here too, unpaid.
        var found = matchingBounties;
        var outcome = found.Select(q => (Quest: q, Claim: ClaimAcrossProcesses(q, player?.Name2 ?? ""))).ToList();
        matchingBounties = outcome.Where(o => o.Claim == true).Select(o => o.Quest).ToList();
        foreach (var o in outcome) if (o.Claim != null) o.Quest.Deleted = true;   // a failed claim write leaves it open
        }

        foreach (var bounty in matchingBounties)
        {
            // Calculate reward — use BountyGold if set (king bounties), else legacy byte Reward
            long reward = DefeatPayout(bounty);
            if (player != null) reward = GodBoonSystem.BountyReward(player, reward);   // 1.2.0 Temple gods piece 2: Judicar's boon

            // Give player the reward immediately
            player.Gold += reward;
            DebugLogger.Instance.LogInfo("GOLD", $"BOUNTY REWARD: {player.DisplayName} +{reward:N0}g for bounty on {npcName} (gold now {player.Gold:N0})");
            long xpReward = Math.Max(player.Level * 50, reward / 5); // XP scales with player level and bounty
            xpReward = TeamHQBonus.ApplyXP(player, xpReward); // v1.1.11: Team HQ Training, the kill paid it
            player.Experience += xpReward;
            totalReward += reward;

            // Mark bounty as completed
            bounty.Deleted = true;
            bounty.Occupier = player.Name2;
            bounty.OccupiedDays = 1;

            // Update statistics
            player.Statistics.RecordBountyComplete();

            // Announce the bounty completion
            NewsSystem.Instance?.Newsy(true, Loc.Get("quest.bounty_collected_news", player.Name2, npcName, reward));

            // GD.Print($"[QuestSystem] Auto-completed bounty on {npcName} for {player.Name2}, reward: {reward} gold");
        }
        if (matchingBounties.Count > 0) GodDeedSystem.Record(player, GodAct.BountyCollected);   // 1.2.0 Temple gods: Law deed

        return totalReward;
    }

    /// <summary>
    /// Check if a player has an active bounty/contract for a specific NPC.
    /// Returns the initiator string (e.g. "The Crown", "The Shadows", "Bounty Board")
    /// or null if no matching bounty exists. Used by blood price system to determine
    /// whether a kill is justified (Crown/King bounty) or a paid hit (Shadows contract).
    /// </summary>
    public static string? GetActiveBountyInitiator(string playerName, string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return null;

        // Check claimed quests first (player accepted the bounty)
        var quests = GetAllQuests(includeCompleted: true);
        var claimed = quests.FirstOrDefault(q =>
            !q.Deleted &&
            !string.IsNullOrEmpty(q.TargetNPCName) &&
            q.TargetNPCName.Equals(npcName, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(q.Occupier) &&
            q.Occupier.Equals(playerName, StringComparison.OrdinalIgnoreCase) &&
            (q.QuestTarget == QuestTarget.DefeatNPC || q.QuestTarget == QuestTarget.Assassin));

        if (claimed != null) return claimed.Initiator;

        // Also check unclaimed bounties (auto-complete path)
        var unclaimed = quests.FirstOrDefault(q =>
            !q.Deleted &&
            !string.IsNullOrEmpty(q.TargetNPCName) &&
            q.TargetNPCName.Equals(npcName, StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrEmpty(q.Occupier) &&
            (q.QuestTarget == QuestTarget.DefeatNPC || q.QuestTarget == QuestTarget.Assassin));

        return unclaimed?.Initiator;
    }

    /// <summary>
    /// Remove all bounties targeting a specific NPC (when they die) and refresh the bounty board
    /// </summary>
    private static void RemoveBountiesForDeadNPC(string npcName)
    {
        if (string.IsNullOrEmpty(npcName)) return;

        // Find and remove unclaimed bounties targeting this NPC
        var bountiesRemoved = RemoveQuests(q =>
            !string.IsNullOrEmpty(q.TargetNPCName) &&
            q.TargetNPCName.Equals(npcName, StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrEmpty(q.Occupier) && // Only remove unclaimed bounties
            !q.Deleted);

        // If we removed any bounties, spawn replacements
        if (bountiesRemoved > 0)
        {
            // GD.Print($"[QuestSystem] Removed {bountiesRemoved} bounties for dead NPC: {npcName}");
            RefreshKingBounties();
        }
    }

    /// <summary>
    /// Update quest progress when gold is collected
    /// </summary>
    public static void OnGoldCollected(Character player, long amount)
    {
        var playerQuests = GetPlayerQuests(player.Name2);

        foreach (var quest in playerQuests)
        {
            quest.UpdateObjectiveProgress(QuestObjectiveType.CollectGold, (int)Math.Min(amount, int.MaxValue));
        }
    }

    /// <summary>
    /// Check if player has any completed quests ready to turn in
    /// </summary>
    public static List<Quest> GetCompletedQuests(Character player)
    {
        var playerQuests = GetPlayerQuests(player.Name2);
        return playerQuests.Where(q => q.AreAllObjectivesComplete()).ToList();
    }

    /// <summary>
    /// Get quest progress summary for display
    /// </summary>
    public static string GetQuestProgressSummary(Quest quest)
    {
        if (quest.Objectives.Count == 0)
        {
            return Loc.Get("quest.no_tracked_objectives");
        }

        var completed = quest.Objectives.Count(o => o.IsComplete && !o.IsOptional);
        var required = quest.Objectives.Count(o => !o.IsOptional);
        var optional = quest.Objectives.Count(o => o.IsOptional && o.IsComplete);
        var totalOptional = quest.Objectives.Count(o => o.IsOptional);

        var summary = Loc.Get("quest.progress_summary", completed, required);
        if (totalOptional > 0)
        {
            summary += Loc.Get("quest.progress_summary_bonus", optional, totalOptional);
        }

        return summary;
    }

    #endregion

    #region Starter Quests

    /// <summary>
    /// Initialize starter quests for new games or when quest board is empty
    /// Creates a variety of quests appropriate for different player levels
    /// </summary>
    public static void InitializeStarterQuests()
    {
        // Don't add starter quests that already exist in the database (by stable ID).
        // This prevents the QuestDeleted bug in MUD mode where quests got new IDs
        // each time they were regenerated, invalidating cached quest references.

        // Beginner quests (levels 1-15)
        // Note: First arg is stable ID key (never changes), display title comes from Loc
        CreateStarterQuest("Wolf Pack", "quest.starter.wolf_pack", "quest.starter.wolf_pack_desc",
            QuestTarget.Monster, 1, 1, 15,
            new[] { ("Wolf", 5), ("Dire Wolf", 2) });

        CreateStarterQuest("The Goblin Menace", "quest.starter.goblin_menace", "quest.starter.goblin_menace_desc",
            QuestTarget.Monster, 1, 1, 15,
            new[] { ("Goblin", 4), ("Hobgoblin", 2) });

        CreateStarterQuest("Undead Rising", "quest.starter.undead_rising", "quest.starter.undead_rising_desc",
            QuestTarget.Monster, 2, 5, 20,
            new[] { ("Zombie", 5), ("Ghoul", 2) });

        // Intermediate quests (levels 10-35)
        CreateStarterQuest("The Orc Warlord", "quest.starter.orc_warlord", "quest.starter.orc_warlord_desc",
            QuestTarget.Monster, 2, 10, 35,
            new[] { ("Orc", 6), ("Orc Warrior", 3), ("Orc Berserker", 1) });

        CreateStarterQuest("Troll Hunt", "quest.starter.troll_hunt", "quest.starter.troll_hunt_desc",
            QuestTarget.Monster, 2, 15, 40,
            new[] { ("Ogre", 3), ("Troll", 2) });

        CreateStarterQuest("Dungeon Delve", "quest.starter.dungeon_delve", "quest.starter.dungeon_delve_desc",
            QuestTarget.ReachFloor, 2, 10, 40,
            floorTarget: 10);

        // Advanced quests (levels 20-55)
        CreateStarterQuest("Dragon Hunt", "quest.starter.dragon_hunt", "quest.starter.dragon_hunt_desc",
            QuestTarget.Monster, 3, 20, 55,
            new[] { ("Drake", 3), ("Wyvern", 1) });

        CreateStarterQuest("Deep Descent", "quest.starter.deep_descent", "quest.starter.deep_descent_desc",
            QuestTarget.ReachFloor, 3, 20, 60,
            floorTarget: 25);

        CreateStarterQuest("Deep Exploration", "quest.starter.deep_exploration", "quest.starter.deep_exploration_desc",
            QuestTarget.ReachFloor, 3, 10, 40,
            floorTarget: 15);

        // Expert quests (levels 50+)
        CreateStarterQuest("The Lich King", "quest.starter.lich_king", "quest.starter.lich_king_desc",
            QuestTarget.Monster, 4, 50, 100,
            new[] { ("Lich", 1), ("Wraith", 4), ("Shade", 3) });

        CreateStarterQuest("Abyssal Expedition", "quest.starter.abyssal_expedition", "quest.starter.abyssal_expedition_desc",
            QuestTarget.ReachFloor, 4, 35, 100,
            floorTarget: 50);

        // GD.Print($"[QuestSystem] Created {questDatabase.Count} starter quests");
    }

    /// <summary>
    /// Helper to create a starter quest
    /// </summary>
    private static void CreateStarterQuest(string stableKey, string titleKey, string descKey,
        QuestTarget target, byte difficulty, int minLevel, int maxLevel,
        (string name, int count)[]? monsters = null, int floorTarget = 0)
    {
        // Use deterministic ID based on stable key so starter quests survive
        // the remove/recreate cycle in MUD mode without changing IDs
        string stableId = "STARTER_" + stableKey.ToUpper().Replace(" ", "_");

        // v0.61.3: if this starter quest already exists, back-populate its
        // localization keys when they're missing. Saves from before v0.61.3
        // have the keys empty even though the keys themselves match what
        // CreateStarterQuest would generate now. Skip the rest of the work
        // (don't reset progress / occupier / objectives) since the quest is
        // already in the DB.
        var existing = GetQuestById(stableId);
        if (existing != null)
        {
            if (string.IsNullOrEmpty(existing.TitleKey)) existing.TitleKey = titleKey;
            if (string.IsNullOrEmpty(existing.CommentKey)) existing.CommentKey = descKey;
            if (string.IsNullOrEmpty(existing.InitiatorKey)) existing.InitiatorKey = "quest.initiator.royal_council";
            return;
        }

        // v0.61.3: store both the rendered (English fallback) text AND the
        // localization keys. Display sites prefer the keys via GetDisplayTitle
        // / GetDisplayComment so each viewer sees the quest in their own
        // session language. Pre-fix, the rendered text was locked to whatever
        // language the bootstrap process happened in -- usually English since
        // bootstrap runs before any player session attaches a language.
        var quest = new Quest
        {
            Title = Loc.Get(titleKey),
            TitleKey = titleKey,
            Initiator = Loc.Get("quest.initiator.royal_council"),
            InitiatorKey = "quest.initiator.royal_council",
            QuestType = QuestType.SingleQuest,
            QuestTarget = target,
            Difficulty = difficulty,
            Comment = Loc.Get(descKey),
            CommentKey = descKey,
            Date = DateTime.Now,
            MinLevel = minLevel,
            MaxLevel = maxLevel,
            DaysToComplete = 14 // Generous time limit for starter quests
        };
        // Override the auto-generated ID with our stable one
        quest.Id = stableId;

        // Add monsters if specified
        if (monsters != null)
        {
            foreach (var (name, count) in monsters)
            {
                quest.Monsters.Add(new QuestMonster(0, count, name));
            }
        }

        // Add objectives based on quest type
        if (target == QuestTarget.Monster && monsters != null)
        {
            // Create a KillSpecificMonster objective for each monster type.
            // v0.61.3: use QuestObjective.Localized so DescriptionKey + args
            // travel with the objective and translate at display time.
            foreach (var (name, count) in monsters)
            {
                string displayName = count > 1 ? GetPluralName(name) : name;
                quest.Objectives.Add(QuestObjective.Localized(
                    QuestObjectiveType.KillSpecificMonster,
                    "quest.objective.kill_count",
                    new object[] { count, displayName },
                    count,
                    name.ToLower().Replace(" ", "_"),
                    name
                ));
            }
        }
        else if (target == QuestTarget.ReachFloor && floorTarget > 0)
        {
            quest.Objectives.Add(QuestObjective.Localized(
                QuestObjectiveType.ReachDungeonFloor,
                "quest.objective.reach_floor_short",
                new object[] { floorTarget },
                floorTarget,
                "",
                $"Floor {floorTarget}"
            ));
        }
        else if (target == QuestTarget.ClearBoss)
        {
            var bossName = monsters?.FirstOrDefault().name ?? "Boss";
            quest.Objectives.Add(QuestObjective.Localized(
                QuestObjectiveType.KillBoss,
                "quest.objective.defeat_boss",
                new object[] { bossName },
                1,
                "",
                bossName
            ));
        }

        // Set rewards
        SetDefaultRewards(quest);

        AddQuestToDatabase(quest);
    }

    /// <summary>
    /// Ensure quests exist - call on game start
    /// </summary>
    public static void EnsureQuestsExist(int playerLevel = 10)
    {
        // Always call — InitializeStarterQuests handles its own
        // idempotency (removes stale unclaimed quests, skips if claimed exist)
        InitializeStarterQuests();

        // Also ensure King bounties exist
        RefreshKingBounties();

        // Also ensure equipment quests exist
        EnsureEquipmentQuestsExist(playerLevel);
    }

    /// <summary>
    /// v1.2.5: a kill objective's (or a boss quest's title's) arguments with the monster shown in the reader's
    /// language. The objective stores the monster's English name (TargetName, matched by OnMonsterKilled);
    /// an argument equal to it, or to its English plural, shows through MonsterNames. A boss quest stores its
    /// target as quest.title.champion around the English tier (in English, or in the creator's language in an
    /// older save); its tier is the objective's TargetId. Such an argument shows as the name that tier's
    /// champion has in a fight (MonsterNames.ChampionOfTier), whatever the stored text says.
    /// Every other argument shows as stored. Nothing is written back.
    /// </summary>
    internal static object[] ShowMonsterArgs(object[] args, QuestObjective? objective)
    {
        if (objective == null || args.Length == 0) return args;
        if (objective.ObjectiveType != QuestObjectiveType.KillSpecificMonster && objective.ObjectiveType != QuestObjectiveType.KillBoss)
            return args;
        string target = objective.TargetName ?? "";
        var tier = objective.ObjectiveType == QuestObjectiveType.KillBoss ? TierFromId(objective.TargetId) : null;
        var shown = (object[])args.Clone();
        for (int i = 0; i < shown.Length; i++)
        {
            if (shown[i] is not string a || a.Length == 0) continue;
            if (tier != null && Loc.LoadedLanguages.Any(lang => Loc.GetIn(lang, "quest.title.champion", tier.Value.Tier) == a))
                shown[i] = MonsterNames.ChampionOfTier(tier.Value.Tier, tier.Value.Family);
            else if (a == target && MonsterNames.KeyOf(target) != null)
                shown[i] = MonsterNames.Display(target);
            else if (target.Length > 0 && a == GetPluralName(target) && MonsterNames.KeyOf(target) != null)
                shown[i] = MonsterNames.Count(Math.Max(2, objective.RequiredProgress), target, GetPluralName);
        }
        return shown;
    }

    /// <summary>The English tier name a boss quest's TargetId was made from (tier name, lower case, spaces as
    /// underscores) and the name of the family that holds the tier, or null.</summary>
    private static (string Tier, string Family)? TierFromId(string? targetId)
    {
        if (string.IsNullOrEmpty(targetId)) return null;
        foreach (var family in MonsterFamilies.GetBuiltInFamilies())
            foreach (var t in family.Tiers)
                if (t.Name.ToLower().Replace(" ", "_") == targetId) return (t.Name, family.FamilyName);
        return null;
    }

    /// <summary>
    /// Get the plural form of a monster name using English pluralization rules.
    /// </summary>
    private static string GetPluralName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        var lower = name.ToLower();

        // Irregular plurals
        if (lower.EndsWith("wolf")) return name.Substring(0, name.Length - 1) + "ves";
        if (lower.EndsWith("thief")) return name.Substring(0, name.Length - 1) + "ves";
        if (lower.EndsWith("elf")) return name.Substring(0, name.Length - 1) + "ves";
        if (lower.EndsWith("man")) return name.Substring(0, name.Length - 2) + "en";

        // Words ending in s, x, z, ch, sh → add "es"
        if (lower.EndsWith("s") || lower.EndsWith("x") || lower.EndsWith("z") ||
            lower.EndsWith("ch") || lower.EndsWith("sh"))
            return name + "es";

        // Words ending in consonant + y → change y to ies
        if (lower.EndsWith("y") && lower.Length > 1 && !"aeiou".Contains(lower[lower.Length - 2]))
            return name.Substring(0, name.Length - 1) + "ies";

        return name + "s";
    }

    #endregion

    #region King Bounty System

    /// <summary>1.3.2: the stored (English) initiator of every Crown bounty; Quest.CalculateReward reads it.</summary>
    public const string CrownInitiator = "The Crown";
    private static string KING_BOUNTY_INITIATOR => CrownInitiator;

    /// <summary>
    /// Get all bounties posted by the King
    /// </summary>
    public static List<Quest> GetKingBounties()
    {
        return GetAllQuests(includeCompleted: true).Where(q =>
            !q.Deleted &&
            q.Initiator == KING_BOUNTY_INITIATOR
        ).ToList();
    }

    /// <summary>
    /// Generate bounties posted by the NPC King
    /// Called periodically by WorldSimulator or on game start
    /// </summary>
    public static void RefreshKingBounties()
    {
        var king = CastleLocation.GetCurrentKing();
        if (king == null) return;

        // Remove old unclaimed King bounties (older than 7 days)
        RemoveQuests(q =>
            q.Initiator == KING_BOUNTY_INITIATOR &&
            string.IsNullOrEmpty(q.Occupier) &&
            q.Date < DateTime.Now.AddDays(-7));

        // Count existing King bounties
        var existingCount = GetAllQuests(includeCompleted: true).Count(q =>
            q.Initiator == KING_BOUNTY_INITIATOR &&
            !q.Deleted);

        // King maintains 3-5 active bounties
        var targetCount = 3 + random.Next(3);

        while (existingCount < targetCount)
        {
            CreateKingBounty(king.Name);
            existingCount++;
        }

        // GD.Print($"[QuestSystem] King bounties refreshed: {existingCount} active");
    }

    /// <summary>
    /// Create a bounty from the King targeting an NPC or criminal
    /// </summary>
    private static void CreateKingBounty(string kingName)
    {
        // Get list of NPCs that already have bounties on them (avoid duplicates)
        var existingBountyTargets = GetAllQuests(includeCompleted: true)
            .Where(q => q.Initiator == KING_BOUNTY_INITIATOR && !q.Deleted && !string.IsNullOrEmpty(q.TargetNPCName))
            .Select(q => q.TargetNPCName.ToLower())
            .ToHashSet();

        // Get list of potential targets (NPCs who aren't the King, guards, story NPCs, or already have bounties)
        var potentialTargets = NPCSpawnSystem.Instance?.ActiveNPCs?
            .Where(n => n.IsAlive &&
                       !n.King &&
                       !n.IsStoryNPC &&
                       n.Level >= 5 &&
                       !existingBountyTargets.Contains((n.Name ?? n.Name2 ?? "").ToLower()))
            .ToList() ?? new List<NPC>();

        Quest bounty;

        // 70% chance to target an NPC, 30% chance for generic criminal bounty
        if (potentialTargets.Count > 0 && random.Next(100) < 70)
        {
            // Target a specific NPC
            var target = potentialTargets[random.Next(potentialTargets.Count)];
            bounty = CreateNPCBounty(target, kingName);
        }
        else
        {
            // Generic criminal bounty
            bounty = CreateGenericBounty(kingName);
        }

        if (bounty != null)
        {
            AddQuestToDatabase(bounty);
            NewsSystem.Instance?.Newsy(true, Loc.Get("quest.new_bounty_news", bounty.Title));
        }
    }

    /// <summary>
    /// Create a bounty targeting a specific NPC
    /// </summary>
    private static Quest CreateNPCBounty(NPC target, string kingName)
    {
        var crimeKeys = new[]
        {
            "quest.crime.crown_crimes",
            "quest.crime.treason",
            "quest.crime.smuggling",
            "quest.crime.treasury_theft",
            "quest.crime.disturbing_peace",
            "quest.crime.dark_sorcery",
            "quest.crime.assault_guard",
            "quest.crime.plotting_rebellion"
        };

        var crimeKey = crimeKeys[random.Next(crimeKeys.Length)];
        var crime = Loc.Get(crimeKey);  // bootstrap-language snapshot for the legacy Comment field
        var difficulty = (byte)Math.Min(4, Math.Max(1, target.Level / 15 + 1));
        var reward = target.Level * 100 * difficulty;

        var bounty = new Quest
        {
            Title = Loc.Get("quest.bounty.wanted", target.Name),
            TitleKey = "quest.bounty.wanted",
            TitleArgs = new List<string> { target.Name },
            Initiator = KING_BOUNTY_INITIATOR,
            // KING_BOUNTY_INITIATOR is a literal English string "The Crown" -- the
            // initiator-key path lets us localize it per viewer.
            InitiatorKey = "quest.initiator.the_crown",
            QuestType = QuestType.SingleQuest,
            QuestTarget = QuestTarget.DefeatNPC,
            Difficulty = difficulty,
            Comment = Loc.Get("quest.bounty.comment_npc", target.Name, crime),
            CommentKey = "quest.bounty.comment_npc",
            // Crime name is a localization key, not the target's name. Use the
            // "loc:" prefix so GetDisplayComment resolves the crime in the
            // viewer's language at render time. target.Name is a real string
            // (NPC name), no prefix needed.
            CommentArgs = new List<string> { target.Name, "loc:" + crimeKey },
            Date = DateTime.Now,
            MinLevel = Math.Max(1, target.Level - 10),
            MaxLevel = 9999,
            DaysToComplete = 14,
            Reward = (byte)Math.Min(255, reward / 100),
            RewardType = QuestRewardType.Money,
            TargetNPCName = target.Name
        };

        bounty.Objectives.Add(QuestObjective.Localized(
            QuestObjectiveType.DefeatNPC,
            "quest.objective.defeat_npc",
            new object[] { target.Name },
            1,
            target.Name,
            target.Name
        ));

        return bounty;
    }

    /// <summary>
    /// Create a generic criminal bounty (not targeting a specific NPC)
    /// </summary>
    private static Quest CreateGenericBounty(string kingName)
    {
        var bountyTypeKeys = new[]
        {
            ("quest.generic_bounty.bandit_leader", "quest.generic_bounty.bandit_leader_desc"),
            ("quest.generic_bounty.escaped_prisoner", "quest.generic_bounty.escaped_prisoner_desc"),
            ("quest.generic_bounty.cult_leader", "quest.generic_bounty.cult_leader_desc"),
            ("quest.generic_bounty.rogue_mage", "quest.generic_bounty.rogue_mage_desc"),
            ("quest.generic_bounty.orc_warlord", "quest.generic_bounty.orc_warlord_desc")
        };

        var (titleKey, descKey) = bountyTypeKeys[random.Next(bountyTypeKeys.Length)];
        var title = Loc.Get(titleKey);  // bootstrap-language snapshot for legacy Title field
        var desc = Loc.Get(descKey);
        var difficulty = (byte)(random.Next(1, 5)); // 1-4 difficulty

        var bounty = new Quest
        {
            // Title (legacy string) is rendered in bootstrap language for back-
            // compat with non-localized display sites. The display layer prefers
            // TitleKey+TitleArgs; passing "loc:<innerKey>" makes Quest.GetDisplayTitle
            // resolve the criminal-type name in the VIEWER's session language at
            // render time instead of freezing the bootstrap-language string.
            Title = Loc.Get("quest.bounty.wanted", title),
            TitleKey = "quest.bounty.wanted",
            TitleArgs = new List<string> { "loc:" + titleKey },
            Initiator = KING_BOUNTY_INITIATOR,
            InitiatorKey = "quest.initiator.the_crown",
            QuestType = QuestType.SingleQuest,
            QuestTarget = QuestTarget.Monster,
            Difficulty = difficulty,
            Comment = desc,
            CommentKey = descKey,
            Date = DateTime.Now,
            MinLevel = difficulty * 5,
            MaxLevel = 9999,
            DaysToComplete = 14
        };

        // 1.3.10: the bounty names its criminal, and killing that criminal completes it (it counted any kills before).
        // The criminal is placed on a floor when the bounty is taken (PlaceTargets).
        bounty.Objectives.Add(NamedTargetObjective(titleKey));

        SetDefaultRewards(bounty);
        bounty.Reward = (byte)Math.Min(255, bounty.Reward * 2); // King bounties pay double: Quest.CalculateReward halves it back to the base tier and doubles the gold and XP

        return bounty;
    }

    /// <summary>
    /// The King can post a bounty on the player if they commit crimes
    /// </summary>
    /// <param name="onPlayer">v1.1.11: false when the target is an NPC (a reported crime); only a bounty on a
    /// player is marked IsPlayerBounty, which NPC defeats never pay (review).</param>
    public static void PostBountyOnPlayer(string playerName, string crime, long bountyAmount, bool onPlayer = true)
    {
        var king = CastleLocation.GetCurrentKing();
        if (king == null) return;

        // Check if player already has an active bounty
        // v1.1.11: only a bounty on this PLAYER is topped up; an NPC of the same name keeps its own (review)
        var existingBounty = GetAllQuests(includeCompleted: true).FirstOrDefault(q => !q.Deleted && (onPlayer
            ? IsBountyOnPlayer(q.Initiator, q.TitleKey, q.TargetNPCName, q.IsPlayerBounty, playerName)
            : q.Initiator == KING_BOUNTY_INITIATOR && !q.IsPlayerBounty && string.Equals(q.TargetNPCName, playerName, StringComparison.OrdinalIgnoreCase)));

        if (existingBounty != null)
        {
            // Increase existing bounty
            existingBounty.BountyGold += bountyAmount;
            if (onPlayer) existingBounty.IsPlayerBounty = true;   // a legacy one is marked from now on
            existingBounty.Comment += $" {Loc.Get("quest.bounty.additional_charge", crime)}";
            NewsSystem.Instance?.Newsy(true, Loc.Get("quest.bounty_increased_news", playerName, existingBounty.BountyGold));
            return;
        }

        var bounty = new Quest
        {
            Title = Loc.Get("quest.bounty.wanted", playerName),
            Initiator = KING_BOUNTY_INITIATOR,
            QuestType = QuestType.SingleQuest,
            QuestTarget = QuestTarget.DefeatNPC,
            Difficulty = 4, // Player bounties are always hard
            Comment = Loc.Get("quest.bounty.comment_player", playerName, crime),
            Date = DateTime.Now,
            MinLevel = 1,
            MaxLevel = 9999,
            DaysToComplete = 30, // Long duration for player bounties
            BountyGold = bountyAmount,  // Actual gold amount (not limited by byte Reward)
            RewardType = QuestRewardType.Money,
            TargetNPCName = playerName,
            IsPlayerBounty = onPlayer   // v1.1.11
        };

        bounty.Objectives.Add(new QuestObjective(
            QuestObjectiveType.DefeatNPC,
            Loc.Get("quest.objective.defeat_npc", playerName),
            1,
            playerName,
            playerName
        ));

        AddQuestToDatabase(bounty);
        NewsSystem.Instance?.Newsy(true, Loc.Get("quest.player_bounty_news", playerName));
        // GD.Print($"[QuestSystem] Bounty posted on player {playerName} for {crime}");
    }

    #endregion

    #region Royal Audience Quests

    /// <summary>
    /// Create a special royal quest from a direct audience with the king
    /// These are personal quests given directly to the player with better rewards
    /// </summary>
    /// <summary>v1.2.5: the TitleKey every royal audience quest carries.</summary>
    public const string RoyalCommissionTitleKey = "quest.royal_commission";

    /// <summary>
    /// v1.2.5: a royal audience quest, in any language. A quest made before 1.2.5 has no TitleKey, but its Comment
    /// is always the English description from CastleLocation.RoyalQuestTypes.
    /// </summary>
    public static bool IsRoyalCommission(Quest q) =>
        q != null && (q.TitleKey == RoyalCommissionTitleKey || Array.IndexOf(CastleLocation.RoyalQuestTypes, q.Comment) >= 0);

    /// <summary>v1.2.5: 0 monsters, 1 artifact (a floor to reach), 2 a floor to clear, 3 investigation (a floor to
    /// reach), 4 a criminal; a RoyalQuestTypes index is its own kind.</summary>
    internal static int RoyalQuestKind(int royalType, string questDescription)
    {
        if (royalType >= 0) return royalType;
        string d = questDescription ?? "";
        if (d.Contains("floor") || d.Contains("clear")) return 2;
        if (d.Contains("monster") || d.Contains("creature")) return 0;
        if (d.Contains("artifact") || d.Contains("recover")) return 1;
        if (d.Contains("criminal") || d.Contains("hunt")) return 4;
        return 3;
    }

    /// <summary>1.3.2: the reward tier a royal audience quest stores (gold, paid at turn-in by Quest.CalculateReward).</summary>
    public const byte RoyalQuestRewardTier = 3;

    /// <summary>1.3.2: what completing a royal audience quest pays at this level, for the offer screen.</summary>
    public static long RoyalQuestCompletionGold(int level) =>
        new Quest { Reward = RoyalQuestRewardTier, RewardType = QuestRewardType.Money }.CalculateReward(level);

    public static Quest CreateRoyalAudienceQuest(Character player, string kingName, int difficulty,
        long goldReward, long xpReward, string questDescription)
    {
        var quest = BuildRoyalAudienceOffer(player, kingName, difficulty, questDescription)
            ?? throw new InvalidOperationException(Loc.Get("quest_hall.no_quests_available"));
        AcceptRoyalAudienceQuest(player, quest);
        return quest;
    }

    // The audience shows this exact quest before asking for consent. Do not
    // register it or pay the advance until the player accepts.
    internal static Quest? BuildRoyalAudienceOffer(Character player, string kingName, int difficulty, string questDescription)
    {
        int royalType = Array.IndexOf(CastleLocation.RoyalQuestTypes, questDescription);
        // Determine quest type based on description
        QuestTarget questTarget;
        QuestObjectiveType objectiveType;
        int targetValue;
        string targetName;

        // v0.57.9 (Lumina report: "royal quest on floor 106, max is 100 — uncompletable").
        // The board-quest path has a CapFloor helper that clamps to the player's accessible
        // dungeon range; royal audience quests went through raw Math.Max with no upper bound,
        // so a Lv.94 with difficulty 4 got assigned floor 106. Match the board-quest ceiling:
        // max of MaxDungeonLevel (100) and player.Level + 10 (the dungeon-access range).
        int maxAccessibleFloor = Math.Min(GameConfig.MaxDungeonLevel, player.Level + 10);
        int ClampFloor(int raw) => Math.Clamp(raw, 1, maxAccessibleFloor);

        // v1.2.5: the type is read from the quest's index in CastleLocation.RoyalQuestTypes; only a description
        // from elsewhere is read by its words, floor first ("Clear a dungeon floor of all hostile creatures" was
        // read as a monster quest because "creature" was checked first).
        int kind = RoyalQuestKind(royalType, questDescription);
        if (kind == 0)
        {
            questTarget = QuestTarget.Monster;
            objectiveType = QuestObjectiveType.KillMonsters;
            targetValue = 5 + difficulty * 3; // 8, 11, 14, 17 monsters
            targetName = GetRandomMonsterForLevel(player.Level);
        }
        else if (kind == 1)
        {
            // 1.3.10: the thief who holds the artifact waits on a floor in the player's range (placed below); killing
            // the thief recovers it. Before 1.3.10 reaching the floor completed the quest.
            questTarget = QuestTarget.ReachFloor;
            objectiveType = QuestObjectiveType.KillBoss;
            targetValue = 1;
            targetName = Loc.GetIn("en", RelicThiefKey);
        }
        else if (kind == 2)
        {
            questTarget = QuestTarget.ClearFloor;
            objectiveType = QuestObjectiveType.ClearDungeonFloor;
            if (RoyalClearFloor(player, player.Level - 5 + difficulty * 5) is not int floor) return null;
            targetValue = floor;
            targetName = $"Floor {targetValue}";
        }
        else if (kind == 4)
        {
            questTarget = QuestTarget.DefeatNPC;
            objectiveType = QuestObjectiveType.KillBoss;
            targetValue = 1;
            targetName = Loc.Get("quest.wanted_criminal");
        }
        else // Default: dungeon investigation
        {
            questTarget = QuestTarget.ReachFloor;
            objectiveType = QuestObjectiveType.ReachDungeonFloor;
            targetValue = ClampFloor(player.Level + difficulty * 3);
            targetName = $"Floor {targetValue}";
        }

        var quest = new Quest
        {
            // v1.2.5: the shown title is built in the viewer's language from TitleKey; Title is the legacy
            // fallback. The description (Comment) stays the English text the type was read from.
            Title = Loc.Get("quest.royal_commission", royalType >= 0 ? Loc.Get($"castle.quest_type_{royalType}") : questDescription),
            TitleKey = RoyalCommissionTitleKey,
            TitleArgs = new List<string> { royalType >= 0 ? $"loc:castle.quest_type_{royalType}" : questDescription },
            Initiator = kingName,
            QuestType = QuestType.SingleQuest,
            QuestTarget = questTarget,
            Difficulty = (byte)Math.Min(4, difficulty),
            Comment = questDescription,
            Date = DateTime.Now,
            MinLevel = Math.Max(1, player.Level - 5),
            MaxLevel = player.Level + 20,
            DaysToComplete = 7 + difficulty * 2, // 9, 11, 13, 15 days
            Reward = RoyalQuestRewardTier, // High reward tier
            RewardType = QuestRewardType.Money,
            // Pre-assign to this player
            Occupier = player.Name2,
            OccupierRace = player.Race,
            OccupierSex = (byte)((int)player.Sex),
            OccupiedDays = 0,
            OfferedTo = player.Name2
        };

        // Add the main objective
        if (kind == 1)
        {
            // 1.3.10: the thief, placed on its floor now (the quest is taken as it is made)
            quest.Objectives.Add(NamedTargetObjective(RelicThiefKey));
            PlaceTargets(quest, player);
        }
        else if (objectiveType == QuestObjectiveType.ClearDungeonFloor)
        {
            quest.Objectives.Add(ClearFloorObjective(targetValue));
            quest.Title = quest.GetDisplayTitle();
        }
        else
        {
            quest.Objectives.Add(new QuestObjective(
                objectiveType,
                questDescription,
                targetValue,
                "",
                targetName
            ));
        }

        // For monster quests, add monsters to track
        if (questTarget == QuestTarget.Monster)
        {
            quest.Monsters.Add(new QuestMonster(0, targetValue, targetName));
        }

        return quest;
    }

    internal static void AcceptRoyalAudienceQuest(Character player, Quest quest)
    {
        AddQuestToDatabase(quest);
        if (player is Player p) p.ActiveQuests.Add(quest);
    }

    // ────────────────────────────────────────────────────────────────────────
    // 1.3.10: placed quest targets. The royal artifact quest, the Crown criminal bounties and the bounty board's
    // champion bounties name a target; when the quest is taken the target is placed on a dungeon floor in the
    // player's range (the objective's TargetFloor), it waits in one room of that floor, and killing it completes the
    // objective. The floor is the player's level plus the difficulty times 3 (the floor the royal quests and the
    // champion's tier already used), capped at the deepest floor the player can reach.
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>1.3.10: the name of the thief who holds the royal artifact.</summary>
    internal const string RelicThiefKey = "quest.placed.relic_thief";

    /// <summary>1.3.10: the key a placed objective shows through once it has a floor.</summary>
    internal const string PlacedObjectiveKey = "quest.objective.defeat_on_floor";

    /// <summary>1.3.10: a kill objective for a named target (its name key): the target's English name, matched by
    /// OnMonsterKilled through the placed monster's tier, as its TargetId in lower case with underscores.</summary>
    private static QuestObjective NamedTargetObjective(string nameKey)
    {
        string english = Loc.GetIn("en", nameKey);
        var objective = QuestObjective.Localized(QuestObjectiveType.KillBoss, "quest.objective.defeat_boss",
            new object[] { "loc:" + nameKey }, 1, english.ToLower().Replace(" ", "_"), english);
        objective.Description = Loc.GetIn("en", "quest.objective.defeat_boss", english);
        return objective;
    }

    /// <summary>1.3.10: the deepest floor the player can reach: level plus 10, at most 100, and not past an Old God
    /// the player has not dealt with.</summary>
    internal static int ReachableFloor(Character player) =>
        Math.Max(1, DungeonLocation.GetMaxAccessibleFloor(player, Math.Min(GameConfig.MaxDungeonLevel, player.Level + 10)));

    /// <summary>1.3.10: whether this objective names a target that is placed when the quest is taken: a royal artifact
    /// thief, a Crown criminal (a Crown monster bounty's named kill) or a board champion of a known tier.</summary>
    internal static bool IsPlaceable(Quest quest, QuestObjective objective)
    {
        if (objective.ObjectiveType != QuestObjectiveType.KillBoss || string.IsNullOrEmpty(objective.TargetId)) return false;
        if (quest.QuestTarget == QuestTarget.ClearBoss) return quest.Initiator == BountyBoardInitiator && ChampionTier(objective) != null;
        return (quest.Initiator == KING_BOUNTY_INITIATOR && quest.QuestTarget == QuestTarget.Monster)
            || objective.TargetId == Loc.GetIn("en", RelicThiefKey).ToLower().Replace(" ", "_");
    }

    /// <summary>1.3.10: the family and tier of a board champion objective's target, or null.</summary>
    private static (MonsterFamilies.MonsterFamily Family, MonsterFamilies.MonsterTier Tier)? ChampionTier(QuestObjective objective)
    {
        foreach (var family in MonsterFamilies.AllFamilies)
            foreach (var t in family.Tiers)
                if (t.Name.ToLower().Replace(" ", "_") == objective.TargetId) return (family, t);
        return null;
    }

    /// <summary>
    /// 1.3.10: place each named target of the quest on a floor in the taker's range and name the floor in the
    /// objective. A champion keeps to its tier's levels where the player can reach them.
    /// </summary>
    internal static void PlaceTargets(Quest quest, Character player)
    {
        if (quest == null || player == null) return;
        int reachable = ReachableFloor(player);
        foreach (var objective in quest.Objectives.Where(o => !o.IsComplete && IsPlaceable(quest, o)))
        {
            int floor = player.Level + quest.Difficulty * 3;
            if (ChampionTier(objective) is { } champion && quest.QuestTarget == QuestTarget.ClearBoss)
                floor = Math.Clamp(floor, champion.Tier.MinLevel, champion.Tier.MaxLevel);
            floor = Math.Clamp(floor, 1, reachable);
            objective.TargetFloor = floor;
            string name = objective.DescriptionArgs.Count > 0 ? objective.DescriptionArgs[0] : objective.TargetName;
            objective.DescriptionKey = PlacedObjectiveKey;
            objective.DescriptionArgs = new List<string> { name, floor.ToString() };
            objective.Description = Loc.GetIn("en", PlacedObjectiveKey, objective.TargetName, floor);
        }
    }

    /// <summary>1.3.10: the name a placed objective's target shows by, in the reader's language.</summary>
    internal static string PlacedTargetName(QuestObjective objective)
    {
        var args = ShowMonsterArgs(objective.DescriptionArgs.Take(1).Select(a => a.StartsWith("loc:", StringComparison.Ordinal)
            ? (object)Loc.Get(a.Substring(4)) : a).ToArray(), objective);
        return args.Length > 0 ? args[0]?.ToString() ?? "" : objective.TargetName;
    }

    /// <summary>1.3.10: the rows that tell the taker where each placed target waits (wrapped to 79 columns).</summary>
    internal static void WritePlacedTargetLines(TerminalEmulator terminal, Quest quest)
    {
        foreach (var objective in quest.Objectives.Where(o => o.TargetFloor > 0 && !o.IsComplete))
        {
            terminal.SetColor("bright_cyan");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("quest.placed.waits_on_floor", PlacedTargetName(objective), objective.TargetFloor));
        }
    }

    /// <summary>1.3.10: the player's unfinished placed target on this floor (the first one), or null.</summary>
    internal static (Quest Quest, QuestObjective Objective)? FindPlacedTarget(Character player, int floor)
    {
        if (player == null || floor <= 0) return null;
        foreach (var quest in GetPlayerQuests(player.Name2))
            foreach (var objective in quest.Objectives)
                if (objective.TargetFloor == floor && !objective.IsComplete && objective.ObjectiveType == QuestObjectiveType.KillBoss)
                    return (quest, objective);
        return null;
    }

    /// <summary>
    /// 1.3.10: the room of the floor where the quest's target waits: one of the rooms that is neither the entrance
    /// nor the boss room, the same one for the same quest and floor layout.
    /// </summary>
    internal static string PlacedTargetRoomId(UsurperRemake.Systems.DungeonFloor floor, Quest quest)
    {
        if (floor == null || floor.Rooms.Count == 0) return "";
        var rooms = floor.Rooms.Where(r => !r.IsBossRoom && r.Id != floor.EntranceRoomId).ToList();
        if (rooms.Count == 0) rooms = floor.Rooms;
        uint hash = 2166136261;
        foreach (char c in quest.Id ?? "") hash = (hash ^ c) * 16777619;
        return rooms[(int)(hash % (uint)rooms.Count)].Id;
    }

    /// <summary>
    /// 1.3.10: the monster a placed objective names, a champion at its floor's level. A board champion is its tier's
    /// champion; a named criminal or the artifact thief is a humanoid fighter with that name (shown in the reader's
    /// language). Its tier is the objective's target, so OnMonsterKilled credits the kill to this objective.
    /// </summary>
    internal static Monster CreatePlacedTargetMonster(Quest quest, QuestObjective objective, Random? rng = null)
    {
        int level = Math.Max(1, objective.TargetFloor);
        if (quest.QuestTarget == QuestTarget.ClearBoss && ChampionTier(objective) is { } champion)
            return MonsterGenerator.GenerateMonster(level, isMiniBoss: true, random: rng, forced: champion);

        var monster = MonsterGenerator.GenerateMonster(level, isMiniBoss: true, random: rng);
        string arg = objective.DescriptionArgs.Count > 0 ? objective.DescriptionArgs[0] : "";
        monster.Name = arg.StartsWith("loc:", StringComparison.Ordinal) ? MonsterNames.FromKey(arg.Substring(4)) : objective.TargetName;
        monster.TierName = monster.Name;
        monster.FamilyName = "Humanoid";
        monster.MonsterClass = MonsterClass.Humanoid;
        monster.Undead = 0;
        monster.AttackType = "physical";
        monster.CanSpeak = true;
        monster.Phrase = "";
        monster.SpecialAbilities.Clear();
        monster.SignatureAbilities.Clear();
        return monster;
    }

    /// <summary>
    /// Called when the player talks to an NPC — updates TalkToNPC quest objectives.
    /// </summary>
    public static void OnNPCTalkedTo(Character player, string npcName)
    {
        if (player == null || string.IsNullOrEmpty(npcName)) return;

        var playerQuests = GetPlayerQuests(player.Name2);
        foreach (var quest in playerQuests)
        {
            if (!string.IsNullOrEmpty(quest.TargetNPCName) &&
                quest.TargetNPCName.Equals(npcName, StringComparison.OrdinalIgnoreCase))
            {
                quest.UpdateObjectiveProgress(QuestObjectiveType.TalkToNPC, 1, npcName);
                quest.OccupiedDays = Math.Max(1, quest.OccupiedDays);
            }
        }
    }

    /// <summary>
    /// Check if a quest initiator is a faction name (for faction standing boost on completion).
    /// </summary>
    public static Faction? GetFactionFromInitiator(string initiator)
    {
        if (initiator == GameConfig.FactionInitiatorCrown) return Faction.TheCrown;
        if (initiator == GameConfig.FactionInitiatorShadows) return Faction.TheShadows;
        if (initiator == GameConfig.FactionInitiatorFaith) return Faction.TheFaith;
        return null;
    }

    /// <summary>
    /// Get a random monster name appropriate for player level
    /// </summary>
    private static string GetRandomMonsterForLevel(int playerLevel)
    {
        // Use actual MonsterFamilies names that players will encounter in the dungeon
        var lowLevel = new[] { "Wolf", "Goblin", "Kobold", "Zombie", "Imp" };
        var midLevel = new[] { "Orc", "Troll", "Ogre", "Wraith", "Wyvern" };
        var highLevel = new[] { "Ancient Dragon", "Archfiend", "Lich", "Titan", "Void Entity" };

        if (playerLevel <= 15)
            return lowLevel[random.Next(lowLevel.Length)];
        else if (playerLevel <= 35)
            return midLevel[random.Next(midLevel.Length)];
        else
            return highLevel[random.Next(highLevel.Length)];
    }

    #endregion

    #region Achievement Tracking

    /// <summary>
    /// Check and unlock quest-related achievements
    /// </summary>
    private static void CheckQuestAchievements(Character player)
    {
        var stats = player.Statistics;   // 1.3.24: a hero just made is no Player until the next load

        // Quest Starter - first quest completed
        if (stats.QuestsCompleted >= 1)
        {
            AchievementSystem.TryUnlock(player, "quest_starter");
        }

        // Quest Master - 25 quests completed
        if (stats.QuestsCompleted >= 25)
        {
            AchievementSystem.TryUnlock(player, "quest_master");
        }

        // Bounty Hunter - 10 bounty quests completed
        if (stats.BountiesCompleted >= 10)
        {
            AchievementSystem.TryUnlock(player, "bounty_hunter");
        }
    }

    #endregion

    #region Equipment Purchase Quests

    /// <summary>
    /// Called when a player purchases equipment - checks if any quests are completed
    /// </summary>
    public static void OnEquipmentPurchased(Character player, Equipment equipment)
    {
        if (player == null || equipment == null) return;

        var playerQuests = GetPlayerQuests(player.Name2);

        foreach (var quest in playerQuests)
        {
            if (quest.QuestTarget == QuestTarget.BuyWeapon ||
                quest.QuestTarget == QuestTarget.BuyArmor ||
                quest.QuestTarget == QuestTarget.BuyAccessory ||
                quest.QuestTarget == QuestTarget.BuyShield)
            {
                foreach (var objective in quest.Objectives.Where(o =>
                    o.ObjectiveType == QuestObjectiveType.PurchaseEquipment && !o.IsComplete))
                {
                    if (objective.TargetId == equipment.Id.ToString() ||
                        objective.TargetName.Equals(equipment.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        objective.CurrentProgress = objective.RequiredProgress;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Equipment purchase quests disabled — procedural shop inventory doesn't match static IDs.
    /// </summary>
    public static void EnsureEquipmentQuestsExist(int playerLevel)
    {
        // No-op: equipment purchase quests removed in v0.53.0
    }

    #endregion
}

/// <summary>
/// Quest completion results
/// </summary>
public enum QuestCompletionResult
{
    Success = 0,
    QuestNotFound = 1,
    NotYourQuest = 2,
    QuestDeleted = 3,
    RequirementsNotMet = 4
}

/// <summary>
/// Quest ranking data for leaderboards
/// </summary>
public class QuestRanking
{
    public string PlayerName { get; set; } = "";
    public int QuestsCompleted { get; set; } = 0;
    public CharacterRace Race { get; set; }
    public byte Sex { get; set; }
} 
