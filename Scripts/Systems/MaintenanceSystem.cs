using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

/// <summary>
/// Daily Maintenance System - Complete Pascal-compatible maintenance engine
/// Based on Pascal MAINT.PAS with all daily processing, economic updates, and system cleanup
/// Handles player daily bonuses, resets, economic updates, and system integrity
/// </summary>
public class MaintenanceSystem
{
    private DateTime lastMaintenanceDate;
    private bool maintenanceRunning;
    private readonly System.Threading.SemaphoreSlim maintenanceCheck = new(1, 1);
    private TerminalUI terminal;
    private Random random;
    private bool silentMode = true;  // Run maintenance silently by default
    
    public bool MaintenanceRunning => maintenanceRunning;
    public DateTime LastMaintenanceDate => lastMaintenanceDate;
    
    public MaintenanceSystem(TerminalUI terminal)
    {
        this.terminal = terminal;
        this.random = Random.Shared;
        this.maintenanceRunning = false;
        
        // Load last maintenance date
        LoadMaintenanceDate();
    }
    
    /// <summary>
    /// Check if maintenance is needed and run if required
    /// Pascal: Auto maintenance check in USURPER.PAS
    /// </summary>
    public async Task<bool> CheckAndRunMaintenance(bool forceMaintenance = false, bool silent = true)
    {
        if (maintenanceRunning)
        {
            if (!silent)
                terminal.WriteLine(Loc.Get("maint.already_running"), "red");
            return false;
        }

        // Sessions crossing the same boundary can reach this check together.
        if (!await maintenanceCheck.WaitAsync(0)) return false;
        try
        {
            var boundary = UsurperRemake.BBS.DoorMode.IsOnlineMode
                ? DailySystemManager.GetCurrentResetBoundary().ToLocalTime()
                : DateTime.Today;
            if (!forceMaintenance && lastMaintenanceDate >= boundary) return false;
            await RunDailyMaintenance(forceMaintenance, silent);
            return true;
        }
        finally
        {
            maintenanceCheck.Release();
        }
    }

    /// <summary>
    /// Run complete daily maintenance - Pascal MAINT.PAS main procedure
    /// </summary>
    public async Task RunDailyMaintenance(bool forced = false, bool silent = true)
    {
        if (maintenanceRunning)
        {
            if (!silent)
                terminal.WriteLine(Loc.Get("maint.already_in_progress"), "red");
            return;
        }

        maintenanceRunning = true;
        silentMode = silent;  // Set the global silent mode flag

        try
        {
            // Display maintenance header (only if not silent)
            if (!silent)
                await DisplayMaintenanceHeader(forced);

            // Create maintenance lock file (skip if silent to avoid file errors)
            if (!silent)
                CreateMaintenanceFlag();

            // Load configuration values
            var config = LoadMaintenanceConfiguration();

            // Process all players
            await ProcessAllPlayers(config, silent);

            // Process royal system
            await ProcessRoyalSystem(config);

            // Process economic systems
            await ProcessEconomicSystems(config);

            // Clean up inactive players and data
            await CleanupSystems(config);

            // Update system records
            await UpdateSystemRecords();

            // Save maintenance completion
            SaveMaintenanceDate();

            // Display completion message (only if not silent)
            if (!silent)
                await DisplayMaintenanceCompletion();
            else
            {
                // Log silently to debug log
            }
        }
        finally
        {
            // Remove maintenance lock (only if not silent)
            if (!silent)
                RemoveMaintenanceFlag();
            maintenanceRunning = false;
            silentMode = true;  // Reset to silent
        }
    }
    
    /// <summary>
    /// Write line to terminal only if not in silent mode
    /// </summary>
    private void WriteIfNotSilent(string text, string color = "white")
    {
        if (!silentMode)
            terminal.WriteLine(text, color);
    }

