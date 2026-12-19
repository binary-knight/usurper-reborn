using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.Server;
using UsurperRemake.BBS;
using System;
using System.Threading.Tasks;

/// <summary>
/// Modern Daily System Manager - Flexible daily reset system for Steam single-player experience
/// Supports multiple daily cycle modes and integrates with comprehensive save system
/// </summary>
public class DailySystemManager
{
    private static DailySystemManager? instance;
    public static DailySystemManager Instance => instance ??= new DailySystemManager();
    
    private DateTime lastResetTime;
    private static DateTime _lastBloodMoonBroadcast = DateTime.MinValue;
    private DateTime gameStartTime;
    private int currentDay = 1;
    private DailyCycleMode currentMode = DailyCycleMode.Endless;
    private MaintenanceSystem? maintenanceSystem;
    private TerminalUI? terminal;

    /// <summary>v1.2.5: text written word-wrapped at 79 columns (rows that can pass 79 with large amounts).</summary>
    private static void WriteRows(TerminalUI terminal, string text)
    {
        foreach (var row in UsurperRemake.UI.UIHelper.WordWrap(text))
            terminal.WriteLine(row);
    }

    /// <summary>v1.2.5: a grief stage in the reader's language (the stage itself stays the enum).</summary>
    internal static string GriefStageLabel(GriefStage stage) => Loc.Get($"daily.grief_stage_{stage.ToString().ToLowerInvariant()}");

    /// <summary>v1.2.5: the blood moon broadcast in one reader's language.</summary>
    internal static string BloodMoonBroadcast(string lang) =>
        $"\r\n\x1b[1;31m  \u2605 {Loc.GetIn(lang, "daily.blood_moon_broadcast")} \u2605\x1b[0m\r\n";
    
    // Auto-save functionality
    private DateTime lastAutoSave;
    private TimeSpan autoSaveInterval = TimeSpan.FromMinutes(5);
    private bool autoSaveEnabled = true;
    
    public int CurrentDay => currentDay;
    public DailyCycleMode CurrentMode => currentMode;
    public DateTime LastResetTime => lastResetTime;
    public bool AutoSaveEnabled => autoSaveEnabled;

    /// <summary>
    /// When true, a daily reset occurred but the banner hasn't been displayed yet.
    /// BaseLocation checks this at the top of LocationLoop to show the banner
    /// at a clean display boundary instead of mid-interaction.
    /// </summary>
    public bool PendingDailyResetDisplay { get; set; }
    
    public DailySystemManager()
    {
        gameStartTime = DateTime.Now;
        lastResetTime = DateTime.Now;
        lastAutoSave = DateTime.Now;
        
        // Initialize with terminal from GameEngine when available
        var gameEngine = GameEngine.Instance;
        terminal = gameEngine?.Terminal;
        
        if (terminal != null)
        {
            maintenanceSystem = new MaintenanceSystem(terminal);
        }
    }
    
    /// <summary>
    /// Set the daily cycle mode
    /// </summary>
    public void SetDailyCycleMode(DailyCycleMode mode)
    {
        if (currentMode != mode)
        {
            var oldMode = currentMode;
            currentMode = mode;
            
            terminal?.WriteLine(Loc.Get("daily.mode_changed", oldMode, mode), "bright_cyan");
            
            // Adjust reset time based on new mode
            AdjustResetTimeForMode();
        }
    }
    
    /// <summary>
    /// Get the most recent 7 PM Eastern Time boundary as UTC.
    /// This is the authoritative daily reset point for online mode.
    /// </summary>
    public static DateTime GetCurrentResetBoundary() => ResetBoundaryAt(DateTime.UtcNow);

    /// <summary>The most recent 7 PM Eastern daily reset boundary at or before utcNow, as UTC.</summary>
    public static DateTime ResetBoundaryAt(DateTime utcNow)
    {
        var eastern = EasternZone();
        return TimeZoneInfo.ConvertTimeToUtc(ResetBoundaryEastern(utcNow, eastern), eastern);
    }

    private static TimeZoneInfo EasternZone()
    {
        // IANA ID for Linux/macOS, Windows ID for Windows
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
    }

