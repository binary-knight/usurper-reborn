using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using UsurperRemake.Data;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Comprehensive save/load system for Usurper Reloaded
    /// Supports multiple daily cycle modes and complete world state persistence
    /// Supports BBS door mode with per-BBS save isolation
    /// </summary>
    public class SaveSystem
    {
        private static SaveSystem? instance;
        public static SaveSystem Instance => instance ??= new SaveSystem();

        /// <summary>
        /// Initialize the singleton with a specific backend before first use.
        /// Must be called before any code accesses Instance, otherwise the default
        /// FileSaveBackend is created. Used by online mode to inject SqlSaveBackend.
        /// </summary>
        public static void InitializeWithBackend(ISaveBackend backend)
        {
            if (instance != null)
            {
                DebugLogger.Instance.LogWarning("SAVE", "SaveSystem already initialized - replacing backend");
            }
            instance = new SaveSystem(backend);
        }

        private readonly ISaveBackend backend;
        private readonly TimeProvider saveClock;

        /// <summary>
        /// Throttle autosaves in online/MUD mode to avoid serializing ~23 MB of JSON on every location change.
        /// Local/single-player mode is unthrottled (saves are fast to disk).
        /// </summary>
        // v1.1.1: keyed by character. This was one DateTime on the process-wide singleton, so
        // on the MUD server any player's autosave reset the clock for every other player and
        // at most one autosave landed per minute server-wide; a starved player who dropped
        // lost everything since login.
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _lastAutoSaveByKey = new();
        private const int AutoSaveIntervalSeconds = 60;

        private static string AutoSaveThrottleKey(Character? player) =>
            (UsurperRemake.BBS.DoorMode.GetPlayerName()?.ToLowerInvariant() ?? player?.Name2 ?? player?.Name1 ?? "").ToLowerInvariant();

        /// <summary>
        /// 1.3.17: true when a save on the MUD server would write a different character into the session's
        /// save row. A character's Name1 is its save key (the account, or "account__alt" for an alt); AutoSave,
        /// SaveWithTeamVaultDeposit and SaveGame refuse and log a save whose Name1 is another key. Code that
        /// writes player rows directly, outside these three, is not covered here. Case and surrounding spaces
        /// are ignored, and an empty Name1 passes. Off the MUD server
        /// (single player, door mode, one process per player) there is no other character to write.
        /// </summary>
        internal static bool RefuseForeignSave(Character player, string? saveKey, string path)
        {
            if (!UsurperRemake.BBS.DoorMode.IsMudServerMode || UsurperRemake.Server.SessionContext.Current == null)
                return false;
            var name1 = player?.Name1?.Trim();
            if (string.IsNullOrEmpty(name1)) return false;
            if (string.Equals(name1, saveKey?.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
            DebugLogger.Instance.LogWarning("SAVE_FOREIGN",
                $"refused {path}: key={saveKey} holds name1={name1} name2={player?.Name2}; the row is left as it was");
            return true;
        }

        /// <summary>
        /// Reset the auto-save throttle for the current character so the next AutoSave() call
        /// saves immediately. Call after critical state changes (e.g. chest deposit/withdraw).
        /// </summary>
        public void ResetAutoSaveThrottle()
        {
            _lastAutoSaveByKey.TryRemove(AutoSaveThrottleKey(null), out _);
        }

        /// <summary>
        /// The active save backend (FileSaveBackend for local, SqlSaveBackend for online)
        /// </summary>
        public ISaveBackend Backend => backend;

        /// <summary>
        /// Get the active save directory (delegates to backend)
        /// </summary>
        public string saveDirectory => backend.GetSaveDirectory();

        /// <summary>
        /// Public accessor for save directory (used by SysOp console)
        /// </summary>
        public string GetSaveDirectory() => backend.GetSaveDirectory();

        public SaveSystem() : this(new FileSaveBackend())
        {
        }

        public SaveSystem(ISaveBackend saveBackend) : this(saveBackend, TimeProvider.System)
        {
        }

        internal SaveSystem(ISaveBackend saveBackend, TimeProvider saveClock)
        {
            backend = saveBackend;
            this.saveClock = saveClock;
        }
        
        /// <summary>
        /// Save complete game state including player, world, and NPCs
        /// </summary>
        public async Task<bool> SaveGame(string playerName, Character player)
        {
            try
            {
                // v0.65.5 (T0-1): abort the save when the MULTI-SESSION MUD server has no SessionContext.
                // The v0.60.10 audit logging (SUSPICIOUS_FALLBACK_SAVE, see SerializeStorySystems) proved
                // this is the seal-loss path: on the MUD server, one process serves many players and each
                // session's story/worship/companion/family state lives on its SessionContext. With no
                // context, StoryProgressionSystem.Instance / GodSystem / CompanionSystem / FamilySystem
                // all resolve to their process-wide _fallbackInstance singletons, so serializing them
                // persists empty/other-player state over the real player's seals, worship, companions,
                // and family. The `player` object passed in is correct, but we cannot trust ANY
                // singleton-derived save section without a context, so we refuse the whole write and
                // preserve the on-disk save. A null here on the MUD server is the anomaly, not a routine
                // save (normal sessions set the AsyncLocal context, including the logout save).
                //
                // Gated on IsMudServerMode specifically, NOT IsOnlineMode: the per-process "Simple"
                // deployment (--online --stdio, one process per player) also reports IsOnlineMode but
                // NEVER sets SessionContext, and it CANNOT have this bug (single player per process, so
                // the fallback singleton IS that player's data). Guarding on IsOnlineMode there would
                // break saving entirely for that documented deployment. Single-player is unaffected.
                if (UsurperRemake.BBS.DoorMode.IsMudServerMode && UsurperRemake.Server.SessionContext.Current == null)
                {
                    DebugLogger.Instance.LogWarning("SAVE_SEAL_AUDIT",
                        $"ABORTED_FALLBACK_SAVE: refusing to persist '{playerName}' Lv{player.Level} with NO " +
                        $"SessionContext on the MUD server (would clobber seals/worship/companions/family " +
                        $"from fallback singletons). On-disk save preserved.");
                    return false;
                }

                // 1.3.17: never write another character into this row
                if (RefuseForeignSave(player, playerName, "save")) return false;

                // 1.2.8: copy the dungeon floor the player stands on into DungeonFloorStates first
                // (the disconnect save, a quit, any manual save taken mid-floor)
                DungeonLocation.FlushActiveFloorForSave(player);

                // Create backup of existing save before overwriting
                backend.CreateBackup(playerName);

                // Log save event
                DebugLogger.Instance.LogSave(playerName, player.Level, player.HP, player.MaxHP, player.Gold);
                DebugLogger.Instance.LogDebug("SAVE", $"BaseMaxHP={player.BaseMaxHP}, BaseMaxMana={player.BaseMaxMana}");

                // v1.1.7: the wealth-versus-earned ratio and the signatures it could not see, each
                // reported once per player per session per subject. Alerts only, nothing corrected.
                long totalEarned = player.Statistics?.TotalGoldEarned ?? 0;
                GoldAudit.Inspect(player);
                DebugLogger.Instance.LogInfo("GOLD_AUDIT", $"SAVE: {playerName} Lv{player.Level} gold={player.Gold:N0} bank={player.BankGold:N0} earned={totalEarned:N0}");

                // In online/MUD mode, use per-session day state to avoid shared singleton cross-contamination
                var engine = GameEngine.Instance;
                bool useSessionDay = UsurperRemake.BBS.DoorMode.IsOnlineMode && engine != null;

                var saveData = new SaveGameData
                {
                    Version = GameConfig.SaveVersion,
                    SaveTime = DateTime.Now,
                    LastDailyReset = useSessionDay ? engine.SessionLastResetTime : DailySystemManager.Instance.LastResetTime,
                    CurrentDay = useSessionDay ? engine.SessionCurrentDay : DailySystemManager.Instance.CurrentDay,
                    DailyCycleMode = useSessionDay ? engine.SessionDailyCycleMode : DailySystemManager.Instance.CurrentMode,
                    Player = SerializePlayer(player),
                    NPCs = await SerializeNPCs(),
                    WorldState = SerializeWorldState(),
                    Settings = SerializeDailySettings(),
                    StorySystems = SerializeStorySystems(),
                };

                var success = await backend.WriteGameData(playerName, saveData);

                if (success)
                {
                    AutoSaveFailureTold = false;
                    DebugLogger.Instance.LogDebug("SAVE", $"Game saved successfully for '{playerName}'");
                }

                // Sync stats to Steam if available (blocked if dev menu was used)
                if (player is Player playerChar && playerChar.Statistics != null && !player.DevMenuUsed)
                {
                    SteamIntegration.SyncPlayerStats(playerChar.Statistics);
                }

                // In online mode, push NPC changes to shared world_state so the
                // world sim and dashboard can see team changes, combat results, etc.
                if (success && UsurperRemake.BBS.DoorMode.IsOnlineMode && OnlineStateManager.IsActive && OnlineStateManager.Instance != null)
                {
                    try
                    {
                        var (sharedNpcData, generation) = OnlineStateManager.SnapshotLiveRoster();   // v1.1.14: with its rebuild
                        await OnlineStateManager.Instance.SaveSharedNPCs(sharedNpcData, generation);
                        await OnlineStateManager.Instance.SaveRoyalCourtToWorldState();
                        await OnlineStateManager.Instance.SaveEconomyToWorldState();
                        DebugLogger.Instance.LogDebug("SAVE", "NPC, royal court, and economy synced to world_state");
                    }
                    catch (Exception syncEx)
                    {
                        DebugLogger.Instance.LogError("SAVE", $"World state sync failed (non-fatal): {syncEx.Message}");
                    }
                }

                return success;
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogSystemError("SAVE", $"Failed to save game: {ex.Message}", ex.StackTrace);
                return false;
            }
        }
        
        /// <summary>
        /// Load complete game state
        /// </summary>
        public async Task<SaveGameData?> LoadGame(string playerName)
        {
            return await backend.ReadGameData(playerName);
        }
        
        /// <summary>
        /// Check if a save file exists for the player
        /// </summary>
        public bool SaveExists(string playerName)
        {
            return backend.GameDataExists(playerName);
        }

        /// <summary>
        /// Delete a save file
        /// </summary>
        // v1.1.11: displayName is the character's Name2 from the save. Worship is keyed by it, not by
        // the save key, so clearing by the key alone left the god for a same-name recreation.
        public bool DeleteSave(string playerName, string? displayName = null)
        {
            // Clear in-memory god worship mapping so it doesn't persist to a new character with the same name
            try
            {
                UsurperRemake.GodSystemSingleton.Instance?.SetPlayerGod(playerName, "");
                UsurperRemake.GodSystemSingleton.Instance?.ClearPlayerGodAnyCase(displayName);
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"GodSystem not initialized: {ex.Message}"); }

            return backend.DeleteGameData(playerName);
        }

        /// <summary>
        /// v1.1.11: delete every listed save of one character (the single-player slot delete, which
        /// used to File.Delete each file itself). The primary save goes through DeleteSave so the god
        /// entry is cleared by the Name2 each save names; the other files (autosaves, backups,
        /// emergency dumps) are removed by name in the backend's save directory.
        /// </summary>
        public void DeleteSaves(string playerName, IEnumerable<SaveInfo> saves)
        {
            var list = saves?.ToList() ?? new List<SaveInfo>();
            var names = list.Select(s => s.PlayerName).Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            DeleteSave(playerName, names.FirstOrDefault());
            foreach (var extra in names.Skip(1))
            {
                try { UsurperRemake.GodSystemSingleton.Instance?.ClearPlayerGodAnyCase(extra); }
                catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"GodSystem not initialized: {ex.Message}"); }
            }
            if (backend is FileSaveBackend fileBackend)
            {
                foreach (var save in list)
                    fileBackend.DeleteSaveFile(save.FileName);
            }
        }
        
        /// <summary>1.3.24: the hero is gone for good: the listed saves and the emergency saves, which no list of the hero holds.</summary>
        public void DeleteEverySave(string playerName)
        {
            if (backend is not FileSaveBackend files) { DeleteSave(playerName); return; }   // online there is one row, the account's
            DeleteSaves(playerName, GetPlayerSaves(playerName));
            files.DeleteEmergencySaves(playerName);
        }

        /// <summary>
        /// 1.3.24: a hero who died for good, or whose life was taken: the emergency saves go with the main save, or the save menu
        /// would bring the hero back. Under both names, since the emergency file goes by Name2. Nothing to do online.
        /// </summary>
        public void DeleteEmergencySavesOf(Character hero)
        {
            if (backend is not FileSaveBackend files) return;
            foreach (var name in new[] { hero.Name1, hero.Name2 }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase))
                files.DeleteEmergencySaves(name!);
        }

        /// <summary>1.3.24: what the save menu shows of one hero: the saves and the emergency saves, newest first.</summary>
        public List<SaveInfo> GetMenuSaves(string playerName)
        {
            var saves = GetPlayerSaves(playerName);
            if (backend is FileSaveBackend files && !UsurperRemake.BBS.DoorMode.IsInDoorMode) saves = saves.Concat(files.GetEmergencySaves(playerName)).OrderByDescending(s => s.SaveTime).ToList();
            return saves;
        }

        /// <summary>
        /// Get list of all save files
        /// </summary>
        public List<SaveInfo> GetAllSaves()
        {
            return backend.GetAllSaves();
        }

        /// <summary>
        /// 1.2.8: an autosave whose build or write takes longer than this (ms) logs one SAVE_SLOW warning.
        /// An internal seam for tests, not config.
        /// </summary>
        internal static int SlowSaveThresholdMs = 2000;

        /// <summary>
        /// 1.3.24: called when an autosave breaks off with an exception before anything reached the store, so a
        /// listener that watches the store alone learns of it too. The exception goes on to the caller.
        /// </summary>
        internal static Action? AutoSaveBroke;

        /// <summary>
        /// 1.3.24: a redraw has told the single player that an autosave was not written. A save that works, an
        /// autosave or one by hand, clears it.
        /// </summary>
        internal static bool AutoSaveFailureTold;

        /// <summary>
        /// Auto-save the current game state with rotation (keeps 5 most recent autosaves).
        /// The caller parameters are filled by the compiler and only name the caller in a SAVE_SLOW line.
        /// </summary>
        public async Task<bool> AutoSave(Character player, bool force = false,
            [CallerMemberName] string callerMember = "",
            [CallerFilePath] string callerFile = "",
            [CallerLineNumber] int callerLine = 0)
        {
            if (player == null) return false;

            // Throttle autosaves in online/MUD mode — the full save serializes ~5 MB of player data
            // plus ~18 MB of NPC data and writes to SQLite, taking several seconds.
            // Only save every 60 seconds instead of on every location redraw.
            // v1.1.4: force skips the throttle for a write that must land (a reward delivered after
            // its ledger row was flipped).
            string throttleKey = AutoSaveThrottleKey(player);
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode && !force)
            {
                var last = _lastAutoSaveByKey.GetValueOrDefault(throttleKey, DateTime.MinValue);
                var elapsed = (DateTime.UtcNow - last).TotalSeconds;
                if (elapsed < AutoSaveIntervalSeconds)
                    return true; // Pretend success, save will happen soon
            }

            // 1.3.17: never write another character into this session's row
            if (RefuseForeignSave(player, AutoSaveKey(player), "autosave")) return false;

            // 1.2.8: copy the dungeon floor the player stands on into DungeonFloorStates first
            DungeonLocation.FlushActiveFloorForSave(player);

            // 1.2.8: time the build and the write apart, and name the slow one (a locked database
            // can hold the write for up to Microsoft.Data.Sqlite's 30 s default)
            var buildStart = saveClock.GetTimestamp();
            string playerName;
            SaveGameData saveData;
            try { (playerName, saveData) = await BuildAutoSaveData(player); }
            catch { AutoSaveBroke?.Invoke(); throw; }
            long buildMs = saveClock.GetElapsedTime(buildStart).Ticks / TimeSpan.TicksPerMillisecond;

            var writeStart = saveClock.GetTimestamp();
            var success = await backend.WriteAutoSave(playerName, saveData);
            long writeMs = saveClock.GetElapsedTime(writeStart).Ticks / TimeSpan.TicksPerMillisecond;

            int slowMs = SlowSaveThresholdMs;
            if (buildMs > slowMs || writeMs > slowMs)
            {
                string callerName = System.IO.Path.GetFileName(callerFile.Replace('\\', '/'));
                DebugLogger.Instance.LogWarning("SAVE_SLOW",
                    $"key={playerName} build={buildMs}ms write={writeMs}ms caller={callerMember} {callerName}:{callerLine}");
            }

            // Sync stats to Steam if available (blocked if dev menu was used)
            if (success && player is Player playerChar && playerChar.Statistics != null && !player.DevMenuUsed)
            {
                SteamIntegration.SyncPlayerStats(playerChar.Statistics);
            }

            // In online mode, push NPC changes to shared world_state
            // Skip this: the WorldSimService already saves NPC state every 5 minutes
            // with dirty-checking. Player sessions don't need to duplicate this work.
            // The world sim is the authority for NPC state in online mode.

            if (success)
            {
                _lastAutoSaveByKey[throttleKey] = DateTime.UtcNow;
                AutoSaveFailureTold = false;
            }

            return success;
        }

        /// <summary>The key AutoSave writes under. In online mode, the session's character key (handles alt characters correctly).</summary>
        internal static string AutoSaveKey(Character player) =>
            UsurperRemake.BBS.DoorMode.IsOnlineMode
                ? (UsurperRemake.BBS.DoorMode.GetPlayerName()?.ToLowerInvariant() ?? player.Name2 ?? player.Name1)
                : (player.Name2 ?? player.Name1);

        /// <summary>v1.1.14: the save AutoSave writes, and the key it writes it under (the session's character key online).</summary>
        private async Task<(string Key, SaveGameData Data)> BuildAutoSaveData(Character player)
        {
            var playerName = AutoSaveKey(player);

            // In online/MUD mode, use per-session day state to avoid shared singleton cross-contamination
            var engine2 = GameEngine.Instance;
            bool useSessionDay2 = UsurperRemake.BBS.DoorMode.IsOnlineMode && engine2 != null;

            // Serialize game state
            var saveData = new SaveGameData
            {
                Version = GameConfig.SaveVersion,
                SaveTime = DateTime.Now,
                LastDailyReset = useSessionDay2 ? engine2.SessionLastResetTime : DailySystemManager.Instance.LastResetTime,
                CurrentDay = useSessionDay2 ? engine2.SessionCurrentDay : DailySystemManager.Instance.CurrentDay,
                DailyCycleMode = useSessionDay2 ? engine2.SessionDailyCycleMode : DailySystemManager.Instance.CurrentMode,
                Player = SerializePlayer(player),
                NPCs = await SerializeNPCs(),
                WorldState = SerializeWorldState(),
                Settings = SerializeDailySettings(),
                StorySystems = SerializeStorySystems()
            };
            return (playerName, saveData);
        }

        /// <summary>
        /// v1.1.14: the player's save (as AutoSave writes it, now) and a team vault credit as one SQL transaction
        /// (SqlSaveBackend.WriteGameDataWithVaultDeposit). False, with nothing written, without an SQL backend.
        /// </summary>
        public async Task<bool> SaveWithTeamVaultDeposit(Character player, string teamName, long amount)
        {
            if (player == null || backend is not SqlSaveBackend sql) return false;
            if (RefuseForeignSave(player, AutoSaveKey(player), "vault deposit")) return false;   // 1.3.17: as AutoSave
            DungeonLocation.FlushActiveFloorForSave(player);   // 1.2.8: as AutoSave
            var (playerName, saveData) = await BuildAutoSaveData(player);
            bool success = await sql.WriteGameDataWithVaultDeposit(playerName, saveData, teamName, amount);
            if (success) _lastAutoSaveByKey[AutoSaveThrottleKey(player)] = DateTime.UtcNow;
            return success;
        }

        /// <summary>
        /// Get all saves for a specific player (including autosaves)
        /// </summary>
        public List<SaveInfo> GetPlayerSaves(string playerName)
        {
            return backend.GetPlayerSaves(playerName);
        }

        /// <summary>
        /// Get the most recent save for a player (autosave or manual)
        /// </summary>
        public SaveInfo? GetMostRecentSave(string playerName)
        {
            return backend.GetMostRecentSave(playerName);
        }

        /// <summary>
        /// Load a save by filename
        /// </summary>
        public async Task<SaveGameData?> LoadSaveByFileName(string fileName)
        {
            return await backend.ReadGameDataByFileName(fileName);
        }

        /// <summary>
        /// v0.57.14: Load-path resilience — returns the save data or a specific
        /// error message so the caller can show meaningful diagnostics to the player
        /// instead of "corrupted". Only supported on file backends; online (SQL)
        /// backend falls back to the nullable return with a generic error.
        /// </summary>
        public async Task<(SaveGameData? Data, string? Error, bool TooLarge)> LoadSaveByFileNameWithError(string fileName)
        {
            if (backend is FileSaveBackend fileBackend)
            {
                return await fileBackend.ReadGameDataByFileNameWithError(fileName);
            }
            var data = await backend.ReadGameDataByFileName(fileName);
            return (data, data == null ? Loc.Get("save.load_error_unreadable", fileName) : null, false);   // v1.2.5
        }

        /// <summary>
        /// Get list of all unique player names that have saves
        /// </summary>
        public List<string> GetAllPlayerNames()
        {
            return backend.GetAllPlayerNames();
        }

        /// <summary>
        /// Check if a display name is already taken by another account.
        /// </summary>
        public bool IsDisplayNameTaken(string displayName, string excludeUsername)
        {
            return backend.IsDisplayNameTaken(displayName, excludeUsername);
        }

        /// <summary>
        /// Create backup of existing save before overwriting
        /// </summary>
        public void CreateBackup(string playerName)
        {
            backend.CreateBackup(playerName);
        }

        /// <summary>
        /// Public accessor for story systems serialization.
        /// Used by OnlineStateManager to save shared world state.
        /// </summary>
        public StorySystemsData SerializeStorySystemsPublic()
        {
            return SerializeStorySystems();
        }

        /// <summary>
        /// Collect all dynamic equipment IDs (>= 100000) from both the player's equipped items
        /// and all companion equipped items. This ensures companion dynamic equipment definitions
        /// are saved alongside the player's, preventing equipment loss on reload.
        /// </summary>
        private HashSet<int> CollectAllDynamicEquipmentIds(Character player)
        {
            var ids = new HashSet<int>();

            // Player's own equipped items
            if (player.EquippedItems != null)
            {
                foreach (var id in player.EquippedItems.Values)
                {
                    if (id >= 100000) ids.Add(id);
                }
            }

            // Companion equipped items (Lyris, Aldric, Mira, Vex)
            try
            {
                var companionData = CompanionSystem.Instance.Serialize();
                if (companionData?.CompanionStates != null)
                {
                    foreach (var comp in companionData.CompanionStates)
                    {
                        if (comp.EquippedItemsSave != null)
                        {
                            foreach (var id in comp.EquippedItemsSave.Values)
                            {
                                if (id >= 100000) ids.Add(id);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"CompanionSystem not initialized: {ex.Message}"); }

            return ids;
        }

        private PlayerData SerializePlayer(Character player)
        {
            return new PlayerData
            {
                // Unique player identifier (critical for romance/family systems)
                Id = player.ID ?? player.Name2 ?? player.Name1 ?? Guid.NewGuid().ToString(),

                // Basic info
                Name1 = player.Name1,
                Name2 = player.Name2,
                RealName = (player as Player)?.RealName ?? player.Name1,
                
                // Core stats
                Level = player.Level,
                Experience = player.Experience,
                HP = player.HP,
                MaxHP = player.MaxHP,
                Gold = player.Gold,
                BankGold = player.BankGold,
                BankGuard = player.BankGuard,
                BankWage = player.BankWage,
                BankLoan = player.Loan,
                BankInterest = player.Interest,
                BankRobberyAttempts = player.BankRobberyAttempts,
                MarryActions = player.MarryActions,
                WolfFeed = player.WolfFeed,
                RoyalAdoptions = player.RoyalAdoptions,
                Wrestlings = player.Wrestlings,
                WeapHag = player.WeapHag,
                ArmHag = player.ArmHag,
                WeaponShopBarredUntilDay = player.WeaponShopBarredUntilDay,
                ArmorShopBarredUntilDay = player.ArmorShopBarredUntilDay,
                MagicHag = player.MagicHag,
                MagicShopBarredUntilDay = player.MagicShopBarredUntilDay,
                PendingGroupDeath = player.PendingGroupDeath,
                GymSessions = player.GymSessions,
                PickPocketAttempts = player.PickPocketAttempts,
                Massage = player.Massage,
                UmanBearTries = player.UmanBearTries,
                TempleResurrectionsUsed = player.TempleResurrectionsUsed,

                // Resurrection & Church
                Resurrections = player.Resurrections,
                ResurrectionsUsed = player.ResurrectionsUsed,
                MaxResurrections = player.MaxResurrections,
                PlaythroughDeaths = player.PlaythroughDeaths,
                PresentDays = player.PresentDays,
                PendingSpouseLetters = new List<string>(player.PendingSpouseLetters ?? new List<string>()),
                BannedFromChurch = player.BannedFromChurch,
                BlessingsReceived = player.BlessingsReceived,
                ChurchDonations = player.ChurchDonations,
                SacrificesMade = player.SacrificesMade,
                HealingsReceived = player.HealingsReceived,
                HasHolyWater = player.HasHolyWater,
                BardSongsLeft = player.BardSongsLeft,

                // Kingdom & Crime
                DaysInPower = player.DaysInPower,
                Thievery = player.Thievery,
                WantedLvl = player.WantedLvl,
                TaxRelief = player.TaxRelief,
                RoyTaxPaid = player.RoyTaxPaid,
                KingVotePoll = player.KingVotePoll,
                KingLastVote = player.KingLastVote,
                ThroneChallengedToday = player.ThroneChallengedToday,
                TotalExecutions = player.TotalExecutions,
                ExecutionsToday = player.ExecutionsToday,
                PlayerImprisonedToday = player.PlayerImprisonedToday,
                NPCsImprisonedToday = player.NPCsImprisonedToday,

                // Family & Misc
                Kids = player.Kids,
                DisRes = player.DisRes,
                AgePlus = player.AgePlus,

                // Attributes
                Strength = player.Strength,
                Defence = player.Defence,
                Stamina = player.Stamina,
                Agility = player.Agility,
                Charisma = player.Charisma,
                Dexterity = player.Dexterity,
                Wisdom = player.Wisdom,
                Intelligence = player.Intelligence,
                Constitution = player.Constitution,
                Mana = player.Mana,
                MaxMana = player.MaxMana,

                // Equipment and items (CRITICAL FIXES)
                Healing = player.Healing,     // POTIONS
                ManaPotions = player.ManaPotions, // MANA POTIONS
                Antidotes = player.Antidotes,     // ANTIDOTES
                WeapPow = player.WeapPow,     // WEAPON POWER
                ArmPow = player.ArmPow,       // ARMOR POWER
                
                // Character details
                Race = player.Race,
                Class = player.Class,
                Sex = (char)((int)player.Sex),
                Orientation = (int)player.Orientation,
                Age = player.Age,
                Difficulty = player.Difficulty,
                NightmareStartLevel = player.NightmareStartLevel,
                
                // Game state
                CurrentLocation = player.Location.ToString(),
                TurnCount = player.TurnCount,  // World simulation turn counter
                TurnsRemaining = player.TurnsRemaining,
                GameTimeMinutes = player.GameTimeMinutes,
                DaysInPrison = player.DaysInPrison,
                PrisonCountedAt = player.PrisonCountedAt,
                IsMurderConvict = player.IsMurderConvict,
                CellDoorOpen = player.CellDoorOpen,
                RescuedBy = player.RescuedBy ?? "",
                PrisonEscapes = player.PrisonEscapes,

                // Daily limits
                Fights = player.Fights,
                PFights = player.PFights,
                TFights = player.TFights,
                Thiefs = player.Thiefs,
                Brawls = player.Brawls,
                Assa = player.Assa,
                DarkNr = player.DarkNr,
                ChivNr = player.ChivNr,
                
                // Items and equipment
                Items = player.Item?.ToArray() ?? new int[0],
                ItemTypes = player.ItemType?.Select(t => (int)t).ToArray() ?? new int[0],

                // NEW: Modern RPG Equipment System
                EquippedItems = player.EquippedItems?.ToDictionary(
                    kvp => (int)kvp.Key,
                    kvp => kvp.Value
                ) ?? new Dictionary<int, int>(),

                // Curse status for equipped items
                WeaponCursed = player.WeaponCursed,
                ArmorCursed = player.ArmorCursed,
                ShieldCursed = player.ShieldCursed,

                // Player inventory (dungeon loot items)
                // issue #112/#111: single source of truth (InventoryItemData.FromItem) so every stat,
                // the cursed/identified flags, MinLevel, Rarity, and all LootEffects round-trip.
                Inventory = player.Inventory?.Select(InventoryItemData.FromItem).ToList() ?? new List<InventoryItemData>(),

                // Dynamic equipment (items equipped from dungeon loot that need definitions saved)
                // Must include dynamic IDs from BOTH player's equipped items AND companion equipped items,
                // otherwise companion dynamic equipment vanishes on reload (the ID is saved but the
                // Equipment object definition is lost).
                DynamicEquipment = CollectAllDynamicEquipmentIds(player)
                    .Select(id => EquipmentDatabase.GetById(id))
                    .Where(equip => equip != null)
                    .Select(equip => new DynamicEquipmentData
                {
                    Id = equip.Id,
                    Name = equip.Name,
                    Description = equip.Description ?? "",
                    Slot = (int)equip.Slot,
                    WeaponPower = equip.WeaponPower,
                    ArmorClass = equip.ArmorClass,
                    ShieldBonus = equip.ShieldBonus,
                    BlockChance = equip.BlockChance,
                    StrengthBonus = equip.StrengthBonus,
                    DexterityBonus = equip.DexterityBonus,
                    ConstitutionBonus = equip.ConstitutionBonus,
                    IntelligenceBonus = equip.IntelligenceBonus,
                    WisdomBonus = equip.WisdomBonus,
                    CharismaBonus = equip.CharismaBonus,
                    MaxHPBonus = equip.MaxHPBonus,
                    MaxManaBonus = equip.MaxManaBonus,
                    DefenceBonus = equip.DefenceBonus,
                    MinLevel = equip.MinLevel,
                    Value = equip.Value,
                    IsCursed = equip.IsCursed,
                    Rarity = (int)equip.Rarity,
                        Family = equip.Family ?? "",
                        EnchantBase = equip.EnchantBase ?? "",   // v1.2.5: the pre-enchant form, for full removal
                    WeaponType = (int)equip.WeaponType,
                    Handedness = (int)equip.Handedness,
                    ArmorType = (int)equip.ArmorType,
                    StaminaBonus = equip.StaminaBonus,
                    AgilityBonus = equip.AgilityBonus,
                    CriticalChanceBonus = equip.CriticalChanceBonus,
                    CriticalDamageBonus = equip.CriticalDamageBonus,
                    MagicResistance = equip.MagicResistance,
                    PoisonDamage = equip.PoisonDamage,
                    LifeSteal = equip.LifeSteal,
                    HasFireEnchant = equip.HasFireEnchant,
                    HasFrostEnchant = equip.HasFrostEnchant,
                    HasLightningEnchant = equip.HasLightningEnchant,
                    HasPoisonEnchant = equip.HasPoisonEnchant,
                    HasHolyEnchant = equip.HasHolyEnchant,
                    HasShadowEnchant = equip.HasShadowEnchant,
                    ManaSteal = equip.ManaSteal,
                    ArmorPiercing = equip.ArmorPiercing,
                    Thorns = equip.Thorns,
                    HPRegen = equip.HPRegen,
                    ManaRegen = equip.ManaRegen,
                    WeightClass = (int)equip.WeightClass,
                    StrengthRequired = equip.StrengthRequired,
                    RequiresGood = equip.RequiresGood,
                    RequiresEvil = equip.RequiresEvil,
                    ClassRestrictions = equip.ClassRestrictions?.Select(c => (int)c).ToList(),
                    IsUnique = equip.IsUnique,
                    HasBossSlayer = equip.HasBossSlayer,
                    HasTitanResolve = equip.HasTitanResolve,
                    IsIdentified = equip.IsIdentified
                }).ToList(),

                // Base stats
                BaseStrength = player.BaseStrength,
                BaseDexterity = player.BaseDexterity,
                BaseConstitution = player.BaseConstitution,
                BaseIntelligence = player.BaseIntelligence,
                BaseWisdom = player.BaseWisdom,
                BaseCharisma = player.BaseCharisma,
                BaseMaxHP = player.BaseMaxHP,
                BaseMaxMana = player.BaseMaxMana,
                BaseDefence = player.BaseDefence,
                BaseStamina = player.BaseStamina,
                BaseAgility = player.BaseAgility,

                // Ruler status
                King = player.King,

                // Social/Team
                Team = player.Team,
                TeamPassword = player.TeamPW,
                IsTeamLeader = player.CTurf,
                TeamRec = player.TeamRec,
                BGuard = player.BGuard,
                CityTaxEarnedThisWeek = player.CityTaxEarnedThisWeek,
                CityTaxEarnedLifetime = player.CityTaxEarnedLifetime,

                // Status
                Chivalry = player.Chivalry,
                Darkness = player.Darkness,
                Fame = player.Fame,
                Mental = player.Mental,
                MentalSchema = GameConfig.MentalSchemaCurrent, // v1.1.15: always write the current schema
                MentalStrainRemainder = player.MentalStrainRemainder,
                WillowDraughts = player.WillowDraughts,
                MentalRecoveryUsedToday = (int)player.MentalRecoveryUsedToday,
                MentalBroken = player.MentalBroken,
                MentalHintShown = player.MentalHintShown,
                MentalDrugBoost = player.MentalDrugBoost,
                MentalDrugUses = player.MentalDrugUses,
                MentalLastDrugDay = player.MentalLastDrugDay,
                Poison = player.Poison,
                PoisonTurns = player.PoisonTurns,

                // Active status effects (convert enum keys to int)
                ActiveStatuses = player.ActiveStatuses?.ToDictionary(
                    kvp => (int)kvp.Key,
                    kvp => kvp.Value
                ) ?? new Dictionary<int, int>(),

                GnollP = player.GnollP,
                Addict = player.Addict,
                SteroidDays = player.SteroidDays,
                DrugEffectDays = player.DrugEffectDays,
                ActiveDrug = (int)player.ActiveDrug,
                Mercy = player.Mercy,

                // Disease status
                Blind = player.Blind,
                Plague = player.Plague,
                Smallpox = player.Smallpox,
                Measles = player.Measles,
                Leprosy = player.Leprosy,
                LoversBane = player.LoversBane,

                // Divine Wrath System
                DivineWrathLevel = player.DivineWrathLevel,
                AngeredGodName = player.AngeredGodName ?? "",
                BetrayedForGodName = player.BetrayedForGodName ?? "",
                DivineWrathPending = player.DivineWrathPending,
                DivineWrathTurnsRemaining = player.DivineWrathTurnsRemaining,

                // Royal Loan
                RoyalLoanAmount = player.RoyalLoanAmount,
                RoyalLoanDueDay = player.RoyalLoanDueDay,
                RoyalLoanBountyPosted = player.RoyalLoanBountyPosted,

                // Noble Title
                NobleTitle = player.NobleTitle,
                IsKnighted = player.IsKnighted,
                FamilySurname = player.FamilySurname, // v0.65.1 marriage surname
                TeammateDisabledAbilities = player.TeammateDisabledAbilities, // v0.65
                TeammateStances = player.TeammateStances, // v1.1.3
                SharedPotionBelt = player.SharedPotionBelt, // v1.1.3
                TeammateDisabledSpells = player.TeammateDisabledSpells,

                // v0.60.11: Anchor Road Gauntlet champion tier.
                ArenaChampionTier = player.ArenaChampionTier,

                // Royal Mercenaries
                RoyalMercenaries = player.RoyalMercenaries?.Count > 0
                    ? player.RoyalMercenaries.Select(m => new RoyalMercenarySaveData
                    {
                        Name = m.Name,
                        Role = m.Role,
                        ClassId = (int)m.Class,
                        Sex = (int)m.Sex,
                        Level = m.Level,
                        HP = m.HP,
                        MaxHP = m.MaxHP,
                        Mana = m.Mana,
                        MaxMana = m.MaxMana,
                        Strength = m.Strength,
                        Defence = m.Defence,
                        WeapPow = m.WeapPow,
                        ArmPow = m.ArmPow,
                        Agility = m.Agility,
                        Dexterity = m.Dexterity,
                        Wisdom = m.Wisdom,
                        Intelligence = m.Intelligence,
                        Constitution = m.Constitution,
                        Healing = m.Healing
                    }).ToList()
                    : null,

                // Blood Price / Murder Weight System
                MurderWeight = player.MurderWeight,
                PermakillLog = player.PermakillLog ?? new(),
                LastMurderWeightDecay = player.LastMurderWeightDecay,

                // Immortal Ascension System
                HasEarnedAltSlot = player.HasEarnedAltSlot,
                IsImmortal = player.IsImmortal,
                DivineName = player.DivineName,
                GodLevel = player.GodLevel,
                GodExperience = player.GodExperience,
                DeedsLeft = player.DeedsLeft,
                GodAlignment = player.GodAlignment,
                AscensionDate = player.AscensionDate,
                WorshippedGod = player.WorshippedGod,
                GodFavor = player.GodFavor,
                GodFavorGod = player.GodFavorGod ?? "",
                GodFavorSchema = player.GodFavorSchema, // 1.2.0: the character's own schema, so a load that skipped the migration repeats it
                GodFavorDayGains = new Dictionary<string, int>(player.GodFavorDayGains ?? new Dictionary<string, int>()),
                DaysSinceDevotion = player.DaysSinceDevotion,
                DaysSinceSpellCast = player.DaysSinceSpellCast,
                LastGodSwitchDay = player.LastGodSwitchDay,
                MiracleUsedToday = player.MiracleUsedToday,
                ChastisedToday = player.ChastisedToday?.ToList() ?? new List<string>(),
                GodStandingPenalties = new Dictionary<string, int>(player.GodStandingPenalties ?? new Dictionary<string, int>()),
                GodStandingPenaltyWeek = player.GodStandingPenaltyWeek,
                WeeklyGodWeek = player.WeeklyGodWeek,
                WeeklyGod = player.WeeklyGod ?? "",
                DivineDomain = player.DivineDomain ?? "",
                DivineBlessingCombats = player.DivineBlessingCombats,
                DivineBlessingBonus = player.DivineBlessingBonus,
                DivineBoonConfig = player.DivineBoonConfig ?? "",
                MudTitle = player.MudTitle ?? "",

                // Combat statistics (kill/death counts)
                MKills = (int)player.MKills,
                MDefeats = (int)player.MDefeats,
                PKills = (int)player.PKills,
                PDefeats = (int)player.PDefeats,

                // Character settings
                DevMenuUsed = player.DevMenuUsed,
                AutoHeal = player.AutoHeal,
                CombatSpeed = player.CombatSpeed,
                SkipIntimateScenes = player.SkipIntimateScenes,
                ScreenReaderMode = player.ScreenReaderMode,
                CompactMode = player.CompactMode,
                AutoLook = player.AutoLook,
                DungeonAutoMap = player.DungeonAutoMap,
                DisableCharacterMonsterArt = player.DisableCharacterMonsterArt,
                Language = player.Language ?? "en",
                ColorTheme = player.ColorTheme,
                AutoLevelUp = player.AutoLevelUp,
                AutoEquipDisabled = player.AutoEquipDisabled,
                AutoCombatHealPercent = player.AutoCombatHealPercent, // v1.1.13: auto-combat potion threshold
                ClassicMainStreet = player.ClassicMainStreet, // v1.1.14: true when classic is shown, for older builds
                DistrictsMainStreet = player.DistrictsMainStreet, // 2.0: Main Street layout preference
                ClassicTipDraws = player.ClassicTipDraws, // v1.1.14: switch-to-classic tip count
                MenuKeysNeedEnter = player.MenuKeysNeedEnter, // v1.1.15: menu keys need Enter preference
                WebMenuKeysNeedEnter = player.WebMenuKeysNeedEnter, // 1.3.9: the web client's menu keys preference
                DateFormatPreference = player.DateFormatPreference,
                AutoRedistributeXP = player.AutoRedistributeXP,
                Specialization = (int)player.Specialization,
                TeamXPPercent = player.TeamXPPercent,
                TeamXPIsExplicit = player.TeamXPIsExplicit,
                TeamXPEvenSplit = player.TeamXPEvenSplit,
                Loyalty = player.Loyalty,
                Haunt = player.Haunt,
                Master = player.Master,
                WellWish = player.WellWish,

                // Physical appearance
                Height = player.Height,
                Weight = player.Weight,
                Eyes = player.Eyes,
                Hair = player.Hair,
                Skin = player.Skin,

                // Character flavor text
                Phrases = player.Phrases?.ToList() ?? new List<string>(),
                Description = player.Description?.ToList() ?? new List<string>(),
                
                // Relationships
                Relationships = SerializeRelationships(player),

                // Romance Tracker Data
                RomanceData = RomanceTracker.Instance.ToSaveData(),

                // Quests (only this player's claimed quests, not the entire database)
                ActiveQuests = SerializePlayerQuests(player),
                
                // Achievements (for Player type)
                Achievements = (player as Player)?.Achievements ?? new Dictionary<string, bool>(),

                // Learned combat abilities
                LearnedAbilities = player.LearnedAbilities?.ToList() ?? new List<string>(),

                // Combat quickbar
                Quickbar = player.Quickbar?.ToList() ?? new List<string?>(),

                // Training system
                Trains = player.Trains,
                TrainingPoints = player.TrainingPoints,
                SkillProficiencies = player.SkillProficiencies?.ToDictionary(
                    kvp => kvp.Key,
                    kvp => (int)kvp.Value) ?? new Dictionary<string, int>(),
                SkillTrainingProgress = player.SkillTrainingProgress ?? new Dictionary<string, int>(),

                // v0.57.14: chat mutes
                MutedChannels = player.MutedChannels?.ToList() ?? new List<string>(),

                // Gold-based stat training (v0.30.9)
                StatTrainingCounts = player.StatTrainingCounts ?? new Dictionary<string, int>(),
                UnpaidWageDays = player.UnpaidWageDays ?? new Dictionary<string, int>(),
                CraftingMaterials = player.CraftingMaterials ?? new Dictionary<string, int>(),

                // Spells and skills
                Spells = player.Spell ?? new List<List<bool>>(),
                Skills = player.Skill ?? new List<int>(),

                // Legacy equipment slots
                LHand = player.LHand,
                RHand = player.RHand,
                Head = player.Head,
                Body = player.Body,
                Arms = player.Arms,
                LFinger = player.LFinger,
                RFinger = player.RFinger,
                Legs = player.Legs,
                Feet = player.Feet,
                Waist = player.Waist,
                Neck = player.Neck,
                Neck2 = player.Neck2,
                Face = player.Face,
                Shield = player.Shield,
                Hands = player.Hands,
                ABody = player.ABody,

                // Combat flags
                Immortal = player.Immortal,
                BattleCry = player.BattleCry ?? "",
                BGuardNr = player.BGuardNr,

                // Timestamps
                LastLogin = (player as Player)?.LastLogin ?? DateTime.Now,
                AccountCreated = (player as Player)?.AccountCreated ?? DateTime.Now,

                // Gym cooldown timers
                LastStrengthTraining = player.LastStrengthTraining,
                LastDexterityTraining = player.LastDexterityTraining,
                LastTugOfWar = player.LastTugOfWar,
                LastWrestling = player.LastWrestling,

                // Player statistics - update session time before saving
                Statistics = UpdateAndGetStatistics(player),

                // Player achievements
                AchievementsData = SerializeAchievements(player),

                // Home Upgrade System (v0.44.0 overhaul)
                HomeLevel = player.HomeLevel,
                ChestLevel = player.ChestLevel,
                TrainingRoomLevel = player.TrainingRoomLevel,
                GardenLevel = player.GardenLevel,
                BedLevel = player.BedLevel,
                HearthLevel = player.HearthLevel,
                HasTrophyRoom = player.HasTrophyRoom,
                HasTeleportCircle = player.HasTeleportCircle,
                HasLegendaryArmory = player.HasLegendaryArmory,
                HasVitalityFountain = player.HasVitalityFountain,
                HasStudy = player.HasStudy,
                HasServants = player.HasServants,
                HasReinforcedDoor = player.HasReinforcedDoor,
                PermanentDamageBonus = player.PermanentDamageBonus,
                PermanentDefenseBonus = player.PermanentDefenseBonus,
                BonusMaxHP = player.BonusMaxHP,
                BonusWeapPow = player.BonusWeapPow,
                BonusArmPow = player.BonusArmPow,
                HomeRestsToday = player.HomeRestsToday,
                HerbsGatheredToday = player.HerbsGatheredToday,
                WellRestedCombats = player.WellRestedCombats,
                WellRestedBonus = player.WellRestedBonus,
                Fatigue = player.Fatigue,
                LoversBlissCombats = player.LoversBlissCombats,
                LoversBlissBonus = player.LoversBlissBonus,
                CycleExpMultiplier = player.CycleExpMultiplier,
                ChestContents = SerializeChestContents(player),

                // Herb pouch inventory (v0.48.5)
                HerbHealing = player.HerbHealing,
                HerbIronbark = player.HerbIronbark,
                HerbFirebloom = player.HerbFirebloom,
                HerbSwiftthistle = player.HerbSwiftthistle,
                HerbStarbloom = player.HerbStarbloom,
                HerbBuffType = player.HerbBuffType,
                HerbBuffCombats = player.HerbBuffCombats,
                HerbBuffValue = player.HerbBuffValue,
                HerbExtraAttacks = player.HerbExtraAttacks,

                // God Slayer buff (v0.49.3)
                GodSlayerCombats = player.GodSlayerCombats,
                GodSlayerDamageBonus = player.GodSlayerDamageBonus,
                GodSlayerDefenseBonus = player.GodSlayerDefenseBonus,

                // Song buff properties (Music Shop performances)
                SongBuffType = player.SongBuffType,
                SongBuffCombats = player.SongBuffCombats,
                SongBuffValue = player.SongBuffValue,
                SongBuffValue2 = player.SongBuffValue2,
                HeardLoreSongs = player.HeardLoreSongs?.ToList() ?? new List<int>(),

                // Food buff properties (Inn meals)
                FoodBuffType = player.FoodBuffType,
                FoodBuffCombats = player.FoodBuffCombats,
                FoodBuffValue = player.FoodBuffValue,
                MealsToday = player.MealsToday,
                InnDuelsToday = player.InnDuelsToday,
                TavernStrangerTalkedToday = player.TavernStrangerTalkedToday,

                // Dungeon Settlements & Wilderness (v0.49.4)
                VisitedSettlements = player.VisitedSettlements?.ToList() ?? new List<string>(),
                SettlementLoreRead = player.SettlementLoreRead?.ToList() ?? new List<string>(),
                WildernessExplorationsToday = player.WildernessExplorationsToday,
                WildernessRevisitsToday = player.WildernessRevisitsToday,
                WildernessDiscoveries = player.WildernessDiscoveries?.ToList() ?? new List<string>(),

                // Dark Pact & Evil Deed tracking (v0.49.4)
                DarkPactCombats = player.DarkPactCombats,
                DarkPactDamageBonus = player.DarkPactDamageBonus,
                HasShatteredSealFragment = player.HasShatteredSealFragment,
                HasTouchedTheVoid = player.HasTouchedTheVoid,

                // NPC Settlement buffs (v0.49.5)
                SettlementBuffType = player.SettlementBuffType,
                SettlementBuffCombats = player.SettlementBuffCombats,
                SettlementBuffValue = player.SettlementBuffValue,
                SmugglersCachePurchases = player.SmugglersCachePurchases,   // 1.3.10 (P6)
                SettlementGoldClaimedToday = player.SettlementGoldClaimedToday,
                SettlementHerbClaimedToday = player.SettlementHerbClaimedToday,
                SettlementShrineUsedToday = player.SettlementShrineUsedToday,
                JailbreakAttemptedToday = player.JailbreakAttemptedToday,
                SettlementCircleUsedToday = player.SettlementCircleUsedToday,
                SettlementWorkshopUsedToday = player.SettlementWorkshopUsedToday,
                WorkshopBuffCombats = player.WorkshopBuffCombats,

                // Faction consumable properties (v0.40.2)
                PoisonCoatingCombats = player.PoisonCoatingCombats,
                ActivePoisonType = (int)player.ActivePoisonType,
                PoisonVials = player.PoisonVials,
                SmokeBombs = player.SmokeBombs,
                InnerSanctumLastDay = player.InnerSanctumLastDay,

                // Daily tracking (real-world-date based)
                LastDailyResetBoundary = player.LastDailyResetBoundary,
                PendingWageReceipts = player.PendingWageReceipts,
                SmiteChargesRemaining = player.SmiteChargesRemaining,
                LastPrayerRealDate = player.LastPrayerRealDate,
                LastInnerSanctumRealDate = player.LastInnerSanctumRealDate,
                LastBindingOfSoulsRealDate = player.LastBindingOfSoulsRealDate,
                SethFightsToday = player.SethFightsToday,
                ArmWrestlesToday = player.ArmWrestlesToday,
                SethDefeatsTotal = player.SethDefeatsTotal,
                RoyQuestsToday = player.RoyQuestsToday,
                Quests = player.Quests,
                RoyQuests = player.RoyQuests,

                // Dark Alley Overhaul (v0.41.0)
                GroggoShadowBlessingDex = player.GroggoShadowBlessingDex,
                TimedStatBuffs = TimedStatBuffData.FromBuffs(player.TimedStatBuffs),   // 1.2.0
                ArtifactStatsApplied = player.ArtifactStatsApplied,   // 1.2.0
                CycleStatBonusApplied = player.CycleStatBonusApplied,   // 1.2.0
                VoidreaverConstitutionApplied = player.VoidreaverConstitutionApplied,   // 1.3.7
                SteroidShopPurchases = player.SteroidShopPurchases,
                AlchemistINTBoosts = player.AlchemistINTBoosts,
                GamblingRoundsToday = player.GamblingRoundsToday,
                PitFightsToday = player.PitFightsToday,
                DesecrationsToday = player.DesecrationsToday,
                ConfessionsToday = player.ConfessionsToday,
                MurdersToday = player.MurdersToday,
                ReforgesToday = player.ReforgesToday,
                SparesToday = player.SparesToday,
                TeamWarsToday = player.TeamWarsToday,
                DrinkingGamesToday = player.DrinkingGamesToday,
                LoveStreetVisitsToday = player.LoveStreetVisitsToday,
                IntimateEncountersToday = player.IntimateEncountersToday,
                GauntletRunsToday = player.GauntletRunsToday,
                MarshToadAntidoteClaimedToday = player.MarshToadAntidoteClaimedToday,
                TributeDemandsToday = player.TributeDemandsToday,           // v0.62.x Phase 3
                FreeBlessingClaimedToday = player.FreeBlessingClaimedToday, // v0.62.x Phase 3
                MercContractsCompleted = player.MercContractsCompleted,     // v0.62.x Phase 4 (Mercenary board)
                MercContractsClaimedToday = player.MercContractsClaimedToday,
                LastMercBoardRefreshUtc = player.LastMercBoardRefreshUtc,
                DailyMercStandingGain = player.DailyMercStandingGain != null
                    ? new Dictionary<int, int>(player.DailyMercStandingGain)
                    : new Dictionary<int, int>(),
                // v0.62.x Phase 5 (Black Market rotation)
                BlackMarketStockSeed = player.BlackMarketStockSeed,
                LastBlackMarketRefreshUtc = player.LastBlackMarketRefreshUtc,
                BlackMarketStock = player.CachedBlackMarketStock?.Select(InventoryItemData.FromItem).ToList(),
                // v0.62.x Phase 6 (Sanctum)
                AlmsGivenToday = player.AlmsGivenToday,
                OrphanageGiftsToday = player.OrphanageGiftsToday,
                HospiceTithesToday = player.HospiceTithesToday,
                LifetimeCharityGoldDonated = player.LifetimeCharityGoldDonated,
                AttunedShrineId = player.AttunedShrineId ?? "",
                AttunedShrineExpiresUtc = player.AttunedShrineExpiresUtc,
                AttunedShrineExpiresGameDay = player.AttunedShrineExpiresGameDay,
                ShrineFavor = player.ShrineFavor != null ? new Dictionary<string, int>(player.ShrineFavor) : new Dictionary<string, int>(),
                DiscoveredFeatureIds = player.DiscoveredFeatureIds != null ? new List<string>(player.DiscoveredFeatureIds) : new List<string>(),
                // v0.63.0 slice 2/3
                RecognizedChildren = player.RecognizedChildren != null ? new List<string>(player.RecognizedChildren) : new List<string>(),
                PermadeathInheritanceClaimed = player.PermadeathInheritanceClaimed,
                CompletedFamilyArcs = player.CompletedFamilyArcs,
                CompletedArcChildNames = player.CompletedArcChildNames != null ? new List<string>(player.CompletedArcChildNames) : new List<string>(),
                PetRoster = player.PetRoster?.Select(p => new PetSaveData
                {
                    Id = p.Id,
                    Name = p.Name,
                    TamedAtUtc = p.TamedAtUtc,
                    Level = p.Level,
                    Experience = p.Experience
                }).ToList() ?? new List<PetSaveData>(),
                ActivePetId = player.ActivePetId ?? "",
                LastPartnerBondingUtc = player.LastPartnerBondingUtc,
                LastRiteOfReturnUtc = player.LastRiteOfReturnUtc,
                DyingMessages = player.DyingMessages?.Select(m => new DyingMessageSaveData { Recipient = m.Recipient, Elder = m.Elder, Gold = m.Gold }).ToList()
                    ?? new List<DyingMessageSaveData>(),   // 1.3.10
                LoanAmount = player.LoanAmount,
                LoanDaysRemaining = player.LoanDaysRemaining,
                LoanInterestAccrued = player.LoanInterestAccrued,
                DarkAlleyReputation = player.DarkAlleyReputation,
                DrugTolerance = player.DrugTolerance?.Count > 0 ? new Dictionary<int, int>(player.DrugTolerance) : null,
                SafeHouseResting = player.SafeHouseResting,

                // Daily Login Streak (v0.52.0)
                LoginStreak = player.LoginStreak,
                LongestLoginStreak = player.LongestLoginStreak,
                LastLoginDate = player.LastLoginDate,

                // Blood Moon Event (v0.52.0)
                BloodMoonDay = player.BloodMoonDay,
                IsBloodMoon = player.IsBloodMoon,

                // Weekly Power Rankings (v0.52.0)
                WeeklyRank = player.WeeklyRank,
                PreviousWeeklyRank = player.PreviousWeeklyRank,
                RivalName = player.RivalName,
                RivalLevel = player.RivalLevel,

                // Recurring Duelist Rival
                RecurringDuelist = SerializeRecurringDuelist(player),

                // Dungeon progression
                ClearedSpecialFloors = player.ClearedSpecialFloors ?? new HashSet<int>(),

                // Dungeon floor persistence
                DungeonFloorStates = SerializeDungeonFloorStates(player),
                LastDungeonFloor = player.LastDungeonFloor,

                // Hint system - which hints have been shown
                HintsShown = player.HintsShown ?? new HashSet<string>(),

                // Daily counters (v0.53.12)
                DrinksLeft = player.DrinksLeft,
                PrisonsLeft = player.PrisonsLeft,
                ExecuteLeft = player.ExecuteLeft,
                QuestsLeft = player.QuestsLeft,
                PrisonActivitiesToday = player.PrisonActivitiesToday
            };
        }

        /// <summary>
        /// Serialize dungeon floor states for saving
        /// </summary>
        private Dictionary<int, DungeonFloorStateData> SerializeDungeonFloorStates(Character player)
        {
            var result = new Dictionary<int, DungeonFloorStateData>();

            if (player.DungeonFloorStates == null)
                return result;

            foreach (var kvp in player.DungeonFloorStates)
            {
                var state = kvp.Value;
                var data = new DungeonFloorStateData
                {
                    FloorLevel = state.FloorLevel,
                    LastClearedAt = state.LastClearedAt,
                    LastVisitedAt = state.LastVisitedAt,
                    EverCleared = state.EverCleared,
                    IsPermanentlyClear = state.IsPermanentlyClear,
                    BossDefeated = state.BossDefeated,
                    CompletionBonusAwarded = state.CompletionBonusAwarded,
                    RestedOnThisFloor = state.RestedOnThisFloor,
                    CurrentRoomId = state.CurrentRoomId,
                    Rooms = new List<DungeonRoomStateData>()
                };

                foreach (var roomKvp in state.RoomStates)
                {
                    var roomState = roomKvp.Value;
                    data.Rooms.Add(new DungeonRoomStateData
                    {
                        RoomId = roomState.RoomId,
                        IsExplored = roomState.IsExplored,
                        IsCleared = roomState.IsCleared,
                        TreasureLooted = roomState.TreasureLooted,
                        TrapTriggered = roomState.TrapTriggered,
                        EventCompleted = roomState.EventCompleted,
                        PuzzleSolved = roomState.PuzzleSolved,
                        RiddleAnswered = roomState.RiddleAnswered,
                        LoreCollected = roomState.LoreCollected,
                        InsightGranted = roomState.InsightGranted,
                        MemoryTriggered = roomState.MemoryTriggered,
                        SecretBossDefeated = roomState.SecretBossDefeated,
                        ExaminedFeatures = roomState.ExaminedFeatures?.ToList()
                    });
                }

                result[kvp.Key] = data;
            }

            return result;
        }

        /// <summary>
        /// Serialize recurring duelist data for saving
        /// </summary>
        private DuelistData? SerializeRecurringDuelist(Character player)
        {
            string playerId = player.ID ?? player.Name;
            var duelistData = DungeonLocation.GetRecurringDuelist(playerId);
            if (duelistData.HasValue)
            {
                var duelist = duelistData.Value;
                return new DuelistData
                {
                    Name = duelist.Name,
                    Weapon = duelist.Weapon,
                    Level = duelist.Level,
                    TimesEncountered = duelist.TimesEncountered,
                    PlayerWins = duelist.PlayerWins,
                    PlayerLosses = duelist.PlayerLosses,
                    WasInsulted = duelist.WasInsulted,
                    IsDead = duelist.IsDead
                };
            }
            return null;
        }

        /// <summary>
        /// Serialize player achievements for saving
        /// </summary>
        private List<InventoryItemData>? SerializeChestContents(Character player)
        {
            var playerKey = (player is Player p ? p.RealName : player.Name2) ?? player.Name2;
            if (!UsurperRemake.Locations.HomeLocation.PlayerChests.TryGetValue(playerKey, out var chest) || chest.Count == 0)
                return null;

            // issue #112: same full-fidelity converter the player inventory uses, so chest-stored
            // reforged gear keeps its rarity (and all stats/effects) across save/load.
            return chest.Select(InventoryItemData.FromItem).ToList();
        }

        private PlayerAchievementsData SerializeAchievements(Character player)
        {
            return new PlayerAchievementsData
            {
                UnlockedAchievements = new HashSet<string>(player.Achievements.UnlockedAchievements),
                UnlockDates = new Dictionary<string, DateTime>(player.Achievements.UnlockDates)
            };
        }

        /// <summary>
        /// Update statistics session time and return for saving
        /// </summary>
        private PlayerStatistics UpdateAndGetStatistics(Character player)
        {
            player.Statistics.UpdateSessionTime();
            return player.Statistics;
        }
        
        private async Task<List<NPCData>> SerializeNPCs()
        {
            var npcData = new List<NPCData>();

            // In online mode, NPC data is authoritative in world_state table —
            // skip serializing 60 NPCs into every player save (saves ~9MB per player)
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                return npcData;

            // Get all NPCs from NPCSpawnSystem
            var worldNPCs = GetWorldNPCs();

            // Get current king for reference
            var currentKing = global::CastleLocation.GetCurrentKing();

            // v0.57.4: log NPCs with non-empty bags before we serialize them so
            // a player report like "I gave my spouse X and it disappeared" can
            // be traced to: did we write X to disk, or was the NPC's bag already
            // empty at save time? Only logs when bag has contents.
            int loggedBags = 0;
            foreach (var n in worldNPCs)
            {
                if (n?.Inventory == null || n.Inventory.Count == 0) continue;
                var bagSummary = string.Join(", ", n.Inventory.Take(3).Select(i => i?.Name ?? "?"));
                if (n.Inventory.Count > 3) bagSummary += $", +{n.Inventory.Count - 3} more";
                DebugLogger.Instance.LogInfo("NPC_BAG",
                    $"Serialize SAVING {n.DisplayName} bag ({n.Inventory.Count}): {bagSummary}");
                loggedBags++;
            }
            if (loggedBags == 0)
                DebugLogger.Instance.LogDebug("NPC_BAG", "Serialize: no NPCs have bag contents to save");

            foreach (var npc in worldNPCs)
            {
                npcData.Add(new NPCData
                {
                    Id = npc.Id ?? Guid.NewGuid().ToString(),
                    CharacterID = npc.ID ?? "",  // Save the Character.ID property (used by RomanceTracker)
                    Name = npc.Name2 ?? npc.Name1,
                    Archetype = npc.Archetype ?? "citizen",
                    Level = npc.Level,
                    HP = npc.IsDowned ? Math.Max(1, npc.HP) : npc.HP,   // 1.3.3: a Downed ally is saved alive, never as a death
                    MaxHP = npc.MaxHP,
                    BaseMaxHP = npc.BaseMaxHP > 0 ? npc.BaseMaxHP : npc.MaxHP,  // Fallback to MaxHP if BaseMaxHP not set
                    BaseMaxMana = npc.BaseMaxMana > 0 ? npc.BaseMaxMana : npc.MaxMana,  // Fallback to MaxMana if BaseMaxMana not set
                    Location = npc.CurrentLocation ?? npc.Location.ToString(),

                    // Character stats
                    Experience = npc.Experience,
                    Strength = npc.Strength,
                    Defence = npc.Defence,
                    Agility = npc.Agility,
                    Dexterity = npc.Dexterity,
                    Mana = npc.Mana,
                    MaxMana = npc.MaxMana,
                    WeapPow = npc.WeapPow,
                    ArmPow = npc.ArmPow,

                    // Base stats (without equipment bonuses)
                    BaseStrength = npc.BaseStrength > 0 ? npc.BaseStrength : npc.Strength,
                    BaseDefence = npc.BaseDefence > 0 ? npc.BaseDefence : npc.Defence,
                    BaseDexterity = npc.BaseDexterity > 0 ? npc.BaseDexterity : npc.Dexterity,
                    BaseAgility = npc.BaseAgility > 0 ? npc.BaseAgility : npc.Agility,
                    BaseStamina = npc.BaseStamina > 0 ? npc.BaseStamina : npc.Stamina,
                    BaseConstitution = npc.BaseConstitution > 0 ? npc.BaseConstitution : npc.Constitution,
                    BaseIntelligence = npc.BaseIntelligence > 0 ? npc.BaseIntelligence : npc.Intelligence,
                    BaseWisdom = npc.BaseWisdom > 0 ? npc.BaseWisdom : npc.Wisdom,
                    BaseCharisma = npc.BaseCharisma > 0 ? npc.BaseCharisma : npc.Charisma,
                    BaseWeapPow = npc.BaseWeapPow, // v1.1.1: only the online path wrote these; RecalculateStats zeroed WeapPow/ArmPow on every single-player load
                    BaseArmPow = npc.BaseArmPow,

                    // Class and race
                    Class = npc.Class,
                    Race = npc.Race,
                    Sex = (char)npc.Sex,

                    // Team and political status - CRITICAL for persistence
                    Team = npc.Team ?? "",
                    IsTeamLeader = npc.CTurf,
                    IsKing = currentKing != null && currentKing.Name == npc.Name,

                    // v0.61.3: Potion counts. NPCs spawn with role-scaled potion
                    // counts (NPCSpawnSystem.cs:601-607) and the AI consumes them
                    // mid-combat at <30% HP. Pre-fix these were never serialized,
                    // so any potion consumption / player gift was wiped on the
                    // next save reload. NPCData fields are int; Character.Healing
                    // is long but values are bounded by NPCSpawnSystem caps so
                    // the int cast is safe.
                    HealingPotions = (int)npc.Healing,
                    ManaPotions = (int)npc.ManaPotions,

                    // Death status - permanent death tracking
                    IsDead = npc.IsDead,

                    // Lifecycle - aging and natural death
                    Age = npc.Age,
                    BirthDate = npc.BirthDate,
                    IsAgedDeath = npc.IsAgedDeath,
                    IsPermaDead = npc.IsPermaDead,
                    DeathDate = npc.DeathDate,
                    LastOnPlayerTeamAt = npc.LastOnPlayerTeamAt,   // v1.2.8 (H2)
                    PregnancyDueDate = npc.PregnancyDueDate,
                    PregnancyFatherName = npc.PregnancyFatherName,

                    // Lineage (v0.63.0 -- relationship completion slice 1).
                    // Set at FamilySystem.ConvertChildToNPC / WorldSimulator.OrphanBecomesNPC;
                    // empty / 0 / false for NPCs spawned via the immigration / starting-roster
                    // path (their parents predate simulation). See FamilySystem
                    // .GetFamilyRelation for the consumer.
                    MotherName = npc.MotherName ?? "",
                    FatherName = npc.FatherName ?? "",
                    MotherID = npc.MotherID ?? "",
                    FatherID = npc.FatherID ?? "",
                    OriginalMotherName = npc.OriginalMotherName ?? "",
                    OriginalFatherName = npc.OriginalFatherName ?? "",
                    SoulAtGraduation = npc.SoulAtGraduation,
                    WasRaisedByPlayer = npc.WasRaisedByPlayer,
                    VoidreaverConstitutionApplied = npc.VoidreaverConstitutionApplied,   // 1.3.7

                    // v0.64.0 Brain v2 Slice 1 cohort flag.
                    IsAIDriven = npc.IsAIDriven,

                    // Dialogue tracking. v0.57.18: cap at serialization time. The
                    // database tracks every dialogue line ever delivered to this NPC
                    // with no in-memory cap — across hundreds of sessions and 130+
                    // NPCs that's a per-save bloat surface. We only need recent IDs
                    // (to avoid repetition); the tail is irrelevant.
                    RecentDialogueIds = (NPCDialogueDatabase.GetRecentlyUsedIds(npc.Name2 ?? npc.Name1 ?? "") ?? new List<string>())
                        .TakeLast(GameConfig.MaxSerializedDialogueIdsPerNpc)
                        .ToList(),

                    // Social emergence
                    EmergentRole = npc.EmergentRole ?? "",
                    RoleStabilityTicks = npc.RoleStabilityTicks,

                    // Marriage status
                    IsMarried = npc.IsMarried,
                    Married = npc.Married,
                    SpouseName = npc.SpouseName ?? "",
                    MarriedTimes = npc.MarriedTimes,

                    // Faction affiliation
                    NPCFaction = npc.NPCFaction.HasValue ? (int)npc.NPCFaction.Value : -1,

                    // Divine worship
                    WorshippedGod = npc.WorshippedGod ?? "",

                    // Alignment
                    Chivalry = npc.Chivalry,
                    Darkness = npc.Darkness,

                    // AI state
                    PersonalityProfile = SerializePersonality(npc.Brain?.Personality),
                    Memories = SerializeMemories(npc.Brain?.Memory),
                    MemoryTimesKept = true,   // v1.1.13
                    CurrentGoals = SerializeGoals(npc.Brain?.Goals),
                    EmotionalState = SerializeEmotionalState(npc.Brain?.Emotions),

                    // Relationships
                    Relationships = SerializeNPCRelationships(npc),

                    // Enemies (grudges). v0.57.18: capped at serialization. NPCs
                    // accumulate grudges with no decay and no cap — every NPC who
                    // ever wronged them stays on the list forever. Keep the most
                    // recent N (the tail of the list, since grudges are appended).
                    Enemies = (npc.Enemies ?? new List<string>())
                        .TakeLast(GameConfig.MaxSerializedEnemiesPerNpc)
                        .ToList(),

                    // Inventory
                    Gold = npc.Gold,
                    BankGold = npc.BankGold,
                    Items = npc.Item?.ToArray() ?? new int[0],

                    // Market inventory for NPC trading. v0.65.5: capped (was uncapped; the one
                    // per-NPC collection with no serialize cap, a slow bloat vector x ~200 NPCs).
                    MarketInventory = (npc.MarketInventory ?? new List<Item>())
                        .Take(GameConfig.MaxSerializedNPCInventory)
                        .Select(MarketItemData.FromItem).ToList(),

                    // v0.57.4: personal bag (items players transferred to this NPC
                    // teammate via combat [T] / Home / Team Corner / dungeon viewer).
                    // Same Item ↔ InventoryItemData round-trip the player uses.
                    // issue #112: full-fidelity converter (carries rarity + all stats) so NPC-bag items round-trip.
                    // v0.65.5: capped to the most recent N (TakeLast) -- keeps the items the player most
                    // recently handed the NPC; was uncapped.
                    Inventory = (npc.Inventory ?? new List<Item>()).Where(i => i != null)
                        .TakeLast(GameConfig.MaxSerializedNPCInventory)
                        .Select(InventoryItemData.FromItem).ToList(),

                    // Modern RPG Equipment System - save equipped items
                    EquippedItems = npc.EquippedItems?.ToDictionary(
                        kvp => (int)kvp.Key,
                        kvp => kvp.Value
                    ) ?? new Dictionary<int, int>(),

                    // Save dynamic equipment that this NPC has equipped
                    // DynamicEquipmentStart = 100000; base equipment (Waist=10000, Face=11000, etc.) must NOT be saved as dynamic
                    DynamicEquipment = npc.EquippedItems?
                        .Where(kvp => kvp.Value >= 100000) // Dynamic equipment IDs start at 100000
                        .Select(kvp => EquipmentDatabase.GetById(kvp.Value))
                        .Where(equip => equip != null)
                        .Select(equip => new DynamicEquipmentData
                        {
                            Id = equip!.Id,
                            Name = equip.Name,
                            Description = equip.Description ?? "",
                            Slot = (int)equip.Slot,
                            WeaponPower = equip.WeaponPower,
                            ArmorClass = equip.ArmorClass,
                            ShieldBonus = equip.ShieldBonus,
                            BlockChance = equip.BlockChance,
                            StrengthBonus = equip.StrengthBonus,
                            DexterityBonus = equip.DexterityBonus,
                            ConstitutionBonus = equip.ConstitutionBonus,
                            IntelligenceBonus = equip.IntelligenceBonus,
                            WisdomBonus = equip.WisdomBonus,
                            CharismaBonus = equip.CharismaBonus,
                            MaxHPBonus = equip.MaxHPBonus,
                            MaxManaBonus = equip.MaxManaBonus,
                            DefenceBonus = equip.DefenceBonus,
                            MinLevel = equip.MinLevel,
                            Value = equip.Value,
                            IsCursed = equip.IsCursed,
                            Rarity = (int)equip.Rarity,
                        Family = equip.Family ?? "",
                        EnchantBase = equip.EnchantBase ?? "",   // v1.2.5: the pre-enchant form, for full removal
                            WeaponType = (int)equip.WeaponType,
                            Handedness = (int)equip.Handedness,
                            ArmorType = (int)equip.ArmorType,
                            StaminaBonus = equip.StaminaBonus,
                            AgilityBonus = equip.AgilityBonus,
                            CriticalChanceBonus = equip.CriticalChanceBonus,
                            CriticalDamageBonus = equip.CriticalDamageBonus,
                            MagicResistance = equip.MagicResistance,
                            PoisonDamage = equip.PoisonDamage,
                            LifeSteal = equip.LifeSteal,
                            HasFireEnchant = equip.HasFireEnchant,
                            HasFrostEnchant = equip.HasFrostEnchant,
                            HasLightningEnchant = equip.HasLightningEnchant,
                            HasPoisonEnchant = equip.HasPoisonEnchant,
                            HasHolyEnchant = equip.HasHolyEnchant,
                            HasShadowEnchant = equip.HasShadowEnchant,
                            ManaSteal = equip.ManaSteal,
                            ArmorPiercing = equip.ArmorPiercing,
                            Thorns = equip.Thorns,
                            HPRegen = equip.HPRegen,
                            ManaRegen = equip.ManaRegen,
                            WeightClass = (int)equip.WeightClass,
                            StrengthRequired = equip.StrengthRequired,
                            RequiresGood = equip.RequiresGood,
                            RequiresEvil = equip.RequiresEvil,
                            ClassRestrictions = equip.ClassRestrictions?.Select(c => (int)c).ToList(),
                            IsUnique = equip.IsUnique,
                            HasBossSlayer = equip.HasBossSlayer,
                            HasTitanResolve = equip.HasTitanResolve,
                            IsIdentified = equip.IsIdentified
                        }).ToList() ?? new List<DynamicEquipmentData>(),

                    // Skill proficiency
                    SkillProficiencies = npc.SkillProficiencies?.ToDictionary(
                        kvp => kvp.Key, kvp => (int)kvp.Value) ?? new Dictionary<string, int>(),
                    SkillTrainingProgress = npc.SkillTrainingProgress ?? new Dictionary<string, int>(),

                    // Hostility, social graph, and gang affiliation
                    IsHostile = npc.IsHostile,
                    // v0.57.18: cap at serialization. NPCs accumulate KnownCharacters
                    // entries as they meet other NPCs; never trimmed. With 130+ NPCs
                    // each potentially knowing every other, the social-graph footprint
                    // grows unboundedly. Keep the most recent N (the tail).
                    KnownCharacters = (npc.KnownCharacters ?? new List<string>())
                        .TakeLast(GameConfig.MaxSerializedKnownCharactersPerNpc)
                        .ToList(),
                    GangId = npc.GangId ?? "",

                    // Class specialization
                    Specialization = npc.Specialization
                });
            }

            await Task.CompletedTask;
            return npcData;
        }
        
        /// <summary>
        /// Helper method to get NPCs from the world
        /// </summary>
        private List<NPC> GetWorldNPCs()
        {
            // Get all active NPCs from NPCSpawnSystem
            return NPCSpawnSystem.Instance?.ActiveNPCs ?? new List<NPC>();
        }
        
        private WorldStateData SerializeWorldState()
        {
            return new WorldStateData
            {
                // Economic state
                BankInterestRate = GameConfig.DefaultBankInterest,

                // Political state
                CurrentRuler = GameEngine.Instance?.CurrentPlayer?.King == true ?
                              GameEngine.Instance.CurrentPlayer.Name2 : null,

                // World events
                ActiveEvents = SerializeActiveEvents(),

                // Active quests (only unclaimed board quests, not per-player claimed quests)
                ActiveQuests = SerializeWorldQuests(),

                // Shop inventories
                ShopInventories = SerializeShopInventories(),

                // News and history
                RecentNews = SerializeRecentNews(),

                // Marketplace listings
                MarketplaceListings = MarketplaceSystem.Instance.ToSaveData(),

                // NPC Settlement state (v0.49.5)
                Settlement = UsurperRemake.Systems.SettlementSystem.Instance?.ToSaveData(),

                // v1.0.4: names ever used by NPCs. Online keeps this in world_state instead.
                UsedNPCNames = UsurperRemake.BBS.DoorMode.IsOnlineMode
                    ? new List<string>()
                    : UsurperRemake.Systems.NPCNameRegistry.Export(),

                // v1.2: the bank's robbery reserve. Online keeps it in world_state; a per-player
                // copy would be stale, so write the initial value there and never read it back.
                BankVaultReserve = UsurperRemake.BBS.DoorMode.IsOnlineMode
                    ? GameConfig.BankVaultInitial
                    : UsurperRemake.Systems.BankVaultSystem.Current,

                // 1.2.4: the robbery attempts counter, same rule as the reserve
                BankRobberiesToday = UsurperRemake.BBS.DoorMode.IsOnlineMode ? 0 : UsurperRemake.Systems.BankVaultSystem.RobberyCount,
                BankRobberiesDate = UsurperRemake.BBS.DoorMode.IsOnlineMode ? "" : UsurperRemake.Systems.BankVaultSystem.RobberyDate
            };
        }
        
        private DailySettings SerializeDailySettings()
        {
            return new DailySettings
            {
                Mode = DailySystemManager.Instance.CurrentMode,
                LastResetTime = DailySystemManager.Instance.LastResetTime,
                AutoSaveEnabled = true,
                AutoSaveInterval = TimeSpan.FromMinutes(5)
            };
        }
        
        // Helper methods for serialization
        private Dictionary<string, float> SerializeRelationships(Character player)
        {
            // This would integrate with the relationship system
            return new Dictionary<string, float>();
        }
        
        /// <summary>
        /// Serialize only quests belonging to a specific player (claimed by them).
        /// Used for PlayerData — each player only needs their own quests in their save.
        /// </summary>
        private List<QuestData> SerializePlayerQuests(Character? player)
        {
            if (player == null) return new List<QuestData>();

            var playerName = player.Name2 ?? player.Name1 ?? "";
            var allQuests = QuestSystem.GetAllQuests(includeCompleted: false);

            // Also include abandoned quests so their status persists through save/load
            var abandonedQuests = QuestSystem.GetAllQuests(includeCompleted: true)
                .Where(q => q.IsAbandoned && !string.IsNullOrEmpty(q.Occupier) &&
                    string.Equals(q.Occupier, playerName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Only serialize quests claimed by or offered to this player
            var playerQuests = allQuests.Where(q =>
                (!string.IsNullOrEmpty(q.Occupier) && string.Equals(q.Occupier, playerName, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(q.OfferedTo) && string.Equals(q.OfferedTo, playerName, StringComparison.OrdinalIgnoreCase))
            ).Concat(abandonedQuests).DistinctBy(q => q.Id).ToList();

            var result = SerializeQuestList(playerQuests);
            return result;
        }

        /// <summary>
        /// Serialize unclaimed/board quests for WorldStateData.
        /// In single-player mode, this preserves the quest board between sessions.
        /// In online mode, quests are managed by the shared database so this is minimal.
        /// </summary>
        private List<QuestData> SerializeWorldQuests()
        {
            var allQuests = QuestSystem.GetAllQuests(includeCompleted: false);

            // Only serialize unclaimed board quests (no occupier) — not per-player claimed quests
            var worldQuests = allQuests.Where(q => string.IsNullOrEmpty(q.Occupier)).ToList();

            var result = SerializeQuestList(worldQuests);
            return result;
        }

        private List<QuestData> SerializeQuestList(List<Quest> quests)
        {
            var questDataList = new List<QuestData>();

            foreach (var quest in quests)
            {
                var questData = new QuestData
                {
                    Id = quest.Id,
                    Title = quest.Title,
                    Initiator = quest.Initiator,
                    Comment = quest.Comment,
                    TitleKey = quest.TitleKey,
                    TitleArgs = new List<string>(quest.TitleArgs),
                    CommentKey = quest.CommentKey,
                    CommentArgs = new List<string>(quest.CommentArgs),
                    InitiatorKey = quest.InitiatorKey,
                    Status = quest.IsAbandoned ? QuestStatus.Abandoned :
                             quest.Deleted ? QuestStatus.Completed :
                             QuestStatus.Active,
                    StartTime = quest.Date,
                    QuestType = (int)quest.QuestType,
                    QuestTarget = (int)quest.QuestTarget,
                    Difficulty = quest.Difficulty,
                    Occupier = quest.Occupier,
                    OccupiedDays = quest.OccupiedDays,
                    DaysToComplete = quest.DaysToComplete,
                    MinLevel = quest.MinLevel,
                    MaxLevel = quest.MaxLevel,
                    Reward = quest.Reward,
                    RewardType = (int)quest.RewardType,
                    Penalty = quest.Penalty,
                    PenaltyType = (int)quest.PenaltyType,
                    OfferedTo = quest.OfferedTo,
                    Forced = quest.Forced,
                    TargetNPCName = quest.TargetNPCName ?? "",
                    IsPlayerBounty = quest.IsPlayerBounty,
                    BountyGold = quest.BountyGold,   // v1.1.11
                    Objectives = new List<QuestObjectiveData>(),
                    Monsters = new List<QuestMonsterData>(),
                    // v0.62.x Phase 4 (Mercenary board): faction-issued freelance contract fields.
                    IsMercContract = quest.IsMercContract,
                    IssuingFaction = quest.IssuingFaction.HasValue ? (int)quest.IssuingFaction.Value : -1,
                    MercContractTier = quest.MercContractTier
                };

                // Serialize objectives
                foreach (var objective in quest.Objectives)
                {
                    questData.Objectives.Add(new QuestObjectiveData
                    {
                        Id = objective.Id,
                        Description = objective.Description,
                        DescriptionKey = objective.DescriptionKey,
                        DescriptionArgs = objective.DescriptionArgs != null
                            ? new List<string>(objective.DescriptionArgs)
                            : new List<string>(),
                        ObjectiveType = (int)objective.ObjectiveType,
                        TargetId = objective.TargetId,
                        TargetName = objective.TargetName,
                        RequiredProgress = objective.RequiredProgress,
                        CurrentProgress = objective.CurrentProgress,
                        IsOptional = objective.IsOptional,
                        BonusReward = objective.BonusReward,
                        TargetFloor = objective.TargetFloor   // 1.3.10
                    });
                }

                // Serialize monsters
                foreach (var monster in quest.Monsters)
                {
                    questData.Monsters.Add(new QuestMonsterData
                    {
                        MonsterType = monster.MonsterType,
                        Count = monster.Count,
                        MonsterName = monster.MonsterName
                    });
                }

                questDataList.Add(questData);
            }

            return questDataList;
        }
        
        private PersonalityData? SerializePersonality(PersonalityProfile? profile)
        {
            if (profile == null) return null;

            return new PersonalityData
            {
                // Core traits
                Aggression = profile.Aggression,
                Loyalty = profile.Loyalty,
                Intelligence = profile.Intelligence,
                Greed = profile.Greed,
                Compassion = profile.Sociability, // Use Sociability as Compassion
                Courage = profile.Courage,
                Honesty = profile.Trustworthiness, // Use Trustworthiness as Honesty
                Ambition = profile.Ambition,
                Vengefulness = profile.Vengefulness,
                Impulsiveness = profile.Impulsiveness,
                Caution = profile.Caution,
                Mysticism = profile.Mysticism,
                Patience = profile.Patience,

                // Romance/Intimacy traits
                Gender = profile.Gender,
                Orientation = profile.Orientation,
                IntimateStyle = profile.IntimateStyle,
                RelationshipPref = profile.RelationshipPref,
                Romanticism = profile.Romanticism,
                Sensuality = profile.Sensuality,
                Jealousy = profile.Jealousy,
                Commitment = profile.Commitment,
                Adventurousness = profile.Adventurousness,
                Exhibitionism = profile.Exhibitionism,
                Voyeurism = profile.Voyeurism,
                Flirtatiousness = profile.Flirtatiousness,
                Passion = profile.Passion,
                Tenderness = profile.Tenderness
            };
        }
        
        private List<MemoryData> SerializeMemories(MemorySystem? memory)
        {
            if (memory == null) return new List<MemoryData>();

            // v0.57.15: defensive cap at serialization time — keep top 30 by importance
            // so a pre-fix save (where memories grew unboundedly because the cap-by-age
            // never fired) self-heals on next save. Mirrors MemorySystem.MAX_MEMORIES.
            const int MaxMemoriesToSerialize = 30;
            var top = memory.AllMemories.Count <= MaxMemoriesToSerialize
                ? memory.AllMemories
                : memory.AllMemories
                    .OrderByDescending(m => m.Importance)
                    .ThenByDescending(m => m.Timestamp)
                    .Take(MaxMemoriesToSerialize)
                    .ToList();

            return top.Select(m => new MemoryData
            {
                Type = m.Type.ToString(),
                Description = m.Description,
                InvolvedCharacter = m.InvolvedCharacter ?? "",
                Importance = m.Importance,
                EmotionalImpact = m.EmotionalImpact,
                Timestamp = m.Timestamp
            }).ToList();
        }

        private List<GoalData> SerializeGoals(GoalSystem? goals)
        {
            if (goals == null) return new List<GoalData>();

            return goals.AllGoals.Select(g => new GoalData
            {
                Name = g.Name,
                Type = g.Type.ToString(),
                Priority = g.Priority,
                Progress = g.Progress,
                IsActive = g.IsActive,
                TargetValue = g.TargetValue,
                CurrentValue = g.CurrentValue,
                TargetCharacter = g.TargetCharacter ?? "" // v0.64.1: load-bearing for Slices 13/14b/19/20 + revenge completion
            }).ToList();
        }
        
        private EmotionalStateData? SerializeEmotionalState(EmotionalState? state)
        {
            if (state == null) return null;

            return new EmotionalStateData
            {
                Happiness = state.GetEmotionIntensity(EmotionType.Joy),
                Anger = state.GetEmotionIntensity(EmotionType.Anger),
                Fear = state.GetEmotionIntensity(EmotionType.Fear),
                Trust = state.GetEmotionIntensity(EmotionType.Gratitude),
                Confidence = state.GetEmotionIntensity(EmotionType.Confidence),
                Sadness = state.GetEmotionIntensity(EmotionType.Sadness),
                Greed = state.GetEmotionIntensity(EmotionType.Greed),
                Loneliness = state.GetEmotionIntensity(EmotionType.Loneliness),
                Envy = state.GetEmotionIntensity(EmotionType.Envy),
                Pride = state.GetEmotionIntensity(EmotionType.Pride),
                Hope = state.GetEmotionIntensity(EmotionType.Hope),
                Peace = state.GetEmotionIntensity(EmotionType.Peace)
            };
        }
        
        private Dictionary<string, float> SerializeNPCRelationships(NPC npc)
        {
            // Scale from internal -1..1 to dashboard-expected -100..100.
            // v0.57.18: cap at serialization to keep the per-NPC relationship dict
            // bounded. CharacterImpressions can grow to one entry per other NPC ever
            // met (and never prunes when those NPCs die or leave). Keep the strongest
            // |impressions| — those carry the most narrative/AI weight; weak/middling
            // entries can be re-formed through interaction.
            var impressions = npc.Brain?.Memory?.CharacterImpressions;
            if (impressions == null || impressions.Count == 0)
                return new Dictionary<string, float>();

            return impressions
                .OrderByDescending(kvp => Math.Abs(kvp.Value))
                .Take(GameConfig.MaxSerializedRelationshipsPerNpc)
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value * 100f);
        }
        
        /// <summary>
        /// 1.3.8: the read side of the saved Relationships, run by every NPC load right after the memories
        /// are replayed (GameEngine.RestoreNPCsLocked, WorldSimService.RestoreNPCsFromData). The saved
        /// opinions replace what the replay added: each saved key is set to its saved value back on the
        /// -1..1 scale. cap is the count the record's writer keeps. A record below it dropped nothing, so a
        /// key the replay made that the record lacks had decayed away and is removed; a full record had no
        /// room for it, so it keeps its replayed value. A record written before 1.1.13 (MemoryTimesKept
        /// false) with no saved opinions keeps the replay; a later one with none means no opinions.
        /// </summary>
        internal static void RestoreNPCRelationships(MemorySystem? memory, NPCData data, int cap)
        {
            if (memory == null || data == null) return;
            var saved = data.Relationships;
            bool any = saved != null && saved.Count > 0;
            if (!any && !data.MemoryTimesKept) return;
            var impressions = memory.CharacterImpressions;
            if (!any || saved!.Count < cap) impressions.Clear();
            if (!any) return;
            foreach (var kvp in saved!)
            {
                if (string.IsNullOrEmpty(kvp.Key)) continue;
                impressions[kvp.Key] = Math.Max(-1f, Math.Min(1f, kvp.Value / 100f));
            }
        }

        private List<WorldEventData> SerializeActiveEvents()
        {
            var eventDataList = new List<WorldEventData>();
            var activeEvents = WorldEventSystem.Instance.GetActiveEvents();

            foreach (var evt in activeEvents)
            {
                var eventData = new WorldEventData
                {
                    Id = Guid.NewGuid().ToString(),
                    Type = evt.Type.ToString(),
                    Title = evt.Title,
                    Description = evt.Description,
                    StartTime = DateTime.Now.AddDays(-evt.StartDay),
                    EndTime = DateTime.Now.AddDays(evt.DaysRemaining),
                    Parameters = new Dictionary<string, object>
                    {
                        ["DaysRemaining"] = evt.DaysRemaining,
                        ["StartDay"] = evt.StartDay
                    }
                };

                // Add effect parameters
                foreach (var effect in evt.Effects)
                {
                    eventData.Parameters[$"Effect_{effect.Key}"] = effect.Value;
                }

                eventDataList.Add(eventData);
            }

            // Also save global modifier state
            if (eventDataList.Count > 0 || WorldEventSystem.Instance.PlaguActive ||
                WorldEventSystem.Instance.WarActive || WorldEventSystem.Instance.FestivalActive)
            {
                var stateData = new WorldEventData
                {
                    Id = "GLOBAL_STATE",
                    Type = "GlobalState",
                    Title = "World State",
                    Description = WorldEventSystem.Instance.CurrentKingDecree,
                    Parameters = new Dictionary<string, object>
                    {
                        ["PlaguActive"] = WorldEventSystem.Instance.PlaguActive,
                        ["WarActive"] = WorldEventSystem.Instance.WarActive,
                        ["FestivalActive"] = WorldEventSystem.Instance.FestivalActive,
                        ["GlobalPriceModifier"] = WorldEventSystem.Instance.GlobalPriceModifier,
                        ["GlobalXPModifier"] = WorldEventSystem.Instance.GlobalXPModifier,
                        ["GlobalGoldModifier"] = WorldEventSystem.Instance.GlobalGoldModifier
                    }
                };
                eventDataList.Add(stateData);
            }

            return eventDataList;
        }
        
        private Dictionary<string, ShopInventoryData> SerializeShopInventories()
        {
            // This would serialize shop inventories
            return new Dictionary<string, ShopInventoryData>();
        }
        
        private List<NewsEntryData> SerializeRecentNews()
        {
            // This would serialize recent news
            return new List<NewsEntryData>();
        }
        
        /// <summary>
        /// Serialize all story systems state
        /// Note: Uses reflection to safely access properties that may or may not exist
        /// </summary>
        private StorySystemsData SerializeStorySystems()
        {
            var data = new StorySystemsData();

            // Ocean Philosophy - save awakening level and collected fragments
            try
            {
                var ocean = OceanPhilosophySystem.Instance;
                data.AwakeningLevel = ocean.AwakeningLevel;
                data.CollectedFragments = ocean.CollectedFragments.Select(f => (int)f).ToList();
                data.FirstRecruit = ocean.FirstRecruit;
                data.FirstLoss = ocean.FirstLoss;
                data.ExperiencedMoments = ocean.ExperiencedMoments.Select(m => (int)m).ToList();
                data.OceanInsightIds = ocean.InsightIds.ToList(); // v1.1.12
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"System not initialized: {ex.Message}"); }

            // 1.2.5: answered moral paradoxes, so none repeats after a reload, and the moral-type counters
            try
            {
                data.CompletedParadoxIds = MoralParadoxSystem.Instance.CompletedParadoxIds.ToList();
                var moral = MoralParadoxSystem.Instance;
                data.MoralUtilitarianChoices = moral.UtilitarianChoices;
                data.MoralDeontologicalChoices = moral.DeontologicalChoices;
                data.MoralVirtueChoices = moral.VirtueChoices;
                data.MoralNihilistChoices = moral.NihilistChoices;
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"System not initialized: {ex.Message}"); }

            // Grief System - save full grief state (multiple griefs, memories)
            try
            {
                var grief = GriefSystem.Instance;
                data.GriefStage = (int)grief.CurrentStage;  // Legacy field for backwards compatibility

                // Serialize full grief data
                var griefData = grief.Serialize();

                // Convert companion grief states
                data.ActiveGriefs = griefData.ActiveGrief?.Select(g => new GriefStateSaveData
                {
                    CompanionId = (int)g.CompanionId,
                    NpcId = g.NpcId,
                    CompanionName = g.CompanionName,
                    DeathType = (int)g.DeathType,
                    CurrentStage = (int)g.CurrentStage,
                    StageStartDay = g.StageStartDay,
                    GriefStartDay = g.GriefStartDay,
                    ResurrectionAttempts = g.ResurrectionAttempts,
                    IsComplete = g.IsComplete
                }).ToList() ?? new List<GriefStateSaveData>();

                // Convert memories
                data.GriefMemories = griefData.Memories?.Select(m => new GriefMemorySaveData
                {
                    CompanionId = (int)m.CompanionId,
                    NpcId = m.NpcId,
                    CompanionName = m.CompanionName,
                    MemoryText = m.MemoryText,
                    CreatedDay = m.CreatedDay
                }).ToList() ?? new List<GriefMemorySaveData>();

                if (data.ActiveGriefs.Count > 0 || data.GriefMemories.Count > 0)
                {
                }
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"System not initialized: {ex.Message}"); }

            // Story Progression - save cycle count, seals, story flags, and Old God states
            try
            {
                var story = StoryProgressionSystem.Instance;
                data.CurrentCycle = story.CurrentCycle;
                data.CollectedSeals = story.CollectedSeals.Select(s => (int)s).ToList();

                // v0.60.10 SAVE_SEAL_AUDIT — Spud's v0.60.9 seal-loss bug. CollectedSeals
                // dropped from [0,1,2,3,4] to [0] across the deploy and we can't pin the
                // contamination point without runtime data. Log every online save's seal
                // state plus whether SessionContext.Current was present at the read of
                // StoryProgressionSystem.Instance. If a save fires without a session
                // context, Instance falls back to the process-wide _fallbackInstance
                // (empty CollectedSeals) and the save persists [] — that's the suspect
                // path. Loud warning when ctx is null AND seals <= 1 so we can grep.
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                {
                    var auditCtx = UsurperRemake.Server.SessionContext.Current;
                    var auditWho = auditCtx?.Username ?? "<no-ctx>";
                    var auditSeals = string.Join(",", data.CollectedSeals);
                    DebugLogger.Instance.LogInfo("SAVE_SEAL_AUDIT",
                        $"player={auditWho} ctxPresent={auditCtx != null} cycle={data.CurrentCycle} " +
                        $"sealsCount={data.CollectedSeals.Count} seals=[{auditSeals}]");
                    if (auditCtx == null)
                    {
                        DebugLogger.Instance.LogWarning("SAVE_SEAL_AUDIT",
                            $"SUSPICIOUS_FALLBACK_SAVE: persisting seals=[{auditSeals}] cycle={data.CurrentCycle} " +
                            $"with NO SessionContext (StoryProgressionSystem.Instance fallback path).");
                    }
                }

                data.CollectedArtifacts = story.CollectedArtifacts.Select(a => (int)a).ToList();
                data.StoryFlags = story.ExportStringFlags();
                data.CompletedEndings = story.CompletedEndings.Select(e => (int)e).ToList();

                // Save Old God defeat states (critical for permanent boss defeats)
                data.OldGodStates = story.OldGodStates.ToDictionary(
                    kvp => (int)kvp.Key,
                    kvp => (int)kvp.Value.Status
                );
                // v0.57.2 — persist HasBeenEncountered so Main Street [P] Progress shows
                // correct encounter state even for non-terminal statuses.
                data.OldGodsEncountered = story.OldGodStates
                    .Where(kvp => kvp.Value.HasBeenEncountered)
                    .Select(kvp => (int)kvp.Key)
                    .ToList();
                // 1.3.10: the chapter, the StoryFlag bits and the major choices
                data.CurrentChapter = (int)story.CurrentChapter;
                data.StoryFlagBits = story.StoryFlags;
                data.MajorChoices = story.ExportMajorChoices();
                if (data.OldGodStates.Count > 0)
                {
                }
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"System not initialized: {ex.Message}"); }

            // God System - save player worship data
            try
            {
                var godSystem = UsurperRemake.GodSystemSingleton.Instance;
                var godData = godSystem.ToDictionary();
                if (godData.ContainsKey("PlayerGods") && godData["PlayerGods"] is Dictionary<string, string> playerGodDict)
                {
                    data.PlayerGods = new Dictionary<string, string>(playerGodDict);
                }
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"System not initialized: {ex.Message}"); }

            // Companion System - save companion states
            try
            {
                var companionData = CompanionSystem.Instance.Serialize();

                // Convert CompanionSaveData to CompanionSaveInfo for storage
                data.Companions = companionData.CompanionStates.Select(c => new CompanionSaveInfo
                {
                    Id = (int)c.Id,
                    IsRecruited = c.IsRecruited,
                    IsActive = c.IsActive,
                    IsDead = c.IsDead,
                    LoyaltyLevel = c.LoyaltyLevel,
                    TrustLevel = c.TrustLevel,
                    RomanceLevel = c.RomanceLevel,
                    PersonalQuestStarted = c.PersonalQuestStarted,
                    PersonalQuestCompleted = c.PersonalQuestCompleted,
                    PersonalQuestSuccess = c.PersonalQuestSuccess,
                    PersonalQuestBeat = c.PersonalQuestBeat,
                    RecruitedDay = c.RecruitedDay,
                    History = c.History?.ToList() ?? new(),
                    DeathType = c.DeathType,
                    HealingPotions = c.HealingPotions,
                    ManaPotions = c.ManaPotions,
                    CurrentHP = c.CurrentHP,
                    CurrentMana = c.CurrentMana,
                    // Level and experience
                    Level = c.Level,
                    Experience = c.Experience,
                    // Base stats (preserves level-up gains)
                    BaseStatsHP = c.BaseStatsHP,
                    BaseStatsAttack = c.BaseStatsAttack,
                    BaseStatsDefense = c.BaseStatsDefense,
                    BaseStatsMagicPower = c.BaseStatsMagicPower,
                    BaseStatsSpeed = c.BaseStatsSpeed,
                    BaseStatsHealingPower = c.BaseStatsHealingPower,
                    // Secondary stats
                    Constitution = c.Constitution,
                    Intelligence = c.Intelligence,
                    Wisdom = c.Wisdom,
                    Charisma = c.Charisma,
                    Dexterity = c.Dexterity,
                    Agility = c.Agility,
                    EquippedItemsSave = c.EquippedItemsSave,
                    DisabledAbilities = c.DisabledAbilities,
                    DisabledSpells = c.DisabledSpells ?? new List<string>(),   // 1.3.8
                    RecruitedDate = c.RecruitedDate,   // 1.3.8
                    SkillProficiencies = c.SkillProficiencies ?? new(),
                    SkillTrainingProgress = c.SkillTrainingProgress ?? new(),
                    Inventory = c.Inventory ?? new List<InventoryItemData>()
                }).ToList();

                data.ActiveCompanionIds = companionData.ActiveCompanions.Select(c => (int)c).ToList();

                data.FallenCompanions = companionData.FallenCompanions.Select(d => new CompanionDeathInfo
                {
                    CompanionId = (int)d.CompanionId,
                    DeathType = (int)d.Type,
                    Circumstance = d.Circumstance,
                    LastWords = d.LastWords,
                    DeathDay = d.DeathDay,
                    PlayerLevel = d.PlayerLevel
                }).ToList();
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Companion system not initialized: {ex.Message}"); }

            // Dungeon Party NPCs - save NPC teammates (spouses, team members, lovers)
            try
            {
                data.DungeonPartyNPCIds = GameEngine.Instance?.DungeonPartyNPCIds?.ToList() ?? new List<string>();
                data.DungeonPartyPlayerNames = GameEngine.Instance?.DungeonPartyPlayerNames?.ToList() ?? new List<string>();
                if (data.DungeonPartyNPCIds.Count > 0)
                {
                }
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"GameEngine not initialized: {ex.Message}"); }

            // Family System - save children
            try
            {
                data.Children = FamilySystem.Instance.SerializeChildren();
                if (data.Children.Count > 0)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Archetype Tracker - save Jungian archetype scores
            try
            {
                data.ArchetypeTracker = ArchetypeTracker.Instance.Serialize();
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Royal Court Political Systems - save court members, heirs, spouse, plots
            try
            {
                var king = global::CastleLocation.GetCurrentKing();
                if (king != null && king.IsActive)
                {
                    data.RoyalCourt = new RoyalCourtSaveData
                    {
                        KingName = king.Name,
                        Treasury = king.Treasury,
                        TaxRate = king.TaxRate,
                        TotalReign = king.TotalReign,
                        KingTaxPercent = king.KingTaxPercent,
                        CityTaxPercent = king.CityTaxPercent,
                        CoronationDate = king.CoronationDate.ToString("o"),
                        TaxAlignment = (int)king.TaxAlignment,
                        // v0.57.18: cap at serialization. Monarch history grows by one
                        // entry every coup/abdication; over hundreds of in-game days
                        // and many NG+ cycles this becomes a silent bloat surface. Keep
                        // the most recent N reigns (older history is just trivia at
                        // that point).
                        MonarchHistory = (global::CastleLocation.GetMonarchHistory() ?? new List<MonarchRecord>())
                            .TakeLast(GameConfig.MaxSerializedMonarchHistory)
                            .Select(m => new MonarchRecordSaveData
                            {
                                Name = m.Name,
                                Title = m.Title,
                                DaysReigned = m.DaysReigned,
                                CoronationDate = m.CoronationDate.ToString("o"),
                                EndReason = m.EndReason
                            }).ToList(),

                        // Court members. v0.57.18 third-round: cap at MaxSerializedCourtMembers
                        // by Influence desc — the most politically relevant survive the boundary.
                        // CourtMembers grows as NPCs cycle through positions across reigns
                        // (WorldSimulator.cs:4578 appends; no obvious decay path).
                        CourtMembers = king.CourtMembers
                            .OrderByDescending(m => m.Influence)
                            .Take(GameConfig.MaxSerializedCourtMembers)
                            .Select(m => new CourtMemberSaveData
                            {
                                Name = m.Name,
                                Faction = (int)m.Faction,
                                Influence = m.Influence,
                                LoyaltyToKing = m.LoyaltyToKing,
                                Role = m.Role,
                                IsPlotting = m.IsPlotting
                            }).ToList(),

                        // Heirs. v0.57.18 third-round: cap at MaxSerializedHeirs. Designated
                        // heir always survives; remainder ranked by ClaimStrength desc.
                        Heirs = king.Heirs
                            .OrderByDescending(h => h.IsDesignated)
                            .ThenByDescending(h => h.ClaimStrength)
                            .Take(GameConfig.MaxSerializedHeirs)
                            .Select(h => new RoyalHeirSaveData
                            {
                                Name = h.Name,
                                Age = h.Age,
                                ClaimStrength = h.ClaimStrength,
                                ParentName = h.ParentName,
                                Sex = (int)h.Sex,
                                IsDesignated = h.IsDesignated
                            }).ToList(),

                        // Spouse
                        Spouse = king.Spouse != null ? new RoyalSpouseSaveData
                        {
                            Name = king.Spouse.Name,
                            Sex = (int)king.Spouse.Sex,
                            OriginalFaction = (int)king.Spouse.OriginalFaction,
                            Dowry = king.Spouse.Dowry,
                            Happiness = king.Spouse.Happiness
                        } : null,

                        // Active plots
                        ActivePlots = king.ActivePlots.Select(p => new CourtIntrigueSaveData
                        {
                            PlotType = p.PlotType,
                            Conspirators = p.Conspirators,
                            Target = p.Target,
                            Progress = p.Progress,
                            IsDiscovered = p.IsDiscovered,
                            DaysDiscovered = p.DaysDiscovered
                        }).ToList(),

                        DesignatedHeir = king.DesignatedHeir ?? "",
                        KingAI = (int)king.AI,
                        KingSex = (int)king.Sex,

                        // Guards and monsters
                        Guards = king.Guards?.Select(g => new RoyalGuardSaveData
                        {
                            Name = g.Name,
                            AI = (int)g.AI,
                            Sex = (int)g.Sex,
                            DailySalary = g.DailySalary,
                            Loyalty = g.Loyalty,
                            IsActive = g.IsActive
                        }).ToList() ?? new List<RoyalGuardSaveData>(),

                        // MonsterGuards. v0.57.18 third-round: cap at MaxSerializedMonsterGuards
                        // (most recent purchases). No runtime cap on additions; long-reigning kings
                        // could accumulate hundreds. Most-recent ordering keeps active garrison.
                        MonsterGuards = (king.MonsterGuards ?? new List<MonsterGuard>())
                            .TakeLast(GameConfig.MaxSerializedMonsterGuards)
                            .Select(m => new MonsterGuardSaveData
                            {
                                Name = m.Name,
                                Level = m.Level,
                                HP = m.HP,
                                MaxHP = m.MaxHP,
                                Strength = m.Strength,
                                Defence = m.Defence,
                                WeapPow = m.WeapPow,
                                ArmPow = m.ArmPow,
                                MonsterType = m.MonsterType,
                                PurchaseCost = m.PurchaseCost,
                                DailyFeedingCost = m.DailyFeedingCost
                            }).ToList(),

                        // Phase 2 — previously unserialized fields. v0.57.18: caps at
                        // serialization. Both lists grow with no decay path — released
                        // prisoners may be removed but historical entries can linger;
                        // adopted orphans similarly. Keep the most recent N of each.
                        Prisoners = (king.Prisoners ?? new Dictionary<string, PrisonRecord>())
                            .Take(GameConfig.MaxSerializedRoyalCourtPrisoners)
                            .Select(kvp => new PrisonRecordSaveData
                            {
                                CharacterName = kvp.Value.CharacterName,
                                Crime = kvp.Value.Crime,
                                Sentence = kvp.Value.Sentence,
                                DaysServed = kvp.Value.DaysServed,
                                ImprisonmentDate = kvp.Value.ImprisonmentDate.ToString("o"),
                                BailAmount = kvp.Value.BailAmount
                            }).ToList(),

                        Orphans = (king.Orphans ?? new List<RoyalOrphan>())
                            .TakeLast(GameConfig.MaxSerializedRoyalCourtOrphans)
                            .Select(o => new RoyalOrphanSaveData
                            {
                                Name = o.Name,
                                Age = o.Age,
                                Sex = (int)o.Sex,
                                ArrivalDate = o.ArrivalDate.ToString("o"),
                                BackgroundStory = o.BackgroundStory,
                                Happiness = o.Happiness,
                                MotherName = o.MotherName,
                                FatherName = o.FatherName,
                                MotherID = o.MotherID,
                                FatherID = o.FatherID,
                                Race = (int)o.Race,
                                BirthDate = o.BirthDate.ToString("o"),
                                Soul = o.Soul,
                                IsRealOrphan = o.IsRealOrphan
                            }).ToList(),

                        MagicBudget = king.MagicBudget,
                        EstablishmentStatus = king.EstablishmentStatus ?? new Dictionary<string, bool>(),
                        LastProclamation = king.LastProclamation ?? "",
                        LastProclamationDate = king.LastProclamationDate != DateTime.MinValue
                            ? king.LastProclamationDate.ToString("o") : ""
                    };
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Relationship System - save all character relationships
            try
            {
                data.Relationships = RelationshipSystem.ExportAllRelationships();
                if (data.Relationships.Count > 0)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // ===== NEW NARRATIVE SYSTEMS =====

            // Stranger/Noctura Encounter System
            try
            {
                data.StrangerEncounters = StrangerEncounterSystem.Instance.Serialize();
                if (data.StrangerEncounters.EncountersHad > 0)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Faction System
            try
            {
                data.Factions = FactionSystem.Instance.Serialize();
                if (data.Factions.PlayerFaction >= 0)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Town NPC Story System
            try
            {
                data.TownNPCStories = TownNPCStorySystem.Instance.Serialize();
                var activeStories = data.TownNPCStories.NPCStates.Count(s => s.CurrentStage > 0);
                if (activeStories > 0)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Dream System
            try
            {
                data.Dreams = DreamSystem.Instance.Serialize();
                if (data.Dreams.ExperiencedDreams.Count > 0)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // NPC Marriage Registry — only save to individual player saves in single-player mode.
            // In online/MUD mode, marriages are world_state managed by the world sim.
            // Saving global registry into per-player saves causes cross-player contamination.
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                try
                {
                    var marriages = NPCMarriageRegistry.Instance.GetAllMarriages();
                    data.NPCMarriages = marriages.Select(m => new NPCMarriageSaveData
                    {
                        Npc1Id = m.Npc1Id,
                        Npc2Id = m.Npc2Id
                    }).ToList();

                    var affairs = NPCMarriageRegistry.Instance.GetAllAffairs();
                    data.Affairs = affairs.Select(a => new AffairSaveData
                    {
                        MarriedNpcId = a.MarriedNpcId,
                        SeducerId = a.SeducerId,
                        AffairProgress = a.AffairProgress,
                        SecretMeetings = a.SecretMeetings,
                        SpouseSuspicion = a.SpouseSuspicion,
                        IsActive = a.IsActive,
                        LastInteraction = a.LastInteraction
                    }).ToList();

                    if (data.NPCMarriages.Count > 0 || data.Affairs.Count > 0)
                    {
                    }
                }
                catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }
            }

            // Cultural Meme System (Social Emergence)
            try
            {
                data.CulturalMemes = CulturalMemeSystem.Instance?.ExportSaveData();
                if (data.CulturalMemes != null)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Amnesia System
            try
            {
                data.Amnesia = AmnesiaSystem.Instance.Serialize();
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // 1.2.8: Betrayal System
            try
            {
                data.Betrayal = BetrayalSystem.Instance.Serialize();
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            return data;
        }

        /// <summary>
        /// Restore story systems state from save data
        /// Note: Restoration is best-effort - systems may not support all restore operations
        /// </summary>
        /// <summary>
        /// v1.1.11: the god worship part of RestoreStorySystems, split out so it can be tested. With a
        /// filter, only that player's entry is restored (GameEngine.GodRestoreFilterFor).
        /// </summary>
        public static void RestorePlayerGods(GodSystem godSystem, Dictionary<string, string>? playerGods, string? onlyRestoreGodForPlayer)
        {
            if (godSystem == null || playerGods == null) return;
            foreach (var kvp in playerGods)
            {
                if (onlyRestoreGodForPlayer != null &&
                    !kvp.Key.Equals(onlyRestoreGodForPlayer, StringComparison.OrdinalIgnoreCase))
                    continue;
                godSystem.SetPlayerGod(kvp.Key, kvp.Value);
            }
        }

        // Login and an online edit both replace the whole companion state.
        // Keep a single conversion so either path retains the same history and inventory.
        internal static CompanionSystemData CompanionStateFromSave(StorySystemsData data)
        {
            return new CompanionSystemData
            {
                CompanionStates = data.Companions?.Select(c => new CompanionSaveData
                {
                    Id = (CompanionId)c.Id,
                    IsRecruited = c.IsRecruited,
                    IsActive = c.IsActive,
                    IsDead = c.IsDead,
                    LoyaltyLevel = c.LoyaltyLevel,
                    TrustLevel = c.TrustLevel,
                    RomanceLevel = c.RomanceLevel,
                    PersonalQuestStarted = c.PersonalQuestStarted,
                    PersonalQuestCompleted = c.PersonalQuestCompleted,
                    PersonalQuestSuccess = c.PersonalQuestSuccess,
                    PersonalQuestBeat = c.PersonalQuestBeat,
                    RecruitedDay = c.RecruitedDay,
                    History = c.History?.ToList() ?? new(),
                    DeathType = c.DeathType,
                    HealingPotions = c.HealingPotions,
                    ManaPotions = c.ManaPotions,
                    CurrentHP = c.CurrentHP,
                    CurrentMana = c.CurrentMana,
                    // Level and experience
                    Level = c.Level,
                    Experience = c.Experience,
                    // Base stats (preserves level-up gains)
                    BaseStatsHP = c.BaseStatsHP,
                    BaseStatsAttack = c.BaseStatsAttack,
                    BaseStatsDefense = c.BaseStatsDefense,
                    BaseStatsMagicPower = c.BaseStatsMagicPower,
                    BaseStatsSpeed = c.BaseStatsSpeed,
                    BaseStatsHealingPower = c.BaseStatsHealingPower,
                    // Secondary stats
                    Constitution = c.Constitution,
                    Intelligence = c.Intelligence,
                    Wisdom = c.Wisdom,
                    Charisma = c.Charisma,
                    Dexterity = c.Dexterity,
                    Agility = c.Agility,
                    EquippedItemsSave = c.EquippedItemsSave ?? new Dictionary<int, int>(),
                    DisabledAbilities = c.DisabledAbilities ?? new List<string>(),
                    // 1.3.8: a save without these loads as before (no spell off; the date is stamped by Deserialize)
                    DisabledSpells = c.DisabledSpells ?? new List<string>(),
                    RecruitedDate = c.RecruitedDate,
                    SkillProficiencies = c.SkillProficiencies ?? new(),
                    SkillTrainingProgress = c.SkillTrainingProgress ?? new(),
                    Inventory = c.Inventory ?? new List<InventoryItemData>()
                }).ToList() ?? new List<CompanionSaveData>(),

                ActiveCompanions = data.ActiveCompanionIds?.Select(id => (CompanionId)id).ToList() ?? new List<CompanionId>(),

                FallenCompanions = data.FallenCompanions?.Select(d => new CompanionDeath
                {
                    CompanionId = (CompanionId)d.CompanionId,
                    Type = (DeathType)d.DeathType,
                    Circumstance = d.Circumstance,
                    LastWords = d.LastWords,
                    DeathDay = d.DeathDay,
                    PlayerLevel = d.PlayerLevel
                }).ToList() ?? new List<CompanionDeath>()
            };
        }

        public void RestoreStorySystems(StorySystemsData? data, string? onlyRestoreGodForPlayer = null)
        {
            if (data == null) return;

            // Ocean Philosophy - restore fragments one by one
            try
            {
                // v1.1.12: fragments, moments and insights replay without announcing, and the level is
                // at least the saved level, so a change to the points model never lowers a player
                var ocean = OceanPhilosophySystem.Instance;
                ocean.RestoreFromSave(
                    data.CollectedFragments.Select(f => (WaveFragment)f),
                    data.ExperiencedMoments.Select(m => (AwakeningMoment)m),
                    data.OceanInsightIds,
                    data.AwakeningLevel, data.FirstRecruit, data.FirstLoss);
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD", $"System not available: {ex.Message}"); }

            // 1.2.5: answered moral paradoxes and the moral-type counters; an old save has none recorded
            try
            {
                MoralParadoxSystem.Instance.RestoreFromSave(data.CompletedParadoxIds);
                MoralParadoxSystem.Instance.RestoreMoralCounters(data.MoralUtilitarianChoices, data.MoralDeontologicalChoices,
                    data.MoralVirtueChoices, data.MoralNihilistChoices);
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD", $"System not available: {ex.Message}"); }

            // Story Progression - restore seals, story flags, and Old God states
            try
            {
                var story = StoryProgressionSystem.Instance;

                // Restore collected seals
                foreach (var sealInt in data.CollectedSeals)
                {
                    var seal = (UsurperRemake.Systems.SealType)sealInt;
                    if (!story.CollectedSeals.Contains(seal))
                    {
                        story.CollectSeal(seal);
                    }
                }

                // Restore collected artifacts
                if (data.CollectedArtifacts != null)
                {
                    foreach (var artifactInt in data.CollectedArtifacts)
                    {
                        var artifact = (ArtifactType)artifactInt;
                        if (!story.CollectedArtifacts.Contains(artifact))
                        {
                            story.CollectArtifact(artifact);
                        }
                    }
                }

                // Restore story flags
                story.ImportStringFlags(data.StoryFlags);

                // Restore cycle count
                story.CurrentCycle = data.CurrentCycle;

                // 1.3.10: restore the chapter, the StoryFlag bits and the major choices (an old save has none)
                story.RestoreProgress(data.CurrentChapter, data.StoryFlagBits, data.MajorChoices);

                // Restore completed endings
                if (data.CompletedEndings != null)
                {
                    foreach (var e in data.CompletedEndings)
                        story.AddCompletedEnding((EndingType)e);
                }

                // Restore Old God defeat states (critical for permanent boss defeats)
                if (data.OldGodStates != null && data.OldGodStates.Count > 0)
                {
                    foreach (var kvp in data.OldGodStates)
                    {
                        var godType = (OldGodType)kvp.Key;
                        var godStatus = (GodStatus)kvp.Value;

                        // Skip Unknown (0) — don't overwrite meaningful initial states
                        // (e.g., Maelketh starts as Corrupted, Veloura as Dying)
                        if (godStatus == GodStatus.Unknown)
                            continue;

                        if (story.OldGodStates.TryGetValue(godType, out var existingState))
                        {
                            existingState.Status = godStatus;
                        }
                        else
                        {
                            DebugLogger.Instance?.LogWarning("SAVE",
                                $"Saved OldGodState for unknown god type {(int)godType}, skipping");
                        }
                    }
                }

                // v0.57.2 — restore per-god HasBeenEncountered flags.
                if (data.OldGodsEncountered != null)
                {
                    foreach (var godTypeInt in data.OldGodsEncountered)
                    {
                        var godType = (OldGodType)godTypeInt;
                        if (story.OldGodStates.TryGetValue(godType, out var existingState))
                        {
                            existingState.HasBeenEncountered = true;
                        }
                    }
                }

                // MIGRATION: Sync OldGodStates from story flags for saves created before OldGodStates was saved
                // This ensures backward compatibility with old saves
                MigrateOldGodStatesFromStoryFlags(story, data.StoryFlags);
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD", $"System not available: {ex.Message}"); }

            // God System - restore player worship data
            // In online mode, only restore this player's god entry — other players' entries
            // in the snapshot may be stale and would overwrite their current worship choices.
            try
            {
                RestorePlayerGods(UsurperRemake.GodSystemSingleton.Instance, data.PlayerGods, onlyRestoreGodForPlayer);
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD", $"System not available: {ex.Message}"); }

            // Companion System - restore companion states
            try
            {
                // Restore if we have companion states OR active companion IDs
                bool hasCompanionData = (data.Companions != null && data.Companions.Count > 0);
                bool hasActiveCompanions = (data.ActiveCompanionIds != null && data.ActiveCompanionIds.Count > 0);

                if (hasCompanionData || hasActiveCompanions)
                {
                    CompanionSystem.Instance.Deserialize(CompanionStateFromSave(data));
                }
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD", $"Companion system not available: {ex.Message}"); }

            // Dungeon Party NPCs - restore NPC teammates
            try
            {
                if (data.DungeonPartyNPCIds != null && data.DungeonPartyNPCIds.Count > 0)
                {
                    GameEngine.Instance?.SetDungeonPartyNPCs(data.DungeonPartyNPCIds);
                }
                if (data.DungeonPartyPlayerNames != null && data.DungeonPartyPlayerNames.Count > 0)
                {
                    GameEngine.Instance?.SetDungeonPartyPlayers(data.DungeonPartyPlayerNames);
                }
            }
            catch (Exception ex) { DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD", $"GameEngine not available: {ex.Message}"); }

            // Family System - restore children
            // In online mode, the WorldSim is the single authority for the shared
            // children list (FamilySystem.Instance is a process-wide singleton holding
            // every player's children). RestoreStorySystems runs on every login and
            // its DeserializeChildren clears + replaces the entire singleton with the
            // logging-in player's stale save view. When a second session loads while
            // a first session has just had a baby (or renamed one) but before WorldSim
            // has persisted that change to world_state, the second player's stale
            // snapshot wipes the in-flight change from the singleton. WorldSim's next
            // tick then writes the contaminated singleton back to world_state and the
            // change is lost permanently. Same bug-class as the marriage-restore skip
            // already in place. LoadSharedChildrenAndMarriages reloads from world_state
            // immediately after RestoreStorySystems in online mode, so skipping here
            // is safe: the player still gets the authoritative children list.
            try
            {
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                {
                    DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD",
                        "Skipping FamilySystem.DeserializeChildren in online mode (WorldSim is authority)");
                }
                else if (data.Children != null && data.Children.Count > 0)
                {
                    FamilySystem.Instance.DeserializeChildren(data.Children);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Archetype Tracker - restore Jungian archetype scores
            try
            {
                if (data.ArchetypeTracker != null)
                {
                    ArchetypeTracker.Instance.Deserialize(data.ArchetypeTracker);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Royal Court Political Systems - restore court members, heirs, spouse, plots
            // 1.3.19: online the king is shared by every session and world_state holds the court, which both callers
            // load right after this; the copy in a player's save is older and is not put on the shared king. With no
            // court stored yet, the king in memory stays as it is.
            try
            {
                if (data.RoyalCourt != null && !(UsurperRemake.BBS.DoorMode.IsOnlineMode && OnlineStateManager.Instance != null))
                {
                    global::CastleLocation.ReturnHeroToThrone(GameEngine.Instance?.CurrentPlayer, data.RoyalCourt.KingName);   // 1.3.24
                    var king = global::CastleLocation.GetCurrentKing();
                    if (king != null)
                    {
                        // Restore treasury and tax settings (previously missing!)
                        king.Treasury = data.RoyalCourt.Treasury;
                        king.TaxRate = data.RoyalCourt.TaxRate;
                        king.TotalReign = data.RoyalCourt.TotalReign;
                        king.KingTaxPercent = data.RoyalCourt.KingTaxPercent ?? 5;   // v1.1.13: the default only when absent; a stored 0 stays 0
                        king.CityTaxPercent = data.RoyalCourt.CityTaxPercent ?? 2;

                        // Restore coronation date and tax alignment
                        king.CoronationDate = OnlineStateManager.CourtDate(data.RoyalCourt.CoronationDate) ?? king.CoronationDate;
                        king.TaxAlignment = (GameConfig.TaxAlignment)data.RoyalCourt.TaxAlignment;

                        // Restore king AI and Sex (SetCurrentKing hardcodes AI=Computer)
                        king.AI = (CharacterAI)data.RoyalCourt.KingAI;
                        king.Sex = (CharacterSex)data.RoyalCourt.KingSex;

                        // Restore monarch history
                        if (data.RoyalCourt.MonarchHistory != null && data.RoyalCourt.MonarchHistory.Count > 0)
                        {
                            var history = data.RoyalCourt.MonarchHistory.Select(m => new MonarchRecord
                            {
                                Name = m.Name,
                                Title = m.Title,
                                DaysReigned = m.DaysReigned,
                                CoronationDate = DateTime.TryParse(m.CoronationDate, null, System.Globalization.DateTimeStyles.RoundtripKind, out var cd) ? cd : DateTime.Now,
                                EndReason = m.EndReason
                            }).ToList();
                            global::CastleLocation.SetMonarchHistory(history);
                        }

                        // Restore court members
                        king.CourtMembers = data.RoyalCourt.CourtMembers?.Select(m => new CourtMember
                        {
                            Name = m.Name,
                            Faction = (CourtFaction)m.Faction,
                            Influence = m.Influence,
                            LoyaltyToKing = m.LoyaltyToKing,
                            Role = m.Role,
                            IsPlotting = m.IsPlotting
                        }).ToList() ?? new List<CourtMember>();

                        // Restore heirs
                        king.Heirs = data.RoyalCourt.Heirs?.Select(h => new RoyalHeir
                        {
                            Name = h.Name,
                            Age = h.Age,
                            ClaimStrength = h.ClaimStrength,
                            ParentName = h.ParentName,
                            Sex = (CharacterSex)h.Sex,
                            IsDesignated = h.IsDesignated
                        }).ToList() ?? new List<RoyalHeir>();

                        // Restore spouse (none: the old spouse doesn't carry over)
                        king.Spouse = OnlineStateManager.SpouseFromCourt(data.RoyalCourt.Spouse, null);

                        // Restore active plots
                        king.ActivePlots = data.RoyalCourt.ActivePlots?.Select(p => new CourtIntrigue
                        {
                            PlotType = p.PlotType,
                            Conspirators = p.Conspirators ?? new List<string>(),
                            Target = p.Target,
                            Progress = p.Progress,
                            IsDiscovered = p.IsDiscovered,
                            DaysDiscovered = p.DaysDiscovered
                        }).ToList() ?? new List<CourtIntrigue>();

                        king.DesignatedHeir = data.RoyalCourt.DesignatedHeir;

                        // Restore guards
                        if (data.RoyalCourt.Guards != null && data.RoyalCourt.Guards.Count > 0)
                        {
                            king.Guards = data.RoyalCourt.Guards.Select(g => new RoyalGuard
                            {
                                Name = g.Name,
                                AI = (CharacterAI)g.AI,
                                Sex = (CharacterSex)g.Sex,
                                DailySalary = g.DailySalary,
                                Loyalty = g.Loyalty,
                                IsActive = g.IsActive
                            }).ToList();
                        }

                        // Restore monster guards
                        if (data.RoyalCourt.MonsterGuards != null && data.RoyalCourt.MonsterGuards.Count > 0)
                        {
                            king.MonsterGuards = data.RoyalCourt.MonsterGuards.Select(m => new MonsterGuard
                            {
                                Name = m.Name,
                                Level = m.Level,
                                HP = m.HP,
                                MaxHP = m.MaxHP,
                                Strength = m.Strength,
                                Defence = m.Defence,
                                WeapPow = m.WeapPow,
                                ArmPow = m.ArmPow,
                                MonsterType = m.MonsterType,
                                PurchaseCost = m.PurchaseCost,
                                DailyFeedingCost = m.DailyFeedingCost
                            }).ToList();
                        }

                        // Phase 2 — restore previously unserialized fields
                        if (data.RoyalCourt.Prisoners != null && data.RoyalCourt.Prisoners.Count > 0)
                        {
                            king.Prisoners = data.RoyalCourt.Prisoners.ToDictionary(
                                p => p.CharacterName,
                                p => new PrisonRecord
                                {
                                    CharacterName = p.CharacterName,
                                    Crime = p.Crime,
                                    Sentence = p.Sentence,
                                    DaysServed = p.DaysServed,
                                    ImprisonmentDate = DateTime.TryParse(p.ImprisonmentDate, out var impDate) ? impDate : DateTime.Now,
                                    BailAmount = p.BailAmount
                                });
                            NPCSpawnSystem.Instance?.TakePrisonTermsFrom(king);   // 1.3.24
                        }

                        if (data.RoyalCourt.Orphans != null && data.RoyalCourt.Orphans.Count > 0)
                        {
                            king.Orphans = data.RoyalCourt.Orphans.Select(o => new RoyalOrphan
                            {
                                Name = o.Name,
                                Age = o.Age,
                                Sex = (CharacterSex)o.Sex,
                                ArrivalDate = DateTime.TryParse(o.ArrivalDate, out var arrDate) ? arrDate : DateTime.Now,
                                BackgroundStory = o.BackgroundStory,
                                Happiness = o.Happiness,
                                MotherName = o.MotherName,
                                FatherName = o.FatherName,
                                MotherID = o.MotherID,
                                FatherID = o.FatherID,
                                Race = (CharacterRace)o.Race,
                                BirthDate = DateTime.TryParse(o.BirthDate, out var bd) ? bd : DateTime.Now,
                                Soul = o.Soul,
                                IsRealOrphan = o.IsRealOrphan
                            }).ToList();
                        }

                        king.MagicBudget = data.RoyalCourt.MagicBudget;

                        if (data.RoyalCourt.EstablishmentStatus != null && data.RoyalCourt.EstablishmentStatus.Count > 0)
                        {
                            king.EstablishmentStatus = new Dictionary<string, bool>(data.RoyalCourt.EstablishmentStatus);
                        }

                        if (!string.IsNullOrEmpty(data.RoyalCourt.LastProclamation))
                        {
                            king.LastProclamation = data.RoyalCourt.LastProclamation;
                        }

                        king.LastProclamationDate = OnlineStateManager.CourtDate(data.RoyalCourt.LastProclamationDate, roundtrip: false) ?? king.LastProclamationDate;

                    }
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Grief System - restore full grief states and memories
            try
            {
                bool hasGriefData = (data.ActiveGriefs != null && data.ActiveGriefs.Count > 0) ||
                                    (data.GriefMemories != null && data.GriefMemories.Count > 0);

                if (hasGriefData)
                {
                    // Convert save data back to GriefSystemData
                    var griefSystemData = new GriefSystemData
                    {
                        ActiveGrief = data.ActiveGriefs?.Select(g => new GriefState
                        {
                            CompanionId = (CompanionId)g.CompanionId,
                            NpcId = g.NpcId,
                            CompanionName = g.CompanionName,
                            DeathType = (DeathType)g.DeathType,
                            CurrentStage = (GriefStage)g.CurrentStage,
                            StageStartDay = g.StageStartDay,
                            GriefStartDay = g.GriefStartDay,
                            ResurrectionAttempts = g.ResurrectionAttempts,
                            IsComplete = g.IsComplete
                        }).ToList() ?? new List<GriefState>(),

                        Memories = data.GriefMemories?.Select(m => new CompanionMemory
                        {
                            CompanionId = (CompanionId)m.CompanionId,
                            NpcId = m.NpcId,
                            CompanionName = m.CompanionName,
                            MemoryText = m.MemoryText,
                            CreatedDay = m.CreatedDay
                        }).ToList() ?? new List<CompanionMemory>()
                    };

                    GriefSystem.Instance.Deserialize(griefSystemData);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Relationship System - restore all character relationships
            try
            {
                if (data.Relationships != null && data.Relationships.Count > 0)
                {
                    RelationshipSystem.ImportAllRelationships(data.Relationships);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // ===== NEW NARRATIVE SYSTEMS =====

            // Stranger/Noctura Encounter System
            try
            {
                if (data.StrangerEncounters != null)
                {
                    StrangerEncounterSystem.Instance.Deserialize(data.StrangerEncounters);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Faction System
            try
            {
                if (data.Factions != null)
                {
                    FactionSystem.Instance.Deserialize(data.Factions);
                    if (data.Factions.PlayerFaction >= 0)
                    {
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Town NPC Story System
            try
            {
                if (data.TownNPCStories != null)
                {
                    TownNPCStorySystem.Instance.Deserialize(data.TownNPCStories);
                    var activeStories = data.TownNPCStories.NPCStates.Count(s => s.CurrentStage > 0);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Dream System
            try
            {
                if (data.Dreams != null)
                {
                    DreamSystem.Instance.Deserialize(data.Dreams);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // NPC Marriage Registry — only restore from individual saves in single-player mode.
            // In online/MUD mode, marriages are world_state managed by the world sim.
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                try
                {
                    // Restore marriages
                    if (data.NPCMarriages != null && data.NPCMarriages.Count > 0)
                    {
                        var marriageData = data.NPCMarriages.Select(m => new NPCMarriageData
                        {
                            Npc1Id = m.Npc1Id,
                            Npc2Id = m.Npc2Id
                        }).ToList();
                        NPCMarriageRegistry.Instance.RestoreMarriages(marriageData);
                    }

                    // Restore affairs
                    if (data.Affairs != null && data.Affairs.Count > 0)
                    {
                        var affairData = data.Affairs.Select(a => new AffairState
                        {
                            MarriedNpcId = a.MarriedNpcId,
                            SeducerId = a.SeducerId,
                            AffairProgress = a.AffairProgress,
                            SecretMeetings = a.SecretMeetings,
                            SpouseSuspicion = a.SpouseSuspicion,
                            IsActive = a.IsActive,
                            LastInteraction = a.LastInteraction
                        }).ToList();
                        NPCMarriageRegistry.Instance.RestoreAffairs(affairData);
                    }
                }
                catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }
            }

            // Cultural Meme System (Social Emergence)
            try
            {
                CulturalMemeSystem.Instance?.RestoreFromSaveData(data?.CulturalMemes);
                if (data?.CulturalMemes != null)
                {
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // Amnesia System
            try
            {
                if (data.Amnesia != null)
                {
                    AmnesiaSystem.Instance.Deserialize(data.Amnesia);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SAVE", $"Subsystem serialization error: {ex.Message}");
            }

            // 1.2.8: Betrayal System, after the story flags (an old save without it is seeded from them)
            try
            {
                BetrayalSystem.Instance.RestoreFromSave(data.Betrayal);
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "LOAD", $"Subsystem restore error: {ex.Message}");
            }
        }

        /// <summary>
        /// MIGRATION: Sync OldGodStates from story flags for saves created before OldGodStates was saved.
        /// This ensures backward compatibility - if story flags indicate a god was defeated but
        /// OldGodStates doesn't reflect that, we sync them up.
        /// </summary>
        private void MigrateOldGodStatesFromStoryFlags(StoryProgressionSystem story, Dictionary<string, bool> storyFlags)
        {
            if (storyFlags == null) return;

            var godMappings = new Dictionary<string, OldGodType>
            {
                { "maelketh", OldGodType.Maelketh },
                { "veloura", OldGodType.Veloura },
                { "thorgrim", OldGodType.Thorgrim },
                { "noctura", OldGodType.Noctura },
                { "aurelion", OldGodType.Aurelion },
                { "terravok", OldGodType.Terravok },
                { "manwe", OldGodType.Manwe }
            };

            int migrationCount = 0;

            foreach (var mapping in godMappings)
            {
                string godName = mapping.Key;
                OldGodType godType = mapping.Value;

                // Check for various story flags that indicate god status
                bool wasDestroyed = storyFlags.TryGetValue($"{godName}_destroyed", out bool destroyed) && destroyed;
                bool wasDefeated = storyFlags.TryGetValue($"{godName}_defeated", out bool defeated) && defeated;
                bool wasSaved = storyFlags.TryGetValue($"{godName}_saved", out bool saved) && saved;
                bool wasAllied = storyFlags.TryGetValue($"{godName}_ally", out bool allied) && allied;
                bool wasAwakened = storyFlags.TryGetValue($"{godName}_awakened", out bool awakened) && awakened;

                if (story.OldGodStates.TryGetValue(godType, out var godState))
                {
                    // Only migrate if the current state is NOT already resolved
                    bool isAlreadyResolved = godState.Status == GodStatus.Defeated ||
                                              godState.Status == GodStatus.Saved ||
                                              godState.Status == GodStatus.Allied ||
                                              godState.Status == GodStatus.Awakened ||
                                              godState.Status == GodStatus.Consumed;

                    if (!isAlreadyResolved)
                    {
                        // Apply migration based on story flags
                        if (wasDestroyed || wasDefeated)
                        {
                            godState.Status = GodStatus.Defeated;
                            migrationCount++;
                        }
                        else if (wasSaved)
                        {
                            godState.Status = GodStatus.Saved;
                            migrationCount++;
                        }
                        else if (wasAllied)
                        {
                            godState.Status = GodStatus.Allied;
                            migrationCount++;
                        }
                        else if (wasAwakened)
                        {
                            godState.Status = GodStatus.Awakened;
                            migrationCount++;
                        }
                    }

                    // v0.57.2 — migrate HasBeenEncountered for players who resolved gods before
                    // the flag-setting code existed. Any terminal state (Defeated/Saved/Allied/
                    // Consumed/Awakened) necessarily means the player interacted with the god.
                    if (!godState.HasBeenEncountered && (
                        godState.Status == GodStatus.Defeated ||
                        godState.Status == GodStatus.Saved ||
                        godState.Status == GodStatus.Allied ||
                        godState.Status == GodStatus.Awakened ||
                        godState.Status == GodStatus.Consumed))
                    {
                        godState.HasBeenEncountered = true;
                    }
                }
            }

            if (migrationCount > 0)
            {
            }
        }
    }
} 