    /// <summary>
    /// v1.2.5: the language of mail written to this player (their character's language), so a mail
    /// reads in the recipient's language whoever runs the maintenance.
    /// </summary>
    internal static string RecipientLanguage(Character player) =>
        string.IsNullOrEmpty(player?.Language) ? "en" : player.Language;

    /// <summary>v1.2.5: the mail an unpaid team member leaves with, in the recipient's language.</summary>
    internal static string TeamDepartureMail(string lang, string npcName, int days) =>
        Loc.GetIn(lang, "maint.mail_team_departure", npcName, days);

    /// <summary>
    /// v1.2.5: the maintenance title row, centred as the English row was (15 columns in, trailing spaces to 66).
    /// </summary>
    internal static string HeaderTitleRow(string title)
    {
        int left = Math.Max(0, (67 - UsurperRemake.UI.TextWidth.Width(title)) / 2);
        int right = Math.Max(0, 66 - left - UsurperRemake.UI.TextWidth.Width(title));
        return new string(' ', left) + title + new string(' ', right);
    }

    /// <summary>
    /// Display maintenance header - Pascal maintenance display
    /// </summary>
    private async Task DisplayMaintenanceHeader(bool forced)
    {
        terminal.ClearScreen();
        terminal.WriteLine("", "white");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("═══════════════════════════════════════════════════════════════", "bright_cyan");
        terminal.WriteLine(HeaderTitleRow(Loc.Get("maint.header_title")), "bright_cyan");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("═══════════════════════════════════════════════════════════════", "bright_cyan");
        terminal.WriteLine("", "white");
        
        var maintenanceType = Loc.Get(forced ? "maint.type_forced" : "maint.type_scheduled");
        var dateString = DateTime.Now.ToString("MM-dd-yyyy HH:mm:ss");
        
        terminal.WriteLine(Loc.Get("maint.type", maintenanceType), "yellow");
        terminal.WriteLine(Loc.Get("maint.datetime", dateString), "white");
        terminal.WriteLine(Loc.Get("maint.last_maint", lastMaintenanceDate.ToString("MM-dd-yyyy")), "gray");
        terminal.WriteLine("", "white");
        terminal.WriteLine(Loc.Get("maint.injections"), "red");
        terminal.WriteLine("", "white");
        
        await Pacing.Wait(1000);
    }
    
    /// <summary>
    /// Load maintenance configuration from game config
    /// Pascal: Configuration loading from USURPER.CFG
    /// </summary>
    private MaintenanceConfig LoadMaintenanceConfiguration()
    {
        // In a real implementation, this would load from the actual config file
        // For now, using Pascal default values
        return new MaintenanceConfig
        {
            DungeonFights = GameConfig.DefaultDungeonFights,
            PlayerFights = GameConfig.DefaultPlayerFights,
            TeamFights = GameConfig.DefaultTeamFights,
            InactivityDays = GameConfig.DefaultInactivityDays,
            ResurrectionAllowed = true,
            MaxTime = 999
        };
    }
    
    /// <summary>
    /// Process all players for daily maintenance
    /// Pascal: Main player processing loop in MAINT.PAS
    /// </summary>
    private async Task ProcessAllPlayers(MaintenanceConfig config, bool silent = true)
    {
        if (!silent)
            terminal.WriteLine(Loc.Get("maint.processing_players"), "white");

        // In a real implementation, this would iterate through all player files
        // For now, process the current player if available
        var gameEngine = GameEngine.Instance;
        if (gameEngine?.CurrentPlayer != null)
        {
            await ProcessPlayerDailyMaintenance(gameEngine.CurrentPlayer, config, silent);
        }

        if (!silent)
        {
            terminal.WriteLine(Loc.Get("maint.player_complete"), "green");
            await Pacing.Wait(500);
        }
    }
    