    private static DateTime ResetBoundaryEastern(DateTime utcNow, TimeZoneInfo eastern)
    {
        var nowEastern = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), eastern);
        var resetToday = nowEastern.Date.AddHours(GameConfig.DailyResetHourEastern);
        if (nowEastern < resetToday)
            resetToday = resetToday.AddDays(-1); // Haven't hit 7 PM yet, use yesterday's
        return resetToday;
    }

    /// <summary>
    /// 1.2.0: the Eastern date of world reset boundary 0 (Sunday 5 January 2025, 7 PM Eastern). Fixed;
    /// the world calendar counts daily reset boundaries from it.
    /// </summary>
    public static readonly DateTime WorldCalendarEpochEastern = new DateTime(2025, 1, 5);

    /// <summary>
    /// 1.2.0: the world day at utcNow, the count of 7 PM Eastern daily reset boundaries since
    /// WorldCalendarEpochEastern (never below 0). The same for every session on the server, unlike
    /// CurrentDay, which online comes from whichever save loaded last. Counted on Eastern dates, so
    /// the 23 and 25 hour days of a clock change still count as one day each.
    /// </summary>
    public static int WorldDayAt(DateTime utcNow)
    {
        var boundary = ResetBoundaryEastern(utcNow, EasternZone());
        return Math.Max(0, (boundary.Date - WorldCalendarEpochEastern.Date).Days);
    }

    /// <summary>1.2.0: the world week at utcNow (WorldDayAt / GodStandingWeekDays); it turns at a 7 PM Eastern reset on Sunday.</summary>
    public static int WorldWeekAt(DateTime utcNow) => WorldDayAt(utcNow) / GameConfig.GodStandingWeekDays;

    /// <summary>1.2.0: this world week (WorldWeekAt now). The weekly clock for everyone online.</summary>
    public static int WorldWeek() => WorldWeekAt(DateTime.UtcNow);

    /// <summary>
    /// Check if a daily reset should occur based on current mode
    /// </summary>
    public bool ShouldPerformDailyReset()
    {
        var player = GameEngine.Instance?.CurrentPlayer;

        // Online mode: reset at 7 PM Eastern Time
        if (DoorMode.IsOnlineMode)
        {
            if (player == null) return false;
            return player.LastDailyResetBoundary < GetCurrentResetBoundary();
        }

        return currentMode switch
        {
            DailyCycleMode.SessionBased => player?.TurnsRemaining <= 0,
            DailyCycleMode.RealTime24Hour => DateTime.Now.Date > lastResetTime.Date,
            DailyCycleMode.Accelerated4Hour => DateTime.Now - lastResetTime >= TimeSpan.FromHours(4),
            DailyCycleMode.Accelerated8Hour => DateTime.Now - lastResetTime >= TimeSpan.FromHours(8),
            DailyCycleMode.Accelerated12Hour => DateTime.Now - lastResetTime >= TimeSpan.FromHours(12),
            DailyCycleMode.Endless => false, // Never reset in endless mode
            _ => false
        };
    }
    
    /// <summary>
    /// Check and run daily reset if needed (called periodically)
    /// </summary>
    public async Task CheckDailyReset()
    {
        if (ShouldPerformDailyReset())
        {
            await PerformDailyReset();
        }
        
        // Check for auto-save
        if (autoSaveEnabled && DateTime.Now - lastAutoSave >= autoSaveInterval)
        {
            await PerformAutoSave();
        }
    }
    
    /// <summary>
    /// Force daily reset to run immediately
    /// </summary>
    public async Task ForceDailyReset()
    {
        await PerformDailyReset(forced: true);
    }
    
    /// <summary>
    /// Perform daily reset based on current mode
    /// </summary>
    private async Task PerformDailyReset(bool forced = false)
    {
        var player = GameEngine.Instance?.CurrentPlayer;
        if (player == null) return;
        
        // Don't reset in endless mode unless forced (single-player only)
        if (!DoorMode.IsOnlineMode && currentMode == DailyCycleMode.Endless && !forced) return;

        // In online mode, record when this reset boundary was applied
        if (DoorMode.IsOnlineMode)
            player.LastDailyResetBoundary = DateTime.UtcNow;

        // Increment day counter
        currentDay++;
        lastResetTime = DateTime.Now;

        // Also update the per-session day on the GameEngine (safe from MUD cross-contamination)
        var engine = GameEngine.Instance;
        if (engine != null)
        {
            engine.SessionCurrentDay = currentDay;
            engine.SessionLastResetTime = lastResetTime;
        }

        // Sync StoryProgressionSystem's game day counter (used for Vex death tracking, etc.)
        try
        {
            StoryProgressionSystem.Instance.CurrentGameDay = currentDay;
        }
        catch { /* StoryProgressionSystem not initialized */ }

        // Log the daily reset
        DebugLogger.Instance.LogDailyReset(currentDay);

        // Online mode: silent daily reset (counters only, no banner, no mode-specific processing)
        // The MUD server's world sim handles world-level resets; players just need counter refreshes.
        if (DoorMode.IsOnlineMode)
        {
            await RunBasicDailyReset();
            // 1.3.10 (D1): team wages at this player's own reset; the shared maintenance pass below runs once
            // per server day for whichever session gets there first, so it charges no wages online
            await MaintenanceSystem.ProcessTeamWages(player);
            MaintenanceSystem.ResetDailyDeeds(player);
            MaintenanceSystem.SpoilExcessPotions(player);
            if (maintenanceSystem != null)
            {
                await maintenanceSystem.CheckAndRunMaintenance(forced);
            }
        }
        else
        {
            // Display reset message: if forced (manual from settings menu), show immediately.
            // Otherwise, defer display to next location boundary to avoid mid-interaction interruption.
            if (forced)
            {
                await DisplayDailyResetMessage();
            }
            else
            {
                PendingDailyResetDisplay = true;
            }

            // Always run basic daily reset (counters, turns, daily flags)
            await RunBasicDailyReset();

            // Run MaintenanceSystem for additional Pascal-compatible processing
            // (alive bonus, team wages, class maintenance, healing spoilage, etc.)
            if (maintenanceSystem != null)
            {
                await maintenanceSystem.CheckAndRunMaintenance(forced);
            }

            // Process mode-specific resets (single-player only)
            await ProcessModeSpecificReset();
        }
        
        // Clean up old mail
        MailSystem.CleanupOldMail();
        
        // Auto-save after reset
        if (autoSaveEnabled)
        {
            await SaveSystem.Instance.AutoSave(player);
        }
        
    }
    
    /// <summary>
    /// Display daily reset message based on mode
    /// </summary>
    public async Task DisplayDailyResetMessage()
    {
        if (terminal == null) return;
        
        terminal.WriteLine("", "white");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("═══════════════════════════════════════", "bright_blue");

        var message = currentMode switch
        {
            DailyCycleMode.SessionBased => $"        {Loc.Get("daily.new_session", currentDay)}",
            DailyCycleMode.RealTime24Hour => $"        {Loc.Get("daily.new_day_dawns", currentDay)}",
            DailyCycleMode.Accelerated4Hour => $"        {Loc.Get("daily.time_advances", currentDay)}",
            DailyCycleMode.Accelerated8Hour => $"        {Loc.Get("daily.time_advances", currentDay)}",
            DailyCycleMode.Accelerated12Hour => $"        {Loc.Get("daily.time_advances", currentDay)}",
            DailyCycleMode.Endless => $"        {Loc.Get("daily.endless_continues", currentDay)}",
            _ => $"        {Loc.Get("daily.day_begins", currentDay)}"
        };
        
        terminal.WriteLine(message, "bright_yellow");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("═══════════════════════════════════════", "bright_blue");
        terminal.WriteLine("", "white");
        
        // Mode-specific flavor text
        var flavorText = currentMode switch
        {
            DailyCycleMode.SessionBased => Loc.Get("daily.flavor_session"),
            DailyCycleMode.RealTime24Hour => Loc.Get("daily.flavor_realtime"),
            DailyCycleMode.Accelerated4Hour => Loc.Get("daily.flavor_accel_4h"),
            DailyCycleMode.Accelerated8Hour => Loc.Get("daily.flavor_accel_8h"),
            DailyCycleMode.Accelerated12Hour => Loc.Get("daily.flavor_accel_12h"),
            DailyCycleMode.Endless => Loc.Get("daily.flavor_endless"),
            _ => Loc.Get("daily.flavor_default")
        };
        
        terminal.WriteLine(flavorText, "cyan");
        terminal.WriteLine("", "white");
        
        await Pacing.Wait(1000);
    }
    
    /// <summary>
    /// Run basic daily reset when full maintenance isn't available
    /// </summary>
    private async Task RunBasicDailyReset()
    {
        var player = GameEngine.Instance?.CurrentPlayer;
        if (player == null) return;

        // v1.2 (design item F): a day the player was here for. This belongs in RunBasicDailyReset
        // and in no helper the catch-up path (RunCatchUpDailyReset) shares: absence must add nothing.
        player.PresentDays++;
        RelationshipSystem.ProcessNeglect(player);
        NPCPetitionSystem.DropMessagesToTheDead(player);   // 1.3.11 (K16): a dying wish message to someone permanently dead
        
        // Turn-based resets only apply in non-Endless modes
        if (currentMode != DailyCycleMode.Endless)
        {
            // Restore turns based on mode
            var turnsToRestore = currentMode switch
            {
                DailyCycleMode.SessionBased => GameConfig.TurnsPerDay,
                DailyCycleMode.RealTime24Hour => GameConfig.TurnsPerDay,
                DailyCycleMode.Accelerated4Hour => GameConfig.TurnsPerDay / 6, // Reduced for faster cycles
                DailyCycleMode.Accelerated8Hour => GameConfig.TurnsPerDay / 3,
                DailyCycleMode.Accelerated12Hour => GameConfig.TurnsPerDay / 2,
                _ => GameConfig.TurnsPerDay
            };

            player.TurnsRemaining = turnsToRestore;
            terminal?.WriteLine(Loc.Get("daily.limits_restored", turnsToRestore), "bright_green");
        }
        else
        {
            // In endless mode, just give a small turn boost if needed
            if (player.TurnsRemaining < 50)
            {
                player.TurnsRemaining += 25;
                terminal?.WriteLine(Loc.Get("daily.energy_restored"), "bright_green");
            }
        }

        // Daily activity counter resets — always apply regardless of mode.
        // These are time-gated limits (quest counts, fight counts, etc.) that must
        // reset each day even in Endless mode and online mode.
        player.Fights = GameConfig.DefaultDungeonFights;
        player.PFights = GameConfig.DefaultPlayerFights;
        player.TFights = GameConfig.DefaultTeamFights;
        player.Thiefs = GameConfig.DefaultThiefAttempts;
        player.Brawls = GameConfig.DefaultBrawls;
        player.Assa = GameConfig.DefaultAssassinAttempts;

        // Reset class daily abilities
        player.IsRaging = false;
        if (player.Class == CharacterClass.Paladin)
        {
            var mods = player.GetClassCombatModifiers();
            player.SmiteChargesRemaining = mods.SmiteCharges;
        }
        else
        {
            player.SmiteChargesRemaining = 0;
        }

        // Reset haggling attempts
        HagglingEngine.ResetDailyHaggling(player);

        // Reset Dark Alley daily counters (v0.41.0)
        // v1.1.1: these were memory-only (refilled by relog); now persisted, so reset here too
        player.Wrestlings = (byte)GameConfig.ModDefaultMaxWrestlings;
        player.GymSessions = (byte)GameConfig.ModDefaultGymSessions;
        player.PickPocketAttempts = GameConfig.ModDefaultPickPocketAttempts;
        player.Massage = 0;
        player.UmanBearTries = 0;
        player.MarryActions = GameConfig.DefaultMarryActions;
        player.WolfFeed = GameConfig.DefaultWolfFeeding;
        player.RoyalAdoptions = GameConfig.DefaultRoyalAdoptions;
        player.GamblingRoundsToday = 0;
        player.PitFightsToday = 0;
        player.DesecrationsToday = 0;
        player.ConfessionsToday = 0;  // v0.57.0
        player.MurdersToday = 0;      // v0.57.6: non-bounty murder daily cap
        player.ReforgesToday = 0;     // v1.1.7: daily reforge cap
        player.SparesToday = 0;       // v0.64.1: PvP-spare alignment-reward cap
        player.TeamWarsToday = 0;     // v0.57.17: Team Corner team-war daily cap
        player.DrinkingGamesToday = 0; // v0.57.17: Inn drinking-game daily cap
        player.LoveStreetVisitsToday = 0; // v0.60.10: Love Street paid-encounter daily cap
        player.IntimateEncountersToday = 0; // v0.61.x: bedroom / spouse / lover intimate-scene daily cap
        player.GauntletRunsToday = 0;     // v0.60.11 hotfix: Anchor Road Gauntlet daily cap
        player.MarshToadAntidoteClaimedToday = false; // v0.61.1 Beast Taming: Marsh Toad daily antidote refreshes
        player.TributeDemandsToday = 0;   // v0.62.x Phase 3: Dread Demand Tribute daily cap
        player.FreeBlessingClaimedToday = false; // v0.62.x Phase 3: Renown free Temple blessing refreshes
        player.MercContractsClaimedToday = 0;    // v0.62.x Phase 4: Sellsword Hall daily cap
        player.DailyMercStandingGain?.Clear();   // v0.62.x Phase 4: per-faction merc-contract standing-gain caps refresh
        player.AlmsGivenToday = 0;               // v0.62.x Phase 6: Sanctum alms daily cap
        player.OrphanageGiftsToday = 0;          // v0.62.x Phase 6: Sanctum orphanage daily cap
        player.HospiceTithesToday = 0;           // v0.62.x Phase 6: Sanctum hospice daily cap
        // LifetimeCharityGoldDonated NOT reset (cosmetic lifetime tracker)

        // Reset session XP tracking (prevents bypass by logging out/in to clear diminishing returns)
        player.SessionXPEarned = 0;

        // Reset real-world-date daily tracking (online mode persistence)
        player.SethFightsToday = 0;
        player.ArmWrestlesToday = 0;
        player.RoyQuestsToday = 0;
        player.InnDuelsToday = 0;
        player.MealsToday = 0;
        player.LastPrayerRealDate = DateTime.MinValue;
        player.LastInnerSanctumRealDate = DateTime.MinValue;
        player.LastBindingOfSoulsRealDate = DateTime.MinValue;

        // Reset home daily counters (v0.44.0)
        player.HomeRestsToday = 0;
        player.HerbsGatheredToday = 0;

        // Reset wilderness daily explorations (v0.48.5)
        player.WildernessExplorationsToday = 0;
        player.WildernessRevisitsToday = 0;

        // Reset settlement daily claims (v0.49.9)
        player.SettlementGoldClaimedToday = false;
        player.SettlementHerbClaimedToday = false;
        player.SettlementShrineUsedToday = false;
        player.JailbreakAttemptedToday = false;   // 1.3.2
        player.SettlementCircleUsedToday = false;
        player.SettlementWorkshopUsedToday = false;
        player.ThroneChallengedToday = false;
        player.TavernStrangerTalkedToday = false;
        player.ExecutionsToday = 0;
        player.PlayerImprisonedToday = false;
        player.NPCsImprisonedToday = 0;
        player.PrisonActivitiesToday = 0;

        // Reset fatigue on full sleep (v0.49.1)
        player.Fatigue = 0;

        // v1.1.15: Mental daily reset (clears the once-a-day recovery flags, then +MentalDailyReset
        // up to the cap, or drops a surplus above the cap to it). The only production caller.
        int mentalBefore = player.Mental;
        MentalSystem.ApplyDailyReset(player);
        if (terminal != null) MentalUi.AnnounceMentalChange(terminal, player, mentalBefore);

        // 1.2.0 Temple gods: clears today's Favor gains per source and applies neglect. The only production caller.
        FavorSystem.ApplyDailyReset(player);
        GodDeedSystem.ApplyDailyReset(player, terminal);   // 1.2.0 Temple gods: a spellcaster's week without casting (Magic taboo)
        MiracleSystem.ApplyDailyReset(player);   // 1.2.0 Temple gods: today's Miracle is ready again. The only production caller.
        WeeklyGodSystem.Current(player);   // 1.2.0 Temple gods: a reset that starts a new week picks its strongest god (once per week)

        // Weekly rankings update (every Monday) — only in online mode
        // Must use Eastern time for day-of-week check since daily reset fires at 7 PM Eastern
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            try
            {
                var eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
                var nowEastern = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, eastern);
                if (nowEastern.DayOfWeek == DayOfWeek.Monday)
                {
                    UpdateWeeklyRankings(player);
                    // v0.57.10: reset weekly city-tax counter alongside rankings
                    player.CityTaxEarnedThisWeek = 0;
                }
            }
            catch (TimeZoneNotFoundException)
            {
                // Fallback for Linux where TZ ID may differ
                try
                {
                    var eastern = TimeZoneInfo.FindSystemTimeZoneById("US/Eastern");
                    var nowEastern = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, eastern);
                    if (nowEastern.DayOfWeek == DayOfWeek.Monday)
                    {
                        UpdateWeeklyRankings(player);
                        player.CityTaxEarnedThisWeek = 0;
                    }
                }
                catch { /* If TZ lookup fails entirely, skip weekly update this cycle */ }
            }
        }

        // Blood Moon: global server-wide event every 30 days (v0.52.0, made global in v0.53.7)
        bool isBloodMoonDay = currentDay > 0 && currentDay % GameConfig.BloodMoonCycleDays == 0;
        bool wasBloodMoon = player.IsBloodMoon;
        player.IsBloodMoon = isBloodMoonDay;

        if (isBloodMoonDay && !wasBloodMoon)
        {
            // Blood Moon just started for this player
            terminal?.WriteLine("", "white");
            if (GameConfig.ScreenReaderMode)
                terminal?.WriteLine($"  {Loc.Get("daily.blood_moon_rising_sr")}", "bright_red");
            else
                terminal?.WriteLine($"  {Loc.Get("daily.blood_moon_rising")}", "bright_red");
            terminal?.WriteLine($"  {Loc.Get("daily.blood_moon_desc")}", "red");
            terminal?.WriteLine($"  {Loc.Get("daily.blood_moon_effects")}", "red");
            terminal?.WriteLine("", "white");

            // Server-wide broadcast (once per Blood Moon, not per player)
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastBloodMoonBroadcast).TotalMinutes > 30)
                {
                    _lastBloodMoonBroadcast = now;
                    // v1.2.5: each reader gets it in their own language
                    try { UsurperRemake.Server.MudServer.Instance?.BroadcastLocalized(BloodMoonBroadcast); }
                    catch { }
                }
            }
        }
        else if (wasBloodMoon && !isBloodMoonDay)
        {
            // Blood Moon just ended
            terminal?.WriteLine($"  {Loc.Get("daily.blood_moon_fades")}", "gray");
            terminal?.WriteLine("", "white");
        }

        // Reset companion daily flags
        CompanionSystem.Instance?.ResetDailyFlags();

        // Servants' Quarters daily gold income (v0.44.0)
        if (player.HasServants)
        {
            long servantsGold = GameConfig.ServantsDailyGoldBase + (player.Level * GameConfig.ServantsDailyGoldPerLevel);
            player.Gold += servantsGold;
            terminal?.WriteLine(Loc.Get("daily.servants_gold", $"{servantsGold:N0}"), "bright_yellow");
        }

        // Child daily gold bonus
        var childGold = FamilySystem.Instance?.GetChildDailyGoldBonus(player) ?? 0;
        if (childGold > 0)
        {
            player.Gold += childGold;
            terminal?.WriteLine(Loc.Get("daily.child_gold", $"{childGold:N0}"), "bright_yellow");
        }

        // Process daily events
        // In online mode, only process player-specific events (WorldSimService handles king/world)
        if (DoorMode.IsOnlineMode)
            await ProcessPlayerDailyEvents();
        else
            await ProcessDailyEvents();

        // Process bank maintenance
        BankLocation.ProcessDailyMaintenance(player);
    }

    /// <summary>
    /// Update weekly power rankings for the player (online mode, Mondays only).
    /// Uses a simple level-based rank estimate since we can't easily query all players from here.
    /// </summary>
    private void UpdateWeeklyRankings(Character player)
    {
        try
        {
            player.PreviousWeeklyRank = player.WeeklyRank;

            // In single-player, rank is always 1
            if (!DoorMode.IsOnlineMode)
            {
                player.WeeklyRank = 1;
                return;
            }

            // In online mode, query actual rank and rival from database
            string playerKey = (player.Name1 ?? player.Name2 ?? "").ToLowerInvariant();
            if (SaveSystem.Instance?.Backend is SqlSaveBackend sqlBackend)
            {
                // Real rank based on level among all players
                player.WeeklyRank = sqlBackend.GetPlayerRank(playerKey);

                // Rival: closest player by level from ALL players
                var (rivalName, rivalLevel) = sqlBackend.GetClosestPlayerByLevel(playerKey, player.Level);
                if (rivalName != null)
                {
                    player.RivalName = rivalName;
                    player.RivalLevel = rivalLevel;
                }
            }
            else
            {
                // Fallback estimate if DB unavailable
                player.WeeklyRank = Math.Max(1, 101 - player.Level);
            }
        }
        catch
        {
            // Ranking is optional — never crash for it
        }
    }

    /// <summary>
    /// Process mode-specific reset logic
    /// </summary>
    private async Task ProcessModeSpecificReset()
    {
        switch (currentMode)
        {
            case DailyCycleMode.SessionBased:
                await ProcessSessionBasedReset();
                break;
                
            case DailyCycleMode.RealTime24Hour:
                await ProcessRealTimeReset();
                break;
                
            case DailyCycleMode.Accelerated4Hour:
            case DailyCycleMode.Accelerated8Hour:
            case DailyCycleMode.Accelerated12Hour:
                await ProcessAcceleratedReset();
                break;
                
            case DailyCycleMode.Endless:
                await ProcessEndlessReset();
                break;
        }
    }
    
    private async Task ProcessSessionBasedReset()
    {
        terminal?.WriteLine(Loc.Get("daily.session_reset"), "bright_cyan");
        
        // Process NPCs during player absence (minimal)
        await ProcessNPCsDuringAbsence(TimeSpan.FromHours(1)); // Assume 1 hour offline
    }
    
    private async Task ProcessRealTimeReset()
    {
        var timeSinceLastReset = DateTime.Now - lastResetTime;
        terminal?.WriteLine(Loc.Get("daily.realtime_reset", $"{timeSinceLastReset.TotalHours:F1}"), "bright_cyan");
        
        // Process NPCs during real-time absence
        await ProcessNPCsDuringAbsence(timeSinceLastReset);
        
        // Process world events that occurred during absence
        await ProcessWorldEventsDuringAbsence(timeSinceLastReset);
    }
    
    private async Task ProcessAcceleratedReset()
    {
        var cycleName = currentMode switch
        {
            DailyCycleMode.Accelerated4Hour => "4-hour",
            DailyCycleMode.Accelerated8Hour => "8-hour",
            DailyCycleMode.Accelerated12Hour => "12-hour",
            _ => "accelerated"
        };
        
        terminal?.WriteLine(Loc.Get("daily.accel_reset", cycleName), "bright_cyan");
        
        // Process accelerated world simulation
        var simulatedTime = currentMode switch
        {
            DailyCycleMode.Accelerated4Hour => TimeSpan.FromHours(4),
            DailyCycleMode.Accelerated8Hour => TimeSpan.FromHours(8),
            DailyCycleMode.Accelerated12Hour => TimeSpan.FromHours(12),
            _ => TimeSpan.FromHours(6)
        };
        
        await ProcessNPCsDuringAbsence(simulatedTime);
    }
    
    private async Task ProcessEndlessReset()
    {
        terminal?.WriteLine(Loc.Get("daily.endless_reset"), "bright_magenta");
        
        // In endless mode, still process some world simulation but less frequently
        if (currentDay % 7 == 0) // Weekly world updates
        {
            await ProcessNPCsDuringAbsence(TimeSpan.FromDays(1));
        }
    }
    
    /// <summary>
    /// Lightweight daily reset for world sim catch-up mode.
    /// Increments the day counter and resets companion daily flags.
    /// Does NOT touch the player, display messages, auto-save, or write news markers.
    /// News file maintenance is skipped — catch-up events go to buffer, not file.
    /// </summary>
    public void RunCatchUpDailyReset()
    {
        currentDay++;

        // Sync StoryProgressionSystem's game day counter
        try { StoryProgressionSystem.Instance.CurrentGameDay = currentDay; }
        catch { }

        // Reset companion daily flags so they can act again
        CompanionSystem.Instance?.ResetDailyFlags();
    }

    /// <summary>
    /// Process NPC activities during player absence
    /// </summary>
    private Task ProcessNPCsDuringAbsence(TimeSpan timeSpan)
    {
        terminal?.WriteLine(Loc.Get("daily.npcs_active", $"{timeSpan.TotalHours:F1}"), "yellow");
        return Task.CompletedTask;
    }

    private Task ProcessWorldEventsDuringAbsence(TimeSpan timeSpan)
    {
        terminal?.WriteLine(Loc.Get("daily.world_events_absence"), "yellow");
        return Task.CompletedTask;
    }
    
    /// <summary>
    /// Perform auto-save
    /// </summary>
    private async Task PerformAutoSave()
    {
        var player = GameEngine.Instance?.CurrentPlayer;
        if (player != null)
        {
            var success = await SaveSystem.Instance.AutoSave(player);
            if (success)
            {
                lastAutoSave = DateTime.Now;
                terminal?.WriteLine(Loc.Get("daily.auto_saved"), "gray");
            }
        }
    }
    
    /// <summary>
    /// Adjust reset time when mode changes
    /// </summary>
    private void AdjustResetTimeForMode()
    {
        // Adjust the last reset time to prevent immediate reset when changing modes
        lastResetTime = currentMode switch
        {
            DailyCycleMode.SessionBased => DateTime.Now, // Reset immediately available
            DailyCycleMode.RealTime24Hour => DateTime.Now.Date, // Next reset at midnight
            DailyCycleMode.Accelerated4Hour => DateTime.Now, // Start new cycle
            DailyCycleMode.Accelerated8Hour => DateTime.Now,
            DailyCycleMode.Accelerated12Hour => DateTime.Now,
            DailyCycleMode.Endless => DateTime.Now.AddDays(1), // Delay next reset
            _ => DateTime.Now
        };
    }
    
    /// <summary>
    /// Load daily system state from save data
    /// </summary>
    public void LoadFromSaveData(SaveGameData saveData)
    {
        currentDay = saveData.CurrentDay;
        lastResetTime = saveData.LastDailyReset;
        currentMode = saveData.DailyCycleMode;
        autoSaveEnabled = saveData.Settings.AutoSaveEnabled;
        autoSaveInterval = saveData.Settings.AutoSaveInterval;

        // Sync StoryProgressionSystem's game day counter
        try
        {
            StoryProgressionSystem.Instance.CurrentGameDay = currentDay;
        }
        catch { /* StoryProgressionSystem not initialized */ }

    }
    
    /// <summary>
    /// Configure auto-save settings
    /// </summary>
    public void ConfigureAutoSave(bool enabled, TimeSpan interval)
    {
        autoSaveEnabled = enabled;
        autoSaveInterval = interval;
        
        terminal?.WriteLine(enabled
            ? Loc.Get("daily.autosave_enabled", $"{interval.TotalMinutes}")
            : Loc.Get("daily.autosave_disabled"), "cyan");
    }
    
    /// <summary>
    /// Process only player-specific daily events (online mode).
    /// World-level events (king, guards, treasury) are handled by WorldSimService.
    /// </summary>
    private async Task ProcessPlayerDailyEvents()
    {
        var terminal = GameEngine.Instance?.Terminal;
        var player = GameEngine.Instance?.CurrentPlayer;

        // v0.61.3: refill companion + NPC-teammate potion stashes on daily reset.
        // Pre-fix, party AI had no refill path after recruit-time, so any
        // long-lived character's teammates ran their stash dry permanently.
        if (player != null)
            CompanionSystem.Instance?.RefillAllPartyPotions(player);

        // 1.3.18: the world days since the sentence was last counted are served, so days away count too
        bool murderConvict = player?.IsMurderConvict == true;
        int daysServed = player == null ? 0 : PrisonSentence.Serve(player, DateTime.UtcNow);
        if (player != null && daysServed > 0)
        {
            if (player.DaysInPrison == 0)
                player.IsMurderConvict = false; // Sentence served
            if (!murderConvict)
                player.PrisonEscapes = (byte)Math.Min(player.PrisonEscapes + daysServed, GameConfig.MaxPrisonEscapeAttempts);
            if (terminal != null)
            {
                terminal.WriteLine(Loc.Get("daily.prison_day", player.DaysInPrison), "yellow");
            }
        }

        // Update grief system
        try
        {
            var grief = GriefSystem.Instance;
            if (grief.IsGrieving)
            {
                var previousStage = grief.CurrentStage;
                var griefEntered = grief.UpdateGrief(currentDay);
                if (grief.CurrentStage != previousStage && terminal != null)
                {
                    terminal.WriteLine("");
                    terminal.SetColor("dark_magenta");
                    WriteRows(terminal, Loc.Get("daily.grief_evolved", GriefStageLabel(previousStage), GriefStageLabel(grief.CurrentStage)));
                    var effects = grief.GetCurrentEffects();
                    if (!string.IsNullOrEmpty(effects.Description))
                        terminal.WriteLine($"  {effects.Description}", "gray");
                    terminal.WriteLine("");
                }
                ApplyGriefStagesToMental(player, terminal, griefEntered);
            }
        }
        catch { /* Grief system not initialized */ }

        // Process drug effects
        try
        {
            // v1.1.15: runs after MentalSystem.ApplyDailyReset, which keeps a pending high, so the
            // crash comes off the high once; a boost pending without a drug crashes here too
            if (player != null && (player.OnDrugs || player.IsAddicted || player.MentalDrugBoost > 0))
            {
                int mentalBeforeDrugs = player.Mental;
                string drugMessage = DrugSystem.ProcessDailyDrugEffects(player);
                if (!string.IsNullOrEmpty(drugMessage) && terminal != null)
                {
                    terminal.SetColor("bright_magenta");
                    terminal.WriteLine(drugMessage);
                }
                if (terminal != null) MentalUi.AnnounceMentalChange(terminal, player, mentalBeforeDrugs);
            }
        }
        catch { /* Drug system error */ }

        // Process Loan Shark interest
        try
        {
            if (player != null && player.LoanAmount > 0)
            {
                // 1.3.2: interest goes to the interest owed only, on the whole amount owed (principal plus
                // interest), so it compounds; the alley asks for the sum, so it was counted twice before
                long interest = (long)((player.LoanAmount + player.LoanInterestAccrued) * GameConfig.LoanSharkDailyInterest);
                player.LoanInterestAccrued += interest;
                player.LoanDaysRemaining--;

                if (terminal != null)
                {
                    terminal.SetColor("red");
                    WriteRows(terminal, Loc.Get("daily.loan_interest", $"{interest:N0}", $"{player.LoanAmount + player.LoanInterestAccrued:N0}", Math.Max(0, player.LoanDaysRemaining)));
                }

                if (player.LoanDaysRemaining <= 0 && terminal != null)
                {
                    terminal.SetColor("bright_red");
                    terminal.WriteLine(Loc.Get("daily.loan_enforcers"));
                }
            }
        }
        catch { /* Loan system error */ }

        // Process Quest System daily maintenance. 1.3.10: in the MUD the world reset (WorldSimService) ages every
        // claimed quest once a day; this ran once per player crossing the boundary, so each player's reset aged
        // every other player's quests too
        if (!QuestSystem.WorldResetAgesQuests)
            QuestSystem.ProcessDailyQuestMaintenance();
        // v1.2: the bank's robbery reserve grows once per day (online: WorldSimService)
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
            await BankVaultSystem.DailyRefill();
        if (player != null)
            QuestSystem.RefreshBountyBoard(player.Level, player.Statistics?.DeepestDungeonLevel ?? 0);

        // Blood Price — natural murder weight decay
        if (player != null && player.MurderWeight > 0)
        {
            var elapsed = DateTime.Now - player.LastMurderWeightDecay;
            if (player.LastMurderWeightDecay == DateTime.MinValue)
            {
                player.LastMurderWeightDecay = DateTime.Now;
            }
            else if (elapsed.TotalDays >= 1.0)
            {
                int daysElapsed = (int)elapsed.TotalDays;
                float decay = daysElapsed * GameConfig.MurderWeightDecayPerRealDay;
                player.MurderWeight = Math.Max(0f, player.MurderWeight - decay);
                player.LastMurderWeightDecay = DateTime.Now;
                if (decay > 0)
                    DebugLogger.Instance.LogInfo("BLOOD_PRICE",
                        $"Murder weight decayed by {decay:F1} ({daysElapsed} days). Now {player.MurderWeight:F1}");
            }
        }

        // Immortal god daily maintenance (v0.46.0)
        if (player != null && player.IsImmortal)
        {
            ProcessGodDailyMaintenance(player, terminal);
        }

        await Task.CompletedTask;
    }

    /// <summary>
    /// v1.1.15: the Mental change for each grief stage entered today (MentalSystem.ApplyGriefStage):
    /// Depression is a loss announced by band only, Acceptance a gain reported with its amount.
    /// Runs after MentalSystem.ApplyDailyReset, so the loss is never absorbed by the surplus drop.
    /// </summary>
    internal static void ApplyGriefStagesToMental(Character? player, TerminalEmulator? terminal, System.Collections.Generic.List<GriefStage> entered)
    {
        if (player == null || entered == null) return;
        foreach (var stage in entered)
        {
            int mentalBeforeGrief = player.Mental;
            int applied = MentalSystem.ApplyGriefStage(player, stage);
            if (applied > 0)
                MentalUi.ReportGain(terminal!, player, mentalBeforeGrief, applied);
            else if (applied < 0 && terminal != null)
                MentalUi.AnnounceMentalChange(terminal, player, mentalBeforeGrief);
        }
    }

    private async Task ProcessDailyEvents()
    {
        var terminal = GameEngine.Instance?.Terminal;

        // Decrement player prison sentence on daily reset
        var prisoner = GameEngine.Instance?.CurrentPlayer;
        if (prisoner != null && prisoner.DaysInPrison > 0)
        {
            prisoner.DaysInPrison--;
            prisoner.PrisonEscapes = (byte)Math.Min(prisoner.PrisonEscapes + 1, GameConfig.MaxPrisonEscapeAttempts);
            if (terminal != null)
            {
                terminal.WriteLine(Loc.Get("daily.prison_day_passes", prisoner.DaysInPrison), "yellow");
            }
        }

        // Decrement NPC prison sentences (once per day, not per sim tick)
        PrisonActivitySystem.Instance.ProcessDailyPrisonCountdown();

        // Process World Event System - this handles all major events
        await WorldEventSystem.Instance.ProcessDailyEvents(currentDay);

        // Update grief system - advances grief stages based on days passed
        try
        {
            var grief = GriefSystem.Instance;
            if (grief.IsGrieving)
            {
                var previousStage = grief.CurrentStage;
                var griefEntered = grief.UpdateGrief(currentDay);

                // Notify player if grief stage changed
                if (grief.CurrentStage != previousStage && terminal != null)
                {
                    terminal.WriteLine("");
                    terminal.SetColor("dark_magenta");
                    WriteRows(terminal, Loc.Get("daily.grief_evolved", GriefStageLabel(previousStage), GriefStageLabel(grief.CurrentStage)));

                    // Show stage effect
                    var effects = grief.GetCurrentEffects();
                    if (!string.IsNullOrEmpty(effects.Description))
                    {
                        terminal.WriteLine($"  {effects.Description}", "gray");
                    }
                    terminal.WriteLine("");
                }
                ApplyGriefStagesToMental(GameEngine.Instance?.CurrentPlayer, terminal, griefEntered);
            }
        }
        catch { /* Grief system not initialized */ }

        // Process drug effects - duration, expiration, withdrawal, addiction recovery (v0.41.0)
        try
        {
            var drugPlayer = GameEngine.Instance?.CurrentPlayer;
            // v1.1.15: runs after MentalSystem.ApplyDailyReset, which keeps a pending high, so the
            // crash comes off the high once; a boost pending without a drug crashes here too
            if (drugPlayer != null && (drugPlayer.OnDrugs || drugPlayer.IsAddicted || drugPlayer.MentalDrugBoost > 0))
            {
                int mentalBeforeDrugs = drugPlayer.Mental;
                string drugMessage = DrugSystem.ProcessDailyDrugEffects(drugPlayer);
                if (!string.IsNullOrEmpty(drugMessage) && terminal != null)
                {
                    terminal.SetColor("bright_magenta");
                    terminal.WriteLine(drugMessage);
                }
                if (terminal != null) MentalUi.AnnounceMentalChange(terminal, drugPlayer, mentalBeforeDrugs);
            }
        }
        catch { /* Drug system error */ }

        // Process Loan Shark interest (v0.41.0)
        try
        {
            var loanPlayer = GameEngine.Instance?.CurrentPlayer;
            if (loanPlayer != null && loanPlayer.LoanAmount > 0)
            {
                // 1.3.2: interest goes to the interest owed only, on the whole amount owed (principal plus
                // interest), so it compounds; the alley asks for the sum, so it was counted twice before
                long interest = (long)((loanPlayer.LoanAmount + loanPlayer.LoanInterestAccrued) * GameConfig.LoanSharkDailyInterest);
                loanPlayer.LoanInterestAccrued += interest;
                loanPlayer.LoanDaysRemaining--;

                if (terminal != null)
                {
                    terminal.SetColor("red");
                    WriteRows(terminal, Loc.Get("daily.loan_interest", $"{interest:N0}", $"{loanPlayer.LoanAmount + loanPlayer.LoanInterestAccrued:N0}", Math.Max(0, loanPlayer.LoanDaysRemaining)));
                }

                if (loanPlayer.LoanDaysRemaining <= 0)
                {
                    if (terminal != null)
                    {
                        terminal.SetColor("bright_red");
                        terminal.WriteLine(Loc.Get("daily.loan_enforcers"));
                    }
                }
            }
        }
        catch { /* Loan system error */ }

        // Royal loan enforcement — escalating consequences for overdue loans
        try
        {
            var royalLoanPlayer = GameEngine.Instance?.CurrentPlayer;
            if (royalLoanPlayer != null && royalLoanPlayer.RoyalLoanAmount > 0 && royalLoanPlayer.RoyalLoanDueDay > 0)
            {
                int daysOverdue = currentDay - royalLoanPlayer.RoyalLoanDueDay;
                if (daysOverdue > 0)
                {
                    if (daysOverdue <= 7)
                    {
                        // Early: mild chivalry loss + warning
                        royalLoanPlayer.Chivalry = Math.Max(0, royalLoanPlayer.Chivalry - GameConfig.RoyalLoanChivalryLossEarly);
                        if (terminal != null)
                        {
                            terminal.SetColor("yellow");
                            WriteRows(terminal, Loc.Get("daily.royal_debt_early", $"{(long)(royalLoanPlayer.RoyalLoanAmount * 1.10):N0}", daysOverdue, GameConfig.RoyalLoanChivalryLossEarly));
                        }
                    }
                    else if (daysOverdue <= 14)
                    {
                        // Mid: moderate chivalry loss + bounty posted
                        royalLoanPlayer.Chivalry = Math.Max(0, royalLoanPlayer.Chivalry - GameConfig.RoyalLoanChivalryLossMid);
                        if (!royalLoanPlayer.RoyalLoanBountyPosted)
                        {
                            royalLoanPlayer.RoyalLoanBountyPosted = true;
                            QuestSystem.PostBountyOnPlayer(royalLoanPlayer.DisplayName, Loc.Get("daily.bounty_crime_royal_debt"), (int)Math.Min(royalLoanPlayer.RoyalLoanAmount / 10, int.MaxValue));
                            NewsSystem.Instance?.Newsy(true, Loc.Get("daily.news_loan_default", royalLoanPlayer.DisplayName));
                        }
                        if (terminal != null)
                        {
                            terminal.SetColor("red");
                            WriteRows(terminal, Loc.Get("daily.royal_debt_bounty", daysOverdue, GameConfig.RoyalLoanChivalryLossMid));
                        }
                    }
                    else
                    {
                        // Late: severe chivalry loss
                        royalLoanPlayer.Chivalry = Math.Max(0, royalLoanPlayer.Chivalry - GameConfig.RoyalLoanChivalryLossLate);
                        if (terminal != null)
                        {
                            terminal.SetColor("bright_red");
                            WriteRows(terminal, Loc.Get("daily.royal_debt_late", daysOverdue, GameConfig.RoyalLoanChivalryLossLate));
                        }
                    }
                }
            }
        }
        catch { /* Royal loan system error */ }

        // Process royal finances - guard salaries, monster feeding, tax collection.
        // v0.63.2: gated on !IsOnlineMode. Pre-fix this block ran in
        // ProcessPlayerDailyEvents which fires once per player per daily reset
        // boundary in online mode. With N online players triggering the boundary,
        // king.ProcessDailyActivities was being called N times, incrementing
        // TotalReign by N each real day instead of 1. The History of Monarchs
        // readout showed inflated reign counts as a result. In online mode,
        // WorldSimService.ProcessWorldDailyReset is the single authoritative
        // caller and runs the equivalent guard/treasury/loyalty logic.
        if (!DoorMode.IsOnlineMode)
        {
            try
            {
                var king = CastleLocation.GetCurrentKing();
                if (king?.IsActive == true)
                {
                    var expensesBefore = king.CalculateDailyExpenses();
                    var incomeBefore = king.CalculateDailyIncome();

                    // v1.1.13: the day and the guards' loyalty, desertions and treasury crisis are one court change
                    // (the world sim's, King.ApplyGuardUpkeep); the news follows it
                    var recruited = king.Guards.GroupBy(g => g.Name).ToDictionary(g => g.Key, g => g.First().RecruitmentDate);
                    var news = new List<(bool Important, string Text)>();
                    if (await King.ProcessDailyActivitiesAsync(null, court =>
                        {
                            news = King.ApplyGuardUpkeep(court, recruited, Random.Shared);
                            return true;
                        }))
                        foreach (var (important, text) in news)
                            NewsSystem.Instance?.Newsy(important, text);

                    // Log royal finances to news
                    var netChange = incomeBefore - expensesBefore;
                    if (netChange < 0 && Math.Abs(netChange) > 100)
                    {
                        NewsSystem.Instance?.Newsy(false, Loc.Get("worldsim.news_treasury_bleeds", Math.Abs(netChange)));
                    }
                }
            }
            catch { /* King system not initialized */ }
        }

        // King daily stipend — player kings receive personal gold income
        try
        {
            var kingPlayer = GameEngine.Instance?.CurrentPlayer;
            if (kingPlayer?.King == true)
            {
                long stipend = GameConfig.KingDailyStipend + (kingPlayer.Level * GameConfig.KingStipendPerLevel);
                kingPlayer.Gold += stipend;
                kingPlayer.Statistics?.RecordGoldChange(kingPlayer.Gold);
                DebugLogger.Instance.LogInfo("KING", $"Royal stipend: {kingPlayer.DisplayName} receives {stipend:N0} gold (Level {kingPlayer.Level})");
            }
        }
        catch { /* Stipend system error */ }

        // Player guard salary — pay player if they serve as a royal guard
        try
        {
            var guardPlayer = GameEngine.Instance?.CurrentPlayer;
            var guardKing = CastleLocation.GetCurrentKing();
            if (guardPlayer != null && guardKing != null)
            {
                var playerGuard = guardKing.Guards.FirstOrDefault(g => g.AI == CharacterAI.Human && g.Name == guardPlayer.DisplayName);
                if (playerGuard != null)
                {
                    // Salary is always paid to the player — treasury deduction already
                    // happened in King.ProcessDailyActivities() via CalculateDailyExpenses()
                    guardPlayer.Gold += playerGuard.DailySalary;
                    guardPlayer.Statistics?.RecordGoldChange(guardPlayer.Gold);
                    DebugLogger.Instance.LogInfo("GUARD", $"Guard salary: {guardPlayer.DisplayName} receives {playerGuard.DailySalary:N0} gold");
                }
            }
        }
        catch { /* Guard salary system error */ }

        // Process Quest System daily maintenance (quest expiration, failure processing)
        QuestSystem.ProcessDailyQuestMaintenance();

        // Refresh bounty board with new quests if needed
        var player = GameEngine.Instance?.CurrentPlayer;
        if (player != null)
        {
            QuestSystem.RefreshBountyBoard(player.Level, player.Statistics?.DeepestDungeonLevel ?? 0);
        }

        // Blood Price — natural murder weight decay over real time
        if (player != null && player.MurderWeight > 0)
        {
            var elapsed = DateTime.Now - player.LastMurderWeightDecay;
            if (player.LastMurderWeightDecay == DateTime.MinValue)
            {
                player.LastMurderWeightDecay = DateTime.Now;
            }
            else if (elapsed.TotalDays >= 1.0)
            {
                int daysElapsed = (int)elapsed.TotalDays;
                float decay = daysElapsed * GameConfig.MurderWeightDecayPerRealDay;
                player.MurderWeight = Math.Max(0f, player.MurderWeight - decay);
                player.LastMurderWeightDecay = DateTime.Now;
                if (decay > 0)
                    DebugLogger.Instance.LogInfo("BLOOD_PRICE",
                        $"Murder weight decayed by {decay:F1} ({daysElapsed} days). Now {player.MurderWeight:F1}");
            }
        }

        // Immortal god daily maintenance (v0.46.0)
        if (player != null && player.IsImmortal)
        {
            ProcessGodDailyMaintenance(player, terminal);
        }

        // Special events based on day number
        if (currentDay % 7 == 0) // Weekly events
        {
            await ProcessWeeklyEvent();
        }

        if (currentDay % 30 == 0) // Monthly events
        {
            await ProcessMonthlyEvent();
        }
    }

    private async Task ProcessWeeklyEvent()
    {
        // Force a festival or market event on weekly intervals
        var worldEvents = WorldEventSystem.Instance;
        var roll = Random.Shared.Next(0, 3);
        switch (roll)
        {
            case 0:
                worldEvents.ForceEvent(WorldEventSystem.EventType.TournamentDay, currentDay);
                break;
            case 1:
                worldEvents.ForceEvent(WorldEventSystem.EventType.MerchantCaravan, currentDay);
                break;
            case 2:
                worldEvents.ForceEvent(WorldEventSystem.EventType.HarvestFestival, currentDay);
                break;
        }
        await Task.CompletedTask;
    }

    private async Task ProcessMonthlyEvent()
    {
        // Force a major event on monthly intervals (usually king's decree or war-related)
        var worldEvents = WorldEventSystem.Instance;
        var roll = Random.Shared.Next(0, 4);
        switch (roll)
        {
            case 0:
                worldEvents.ForceEvent(WorldEventSystem.EventType.KingFestivalDecree, currentDay);
                break;
            case 1:
                worldEvents.ForceEvent(WorldEventSystem.EventType.KingBounty, currentDay);
                break;
            case 2:
                worldEvents.ForceEvent(WorldEventSystem.EventType.GoldRush, currentDay);
                break;
            case 3:
                worldEvents.ForceEvent(WorldEventSystem.EventType.AncientRelicFound, currentDay);
                break;
        }
        await Task.CompletedTask;
    }
    
    public string GetTimeStatus()
    {
        var uptime = DateTime.Now - gameStartTime;
        var modeText = currentMode switch
        {
            DailyCycleMode.SessionBased => Loc.Get("daily.mode_session"),
            DailyCycleMode.RealTime24Hour => Loc.Get("daily.mode_realtime"),
            DailyCycleMode.Accelerated4Hour => Loc.Get("daily.mode_fast_4h"),
            DailyCycleMode.Accelerated8Hour => Loc.Get("daily.mode_fast_8h"),
            DailyCycleMode.Accelerated12Hour => Loc.Get("daily.mode_fast_12h"),
            DailyCycleMode.Endless => Loc.Get("daily.mode_endless"),
            _ => Loc.Get("daily.mode_unknown")
        };

        return Loc.Get("daily.time_status", currentDay, modeText, uptime.Days, uptime.Hours, uptime.Minutes);
    }
    
    public bool IsNewDay()
    {
        var timeSinceReset = DateTime.Now - lastResetTime;
        return timeSinceReset.TotalMinutes < 5; // New day if reset was less than 5 minutes ago
    }
    
    public TimeSpan GetTimeUntilNextReset()
    {
        return currentMode switch
        {
            DailyCycleMode.SessionBased => TimeSpan.Zero, // Available when turns run out
            DailyCycleMode.RealTime24Hour => DateTime.Now.Date.AddDays(1) - DateTime.Now,
            DailyCycleMode.Accelerated4Hour => lastResetTime.AddHours(4) - DateTime.Now,
            DailyCycleMode.Accelerated8Hour => lastResetTime.AddHours(8) - DateTime.Now,
            DailyCycleMode.Accelerated12Hour => lastResetTime.AddHours(12) - DateTime.Now,
            DailyCycleMode.Endless => TimeSpan.MaxValue, // Never resets
            _ => TimeSpan.Zero
        };
    }

    /// <summary>
    /// Process immortal god daily maintenance: reset deeds, grant believer exp, recalculate level (v0.46.0)
    /// </summary>
    private void ProcessGodDailyMaintenance(Character god, TerminalUI? terminal)
    {
        if (!god.IsImmortal) return;

        int godIdx = Math.Clamp(god.GodLevel - 1, 0, GameConfig.GodDeedsPerDay.Length - 1);

        // Reset daily deeds
        god.DeedsLeft = GameConfig.GodDeedsPerDay[godIdx];
        ImmortalDeedSystem.ClearChastised(god);   // 1.2.0 piece 5b: each follower can be chastised again, on the deeds' day

        // Count believers and grant passive exp
        int believers = PantheonLocation.CountBelievers(god.DivineName);
        long believerExp = PantheonLocation.DailyBelieverExp(believers, god.GodLevel);
        if (believerExp > 0)
        {
            god.GodExperience += believerExp;
            terminal?.WriteLine(Loc.Get("daily.believers_power", believers, $"{believerExp:N0}"), "bright_yellow");
        }

        // Recalculate god level from exp thresholds
        int newLevel = 1;
        for (int i = GameConfig.GodExpThresholds.Length - 1; i >= 0; i--)
        {
            if (god.GodExperience >= GameConfig.GodExpThresholds[i])
            {
                newLevel = i + 1;
                break;
            }
        }

        if (newLevel > god.GodLevel)
        {
            god.GodLevel = newLevel;
            int titleIdx = Math.Clamp(newLevel - 1, 0, GameConfig.GodTitles.Length - 1);
            terminal?.WriteLine(Loc.Get("daily.divine_power_grows", GodText.Title(newLevel)), "bright_cyan");
            NewsSystem.Instance?.Newsy(true, Loc.Get("combat.news_god_ascended", god.DivineName, GodText.Title(newLevel)));
        }

        terminal?.WriteLine(Loc.Get("daily.deeds_restored", god.DeedsLeft), "yellow");
    }

    // ═══════════════════════════════════════════════════════════════════
    // Single-Player Time-of-Day System
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>Time periods for the single-player day/night cycle</summary>
    public enum GameTimePeriod { Dawn, Morning, Afternoon, Evening, Night }

    /// <summary>Track the last displayed time period for atmospheric transition messages</summary>
    private GameTimePeriod? _lastDisplayedPeriod;

    /// <summary>Get the current time period for a player</summary>
    public static GameTimePeriod GetTimeOfDay(Character player)
    {
        int hour = player.GameTimeMinutes / 60;
        if (hour >= 5 && hour < 7) return GameTimePeriod.Dawn;
        if (hour >= 7 && hour < 12) return GameTimePeriod.Morning;
        if (hour >= 12 && hour < 17) return GameTimePeriod.Afternoon;
        if (hour >= 17 && hour < 21) return GameTimePeriod.Evening;
        return GameTimePeriod.Night;
    }

    /// <summary>Get a display string for the current time period</summary>
    public static string GetTimePeriodString(Character player)
    {
        return GetTimeOfDay(player) switch
        {
            GameTimePeriod.Dawn => Loc.Get("daily.time_dawn"),
            GameTimePeriod.Morning => Loc.Get("daily.time_morning"),
            GameTimePeriod.Afternoon => Loc.Get("daily.time_afternoon"),
            GameTimePeriod.Evening => Loc.Get("daily.time_evening"),
            GameTimePeriod.Night => Loc.Get("daily.time_night"),
            _ => Loc.Get("daily.time_day")
        };
    }

    /// <summary>Get the display color for the current time period</summary>
    public static string GetTimePeriodColor(Character player)
    {
        return GetTimeOfDay(player) switch
        {
            GameTimePeriod.Dawn => "bright_yellow",
            GameTimePeriod.Morning => "yellow",
            GameTimePeriod.Afternoon => "white",
            GameTimePeriod.Evening => "bright_red",
            GameTimePeriod.Night => "dark_cyan",
            _ => "white"
        };
    }

    /// <summary>Get a formatted time string like "8:00 AM" for the player's game time</summary>
    public static string GetTimeString(Character player)
    {
        int totalMinutes = player.GameTimeMinutes;
        int hour = totalMinutes / 60;
        int minute = totalMinutes % 60;
        string ampm = hour >= 12 ? "PM" : "AM";
        int displayHour = hour % 12;
        if (displayHour == 0) displayHour = 12;
        return $"{displayHour}:{minute:D2} {ampm}";
    }

    /// <summary>Get the current game hour (0-23). Uses game time in single-player, real time in online.</summary>
    public static int GetCurrentGameHour()
    {
        if (DoorMode.IsOnlineMode)
            return DateTime.Now.Hour;
        var player = GameEngine.Instance?.CurrentPlayer;
        if (player == null)
            return DateTime.Now.Hour;
        return player.GameTimeMinutes / 60;
    }

    /// <summary>Can the player rest for the night? (advances day)</summary>
    public static bool CanRestForNight(Character player)
    {
        if (DoorMode.IsOnlineMode) return true; // Online always can
        int hour = player.GameTimeMinutes / 60;
        return hour >= GameConfig.RestAvailableHour || hour < 5;
    }

    /// <summary>
    /// Advance the player's game clock by the given minutes.
    /// Returns true if one or more hour boundaries were crossed (world sim should tick).
    /// Single-player only — no-op in online mode.
    /// </summary>
    public int AdvanceGameTime(Character player, int minutes)
    {
        if (DoorMode.IsOnlineMode) return 0;
        if (minutes <= 0) return 0;

        int oldHour = player.GameTimeMinutes / 60;
        player.GameTimeMinutes += minutes;

        // Handle day overflow (shouldn't normally happen without rest, but safety)
        if (player.GameTimeMinutes >= 1440)
        {
            player.GameTimeMinutes %= 1440;
        }

        int newHour = player.GameTimeMinutes / 60;

        // Calculate hours crossed (handling midnight wrap)
        int hoursCrossed;
        if (newHour >= oldHour)
            hoursCrossed = newHour - oldHour;
        else
            hoursCrossed = (24 - oldHour) + newHour;

        // v0.61.1 Beast Taming: Tidepool Sprite active pet = +5% MaxMana regen per
        // hour crossed in the game clock (out of combat). Quiet, additive trickle
        // that keeps spellcasters topped up between dungeon delves.
        if (hoursCrossed > 0 && player.HasActivePet("tidepool_sprite") && player.MaxMana > 0)
        {
            long regen = (player.MaxMana * 5 / 100) * hoursCrossed;
            if (regen > 0 && player.Mana < player.MaxMana)
            {
                player.Mana = Math.Min(player.MaxMana, player.Mana + regen);
            }
        }

        return hoursCrossed;
    }

    /// <summary>
    /// Rest and fast-forward to morning. Runs world sim ticks for sleeping hours.
    /// Triggers daily reset. Single-player only.
    /// </summary>
    public async Task RestAndAdvanceToMorning(Character player)
    {
        // 1.2.0: the night's sleep ends the rest buffs (SleepAtInn, SleepAtHome and the dungeon sanctuary night come through here)
        player?.OnRest();
        if (DoorMode.IsOnlineMode) return;

        int currentMinutes = player.GameTimeMinutes;
        int morningMinutes = GameConfig.DayStartHour * 60; // 6:00 AM = 360

        // Calculate hours until morning
        int minutesUntilMorning;
        if (currentMinutes >= morningMinutes)
            minutesUntilMorning = (1440 - currentMinutes) + morningMinutes;
        else
            minutesUntilMorning = morningMinutes - currentMinutes;

        int hoursSleeping = minutesUntilMorning / 60;

        // Run world sim ticks for the sleeping period (world advances while you sleep)
        for (int i = 0; i < hoursSleeping; i++)
        {
            var gameEngine = GameEngine.Instance;
            if (gameEngine != null)
                await gameEngine.PeriodicUpdate();
        }

        // Set time to morning
        player.GameTimeMinutes = morningMinutes;

        // Trigger daily reset
        await ForceDailyReset();
    }

    /// <summary>
    /// Check if the time period changed and return an atmospheric message if so.
    /// Returns null if no transition occurred.
    /// </summary>
    public string? CheckTimeTransition(Character player, bool inDungeon = false)
    {
        if (DoorMode.IsOnlineMode) return null;

        var currentPeriod = GetTimeOfDay(player);
        if (_lastDisplayedPeriod == currentPeriod) return null;

        var previousPeriod = _lastDisplayedPeriod;
        _lastDisplayedPeriod = currentPeriod;

        // Don't show transition on first check (game start)
        if (previousPeriod == null) return null;

        if (inDungeon)
        {
            return currentPeriod switch
            {
                GameTimePeriod.Dawn => Loc.Get("daily.dungeon_dawn"),
                GameTimePeriod.Morning => Loc.Get("daily.dungeon_morning"),
                GameTimePeriod.Afternoon => Loc.Get("daily.dungeon_afternoon"),
                GameTimePeriod.Evening => Loc.Get("daily.dungeon_evening"),
                GameTimePeriod.Night => Loc.Get("daily.dungeon_night"),
                _ => null
            };
        }

        return currentPeriod switch
        {
            GameTimePeriod.Dawn => Loc.Get("daily.surface_dawn"),
            GameTimePeriod.Morning => Loc.Get("daily.surface_morning"),
            GameTimePeriod.Afternoon => Loc.Get("daily.surface_afternoon"),
            GameTimePeriod.Evening => Loc.Get("daily.surface_evening"),
            GameTimePeriod.Night => Loc.Get("daily.surface_night"),
            _ => null
        };
    }

    /// <summary>
    /// Wait until rest time (fast-forward without heal/daily reset).
    /// Runs world sim ticks for each hour that passes.
    /// </summary>
    public async Task WaitUntilEvening(Character player, TerminalUI term)
    {
        if (DoorMode.IsOnlineMode) return;

        int currentHour = player.GameTimeMinutes / 60;
        if (currentHour >= GameConfig.RestAvailableHour || currentHour < 5)
        {
            term.WriteLine(Loc.Get("daily.already_late_enough"), "gray");
            return;
        }

        int targetMinutes = GameConfig.RestAvailableHour * 60;
        int minutesToWait = targetMinutes - player.GameTimeMinutes;
        int hoursToWait = minutesToWait / 60;

        term.WriteLine("", "white");
        term.WriteLine(Loc.Get("daily.while_away_hours"), "gray");
        await Pacing.Wait(1000);

        for (int i = 0; i < hoursToWait; i++)
        {
            // Show progress every few hours
            int simHour = (currentHour + i + 1) % 24;
            var period = simHour switch
            {
                >= 5 and < 7 => Loc.Get("daily.time_dawn"),
                >= 7 and < 12 => Loc.Get("daily.time_morning"),
                >= 12 and < 17 => Loc.Get("daily.time_afternoon"),
                >= 17 and < 21 => Loc.Get("daily.time_evening"),
                _ => Loc.Get("daily.time_night")
            };

            if (i == 0 || (i + 1) == hoursToWait || (i % 3 == 0))
            {
                term.WriteLine($"  ...{period}...", "gray");
                await Pacing.Wait(400);
            }

            // Run world sim tick for each hour
            var gameEngine = GameEngine.Instance;
            if (gameEngine != null)
                await gameEngine.PeriodicUpdate();
        }

        player.GameTimeMinutes = targetMinutes;
        _lastDisplayedPeriod = GameTimePeriod.Night;

        term.WriteLine("", "white");
        term.WriteLine(Loc.Get("daily.night_fallen_rest"), "dark_cyan");
    }
}

// Simple config manager placeholder
public static partial class ConfigManager
{
    public static void LoadConfig()
    {
        // This would normally load from JSON and set static properties
        // For now, the GameConfig class already has default values
    }

    // Generic accessor placeholder so that legacy calls compile
    public static T GetConfig<T>(string key) => default!;
} 
