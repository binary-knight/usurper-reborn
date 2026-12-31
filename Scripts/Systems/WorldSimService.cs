using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UsurperRemake.Data;
using UsurperRemake.Utils;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Headless 24/7 world simulator service.
    /// Runs NPC AI, dungeon exploration, leveling, shopping, social dynamics
    /// without any interactive terminal or player session.
    /// State is periodically persisted to the shared SQLite database.
    /// </summary>
    public class WorldSimService
    {
        private readonly SqlSaveBackend sqlBackend;
        private readonly int simIntervalSeconds;
        private readonly float npcXpMultiplier;
        private readonly int saveIntervalMinutes;

        private WorldSimulator? worldSimulator;
        private DateTime lastSaveTime = DateTime.MinValue;
        private DateTime _lastWorldDailyReset = DateTime.MinValue;  // 7 PM ET world-level daily reset
        private long lastNpcVersion = 0;  // Track world_state NPC version to detect player changes
        // v1.1.13: the process-wide court version (OnlineStateManager), which the sessions' court changes advance
        // with the in-memory court, so the sim never writes under a version its court does not match
        private long lastRoyalCourtVersion => OnlineStateManager.RoyalCourtVersion ?? 0;
        private string? _lastNpcJsonHash;  // Dirty-check: skip NPC save when nothing changed

        // v0.64.1 audit fix: TTL bookkeeping for the engaged-NPC reload
        // preservation. Keyed by NPC name; value = when the flag was first
        // observed set. Entries cleared when the flag is observed released.
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime>
            _engagedFirstSeen = new(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan EngagedProtectionTtl = TimeSpan.FromHours(2);

        // Heartbeat support for embedded worldsim (database-level leader election)
        private string? _heartbeatOwnerId;
        private bool _heldWorldSimLock = true;   // v1.1.14: the last heartbeat's outcome, to log a change once
        // v1.1.14: a world sim that is not the owner by design (a door's embedded sim, the standalone sim) pauses
        // while another process holds the lock: no ticks, no world state writes, no final save
        private readonly bool _pauseWithoutLock;

        // O2: only the MUD's world sim writes the hourly world_snapshots row. The hour whose row is done (added, or
        // found already there), and the attempts made at the current hour with the time of the next one.
        private readonly bool _writeWorldSnapshots;
        private string? _snapshotDoneHour;
        private string? _snapshotTryHour;
        private int _snapshotTries;
        private DateTime _snapshotNextTry = DateTime.MinValue;
        internal const int SnapshotMaxTriesPerHour = 5;

        /// <summary>O2 test seam: runs at the start of the gauge read; a throw there is a failed read.</summary>
        internal Action? BeforeSnapshotGaugeRead;

        /// <summary>v1.1.14: this sim lost the lock and is paused until a heartbeat takes it back.</summary>
        internal bool PausedWithoutLock => _pauseWithoutLock && _heartbeatOwnerId != null && !_heldWorldSimLock;

        /// <summary>
        /// Signals when initialization (systems + world state load) is complete.
        /// Used by embedded mode so the player session waits until NPCs are ready.
        /// </summary>
        public TaskCompletionSource<bool> InitializationComplete { get; } = new();

        private readonly JsonSerializerOptions jsonOptions = new()
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            IncludeFields = true,
            Converters = { new TolerantEnumReadOnlyConverterFactory() }
        };

        public WorldSimService(
            SqlSaveBackend backend,
            int simIntervalSeconds = 60,
            float npcXpMultiplier = 0.25f,
            int saveIntervalMinutes = 5,
            string? heartbeatOwnerId = null,
            bool pauseWithoutLock = false,
            bool writeWorldSnapshots = false)
        {
            this.sqlBackend = backend;
            this.simIntervalSeconds = simIntervalSeconds;
            this.npcXpMultiplier = npcXpMultiplier;
            this.saveIntervalMinutes = saveIntervalMinutes;
            this._heartbeatOwnerId = heartbeatOwnerId;
            this._pauseWithoutLock = pauseWithoutLock;
            this._writeWorldSnapshots = writeWorldSnapshots;
        }

        /// <summary>
        /// Run the world simulator in a loop until cancellation is requested.
        /// </summary>
        public async Task RunAsync(CancellationToken cancellationToken)
        {
            DebugLogger.Instance.LogInfo("WORLDSIM", $"Starting persistent world simulator");
            DebugLogger.Instance.LogInfo("WORLDSIM", $"Sim interval: {simIntervalSeconds}s, NPC XP: {npcXpMultiplier:F2}x, Save interval: {saveIntervalMinutes}min");

            // Phase 1: Initialize minimal systems
            InitializeSystems();
            WorldEditLog.NoteLockOwnerId(_heartbeatOwnerId);   // v1.1.13: the lock this process's world sim holds
            OnlineStateManager.SimCourtStore = sqlBackend;   // v1.1.13: the court the sim's own court changes write to

            await LoadSharedRecordsAsync();   // v1.1.14: Phase 2 (NPCs, court, children, marriages, events, edits)

            // Phase 3: Set the NPC XP multiplier
            WorldSimulator.NpcXpMultiplier = npcXpMultiplier;

            // Phase 4: Run simulation loop
            lastSaveTime = DateTime.UtcNow;

            var aliveCount = NPCSpawnSystem.Instance.ActiveNPCs.Count(n => n.IsAlive && !n.IsDead);
            DebugLogger.Instance.LogInfo("WORLDSIM", $"Simulation running. NPCs: {aliveCount} alive / {NPCSpawnSystem.Instance.ActiveNPCs.Count} total");

            // Signal that initialization is complete (for embedded mode)
            InitializationComplete.TrySetResult(true);

            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        await RunOneTickAsync();
                    }
                    catch (Exception ex)
                    {
                        DebugLogger.Instance.LogError("WORLDSIM", $"Simulation step error: {ex.Message}\n{ex.StackTrace}");
                    }

                    await Task.Delay(TimeSpan.FromSeconds(simIntervalSeconds), cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown
            }
            finally
            {
                await ShutdownAsync();
            }
        }

        private int _tickCount;

        /// <summary>
        /// One pass of the loop: the heartbeat, then the tick, the daily reset, the world boss and a save when one is
        /// due. v1.1.14: a sim paused without the lock stops after the heartbeat, so it neither ticks nor writes.
        /// Returns whether it ticked.
        /// </summary>
        internal async Task<bool> RunOneTickAsync()
        {
            // Update heartbeat (embedded mode leader election)
            if (!await BeatWorldSimLockAsync()) return false;

            // v1.2.8 (F5): the players' teams as the store has them now; while no read has ever succeeded the
            // tick is held, as for a sim paused without the lock, so no team is taken for an NPC team unread
            if (!RefreshPlayerTeamNames()) return false;

            // Run one simulation tick
            worldSimulator?.SimulateStep();
            _tickCount++;

            // Check for 7 PM ET world daily reset
            CheckWorldDailyReset();

            // v1.1.4: the world boss tick (schedule, spawn, window end, Rally, phase, notices)
            await WorldBossSystem.Instance.Tick(sqlBackend);

            // Log status every 10 ticks
            if (_tickCount % 10 == 0)
            {
                var alive = NPCSpawnSystem.Instance.ActiveNPCs.Count(n => n.IsAlive && !n.IsDead);
                var dead = NPCSpawnSystem.Instance.ActiveNPCs.Count(n => (!n.IsAlive || n.IsDead) && !n.IsDowned);   // 1.3.3
                DebugLogger.Instance.LogDebug("WORLDSIM", $"Tick {_tickCount}: {alive} alive, {dead} dead NPCs");
            }

            // Check if it's time to persist state. 1.3.18: a tick whose trim moved members out of a team over the cap
            // saves now, so a login before the periodic save does not load the untrimmed roster back.
            bool trimSave = worldSimulator?.TakeTrimSaveRequest() ?? false;
            if (trimSave || (DateTime.UtcNow - lastSaveTime).TotalMinutes >= saveIntervalMinutes)
            {
                if (trimSave) DebugLogger.Instance.LogInfo("WORLDSIM", "A team over the cap was trimmed: world state saved this tick.");
                await SaveWorldState();
                lastSaveTime = DateTime.UtcNow;
            }

            // O2: the hourly world_snapshots row (the MUD's world sim only)
            if (_writeWorldSnapshots) WriteHourlySnapshotIfDue(DateTime.UtcNow);
            return true;
        }

        /// <summary>
        /// O2: the world_snapshots row of the current UTC hour, written once. Gauges (NPCs alive, dead and married,
        /// children, treasury, players online) as of now; births, deaths and marriages since the previous row, taken
        /// from WorldSnapshotCounters. The hour is done once its row is added or found already there (a second
        /// process start in the hour); the counts of a row found there go back to the next row. A failed gauge read,
        /// a failed write or a lost world sim lock writes nothing, gives the counts back and tries again on a later
        /// tick: at most SnapshotMaxTriesPerHour tries an hour, the wait doubling from one sim interval. Returns
        /// whether this call added the row. A sim paused without the lock writes nothing.
        /// </summary>
        internal bool WriteHourlySnapshotIfDue(DateTime utcNow)
        {
            if (PausedWithoutLock) return false;
            string hour = SqlSaveBackend.WorldSnapshotHourKey(utcNow);
            if (hour == _snapshotDoneHour) return false;
            if (hour != _snapshotTryHour)
            {
                _snapshotTryHour = hour;
                _snapshotTries = 0;
                _snapshotNextTry = DateTime.MinValue;
            }
            if (_snapshotTries >= SnapshotMaxTriesPerHour || utcNow < _snapshotNextTry) return false;
            _snapshotTries++;

            if (!TryReadSnapshotGauges(out var gauges))
            {
                WaitBeforeNextSnapshotTry(utcNow, "a gauge could not be read");
                return false;
            }

            var (births, deaths, marriages) = WorldSnapshotCounters.TakeAndReset();
            var outcome = sqlBackend.WriteWorldSnapshot(utcNow,
                new WorldSnapshotRow(gauges.Alive, gauges.Dead, gauges.Married, gauges.Children, gauges.Treasury,
                    births, deaths, marriages),
                _heartbeatOwnerId);
            if (outcome == WorldSnapshotWrite.Inserted)
            {
                _snapshotDoneHour = hour;
                return true;
            }
            WorldSnapshotCounters.GiveBack(births, deaths, marriages);
            if (outcome == WorldSnapshotWrite.AlreadyExists) _snapshotDoneHour = hour;
            else WaitBeforeNextSnapshotTry(utcNow, outcome == WorldSnapshotWrite.NotOwner ? "another process holds the world sim lock" : "the write failed");
            return false;
        }

        private void WaitBeforeNextSnapshotTry(DateTime utcNow, string why)
        {
            double seconds = Math.Max(1, simIntervalSeconds) * (1 << Math.Min(_snapshotTries - 1, 10));
            _snapshotNextTry = utcNow.AddSeconds(Math.Min(seconds, 15 * 60));
            DebugLogger.Instance.LogWarning("WORLDSIM", $"World snapshot not written ({why}); try {_snapshotTries} of {SnapshotMaxTriesPerHour} this hour.");
        }

        /// <summary>
        /// O2: the gauges, or false when any of them cannot be read. The roster and the children are copied with
        /// ToArray (they have no lock), again if a session changes one under the copy.
        /// </summary>
        private bool TryReadSnapshotGauges(out (long Alive, long Dead, long Married, long Children, long Treasury) gauges)
        {
            gauges = default;
            try
            {
                BeforeSnapshotGaugeRead?.Invoke();
                var npcs = CopyWithRetry(() => NPCSpawnSystem.Instance?.ActiveNPCs?.ToArray() ?? Array.Empty<NPC>());
                var children = CopyWithRetry(() => FamilySystem.Instance?.AllChildren?.ToArray() ?? Array.Empty<Child>());
                gauges = (
                    npcs.Count(n => n != null && n.IsAlive && !n.IsDead),
                    npcs.Count(n => n != null && (!n.IsAlive || n.IsDead) && !n.IsDowned),   // as the tick log counts
                    npcs.Count(n => n != null && n.IsMarried),   // as the dashboard summary counts
                    children.Count(c => c != null && !c.Deleted),
                    CastleLocation.GetCurrentKing()?.Treasury ?? 0);
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogWarning("WORLDSIM", $"World snapshot gauges not read: {ex.Message}");
                return false;
            }
        }

        /// <summary>A copy of a list another thread may change: tried three times, the last failure thrown.</summary>
        private static T[] CopyWithRetry<T>(Func<T[]> copy)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return copy(); }
                catch (Exception) when (attempt < 3) { }
            }
        }

        /// <summary>The loop's end: the final save (v1.1.14: skipped by a sim paused without the lock), then the lock released.</summary>
        internal async Task ShutdownAsync()
        {
            // Graceful shutdown: save state one final time, without the maintenance (1.3.13: a door exits about five
            // seconds after Quit, and on Windows an exit during a long prune crashed the process)
            DebugLogger.Instance.LogInfo("WORLDSIM", "Shutting down - saving final state...");
            await SaveWorldStateCore(maintenance: false);

            // Release worldsim lock (embedded mode)
            if (_heartbeatOwnerId != null)
            {
                sqlBackend.ReleaseWorldSimLock(_heartbeatOwnerId);
                DebugLogger.Instance.LogInfo("WORLDSIM", "Released worldsim lock");
            }

            // Clear database callback
            NewsSystem.DatabaseCallback = null;

            // Signal initialization complete in case we're shutting down before init finished
            InitializationComplete.TrySetResult(false);

            DebugLogger.Instance.LogInfo("WORLDSIM", "Final state saved. Goodbye.");
        }

        /// <summary>
        /// v1.1.14: the heartbeat (a compare-and-swap on the lock). Returns whether this sim may tick and write:
        /// always for a sim that does not pause (the MUD's, the owner by design), else only while it holds the
        /// lock. A paused sim that takes the lock back loads every shared record again first, since the process
        /// that held the lock meanwhile wrote them and this sim's copies are stale.
        /// </summary>
        internal async Task<bool> BeatWorldSimLockAsync()
        {
            if (_heartbeatOwnerId == null) return true;
            bool wasPaused = PausedWithoutLock;
            bool held = sqlBackend.UpdateWorldSimHeartbeat(_heartbeatOwnerId);
            if (held != _heldWorldSimLock)
                DebugLogger.Instance.LogWarning("WORLDSIM", held
                    ? "This world sim holds the world sim lock again."
                    : _pauseWithoutLock
                        ? "Another process holds the world sim lock; this world sim pauses (no ticks, no writes) until it takes it back."
                        : "Another process holds the world sim lock; this world sim no longer claims it.");
            _heldWorldSimLock = held;
            if (wasPaused && held)
            {
                await LoadSharedRecordsAsync();
                _lastNpcJsonHash = null;
                lastSaveTime = DateTime.UtcNow;
            }
            return !PausedWithoutLock;
        }

        /// <summary>
        /// The shared records the sim holds in memory, loaded from world_state, with the world edits re-applied and
        /// the npcs version noted. v1.1.14: at start, and when a paused sim takes the lock back.
        /// </summary>
        private async Task LoadSharedRecordsAsync()
        {
            // Phase 2: Load NPC state from database
            await LoadWorldState();

            // Phase 2.5: Load king/royal court state from world_state (the authoritative source)
            LoadRoyalCourtFromWorldState();

            // Phase 2.6: Load children, marriages, and world events from world_state
            // These must survive world sim restarts (previously lost on restart)
            LoadChildrenState();
            LoadMarriageRegistryState();
            LoadWorldEventsState();
            LoadEndedQuestsState();   // 1.3.11 (K4)
            LoadSettlementState();
            LoadUsedNamesState();

            // v1.1.13: the owner re-applies the world edits to what it just loaded (roster, court, registry)
            ReapplyWorldEdits();

            // Load last world daily reset time from world_state
            LoadLastWorldDailyReset();

            // Load player team names so WorldSimulator can protect them from NPC AI (v1.2.8: then before every tick)
            RefreshPlayerTeamNames();

            // Track initial versions so we can detect player modifications
            lastNpcVersion = sqlBackend.GetWorldStateVersion(OnlineStateManager.KEY_NPCS);
            DebugLogger.Instance.LogInfo("WORLDSIM", $"Initial versions - NPC: {lastNpcVersion}, Royal court: {lastRoyalCourtVersion}");
        }

        /// <summary>
        /// Initialize only the systems needed for headless simulation.
        /// Skips: TerminalEmulator, LocationManager, UI systems, auth, player tracking.
        /// </summary>
        private void InitializeSystems()
        {
            DebugLogger.Instance.LogInfo("WORLDSIM", "Initializing minimal systems...");

            // Initialize save system with SQL backend
            SaveSystem.InitializeWithBackend(sqlBackend);

            // Initialize static data systems
            EquipmentDatabase.Initialize();

            // Ensure NPC spawn system singleton exists
            _ = NPCSpawnSystem.Instance;

            // Ensure news system singleton exists (for NPC activity news)
            _ = NewsSystem.Instance;

            // Route NPC news to database for website activity feed ("The Living World")
            NewsSystem.DatabaseCallback = (message) =>
            {
                try
                {
                    _ = sqlBackend.AddNews(message, "npc", null!);
                }
                catch { /* fail silently - don't crash sim for logging */ }
            };
            DebugLogger.Instance.LogInfo("WORLDSIM", "NPC activity feed wired to database");

            // Create WorldSimulator but do NOT start its internal background loop.
            // We drive SimulateStep() directly in our controlled loop.
            worldSimulator = new WorldSimulator();
            worldSimulator.SetActive(true);

            // Give the world sim and challenge system access to the SQL backend
            WorldSimulator.SqlBackend = sqlBackend;
            ChallengeSystem.Instance.SqlBackend = sqlBackend;

            DebugLogger.Instance.LogInfo("WORLDSIM", "Minimal systems initialized for headless simulation");
        }

        /// <summary>
        /// Load NPC state from the shared world_state table.
        /// If no state exists, initialize fresh NPCs from templates.
        /// </summary>
        private async Task LoadWorldState()
        {
            try
            {
                long npcVersion = sqlBackend.GetWorldStateVersion(OnlineStateManager.KEY_NPCS);   // v1.1.13: read before the value
                var npcJson = await sqlBackend.LoadWorldState(OnlineStateManager.KEY_NPCS);
                if (!string.IsNullOrEmpty(npcJson))
                {
                    var npcData = JsonSerializer.Deserialize<List<NPCData>>(npcJson, jsonOptions);
                    if (npcData != null && npcData.Count > 0)
                    {
                        lock (OnlineStateManager.RosterLock)   // v1.1.13: the live roster is the stored one of this version
                        {
                            RestoreNPCsFromData(npcData);
                            OnlineStateManager.NoteRosterRestored(npcVersion);
                        }
                        DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded {npcData.Count} NPCs from database");

                        // One-time class distribution rebalance (v0.52.1)
                        NPCSpawnSystem.Instance.RebalanceClassDistribution();

                        // Process dead NPCs for respawn
                        worldSimulator?.ProcessDeadNPCsOnLoad();
                        return;
                    }
                }

                // No existing state -- initialize fresh NPCs from templates
                DebugLogger.Instance.LogInfo("WORLDSIM", "No existing NPC state found. Initializing fresh NPCs...");
                await NPCSpawnSystem.Instance.InitializeClassicNPCs();
                DebugLogger.Instance.LogInfo("WORLDSIM", $"Initialized {NPCSpawnSystem.Instance.ActiveNPCs.Count} fresh NPCs");
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load world state: {ex.Message}\n{ex.StackTrace}");

                // CRITICAL: Do NOT wipe NPCs on load failure. If we already have NPCs in memory
                // (e.g., from a previous successful load), keep them. Wiping 120+ leveled NPCs
                // because of one bad NPC record is catastrophic — players lose team members and
                // all NPC levels reset to 5-10.
                var existingCount = NPCSpawnSystem.Instance.ActiveNPCs.Count;
                if (existingCount > 0)
                {
                    DebugLogger.Instance.LogWarning("WORLDSIM", $"Keeping {existingCount} existing NPCs in memory despite load failure. NOT reinitializing.");
                }
                else
                {
                    // Only initialize fresh NPCs if we truly have none (first-ever startup with corrupt DB)
                    DebugLogger.Instance.LogWarning("WORLDSIM", "No NPCs in memory and load failed. Initializing fresh as last resort.");
                    await NPCSpawnSystem.Instance.InitializeClassicNPCs();
                }
            }
        }

        /// <summary>
        /// Persist current NPC state to the shared database.
        /// Before saving, checks if a player session has modified the NPC data since our last save.
        /// If so, reloads from DB first to pick up player changes (prevents divergence).
        /// </summary>
        private async Task SaveWorldState() => await SaveWorldStateCore(maintenance: true);

        /// <summary>
        /// 1.3.13: maintenance (the news, combat and orphan prunes, team and guild upkeep, world edit cleanup) runs
        /// on the periodic saves only. The shutdown save skips it, so a door session that exits a few seconds after
        /// Quit is not cut off in the middle of a long prune.
        /// </summary>
        private async Task SaveWorldStateCore(bool maintenance)
        {
            // v1.1.14: a sim paused without the lock writes nothing (the periodic save and the final one)
            if (PausedWithoutLock)
            {
                DebugLogger.Instance.LogInfo("WORLDSIM", "World state not saved: another process holds the world sim lock.");
                return;
            }
            try
            {
                // Check if NPC data was modified by a player session since our last save.
                // Both game server and world sim write to the same world_state key.
                // The version auto-increments on each write, so if it changed, a player saved.
                long currentNpcVersion = sqlBackend.GetWorldStateVersion(OnlineStateManager.KEY_NPCS);
                // v1.1.14: a newer version this process's live roster was itself written as (a purge's write,
                // PersistNpcWorldNow) or restored from holds nothing the live roster lacks. It is adopted, not
                // reloaded: a reload would drop the sim's changes made since that write. A later write by
                // another process fails the versioned write below and is reloaded on the next pass.
                if (currentNpcVersion > lastNpcVersion && lastNpcVersion > 0 && OnlineStateManager.LiveRosterVersion == currentNpcVersion)
                {
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"NPC data v{currentNpcVersion} was written from this process's live roster; adopted without a reload.");
                    lastNpcVersion = currentNpcVersion;
                }
                if (currentNpcVersion > lastNpcVersion && lastNpcVersion > 0)
                {
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"NPC data modified by game server (v{lastNpcVersion} → v{currentNpcVersion}). Reloading to pick up player changes...");

                    // Capture world-sim-managed state BEFORE reloading from DB.
                    // Player sessions write stale NPC data that may overwrite active pregnancies,
                    // marriage state changes, equipment changes, or other world-sim-driven mutations.
                    var activePregnancies = new Dictionary<string, (DateTime DueDate, string? FatherName)>();
                    var activeEquipment = new Dictionary<string, Dictionary<EquipmentSlot, int>>();
                    // v0.64.1 spouse-death fix: IsInConversation is a TRANSIENT flag
                    // (not serialized) that protects NPCs in a player's dungeon party
                    // from world-sim kills. A reload rebuilds every NPC object with the
                    // flag defaulting to false, silently stripping the protection from
                    // a spouse who is mid-dungeon-run with a player. Capture + restore
                    // it across the reload like pregnancies/equipment.
                    //
                    // v0.64.1 audit fix (TTL): a hard crash mid-dungeon (no finally)
                    // can leave the flag stuck true; without an expiry this
                    // capture/restore would immortalize the leak (the NPC permanently
                    // immune to world-sim death AND un-interactable). Track when each
                    // name was FIRST seen engaged and stop restoring after 2 hours --
                    // far longer than any dungeon run, short enough to self-heal leaks.
                    var engagedNpcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var npc in NPCSpawnSystem.Instance.ActiveNPCs)
                    {
                        var key = npc.Name2 ?? npc.Name1;
                        if (npc.PregnancyDueDate.HasValue)
                        {
                            activePregnancies[key] = (npc.PregnancyDueDate.Value, npc.PregnancyFatherName);
                        }
                        // Capture equipment — player may have given NPCs new gear between saves
                        if (npc.EquippedItems != null && npc.EquippedItems.Count > 0)
                        {
                            activeEquipment[key] = new Dictionary<EquipmentSlot, int>(npc.EquippedItems);
                        }
                        if (npc.IsInConversation)
                        {
                            // TTL bookkeeping: record first-seen-engaged time; only
                            // carry the protection across the reload while the entry
                            // is younger than the expiry window.
                            var firstSeen = _engagedFirstSeen.GetOrAdd(key, _ => DateTime.UtcNow);
                            if (DateTime.UtcNow - firstSeen < EngagedProtectionTtl)
                            {
                                engagedNpcs.Add(key);
                            }
                            else
                            {
                                DebugLogger.Instance.LogInfo("WORLDSIM",
                                    $"Engaged-protection TTL expired for {key} -- dropping stale IsInConversation across reload");
                            }
                        }
                        else
                        {
                            // Flag released normally -- clear the first-seen record
                            // so a future re-engagement starts a fresh TTL window.
                            _engagedFirstSeen.TryRemove(key, out _);
                        }
                    }

                    await LoadWorldState();
                    _lastNpcJsonHash = null; // Invalidate hash so next save always writes after reload+merge

                    // Merge back engaged-with-player protection (see capture note above)
                    if (engagedNpcs.Count > 0)
                    {
                        int reprotected = 0;
                        foreach (var npc in NPCSpawnSystem.Instance.ActiveNPCs)
                        {
                            var key = npc.Name2 ?? npc.Name1;
                            if (engagedNpcs.Contains(key))
                            {
                                npc.IsInConversation = true;
                                reprotected++;
                            }
                        }
                        if (reprotected > 0)
                        {
                            DebugLogger.Instance.LogInfo("WORLDSIM", $"Re-protected {reprotected} player-engaged NPCs after reload");
                        }
                    }

                    // Merge back pregnancies that the player session overwrote with stale data
                    if (activePregnancies.Count > 0)
                    {
                        int restored = 0;
                        foreach (var npc in NPCSpawnSystem.Instance.ActiveNPCs)
                        {
                            var key = npc.Name2 ?? npc.Name1;
                            if (!npc.PregnancyDueDate.HasValue && activePregnancies.TryGetValue(key, out var pregData))
                            {
                                // Only restore if the due date hasn't already passed
                                // (if it passed, the pregnancy should have been processed before the reload)
                                npc.PregnancyDueDate = pregData.DueDate;
                                npc.PregnancyFatherName = pregData.FatherName;
                                restored++;
                            }
                        }
                        if (restored > 0)
                        {
                            DebugLogger.Instance.LogInfo("WORLDSIM", $"Restored {restored} pregnancies after player-triggered reload");
                        }
                    }

                    // Merge back equipment that a player session may have given NPCs
                    if (activeEquipment.Count > 0)
                    {
                        int restored = 0;
                        foreach (var npc in NPCSpawnSystem.Instance.ActiveNPCs)
                        {
                            var key = npc.Name2 ?? npc.Name1;
                            if (activeEquipment.TryGetValue(key, out var equip))
                            {
                                // Compare: if the reloaded NPC has different equipment, prefer the pre-reload version
                                // (the in-memory version is more recent than what was in the DB)
                                bool differs = npc.EquippedItems.Count != equip.Count;
                                if (!differs)
                                {
                                    foreach (var kvp in equip)
                                    {
                                        if (!npc.EquippedItems.TryGetValue(kvp.Key, out var reloadedId) || reloadedId != kvp.Value)
                                        {
                                            differs = true;
                                            break;
                                        }
                                    }
                                }
                                if (differs)
                                {
                                    npc.EquippedItems.Clear();
                                    foreach (var kvp in equip)
                                    {
                                        npc.EquippedItems[kvp.Key] = kvp.Value;
                                    }
                                    npc.RecalculateStats();
                                    restored++;
                                }
                            }
                        }
                        if (restored > 0)
                        {
                            DebugLogger.Instance.LogInfo("WORLDSIM", $"Restored equipment for {restored} NPCs after player-triggered reload");
                        }
                    }

                    // Reload royal court too (NPC changes often accompany king changes).
                    // Read the version BEFORE loading: if a player writes in
                    // between, our baseline is older than the content, which
                    // costs one spurious reload next cycle (fail-safe) instead
                    // of letting a guarded write pass against unseen content.
                    LoadRoyalCourtFromWorldState();   // v1.1.13: notes the version it read

                    // v0.65.0 (CAS): adopt the reloaded version as our baseline.
                    // Pre-CAS this didn't matter (the write was blind); with the
                    // version-guarded write below, failing to advance here would
                    // make every post-reload save fail its guard forever (the DB
                    // is at currentNpcVersion, our expected stayed at the old
                    // value) -- an infinite reload/skip loop.
                    lastNpcVersion = currentNpcVersion;
                }

                // Check if royal court was modified by a player session since our last save.
                // This catches changes that ONLY affect royal_court without changing NPC data:
                // treasury deposits, tax policy changes, guard salary payments, etc.
                long currentRoyalCourtVersion = sqlBackend.GetWorldStateVersion("royal_court");
                if (currentRoyalCourtVersion > lastRoyalCourtVersion)   // v1.1.13: a court never loaded here is loaded too
                {
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Royal court modified by player (v{lastRoyalCourtVersion} → v{currentRoyalCourtVersion}). Reloading...");
                    LoadRoyalCourtFromWorldState();
                }

                // v1.1.13: before every save and after any reload above, the owner re-applies the world edits
                var editsInPass = ReapplyWorldEdits();

                // Save our NPC state (either fresh from reload or accumulated simulation changes)
                // Dirty-check: hash the serialized JSON and skip the DB write if nothing changed.
                // The NPC blob is ~18 MB, so avoiding unnecessary writes saves significant I/O.
                var (npcData, rosterGeneration) = OnlineStateManager.SnapshotLiveRoster();   // v1.1.13: with the rebuild it belongs to
                var json = JsonSerializer.Serialize(npcData, jsonOptions);

                // Use a fast hash to detect changes (SHA256 of the JSON string)
                string jsonHash;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                {
                    var hashBytes = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(json));
                    jsonHash = Convert.ToHexString(hashBytes);
                }

                var aliveCount = NPCSpawnSystem.Instance.ActiveNPCs.Count(n => n.IsAlive && !n.IsDead);
                bool npcsHoldEdits = false;   // v1.1.14: this pass's npcs write landed with the re-applied edits

                if (jsonHash != _lastNpcJsonHash)
                {
                    // v0.65.0 (1.0-prep SR): version-guarded write (CAS). The
                    // version check at the top of this method and this write
                    // are separated by the whole capture/reload/merge/serialize
                    // block -- hundreds of ms on an ~18 MB blob. A player
                    // session's SaveAllSharedState landing in that window used
                    // to be silently clobbered by our stale snapshot (the
                    // v0.61.2 race class). The guard turns that clobber into a
                    // skipped cycle: the conflict bumps the stored version, so
                    // the NEXT SaveWorldState's version check triggers the
                    // existing reload+merge machinery (pregnancies, equipment,
                    // engaged-protection) and saves the reconciled state.
                    bool wrote = await sqlBackend.SaveWorldStateIfVersion(
                        OnlineStateManager.KEY_NPCS, json, lastNpcVersion);
                    if (wrote)
                    {
                        _lastNpcJsonHash = jsonHash;
                        // CAS guarantees expected -> expected+1 (insert path is
                        // 0 -> 1, same shape). Compute locally instead of
                        // re-reading: a non-transactional re-read could adopt a
                        // concurrent player write's version, making next
                        // cycle's reload check see "nothing new" and skip the
                        // merge that write was owed.
                        lastNpcVersion = lastNpcVersion + 1;
                        OnlineStateManager.NoteLiveRosterWritten(rosterGeneration, lastNpcVersion);   // v1.1.13: the live roster is stored at this version
                        DebugLogger.Instance.LogInfo("WORLDSIM", $"State saved (v{lastNpcVersion}): {aliveCount} alive NPCs at {DateTime.UtcNow:HH:mm:ss}");
                        npcsHoldEdits = true;
                    }
                    else
                    {
                        // Edge: lastNpcVersion == 0 means the row didn't exist at
                        // startup but another writer created it before our first
                        // save. The reload trigger requires lastNpcVersion > 0,
                        // so without adopting a baseline we'd skip forever. The
                        // writer shares our in-process object graph (MUD mode is
                        // single-process), so adopting its row as baseline is
                        // safe; our pending state saves next cycle.
                        if (lastNpcVersion == 0)
                            lastNpcVersion = sqlBackend.GetWorldStateVersion(OnlineStateManager.KEY_NPCS);

                        DebugLogger.Instance.LogInfo("WORLDSIM",
                            $"NPC save skipped: version conflict or write error (likely a player write during our save window). Will reload+merge next cycle.");
                    }
                }
                else
                {
                    DebugLogger.Instance.LogDebug("WORLDSIM", $"NPC state unchanged, skipping write: {aliveCount} alive NPCs at {DateTime.UtcNow:HH:mm:ss}");
                }

                // Save royal court to world_state (authoritative - world sim maintains this).
                // Version tracking happens inside (CAS local increment); re-reading
                // here would reintroduce the concurrent-version-adoption race.
                // v1.1.13: a throne edit is applied once this versioned write holds it
                if (await SaveRoyalCourtToWorldState())
                    MarkEditsApplied(editsInPass, WorldEditLog.VacateThrone);

                // Save economy summary for the dashboard
                await SaveEconomyState();

                // Save children data (dashboard + raw for round-trip)
                await SaveChildrenState();

                // Save NPC marriage registry (survives world sim restart)
                bool registrySaved = await SaveMarriageRegistryState();
                // v1.1.14: a forget_character edit is applied once both records hold it: the npcs write above and
                // the marriages record (its registry marriages ended). Marked after the npcs write alone, a crash
                // before this save and a restart past the re-apply window loaded the marriage back.
                if (npcsHoldEdits && registrySaved)
                    MarkEditsApplied(editsInPass, WorldEditLog.ForgetCharacter);

                // Save world events (plagues, festivals, wars, etc.)
                await SaveWorldEventsState();

                // Save NPC settlement state
                await SaveSettlementState();

                // v1.0.4: names ever used by NPCs (survives corpse pruning and restarts)
                await SaveUsedNamesState();

                if (!maintenance) return;

                // Prune old news with per-category caps (NPC news doesn't evict player news)
                await sqlBackend.PruneAllNews(hoursToKeep: 48, maxNpcNews: 500, maxPlayerNews: 200);

                // Prune combat telemetry. 1.2.6: non-deaths kept 30 days / 15000 rows; deaths kept
                // 90 days and exempt from the row cap so victories can't evict them (the bug that
                // made the table report 3 deaths when saves had 63).
                await sqlBackend.PruneCombatEvents();

                // Clean up orphaned data from deleted players
                await sqlBackend.PruneOrphanedPlayerData();

                // v1.1.11: teams nobody is in any more
                PruneEmptyTeams();

                // v1.1.11: then teams whose leader has left them
                PassLeadershipOfDepartedLeaders();

                // v1.1.14: and guilds left with no leader, once a member can lead (a web unban lands here)
                (GuildSystem.Instance ?? new GuildSystem(sqlBackend.DatabasePath, register: false)).FillLeaderlessGuilds();

                // v1.1.13: applied world edits go after 7 days; unapplied ones stay and are reported
                if (WorldEditLog.IsOwnerProcess(sqlBackend))
                {
                    sqlBackend.PruneAppliedWorldEdits(WorldEditLog.PruneAppliedDays);
                    WorldEditLog.ReportUnapplied(sqlBackend);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save world state: {ex.Message}");
            }
        }

        /// <summary>
        /// v1.1.13: in the owner process, apply every world edit still owed (WorldEditLog) to the live world.
        /// Returns the edits not yet marked applied; while there are any, the next roster write is forced
        /// (the dirty-check would skip it when the edit changed nothing), so the mark follows a real write.
        /// </summary>
        internal List<WorldEdit> ReapplyWorldEdits()
        {
            try
            {
                if (!WorldEditLog.IsOwnerProcess(sqlBackend)) return new List<WorldEdit>();
                var edits = sqlBackend.GetWorldEditsToApply(WorldEditLog.ReapplyHours);
                if (edits.Count == 0) return edits;
                var kingBefore = CastleLocation.GetCurrentKing();
                int changed = WorldEditLog.Apply(sqlBackend, edits);
                if (!ReferenceEquals(kingBefore, CastleLocation.GetCurrentKing())) _courtChangedByEdit = true;
                if (changed > 0)
                    DebugLogger.Instance.LogInfo("WORLD_EDITS", $"Re-applied {edits.Count} world edit(s): {changed} change(s) to the live world.");
                var owed = edits.Where(e => e.AppliedAt == null).ToList();
                if (owed.Count > 0 || changed > 0) _lastNpcJsonHash = null;
                return owed;
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLD_EDITS", $"Re-applying world edits failed: {ex.Message}");
                return new List<WorldEdit>();
            }
        }

        // v1.1.13: a re-applied vacate_throne changed the king, so the court is written even when vacant
        private bool _courtChangedByEdit;

        private void MarkEditsApplied(List<WorldEdit> edits, string kind)
        {
            var ids = edits.Where(e => e.Kind == kind).Select(e => e.Id).ToList();
            if (ids.Count > 0) sqlBackend.MarkWorldEditsApplied(ids, WorldEditLog.ProcessLabel);
        }

        /// <summary>
        /// Load royal court state from world_state.
        /// The world_state 'royal_court' key is the single source of truth for king identity,
        /// treasury, tax rates, court members, etc. Both the world sim and player sessions
        /// read/write this key. The world sim is the primary maintainer; player actions
        /// (throne challenges, tax changes) write updates to this key immediately.
        /// </summary>
        internal void LoadRoyalCourtFromWorldState()
        {
            try
            {
                long version = sqlBackend.GetWorldStateVersion("royal_court");   // v1.1.13: read before the value
                var json = sqlBackend.LoadWorldState("royal_court").GetAwaiter().GetResult();
                if (string.IsNullOrEmpty(json)) return;

                // v1.1.13: the loader both processes share; the court and its version are noted together
                var royalCourt = JsonSerializer.Deserialize<RoyalCourtSaveData>(json, jsonOptions);
                if (OnlineStateManager.ApplyLoadedCourt(royalCourt, version))
                {
                    // v1.1.11: the NPC succession used whenever there is no king fills it now
                    ChallengeSystem.Instance.ClaimEmptyThroneIfVacant();
                    return;
                }
                var king = CastleLocation.GetCurrentKing();
                if (king != null)
                    DebugLogger.Instance.LogDebug("WORLDSIM", $"Royal court loaded: King {king.Name}, Treasury {king.Treasury:N0}, Guards {king.Guards.Count}, Monsters {king.MonsterGuards.Count}");
                RepairRulerMark();
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load royal court from world_state: {ex.Message}");
            }
        }

        private string? _rulerMarkChecked;       // the ruler whose mark was judged; the player lookup reads every save
        private string? _rulerMarkReadFailed;    // the ruler whose failed lookup was logged

        /// <summary>
        /// 1.3.19: until this version a login could leave another ruler's AI and sex on the stored court, so a player
        /// king was challenged as an NPC is, or the other way round. Once per ruler, the owner process puts the mark
        /// right where the name leaves no doubt: an NPC has it and no character does, or one character has it and no
        /// NPC does. Anything else stays as stored. One guarded court change, which checks the name and the mark again.
        /// </summary>
        private void RepairRulerMark()
        {
            var king = CastleLocation.GetCurrentKing();
            if (king is not { IsActive: true } || king.Name == _rulerMarkChecked || !WorldEditLog.IsOwnerProcess(sqlBackend)) return;
            string name = king.Name;
            CharacterAI ai;
            CharacterSex sex;
            try
            {
                var npc = NPCSpawnSystem.Instance.ActiveNPCs.FirstOrDefault(n => n.Name == name || n.Name2 == name);
                if (npc == null && !NPCSpawnSystem.Instance.IsRosterTrustworthy) return;   // asked again at the next load
                var players = sqlBackend.CharactersNamed(name);
                if (npc != null && players.Count == 0)
                    (ai, sex) = (CharacterAI.Computer, npc.Sex);
                else if (npc == null && players.Count == 1)
                {
                    var save = sqlBackend.ReadGameData(players[0]).GetAwaiter().GetResult();
                    if (save?.Player == null) throw new InvalidOperationException("the ruler's save could not be read");
                    (ai, sex) = (CharacterAI.Human, (CharacterSex)save.Player.Sex);
                }
                else
                {
                    _rulerMarkChecked = name;
                    DebugLogger.Instance.LogInfo("WORLDSIM",
                        $"Ruler mark of {name} left as stored: NPC of that name {(npc != null ? "yes" : "no")}, characters {players.Count}.");
                    return;
                }
            }
            catch (Exception ex)
            {
                if (_rulerMarkReadFailed != name)
                    DebugLogger.Instance.LogWarning("WORLDSIM", $"Ruler mark of {name} not checked: {ex.Message}");
                _rulerMarkReadFailed = name;
                return;
            }

            if (sex is not (CharacterSex.Male or CharacterSex.Female)) sex = king.Sex;
            if (king.AI == ai && king.Sex == sex)
            {
                _rulerMarkChecked = name;
                return;
            }
            bool written = OnlineStateManager.ApplyCourtChangeAsync(sqlBackend, court =>
            {
                if (court.KingName != name || (court.KingAI == (int)ai && court.KingSex == (int)sex)) return false;
                court.KingAI = (int)ai;
                court.KingSex = (int)sex;
                return true;
            }).GetAwaiter().GetResult();
            if (!written) return;
            _rulerMarkChecked = name;
            DebugLogger.Instance.LogInfo("WORLDSIM", $"Ruler mark of {name} put right: {ai}, {sex}.");
        }

        /// <summary>
        /// Save current royal court state to world_state.
        /// This is the authoritative write - the world sim maintains this data.
        /// </summary>
        /// <returns>v1.1.13: true when the stored court is this process's court (written now, or already it).</returns>
        internal async Task<bool> SaveRoyalCourtToWorldState()
        {
            try
            {
                var king = CastleLocation.GetCurrentKing();
                // v1.1.13: a vacancy a throne edit made here is written as one; otherwise nothing to write
                if (king == null && !_courtChangedByEdit)
                    return lastRoyalCourtVersion == sqlBackend.GetWorldStateVersion("royal_court");

                // v1.1.13: the in-memory court is written under the version it was loaded at or last written as.
                // Every change to it (tax, upkeep, payments, purchases) was already its own guarded write, so on
                // a conflict the stored court is loaded and this copy is not written over it.
                var (json, loadedAt) = OnlineStateManager.SnapshotCourt(throneVacated: true);
                long version = loadedAt ?? (sqlBackend.GetWorldStateVersion("royal_court") == 0 ? 0 : -1);
                if (version >= 0 && await sqlBackend.SaveWorldStateIfVersion("royal_court", json, version))
                {
                    OnlineStateManager.NoteCourtWritten(version);
                    _courtChangedByEdit = false;
                    return true;
                }
                DebugLogger.Instance.LogInfo("WORLDSIM",
                    "Royal court save skipped: the stored court changed since it was loaded. Reloading it.");
                LoadRoyalCourtFromWorldState();
                return false;
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save royal court to world_state: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Save economy/tax data to the shared database for the dashboard to read.
        /// The world sim runs headlessly (no player session), so it can't see the player.
        /// If the game server previously wrote a player as city control leader, preserve
        /// that info as long as the controlling team hasn't changed.
        /// </summary>
        private async Task SaveEconomyState()
        {
            try
            {
                var king = CastleLocation.GetCurrentKing();
                var cityInfo = CityControlSystem.Instance.GetCityControlInfo();
                var leader = CityControlSystem.Instance.GetCityControlLeader();

                // World sim can't see the player, so leader.IsPlayer will always be false here.
                // Check if the game server previously wrote economy data with a player leader.
                // If the controlling team matches, preserve the player leader info and member count.
                string leaderName = leader.Name;
                long leaderBank = leader.BankGold;
                bool leaderIsPlayer = leader.IsPlayer;
                int memberCount = cityInfo.MemberCount;
                long totalPower = cityInfo.TotalPower;

                if (!leaderIsPlayer)
                {
                    try
                    {
                        var existingJson = await sqlBackend.LoadWorldState("economy");
                        if (!string.IsNullOrEmpty(existingJson))
                        {
                            var existing = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(existingJson);
                            if (existing != null &&
                                existing.TryGetValue("cityControlLeaderIsPlayer", out var isPlayerEl) &&
                                isPlayerEl.ValueKind == JsonValueKind.True &&
                                existing.TryGetValue("cityControlTeam", out var teamEl) &&
                                !string.IsNullOrEmpty(teamEl.GetString()))
                            {
                                // Game server wrote a player as leader — preserve their turf control
                                // even if the world sim can't see the team (player-only team, player offline)
                                var playerTeamName = teamEl.GetString()!;
                                if (existing.TryGetValue("cityControlLeader", out var nameEl))
                                    leaderName = nameEl.GetString() ?? leaderName;
                                if (existing.TryGetValue("cityControlLeaderBank", out var bankEl))
                                    leaderBank = bankEl.GetInt64();
                                if (existing.TryGetValue("cityControlMembers", out var membersEl))
                                    memberCount = membersEl.GetInt32();
                                if (existing.TryGetValue("cityControlPower", out var powerEl))
                                    totalPower = powerEl.GetInt64();
                                leaderIsPlayer = true;
                                // Override cityInfo.TeamName since the world sim might report "None"
                                // for a player-only team
                                cityInfo = (playerTeamName, memberCount, totalPower);
                            }
                        }
                    }
                    catch { /* ignore parse errors, fall through to NPC-only data */ }
                }

                // Tell the WorldSimulator about player turf control so it doesn't get overwritten
                if (leaderIsPlayer && WorldSimulator.Instance != null)
                    WorldSimulator.Instance.PlayerTurfTeam = cityInfo.TeamName;
                else if (WorldSimulator.Instance != null)
                    WorldSimulator.Instance.PlayerTurfTeam = null;

                var economyData = new Dictionary<string, object?>
                {
                    ["kingName"] = king?.Name ?? "None",
                    ["kingIsActive"] = king?.IsActive ?? false,
                    ["treasury"] = king?.Treasury ?? 0,
                    ["taxRate"] = king?.TaxRate ?? 0,
                    ["kingTaxPercent"] = king?.KingTaxPercent ?? 0,
                    ["cityTaxPercent"] = king?.CityTaxPercent ?? 0,
                    ["dailyTaxRevenue"] = king?.DailyTaxRevenue ?? 0,
                    ["dailyCityTaxRevenue"] = king?.DailyCityTaxRevenue ?? 0,
                    ["dailyIncome"] = king?.CalculateDailyIncome() ?? 0,
                    ["dailyExpenses"] = king?.CalculateDailyExpenses() ?? 0,
                    ["cityControlTeam"] = cityInfo.TeamName,
                    ["cityControlMembers"] = memberCount,
                    ["cityControlPower"] = totalPower,
                    ["cityControlLeader"] = leaderName,
                    ["cityControlLeaderBank"] = leaderBank,
                    ["cityControlLeaderIsPlayer"] = leaderIsPlayer,
                    ["updatedAt"] = DateTime.UtcNow.ToString("o")
                };

                var json = JsonSerializer.Serialize(economyData, jsonOptions);
                await sqlBackend.SaveWorldState("economy", json);
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save economy state: {ex.Message}");
            }
        }

        /// <summary>
        /// Save children data to the shared database.
        /// Includes both display-friendly data (for the dashboard) AND raw ChildData (for round-trip deserialization).
        /// The raw data ensures children survive world sim restarts.
        /// </summary>
        private async Task SaveChildrenState()
        {
            try
            {
                var familySystem = FamilySystem.Instance;
                if (familySystem == null) return;

                var children = familySystem.AllChildren.Where(c => !c.Deleted).ToList();

                // Display-friendly data for the dashboard
                var childrenData = children.Select(c => new Dictionary<string, object?>
                {
                    ["name"] = c.Name,
                    ["age"] = c.Age,
                    ["sex"] = c.Sex == CharacterSex.Male ? "Male" : "Female",
                    ["mother"] = c.Mother,
                    ["father"] = c.Father,
                    ["soul"] = c.Soul,
                    ["soulDesc"] = c.GetSoulDescription(),
                    ["health"] = c.Health,
                    ["royal"] = c.Royal,
                    ["kidnapped"] = c.Kidnapped,
                    ["birthDate"] = c.BirthDate.ToString("o"),
                    ["location"] = c.Location == GameConfig.ChildLocationHome ? "Home" :
                                   c.Location == GameConfig.ChildLocationOrphanage ? "Orphanage" : "Unknown"
                }).ToList();

                // Raw ChildData for round-trip serialization (survives world sim restart)
                var childrenRaw = familySystem.SerializeChildren();

                var wrapper = new Dictionary<string, object>
                {
                    ["count"] = childrenData.Count,
                    ["children"] = childrenData,
                    ["childrenRaw"] = childrenRaw,
                    ["updatedAt"] = DateTime.UtcNow.ToString("o")
                };

                var json = JsonSerializer.Serialize(wrapper, jsonOptions);
                await sqlBackend.SaveWorldState("children", json);
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save children state: {ex.Message}");
            }
        }

        /// <summary>
        /// Load children from world_state on startup.
        /// Reads the raw ChildData array saved by SaveChildrenState() and populates FamilySystem.
        /// </summary>
        private void LoadChildrenState()
        {
            try
            {
                var json = sqlBackend.LoadWorldState("children").GetAwaiter().GetResult();
                if (string.IsNullOrEmpty(json)) return;

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (!root.TryGetProperty("childrenRaw", out var rawElement))
                {
                    DebugLogger.Instance.LogInfo("WORLDSIM", "No childrenRaw in world_state (legacy format). Children will start empty.");
                    return;
                }

                var childDataList = JsonSerializer.Deserialize<List<ChildData>>(rawElement.GetRawText(), jsonOptions);
                if (childDataList != null)
                {
                    // Empty list is valid — means all children aged out or were converted to NPCs
                    FamilySystem.Instance.DeserializeChildren(childDataList);
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded {childDataList.Count} children from world_state");
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load children from world_state: {ex.Message}");
            }
        }

        /// <summary>
        /// Save NPCMarriageRegistry to world_state.
        /// Persists NPC-NPC marriages and affair states so they survive world sim restarts.
        /// </summary>
        private async Task<bool> SaveMarriageRegistryState()   // v1.1.14: true once the record is written
        {
            try
            {
                var registry = NPCMarriageRegistry.Instance;
                var marriages = registry.GetAllMarriages();
                var affairs = registry.GetAllAffairs();

                var data = new Dictionary<string, object>
                {
                    ["marriages"] = marriages,
                    ["affairs"] = affairs,
                    ["updatedAt"] = DateTime.UtcNow.ToString("o")
                };

                var json = JsonSerializer.Serialize(data, jsonOptions);
                return await sqlBackend.TrySaveWorldState(OnlineStateManager.KEY_MARRIAGES, json);
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save marriage registry: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Load NPCMarriageRegistry from world_state on startup.
        /// Falls back to rebuilding from NPC IsMarried/SpouseName fields if no data exists.
        /// </summary>
        private void LoadMarriageRegistryState()
        {
            try
            {
                var json = sqlBackend.LoadWorldState(OnlineStateManager.KEY_MARRIAGES).GetAwaiter().GetResult();
                if (string.IsNullOrEmpty(json))
                {
                    // No saved data — rebuild from NPC fields as fallback
                    RebuildMarriageRegistryFromNPCs();
                    return;
                }

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                // Restore marriages
                if (root.TryGetProperty("marriages", out var marriagesEl))
                {
                    var marriageData = JsonSerializer.Deserialize<List<NPCMarriageData>>(marriagesEl.GetRawText(), jsonOptions);
                    NPCMarriageRegistry.Instance.RestoreMarriages(marriageData);
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded {marriageData?.Count ?? 0} NPC marriages from world_state");
                }

                // Restore affairs
                if (root.TryGetProperty("affairs", out var affairsEl))
                {
                    var affairData = JsonSerializer.Deserialize<List<AffairState>>(affairsEl.GetRawText(), jsonOptions);
                    NPCMarriageRegistry.Instance.RestoreAffairs(affairData);
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded {affairData?.Count ?? 0} affairs from world_state");
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load marriage registry from world_state: {ex.Message}. Rebuilding from NPCs.");
                RebuildMarriageRegistryFromNPCs();
            }
        }

        /// <summary>
        /// Rebuild the marriage registry from NPC IsMarried/SpouseName fields.
        /// This is a lossy fallback — we can reconstruct marriages but not affairs.
        /// </summary>
        private void RebuildMarriageRegistryFromNPCs()
        {
            var npcs = NPCSpawnSystem.Instance.ActiveNPCs;
            int rebuilt = 0;

            foreach (var npc in npcs)
            {
                if (npc.IsMarried && !string.IsNullOrEmpty(npc.SpouseName))
                {
                    var spouse = npcs.FirstOrDefault(n => n.Name == npc.SpouseName);
                    if (spouse != null && !NPCMarriageRegistry.Instance.IsMarriedToNPC(npc.ID))
                    {
                        NPCMarriageRegistry.Instance.RegisterMarriage(npc.ID, spouse.ID, npc.Name, spouse.Name);
                        rebuilt++;
                    }
                }
            }

            if (rebuilt > 0)
                DebugLogger.Instance.LogInfo("WORLDSIM", $"Rebuilt {rebuilt} marriages from NPC fields (fallback)");
        }

        /// <summary>
        /// Save world events to world_state so they survive world sim restarts.
        /// Uses the same WorldEventData format as OnlineStateManager.
        /// </summary>
        private async Task SaveWorldEventsState()
        {
            try
            {
                // 1.3.2: one serializer for the world sim and the sessions
                var eventDataList = OnlineStateManager.SerializeCurrentWorldEvents();

                var json = JsonSerializer.Serialize(eventDataList, jsonOptions);
                await sqlBackend.SaveWorldState(OnlineStateManager.KEY_WORLD_EVENTS, json);
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save world events: {ex.Message}");
            }
        }

        /// <summary>1.3.11 (K4): the quests the world failed, kept in world_state so a restart does not revive them.</summary>
        private void LoadEndedQuestsState()
        {
            try { QuestSystem.LoadEndedByWorld(sqlBackend.LoadWorldState(QuestSystem.EndedByWorldKey).GetAwaiter().GetResult()); }
            catch (Exception ex) { DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load ended quests: {ex.Message}"); }
        }

        private void SaveEndedQuestsState()
        {
            try { sqlBackend.SaveWorldState(QuestSystem.EndedByWorldKey, QuestSystem.SerializeEndedByWorld(DateTime.Now)).GetAwaiter().GetResult(); }
            catch (Exception ex) { DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save ended quests: {ex.Message}"); }
        }

        /// <summary>
        /// Load world events from world_state on startup.
        /// Uses WorldEventSystem.RestoreFromSaveData() which already handles the WorldEventData format.
        /// </summary>
        private void LoadWorldEventsState()
        {
            try
            {
                var json = sqlBackend.LoadWorldState(OnlineStateManager.KEY_WORLD_EVENTS).GetAwaiter().GetResult();
                if (string.IsNullOrEmpty(json)) return;

                var eventDataList = JsonSerializer.Deserialize<List<WorldEventData>>(json, jsonOptions);
                if (eventDataList != null && eventDataList.Count > 0)
                {
                    // Use current day = 0 as placeholder; RestoreFromSaveData reads each event's own StartDay
                    WorldEventSystem.Instance.RestoreFromSaveData(eventDataList, 0);
                    var activeCount = WorldEventSystem.Instance.GetActiveEvents().Count;
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded {activeCount} active world events from world_state");
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load world events: {ex.Message}");
            }
        }

        /// <summary>
        /// Save NPC settlement state to the shared database.
        /// </summary>
        private async Task SaveSettlementState()
        {
            try
            {
                var settlement = SettlementSystem.Instance;
                if (settlement == null) return;

                var saveData = settlement.ToSaveData();
                var json = JsonSerializer.Serialize(saveData, jsonOptions);
                await sqlBackend.SaveWorldState("settlement", json);
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save settlement state: {ex.Message}");
            }
        }

        /// <summary>
        /// Load NPC settlement state from world_state on startup.
        /// </summary>
        private const string KEY_NPC_NAMES = "npc_names";

        /// <summary>
        /// v1.0.4: names ever used by NPCs. Merge-only: the roster restore has already
        /// reserved every living and recently-dead name; this adds the pruned ones back.
        /// </summary>
        private void LoadUsedNamesState()
        {
            try
            {
                var json = sqlBackend.LoadWorldState(KEY_NPC_NAMES).GetAwaiter().GetResult();
                if (string.IsNullOrEmpty(json)) return;

                var names = JsonSerializer.Deserialize<List<string>>(json, jsonOptions);
                NPCNameRegistry.ReserveAll(names);
                DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded NPC name registry: {NPCNameRegistry.Count} names reserved");
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load NPC name registry: {ex.Message}");
            }
        }

        private async Task SaveUsedNamesState()
        {
            try
            {
                var json = JsonSerializer.Serialize(NPCNameRegistry.Export(), jsonOptions);
                await sqlBackend.SaveWorldState(KEY_NPC_NAMES, json);
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to save NPC name registry: {ex.Message}");
            }
        }

        private void LoadSettlementState()
        {
            try
            {
                var json = sqlBackend.LoadWorldState("settlement").GetAwaiter().GetResult();
                if (string.IsNullOrEmpty(json)) return;

                var saveData = JsonSerializer.Deserialize<SettlementSaveData>(json, jsonOptions);
                if (saveData != null)
                {
                    SettlementSystem.Instance.RestoreFromSaveData(saveData);
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded settlement state: {SettlementSystem.Instance.GetSettlerCount()} settlers, {SettlementSystem.Instance.State.Founded} founded");
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load settlement state: {ex.Message}");
            }
        }

        /// <summary>
        /// v1.1.11: removes player teams that nobody is in: no player's save names the team, no NPC
        /// (living or dead) carries it, and no player online has it in hand, e.g. between joining and
        /// the save that records it. The team's upgrades and vault go with it.
        /// </summary>
        // v1.1.11: when each candidate team was first seen empty. A team is removed only when it is still
        // empty at least EmptyTeamGraceMinutes later, so a transient view cannot delete it: an NPC roster
        // being rebuilt, or a player who joined and whose save has not landed yet (Codex review).
        private readonly Dictionary<string, DateTime> _teamEmptySince = new(StringComparer.Ordinal);

        internal int PruneEmptyTeams() => PruneEmptyTeams(DateTime.UtcNow);

        internal int PruneEmptyTeams(DateTime now)
        {
            int removed = 0;
            try
            {
                // an NPC roster being rebuilt (login restores clear and refill it) is not evidence of anything
                var spawner = NPCSpawnSystem.Instance;
                var roster = spawner.ActiveNPCs.ToList();
                if (spawner.IsRebuilding || !spawner.IsCountPlausible(roster.Count)) return 0;

                var npcTeams = new HashSet<string>(roster.Where(n => !string.IsNullOrEmpty(n.Team)).Select(n => n.Team!));
                var candidates = new HashSet<string>(sqlBackend.GetTeamsWithoutPlayerMembers().Where(t => !npcTeams.Contains(t) && !IsTeamOnline(t)));

                foreach (var gone in _teamEmptySince.Keys.Where(k => !candidates.Contains(k)).ToList())
                    _teamEmptySince.Remove(gone);   // someone is back in it

                var deleted = new List<string>();
                foreach (var team in candidates)
                {
                    if (!_teamEmptySince.TryGetValue(team, out var since)) { _teamEmptySince[team] = now; continue; }
                    if (now - since < TimeSpan.FromMinutes(GameConfig.EmptyTeamGraceMinutes)) continue;
                    // a join in any process stamps the team first, and the delete refuses a recent stamp
                    if (IsTeamOnline(team)) { _teamEmptySince.Remove(team); continue; }
                    if (!sqlBackend.DeleteEmptyTeam(team)) continue;
                    _teamEmptySince.Remove(team);
                    deleted.Add(team);
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Removed empty team '{team}'");
                }
                removed = deleted.Count;
                if (removed > 0)
                {
                    // the protection list ignores case: keep a name another team or an NPC still has
                    var kept = sqlBackend.GetPlayerTeams().GetAwaiter().GetResult().Select(t => t.TeamName)
                        .Concat(npcTeams).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var team in deleted)
                        if (!kept.Contains(team)) WorldSimulator.UnregisterPlayerTeam(team);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to prune empty teams: {ex.Message}");
            }
            return removed;
        }

        /// <summary>
        /// v1.1.11: a team whose leader key is a character that is no longer on it passes to the
        /// highest-level remaining player member (SqlSaveBackend.TryPassTeamLeadership). A key matching
        /// no character is left to the admin's Fix Team Leaders screen.
        /// </summary>
        internal int PassLeadershipOfDepartedLeaders()
        {
            int passed = 0;
            try
            {
                foreach (var (team, leader) in sqlBackend.GetTeamsLedByExMembers())
                    if (sqlBackend.TryPassTeamLeadership(team, leader, leader, requireOldLeaderGone: true, out _, respectJoinGrace: true)) passed++;   // v1.1.11: rechecks the join grace
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("TEAM", $"Failed to pass on the leadership of teams: {ex.Message}");
            }
            return passed;
        }

        private static bool IsTeamOnline(string team)
        {
            var sessions = UsurperRemake.Server.MudServer.Instance?.ActiveSessions.Values;
            return sessions != null && sessions.ToList().Any(sess => sess.Context?.Player?.Team == team);
        }

        /// <summary>
        /// v1.2.8 (F5): the world simulator's list of players' teams is read from the store (every team a
        /// player's save names, SqlSaveBackend.ReadPlayerTeamNames) at start and before every tick, so a team
        /// made or joined in another process is known at the next tick and a team its last player left is an
        /// NPC team again. A read that fails keeps the list as it was. Returns whether the list may be relied
        /// on: false only while no read has succeeded since this simulator started (the tick is then held,
        /// RunOneTickAsync). The reading and its logging are WorldSimulator.PlayerTeamStoreReader, which a
        /// session's own loop uses as well. No random is drawn.
        /// </summary>
        internal bool RefreshPlayerTeamNames() => _playerTeams.Read(sqlBackend);

        private readonly WorldSimulator.PlayerTeamStoreReader _playerTeams = new("the world sim");
        /// <summary>How many failure lines this simulator has logged (the tests read it).</summary>
        internal int PlayerTeamFailureLines => _playerTeams.FailureLines;

        /// <summary>
        /// Restore NPCs from saved data. Follows the same pattern as GameEngine.RestoreNPCs()
        /// but without requiring a GameEngine instance.
        /// </summary>
        /// <summary>
        /// Cap a legacy-migrated NPC age at 60% of the race's max lifespan to prevent instant aging deaths.
        /// </summary>
        private static int CapLegacyAge(CharacterRace race, int randomAge)
        {
            int maxLifespan = GameConfig.RaceLifespan.TryGetValue(race, out var lifespan) ? lifespan : 75;
            int cap = (int)(maxLifespan * 0.6);
            return Math.Min(randomAge, cap);
        }

        private void RestoreNPCsFromData(List<NPCData> npcData)
        {
            // v1.0.2: see NPCSpawnSystem.IsRebuilding. The world-sim reload runs on
            // the tick thread in the same process as live player sessions, so a
            // session mid-login can otherwise read this roster while it is half
            // rebuilt and wrongly retire a living partner.
            // v1.1.13: the rebuild holds the roster lock, as GameEngine.RestoreNPCs does
            lock (OnlineStateManager.RosterLock)
            {
            NPCSpawnSystem.Instance.IsRebuilding = true;
            var memoryLoadTime = DateTime.Now;   // v1.1.13: one load time for every restored memory
            try
            {
            // Clear existing NPCs
            NPCSpawnSystem.Instance.ClearAllNPCs();

            NPC? kingNpc = null;

            int skippedCount = 0;
            foreach (var data in npcData)
            {
              try
              {
                var npc = new NPC
                {
                    // v1.1.14: a record saved with no Id gets one here, derived from its name and character ID, so every
                    // process restoring the same record gives it the same Id and the roster overlay tracks the NPC by it
                    Id = string.IsNullOrEmpty(data.Id) ? NPC.LegacyIdFor(data.Name, data.CharacterID) : data.Id,
                    ID = !string.IsNullOrEmpty(data.CharacterID) ? data.CharacterID : $"npc_{data.Name.ToLower().Replace(" ", "_")}",
                    Name1 = data.Name,
                    Name2 = data.Name,
                    Level = data.Level,
                    HP = data.HP,
                    MaxHP = data.MaxHP,
                    BaseMaxHP = data.BaseMaxHP > 0 ? data.BaseMaxHP : data.MaxHP,
                    // v0.63.2: heal-on-load. Pre-v0.63.2 immigrant spawn only set
                    // mana for Magician / Sage / Cleric / Paladin -- Bards /
                    // MysticShamans / prestige classes spawned with baseMaxMana = 0
                    // and their spells fizzled forever. If the persisted data has
                    // a 0 baseMaxMana but the class is a caster, fix it now using
                    // the canonical formula. Pure-stamina classes (Warrior /
                    // Barbarian / Ranger / Assassin / Jester / Alchemist) keep
                    // their 0 mana correctly.
                    BaseMaxMana = data.BaseMaxMana > 0 ? data.BaseMaxMana
                        : (data.MaxMana > 0 ? data.MaxMana : NPCSpawnSystem.GetBaseMaxManaForClass(data.Class, data.Level)),
                    CurrentLocation = data.Location,
                    Experience = data.Experience,
                    Strength = data.Strength,
                    Defence = data.Defence,
                    Agility = data.Agility,
                    Dexterity = data.Dexterity,
                    // v0.63.2: heal live Mana/MaxMana the same way as BaseMaxMana
                    // above. If persisted live mana is 0 but the class is a caster,
                    // fall back to the canonical formula so the NPC can actually
                    // cast on the next action. Non-caster classes stay at 0.
                    Mana = data.Mana > 0 ? data.Mana
                        : NPCSpawnSystem.GetBaseMaxManaForClass(data.Class, data.Level),
                    MaxMana = data.MaxMana > 0 ? data.MaxMana
                        : NPCSpawnSystem.GetBaseMaxManaForClass(data.Class, data.Level),
                    // v0.63.2 Fix B heal-on-load: existing live NPCs spawned
                    // with WeapPow=ArmPow=0 (NPCSpawnSystem pre-fix never
                    // initialized them). Backfill BOTH live and Base fields
                    // using the spawn formula. Without the Base fields,
                    // RecalculateStats() will reset WeapPow/ArmPow back to 0
                    // on the next call (since NPCs have no equipped items
                    // to rebuild from).
                    WeapPow = data.BaseWeapPow > 0 ? data.BaseWeapPow
                        : (data.WeapPow > 0 ? data.WeapPow : data.Level * 5),
                    ArmPow = data.BaseArmPow > 0 ? data.BaseArmPow
                        : (data.ArmPow > 0 ? data.ArmPow : data.Level * 4),
                    BaseWeapPow = data.BaseWeapPow > 0 ? data.BaseWeapPow
                        : (data.WeapPow > 0 ? data.WeapPow : data.Level * 5),
                    BaseArmPow = data.BaseArmPow > 0 ? data.BaseArmPow
                        : (data.ArmPow > 0 ? data.ArmPow : data.Level * 4),
                    BaseStrength = data.BaseStrength > 0 ? data.BaseStrength : data.Strength,
                    BaseDefence = data.BaseDefence > 0 ? data.BaseDefence : data.Defence,
                    BaseDexterity = data.BaseDexterity > 0 ? data.BaseDexterity : data.Dexterity,
                    BaseAgility = data.BaseAgility > 0 ? data.BaseAgility : data.Agility,
                    BaseStamina = data.BaseStamina > 0 ? data.BaseStamina : 50,
                    BaseConstitution = data.BaseConstitution > 0 ? data.BaseConstitution : 10 + data.Level * 2,
                    BaseIntelligence = data.BaseIntelligence > 0 ? data.BaseIntelligence : 10,
                    BaseWisdom = data.BaseWisdom > 0 ? data.BaseWisdom : 10,
                    BaseCharisma = data.BaseCharisma > 0 ? data.BaseCharisma : 10,
                    Class = data.Class,
                    Race = data.Race,
                    Sex = (CharacterSex)data.Sex,
                    Team = data.Team,
                    CTurf = data.IsTeamLeader,
                    IsDead = data.IsDead,

                    // Lifecycle - aging and natural death (with migration for legacy data)
                    // Cap at 60% of race's max lifespan to prevent instant aging deaths
                    Age = data.Age > 0 ? data.Age : CapLegacyAge(data.Race, Random.Shared.Next(18, 50)),
                    BirthDate = data.BirthDate > DateTime.MinValue
                        ? data.BirthDate
                        : DateTime.Now.AddHours(-(data.Age > 0 ? data.Age : CapLegacyAge(data.Race, Random.Shared.Next(18, 50))) * GameConfig.NpcLifecycleHoursPerYear),
                    IsAgedDeath = data.IsAgedDeath,
                    IsPermaDead = data.IsPermaDead,
                    DeathDate = data.DeathDate,
                    LastOnPlayerTeamAt = data.LastOnPlayerTeamAt,   // v1.2.8 (H2)
                    PregnancyDueDate = data.PregnancyDueDate,
                    PregnancyFatherName = data.PregnancyFatherName,

                    // Lineage (v0.63.0 -- relationship completion slice 1).
                    // Pre-v0.63.0 world_state rows restore as empty; the same
                    // backfill pass GameEngine.RestoreNPCs runs (BackfillNPC
                    // LineageFromChildRegistry) also fires after this restore
                    // so online graduated children pre-v0.63.0 still get tagged.
                    MotherName = data.MotherName ?? "",
                    FatherName = data.FatherName ?? "",
                    MotherID = data.MotherID ?? "",
                    FatherID = data.FatherID ?? "",
                    OriginalMotherName = data.OriginalMotherName ?? "",
                    OriginalFatherName = data.OriginalFatherName ?? "",
                    SoulAtGraduation = data.SoulAtGraduation,
                    WasRaisedByPlayer = data.WasRaisedByPlayer,
                    VoidreaverConstitutionApplied = data.VoidreaverConstitutionApplied,   // 1.3.7: false in older saves

                    // v0.64.0 Brain v2 Slice 1 cohort flag (default false on legacy saves).
                    // v0.65.6: whole-population Brain v2 -- forced true at restore (see
                    // GameEngine.RestoreNPCs for the rationale). This site matters most:
                    // the MUD server reloads NPCs from world_state on every version bump,
                    // so any per-boot backfill elsewhere would be wiped right back here.
                    IsAIDriven = true,

                    IsMarried = data.IsMarried,
                    Married = data.Married,
                    SpouseName = data.SpouseName ?? "",
                    MarriedTimes = data.MarriedTimes,
                    NPCFaction = data.NPCFaction >= 0 ? (Faction)data.NPCFaction : null,
                    // v0.57.12: retroactive paired-movement heal for pre-v0.57.12 NPC saves that exceeded AlignmentCap
                    Chivalry = AlignmentSystem.HealOverflowChivalry(data.Chivalry, data.Darkness),
                    Darkness = AlignmentSystem.HealOverflowDarkness(data.Chivalry, data.Darkness),
                    Gold = data.Gold,
                    BankGold = data.BankGold,
                    AI = CharacterAI.Computer,
                    // v0.61.3: Restore NPC potion counts. Mirrors the write side
                    // in OnlineStateManager.SerializeCurrentNPCs. Default-zero
                    // for pre-v0.61.3 world_state rows; the next save cycle will
                    // populate them, and the next refill (daily reset / Inn rest
                    // through the player flow) tops them back up.
                    Healing = data.HealingPotions,
                    ManaPotions = data.ManaPotions
                };

                // Restore items
                if (data.Items != null && data.Items.Length > 0)
                {
                    npc.Item = new List<int>(data.Items);
                }

                // Restore market inventory
                if (data.MarketInventory != null && data.MarketInventory.Count > 0)
                {
                    if (npc.MarketInventory == null)
                        npc.MarketInventory = new List<global::Item>();

                    foreach (var itemData in data.MarketInventory)
                        npc.MarketInventory.Add(itemData.ToItem());
                }

                // v0.57.4: restore NPC's personal bag (items from combat [T] /
                // Home / Team Corner / dungeon viewer). World-sim ticks persist
                // NPC state to world_state, so this runs every reload.
                if (data.Inventory != null && data.Inventory.Count > 0)
                {
                    // Forensic log for the MUD-mode world-sim path. In MUD mode
                    // the save → load cycle runs every tick (30s), so if items
                    // do get lost they'd show up here — save written with N,
                    // restore reads < N.
                    var bagSummary = string.Join(", ", data.Inventory.Take(3).Select(i => i?.Name ?? "?"));
                    if (data.Inventory.Count > 3) bagSummary += $", +{data.Inventory.Count - 3} more";
                    DebugLogger.Instance.LogInfo("NPC_BAG",
                        $"WorldSim RESTORED {data.Name} bag ({data.Inventory.Count}): {bagSummary}");

                    npc.Inventory ??= new List<global::Item>();
                    foreach (var itemData in data.Inventory)
                    {
                        // issue #112: single source of truth (ToItem) so NPC-bag items round-trip rarity + all stats.
                        npc.Inventory.Add(itemData.ToItem());
                    }
                }

                // Restore personality if available
                if (data.PersonalityProfile != null)
                {
                    npc.Personality = new PersonalityProfile
                    {
                        Aggression = data.PersonalityProfile.Aggression,
                        Loyalty = data.PersonalityProfile.Loyalty,
                        Intelligence = data.PersonalityProfile.Intelligence,
                        Greed = data.PersonalityProfile.Greed,
                        Sociability = data.PersonalityProfile.Compassion,
                        Courage = data.PersonalityProfile.Courage,
                        Trustworthiness = data.PersonalityProfile.Honesty,
                        Ambition = data.PersonalityProfile.Ambition,
                        Vengefulness = data.PersonalityProfile.Vengefulness,
                        Impulsiveness = data.PersonalityProfile.Impulsiveness,
                        Caution = data.PersonalityProfile.Caution,
                        Mysticism = data.PersonalityProfile.Mysticism,
                        Patience = data.PersonalityProfile.Patience,
                        Archetype = data.Archetype ?? "Balanced",
                        Gender = data.PersonalityProfile.Gender,
                        Orientation = data.PersonalityProfile.Orientation,
                        IntimateStyle = data.PersonalityProfile.IntimateStyle,
                        RelationshipPref = data.PersonalityProfile.RelationshipPref,
                        Romanticism = data.PersonalityProfile.Romanticism,
                        Sensuality = data.PersonalityProfile.Sensuality,
                        Jealousy = data.PersonalityProfile.Jealousy,
                        Commitment = data.PersonalityProfile.Commitment,
                        Adventurousness = data.PersonalityProfile.Adventurousness,
                        Exhibitionism = data.PersonalityProfile.Exhibitionism,
                        Voyeurism = data.PersonalityProfile.Voyeurism,
                        Flirtatiousness = data.PersonalityProfile.Flirtatiousness,
                        Passion = data.PersonalityProfile.Passion,
                        Tenderness = data.PersonalityProfile.Tenderness
                    };

                    // Heal legacy orientation/gender mismatch on load: a generator bug labeled
                    // same-sex females "Gay" (never "Lesbian"), skewing the world's representation.
                    // Idempotent -- once corrected and re-saved, the data stays fixed.
                    npc.Personality.SyncOrientationToGender();

                    // Migration: fill in Intelligence/Patience/Mysticism/Trustworthiness/Caution
                    // if they were never set (legacy data where these traits defaulted to 0)
                    if (npc.Personality.Intelligence <= 0 && npc.Personality.Patience <= 0 &&
                        npc.Personality.Mysticism <= 0 && npc.Personality.Trustworthiness <= 0)
                    {
                        var archetype = (data.Archetype ?? "citizen").ToLower();
                        var rng = new Random(npc.Name.GetHashCode()); // Deterministic per NPC name
                        float Rf() => (float)rng.NextDouble();

                        switch (archetype)
                        {
                            case "thug": case "brawler":
                                npc.Personality.Intelligence = Rf() * 0.4f + 0.1f;
                                npc.Personality.Patience = Rf() * 0.3f + 0.1f;
                                npc.Personality.Mysticism = Rf() * 0.2f;
                                npc.Personality.Trustworthiness = Rf() * 0.3f + 0.1f;
                                npc.Personality.Caution = Rf() * 0.3f + 0.1f;
                                break;
                            case "merchant": case "trader":
                                npc.Personality.Intelligence = Rf() * 0.3f + 0.5f;
                                npc.Personality.Patience = Rf() * 0.3f + 0.5f;
                                npc.Personality.Mysticism = Rf() * 0.3f;
                                npc.Personality.Trustworthiness = Rf() * 0.4f + 0.4f;
                                npc.Personality.Caution = Rf() * 0.3f + 0.5f;
                                break;
                            case "noble": case "aristocrat":
                                npc.Personality.Intelligence = Rf() * 0.3f + 0.5f;
                                npc.Personality.Patience = Rf() * 0.3f + 0.4f;
                                npc.Personality.Mysticism = Rf() * 0.3f + 0.1f;
                                npc.Personality.Trustworthiness = Rf() * 0.4f + 0.3f;
                                npc.Personality.Caution = Rf() * 0.3f + 0.4f;
                                break;
                            case "guard": case "soldier":
                                npc.Personality.Intelligence = Rf() * 0.4f + 0.3f;
                                npc.Personality.Patience = Rf() * 0.3f + 0.5f;
                                npc.Personality.Mysticism = Rf() * 0.2f + 0.1f;
                                npc.Personality.Trustworthiness = Rf() * 0.2f + 0.6f;
                                npc.Personality.Caution = Rf() * 0.3f + 0.4f;
                                break;
                            case "priest": case "cleric":
                                npc.Personality.Intelligence = Rf() * 0.3f + 0.5f;
                                npc.Personality.Patience = Rf() * 0.2f + 0.7f;
                                npc.Personality.Mysticism = Rf() * 0.3f + 0.5f;
                                npc.Personality.Trustworthiness = Rf() * 0.2f + 0.7f;
                                npc.Personality.Caution = Rf() * 0.3f + 0.5f;
                                break;
                            case "mystic": case "mage":
                                npc.Personality.Intelligence = Rf() * 0.2f + 0.8f;
                                npc.Personality.Patience = Rf() * 0.3f + 0.5f;
                                npc.Personality.Mysticism = Rf() * 0.2f + 0.8f;
                                npc.Personality.Trustworthiness = Rf() * 0.5f + 0.2f;
                                npc.Personality.Caution = Rf() * 0.4f + 0.4f;
                                break;
                            case "craftsman": case "artisan":
                                npc.Personality.Intelligence = Rf() * 0.3f + 0.5f;
                                npc.Personality.Patience = Rf() * 0.2f + 0.6f;
                                npc.Personality.Mysticism = Rf() * 0.3f + 0.1f;
                                npc.Personality.Trustworthiness = Rf() * 0.3f + 0.5f;
                                npc.Personality.Caution = Rf() * 0.3f + 0.4f;
                                break;
                            default: // citizen/commoner
                                npc.Personality.Intelligence = Rf() * 0.6f + 0.2f;
                                npc.Personality.Patience = Rf() * 0.6f + 0.2f;
                                npc.Personality.Mysticism = Rf() * 0.4f + 0.1f;
                                npc.Personality.Trustworthiness = Rf() * 0.6f + 0.2f;
                                npc.Personality.Caution = Rf() * 0.6f + 0.2f;
                                break;
                        }
                    }
                }
                npc.Archetype = data.Archetype ?? "citizen";

                // Initialize AI systems (uses restored personality if available)
                npc.EnsureSystemsInitialized();

                // Restore memories, goals, emotional state
                if (npc.Brain != null)
                {
                    if (data.Memories != null)
                    {
                        foreach (var memData in data.Memories)
                        {
                            if (Enum.TryParse<MemoryType>(memData.Type, out var memType))
                            {
                                var memory = new MemoryEvent
                                {
                                    Type = memType,
                                    Description = memData.Description,
                                    InvolvedCharacter = memData.InvolvedCharacter,
                                    Timestamp = MemorySystem.RestoredTimestamp(memData.Timestamp, data.MemoryTimesKept, memoryLoadTime),   // v1.1.13
                                    Importance = memData.Importance,
                                    EmotionalImpact = memData.EmotionalImpact
                                };
                                npc.Brain.Memory?.RecordEvent(memory, keepTimestamp: true);   // v1.1.13: the saved time
                            }
                        }
                    }
                    SaveSystem.RestoreNPCRelationships(npc.Brain.Memory, data, OnlineStateManager.MaxSharedRelationshipsPerNpc);   // 1.3.8: the saved opinions replace the replay

                    if (data.CurrentGoals != null)
                    {
                        foreach (var goalData in data.CurrentGoals)
                        {
                            if (Enum.TryParse<global::GoalType>(goalData.Type, out var goalType))
                            {
                                var goal = new global::Goal(goalData.Name, goalType, goalData.Priority)
                                {
                                    Progress = goalData.Progress,
                                    IsActive = goalData.IsActive,
                                    TargetValue = goalData.TargetValue,
                                    CurrentValue = goalData.CurrentValue,
                                    CreatedTime = memoryLoadTime,   // no save carries the time of a goal; read as year 1, it made every personal goal outweigh the others
                                    TargetCharacter = goalData.TargetCharacter ?? "" // v0.64.1: round-trip
                                };
                                npc.Brain.Goals?.AddGoal(goal);
                            }
                        }
                    }

                    if (data.EmotionalState != null)
                    {
                        if (data.EmotionalState.Happiness > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Joy, data.EmotionalState.Happiness, 120);
                        if (data.EmotionalState.Anger > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Anger, data.EmotionalState.Anger, 120);
                        if (data.EmotionalState.Fear > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Fear, data.EmotionalState.Fear, 120);
                        if (data.EmotionalState.Trust > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Gratitude, data.EmotionalState.Trust, 120);
                        if (data.EmotionalState.Confidence > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Confidence, data.EmotionalState.Confidence, 120);
                        if (data.EmotionalState.Sadness > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Sadness, data.EmotionalState.Sadness, 120);
                        if (data.EmotionalState.Greed > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Greed, data.EmotionalState.Greed, 120);
                        if (data.EmotionalState.Loneliness > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Loneliness, data.EmotionalState.Loneliness, 120);
                        if (data.EmotionalState.Envy > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Envy, data.EmotionalState.Envy, 120);
                        if (data.EmotionalState.Pride > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Pride, data.EmotionalState.Pride, 120);
                        if (data.EmotionalState.Hope > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Hope, data.EmotionalState.Hope, 120);
                        if (data.EmotionalState.Peace > 0)
                            npc.Brain.Emotions?.AddEmotion(EmotionType.Peace, data.EmotionalState.Peace, 120);
                    }
                }

                // Restore fields not set in the NPC constructor initializer
                npc.WorshippedGod = data.WorshippedGod ?? "";
                npc.EmergentRole = data.EmergentRole ?? "";
                npc.RoleStabilityTicks = data.RoleStabilityTicks;
                npc.IsHostile = data.IsHostile;
                npc.GangId = data.GangId ?? "";
                npc.Specialization = data.Specialization;

                if (data.RecentDialogueIds?.Count > 0)
                {
                    npc.RecentDialogueIds = new List<string>(data.RecentDialogueIds);
                    NPCDialogueDatabase.RestoreRecentlyUsedIds(npc.Name2 ?? npc.Name1 ?? "", data.RecentDialogueIds);
                }

                if (data.Enemies?.Count > 0)
                {
                    npc.Enemies = new List<string>(data.Enemies);
                }

                if (data.KnownCharacters?.Count > 0)
                {
                    npc.KnownCharacters = new List<string>(data.KnownCharacters);
                }

                if (data.SkillProficiencies?.Count > 0)
                {
                    npc.SkillProficiencies = data.SkillProficiencies.ToDictionary(
                        kvp => kvp.Key, kvp => (TrainingSystem.ProficiencyLevel)kvp.Value);
                }
                if (data.SkillTrainingProgress?.Count > 0)
                {
                    npc.SkillTrainingProgress = new Dictionary<string, int>(data.SkillTrainingProgress);
                }

                // Fix XP for legacy data — also catches NPCs whose Experience was set from
                // template.StartLevel instead of their actual Level (bug in GenerateNPCStats)
                long expectedMinXP = GameConfig.GetExperienceForLevel(npc.Level);
                if (npc.Experience < expectedMinXP && npc.Level > 1)
                {
                    npc.Experience = expectedMinXP;
                }

                // Fix base stats if not set
                if (npc.BaseMaxHP <= 0)
                {
                    npc.BaseMaxHP = npc.MaxHP;
                    npc.BaseStrength = npc.Strength;
                    npc.BaseDefence = npc.Defence;
                    npc.BaseDexterity = npc.Dexterity;
                    npc.BaseAgility = npc.Agility;
                    npc.BaseStamina = npc.Stamina;
                    npc.BaseConstitution = npc.Constitution;
                    npc.BaseIntelligence = npc.Intelligence;
                    npc.BaseWisdom = npc.Wisdom;
                    npc.BaseCharisma = npc.Charisma;
                    npc.BaseMaxMana = npc.MaxMana;
                }

                // Restore dynamic equipment
                if (data.DynamicEquipment != null && data.DynamicEquipment.Count > 0)
                {
                    foreach (var equipData in data.DynamicEquipment)
                    {
                        var equipment = new Equipment
                        {
                            Name = equipData.Name,
                            Description = equipData.Description ?? "",
                            Slot = (EquipmentSlot)equipData.Slot,
                            WeaponPower = equipData.WeaponPower,
                            ArmorClass = equipData.ArmorClass,
                            ShieldBonus = equipData.ShieldBonus,
                            BlockChance = equipData.BlockChance,
                            StrengthBonus = equipData.StrengthBonus,
                            DexterityBonus = equipData.DexterityBonus,
                            ConstitutionBonus = equipData.ConstitutionBonus,
                            IntelligenceBonus = equipData.IntelligenceBonus,
                            WisdomBonus = equipData.WisdomBonus,
                            CharismaBonus = equipData.CharismaBonus,
                            MaxHPBonus = equipData.MaxHPBonus,
                            MaxManaBonus = equipData.MaxManaBonus,
                            DefenceBonus = equipData.DefenceBonus,
                            MinLevel = equipData.MinLevel,
                            Value = equipData.Value,
                            IsCursed = equipData.IsCursed,
                            Rarity = (EquipmentRarity)equipData.Rarity,
                    Family = equipData.Family ?? "",
                    EnchantBase = equipData.EnchantBase ?? "",   // v1.2.5: the pre-enchant form, for full removal
                    IsIdentified = equipData.IsIdentified,
                            WeaponType = (WeaponType)equipData.WeaponType,
                            Handedness = (WeaponHandedness)equipData.Handedness,
                            ArmorType = (ArmorType)equipData.ArmorType,
                            StaminaBonus = equipData.StaminaBonus,
                            AgilityBonus = equipData.AgilityBonus,
                            CriticalChanceBonus = equipData.CriticalChanceBonus,
                            CriticalDamageBonus = equipData.CriticalDamageBonus,
                            MagicResistance = equipData.MagicResistance,
                            PoisonDamage = equipData.PoisonDamage,
                            LifeSteal = equipData.LifeSteal,
                            HasFireEnchant = equipData.HasFireEnchant,
                            HasFrostEnchant = equipData.HasFrostEnchant,
                            HasLightningEnchant = equipData.HasLightningEnchant,
                            HasPoisonEnchant = equipData.HasPoisonEnchant,
                            HasHolyEnchant = equipData.HasHolyEnchant,
                            HasShadowEnchant = equipData.HasShadowEnchant,
                            ManaSteal = equipData.ManaSteal,
                            ArmorPiercing = equipData.ArmorPiercing,
                            Thorns = equipData.Thorns,
                            HPRegen = equipData.HPRegen,
                            ManaRegen = equipData.ManaRegen,
                            WeightClass = (ArmorWeightClass)equipData.WeightClass,
                            StrengthRequired = equipData.StrengthRequired,
                            RequiresGood = equipData.RequiresGood,
                            RequiresEvil = equipData.RequiresEvil,
                            ClassRestrictions = equipData.ClassRestrictions?.Select(c => (CharacterClass)c).ToList() ?? new List<CharacterClass>(),
                            IsUnique = equipData.IsUnique,
                            HasBossSlayer = equipData.HasBossSlayer,
                            HasTitanResolve = equipData.HasTitanResolve
                        };

                        int newId = EquipmentDatabase.RegisterDynamic(equipment);

                        // Update EquippedItems to use the new dynamic ID
                        if (data.EquippedItems != null)
                        {
                            foreach (var slot in data.EquippedItems.Keys.ToList())
                            {
                                if (data.EquippedItems[slot] == equipData.Id)
                                    data.EquippedItems[slot] = newId;
                            }
                        }
                    }
                }

                // Restore equipped items
                if (data.EquippedItems != null && data.EquippedItems.Count > 0)
                {
                    foreach (var kvp in data.EquippedItems)
                    {
                        npc.EquippedItems[(EquipmentSlot)kvp.Key] = kvp.Value;
                    }
                }

                // 1.3.7: the one-time Voidreaver Constitution top-up (guarded by the saved marker)
                UsurperRemake.Locations.LevelMasterLocation.ApplyVoidreaverConstitutionTopUp(npc, isNpc: true);

                // Recalculate stats with equipment bonuses
                npc.RecalculateStats();

                // Sanity check HP
                long minHP = 20 + (npc.Level * 10);
                if (npc.MaxHP < minHP)
                {
                    npc.BaseMaxHP = minHP;
                    npc.MaxHP = minHP;
                    if (npc.HP < 0 || npc.HP > npc.MaxHP)
                        npc.HP = npc.IsDead ? 0 : npc.MaxHP;
                }

                NPCSpawnSystem.Instance.AddRestoredNPC(npc);

                if (data.IsKing)
                    kingNpc = npc;
              }
              catch (Exception ex)
              {
                // Skip this NPC but continue restoring the rest — one bad NPC must not
                // kill the entire world state (was previously wiping 120+ NPCs)
                skippedCount++;
                DebugLogger.Instance.LogError("WORLDSIM",
                    $"Failed to restore NPC '{data.Name}' (Class={data.Class}, Level={data.Level}): {ex.Message}\n{ex.StackTrace}");
              }
            }

            // Restore king
            if (kingNpc != null)
            {
                global::CastleLocation.SetCurrentKing(kingNpc);
                DebugLogger.Instance.LogInfo("WORLDSIM", $"Restored king: {kingNpc.Name}");
            }

            NPCSpawnSystem.Instance.MarkAsInitialized();
            NPCSpawnSystem.Instance.TakePrisonTermsFrom(global::CastleLocation.GetCurrentKing());   // 1.3.24

            if (skippedCount > 0)
            {
                DebugLogger.Instance.LogWarning("WORLDSIM",
                    $"Skipped {skippedCount} NPCs due to errors during restoration (see above for details)");
            }

            DebugLogger.Instance.LogInfo("WORLDSIM",
                $"Restored {npcData.Count - skippedCount}/{npcData.Count} NPCs, {npcData.Count(n => n.IsDead)} dead");
            }
            finally
            {
                NPCSpawnSystem.Instance.IsRebuilding = false;
                OnlineStateManager.NoteRosterRestored(null);
            }
            }
        }

        /// <summary>
        /// Load the last world daily reset timestamp from world_state.
        /// </summary>
        private void LoadLastWorldDailyReset()
        {
            try
            {
                var json = sqlBackend.LoadWorldState("last_daily_reset").GetAwaiter().GetResult();
                if (!string.IsNullOrEmpty(json))
                {
                    _lastWorldDailyReset = JsonSerializer.Deserialize<DateTime>(json, jsonOptions);
                    DebugLogger.Instance.LogInfo("WORLDSIM", $"Loaded last world daily reset: {_lastWorldDailyReset:o}");
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"Failed to load last_daily_reset: {ex.Message}");
            }
        }

        /// <summary>
        /// Check if the 7 PM ET boundary has been crossed since the last world daily reset.
        /// If so, process world-level daily events (king, guards, treasury, etc.).
        /// </summary>
        private void CheckWorldDailyReset()
        {
            try
            {
                var resetBoundary = DailySystemManager.GetCurrentResetBoundary();
                if (_lastWorldDailyReset >= resetBoundary)
                    return; // Already processed this cycle

                DebugLogger.Instance.LogInfo("WORLDSIM", $"7 PM ET daily reset triggered (boundary: {resetBoundary:o})");
                ProcessWorldDailyReset();
                _lastWorldDailyReset = resetBoundary;

                // Persist to world_state so it survives server restarts
                var json = JsonSerializer.Serialize(resetBoundary, jsonOptions);
                sqlBackend.SaveWorldState("last_daily_reset", json).GetAwaiter().GetResult();

                // 1.3.2: the day's events are saved at once, so a login before the next world save does not
                // restore the events from before the reset
                SaveWorldEventsState().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"World daily reset error: {ex.Message}");
            }
        }

        /// <summary>
        /// Process world-level daily events at the 7 PM ET boundary.
        /// Handles king activities, guard loyalty, treasury, and world events.
        /// Player-specific resets are handled by DailySystemManager.ProcessPlayerDailyEvents().
        /// </summary>
        /// <summary>
        /// v1.1.13: the court's day (King.ProcessDailyActivitiesAsync) with the guards' loyalty, desertions and
        /// the treasury crisis, applied to the stored court in one guarded change. The news goes out once the
        /// change is written. beforeWrite is a test hook.
        /// </summary>
        internal async Task<bool> ProcessCourtDailyAsync(Func<Task>? beforeWrite = null)
        {
            var king = CastleLocation.GetCurrentKing();
            if (king == null) return false;
            var treasuryBefore = king.Treasury;
            // the recruitment date is not stored with the court; the in-memory guards carry it
            var recruited = king.Guards.GroupBy(g => g.Name).ToDictionary(g => g.Key, g => g.First().RecruitmentDate);
            var news = new List<(bool Important, string Text)>();
            var random = Random.Shared;
            bool done = await King.ProcessDailyActivitiesAsync(sqlBackend, court =>
            {
                news = King.ApplyGuardUpkeep(court, recruited, random);   // v1.1.13: shared with single-player
                return true;
            }, beforeWrite);
            if (!done) return false;

            foreach (var (important, text) in news)
                NewsSystem.Instance?.Newsy(important, text);

            king = CastleLocation.GetCurrentKing();
            if (king == null) return true;
            // Log financial summary
            var netChange = king.CalculateDailyIncome() - king.CalculateDailyExpenses();
            if (netChange < 0 && Math.Abs(netChange) > 100)
                NewsSystem.Instance?.Newsy(false, Loc.Get("worldsim.news_treasury_bleeds", Math.Abs(netChange)));

            DebugLogger.Instance.LogInfo("WORLDSIM",
                $"World daily reset: King {king.Name}, Treasury {treasuryBefore:N0} -> {king.Treasury:N0}, Reign day {king.TotalReign}");
            return true;
        }

        private void ProcessWorldDailyReset()
        {
            try
            {
                // 1.2.5: System mail older than the cap goes (it never fails the reset; it logs and returns)
                sqlBackend.PruneOldSystemMail(GameConfig.SystemMailKeepDays);

                // v1.1.13: the day's treasury, reign, prisoners and guards, as one guarded court change
                if (CastleLocation.GetCurrentKing()?.IsActive == true)
                    ProcessCourtDailyAsync().GetAwaiter().GetResult();

                // Process world events. 1.3.2: on the world day; with 0 the same-day guard (0 == 0) skipped
                // every online countdown and roll
                WorldEventSystem.Instance.ProcessDailyEvents(DailySystemManager.WorldDayAt(DateTime.UtcNow)).GetAwaiter().GetResult();

                // Process quest maintenance
                QuestSystem.ProcessDailyQuestMaintenance();
                SaveEndedQuestsState();   // 1.3.11 (K4)

                // v1.2: the bank's robbery reserve grows once per server day
                BankVaultSystem.DailyRefill().GetAwaiter().GetResult();

                // Prune npc_decision_log rows older than 30 days so the
                // telemetry table doesn't grow unboundedly. The helper was
                // shipped in v0.61.2 but no caller was wired; this runs once
                // per world-daily reset (cheap single DELETE on an indexed
                // column).
                _ = sqlBackend.PruneOldNPCDecisionLog(daysToKeep: 30);

                NewsSystem.Instance?.Newsy(false, Loc.Get("worldsim.news_new_day"));
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WORLDSIM", $"ProcessWorldDailyReset error: {ex.Message}");
            }
        }
    }
}