    /// <summary>
    /// Process individual player daily maintenance
    /// Pascal: Player processing section in MAINT.PAS lines 335-400
    /// </summary>
    private async Task ProcessPlayerDailyMaintenance(Character player, MaintenanceConfig config, bool silent = true)
    {
        // 1.3.10 (P14): the alive bonus counter is gone; nothing ever paid it out.

        // NPC team daily wages (v0.30.9). 1.3.10 (D1): online, each player pays at their own daily reset
        // (DailySystemManager), so this shared pass, which runs once per server day, charges no wages there.
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
            await ProcessTeamWages(player, WriteIfNotSilent);

        // Class-specific daily processing
        await ProcessClassSpecificMaintenance(player, config);

        // Reset daily parameters (Pascal: "resetting all kinds of daily parameters")
        ResetDailyParameters(player, config);
        
        // Online and BBS characters already handle these at their own day boundary.
        if (!UsesPersonalDeedAndPotionReset)
        {
            ResetDailyDeeds(player);
            ProcessHealingSpoilage(player);
        }
        
        // Birthday processing
        await ProcessPlayerBirthday(player);

        // Relationship/Jealousy processing
        await ProcessJealousyConsequences(player);
    }

    /// <summary>
    /// Process jealousy consequences for player's romantic relationships
    /// </summary>
    private async Task ProcessJealousyConsequences(Character player)
    {
        var romanceTracker = RomanceTracker.Instance;
        if (romanceTracker == null) return;

        var messages = romanceTracker.ProcessJealousyConsequences(player);

        if (messages.Count > 0)
        {
            foreach (var message in messages)
            {
                WriteIfNotSilent($"  {message}", "red");
            }

            if (!silentMode)
            {
                await Pacing.Wait(1000);
            }
        }
    }
    
    /// <summary>
    /// Process daily NPC team wages - deduct gold for each NPC on the player's team.
    /// Team members stay when the player can only pay part of their wages.
    /// 1.3.10 (D1): static, so the online daily reset charges each player at that player's own reset;
    /// The offline pass prints here. Online, the next menu shows the receipt on the paying character.
    /// </summary>
    internal static async Task ProcessTeamWages(Character player, Action<string, string>? write = null)
    {
        void WriteIfNotSilent(string text, string color) => write?.Invoke(text, color);

        if (string.IsNullOrEmpty(player.Team)) return;

        var allNPCs = NPCSpawnSystem.Instance?.ActiveNPCs;
        if (allNPCs == null) return;

        var teamNPCs = allNPCs.Where(n => n.Team == player.Team && n.IsAlive && !n.IsDead).ToList();
        if (teamNPCs.Count == 0) return;

        long totalWages = 0;
        foreach (var npc in teamNPCs)
            totalWages += TeamSystem.GetDailyWage(npc);

        if (totalWages <= 0) return;

        long beforeWages = player.Gold;
        if (player.Gold >= totalWages)
        {
            // Pay all wages
            player.Gold -= totalWages;
            player.Statistics?.RecordGoldSpent(totalWages);
            WriteIfNotSilent($"  {Loc.Get("maint.team_wages_paid", $"{totalWages:N0}", teamNPCs.Count)}", "yellow");

            // Clear all unpaid days since we paid in full
            player.UnpaidWageDays?.Clear();
        }
        else
        {
            // Can't afford full wages
            long partialPay = player.Gold;
            player.Gold = 0;
            if (partialPay > 0)
                player.Statistics?.RecordGoldSpent(partialPay);

            WriteIfNotSilent($"  {Loc.Get("maint.team_wages_short", $"{totalWages:N0}", $"{partialPay:N0}")}", "red");

            // Track unpaid days per NPC and check for departures
            var npcsToRemove = new List<NPC>();
            foreach (var npc in teamNPCs)
            {
                string npcKey = npc.Name2 ?? npc.DisplayName;
                player.UnpaidWageDays ??= new Dictionary<string, int>();

                if (!player.UnpaidWageDays.ContainsKey(npcKey))
                    player.UnpaidWageDays[npcKey] = 0;

                player.UnpaidWageDays[npcKey]++;

                // NPCs on player teams never leave for unpaid wages — loyalty is permanent
                // (wages system was causing frustration for players who spent time levelling NPCs)
                // if (player.UnpaidWageDays[npcKey] >= GameConfig.MaxUnpaidWageDays)
                // {
                //     npcsToRemove.Add(npc);
                // }
            }

            // Process NPC departures
            foreach (var npc in npcsToRemove)
            {
                string npcKey = npc.Name2 ?? npc.DisplayName;
                npc.Team = "";
                npc.TeamPW = "";
                player.UnpaidWageDays?.Remove(npcKey);

                WriteIfNotSilent($"  {Loc.Get("maint.npc_left_unpaid", npc.DisplayName)}", "bright_red");

                // Send mail to player explaining why they left (v1.2.5: in the player's language)
                if (OnlineStateManager.Instance != null)
                {
                    string mailMessage = TeamDepartureMail(RecipientLanguage(player), npc.DisplayName, GameConfig.MaxUnpaidWageDays);
                    await OnlineStateManager.Instance.SendMessage(player.Name2 ?? "", "team_departure", mailMessage);
                }

                // Also post to news (in the writer's language, as other news)
                NewsSystem.Instance?.Newsy(true, Loc.Get("maint.news_quit_unpaid", npc.DisplayName, player.DisplayName));
            }
        }

        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            var receipt = new TeamWageReceipt(teamNPCs.Count, totalWages, beforeWages - player.Gold, player.Gold);
            player.PendingWageReceipts = [.. player.PendingWageReceipts ?? [], receipt];
        }
    }

    /// <summary>
    /// Process class-specific daily maintenance
    /// Pascal: Class-specific processing in MAINT.PAS
    /// </summary>
    private Task ProcessClassSpecificMaintenance(Character player, MaintenanceConfig config)
    {
        switch (player.Class)
        {
            case CharacterClass.Bard:
                // Reset bard songs (Pascal: bard song reset)
                player.BardSongsLeft = GameConfig.DefaultBardSongs;
                WriteIfNotSilent($"  {Loc.Get("maint.bard_songs", player.Name2)}", "cyan");
                break;
                
            case CharacterClass.Assassin:
                // Assassins get extra thief attempts (Pascal: assassin bonus)
                player.Thiefs += GameConfig.AssassinThiefBonus;
                WriteIfNotSilent($"  {Loc.Get("maint.assassin_bonus", player.Name2)}", "yellow");
                break;
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Reset daily parameters for all players
    /// Pascal: Daily parameter reset section in MAINT.PAS
    /// </summary>
    private void ResetDailyParameters(Character player, MaintenanceConfig config)
    {
        // Reset daily attempts and limits (Pascal values)
        player.Fights = config.DungeonFights;           // Dungeon fights
        player.PFights = config.PlayerFights;           // Player fights
        player.TFights = config.TeamFights;             // Team fights
        player.Thiefs = GameConfig.DefaultThiefAttempts; // Thief attempts
        player.Brawls = GameConfig.DefaultBrawls;        // Brawl attempts
        player.Assa = GameConfig.DefaultAssassinAttempts; // Assassin attempts
        
        // Reset special daily activities
        player.UmanBearTries = 0;                       // Bear wrestling attempts
        player.Massage = 0;                             // Massage sessions
        player.WellWish = false;                        // Well wishing
        player.Allowed = true;                          // Player allowed to play
        
        // Reset location-specific daily limits
        player.GymSessions = (byte)GameConfig.ModDefaultGymSessions;
        player.DrinkslLeft = GameConfig.ModDefaultDrinksAtOrbs;
        player.IntimacyActs = GameConfig.ModDefaultIntimacyActs;
        player.Wrestlings = (byte)GameConfig.ModDefaultMaxWrestlings;
        player.PrisonEscapes = GameConfig.DefaultPrisonEscapeAttempts;
        player.PickPocketAttempts = GameConfig.ModDefaultPickPocketAttempts;
        player.BankRobberyAttempts = GameConfig.DefaultBankRobberyAttempts;
        
        // Reset shop haggling attempts (Pascal: daily haggling reset)
        player.WeapHag = 3;
        player.ArmHag = 3;
        player.WeaponShopBarredUntilDay = 0;
        player.ArmorShopBarredUntilDay = 0;
        player.MagicHag = 3;
        player.MagicShopBarredUntilDay = 0;

        // Reset real-world-date daily tracking (online mode persistence)
        player.SethFightsToday = 0;
        player.ArmWrestlesToday = 0;
        player.RoyQuestsToday = 0;
        player.LastPrayerRealDate = DateTime.MinValue;
        player.LastInnerSanctumRealDate = DateTime.MinValue;
        player.LastBindingOfSoulsRealDate = DateTime.MinValue;
    }
    
    /// <summary>
    /// Process healing potion spoilage
    /// Pascal: Healing potion spoilage in MAINT.PAS lines 937-980
    /// </summary>
    internal void ProcessHealingSpoilage(Character player)
    {
        int spoiled = SpoilExcessPotions(player);
        if (spoiled > 0)
            WriteIfNotSilent($"  {Loc.Get("maint.potions_spoiled", player.Name2, spoiled)}", "yellow");
    }

    internal static bool UsesPersonalDeedAndPotionReset =>
        UsurperRemake.BBS.DoorMode.IsOnlineMode || UsurperRemake.BBS.DoorMode.IsInDoorMode;

    internal static void ResetDailyDeeds(Character player)
    {
        player.DarkNr = GameConfig.DailyDarknessReset;
        player.ChivNr = GameConfig.DailyChivalryReset;
    }

    internal static int SpoilExcessPotions(Character player)
    {
        var maxHealing = GameConfig.MaxHealingPotions;
        var extraHealing = player.Healing - maxHealing;
        
        if (extraHealing >= GameConfig.MinHealingSpoilage)
        {
            var spoiled = (int)(extraHealing * GameConfig.HealingSpoilageRate);
            player.Healing -= spoiled;
            
            // Send mail notification (Pascal: spoilage mail), v1.2.5: in the recipient's language
            using (Loc.RenderLanguage(RecipientLanguage(player)))
                MailSystem.SendSystemMail(player.Name2, Loc.Get("maint.mail_potions_subject"),
                    Loc.Get("maint.mail_potions_line1"),
                    Loc.Get("maint.mail_potions_line2", spoiled));
            return spoiled;
        }
        return 0;
    }
    
    /// <summary>
    /// Process player birthday events
    /// Pascal: Birthday processing in MAIL.PAS
    /// </summary>
    private Task ProcessPlayerBirthday(Character player)
    {
        // Simple birthday check (in real implementation, would track actual dates)
        if (random.Next(365) == 0) // 1 in 365 chance for birthday
        {
            player.Age++;
            WriteIfNotSilent($"  {Loc.Get("maint.birthday_row", player.Name2, player.Age)}", "bright_yellow");

            // Send birthday mail with gift options (Pascal: birthday mail system), in the recipient's language
            using (Loc.RenderLanguage(RecipientLanguage(player)))
                MailSystem.SendBirthdayMail(player.Name2, player.Age);
        }
        return Task.CompletedTask;
    }
    
    /// <summary>
    /// Process royal system daily maintenance
    /// Pascal: King system maintenance in MAINT.PAS lines 1108-1180
    /// </summary>
    private async Task ProcessRoyalSystem(MaintenanceConfig config)
    {
        WriteIfNotSilent(Loc.Get("maint.royal_processing"), "white");

        // Load king data (in real implementation, would load from king file)
        var gameEngine = GameEngine.Instance;
        if (gameEngine?.CurrentPlayer?.King != null)
        {
            var king = gameEngine.CurrentPlayer;

            // Reset daily royal limits (Pascal: king daily resets)
            king.PrisonsLeft = GameConfig.DailyPrisonSentences;
            king.ExecuteLeft = GameConfig.DailyExecutions;
            king.QuestsLeft = GameConfig.DefaultMaxNewQuests;
            king.MarryActions = GameConfig.DefaultMarryActions;
            king.WolfFeed = GameConfig.DefaultWolfFeeding;
            king.RoyalAdoptions = GameConfig.DefaultRoyalAdoptions;

            // Increment days in power
            king.DaysInPower++;

            WriteIfNotSilent($"  {Loc.Get("maint.royal_limits_reset")}", "cyan");
            WriteIfNotSilent($"  {Loc.Get("maint.days_in_power", king.DaysInPower)}", "white");
        }

        WriteIfNotSilent(Loc.Get("maint.royal_complete"), "green");
        if (!silentMode)
            await Pacing.Wait(500);
    }
    
    /// <summary>
    /// Process economic systems maintenance
    /// Pascal: Economic maintenance in MAINT.PAS
    /// </summary>
    private async Task ProcessEconomicSystems(MaintenanceConfig config)
    {
        WriteIfNotSilent(Loc.Get("maint.economy_processing"), "white");

        // 1.3.10 (P10): no bank interest here; the bank pays its stated daily rate in BankLocation.ProcessDailyMaintenance.

        // Safe value reset (Pascal: Safe_Reset)
        ProcessSafeReset();

        // 1.3.10 (P14): the town pot is gone; it only printed a line.

        WriteIfNotSilent(Loc.Get("maint.economy_complete"), "green");
        if (!silentMode)
            await Pacing.Wait(500);
    }

    /// <summary>
    /// Reset bank safe values
    /// Pascal: Safe_Reset procedure
    /// </summary>
    private void ProcessSafeReset()
    {
        // Bank safe reset logic (Pascal implementation)
        WriteIfNotSilent($"  {Loc.Get("maint.bank_safes_reset")}", "cyan");
    }
    
    /// <summary>
    /// Clean up inactive players and systems
    /// Pascal: Cleanup routines in MAINT.PAS
    /// </summary>
    private async Task CleanupSystems(MaintenanceConfig config)
    {
        WriteIfNotSilent(Loc.Get("maint.cleanup_running"), "white");

        // Clean up inactive players
        await CleanupInactivePlayers(config);

        // Clean up bounty lists
        await CleanupBountyLists();

        // Clean up royal guard
        await CleanupRoyalGuard();

        WriteIfNotSilent(Loc.Get("maint.cleanup_complete"), "green");
        if (!silentMode)
            await Pacing.Wait(500);
    }
    
    /// <summary>
    /// Clean up inactive players
    /// Pascal: Inactive player deletion in MAINT.PAS
    /// </summary>
    private Task CleanupInactivePlayers(MaintenanceConfig config)
    {
        WriteIfNotSilent($"  {Loc.Get("maint.inactive_checked")}", "cyan");
        return Task.CompletedTask;
    }

    private Task CleanupBountyLists()
    {
        WriteIfNotSilent($"  {Loc.Get("maint.bounty_updated")}", "cyan");
        return Task.CompletedTask;
    }

    private Task CleanupRoyalGuard()
    {
        WriteIfNotSilent($"  {Loc.Get("maint.guard_validated")}", "cyan");
        return Task.CompletedTask;
    }
    
    /// <summary>
    /// Update system records and statistics
    /// Pascal: System record updates
    /// </summary>
    private async Task UpdateSystemRecords()
    {
        WriteIfNotSilent(Loc.Get("maint.records_updating"), "white");

        // Update various system records
        WriteIfNotSilent($"  {Loc.Get("maint.stats_updated")}", "cyan");
        WriteIfNotSilent($"  {Loc.Get("maint.records_updated")}", "cyan");
        WriteIfNotSilent($"  {Loc.Get("maint.news_updated")}", "cyan");

        if (!silentMode)
            await Pacing.Wait(500);
    }
    
    /// <summary>
    /// Display maintenance completion message
    /// Pascal: Maintenance completion in MAINT.PAS
    /// </summary>
    private async Task DisplayMaintenanceCompletion()
    {
        terminal.WriteLine("", "white");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("═══════════════════════════════════════", "bright_green");
        terminal.WriteLine("    " + Loc.Get("maint.all_done"), "bright_green");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("═══════════════════════════════════════", "bright_green");
        terminal.WriteLine("", "white");
        terminal.WriteLine(Loc.Get("maint.completed"), "green");
        terminal.WriteLine(Loc.Get("maint.next_maint", DateTime.Now.AddDays(1).ToString("MM-dd-yyyy")), "gray");
        terminal.WriteLine("", "white");
        
        await Pacing.Wait(2000);
    }
    
    /// <summary>
    /// Create maintenance flag file
    /// Pascal: Create_Maint_Flag procedure
    /// </summary>
    private void CreateMaintenanceFlag()
    {
        var flagPath = Path.Combine(GameEngine.DataPath, GameConfig.MaintenanceFlagFile);
        
        try
        {
            File.WriteAllText(flagPath, 
                $"Usurper Maintenance\n" +
                $"Started: {DateTime.Now}\n" +
                $"Node: LOCAL\n" +
                $"This file prevents multiple maintenance sessions.");
        }
        catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SYSTEM", $"Swallowed exception: {ex.Message}");
            }
    }
    
    /// <summary>
    /// Remove maintenance flag file
    /// Pascal: Remove maintenance flag
    /// </summary>
    private void RemoveMaintenanceFlag()
    {
        var flagPath = Path.Combine(GameEngine.DataPath, GameConfig.MaintenanceFlagFile);
        
        try
        {
            if (File.Exists(flagPath))
            {
                File.Delete(flagPath);
            }
        }
        catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SYSTEM", $"Swallowed exception: {ex.Message}");
            }
    }
    
    /// <summary>
    /// Load last maintenance date from file
    /// Pascal: Date file handling
    /// </summary>
    private void LoadMaintenanceDate()
    {
        var datePath = Path.Combine(GameEngine.DataPath, GameConfig.MaintenanceDateFile);

        try
        {
            if (File.Exists(datePath))
            {
                var dateString = File.ReadAllText(datePath).Trim();
                if (DateTime.TryParse(dateString, out var date))
                {
                    lastMaintenanceDate = date;
                    return;
                }
            }
        }
        catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SYSTEM", $"Swallowed exception: {ex.Message}");
            }

        // Default to yesterday to trigger maintenance
        lastMaintenanceDate = DateTime.Now.AddDays(-1);
    }

    /// <summary>
    /// Save maintenance completion date
    /// Pascal: Date file update
    /// </summary>
    private void SaveMaintenanceDate()
    {
        // In online mode, maintenance is handled by the world sim — skip file operations
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            lastMaintenanceDate = DateTime.Now;
            return;
        }

        var datePath = Path.Combine(GameEngine.DataPath, GameConfig.MaintenanceDateFile);

        try
        {
            var dir = Path.GetDirectoryName(datePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            lastMaintenanceDate = DateTime.Now;
            File.WriteAllText(datePath, lastMaintenanceDate.ToString("yyyy-MM-dd"));
        }
        catch (Exception ex)
            {
                DebugLogger.Instance.Log(DebugLogger.LogLevel.Debug, "SYSTEM", $"Swallowed exception: {ex.Message}");
            }
    }
}

/// <summary>
/// Maintenance configuration structure
/// Pascal: Configuration values from USURPER.CFG
/// </summary>
public class MaintenanceConfig
{
    public int DungeonFights { get; set; }
    public int PlayerFights { get; set; }
    public int TeamFights { get; set; }
    public int InactivityDays { get; set; }
    public bool ResurrectionAllowed { get; set; }
    public int MaxTime { get; set; }
} 
