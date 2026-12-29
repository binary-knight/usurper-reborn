using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.Locations;
using UsurperRemake.Data;
using UsurperRemake.UI;
using UsurperRemake.BBS;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// Base location class for all game locations
/// Based on Pascal location system from ONLINE.PAS
/// </summary>
public abstract class BaseLocation
{
    public GameLocation LocationId { get; protected set; }
    public string Name { get; protected set; } = "";
    public string Description { get; protected set; } = "";
    public List<GameLocation> PossibleExits { get; protected set; } = new();
    public List<NPC> LocationNPCs { get; protected set; } = new();
    public List<string> LocationActions { get; protected set; } = new();

    // Pascal compatibility
    public bool RefreshRequired { get; set; } = true;

    protected TerminalEmulator terminal = null!;
    protected Character currentPlayer = null!;

    // NPC approach tracking - prevents spam from same NPC
    private static readonly Dictionary<string, int> _lastApproachedTurn = new();
    private const int MinTurnsBetweenApproaches = 10;

    /// <summary>When true, the next loop iteration skips DisplayLocation() redraw. Used for chat commands.</summary>
    protected bool _skipNextRedraw;

    /// <summary>MUD streaming mode: true after the location banner has been shown once on entry.
    /// Prevents full-screen redraws on every loop iteration so output flows like a real MUD.</summary>
    private bool _locationEntryDisplayed = false;

    /// <summary>
    /// Signal that DisplayLocation() should run on the next loop iteration.
    /// Use in MUD streaming mode when content changes substantially (e.g. dungeon room navigation,
    /// floor changes, or returning from a sub-menu that changed the view).
    /// </summary>
    protected void RequestRedisplay() => _locationEntryDisplayed = false;

    // Companion death trigger tracking — once per game day
    private static int _lastCompanionDeathCheckDay = -1;

    // World boss notification tracking — static so it persists across location changes

    // Ambient message state (MUD mode only)
    private DateTime _lastAmbientTime = DateTime.MinValue;
    private int _ambientIndex = 0;
    private static readonly Random _ambientRng = new();

    // Co-presence cache: other online players at this location (MUD mode only, 15s TTL)
    private List<UsurperRemake.Systems.OnlinePlayerInfo> _coPresenceCache = new();
    private DateTime _coPresenceCacheTime = DateTime.MinValue;

    /// <summary>
    /// The online players shown in the cached "Also here" line: those whose presence row names
    /// this location, leaving out the viewer by online key. 1.2.4: it compared the shown name
    /// with Name2, which missed a viewer whose shown name carries a family name. The keys are the
    /// session's online_players key (the alt key after an alt switch) and the account username.
    /// Nothing is shown at a location without co-presence (the Dungeons, Home).
    /// </summary>
    internal static List<UsurperRemake.Systems.OnlinePlayerInfo> CoPresenceOthers(
        IEnumerable<UsurperRemake.Systems.OnlinePlayerInfo> online, GameLocation locationId, string locationName,
        params string?[] viewerKeys)
    {
        if (!UsurperRemake.Server.RoomRegistry.ShowsCoPresence(locationId))
            return new List<UsurperRemake.Systems.OnlinePlayerInfo>();
        return online
            .Where(p => p.Location == locationName
                && !viewerKeys.Any(k => !string.IsNullOrEmpty(k) && string.Equals(p.Username, k, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    // v0.57.21: GMCP last-emitted vitals for delta detection. Per-instance because
    // each location has its own loop; resets implicitly on location change.
    /// <summary>
    /// v0.57.21: emit GMCP Char.Vitals if any tracked stat changed since last emit.
    /// v0.60.3: hoisted to GmcpBridge so combat and other non-LocationLoop flows can
    /// share the same delta tracking via SessionContext-scoped state.
    /// </summary>
    private void EmitGmcpVitals(Character player)
        => UsurperRemake.Server.GmcpBridge.EmitVitalsIfChanged(player);

    /// <summary>
    /// Emit GMCP Char.Status if gold, bank, XP or level changed since last emit.
    /// Mirrors the EmitGmcpVitals pattern — called on every loop iteration so any
    /// in-location transaction (shop purchase, bank deposit, quest reward, etc.)
    /// is reflected in the MUD client's status display within one loop tick.
    /// </summary>
    private void EmitGmcpStatus(Character player)
        => UsurperRemake.Server.GmcpBridge.EmitStatusIfChanged(player);

    /// <summary>
    /// True when this session should use compact BBS menus (80x24 terminal).
    /// Covers both single-player BBS door mode and MUD server BBS connections.
    /// </summary>
    /// <summary>
    /// v1.2.5: the first item of each page of a shop list. Off BBS a page is perPage items, as before; on a BBS
    /// screen a page also stops before its rows (a wrapped row counts its lines) pass lineBudget, so the page
    /// fits 24 lines. A page always holds at least one item.
    /// </summary>
    internal static List<int> PageStarts(IReadOnlyList<int> rowLines, int perPage, int? lineBudget)
    {
        var starts = new List<int>();
        int i = 0;
        while (i < rowLines.Count)
        {
            starts.Add(i);
            int used = 0, start = i;
            while (i < rowLines.Count && i - start < perPage
                   && (i == start || lineBudget == null || used + rowLines[i] <= lineBudget.Value))
            {
                used += rowLines[i];
                i++;
            }
        }
        if (starts.Count == 0) starts.Add(0);
        return starts;
    }

    /// <summary>v1.2.5: the rows a BBS shop list may use: 23 lines less what is above the list (rows already
    /// written, the page line, a blank, the header and divider) and below it (a blank, the menu, a blank, the prompt).</summary>
    internal static int? ShopLineBudget(TerminalEmulator term) =>
        IsBBSSession ? Math.Max(5, 23 - (term.RowsSinceClear + 4) - 4) : null;

    /// <summary>
    /// v1.2.5: an item's class restriction as short class names ("War/Pal"), in the reader's language. Display
    /// only: what a class may use is read from Equipment.ClassRestrictions (the enum), never from this text.
    /// </summary>
    internal static string ClassRestrictionTag(Equipment item)
    {
        if (item.ClassRestrictions == null || item.ClassRestrictions.Count == 0)
            return "";
        return string.Join("/", item.ClassRestrictions.Select(c => Loc.Get($"class_short.{c.ToString().ToLowerInvariant()}")));
    }

    /// <summary>v1.2.5: a weapon type for the shop's type column, in the reader's language (display only;
    /// the stored and matched value is Equipment.WeaponType).</summary>
    internal static string WeaponTypeLabel(WeaponType type) =>
        type == WeaponType.None ? "" : Loc.Get($"weapon_type.{type.ToString().ToLowerInvariant()}");

    protected static bool IsBBSSession
    {
        get
        {
            if (GameConfig.CompactMode) return true;
            if (DoorMode.IsInDoorMode) return true;
            var ctx = UsurperRemake.Server.SessionContext.Current;
            return ctx?.ConnectionType == "BBS";
        }
    }

    public BaseLocation(GameLocation locationId, string name, string description)
    {
        LocationId = locationId;
        Name = name;
        Description = description;
        SetupLocation();
    }

    /// <summary>
    /// Returns the current player. Shadows the global LegacyUI.GetCurrentPlayer() nullable version
    /// since we always have a valid player when inside a location.
    /// </summary>
    protected Character GetCurrentPlayer() => currentPlayer ?? GameEngine.Instance.CurrentPlayer;

    /// <summary>
    /// Localized Loc.Get("ui.your_choice") prompt. Use instead of terminal.GetInput(Loc.Get("ui.your_choice")).
    /// </summary>
    protected static string GetOrientationLabel(SexualOrientation orientation) => orientation switch
    {
        SexualOrientation.Straight => Loc.Get("base.orientation_straight"),
        SexualOrientation.Gay => Loc.Get("base.orientation_gay"),
        SexualOrientation.Bisexual => Loc.Get("base.orientation_bisexual"),
        SexualOrientation.Asexual => Loc.Get("base.orientation_asexual"),
        _ => Loc.Get("base.orientation_straight")
    };

    protected async Task<string> GetChoice()
    {
        return await terminal.GetInput(Loc.Get("ui.your_choice"));
    }

    /// <summary>
    /// Setup location-specific data (exits, NPCs, actions)
    /// </summary>
    protected virtual void SetupLocation()
    {
        // Override in derived classes
    }

    /// <summary>
    /// Enter the location - main entry point
    /// </summary>
    public virtual async Task EnterLocation(Character player, TerminalEmulator term)
    {
        currentPlayer = player;
        terminal = term;

        // Log location entry
        UsurperRemake.Systems.DebugLogger.Instance.LogInfo("LOCATION", $"Entered {Name} (ID: {LocationId})");

        // Update player location
        player.Location = (int)LocationId;
        player.CurrentLocation = Name;

        // Clear Safe House protection when player moves to any location
        if (player.SafeHouseResting)
            player.SafeHouseResting = false;

        // Update online presence with current location
        if (UsurperRemake.Systems.OnlineStateManager.IsActive)
            UsurperRemake.Systems.OnlineStateManager.Instance!.UpdateLocation(Name);

        // Track location visit statistics
        player.Statistics?.RecordLocationVisit(Name);

        // v0.62.x Phase 4 (Mercenary board): tick VisitLocation-objective merc contracts that
        // target this location (e.g. shadows_fence_run -> "DarkAlley", shadows_jailbreak -> "Prison").
        // Match is case-insensitive on the GameLocation enum string; safe to call on every entry.
        QuestSystem.OnLocationVisited(player, LocationId);

        // Sync player King/CTurf state with world state (catches background sim changes)
        SyncPlayerWorldState(player);

        // Immortal players are locked to the Pantheon (v0.46.0)
        if (player.IsImmortal && LocationId != GameLocation.Pantheon)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine("");
            terminal.WriteLine($"  {Loc.Get("base.immortal_locked")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            throw new LocationExitException(GameLocation.Pantheon);
        }

        // Check if this establishment has been closed by royal decree
        if (IsClosedByRoyalDecree())
        {
            var king = CastleLocation.GetCurrentKing();
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine($"  {Loc.Get("base.establishment_closed")}");
            terminal.SetColor("gray");
            if (king != null)
                terminal.WriteLine($"  {Loc.Get("base.establishment_closed_by", king.GetTitle(), king.Name)}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            throw new LocationExitException(GameLocation.MainStreet);
        }

        // MUD mode: show other players at this location. Skipped in the Dungeons (each player
        // explores their own floors) and at private locations such as Home.
        if (UsurperRemake.Server.SessionContext.IsActive && UsurperRemake.Server.RoomRegistry.Instance != null
            && UsurperRemake.Server.RoomRegistry.ShowsCoPresence(LocationId))
        {
            var otherPlayers = UsurperRemake.Server.RoomRegistry.Instance.GetPlayerNamesAt(LocationId, UsurperRemake.Server.SessionContext.Current?.Username);
            if (otherPlayers.Count > 0)
            {
                term.SetColor("cyan");
                term.WriteLine($"  {Loc.Get("base.also_here")}: {string.Join(", ", otherPlayers)}");
                term.SetColor("white");
            }
        }

        // v0.64.1 Brain v2 Slice 13b: surface NPCs whose top strategic goal
        // targets the current player. Slice 13 made NPCs physically steer
        // toward their target's location, but the player saw no signal --
        // just the NPC's name in a generic "also here" list. This emits a
        // tone-keyed line so a hunted player gets the warning, a courted
        // player gets the openness, etc. Pure mechanical read of state
        // already populated by Slice 13
        WriteTargetingNPCNotifications(player, term);

        // Check for achievements on location entry (catches non-combat achievements)
        AchievementSystem.CheckAchievements(player);
        await AchievementSystem.ShowPendingNotifications(term, player);

        // Show any pending game notifications (team events, etc.)
        await ShowPendingGameNotifications(term);

        // Player reputation whisper effect (v0.42.0 - Social Emergence)
        await CheckReputationWhispers(player, term);

        // Ensure NPCs are initialized (safety check)
        if (NPCSpawnSystem.Instance.ActiveNPCs.Count == 0)
        {
            await NPCSpawnSystem.Instance.InitializeClassicNPCs();
        }

        // Check for guard defense alert - player may be a royal guard who needs to defend!
        await CheckGuardDefenseAlert();

        // Main location loop
        await LocationLoop();
    }

    internal static bool ShowWageReceipt(Character player, TerminalEmulator term)
    {
        if (player.PendingWageReceipts is not { } receipts) return false;
        foreach (var receipt in receipts)
        {
            string line = Loc.GetIn(MaintenanceSystem.RecipientLanguage(player), "maint.wage_receipt",
                receipt.Hires, receipt.Due.ToString("N0"), receipt.Paid.ToString("N0"), receipt.Remaining.ToString("N0"));
            UIHelper.WriteRow(term, line, "yellow");
        }
        player.PendingWageReceipts = null;
        return receipts.Length > 0;
    }

    /// <summary>
    /// Show any pending game notifications (team events, important world events, etc.)
    /// </summary>
    private async Task ShowPendingGameNotifications(TerminalEmulator term)
    {
        if (GameEngine.PendingNotifications.Count == 0) return;

        var notifications = new List<string>();
        while (GameEngine.PendingNotifications.Count > 0)
        {
            notifications.Add(GameEngine.PendingNotifications.Dequeue());
        }

        term.WriteLine("");
        WriteBoxHeader(Loc.Get("base.important_news"), "bright_yellow");
        term.WriteLine("");

        foreach (var notification in notifications)
        {
            term.SetColor("white");
            term.WriteLine($"  {notification}");
        }

        term.WriteLine("");

        await term.PressAnyKey();
    }

    /// <summary>
    /// Sync player King and CTurf flags with actual world state.
    /// Background simulation can change the king or city control without updating the player directly.
    /// </summary>
    /// <summary>
    /// Map location types to king establishment keys for royal decree closures
    /// </summary>
    private static readonly Dictionary<Type, string> EstablishmentTypeMap = new()
    {
        { typeof(InnLocation), "Inn" },
        { typeof(WeaponShopLocation), "WeaponShop" },
        { typeof(ArmorShopLocation), "ArmorShop" },
        { typeof(BankLocation), "Bank" },
        { typeof(MagicShopLocation), "MagicShop" },
        { typeof(HealerLocation), "Healer" },
        { typeof(UsurperRemake.Locations.MarketplaceLocation), "AuctionHouse" },
        { typeof(UsurperRemake.Locations.ChurchLocation), "Church" },
    };

    /// <summary>
    /// Check if the king has closed this establishment by royal decree
    /// </summary>
    private bool IsClosedByRoyalDecree()
    {
        if (!EstablishmentTypeMap.TryGetValue(GetType(), out var estKey))
            return false; // Not a closeable establishment

        var king = CastleLocation.GetCurrentKing();
        if (king == null) return false;

        if (king.EstablishmentStatus.TryGetValue(estKey, out bool isOpen))
            return !isOpen;

        return false; // Not in dictionary = default open
    }

    private void SyncPlayerWorldState(Character player)
    {
        try
        {
            // Sync King flag: if player thinks they're king but they're not
            if (player.King)
            {
                var currentKing = CastleLocation.GetCurrentKing();
                if (currentKing == null || !currentKing.IsActive ||
                    (currentKing.Name != player.DisplayName && currentKing.Name != player.Name2))
                {
                    player.King = false;
                    player.RoyalMercenaries?.Clear(); // Dismiss bodyguards on dethronement
                    player.RecalculateStats(); // Remove Royal Authority HP bonus
                    string newRuler = currentKing?.Name ?? "nobody";

                    // Notify the player they lost the throne
                    var term = GameEngine.Instance?.Terminal;
                    if (term != null)
                    {
                        term.SetColor("bright_red");
                        term.WriteLine("");
                        if (!GameConfig.ScreenReaderMode)
                            term.WriteLine("═══════════════════════════════════════════════════════════");
                        term.WriteLine($"  {Loc.Get("base.deposed")}");
                        if (currentKing != null && currentKing.IsActive)
                            term.WriteLine($"  {Loc.Get("base.throne_belongs_to", currentKing.Name)}");
                        else
                            term.WriteLine($"  {Loc.Get("base.throne_vacant")}");
                        if (!GameConfig.ScreenReaderMode)
                            term.WriteLine("═══════════════════════════════════════════════════════════");
                        term.WriteLine("");
                        term.SetColor("white");
                    }
                }
            }

            // Sync CTurf flag: derive from whether NPC teammates actually hold turf
            if (!string.IsNullOrEmpty(player.Team))
            {
                var npcs = NPCSpawnSystem.Instance?.ActiveNPCs;
                bool teamHasTurf = npcs != null &&
                    npcs.Any(n => n.Team == player.Team && n.CTurf && n.IsAlive && !n.IsDead);
                if (player.CTurf != teamHasTurf)
                {
                    player.CTurf = teamHasTurf;
                }
            }
            else if (player.CTurf)
            {
                // Player has CTurf but no team — can't control city without a team
                player.CTurf = false;
            }
        }
        catch (Exception ex)
        {
            // Non-critical sync — don't break location entry
            DebugLogger.Instance.LogError("LOCATION", $"[SyncPlayerWorldState] World state sync failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Show subtle reputation whisper when player enters a location with NPCs who've heard about them (v0.42.0)
    /// </summary>
    // v0.64.1 Brain v2 Slice 13b: emit a line for each NPC at this location
    // whose top strategic goal names the current player as its target. Lines
    // are tone-keyed to goal type (Combat=hostile, Social=watchful or
    // welcoming depending on goal name, Personal=guarded, other=neutral).
    // populates Goal.TargetCharacter) + Slice 13 (steers NPC to target's
    // location). Skipped in single-player and BBS modes since strategic goals
    // are online-only. Failure is swallowed -- this is decoration.
    private void WriteTargetingNPCNotifications(Character player, TerminalEmulator term)
    {
        try
        {
            // populated for online Brain v2 NPCs. Reading goals out of band
            // is cheap, but the lines would never fire in single-player.
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode) return;

            string playerKey = player?.Name2 ?? player?.Name1 ?? player?.DisplayName ?? "";
            if (string.IsNullOrWhiteSpace(playerKey)) return;

            var npcsHere = NPCSpawnSystem.Instance?.ActiveNPCs?
                .Where(n => n != null && n.IsAlive && !n.IsDead && n.CurrentLocation == Name)
                .ToList();
            if (npcsHere == null || npcsHere.Count == 0) return;

            foreach (var npc in npcsHere)
            {
                var goal = npc.Brain?.Goals?.GetPriorityGoal();
                if (goal == null || string.IsNullOrWhiteSpace(goal.TargetCharacter)) continue;
                if (!string.Equals(goal.TargetCharacter.Trim(), playerKey.Trim(),
                    StringComparison.OrdinalIgnoreCase)) continue;

                string npcName = npc.Name2 ?? npc.Name1 ?? npc.Name ?? Loc.Get("base.someone");
                string color;
                string flavorKey;
                switch (goal.Type)
                {
                    case GoalType.Combat:
                        color = "red";
                        flavorKey = "base.target_npc_hostile";
                        break;
                    case GoalType.Social:
                        bool friendly = goal.Name.Contains("Reconcile", StringComparison.OrdinalIgnoreCase)
                                     || goal.Name.Contains("Protect", StringComparison.OrdinalIgnoreCase)
                                     || goal.Name.Contains("Friend", StringComparison.OrdinalIgnoreCase)
                                     || goal.Name.Contains("Court", StringComparison.OrdinalIgnoreCase)
                                     || goal.Name.Contains("Bond", StringComparison.OrdinalIgnoreCase);
                        color = friendly ? "bright_cyan" : "yellow";
                        flavorKey = friendly ? "base.target_npc_friendly" : "base.target_npc_watchful";
                        break;
                    case GoalType.Personal:
                        color = "gray";
                        flavorKey = "base.target_npc_guarded";
                        break;
                    default:
                        color = "gray";
                        flavorKey = "base.target_npc_neutral";
                        break;
                }

                term.SetColor(color);
                term.WriteLine($"  {Loc.Get(flavorKey, npcName)}");

                term.SetColor("white");
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogError("LOCATION",
                $"[WriteTargetingNPCNotifications] failed: {ex.Message}");
        }
    }

    private Task CheckReputationWhispers(Character player, TerminalEmulator term)
    {
        try
        {
            var playerName = player?.Name2 ?? player?.DisplayName ?? "";
            if (string.IsNullOrEmpty(playerName)) return Task.CompletedTask;

            // Find NPCs at this location who've heard about the player through gossip
            var npcsHere = NPCSpawnSystem.Instance.ActiveNPCs
                .Where(n => n.IsAlive && !n.IsDead && n.CurrentLocation == Name)
                .ToList();

            int gossipAwareCount = 0;
            float averageImpression = 0f;

            foreach (var npc in npcsHere)
            {
                var impression = npc.Brain?.Memory?.GetCharacterImpression(playerName) ?? 0f;
                if (Math.Abs(impression) > GameConfig.ReputationThresholdForReaction)
                {
                    // Check if they know about the player through gossip
                    var memories = npc.Brain?.Memory?.GetMemoriesAboutCharacter(playerName);
                    if (memories != null && memories.Any(m => m.Type == MemoryType.HeardGossip))
                    {
                        gossipAwareCount++;
                        averageImpression += impression;
                    }
                }
            }

            if (gossipAwareCount < 2) return Task.CompletedTask; // Need at least 2 NPCs whispering

            averageImpression /= gossipAwareCount;

            // Show the whisper message
            term.SetColor("gray");
            if (averageImpression < -0.3f)
                term.WriteLine($"  {Loc.Get("base.whisper_uneasy")}");
            else if (averageImpression > 0.3f)
                term.WriteLine($"  {Loc.Get("base.whisper_approving")}");
            else
                term.WriteLine($"  {Loc.Get("base.whisper_neutral")}");
            term.SetColor("white");
        }
        catch (Exception ex)
        {
            // Non-critical — don't let reputation whispers break location entry
            DebugLogger.Instance.LogError("LOCATION", $"[CheckReputationWhispers] Reputation whisper failed: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Check if player is a royal guard and the throne is under attack
    /// </summary>
    protected virtual async Task CheckGuardDefenseAlert()
    {
        try
        {
            var king = CastleLocation.GetCurrentKing();
            if (king?.ActiveDefenseEvent == null) return;
            if (king.ActiveDefenseEvent.PlayerNotified) return;

            // Check if current player is a royal guard
            var playerGuard = king.Guards.FirstOrDefault(g =>
                g.Name.Equals(currentPlayer.DisplayName, StringComparison.OrdinalIgnoreCase) ||
                g.Name.Equals(currentPlayer.Name2, StringComparison.OrdinalIgnoreCase));

            if (playerGuard == null) return;

            // Player is a guard - notify them!
            king.ActiveDefenseEvent.PlayerNotified = true;

            terminal.ClearScreen();
            terminal.WriteLine("");
            WriteBoxHeader(Loc.Get("base.castle_under_attack"), "bright_red");
            terminal.WriteLine("");

            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.guard_messenger"));
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine($"{king.ActiveDefenseEvent.ChallengerName} ({Loc.Get("base.guard_level")} {king.ActiveDefenseEvent.ChallengerLevel})");
            terminal.WriteLine(Loc.Get("base.guard_challenging", king.GetTitle(), king.Name));
            terminal.WriteLine("");

            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("base.guard_honor_bound"));
            terminal.WriteLine(Loc.Get("base.guard_rush_question"));
            terminal.WriteLine("");

            terminal.SetColor("yellow");
            terminal.Write(Loc.Get("base.guard_rush_prompt"));
            terminal.SetColor("white");

            if (await terminal.AskYesNoAsync(""))
            {
                king.ActiveDefenseEvent.PlayerResponded = true;
                terminal.SetColor("bright_green");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("base.guard_rush_castle"));
                terminal.WriteLine(Loc.Get("base.guard_loyalty_unquestioned"));
                await terminal.PressAnyKey();

                // v0.57.9 (spudman report: "got the message 'You cannot go to Royal
                // Castle from here'"). The previous code called
                // GameEngine.Instance.NavigateToLocation(Castle), which routes through
                // LocationManager.NavigateTo and gets gated on the navigationTable.
                // The table has no entries for Castle as a destination from anywhere
                // — the Castle is normally reached through OutsideCastle, not via
                // direct travel — so the navigation always failed and the alert
                // dead-ended. This is an emergency teleport, not a walk through the
                // city, so it shouldn't be subject to the walking-rules check. Use
                // LocationExitException, which the LocationManager catches and
                // routes through EnterLocation directly (same pattern used for
                // immortal-locked-to-Pantheon and royal-decree-establishment-closed).
                // If the player is already at the Castle (alert fired at Castle
                // entry), skip the throw — they're already where they need to be,
                // and re-entering Castle would just re-render the menu.
                if (LocationId != GameLocation.Castle)
                    throw new LocationExitException(GameLocation.Castle);
            }
            else
            {
                // Player refused - severe loyalty penalty (v1.1.13: one guarded court change on the stored guard;
                // the dismissal at low loyalty is in the same write)
                string guardName = playerGuard.Name;
                int loyaltyNow = playerGuard.Loyalty;
                bool stripped = false;
                bool penalised = await CastleLocation.CourtChangeAsync(court =>
                {
                    stripped = false;
                    var stored = court.Guards.FirstOrDefault(g => g.Name == guardName);
                    if (stored == null) return false;
                    stored.Loyalty = Math.Max(0, stored.Loyalty - 25);
                    loyaltyNow = stored.Loyalty;
                    if (stored.Loyalty <= 20)
                    {
                        court.Guards.Remove(stored);
                        stripped = true;
                    }
                    return true;
                });

                terminal.SetColor("red");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("base.guard_turn_away"));
                terminal.WriteLine(Loc.Get("base.guard_crown_remembers"));
                if (penalised)
                    terminal.WriteLine(Loc.Get("base.guard_loyalty_dropped", loyaltyNow));

                if (stripped)
                {
                    terminal.SetColor("bright_red");
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("base.guard_stripped"));
                    NewsSystem.Instance?.Newsy(true, Loc.Get("base.news_guard_dismissed", guardName));
                }

                await terminal.PressAnyKey();
            }
        }
        catch (LocationExitException)
        {
            // v0.57.11 fix for v0.57.10 regression: let the teleport propagate.
            // The v0.57.10 Royal Guard fix replaced the old
            // `NavigateToLocation(Castle)` call with
            // `throw new LocationExitException(GameLocation.Castle)` to bypass
            // the navigation-table walking-rules check. It worked for the
            // teleport logic but didn't account for this method's outer
            // `catch (Exception ex)` below, which was swallowing the
            // LocationExitException (it inherits from Exception) and logging
            // it as "King system guard check failed: Exiting to Castle" with
            // the player stuck at their original location. The teleport signal
            // needs to propagate up to LocationManager.EnterLocation's
            // dedicated catch handler to actually move the player. Re-throwing
            // here before the general catch sees it.
            throw;
        }
        catch (Exception ex)
        {
            // King system not available - ignore
            DebugLogger.Instance.LogError("LOCATION", $"[CheckGuardDefenseAlert] King system guard check failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Main location loop - handles display and user input
    /// </summary>
    protected virtual async Task LocationLoop()
    {
        bool exitLocation = false;

        // v1.2.0: a collapse already due on entry (a resumed save, a login after a fight that ended at
        // Mental 0) is carried out before the entry encounters, so no encounter fight is refused and then
        // scored as a loss. Afterwards Mental is 20 and nothing below can be refused.
        if (MentalSystem.CollapseDue(currentPlayer))
        {
            await HandleMentalCollapse();
            if (!currentPlayer.IsAlive || GameEngine.Instance.IsPermadeath) return;
        }

        // 1.3.19: a player under arrest meets the guards (the loop below) before anything else on this entry
        bool underArrest = currentPlayer.DaysInPrison > 0;

        // Check for encounters when first entering location
        bool entryEncounterShown = false;
        if (!underArrest && ShouldCheckForEncounters())
        {
            // Priority: consequence encounters (grudges, jealous spouses, throne challengers)
            var encounterResult = await StreetEncounterSystem.Instance
                .CheckForConsequenceEncounter(currentPlayer, LocationId, terminal);
            if (!encounterResult.EncounterOccurred)
                encounterResult = await StreetEncounterSystem.Instance.CheckForEncounter(
                    currentPlayer, LocationId, terminal);

            encounterResult.ReturnToTempleIfNeeded();
            entryEncounterShown = encounterResult.EncounterOccurred;
            if (entryEncounterShown && !currentPlayer.IsAlive)
                return;
        }

        // v1.2.5: the Mysterious Stranger's opening scene, once per character, at an entry with no other
        // scene before it; when it is shown, no other narrative scene or petition follows on this entry
        bool openingShown = !underArrest && await OpeningSequenceSystem.Instance.CheckOpeningSequenceTriggers(
            currentPlayer, LocationId, terminal, otherSceneShown: entryEncounterShown);

        if (!underArrest && !openingShown)
        {
            // Check for narrative encounters (Stranger, Town NPCs)
            await CheckNarrativeEncounters();

            // Check for NPC petitions (world-state-driven encounters)
            if (currentPlayer.IsAlive && NPCPetitionSystem.Instance != null)
                await NPCPetitionSystem.Instance.CheckForPetition(currentPlayer, LocationId, terminal);

            // 1.3.24: a scene of the location's own, when no street encounter came first
            if (currentPlayer.IsAlive && !entryEncounterShown)
                await ShowEntryScene();
        }

        // Reset on every location entry so the banner always shows once on arrival
        _locationEntryDisplayed = false;

        while (!exitLocation && currentPlayer.IsAlive) // No turn limit - continuous gameplay
        {
            // 1.2.0: a god boon update another session left pending (a player-god's reconfig,
            // domain or recruit) is applied here, in this player's own session
            GodBoonSystem.ApplyPendingBoonRecalc(currentPlayer);
            // v0.57.21: GMCP — push current vitals on every loop iteration. Bridge
            // checks SessionContext.GmcpEnabled internally, so this is a single
            // boolean check + early return for non-GMCP clients (web, SSH, BBS).
            // Mudlet/MUSHclient/TT++ users get live HP/MP/SP gauges via this stream.
            EmitGmcpVitals(currentPlayer);
            // Re-emit Char.Status whenever gold/bank/XP/level changed since the last
            // send. Covers every in-location transaction without touching the ~180
            // individual mutation sites scattered across location files.
            EmitGmcpStatus(currentPlayer);

            // Nightmare permadeath — save deleted, exit immediately
            if (GameEngine.Instance.IsPermadeath)
                return;

            // Royal arrest — if guards seized you mid-game, redirect to prison
            if (currentPlayer.DaysInPrison > 0 && !(this is PrisonLocation) && !(this is PrisonWalkLocation))
            {
                terminal.SetColor("bright_red");
                terminal.WriteLine("");
                terminal.WriteLine($"  {Loc.Get("base.royal_guards_surround")}");
                terminal.WriteLine($"  {Loc.Get("base.under_arrest")}");
                terminal.WriteLine("");
                await terminal.PressAnyKey();
                await NavigateToLocation(GameLocation.Prison);
                return;
            }

            // v1.1.15: Mental collapse at 0, checked between actions, so after the fight or event
            // that caused it and never mid-round. Not while jailed or locked to the Pantheon.
            if (MentalSystem.CollapseDue(currentPlayer))
            {
                await HandleMentalCollapse();
                if (!currentPlayer.IsAlive || GameEngine.Instance.IsPermadeath) return;
                continue;
            }

            // Auto-level-up check — catches ALL XP sources (combat, quests, seals, events, etc.)
            if (currentPlayer != null && currentPlayer.AI == CharacterAI.Human && currentPlayer.AutoLevelUp)
            {
                int levelsGained = LevelMasterLocation.CheckAutoLevelUp(currentPlayer);
                if (levelsGained > 0)
                {
                    ShowLocalLevelUp(currentPlayer, levelsGained);
                    await terminal.PressAnyKey();
                }
            }

            // v0.65.6 renewable resurrections: announce any pending decade life
            // grant. Checked OUTSIDE the levelsGained block because the level-up
            // may have happened on another code path (Level Master manual raise,
            // grouped dungeon combat) -- the grant itself was applied in
            // Character.RaiseLevel; only the message waits for a clean boundary.
            if (currentPlayer != null && currentPlayer.PendingResurrectionGrants > 0)
            {
                currentPlayer.PendingResurrectionGrants = 0;
                terminal.SetColor("bright_magenta");
                terminal.WriteLine($"  {Loc.Get("base.resurrection_granted", currentPlayer.Resurrections, Math.Max(1, currentPlayer.MaxResurrections))}");
                terminal.SetColor("white");
                terminal.WriteLine("");
            }

            // 1.3.24: the card of an achievement the level or the last act gave, before the next prompt
            await AchievementSystem.ShowPendingNotifications(terminal, currentPlayer);

            // v1.1.12: an awakening stage risen since the last menu, shown once at this clean boundary
            await AwakeningScreens.ShowPending(terminal, currentPlayer);

            // Show deferred daily reset banner at a clean display boundary
            // (instead of mid-shop or mid-interaction where PeriodicUpdate fires)
            if (DailySystemManager.Instance.PendingDailyResetDisplay)
            {
                DailySystemManager.Instance.PendingDailyResetDisplay = false;
                await DailySystemManager.Instance.DisplayDailyResetMessage();
            }

            // v1.2.4: a neglected spouse's letter sent at the daily reset, shown once here
            await MailSystem.ShowPendingSpouseLetters(terminal, currentPlayer);

            // Companion death triggers (once per game day)
            if (currentPlayer != null && CompanionSystem.Instance != null)
            {
                int gameDay = GameEngine.Instance?.SessionCurrentDay ?? 0;
                if (gameDay > _lastCompanionDeathCheckDay)
                {
                    _lastCompanionDeathCheckDay = gameDay;
                    var deathCheck = CompanionSystem.Instance.CheckDeathTriggers(currentPlayer);
                    if (deathCheck?.TriggeredCompanion != null && deathCheck.TriggerType.HasValue)
                    {
                        await CompanionSystem.Instance.KillCompanion(
                            deathCheck.TriggeredCompanion.Value,
                            deathCheck.TriggerType.Value,
                            deathCheck.TriggerReason ?? "Unknown",
                            terminal);
                    }
                }
            }

            // 1.2.8: a pending team or romantic betrayal, shown here between actions; never in a
            // dungeon (this loop also runs there) or in prison
            if (currentPlayer != null)
            {
                bool inPrison = currentPlayer.DaysInPrison > 0 || this is PrisonLocation || this is PrisonWalkLocation;
                await BetrayalSystem.Instance.ShowPendingAtSafePoint(currentPlayer, terminal, isDungeon: this is DungeonLocation, inPrison: inPrison);
            }

            // In MUD streaming mode: show the full location display only on the first iteration
            // (or after `look`/`l` resets the flag). Subsequent iterations just flow output
            // continuously without wiping the scroll buffer — real MUD behaviour.
            // Exception: when the player opts into auto-look, redraw every iteration like
            // single-player (ClearScreen emits a real ANSI clear for capable clients).
            bool showDisplay = !_skipNextRedraw &&
                (!UsurperRemake.BBS.DoorMode.IsMudServerMode || GameConfig.AutoLook || !_locationEntryDisplayed);
            _skipNextRedraw = false;

            // Refresh co-presence player cache every 15s (MUD mode only).
            // Skipped in the Dungeons and at private locations (see CoPresenceOthers).
            if (UsurperRemake.BBS.DoorMode.IsMudServerMode &&
                UsurperRemake.Systems.OnlineStateManager.IsActive &&
                UsurperRemake.Server.RoomRegistry.ShowsCoPresence(LocationId) &&
                (DateTime.Now - _coPresenceCacheTime).TotalSeconds >= 15)
            {
                var osm = UsurperRemake.Systems.OnlineStateManager.Instance!;
                var allPlayers = await osm.GetOnlinePlayers();
                _coPresenceCache = CoPresenceOthers(allPlayers, LocationId, Name,
                    osm.OnlineKey, UsurperRemake.Server.SessionContext.Current?.Username);
                _coPresenceCacheTime = DateTime.Now;
            }

            if (showDisplay)
            {
                // Autosave BEFORE displaying location (save stable state)
                // This ensures we don't save during quit/exit actions
                bool autoSaved = true;
                if (currentPlayer != null)
                {
                    autoSaved = await SaveSystem.Instance.AutoSave(currentPlayer);
                }

                // Display location
                DisplayLocation();

                // 1.3.24: the single player is told once that an autosave was not written, and again only after
                // a save has worked. It stands under the place, because the place clears the screen.
                if (!autoSaved && !UsurperRemake.BBS.DoorMode.IsOnlineMode && !SaveSystem.AutoSaveFailureTold)
                {
                    SaveSystem.AutoSaveFailureTold = true;
                    UIHelper.WriteRow(terminal, Loc.Get("daily.auto_save_failed"), "bright_red");
                }
                _locationEntryDisplayed = true;

                // Immersion text — overheard NPC dialogue and world-state flavor
                ShowImmersionText();

                // Co-presence: show other online players at this location (MUD mode only).
                // Skipped in the Dungeons and at private locations.
                if (UsurperRemake.BBS.DoorMode.IsMudServerMode && _coPresenceCache.Count > 0
                    && UsurperRemake.Server.RoomRegistry.ShowsCoPresence(LocationId))
                {
                    terminal.SetColor("cyan");
                    terminal.Write(Loc.Get("base.also_here") + ": ");
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine(string.Join(", ", _coPresenceCache.Select(p => p.DisplayName)));
                    terminal.WriteLine("");
                }

                // v1.2.4: chat that arrived since the last /history or hint was wiped by the redraw.
                if (UsurperRemake.Server.SessionContext.IsActive)
                {
                    var hint = UsurperRemake.Server.MudChatSystem.TakeRedrawHint(UsurperRemake.Server.SessionContext.Current!.Username);
                    if (hint != null)
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine($"  {hint}");
                    }
                }
            }

            // Always drain pending messages — in streaming mode these must flow every
            // iteration, not only when the screen redraws
            if (OnlineChatSystem.IsActive)
            {
                OnlineChatSystem.Instance!.DisplayPendingMessages(terminal);
            }

            // The redraw save above still contains these receipts. Persist their
            // removal before the next prompt, even inside the online throttle.
            if (ShowWageReceipt(currentPlayer, terminal))
            {
                if (!await SaveSystem.Instance.AutoSave(currentPlayer, force: true))
                    DebugLogger.Instance.LogWarning("SAVE", "Could not save cleared wage receipts.");
            }

            // MUD mode: drain incoming room/system messages (arrival/departure, chat, etc.)
            if (UsurperRemake.Server.SessionContext.IsActive)
            {
                var ctx = UsurperRemake.Server.SessionContext.Current;
                var session = ctx != null ? UsurperRemake.Server.MudServer.Instance?.ActiveSessions
                    .GetValueOrDefault(ctx.Username.ToLowerInvariant()) : null;
                if (session != null)
                {
                    while (session.IncomingMessages.TryDequeue(out var msg))
                    {
                        terminal.WriteLine(msg);
                    }
                }
            }

            // Show persistent broadcast banner if active (MUD mode)
            var broadcast = UsurperRemake.Server.MudServer.ActiveBroadcast;
            if (!string.IsNullOrEmpty(broadcast))
            {
                terminal.WriteLine("");
                terminal.WriteLine($"*** {Loc.Get("base.system_message")}: {broadcast} ***", "bright_red");
            }

            // v1.1.4: one world boss status line (countdown before, live status during), from the tick's snapshot.
            // v1.1.6: on Main Street only; on every screen it was spam.
            if (LocationId == GameLocation.MainStreet && UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer.Level >= GameConfig.WorldBossMinLevel)
            {
                var bossLine = WorldBossSystem.Instance.TownLine();
                if (bossLine != null)
                {
                    terminal.SetColor(WorldBossSystem.Instance.Snapshot.Active ? "bright_red" : "yellow");
                    terminal.WriteLine($"  {bossLine}");
                }
            }

            // Ambient messages (MUD mode only) — fire every 30-60s, flowing inline
            if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
            {
                var ambientPool = GetAmbientMessages();
                if (ambientPool != null && ambientPool.Length > 0)
                {
                    if ((DateTime.Now - _lastAmbientTime).TotalSeconds >= 30 + _ambientRng.Next(31))
                    {
                        terminal.WriteLine(ambientPool[_ambientIndex % ambientPool.Length], "gray");
                        _ambientIndex++;
                        _lastAmbientTime = DateTime.Now;
                    }
                }
            }

            // Get user choice
            var choice = await GetUserChoice();

            // Process choice
            exitLocation = await ProcessChoice(choice);

            // Increment turn count and advance game time
            if (currentPlayer != null && !string.IsNullOrWhiteSpace(choice))
            {
                currentPlayer.TurnCount++;

                // Apply poison damage each turn
                // Dungeon suppresses this — it handles poison ticks on room movement instead,
                // so invalid keys and guide navigation don't double-tick poison
                if (!SuppressBasePoisonTick)
                    await ApplyPoisonDamage();

                // 5% chance per turn: an NPC with strong opinions approaches the player
                if (!exitLocation && currentPlayer.IsAlive && _npcRandom.Next(100) < 5)
                {
                    await TryNPCApproach();
                }

                // Advance game time and run world sim on hour boundaries (single-player)
                // Online mode keeps the old turn-based trigger
                if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
                {
                    int hoursCrossed = DailySystemManager.Instance.AdvanceGameTime(
                        currentPlayer, GameConfig.MinutesPerAction);
                    for (int i = 0; i < hoursCrossed; i++)
                    {
                        await RunWorldSimulationTick();
                    }

                    // Show atmospheric time transition message if period changed
                    bool inDungeon = this is DungeonLocation;
                    var transition = DailySystemManager.Instance.CheckTimeTransition(currentPlayer, inDungeon);
                    if (transition != null)
                    {
                        terminal.WriteLine("");
                        terminal.SetColor(DailySystemManager.GetTimePeriodColor(currentPlayer));
                        terminal.WriteLine(transition);
                    }
                }
                else
                {
                    // Online mode: world simulation every 5 turns (legacy behavior)
                    if (currentPlayer.TurnCount % 5 == 0)
                    {
                        await RunWorldSimulationTick();
                    }
                }
            }
        }
    }

    /// <summary>
    /// When true, the base location loop skips its per-input poison tick.
    /// Dungeon overrides this because it handles poison on room movement instead.
    /// </summary>
    protected virtual bool SuppressBasePoisonTick => false;

    /// <summary>
    /// Check if this location should have random encounters
    /// </summary>
    protected virtual bool ShouldCheckForEncounters()
    {
        // Most locations have encounters; override in safe locations
        return LocationId switch
        {
            GameLocation.Home => false,           // Safe zone
            GameLocation.Bank => false,           // Guards present, very safe
            GameLocation.Church => false,         // Sacred ground
            GameLocation.Temple => false,         // Sacred ground
            GameLocation.Dungeons => false,       // Has own encounter system
            GameLocation.Prison => false,         // Special handling
            GameLocation.Master => false,         // Level master's sanctum
            _ => true                             // Other locations have encounters
        };
    }

    /// <summary>
    /// Check for narrative encounters (Stranger and Town NPC stories)
    /// </summary>
    protected virtual async Task CheckNarrativeEncounters()
    {
        if (currentPlayer == null || terminal == null) return;

        var locationName = LocationId.ToString();

        // Track player actions for Stranger encounter system
        StrangerEncounterSystem.Instance.OnPlayerAction(locationName, currentPlayer);

        // Queue level-gated scripted encounters if conditions are met
        var strangerSys = StrangerEncounterSystem.Instance;
        if (currentPlayer.Level >= 40 && strangerSys.EncountersHad >= 3 &&
            !strangerSys.CompletedScriptedEncounters.Contains(ScriptedEncounterType.TheMidgameLesson))
        {
            strangerSys.QueueScriptedEncounter(ScriptedEncounterType.TheMidgameLesson);
        }

        int resolvedGods = StoryProgressionSystem.Instance?.OldGodStates?
            .Count(g => g.Value.Status != GodStatus.Unknown) ?? 0;
        if (currentPlayer.Level >= 55 && strangerSys.EncountersHad >= 5 && resolvedGods >= 2 &&
            !strangerSys.CompletedScriptedEncounters.Contains(ScriptedEncounterType.TheRevelation))
        {
            strangerSys.QueueScriptedEncounter(ScriptedEncounterType.TheRevelation);
        }

        // Check for SCRIPTED Stranger encounters first (guaranteed, event-triggered)
        var scriptedEncounter = StrangerEncounterSystem.Instance.GetPendingScriptedEncounter(locationName, currentPlayer);
        if (scriptedEncounter != null)
        {
            await DisplayScriptedStrangerEncounter(scriptedEncounter);
            return; // One encounter per visit
        }

        // Check for random contextual Stranger encounters
        if (StrangerEncounterSystem.Instance.ShouldTriggerRandomEncounter(locationName, currentPlayer))
        {
            var encounter = StrangerEncounterSystem.Instance.GetContextualEncounter(locationName, currentPlayer);
            if (encounter != null)
            {
                await DisplayStrangerEncounter(encounter);
                return; // One encounter per visit
            }
        }

        // Check for memorable NPC encounters (Town NPC stories)
        var npcEncounter = TownNPCStorySystem.Instance.GetAvailableNPCEncounter(locationName, currentPlayer);
        if (npcEncounter != null)
        {
            var npcKey = TownNPCStorySystem.MemorableNPCs.FirstOrDefault(kvp => kvp.Value == npcEncounter).Key;
            var stage = TownNPCStorySystem.Instance.GetNextStage(npcKey, currentPlayer);
            if (stage != null)
            {
                await DisplayTownNPCEncounter(npcEncounter, stage, npcKey);
            }
        }
    }

    // Dungeon camps and both kinds of rest at home and at the Inn share the same telling.
    protected async Task ShowRestDream(NarrativeDreamData dream)
    {
        UIHelper.WriteRow(terminal, $"=== {dream.LocTitle()} ===", "bright_magenta");
        terminal.WriteLine("");
        foreach (var line in dream.LocContentLines())
        {
            UIHelper.WriteRow(terminal, $"  {line}", "magenta");
            await Pacing.Wait(1200);
        }

        string hint = dream.LocHintText();
        if (!string.IsNullOrEmpty(hint))
        {
            terminal.WriteLine("");
            UIHelper.WriteRow(terminal, $"  ({hint})", "dark_cyan");
        }
        terminal.WriteLine("");
        DreamSystem.Instance.ExperienceDream(dream.Id);
    }

    private void WriteStrangerOption(string key, string text)
    {
        string prefix = IsScreenReader ? $"{key}. " : $"    [{key}] ";
        var rows = UIHelper.WrapAfterPrefix(prefix, text);
        if (!IsScreenReader) terminal.Write("    ");
        WriteSRMenuOption(key, rows[0]);
        string indent = new string(' ', UIHelper.VisibleLength(prefix));
        for (int i = 1; i < rows.Count; i++)
            terminal.WriteLine(indent + rows[i]);
    }

    private async Task<StrangerResponseOption?> ReadStrangerChoice(List<StrangerResponseOption> options)
    {
        while (true)
        {
            string choice = (await terminal.GetInput(Loc.Get("base.your_response"))).Trim();
            // Stream EOF throws. A closed door or redirected input can return an empty line.
            if (choice.Length == 0 && DoorMode.IsDisconnected) return null;
            var selected = options.FirstOrDefault(o => o.Key.Equals(choice, StringComparison.OrdinalIgnoreCase));
            if (selected != null) return selected;
            UIHelper.WriteRow(terminal, Loc.Get("ui.invalid_choice_retry"), "yellow");
        }
    }

    /// <summary>
    /// Display a contextual random Stranger (Noctura) encounter with response tracking
    /// </summary>
    private async Task DisplayStrangerEncounter(StrangerEncounter encounter)
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("base.mysterious_encounter"), "dark_magenta", 77);
        terminal.WriteLine("");

        terminal.SetColor("white");
        UIHelper.WriteRow(terminal, $"  {Loc.Get($"stranger.disguise.{encounter.Disguise}.name")}");
        terminal.SetColor("gray");
        UIHelper.WriteRow(terminal, $"  {Loc.Get($"stranger.disguise.{encounter.Disguise}.desc")}");
        terminal.WriteLine("");

        await Pacing.Wait(1500);

        // Display dialogue lines with pacing
        var dialogueLines = encounter.Dialogue.Split('\n');
        foreach (var line in dialogueLines)
        {
            terminal.SetColor("bright_magenta");
            UIHelper.WriteRow(terminal, $"  {line}");
            await Pacing.Wait(800);
        }
        terminal.WriteLine("");

        await Pacing.Wait(500);

        var options = encounter.ResponseOptions;
        if (options == null || options.Count == 0)
        {
            // Legacy encounters have replies but no tracked response type or receptivity.
            options = StrangerEncounterSystem.Instance.GetResponseOptions(encounter, currentPlayer)
                .Select(o => new StrangerResponseOption
                {
                    Key = o.key, Text = o.text, StrangerReply = [o.response],
                    ResponseType = StrangerResponseType.Silent
                }).ToList();
        }

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("base.how_respond"));
        terminal.WriteLine("");
        foreach (var opt in options)
            WriteStrangerOption(opt.Key, opt.Text);

        terminal.WriteLine("");
        var selected = await ReadStrangerChoice(options);
        if (selected == null) return;

        // Two replies can be reflective. Only the first found comfort in waking up.
        if (encounter.ContextualDialogueId == "ctx_mid_sleep" && selected.Key == "1")
            StoryProgressionSystem.Instance?.SetStoryFlag(StrangerEncounterSystem.ComfortInSleep, true);

        terminal.WriteLine("");
        foreach (var replyLine in selected.StrangerReply)
        {
            terminal.SetColor("magenta");
            UIHelper.WriteRow(terminal, $"  {replyLine}");
            await Pacing.Wait(800);
        }
        terminal.WriteLine("");

        StrangerEncounterSystem.Instance.RecordEncounterWithResponse(encounter, selected.ResponseType, selected.ReceptivityChange);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Display a scripted Stranger encounter (guaranteed story beats with full narration)
    /// </summary>
    protected async Task DisplayScriptedStrangerEncounter(ScriptedStrangerEncounter encounter)
    {
        terminal.ClearScreen();

        // v0.65.0 (frida report): the scripted stranger encounters (THE RETURN crone
        // on death, THE EMPTY CHAIR, etc.) were hardcoded English. Resolve each line
        // through stranger.scripted.{type}.* loc keys, falling back to the literal in
        // the data block when a key is absent (so English always renders). Index keys
        // are 1-based; blank dialogue spacers carry no key and fall back to "".
        string sType = encounter.Type.ToString();
        string SLoc(string suffix, string fallback)
        {
            string key = $"stranger.scripted.{sType}.{suffix}";
            return Loc.Has(key) ? Loc.Get(key) : fallback;
        }

        WriteBoxHeader(SLoc("title", encounter.Title), "dark_magenta", 77);
        terminal.WriteLine("");

        // Intro narration (atmospheric, gray)
        for (int i = 0; i < encounter.IntroNarration.Length; i++)
        {
            terminal.SetColor("gray");
            UIHelper.WriteRow(terminal, $"  {SLoc($"intro.{i + 1}", encounter.IntroNarration[i])}");
            await Pacing.Wait(1200);
        }
        terminal.WriteLine("");
        await Pacing.Wait(500);

        // Disguise name (reuses the existing stranger.disguise.{enum}.* keys, fallback to data)
        var disguiseData = StrangerEncounterSystem.Disguises.GetValueOrDefault(encounter.Disguise);
        if (disguiseData != null)
        {
            string dnKey = $"stranger.disguise.{encounter.Disguise}.name";
            string ddKey = $"stranger.disguise.{encounter.Disguise}.desc";
            terminal.SetColor("white");
            UIHelper.WriteRow(terminal, $"  {(Loc.Has(dnKey) ? Loc.Get(dnKey) : disguiseData.Name)}");
            terminal.SetColor("darkgray");
            UIHelper.WriteRow(terminal, $"  {(Loc.Has(ddKey) ? Loc.Get(ddKey) : disguiseData.Description)}");
            terminal.WriteLine("");
            await Pacing.Wait(800);
        }

        // Main dialogue (bright magenta, spoken lines)
        for (int i = 0; i < encounter.Dialogue.Length; i++)
        {
            var line = encounter.Dialogue[i];
            if (string.IsNullOrEmpty(line))
            {
                terminal.WriteLine("");
                await Pacing.Wait(400);
                continue;
            }
            terminal.SetColor("bright_magenta");
            UIHelper.WriteRow(terminal, $"  {SLoc($"dialogue.{i + 1}", line)}");
            await Pacing.Wait(1000);
        }
        terminal.WriteLine("");
        await Pacing.Wait(500);

        // Response choices
        var responseType = StrangerResponseType.Silent;
        int receptivityChange = 0;

        if (encounter.Responses.Count > 0)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("base.how_respond"));
            terminal.WriteLine("");

            // The last lesson can precede the revelation. Even a hostile witness heard her name.
            var stranger = StrangerEncounterSystem.Instance;
            bool unnamed = encounter.Type == ScriptedEncounterType.PreFloor70 &&
                !stranger.PlayerKnowsTruth &&
                !stranger.CompletedScriptedEncounters.Contains(ScriptedEncounterType.TheRevelation);
            foreach (var opt in encounter.Responses)
            {
                WriteStrangerOption(opt.Key, unnamed && opt.Key == "1"
                    ? Loc.Get("stranger.lesson_unintroduced")
                    : SLoc($"response.{opt.Key}.text", opt.Text));
            }

            terminal.WriteLine("");
            var selectedOpt = await ReadStrangerChoice(encounter.Responses);
            if (selectedOpt == null) return;
            responseType = selectedOpt.ResponseType;
            receptivityChange = selectedOpt.ReceptivityChange;

            terminal.WriteLine("");
            for (int i = 0; i < selectedOpt.StrangerReply.Length; i++)
            {
                terminal.SetColor("magenta");
                UIHelper.WriteRow(terminal, $"  {SLoc($"response.{selectedOpt.Key}.reply.{i + 1}", selectedOpt.StrangerReply[i])}");
                await Pacing.Wait(1000);
            }
            terminal.WriteLine("");
            await Pacing.Wait(500);
        }

        // Closing narration
        if (encounter.ClosingNarration.Length > 0)
        {
            terminal.WriteLine("");
            for (int i = 0; i < encounter.ClosingNarration.Length; i++)
            {
                terminal.SetColor("gray");
                UIHelper.WriteRow(terminal, $"  {SLoc($"closing.{i + 1}", encounter.ClosingNarration[i])}");
                await Pacing.Wait(1200);
            }
            terminal.WriteLine("");
        }

        // Record completion
        StrangerEncounterSystem.Instance.CompleteScriptedEncounter(
            encounter.Type, responseType, receptivityChange);

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Display a memorable Town NPC encounter
    /// </summary>
    private async Task DisplayTownNPCEncounter(MemorableNPCData npc, NPCStoryStage stage, string npcKey)
    {
        terminal.ClearScreen();
        string localName = TownNPCStorySystem.GetLocalizedName(npcKey, npc);
        string localTitle = TownNPCStorySystem.GetLocalizedTitle(npcKey, npc);
        WriteBoxHeader($"{localName.ToUpper()} - {localTitle.ToUpper()}", "bright_cyan");
        terminal.WriteLine("");

        terminal.SetColor("gray");
        terminal.WriteLine($"  {TownNPCStorySystem.GetLocalizedDescription(npcKey, npc)}");
        terminal.WriteLine("");

        await Pacing.Wait(1500);

        // Display dialogue
        terminal.SetColor("white");
        foreach (var line in TownNPCStorySystem.GetLocalizedDialogue(npcKey, stage))
        {
            UIHelper.WriteRow(terminal, $"  {line}");
            await Pacing.Wait(1500);
        }
        terminal.WriteLine("");

        string? choiceMade = null;

        // Handle choice if present
        if (stage.Choice != null)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {TownNPCStorySystem.GetLocalizedChoicePrompt(npcKey, stage)}");
            terminal.WriteLine("");

            // v0.61.2 (player report: "In the encounters with pip the orphan thief, it
            // doesn't tell you which letters to use for the different options. I wanted
            // to choose mentor for the one encounter, but I didn't know which letter to
            // use."). Pre-fix the display rendered the option's full-word data key in
            // brackets ("[forgive] Let her keep it") and the input prompt expected the
            // player to type that whole word. Players reasonably expected a single-key
            // hotkey like the rest of the game's menus. Switched to numbered hotkeys
            // (`[1] ... [2] ... [3]`) matching the convention of combat actions and
            // healing-target prompts. Input matcher below accepts the number, the first
            // letter of the data Key, or the full data Key (case-insensitive) so the new
            // hotkey works alongside muscle memory of any player who had learned the
            // old typing convention.
            int idx = 0;
            foreach (var option in stage.Choice.Options)
            {
                idx++;
                terminal.SetColor("white");
                terminal.Write("    [");
                terminal.SetColor("bright_yellow");
                terminal.Write(idx.ToString());
                terminal.SetColor("white");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(TownNPCStorySystem.GetLocalizedChoiceText(npcKey, stage, option));
            }
            terminal.WriteLine("");

            var input = await GetChoice();
            string inputTrim = input?.Trim() ?? "";
            NPCChoiceOption? selected = null;
            // Try number first (1-based index into Options list).
            if (int.TryParse(inputTrim, out int choiceNum)
                && choiceNum >= 1 && choiceNum <= stage.Choice.Options.Length)
            {
                selected = stage.Choice.Options[choiceNum - 1];
            }
            // Fallback: full data-key match (legacy input form, kept for muscle memory).
            if (selected == null)
            {
                selected = stage.Choice.Options.FirstOrDefault(o =>
                    o.Key.Equals(inputTrim, StringComparison.OrdinalIgnoreCase));
            }
            // Fallback: first-letter of the data-key (defensive — unique-letter check
            // disambiguates pairs where two options share a first letter, e.g. an
            // imagined "rescue" / "refuse"; the option only matches if the letter is
            // unambiguous across the choice set).
            if (selected == null && inputTrim.Length == 1)
            {
                var letterMatches = stage.Choice.Options
                    .Where(o => o.Key.Length > 0
                        && char.ToUpperInvariant(o.Key[0]) == char.ToUpperInvariant(inputTrim[0]))
                    .ToList();
                if (letterMatches.Count == 1) selected = letterMatches[0];
            }

            if (selected != null)
            {
                choiceMade = selected.Key;

                // Apply choice effects
                if (selected.GoldCost > 0 && currentPlayer.Gold >= selected.GoldCost)
                {
                    currentPlayer.Gold -= selected.GoldCost;
                    terminal.WriteLine(Loc.Get("base.you_paid_gold", selected.GoldCost), "yellow");
                }
                if (selected.Chivalry > 0)
                    AlignmentSystem.Instance.ChangeAndReport(currentPlayer, selected.Chivalry,
                        isGood: true, "base.stage_choice", terminal, "bright_green");
                if (selected.Darkness > 0)
                    AlignmentSystem.Instance.ChangeAndReport(currentPlayer, selected.Darkness,
                        isGood: false, "base.stage_choice", terminal, "dark_red");
            }
        }

        // Apply rewards if present
        if (stage.Reward != null)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_green");

            if (stage.Reward.ChivalryBonus > 0)
            {
                AlignmentSystem.Instance.ChangeAndReport(currentPlayer, stage.Reward.ChivalryBonus,
                    isGood: true, "base.stage_reward", terminal, "bright_green");
            }
            if (stage.Reward.Wisdom > 0)
            {
                currentPlayer.GrantPermanentStat(StatKind.Wisdom, stage.Reward.Wisdom); // 1.2.0: lasting, written to Base
                terminal.WriteLine(Loc.Get("base.reward_wisdom", stage.Reward.Wisdom));
            }
            if (stage.Reward.Dexterity > 0)
            {
                currentPlayer.GrantPermanentStat(StatKind.Dexterity, stage.Reward.Dexterity);
                terminal.WriteLine(Loc.Get("base.reward_dexterity", stage.Reward.Dexterity));
            }
            if (stage.Reward.WaveFragment.HasValue)
            {
                OceanPhilosophySystem.Instance.CollectFragment(stage.Reward.WaveFragment.Value);
                terminal.WriteLine(Loc.Get("base.fragment_truth"));
            }
            if (stage.Reward.AwakeningMoment.HasValue)
            {
                OceanPhilosophySystem.Instance.ExperienceMoment(stage.Reward.AwakeningMoment.Value);
                terminal.WriteLine(Loc.Get("base.something_shifts"));
            }
        }

        // Apply awakening gain
        if (stage.AwakeningGain > 0)
        {
            OceanPhilosophySystem.Instance.GainInsight($"npc:{npcKey}:{stage.StageId}"); // v1.1.12: one insight per story stage
            terminal.SetColor("magenta");
            terminal.WriteLine(Loc.Get("base.deeper_understanding"));
        }

        // Apply gold loss if any
        if (stage.GoldLost > 0)
        {
            var actualLoss = Math.Min(stage.GoldLost, currentPlayer.Gold);
            currentPlayer.Gold -= actualLoss;
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.minus_gold", actualLoss));
        }

        // Complete the stage
        TownNPCStorySystem.Instance.CompleteStage(npcKey, stage.StageId, choiceMade);

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Run a tick of world simulation (NPCs act, world events, etc.)
    /// </summary>
    private async Task RunWorldSimulationTick()
    {
        // Run game engine's periodic update for world simulation
        var gameEngine = GameEngine.Instance;
        if (gameEngine != null)
        {
            await gameEngine.PeriodicUpdate();
        }

        // Check for alignment-based random events (5% chance per tick)
        if (currentPlayer != null && terminal != null)
        {
            await AlignmentSystem.Instance.CheckAlignmentEvent(currentPlayer, terminal);
        }
    }

    /// <summary>
    /// Apply poison damage each turn if player is poisoned
    /// </summary>
    protected async Task ApplyPoisonDamage()
    {
        if (currentPlayer == null || currentPlayer.Poison <= 0)
            return;

        // Migration: old saves have Poison > 0 but PoisonTurns == 0
        // Give them a reasonable duration based on poison intensity
        if (currentPlayer.PoisonTurns <= 0)
            currentPlayer.PoisonTurns = Math.Max(5, currentPlayer.Poison * 2);

        // Poison damage scales with poison level and player level
        // Base damage: 2-5 HP per turn, plus level scaling, plus poison intensity
        var random = Random.Shared;
        int baseDamage = 2 + random.Next(4);  // 2-5 base damage
        int levelScaling = currentPlayer.Level / 10;  // +1 per 10 levels
        int poisonBonus = currentPlayer.Poison / 5;  // +1 per 5 poison intensity
        int totalDamage = baseDamage + levelScaling + poisonBonus;

        // Cap damage at 10% of max HP to prevent instant deaths
        int maxDamage = (int)Math.Max(3, currentPlayer.MaxHP / 10);
        totalDamage = Math.Min(totalDamage, maxDamage);

        // Apply damage
        currentPlayer.HP -= totalDamage;

        // Tick down poison duration
        currentPlayer.PoisonTurns--;

        // Show poison damage message with remaining turns
        terminal.SetColor("magenta");
        if (currentPlayer.PoisonTurns > 0)
            terminal.WriteLine(Loc.Get("base.poison_damage_turns", totalDamage, currentPlayer.PoisonTurns));
        else
            terminal.WriteLine(Loc.Get("base.poison_damage", totalDamage));

        // Check if player died from poison
        if (currentPlayer.HP <= 0)
        {
            currentPlayer.HP = 0;
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.poison_death"));
            await Pacing.Wait(1500);
        }
        else if (currentPlayer.PoisonTurns <= 0)
        {
            // Poison has expired
            currentPlayer.Poison = 0;
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("base.poison_cleared"));
            await Pacing.Wait(800);
        }
        else
        {
            await Pacing.Wait(500);
        }
    }

    /// <summary>
    /// Display the location screen
    /// </summary>
    protected virtual void DisplayLocation()
    {
        terminal.ClearScreen();

        // Breadcrumb navigation
        ShowBreadcrumb();

        // Mental band tag for the header below (v1.1.15): empty at Stable, shown in both modes
        // (unlike the fatigue tag, which only ever has content in single-player).
        var (mentalTagLabel, mentalTagColor) = MentalUi.GetMentalTag(currentPlayer);

        // Location header (with time-of-day for single-player, non-dungeon locations)
        terminal.SetColor("bright_yellow");
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null
            && LocationId != GameLocation.Dungeons)
        {
            var timePeriod = DailySystemManager.GetTimePeriodString(currentPlayer);
            var timeColor = DailySystemManager.GetTimePeriodColor(currentPlayer);
            // Localized display name (the raw Name field is a hardcoded English literal per location)
            string locDisplayName = GetLocationName(LocationId);
            terminal.Write(locDisplayName);
            terminal.SetColor("gray");
            terminal.Write(" -- ");
            terminal.SetColor(timeColor);
            terminal.Write(timePeriod);

            // Append fatigue tier label when Tired or Exhausted
            var (fatigueLabel, fatigueColor) = currentPlayer.GetFatigueTier();
            int headerLen = TextWidth.Width(locDisplayName) + 4 + TextWidth.Width(timePeriod);
            if (!string.IsNullOrEmpty(fatigueLabel) && currentPlayer.Fatigue >= GameConfig.FatigueTiredThreshold)
            {
                terminal.SetColor("gray");
                terminal.Write(" (");
                terminal.SetColor(fatigueColor);
                terminal.Write(fatigueLabel);
                terminal.SetColor("gray");
                terminal.Write(")");
                headerLen += 3 + TextWidth.Width(fatigueLabel); // " (" + label + ")"
            }
            // Mental band tag (both modes; Strained and below)
            if (!string.IsNullOrEmpty(mentalTagLabel))
            {
                terminal.SetColor("gray");
                terminal.Write(" (");
                terminal.SetColor(mentalTagColor);
                terminal.Write(mentalTagLabel);
                terminal.SetColor("gray");
                terminal.Write(")");
                headerLen += 3 + TextWidth.Width(mentalTagLabel);
            }
            terminal.WriteLine("");

            if (!IsScreenReader)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(new string('═', headerLen));
            }
        }
        else
        {
            // Show fatigue in dungeon header (single-player only)
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null
                && currentPlayer.Fatigue >= GameConfig.FatigueTiredThreshold)
            {
                var (fatigueLabel, fatigueColor) = currentPlayer.GetFatigueTier();
                terminal.Write(Name);
                terminal.SetColor("gray");
                terminal.Write(" (");
                terminal.SetColor(fatigueColor);
                terminal.Write(fatigueLabel);
                terminal.SetColor("gray");
                terminal.Write(")");
                int headerLen = TextWidth.Width(Name) + 3 + TextWidth.Width(fatigueLabel);
                // Mental band tag (both modes; Strained and below)
                if (!string.IsNullOrEmpty(mentalTagLabel))
                {
                    terminal.SetColor("gray");
                    terminal.Write(" (");
                    terminal.SetColor(mentalTagColor);
                    terminal.Write(mentalTagLabel);
                    terminal.SetColor("gray");
                    terminal.Write(")");
                    headerLen += 3 + TextWidth.Width(mentalTagLabel);
                }
                terminal.WriteLine("");
                if (!IsScreenReader)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(new string('═', headerLen));
                }
            }
            else
            {
                // Localize the header name for non-dungeon locations (online + single-player);
                // the Dungeons header keeps its raw Name because it carries the floor number.
                string hdrName = LocationId == GameLocation.Dungeons ? Name : GetLocationName(LocationId);
                terminal.Write(hdrName);
                int headerLen = TextWidth.Width(hdrName);
                // Mental band tag (both modes; Strained and below): this leaf is reached in
                // online mode (dungeon and non-dungeon) and in single-player dungeon without
                // fatigue, so it is the one place the online header actually gets a tag.
                if (!string.IsNullOrEmpty(mentalTagLabel))
                {
                    terminal.SetColor("gray");
                    terminal.Write(" (");
                    terminal.SetColor(mentalTagColor);
                    terminal.Write(mentalTagLabel);
                    terminal.SetColor("gray");
                    terminal.Write(")");
                    headerLen += 3 + TextWidth.Width(mentalTagLabel);
                }
                terminal.WriteLine("");
                if (!IsScreenReader)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(new string('═', headerLen));
                }
            }
        }

        // Blood Moon indicator (v0.52.0)
        if (currentPlayer != null && currentPlayer.IsBloodMoon)
        {
            terminal.SetColor("bright_red");
            if (GameConfig.ScreenReaderMode)
                terminal.WriteLine($"  {Loc.Get("base.blood_moon_sr")}");
            else
                terminal.WriteLine($"  {Loc.Get("base.blood_moon_visual")}");
        }

        terminal.WriteLine("");

        // Location description
        terminal.SetColor("white");
        terminal.WriteLine(Description);
        terminal.WriteLine("");

        // Show NPCs in location
        ShowNPCsInLocation();

        // Show available actions
        ShowLocationActions();

        // Show exits
        ShowExits();

        // Status line
        ShowStatusLine();
    }

    /// <summary>
    /// Show immersion text after location display — overheard NPC dialogue and world-state flavor.
    /// </summary>
    protected virtual void ShowImmersionText()
    {
        if (currentPlayer == null || terminal == null) return;

        // Dungeon has its own atmosphere system
        if (LocationId == GameLocation.Dungeons) return;

        // World-state flavor (always show if available — these are rare by nature)
        var worldFlavor = GetWorldStateFlavor();
        if (worldFlavor != null)
        {
            terminal.SetColor("gray");
            UIHelper.WriteWrapped(terminal, worldFlavor, "  "); // 1.3.16: wrapped at 79 columns
        }

        // NPC overheard dialogue (20% chance)
        if (Random.Shared.Next(100) < 20)
        {
            var overheard = GenerateOverheardDialogue();
            if (overheard != null)
            {
                terminal.SetColor("dark_cyan");
                UIHelper.WriteWrapped(terminal, overheard, "  "); // 1.3.16: two long NPC names made it 94 columns
                terminal.SetColor("white");
            }
        }
    }

    /// <summary>
    /// Generate an overheard dialogue snippet between two NPCs at this location.
    /// Returns null if fewer than 2 NPCs are present.
    /// </summary>
    protected virtual string? GenerateOverheardDialogue()
    {
        var npcsHere = GetLiveNPCsAtLocation();
        if (npcsHere.Count < 2) return null;

        // Pick two random NPCs
        var shuffled = npcsHere.OrderBy(_ => Random.Shared.Next()).Take(2).ToList();
        var npc1 = shuffled[0];
        var npc2 = shuffled[1];

        // Location-specific dialogue templates
        var templates = LocationId switch
        {
            GameLocation.TheInn or GameLocation.BobsBeer or GameLocation.Orbs => new[]
            {
                Loc.Get("base.overhear_inn_1", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_inn_2", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_inn_3", npc2.Name, npc1.Name),
                Loc.Get("base.overhear_inn_4", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_inn_5", npc1.Name, npc2.Name),
            },
            GameLocation.MainStreet => new[]
            {
                Loc.Get("base.overhear_street_1", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_street_2", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_street_3", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_street_4", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_street_5", npc2.Name, npc1.Name),
            },
            GameLocation.Temple or GameLocation.Church => new[]
            {
                Loc.Get("base.overhear_temple_1", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_temple_2", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_temple_3", npc2.Name, npc1.Name),
                Loc.Get("base.overhear_temple_4", npc1.Name, npc2.Name),
            },
            GameLocation.Healer => new[]
            {
                Loc.Get("base.overhear_healer_1", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_healer_2", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_healer_3", npc2.Name, npc1.Name),
            },
            _ => new[]
            {
                Loc.Get("base.overhear_default_1", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_default_2", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_default_3", npc1.Name, npc2.Name),
                Loc.Get("base.overhear_default_4", npc2.Name, npc1.Name),
            }
        };

        return templates[Random.Shared.Next(templates.Length)];
    }

    /// <summary>
    /// Return a single world-state flavor line based on current game state, or null.
    /// Only returns a line for notable conditions — most of the time returns null.
    /// </summary>
    protected virtual string? GetWorldStateFlavor()
    {
        // Blood Moon is already shown in the main display — skip it here
        // World boss active
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            var bossName = WorldBossSystem.Instance?.ActiveBossName;
            if (!string.IsNullOrEmpty(bossName))
                return Loc.Get("base.flavor_world_boss", bossName);
        }

        // Recent coup — new king (within 3 real-time days of coronation)
        var king = CastleLocation.GetCurrentKing();
        if (king != null && king.IsActive)
        {
            if ((DateTime.Now - king.CoronationDate).TotalDays <= 3)
                return Loc.Get("base.flavor_new_ruler", king.Name);
        }

        // Time of day flavor (single-player only, non-dungeon)
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
        {
            int hour = currentPlayer.GameTimeMinutes / 60;
            if (hour >= 0 && hour < 5)
                return Loc.Get("base.flavor_late_night");
            if (hour >= 5 && hour < 7)
                return Loc.Get("base.flavor_dawn");
            if (hour >= 20 && hour < 22)
                return Loc.Get("base.flavor_evening");
            if (hour >= 22)
                return Loc.Get("base.flavor_night");
        }

        return null;
    }

    /// <summary>
    /// Map GameLocation enum to NPC location strings
    /// </summary>
    protected virtual string GetNPCLocationString()
    {
        return LocationId switch
        {
            GameLocation.MainStreet => "Main Street",
            GameLocation.TheInn => "Inn",
            GameLocation.Church => "Church",
            GameLocation.Temple => "Temple",
            GameLocation.WeaponShop => "Weapon Shop",
            GameLocation.ArmorShop => "Armor Shop",
            GameLocation.MagicShop => "Magic Shop",
            GameLocation.AuctionHouse => "Auction House",
            GameLocation.Steroids => "Level Master",
            GameLocation.DarkAlley => "Dark Alley",
            GameLocation.Castle => "Castle",
            GameLocation.LoveStreet => "Love Street",
            GameLocation.LoveCorner => "Love Street",
            GameLocation.Home => "Home",
            GameLocation.Orbs => "Inn",
            GameLocation.BobsBeer => "Inn",
            GameLocation.Bank => "Bank",
            GameLocation.Healer => "Healer",
            GameLocation.Dungeons => "Dungeon",
            _ => Name
        };
    }

    /// <summary>
    /// Get NPCs currently at this location from NPCSpawnSystem
    /// </summary>
    protected virtual List<NPC> GetLiveNPCsAtLocation()
    {
        var locationString = GetNPCLocationString();
        var allNPCs = NPCSpawnSystem.Instance.ActiveNPCs ?? new List<NPC>();

        return allNPCs
            .Where(npc => npc.IsAlive && !npc.IsDead &&
                   npc.CurrentLocation?.Equals(locationString, StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
    }

    private static Random _npcRandom = Random.Shared;

    /// <summary>
    /// Get a random shout/action for an NPC based on their personality
    /// </summary>
    protected virtual string GetNPCShout(NPC npc)
    {
        var name = npc.Name2;
        var shouts = new List<string>();

        // Personality-based shouts
        if (npc.Darkness > npc.Chivalry)
        {
            // Evil NPCs
            shouts.AddRange(new[] {
                Loc.Get("base.shout_evil_glare", name),
                Loc.Get("base.shout_evil_curse", name),
                Loc.Get("base.shout_evil_gold", name),
                Loc.Get("base.shout_evil_spit", name),
                Loc.Get("base.shout_evil_dagger", name),
                Loc.Get("base.shout_evil_laugh", name),
                Loc.Get("base.shout_evil_sneer", name),
            });
        }
        else if (npc.Chivalry > 500)
        {
            // Good NPCs
            shouts.AddRange(new[] {
                Loc.Get("base.shout_good_nod", name),
                Loc.Get("base.shout_good_wave", name),
                Loc.Get("base.shout_good_news", name),
                Loc.Get("base.shout_good_rumor", name),
                Loc.Get("base.shout_good_sword", name),
                Loc.Get("base.shout_good_hum", name),
                Loc.Get("base.shout_good_smile", name),
            });
        }
        else
        {
            // Neutral NPCs
            shouts.AddRange(new[] {
                Loc.Get("base.shout_neutral_business", name),
                Loc.Get("base.shout_neutral_thought", name),
                Loc.Get("base.shout_neutral_merchandise", name),
                Loc.Get("base.shout_neutral_chat", name),
                Loc.Get("base.shout_neutral_stretch", name),
                Loc.Get("base.shout_neutral_gold", name),
                Loc.Get("base.shout_neutral_yawn", name),
            });
        }

        // Class-based shouts
        switch (npc.Class)
        {
            case CharacterClass.Warrior:
            case CharacterClass.Barbarian:
                shouts.Add(Loc.Get("base.shout_class_flex", name));
                shouts.Add(Loc.Get("base.shout_class_polish", name));
                break;
            case CharacterClass.Magician:
            case CharacterClass.Sage:
                shouts.Add(Loc.Get("base.shout_class_tome", name));
                shouts.Add(Loc.Get("base.shout_class_arcane", name));
                break;
            case CharacterClass.Cleric:
            case CharacterClass.Paladin:
                shouts.Add(Loc.Get("base.shout_class_blessing", name));
                shouts.Add(Loc.Get("base.shout_class_pray", name));
                break;
            case CharacterClass.Assassin:
                shouts.Add(Loc.Get("base.shout_class_shadows", name));
                shouts.Add(Loc.Get("base.shout_class_blade", name));
                break;
        }

        return shouts[_npcRandom.Next(shouts.Count)];
    }

    /// <summary>
    /// Get alignment display string
    /// </summary>
    protected virtual string GetAlignmentDisplay(NPC npc)
    {
        if (npc.Darkness > npc.Chivalry + 300) return $"({Loc.Get("base.align_evil")})";
        if (npc.Chivalry > npc.Darkness + 300) return $"({Loc.Get("base.align_good")})";
        return $"({Loc.Get("base.align_neutral")})";
    }

    /// <summary>
    /// Get relationship display information (color, text, symbol) based on relationship level
    /// Relationship levels: Married=10, Love=20, Passion=30, Friendship=40, Trust=50,
    /// Respect=60, Normal=70, Suspicious=80, Anger=90, Enemy=100, Hate=110
    /// </summary>
    protected virtual (string color, string text, string symbol) GetRelationshipDisplayInfo(int relationLevel)
    {
        return relationLevel switch
        {
            <= GameConfig.RelationMarried => ("bright_red", Loc.Get("base.rel_married"), "<3"),     // 10 - Married (red with heart)
            <= GameConfig.RelationLove => ("bright_magenta", Loc.Get("base.rel_in_love"), "<3"),    // 20 - Love
            <= GameConfig.RelationPassion => ("magenta", Loc.Get("base.rel_passionate"), ""),        // 30 - Passion
            <= GameConfig.RelationFriendship => ("bright_cyan", Loc.Get("base.rel_friends"), ""),   // 40 - Friendship
            <= GameConfig.RelationTrust => ("cyan", Loc.Get("base.rel_trusted"), ""),               // 50 - Trust
            <= GameConfig.RelationRespect => ("bright_green", Loc.Get("base.rel_respected"), ""),   // 60 - Respect
            <= GameConfig.RelationNormal => ("gray", Loc.Get("base.rel_neutral"), ""),              // 70 - Normal/Neutral
            <= GameConfig.RelationSuspicious => ("yellow", Loc.Get("base.rel_wary"), ""),           // 80 - Suspicious
            <= GameConfig.RelationAnger => ("bright_yellow", Loc.Get("base.rel_hostile"), ""),      // 90 - Anger
            <= GameConfig.RelationEnemy => ("red", Loc.Get("base.rel_enemy"), ""),                  // 100 - Enemy
            _ => ("dark_red", Loc.Get("base.rel_hated"), "")                                        // 110+ - Hate
        };
    }

    /// <summary>
    /// Show NPCs in this location with contextual activity flavor text.
    /// Shows up to 3 NPCs with activity descriptions that reflect what they're doing.
    /// Only shows NPCs the player has met (has memory of) unless they're static location NPCs.
    /// </summary>
    /// <summary>
    /// Phase 4: shared helper that emits the current location's NPC list
    /// to the Electron client. Same NPC-filtering logic as ShowNPCsInLocation()
    /// but fires an EmitNPCList event instead of rendering text. Locations
    /// using the EmitElectronEvents pattern should call this from their helper.
    /// </summary>
    protected void EmitNPCsInLocationToElectron()
    {
        if (!GameConfig.ElectronMode) return;

        var liveNPCs = GetLiveNPCsAtLocation();
        var allNPCs = new List<NPC>(LocationNPCs);
        foreach (var npc in liveNPCs)
        {
            if (!allNPCs.Any(n => n.Name2 == npc.Name2))
                allNPCs.Add(npc);
        }
        var visibleNPCs = allNPCs.Where(npc => npc.IsAlive && !npc.IsDead).Take(10).ToList();

        var npcData = visibleNPCs.Select(npc => new ElectronBridge.NPCPresenceData
        {
            Name = npc.DisplayName,
            Activity = GetLocationContextActivity(npc),
            Class = npc.ClassName,
            Level = npc.Level,
        }).ToList();

        ElectronBridge.EmitNPCList(npcData);
    }

    protected virtual void ShowNPCsInLocation()
    {
        // Get live NPCs from the spawn system
        var liveNPCs = GetLiveNPCsAtLocation();

        // Also include any static LocationNPCs (special NPCs like shopkeepers)
        var allNPCs = new List<NPC>(LocationNPCs);
        foreach (var npc in liveNPCs)
        {
            if (!allNPCs.Any(n => n.Name2 == npc.Name2))
                allNPCs.Add(npc);
        }

        // Filter to alive NPCs at this location
        var visibleNPCs = allNPCs.Where(npc => npc.IsAlive && !npc.IsDead).ToList();

        if (visibleNPCs.Count > 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.you_notice"));

            foreach (var npc in visibleNPCs.Take(3))
            {
                // Color based on alignment
                if (npc.Darkness > npc.Chivalry + 200)
                    terminal.SetColor("red");
                else if (npc.Chivalry > npc.Darkness + 200)
                    terminal.SetColor("bright_green");
                else
                    terminal.SetColor("cyan");

                // Always use location-contextual flavor text.
                // CurrentActivity is set by WorldSimulator based on what the NPC *did* (e.g. visited the Inn),
                // but the NPC may have since moved to a different location, making the old activity text wrong
                // (e.g. "having a drink at the bar" while standing in the Church).
                var activity = GetLocationContextActivity(npc);

                terminal.WriteLine($"  {activity}");
            }

            // Show count of other NPCs not displayed
            var otherCount = allNPCs.Count(n => n.IsAlive) - visibleNPCs.Take(3).Count();
            if (otherCount > 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("base.others_going_about", otherCount)}");
            }

            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Get a location-contextual activity string for an NPC whose CurrentActivity isn't set.
    /// Returns flavor text appropriate to where the NPC currently is.
    /// </summary>
    protected virtual string GetLocationContextActivity(NPC npc)
    {
        var name = npc.Name2;
        var location = LocationId;
        return location switch
        {
            GameLocation.TheInn or GameLocation.BobsBeer => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_inn_drink", name),
                1 => Loc.Get("base.activity_inn_chat", name),
                _ => Loc.Get("base.activity_inn_corner", name)
            },
            GameLocation.Church => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_church_pray", name),
                1 => Loc.Get("base.activity_church_candle", name),
                _ => Loc.Get("base.activity_church_priest", name)
            },
            GameLocation.WeaponShop => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_weapon_blade", name),
                1 => Loc.Get("base.activity_weapon_mace", name),
                _ => Loc.Get("base.activity_weapon_haggle", name)
            },
            GameLocation.ArmorShop => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_armor_gauntlets", name),
                1 => Loc.Get("base.activity_armor_shield", name),
                _ => Loc.Get("base.activity_armor_chainmail", name)
            },
            GameLocation.MagicShop => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_magic_scroll", name),
                1 => Loc.Get("base.activity_magic_crystal", name),
                _ => Loc.Get("base.activity_magic_potion", name)
            },
            GameLocation.AuctionHouse => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_auction_bid", name),
                1 => Loc.Get("base.activity_auction_browse", name),
                _ => Loc.Get("base.activity_auction_appraise", name)
            },
            GameLocation.Healer => _npcRandom.Next(2) switch
            {
                0 => Loc.Get("base.activity_healer_potions", name),
                _ => Loc.Get("base.activity_healer_waiting", name)
            },
            GameLocation.MainStreet => _npcRandom.Next(4) switch
            {
                0 => Loc.Get("base.activity_street_stroll", name),
                1 => Loc.Get("base.activity_street_lean", name),
                2 => Loc.Get("base.activity_street_talk", name),
                _ => Loc.Get("base.activity_street_business", name)
            },
            GameLocation.DarkAlley => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_alley_lurk", name),
                1 => Loc.Get("base.activity_alley_whisper", name),
                _ => Loc.Get("base.activity_alley_watch", name)
            },
            GameLocation.Castle => _npcRandom.Next(3) switch
            {
                0 => Loc.Get("base.activity_castle_court", name),
                1 => Loc.Get("base.activity_castle_guard", name),
                _ => Loc.Get("base.activity_castle_courtier", name)
            },
            _ => GetNPCShout(npc) // Fallback to the old system
        };
    }

    /// <summary>
    /// Show a mood-aware shopkeeper greeting line. Looks up the NPC by name and displays
    /// their mood prefix based on emotional state and impression of the player.
    /// Falls back to a generic greeting if the NPC isn't found.
    /// </summary>
    protected void ShowShopkeeperMood(string shopkeeperName, string fallbackGreeting)
    {
        var npc = NPCSpawnSystem.Instance?.GetNPCByName(shopkeeperName);
        if (npc != null && currentPlayer != null)
        {
            var moodText = npc.GetMoodPrefix(currentPlayer);
            terminal.SetColor("gray");
            foreach (var row in NPCDialogueGenerator.NarrationRows(moodText))
                terminal.WriteLine(row);
        }
        else
        {
            terminal.SetColor("white");
            terminal.WriteLine(fallbackGreeting);
        }
    }

    /// <summary>
    /// Show location-specific actions
    /// </summary>
    protected virtual void ShowLocationActions()
    {
        if (LocationActions.Count > 0)
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.available_actions"));

            for (int i = 0; i < LocationActions.Count; i++)
            {
                terminal.WriteLine($"  {i + 1}. {LocationActions[i]}");
            }
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Show available exits (Pascal-compatible)
    /// </summary>
    protected virtual void ShowExits()
    {
        if (PossibleExits.Count > 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.exits"));

            foreach (var exit in PossibleExits)
            {
                var exitName = GetLocationName(exit);
                var exitKey = GetLocationKey(exit);
                terminal.WriteLine($"  ({exitKey}) {exitName}");
            }
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Show breadcrumb navigation at top of screen
    /// </summary>
    protected virtual void ShowBreadcrumb()
    {
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("base.location_label") + " ");
        terminal.SetColor("bright_cyan");

        // Build breadcrumb path based on current location
        string breadcrumb = GetBreadcrumbPath();
        terminal.WriteLine(breadcrumb);
        terminal.WriteLine("");
    }

    /// <summary>
    /// Get breadcrumb path for current location
    /// </summary>
    protected virtual string GetBreadcrumbPath()
    {
        // Default: just show location name
        // Subclasses can override for more complex paths (e.g., "Main Street > Dungeons > Level 3")
        switch (LocationId)
        {
            case GameLocation.MainStreet:
                return Loc.Get("base.bc_main_street");
            case GameLocation.Home:
                return Loc.Get("base.bc_home");
            case GameLocation.AnchorRoad:
                return Loc.Get("base.bc_anchor_road");
            case GameLocation.WeaponShop:
                return Loc.Get("base.bc_weapon_shop");
            case GameLocation.ArmorShop:
                return Loc.Get("base.bc_armor_shop");
            case GameLocation.MagicShop:
                return Loc.Get("base.bc_magic_shop");
            case GameLocation.TheInn:
                return Loc.Get("base.bc_the_inn");
            case GameLocation.DarkAlley:
                return Loc.Get("base.bc_dark_alley");
            case GameLocation.Church:
                return Loc.Get("base.bc_church");
            case GameLocation.Bank:
                return Loc.Get("base.bc_bank");
            case GameLocation.Castle:
                return Loc.Get("base.bc_castle");
            case GameLocation.Prison:
                return Loc.Get("base.bc_prison");
            default:
                return GetLocationName(LocationId);
        }
    }

    /// <summary>
    /// Show status line at bottom
    /// </summary>
    protected virtual void ShowStatusLine()
    {
        if (IsScreenReader)
        {
            // Screen reader: plain labeled text, one stat per line
            string resource = currentPlayer.IsManaClass
                ? $"{Loc.Get("status.mana")}: {currentPlayer.Mana}/{currentPlayer.MaxMana}"
                : $"{Loc.Get("status.stamina")}: {currentPlayer.CurrentCombatStamina}/{currentPlayer.MaxCombatStamina}";
            string xpInfo = "";
            if (StatusLineXpPercent(currentPlayer) is int xpPercent)
                xpInfo = $", {Loc.Get("status.xp_to_next", xpPercent)}";
            // v0.65.6: show remaining lives in online permadeath mode so the
            // stake is always visible, not just on death screens.
            // v1.0.5: single-player consumes the same counter (free revive at the death
            // prompt) but running out means the Veil of Death penalties, not deletion, so
            // it gets its own label rather than "Lives".
            // Nightmare difficulty offers no resurrection at all, so the counter is
            // hidden there rather than shown as a promise the death screen will not keep.
            // (DifficultySystem.CurrentDifficulty is process-wide; on the MUD server it
            // reflects the last character loaded. permadeathLives short-circuits it there
            // while online permadeath is on, and the same global already drives the
            // XP/gold multipliers, so this is no worse than the existing behaviour.)
            // 2.0 phase 3a: the rule is StatusLineLives, which Client.Footer reads too.
            string livesInfo = StatusLineLives(currentPlayer) is { } lives
                ? $", {Loc.Get(lives.Permadeath ? "status.lives" : "status.revives")}: {lives.Left}/{lives.Max}"
                : "";
            terminal.SetColor("white");
            terminal.WriteLine($"{Loc.Get("status.hp")}: {currentPlayer.HP}/{currentPlayer.MaxHP}, {Loc.Get("status.gold_label")}: {currentPlayer.Gold:N0}, {resource}, {Loc.Get("ui.level")} {currentPlayer.Level}{xpInfo}{livesInfo}");
            terminal.WriteLine("");
        }
        else
        {
            // v1.2.3: each " | Label: value" is a segment; the line wraps between segments at UIHelper.WrapWidth,
            // continuation rows indented 2 without the leading " | ". A line that fits is drawn as before.
            var segments = new List<List<ChromeRun>>();

            // HP with urgency coloring
            float hpPercent = currentPlayer.MaxHP > 0 ? (float)currentPlayer.HP / currentPlayer.MaxHP : 0;
            string hpColor = hpPercent > 0.5f ? "bright_green" : hpPercent > 0.25f ? "yellow" : "bright_red";
            segments.Add(new List<ChromeRun>
            {
                new("gray", $"{Loc.Get("status.hp")}: "), new(hpColor, $"{currentPlayer.HP}"),
                new("gray", "/"), new(hpColor, $"{currentPlayer.MaxHP}"),
            });

            segments.Add(new List<ChromeRun>
            {
                new("gray", $" | {Loc.Get("status.gold_label")}: "), new("yellow", $"{currentPlayer.Gold:N0}"),
            });

            if (currentPlayer.IsManaClass)
            {
                segments.Add(new List<ChromeRun>
                {
                    new("gray", $" | {Loc.Get("status.mp")}: "), new("blue", $"{currentPlayer.Mana}"),
                    new("gray", "/"), new("blue", $"{currentPlayer.MaxMana}"),
                });
            }
            else
            {
                segments.Add(new List<ChromeRun>
                {
                    new("gray", $" | {Loc.Get("status.sta")}: "), new("yellow", $"{currentPlayer.CurrentCombatStamina}"),
                    new("gray", "/"), new("yellow", $"{currentPlayer.MaxCombatStamina}"),
                });
            }

            segments.Add(new List<ChromeRun>
            {
                new("gray", $" | {Loc.Get("ui.level")} "), new("cyan", $"{currentPlayer.Level}"),
            });

            // v0.65.6: remaining lives, visible at all times in online permadeath
            // mode. Color escalates as the counter drops -- informed risk feels
            // fair; an invisible countdown feels like betrayal.
            // v1.0.5: also shown in single-player under a "Revives" label, except on
            // Nightmare where no resurrection is offered; see the screen-reader branch
            // above for why the label differs.
            if (StatusLineLives(currentPlayer) is { } lives)
            {
                int livesLeft = lives.Left;
                int livesMax = lives.Max;
                segments.Add(new List<ChromeRun>
                {
                    new("gray", $" | {Loc.Get(lives.Permadeath ? "status.lives" : "status.revives")}: "),
                    new(livesLeft == 0 ? "bright_red" : livesLeft == 1 ? "yellow" : "bright_green", $"{livesLeft}"),
                    new("gray", $"/{livesMax}"),
                });
            }

            // XP progress to next level; it is drawn after the segment before it and never starts a row
            if (StatusLineXpPercent(currentPlayer) is int xpPercent)
            {
                segments[^1].AddRange(new ChromeRun[]
                {
                    new("gray", " ("), new(xpPercent >= 90 ? "bright_green" : "white", $"{xpPercent}%"), new("gray", ")"),
                });
            }

            WriteChromeSegments(segments, 0, 2, " | ");

            terminal.WriteLine("");
            terminal.WriteLine("");
        } // end else (non-SR status line)

        EmitWebFooter();   // 2.0 phase 3a: web client sessions only

        // Quick command bar
        ShowQuickCommandBar();
    }

    /// <summary>
    /// 2.0 phase 3a: the XP percent the status line prints after its last segment, or null where it prints none (at
    /// the level cap). One rule for both forms of the line and for Client.Footer.
    /// </summary>
    internal static int? StatusLineXpPercent(Character p)
    {
        if (p.Level >= GameConfig.MaxLevel) return null;
        long currentXP = p.Experience;
        long nextLevelXP = GameConfig.GetExperienceForLevel(p.Level + 1);
        long prevLevelXP = GameConfig.GetExperienceForLevel(p.Level);
        long xpIntoLevel = currentXP - prevLevelXP;
        long xpNeeded = nextLevelXP - prevLevelXP;
        int xpPercent = xpNeeded > 0 ? (int)((xpIntoLevel * 100) / xpNeeded) : 0;
        return Math.Clamp(xpPercent, 0, 100);
    }

    /// <summary>
    /// 2.0 phase 3a: the lives counter the status line prints, or null where it prints none (permadeath difficulty
    /// with online permadeath off). Permadeath picks the "Lives" label over "Revives". One rule for both forms of the
    /// line and for Client.Footer.
    /// </summary>
    internal static (int Left, int Max, bool Permadeath)? StatusLineLives(Character p)
    {
        bool permadeathLives = UsurperRemake.BBS.DoorMode.IsOnlineMode && GameConfig.OnlinePermadeathEnabled;
        if (!permadeathLives && DifficultySystem.IsPermadeath()) return null;
        return (Math.Max(0, p.Resurrections), Math.Max(1, p.MaxResurrections), permadeathLives);
    }

    /// <summary>
    /// 2.0 phase 3a: Client.Footer for the status line just drawn: potions as the potion line prints them (Healing out
    /// of MaxPotions), and the lives counter and XP percent only where the line printed them. Sent only to a web client
    /// session, only for the character that session plays, and only when a value changed.
    /// </summary>
    private void EmitWebFooter() => EmitWebFooterFor(currentPlayer);

    /// <summary>
    /// 2.0 phase 3a: Client.Footer for <paramref name="p"/>, with the values the status line would print. Sent by the
    /// status line draw and (1.3.9) before each prompt (GmcpBridge.EmitWebRefreshIfChanged).
    /// </summary>
    internal static void EmitWebFooterFor(Character? p)
    {
        if (p == null || !UsurperRemake.Server.GmcpBridge.IsWebClientActive || !UsurperRemake.Server.GmcpBridge.IsSessionsOwnCharacter(p)) return;
        var lives = StatusLineLives(p);
        UsurperRemake.Server.GmcpBridge.EmitWebFooterIfChanged(p.Healing, p.MaxPotions,
            lives?.Left, lives?.Max, lives == null ? null : lives.Value.Permadeath ? "lives" : "revives", StatusLineXpPercent(p));
    }

    /// <summary>
    /// Show quick command bar with common keyboard shortcuts
    /// </summary>
    protected virtual void ShowQuickCommandBar()
    {
        if (IsScreenReader)
        {
            // Screen reader: plain text list without decorative brackets or divider
            terminal.SetColor("white");
            terminal.Write($"{Loc.Get("ui.quick_commands")}: % {Loc.Get("menu.action.status")}, ");
            if (LocationId != GameLocation.MainStreet)
                terminal.Write($"R {Loc.Get("ui.return")}, ");
            terminal.Write($"* {Loc.Get("menu.action.inventory")}, ? {Loc.Get("menu.action.help")}, ");
            var srNpcsHere = GetLiveNPCsAtLocation();
            if (srNpcsHere.Count > 0)
                terminal.Write($"0 {Loc.Get("ui.talk")} ({srNpcsHere.Count}), ");
            terminal.Write($"~ {Loc.Get("menu.action.preferences")}, / {Loc.Get("ui.commands")}, ! {Loc.Get("menu.action.report_bug")}");
            terminal.WriteLine("");
            terminal.WriteLine("");
            return;
        }

        terminal.SetColor("darkgray");
        terminal.Write("─────────────────────────────────────────────────────────────────────────────");
        terminal.WriteLine("");

        // v1.2.3: each [key]Label is a segment; the bar wraps between segments at UIHelper.WrapWidth, continuation
        // rows indented to the width of the label so the keys line up under the first one. A bar that fits is drawn as before.
        string prefix = $"{Loc.Get("ui.quick_commands")}: ";
        terminal.SetColor("gray");
        terminal.Write(prefix);

        var segments = new List<List<ChromeRun>>();
        static List<ChromeRun> Key(string key, string label) => new()
        {
            new("darkgray", "["), new("bright_yellow", key), new("darkgray", "]"), new("white", label),
        };

        segments.Add(Key("%", Loc.Get("base.qc_status_suffix") + "  "));
        if (LocationId != GameLocation.MainStreet)
            segments.Add(Key("R", Loc.Get("base.qc_return_suffix") + "  "));
        segments.Add(Key("*", Loc.Get("base.qc_inventory") + "  "));
        segments.Add(Key("?", Loc.Get("base.qc_help") + "  "));

        // Show Talk option if NPCs are present
        var npcsHere = GetLiveNPCsAtLocation();
        if (npcsHere.Count > 0)
            segments.Add(Key("0", $" {Loc.Get("base.qc_talk")} ({npcsHere.Count})  "));

        // Preferences, slash commands hint, bug report hint
        segments.Add(Key("~", Loc.Get("base.qc_prefs") + "  "));
        segments.Add(Key("/", Loc.Get("base.qc_cmds") + "  "));
        segments.Add(Key("!", Loc.Get("base.qc_bug")));

        int indent = UIHelper.VisibleLength(prefix);
        WriteChromeSegments(segments, indent, indent);

        terminal.WriteLine("");
        terminal.WriteLine("");
    }

    /// <summary>v1.2.3: one piece of a chrome row: the color it is drawn in (null keeps the current one) and its text.</summary>
    protected readonly record struct ChromeRun(string? Color, string Text);

    /// <summary>
    /// v1.2.3: writes chrome segments (each a list of colored runs) from startColumn, starting a new row indented
    /// by indent before a segment that would pass UIHelper.WrapWidth. A segment never breaks inside and a row's
    /// first segment is always placed. When nothing wraps, every run is written exactly as given. A row that ends
    /// at a break drops its trailing spaces, and a segment that starts a continuation row drops its leading lead.
    /// With endLine the last run is written with WriteLine, ending the row.
    /// </summary>
    protected void WriteChromeSegments(List<List<ChromeRun>> segments, int startColumn, int indent, string lead = "", bool endLine = false)
    {
        string Text(List<ChromeRun> seg, bool dropLead)
        {
            string text = string.Concat(seg.Select(r => r.Text));
            return dropLead && lead.Length > 0 && text.StartsWith(lead) ? text.Substring(lead.Length) : text;
        }

        // Pass 1: where the rows break.
        var breaks = new bool[segments.Count];
        int col = startColumn;
        for (int i = 0; i < segments.Count; i++)
        {
            int need = UIHelper.VisibleLength(Text(segments[i], false).TrimEnd());
            if (i > 0 && col + need > UIHelper.WrapWidth)
            {
                breaks[i] = true;
                col = indent + UIHelper.VisibleLength(Text(segments[i], true));
            }
            else
                col += UIHelper.VisibleLength(Text(segments[i], false));
        }

        // Pass 2: draw the runs.
        for (int i = 0; i < segments.Count; i++)
        {
            var runs = new List<ChromeRun>(segments[i]);
            if (breaks[i])
            {
                terminal.WriteLine("");
                terminal.Write(new string(' ', indent));
                if (lead.Length > 0 && runs.Count > 0 && runs[0].Text.StartsWith(lead))
                    runs[0] = runs[0] with { Text = runs[0].Text.Substring(lead.Length) };
            }
            if (i + 1 < segments.Count && breaks[i + 1])
            {
                for (int r = runs.Count - 1; r >= 0; r--)
                {
                    string trimmed = runs[r].Text.TrimEnd();
                    runs[r] = runs[r] with { Text = trimmed };
                    if (trimmed.Length > 0) break;
                }
            }
            for (int r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                bool last = endLine && i == segments.Count - 1 && r == runs.Count - 1;
                if (!last && run.Text.Length == 0 && (breaks[i] || (i + 1 < segments.Count && breaks[i + 1]))) continue;
                if (run.Color != null) terminal.SetColor(run.Color);
                if (last) terminal.WriteLine(run.Text);
                else terminal.Write(run.Text);
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════
    // BBS 80x25 compact display helpers
    // Used by location-specific DisplayLocationBBS() methods
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// BBS: 1-line header with title centered in a decorative line
    /// </summary>
    protected void ShowBBSHeader(string title)
    {
        if (IsScreenReader)
        {
            terminal.SetColor("bright_white");
            terminal.WriteLine(title);
            return;
        }
        int padLen = Math.Max(0, (76 - TextWidth.Width(title)) / 2);
        string padL = new string('═', padLen);
        string padR = new string('═', 76 - TextWidth.Width(title) - padLen);
        terminal.SetColor("bright_blue");
        terminal.Write("╔" + padL + " ");
        terminal.SetColor("bright_white");
        terminal.Write(title);
        terminal.SetColor("bright_blue");
        terminal.WriteLine(" " + padR + "╗");
    }

    /// <summary>
    /// BBS: 1-line NPC summary (up to 2 names + "and N others")
    /// </summary>
    protected void ShowBBSNPCs()
    {
        var liveNPCs = GetLiveNPCsAtLocation();
        if (liveNPCs.Count > 0)
        {
            terminal.SetColor("gray");
            terminal.Write($" {Loc.Get("base.you_notice").Trim()} "); // the text ends in its own colon
            terminal.SetColor("cyan");
            var names = liveNPCs.Take(2).Select(n => n.Name2).ToList();
            terminal.Write(string.Join(", ", names));
            if (liveNPCs.Count > 2)
            {
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("base.more", liveNPCs.Count - 2)); // v1.1.1: template carries the count; the count was printed twice
            }
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// BBS: 1-line compact status (HP/Gold/Mana/Level with XP%)
    /// </summary>
    protected void ShowBBSStatusLine()
    {
        // v1.2.3: wraps between its parts at UIHelper.WrapWidth (only very large values need it), continuing
        // indented 1 like the row. base.lv_label carries its own space and colon.
        float hpPct = currentPlayer.MaxHP > 0 ? (float)currentPlayer.HP / currentPlayer.MaxHP : 0;
        var segments = new List<List<ChromeRun>>
        {
            new() { new("gray", $" {Loc.Get("status.hp")}:"),
                    new(hpPct > 0.5f ? "bright_green" : hpPct > 0.25f ? "yellow" : "bright_red", $"{currentPlayer.HP}/{currentPlayer.MaxHP}") },
            new() { new("gray", $" {Loc.Get("status.gold_label")}:"), new("yellow", $"{currentPlayer.Gold:N0}") },
        };
        if (currentPlayer.IsManaClass)
            segments.Add(new() { new("gray", $" {Loc.Get("status.mp")}:"), new("blue", $"{currentPlayer.Mana}/{currentPlayer.MaxMana}") });
        else
            segments.Add(new() { new("gray", $" {Loc.Get("status.sta")}:"),
                                 new("yellow", $"{currentPlayer.CurrentCombatStamina}/{currentPlayer.MaxCombatStamina}") });
        var level = new List<ChromeRun> { new("gray", Loc.Get("base.lv_label")), new("cyan", $"{currentPlayer.Level}") };
        if (currentPlayer.Level < GameConfig.MaxLevel)
        {
            long curXP = currentPlayer.Experience;
            long nextXP = GameConfig.GetExperienceForLevel(currentPlayer.Level + 1);
            long prevXP = GameConfig.GetExperienceForLevel(currentPlayer.Level);
            long xpInto = curXP - prevXP;
            long xpNeed = nextXP - prevXP;
            int pct = xpNeed > 0 ? (int)((xpInto * 100) / xpNeed) : 0;
            level.Add(new("gray", $"({Math.Clamp(pct, 0, 100)}%)"));
        }
        segments.Add(level);
        WriteChromeSegments(segments, 0, 1, " ");
        terminal.WriteLine("");
    }

    /// <summary>
    /// BBS: 1-line compact quick command bar
    /// </summary>
    protected void ShowBBSQuickCommands()
    {
        var npcsHere = GetLiveNPCsAtLocation();
        terminal.SetColor("darkgray");
        terminal.Write(" ["); terminal.SetColor("bright_yellow"); terminal.Write("%"); terminal.SetColor("darkgray"); terminal.Write("]");
        terminal.SetColor("white"); terminal.Write(Loc.Get("base.qc_status_suffix") + " ");
        terminal.SetColor("darkgray"); terminal.Write("["); terminal.SetColor("bright_yellow"); terminal.Write("*"); terminal.SetColor("darkgray"); terminal.Write("]");
        terminal.SetColor("white"); terminal.Write(Loc.Get("base.qc_inv") + " ");
        terminal.SetColor("darkgray"); terminal.Write("["); terminal.SetColor("bright_yellow"); terminal.Write("?"); terminal.SetColor("darkgray"); terminal.Write("]");
        terminal.SetColor("white"); terminal.Write(Loc.Get("base.qc_help") + " ");
        if (npcsHere.Count > 0)
        {
            terminal.SetColor("darkgray"); terminal.Write("["); terminal.SetColor("bright_yellow"); terminal.Write("0"); terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("white"); terminal.Write($" {Loc.Get("base.qc_talk")} ({npcsHere.Count}) ");
        }
        terminal.SetColor("darkgray"); terminal.Write("["); terminal.SetColor("bright_yellow"); terminal.Write("~"); terminal.SetColor("darkgray"); terminal.Write("]");
        terminal.SetColor("white"); terminal.Write(Loc.Get("base.qc_prefs") + " ");
        terminal.WriteLine("");
    }

    /// <summary>
    /// BBS: Render a row of menu items. Each tuple is (key, keyColor, label).
    /// </summary>
    protected void ShowBBSMenuRow(params (string key, string color, string label)[] items)
    {
        terminal.Write(" ");
        foreach (var (key, color, label) in items)
        {
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor(color); terminal.Write(key);
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("white"); terminal.Write(label + " ");
        }
        terminal.WriteLine("");
    }

    /// <summary>
    /// BBS: Full compact display wrapper - header, description, NPCs, then caller adds menu, then status+commands.
    /// Intended to be used as: ShowBBSHeader → description → ShowBBSNPCs → menu → ShowBBSFooter
    /// </summary>
    protected void ShowBBSFooter()
    {
        terminal.WriteLine("");
        ShowBBSStatusLine();
        ShowBBSQuickCommands();
    }

    /// <summary>
    /// Get user choice
    /// </summary>
    protected virtual async Task<string> GetUserChoice()
    {
        if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
        {
            var player = GetCurrentPlayer();
            if (player != null)
            {
                double hpPct = player.MaxHP > 0 ? (double)player.HP / player.MaxHP : 1.0;
                string hpColor = hpPct < 0.25 ? "red" : hpPct < 0.50 ? "yellow" : "bright_green";
                terminal.Write("[", "white");
                terminal.Write(Loc.Get("base.prompt_hp", player.HP), hpColor);
                if (player.IsManaClass)
                    terminal.Write(" " + Loc.Get("base.prompt_mp", player.Mana), "cyan");
                else
                    terminal.Write(" " + Loc.Get("base.prompt_st", player.CurrentCombatStamina), "yellow");
                terminal.Write("] ", "white");
            }
            var promptName = GetMudPromptName();
            terminal.Write($"{promptName}", "bright_white");
            // v0.64.2: "| look to redraw" hint removed from the prompt --
            // screens auto-redraw now (AutoLook), so the hint was noise on
            // every single prompt line. The `look` command itself still works
            // for anyone who wants a manual redraw.
            terminal.Write(" > ", "bright_white");
            return await terminal.GetInput("");
        }
        terminal.SetColor("bright_white");
        return await GetChoice();
    }

    /// <summary>
    /// Short location name shown in the MUD streaming prompt, e.g. "Inn > ".
    /// Defaults to the localized location name via `GetLocationName(LocationId)`,
    /// which routes through `location.name.{enum}` loc keys. Override in subclasses
    /// only when the prompt needs dynamic content beyond the location name (e.g.
    /// Dungeon prepends the current floor number).
    /// </summary>
    protected virtual string GetMudPromptName()
    {
        return GetLocationName(LocationId);
    }

    /// <summary>
    /// Flavor lines printed occasionally in MUD streaming mode to make the world feel alive.
    /// Return null (default) to suppress ambient messages for a location.
    /// </summary>
    protected virtual string[]? GetAmbientMessages() => null;

    /// <summary>
    /// Try to process global quick commands (* for inventory, ? for help, etc.)
    /// Returns (handled, shouldExit) - if handled is true, the command was processed
    /// </summary>
    protected async Task<(bool handled, bool shouldExit)> TryProcessGlobalCommand(string choice)
    {
        if (string.IsNullOrWhiteSpace(choice))
            return (false, false);

        var upperChoice = choice.ToUpper().Trim();

        // MUD streaming mode: `look` reprints the location banner (MUD convention).
        // Single-letter `l` is intentionally excluded to avoid conflicting with location
        // menu keys (e.g. [L]evel Raise at Level Master, [L]eave, etc.).
        if (UsurperRemake.BBS.DoorMode.IsMudServerMode && upperChoice == "LOOK")
        {
            _locationEntryDisplayed = false;
            _skipNextRedraw = false;
            return (true, false);
        }

        // Handle slash commands (works from any location)
        if (choice.StartsWith("/"))
        {
            // MUD mode: route chat through in-memory system (instant delivery)
            if (UsurperRemake.Server.SessionContext.IsActive)
            {
                var handled = await UsurperRemake.Server.MudChatSystem.TryProcessCommand(choice.Trim(), terminal);
                if (handled)
                {
                    var cmd = choice.Trim().Split(' ')[0].TrimStart('/').ToLowerInvariant();
                    if (IsInfoDisplayCommand(cmd))
                    {
                        // Info commands produce multi-line output — pause before redraw
                        await terminal.PressAnyKey();
                    }
                    else
                    {
                        // Chat commands: skip menu redraw so conversation stays visible
                        _skipNextRedraw = true;
                    }
                    return (true, false);
                }
            }
            // Legacy online mode: route through SQLite-polled chat system
            else if (OnlineChatSystem.IsActive)
            {
                var handled = await OnlineChatSystem.Instance!.TryProcessCommand(choice.Trim(), terminal);
                if (handled)
                {
                    var cmd = choice.Trim().Split(' ')[0].TrimStart('/').ToLowerInvariant();
                    if (IsInfoDisplayCommand(cmd))
                        await terminal.PressAnyKey();
                    return (true, false);
                }
            }

            return await ProcessSlashCommand(choice.Substring(1).ToLower().Trim());
        }

        switch (upperChoice)
        {
            case "%":
                await ShowStatus();
                return (true, false);
            case "*":
                await ShowInventory();
                return (true, false);
            case "~":
            case "PREFS":
            case "PREFERENCES":
                await ShowPreferencesMenu();
                return (true, false);
            case "0":
            case "TALK":
                if (LocationId == GameLocation.Dungeons)
                    return (false, false); // No NPCs to talk to in the dungeon
                await TalkToNPC();
                return (true, false);
            case "?":
            case "HELP":
                await ShowQuickCommandsHelp();
                return (true, false);
            case "!":
                await BugReportSystem.ReportBug(terminal, currentPlayer);
                return (true, false);
            default:
                return (false, false);
        }
    }

    /// <summary>v1.1.13: /train goes where the town map allows a direct walk to the Level Master (Main Street).</summary>
    internal static bool CanTravelToLevelMaster(GameLocation from) =>
        from != GameLocation.Master && LocationManager.Instance.CanNavigateTo(from, GameLocation.Master);

    /// <summary>v1.1.13: /train. Moves to the Level Master the way a menu exit does, or says how to get there.</summary>
    protected async Task GoToLevelMaster()
    {
        if (LocationId == GameLocation.Master)
        {
            terminal.WriteLine($"  {Loc.Get("base.train_already_here")}", "yellow");
            await Pacing.Wait(800);
            return;
        }
        if (CanTravelToLevelMaster(LocationId))
        {
            await NavigateToLocation(GameLocation.Master); // throws LocationExitException, like a menu exit
            return;
        }
        terminal.WriteLine($"  {Loc.Get(MainStreetLocation.StreetTextKey("base.train_how", currentPlayer))}", "yellow");
        await Pacing.Wait(1500);
    }

    protected void ShowLocalLevelUp(Character currentPlayer, int levelsGained)
    {
        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        UIHelper.WriteRow(terminal, $"  {Loc.Get("base.level_up", currentPlayer.Level)}");

        // v0.65.4: announce what unlocked and what's next, so progression is visible
        // instead of new abilities silently appearing in the quickbar.
        int fromLevel = currentPlayer.Level - levelsGained + 1;
        var justUnlocked = UsurperRemake.Systems.ProgressionRoadmap.GetAllUnlocks(currentPlayer)
            .Where(u => u.Level >= fromLevel && u.Level <= currentPlayer.Level).ToList();
        foreach (var u in justUnlocked)
        {
            terminal.SetColor("bright_cyan");
            UIHelper.WriteRow(terminal, $"  {Loc.Get(u.IsSpell ? "base.new_spell_unlocked" : "base.new_ability_unlocked", u.Name)}");
        }
        var nextUnlock = UsurperRemake.Systems.ProgressionRoadmap.GetNextUnlocks(currentPlayer, 1);
        if (nextUnlock.Count > 0)
        {
            terminal.SetColor("gray");
            UIHelper.WriteRow(terminal, $"  {Loc.Get("base.next_unlock", nextUnlock[0].Name, nextUnlock[0].Level)}");
        }

        terminal.SetColor("yellow");
        if (currentPlayer.TrainingPoints > 0)
            UIHelper.WriteRow(terminal, $"  {Loc.Get(MainStreetLocation.StreetTextKey("base.training_points_hint", currentPlayer))}");
        // v1.1.13: level 10 is a milestone worth a line of its own
        if (ReachedLevelTenWithPoints(fromLevel, currentPlayer.Level, currentPlayer.TrainingPoints))
        {
            terminal.SetColor("bright_yellow");
            UIHelper.WriteRow(terminal, $"  {Loc.Get("base.level_ten_milestone", currentPlayer.TrainingPoints)}");
        }
        terminal.SetColor("white");
        terminal.WriteLine("");

        // Show Level Master hint on first level-up
        HintSystem.Instance.TryShowHint(HintSystem.HINT_LEVEL_MASTER, terminal, currentPlayer);

        // v0.60.3: GMCP Char.Skills.List re-emit on level-up so MUD clients
        // see newly-unlocked abilities and spells without manual refresh.
        UsurperRemake.Server.GmcpBridge.EmitSkillsList(currentPlayer);
    }

    /// <summary>v1.1.13: true when a level-up took the player to level 10 (or past it) with points to spend.</summary>
    internal static bool ReachedLevelTenWithPoints(int fromLevel, int toLevel, int trainingPoints) =>
        fromLevel <= 10 && toLevel >= 10 && trainingPoints > 0;

    /// <summary>
    /// Process slash commands like /stats, /quests, /time, etc.
    /// </summary>
    protected async Task<(bool handled, bool shouldExit)> ProcessSlashCommand(string command)
    {
        // Phase 9: "/settings" with optional args (e.g., "/settings lang es",
        // "/settings sr on") — handled before the bare-token switch.
        if (command.StartsWith("settings ") || command.StartsWith("set "))
        {
            int firstSpace = command.IndexOf(' ');
            string args = firstSpace > 0 ? command.Substring(firstSpace + 1).Trim() : "";
            await HandleSettingsCommand(args);
            return (true, false);
        }

        switch (command)
        {
            case "":
            case "?":
            case "help":
            case "commands":
                await ShowQuickCommandsHelp();
                return (true, false);

            case "s":
            case "st":
            case "stats":
            case "status":
                await ShowStatus();
                return (true, false);

            case "i":
            case "inv":
            case "inventory":
                await ShowInventory();
                return (true, false);

            case "q":
            case "quest":
            case "quests":
            case "contract":
            case "contracts": // v0.65.3: players looked for a /contracts command for Sellsword Hall merc contracts; they live in the quest list
                await ShowActiveQuests();
                return (true, false);

            case "journal":
            case "jo":
            case "next":
            case "todo":
                // v0.64.2: The Adventurer's Journal -- "what should I do now?"
                await ShowJournal();
                return (true, false);

            case "train":
            case "training":
                // v1.1.13: to the Level Master, or how to get there
                await GoToLevelMaster();
                return (true, false);

            case "path":
            case "roadmap":
                // v0.65.4: The Path Ahead -- next ability/spell unlocks + next story gate.
                await ShowProgressionRoadmap();
                return (true, false);

            case "g":
            case "gold":
                await ShowGoldStatus();
                return (true, false);

            case "h":
            case "hp":
            case "health":
                await ShowHealthStatus();
                return (true, false);

            case "gear":
            case "eq":
            case "equipment":
                await ShowGearWithTeamSelection();
                return (true, false);

            case "p":
            case "pref":
            case "prefs":
            case "preferences":
                await ShowPreferencesMenu();
                return (true, false);

            case "pot":
            case "potion":
                await UseQuickPotion();
                return (true, false);

            case "j":
            case "herb":
            case "herbs":
                await HomeLocation.UseHerbMenu(currentPlayer, terminal);
                return (true, false);

            case "antidote":
                if (currentPlayer.Antidotes > 0 && (currentPlayer.Poison > 0 || currentPlayer.HasStatus(StatusEffect.Poisoned)))
                {
                    currentPlayer.Antidotes--;
                    currentPlayer.Poison = 0;
                    currentPlayer.PoisonTurns = 0;
                    currentPlayer.RemoveStatus(StatusEffect.Poisoned);
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("base.antidote_used"));
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("base.antidotes_remaining", currentPlayer.Antidotes, currentPlayer.MaxAntidotes));
                    await Pacing.Wait(1500);
                }
                else if (currentPlayer.Antidotes > 0)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("base.not_poisoned"));
                    await Pacing.Wait(1000);
                }
                else
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("base.no_antidotes"));
                    await Pacing.Wait(1000);
                }
                return (true, false);

            case "bug":
            case "report":
            case "bugreport":
                await BugReportSystem.ReportBug(terminal, currentPlayer);
                return (true, false);

            case "mail":
            case "mailbox":
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    await ShowMailbox();
                else
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"  {Loc.Get("base.online_only_mail")}");
                    await Pacing.Wait(1500);
                }
                return (true, false);

            case "trade":
            case "trades":
            case "package":
            case "packages":
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    await ShowTradeMenu();
                else
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"  {Loc.Get("base.online_only_trade")}");
                    await Pacing.Wait(1500);
                }
                return (true, false);

            case "bounty":
            case "bounties":
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    await ShowBountyMenu();
                else
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"  {Loc.Get("base.online_only_bounties")}");
                    await Pacing.Wait(1500);
                }
                return (true, false);

            case "auction":
            case "ah":
            case "market":
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    await ShowAuctionMenu();
                else
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"  {Loc.Get("base.online_only_auction")}");
                    await Pacing.Wait(1500);
                }
                return (true, false);

            case "m":
            case "mat":
            case "mats":
            case "materials":
                await ShowMaterials();
                return (true, false);

            case "boss":
            case "worldboss":
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    await WorldBossSystem.Instance.ShowWorldBossUI(currentPlayer, terminal);
                else
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"  {Loc.Get("base.online_only_boss")}");
                    await Pacing.Wait(1500);
                }
                return (true, false);

            case "t":
            case "time":
                ShowGameTime();
                await terminal.PressAnyKey();
                return (true, false);

            case "compact":
            case "mobile":
                currentPlayer.CompactMode = !currentPlayer.CompactMode;
                GameConfig.CompactMode = currentPlayer.CompactMode;
                terminal.WriteLine(currentPlayer.CompactMode
                    ? $"  {Loc.Get("base.compact_enabled")}"
                    : $"  {Loc.Get("base.compact_disabled")}", "green");
                await GameEngine.Instance.SaveCurrentGame();
                await Pacing.Wait(1000);
                return (true, false);

            case "autolook":
            case "autodraw":
                // Online/MUD only — single-player already redraws every turn
                if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
                {
                    currentPlayer.AutoLook = !currentPlayer.AutoLook;
                    GameConfig.AutoLook = currentPlayer.AutoLook;
                    terminal.WriteLine(currentPlayer.AutoLook
                        ? $"  {Loc.Get("base.autolook_enabled")}"
                        : $"  {Loc.Get("base.autolook_disabled")}", "green");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                }
                return (true, false);

            case "town":
            case "townhall":
                await ShowTownHall();
                return (true, false);

            // v0.60.5 security removal: bare-word "settings" / "set" aliases
            // removed per security report. Both opened ShowPreferencesMenu --
            // legitimate per-player prefs (combat speed, language, etc.) -- but
            // the surface area was confusing in admin/sysop contexts and didn't
            // need three different ways to reach the same menu. Players use the
            // canonical "~", "prefs", "pref", or "preferences" entries instead
            // (case "~"/"PREFS"/"PREFERENCES" at the bare-keystroke handler
            // above, and case "pref"/"prefs"/"preferences" at the slash-command
            // handler below). The "/settings KEY VALUE" prefix form at the top
            // of ProcessSlashCommand is preserved for the Electron client which
            // sends explicit key-value settings updates.

            case "founders":
            case "statues":
            case "hall":
                // Show all alpha-era founder statues across all three placements,
                // not just one location. Keys to a hub-style picker first.
                await ShowFounderHubMenu();
                return (true, false);

            default:
                terminal.WriteLine("");
                terminal.SetColor("red");
                terminal.WriteLine($"  {Loc.Get("base.unknown_command", command)}");
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("base.type_help")}");
                terminal.WriteLine("");
                await terminal.PressAnyKey();
                return (true, false);
        }
    }

    /// <summary>v1.2.5: a help screen argument placeholder such as "<msg>", in the player's language.</summary>
    internal static string HelpArg(string name) => Loc.Get("base.help_arg_" + name);

    /// <summary>
    /// Show quick commands help
    /// </summary>
    protected async Task ShowQuickCommandsHelp()
    {
        if (IsScreenReader)
        {
            await ShowQuickCommandsHelpSR();
            return;
        }

        // Helper: write colored content then pad to 78 visible chars + closing ║
        void WriteBoxLine(Action writeContent, int contentChars)
        {
            terminal.SetColor("bright_cyan");
            terminal.Write("║");
            writeContent();
            int pad = 78 - contentChars;
            if (pad > 0) terminal.Write(new string(' ', pad));
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("║");
        }

        // v1.2.5: a command row; a description too long for the box wraps onto rows under itself.
        // leadChars is the width written by writeLead (the command part); a row that fits is unchanged.
        void WriteCmdRow(Action writeLead, int leadChars, string desc)
        {
            var parts = leadChars + 1 + TextWidth.Width(desc) <= 78
                ? new List<string> { desc }
                : UsurperRemake.UI.UIHelper.WordWrap(desc, 78 - leadChars - 1);
            for (int i = 0; i < parts.Count; i++)
            {
                string part = parts[i];
                bool first = i == 0;
                WriteBoxLine(() =>
                {
                    if (first) writeLead(); else terminal.Write(new string(' ', leadChars));
                    terminal.SetColor("white");
                    terminal.Write($" {part}");
                }, leadChars + 1 + TextWidth.Width(part));
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗");
        var helpTitle = Loc.Get("base.quick_commands");
        int helpTitlePad = (78 - TextWidth.Width(helpTitle)) / 2;
        WriteBoxLine(() => { terminal.SetColor("white"); terminal.Write(new string(' ', helpTitlePad) + helpTitle); }, helpTitlePad + TextWidth.Width(helpTitle));
        terminal.SetColor("bright_cyan");
        terminal.WriteLine("╠══════════════════════════════════════════════════════════════════════════════╣");
        var helpSubtitle = "  " + Loc.Get("base.help_commands_work");
        WriteBoxLine(() => { terminal.SetColor("white"); terminal.Write(helpSubtitle); }, TextWidth.Width(helpSubtitle));
        WriteBoxLine(() => { }, 0);

        // Slash commands with aliases; v1.2.5: the word between them is base.or, the commands stay as typed
        string or = Loc.Get("base.or");
        void WriteCmdAlias(string cmd, string alias, string desc)
        {
            // v1.2.5: the width counts an alias past 4 (/next, /roadmap), so the frame closes at 80
            WriteCmdRow(() =>
            {
                terminal.Write(" ");
                terminal.SetColor("cyan");
                terminal.Write(TextWidth.PadRight(cmd, 10));
                terminal.SetColor("gray");
                terminal.Write($" {or} ");
                terminal.SetColor("cyan");
                terminal.Write(TextWidth.PadRight(alias, 4));
            }, 1 + Math.Max(10, cmd.Length) + or.Length + 2 + Math.Max(4, alias.Length), desc);
        }

        // Slash commands without aliases
        void WriteCmd(string cmd, string desc)
        {
            WriteCmdRow(() =>
            {
                terminal.Write(" ");
                terminal.SetColor("cyan");
                terminal.Write(TextWidth.PadRight(cmd, 18));
            }, 1 + Math.Max(18, cmd.Length), desc);
        }

        WriteCmdAlias("/stats", "%", Loc.Get("base.help_stats"));
        WriteCmdAlias("/inventory", "*", Loc.Get("base.help_inventory"));
        WriteCmdAlias("/quests", "/q", Loc.Get("base.help_quests"));
        WriteCmdAlias("/journal", "/next", Loc.Get("journal.help")); // v0.64.2
        WriteCmdAlias("/path", "/roadmap", Loc.Get("base.help_path")); // v1.0.5: was only reachable by knowing the command
        WriteCmd("/train", Loc.Get("base.help_train")); // v1.1.13: /train
        if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
            WriteCmd("look", Loc.Get("base.help_look")); // v0.64.2: prompt hint removed; documented here instead
        WriteCmdAlias("/gold", "/g", Loc.Get("base.help_gold"));
        WriteCmdAlias("/health", "/hp", Loc.Get("base.help_health"));
        WriteCmdAlias("/gear", "/eq", Loc.Get("base.help_gear"));
        WriteCmdAlias("/potion", "/pot", Loc.Get("base.help_potion"));
        WriteCmdAlias("/herb", "/j", Loc.Get("base.help_herb"));
        WriteCmdAlias("/materials", "/mat", Loc.Get("base.help_materials"));
        // v1.0.5: on the MUD server chat dispatch runs first and /t is tell, so
        // advertising /t as time there sent players a "Usage: /tell" error.
        if (UsurperRemake.Server.SessionContext.IsActive)
            WriteCmd("/time", Loc.Get("base.help_time"));
        else
            WriteCmdAlias("/time", "/t", Loc.Get("base.help_time"));
        WriteCmdAlias("/prefs", "/p", Loc.Get("base.help_prefs"));
        WriteCmd("/mail", Loc.Get("base.help_mail"));
        WriteCmd("/trade", Loc.Get("base.help_trade"));
        WriteCmd("/auction", Loc.Get("base.help_auction"));
        WriteCmd("/boss", Loc.Get("base.help_boss"));
        WriteCmd("/town", Loc.Get("base.help_town"));
        WriteCmd("/compact", Loc.Get("base.help_compact"));
        if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
            WriteCmd("/autolook", Loc.Get("base.help_autolook"));
        WriteCmd("/bug", Loc.Get("base.help_bug"));

        WriteBoxLine(() => { }, 0);
        var quickKeysLabel = "  " + Loc.Get("base.help_quick_keys");
        WriteBoxLine(() => { terminal.SetColor("white"); terminal.Write(quickKeysLabel); }, TextWidth.Width(quickKeysLabel));

        void WriteQuickKey(string key, string desc)
        {
            WriteBoxLine(() =>
            {
                terminal.Write(" ");
                terminal.SetColor("bright_yellow");
                terminal.Write(TextWidth.PadRight(key, 2));
                terminal.SetColor("white");
                terminal.Write($" {desc}");
            }, 2 + 1 + TextWidth.Width(desc) + 1);
        }

        WriteQuickKey("*", Loc.Get("base.help_key_inventory"));
        WriteQuickKey("~", Loc.Get("base.help_key_prefs"));
        WriteQuickKey("%", Loc.Get("base.help_key_status"));
        WriteQuickKey("?", Loc.Get("base.help_key_help"));
        WriteQuickKey("!", Loc.Get("base.help_key_bug"));

        // Online/MUD chat commands
        if (UsurperRemake.Server.SessionContext.IsActive || OnlineChatSystem.IsActive)
        {
            WriteBoxLine(() => { }, 0);
            var onlineCmdsLabel = "  " + Loc.Get("base.help_online_commands");
            WriteBoxLine(() => { terminal.SetColor("white"); terminal.Write(onlineCmdsLabel); }, TextWidth.Width(onlineCmdsLabel));

            void WriteOnlineCmd(string cmd, string desc)
            {
                WriteCmdRow(() =>
                {
                    terminal.Write(" ");
                    terminal.SetColor("bright_green");
                    terminal.Write(TextWidth.PadRight(cmd, 20));
                }, 1 + Math.Max(20, cmd.Length), desc);
            }

            WriteOnlineCmd($"/say {HelpArg("msg")}", Loc.Get("base.help_say"));
            WriteOnlineCmd($"/shout {HelpArg("msg")}", Loc.Get("base.help_shout"));
            WriteOnlineCmd($"/tell {HelpArg("name")} {HelpArg("msg")}", Loc.Get("base.help_tell"));
            WriteOnlineCmd($"/emote {HelpArg("action")}", Loc.Get("base.help_emote"));
            WriteOnlineCmd("/who", Loc.Get("base.help_who"));
            WriteOnlineCmd($"/gossip {HelpArg("msg")}", Loc.Get("base.help_gossip"));
            WriteOnlineCmd(Loc.Get("base.help_history_cmd"), Loc.Get("base.help_history"));
            WriteOnlineCmd("/guild", Loc.Get("base.help_guild"));
            WriteOnlineCmd($"/gcreate {HelpArg("name")}", Loc.Get("base.help_gcreate"));
            WriteOnlineCmd($"/ginvite {HelpArg("player")}", Loc.Get("base.help_ginvite"));
            WriteOnlineCmd("/gleave", Loc.Get("base.help_gleave"));
            WriteOnlineCmd($"/gkick {HelpArg("player")}", Loc.Get("base.help_gkick"));
            WriteOnlineCmd($"/gc {HelpArg("msg")}", Loc.Get("base.help_gc"));
            WriteOnlineCmd("/gbank", Loc.Get("base.help_gbank"));
            WriteOnlineCmd("/gdeposit", Loc.Get("base.help_gdeposit"));
            WriteOnlineCmd("/gwithdraw <#>", Loc.Get("base.help_gwithdraw"));
            WriteOnlineCmd($"/grank <p> {HelpArg("rank")}", Loc.Get("base.help_grank"));
            WriteOnlineCmd($"/gtransfer {HelpArg("player")}", Loc.Get("base.help_gtransfer"));
            WriteOnlineCmd($"/ginfo {HelpArg("guild")}", Loc.Get("base.help_ginfo"));

            WriteBoxLine(() => { }, 0);
            var groupCmdsLabel = "  " + Loc.Get("base.help_group_commands");
            WriteBoxLine(() => { terminal.SetColor("white"); terminal.Write(groupCmdsLabel); }, TextWidth.Width(groupCmdsLabel));

            WriteOnlineCmd($"/group {HelpArg("player")}", Loc.Get("base.help_group"));
            WriteOnlineCmd("/leave", Loc.Get("base.help_leave"));
            WriteOnlineCmd("/disband", Loc.Get("base.help_disband"));
            WriteOnlineCmd("/party", Loc.Get("base.help_party"));
            WriteOnlineCmd("/accept", Loc.Get("base.help_accept"));
            WriteOnlineCmd("/deny", Loc.Get("base.help_deny"));
        }

        terminal.SetColor("bright_cyan");
        terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
        terminal.WriteLine("");

        await terminal.PressAnyKey();
    }

    /// <summary>
    private async Task ShowQuickCommandsHelpSR()
    {
        WriteSectionHeader(Loc.Get("base.quick_commands"), "white");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("base.help_commands_work"));
        terminal.WriteLine("");

        // v1.2.5: the commands are written as typed; only base.or and the descriptions are keyed.
        string or = Loc.Get("base.or");
        string SrAliasRow(string cmd, string alias, string desc) => $"{cmd} {or} {alias} {desc}";
        static string SrCmdRow(string cmd, string desc) => $"{cmd} {desc}";
        static string SrDashRow(string cmd, string desc) => $"{cmd} - {desc}";

        terminal.WriteLine(SrAliasRow("/stats", "%", Loc.Get("base.help_stats")));
        terminal.WriteLine(SrAliasRow("/inventory", "*", Loc.Get("base.help_inventory")));
        terminal.WriteLine(SrAliasRow("/quests", "/q", Loc.Get("base.help_quests")));
        terminal.WriteLine(SrAliasRow("/journal", "/next", Loc.Get("journal.help")));
        terminal.WriteLine(SrCmdRow("/train", Loc.Get("base.help_train"))); // v1.1.13: /train
        if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
            terminal.WriteLine(SrCmdRow("look", Loc.Get("base.help_look")));
        terminal.WriteLine(SrAliasRow("/gold", "/g", Loc.Get("base.help_gold")));
        terminal.WriteLine(SrAliasRow("/health", "/hp", Loc.Get("base.help_health")));
        terminal.WriteLine(SrAliasRow("/gear", "/eq", Loc.Get("base.help_gear")));
        terminal.WriteLine(SrAliasRow("/potion", "/pot", Loc.Get("base.help_potion")));
        terminal.WriteLine(SrAliasRow("/herb", "/j", Loc.Get("base.help_herb")));
        terminal.WriteLine(SrAliasRow("/materials", "/mat", Loc.Get("base.help_materials")));
        terminal.WriteLine(SrAliasRow("/time", "/t", Loc.Get("base.help_time")));
        terminal.WriteLine(SrAliasRow("/prefs", "/p", Loc.Get("base.help_prefs")));
        terminal.WriteLine(SrCmdRow("/mail", Loc.Get("base.help_mail")));
        terminal.WriteLine(SrCmdRow("/trade", Loc.Get("base.help_trade")));
        terminal.WriteLine(SrCmdRow("/auction", Loc.Get("base.help_auction")));
        terminal.WriteLine(SrCmdRow("/boss", Loc.Get("base.help_boss")));
        terminal.WriteLine(SrCmdRow("/town", Loc.Get("base.help_town")));
        terminal.WriteLine(SrCmdRow("/compact", Loc.Get("base.help_compact")));
        if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
            terminal.WriteLine(SrCmdRow("/autolook", Loc.Get("base.help_autolook")));
        terminal.WriteLine(SrCmdRow("/bug", Loc.Get("base.help_bug")));
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("base.help_quick_keys"));
        terminal.WriteLine($"* {Loc.Get("base.help_key_inventory")}");
        terminal.WriteLine($"~ {Loc.Get("base.help_key_prefs")}");
        terminal.WriteLine($"% {Loc.Get("base.help_key_status")}");
        terminal.WriteLine($"? {Loc.Get("base.help_key_help")}");
        terminal.WriteLine($"! {Loc.Get("base.help_key_bug")}");

        if (UsurperRemake.Server.SessionContext.IsActive || OnlineChatSystem.IsActive)
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("base.help_online_commands"));
            terminal.WriteLine(SrCmdRow($"/say {HelpArg("msg")}", Loc.Get("base.help_say")));
            terminal.WriteLine(SrCmdRow($"/shout {HelpArg("msg")}", Loc.Get("base.help_shout")));
            terminal.WriteLine(SrCmdRow($"/tell {HelpArg("name")} {HelpArg("msg")}", Loc.Get("base.help_tell")));
            terminal.WriteLine(SrCmdRow($"/emote {HelpArg("action")}", Loc.Get("base.help_emote")));
            terminal.WriteLine(SrCmdRow("/who", Loc.Get("base.help_who")));
            terminal.WriteLine(SrCmdRow($"/gossip {HelpArg("msg")}", Loc.Get("base.help_gossip")));
            terminal.WriteLine($"{Loc.Get("base.help_history_cmd")} {Loc.Get("base.help_history")}");
            terminal.WriteLine(SrDashRow("/guild", Loc.Get("base.help_guild")));
            terminal.WriteLine(SrDashRow($"/gcreate {HelpArg("name")}", Loc.Get("base.help_gcreate")));
            terminal.WriteLine(SrDashRow($"/ginvite {HelpArg("player")}", Loc.Get("base.help_ginvite")));
            terminal.WriteLine(SrDashRow("/gleave", Loc.Get("base.help_gleave")));
            terminal.WriteLine(SrDashRow($"/gkick {HelpArg("player")}", Loc.Get("base.help_gkick")));
            terminal.WriteLine(SrDashRow($"/gc {HelpArg("msg")}", Loc.Get("base.help_gc")));
            terminal.WriteLine(SrDashRow("/gbank", Loc.Get("base.help_gbank")));
            terminal.WriteLine(SrDashRow("/gdeposit", Loc.Get("base.help_gdeposit")));
            terminal.WriteLine(SrDashRow("/gwithdraw <#>", Loc.Get("base.help_gwithdraw")));
            terminal.WriteLine(SrDashRow($"/grank <p> {HelpArg("rank")}", Loc.Get("base.help_grank")));
            terminal.WriteLine(SrDashRow($"/gtransfer {HelpArg("player")}", Loc.Get("base.help_gtransfer")));
            terminal.WriteLine(SrDashRow($"/ginfo {HelpArg("guild")}", Loc.Get("base.help_ginfo")));
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("base.help_group_commands"));
            terminal.WriteLine(SrDashRow($"/group {HelpArg("player")}", Loc.Get("base.help_group")));
            terminal.WriteLine(SrDashRow("/leave", Loc.Get("base.help_leave")));
            terminal.WriteLine(SrDashRow("/disband", Loc.Get("base.help_disband")));
            terminal.WriteLine(SrDashRow("/party", Loc.Get("base.help_party")));
            terminal.WriteLine(SrDashRow("/accept", Loc.Get("base.help_accept")));
            terminal.WriteLine(SrDashRow("/deny", Loc.Get("base.help_deny")));
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// v0.65.4: "The Path Ahead" -- the class progression ladder made visible. Shows current level +
    /// XP to next, the next 3 ability/spell unlocks, and the next story gate. Reframes every mid-game
    /// "dead zone" as a countdown. Reachable via /path, /roadmap, and [P] Path at the Level Master.
    /// </summary>
    protected async Task ShowProgressionRoadmap()
    {
        var player = currentPlayer;
        if (player == null) return;

        terminal.WriteLine("");
        WriteBoxHeader(Loc.Get("path.header"), "bright_cyan");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine($"  {Loc.Get("path.level_line", player.ClassName, player.Level)}");
        if (player.Level < 100)
        {
            long nextXp = GameConfig.GetExperienceForLevel(player.Level + 1);
            long remaining = Math.Max(0, nextXp - player.Experience);
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("path.xp_to_next", player.Experience, nextXp, remaining)}");
        }
        terminal.WriteLine("");

        // Next ability/spell unlocks
        var upcoming = UsurperRemake.Systems.ProgressionRoadmap.GetNextUnlocks(player, 3);
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  {Loc.Get("path.next_unlocks")}");
        if (upcoming.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"    {Loc.Get("path.no_more_unlocks")}");
        }
        else
        {
            foreach (var u in upcoming)
            {
                terminal.SetColor("cyan");
                string kind = Loc.Get(u.IsSpell ? "path.kind_spell" : "path.kind_ability");
                terminal.WriteLine($"    {Loc.Get("path.unlock_line", u.Level, u.Name, kind)}");
            }
        }
        terminal.WriteLine("");

        // Next story gate (Old God boss floor or seal floor)
        var gate = UsurperRemake.Systems.ProgressionRoadmap.GetNextStoryGate(player);
        terminal.SetColor("bright_magenta");
        terminal.WriteLine($"  {Loc.Get("path.next_story")}");
        if (gate == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"    {Loc.Get("path.no_more_story")}");
        }
        else
        {
            terminal.SetColor("magenta");
            string label = gate.Value.isOldGod ? Loc.Get("path.gate_old_god") : Loc.Get("path.gate_seal");
            terminal.WriteLine($"    {Loc.Get("path.gate_line", gate.Value.floor, label)}");
        }
        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// Show active quests summary
    /// </summary>
    protected virtual async Task ShowActiveQuests()
    {
        var playerName = currentPlayer?.Name2 ?? currentPlayer?.DisplayName ?? "";
        var activeQuests = QuestSystem.GetActiveQuestsForPlayer(playerName);

        if (activeQuests == null || activeQuests.Count == 0)
        {
            terminal.WriteLine("");
            WriteBoxHeader(Loc.Get("base.active_quests"), "bright_magenta");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("base.no_active_quests")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        // v0.65.3: paginate so every quest/contract is viewable. The old display truncated at 8
        // with an "and N more" line the player couldn't scroll past (the only key wiped + redrew).
        const int perPage = 4;
        int totalPages = (activeQuests.Count + perPage - 1) / perPage;
        int page = 0;

        while (true)
        {
            terminal.ClearScreen();
            terminal.WriteLine("");
            string header = totalPages > 1
                ? $"{Loc.Get("base.active_quests")}  ({Loc.Get("ui.page", page + 1, totalPages)})"
                : Loc.Get("base.active_quests");
            WriteBoxHeader(header, "bright_magenta");

            foreach (var quest in activeQuests.Skip(page * perPage).Take(perPage))
            {
                terminal.SetColor("bright_yellow");
                string tag = quest.IsMercContract ? $" {Loc.Get("base.quest_contract_tag")}" : "";
                terminal.WriteLine($"  {quest.GetDisplayTitle()}{tag}");
                terminal.SetColor("gray");
                terminal.WriteLine($"    {Loc.Get("base.quest_type")}: {quest.GetTargetDescription()}  |  {quest.GetDifficultyString()}  |  {Loc.Get("base.quest_days_left", quest.DaysRemaining)}");

                // Show objectives with progress
                if (quest.Objectives != null && quest.Objectives.Count > 0)
                {
                    foreach (var obj in quest.Objectives)
                    {
                        bool done = obj.IsComplete;
                        string check = done ? "X" : " ";
                        string progress = obj.RequiredProgress > 1
                            ? $" ({obj.CurrentProgress}/{obj.RequiredProgress})"
                            : "";
                        terminal.SetColor(done ? "green" : "white");
                        terminal.WriteLine($"    [{check}] {obj.GetDisplayDescription()}{progress}");
                    }
                }
                else
                {
                    // Quests without structured objectives — show target info
                    if (!string.IsNullOrEmpty(quest.TargetNPCName))
                    {
                        terminal.SetColor("white");
                        terminal.WriteLine($"    {Loc.Get("base.quest_target")}: {quest.TargetNPCName}");
                    }
                }

                // Show reward
                if (quest.BountyGold > 0)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"    {Loc.Get("base.quest_reward")}: {quest.BountyGold:N0} {Loc.Get("ui.gold")}");
                }
                else
                {
                    long reward = quest.CalculateReward(currentPlayer?.Level ?? 1);
                    if (reward > 0)
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine($"    {Loc.Get("base.quest_reward")}: {reward:N0} {quest.RewardType.ToString().ToLower()}");
                    }
                }
                terminal.WriteLine("");
            }

            if (totalPages <= 1)
            {
                await terminal.PressAnyKey();
                return;
            }

            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("base.quest_pager_nav")}");
            var nav = (await terminal.GetInput("")).Trim().ToUpper();
            if (nav == "N" && page < totalPages - 1) page++;
            else if (nav == "P" && page > 0) page--;
            else if (nav == "B" || nav == "Q" || string.IsNullOrEmpty(nav)) return;
        }
    }

    /// <summary>
    /// v0.64.2: The Adventurer's Journal (/journal, /next, /todo) -- one
    /// screen that answers "what should I do now?". Four priority-ordered
    /// sections: NEXT STEP (recommendation ladder), IN PROGRESS (quests /
    /// contracts / companion quests), READY TO SPEND (training points,
    /// banked level-ups, claimable blessing), THE WORLD (seals, next Old
    /// God, remembered dungeon floor). Pure read over existing state via
    /// online / BBS / screen reader.
    /// </summary>
    protected virtual async Task ShowJournal()
    {
        bool sr = GameConfig.ScreenReaderMode;
        var player = currentPlayer;
        if (player == null) return;

        terminal.WriteLine("");
        if (sr)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("journal.title"));
        }
        else
        {
            WriteBoxHeader(Loc.Get("journal.title"), "bright_cyan", width: 77);
        }
        terminal.WriteLine("");

        // NEXT STEP (always shown)
        var next = JournalSystem.GetNextStep(player);
        string nextText = next.Text(player);
        terminal.SetColor("bright_yellow");
        if (sr)
            UIHelper.WriteRow(terminal, $"{Loc.Get("journal.section_next")}: {nextText}");
        else
        {
            terminal.WriteLine($"  > {Loc.Get("journal.section_next")}");
            terminal.SetColor("bright_white");
            UIHelper.WriteRow(terminal, $"    {nextText}");
        }
        terminal.WriteLine("");

        // IN PROGRESS
        var progress = JournalSystem.BuildInProgressLines(player);
        if (progress.Count > 0)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(sr ? Loc.Get("journal.section_progress") : $"  {Loc.Get("journal.section_progress")}");
            foreach (var (text, color) in progress)
            {
                terminal.SetColor(sr ? "white" : color);
                UIHelper.WriteRow(terminal, sr ? text.TrimStart() : $"    {text}");
            }
            terminal.WriteLine("");
        }

        // READY TO SPEND / CLAIM
        var claims = JournalSystem.BuildClaimLines(player);
        if (claims.Count > 0)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(sr ? Loc.Get("journal.section_claim") : $"  {Loc.Get("journal.section_claim")}");
            foreach (var (text, color) in claims)
            {
                terminal.SetColor(sr ? "white" : color);
                UIHelper.WriteRow(terminal, sr ? text : $"    {text}");
            }
            terminal.WriteLine("");
        }

        // THE WORLD
        var world = JournalSystem.BuildWorldLines(player);
        if (world.Count > 0)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(sr ? Loc.Get("journal.section_world") : $"  {Loc.Get("journal.section_world")}");
            foreach (var (text, color) in world)
            {
                terminal.SetColor(sr ? "white" : color);
                UIHelper.WriteRow(terminal, sr ? text : $"    {text}");
            }
            terminal.WriteLine("");
        }

        terminal.SetColor("darkgray");
        UIHelper.WriteRow(terminal, sr ? Loc.Get("journal.footer") : $"  {Loc.Get("journal.footer")}");
        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Show crafting materials collection
    /// </summary>
    protected async Task ShowMaterials()
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("base.crafting_materials"), "bright_magenta");
        terminal.WriteLine("");

        bool hasAny = false;
        foreach (var matDef in GameConfig.CraftingMaterials)
        {
            int count = 0;
            currentPlayer?.CraftingMaterials?.TryGetValue(matDef.Id, out count);

            if (count > 0)
            {
                hasAny = true;
                terminal.SetColor(matDef.Color);
                terminal.Write($"  {matDef.LocName}");
                terminal.SetColor("white");
                terminal.Write($" x{count}");
                terminal.SetColor("gray");
                // v1.2.5: the description wraps under itself so the row fits 79 columns (it was up to 100)
                string matPrefix = $"  {matDef.LocName} x{count}  -- ";
                var matRows = UIHelper.WrapAfterPrefix(matPrefix, matDef.LocDescription);
                terminal.WriteLine($"  -- {matRows[0]}");
                foreach (var more in matRows.Skip(1))
                    terminal.WriteLine(new string(' ', TextWidth.Width(matPrefix)) + more);
                terminal.SetColor("darkgray");
                terminal.WriteLine($"    {Loc.Get("base.mat_found_floors", matDef.FloorMin, matDef.FloorMax)}");
                terminal.WriteLine("");
            }
        }

        if (!hasAny)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("base.no_materials")}");
            terminal.WriteLine("");
            terminal.SetColor("darkgray");
            terminal.WriteLine($"  {Loc.Get("base.materials_hint1")}");
            terminal.WriteLine($"  {Loc.Get("base.materials_hint2")}");
            terminal.WriteLine($"  {Loc.Get("base.materials_hint3")}");
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Show gold status
    /// </summary>
    protected async Task ShowGoldStatus()
    {
        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.Write($"  {Loc.Get("base.gold_on_hand").Trim()} "); // each label ends in its own colon
        terminal.SetColor("white");
        terminal.WriteLine($"{currentPlayer?.Gold:N0}");

        var bankBalance = currentPlayer?.BankGold ?? 0;
        terminal.SetColor("bright_cyan");
        terminal.Write($"  {Loc.Get("base.bank_balance").Trim()} ");
        terminal.SetColor("white");
        terminal.WriteLine($"{bankBalance:N0}");

        terminal.SetColor("gray");
        terminal.Write($"  {Loc.Get("base.total_wealth").Trim()} ");
        terminal.SetColor("bright_green");
        terminal.WriteLine($"{(currentPlayer?.Gold ?? 0) + bankBalance:N0}");
        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// v0.57.10: Town Hall menu for city-turf controllers. Accessible via the
    /// `/town` slash command from any location. Shows the controller their
    /// team affiliation, member count, weekly and lifetime city-tax income,
    /// and the current king-set city-tax rate.
    ///
    /// First iteration is read-only. Adjusting the city-tax rate stays a
    /// King-only power (set via Castle), so the controller doesn't step on
    /// the King's political levers. Future iterations may grow this into
    /// lightweight civic powers (commissioning notices, etc.) — right now
    /// the value is purely "you can see what holding turf actually earned
    /// you" since the tax money otherwise just flows silently into the
    /// player's bank account.
    /// </summary>
    /// <summary>
    /// Hub picker for the alpha-era founder statues. Reachable via /founders
    /// /statues / /hall from any location. Lets the player pick which placement
    /// (Pantheon / Castle / Main Street plinths) they want to walk among,
    /// without needing all three menus to host explicit options.
    /// </summary>
    protected async Task ShowFounderHubMenu()
    {
        if (terminal == null) return;

        terminal.WriteLine("");
        if (!GameConfig.ScreenReaderMode)
        {
            terminal.WriteLine("═══════════════════════════════════════════════════════════════", "bright_yellow");
            terminal.WriteLine("  " + Loc.Get("base.founder_hub_title"), "bright_yellow");
            terminal.WriteLine("═══════════════════════════════════════════════════════════════", "bright_yellow");
        }
        else
        {
            terminal.WriteLine(Loc.Get("base.founder_hub_title"), "bright_yellow");
        }
        terminal.WriteLine("");
        terminal.WriteLine("  " + Loc.Get("base.founder_hub_intro"), "gray");
        terminal.WriteLine("");
        terminal.WriteLine("  [1] " + Loc.Get("base.founder_hub_pantheon"), "white");
        terminal.WriteLine("  [2] " + Loc.Get("base.founder_hub_castle"), "white");
        terminal.WriteLine("  [3] " + Loc.Get("base.founder_hub_plinths"), "white");
        terminal.WriteLine("  [R] " + Loc.Get("ui.return"), "gray");
        terminal.WriteLine("");

        var input = (await terminal.GetInput("  " + Loc.Get("inn.choose"))).Trim().ToUpperInvariant();
        switch (input)
        {
            case "1":
                await UsurperRemake.Systems.FounderStatueSystem.ShowStatuesAt(
                    UsurperRemake.Data.FounderStatueData.StatueLocationTag.Pantheon, terminal);
                break;
            case "2":
                await UsurperRemake.Systems.FounderStatueSystem.ShowStatuesAt(
                    UsurperRemake.Data.FounderStatueData.StatueLocationTag.Castle, terminal);
                break;
            case "3":
                await UsurperRemake.Systems.FounderStatueSystem.ShowStatuesAt(
                    UsurperRemake.Data.FounderStatueData.StatueLocationTag.MainStreetMini, terminal);
                break;
            default:
                return;
        }
    }

    /// <summary>
    /// Phase 9: handle /settings slash command. With no args, opens the Electron
    /// settings overlay (in Electron mode) or the existing text preferences menu.
    /// With args (e.g. "lang es", "sr on", "compact off", "art on"), applies the
    /// change directly so JS overlay buttons can call this without invoking the
    /// menu loop.
    /// </summary>
    protected async Task HandleSettingsCommand(string args)
    {
        if (currentPlayer == null || terminal == null) return;

        if (string.IsNullOrWhiteSpace(args))
        {
            if (GameConfig.ElectronMode)
            {
                EmitSettingsScreenToElectron();
                await Task.Delay(100);
                return;
            }
            await ShowPreferencesMenu();
            return;
        }

        var parts = args.Split(new[] { ' ', ':' }, 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 1) return;
        string key = parts[0].ToLowerInvariant();
        string value = parts.Length > 1 ? parts[1].Trim().ToLowerInvariant() : "";

        switch (key)
        {
            case "lang":
            case "language":
                if (!string.IsNullOrEmpty(value))
                {
                    // v0.60.0 beta-audit Low finding: validate against the loaded
                    // language list before persisting. Without this guard, a typo or
                    // hostile slash-command argument would write garbage into the
                    // save's Language field. Loc.Get already falls back to English
                    // on unknown codes, but the bad string would persist forever and
                    // confuse player-support tickets.
                    if (Loc.LoadedLanguages.Contains(value))
                    {
                        GameConfig.Language = value;
                        currentPlayer.Language = value;
                        Loc.Initialize();
                        if (GameConfig.ElectronMode)
                            ElectronBridge.EmitSettingsApplied("language", value);
                        await GameEngine.Instance.SaveCurrentGame();
                    }
                    else
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("base.unknown_language", value, string.Join(", ", Loc.LoadedLanguages)));
                    }
                }
                break;

            case "sr":
            case "screen_reader":
            case "screenreader":
                bool srOn = value == "on" || value == "true" || value == "1";
                GameConfig.ScreenReaderMode = srOn;
                if (GameConfig.ElectronMode)
                    ElectronBridge.EmitSettingsApplied("screenReader", srOn ? "on" : "off");
                await GameEngine.Instance.SaveCurrentGame();
                break;

            case "compact":
                bool compactOn = value == "on" || value == "true" || value == "1";
                currentPlayer.CompactMode = compactOn;
                GameConfig.CompactMode = compactOn;
                if (GameConfig.ElectronMode)
                    ElectronBridge.EmitSettingsApplied("compact", compactOn ? "on" : "off");
                await GameEngine.Instance.SaveCurrentGame();
                break;

            case "art":
                // "off" means HIDE art (DisableCharacterMonsterArt = true)
                bool artHidden = value == "off" || value == "false" || value == "0";
                currentPlayer.DisableCharacterMonsterArt = artHidden;
                GameConfig.DisableCharacterMonsterArt = artHidden;
                if (GameConfig.ElectronMode)
                    ElectronBridge.EmitSettingsApplied("art", artHidden ? "hidden" : "shown");
                await GameEngine.Instance.SaveCurrentGame();
                break;
        }
    }

    /// <summary>
    /// Build and emit the current settings state to the Electron client.
    /// Reads supported languages by enumerating the Localization/ directory.
    /// </summary>
    private void EmitSettingsScreenToElectron()
    {
        if (currentPlayer == null) return;

        var langOptions = new List<ElectronBridge.SettingsLanguageOption>();
        try
        {
            var locDir = System.IO.Path.Combine(AppContext.BaseDirectory, "Localization");
            if (System.IO.Directory.Exists(locDir))
            {
                var langNames = new Dictionary<string, string>
                {
                    { "en", "English" }, { "es", "Español" }, { "fr", "Français" },
                    { "hu", "Magyar" }, { "it", "Italiano" }, { "zh", "中文" },
                    { "ar", "العربية" }
                };
                foreach (var f in System.IO.Directory.EnumerateFiles(locDir, "*.json"))
                {
                    var code = System.IO.Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    var display = langNames.TryGetValue(code, out var dn) ? dn : code.ToUpper();
                    langOptions.Add(new ElectronBridge.SettingsLanguageOption
                    {
                        Code = code,
                        DisplayName = display,
                        IsCurrent = string.Equals(GameConfig.Language ?? "en", code, StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
        }
        catch { /* fall through to empty list */ }

        ElectronBridge.EmitSettingsScreen(new ElectronBridge.SettingsScreenData
        {
            CurrentLanguage = GameConfig.Language ?? "en",
            AvailableLanguages = langOptions,
            ScreenReaderMode = GameConfig.ScreenReaderMode,
            CompactMode = currentPlayer.CompactMode,
            DisableCharacterMonsterArt = currentPlayer.DisableCharacterMonsterArt,
            DateFormat = GameConfig.DateFormat == 0 ? "MM/DD/YYYY" : GameConfig.DateFormat == 1 ? "DD/MM/YYYY" : "YYYY-MM-DD",
            Orientation = currentPlayer.Orientation.ToString()
        });
    }

    protected async Task ShowTownHall()
    {
        if (currentPlayer == null || terminal == null) return;

        if (!currentPlayer.CTurf)
        {
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("town_hall.not_controller")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("town_hall.title"), "bright_yellow");
        terminal.WriteLine("");

        // Team summary
        terminal.SetColor("bright_cyan");
        terminal.WriteLine($"  {Loc.Get("town_hall.ruling_team", currentPlayer.Team ?? "?")}");
        terminal.SetColor("white");

        int teamMembers = 0;
        try
        {
            teamMembers = NPCSpawnSystem.Instance.ActiveNPCs
                .Count(n => n.Team == currentPlayer.Team && n.IsAlive && !n.IsDead);
        }
        catch { }
        terminal.WriteLine($"  {Loc.Get("town_hall.team_members", teamMembers)}");
        terminal.WriteLine("");

        // Tax rate (set by King)
        var king = CastleLocation.GetCurrentKing();
        int cityRate = king?.CityTaxPercent ?? 0;
        int kingRate = king?.KingTaxPercent ?? 0;
        terminal.SetColor("darkgray");
        terminal.WriteLine($"  {Loc.Get("town_hall.tax_rate", cityRate)}");
        terminal.WriteLine($"  {Loc.Get("town_hall.king_rate", kingRate)}");
        terminal.WriteLine("");

        // Earnings
        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {Loc.Get("town_hall.earned_week", $"{currentPlayer.CityTaxEarnedThisWeek:N0}")}");
        terminal.WriteLine($"  {Loc.Get("town_hall.earned_lifetime", $"{currentPlayer.CityTaxEarnedLifetime:N0}")}");
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.WriteLine($"  {Loc.Get("town_hall.earnings_note")}");
        terminal.WriteLine("");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Show current game time (single-player: game clock, online: real time)
    /// </summary>
    protected void ShowGameTime()
    {
        terminal.WriteLine("");
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
        {
            // Single-player: show game clock
            var timeStr = DailySystemManager.GetTimeString(currentPlayer);
            var period = DailySystemManager.GetTimePeriodString(currentPlayer);
            var color = DailySystemManager.GetTimePeriodColor(currentPlayer);
            terminal.SetColor(color);
            terminal.WriteLine($"  {Loc.Get("base.time_label")}: {timeStr} ({period})");

            // Show rest availability
            terminal.SetColor("gray");
            if (DailySystemManager.CanRestForNight(currentPlayer))
                terminal.WriteLine($"  {Loc.Get("base.can_rest")}");
            else
                terminal.WriteLine($"  {Loc.Get("base.rest_available_after", GameConfig.RestAvailableHour)}");
        }
        else
        {
            // Online: show real time (server time)
            var now = DateTime.Now;
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.server_time", now.ToString("h:mm tt"))); // v1.1.1: template has the {0}
        }
        terminal.WriteLine("");
    }

    /// <summary>
    /// Show health status
    /// </summary>
    protected async Task ShowHealthStatus()
    {
        terminal.WriteLine("");
        int hpPercent = currentPlayer?.MaxHP > 0 ? (int)(100.0 * currentPlayer.CurrentHP / currentPlayer.MaxHP) : 0;

        terminal.SetColor("bright_red");
        terminal.Write($"  {Loc.Get("status.hp")}: ");
        terminal.SetColor(hpPercent > 50 ? "bright_green" : hpPercent > 25 ? "yellow" : "red");
        terminal.WriteLine($"{currentPlayer?.CurrentHP}/{currentPlayer?.MaxHP} ({hpPercent}%)");

        if (currentPlayer?.IsManaClass == true)
        {
            int mpPercent = currentPlayer.MaxMana > 0 ? (int)(100.0 * currentPlayer.CurrentMana / currentPlayer.MaxMana) : 0;
            terminal.SetColor("bright_blue");
            terminal.Write($"  {Loc.Get("status.mp")}: ");
            terminal.SetColor(mpPercent > 50 ? "bright_cyan" : mpPercent > 25 ? "cyan" : "gray");
            terminal.WriteLine($"{currentPlayer.CurrentMana}/{currentPlayer.MaxMana} ({mpPercent}%)");
        }
        else if (currentPlayer != null)
        {
            int stPercent = currentPlayer.MaxCombatStamina > 0 ? (int)(100.0 * currentPlayer.CurrentCombatStamina / currentPlayer.MaxCombatStamina) : 0;
            terminal.SetColor("bright_yellow");
            terminal.Write($"  {Loc.Get("status.stamina")}: ");
            terminal.SetColor(stPercent > 50 ? "bright_yellow" : stPercent > 25 ? "yellow" : "gray");
            terminal.WriteLine($"{currentPlayer.CurrentCombatStamina}/{currentPlayer.MaxCombatStamina} ({stPercent}%)");
        }

        // Fatigue display (single-player only)
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
        {
            var (fatigueLabel, fatigueColor) = currentPlayer.GetFatigueTier();
            terminal.SetColor("white");
            terminal.Write($"  {Loc.Get("base.fatigue_label").Trim()} "); // the label ends in its own colon
            if (!string.IsNullOrEmpty(fatigueLabel))
            {
                terminal.SetColor(fatigueColor);
                terminal.Write($"{fatigueLabel} ");
            }
            terminal.SetColor("gray");
            terminal.Write($"({currentPlayer.Fatigue}/100)");
            // Show penalty description
            if (currentPlayer.Fatigue >= GameConfig.FatigueExhaustedThreshold)
                terminal.WriteLine($" -- {Loc.Get("base.fatigue_exhausted_penalty")}");
            else if (currentPlayer.Fatigue >= GameConfig.FatigueTiredThreshold)
                terminal.WriteLine($" -- {Loc.Get("base.fatigue_tired_penalty")}");
            else
                terminal.WriteLine("");
        }

        // v0.65.7: difficulty readout (single-player only -- online is always Normal)
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
        {
            terminal.SetColor("white");
            terminal.Write($"  {Loc.Get("status.difficulty")}: ");
            terminal.SetColor(DifficultySystem.GetColor(currentPlayer.Difficulty));
            terminal.WriteLine(DifficultySystem.GetLocalizedName(currentPlayer.Difficulty));
        }

        // Fame display
        if (currentPlayer != null)
        {
            terminal.SetColor("white");
            terminal.Write($"  {Loc.Get("base.fame_label").Trim()} "); // the label ends in its own colon
            string fameLabel = currentPlayer.Fame switch
            {
                >= 200 => Loc.Get("base.fame_legendary"),
                >= 100 => Loc.Get("base.fame_renowned"),
                >= 50 => Loc.Get("base.fame_well_known"),
                >= 20 => Loc.Get("base.fame_notable"),
                >= 1 => Loc.Get("base.fame_unknown"),
                _ => Loc.Get("base.fame_nobody")
            };
            string fameColor = currentPlayer.Fame switch
            {
                >= 200 => "bright_yellow",
                >= 100 => "bright_cyan",
                >= 50 => "cyan",
                >= 20 => "green",
                _ => "gray"
            };
            terminal.SetColor(fameColor);
            terminal.WriteLine($"{fameLabel} ({currentPlayer.Fame})");
        }

        // Weekly Power Rankings display
        if (currentPlayer != null && !string.IsNullOrEmpty(currentPlayer.RivalName))
        {
            terminal.SetColor("cyan");
            terminal.WriteLine($"  {Loc.Get("base.rival_label")}: {currentPlayer.RivalName} ({Loc.Get("base.lv_label").Trim()} {currentPlayer.RivalLevel})"); // v1.2.3: the key carries a leading space for the BBS row
        }
        if (currentPlayer != null && currentPlayer.WeeklyRank > 0)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine($"  {Loc.Get("base.weekly_rank")}: #{currentPlayer.WeeklyRank}");
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Use a healing potion outside of combat via /potion quick command
    /// </summary>
    protected async Task UseQuickPotion()
    {
        terminal.WriteLine("");
        if (currentPlayer == null)
        {
            terminal.WriteLine($"  {Loc.Get("base.no_active_character")}", "gray");
            await terminal.PressAnyKey();
            return;
        }

        if (currentPlayer.HP >= currentPlayer.MaxHP)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine($"  {Loc.Get("base.already_full_health")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        if (currentPlayer.Healing <= 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("base.no_healing_potions")}");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("base.visit_healer")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        // Use one potion
        long healAmount = PotionBonus.BaseHeal(currentPlayer, Random.Shared); // 1.2.8: at least 20% of MaxHP
        healAmount = DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
        healAmount = PotionBonus.ApplyOwnerBonuses(currentPlayer, healAmount); // v1.1.11: Infirmary, before the cap
        healAmount = Math.Min(healAmount, currentPlayer.MaxHP - currentPlayer.HP);
        currentPlayer.HP += healAmount;
        currentPlayer.Healing--;
        currentPlayer.Statistics?.RecordPotionUsed(healAmount);

        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {Loc.Get("base.potion_healed", healAmount)}");
        terminal.SetColor("cyan");
        terminal.WriteLine($"  {Loc.Get("status.hp")}: {currentPlayer.HP}/{currentPlayer.MaxHP}  |  {Loc.Get("base.potions_remaining")}: {currentPlayer.Healing}/{currentPlayer.MaxPotions}");
        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Process user choice - returns true if should exit location
    /// </summary>
    protected virtual async Task<bool> ProcessChoice(string choice)
    {
        if (string.IsNullOrWhiteSpace(choice))
            return false;

        var upperChoice = choice.ToUpper().Trim();

        // Check for exits first
        foreach (var exit in PossibleExits)
        {
            if (upperChoice == GetLocationKey(exit))
            {
                await NavigateToLocation(exit);
                return true;
            }
        }

        // Check for numbered actions
        if (int.TryParse(upperChoice, out int actionIndex))
        {
            if (actionIndex > 0 && actionIndex <= LocationActions.Count)
            {
                await ExecuteLocationAction(actionIndex - 1);
                return false;
            }
        }

        // Check for special commands
        switch (upperChoice)
        {
            case "%":
                await ShowStatus();
                break;
            case "*":
                await ShowInventory();
                break;
            case "?":
                // Help/menu already shown
                break;
            case "Q":
                if (LocationId != GameLocation.MainStreet)
                {
                    await NavigateToLocation(GameLocation.MainStreet);
                    return true;
                }
                break;
            case "0":
            case "TALK":
                await TalkToNPC();
                break;
            case "~":
            case "PREFS":
            case "PREFERENCES":
                await ShowPreferencesMenu();
                break;
            default:
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.invalid_choice", choice));
                // v1.2.3: one sentence, "Try: [%] Status, [*] Inventory, [R] Return, or [?] for help", wrapping between
                // its parts at UIHelper.WrapWidth; a continuation row starts without the ", ".
                var hint = new List<List<ChromeRun>>
                {
                    new() { new("gray", $"{Loc.Get("base.try_hint")} ["), new("bright_yellow", "%"), new("gray", $"] {Loc.Get("base.qc_status_suffix").Trim()}") },
                    new() { new(null, ", ["), new("bright_yellow", "*"), new("gray", $"] {Loc.Get("base.qc_inventory").Trim()}") },
                };
                if (LocationId != GameLocation.MainStreet)
                    hint.Add(new() { new(null, ", ["), new("bright_yellow", "R"), new("gray", $"] {Loc.Get("base.qc_return_suffix").Trim()}") });
                hint.Add(new() { new(null, $", {Loc.Get("base.or")} ["), new("bright_yellow", "?"), new("gray", $"] {Loc.Get("base.for_help")}") });
                WriteChromeSegments(hint, 0, 2, ", ", endLine: true);
                await Pacing.Wait(2000);
                break;
        }

        return false;
    }

    /// <summary>
    /// Execute a location-specific action
    /// </summary>
    protected virtual async Task ExecuteLocationAction(int actionIndex)
    {
        // Override in derived classes
        terminal.WriteLine(Loc.Get("base.nothing_happens"), "gray");
        await Pacing.Wait(1000);
    }

    /// <summary>
    /// Navigate to another location
    /// </summary>
    protected virtual async Task NavigateToLocation(GameLocation destination)
    {
        terminal.WriteLine(Loc.Get("base.heading_to", GetLocationName(destination)), "yellow");
        await Pacing.Wait(500);

        // Throw exception to signal location change
        throw new LocationExitException(destination);
    }

    /// <summary>
    /// v1.1.15: Mental collapse at 0 (user decisions 2026-09-27). In the dungeon on
    /// GameConfig.MentalCollapseDeathFloor or deeper it is a real death through the existing death
    /// path (CombatEngine.HandleMentalCollapseDeath), then the Broken affliction and Mental 20; the
    /// player goes to the Temple when that path says so. Anywhere else (shallower floors, town)
    /// the player is carried to the Healer: Broken, Mental 20, the rescuers' gold fee, no death and
    /// no XP or floor loss.
    /// </summary>
    protected async Task HandleMentalCollapse()
    {
        var player = currentPlayer;
        if (!MentalSystem.NeedsCollapse(player)) return;
        int floor = LocationId == GameLocation.Dungeons ? Math.Max(1, player.LastDungeonFloor) : 0;
        terminal.WriteLine("");
        if (MentalSystem.IsCollapseDeath(floor))
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("mental.collapse_death"));
            await Pacing.Wait(1500);
            var result = await new CombatEngine(terminal).HandleMentalCollapseDeath(player);
            if (result.IsPermadeath || GameEngine.Instance.IsPermadeath) return;
            MentalSystem.ApplyCollapseDeathAftermath(player);
            if (result.ShouldReturnToTemple && LocationId != GameLocation.Temple)
                await NavigateToLocation(GameLocation.Temple);
            return;
        }
        long fee = MentalSystem.ApplyCollapseRescue(player);
        terminal.SetColor("bright_magenta");
        terminal.WriteLine(Loc.Get("mental.collapse_rescue"));
        if (fee > 0) terminal.WriteLine(Loc.Get("mental.collapse_fee", fee.ToString("N0")));
        terminal.WriteLine("");
        await terminal.PressAnyKey();
        if (LocationId != GameLocation.Healer)
            await NavigateToLocation(GameLocation.Healer);
    }

    /// <summary>
    /// Show the inventory screen for managing equipment
    /// </summary>
    protected virtual async Task ShowInventory()
    {
        var inventorySystem = new InventorySystem(terminal, currentPlayer);
        await inventorySystem.ShowInventory();
    }

    /// <summary>
    /// Show quick preferences menu (accessible from any location via ~)
    /// </summary>
    /// <summary>v1.1.14: the Main Street layout preference's value as the prefs menu shows it.</summary>
    internal static string MainStreetLayoutName(bool classic) =>
        Loc.Get(classic ? "prefs.main_street_classic" : "prefs.main_street_districts");

    /// <summary>
    /// v1.1.15: the "menu keys need Enter" setting only changes single-player in a local console;
    /// online, MUD and door play always read a line, so the entry is hidden there.
    /// </summary>
    internal static bool MenuKeysSettingShown => !UsurperRemake.BBS.DoorMode.ShouldUseAnsiOutput && !UsurperRemake.BBS.DoorMode.IsMudServerMode;

    /// <summary>
    /// 1.3.9 (play test C1, his pick 4): Settings E on a web client session is the web preference
    /// (Character.WebMenuKeysNeedEnter), not the console one. A screen reader session never gets one-key menus, so
    /// it is not offered there; telnet, SSH and door sessions are not web client sessions and see no change.
    /// </summary>
    internal static bool WebMenuKeysSettingShown => UsurperRemake.Server.GmcpBridge.IsWebClientActive && !GameConfig.ScreenReaderMode;

    protected virtual async Task ShowPreferencesMenu()
    {
        bool exitPrefs = false;

        while (!exitPrefs)
        {
            terminal.ClearScreen();

            // 1.2.7: the telemetry line, hidden on a BBS door or server while the operator switch is off
            var telemetryStore = TelemetryPrompt.CurrentStore();
            string? telemetryLogin = TelemetryConsent.CurrentLoginName();
            bool telemetryShown = TelemetryPrompt.PreferenceShown(telemetryStore);

            if (currentPlayer.ScreenReaderMode)
            {
                // Screen reader friendly: plain text, no box-drawing, no color switching
                terminal.WriteLine(Loc.Get("prefs.title"));
                terminal.WriteLine("");

                string speedDesc = currentPlayer.CombatSpeed switch
                {
                    CombatSpeed.Instant => Loc.Get("prefs.combat_speed.instant"),
                    CombatSpeed.Fast => Loc.Get("prefs.combat_speed.fast"),
                    _ => Loc.Get("prefs.combat_speed.normal")
                };

                terminal.WriteLine(Loc.Get("prefs.current_settings"));
                terminal.WriteLine($"  {Loc.Get("prefs.combat_speed")}: {speedDesc}");
                terminal.WriteLine($"  {Loc.Get("prefs.auto_heal")}: {(currentPlayer.AutoHeal ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled"))}");
                if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    terminal.WriteLine($"  {Loc.Get("prefs.difficulty")}: {DifficultySystem.GetLocalizedName(currentPlayer.Difficulty)}");
                terminal.WriteLine($"  {Loc.Get("prefs.skip_intimate")}: {(currentPlayer.SkipIntimateScenes ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled"))}");
                terminal.WriteLine($"  {Loc.Get("prefs.screen_reader")}: {Loc.Get("prefs.enabled")}");
                terminal.WriteLine($"  {Loc.Get("prefs.color_theme")}: {ColorTheme.GetThemeName(currentPlayer.ColorTheme)}");
                terminal.WriteLine($"  {Loc.Get("prefs.auto_level")}: {(currentPlayer.AutoLevelUp ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled"))}");
                terminal.WriteLine($"  {Loc.Get("prefs.compact_mode")}: {(currentPlayer.CompactMode ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled"))}");
                terminal.WriteLine($"  {Loc.Get("prefs.disable_char_monster_art")}: {(currentPlayer.DisableCharacterMonsterArt ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled"))}");
                if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
                    terminal.WriteLine($"  {Loc.Get("prefs.auto_look")}: {(currentPlayer.AutoLook ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled"))}");
                terminal.WriteLine($"  {Loc.Get("prefs.auto_equip")}: {(currentPlayer.AutoEquipDisabled ? Loc.Get("prefs.disabled") : Loc.Get("prefs.enabled"))}");
                terminal.WriteLine($"  {Loc.Get("prefs.auto_combat_heal")}: {currentPlayer.AutoCombatHealPercent}%"); // v1.1.13: heal threshold
                terminal.WriteLine($"  {Loc.Get("prefs.main_street_layout")}: {MainStreetLayoutName(!currentPlayer.DistrictsMainStreet)}"); // v1.1.14
                if (MenuKeysSettingShown)
                    terminal.WriteLine($"  {Loc.Get("prefs.menu_keys_need_enter")}: {(currentPlayer.MenuKeysNeedEnter ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled"))}"); // v1.1.15
                terminal.WriteLine("");

                string srDateFormat = currentPlayer.DateFormatPreference switch { 1 => "DD/MM/YYYY", 2 => "YYYY-MM-DD", _ => "MM/DD/YYYY" };

                terminal.WriteLine($"{Loc.Get("prefs.options")}");
                terminal.WriteLine(Loc.Get("base.prefs_gameplay"));
                terminal.WriteLine($"  1. {Loc.Get("prefs.toggle", Loc.Get("prefs.combat_speed"))}");
                terminal.WriteLine($"  2. {Loc.Get("prefs.toggle", Loc.Get("prefs.auto_heal"))}");
                if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    terminal.WriteLine($"  5. {Loc.Get("prefs.difficulty")} ({DifficultySystem.GetLocalizedName(currentPlayer.Difficulty)})");
                terminal.WriteLine($"  8. {Loc.Get("prefs.toggle", Loc.Get("prefs.auto_level"))}");
                terminal.WriteLine($"  A. {Loc.Get("prefs.toggle", Loc.Get("prefs.auto_equip"))}");
                terminal.WriteLine($"  H. {Loc.Get("prefs.auto_combat_heal")} ({currentPlayer.AutoCombatHealPercent}%)"); // v1.1.13: heal threshold
                terminal.WriteLine(Loc.Get("base.prefs_display"));
                terminal.WriteLine($"  6. {Loc.Get("prefs.color_theme")}");
                terminal.WriteLine($"  9. {Loc.Get("prefs.toggle", Loc.Get("prefs.compact_mode"))}");
                terminal.WriteLine($"  P. {Loc.Get("prefs.toggle", Loc.Get("prefs.disable_char_monster_art"))}");
                if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
                    terminal.WriteLine($"  L. {Loc.Get("prefs.toggle", Loc.Get("prefs.auto_look"))}");
                terminal.WriteLine($"  M. {Loc.Get("prefs.toggle", Loc.Get("prefs.dungeon_automap"))}");
                terminal.WriteLine($"  D. {Loc.Get("base.prefs_date_format")} ({srDateFormat})");
                terminal.WriteLine($"  S. {Loc.Get("prefs.main_street_layout")} ({MainStreetLayoutName(!currentPlayer.DistrictsMainStreet)})"); // v1.1.14
                if (MenuKeysSettingShown)
                    terminal.WriteLine($"  E. {Loc.Get("prefs.toggle", Loc.Get("prefs.menu_keys_need_enter"))}"); // v1.1.15
                if (IsRunningInWezTerm())
                    terminal.WriteLine($"  7. {Loc.Get("prefs.terminal_font")}");
                terminal.WriteLine(Loc.Get("base.prefs_accessibility"));
                terminal.WriteLine($"  4. {Loc.Get("prefs.toggle", Loc.Get("prefs.screen_reader"))}");
                terminal.WriteLine($"  B. {Loc.Get("prefs.language")} ({UsurperRemake.Systems.Loc.GetLanguageName(currentPlayer.Language)})");
                terminal.WriteLine(Loc.Get("base.prefs_character"));
                terminal.WriteLine($"  3. {Loc.Get("prefs.toggle", Loc.Get("prefs.skip_intimate"))}");
                terminal.WriteLine($"  O. {Loc.Get("prefs.orientation")}");
                terminal.WriteLine($"  T. {Loc.Get("base.prefs_title")}");
                if (telemetryShown)
                    terminal.WriteLine($"  U. {TelemetryPrompt.PreferenceLabel(telemetryStore!, telemetryLogin)}"); // 1.2.7
                terminal.WriteLine($"0. {Loc.Get("prefs.back")}");
                terminal.WriteLine("");
            }
            else
            {
                // Standard visual menu — organized into categories
                WriteBoxHeader(Loc.Get("prefs.title"), "bright_yellow");
                terminal.WriteLine("");

                // Helper to write a menu option line
                void WriteMenuOption(string key, string label)
                {
                    terminal.Write("[");
                    terminal.SetColor("bright_yellow");
                    terminal.Write(key);
                    terminal.SetColor("white");
                    terminal.WriteLine($"] {label}");
                }

                string onOff(bool v) => v ? Loc.Get("prefs.on") : Loc.Get("prefs.off");
                string speedDesc = currentPlayer.CombatSpeed switch
                {
                    CombatSpeed.Instant => Loc.Get("prefs.combat_speed.instant"),
                    CombatSpeed.Fast => Loc.Get("prefs.combat_speed.fast"),
                    _ => Loc.Get("prefs.combat_speed.normal")
                };
                string dateFormatName = currentPlayer.DateFormatPreference switch
                {
                    1 => "DD/MM/YYYY",
                    2 => "YYYY-MM-DD",
                    _ => "MM/DD/YYYY"
                };

                // -- GAMEPLAY --
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("base.prefs_gameplay_header")}");
                terminal.SetColor("white");
                WriteMenuOption("1", $"{Loc.Get("prefs.combat_speed")}: {speedDesc}");
                WriteMenuOption("2", $"{Loc.Get("prefs.auto_heal")}: {onOff(currentPlayer.AutoHeal)}");
                // v0.65.7: single-player difficulty changer. Closes the Quick
                // Start gap (creation's difficulty screen is skipped there with
                // no way to revisit it). Hidden online -- difficulty is forced
                // Normal at login; admins tune server-wide multipliers instead.
                if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    WriteMenuOption("5", $"{Loc.Get("prefs.difficulty")}: {DifficultySystem.GetLocalizedName(currentPlayer.Difficulty)}");
                WriteMenuOption("8", $"{Loc.Get("prefs.auto_level")}: {onOff(currentPlayer.AutoLevelUp)}");
                WriteMenuOption("A", $"{Loc.Get("prefs.auto_equip")}: {onOff(!currentPlayer.AutoEquipDisabled)}");
                WriteMenuOption("H", $"{Loc.Get("prefs.auto_combat_heal")}: {currentPlayer.AutoCombatHealPercent}%"); // v1.1.13: heal threshold
                terminal.WriteLine("");

                // -- DISPLAY --
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("base.prefs_display_header")}");
                terminal.SetColor("white");
                WriteMenuOption("6", $"{Loc.Get("prefs.color_theme")}: {ColorTheme.GetThemeName(currentPlayer.ColorTheme)}");
                WriteMenuOption("9", $"{Loc.Get("prefs.compact_mode")}: {onOff(currentPlayer.CompactMode)}");
                WriteMenuOption("P", $"{Loc.Get("prefs.disable_char_monster_art")}: {onOff(currentPlayer.DisableCharacterMonsterArt)}");
                if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
                    WriteMenuOption("L", $"{Loc.Get("prefs.auto_look")}: {onOff(currentPlayer.AutoLook)}");
                // Visual-mode only: the BBS/compact room view and the screen-reader
                // navigator never call RenderMiniMap, so offering the toggle there
                // is a switch that does nothing.
                if (!IsBBSSession && !GameConfig.ScreenReaderMode)
                    WriteMenuOption("M", $"{Loc.Get("prefs.dungeon_automap")}: {onOff(currentPlayer.DungeonAutoMap)}");
                WriteMenuOption("D", $"{Loc.Get("base.prefs_date_format")}: {dateFormatName}");
                WriteMenuOption("S", $"{Loc.Get("prefs.main_street_layout")}: {MainStreetLayoutName(!currentPlayer.DistrictsMainStreet)}"); // v1.1.14
                if (WebMenuKeysSettingShown)
                    WriteMenuOption("E", $"{Loc.Get("prefs.web_menu_keys_need_enter")}: {onOff(currentPlayer.WebMenuKeysNeedEnter)}"); // 1.3.9
                else if (MenuKeysSettingShown)
                    WriteMenuOption("E", $"{Loc.Get("prefs.menu_keys_need_enter")}: {onOff(currentPlayer.MenuKeysNeedEnter)}"); // v1.1.15
                if (IsRunningInWezTerm())
                    WriteMenuOption("7", $"{Loc.Get("prefs.terminal_font")}: {ReadCurrentFont()}");
                terminal.WriteLine("");

                // -- ACCESSIBILITY --
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("base.prefs_accessibility_header")}");
                terminal.SetColor("white");
                WriteMenuOption("4", $"{Loc.Get("prefs.screen_reader")}: {onOff(currentPlayer.ScreenReaderMode)}");
                WriteMenuOption("B", $"{Loc.Get("prefs.language")}: {UsurperRemake.Systems.Loc.GetLanguageName(currentPlayer.Language)}");
                terminal.WriteLine("");

                // -- CHARACTER --
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("base.prefs_character_header")}");
                terminal.SetColor("white");
                WriteMenuOption("3", $"{Loc.Get("prefs.skip_intimate")}: {(currentPlayer.SkipIntimateScenes ? Loc.Get("prefs.skip_intimate.on") : Loc.Get("prefs.skip_intimate.off"))}");
                WriteMenuOption("O", $"{Loc.Get("prefs.orientation")}: {GetOrientationLabel(currentPlayer.Orientation)}");
                WriteMenuOption("T", $"{Loc.Get("base.prefs_title")}: {currentPlayer.NobleTitle ?? Loc.Get("ui.none")}");
                if (telemetryShown)
                    WriteMenuOption("U", TelemetryPrompt.PreferenceLabel(telemetryStore!, telemetryLogin)); // 1.2.7
                terminal.WriteLine("");

                WriteMenuOption("0", Loc.Get("prefs.back"));
                terminal.WriteLine("");
            }

            var choice = await terminal.GetInput(Loc.Get("ui.choice"));

            switch (choice.Trim().ToUpperInvariant())
            {
                case "1":
                    // Cycle through combat speeds
                    currentPlayer.CombatSpeed = currentPlayer.CombatSpeed switch
                    {
                        CombatSpeed.Normal => CombatSpeed.Fast,
                        CombatSpeed.Fast => CombatSpeed.Instant,
                        _ => CombatSpeed.Normal
                    };
                    string newSpeed = currentPlayer.CombatSpeed switch
                    {
                        CombatSpeed.Instant => Loc.Get("prefs.combat_speed.instant"),
                        CombatSpeed.Fast => Loc.Get("prefs.combat_speed.fast"),
                        _ => Loc.Get("prefs.combat_speed.normal")
                    };
                    terminal.WriteLine(Loc.Get("base.combat_speed_set", newSpeed), "green");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "2":
                    currentPlayer.AutoHeal = !currentPlayer.AutoHeal;
                    terminal.WriteLine(Loc.Get("base.pref_auto_heal_toggled", currentPlayer.AutoHeal ? Loc.Get("prefs.enabled") : Loc.Get("prefs.disabled")), "green");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "3":
                    currentPlayer.SkipIntimateScenes = !currentPlayer.SkipIntimateScenes;
                    if (currentPlayer.SkipIntimateScenes)
                    {
                        terminal.WriteLine(Loc.Get("base.pref_intimate_fade"), "green");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("base.pref_intimate_full"), "green");
                    }
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                    break;

                case "4":
                    currentPlayer.ScreenReaderMode = !currentPlayer.ScreenReaderMode;
                    GameConfig.ScreenReaderMode = currentPlayer.ScreenReaderMode;
                    if (currentPlayer.ScreenReaderMode)
                    {
                        terminal.WriteLine(Loc.Get("base.pref_sr_enabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_sr_enabled_desc"), "white");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("base.pref_sr_disabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_sr_disabled_desc"), "white");
                    }
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1200);
                    break;

                case "5" when !UsurperRemake.BBS.DoorMode.IsOnlineMode:
                    // v0.65.7: single-player difficulty changer
                    await ChangeDifficultyPreference();
                    break;

                case "6":
                    // Cycle color theme
                    var nextTheme = ColorTheme.NextTheme(currentPlayer.ColorTheme);
                    currentPlayer.ColorTheme = nextTheme;
                    ColorTheme.Current = nextTheme;
                    // Force screen clear even in MUD mode so new theme colors are visible immediately
                    terminal.WriteRawAnsi("\x1b[2J\x1b[H");
                    terminal.WriteLine(Loc.Get("base.pref_theme_set", ColorTheme.GetThemeName(nextTheme)), "green");
                    terminal.WriteLine($"  {ColorTheme.GetThemeDescription(nextTheme)}", "white");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "7":
                    // Cycle terminal font (only when running inside WezTerm)
                    if (IsRunningInWezTerm())
                    {
                        var fonts = new[] { "JetBrains Mono", "Cascadia Code", "Fira Code", "Iosevka", "Hack", "Kelmscott Mono" };
                        var currentFont = ReadCurrentFont();
                        int idx = Array.IndexOf(fonts, currentFont);
                        int next = (idx + 1) % fonts.Length;
                        WriteTerminalFont(fonts[next]);
                        terminal.WriteLine(Loc.Get("base.pref_font_set", fonts[next]), "green");
                        terminal.WriteLine(Loc.Get("base.pref_font_update"), "white");
                        await Pacing.Wait(800);
                    }
                    break;

                case "8":
                    currentPlayer.AutoLevelUp = !currentPlayer.AutoLevelUp;
                    if (currentPlayer.AutoLevelUp)
                    {
                        terminal.WriteLine(Loc.Get("base.pref_autolevel_enabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_autolevel_enabled_desc"), "white");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("base.pref_autolevel_disabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_autolevel_disabled_desc"), "white");
                    }
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                    break;

                case "9":
                    currentPlayer.CompactMode = !currentPlayer.CompactMode;
                    GameConfig.CompactMode = currentPlayer.CompactMode;
                    if (currentPlayer.CompactMode)
                    {
                        terminal.WriteLine(Loc.Get("base.pref_compact_enabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_compact_enabled_desc"), "white");
                        terminal.WriteLine(Loc.Get("base.pref_compact_enabled_keys"), "white");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("base.pref_compact_disabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_compact_disabled_desc"), "white");
                    }
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                    break;

                case "U" when telemetryShown:
                    // 1.2.7: opt-in telemetry (the question again to turn it on; off, or a new id)
                    await TelemetryPrompt.PreferenceChosenAsync(terminal, telemetryStore!, telemetryLogin, currentPlayer.ScreenReaderMode);
                    break;

                case "S":
                    // 2.0: Main Street layout, the classic menu (default) or the districts
                    currentPlayer.DistrictsMainStreet = !currentPlayer.DistrictsMainStreet;
                    terminal.WriteLine(Loc.Get("base.pref_main_street_layout_set", MainStreetLayoutName(!currentPlayer.DistrictsMainStreet)), "green");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "E" when WebMenuKeysSettingShown:
                    // 1.3.9: the web client's menus act on one key (default) or wait for Enter; the next Client.Menu says which
                    currentPlayer.WebMenuKeysNeedEnter = !currentPlayer.WebMenuKeysNeedEnter;
                    terminal.WriteLine(Loc.Get("base.pref_web_menu_keys_need_enter_set", Loc.Get(currentPlayer.WebMenuKeysNeedEnter ? "prefs.on" : "prefs.off")), "green");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "E" when MenuKeysSettingShown && !WebMenuKeysSettingShown:
                    // v1.1.15: single-player console menus wait for Enter (default) or act on one key
                    currentPlayer.MenuKeysNeedEnter = !currentPlayer.MenuKeysNeedEnter;
                    GameConfig.MenuKeysNeedEnter = currentPlayer.MenuKeysNeedEnter;
                    terminal.WriteLine(Loc.Get("base.pref_menu_keys_need_enter_set", Loc.Get(currentPlayer.MenuKeysNeedEnter ? "prefs.on" : "prefs.off")), "green");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "H":
                    // v1.1.13: auto-combat potion threshold, 20-70% in steps of 10
                    currentPlayer.AutoCombatHealPercent = GameConfig.NextAutoCombatHealPercent(currentPlayer.AutoCombatHealPercent);
                    terminal.WriteLine(Loc.Get("base.pref_auto_combat_heal_set", currentPlayer.AutoCombatHealPercent), "green");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "A":
                    currentPlayer.AutoEquipDisabled = !currentPlayer.AutoEquipDisabled;
                    if (currentPlayer.AutoEquipDisabled)
                    {
                        terminal.WriteLine(Loc.Get("base.pref_autoequip_disabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_autoequip_disabled_desc"), "white");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("base.pref_autoequip_enabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_autoequip_enabled_desc"), "white");
                    }
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                    break;

                case "P":
                    currentPlayer.DisableCharacterMonsterArt = !currentPlayer.DisableCharacterMonsterArt;
                    GameConfig.DisableCharacterMonsterArt = currentPlayer.DisableCharacterMonsterArt;
                    if (currentPlayer.DisableCharacterMonsterArt)
                    {
                        terminal.WriteLine(Loc.Get("base.pref_char_monster_art_disabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_char_monster_art_disabled_desc"), "white");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("base.pref_char_monster_art_enabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_char_monster_art_enabled_desc"), "white");
                    }
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                    break;

                case "L":
                    // Auto-look toggle (online/MUD only — single-player already redraws every turn)
                    if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
                    {
                        currentPlayer.AutoLook = !currentPlayer.AutoLook;
                        GameConfig.AutoLook = currentPlayer.AutoLook;
                        if (currentPlayer.AutoLook)
                        {
                            terminal.WriteLine(Loc.Get("base.pref_autolook_enabled"), "green");
                            terminal.WriteLine(Loc.Get("base.pref_autolook_enabled_desc"), "white");
                        }
                        else
                        {
                            terminal.WriteLine(Loc.Get("base.pref_autolook_disabled"), "green");
                            terminal.WriteLine(Loc.Get("base.pref_autolook_disabled_desc"), "white");
                        }
                        await GameEngine.Instance.SaveCurrentGame();
                        await Pacing.Wait(1000);
                    }
                    break;

                case "M":
                    currentPlayer.DungeonAutoMap = !currentPlayer.DungeonAutoMap;
                    if (currentPlayer.DungeonAutoMap)
                    {
                        terminal.WriteLine(Loc.Get("dungeon.automap_enabled"), "green");
                        terminal.WriteLine(Loc.Get("base.pref_automap_enabled_desc"), "white");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("dungeon.automap_disabled"), "green");
                    }
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                    break;

                case "D":
                    // Cycle date format: MM/DD → DD/MM → YYYY-MM-DD → MM/DD
                    currentPlayer.DateFormatPreference = (currentPlayer.DateFormatPreference + 1) % 3;
                    GameConfig.DateFormat = currentPlayer.DateFormatPreference;
                    string newDateFormat = currentPlayer.DateFormatPreference switch
                    {
                        1 => "DD/MM/YYYY",
                        2 => "YYYY-MM-DD",
                        _ => "MM/DD/YYYY"
                    };
                    terminal.WriteLine(Loc.Get("base.date_format_set", newDateFormat), "green");
                    terminal.WriteLine($"  {Loc.Get("base.date_format_example")}: {GameConfig.FormatDate(DateTime.Now, currentPlayer.DateFormatPreference)}", "gray");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(800);
                    break;

                case "B":
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("prefs.select_language"), "bright_yellow");
                    terminal.WriteLine("");
                    var langs = UsurperRemake.Systems.Loc.AvailableLanguages;
                    for (int li = 0; li < langs.Length; li++)
                    {
                        var marker = langs[li].Code == currentPlayer.Language ? " *" : "";
                        terminal.WriteLine($"  {li + 1}. {langs[li].Name}{marker}");
                    }
                    terminal.WriteLine("");
                    var langChoice = await terminal.GetInput(Loc.Get("ui.your_choice"));
                    if (int.TryParse(langChoice.Trim(), out int langIdx) && langIdx >= 1 && langIdx <= langs.Length)
                    {
                        var selectedLang = langs[langIdx - 1].Code;
                        currentPlayer.Language = selectedLang;
                        GameConfig.Language = selectedLang;
                        terminal.WriteLine(Loc.Get("prefs.language_set", UsurperRemake.Systems.Loc.GetLanguageName(selectedLang)), "green");
                        // Invalidate cached dungeon floor so rooms regenerate in new language
                        var dungeonLoc = LocationManager.Instance?.GetLocation(GameLocation.Dungeons) as DungeonLocation;
                        dungeonLoc?.InvalidateFloorCache();
                        await GameEngine.Instance.SaveCurrentGame();
                        await Pacing.Wait(800);
                    }
                    break;

                case "T":
                    terminal.WriteLine("");
                    terminal.SetColor("bright_yellow");
                    terminal.WriteLine($"  {Loc.Get("base.select_title")}");
                    terminal.WriteLine("");

                    // Gather all available titles
                    var availableTitles = new List<string>();

                    // King/Queen title (while on the throne)
                    if (currentPlayer.King)
                        availableTitles.Add(currentPlayer.Sex == CharacterSex.Female ? "Queen" : "King");

                    // Knight title
                    if (currentPlayer.IsKnighted)
                        availableTitles.Add(currentPlayer.Sex == CharacterSex.Female ? "Dame" : "Sir");

                    // Arena Champion tier title. Earned by completing the Anchor Road
                    // Gauntlet. The combat bonus (Grand Champion +3% / +3%) is gated on
                    // ArenaChampionTier independently, so hiding the title here doesn't
                    // lose the bonus.
                    if (currentPlayer.ArenaChampionTier > 0)
                    {
                        var earnedTier = (UsurperRemake.Data.GauntletChampionData.ArenaTier)currentPlayer.ArenaChampionTier;
                        string arenaTitle = UsurperRemake.Data.GauntletChampionData.GetTierTitle(earnedTier);
                        if (!string.IsNullOrEmpty(arenaTitle) && !availableTitles.Contains(arenaTitle))
                            availableTitles.Add(arenaTitle);
                    }

                    // MetaProgression titles (earned across NG+ cycles)
                    var metaTitles = MetaProgressionSystem.Instance.UnlockedTitles;
                    foreach (var mt in metaTitles)
                        if (!availableTitles.Contains(mt)) availableTitles.Add(mt);

                    if (availableTitles.Count == 0)
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine($"  {Loc.Get("base.no_titles")}");
                        terminal.WriteLine($"  {Loc.Get("base.titles_hint")}");
                        await Pacing.Wait(2000);
                    }
                    else
                    {
                        terminal.SetColor("white");
                        terminal.WriteLine($"  0. ({Loc.Get("ui.none")}) -- {Loc.Get("base.remove_title")}");
                        for (int ti = 0; ti < availableTitles.Count; ti++)
                        {
                            string marker = availableTitles[ti] == currentPlayer.NobleTitle ? " *" : "";
                            terminal.WriteLine($"  {ti + 1}. {availableTitles[ti]}{marker}");
                        }
                        terminal.WriteLine("");
                        var titleChoice = await terminal.GetInput($"  {Loc.Get("base.select_prompt")}");
                        if (titleChoice.Trim() == "0")
                        {
                            currentPlayer.NobleTitle = null;
                            terminal.SetColor("green");
                            terminal.WriteLine($"  {Loc.Get("base.title_removed")}");
                            await GameEngine.Instance.SaveCurrentGame();
                            await Pacing.Wait(1000);
                        }
                        else if (int.TryParse(titleChoice.Trim(), out int titleIdx) && titleIdx >= 1 && titleIdx <= availableTitles.Count)
                        {
                            currentPlayer.NobleTitle = availableTitles[titleIdx - 1];
                            terminal.SetColor("green");
                            terminal.WriteLine($"  {Loc.Get("base.title_set", currentPlayer.NobleTitle, currentPlayer.DisplayName)}");
                            await GameEngine.Instance.SaveCurrentGame();
                            await Pacing.Wait(1000);
                        }
                    }
                    break;

                case "O":
                    terminal.WriteLine("");
                    terminal.SetColor("bright_yellow");
                    terminal.WriteLine($"  {Loc.Get("creation.orientation")}");
                    terminal.WriteLine("");
                    terminal.SetColor("white");
                    terminal.WriteLine($"  {Loc.Get("creation.orientation_1")}");
                    terminal.WriteLine($"  {Loc.Get("creation.orientation_2")}");
                    terminal.WriteLine($"  {Loc.Get("creation.orientation_3")}");
                    terminal.WriteLine($"  {Loc.Get("creation.orientation_4")}");
                    terminal.WriteLine("");
                    var oriChoice = await terminal.GetInput(Loc.Get("ui.your_choice"));
                    switch (oriChoice.Trim())
                    {
                        case "1":
                            currentPlayer.Orientation = SexualOrientation.Straight;
                            break;
                        case "2":
                            currentPlayer.Orientation = SexualOrientation.Gay;
                            break;
                        case "3":
                            currentPlayer.Orientation = SexualOrientation.Bisexual;
                            break;
                        case "4":
                            currentPlayer.Orientation = SexualOrientation.Asexual;
                            break;
                    }
                    terminal.SetColor("green");
                    terminal.WriteLine($"  {Loc.Get("base.orientation_set", GetOrientationLabel(currentPlayer.Orientation))}");
                    await GameEngine.Instance.SaveCurrentGame();
                    await Pacing.Wait(1000);
                    break;

                case "0":
                case "":
                    exitPrefs = true;
                    // Force location redraw so theme/compact/language changes are visible immediately
                    _locationEntryDisplayed = false;
                    // MUD mode: clear the screen so stale preferences menu doesn't linger
                    if (UsurperRemake.BBS.DoorMode.IsMudServerMode)
                        terminal.WriteRawAnsi("\x1b[2J\x1b[H");
                    break;

                default:
                    terminal.WriteLine(Loc.Get("base.invalid_choice_simple"), "red");
                    await Pacing.Wait(500);
                    break;
            }
        }
    }

    /// <summary>
    /// v0.65.7: single-player difficulty changer ([~] Preferences option 5).
    /// Closes the Quick Start gap: creation's difficulty screen is skipped by
    /// Quick Start (defaulting to Normal) and the flow's design promise is
    /// that every skipped choice has a Preferences mirror -- difficulty was
    /// the one exception. Never reachable in online mode (option hidden +
    /// case guarded): online difficulty is forced Normal at every login and
    /// server admins tune global multipliers instead.
    ///
    /// Same letters as character creation (E/N/H/!). Switching INTO Nightmare
    /// reuses the creation flow's permadeath warning + confirmation, plus a
    /// note that Nightmare disables the Last Stand / Death's Door survival
    /// guarantees. Applied to both the save field and the live
    /// DifficultySystem.CurrentDifficulty, then saved immediately.
    /// </summary>
    private async Task ChangeDifficultyPreference()
    {
        terminal.ClearScreen();
        if (IsScreenReader)
        {
            terminal.WriteLine(Loc.Get("prefs.difficulty_header"));
        }
        else
        {
            WriteBoxHeader(Loc.Get("prefs.difficulty_header"), "bright_yellow");
        }
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("prefs.difficulty_current")} ");
        terminal.SetColor(DifficultySystem.GetColor(currentPlayer.Difficulty));
        terminal.WriteLine(DifficultySystem.GetLocalizedName(currentPlayer.Difficulty));
        terminal.WriteLine("");

        var options = new (string Letter, DifficultyMode Mode)[]
        {
            ("E", DifficultyMode.Easy),
            ("N", DifficultyMode.Normal),
            ("H", DifficultyMode.Hard),
            ("!", DifficultyMode.Nightmare),
        };
        foreach (var (letter, mode) in options)
        {
            if (IsScreenReader)
            {
                terminal.WriteLine($"{letter}. {DifficultySystem.GetLocalizedName(mode)} - {DifficultySystem.GetLocalizedDescription(mode)}");
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write(letter);
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor(DifficultySystem.GetColor(mode));
                terminal.Write($"{DifficultySystem.GetLocalizedName(mode),-11}");
                terminal.SetColor("gray");
                terminal.WriteLine(DifficultySystem.GetLocalizedDescription(mode));
            }
        }
        terminal.WriteLine("");

        terminal.SetColor("white");
        var input = (await terminal.GetInput(Loc.Get("prefs.difficulty_prompt"))).Trim().ToUpperInvariant();
        DifficultyMode? selected = input switch
        {
            "E" => DifficultyMode.Easy,
            "N" => DifficultyMode.Normal,
            "H" => DifficultyMode.Hard,
            "!" => DifficultyMode.Nightmare,
            _ => (DifficultyMode?)null,
        };

        if (selected == null || selected == currentPlayer.Difficulty)
        {
            terminal.WriteLine(Loc.Get("prefs.difficulty_unchanged"), "gray");
            await Pacing.Wait(800);
            return;
        }

        if (selected == DifficultyMode.Nightmare)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("creation.difficulty.nightmare_desc1"));
            terminal.WriteLine(Loc.Get("creation.difficulty.nightmare_desc2"));
            terminal.WriteLine(Loc.Get("creation.difficulty.nightmare_desc3"));
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("prefs.difficulty_nightmare_note"));
            terminal.WriteLine("");
            terminal.SetColor("white");
            if (!await terminal.AskYesNoAsync(Loc.Get("creation.difficulty.nightmare_confirm"), enterDefault: false))
            {
                terminal.WriteLine(Loc.Get("creation.difficulty.nightmare_wise"), "green");
                await Pacing.Wait(1200);
                return;
            }
        }

        currentPlayer.Difficulty = selected.Value;
        // v0.65.7 audit F1: anchor / clear the Nightmare achievement ladder.
        // Switching IN anchors at the current level (achievements measure levels
        // gained on Nightmare); switching OUT clears the anchor.
        currentPlayer.NightmareStartLevel =
            selected == DifficultyMode.Nightmare ? Math.Max(1, currentPlayer.Level) : 0;
        DifficultySystem.CurrentDifficulty = selected.Value;
        await GameEngine.Instance.SaveCurrentGame();

        terminal.WriteLine("");
        terminal.SetColor(DifficultySystem.GetColor(selected.Value));
        terminal.WriteLine(Loc.Get("prefs.difficulty_set", DifficultySystem.GetLocalizedName(selected.Value)));
        await Pacing.Wait(1500);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Screen Reader Accessibility Helpers
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Whether the current player has screen reader mode enabled.
    /// </summary>
    protected bool IsScreenReader => currentPlayer?.ScreenReaderMode == true;

    /// <summary>
    /// v0.57.2 — Party Inventory Viewer (Phase 1 of the "mule" pattern).
    /// Shows a list of party members (companions, spouse/lover, team NPCs) and lets the player
    /// view what's in each one's inventory and take items back to their own inventory. Phase 1 is
    /// view + take only; "give to companion" comes later.
    ///
    /// Called from TeamCorner, Home, Inn, and the Dungeon party-management menu. Caller supplies
    /// the appropriate party list (e.g. Home supplies spouse+lover+companions, Dungeon supplies
    /// current teammates). Empty-party case is handled — method just shows a message and returns.
    /// </summary>
    protected async Task ShowPartyInventoryViewer(List<Character> partyMembers)
    {
        if (partyMembers == null) partyMembers = new List<Character>();

        // Filter out grouped players (they manage their own inventory) and echoes (read-only snapshots)
        partyMembers = partyMembers
            .Where(m => m != null && !m.IsGroupedPlayer && !m.IsEcho)
            .ToList();

        if (partyMembers.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("party_inv.no_members"));
            await terminal.PressAnyKey();
            return;
        }

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("party_inv.header"), "bright_cyan", 60);
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("party_inv.subtitle"));
            terminal.WriteLine("");

            for (int i = 0; i < partyMembers.Count; i++)
            {
                var m = partyMembers[i];
                int invCount = m.Inventory?.Count ?? 0;

                terminal.SetColor("bright_yellow");
                terminal.Write($"  {i + 1}. ");
                terminal.SetColor("white");
                terminal.Write($"{m.DisplayName,-24}");
                terminal.SetColor("gray");
                terminal.Write($" {Loc.Get("ui.level")} {m.Level,-3} ");

                if (invCount == 0)
                {
                    terminal.SetColor("dark_gray");
                    terminal.WriteLine(Loc.Get("party_inv.empty_count"));
                }
                else
                {
                    terminal.SetColor(invCount > 10 ? "bright_green" : "cyan");
                    terminal.WriteLine(Loc.Get("party_inv.item_count", invCount));
                }
            }

            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("party_inv.select_member"));
            terminal.WriteLine("");
            terminal.Write(Loc.Get("ui.your_choice"));
            terminal.SetColor("white");

            var input = (await terminal.ReadLineAsync()).Trim().ToUpper();
            if (input == "Q" || string.IsNullOrEmpty(input)) return;

            if (!int.TryParse(input, out int idx) || idx < 1 || idx > partyMembers.Count)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("ui.invalid_choice"));
                await Pacing.Wait(900);
                continue;
            }

            await ShowSinglePartyMemberInventory(partyMembers[idx - 1]);
        }
    }

    /// <summary>
    /// Render one NPC's inventory list with take-back option. Items taken back are subject to
    /// the player's normal inventory cap — if the player is full, the take is refused.
    /// </summary>
    private async Task ShowSinglePartyMemberInventory(Character member)
    {
        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("party_inv.member_header", member.DisplayName), "bright_cyan", 60);
            terminal.WriteLine("");

            var inv = member.Inventory ?? new List<Item>();
            if (inv.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("party_inv.empty_inventory", member.DisplayName));
                terminal.WriteLine("");
                await terminal.PressAnyKey();
                return;
            }

            for (int i = 0; i < inv.Count; i++)
            {
                var item = inv[i];
                string display = item.IsIdentified
                    ? ItemNames.Display(item)
                    : LootGenerator.GetUnidentifiedName(item);

                terminal.SetColor("bright_yellow");
                terminal.Write($"  {i + 1,2}. ");
                terminal.SetColor(item.IsCursed ? "bright_red" : "white");
                terminal.Write($"{display,-34}");
                terminal.SetColor("gray");
                if (item.Value > 0)
                    terminal.Write($" {item.Value,8:N0}g");
                if (item.IsCursed)
                {
                    terminal.SetColor("bright_red");
                    terminal.Write(" [" + Loc.Get("ui.cursed") + "]");
                }
                terminal.WriteLine("");
            }

            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("party_inv.take_prompt"));
            terminal.WriteLine("");
            terminal.Write(Loc.Get("ui.your_choice"));
            terminal.SetColor("white");

            var input = (await terminal.ReadLineAsync()).Trim().ToUpper();
            if (input == "Q" || string.IsNullOrEmpty(input)) return;

            if (!int.TryParse(input, out int idx) || idx < 1 || idx > inv.Count)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("ui.invalid_choice"));
                await Pacing.Wait(900);
                continue;
            }

            var chosenItem = inv[idx - 1];

            if (currentPlayer.IsInventoryFull)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("party_inv.player_inventory_full"));
                await Pacing.Wait(1500);
                continue;
            }

            // Transfer: remove from NPC, add to player.
            member.Inventory!.Remove(chosenItem);
            currentPlayer.Inventory.Add(chosenItem);

            // v0.57.4: forensic log for take-back — complement to combat [T]'s
            // transfer log, so round-trips like "gave the item to companion,
            // later took it back" are fully traceable through logs.
            string takeBackCategory = member is NPC ? "NPC_BAG" : "COMPANION_BAG";
            DebugLogger.Instance.LogInfo(takeBackCategory,
                $"PartyInv TAKE-BACK ← {member.DisplayName}: \"{chosenItem.Name}\" (bag remaining: {member.Inventory.Count})");

            terminal.SetColor("bright_green");
            string takenName = chosenItem.IsIdentified
                ? ItemNames.Display(chosenItem)
                : LootGenerator.GetUnidentifiedName(chosenItem);
            UIHelper.WriteRow(terminal, Loc.Get("party_inv.taken", takenName, member.DisplayName));

            // Persist the change — NPC inventories live on the canonical NPC (world_state in online mode)
            // so take-back needs to flush both save paths, mirroring the equip/unequip patterns.
            CombatEngine.SyncNPCTeammateToActiveNPCs(member);
            SaveSystem.Instance.ResetAutoSaveThrottle();
            await SaveSystem.Instance.AutoSave(currentPlayer);
            if (DoorMode.IsOnlineMode && OnlineStateManager.Instance != null)
            {
                try { await OnlineStateManager.Instance.SaveAllSharedState(); }
                catch (Exception ex) { DebugLogger.Instance.LogError("PARTYINV", $"SaveAllSharedState failed after take-back: {ex.Message}"); }
            }

            await Pacing.Wait(1200);
        }
    }

    /// <summary>
    /// Write a centered box header (╔═══╗ / ║ TITLE ║ / ╚═══╝).
    /// In screen reader mode, outputs plain text title only.
    /// </summary>
    /// <summary>
    /// 1.3.11 (K3): menu rows as " [K] Label" cells laid out by HealerLocation.MenuGridRows, so a label never runs into
    /// the next key and no row passes 79 columns in any language. Labels come through Loc with their own leading space.
    /// </summary>
    internal static List<List<(string Key, string Label)>> MenuCells(params (string Key, string Label)[][] rows)
        => rows.Select(r => r.Select(c => (c.Key, c.Label.Trim())).ToList()).ToList();

    protected void WriteMenuCells(List<List<(string Key, string Label)>> rows, Func<string, string> keyColor = null)
    {
        foreach (var row in HealerLocation.MenuGridRows(rows, 79))
        {
            foreach (var (key, label, pad) in row)
            {
                terminal.SetColor("darkgray");
                terminal.Write(" [");
                terminal.SetColor(keyColor?.Invoke(key) ?? "bright_yellow");
                terminal.Write(key);
                terminal.SetColor("darkgray");
                terminal.Write("]");
                terminal.SetColor("white");
                terminal.Write(" " + label + new string(' ', pad));
            }
            terminal.WriteLine("");
        }
    }

    protected void WriteBoxHeader(string title, string color = "bright_cyan", int width = 78)
    {
        if (IsScreenReader)
        {
            terminal.WriteLine(title);
            return;
        }
        terminal.SetColor(color);
        terminal.WriteLine($"╔{new string('═', width)}╗");
        int titleWidth = TextWidth.Width(title);
        if (titleWidth > width)
        {
            title = TextWidth.Truncate(title, width);
            titleWidth = TextWidth.Width(title);
        }
        int l = (width - titleWidth) / 2;
        int r = width - titleWidth - l;
        terminal.WriteLine($"║{new string(' ', l)}{title}{new string(' ', r)}║");
        terminal.WriteLine($"╚{new string('═', width)}╝");
    }

    /// <summary>
    /// Write a section header like "═══ Title ═══".
    /// In screen reader mode, outputs plain text title only.
    /// </summary>
    protected void WriteSectionHeader(string title, string color = "white")
    {
        if (IsScreenReader)
        {
            terminal.WriteLine(title);
            return;
        }
        terminal.SetColor(color);
        terminal.WriteLine($"═══ {title} ═══");
    }

    /// <summary>
    /// Write a thin divider line (───). In screen reader mode, outputs nothing.
    /// </summary>
    protected void WriteDivider(int width = 78, string color = "darkgray")
    {
        if (!IsScreenReader)
        {
            terminal.SetColor(color);
            terminal.WriteLine(new string('─', width));
        }
    }

    /// <summary>
    /// Write a thick divider line (═══). In screen reader mode, outputs nothing.
    /// </summary>
    protected void WriteThickDivider(int width = 78, string color = "darkgray")
    {
        if (!IsScreenReader)
        {
            terminal.SetColor(color);
            terminal.WriteLine(new string('═', width));
        }
    }

    /// <summary>
    /// Write a single menu option. In screen reader mode uses "K. Label" format.
    /// In normal mode uses color-switched [K] Label format.
    /// </summary>
    protected void WriteSRMenuOption(string key, string label, bool available = true, string keyColor = "bright_yellow")
    {
        if (IsScreenReader)
        {
            terminal.WriteLine($"{key}. {label}");
            return;
        }
        string textColor = available ? "white" : "dark_gray";
        string actualKeyColor = available ? keyColor : "dark_gray";
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor(actualKeyColor);
        terminal.Write(key);
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor(textColor);
        terminal.WriteLine(label);
    }

    /// <summary>
    /// v1.1.12: choose one entry from a list, shaped on the Inn patron list. Pages of 10, numbers count
    /// across pages, N/P page, a typed name or the unique start of one also chooses (an exact name wins
    /// over a longer one), a part that fits several lists only those, and Enter or 0 cancels (with a name
    /// filter on, Enter first brings the full list back). Null when cancelled or the list is empty.
    /// </summary>
    protected internal async Task<T?> PickFromList<T>(IReadOnlyList<T> items, Func<T, string> rowFormatter,
        Func<T, string> nameSelector, string titleKey, Func<T, string>? rowColor = null, params object[] titleArgs) where T : class
    {
        if (items == null || items.Count == 0) return null;
        const int pageSize = 10;
        var all = items.ToList();
        var shown = all;
        string? filter = null;
        int pageIndex = 0;
        while (true)
        {
            int totalPages = Math.Max(1, (shown.Count + pageSize - 1) / pageSize);
            pageIndex = Math.Clamp(pageIndex, 0, totalPages - 1);
            var pageRows = shown.Skip(pageIndex * pageSize).Take(pageSize).ToList();

            terminal.ClearScreen();
            WriteSectionHeader(Loc.Get(titleKey, titleArgs), "bright_cyan");
            terminal.WriteLine("");
            if (filter != null)
            {
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.pick_matching", filter));
                terminal.WriteLine("");
            }
            for (int i = 0; i < pageRows.Count; i++)
            {
                int number = pageIndex * pageSize + i + 1;
                terminal.SetColor(rowColor?.Invoke(pageRows[i]) ?? "white");
                terminal.WriteLine(IsScreenReader ? $"  {number}. {rowFormatter(pageRows[i])}" : $"  [{number}] {rowFormatter(pageRows[i])}");
            }
            terminal.WriteLine("");
            if (totalPages > 1)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(Loc.Get("team.recruit_page_footer", pageIndex * pageSize + 1, pageIndex * pageSize + pageRows.Count, shown.Count, pageIndex + 1, totalPages));
            }
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(IsScreenReader ? $"0. {Loc.Get("ui.cancel")}" : $"[0] {Loc.Get("ui.cancel")}");
            terminal.WriteLine("");

            string input = ((await terminal.GetInput(Loc.Get(totalPages > 1 ? "base.pick_nav_pages" : "base.pick_nav"))) ?? "").Trim();
            if (input.Length == 0 && filter != null) { shown = all; filter = null; pageIndex = 0; continue; }
            if (input.Length == 0 || input == "0") return null;
            string upper = input.ToUpperInvariant();
            if (upper == "N" && totalPages > 1) { if (pageIndex + 1 < totalPages) pageIndex++; continue; }
            if (upper == "P" && totalPages > 1) { if (pageIndex > 0) pageIndex--; continue; }

            if (int.TryParse(input, out int pick))
            {
                if (pick >= 1 && pick <= shown.Count) return shown[pick - 1];
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.pick_no_number", pick, shown.Count));
                await terminal.PressAnyKey();
                continue;
            }

            // v1.1.12: a name typed in its exact case wins, so two names differing only in case can each be chosen
            var sameCase = all.Where(x => string.Equals(nameSelector(x) ?? "", input, StringComparison.Ordinal)).ToList();
            if (sameCase.Count == 1) return sameCase[0];
            var exact = all.Where(x => string.Equals(nameSelector(x) ?? "", input, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) return exact[0];
            var matches = all.Where(x => (nameSelector(x) ?? "").StartsWith(input, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
                matches = all.Where(x => (nameSelector(x) ?? "").Contains(input, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1) return matches[0];
            if (matches.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.pick_no_match", input));
                await terminal.PressAnyKey();
                continue;
            }
            shown = matches; filter = input; pageIndex = 0;
        }
    }

    /// <summary>
    /// Check if we're running inside WezTerm (which supports font switching).
    /// </summary>
    internal static bool IsRunningInWezTerm()
    {
        var termProgram = Environment.GetEnvironmentVariable("TERM_PROGRAM");
        return string.Equals(termProgram, "WezTerm", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Read the current terminal font preference from font-choice.txt.
    /// Returns "JetBrains Mono" if no preference file exists.
    /// </summary>
    internal static string ReadCurrentFont()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "font-choice.txt");
            if (File.Exists(path))
            {
                var line = File.ReadAllText(path).Trim();
                if (!string.IsNullOrEmpty(line)) return line;
            }
        }
        catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[ReadCurrentFont] Failed to read font-choice.txt: {ex.Message}"); }
        return "JetBrains Mono";
    }

    /// <summary>
    /// Write the terminal font preference to font-choice.txt.
    /// WezTerm auto-reloads its config and picks up the change.
    /// </summary>
    internal static void WriteTerminalFont(string fontName)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "font-choice.txt");
            File.WriteAllText(path, fontName);
        }
        catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[WriteTerminalFont] Failed to write font-choice.txt: {ex.Message}"); }
    }

    /// <summary>
    /// Talk to an NPC at the current location
    /// </summary>
    protected virtual async Task TalkToNPC()
    {
        var npcsHere = GetLiveNPCsAtLocation();

        // Also include any static LocationNPCs, but exclude special NPCs that have
        // their own dedicated interaction paths (e.g., Seth Able has [F] Challenge).
        // v0.65.7 audit: dead filter added for parity with GetLiveNPCsAtLocation --
        // a dead NPC lingering in a static location list was still talkable here
        // (the old "dead NPC interactions" bug class).
        var allNPCs = new List<NPC>(LocationNPCs.Where(n => !n.IsSpecialNPC && n.IsAlive && !n.IsDead));
        foreach (var npc in npcsHere)
        {
            if (!npc.IsSpecialNPC && !allNPCs.Any(n => n.Name2 == npc.Name2))
                allNPCs.Add(npc);
        }

        if (allNPCs.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.no_one_to_talk"));
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("base.people_nearby"), "bright_cyan");
        terminal.WriteLine("");

        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("base.who_talk_to")}");
        terminal.WriteLine("");

        // List NPCs with numbers
        for (int i = 0; i < allNPCs.Count; i++)
        {
            var npc = allNPCs[i];

            // Get relationship status with player
            int relationLevel = RelationshipSystem.GetRelationshipStatus(currentPlayer, npc);
            var (relationColor, relationText, relationSymbol) = GetRelationshipDisplayInfo(relationLevel);

            terminal.SetColor("white");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write($"{i + 1}");
            terminal.SetColor("white");
            terminal.Write("] ");

            // Name color based on relationship rather than alignment
            terminal.SetColor(relationColor);
            terminal.Write($"{npc.Name2}");

            // Show class/level
            terminal.SetColor("gray");
            terminal.Write($" - {Loc.Get("base.guard_level")} {npc.Level} {npc.ClassName}");

            // Show relationship status in brackets with color
            terminal.Write(" [");
            terminal.SetColor(relationColor);
            terminal.Write(relationText);
            if (!string.IsNullOrEmpty(relationSymbol))
            {
                terminal.SetColor("bright_red");
                terminal.Write($" {relationSymbol}");
            }
            terminal.SetColor("gray");
            terminal.WriteLine("]");
        }

        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write("  [");
        terminal.SetColor("bright_yellow");
        terminal.Write("0");
        terminal.SetColor("white");
        terminal.WriteLine($"] {Loc.Get("base.never_mind")}");
        terminal.WriteLine("");

        string choice = await terminal.GetInput(Loc.Get("base.talk_to_who"));

        if (int.TryParse(choice, out int targetIndex) && targetIndex >= 1 && targetIndex <= allNPCs.Count)
        {
            var npc = allNPCs[targetIndex - 1];
            await InteractWithNPC(npc);
        }
        else if (choice != "0")
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.decide_not_talk"));
            await Pacing.Wait(1000);
        }
    }

    /// <summary>
    /// Have a conversation with an NPC
    /// </summary>
    protected virtual async Task InteractWithNPC(NPC npc)
    {
        npc.IsInConversation = true; // Protect from world sim during interaction
        try
        {
            // v0.62.x "Light and Dark" Phase 2 (Dread ladder): a Dark/Evil player at Terror+ Dread
            // standing makes much weaker ordinary NPCs flee before a word is spoken. Gated to the
            // Dark/Evil band (a Balanced line-walker with high Darkness doesn't qualify) and to
            // non-story, non-king NPCs more than GameConfig.DreadFleeLevelGap levels below the player,
            // so quest targets, the king, and near-peers still interact normally. The finally below
            // resets IsInConversation, so the early return is safe.
            var alignSys = AlignmentSystem.Instance;
            var alignBand = alignSys.GetAlignment(currentPlayer);
            bool isDarkBand = alignBand == AlignmentSystem.AlignmentType.Dark || alignBand == AlignmentSystem.AlignmentType.Evil;
            bool isLightBand = alignBand == AlignmentSystem.AlignmentType.Holy || alignBand == AlignmentSystem.AlignmentType.Good;

            // v0.63.0 slice 1: if this NPC is the player's adult child, prepend
            // "(your daughter / son / child)" to the header so the player can
            // tell at a glance. Computed once; reused at both the flee branch
            // and the conversation loop.
            var family = UsurperRemake.Systems.FamilySystem.Instance;
            bool isAdultChild = family?.IsAdultChildOf(npc, currentPlayer) ?? false;
            string familyTag = isAdultChild ? family!.GetChildTagFor(npc, currentPlayer) : "";
            string headerName = WithRulerTitle(npc, string.IsNullOrEmpty(familyTag) ? npc.Name2 : $"{npc.Name2} {familyTag}");

            // v0.63.0 slice 2 C1: family overrides Dread. Even at Nightmare-tier
            // Dread, your own kid doesn't flee on sight -- they recognize you
            // and the recognition moment takes precedence over the standing-driven
            // flee. Run BEFORE the Dread flee check. Idempotent via RecognizedChildren.
            if (isAdultChild && !string.IsNullOrEmpty(npc.ID)
                && !currentPlayer.RecognizedChildren.Contains(npc.ID))
            {
                await PlayAdultChildRecognitionMoment(npc);
                currentPlayer.RecognizedChildren.Add(npc.ID);
                // Persist on the next save tick so the recognition can't fire twice
                // across a disconnect mid-conversation.
                _ = GameEngine.Instance.SaveCurrentGame();
            }

            // v0.63.1 family-grudge consumer: an NPC whose parent / sibling /
            // child the player killed refuses to talk to them. Skipped for the
            // player's own adult children -- the recognition path already ran
            // above, and the parent-grade relationship overrides the grudge by
            // design. Story NPCs / kings exempt so quest flow never soft-locks.
            if (!isAdultChild && !npc.IsStoryNPC && !npc.King
                && UsurperRemake.Systems.FamilySystem.HasGrudgeAgainst(npc, currentPlayer))
            {
                terminal.ClearScreen();
                WriteBoxHeader(Loc.Get("base.talking_to", headerName), "bright_cyan");
                terminal.WriteLine("");
                // 1.3.11 (K17): a dying wish message still reaches them, on this screen, after the clear; the refusal stands
                bool messageDelivered = NPCPetitionSystem.DeliverDyingMessages(currentPlayer, npc, terminal);
                terminal.SetColor("bright_red");
                terminal.WriteLine($"  {Loc.Get("family.grudge_refuse_talk", npc.Name2)}");
                terminal.WriteLine("");
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("family.grudge_refuse_talk_sub")}");
                if (messageDelivered) await terminal.PressAnyKey();   // the savings and the refusal both stay until Enter
                else await Pacing.Wait(1500);
                return;
            }

            if (!isAdultChild
                && isDarkBand
                && alignSys.GetDreadTier(currentPlayer) >= AlignmentSystem.DreadTier.Terror
                && npc.Level > 0 && npc.IsAlive && !npc.IsStoryNPC && !npc.King
                && npc.Level < currentPlayer.Level - GameConfig.DreadFleeLevelGap)
            {
                terminal.ClearScreen();
                WriteBoxHeader(Loc.Get("base.talking_to", headerName), "bright_cyan");
                terminal.WriteLine("");
                terminal.SetColor("bright_red");
                terminal.WriteLine($"  {Loc.Get("dread.npc_flees", npc.Name2)}");
                terminal.WriteLine("");
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("dread.npc_flees_sub")}");
                await Pacing.Wait(1500);
                return;
            }

            bool stayInConversation = true;
            bool isFirstGreeting = true;

            while (stayInConversation)
            {
                terminal.ClearScreen();
                WriteBoxHeader(Loc.Get("base.talking_to", headerName), "bright_cyan");
                terminal.WriteLine("");

                // Show NPC portrait (skip for screen readers and art-disabled).
                // The classic procedural portrait is the only path. The v0.65.7
                // AI-generated portraits were removed: they did not look good, and
                // a hand-tuned generator that always works beats a service call
                // that sometimes returns something worse.
                if (!currentPlayer.ScreenReaderMode && !GameConfig.DisableCharacterMonsterArt)
                {
                    var portrait = PortraitGenerator.GeneratePortrait(npc);
                    ANSIArt.DisplayArt(terminal, portrait);
                    terminal.WriteLine("");
                }

                // Show NPC info
                terminal.SetColor("gray");
                string sexDisplay = npc.Sex == CharacterSex.Female ? Loc.Get("base.female") : Loc.Get("base.male");
                terminal.WriteLine($"  {Loc.Get("base.guard_level")} {npc.Level} {GameConfig.GetLocalizedRaceName(npc.Race)} {sexDisplay} {npc.ClassName}");
                terminal.WriteLine($"  {GetAlignmentDisplay(npc)}");
                terminal.WriteLine("");

                // Get NPC's greeting (only on first interaction)
                if (isFirstGreeting)
                {
                    // v0.62.x Renown ladder (mirror of Dread flee-on-sight): a celebrated Good/Holy hero
                    // at Paragon+ standing is recognized by ordinary townsfolk. Pure flavor, no mechanical
                    // weight; Legend tier earns a bow, lower tiers a cheer. Skipped for story NPCs (they
                    // have their own scripted greetings) and shown only ~half the time so it doesn't grate.
                    if (isLightBand && !npc.IsStoryNPC
                        && alignSys.GetRenownTier(currentPlayer) >= AlignmentSystem.RenownTier.Paragon
                        && Random.Shared.Next(2) == 0)
                    {
                        bool isLegend = alignSys.GetRenownTier(currentPlayer) >= AlignmentSystem.RenownTier.Legend;
                        terminal.SetColor("bright_yellow");
                        terminal.WriteLine($"  {Loc.Get(isLegend ? "renown.npc_bows" : "renown.npc_cheers", npc.Name2)}");
                        terminal.WriteLine("");
                        terminal.SetColor("white");
                    }

                    // Update talk-to-NPC quest objectives
                    QuestSystem.OnNPCTalkedTo(currentPlayer, npc.Name);
                    QuestSystem.OnNPCTalkedTo(currentPlayer, npc.Name2);
                    NPCPetitionSystem.DeliverDyingMessages(currentPlayer, npc, terminal);   // 1.3.10: a dying wish message

                    string greeting = npc.GetGreeting(currentPlayer);
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"  {Loc.Get("base.npc_says", npc.Name2)}");
                    terminal.SetColor("white");
                    foreach (var row in NPCDialogueGenerator.QuotedRows(greeting))
                        terminal.WriteLine(row);
                    terminal.WriteLine("");
                    isFirstGreeting = false;
                }

                // Show interaction options
                terminal.SetColor("cyan");
                terminal.WriteLine($"  {Loc.Get("base.what_do_you_do")}");
                terminal.WriteLine("");

                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor("bright_yellow");
                terminal.Write("1");
                terminal.SetColor("darkgray");
                terminal.Write("]");
                terminal.SetColor("white");
                terminal.WriteLine($" {Loc.Get("base.chat_with_them")}");

                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor("bright_yellow");
                terminal.Write("2");
                terminal.SetColor("darkgray");
                terminal.Write("]");
                terminal.SetColor("white");
                terminal.WriteLine($" {Loc.Get("base.ask_rumors")}");

                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor("bright_yellow");
                terminal.Write("3");
                terminal.SetColor("darkgray");
                terminal.Write("]");
                terminal.SetColor("white");
                terminal.WriteLine($" {Loc.Get("base.ask_dungeons")}");

                // Only show challenge option if they're a fighter type
                if (npc.Level > 0 && npc.IsAlive)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("4");
                    terminal.SetColor("darkgray");
                    terminal.Write("]");
                    terminal.SetColor("white");
                    terminal.WriteLine($" {Loc.Get("base.challenge_duel")}");
                }

                // Full conversation option (visual novel style)
                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor("bright_yellow");
                terminal.Write("5");
                terminal.SetColor("darkgray");
                terminal.Write("]");
                terminal.SetColor("bright_magenta");
                terminal.WriteLine($" {Loc.Get("base.deep_conversation")}");

                // Attack option (murder/assassination)
                if (npc.Level > 0 && npc.IsAlive && !npc.IsStoryNPC && !npc.King)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("6");
                    terminal.SetColor("darkgray");
                    terminal.Write("]");
                    terminal.SetColor("dark_red");
                    terminal.WriteLine($" {Loc.Get("base.attack_npc")}");
                }

                // v0.62.x Phase 3 (Dread reward loop): Demand Tribute. A feared Dark/Evil player
                // at Cutthroat+ Dread can shake down ordinary non-story townsfolk for gold. Daily
                // cap (anti-exploit) + paired alignment cost (it's an evil deed).
                bool canDemandTribute =
                    isDarkBand
                    && alignSys.GetDreadTier(currentPlayer) >= AlignmentSystem.DreadTier.Cutthroat
                    && npc.Level > 0 && npc.IsAlive && !npc.IsStoryNPC && !npc.King;
                if (canDemandTribute)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("7");
                    terminal.SetColor("darkgray");
                    terminal.Write("]");
                    terminal.SetColor("dark_red");
                    terminal.WriteLine($" {Loc.Get("dread.tribute_menu_option")}");
                }

                terminal.WriteLine("");
                terminal.SetColor("white");
                terminal.Write("  [");
                terminal.SetColor("bright_yellow");
                terminal.Write("0");
                terminal.SetColor("white");
                terminal.WriteLine($"] {Loc.Get("base.walk_away")}");
                terminal.WriteLine("");
                // v0.62.1: the "[9] (DEBUG) View personality traits" entry that
                // used to render here -- a dev tool that exposed raw trait floats,
                // jealousy thresholds, polyamory assessment, etc. -- is removed.
                // Players who want to read an NPC's nature can scry them through
                // the Level Master's Crystal Ball, which surfaces the same kinds
                // of information in player-facing, in-fiction language.

                string action = await GetChoice();

                switch (action)
                {
                    case "1":
                        await ChatWithNPC(npc);
                        break;
                    case "2":
                        await AskForRumors(npc);
                        break;
                    case "3":
                        await AskAboutDungeons(npc);
                        break;
                    case "4":
                        if (npc.Level > 0 && npc.IsAlive)
                        {
                            await ChallengeNPC(npc);
                            stayInConversation = false; // Exit after combat
                        }
                        break;
                    case "5":
                        // Full visual novel style conversation
                        await UsurperRemake.Systems.VisualNovelDialogueSystem.Instance.StartConversation(currentPlayer, npc, terminal);
                        // v0.60.0 alpha audit: track conversations + interactions.
                        // Counters were always 0 because nothing ever incremented them.
                        currentPlayer.Statistics?.RecordConversation();
                        currentPlayer.Statistics?.RecordNPCInteraction();
                        // The full conversation IS the complete "talk to this NPC" session, and it
                        // has its own [0] Leave. Returning to this per-NPC sub-menu afterward forced
                        // the player to press 0 a second (or, after a press-enter prompt, third) time
                        // to actually leave -- confusing in general and worse for screen-reader users,
                        // who can't tell the nested "0" levels apart. Ending the conversation now drops
                        // straight back out, so leaving is a single predictable 0.
                        stayInConversation = false;
                        break;
                    case "6":
                        if (npc.Level > 0 && npc.IsAlive && !npc.IsStoryNPC && !npc.King)
                        {
                            await AttackNPC(npc);
                            stayInConversation = false;
                        }
                        break;
                    case "7":
                        if (canDemandTribute)
                        {
                            await DemandTribute(npc);
                            stayInConversation = false;
                        }
                        break;
                    // v0.62.1: case "9" (DEBUG personality traits) removed --
                    // see the comment above the menu render. Not aliased as a
                    // hidden hotkey because the debug screen exposed raw float
                    // values that have no place in player-facing UI.
                    case "0":
                    default:
                        // Show NPC's farewell using dynamic dialogue system
                        string farewell = npc.GetFarewell((currentPlayer as Player)!);
                        terminal.SetColor("yellow");
                        terminal.WriteLine($"  {Loc.Get("base.npc_says", npc.Name2)}");
                        terminal.SetColor("white");
                        foreach (var row in NPCDialogueGenerator.QuotedRows(farewell))
                            terminal.WriteLine(row);
                        terminal.WriteLine("");
                        terminal.SetColor("gray");
                        terminal.WriteLine($"  {Loc.Get("base.nod_walk_away")}");
                        await Pacing.Wait(1500);
                        stayInConversation = false;
                        break;
                }
            }
        }
        finally { npc.IsInConversation = false; }
    }

    /// <summary>
    /// v0.63.0 slice 2 C1: one-time recognition cinematic when the player first
    /// meets one of their grown-up children as an adult. Fires before the normal
    /// conversation loop, plays a short flavor scene keyed to the child's Soul
    /// at graduation (saved into SoulAtGraduation at FamilySystem.ConvertChildToNPC),
    /// then seeds the relationship at a high-baseline friendly band so the next
    /// time they meet the dialogue tier is parent-grade rather than stranger.
    /// Tracked via Character.RecognizedChildren so it never repeats.
    /// </summary>
    private async Task PlayAdultChildRecognitionMoment(NPC adultChild)
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("family.recognition_header"), "bright_magenta");
        terminal.WriteLine("");

        // Tone by Soul-at-graduation (the snapshot taken at coming-of-age,
        // immune to later alignment drift the adult NPC might undergo).
        // > 100 = virtuous: warm reunion. < -100 = evil: wary/cold. else: neutral.
        int soul = adultChild.SoulAtGraduation;
        string toneSlot;
        string toneColor;
        if (soul > 100) { toneSlot = "virtuous"; toneColor = "bright_cyan"; }
        else if (soul < -100) { toneSlot = "evil"; toneColor = "dark_red"; }
        else { toneSlot = "neutral"; toneColor = "white"; }

        // Sex word for the narration ("daughter"/"son"/"child").
        string sexWord = adultChild.Sex switch
        {
            CharacterSex.Female => Loc.Get("family.recognition_sex_daughter"),
            CharacterSex.Male => Loc.Get("family.recognition_sex_son"),
            _ => Loc.Get("family.recognition_sex_child"),
        };

        // Narrative paragraph.
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get($"family.recognition_narrative_{toneSlot}", adultChild.Name2, sexWord)}");
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        // The adult child's spoken line.
        terminal.SetColor(toneColor);
        terminal.WriteLine($"  {Loc.Get($"family.recognition_line_{toneSlot}", currentPlayer.Name)}");
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        // Seed the relationship at a high-baseline parental band. The integer
        // scale runs lower-is-better (Love ~20, Friendship ~40, Neutral ~70).
        // Snap to a "Beloved Family" band slightly better than Friendship via
        // multiple UpdateRelationship steps, overrideMaxFeeling so the daily
        // cap doesn't block the parental seed. Idempotent because this whole
        // method only runs once per child (gated on RecognizedChildren).
        try
        {
            // Snap to ~25 (between Love and Passion) regardless of starting band.
            RelationshipSystem.UpdateRelationship(currentPlayer, adultChild, +1, 30, false, true);
            RelationshipSystem.UpdateRelationship(adultChild, currentPlayer, +1, 30, false, true);
        }
        catch (Exception ex)
        {
            UsurperRemake.Systems.DebugLogger.Instance?.LogWarning(
                "FAMILY", $"PlayAdultChildRecognitionMoment relationship seed failed: {ex.Message}");
        }

        terminal.SetColor("dark_gray");
        terminal.WriteLine($"  {Loc.Get("family.recognition_close")}");
        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>1.3.24: a scene a location shows on the way in, before its menu; none by default.</summary>
    protected virtual Task ShowEntryScene() => Task.CompletedTask;

    /// <summary>1.3.24: the name in a talk screen's title row, with King or Queen after it for the one on the throne.</summary>
    protected static string WithRulerTitle(NPC npc, string name)
    {
        var king = CastleLocation.GetCurrentKing();
        bool rules = king != null && king.IsActive && king.AI != CharacterAI.Human && (king.Name == npc.Name || king.Name == npc.Name2);
        return rules ? $"{name} ({king!.TitleLabel()})" : name;
    }

    /// <summary>1.3.24: how often a chat brings up something the player did to that person, when they remember any.</summary>
    internal const double MemoryLineChance = 0.35;

    /// <summary>
    /// Have a casual chat with an NPC
    /// Uses the Dynamic NPC Dialogue System for personality-driven conversation
    /// </summary>
    private async Task ChatWithNPC(NPC npc)
    {
        npc.IsInConversation = true; // Protect from world sim while chatting
        try
        {
            terminal.WriteLine("");

            // Use the dynamic dialogue system for small talk
            var player = (currentPlayer as Player)!;
            string smallTalk = npc.GetSmallTalk(player);

            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("base.npc_says", npc.Name2)}");
            terminal.SetColor("white");
            foreach (var row in NPCDialogueGenerator.QuotedRows(smallTalk))
                terminal.WriteLine(row);
            await Pacing.Wait(800);

            // 1.3.24: sometimes what they remember of the player; else, as before, sometimes a second line for variety
            string? remembered = NPCDialogueGenerator.Rng.NextDouble() < MemoryLineChance
                ? NPCDialogueGenerator.GenerateMemoryLine(npc, player) : null;
            if (remembered != null)
            {
                await Pacing.Wait(600);
                foreach (var row in NPCDialogueGenerator.QuotedRows(remembered))
                    terminal.WriteLine(row);
                await Pacing.Wait(600);
            }
            else if (Random.Shared.NextDouble() < 0.5)
            {
                await Pacing.Wait(600);
                string moreTalk = npc.GetSmallTalk(player);
                if (moreTalk != smallTalk) // Avoid repetition
                {
                    foreach (var row in NPCDialogueGenerator.QuotedRows(moreTalk))
                        terminal.WriteLine(row);
                    await Pacing.Wait(600);
                }
            }

            // Small relationship boost for friendly chat
            RelationshipSystem.UpdateRelationship(currentPlayer, npc, 1, 1, false, false);

            // v1.1.15: talking with a friend eases the mind, once a day
            int mentalBeforeTalk = currentPlayer.Mental;
            MentalUi.ReportGain(terminal, currentPlayer, mentalBeforeTalk, MentalSystem.ApplyFriendTalk(currentPlayer, npc));

            terminal.WriteLine("");
            await terminal.PressAnyKey();
        }
        finally { npc.IsInConversation = false; }
    }

    /// <summary>
    /// Generate contextual chat lines based on NPC personality
    /// </summary>
    private string[] GenerateNPCChat(NPC npc)
    {
        var random = Random.Shared;
        var chatOptions = new List<string[]>();

        // Class-specific chat
        switch (npc.Class)
        {
            case CharacterClass.Warrior:
                chatOptions.Add(new[] { Loc.Get("base.chat_warrior_1a"), Loc.Get("base.chat_warrior_1b") });
                chatOptions.Add(new[] { Loc.Get("base.chat_warrior_2a"), Loc.Get("base.chat_warrior_2b") });
                break;
            case CharacterClass.Magician:
                chatOptions.Add(new[] { Loc.Get("base.chat_magician_1a"), Loc.Get("base.chat_magician_1b") });
                chatOptions.Add(new[] { Loc.Get("base.chat_magician_2a"), Loc.Get("base.chat_magician_2b") });
                break;
            case CharacterClass.Cleric:
                chatOptions.Add(new[] { Loc.Get("base.chat_cleric_1a"), Loc.Get("base.chat_cleric_1b") });
                chatOptions.Add(new[] { Loc.Get("base.chat_cleric_2a"), Loc.Get("base.chat_cleric_2b") });
                break;
            case CharacterClass.Assassin:
                chatOptions.Add(new[] { Loc.Get("base.chat_assassin_1a"), Loc.Get("base.chat_assassin_1b") });
                chatOptions.Add(new[] { Loc.Get("base.chat_assassin_2a"), Loc.Get("base.chat_assassin_2b") });
                break;
            default:
                chatOptions.Add(new[] { Loc.Get("base.chat_default_1a"), Loc.Get("base.chat_default_1b") });
                chatOptions.Add(new[] { Loc.Get("base.chat_default_2a"), Loc.Get("base.chat_default_2b") });
                break;
        }

        // Alignment-specific additions
        if (npc.Darkness > npc.Chivalry + 500)
        {
            chatOptions.Add(new[] { Loc.Get("base.chat_evil_1"), Loc.Get("base.chat_evil_2"), Loc.Get("base.chat_evil_3") });
        }
        else if (npc.Chivalry > npc.Darkness + 500)
        {
            chatOptions.Add(new[] { Loc.Get("base.chat_good_1"), Loc.Get("base.chat_good_2") });
        }

        return chatOptions[random.Next(chatOptions.Count)];
    }

    /// <summary>
    /// Ask NPC for rumors
    /// </summary>
    private async Task AskForRumors(NPC npc)
    {
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine($"  {Loc.Get("base.ask_rumors_to", npc.Name2)}");
        terminal.WriteLine("");

        var random = Random.Shared;
        var rumors = GetRumors();
        var selectedRumor = rumors[random.Next(rumors.Length)];

        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("base.npc_whispers", npc.Name2)}");
        terminal.SetColor("white");
        terminal.WriteLine($"  \"{selectedRumor}\"");

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Get list of rumors NPCs can share
    /// </summary>
    private string[] GetRumors()
    {
        return new[]
        {
            Loc.Get("base.rumor_seals"),
            Loc.Get("base.rumor_old_gods"),
            Loc.Get("base.rumor_stranger"),
            Loc.Get("base.rumor_king"),
            Loc.Get("base.rumor_creature"),
            Loc.Get("base.rumor_lower_levels"),
            Loc.Get("base.rumor_dark_alley"),
            Loc.Get("base.rumor_temple"),
            Loc.Get("base.rumor_castle"),
            Loc.Get("base.rumor_wave"),
            Loc.Get("base.rumor_manwe"),
            Loc.Get("base.rumor_healers"),
            Loc.Get("base.rumor_team"),
            Loc.Get("base.rumor_veloura"),
            Loc.Get("base.rumor_npc_items")
        };
    }

    /// <summary>
    /// Ask NPC about dungeons
    /// </summary>
    private async Task AskAboutDungeons(NPC npc)
    {
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine($"  {Loc.Get("base.ask_dungeons_to", npc.Name2)}");
        terminal.WriteLine("");

        // Give advice based on NPC's level/experience
        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("base.npc_says", npc.Name2)}");
        terminal.SetColor("white");

        if (npc.Level > currentPlayer.Level + 10)
        {
            UIHelper.WriteRow(terminal, Loc.Get("base.dungeon_not_ready"));
            UIHelper.WriteRow(terminal, Loc.Get("base.dungeon_get_stronger", currentPlayer.Level));
        }
        else if (npc.Level > currentPlayer.Level)
        {
            UIHelper.WriteRow(terminal, Loc.Get("base.dungeon_upper_ok"));
            UIHelper.WriteRow(terminal, Loc.Get("base.dungeon_watch_floor", Math.Min(npc.Level, 10)));
        }
        else
        {
            UIHelper.WriteRow(terminal, Loc.Get("base.dungeon_you_experienced"));
            UIHelper.WriteRow(terminal, Loc.Get("base.dungeon_good_luck"));
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    // v0.62.1: ShowNPCDebugTraits and the PrintTraitLine helper that supported it
    // are removed. They were a dev tool that shipped to players. The player-facing
    // counterpart lives in LevelMasterLocation.DisplayScryingResult (Crystal Ball),
    // where the same kinds of information are surfaced in in-fiction language with
    // abstracted, banded values instead of raw 0.00-1.00 trait floats. The loc keys
    // that used to back the debug screen (base.debug_*, base.poly_*, base.no_personality)
    // are now orphaned in en.json but kept in case a future internal-only dev view
    // wants to reuse them.
    /// <summary>
    /// Challenge NPC to a duel
    /// </summary>
    private async Task ChallengeNPC(NPC npc)
    {
        terminal.WriteLine("");

        // 1.2.8: town duels share the Inn's daily cap (one count of duels won, InnDuelsToday)
        if (currentPlayer.InnDuelsToday >= GameConfig.MaxNpcDuelsPerDay)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.duel_daily_limit"));
            await Pacing.Wait(2000);
            return;
        }

        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("base.duel_challenge", npc.Name2));
        terminal.WriteLine("");

        // Check if NPC accepts
        bool accepts = ShouldNPCAcceptDuel(npc);

        if (!accepts)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.npc_says_label", npc.Name2));
            terminal.SetColor("white");

            if (npc.Level > currentPlayer.Level + 5)
            {
                terminal.WriteLine(Loc.Get("base.duel_decline_strong"));
            }
            else if (npc.Level < currentPlayer.Level - 5)
            {
                terminal.WriteLine(Loc.Get("base.duel_decline_weak"));
            }
            else
            {
                terminal.WriteLine(Loc.Get("base.duel_decline_busy"));
            }

            await Pacing.Wait(2000);
            return;
        }

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("base.duel_accepted", npc.Name2));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("base.duel_honorably"));
        terminal.WriteLine("");

        await Pacing.Wait(1500);

        // Initiate combat through StreetEncounterSystem.
        // v0.61.2: pass isHonorDuel: true so the murder-cap counter / over-cap
        // reward clawback / +10 Darkness penalty all skip this path. A duel is
        // a consensual challenge, not an assault.
        var result = await FightHonorDuel(npc);

        if (result.Victory)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine("\n  " + Loc.Get("base.duel_victory", npc.Name2));
            currentPlayer.PKills++;
            currentPlayer.InnDuelsToday++;   // 1.2.8: a win counts toward the shared daily duel cap, as at the Inn

            // Small reputation boost for honorable duel — v0.57.12: paired movement
            AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 5, isGood: true, "base.duel_honor");
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine("\n  " + Loc.Get("base.duel_defeat", npc.Name2));
            currentPlayer.PDefeats++;
            result.ReturnToTempleIfNeeded();
        }

        await Pacing.Wait(2000);
    }

    /// <summary>
    /// v0.62.x "Light and Dark" Phase 3 (Dread reward loop). A feared Dark/Evil player at
    /// Cutthroat+ Dread can shake down an ordinary non-story NPC for gold without combat.
    /// Success scales to NPC level (NOT player wealth, so it can't snowball into a printing
    /// press). Failure burns the charge with a refusal -- the resource constraint (3/day)
    /// + the paired alignment cost are the friction, not combat. The 3/day cap mirrors
    /// MurdersToday's anti-spam shape.
    /// </summary>
    private async Task DemandTribute(NPC npc)
    {
        terminal.WriteLine("");

        if (currentPlayer.TributeDemandsToday >= GameConfig.MaxTributeDemandsPerDay)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine($"  {Loc.Get("dread.tribute_cap_reached", GameConfig.MaxTributeDemandsPerDay)}");
            await Pacing.Wait(1800);
            return;
        }

        // Approach line first (the player threatens).
        terminal.SetColor("dark_red");
        terminal.WriteLine($"  {Loc.Get("dread.tribute_demand", npc.Name2)}");
        await Pacing.Wait(800);

        // Success chance scales with Dread tier. At Cutthroat (T1): 45%; Marauder (T2): 60%;
        // Terror (T3): 75%; Nightmare (T4): 90%. The deeper your standing, the harder it is
        // for the townsfolk to refuse.
        int dreadTier = (int)AlignmentSystem.Instance.GetDreadTier(currentPlayer);
        int successChance = GameConfig.TributeBaseSuccessPercent + dreadTier * GameConfig.TributeSuccessPerTier;
        bool success = Random.Shared.Next(100) < successChance;

        // Charge spent regardless of outcome so the daily cap is meaningful even with high success.
        currentPlayer.TributeDemandsToday++;

        if (success)
        {
            // Gold scales to NPC LEVEL (capped to what they actually have if tracked), not player
            // wealth -- can't loop tribute into infinite gold no matter how rich the player gets.
            long gold = npc.Level * GameConfig.TributeGoldPerNpcLevel + Random.Shared.Next(20, 100);
            if (npc.Gold > 0 && gold > npc.Gold) gold = npc.Gold;

            currentPlayer.Gold += gold;
            if (npc.Gold > 0) npc.Gold = Math.Max(0, npc.Gold - gold);

            // Paired alignment movement: an evil deed. ChangeAlignment handles the -chivalry / +darkness
            // cross-application and the DR curve (so committed Evil players still gain darkness but slower).
            AlignmentSystem.Instance.ChangeAlignment(currentPlayer, GameConfig.TributeDarknessGain, isGood: false, "demanded tribute");

            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  {Loc.Get("dread.tribute_success", npc.Name2, gold)}");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("dread.tribute_remaining", currentPlayer.TributeDemandsToday, GameConfig.MaxTributeDemandsPerDay)}");
        }
        else
        {
            // Refusal: charge spent, no gold, no alignment shift. The NPC walks away angry but does
            // not initiate combat -- triggering NPC-aggressor combat from this surface would require
            // a separate refactor (AttackNPC is player-initiated with a murder-confirm flow).
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("dread.tribute_failure", npc.Name2)}");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("dread.tribute_remaining", currentPlayer.TributeDemandsToday, GameConfig.MaxTributeDemandsPerDay)}");
        }

        await Pacing.Wait(2000);
    }

    /// <summary>
    /// Attack an NPC — murder/assassination attempt. No acceptance check.
    /// On victory: NPC is permanently killed (until respawn), player steals gold.
    /// </summary>
    private async Task AttackNPC(NPC npc)
    {
        terminal.WriteLine("");

        // Check if player's teammates include this NPC (same team name)
        if (!string.IsNullOrEmpty(currentPlayer.Team) &&
            !string.IsNullOrEmpty(npc.Team) &&
            currentPlayer.Team.Equals(npc.Team, StringComparison.OrdinalIgnoreCase))
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.attack_teammate"));
            await Pacing.Wait(1500);
            return;
        }

        // Check if this NPC is a bounty target — bounty kills skip murder consequences
        string npcName = npc.Name2 ?? npc.Name ?? "";
        var bountyInitiator = QuestSystem.GetActiveBountyInitiator(currentPlayer.Name2, npcName);
        bool isBountyTarget = bountyInitiator != null;

        // === MURDER DAILY CAP (non-bounty kills only, v0.57.6) ===
        // Block the interaction up front so the player doesn't waste time
        // reading the full murder-consequences prompt, then get denied. Cap
        // only applies to non-bounty kills — sanctioned bounty contracts
        // aren't "murder" for the purposes of this limit.
        if (!isBountyTarget && currentPlayer.MurdersToday >= GameConfig.MaxMurdersPerDay)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("");
            terminal.WriteLine($"  {Loc.Get("base.murder_daily_cap_reached", GameConfig.MaxMurdersPerDay)}");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("base.murder_daily_cap_hint")}");
            terminal.WriteLine("");
            await Pacing.Wait(2000);
            return;
        }

        // === MURDER WARNING (non-bounty kills only) ===
        if (!isBountyTarget)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("");
            terminal.WriteLine("  ══════════════════════════════════════════");
            terminal.WriteLine($"              {Loc.Get("base.murder_capital_offense")}");
            terminal.WriteLine("  ══════════════════════════════════════════");
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine($"  {Loc.Get("base.murder_serious_crime")}");
            terminal.WriteLine($"  {Loc.Get("base.murder_crown_respond")}");
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  {Loc.Get("base.murder_arrested")}");
            terminal.WriteLine($"  {Loc.Get("base.murder_executed_chance")}");
            terminal.WriteLine($"  {Loc.Get("base.murder_prison_2_days")}");
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine($"  {Loc.Get("base.murder_cannot_undo")}");
            terminal.WriteLine("  ══════════════════════════════════════════");
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.Write($"  {Loc.Get("base.murder_confirm_yn")} ");
            if (!await terminal.AskYesNoAsync(""))
            {
                terminal.SetColor("green");
                terminal.WriteLine($"  {Loc.Get("base.murder_walk_away")}");
                await Pacing.Wait(1500);
                return;
            }

            // Second confirmation for severity
            terminal.SetColor("bright_red");
            terminal.Write($"  {Loc.Get("base.murder_type_confirm")} ");
            var finalConfirm = await terminal.GetInput("");
            if (finalConfirm.Trim().ToUpper() != "MURDER")
            {
                terminal.SetColor("green");
                terminal.WriteLine($"  {Loc.Get("base.murder_step_back")}");
                await Pacing.Wait(1500);
                return;
            }
        }

        // Warn if NPC is much higher level
        if (npc.Level > currentPlayer.Level + 10)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("base.attack_dangerous", npc.Name2, npc.Level));
            terminal.Write(Loc.Get("base.attack_confirm"));
            if (!await terminal.AskYesNoAsync(""))
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.attack_reconsider"));
                await Pacing.Wait(1000);
                return;
            }
        }

        terminal.SetColor("dark_red");
        terminal.WriteLine(Loc.Get("base.attack_lunge", npc.Name2));
        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("base.attack_treacherous"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        // Initiate murder combat through StreetEncounterSystem
        var result = await StreetEncounterSystem.Instance.MurderNPC(currentPlayer, npc, terminal, LocationId);

        if (result.Victory)
        {
            terminal.SetColor("dark_red");
            terminal.WriteLine("\n  " + Loc.Get("base.attack_killed", npc.Name2));
            // v1.1.15: a town NPC's death seen up close, the Mental witness loss (once a day)
            int mentalBeforeWitness = currentPlayer.Mental;
            MentalSystem.ApplyWitnessLoss(currentPlayer);
            MentalUi.AnnounceMentalChange(terminal, currentPlayer, mentalBeforeWitness);
            GodDeedSystem.Record(currentPlayer, GodAct.DeathWitnessed, terminal);   // 1.2.0 Temple gods: Death deed

            if (result.GoldGained > 0)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("base.attack_looted", result.GoldGained));
            }

            currentPlayer.PKills++;
            // v0.57.0 paired alignment movement — murder gains darkness AND burns chivalry
            UsurperRemake.Systems.AlignmentSystem.Instance.ChangeAlignment(currentPlayer, GameConfig.MurderDarknessGain, isGood: false, reason: "murder");

            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.attack_darkness", GameConfig.MurderDarknessGain));

            // === MURDER CONSEQUENCES (non-bounty kills only) ===
            // Darkness is already applied above (line 4803) — the PR #82 merge
            // added a second ChangeAlignment call here which double-counted the
            // gain (e.g. MurderDarknessGain=250 → +500 per murder). Removed.
            if (!result.WasBountyKill)
            {
                // v0.57.6: increment daily cap counter. Placed BEFORE
                // ApplyMurderConsequences because that method can throw
                // "CHARACTER_EXECUTED" to drop the session, which would
                // skip any post-call work. Counter should reflect the
                // murder regardless of what the crown does next.
                currentPlayer.MurdersToday++;
                await ApplyMurderConsequences(currentPlayer, npc);
            }
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine("\n  " + Loc.Get("base.attack_overpowered", npc.Name2));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.attack_remember"));
            currentPlayer.PDefeats++;
            result.ReturnToTempleIfNeeded();
            // v0.60.0 beta: failed murder attempts trigger no extra consequences.
            // Player report: the old code printed "Guards rush to the scene! You
            // are arrested for attempted murder!" and set DaysInPrison=1, but
            // the death-and-resurrection flow that runs immediately after
            // discards the prison sentence (player wakes at Inn). The phantom
            // arrest message confused players. Now: dying IS the consequence.
            // No alignment hit (they paid in HP), no prison, no arrest text.
        }

        // v0.63.2: was `await Task.Delay(2000)` which flashed the post-kill
        // info (looted gold, alignment change, bounty reward, blood price,
        // faction standing drop) off-screen before players could read it.
        // Player report from a Lv 9 Sage bounty kill: "isn't enough time
        // to read it all." Switched to PressAnyKey so the player paces it.
        await terminal.PressAnyKey();
    }
    /// <summary>
    /// Apply severe consequences for non-bounty NPC murder:
    /// 50% chance of execution or prison (2 days).
    /// Called from BaseLocation.AttackNPC and MagicShopLocation.CastDeathSpell.
    /// </summary>
    internal async Task ApplyMurderConsequences(Character player, NPC victim)
    {
        // 1.2.0 Temple gods: Love and Law taboo, once for every murder that reaches the crown
        // (street murder and the Magic Shop death spell). First, before capture, execution or the
        // prison exit can end the session.
        GodDeedSystem.Record(player, GodAct.Murder, terminal);

        await Pacing.Wait(1500);

        terminal.SetColor("bright_red");
        terminal.WriteLine("");
        terminal.WriteLine("  ══════════════════════════════════════════");
        terminal.WriteLine($"         {Loc.Get("base.crowns_justice")}");
        terminal.WriteLine("  ══════════════════════════════════════════");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine($"  {Loc.Get("base.guards_surround")}");
        terminal.SetColor("red");
        terminal.WriteLine($"  \"{Loc.Get("base.arrest_for_murder", victim.Name2 ?? victim.Name)}\"");
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("street_encounter.guard.halt"));
        terminal.SetColor("magenta");
        terminal.WriteLine(Loc.Get("street_encounter.guard.looking_for_you", player.Darkness));
        terminal.WriteLine("");

        terminal.Write("  [", "white");
        terminal.Write("S", "bright_yellow");
        terminal.Write($"]{Loc.Get("street_encounter.guard.opt_surrender")}  [", "white");
        terminal.Write("F", "bright_yellow");
        terminal.Write($"]{Loc.Get("street_encounter.hostile.opt_fight")}", "white");

        // v0.57.8: re-prompt on invalid keystroke. Original code treated any
        // non-S input as "F" which silently threw the player into the guards
        // fight on a misclick.
        string choice;
        while (true)
        {
            choice = (await terminal.GetKeyInput()).ToUpperInvariant();
            if (choice == "S" || choice == "F") break;
        }

        bool captured;
        bool skipExecutionRoll = false;

        if (choice == "S")
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("street_encounter.guard.arrested"));
            terminal.WriteLine("");

            captured = true;

            // v1.2.0: a Surrender at Mental 0 is the same non-choice as a refused fight at
            // Mental 0 (CollapseDue), so it skips the execution roll for the same reason.
            // A Surrender above Mental 0 still rolls.
            if (MentalSystem.CollapseDue(currentPlayer))
            {
                skipExecutionRoll = true;
            }
        }
        else
        {
            var guards = new Monster[5];
            int level = currentPlayer.Level + 5;
            for (int i = 0; i < 5; i++)
            {
                long guardHP = (long)(100 * level + Math.Pow(level, 1.4) * 25);
                var guard = new Monster
                {
                    Name = MonsterNames.FromKey("base.royal_guard"),   // v1.2.5: stored English, shown by MonsterNames; no quest targets it
                    Level = level,
                    HP = guardHP,
                    MaxHP = guardHP,
                    Strength = 18 + level * 3,
                    Defence = 15 + level * 2,
                    WeapPow = 15 + level,
                    ArmPow = 10 + level * 2 / 3,
                    WeaponName = "Halberd",
                    ArmorName = "Half-Plate"
                };
                guards[i] = guard;
            }

            // v0.60.0 beta: arrest combat is non-lethal. Set IsArrestCombat
            // so CombatEngine.HandlePlayerDeath short-circuits (no
            // resurrection consumed, no death cinematic). Guards "subdue"
            // the player who is then hauled to prison.
            player.IsArrestCombat = true;
            CombatResult result;
            try
            {
                var combatEngine = new CombatEngine(terminal);
                result = await combatEngine.PlayerVsMonsters(player, guards.ToList());
            }
            finally
            {
                player.IsArrestCombat = false;
            }

            // v0.57.6: PR #82 checked result.Victory, but that flag is only set
            // by the berserker-mode combat path. Normal PlayerVsMonsters victory
            // only populates result.Outcome, so result.Victory stayed false even
            // after the player killed all 5 guards — they'd fall through to
            // "arrested" and still go to prison. Fixed by checking Outcome.
            bool playerWon = result.Outcome == CombatOutcome.Victory;
            if (result.MentalCollapseNotFought)
            {
                // v1.2.0: the witness loss after the murder (or the murder fight itself) left Mental at 0,
                // so the guards' fight is not entered. The player is taken as on a surrender, with one line
                // in place of the overpowered text; the collapse is left to the location loop. A refused
                // arrest is not a choice to face the Crown's justice, so the execution roll is skipped
                // (see the same CollapseDue check on the Surrender branch above); capture and the prison
                // sentence still follow.
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("mental.collapse_before_fight"));
                captured = true;
                skipExecutionRoll = true;
            }
            else if (playerWon)
            {
                AlignmentSystem.Instance.ChangeAlignment(player, 100, isGood: false, reason: "murder");
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("street_encounter.guard.darkness_guards"));

                captured = false;
            }
            else
            {
                // Lost the fight (subdued) — arrested. With IsArrestCombat
                // the player can't die here; HP is forced to 1 by the
                // short-circuit so they're always IsAlive at this point.
                terminal.SetColor("yellow");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("street_encounter.guard.overpowered"));

                captured = true;
            }
        }

        // 50% execution, 50% prison. A refused arrest fight (Mental collapse) or a Surrender at
        // Mental 0 (CollapseDue) skips the roll; a voluntary Surrender above Mental 0 and a real
        // defeat still roll.
        bool isExecuted = !skipExecutionRoll && Random.Shared.Next(100) < 50;

        if (isExecuted && captured)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("  ══════════════════════════════════════════");
            terminal.WriteLine($"              {Loc.Get("base.death_sentence")}");
            terminal.WriteLine("  ══════════════════════════════════════════");
            terminal.WriteLine("");
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("base.magistrate_verdict")}");
            terminal.WriteLine("");
            terminal.SetColor("bright_red");
            terminal.WriteLine($"  \"{Loc.Get("base.sentenced_to_death_1")}");
            terminal.WriteLine($"   {Loc.Get("base.sentenced_to_death_2")}\"");
            terminal.WriteLine("");
            terminal.SetColor("dark_red");
            terminal.WriteLine($"  {Loc.Get("base.executioner_axe")}");
            terminal.WriteLine("");
            await Pacing.Wait(3000);

            // Broadcast the execution
            if (DoorMode.IsOnlineMode)
            {
                NewsSystem.Instance?.Newsy(
                    "\u2696 " + Loc.Get("base.news_executed", player.Name2, victim.Name2 ?? victim.Name));
            }

            // Kill the character
            if (player is Player p)
            {
                if (DoorMode.IsOnlineMode)
                {
                    // Kill Player
                    try
                    {
                        p.Die();
                        DebugLogger.Instance?.Log(DebugLogger.LogLevel.Info, "MURDER", $"Executed player {p.Name2}");
                    }
                    catch (Exception ex)
                    {
                        DebugLogger.Instance?.Log(DebugLogger.LogLevel.Error, "MURDER", $"Failed to Kill executed player: {ex.Message}");
                    }
                }
                else
                {
                    // Kill Player
                    p.Die();
                }

                // v0.57.8: now that PR #82 changed execution from "delete save"
                // to "p.Die()", the character survives and should go through
                // the normal death / resurrection flow. No more force-quit in
                // single-player (kicking the user out of the process is wrong
                // UX when the character isn't actually gone). Online mode
                // still throws to drop the session — the server routes that
                // through the standard death handler.
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("base.press_key_exit")}");
                await terminal.PressAnyKey();

                if (DoorMode.IsOnlineMode)
                    throw new Exception("CHARACTER_EXECUTED");
                // Single-player: fall through — HP=0 from Die() will trigger
                // the normal resurrection flow at the Temple / death screen.
            }
        }
        else if (captured)
        {
            // Prison
            terminal.SetColor("bright_yellow");
            terminal.WriteLine("  ══════════════════════════════════════════");
            terminal.WriteLine($"              {Loc.Get("base.life_spared")}");
            terminal.WriteLine("  ══════════════════════════════════════════");
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("base.magistrate_mercy")}");
            terminal.SetColor("yellow");
            terminal.WriteLine("");
            terminal.WriteLine($"  \"{Loc.Get("base.sentenced_prison_1")}");
            terminal.WriteLine($"   {Loc.Get("base.sentenced_prison_2")}\"");
            terminal.WriteLine("");
            terminal.SetColor("red");
            terminal.WriteLine($"  \"{Loc.Get("base.possessions_confiscated")}\"");
            terminal.WriteLine("");
            await Pacing.Wait(2000);

            if (player is Player p)
            {
                // v0.57.6: PR #82 changed this from strip-everything to a softer
                // half-gold fine — equipment, inventory, and bank gold are all
                // preserved. The old loc strings referring to "all equipment
                // confiscated" / "bank seized" were still in the code after
                // the merge, misleading players into thinking they lost gear
                // they still had (player report: "was my Sword of Thunder
                // taken?"). Dropped the two false lines and rewrote the
                // remaining strings to match the actual magistrate's fine.
                long goldTaken = p.Gold / 2;
                p.Gold = p.Gold / 2;

                // Prison for 2 real days — maximum security, no escape
                p.DaysInPrison = 2;
                GodDeedSystem.Record(p, GodAct.Imprisoned, terminal);   // 1.2.0 Temple gods: Law taboo
                p.IsMurderConvict = true;
                p.PrisonEscapes = 0;
                p.CellDoorOpen = false;

                p.RecalculateStats();

                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.gold_confiscated", goldTaken));
                terminal.WriteLine("");
                terminal.SetColor("bright_red");
                terminal.WriteLine($"  {Loc.Get("base.dragged_to_prison")}");
                terminal.WriteLine($"  {Loc.Get("base.no_escape")}");
                terminal.WriteLine("");
            }

            // Broadcast
            if (DoorMode.IsOnlineMode)
            {
                NewsSystem.Instance?.Newsy(
                    "\u2696 " + Loc.Get("base.news_imprisoned", player.Name2, victim.Name2 ?? victim.Name));
            }

            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("base.press_key_continue")}");
            await terminal.PressAnyKey();

            // v0.60.0 beta: navigate immediately to Prison so the outer
            // location-loop's "DaysInPrison > 0" check (BaseLocation:594)
            // doesn't fire its own redundant arrest cinematic over the top
            // of the murder consequences. Without this, players got two
            // back-to-back "Royal guards surround you!" messages and the
            // session sometimes dropped during the handoff (player report).
            throw new LocationExitException(GameLocation.Prison);
        }
    }

    /// <summary>The town honor duel's fight. Virtual so a test can stand in for the combat.</summary>
    protected virtual Task<EncounterResult> FightHonorDuel(NPC npc) =>
        StreetEncounterSystem.Instance.AttackCharacter(currentPlayer, npc, terminal, isHonorDuel: true);

    /// <summary>
    /// Determine if NPC should accept a duel challenge. Virtual so a test can fix the roll.
    /// </summary>
    protected virtual bool ShouldNPCAcceptDuel(NPC npc)
    {
        var random = Random.Shared;

        // Level difference affects acceptance
        int levelDiff = npc.Level - currentPlayer.Level;

        // Very high level NPCs don't bother with weak players
        if (levelDiff > 10) return random.Next(100) < 10;  // 10% chance

        // Very low level NPCs are scared
        if (levelDiff < -10) return random.Next(100) < 20; // 20% chance

        // Similar level - personality matters
        if (npc.Darkness > npc.Chivalry)
        {
            return random.Next(100) < 70; // Evil NPCs like fights
        }
        else if (npc.Chivalry > npc.Darkness + 500)
        {
            return random.Next(100) < 40; // Honorable NPCs prefer peace
        }

        return random.Next(100) < 50; // 50-50 otherwise
    }

    /// <summary>v1.2.5: one Active Buffs row as screen rows. A row that fits 79 columns is unchanged; a longer
    /// one wraps at spaces, each later row indented under the text after its leading "  - ".</summary>
    internal static List<string> BuffRows(string row)
    {
        if (TextWidth.Width(row) <= 79) return new List<string> { row };
        string trimmed = row.TrimStart();
        int lead = row.Length - trimmed.Length + (trimmed.StartsWith("- ") ? 2 : 0);
        string indent = new string(' ', lead);
        var wrapped = UIHelper.WordWrap(row.Substring(lead), 79 - lead);
        return wrapped.Select((r, i) => (i == 0 ? row.Substring(0, lead) : indent) + r).ToList();
    }

    /// <summary>
    /// Show player status - Comprehensive character information display
    /// </summary>
    protected virtual async Task ShowStatus()
    {
        // Electron graphical client — emit full character sheet
        if (GameConfig.ElectronMode)
        {
            var p = currentPlayer;
            bool isMana = p is Player pp && pp.IsManaClass;
            ElectronBridge.Emit("character_status", new
            {
                name = p.DisplayName,
                className = p.ClassName,
                race = p.Race.ToString(),
                sex = p.Sex,
                level = p.Level,
                experience = p.Experience,
                hp = p.HP,
                maxHp = p.MaxHP,
                mana = isMana ? p.Mana : 0,
                maxMana = isMana ? p.MaxMana : 0,
                stamina = isMana ? 0 : p.Stamina,
                maxStamina = isMana ? 0 : p.BaseStamina,
                str = p.Strength,
                dex = p.Dexterity,
                agi = p.Agility,
                con = p.Constitution,
                intel = p.Intelligence,
                wis = p.Wisdom,
                cha = p.Charisma,
                def = p.Defence,
                gold = p.Gold,
                potions = p is Player pl ? pl.Healing : 0,
                maxPotions = p is Player pl2 ? pl2.MaxPotions : 0,
                isManaClass = isMana,
                isKnighted = p.IsKnighted,
                alignment = Loc.Get("ui.neutral"),
            });

            // Skip text rendering in Electron mode
            ElectronBridge.EmitPressAnyKey();
            await terminal.PressAnyKey();
            return;
        }

        terminal.ClearScreen();
        EmitWebSheet();   // 2.0 phase 3a: web client sessions only

        // Header
        WriteBoxHeader(Loc.Get("base.character_status"), "bright_cyan");
        terminal.WriteLine("");

        // Basic Info
        // v1.1.14: the stat labels carry their own trailing space and "  |  " prefix; add neither here.
        WriteSectionHeader(Loc.Get("base.basic_information"), "yellow");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_name"));
        terminal.SetColor("bright_white");
        terminal.WriteLine(currentPlayer.DisplayName);

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_class"));
        terminal.SetColor("bright_green");
        terminal.Write($"{currentPlayer.ClassName}");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_race"));
        terminal.SetColor("bright_green");
        terminal.Write(GameConfig.GetLocalizedRaceName(currentPlayer.Race));
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_sex"));
        terminal.SetColor("bright_green");
        terminal.WriteLine($"{(currentPlayer.Sex == CharacterSex.Male ? Loc.Get("base.male") : Loc.Get("base.female"))}");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_age"));
        terminal.SetColor("cyan");
        terminal.Write($"{currentPlayer.Age}");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_height"));
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("base.height_cm", currentPlayer.Height));
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_weight"));
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("base.weight_kg", currentPlayer.Weight));

        // Royal Authority buff display
        if (currentPlayer.King)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("base.stat_royal_authority"));
        }
        terminal.WriteLine("");

        // Level & Experience
        WriteSectionHeader(Loc.Get("base.level_experience"), "yellow");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_current_level"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"{currentPlayer.Level}");

        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("ui.experience")}: ");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine($"{currentPlayer.Experience:N0}");

        // Calculate XP needed for next level
        long nextLevelXP = GameConfig.GetExperienceForLevel(currentPlayer.Level + 1);
        long xpNeeded = nextLevelXP - currentPlayer.Experience;

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_xp_next"));
        terminal.SetColor("bright_magenta");
        terminal.Write($"{xpNeeded:N0}");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("base.stat_xp_need_total", nextLevelXP));
        terminal.WriteLine("");

        // Combat Stats
        WriteSectionHeader(Loc.Get("base.combat_statistics"), "yellow");
        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("combat.bar_hp")}: ");
        terminal.SetColor("bright_red");
        terminal.Write($"{currentPlayer.HP}");
        terminal.SetColor("white");
        terminal.Write("/");
        terminal.SetColor("red");
        terminal.WriteLine($"{currentPlayer.MaxHP}");

        if (currentPlayer.MaxMana > 0)
        {
            terminal.SetColor("white");
            terminal.Write($"{Loc.Get("ui.mana_label")}: ");
            terminal.SetColor("bright_blue");
            terminal.Write($"{currentPlayer.Mana}");
            terminal.SetColor("white");
            terminal.Write("/");
            terminal.SetColor("blue");
            terminal.WriteLine($"{currentPlayer.MaxMana}");
        }

        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("ui.stat_strength")}: ");
        terminal.SetColor("bright_green");
        terminal.Write($"{currentPlayer.Strength}");
        terminal.SetColor("white");
        terminal.Write($"  |  {Loc.Get("ui.stat_defense")}: ");
        terminal.SetColor("bright_green");
        terminal.Write($"{currentPlayer.Defence}");
        terminal.SetColor("white");
        terminal.Write($"  |  {Loc.Get("ui.stat_agility")}: ");
        terminal.SetColor("bright_green");
        terminal.WriteLine($"{currentPlayer.Agility}");

        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("ui.stat_dexterity")}: ");
        terminal.SetColor("cyan");
        terminal.Write($"{currentPlayer.Dexterity}");
        terminal.SetColor("white");
        terminal.Write($"  |  {Loc.Get("ui.stat_stamina")}: ");
        terminal.SetColor("cyan");
        terminal.Write($"{currentPlayer.Stamina}");
        terminal.SetColor("white");
        terminal.Write($"  |  {Loc.Get("ui.stat_wisdom")}: ");
        terminal.SetColor("cyan");
        terminal.WriteLine($"{currentPlayer.Wisdom}");

        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("ui.stat_intelligence")}: ");
        terminal.SetColor("cyan");
        terminal.Write($"{currentPlayer.Intelligence}");
        terminal.SetColor("white");
        terminal.Write($"  |  {Loc.Get("ui.stat_charisma")}: ");
        terminal.SetColor("cyan");
        terminal.Write($"{currentPlayer.Charisma}");
        terminal.SetColor("white");
        terminal.Write($"  |  {Loc.Get("ui.stat_constitution")}: ");
        terminal.SetColor("cyan");
        terminal.WriteLine($"{currentPlayer.Constitution}");

        // Fatigue (single-player only — fatigue is not used in online mode)
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            var (fatigueLabel, fatigueColor) = currentPlayer.GetFatigueTier();
            if (string.IsNullOrEmpty(fatigueLabel))
            {
                fatigueLabel = Loc.Get("status.fatigue_normal");
                fatigueColor = "gray";
            }
            terminal.SetColor("white");
            terminal.Write($"{Loc.Get("status.fatigue")}: ");
            terminal.SetColor(fatigueColor);
            terminal.Write(fatigueLabel);
            terminal.SetColor("gray");
            terminal.WriteLine($" ({currentPlayer.Fatigue}/100)");
        }

        // v0.65.7: difficulty readout (single-player only -- online mode forces
        // Normal at login, so showing it there would be noise). Changeable via
        // [~] Preferences in single-player.
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            terminal.SetColor("white");
            terminal.Write($"{Loc.Get("status.difficulty")}: ");
            terminal.SetColor(DifficultySystem.GetColor(currentPlayer.Difficulty));
            terminal.WriteLine(DifficultySystem.GetLocalizedName(currentPlayer.Difficulty));
        }
        terminal.WriteLine("");

        // Pagination - Page 1 break
        terminal.SetColor("gray");
        await terminal.PressAnyKey();
        terminal.WriteLine("");

        // Equipment - Full Slot Display
        WriteSectionHeader(Loc.Get("base.equipment"), "yellow");

        // Combat style indicator
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_combat_style"));
        if (currentPlayer.IsTwoHanding)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("base.style_two_handed"));
        }
        else if (currentPlayer.IsDualWielding)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("base.style_dual_wield"));
            // 1.2.8: each swing reads its own hand's weapon
            terminal.SetColor("white");
            terminal.WriteLine("  " + Loc.Get("base.style_dual_wield_hands",
                currentPlayer.SwingWeapPow(offHand: false), currentPlayer.SwingWeapPow(offHand: true)));
        }
        else if (currentPlayer.HasShieldEquipped)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("base.style_sword_board"));
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.style_one_handed"));
        }
        terminal.WriteLine("");

        // Weapons
        terminal.SetColor("bright_red");
        terminal.Write(Loc.Get("base.slot_main_hand") + " ");
        DisplayEquipmentSlot(EquipmentSlot.MainHand);
        terminal.SetColor("bright_red");
        terminal.Write(Loc.Get("base.slot_off_hand") + " ");
        DisplayEquipmentSlot(EquipmentSlot.OffHand);
        terminal.WriteLine("");

        // Armor slots (in two columns)
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_head") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Head);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_body") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Body);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_arms") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Arms);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_hands") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Hands);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_legs") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Legs);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_feet") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Feet);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_waist") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Waist);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_face") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Face);
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("base.slot_cloak") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Cloak);
        terminal.WriteLine("");

        // Accessories
        terminal.SetColor("bright_magenta");
        terminal.Write(Loc.Get("base.slot_neck") + " ");
        DisplayEquipmentSlot(EquipmentSlot.Neck);
        terminal.SetColor("bright_magenta");
        terminal.Write(Loc.Get("base.slot_left_ring") + " ");
        DisplayEquipmentSlot(EquipmentSlot.LFinger);
        terminal.SetColor("bright_magenta");
        terminal.Write(Loc.Get("base.slot_right_ring") + " ");
        DisplayEquipmentSlot(EquipmentSlot.RFinger);
        terminal.WriteLine("");

        // Equipment totals
        DisplayEquipmentTotals();
        terminal.WriteLine("");

        // Show active buffs if any
        if (currentPlayer.MagicACBonus > 0 || currentPlayer.DamageAbsorptionPool > 0 ||
            currentPlayer.IsRaging || currentPlayer.SmiteChargesRemaining > 0)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("base.stat_active_effects"));

            if (currentPlayer.MagicACBonus > 0)
            {
                terminal.SetColor("magenta");
                terminal.WriteLine(Loc.Get("base.effect_magic_ac", currentPlayer.MagicACBonus));
            }
            if (currentPlayer.DamageAbsorptionPool > 0)
            {
                terminal.SetColor("magenta");
                terminal.WriteLine(Loc.Get("base.effect_stoneskin", currentPlayer.DamageAbsorptionPool));
            }
            if (currentPlayer.IsRaging)
            {
                terminal.SetColor("bright_red");
                terminal.WriteLine(Loc.Get("base.effect_raging"));
            }
            if (currentPlayer.SmiteChargesRemaining > 0)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("base.effect_smite", currentPlayer.SmiteChargesRemaining));
            }
            terminal.WriteLine("");
        }

        // Show temporary combat buffs (well-rested, god slayer, song, herbs)
        // v1.1.11: the team's current HQ levels (a teammate may have upgraded since they were read)
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode) TeamHQBonus.RefreshLevels(currentPlayer);
        bool hasTeamHQBonus = TeamHQBonus.Armory(currentPlayer) > 0 || TeamHQBonus.Barracks(currentPlayer) > 0
            || TeamHQBonus.Training(currentPlayer) > 0 || TeamHQBonus.Infirmary(currentPlayer) > 0;
        var timed = DivineBlessingSystem.Instance?.GetBlessings(currentPlayer);
        bool hasAnyBuff = timed?.HasTemporaryBlessing == true || hasTeamHQBonus   // v1.1.11: a class with no other buff never saw them
            || currentPlayer.IsKnighted
            || currentPlayer.ArenaChampionTier >= (int)UsurperRemake.Data.GauntletChampionData.ArenaTier.GrandChampion
            || currentPlayer.HasActiveShrineAttunement
            || currentPlayer.WellRestedCombats > 0 || currentPlayer.HasGodSlayerBuff
            || currentPlayer.HasDarkPactBuff || currentPlayer.HasSettlementBuff || currentPlayer.SmugglersCachePurchases > 0   // 1.3.10 (P6)
            || currentPlayer.HasActiveSongBuff || currentPlayer.HasActiveHerbBuff
            || currentPlayer.LoversBlissCombats > 0 || currentPlayer.DivineBlessingCombats > 0
            || currentPlayer.Class == CharacterClass.Alchemist
            || currentPlayer.Class == CharacterClass.Paladin
            || currentPlayer.Class == CharacterClass.Magician
            || currentPlayer.Class == CharacterClass.Bard
            || currentPlayer.Class == CharacterClass.Jester
            || currentPlayer.Class == CharacterClass.Assassin
            || currentPlayer.Class == CharacterClass.MysticShaman
            || currentPlayer.Class == CharacterClass.Cleric
            || currentPlayer.Class == CharacterClass.Tidesworn
            || currentPlayer.Class == CharacterClass.Wavecaller
            || currentPlayer.Class == CharacterClass.Cyclebreaker
            || currentPlayer.Class == CharacterClass.Abysswarden
            || currentPlayer.Class == CharacterClass.Voidreaver;
        if (hasAnyBuff)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("base.stat_active_buffs"));
            // v1.2.5: a buff row past 79 columns wraps, its later rows under the text after "  - ".
            void WriteBuff(string row) { foreach (var r in BuffRows(row)) terminal.WriteLine(r); }
            static string Fights(int left) => Loc.Get(left == 1 ? "base.buff_one_combat" : "base.buff_combats", left);

            // Blood Price debuffs (murder weight consequences). 1.3.2: the lines name only the damage cut the
            // live swing applies; no shop or healer reads the murder weight, so no markup is listed
            if (currentPlayer.MurderWeight >= GameConfig.MurderWeightTier3Threshold)
            {
                terminal.SetColor("dark_red");
                WriteBuff(Loc.Get("base.buff_blood_price_3", (int)(GameConfig.MurderWeightTier3CombatPenalty * 100)));
                WriteBuff(Loc.Get("base.buff_murder_weight", $"{currentPlayer.MurderWeight:F1}"));
            }
            else if (currentPlayer.MurderWeight >= GameConfig.MurderWeightTier2Threshold)
            {
                terminal.SetColor("red");
                WriteBuff(Loc.Get("base.buff_blood_price_2", (int)(GameConfig.MurderWeightTier2CombatPenalty * 100)));
                WriteBuff(Loc.Get("base.buff_murder_weight", $"{currentPlayer.MurderWeight:F1}"));
            }
            else if (currentPlayer.MurderWeight >= GameConfig.MurderWeightShopMarkupThreshold)
            {
                terminal.SetColor("yellow");
                WriteBuff(Loc.Get("base.buff_blood_price_1", (int)GameConfig.MurderWeightTier2Threshold));
                WriteBuff(Loc.Get("base.buff_murder_weight", $"{currentPlayer.MurderWeight:F1}"));
            }

            if (currentPlayer.IsKnighted)
            {
                terminal.SetColor("bright_yellow");
                WriteBuff(Loc.Get("base.buff_knight_honor", currentPlayer.NobleTitle, (int)(GameConfig.KnightDamageBonus * 100), (int)(GameConfig.KnightDefenseBonus * 100)));
            }
            // v0.60.11: Grand Champion permanent passive line. Earned by full-clearing the
            // Anchor Road Gauntlet at Lv 80+. Stacks with knighthood (so a Knighted Grand
            // Champion gets +8% damage / +8% defense lifetime).
            if (currentPlayer.ArenaChampionTier >= (int)UsurperRemake.Data.GauntletChampionData.ArenaTier.GrandChampion)
            {
                terminal.SetColor("bright_magenta");
                WriteBuff(Loc.Get("base.buff_grand_champion", (int)(GameConfig.GrandChampionDamageBonus * 100), (int)(GameConfig.GrandChampionDefenseBonus * 100)));
            }
            // v0.61.0 Druid's Shrines active attunement display.
            if (currentPlayer.HasActiveShrineAttunement)
            {
                var shrine = UsurperRemake.Data.DruidShrineData.GetById(currentPlayer.AttunedShrineId);
                if (shrine != null)
                {
                    // v0.61.3: helper returns "12.5h" online or game-day count
                    // single-player so the unit matches each mode's time source.
                    terminal.SetColor("bright_magenta");
                    WriteBuff($"  - {shrine.LocName()}: {shrine.LocPassiveSummary()} ({currentPlayer.GetShrineTimeRemainingLabel()} {Loc.Get("shrine.remaining_suffix")})");
                }
            }
            if (currentPlayer.Class == CharacterClass.Alchemist)
            {
                terminal.SetColor("bright_cyan");
                WriteBuff(Loc.Get("base.buff_potion_mastery", (int)(GameConfig.AlchemistPotionMasteryBonus * 100)));
            }
            if (currentPlayer.Class == CharacterClass.Magician)
            {
                terminal.SetColor("bright_cyan");
                WriteBuff(Loc.Get("base.buff_arcane_mastery", (int)((GameConfig.MagicianArcaneSpellBonus - 1.0f) * 100)));
            }
            if (currentPlayer.Class == CharacterClass.Bard)
            {
                terminal.SetColor("bright_yellow");
                WriteBuff(Loc.Get("base.buff_bardic", GameConfig.BardInspirationChance, GameConfig.BardInspirationAttackBonus));
            }
            if (currentPlayer.Class == CharacterClass.Jester)
            {
                terminal.SetColor("bright_magenta");
                WriteBuff(Loc.Get("base.buff_tricksters_luck", GameConfig.JesterTrickstersLuckChance));
            }
            if (currentPlayer.Class == CharacterClass.Assassin)
            {
                terminal.SetColor("bright_red");
                WriteBuff(Loc.Get("base.buff_lethal_precision", (int)(GameConfig.AssassinLethalPrecisionCritBonus * 100), (int)(GameConfig.AssassinLethalPrecisionPoisonBonus * 100)));
            }
            if (currentPlayer.Class == CharacterClass.MysticShaman)
            {
                terminal.SetColor("bright_yellow");
                WriteBuff(Loc.Get("base.buff_elemental_mastery", (int)(GameConfig.ShamanElementalMastery * 100)));
                WriteBuff(Loc.Get("base.buff_totem_duration", GameConfig.ShamanTotemBaseDuration, GameConfig.ShamanEnchantDuration));
                if (currentPlayer.ShamanEnchantRounds > 0)
                {
                    string enchantName = currentPlayer.ShamanEnchantType switch { 1 => Loc.Get("ability.flametongue.name"), 2 => Loc.Get("ability.frostbrand.name"), 3 => Loc.Get("ability.rockbiter.name"), 4 => Loc.Get("ability.stormstrike.name"), _ => Loc.Get("base.bc_unknown") };
                    WriteBuff(Loc.Get("base.buff_active_enchant", enchantName, currentPlayer.ShamanEnchantRounds));
                }
            }
            if (currentPlayer.Class == CharacterClass.Paladin)
            {
                terminal.SetColor("bright_white");
                WriteBuff(Loc.Get("base.buff_divine_resolve", (int)(GameConfig.PaladinDivineResolveDamageBonus * 100), (int)(GameConfig.PaladinDivineResolveStatusResist * 100)));
            }
            if (currentPlayer.Class == CharacterClass.Cleric)
            {
                terminal.SetColor("bright_cyan");
                WriteBuff(Loc.Get("base.buff_divine_grace", (int)(GameConfig.ClericDivineGraceBonus * 100)));
            }
            if (currentPlayer.Class == CharacterClass.Tidesworn)
            {
                terminal.SetColor("bright_cyan");
                WriteBuff(Loc.Get("base.buff_oceans_blessing", (int)(GameConfig.TideswornOceansBlessingBonus * 100)));
                WriteBuff(Loc.Get("base.buff_oceans_resilience", (int)(GameConfig.TideswornOceansResiliencePercent * 100), (int)(GameConfig.TideswornOceansResilienceBelowHalfBonus * 100)));
            }
            if (currentPlayer.Class == CharacterClass.Wavecaller)
            {
                terminal.SetColor("bright_magenta");
                WriteBuff(Loc.Get("base.buff_harmonic_resonance", (int)(GameConfig.WavecallerHarmonicResonanceBonus * 100)));
                WriteBuff(Loc.Get("base.buff_damage_reflection", (int)(GameConfig.WavecallerReflectionPercent * 100)));
            }
            if (currentPlayer.Class == CharacterClass.Cyclebreaker)
            {
                terminal.SetColor("bright_magenta");
                WriteBuff(Loc.Get("base.buff_probability", (int)(GameConfig.CyclebreakerDebuffResistChance * 100), GameConfig.CyclebreakerPassiveEvadePercent));
                int cycle = StoryProgressionSystem.Instance?.CurrentCycle ?? 1;
                float xpBonus = Math.Min(GameConfig.CyclebreakerCycleXPBonusCap, (cycle - 1) * GameConfig.CyclebreakerCycleXPBonus);
                if (xpBonus > 0)
                    WriteBuff(Loc.Get("base.buff_cycle_memory", (int)(xpBonus * 100), cycle));
                else
                    WriteBuff(Loc.Get("base.buff_cycle_memory_inactive"));
            }
            if (currentPlayer.Class == CharacterClass.Abysswarden)
            {
                terminal.SetColor("dark_red");
                WriteBuff(Loc.Get("base.buff_abyssal_siphon", (int)(GameConfig.AbysswardenAbyssalSiphonPercent * 100)));
                WriteBuff(Loc.Get("base.buff_prison_warden", (int)(GameConfig.AbysswardenPrisonWardResist * 100)));
                WriteBuff(Loc.Get("base.buff_corruption_harvest", (int)(GameConfig.AbysswardenCorruptionHealPercent * 100)));
            }
            if (currentPlayer.Class == CharacterClass.Voidreaver)
            {
                terminal.SetColor("dark_red");
                WriteBuff(Loc.Get("base.buff_void_hunger", (int)(GameConfig.VoidreaverVoidHungerPercent * 100)));
                WriteBuff(Loc.Get("base.buff_pain_threshold", (int)(GameConfig.VoidreaverPainThresholdBonus * 100)));
                WriteBuff(Loc.Get("base.buff_soul_eater", (int)(GameConfig.VoidreaverSoulEaterManaPercent * 100)));
            }
            if (currentPlayer.HasGodSlayerBuff)
            {
                terminal.SetColor("bright_yellow");
                WriteBuff(Loc.Get("base.buff_god_slayer", (int)(currentPlayer.GodSlayerDamageBonus * 100), (int)(currentPlayer.GodSlayerDefenseBonus * 100), Fights(currentPlayer.GodSlayerCombats)));
            }
            if (currentPlayer.HasDarkPactBuff)
            {
                terminal.SetColor("dark_red");
                WriteBuff(Loc.Get("base.buff_dark_pact", (int)(currentPlayer.DarkPactDamageBonus * 100), Fights(currentPlayer.DarkPactCombats)));
            }
            if (currentPlayer.HasSettlementBuff && currentPlayer.SettlementBuffType == (int)UsurperRemake.Systems.SettlementBuffType.Militia)
            {
                terminal.SetColor("bright_green");   // 1.3.10 (P6): the Barracks militia is an ally, not a percent
                WriteBuff(currentPlayer.SettlementBuffCombats == 1 ? Loc.Get("base.buff_settlement_militia_one") :
                    Loc.Get("base.buff_settlement_militia", currentPlayer.SettlementBuffCombats));
            }
            else if (currentPlayer.HasSettlementBuff)
            {
                string buffName = ((UsurperRemake.Systems.SettlementBuffType)currentPlayer.SettlementBuffType) switch
                {
                    UsurperRemake.Systems.SettlementBuffType.XPBonus => Loc.Get("base.buff_settlement_xp"),
                    UsurperRemake.Systems.SettlementBuffType.DefenseBonus => Loc.Get("base.buff_settlement_def"),
                    UsurperRemake.Systems.SettlementBuffType.DamageBonus => Loc.Get("base.buff_settlement_arena"),
                    UsurperRemake.Systems.SettlementBuffType.GoldBonus => Loc.Get("base.buff_settlement_thieves"),
                    UsurperRemake.Systems.SettlementBuffType.TrapResist => Loc.Get("base.buff_settlement_prison"),
                    UsurperRemake.Systems.SettlementBuffType.LibraryXP => Loc.Get("base.buff_settlement_library"),
                    _ => Loc.Get("base.buff_settlement_default")
                };
                terminal.SetColor("bright_green");
                WriteBuff(Loc.Get("base.buff_settlement", buffName, (int)(currentPlayer.SettlementBuffValue * 100), Fights(currentPlayer.SettlementBuffCombats)));
            }
            if (currentPlayer.SmugglersCachePurchases > 0)
            {
                terminal.SetColor("bright_green");   // 1.3.10 (P6): the Smugglers' Cache, purchases not fights
                WriteBuff(Loc.Get("base.buff_smugglers_cache", $"{GameConfig.SmugglersCacheDiscount * 100:F0}", currentPlayer.SmugglersCachePurchases));
            }
            if (currentPlayer.WellRestedCombats > 0)
            {
                terminal.SetColor("green");
                WriteBuff(Loc.Get("base.buff_well_rested", (int)(currentPlayer.WellRestedBonus * 100), Fights(currentPlayer.WellRestedCombats)));
            }
            if (currentPlayer.HasActiveSongBuff)
            {
                // v0.60.10 (druidah report): include the effect descriptor + percent so
                // the player can tell at a glance what's running. Old display just said
                // "War March (5 combats)" with no hint of attack/defense/gold.
                string songName = currentPlayer.SongBuffType switch
                {
                    1 => Loc.Get("music_shop.song_war_march"),
                    2 => Loc.Get("music_shop.song_iron"),
                    3 => Loc.Get("music_shop.song_fortune"),
                    4 => Loc.Get("music_shop.song_hymn"),
                    _ => Loc.Get("base.buff_song_default")
                };
                string songEffect = currentPlayer.SongBuffType switch
                {
                    1 => Loc.Get("music_shop.song_effect_war_march"),
                    2 => Loc.Get("music_shop.song_effect_iron"),
                    3 => Loc.Get("music_shop.song_effect_fortune"),
                    4 => Loc.Get("music_shop.song_effect_hymn"),
                    _ => ""
                };
                int songPct = (int)(currentPlayer.SongBuffValue * 100);
                terminal.SetColor("magenta");
                WriteBuff(Loc.Get("base.buff_song", songName, songPct, songEffect, Fights(currentPlayer.SongBuffCombats)));
            }
            if (currentPlayer.HasActiveHerbBuff)
            {
                string herbName = HerbData.LocName((HerbType)currentPlayer.HerbBuffType);
                terminal.SetColor("green");
                WriteBuff(Loc.Get("base.buff_named_combats", herbName, Fights(currentPlayer.HerbBuffCombats)));
            }
            if (currentPlayer.HasActiveFoodBuff)
            {
                string foodName = currentPlayer.FoodBuffType switch
                {
                    1 => Loc.Get("base.buff_food_dragon_steak"),
                    2 => Loc.Get("base.buff_food_honey_bread"),
                    3 => Loc.Get("base.buff_food_iron_rations"),
                    4 => Loc.Get("base.buff_food_mushroom_soup"),
                    5 => Loc.Get("base.buff_food_poisoning"),
                    _ => Loc.Get("base.buff_food_default")
                };
                string foodColor = currentPlayer.FoodBuffType == 5 ? "dark_red" : "bright_yellow";
                terminal.SetColor(foodColor);
                WriteBuff(Loc.Get("base.buff_named_combats", foodName, Fights(currentPlayer.FoodBuffCombats)));
            }
            if (currentPlayer.LoversBlissCombats > 0)
            {
                terminal.SetColor("bright_magenta");
                WriteBuff(Loc.Get("base.buff_lovers_bliss", Fights(currentPlayer.LoversBlissCombats)));
            }
            if (timed?.HasTemporaryBlessing == true)
            {
                terminal.SetColor("bright_cyan");
                WriteBuff("  - " + timed.TimedName());
                if (timed.TemporaryXPBonus > 0)
                    WriteBuff("    " + Loc.Get("blessing.personal_xp", timed.TemporaryXPBonus));
                if (timed.TemporaryDamageBonus > 0)
                    WriteBuff("    " + Loc.Get("blessing.swing_damage", timed.TemporaryDamageBonus));
                if (timed.TemporaryDefenseBonus > 0)
                    WriteBuff("    " + Loc.Get("blessing.hit_cut", timed.TemporaryDefenseBonus));
            }
            if (currentPlayer.DivineBlessingCombats > 0)
            {
                terminal.SetColor("bright_cyan");
                WriteBuff(Loc.Get("base.buff_divine_blessing", Fights(currentPlayer.DivineBlessingCombats)));
            }
            // Team HQ upgrade bonuses
            if (hasTeamHQBonus)
            {
                terminal.SetColor("bright_yellow");
                int armory = TeamHQBonus.Armory(currentPlayer), barracks = TeamHQBonus.Barracks(currentPlayer);
                int training = TeamHQBonus.Training(currentPlayer), infirmary = TeamHQBonus.Infirmary(currentPlayer);
                if (armory > 0)
                    WriteBuff($"  - {Loc.Get("base.hq_armory", armory, (int)Math.Round(armory * TeamHQBonus.ArmoryPerLevel * 100))}");
                if (barracks > 0)
                    WriteBuff($"  - {Loc.Get("base.hq_barracks", barracks, (int)Math.Round((1.0 - 1.0 / TeamHQBonus.DefenseMultiplier(currentPlayer)) * 100))}");   // v1.1.11: the real reduction (damage / (1 + 5% per level))
                if (training > 0)
                    WriteBuff($"  - {Loc.Get("base.hq_training", training, (int)Math.Round(training * TeamHQBonus.TrainingPerLevel * 100))}");
                if (infirmary > 0)
                    WriteBuff($"  - {Loc.Get("base.hq_infirmary", infirmary, (int)Math.Round(infirmary * TeamHQBonus.InfirmaryPerLevel * 100))}");
            }
            // Session XP diminishing returns indicator (online mode only)
            long sessionThreshold = GameConfig.GetSessionXPThreshold(currentPlayer.Level);
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer.SessionXPEarned > sessionThreshold)
            {
                long overThreshold = currentPlayer.SessionXPEarned - sessionThreshold;
                double diminishFactor = Math.Max(GameConfig.SessionXPDiminishFloor, 1.0 - (overThreshold / 1000.0) * GameConfig.SessionXPDiminishRate);
                int pct = (int)(diminishFactor * 100);
                terminal.SetColor("dark_yellow");
                WriteBuff(Loc.Get("base.buff_session_fatigue", pct, currentPlayer.SessionXPEarned.ToString("N0")));
            }
            terminal.WriteLine("");
        }

        // Awakening status (v0.49.6)
        var ocean = OceanPhilosophySystem.Instance;
        if (ocean != null)
        {
            var awakeningLevel = ocean.AwakeningLevel;
            var awakeningLabel = AwakeningScreens.StageName(awakeningLevel); // v1.1.12: one set of labels
            terminal.SetColor("dark_magenta");
            terminal.WriteLine(Loc.Get("base.stat_awakening", awakeningLabel, awakeningLevel));
            var awakeningBoons = AwakeningBonus.ActiveAt(awakeningLevel); // v1.1.12
            if (awakeningBoons.Count > 0)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("ocean.journal_boons", string.Join(", ", awakeningBoons))}");
            }
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get(MainStreetLocation.AwakeningTextKey("base.stat_awakening_hint", currentPlayer))}"); // v1.1.12; 1.3.10: says when Progress opens
            terminal.SetColor("white");
            // 1.3.10: a districts player below the full menu tier is told from which level Progress opens
            string awakeningHint = MainStreetLocation.AwakeningTextKey("hint.awakening.msg", currentPlayer);
            if (awakeningHint.EndsWith(".early")) HintSystem.Instance.TryShowHintWithMessage(HintSystem.HINT_AWAKENING, awakeningHint, terminal, currentPlayer.HintsShown);
            else HintSystem.Instance.TryShowHint(HintSystem.HINT_AWAKENING, terminal, currentPlayer); // v1.1.12; 2.0: the player picks the layout text
            terminal.WriteLine("");
        }

        // NG+ World Modifiers (v0.52.0)
        int ngCycle = StoryProgressionSystem.Instance?.CurrentCycle ?? 1;
        if (ngCycle >= 2)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine($"  {Loc.Get("base.ngplus_cycle")}: {ngCycle}");
            if (ngCycle >= 2) terminal.WriteLine($"    - {Loc.Get("base.ngplus_empowered")}");
            if (ngCycle >= 3) terminal.WriteLine($"    - {Loc.Get("base.ngplus_ancient")}");
            if (ngCycle >= 4) terminal.WriteLine($"    - {Loc.Get("base.ngplus_convergence")}");
            terminal.SetColor("white");
            terminal.WriteLine("");
        }

        // Wealth
        WriteSectionHeader(Loc.Get("base.wealth"), "yellow");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_gold_hand"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"{currentPlayer.Gold:N0}");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_gold_bank"));
        terminal.SetColor("yellow");
        terminal.WriteLine($"{currentPlayer.BankGold:N0}");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_total_wealth"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"{(currentPlayer.Gold + currentPlayer.BankGold):N0}");
        terminal.WriteLine("");

        // Pagination - Page 2 break
        terminal.SetColor("gray");
        await terminal.PressAnyKey();
        terminal.WriteLine("");

        // Relationships
        WriteSectionHeader(Loc.Get("base.relationships"), "yellow");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_marital"));

        // Check both Character properties AND RomanceTracker for marriage status
        var romanceTracker = UsurperRemake.Systems.RomanceTracker.Instance;
        bool isMarried = currentPlayer.Married || currentPlayer.IsMarried || (romanceTracker?.IsMarried == true);

        if (isMarried)
        {
            terminal.SetColor("bright_magenta");
            terminal.Write(Loc.Get("base.stat_married"));

            // Get spouse name from RomanceTracker first, fall back to Character property
            string spouseName = "";
            if (romanceTracker?.IsMarried == true)
            {
                var spouse = romanceTracker.PrimarySpouse;
                if (spouse != null)
                {
                    var npc = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ResolvePartnerNpc(spouse.NPCId, spouse.NPCName);
                    spouseName = npc?.Name ?? spouse.NPCName;
                }
            }
            if (string.IsNullOrEmpty(spouseName))
            {
                spouseName = currentPlayer.SpouseName;
            }

            if (!string.IsNullOrEmpty(spouseName))
            {
                terminal.SetColor("white");
                terminal.Write(" " + Loc.Get("base.stat_married_to"));
                terminal.SetColor("magenta");
                terminal.Write(spouseName);
            }
            terminal.WriteLine("");

            // Show all spouses if polygamous
            if (romanceTracker != null && romanceTracker.Spouses.Count > 1)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.stat_spouses_total", romanceTracker.Spouses.Count));
            }

            // Get children count from both systems
            int childCount = currentPlayer.Kids;
            var familyChildren = UsurperRemake.Systems.FamilySystem.Instance?.GetChildrenOf(currentPlayer);
            if (familyChildren != null && familyChildren.Count > childCount)
            {
                childCount = familyChildren.Count;
            }

            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.stat_children"));
            terminal.SetColor("cyan");
            terminal.WriteLine($"{childCount}");

            if (currentPlayer.Pregnancy > 0)
            {
                terminal.SetColor("white");
                terminal.Write(Loc.Get("base.stat_pregnancy"));
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("base.stat_days", currentPlayer.Pregnancy));
            }
        }
        else if (romanceTracker?.CurrentLovers?.Count > 0)
        {
            terminal.SetColor("magenta");
            terminal.WriteLine(Loc.Get("base.stat_in_relationship", romanceTracker.CurrentLovers.Count));
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.stat_single"));
        }

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_team"));
        if (!string.IsNullOrEmpty(currentPlayer.Team))
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(currentPlayer.Team);
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.none"));
        }
        terminal.WriteLine("");

        // Alignment & Reputation
        WriteSectionHeader(Loc.Get("base.alignment_reputation"), "yellow");

        // Get alignment info from AlignmentSystem
        var (alignText, alignColor) = AlignmentSystem.Instance.GetAlignmentDisplay(currentPlayer);

        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("ui.alignment")}: ");
        terminal.SetColor(alignColor);
        terminal.WriteLine(alignText);

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_chivalry"));
        terminal.SetColor("bright_green");
        terminal.Write($"{currentPlayer.Chivalry}/1000");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_darkness"));
        terminal.SetColor("red");
        terminal.WriteLine($"{currentPlayer.Darkness}/1000");

        // Show alignment bar
        if (!IsScreenReader)
        {
            terminal.SetColor("gray");
            terminal.Write("  " + Loc.Get("base.stat_holy"));
            terminal.SetColor("bright_green");
            int chivBars = (int)Math.Min(10, currentPlayer.Chivalry / 100);
            int darkBars = (int)Math.Min(10, currentPlayer.Darkness / 100);
            terminal.Write(new string('█', chivBars));
            terminal.SetColor("darkgray");
            terminal.Write(new string('░', 10 - chivBars));
            terminal.Write(" | ");
            terminal.SetColor("red");
            terminal.Write(new string('█', darkBars));
            terminal.SetColor("darkgray");
            terminal.Write(new string('░', 10 - darkBars));
            terminal.WriteLine(" " + Loc.Get("base.stat_evil"));
        }

        // Show alignment abilities
        var abilities = AlignmentSystem.Instance.GetAlignmentAbilities(currentPlayer);
        if (abilities.Count > 0)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("base.stat_align_abilities"));
            terminal.SetColor("white");
            foreach (var ability in abilities)
            {
                terminal.WriteLine($"    - {ability}");
            }
        }

        // "What this means" — surface the otherwise-invisible mechanical effects of alignment
        // (combat / economy / social / access / faction) so committing to a Dark or Light path
        // visibly pays off. Player feedback: "being evil shows no benefits."
        {
            var alignType = AlignmentSystem.Instance.GetAlignment(currentPlayer);
            var (atkMod, defMod) = AlignmentSystem.Instance.GetCombatModifiers(currentPlayer);
            float shadyMod = AlignmentSystem.Instance.GetPriceModifier(currentPlayer, true);
            float honestMod = AlignmentSystem.Instance.GetPriceModifier(currentPlayer, false);

            string FmtMod(float mod)
            {
                int pct = (int)Math.Round((mod - 1f) * 100);
                if (pct == 0) return Loc.Get("reputation.normal");
                return pct > 0 ? Loc.Get("reputation.markup_val", pct) : Loc.Get("reputation.discount_val", -pct);
            }

            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("reputation.effects_header"));
            terminal.SetColor("white");

            // v0.62.x Dread/Renown notoriety standing — the escalating "your name precedes you" tier.
            // Empty for Neutral/Balanced (a line-walker has no single name the world fears or sings).
            string standingLine = AlignmentSystem.Instance.GetNotorietyStandingLine(currentPlayer);
            if (!string.IsNullOrEmpty(standingLine))
            {
                var standingBand = AlignmentSystem.Instance.GetAlignment(currentPlayer);
                terminal.SetColor(standingBand == AlignmentSystem.AlignmentType.Dark || standingBand == AlignmentSystem.AlignmentType.Evil
                    ? "bright_red" : "bright_yellow");
                terminal.WriteLine($"    {standingLine}");
                terminal.SetColor("white");
            }

            // v0.62.x Phase 4 Sellsword Hall standing -- alignment-agnostic merc career counter.
            // Shows whenever MercContractsCompleted >= 1; empty for never-mercs (the freelance lane
            // is opt-in by design, so unranked players don't see a line until they've taken a contract).
            string mercLine = AlignmentSystem.Instance.GetMercStandingLine(currentPlayer);
            if (!string.IsNullOrEmpty(mercLine))
            {
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"    {mercLine}");
                terminal.SetColor("white");
            }

            // v0.63.0 slice 3 D1: Patriarch / Matriarch standing line. Shown
            // whenever the player has at least one living adult child (derived
            // live from FamilySystem). Players who haven't raised kids see no
            // line at all -- the family arc is opt-in, like the merc lane.
            var dynastyTier = UsurperRemake.Systems.FamilySystem.Instance?.GetDynastyTier(currentPlayer)
                ?? UsurperRemake.Systems.FamilySystem.DynastyTier.None;
            if (dynastyTier != UsurperRemake.Systems.FamilySystem.DynastyTier.None)
            {
                string tierName = UsurperRemake.Systems.FamilySystem.Instance!
                    .GetDynastyTierName(dynastyTier, currentPlayer.Sex);
                int adultKids = UsurperRemake.Systems.FamilySystem.Instance
                    .GetAdultChildrenOf(currentPlayer).Count;
                terminal.SetColor("bright_magenta");
                terminal.WriteLine($"    {Loc.Get("dynasty.standing_line", tierName, adultKids)}");
                terminal.SetColor("white");
            }

            terminal.WriteLine($"    {Loc.Get("reputation.combat_line", FmtMod(atkMod), FmtMod(defMod))}");
            terminal.WriteLine($"    {Loc.Get("reputation.prices_line", FmtMod(shadyMod), FmtMod(honestMod))}");

            string reactKey = alignType switch
            {
                AlignmentSystem.AlignmentType.Holy or AlignmentSystem.AlignmentType.Good => "reputation.react_good",
                AlignmentSystem.AlignmentType.Dark or AlignmentSystem.AlignmentType.Evil => "reputation.react_evil",
                AlignmentSystem.AlignmentType.Balanced => "reputation.react_balanced",
                _ => "reputation.react_neutral"
            };
            terminal.WriteLine($"    {Loc.Get(reactKey)}");

            var faction = FactionSystem.Instance;
            if (currentPlayer.Darkness > 100)
                terminal.WriteLine($"    {Loc.Get(faction.HasGuardFavor() ? "reputation.crown_pass" : "reputation.wanted")}");
            if (faction.GetGuardInterventionChance() > 0)
                terminal.WriteLine($"    {Loc.Get("reputation.crown_grudge")}");
            var (churchOk, _) = AlignmentSystem.Instance.CanAccessLocation(currentPlayer, GameLocation.Church);   // 1.2.0: the Temple is open to all
            if (!churchOk)
                terminal.WriteLine($"    {Loc.Get("reputation.holy_barred")}");

            if (faction.PlayerFaction != null)
            {
                string facName = faction.PlayerFaction switch
                {
                    Faction.TheCrown => Loc.Get("faction.name_crown"),
                    Faction.TheShadows => Loc.Get("faction.name_shadows"),
                    Faction.TheFaith => Loc.Get("faction.name_faith"),
                    _ => faction.PlayerFaction.ToString()
                };
                terminal.WriteLine($"    {Loc.Get("reputation.faction_member", facName, faction.GetCurrentRankTitle(), faction.FactionReputation)}");
            }
            else
            {
                terminal.WriteLine($"    {Loc.Get("reputation.faction_none")}");
            }
        }
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_loyalty"));
        terminal.SetColor("cyan");
        terminal.Write($"{currentPlayer.Loyalty}%");
        // Mental Health (v1.1.15): band label and colour from Character.GetMentalTier, in both
        // modes. A capped character (addiction) gets a cap suffix; a screen-reader session reads
        // the band before the label so the worst news lands first.
        int mentalVal = currentPlayer.Mental;
        int mentalCap = MentalSystem.GetCap(currentPlayer);
        var (mentalLabel, mentalColor) = currentPlayer.GetMentalTier();
        string mentalCapText = mentalCap < GameConfig.MaxMentalStability
            ? Loc.Get("status.mental_cap_suffix", mentalCap)
            : "";
        if (IsScreenReader)
        {
            terminal.WriteLine("");
            terminal.SetColor(mentalColor);
            string srLine = Loc.Get("status.mental_sr_line", mentalLabel, mentalVal, GameConfig.MaxMentalStability);
            if (mentalCapText.Length > 0) srLine += ", " + mentalCapText;
            terminal.WriteLine(srLine);
        }
        else
        {
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.stat_mental"));
            terminal.SetColor(mentalColor);
            string capSuffix = mentalCapText.Length > 0 ? $" ({mentalCapText})" : "";
            terminal.WriteLine($"{mentalVal}/{GameConfig.MaxMentalStability} ({mentalLabel}){capSuffix}");
        }
        if (currentPlayer.WillowDraughts > 0)
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("status.willow_draughts", currentPlayer.WillowDraughts, GameConfig.MaxWillowDraughts));
        }

        // Afflictions (v1.1.15): shown from Shaken down, percentage read straight off
        // MentalSystem.GetCombatPenalty so it can never drift from the real combat effect.
        float mentalPenaltyPct = MentalSystem.GetCombatPenalty(mentalVal) * 100f;
        if (currentPlayer.MentalBroken)
        {
            // v1.1.15: the Broken affliction replaces the band's penalty (MentalSystem.GetMentalPenalty)
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.mental_afflictions_label"));
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("base.mental_afflictions_broken", GameConfig.MentalBrokenPenaltyPct));
        }
        else if (mentalPenaltyPct > 0f)
        {
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.mental_afflictions_label"));
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.mental_afflictions_pct", (int)System.Math.Round(mentalPenaltyPct)));
        }

        if (currentPlayer.King)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("base.stat_monarch"));
        }
        terminal.WriteLine("");

        // Faction
        WriteSectionHeader(Loc.Get("base.faction"), "yellow");
        var factionSystem = UsurperRemake.Systems.FactionSystem.Instance;
        if (factionSystem.PlayerFaction != null)
        {
            var faction = factionSystem.PlayerFaction.Value;

            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.stat_allegiance"));
            terminal.SetColor(GetFactionColor(faction));
            terminal.WriteLine(UsurperRemake.Systems.FactionSystem.NameLabel(faction));

            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.stat_rank"));
            terminal.SetColor("bright_cyan");
            terminal.Write($"{factionSystem.FactionRank}");
            terminal.SetColor("gray");
            terminal.Write(" (");
            terminal.SetColor("cyan");
            terminal.Write(factionSystem.GetCurrentRankTitle());
            terminal.SetColor("gray");
            terminal.WriteLine(")");

            // Show active bonuses
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("base.stat_active_bonuses"));
            terminal.SetColor("green");
            switch (faction)
            {
                case UsurperRemake.Systems.Faction.TheCrown:
                    terminal.WriteLine(Loc.Get("base.faction_crown_bonus"));
                    break;
                case UsurperRemake.Systems.Faction.TheFaith:
                    terminal.WriteLine(Loc.Get("base.faction_faith_bonus"));
                    break;
                case UsurperRemake.Systems.Faction.TheShadows:
                    terminal.WriteLine(Loc.Get("base.faction_shadows_bonus"));
                    break;
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.stat_no_faction"));
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("base.stat_faction_hint"));
        }

        // Show standing with all factions
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("base.stat_faction_standing"));
        foreach (var faction in new[] { UsurperRemake.Systems.Faction.TheCrown,
                                         UsurperRemake.Systems.Faction.TheFaith,
                                         UsurperRemake.Systems.Faction.TheShadows })
        {
            var standing = factionSystem.FactionStanding[faction];

            terminal.SetColor("gray");
            terminal.Write("  ");
            terminal.SetColor(GetFactionColor(faction));
            terminal.Write($"{UsurperRemake.Systems.FactionSystem.NameLabel(faction),-15}");
            terminal.SetColor("white");
            terminal.Write(": ");

            // Color based on standing
            if (standing >= 100)
                terminal.SetColor("bright_green");
            else if (standing >= 50)
                terminal.SetColor("green");
            else if (standing >= 0)
                terminal.SetColor("gray");
            else if (standing >= -50)
                terminal.SetColor("yellow");
            else
                terminal.SetColor("red");

            terminal.Write($"{standing,4}");

            // Standing descriptor
            terminal.SetColor("darkgray");
            string standingDesc = standing switch
            {
                >= 200 => Loc.Get("base.standing_revered"),
                >= 100 => Loc.Get("base.standing_honored"),
                >= 50 => Loc.Get("base.standing_friendly"),
                >= 0 => Loc.Get("base.standing_neutral"),
                >= -50 => Loc.Get("base.standing_unfriendly"),
                >= -100 => Loc.Get("base.standing_hostile"),
                _ => Loc.Get("base.standing_hated")
            };
            terminal.WriteLine(standingDesc);
        }
        terminal.WriteLine("");

        // Pagination - Page 3 break
        terminal.SetColor("gray");
        await terminal.PressAnyKey();
        terminal.WriteLine("");

        // Battle Record
        WriteSectionHeader(Loc.Get("base.battle_record"), "yellow");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_monster_kills"));
        terminal.SetColor("bright_green");
        terminal.Write($"{currentPlayer.MKills}");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_monster_defeats"));
        terminal.SetColor("red");
        terminal.WriteLine($"{currentPlayer.MDefeats}");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_player_kills"));
        terminal.SetColor("bright_yellow");
        terminal.Write($"{currentPlayer.PKills}");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_player_defeats"));
        terminal.SetColor("red");
        terminal.WriteLine($"{currentPlayer.PDefeats}");
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
            UIHelper.WriteRow(terminal, Loc.Get("arena.record_hint"), "gray");

        // Calculate win rate
        long totalMonsterBattles = currentPlayer.MKills + currentPlayer.MDefeats;
        long totalPlayerBattles = currentPlayer.PKills + currentPlayer.PDefeats;

        if (totalMonsterBattles > 0)
        {
            double monsterWinRate = (double)currentPlayer.MKills / totalMonsterBattles * 100;
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.stat_monster_winrate"));
            terminal.SetColor("cyan");
            terminal.WriteLine($"{monsterWinRate:F1}%");
        }

        if (totalPlayerBattles > 0)
        {
            double playerWinRate = (double)currentPlayer.PKills / totalPlayerBattles * 100;
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.stat_pvp_winrate"));
            terminal.SetColor("cyan");
            terminal.WriteLine($"{playerWinRate:F1}%");
        }
        terminal.WriteLine("");

        // Dungeon Progress
        WriteSectionHeader(Loc.Get("base.dungeon_progress"), "yellow");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_deepest_floor"));
        int deepestFloor = currentPlayer.Statistics?.DeepestDungeonLevel ?? 1;
        if (currentPlayer is Player playerForDungeon && playerForDungeon.DungeonLevel > deepestFloor)
            deepestFloor = playerForDungeon.DungeonLevel;
        terminal.SetColor("bright_magenta");
        terminal.WriteLine($"{deepestFloor} / 100");

        // Show Old Gods defeated
        var storySystem = UsurperRemake.Systems.StoryProgressionSystem.Instance;
        if (storySystem != null)
        {
            var godsAwakened = storySystem.OldGodStates
                .Where(g => g.Value.Status == UsurperRemake.Systems.GodStatus.Awakened)
                .ToList();

            WriteOldGodSummary(terminal, storySystem);

            // Show active save quests with hints
            foreach (var god in godsAwakened)
            {
                string godName = god.Key.ToString();
                bool hasLoom = UsurperRemake.Systems.ArtifactSystem.Instance.HasArtifact(UsurperRemake.Systems.ArtifactType.SoulweaversLoom);
                terminal.SetColor("bright_magenta");
                if (hasLoom)
                    terminal.WriteLine(Loc.Get("base.god_have_artifact", godName));
                else
                    terminal.WriteLine(Loc.Get("base.god_seek_artifact", godName));
            }

            // Show seals collected
            int sealsCollected = storySystem.CollectedSeals.Count;
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.stat_seals"));
            terminal.SetColor(sealsCollected > 0 ? "bright_yellow" : "gray");
            terminal.WriteLine(Loc.Get("base.seals_collected", sealsCollected));
        }
        terminal.WriteLine("");

        // God Worship & Divine Wrath
        WriteSectionHeader(Loc.Get("base.divine_status"), "yellow");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.stat_worshipped_god"));
        string worshippedGod = UsurperRemake.GodSystemSingleton.Instance?.GetPlayerGod(currentPlayer.Name2) ?? "";
        // Also check player-created (immortal) god worship
        if (string.IsNullOrEmpty(worshippedGod) && !string.IsNullOrEmpty(currentPlayer.WorshippedGod))
            worshippedGod = currentPlayer.WorshippedGod;
        if (!string.IsNullOrEmpty(worshippedGod))
        {
            // Get god alignment indicator from the GodSystem (Darkness > Goodness = Evil)
            var godInfo = UsurperRemake.GodSystemSingleton.Instance?.GetGod(worshippedGod);
            bool isEvilGod = godInfo != null && godInfo.Darkness > godInfo.Goodness;
            terminal.SetColor(isEvilGod ? "red" : "bright_cyan");
            terminal.WriteLine(worshippedGod);

            // 1.2.0 Temple gods piece 2: the boon at the character's current strength, and the ward
            var boonDomain = GodBoonSystem.GetDomain(currentPlayer);
            if (boonDomain != GodDomain.None)
            {
                int strength = GodBoonSystem.GetStrengthPct(currentPlayer);
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("god.boon_line", GodBoonSystem.DescribeBoon(boonDomain, strength), strength)}");
                bool warded = FavorSystem.GetTier(FavorSystem.GetFavor(currentPlayer)) >= GodFavorTier.Devout;
                terminal.SetColor(warded ? "gray" : "darkgray");
                terminal.WriteLine($"  {Loc.Get(warded ? "god.ward_line_active" : "god.ward_line", GodBoonSystem.DescribeWard(boonDomain))}");
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.stat_agnostic"));
        }

        // Show Divine Wrath status if active
        if (currentPlayer.DivineWrathPending)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("base.wrath_active"));
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.wrath_angered", currentPlayer.AngeredGodName));
            // 1.2.0 Temple gods piece 4: a god left for no god records no god it was betrayed for
            terminal.WriteLine(string.IsNullOrEmpty(currentPlayer.BetrayedForGodName)
                ? Loc.Get("base.wrath_by_leaving")
                : Loc.Get("base.wrath_by_worshipping", currentPlayer.BetrayedForGodName));
            terminal.SetColor("yellow");
            string severity = currentPlayer.DivineWrathLevel switch
            {
                1 => Loc.Get("base.wrath_minor"),
                2 => Loc.Get("base.wrath_moderate"),
                3 => Loc.Get("base.wrath_severe"),
                _ => Loc.Get("base.wrath_unknown")
            };
            terminal.WriteLine(Loc.Get("base.wrath_severity", severity));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.wrath_punishment_hint"));
        }
        terminal.WriteLine("");

        // Artifacts (if any collected)
        var artifactSystem = UsurperRemake.Systems.ArtifactSystem.Instance;
        if (artifactSystem != null)
        {
            var artifactAbilities = artifactSystem.GetActiveArtifactAbilities();
            if (artifactAbilities.Count > 0)
            {
                WriteSectionHeader(Loc.Get("base.artifacts"), "yellow");
                foreach (var ability in artifactAbilities)
                {
                    terminal.SetColor("bright_yellow");
                    // v1.2.5: an ability line wraps to fit 79 columns, continuing indented
                    var rows = UsurperRemake.UI.UIHelper.WordWrap(ability, 75);
                    for (int r = 0; r < rows.Count; r++)
                        terminal.WriteLine(r == 0 ? $"  {rows[r]}" : $"    {rows[r]}");
                }
                terminal.WriteLine("");
            }
        }

        // Diseases & Afflictions
        if (currentPlayer.Blind || currentPlayer.Plague || currentPlayer.Smallpox ||
            currentPlayer.Measles || currentPlayer.Leprosy || currentPlayer.Poison > 0 ||
            currentPlayer.Addict > 0 || currentPlayer.Haunt > 0)
        {
            WriteSectionHeader(Loc.Get("base.afflictions"), "bright_red");

            if (currentPlayer.Blind)
            {
                terminal.SetColor("red");
                terminal.WriteLine("  - " + Loc.Get("base.affliction_blind"));
            }
            if (currentPlayer.Plague)
            {
                terminal.SetColor("red");
                terminal.WriteLine("  - " + Loc.Get("base.affliction_plague"));
            }
            if (currentPlayer.Smallpox)
            {
                terminal.SetColor("red");
                terminal.WriteLine("  - " + Loc.Get("base.affliction_smallpox"));
            }
            if (currentPlayer.Measles)
            {
                terminal.SetColor("red");
                terminal.WriteLine("  - " + Loc.Get("base.affliction_measles"));
            }
            if (currentPlayer.Leprosy)
            {
                terminal.SetColor("red");
                terminal.WriteLine("  - " + Loc.Get("base.affliction_leprosy"));
            }
            if (currentPlayer.Poison > 0)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.affliction_poisoned", currentPlayer.Poison));
            }
            if (currentPlayer.Addict > 0)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.affliction_addicted", currentPlayer.Addict));
            }
            if (currentPlayer.Haunt > 0)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.affliction_haunted", currentPlayer.Haunt));
            }
            terminal.WriteLine("");
        }

        // v0.62.0: lingering combat afflictions -- transient statuses (from a dungeon discovery
        // trap, or an unfinished fight) that bite when you next enter combat. These live in the
        // per-combat ActiveStatuses dict and were previously invisible out of combat, so a player
        // hit by a discovery affliction couldn't tell it had taken hold. Surface them here.
        if (currentPlayer.ActiveStatuses != null && currentPlayer.ActiveStatuses.Count > 0)
        {
            var afflictKinds = new System.Collections.Generic.HashSet<StatusEffect>
            {
                StatusEffect.Poisoned, StatusEffect.Bleeding, StatusEffect.Burning, StatusEffect.Diseased,
                StatusEffect.Cursed, StatusEffect.Weakened, StatusEffect.Blinded, StatusEffect.Frozen,
                StatusEffect.Stunned, StatusEffect.Slow, StatusEffect.Paralyzed, StatusEffect.Sleeping,
                StatusEffect.Silenced
            };
            var lingering = currentPlayer.ActiveStatuses
                .Where(kv => kv.Value > 0 && afflictKinds.Contains(kv.Key)).ToList();
            if (lingering.Count > 0)
            {
                WriteSectionHeader(Loc.Get("base.lingering_afflictions"), "bright_red");
                foreach (var kv in lingering)
                {
                    string sk = $"status.{kv.Key.ToString().ToLowerInvariant()}";
                    string sname = Loc.Get(sk);
                    if (sname == sk) sname = kv.Key.ToString();
                    terminal.SetColor("red");
                    terminal.WriteLine("  - " + Loc.Get("base.lingering_affliction_line", sname, kv.Value));
                }
                terminal.WriteLine("");
            }
        }

        // Footer
        if (!IsScreenReader)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("────────────────────────────────────────────────────────────────────────────────");
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    internal static void WriteOldGodSummary(TerminalEmulator term, StoryProgressionSystem story)
    {
        var gods = story.OldGodStates;
        var parts = new List<(string Color, string Text)>();
        void Add(int count, string color, string key)
        {
            if (count == 0) return;
            parts.Add((color, Loc.Get(key, count)));
        }

        // Progress groups consumed gods with defeated ones. A meeting can
        // leave the god in its original state when the player retreats or falls.
        Add(gods.Count(g => g.Value.Status is GodStatus.Defeated or GodStatus.Consumed), "bright_red", "base.gods_defeated");
        Add(gods.Count(g => g.Value.Status == GodStatus.Allied), "bright_green", "base.gods_allied");
        Add(gods.Count(g => g.Value.Status == GodStatus.Saved), "bright_cyan", "base.gods_saved");
        Add(gods.Count(g => g.Value.Status == GodStatus.Awakened), "bright_magenta", "base.gods_awaiting");
        Add(gods.Count(g => g.Value.HasBeenEncountered && !story.IsGodResolved(g.Key)), "bright_yellow", "base.gods_unresolved");
        if (parts.Count == 0) parts.Add(("gray", Loc.Get("base.gods_none")));

        // Keep each count with its label when a long list wraps.
        string heading = Loc.Get("base.stat_old_gods");
        term.SetColor("white");
        term.Write(heading);
        int column = UIHelper.VisibleLength(heading);
        for (int i = 0; i < parts.Count; i++)
        {
            var (color, text) = parts[i];
            if (i + 1 < parts.Count) text += ",";
            int width = UIHelper.VisibleLength(text);
            if (i > 0 && column + 1 + width > 79)
            {
                term.WriteLine("");
                term.Write("  ");
                column = 2;
            }
            else if (i > 0)
            {
                term.Write(" ");
                column++;
            }
            term.SetColor(color);
            term.Write(text);
            column += width;
        }
        term.WriteLine("");
    }

    /// <summary>
    /// Get the display color for a faction
    /// </summary>
    private static string GetFactionColor(UsurperRemake.Systems.Faction faction)
    {
        return faction switch
        {
            UsurperRemake.Systems.Faction.TheCrown => "bright_yellow",
            UsurperRemake.Systems.Faction.TheFaith => "bright_cyan",
            UsurperRemake.Systems.Faction.TheShadows => "bright_magenta",
            _ => "white"
        };
    }

    /// <summary>
    /// Show gear with optional team member selection
    /// </summary>
    protected async Task ShowGearWithTeamSelection()
    {
        if (currentPlayer == null) return;

        // Build list of available targets
        var targets = new List<(string label, Character character)>();
        targets.Add(($"{currentPlayer.DisplayName} ({Loc.Get("base.label_you")})", currentPlayer));

        // NPC teammates
        var npcTeammates = NPCSpawnSystem.Instance?.ActiveNPCs?
            .Where(n => !string.IsNullOrEmpty(n.Team) && n.Team == currentPlayer.Team && !n.IsDead && n.IsAlive)
            .ToList() ?? new List<NPC>();
        foreach (var npc in npcTeammates)
            targets.Add(($"{npc.DisplayName} ({Loc.Get("base.label_teammate")})", npc));

        // Companions
        var companions = CompanionSystem.Instance?.GetCompanionsAsCharacters() ?? new List<Character>();
        foreach (var comp in companions)
            targets.Add(($"{comp.DisplayName} ({Loc.Get("base.label_companion")})", comp));

        // Spouse
        if (!string.IsNullOrEmpty(currentPlayer.SpouseName))
        {
            var spouseNpc = NPCSpawnSystem.Instance?.GetNPCByName(currentPlayer.SpouseName);
            if (spouseNpc != null && !spouseNpc.IsDead)
                targets.Add(($"{spouseNpc.DisplayName} ({Loc.Get("base.label_spouse")})", spouseNpc));
        }

        // If only the player, show directly
        if (targets.Count == 1)
        {
            ShowDetailedGear();
            await terminal.PressAnyKey();
            return;
        }

        // Show selection
        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("base.gear_inspect_who"));
        terminal.WriteLine("");

        for (int i = 0; i < targets.Count; i++)
        {
            terminal.SetColor("white");
            terminal.Write($"  {i + 1}. ");
            terminal.SetColor("cyan");
            terminal.WriteLine(targets[i].label);
        }

        terminal.WriteLine("");
        string input = await terminal.GetInput(Loc.Get("base.gear_selection_prompt"));

        Character selected;
        if (string.IsNullOrWhiteSpace(input))
        {
            selected = currentPlayer;
        }
        else if (int.TryParse(input.Trim(), out int choice) && choice >= 1 && choice <= targets.Count)
        {
            selected = targets[choice - 1].character;
        }
        else
        {
            selected = currentPlayer;
        }

        ShowDetailedGear(selected);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Show detailed gear breakdown with all stats for every equipped item
    /// </summary>
    protected void ShowDetailedGear(Character? target = null)
    {
        var player = target ?? currentPlayer;
        if (player == null) return;

        terminal.WriteLine("");
        UIHelper.WriteBoxHeader(terminal, Loc.Get("base.gear_header", player.DisplayName), "bright_yellow", 76);
        terminal.WriteLine("");

        var slots = new (EquipmentSlot slot, string label)[]
        {
            (EquipmentSlot.MainHand, Loc.Get("base.slot_main_hand")),
            (EquipmentSlot.OffHand, Loc.Get("base.slot_off_hand")),
            (EquipmentSlot.Head, Loc.Get("base.slot_head")),
            (EquipmentSlot.Body, Loc.Get("base.slot_body")),
            (EquipmentSlot.Arms, Loc.Get("base.slot_arms")),
            (EquipmentSlot.Hands, Loc.Get("base.slot_hands")),
            (EquipmentSlot.Legs, Loc.Get("base.slot_legs")),
            (EquipmentSlot.Feet, Loc.Get("base.slot_feet")),
            (EquipmentSlot.Waist, Loc.Get("base.slot_waist")),
            (EquipmentSlot.Face, Loc.Get("base.slot_face")),
            (EquipmentSlot.Cloak, Loc.Get("base.slot_cloak")),
            (EquipmentSlot.Neck, Loc.Get("base.slot_neck")),
            (EquipmentSlot.LFinger, Loc.Get("base.slot_left_ring")),
            (EquipmentSlot.RFinger, Loc.Get("base.slot_right_ring")),
        };

        int totalWP = 0, totalAC = 0, totalStr = 0, totalDex = 0, totalCon = 0;
        int totalInt = 0, totalWis = 0, totalCha = 0, totalAgi = 0, totalDef = 0;
        int totalHP = 0, totalMP = 0, totalSta = 0;
        int itemCount = 0;

        foreach (var (slot, label) in slots)
        {
            var item = player.GetEquipment(slot);
            terminal.SetColor("white");
            terminal.Write($"  {label,-11}");

            if (item == null)
            {
                // Two-handed weapon check for off-hand
                if (slot == EquipmentSlot.OffHand)
                {
                    var mainHand = player.GetEquipment(EquipmentSlot.MainHand);
                    if (mainHand?.Handedness == WeaponHandedness.TwoHanded)
                    {
                        terminal.SetColor("darkgray");
                        terminal.WriteLine(Loc.Get("base.using_2h_weapon"));
                        continue;
                    }
                }
                terminal.SetColor("darkgray");
                terminal.WriteLine(Loc.Get("ui.empty"));
                continue;
            }

            itemCount++;

            // Item name with rarity color
            terminal.SetColor(GetEquipmentRarityColor(item.Rarity));
            terminal.WriteLine(item.IsIdentified ? ItemNames.Display(item) : Loc.Get("base.unidentified"));

            // Accumulate totals
            totalWP += item.WeaponPower;
            totalAC += item.ArmorClass + item.ShieldBonus;
            totalStr += item.StrengthBonus;
            totalDex += item.DexterityBonus;
            totalCon += item.ConstitutionBonus;
            totalInt += item.IntelligenceBonus;
            totalWis += item.WisdomBonus;
            totalCha += item.CharismaBonus;
            totalAgi += item.AgilityBonus;
            totalDef += item.DefenceBonus;
            totalHP += item.MaxHPBonus;
            totalMP += item.MaxManaBonus;
            totalSta += item.StaminaBonus;

            if (!item.IsIdentified) continue;

            // Line 1: Combat stats
            var combatStats = new List<string>();
            if (item.WeaponPower > 0) combatStats.Add($"{Loc.Get("ui.stat_wp")}:{item.WeaponPower}");
            if (item.ArmorClass > 0) combatStats.Add($"{Loc.Get("ui.stat_ac")}:{item.ArmorClass}");
            EquipmentComparison.AddShieldStats(combatStats, item);
            if (item.DefenceBonus > 0) combatStats.Add($"{Loc.Get("ui.stat_def")}:{item.DefenceBonus:+#;-#;0}");

            // Primary stats
            if (item.StrengthBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_str")}:{item.StrengthBonus:+#;-#;0}");
            if (item.DexterityBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_dex")}:{item.DexterityBonus:+#;-#;0}");
            if (item.ConstitutionBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_con")}:{item.ConstitutionBonus:+#;-#;0}");
            if (item.IntelligenceBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_int")}:{item.IntelligenceBonus:+#;-#;0}");
            if (item.WisdomBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_wis")}:{item.WisdomBonus:+#;-#;0}");
            if (item.CharismaBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_cha")}:{item.CharismaBonus:+#;-#;0}");
            if (item.AgilityBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_agi")}:{item.AgilityBonus:+#;-#;0}");
            if (item.MaxHPBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_hp")}:{item.MaxHPBonus:+#;-#;0}");
            if (item.MaxManaBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_mp")}:{item.MaxManaBonus:+#;-#;0}");
            if (item.StaminaBonus != 0) combatStats.Add($"{Loc.Get("ui.stat_sta")}:{item.StaminaBonus:+#;-#;0}");

            // v0.62.1 stat-order consistency: sort the whole list. WP/AC/Block sort
            // naturally to one end and bonuses cluster alphabetically alongside Def.
            combatStats.Sort(System.StringComparer.Ordinal);
            if (combatStats.Count > 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"             {string.Join(", ", combatStats)}");
            }

            // Line 2: Special properties (enchantments, procs, etc.)
            var specials = new List<string>();
            // 1.3.5: the labels through base.gear_sp_* keys (Crit through ui.stat_crit); the English is as before
            if (item.CriticalChanceBonus > 0) specials.Add($"{Loc.Get("ui.stat_crit")} +{item.CriticalChanceBonus}%");
            if (item.CriticalDamageBonus > 0) specials.Add(Loc.Get("base.gear_sp_critdmg", item.CriticalDamageBonus));
            if (item.LifeSteal > 0) specials.Add(Loc.Get("base.gear_sp_lifesteal", item.LifeSteal));
            if (item.ManaSteal > 0) specials.Add(Loc.Get("base.gear_sp_manasteal", item.ManaSteal));
            if (item.ArmorPiercing > 0) specials.Add(Loc.Get("base.gear_sp_armorpen", item.ArmorPiercing));
            if (item.Thorns > 0) specials.Add(Loc.Get("base.gear_sp_thorns", item.Thorns));
            if (item.HPRegen > 0) specials.Add(Loc.Get("base.gear_sp_hpregen", LootGenerator.RegenPercentText(item.HPRegen)));
            if (item.ManaRegen > 0) specials.Add(Loc.Get("base.gear_sp_mpregen", LootGenerator.RegenPercentText(item.ManaRegen)));
            if (item.PoisonDamage > 0) specials.Add(Loc.Get("base.gear_sp_poison_value", item.PoisonDamage));
            if (item.MagicResistance > 0) specials.Add(Loc.Get("base.gear_sp_magres", item.MagicResistance));
            if (item.HasFireEnchant) specials.Add(Loc.Get("base.gear_sp_fire"));
            if (item.HasFrostEnchant) specials.Add(Loc.Get("base.gear_sp_frost"));
            if (item.HasLightningEnchant) specials.Add(Loc.Get("base.gear_sp_lightning"));
            if (item.HasPoisonEnchant) specials.Add(Loc.Get("base.gear_sp_poison"));
            if (item.HasHolyEnchant) specials.Add(Loc.Get("base.gear_sp_holy"));
            if (item.HasShadowEnchant) specials.Add(Loc.Get("base.gear_sp_shadow"));
            if (item.IsCursed) specials.Add(Loc.Get("base.gear_sp_cursed"));

            if (specials.Count > 0)
            {
                terminal.SetColor("bright_magenta");
                terminal.WriteLine($"             {string.Join(", ", specials)}");
            }
        }

        // v1.1: gear sets
        var gearSetLines = UsurperRemake.Systems.GearSetRegistry.DescribeActive(player);
        if (gearSetLines.Count > 0)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"  {Loc.Get("item.set.header")}");
            foreach (var (text, active) in gearSetLines)
            {
                terminal.SetColor(active ? "bright_green" : "darkgray");
                terminal.WriteLine($"    {text}");
            }
        }

        // Totals
        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  {Loc.Get("base.gear_totals", itemCount)}:");
        terminal.SetColor("white");

        // Combat totals
        terminal.Write("    ");
        if (totalWP > 0) { terminal.SetColor("bright_red"); terminal.Write($"{Loc.Get("ui.stat_wp")}:{totalWP}  "); }
        if (totalDef > 0) { terminal.SetColor("bright_cyan"); terminal.Write($"{Loc.Get("ui.stat_def")}:+{totalDef}  "); }
        terminal.WriteLine("");
        EquipmentComparison.WriteArmorTotals(terminal, totalAC, player);

        // Stat totals
        var statLine = new List<string>();
        if (totalStr != 0) statLine.Add($"{Loc.Get("ui.stat_str")}:{totalStr:+#;-#;0}");
        if (totalDex != 0) statLine.Add($"{Loc.Get("ui.stat_dex")}:{totalDex:+#;-#;0}");
        if (totalCon != 0) statLine.Add($"{Loc.Get("ui.stat_con")}:{totalCon:+#;-#;0}");
        if (totalInt != 0) statLine.Add($"{Loc.Get("ui.stat_int")}:{totalInt:+#;-#;0}");
        if (totalWis != 0) statLine.Add($"{Loc.Get("ui.stat_wis")}:{totalWis:+#;-#;0}");
        if (totalCha != 0) statLine.Add($"{Loc.Get("ui.stat_cha")}:{totalCha:+#;-#;0}");
        if (totalAgi != 0) statLine.Add($"{Loc.Get("ui.stat_agi")}:{totalAgi:+#;-#;0}");
        if (totalHP != 0) statLine.Add($"{Loc.Get("ui.stat_hp")}:{totalHP:+#;-#;0}");
        if (totalMP != 0) statLine.Add($"{Loc.Get("ui.stat_mp")}:{totalMP:+#;-#;0}");
        if (totalSta != 0) statLine.Add($"{Loc.Get("ui.stat_sta")}:{totalSta:+#;-#;0}");

        if (statLine.Count > 0)
        {
            terminal.SetColor("green");
            UIHelper.WriteRow(terminal, $"    {string.Join(", ", statLine)}");   // v1.2.5: wrapped at 79
        }

        terminal.WriteLine("");
    }

    /// <summary>2.0 phase 3a: the equipment slots in the order the status sheet prints them, with their label keys.</summary>
    internal static readonly (EquipmentSlot Slot, string LabelKey)[] SheetSlots =
    {
        (EquipmentSlot.MainHand, "base.slot_main_hand"), (EquipmentSlot.OffHand, "base.slot_off_hand"),
        (EquipmentSlot.Head, "base.slot_head"), (EquipmentSlot.Body, "base.slot_body"), (EquipmentSlot.Arms, "base.slot_arms"),
        (EquipmentSlot.Hands, "base.slot_hands"), (EquipmentSlot.Legs, "base.slot_legs"), (EquipmentSlot.Feet, "base.slot_feet"),
        (EquipmentSlot.Waist, "base.slot_waist"), (EquipmentSlot.Face, "base.slot_face"), (EquipmentSlot.Cloak, "base.slot_cloak"),
        (EquipmentSlot.Neck, "base.slot_neck"), (EquipmentSlot.LFinger, "base.slot_left_ring"), (EquipmentSlot.RFinger, "base.slot_right_ring"),
    };

    /// <summary>2.0 phase 3a: a label as the sheet prints it, without the padding, the "|" separator and the colon around it.</summary>
    internal static string SheetLabel(string printed) => printed.Trim().TrimStart('|').Trim().TrimEnd(':').Trim();

    /// <summary>
    /// 2.0 phase 3a: GMCP Client.Sheet for the web client, sent as ShowStatus draws: the sections of the Character Status
    /// sheet the G2 layout shows (basic information, level and experience, combat statistics, the equipment with each
    /// slot's item name and stats as printed, the equipment totals). Every label is the Loc string the text prints,
    /// without its padding and colon, and every value is the text's own string. Rows the text prints only in some
    /// cases (Mana, Royal Authority, fatigue and difficulty, the dual wield line, the bonuses) are in the frame only
    /// then. Sent only to a web client session, and only for the character that session plays.
    /// </summary>
    private void EmitWebSheet()
    {
        if (!UsurperRemake.Server.GmcpBridge.IsWebClientActive || !UsurperRemake.Server.GmcpBridge.IsSessionsOwnCharacter(currentPlayer)) return;
        var p = currentPlayer;
        object Row(string labelKey, string value, string? extra = null) => new { label = SheetLabel(Loc.Get(labelKey)), value, extra };

        var basic = new List<object>
        {
            Row("base.stat_name", p.DisplayName),
            Row("base.stat_class", $"{p.ClassName}"),
            Row("base.stat_race", GameConfig.GetLocalizedRaceName(p.Race)),
            Row("base.stat_sex", p.Sex == CharacterSex.Male ? Loc.Get("base.male") : Loc.Get("base.female")),
            Row("base.stat_age", $"{p.Age}"),
            Row("base.stat_height", Loc.Get("base.height_cm", p.Height)),
            Row("base.stat_weight", Loc.Get("base.weight_kg", p.Weight)),
        };

        long nextLevelXP = GameConfig.GetExperienceForLevel(p.Level + 1);
        long xpNeeded = nextLevelXP - p.Experience;

        var stats = new List<object>
        {
            Row("ui.stat_strength", $"{p.Strength}"), Row("ui.stat_defense", $"{p.Defence}"), Row("ui.stat_agility", $"{p.Agility}"),
            Row("ui.stat_dexterity", $"{p.Dexterity}"), Row("ui.stat_stamina", $"{p.Stamina}"), Row("ui.stat_wisdom", $"{p.Wisdom}"),
            Row("ui.stat_intelligence", $"{p.Intelligence}"), Row("ui.stat_charisma", $"{p.Charisma}"), Row("ui.stat_constitution", $"{p.Constitution}"),
        };
        var more = new List<object>();
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            var (fatigueLabel, _) = p.GetFatigueTier();
            if (string.IsNullOrEmpty(fatigueLabel)) fatigueLabel = Loc.Get("status.fatigue_normal");
            more.Add(Row("status.fatigue", fatigueLabel, $"({p.Fatigue}/100)"));
            more.Add(Row("status.difficulty", DifficultySystem.GetLocalizedName(p.Difficulty)));
        }

        string style = p.IsTwoHanding ? Loc.Get("base.style_two_handed")
            : p.IsDualWielding ? Loc.Get("base.style_dual_wield")
            : p.HasShieldEquipped ? Loc.Get("base.style_sword_board")
            : Loc.Get("base.style_one_handed");
        string? hands = p.IsTwoHanding || !p.IsDualWielding ? null
            : Loc.Get("base.style_dual_wield_hands", p.SwingWeapPow(offHand: false), p.SwingWeapPow(offHand: true));

        var slots = SheetSlots.Select(s =>
        {
            var item = p.GetEquipment(s.Slot);
            string? stats = item == null ? null : GetEquipmentStatSummary(item);
            string text = item != null ? ItemNames.Display(item)
                : s.Slot == EquipmentSlot.OffHand && p.GetEquipment(EquipmentSlot.MainHand)?.Handedness == WeaponHandedness.TwoHanded
                    ? Loc.Get("base.using_2h_weapon") : Loc.Get("ui.empty");
            return new
            {
                slot = s.Slot.ToString(),
                label = SheetLabel(Loc.Get(s.LabelKey)),
                item = text,
                stats = string.IsNullOrEmpty(stats) ? null : $"({stats})",
                empty = item == null,
            };
        }).ToList();

        // The totals as DisplayEquipmentTotals adds them up and prints them
        int totalWeapPow = 0, totalArmPow = 0;
        var sums = new long[11];
        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            var item = p.GetEquipment(slot);
            if (item == null) continue;
            totalWeapPow += item.WeaponPower;
            totalArmPow += item.ArmorClass + item.ShieldBonus;
            sums[0] += item.StrengthBonus; sums[1] += item.DexterityBonus; sums[2] += item.AgilityBonus; sums[3] += item.ConstitutionBonus;
            sums[4] += item.IntelligenceBonus; sums[5] += item.WisdomBonus; sums[6] += item.CharismaBonus; sums[7] += item.MaxHPBonus;
            sums[8] += item.MaxManaBonus; sums[9] += item.DefenceBonus; sums[10] += item.StaminaBonus;
        }
        string[] bonusLabels =
        {
            Loc.Get("ui.stat_str"), Loc.Get("ui.stat_dex"), Loc.Get("ui.stat_agi"), Loc.Get("ui.stat_con"), Loc.Get("ui.stat_int"),
            Loc.Get("ui.stat_wis"), Loc.Get("ui.stat_cha"), Loc.Get("base.bonus_maxhp"), Loc.Get("base.bonus_maxmp"),
            Loc.Get("ui.stat_def"), Loc.Get("ui.stat_sta"),
        };
        var bonuses = sums.Select((v, i) => (v, i)).Where(b => b.v != 0)
            .Select(b => new { label = bonusLabels[b.i], value = $"{(int)b.v:+#;-#;0}" }).ToList();

        UsurperRemake.Server.GmcpBridge.EmitWebClient("Client.Sheet", new
        {
            title = Loc.Get("base.character_status"),
            name = p.DisplayName,
            classId = p.Class.ToString(),
            basic = new { heading = Loc.Get("base.basic_information"), rows = basic, note = p.King ? Loc.Get("base.stat_royal_authority").Trim() : null },
            level = new
            {
                heading = Loc.Get("base.level_experience"),
                rows = new List<object>
                {
                    Row("base.stat_current_level", $"{p.Level}"),
                    new { label = Loc.Get("ui.experience"), value = $"{p.Experience:N0}", extra = (string?)null },
                    Row("base.stat_xp_next", $"{xpNeeded:N0}", Loc.Get("base.stat_xp_need_total", nextLevelXP).Trim()),
                },
                xp = p.Experience,
                xpNext = nextLevelXP,
            },
            combat = new
            {
                heading = Loc.Get("base.combat_statistics"),
                hp = new { label = Loc.Get("combat.bar_hp"), value = $"{p.HP}/{p.MaxHP}", now = p.HP, max = p.MaxHP },
                mana = p.MaxMana > 0 ? new { label = Loc.Get("ui.mana_label"), value = $"{p.Mana}/{p.MaxMana}", now = p.Mana, max = p.MaxMana } : null,
                stats,
                more,
            },
            equipment = new
            {
                heading = Loc.Get("base.equipment"),
                style = new { label = SheetLabel(Loc.Get("base.stat_combat_style")), value = style, extra = hands },
                slots,
            },
            totals = new
            {
                heading = SheetLabel(Loc.Get("base.equipment_totals")),
                rows = new List<object>
                {
                    Row("base.weapon_power", $"{totalWeapPow}"),
                    Row("inventory.item_armor_power", $"{totalArmPow}"),
                    Row("inventory.effective_armor", $"{p.ArmPow}")
                },
                bonusLabel = bonuses.Count > 0 ? SheetLabel(Loc.Get("base.bonuses")) : null,
                bonuses,
            },
        });
    }

    /// <summary>
    /// Display a single equipment slot for the status screen
    /// </summary>
    private void DisplayEquipmentSlot(EquipmentSlot slot)
    {
        var item = currentPlayer.GetEquipment(slot);

        if (item != null)
        {
            // Color based on rarity
            int nameColumn = terminal.Column;
            terminal.SetColor(GetEquipmentRarityColor(item.Rarity));
            terminal.Write(ItemNames.Display(item));

            // Show key stats (v1.2.5: wrapped under the name when the row is over 79)
            var stats = GetEquipmentStatSummary(item);
            if (!string.IsNullOrEmpty(stats))
                UIHelper.WriteTail(terminal, nameColumn, ("gray", $" ({stats})"));
            terminal.WriteLine("");
        }
        else
        {
            // Check if off-hand is empty because of a two-handed weapon
            if (slot == EquipmentSlot.OffHand)
            {
                var mainHand = currentPlayer.GetEquipment(EquipmentSlot.MainHand);
                if (mainHand?.Handedness == WeaponHandedness.TwoHanded)
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine(Loc.Get("base.using_2h_weapon"));
                    return;
                }
            }
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("ui.empty"));
        }
    }

    /// <summary>
    /// Get color based on equipment rarity
    /// </summary>
    private static string GetEquipmentRarityColor(EquipmentRarity rarity) => Equipment.ColorFor(rarity); // v1.1: shared table

    /// <summary>
    /// Get a short summary of equipment stats
    /// </summary>
    private static string GetEquipmentStatSummary(Equipment item)
    {
        var stats = new List<string>();

        if (item.WeaponPower > 0) stats.Add($"{Loc.Get("ui.stat_wp")}:{item.WeaponPower}");
        if (item.ArmorClass > 0) stats.Add($"{Loc.Get("ui.stat_ac")}:{item.ArmorClass}");
        EquipmentComparison.AddShieldStats(stats, item);
        if (item.DefenceBonus != 0) stats.Add($"{Loc.Get("ui.stat_def")}:{item.DefenceBonus:+#;-#;0}");
        if (item.StrengthBonus != 0) stats.Add($"{Loc.Get("ui.stat_str")}:{item.StrengthBonus:+#;-#;0}");
        if (item.DexterityBonus != 0) stats.Add($"{Loc.Get("ui.stat_dex")}:{item.DexterityBonus:+#;-#;0}");
        if (item.AgilityBonus != 0) stats.Add($"{Loc.Get("ui.stat_agi")}:{item.AgilityBonus:+#;-#;0}");
        if (item.ConstitutionBonus != 0) stats.Add($"{Loc.Get("ui.stat_con")}:{item.ConstitutionBonus:+#;-#;0}");
        if (item.IntelligenceBonus != 0) stats.Add($"{Loc.Get("ui.stat_int")}:{item.IntelligenceBonus:+#;-#;0}");
        if (item.WisdomBonus != 0) stats.Add($"{Loc.Get("ui.stat_wis")}:{item.WisdomBonus:+#;-#;0}");
        if (item.CharismaBonus != 0) stats.Add($"{Loc.Get("ui.stat_cha")}:{item.CharismaBonus:+#;-#;0}");
        if (item.MaxHPBonus != 0) stats.Add($"{Loc.Get("ui.stat_hp")}:{item.MaxHPBonus:+#;-#;0}");
        if (item.MaxManaBonus != 0) stats.Add($"{Loc.Get("ui.stat_mp")}:{item.MaxManaBonus:+#;-#;0}");
        if (item.StaminaBonus != 0) stats.Add($"{Loc.Get("ui.stat_sta")}:{item.StaminaBonus:+#;-#;0}");

        // Limit to 4 stats for concise display
        return string.Join(" ", stats.Take(4));
    }

    /// <summary>
    /// Display total equipment bonuses
    /// </summary>
    private void DisplayEquipmentTotals()
    {
        int totalWeapPow = 0, totalArmPow = 0;
        int totalStr = 0, totalDex = 0, totalAgi = 0, totalCon = 0, totalInt = 0, totalWis = 0, totalCha = 0;
        int totalMaxHP = 0, totalMaxMana = 0, totalDef = 0, totalSta = 0;

        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            var item = currentPlayer.GetEquipment(slot);
            if (item != null)
            {
                totalWeapPow += item.WeaponPower;
                totalArmPow += item.ArmorClass + item.ShieldBonus;
                totalStr += item.StrengthBonus;
                totalDex += item.DexterityBonus;
                totalAgi += item.AgilityBonus;
                totalCon += item.ConstitutionBonus;
                totalInt += item.IntelligenceBonus;
                totalWis += item.WisdomBonus;
                totalCha += item.CharismaBonus;
                totalMaxHP += item.MaxHPBonus;
                totalMaxMana += item.MaxManaBonus;
                totalDef += item.DefenceBonus;
                totalSta += item.StaminaBonus;
            }
        }

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("base.equipment_totals"));
        terminal.SetColor("white");
        terminal.Write("  " + Loc.Get("base.weapon_power"));
        terminal.SetColor("bright_red");
        terminal.WriteLine($"{totalWeapPow}");
        EquipmentComparison.WriteArmorTotals(terminal, totalArmPow, currentPlayer);

        // Only show stat bonuses if there are any
        bool hasStatBonuses = totalStr != 0 || totalDex != 0 || totalAgi != 0 || totalCon != 0 ||
                              totalInt != 0 || totalWis != 0 || totalCha != 0 ||
                              totalMaxHP != 0 || totalMaxMana != 0 || totalDef != 0 || totalSta != 0;
        if (hasStatBonuses)
        {
            terminal.SetColor("white");
            terminal.Write("  " + Loc.Get("base.bonuses") + " ");
            // v1.2.5: labels keyed; the row wraps before a bonus that would pass 79 columns.
            int used = 2 + Loc.Get("base.bonuses").Length + 1;
            bool rowStart = true;
            void Bonus(string color, string label, int value)
            {
                if (value == 0) return;
                // v1.2.5: the two spaces go between bonuses, not after the last, so a full row ends by 79
                string piece = $"{label} {value:+#;-#;0}";
                string gap = rowStart ? "" : "  ";
                if (used + gap.Length + piece.Length > 79)
                {
                    terminal.WriteLine("");
                    terminal.Write("    ");
                    used = 4;
                    gap = "";
                }
                terminal.SetColor(color);
                terminal.Write(gap + piece);
                used += gap.Length + piece.Length;
                rowStart = false;
            }
            Bonus("green", Loc.Get("ui.stat_str"), totalStr);
            Bonus("green", Loc.Get("ui.stat_dex"), totalDex);
            Bonus("green", Loc.Get("ui.stat_agi"), totalAgi);
            Bonus("green", Loc.Get("ui.stat_con"), totalCon);
            Bonus("cyan", Loc.Get("ui.stat_int"), totalInt);
            Bonus("cyan", Loc.Get("ui.stat_wis"), totalWis);
            Bonus("cyan", Loc.Get("ui.stat_cha"), totalCha);
            Bonus("red", Loc.Get("base.bonus_maxhp"), totalMaxHP);
            Bonus("blue", Loc.Get("base.bonus_maxmp"), totalMaxMana);
            Bonus("bright_cyan", Loc.Get("ui.stat_def"), totalDef);
            Bonus("yellow", Loc.Get("ui.stat_sta"), totalSta);
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Get location name for display
    /// </summary>
    // v0.61.2 (player report: "the locations when you move about aren't translated.
    // see stuff like 'Úton ide: Home.'"). Pre-fix this was a hardcoded English switch
    // that only covered 17 of the ~50 GameLocation enum values; everything else fell
    // through to `location.ToString()` which renders the bare enum name (e.g. "Home",
    // "MainStreet"). Even the 17 covered names were English literals, so non-English
    // players saw English location names interleaved with localized prefix text like
    // "Úton ide: Home" or "Heading to: Home" in their language. Now uses Loc.Get with
    // a `location.name.{enum_value}` key namespace; missing keys still fall back to
    // the enum name via Loc.Get's standard fallback chain.
    public static string GetLocationName(GameLocation location)
    {
        return Loc.Get($"location.name.{location}");
    }

    /// <summary>
    /// Get location key for navigation
    /// </summary>
    public static string GetLocationKey(GameLocation location)
    {
        return location switch
        {
            GameLocation.MainStreet => "M",
            GameLocation.TheInn => "I",
            GameLocation.DarkAlley => "D",
            GameLocation.Church => "C",
            GameLocation.WeaponShop => "W",
            GameLocation.ArmorShop => "A",
            GameLocation.Bank => "B",
            GameLocation.AuctionHouse => "K",
            GameLocation.Dungeons => "U",
            GameLocation.Castle => "S",
            GameLocation.Dormitory => "O",
            GameLocation.AnchorRoad => "R",
            GameLocation.Temple => "T",
            GameLocation.BobsBeer => "H",
            GameLocation.Healer => "E",
            GameLocation.MagicShop => "G",
            GameLocation.Master => "L",
            _ => "?"
        };
    }

    /// <summary>
    /// Add NPC to this location
    /// </summary>
    public virtual void AddNPC(NPC npc)
    {
        if (!LocationNPCs.Contains(npc))
        {
            LocationNPCs.Add(npc);
            // Don't override CurrentLocation here — it was already set correctly
            // by NPC.UpdateLocation() before this method is called.
            // Using LocationId.ToString().ToLower() produced broken names like "theinn".
        }
    }

    /// <summary>
    /// Remove NPC from this location
    /// </summary>
    public virtual void RemoveNPC(NPC npc)
    {
        LocationNPCs.Remove(npc);
    }

    /// <summary>
    /// Get location description for online system (Pascal compatible)
    /// </summary>
    public virtual string GetLocationDescription()
    {
        return LocationId switch
        {
            GameLocation.MainStreet => "Main street",
            GameLocation.TheInn => "Inn",
            GameLocation.DarkAlley => "outside the Shady Shops",
            GameLocation.Church => "Church",
            GameLocation.Dungeons => "Dungeons",
            GameLocation.WeaponShop => "Weapon shop",
            GameLocation.Master => "level master",
            GameLocation.MagicShop => "Magic shop",
            GameLocation.ArmorShop => "Armor shop",
            GameLocation.Bank => "Bank",
            GameLocation.Healer => "Healer",
            GameLocation.AuctionHouse => "Auction House",
            GameLocation.Dormitory => "Dormitory",
            GameLocation.AnchorRoad => "Anchor road",
            GameLocation.BobsBeer => "Bobs Beer",
            GameLocation.Castle => "Royal Castle",
            GameLocation.Prison => "Royal Prison",
            GameLocation.Temple => "Holy Temple",
            _ => Name
        };
    }

    // Convenience constructor for legacy classes that only provide name and skip description
    protected BaseLocation(GameLocation locationId, string name) : this(locationId, name, "")
    {
    }

    // Legacy constructor where parameters were (string name, GameLocation id)
    protected BaseLocation(string name, GameLocation locationId) : this(locationId, name, "")
    {
    }

    // Legacy constructor that passed only a name (defaults to NoWhere)
    protected BaseLocation(string name) : this(GameLocation.NoWhere, name, "")
    {
    }

    // Some pre-refactor code refers to LocationName instead of Name
    public string LocationName
    {
        get => Name;
        set => Name = value;
    }

    // ShortDescription used by some legacy locations
    public string ShortDescription { get; set; } = string.Empty;

    // Pascal fields expected by Prison/Temple legacy code
    public string LocationDescription { get; set; } = string.Empty;
    public HashSet<CharacterClass> AllowedClasses { get; set; } = new();
    public int LevelRequirement { get; set; } = 1;

    // Legacy single-parameter Enter wrapper
    public virtual async Task Enter(Character player)
    {
        await EnterLocation(player, TerminalEmulator.Instance ?? new TerminalEmulator());
    }

    // Legacy OnEnter hook – alias of DisplayLocation for now
    public virtual void OnEnter(Character player)
    {
        // For now simply display location header
        DisplayLocation();
    }

    // Allow derived locations to add menu options without maintaining their own list
    protected List<(string Key, string Text)> LegacyMenuOptions { get; } = new();

    public void AddMenuOption(string key, string text)
    {
        LegacyMenuOptions.Add((key, text));
    }

    // Stub for ShowLocationMenu used by some locations
    protected virtual void ShowLocationMenu()
    {
        // Basic menu display if terminal available
        if (terminal == null || LegacyMenuOptions.Count == 0) return;
        terminal.Clear();
        terminal.WriteLine(Loc.Get("base.legacy_menu_title", LocationName));
        foreach (var (Key, Text) in LegacyMenuOptions)
        {
            terminal.WriteLine($"({Key}) {Text}");
        }
    }

    // Expose CurrentPlayer as Player for legacy code while still maintaining Character
    public Player? CurrentPlayer { get; protected set; }

    // Legacy exit helper used by some derived locations
    protected virtual async Task Exit(Player player)
    {
        // Simply break out by returning
        await Task.CompletedTask;
    }

    // Parameterless constructor retained for serialization or manual instantiation
    protected BaseLocation()
    {
        LocationId = GameLocation.NoWhere;
        Name = string.Empty;
        Description = string.Empty;
    }

    // Legacy helper referenced by some shop locations
    protected void ExitLocation()
    {
        // simply break – actual navigation handled by LocationManager
    }

    /// <summary>
    /// An NPC with strong feelings about the player may approach them.
    /// Positive impression → friendly interaction (gift, info, compliment).
    /// Negative impression → confrontation (threat, warning).
    /// Tracked per-NPC to prevent spam (minimum 10 turns between approaches from same NPC).
    /// </summary>
    protected virtual async Task TryNPCApproach()
    {
        if (currentPlayer == null || terminal == null) return;

        var npcsHere = GetLiveNPCsAtLocation();
        if (npcsHere.Count == 0) return;

        var playerName = currentPlayer.Name2 ?? "";
        var turnCount = currentPlayer.TurnCount;

        // Find NPCs with strong impressions (|impression| > 0.5)
        // Prioritize story NPCs and companions
        var candidates = npcsHere
            .Where(npc => npc.IsAlive && !npc.IsDead && npc.Memory != null)
            .Select(npc => new
            {
                NPC = npc,
                Impression = npc.Memory.GetCharacterImpression(playerName),
                IsStory = npc.IsStoryNPC
            })
            .Where(c => Math.Abs(c.Impression) > 0.5f)
            .OrderByDescending(c => c.IsStory)           // Story NPCs first
            .ThenByDescending(c => Math.Abs(c.Impression)) // Strongest feelings first
            .ToList();

        if (candidates.Count == 0) return;

        // Check cooldown for each candidate
        foreach (var candidate in candidates)
        {
            var npcKey = candidate.NPC.Name2;
            if (_lastApproachedTurn.TryGetValue(npcKey, out var lastTurn))
            {
                if (turnCount - lastTurn < MinTurnsBetweenApproaches)
                    continue; // Too soon
            }

            // This NPC approaches!
            _lastApproachedTurn[npcKey] = turnCount;

            terminal.WriteLine("");
            if (!IsScreenReader)
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine("─────────────────────────────────────────");
            }

            if (candidate.Impression > 0.5f)
            {
                await ShowFriendlyApproach(candidate.NPC);
            }
            else
            {
                await ShowHostileApproach(candidate.NPC);
            }

            if (!IsScreenReader)
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine("─────────────────────────────────────────");
            }
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return; // Only one approach per turn
        }
    }

    private async Task ShowFriendlyApproach(NPC npc)
    {
        var random = _npcRandom;
        var approachType = random.Next(4);

        switch (approachType)
        {
            case 0: // Gift
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("base.npc_approaches", npc.Name2));
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.npc_gift_dialogue"));

                // Small gold gift based on NPC level
                var giftGold = (int)(npc.Level * (5 + random.Next(10)));
                currentPlayer.Gold += giftGold;
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("base.received_gold", giftGold));
                break;

            case 1: // Information
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("base.npc_catches_eye", npc.Name2));
                terminal.SetColor("white");
                var tips = new[]
                {
                    Loc.Get("base.tip_weapons"),
                    Loc.Get("base.tip_healer"),
                    Loc.Get("base.tip_training"),
                    Loc.Get("base.tip_temple"),
                    Loc.Get("base.tip_marketplace"),
                };
                terminal.WriteLine(tips[random.Next(tips.Length)]);
                break;

            case 2: // Compliment
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("base.npc_smiles", npc.Name2));
                terminal.SetColor("white");
                var compliments = new[]
                {
                    Loc.Get("base.compliment1"),
                    Loc.Get("base.compliment2"),
                    Loc.Get("base.compliment3"),
                    Loc.Get("base.compliment4"),
                };
                terminal.WriteLine(compliments[random.Next(compliments.Length)]);
                break;

            default: // Healing potion gift
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("base.npc_presses", npc.Name2));
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.npc_heal_dialogue"));

                var healAmount = Math.Min(currentPlayer.MaxHP / 5, currentPlayer.MaxHP - currentPlayer.HP);
                if (healAmount > 0)
                {
                    currentPlayer.HP += healAmount;
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("base.restored_hp", healAmount));
                }
                else
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("base.already_healthy"));
                }
                break;
        }

        await Task.CompletedTask;
    }

    private async Task ShowHostileApproach(NPC npc)
    {
        var random = _npcRandom;
        var approachType = random.Next(3);

        switch (approachType)
        {
            case 0: // Threat
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.npc_blocks_path", npc.Name2));
                terminal.SetColor("white");
                var threats = new[]
                {
                    Loc.Get("base.threat1"),
                    Loc.Get("base.threat2"),
                    Loc.Get("base.threat3"),
                };
                terminal.WriteLine(threats[random.Next(threats.Length)]);
                break;

            case 1: // Warning
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("base.npc_catches_arm", npc.Name2));
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.warning_talking"));
                break;

            default: // Cold shoulder with intimidation
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.npc_stares_down", npc.Name2));
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.hand_on_pommel"));
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.not_welcome"));
                break;
        }

        await Task.CompletedTask;
    }

    // ========== Online Mail System ==========

    /// <summary>
    /// Show the player's mailbox with interactive options.
    /// </summary>
    protected async Task ShowMailbox()
    {
        var backend = SaveSystem.Instance.Backend as SqlSaveBackend;
        if (backend == null) return;

        string username = currentPlayer.DisplayName.ToLower();
        // v1.2.4: read by the save key; the backend gives each row one owner (SqlSaveBackend.MailOwnedBy)
        string mailKey = UsurperRemake.BBS.DoorMode.OnlineUsername is { Length: > 0 } key ? key : username;
        int page = 0;
        const int pageSize = 10;

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("base.your_mailbox"), "bright_cyan");
            terminal.WriteLine("");

            int unread = backend.GetUnreadMailCount(mailKey);
            var inbox = await backend.GetMailInbox(mailKey, pageSize, page * pageSize);

            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.mail_unread", unread));
            if (!IsScreenReader)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(new string('─', 70));
            }

            if (inbox.Count == 0 && page == 0)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("base.mailbox_empty"));
            }
            else
            {
                terminal.SetColor("white");
                terminal.WriteLine(MailboxHeader());
                if (!IsScreenReader)
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine(new string('─', 70));
                }

                for (int i = 0; i < inbox.Count; i++)
                {
                    var msg = inbox[i];
                    string unreadMark = msg.IsRead ? " " : "*";
                    string dateStr = GameConfig.FormatShortDate(msg.CreatedAt, currentPlayer.DateFormatPreference);
                    string msgPreview = MailPreview(msg.Message);

                    terminal.SetColor(msg.IsRead ? "gray" : "white");
                    terminal.WriteLine(MailboxRow(unreadMark, i + 1, msg.FromPlayer, dateStr, msgPreview));
                }
            }

            terminal.WriteLine("");
            // v1.2.5: whole-word labels; a label that starts with its key letter shows as "[R]ead #" (English
            // unchanged), any other as "[R] Olvasás #". The key letters stay the typed commands.
            var bar = new[] { ("R", "base.mail_bar_read"), ("S", "base.mail_bar_send"), ("D", "base.mail_bar_delete"),
                              ("N", "base.mail_bar_next"), ("P", "base.mail_bar_prev"), ("Q", "base.mail_bar_quit") };
            for (int b = 0; b < bar.Length; b++)
            {
                var (letter, rest) = MenuKeyLabel(bar[b].Item1, Loc.Get(bar[b].Item2));
                terminal.SetColor("white");
                terminal.Write(b == 0 ? "[" : "  [");
                terminal.SetColor("bright_yellow");
                terminal.Write(letter);
                terminal.SetColor("white");
                terminal.Write($"]{rest}");
            }
            terminal.WriteLine("");
            terminal.Write("> ");
            terminal.SetColor("white");
            string input = (await terminal.ReadLineAsync()).Trim();

            if (string.IsNullOrEmpty(input) || input.ToUpper() == "Q")
                break;

            string cmd = input.ToUpper();

            if (cmd == "N")
            {
                if (inbox.Count >= pageSize) page++;
            }
            else if (cmd == "P")
            {
                if (page > 0) page--;
            }
            else if (cmd == "S")
            {
                await SendMail(backend, username);
            }
            else if (cmd.StartsWith("R") && cmd.Length > 1 && int.TryParse(cmd.Substring(1).Trim(), out int readIdx))
            {
                if (readIdx >= 1 && readIdx <= inbox.Count)
                    await ReadMail(backend, inbox[readIdx - 1]);
            }
            else if (cmd.StartsWith("D") && cmd.Length > 1 && int.TryParse(cmd.Substring(1).Trim(), out int delIdx))
            {
                if (delIdx >= 1 && delIdx <= inbox.Count)
                {
                    await backend.DeleteMessage(inbox[delIdx - 1].Id, mailKey);
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("base.mail_deleted"));
                    await Pacing.Wait(1000);
                }
            }
            else if (int.TryParse(cmd, out int directRead) && directRead >= 1 && directRead <= inbox.Count)
            {
                await ReadMail(backend, inbox[directRead - 1]);
            }
        }
    }

    /// <summary>The inbox preview of a message: 1.2.5 joins its lines with a space (a mail of several lines
    /// keeps its row on one line), then clips it to the 35-column field.</summary>
    internal static string MailPreview(string message)
    {
        string flat = string.Join(" ", message.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
        return flat.Length > 35 ? flat.Substring(0, 32) + "..." : flat;
    }

    /// <summary>v1.2.5: a menu key and its label for "[K]rest": a label that starts with the key letter is split
    /// after that letter ("Read #" gives R and "ead #"); any other keeps the key and gets a space ("Olvasás #"
    /// gives R and " Olvasás #").</summary>
    internal static (string Letter, string Tail) MenuKeyLabel(string key, string label) =>
        label.StartsWith(key, StringComparison.OrdinalIgnoreCase) ? (label.Substring(0, key.Length), label.Substring(key.Length)) : (key, " " + label);

    /// <summary>v1.2.5: the inbox column header in the player's language, each label in its row's field.</summary>
    internal static string MailboxHeader() =>
        $"{"#",-4} {Cell(Loc.Get("base.from_label"), 16)} {Cell(Loc.Get("base.col_date"), 12)} {Cell(Loc.Get("base.col_message"), 36)}";

    /// <summary>v1.2.5: a column label padded to its field, and clipped to it so the columns stay aligned.
    /// v1.3.8: measured in display columns, so a Chinese label stays in its field.</summary>
    internal static string Cell(string text, int width) =>
        TextWidth.PadRight(TextWidth.Truncate(text, width), width);

    /// <summary>A right-aligned column cell, measured in display columns.</summary>
    internal static string CellRight(string text, int width) =>
        TextWidth.PadLeft(TextWidth.Truncate(text, width), width);

    /// <summary>A cell that pads but keeps a longer value whole, for a name with a caller fallback.</summary>
    internal static string CellWhole(string text, int width) => TextWidth.PadRight(text, width);

    /// <summary>One inbox row; v1.2.4 clips the sender to its 16-column field so a long name keeps the row inside 79.
    /// v1.3.8: every field is padded by display columns, not characters.</summary>
    internal static string MailboxRow(string unreadMark, int number, string from, string date, string preview)
    {
        string sender = TextWidth.Truncate(from, 16);
        return $"{unreadMark}{number,-3} {TextWidth.PadRight(sender, 16)} " +
               $"{TextWidth.PadRight(TextWidth.Truncate(date, 12), 12)} " +
               $"{TextWidth.PadRight(TextWidth.Truncate(preview, 36), 36)}";
    }

    private async Task ReadMail(SqlSaveBackend backend, PlayerMessage msg)
    {
        terminal.ClearScreen();
        if (IsScreenReader)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("base.mail_message_from", msg.FromPlayer.ToUpper()));
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("base.mail_message_from_box", msg.FromPlayer.ToUpper()));
        }
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("base.mail_date", GameConfig.FormatDate(msg.CreatedAt, currentPlayer.DateFormatPreference, includeTime: true)));
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("base.mail_type", msg.MessageType));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(msg.Message);
        terminal.WriteLine("");

        // Mark as read (using existing MarkMessagesRead won't work for a single message,
        // but the message has been seen)
        terminal.SetColor("darkgray");
        await terminal.PressAnyKey();
    }

    private async Task SendMail(SqlSaveBackend backend, string senderUsername)
    {
        // Spam protection
        int sentToday = backend.GetMailsSentToday(senderUsername);
        if (sentToday >= 20)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.mail_daily_limit"));
            await Pacing.Wait(2000);
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("base.mail_send_to"));
        terminal.SetColor("white");
        string recipient = await terminal.ReadLineAsync();

        if (string.IsNullOrWhiteSpace(recipient)) return;

        // Resolve recipient (handles username or display name input)
        string? resolvedMailName = backend.ResolvePlayerDisplayName(recipient);
        if (resolvedMailName == null)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.mail_player_not_found", recipient));
            await Pacing.Wait(2000);
            return;
        }
        recipient = resolvedMailName;

        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("base.mail_message_prompt"));
        terminal.SetColor("white");
        string message = await terminal.ReadLineAsync();

        if (string.IsNullOrWhiteSpace(message)) return;
        if (message.Length > 200)
            message = message.Substring(0, 200);

        await backend.SendMessage(currentPlayer.DisplayName, recipient, "mail", message);

        // Real-time notification in MUD mode. v1.0.5: sessions are keyed by login
        // username and `recipient` is the character name, so this push never
        // delivered for anyone whose two names differ.
        string? recipientUser = backend.ResolvePlayerUsername(recipient);
        if (recipientUser != null)
            UsurperRemake.Server.MudServer.Instance?.SendToPlayerLocalized(recipientUser,
                lang => $"\u001b[35m  {Loc.GetIn(lang, "base.mail_push", currentPlayer.DisplayName, message)}\u001b[0m");

        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("base.mail_sent", recipient));
        await Pacing.Wait(1500);
    }

    // ========== Player Trading System ==========

    /// <summary>
    /// Show the player's trade packages menu.
    /// </summary>
    protected async Task ShowTradeMenu()
    {
        var backend = SaveSystem.Instance.Backend as SqlSaveBackend;
        if (backend == null) return;

        string username = currentPlayer.DisplayName.ToLower();

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("base.trade_packages"), "bright_cyan");
            terminal.WriteLine("");

            // Get incoming and sent offers
            var incoming = await backend.GetPendingTradeOffers(username);
            var sent = await backend.GetSentTradeOffers(username);

            // Show incoming
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("base.trade_incoming", incoming.Count));
            if (!IsScreenReader)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(new string('─', 65));
            }

            if (incoming.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.trade_no_pending"));
            }
            else
            {
                for (int i = 0; i < incoming.Count; i++)
                {
                    var offer = incoming[i];
                    string itemDesc = ParseTradeItems(offer.ItemsJson);
                    string goldStr = offer.Gold > 0 ? $"{offer.Gold:N0}g" : "";
                    string details = !string.IsNullOrEmpty(itemDesc) && !string.IsNullOrEmpty(goldStr)
                        ? $"{itemDesc} + {goldStr}" : $"{itemDesc}{goldStr}";
                    if (string.IsNullOrEmpty(details)) details = Loc.Get("base.trade_empty_package");

                    terminal.SetColor("white");
                    terminal.Write($"  {i + 1}. ");
                    terminal.SetColor("bright_green");
                    terminal.Write($"[{Loc.Get("base.new_label")}] ");
                    terminal.SetColor("white");
                    terminal.Write($"{Loc.Get("base.from_label")} {offer.FromDisplayName}: {details}");
                    if (!string.IsNullOrEmpty(offer.Message))
                    {
                        terminal.SetColor("gray");
                        terminal.Write($"  \"{offer.Message}\"");
                    }
                    terminal.WriteLine("");
                }
            }

            terminal.WriteLine("");

            // Show sent
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("base.trade_sent", sent.Count));
            if (!IsScreenReader)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(new string('─', 65));
            }

            if (sent.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.trade_no_outgoing"));
            }
            else
            {
                int offset = incoming.Count;
                for (int i = 0; i < sent.Count; i++)
                {
                    var offer = sent[i];
                    string itemDesc = ParseTradeItems(offer.ItemsJson);
                    string goldStr = offer.Gold > 0 ? $"{offer.Gold:N0}g" : "";
                    string details = !string.IsNullOrEmpty(itemDesc) && !string.IsNullOrEmpty(goldStr)
                        ? $"{itemDesc} + {goldStr}" : $"{itemDesc}{goldStr}";
                    if (string.IsNullOrEmpty(details)) details = Loc.Get("base.trade_empty_package");

                    terminal.SetColor("gray");
                    terminal.WriteLine($"  {offset + i + 1}. {Loc.Get("base.trade_sent_row", offer.ToDisplayName, details)}");
                }
            }

            terminal.WriteLine("");
            if (!IsScreenReader)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(new string('─', 65));
            }
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("base.trade_commands"));
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("A#");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.trade_accept"));
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("D#");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.trade_decline"));
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("S");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.trade_send_new"));
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("C#");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.trade_cancel_sent"));
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("Q");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.trade_quit"));
            terminal.WriteLine("");
            terminal.SetColor("gray");
            if (incoming.Count > 0)
                terminal.WriteLine(Loc.Get("base.trade_example"));
            terminal.Write("> ");
            terminal.SetColor("white");
            string input = (await terminal.ReadLineAsync()).Trim();

            if (string.IsNullOrEmpty(input) || input.ToUpper() == "Q")
                break;

            string cmd = input.ToUpper();

            if (cmd == "S")
            {
                await SendTradePackage(backend, username);
            }
            else if (cmd.StartsWith("A") && cmd.Length > 1 && int.TryParse(cmd.Substring(1).Trim(), out int acceptIdx))
            {
                if (acceptIdx >= 1 && acceptIdx <= incoming.Count)
                    await AcceptTradeOffer(backend, incoming[acceptIdx - 1]);
            }
            else if (cmd.StartsWith("D") && cmd.Length > 1 && int.TryParse(cmd.Substring(1).Trim(), out int declineIdx))
            {
                if (declineIdx >= 1 && declineIdx <= incoming.Count)
                    await DeclineTradeOffer(backend, incoming[declineIdx - 1]);
            }
            else if (cmd.StartsWith("C") && cmd.Length > 1 && int.TryParse(cmd.Substring(1).Trim(), out int cancelIdx))
            {
                int sentIdx = cancelIdx - incoming.Count;
                if (sentIdx >= 1 && sentIdx <= sent.Count)
                    await CancelTradeOffer(backend, sent[sentIdx - 1]);
            }
        }
    }

    private string ParseTradeItems(string itemsJson)
    {
        try
        {
            if (string.IsNullOrEmpty(itemsJson) || itemsJson == "[]") return "";
            var items = System.Text.Json.JsonSerializer.Deserialize<List<Dictionary<string, object>>>(itemsJson);
            if (items == null || items.Count == 0) return "";
            var names = items.Select(i => i.ContainsKey("name") ? i["name"]?.ToString() ?? "?" : "?");
            return string.Join(", ", names);
        }
        catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[ParseTradeItems] Failed to parse trade item JSON: {ex.Message}"); return "items"; }
    }

    /// <summary>1.3.22: the number of items in a trade package (0 for none or JSON that does not read).</summary>
    private static int TradeItemCount(string itemsJson)
    {
        if (string.IsNullOrEmpty(itemsJson) || itemsJson == "[]") return 0;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<UsurperRemake.Systems.InventoryItemData>>(
                itemsJson, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase })?.Count ?? 0;
        }
        catch { return 0; }
    }

    private async Task AcceptTradeOffer(SqlSaveBackend backend, TradeOffer offer)
    {
        // 1.3.22: refused before the offer is resolved when its items do not fit; the package stays pending
        if (!currentPlayer.HasPackRoom(TradeItemCount(offer.ItemsJson), out string packMsg))
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, packMsg);
            await Pacing.Wait(1500);
            return;
        }

        // Atomic compare-and-set FIRST so a concurrent cancel/decline/expire on
        // the same offer cannot both fire their gold/item movements (the gold-dupe
        // exploit reported on the live server: a Lv.9 alt accumulated 1.4B gold
        // at ratio 113000x earned). UpdateTradeOfferStatus only flips status
        // when it is currently "pending" and returns true on win.
        bool resolved = await backend.UpdateTradeOfferStatus(offer.Id, "accepted");
        if (!resolved)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.trade_already_resolved"));
            await Pacing.Wait(1500);
            return;
        }

        // Add gold to player (only after we own the resolution)
        if (offer.Gold > 0)
        {
            currentPlayer.Gold += offer.Gold;
        }

        // Add items to player inventory
        if (!string.IsNullOrEmpty(offer.ItemsJson) && offer.ItemsJson != "[]")
        {
            try
            {
                var items = System.Text.Json.JsonSerializer.Deserialize<List<UsurperRemake.Systems.InventoryItemData>>(
                    offer.ItemsJson, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
                if (items != null)
                {
                    foreach (var itemData in items)
                    {
                        // issue #111: reconstruct the full item (rarity, all stats, flags, LootEffects)
                        // via the shared converter instead of a 10-field subset that dropped most of it.
                        currentPlayer.Inventory.Add(itemData.ToItem());
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("TRADE", $"Failed to parse trade items: {ex.Message}");
            }
        }

        // v1.2.5: the sender reads these in their own language.
        string accepter = currentPlayer.DisplayName;
        await backend.SendMessageLocalized("System", offer.FromPlayer, "trade",
            lang => Loc.GetIn(lang, "base.trade_mail_accepted", accepter));
        UsurperRemake.Server.MudServer.Instance?.SendToPlayerLocalized(offer.FromPlayer,
            lang => $"\u001b[92m  {Loc.GetIn(lang, "base.trade_mail_accepted", accepter)}\u001b[0m");

        terminal.SetColor("bright_green");
        if (offer.Gold > 0)
            terminal.WriteLine(Loc.Get("base.trade_received_gold", $"{offer.Gold:N0}"));
        terminal.WriteLine(Loc.Get("base.trade_accepted"));
        await Pacing.Wait(1500);
    }

    private async Task DeclineTradeOffer(SqlSaveBackend backend, TradeOffer offer)
    {
        // Atomic compare-and-set: skip the gold/item return if the offer was
        // already resolved by a concurrent accept/cancel/expire (gold-dupe fix).
        bool resolved = await backend.UpdateTradeOfferStatus(offer.Id, "declined");
        if (!resolved)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.trade_already_resolved"));
            await Pacing.Wait(1500);
            return;
        }

        // Return gold to sender
        if (offer.Gold > 0)
        {
            await backend.AddGoldToPlayer(offer.FromPlayer, offer.Gold);
        }

        // Return items to sender's inventory in their save data
        if (!string.IsNullOrEmpty(offer.ItemsJson) && offer.ItemsJson != "[]")
        {
            await backend.AddItemsToPlayerSave(offer.FromPlayer, offer.ItemsJson);
        }

        bool hasItems = !string.IsNullOrEmpty(offer.ItemsJson) && offer.ItemsJson != "[]";
        // v1.2.5: the returned-package notice is in the sender's language (mail and live line).
        string decliner = currentPlayer.DisplayName;
        string ReturnMsg(string lang) =>
            Loc.GetIn(lang, hasItems ? "base.trade_mail_declined_items" : "base.trade_mail_declined_gold", decliner);

        await backend.SendMessageLocalized("System", offer.FromPlayer, "trade", ReturnMsg);
        UsurperRemake.Server.MudServer.Instance?.SendToPlayerLocalized(offer.FromPlayer,
            lang => $"\u001b[93m  {ReturnMsg(lang)}\u001b[0m");

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("base.trade_declined"));
        await Pacing.Wait(1500);
    }

    private async Task CancelTradeOffer(SqlSaveBackend backend, TradeOffer offer)
    {
        // 1.3.22: refused before the offer is resolved when its items do not fit back; the package stays pending
        if (!currentPlayer.HasPackRoom(TradeItemCount(offer.ItemsJson), out string packMsg))
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, packMsg);
            await Pacing.Wait(1500);
            return;
        }

        // Atomic compare-and-set: if a concurrent accept/decline/expire already
        // resolved this offer, abort BEFORE returning gold to ourselves. That is
        // exactly the gold-dupe race the player reported (cancel-while-accepting
        // returned gold to sender AND credited it to receiver).
        bool resolved = await backend.UpdateTradeOfferStatus(offer.Id, "cancelled");
        if (!resolved)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.trade_already_resolved"));
            await Pacing.Wait(1500);
            return;
        }

        // Return gold to sender (self)
        if (offer.Gold > 0)
        {
            currentPlayer.Gold += offer.Gold;
        }

        // Return items to sender (self) — parse from stored JSON
        if (!string.IsNullOrEmpty(offer.ItemsJson) && offer.ItemsJson != "[]")
        {
            try
            {
                var items = System.Text.Json.JsonSerializer.Deserialize<List<UsurperRemake.Systems.InventoryItemData>>(
                    offer.ItemsJson, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
                if (items != null)
                {
                    foreach (var itemData in items)
                    {
                        // issue #111: reconstruct the full item (rarity, all stats, flags, LootEffects)
                        // via the shared converter instead of a 10-field subset that dropped most of it.
                        currentPlayer.Inventory.Add(itemData.ToItem());
                    }
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("base.trade_items_returned", items.Count));
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("TRADE", $"Failed to return cancelled trade items: {ex.Message}");
            }
        }

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("base.trade_cancelled"));
        await Pacing.Wait(1500);
    }

    private async Task SendTradePackage(SqlSaveBackend backend, string senderUsername)
    {
        // Check max outgoing
        int sentCount = backend.GetSentTradeOfferCount(senderUsername);
        if (sentCount >= 10)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.trade_too_many"));
            await Pacing.Wait(2000);
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("base.send_to_prompt"));
        terminal.SetColor("white");
        string recipient = await terminal.ReadLineAsync();

        if (string.IsNullOrWhiteSpace(recipient)) return;

        // Resolve recipient display name (handles username or display name input)
        string? resolvedName = backend.ResolvePlayerDisplayName(recipient);
        if (resolvedName == null)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.player_not_found", recipient));
            await Pacing.Wait(2000);
            return;
        }
        recipient = resolvedName;

        // Block self-trading
        if (recipient.Equals(currentPlayer.DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.trade_no_self"));
            await Pacing.Wait(1500);
            return;
        }

        // Select items from inventory
        var selectedItems = new List<Item>();
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("base.trade_select_items"));

        if (currentPlayer.Inventory.Count > 0)
        {
            for (int round = 0; round < 5; round++)
            {
                terminal.WriteLine("");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.trade_your_inventory"));
                var available = currentPlayer.Inventory.Where(i => !selectedItems.Contains(i)).ToList();
                for (int i = 0; i < available.Count; i++)
                {
                    terminal.WriteLine($"  {i + 1}. {Loc.Get("base.trade_item_value", available[i].Name, available[i].Value.ToString("N0"))}");
                }

                if (selectedItems.Count > 0)
                {
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("base.trade_selected", string.Join(", ", selectedItems.Select(i => i.Name))));
                }

                terminal.SetColor("cyan");
                terminal.Write(Loc.Get("base.trade_add_item"));
                terminal.SetColor("white");
                string itemInput = await terminal.ReadLineAsync();

                if (!int.TryParse(itemInput, out int itemIdx) || itemIdx == 0) break;
                if (itemIdx >= 1 && itemIdx <= available.Count)
                {
                    selectedItems.Add(available[itemIdx - 1]);
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("base.trade_added", available[itemIdx - 1].Name));
                }
            }
        }

        // Enter gold amount
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("base.trade_gold_prompt", currentPlayer.Gold.ToString("N0")));
        terminal.SetColor("white");
        string goldInput = await terminal.ReadLineAsync();
        long goldAmount = 0;
        if (long.TryParse(goldInput, out long parsed) && parsed > 0)
        {
            goldAmount = Math.Min(parsed, currentPlayer.Gold);
        }

        // Must send something
        if (selectedItems.Count == 0 && goldAmount == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.trade_empty"));
            await Pacing.Wait(1500);
            return;
        }

        // Optional note
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("base.trade_note"));
        terminal.SetColor("white");
        string note = await terminal.ReadLineAsync();
        if (note?.Length > 100) note = note.Substring(0, 100);

        // Confirm
        terminal.WriteLine("");
        terminal.SetColor("yellow");
        terminal.Write(Loc.Get("base.trade_send_prefix"));
        if (selectedItems.Count > 0)
            terminal.Write(Loc.Get("base.trade_items_count", selectedItems.Count));
        if (goldAmount > 0)
            terminal.Write(Loc.Get("base.trade_gold_amount", goldAmount.ToString("N0")));
        terminal.Write(Loc.Get("base.trade_to_confirm", recipient));
        terminal.SetColor("white");
        if (!await terminal.AskYesNoAsync(""))
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.cancelled"));
            await Pacing.Wait(1000);
            return;
        }

        // Remove items from inventory
        foreach (var item in selectedItems)
        {
            currentPlayer.Inventory.Remove(item);
        }

        // Deduct gold
        if (goldAmount > 0)
        {
            currentPlayer.Gold -= goldAmount;
        }

        // Serialize items
        string itemsJson = "[]";
        if (selectedItems.Count > 0)
        {
            // issue #111: carry each item exactly as it is (all stats, rarity, flags, LootEffects)
            // via the shared full conversion, not a hand-built subset that dropped most fields.
            var itemDataList = selectedItems.Select(UsurperRemake.Systems.InventoryItemData.FromItem).ToList();
            itemsJson = System.Text.Json.JsonSerializer.Serialize(itemDataList,
                new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
        }

        await backend.CreateTradeOffer(senderUsername, recipient.ToLower(), itemsJson, goldAmount, note ?? "");
        // v1.2.5: the recipient reads the notice in their own language; /trade stays as typed.
        string packer = currentPlayer.DisplayName;
        await backend.SendMessageLocalized(packer, recipient, "trade",
            lang => Loc.GetIn(lang, "base.trade_mail_sent", packer, "/trade"));

        // Real-time notification in MUD mode
        UsurperRemake.Server.MudServer.Instance?.SendToPlayerLocalized(recipient,
            lang => $"\u001b[93m  {Loc.GetIn(lang, "base.trade_mail_sent", packer, "/trade")}\u001b[0m");

        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("base.trade_package_sent", recipient));
        await Pacing.Wait(1500);
    }

    // ========== Player Bounty System ==========

    /// <summary>v1.2.5: the bounty board column header in the player's language, each label in its field.</summary>
    internal static string BountyHeader() =>
        $"  {"#",-4} {Cell(Loc.Get("base.quest_target"), 20)} {Cell(Loc.Get("anchor_road.bounty_col_bounty"), 15)} {Cell(Loc.Get("base.col_posted_by"), 20)}";

    /// <summary>v1.2.5: a bounty board amount, "N gold" in the player's language, in the 15-column Bounty field
    /// (wider for an amount that needs it) and one space. The names beside it are clipped to their 20-column fields.</summary>
    internal static string BountyAmountCell(long amount) => TextWidth.PadRight(Loc.Get("anchor_road.gold_amount", amount.ToString("N0")), 15) + " ";

    /// <summary>v1.2.5: the Posted By field, 20 columns, less when a very large amount leaves less room in 79.</summary>
    internal static int BountyPlacedByWidth(string amountCell) => Math.Min(20, MaxRowWidth - (2 + 5 + 21) - TextWidth.Width(amountCell));

    private const int MaxRowWidth = 79;

    protected async Task ShowBountyMenu()
    {
        var backend = SaveSystem.Instance.Backend as SqlSaveBackend;
        if (backend == null) return;

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("base.bounty_board"), "bright_red");
            terminal.WriteLine("");

            var bounties = await backend.GetActiveBounties(20);
            if (bounties.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.bounty_empty"));
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(BountyHeader());
                if (!IsScreenReader)
                    terminal.WriteLine("  " + new string('─', 60));

                for (int i = 0; i < bounties.Count; i++)
                {
                    var b = bounties[i];
                    terminal.SetColor("bright_yellow");
                    terminal.Write($"  {i + 1,-4} ");
                    terminal.SetColor("white");
                    terminal.Write($"{Cell(b.TargetPlayer, 20)} ");
                    terminal.SetColor("bright_green");
                    string amountCell = BountyAmountCell(b.Amount);
                    terminal.Write(amountCell);
                    terminal.SetColor("gray");
                    terminal.WriteLine(Cell(b.PlacedBy, BountyPlacedByWidth(amountCell)));
                }
            }

            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("P");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.bounty_place_menu"));
            terminal.SetColor("bright_yellow");
            terminal.Write("M");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.bounty_my_menu"));
            terminal.SetColor("bright_yellow");
            terminal.Write("Q");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.bounty_back_menu"));
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.bounty_choice"));
            string input = (await terminal.ReadLineAsync())?.Trim().ToUpper() ?? "";

            if (input == "Q" || input == "") break;

            if (input == "P")
            {
                await PlaceBounty(backend);
            }
            else if (input == "M")
            {
                await ShowMyBounties(backend);
            }
        }
    }

    private async Task PlaceBounty(SqlSaveBackend backend)
    {
        string username = currentPlayer.DisplayName.ToLower();

        // Check bounty limit (max 3 active per player)
        int activeCount = backend.GetActiveBountyCount(username);
        if (activeCount >= 3)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.bounty_max"));
            await Pacing.Wait(2000);
            return;
        }

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.bounty_target_prompt"));
        string target = (await terminal.ReadLineAsync())?.Trim() ?? "";
        if (string.IsNullOrEmpty(target)) return;

        if (target.ToLower() == username)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.bounty_no_self"));
            await Pacing.Wait(1500);
            return;
        }

        // Verify target exists
        var allPlayers = await backend.GetAllPlayerSummaries();
        var targetPlayer = allPlayers.FirstOrDefault(p => p.DisplayName.Equals(target, StringComparison.OrdinalIgnoreCase));
        if (targetPlayer == null)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.bounty_not_found"));
            await Pacing.Wait(1500);
            return;
        }

        long minBounty = 500;
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.bounty_amount_prompt", minBounty.ToString("N0"), currentPlayer.Gold.ToString("N0")));
        string amountStr = (await terminal.ReadLineAsync())?.Trim() ?? "";
        if (!long.TryParse(amountStr, out long amount) || amount < minBounty)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.bounty_min_amount", minBounty.ToString("N0")));
            await Pacing.Wait(1500);
            return;
        }

        if (amount > currentPlayer.Gold)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.bounty_not_enough"));
            await Pacing.Wait(1500);
            return;
        }

        currentPlayer.Gold -= amount;
        await backend.PlaceBounty(username, target.ToLower(), amount);
        // v1.2.5: the target reads the notice in their own language; the news line is the poster's.
        string bountyGold = amount.ToString("N0");
        await backend.SendMessageLocalized(currentPlayer.DisplayName, target, "bounty",
            lang => Loc.GetIn(lang, "base.bounty_mail_placed", bountyGold));
        UsurperRemake.Server.MudServer.Instance?.SendToPlayerLocalized(target,
            lang => $"\u001b[91m  {Loc.GetIn(lang, "base.bounty_mail_placed", bountyGold)}\u001b[0m");

        if (UsurperRemake.Systems.OnlineStateManager.IsActive)
            _ = UsurperRemake.Systems.OnlineStateManager.Instance!.AddNews(Loc.Get("base.bounty_news", currentPlayer.DisplayName, bountyGold, targetPlayer.DisplayName), "bounty");

        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("base.bounty_placed", amount.ToString("N0"), targetPlayer.DisplayName));
        await Pacing.Wait(2000);
    }

    private async Task ShowMyBounties(SqlSaveBackend backend)
    {
        string username = currentPlayer.DisplayName.ToLower();
        var myBounties = await backend.GetActiveBounties(50);
        var placed = myBounties.Where(b => b.PlacedBy.Equals(username, StringComparison.OrdinalIgnoreCase)).ToList();
        var onMe = await backend.GetBountiesOnPlayer(username);

        terminal.ClearScreen();
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("base.bounty_placed_header"));
        if (placed.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.bounty_none"));
        }
        else
        {
            foreach (var b in placed)
            {
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.bounty_target_entry", b.TargetPlayer, b.Amount.ToString("N0")));
            }
        }

        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("base.bounty_on_you_header"));
        if (onMe.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.bounty_clean"));
        }
        else
        {
            long total = onMe.Sum(b => b.Amount);
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.bounty_total", onMe.Count, total.ToString("N0")));
            foreach (var b in onMe)
            {
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.bounty_entry", b.Amount.ToString("N0"), b.PlacedBy));
            }
        }

        await terminal.PressAnyKey();
    }

    // ========== Auction House System ==========

    protected async Task ShowAuctionMenu()
    {
        var backend = SaveSystem.Instance.Backend as SqlSaveBackend;
        if (backend == null) return;

        // Clean up expired listings on entry
        await backend.CleanupExpiredAuctions();

        while (true)
        {
            terminal.ClearScreen();

            // Header
            WriteBoxHeader(Loc.Get("base.auction_house"), "bright_cyan");
            terminal.WriteLine("");

            // Get listing count for atmospheric text
            var listings = await backend.GetActiveAuctionListings(50);
            int totalListings = listings.Count;

            // Atmospheric description
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.auction_hall_desc"));
            terminal.WriteLine(Loc.Get("base.auction_hall_desc2"));
            terminal.Write(Loc.Get("base.auction_hall_desc3"));
            if (totalListings > 10)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.auction_busy"));
            }
            else if (totalListings > 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.auction_moderate"));
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.auction_quiet"));
            }
            terminal.WriteLine("");

            // Auctioneer flavor
            terminal.SetColor("yellow");
            terminal.Write(Loc.Get("base.auction_grimjaw"));
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("base.auction_grimjaw_desc"));
            if (totalListings == 0)
            {
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("base.auction_yawns"));
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("base.auction_slow_day"));
            }
            else if (totalListings < 5)
            {
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("base.auction_few_things"));
            }
            else
            {
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("base.auction_plenty"));
            }
            terminal.WriteLine("");

            // Listing summary
            if (totalListings > 0)
            {
                long totalValue = 0;
                foreach (var l in listings) totalValue += l.Price;
                terminal.SetColor("cyan");
                terminal.Write(Loc.Get("base.auction_listings"));
                terminal.SetColor("white");
                terminal.Write($"{totalListings}");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("base.auction_total_value"));
                terminal.SetColor("bright_yellow");
                terminal.WriteLine($"{totalValue:N0} {GameConfig.MoneyType}");
                terminal.WriteLine("");
            }

            // Show NPCs present at the Auction House
            var npcsHere = (NPCSpawnSystem.Instance.ActiveNPCs ?? new List<NPC>())
                .Where(npc => npc.IsAlive && !npc.IsDead &&
                       npc.CurrentLocation?.Equals("Auction House", StringComparison.OrdinalIgnoreCase) == true)
                .ToList();

            if (npcsHere.Count > 0)
            {
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("base.auction_people"));
                for (int i = 0; i < npcsHere.Count && i < 8; i++)
                {
                    if (i > 0) terminal.Write(", ");
                    terminal.SetColor("cyan");
                    terminal.Write(npcsHere[i].Name2);
                }
                if (npcsHere.Count > 8)
                {
                    terminal.SetColor("gray");
                    terminal.Write(Loc.Get("base.auction_and_others", npcsHere.Count - 8));
                }
                terminal.SetColor("gray");
                terminal.WriteLine("");
                terminal.WriteLine("");
            }

            // Menu
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("base.auction_what_do"));
            terminal.WriteLine("");

            // Row 1
            terminal.SetColor("darkgray");
            terminal.Write(" [");
            terminal.SetColor("bright_yellow");
            terminal.Write("B");
            terminal.SetColor("darkgray");
            terminal.Write("]");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.auction_browse"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("S");
            terminal.SetColor("darkgray");
            terminal.Write("]");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.auction_sell"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("M");
            terminal.SetColor("darkgray");
            terminal.Write("]");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("base.auction_my_listings"));

            // Row 2
            terminal.SetColor("darkgray");
            terminal.Write(" [");
            terminal.SetColor("bright_yellow");
            terminal.Write("R");
            terminal.SetColor("darkgray");
            terminal.Write("]");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.auction_return"));

            if (npcsHere.Count > 0)
            {
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("0");
                terminal.SetColor("darkgray");
                terminal.Write("]");
                terminal.SetColor("white");
                terminal.Write(Loc.Get("base.auction_talk", npcsHere.Count));
            }
            terminal.WriteLine("");
            terminal.WriteLine("");

            // Status line
            ShowStatusLine();

            terminal.SetColor("bright_white");
            string input = await GetChoice();
            input = input?.Trim().ToUpper() ?? "";

            if (input == "R" || input == "Q" || input == "") break;

            switch (input)
            {
                case "B": await BrowseAuctions(backend); break;
                case "S": await SellOnAuction(backend); break;
                case "M": await ShowMyAuctions(backend); break;
                case "0":
                    await TalkToNPCAtLocation("Auction House");
                    break;
                default:
                    // Try global commands (inventory, help, etc.)
                    var (handled, shouldExit) = await TryProcessGlobalCommand(input);
                    if (shouldExit) return;
                    break;
            }
        }
    }

    /// <summary>
    /// Talk to NPCs at a specific location string (for inline sub-menus like the online Auction House)
    /// </summary>
    private async Task TalkToNPCAtLocation(string locationString)
    {
        var npcsHere = (NPCSpawnSystem.Instance.ActiveNPCs ?? new List<NPC>())
            .Where(npc => npc.IsAlive && !npc.IsDead &&
                   npc.CurrentLocation?.Equals(locationString, StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        if (npcsHere.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.no_one_to_talk"));
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("base.people_nearby"), "bright_cyan");
        terminal.WriteLine("");

        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("base.who_talk_to")}");
        terminal.WriteLine("");

        for (int i = 0; i < npcsHere.Count; i++)
        {
            var npc = npcsHere[i];
            int relationLevel = RelationshipSystem.GetRelationshipStatus(currentPlayer, npc);
            var (relationColor, relationText, relationSymbol) = GetRelationshipDisplayInfo(relationLevel);

            terminal.SetColor("white");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write($"{i + 1}");
            terminal.SetColor("white");
            terminal.Write("] ");
            terminal.SetColor(relationColor);
            terminal.Write($"{npc.Name2}");
            terminal.SetColor("gray");
            terminal.Write($" - {Loc.Get("ui.level")} {npc.Level} {npc.ClassName}");
            terminal.Write(" [");
            terminal.SetColor(relationColor);
            terminal.Write(relationText);
            if (!string.IsNullOrEmpty(relationSymbol))
            {
                terminal.Write($" {relationSymbol}");
            }
            terminal.SetColor("gray");
            terminal.WriteLine("]");
        }

        terminal.SetColor("white");
        terminal.Write("\n  [");
        terminal.SetColor("bright_yellow");
        terminal.Write("0");
        terminal.SetColor("white");
        terminal.WriteLine($"] {Loc.Get("base.cancel")}");
        terminal.SetColor("white");
        string choice = await terminal.GetInput($"\n  {Loc.Get("base.talk_to_prompt")} ");
        if (!int.TryParse(choice, out int idx) || idx < 1 || idx > npcsHere.Count) return;

        await InteractWithNPC(npcsHere[idx - 1]);
    }

    private async Task BrowseAuctions(SqlSaveBackend backend)
    {
        var listings = await backend.GetActiveAuctionListings(50);
        if (listings.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.auction_no_items"));
            await Pacing.Wait(2000);
            return;
        }

        // Deserialize all items upfront for stats display
        var items = new Item?[listings.Count];
        for (int i = 0; i < listings.Count; i++)
        {
            try { items[i] = ItemJson.ReadStore(listings[i].ItemJson); ItemLimits.Heal(items[i], "auction"); }
            catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[BrowseAuctions] Failed to deserialize auction item: {ex.Message}"); items[i] = null; }
        }

        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        if (IsScreenReader)
            terminal.WriteLine(Loc.Get("base.auction_listings_header"));
        else
            terminal.WriteLine(Loc.Get("base.auction_listings_header_box"));
        terminal.SetColor("darkgray");
        terminal.WriteLine(AuctionListHeader());
        if (!IsScreenReader)
            terminal.WriteLine("  " + new string('─', 74));

        string username = currentPlayer.DisplayName.ToLower();
        for (int i = 0; i < listings.Count; i++)
        {
            var l = listings[i];
            var item = items[i];
            bool isMine = l.Seller.Equals(username, StringComparison.OrdinalIgnoreCase);
            var timeLeft = l.ExpiresAt - DateTime.UtcNow;
            string expires = timeLeft.TotalHours > 1 ? $"{timeLeft.TotalHours:F0}h" : $"{timeLeft.TotalMinutes:F0}m";

            // Build compact stats string from item data
            string stats = GetItemStatsCompact(item);

            terminal.SetColor("bright_yellow");
            terminal.Write($"  {i + 1,-4} ");
            terminal.SetColor("white");
            terminal.Write(TextWidth.PadRight(Truncate(l.ItemName, AuctionItemWidth - 1), AuctionItemWidth) + " ");   // v1.2.5: 22 + one gap, so the row fits 79
            terminal.SetColor("cyan");
            terminal.Write(TextWidth.PadRight(stats, 16) + " ");
            terminal.SetColor("bright_green");
            terminal.Write(TextWidth.PadLeft($"{l.Price:N0}g", 10));
            terminal.Write(" ");
            terminal.SetColor(isMine ? "cyan" : "gray");
            terminal.Write(TextWidth.PadRight(Truncate(l.Seller, AuctionSellerWidth - 1), AuctionSellerWidth) + " ");
            terminal.SetColor("darkgray");
            terminal.WriteLine(expires);
        }

        terminal.SetColor("darkgray");
        terminal.WriteLine(Loc.Get("base.auction_inspect"));
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.auction_choice"));
        string input = (await terminal.ReadLineAsync())?.Trim() ?? "";
        if (!int.TryParse(input, out int choice) || choice < 1 || choice > listings.Count) return;

        var listing = listings[choice - 1];
        var selectedItem = items[choice - 1];

        // Show full item details before purchase
        await ShowAuctionItemDetails(listing, selectedItem, username, backend);
    }

    private static string Truncate(string s, int maxLen)
    {
        if (TextWidth.Width(s) <= maxLen) return s;
        return TextWidth.Truncate(s, Math.Max(0, maxLen - 3)) + "...";
    }

    private static string GetItemStatsCompact(Item? item)
    {
        if (item == null) return "???";

        var parts = new List<string>();
        if (item.Attack > 0) parts.Add($"A:{item.Attack}");
        if (item.Armor > 0) parts.Add($"D:{item.Armor}");
        if (item.HP > 0) parts.Add($"HP:{item.HP}");
        if (item.Strength > 0) parts.Add($"S:{item.Strength}");
        if (item.Defence > 0) parts.Add($"Df:{item.Defence}");
        if (item.Mana > 0) parts.Add($"M:{item.Mana}");

        if (parts.Count == 0)
        {
            // Consumable/misc items
            string typeName = GetItemTypeName(item.Type);
            return typeName;
        }

        return string.Join(" ", parts);
    }

    internal static string GetItemTypeName(ObjType type)
    {
        // v1.2.5: the type names are keys, shown in the player's language
        string id = type switch
        {
            ObjType.Weapon => "weapon",
            ObjType.Head => "helm",
            ObjType.Body => "armor",
            ObjType.Arms => "arms",
            ObjType.Hands => "gloves",
            ObjType.Fingers => "ring",
            ObjType.Legs => "legs",
            ObjType.Feet => "boots",
            ObjType.Waist => "belt",
            ObjType.Neck => "necklace",
            ObjType.Face => "face",
            ObjType.Shield => "shield",
            ObjType.Abody => "cloak",
            ObjType.Food => "food",
            ObjType.Drink => "drink",
            ObjType.Magic => "magic",
            ObjType.Potion => "potion",
            _ => "item"
        };
        return Loc.Get("base.item_type_" + id);
    }

    private async Task ShowAuctionItemDetails(AuctionListing listing, Item? item, string username, SqlSaveBackend backend)
    {
        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        if (IsScreenReader)
            terminal.WriteLine(Loc.Get("base.auction_item_header"));
        else
            terminal.WriteLine(Loc.Get("base.auction_item_header_box"));
        terminal.SetColor("white");
        terminal.WriteLine($"\n  {listing.ItemName}");

        if (item != null)
        {
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("base.auction_type", GetItemTypeName(item.Type), item.Value.ToString("N0")));

            // Stat bonuses
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("");
            var statLines = new List<(string label, int value)>();
            // v1.2.5: the labels are keys, shown in the player's language
            if (item.Attack != 0) statLines.Add((Loc.Get("ui.stat_attack"), item.Attack));
            if (item.Armor != 0) statLines.Add((Loc.Get("dungeon.armor_label"), item.Armor));
            if (item.HP != 0) statLines.Add((Loc.Get("ui.stat_hp"), item.HP));
            if (item.Strength != 0) statLines.Add((Loc.Get("ui.stat_strength"), item.Strength));
            if (item.Defence != 0) statLines.Add((Loc.Get("combat.status_defence_label"), item.Defence));
            if (item.Stamina != 0) statLines.Add((Loc.Get("ui.stat_stamina"), item.Stamina));
            if (item.Agility != 0) statLines.Add((Loc.Get("ui.stat_agility"), item.Agility));
            if (item.Dexterity != 0) statLines.Add((Loc.Get("ui.stat_dexterity"), item.Dexterity));
            if (item.Wisdom != 0) statLines.Add((Loc.Get("ui.stat_wisdom"), item.Wisdom));
            if (item.Charisma != 0) statLines.Add((Loc.Get("ui.stat_charisma"), item.Charisma));
            if (item.Mana != 0) statLines.Add((Loc.Get("ui.stat_mana"), item.Mana));

            if (statLines.Count > 0)
            {
                foreach (var (label, value) in statLines)
                {
                    terminal.SetColor(value > 0 ? "bright_green" : "red");
                    terminal.WriteLine($"  {label,-12} {(value > 0 ? "+" : "")}{value}");
                }
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.auction_no_stats"));
            }

            // Requirements and flags
            terminal.SetColor("darkgray");
            terminal.WriteLine("");
            if (item.MinLevel > 0)
                terminal.WriteLine(Loc.Get("base.auction_requires_level", item.MinLevel));
            if (item.StrengthNeeded > 0)
                terminal.WriteLine(Loc.Get("base.auction_requires_str", item.StrengthNeeded));
            if (item.RequiresGood || item.OnlyForGood)
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("base.auction_req_good"));
            }
            if (item.RequiresEvil || item.OnlyForEvil)
            {
                terminal.SetColor("bright_red");
                terminal.WriteLine(Loc.Get("base.auction_req_evil"));
            }
            if (item.Cursed || item.IsCursed)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.auction_cursed"));
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.auction_unavailable"));
        }

        // Sale info
        terminal.SetColor("darkgray");
        terminal.WriteLine("");
        var timeLeft = listing.ExpiresAt - DateTime.UtcNow;
        string expires = timeLeft.TotalHours > 1
            ? Loc.Get("base.auction_hours", $"{timeLeft.TotalHours:F0}")
            : Loc.Get("base.auction_minutes", $"{timeLeft.TotalMinutes:F0}");
        terminal.WriteLine($"  {Loc.Get("base.auction_seller_expires", listing.Seller, expires)}");

        terminal.SetColor("bright_green");
        terminal.WriteLine($"\n  {Loc.Get("base.auction_price_gold", listing.Price.ToString("N0"))}");
        terminal.SetColor("darkgray");
        terminal.WriteLine($"  {Loc.Get("base.auction_your_gold", currentPlayer.Gold.ToString("N0"))}");

        // Purchase flow
        bool isMine = listing.Seller.Equals(username, StringComparison.OrdinalIgnoreCase);
        if (isMine)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("base.auction_your_listing"));
            await terminal.PressAnyKey(Loc.Get("base.auction_press_enter"));
            return;
        }

        // Check level requirement (both stored MinLevel and power-based floor)
        if (item != null)
        {
            int powerLevel = Math.Max(item.Attack, item.Armor);
            int requiredLevel = item.MinLevel;
            if (powerLevel > 15)
                requiredLevel = Math.Max(requiredLevel, Math.Min(100, powerLevel / 10));
            if (currentPlayer.Level < requiredLevel)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.auction_req_level", requiredLevel, currentPlayer.Level));
                await terminal.PressAnyKey(Loc.Get("base.auction_press_enter"));
                return;
            }
        }

        if (currentPlayer.Gold < listing.Price)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_need_more", (listing.Price - currentPlayer.Gold).ToString("N0")));
            await terminal.PressAnyKey(Loc.Get("base.auction_press_enter"));
            return;
        }

        // 1.3.22: refused before the listing is bought when the pack has no room
        if (!currentPlayer.HasPackRoom(1, out string packMsg))
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, packMsg);
            await terminal.PressAnyKey(Loc.Get("base.auction_press_enter"));
            return;
        }

        terminal.SetColor("yellow");
        terminal.Write(Loc.Get("base.auction_buy_confirm", listing.Price.ToString("N0")));
        if (!await terminal.AskYesNoAsync("")) return;

        bool success = await backend.BuyAuctionListing(listing.Id, username);
        if (!success)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_already_sold"));
            await Pacing.Wait(1500);
            return;
        }

        // v0.57.1 — deserialize FIRST, before deducting gold or marking the buyer's side of the
        // transaction complete. If the JSON is corrupt, refund by unmarking the auction and
        // returning early, so the buyer doesn't pay for an item they never receive.
        Item? purchasedItem = null;
        try
        {
            purchasedItem = ItemJson.ReadStore(listing.ItemJson); ItemLimits.Heal(purchasedItem, "auction");
        }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogError("LOCATION", $"[ShowAuctionItemDetails] Auction item JSON corrupt: {ex.Message}");
        }

        if (purchasedItem == null)
        {
            // Refund path — un-sell the listing so the item isn't orphaned, buyer keeps gold.
            await backend.RefundAuctionListing(listing.Id);
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("base.auction_purchased_error"));
            await Pacing.Wait(1500);
            return;
        }

        // Deduct gold from buyer (seller collects from My Listings)
        currentPlayer.Gold -= listing.Price;
        currentPlayer.Inventory.Add(purchasedItem);
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("base.auction_purchased", listing.ItemName, listing.Price.ToString("N0")));

        // Force-save so the freshly-added item persists even if the buyer disconnects immediately.
        try
        {
            SaveSystem.Instance.ResetAutoSaveThrottle();
            await SaveSystem.Instance.AutoSave(currentPlayer);
        }
        catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[ShowAuctionItemDetails] Post-purchase save failed: {ex.Message}"); }

        // v1.2.5: the seller reads the sale notice in their own language. "Auction House" stays the
        // sender name as stored (a mail sender, not shown through Loc).
        string soldItem = listing.ItemName, soldPrice = listing.Price.ToString("N0");
        await backend.SendMessageLocalized("Auction House", listing.Seller, "auction",
            lang => Loc.GetIn(lang, "base.auction_mail_sold", soldItem, soldPrice));
        UsurperRemake.Server.MudServer.Instance?.SendToPlayerLocalized(listing.Seller,
            lang => $"\u001b[93m  {Loc.GetIn(lang, "base.auction_push_sold", soldItem, soldPrice)}\u001b[0m");

        await Pacing.Wait(2000);
    }

    // v1.2.5: the auction list fields; the header was 84 columns and a row 80, now both fit 79.
    private const int AuctionItemWidth = 22, AuctionSellerWidth = 13;

    /// <summary>v1.2.5: the auction list column header in the player's language, each label in its field.</summary>
    internal static string AuctionListHeader()
    {
        string price = Loc.Get("marketplace.col_price");
        price = (price.Length > 10 ? price.Substring(0, 10) : price).PadLeft(10);
        return $"  {"#",-4} {Cell(Loc.Get("marketplace.col_item"), AuctionItemWidth)} {Cell(Loc.Get("base.col_stats"), 16)} {price} {Cell(Loc.Get("marketplace.col_seller"), AuctionSellerWidth)} {Cell(Loc.Get("base.col_expires"), 7).TrimEnd()}";
    }

    private static (long fee, int basePct, int taxPct) CalculateAuctionFee(long price, int durationHours)
    {
        price = Math.Clamp(price, 0, 1_000_000_000_000L); // v1.1.1: a hand-typed price near long.MaxValue/5 wrapped the fee negative
        int basePct = durationHours switch
        {
            12 => 5,
            24 => 4,
            48 => 3,
            72 => 2,
            _ => 3
        };
        var king = CastleLocation.GetCurrentKing();
        int taxPct = king?.KingTaxPercent ?? 0;
        long fee = Math.Max(1, (price * (basePct + taxPct)) / 100);
        return (fee, basePct, taxPct);
    }

    // v1.2.5: hours only; the label is base.auction_hours in the reader's language (AuctionDurationLabel).
    private static readonly int[] AuctionDurations = { 12, 24, 48, 72 };

    internal static string AuctionDurationLabel(int hours, string? lang = null) =>
        lang == null ? Loc.Get("base.auction_hours", hours) : Loc.GetIn(lang, "base.auction_hours", hours);

    private async Task SellOnAuction(SqlSaveBackend backend)
    {
        if (currentPlayer.Inventory.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.auction_no_items_sell"));
            await Pacing.Wait(1500);
            return;
        }

        // Check listing limit (max 5 active)
        var myListings = await backend.GetMyAuctionListings(currentPlayer.DisplayName.ToLower());
        int activeCount = myListings.Count(l => l.Status == "active");
        if (activeCount >= 5)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_max_listings"));
            await Pacing.Wait(2000);
            return;
        }

        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        if (IsScreenReader)
            terminal.WriteLine(Loc.Get("base.auction_inv_header"));
        else
            terminal.WriteLine(Loc.Get("base.auction_inv_header_box"));
        for (int i = 0; i < currentPlayer.Inventory.Count; i++)
        {
            terminal.SetColor("bright_yellow");
            terminal.Write($"  {i + 1,-4} ");
            terminal.SetColor("white");
            terminal.WriteLine(currentPlayer.Inventory[i].Name);
        }

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.auction_item_num"));
        string input = (await terminal.ReadLineAsync())?.Trim() ?? "";
        if (!int.TryParse(input, out int choice) || choice < 1 || choice > currentPlayer.Inventory.Count) return;

        var item = currentPlayer.Inventory[choice - 1];

        terminal.Write(Loc.Get("base.auction_asking_price"));
        string priceStr = (await terminal.ReadLineAsync())?.Trim() ?? "";
        if (!long.TryParse(priceStr, out long price) || price < 1)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_invalid_price"));
            await Pacing.Wait(1500);
            return;
        }

        // Duration selection with fee display
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("base.auction_duration"));
        for (int i = 0; i < AuctionDurations.Length; i++)
        {
            int hours = AuctionDurations[i];
            string label = AuctionDurationLabel(hours);
            var (fee, basePct, taxPct) = CalculateAuctionFee(price, hours);
            terminal.SetColor("white");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write($"{i + 1}");
            terminal.SetColor("white");
            terminal.Write($"] {label,-12}");
            terminal.SetColor("gray");
            terminal.Write($"  {Loc.Get("base.fee_label")} ");
            terminal.SetColor("white");
            terminal.Write($"{fee:N0}g");
            terminal.SetColor("darkgray");
            terminal.WriteLine($"  {Loc.Get("base.auction_fee_split", basePct, taxPct)}");
        }

        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.auction_duration_prompt"));
        string durInput = (await terminal.ReadLineAsync())?.Trim() ?? "";
        if (!int.TryParse(durInput, out int durChoice) || durChoice < 1 || durChoice > AuctionDurations.Length) return;

        int chosenHours = AuctionDurations[durChoice - 1];
        string chosenLabel = AuctionDurationLabel(chosenHours);
        var (listingFee, _, _) = CalculateAuctionFee(price, chosenHours);

        // Check player can afford the fee
        if (currentPlayer.Gold < listingFee)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_need_fee", listingFee.ToString("N0"), currentPlayer.Gold.ToString("N0")));
            await Pacing.Wait(2000);
            return;
        }

        // Confirm
        terminal.SetColor("yellow");
        terminal.Write(UIHelper.PromptRows(terminal, Loc.Get("base.auction_list_confirm", ItemNames.Display(item), price.ToString("N0"), chosenLabel, listingFee.ToString("N0"))));   // v1.2.5: fits 79
        if (!await terminal.AskYesNoAsync("")) return;

        string itemJson = ItemJson.WriteStore(item);
        int id = await backend.CreateAuctionListing(currentPlayer.DisplayName.ToLower(), item.Name, itemJson, price, chosenHours);
        if (id > 0)
        {
            currentPlayer.Inventory.RemoveAt(choice - 1);

            // Deduct listing fee and route through tax system
            currentPlayer.Gold -= listingFee;
            CityControlSystem.Instance.ProcessSaleTax(listingFee);

            terminal.SetColor("bright_green");
            UIHelper.WriteRow(terminal, Loc.Get("base.auction_listed", ItemNames.Display(item), price.ToString("N0"), listingFee.ToString("N0"), chosenLabel));

            // Global announcement
            // v1.2.5: each player reads the announcement in their own language
            string lister = currentPlayer.DisplayName, listedItem = item.Name, listedPrice = price.ToString("N0");
            UsurperRemake.Server.MudServer.Instance?.BroadcastLocalized(
                lang => UIHelper.AnsiRows("\u001b[93m", $"  {Loc.GetIn(lang, "base.auction_push_listed", lister, ItemNames.DisplayIn(lang, listedItem), listedPrice, AuctionDurationLabel(chosenHours, lang))}"),   // v1.2.5: wrapped at 79
                excludeUsername: UsurperRemake.Server.SessionContext.Current?.Username);
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_failed"));
        }
        await Pacing.Wait(2000);
    }

    private async Task ShowMyAuctions(SqlSaveBackend backend)
    {
        var listings = await backend.GetMyAuctionListings(currentPlayer.DisplayName.ToLower());
        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        if (IsScreenReader)
            terminal.WriteLine(Loc.Get("base.auction_my_header"));
        else
            terminal.WriteLine(Loc.Get("base.auction_my_header_box"));

        if (listings.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("base.auction_no_listings"));
            await terminal.PressAnyKey();
            return;
        }

        // Calculate uncollected gold and expired items
        long uncollectedGold = 0;
        var soldUncollected = new List<int>(); // indices of sold+uncollected listings
        var expiredUncollected = new List<int>(); // indices of expired listings
        for (int i = 0; i < listings.Count; i++)
        {
            var l = listings[i];
            if (l.Status == "sold" && !l.GoldCollected)
            {
                uncollectedGold += l.Price;
                soldUncollected.Add(i);
            }
            else if (l.Status == "expired")
            {
                expiredUncollected.Add(i);
            }
        }

        for (int i = 0; i < listings.Count; i++)
        {
            var l = listings[i];
            string statusText = l.Status.ToUpper();
            string statusColor = l.Status switch
            {
                "active" => "bright_green",
                "sold" => l.GoldCollected ? "gray" : "bright_yellow",
                "expired" => "bright_red",
                "collected" => "gray",
                "cancelled" => "gray",
                _ => "white"
            };

            if (l.Status == "sold" && !l.GoldCollected)
                statusText = Loc.Get("base.auction_sold_uncollected");
            else if (l.Status == "sold" && l.GoldCollected)
                statusText = Loc.Get("base.auction_sold_collected");
            else if (l.Status == "expired")
                statusText = Loc.Get("base.auction_expired_collect");
            else if (l.Status == "collected")
                statusText = Loc.Get("base.auction_expired_collected");

            terminal.SetColor("bright_yellow");
            terminal.Write($"  {i + 1,-4} ");
            terminal.SetColor("white");
            terminal.Write(TextWidth.PadRight(Truncate(l.ItemName, 23), 24) + " ");
            terminal.SetColor("bright_green");
            terminal.Write(TextWidth.PadLeft($"{l.Price:N0}g", 10));
            terminal.Write("  ");
            terminal.SetColor(statusColor);
            terminal.WriteLine($"[{statusText}]");
        }

        // Show uncollected gold summary
        if (uncollectedGold > 0)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("base.auction_gold_awaiting", uncollectedGold.ToString("N0"), soldUncollected.Count, soldUncollected.Count != 1 ? "s" : ""));
        }

        // Show expired items summary
        if (expiredUncollected.Count > 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_expired_count", expiredUncollected.Count, expiredUncollected.Count != 1 ? "s" : ""));
        }

        terminal.SetColor("white");
        terminal.WriteLine("");
        terminal.Write("  ");
        if (uncollectedGold > 0)
        {
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("C");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.auction_collect_gold"));
        }
        if (expiredUncollected.Count > 0)
        {
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("E");
            terminal.SetColor("white");
            terminal.Write(Loc.Get("base.auction_collect_expired"));
        }
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("#");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("base.auction_cancel_collect"));
        terminal.WriteLine("");

        terminal.Write(Loc.Get("base.auction_my_choice"));
        string input = (await terminal.ReadLineAsync())?.Trim().ToUpper() ?? "";
        if (string.IsNullOrEmpty(input)) return;

        // Collect all gold
        if (input == "C" && uncollectedGold > 0)
        {
            long totalCollected = 0;
            foreach (int idx in soldUncollected)
            {
                var l = listings[idx];
                bool collected = await backend.CollectAuctionGold(l.Id, currentPlayer.DisplayName.ToLower());
                if (collected)
                    totalCollected += l.Price;
            }
            if (totalCollected > 0)
            {
                currentPlayer.Gold += totalCollected;
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("base.auction_gold_collected", totalCollected.ToString("N0")));
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.auction_no_gold"));
            }
            await Pacing.Wait(2000);
            return;
        }

        // Collect all expired items
        if (input == "E" && expiredUncollected.Count > 0)
        {
            int collected = 0, left = 0;
            foreach (int idx in expiredUncollected)
            {
                var l = listings[idx];
                // 1.3.22: what does not fit in the pack stays expired, to collect later
                if (!currentPlayer.HasPackRoom(1, out _)) { left++; continue; }
                bool ok = await backend.CollectExpiredAuctionListing(l.Id, currentPlayer.DisplayName.ToLower());
                if (ok)
                {
                    try
                    {
                        var item = ItemJson.ReadStore(l.ItemJson); ItemLimits.Heal(item, "auction");
                        if (item != null) { currentPlayer.Inventory.Add(item); collected++; }
                    }
                    catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[ShowMyAuctions] Failed to deserialize expired auction item: {ex.Message}"); }
                }
            }
            if (collected > 0)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("base.auction_items_collected", collected));
            }
            else if (left == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("base.auction_no_expired"));
            }
            if (left > 0)
            {
                terminal.SetColor("yellow");
                UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("pack.take_some", collected, left));
            }
            await Pacing.Wait(2000);
            return;
        }

        // Select a listing by number
        if (!int.TryParse(input, out int choice) || choice < 1 || choice > listings.Count) return;

        var listing = listings[choice - 1];

        // Collect expired item by number
        if (listing.Status == "expired")
        {
            // 1.3.22: refused when the pack has no room; the listing stays expired
            if (!currentPlayer.HasPackRoom(1, out string collectPackMsg))
            {
                terminal.SetColor("red");
                UsurperRemake.UI.UIHelper.WriteRow(terminal, collectPackMsg);
                await Pacing.Wait(1500);
                return;
            }
            bool ok = await backend.CollectExpiredAuctionListing(listing.Id, currentPlayer.DisplayName.ToLower());
            if (ok)
            {
                try
                {
                    var item = ItemJson.ReadStore(listing.ItemJson); ItemLimits.Heal(item, "auction");
                    if (item != null) currentPlayer.Inventory.Add(item);
                }
                catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[ShowMyAuctions] Failed to deserialize collected auction item: {ex.Message}"); }
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("base.auction_collected_back", listing.ItemName));
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("base.auction_collect_failed"));
            }
            await Pacing.Wait(1500);
            return;
        }

        if (listing.Status != "active")
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("base.auction_only_active"));
            await Pacing.Wait(1500);
            return;
        }

        // 1.3.22: refused when the pack has no room for the item; the listing stays up
        if (!currentPlayer.HasPackRoom(1, out string cancelPackMsg))
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, cancelPackMsg);
            await Pacing.Wait(1500);
            return;
        }

        bool cancelled = await backend.CancelAuctionListing(listing.Id, currentPlayer.DisplayName.ToLower());
        if (cancelled)
        {
            // Return item to inventory
            try
            {
                var item = ItemJson.ReadStore(listing.ItemJson); ItemLimits.Heal(item, "auction");
                if (item != null) currentPlayer.Inventory.Add(item);
            }
            catch (Exception ex) { DebugLogger.Instance.LogError("LOCATION", $"[ShowMyAuctions] Failed to deserialize cancelled auction item: {ex.Message}"); }

            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("base.auction_listing_cancelled"));
        }
        await Pacing.Wait(1500);
    }

    /// <summary>
    /// Returns true for slash commands that produce multi-line output and need
    /// a "press any key" pause before the location menu redraws.
    /// Chat/action commands (say, tell, emote, etc.) return false.
    /// </summary>
    private static bool IsInfoDisplayCommand(string cmd)
    {
        return cmd switch
        {
            "who" or "w" => true,
            "stat" => true,
            "wizhelp" => true,
            "wizwho" => true,
            "where" => true,
            "wizlog" => true,
            "holylight" => true,
            "help" => true,
            _ => false
        };
    }

    /// <summary>
    /// Write compact stat summary for an equipment item (shared by all equip screens).
    /// Example: [WP:45 STR:+3 DEX:+2 CRIT:5%]
    /// </summary>
    protected void WriteEquipmentStatSummary(Equipment item)
    {
        // v0.62.1 (player report): bonuses sorted alphabetically so the same set of
        // stat bonuses shows in the same order across every equip surface (Home, Inn,
        // Team Corner, dungeon party manager, shops, combat loot comparison). Primary
        // stats (WP / AC / Block) lead because they're the headline weapon/armor/shield
        // values and the player expects those first; the bonus modifiers underneath
        // sort alphabetically so a stat list with Int / Def / Wis never appears next
        // to one with Def / Int / Wis.
        var primary = new List<string>();
        if (item.WeaponPower > 0) primary.Add($"{Loc.Get("ui.stat_wp")}:{item.WeaponPower}");
        if (item.ArmorClass > 0) primary.Add($"{Loc.Get("ui.stat_ac")}:{item.ArmorClass}");
        EquipmentComparison.AddShieldStats(primary, item);

        var bonuses = new List<string>();
        if (item.DefenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_def")}:{item.DefenceBonus:+#;-#}");
        if (item.StrengthBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_str")}:{item.StrengthBonus:+#;-#}");
        if (item.DexterityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_dex")}:{item.DexterityBonus:+#;-#}");
        if (item.AgilityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_agi")}:{item.AgilityBonus:+#;-#}");
        if (item.ConstitutionBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_con")}:{item.ConstitutionBonus:+#;-#}");
        if (item.IntelligenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_int")}:{item.IntelligenceBonus:+#;-#}");
        if (item.WisdomBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_wis")}:{item.WisdomBonus:+#;-#}");
        if (item.CharismaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_cha")}:{item.CharismaBonus:+#;-#}");
        if (item.MaxHPBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_hp")}:{item.MaxHPBonus:+#;-#}");
        if (item.MaxManaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_mp")}:{item.MaxManaBonus:+#;-#}");
        if (item.CriticalChanceBonus > 0) bonuses.Add($"{Loc.Get("ui.stat_crit")}:{item.CriticalChanceBonus}%");
        if (item.LifeSteal > 0) bonuses.Add($"{Loc.Get("ui.stat_leech")}:{item.LifeSteal}%");
        if (item.MagicResistance != 0) bonuses.Add($"{Loc.Get("ui.stat_mr")}:{item.MagicResistance:+#;-#;0}");
        if (item.PoisonDamage > 0) bonuses.Add($"{Loc.Get("ui.stat_psn")}:{item.PoisonDamage}");
        bonuses.Sort(System.StringComparer.Ordinal);

        var stats = new List<string>(primary.Count + bonuses.Count);
        stats.AddRange(primary);
        stats.AddRange(bonuses);

        if (stats.Count > 0)
        {
            // v1.2.5: the stats follow the item name; a row over 79 wraps them under the name
            int nameColumn = Math.Max(0, terminal.Column - UIHelper.VisibleLength(ItemNames.Display(item)));
            UIHelper.WriteTail(terminal, nameColumn, ("darkgray", $" [{string.Join(" ", stats)}]"));
        }
    }

    /// <summary>
    /// Display an equipment slot with its current item and stat summary (shared by equip screens).
    /// </summary>
    protected void DisplayEquipmentSlotWithStats(Character target, EquipmentSlot slot, string label = "")
    {
        var item = target.GetEquipment(slot);
        terminal.SetColor("gray");
        // Slot name is derived from the slot (localized) rather than the caller-passed English
        // `label`, so every equip-management surface (Home/Inn/TeamCorner/Dungeon) shows translated
        // slot names. The `label` param is kept for call-site compatibility but no longer displayed.
        // v1.2.2: padded to the longest slot name in the player's language (12 in English, as before),
        // so the colons line up where a slot name runs past 12 letters.
        terminal.Write($"  {GameConfig.GetLocalizedSlotName(slot).PadRight(Math.Max(12, LongestSlotLabel()))}: ");
        if (item != null)
        {
            if (!item.IsIdentified)
            {
                terminal.SetColor("magenta");
                terminal.WriteLine(Loc.Get("inn.equip_slot_unidentified"));
            }
            else
            {
                terminal.SetColor(item.GetRarityColor());
                terminal.Write(ItemNames.Display(item));
                WriteEquipmentStatSummary(item);
                terminal.WriteLine("");
            }
        }
        else
        {
            // Check if off-hand is empty because of a two-handed weapon
            if (slot == EquipmentSlot.OffHand)
            {
                var mainHand = target.GetEquipment(EquipmentSlot.MainHand);
                if (mainHand?.Handedness == WeaponHandedness.TwoHanded)
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine(Loc.Get("base.equip_using_2h"));
                    return;
                }
            }
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("base.equip_empty"));
        }
    }

    /// <summary>v1.2.2: the length of the longest equipment slot name in the player's language.</summary>
    private static int LongestSlotLabel()
    {
        int longest = 0;
        foreach (EquipmentSlot s in Enum.GetValues(typeof(EquipmentSlot)))
            if (s != EquipmentSlot.None) longest = Math.Max(longest, GameConfig.GetLocalizedSlotName(s).Length);
        return longest;
    }

    /// <summary>
    /// v1.2.2: column widths for the slot picker row "  NN. label left-name NN. label right-name" so it
    /// fits 80 columns: labels one wider than the longest slot name (at least 12), the left item name
    /// 20 wide, the right item name the rest, never under 15 (the left name gives way first).
    /// </summary>
    internal static (int label, int leftName, int rightName) SlotPickerColumns(int longestLabel)
    {
        const int width = 80, fixedParts = 6 + 5; // "  NN. " and " NN. "
        int label = Math.Max(12, longestLabel + 1);
        int left = 20;
        int right = width - fixedParts - 2 * label - left;
        if (right < 15) { left -= 15 - right; right = 15; }
        return (label, left, right);
    }

    /// <summary>
    /// Slot picker for equipment management. Returns selected slot, or null if cancelled.
    /// Shows current equipment in each slot for context.
    /// </summary>
    protected async Task<EquipmentSlot?> PromptForEquipmentSlot(Character target)
    {
        // Labels resolved via GetLocalizedSlotName so the slot picker reads in the player's language.
        var slotOrder = new[]
        {
            EquipmentSlot.MainHand, EquipmentSlot.OffHand, EquipmentSlot.Head, EquipmentSlot.Body,
            EquipmentSlot.Arms, EquipmentSlot.Hands, EquipmentSlot.Legs, EquipmentSlot.Feet,
            EquipmentSlot.Waist, EquipmentSlot.Face, EquipmentSlot.Cloak, EquipmentSlot.Neck,
            EquipmentSlot.LFinger, EquipmentSlot.RFinger,
        };
        var slots = slotOrder
            .Select(s => (slot: s, label: GameConfig.GetLocalizedSlotName(s)))
            .ToArray();

        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  {Loc.Get("base.choose_slot")}");
        terminal.WriteLine("");

        // v1.2.2: the columns are sized from the longest slot name in the player's language and the
        // item names are cut to fit, so a row stays within 80 columns in every language (Spanish and
        // French slot names run to 16 letters; English keeps its 12-wide labels and 20-wide left names).
        var (labelWidth, leftNameWidth, rightNameWidth) = SlotPickerColumns(slots.Max(s => TextWidth.Width(s.label)));

        // Two-column layout: 1-7 left, 8-14 right
        for (int row = 0; row < 7; row++)
        {
            // Left column
            int li = row;
            var (lSlot, lLabel) = slots[li];
            var lItem = target.GetEquipment(lSlot);
            terminal.SetColor("bright_yellow");
            terminal.Write($"  {li + 1,2}. ");
            terminal.SetColor("white");
            terminal.Write(TextWidth.PadRight(lLabel, labelWidth));
            if (lItem != null)
            {
                terminal.SetColor("gray");
                terminal.Write(TextWidth.PadRight(Truncate(lItem.IsIdentified ? ItemNames.Display(lItem) : "???", leftNameWidth - 1), leftNameWidth));
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.Write("---".PadRight(leftNameWidth));
            }

            // Right column
            int ri = row + 7;
            var (rSlot, rLabel) = slots[ri];
            var rItem = target.GetEquipment(rSlot);
            terminal.SetColor("bright_yellow");
            terminal.Write($" {ri + 1,2}. ");
            terminal.SetColor("white");
            terminal.Write(TextWidth.PadRight(rLabel, labelWidth));
            if (rItem != null)
            {
                terminal.SetColor("gray");
                terminal.Write(TextWidth.PadRight(Truncate(rItem.IsIdentified ? ItemNames.Display(rItem) : "???", rightNameWidth), rightNameWidth));
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.Write("---");
            }
            terminal.WriteLine("");
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write($"  {Loc.Get("base.slot_prompt")} ");
        terminal.SetColor("white");

        var input = (await terminal.ReadLineAsync()).Trim().ToUpper();
        if (input == "Q" || string.IsNullOrEmpty(input))
            return null;

        if (int.TryParse(input, out int slotIdx) && slotIdx >= 1 && slotIdx <= 14)
            return slots[slotIdx - 1].slot;

        return null;
    }

    /// <summary>v1.1.12: test hook; when set, the gear saves below call it ("shared" or "player") instead of saving.</summary>
    internal static Func<string, Task>? GearSaveHookForTests;

    /// <summary>v1.1.12: gear moved from an NPC to the player: the shared NPC state is saved first, then the
    /// player, so a crash between loses the item rather than copying it.</summary>
    protected internal async Task SaveGearTakenFromNpc(Character? npc)
    {
        SyncCompanionGear(npc);
        if (npc != null) CombatEngine.SyncNPCTeammateToActiveNPCs(npc);
        await SaveSharedStateForGear();
        await SavePlayerForGear();
    }

    /// <summary>
    /// v1.1.14: the one-time claim on taking this piece of an NPC's gear (SqlSaveBackend.TryClaimGearRecovery),
    /// made before it is moved; false: another process took it first, and it is not moved. Always true without
    /// the shared SQL store, and for a companion (its gear is in the player's own save).
    /// </summary>
    internal static bool ClaimGearRecovery(Character target, EquipmentSlot slot, string itemName)
    {
        if (target == null || target.IsCompanion || target is not NPC npc || string.IsNullOrEmpty(npc.ID)) return true;
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode || SaveSystem.Instance?.Backend is not SqlSaveBackend sql) return true;
        return sql.TryClaimGearRecovery(npc.ID, SqlSaveBackend.GearRecoveryEvent(slot.ToString(), itemName), WorldEditLog.ProcessLabel);
    }

    /// <summary>v1.1.14: what an NPC wears after a give may be taken again (its claims released).</summary>
    private static void ReleaseGearClaims(Character? target)
    {
        if (target == null || target.IsCompanion || target is not NPC npc || string.IsNullOrEmpty(npc.ID)) return;
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode || SaveSystem.Instance?.Backend is not SqlSaveBackend sql) return;
        var worn = target.EquippedItems.Where(kv => kv.Value > 0)
            .Select(kv => (kv.Key, Item: EquipmentDatabase.GetById(kv.Value)))
            .Where(x => x.Item != null)
            .Select(x => SqlSaveBackend.GearRecoveryEvent(x.Key.ToString(), x.Item!.Name));
        sql.ReleaseGearClaims(npc.ID, worn.ToList());
    }

    /// <summary>v1.1.12: gear moved from the player to an NPC: the player is saved first, then the shared NPC
    /// state, for the same reason.</summary>
    protected internal async Task SaveGearGivenToNpc(Character? npc)
    {
        SyncCompanionGear(npc);
        ReleaseGearClaims(npc);   // v1.1.14
        await SavePlayerForGear();
        if (npc != null) CombatEngine.SyncNPCTeammateToActiveNPCs(npc);
        await SaveSharedStateForGear();
    }

    // v1.1.13: a companion's gear is in the player's own save, so it is copied back before the player save,
    // which then holds both sides at once
    private static void SyncCompanionGear(Character? target)
    {
        if (target != null && target.IsCompanion)
            UsurperRemake.Systems.CompanionSystem.Instance?.SyncCompanionEquipment(target);
    }

    // A pack source frees one slot. A worn source frees none. In Equip Best the
    // pending returns are still in the target's bag until the first save finishes.
    protected bool CanGiveGear(Character target, Equipment item, EquipmentSlot slot, bool wasEquipped, int pending = 0)
    {
        int packCount = currentPlayer.Inventory.Count + pending - (wasEquipped ? 0 : 1);
        if (target.CanEquipWithRoom(item, slot, packCount, out var reason)) return true;
        terminal.SetColor("red");
        UIHelper.WriteRow(terminal, reason);
        return false;
    }

    /// <summary>
    /// v1.1.12: takes the item being given from the player: off the slot it is worn in, or out of the pack.
    /// v1.1.13: a pack item is removed as the very instance listed (source); name matching is only for callers
    /// without one. False when nothing was removed, and then nothing may be equipped.
    /// </summary>
    protected internal bool TakeFromPlayerForEquip(Equipment selectedItem, bool wasEquipped, EquipmentSlot? sourceSlot, Item? source = null)
    {
        if (wasEquipped && sourceSlot.HasValue)
        {
            if (currentPlayer.UnequipSlot(sourceSlot.Value) == null) return false;
            currentPlayer.RecalculateStats();
            return true;
        }
        var invItem = source ?? currentPlayer.Inventory.FirstOrDefault(i =>
            i.Name == selectedItem.Name && i.Attack == selectedItem.WeaponPower && i.Armor == selectedItem.ArmorClass)
            ?? currentPlayer.Inventory.FirstOrDefault(i => i.Name == selectedItem.Name);
        if (invItem == null || !currentPlayer.Inventory.Remove(invItem)) return false;
        if (selectedItem.Id <= 0) EquipmentDatabase.RegisterDynamic(selectedItem);
        return true;
    }

    private async Task SaveSharedStateForGear()
    {
        if (GearSaveHookForTests != null) { await GearSaveHookForTests("shared"); return; }
        if (!DoorMode.IsOnlineMode || OnlineStateManager.Instance == null) return;
        try { await OnlineStateManager.Instance.SaveAllSharedState(); }
        catch (Exception ex) { DebugLogger.Instance.LogError("EQUIP", $"SaveAllSharedState failed after moving gear: {ex.Message}"); }
    }

    // v1.1.12: online the throttle is skipped (this write must land); single-player is one save for both sides
    private async Task SavePlayerForGear()
    {
        if (GearSaveHookForTests != null) { await GearSaveHookForTests("player"); return; }
        try { await SaveSystem.Instance.AutoSave(currentPlayer, force: DoorMode.IsOnlineMode); }
        catch (Exception ex) { DebugLogger.Instance.LogError("EQUIP", $"Player save failed after moving gear: {ex.Message}"); }
    }

    // v0.64.2: promoted from InnLocation so Home / Team Corner / Dungeon
    // party menus can offer the same auto-equip-best flow (player request:
    // outfitting a naked recruit slot-by-slot was painful).
    /// <summary>
    /// Auto-equip the best available items from player inventory across all slots for a companion.
    /// Scores items by primary stat (weapon power for weapons, armor class for armor, stat total for accessories).
    /// </summary>
    protected async Task RunEquipBestGear(Character target)
    {
        terminal.ClearScreen();
        WriteBoxHeader($"{Loc.Get("inn.equip_best")}: {target.DisplayName.ToUpper()}", "bright_cyan");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("inn.equip_best_confirm", target.DisplayName));
        if (!await terminal.AskYesNoAsync(""))
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.cancelled"));
            await Pacing.Wait(1000);
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("inn.equip_best_scanning", target.DisplayName));
        terminal.WriteLine("");

        var (hp, mana) = (target.HP, target.Mana);
        int equippedCount = 0;
        var displacedAll = new List<Item>();
        Equipment? movedToOffHand = null;

        // 1.3.24: the weapon the main hand's pass moved to the off hand is what that hand now holds, not "no upgrade"
        void WriteNoUpgrade(EquipmentSlot slot)
        {
            bool moved = slot == EquipmentSlot.OffHand && movedToOffHand != null;
            terminal.SetColor(moved ? "bright_green" : "darkgray");
            terminal.WriteLine(moved
                ? Loc.Get("inn.equip_best_equipped", slot.GetDisplayName(), ItemNames.Display(movedToOffHand!))
                : Loc.Get("inn.equip_best_no_upgrade", slot.GetDisplayName()));
        }

        // Process each equipment slot
        var slotsToCheck = new[] {
            EquipmentSlot.MainHand, EquipmentSlot.OffHand,
            EquipmentSlot.Head, EquipmentSlot.Body, EquipmentSlot.Arms,
            EquipmentSlot.Hands, EquipmentSlot.Legs, EquipmentSlot.Feet,
            EquipmentSlot.Waist, EquipmentSlot.Face, EquipmentSlot.Cloak,
            EquipmentSlot.Neck, EquipmentSlot.LFinger, EquipmentSlot.RFinger
        };

        foreach (var slot in slotsToCheck)
        {
            // Skip off-hand if companion is using a two-handed weapon
            if (slot == EquipmentSlot.OffHand && target.IsTwoHanding)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine($"  {slot.GetDisplayName()}: {Loc.Get("base.using_two_handed")}");
                continue;
            }

            // Get all matching items from player inventory for this slot
            var candidates = GetItemsForSlot(slot)
                .Where(x => !x.isEquipped && x.item.IsIdentified && !x.item.IsCursed)
                .Where(x => x.item.CanEquip(target, out _))
                .Select(x => (x.item, fromBag: (Item?)null, fromPack: x.source))
                .ToList();
            // v1.1.12: gear displaced earlier in this pass is still in the target's bag; it competes for this slot too
            foreach (var bagItem in displacedAll)
            {
                var eq = ConvertInventoryItemToEquipment(bagItem);
                if (eq != null && ItemMatchesSlot(eq, slot) && eq.IsIdentified && !eq.IsCursed && eq.CanEquip(target, out _))
                    candidates.Add((eq, bagItem, null));
            }

            if (candidates.Count == 0)
            {
                WriteNoUpgrade(slot);
                continue;
            }

            // Score each candidate by primary stat value (v1.1.13: role-aware, see ScoreEquipment)
            var bestCandidate = candidates
                .OrderByDescending(x => ScoreEquipment(x.item, slot, target))
                .First();

            var currentItem = target.GetEquipment(slot);
            int currentScore = currentItem != null ? ScoreEquipment(currentItem, slot, target) : 0;
            int newScore = ScoreEquipment(bestCandidate.item, slot, target);

            // Only equip if it's an upgrade (or slot is empty)
            if (newScore <= currentScore && currentItem != null)
            {
                WriteNoUpgrade(slot);
                continue;
            }

            // Remove from player inventory; v1.1.12: or take it back out of the target's bag.
            // v1.1.13: the very pack item scored, not the first of its name (a weaker twin stayed behind as the copy)
            var fromBag = bestCandidate.fromBag;
            var invItem = fromBag ?? bestCandidate.fromPack;
            if (invItem == null) continue;
            if (!CanGiveGear(target, bestCandidate.item, slot, wasEquipped: false, pending: displacedAll.Count))
                continue;
            if (fromBag != null) { target.Inventory.Remove(fromBag); displacedAll.Remove(fromBag); }
            else if (!currentPlayer.Inventory.Remove(invItem)) continue;

            // Track items before equipping so displaced items go to player
            var targetInventoryBefore = target.Inventory.Count;

            // Only register the selected item, once the pack has released it.
            EquipmentDatabase.RegisterDynamic(bestCandidate.item);
            bool movesMain = slot == EquipmentSlot.MainHand && target.MovesMainToOffHand(bestCandidate.item);
            if (target.EquipItem(bestCandidate.item, slot, out string message))
            {
                if (movesMain) movedToOffHand = currentItem;
                // v1.1.12: displaced items stay in the target's bag until the give is saved (below)
                if (target.Inventory.Count > targetInventoryBefore)
                    displacedAll.AddRange(target.Inventory.Skip(targetInventoryBefore));

                equippedCount++;
                terminal.SetColor("bright_green");
                if (currentItem != null)
                    terminal.WriteLine(Loc.Get("inn.equip_best_upgraded", slot.GetDisplayName(), ItemNames.Display(currentItem), ItemNames.Display(bestCandidate.item)));
                else
                    terminal.WriteLine(Loc.Get("inn.equip_best_equipped", slot.GetDisplayName(), ItemNames.Display(bestCandidate.item)));
            }
            else
            {
                // Failed - return item to player (v1.1.12: or to the target's bag it came from)
                if (fromBag != null) { target.Inventory.Add(fromBag); displacedAll.Add(fromBag); }
                else currentPlayer.Inventory.Add(invItem);
            }
        }

        // Equip Best is one change. An early swap may lower a limit that a later one restores.
        (target.HP, target.Mana) = (hp, mana);
        target.RecalculateStats();
        terminal.WriteLine("");

        if (equippedCount > 0)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.equip_best_done", equippedCount, target.DisplayName));
            // Sync wrapper equipment back to companion BEFORE saving.
            // v0.64.2: gated on IsCompanion -- team NPC targets are live
            // ActiveNPCs references, no wrapper sync needed (SaveAllSharedState
            // below persists them).
            if (target.IsCompanion)
                UsurperRemake.Systems.CompanionSystem.Instance?.SyncCompanionEquipment(target);
            // v1.1.12: the give is saved player first, then the displaced items come back, saved NPC side first,
            // so a crash between any two saves never leaves an item on both sides
            await SaveGearGivenToNpc(target);
            if (displacedAll.Count > 0)
            {
                foreach (var displaced in displacedAll)
                {
                    target.Inventory.Remove(displaced);
                    currentPlayer.Inventory.Add(displaced);
                }
                await SaveGearTakenFromNpc(target);
            }
        }
        else
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.equip_best_none", target.DisplayName));
        }

        await Pacing.Wait(2000);
    }

    /// <summary>
    /// Score an equipment item for auto-equip comparison.
    /// Weapons scored by weapon power, armor by AC, accessories by total stat bonuses.
    /// </summary>
    protected static int ScoreEquipment(Equipment item, EquipmentSlot slot, Character? target = null)
    {
        // Base score from primary stat
        int score = 0;

        if (slot == EquipmentSlot.MainHand || slot == EquipmentSlot.OffHand)
        {
            score = item.WeaponPower * 10 + item.ShieldBonus * 8;
        }
        else if (slot == EquipmentSlot.LFinger || slot == EquipmentSlot.RFinger ||
                 slot == EquipmentSlot.Neck)
        {
            // Accessories: score by total stat bonuses
            score = 0;
        }
        else
        {
            // Armor slots
            score = item.ArmorClass * 10;
        }

        // v1.1.13: stats the target's role uses count triple; the others keep the old weights.
        // With no target every stat counts once, as before.
        var role = target != null ? GetGearRole(target) : GearRole.None;
        int useful = score;   // weapon and armour power always count
        int other = 0;
        void Add(int value, int weight, params GearRole[] roles)
        {
            if (role == GearRole.None) useful += value * weight;
            else if (Array.IndexOf(roles, role) >= 0) useful += value * weight * 3;
            else other += value * weight;
        }
        Add(item.StrengthBonus, 3, GearRole.Tank, GearRole.Damage);
        Add(item.DexterityBonus, 3, GearRole.Damage);
        Add(item.AgilityBonus, 3, GearRole.Damage);
        Add(item.ConstitutionBonus, 3, GearRole.Tank);
        Add(item.IntelligenceBonus, 3, GearRole.Caster);
        Add(item.WisdomBonus, 3, GearRole.Caster, GearRole.Healer);
        Add(item.CharismaBonus, 3);
        Add(item.MaxHPBonus, 2, GearRole.Tank);
        Add(item.MaxManaBonus, 2, GearRole.Caster, GearRole.Healer);
        Add(item.DefenceBonus, 3, GearRole.Tank);
        Add(item.MagicResistance, 2, GearRole.Tank, GearRole.Damage, GearRole.Caster, GearRole.Healer);
        Add(item.CriticalChanceBonus, 2, GearRole.Damage);
        Add(item.LifeSteal, 2, GearRole.Damage);
        Add(item.StaminaBonus, 2, GearRole.Tank);
        score = useful + other;

        // v0.57.2 — class-aware weapon preference. Without this, auto-equip just picks the highest
        // raw-stat weapon and ignores class fantasy: Warriors got 1H weapons in off-hand instead of
        // shields, Assassins got swords instead of daggers, Clerics got 2H staves instead of
        // mace+shield. Lumina reported all three.
        if (target != null && (slot == EquipmentSlot.MainHand || slot == EquipmentSlot.OffHand))
        {
            score = ApplyClassWeaponPreference(score, item, slot, target);
        }

        // v1.1.13: an item with something the role uses always outranks one with nothing it uses
        if (target != null && useful > 0) score += UsefulGearFloor;

        return score;
    }

    // v1.1.13: role for Equip Best scoring
    protected enum GearRole { None, Tank, Healer, Caster, Damage }

    private const int UsefulGearFloor = 1_000_000;

    /// <summary>v1.1.13: a tank or healer specialization wins; otherwise the class decides.</summary>
    protected static GearRole GetGearRole(Character target)
    {
        if (target.Specialization != ClassSpecialization.None)
        {
            if (SpecializationData.IsTankSpec(target.Specialization)) return GearRole.Tank;
            if (SpecializationData.IsHealerSpec(target.Specialization)) return GearRole.Healer;
        }
        return target.Class switch
        {
            CharacterClass.Warrior or CharacterClass.Paladin or CharacterClass.Tidesworn => GearRole.Tank,
            CharacterClass.Cleric or CharacterClass.Wavecaller => GearRole.Healer,
            CharacterClass.Magician or CharacterClass.Sage or CharacterClass.Cyclebreaker or CharacterClass.MysticShaman => GearRole.Caster,
            _ => GearRole.Damage,
        };
    }

    /// <summary>
    /// v0.57.2 — adjust a weapon/shield score by class-role preference. Multipliers are applied
    /// AFTER the raw stat score so they amplify whichever item already looked best within the
    /// class's preferred category, instead of letting raw stats dominate role fantasy.
    /// </summary>
    protected static int ApplyClassWeaponPreference(int score, Equipment item, EquipmentSlot slot, Character target)
    {
        var cls = target.Class;
        bool isShield = item.WeaponType == WeaponType.Shield
                     || item.WeaponType == WeaponType.Buckler
                     || item.WeaponType == WeaponType.TowerShield;
        bool isOneHandedWeapon = item.Slot == EquipmentSlot.MainHand
                              && item.Handedness == WeaponHandedness.OneHanded;

        switch (cls)
        {
            case CharacterClass.Warrior:
            case CharacterClass.Paladin:
            case CharacterClass.Tidesworn:
                // Tank classes: strongly prefer shields in off-hand; de-prioritize 1H weapons there
                if (slot == EquipmentSlot.OffHand)
                {
                    if (isShield) return (int)(score * 3.0);
                    if (isOneHandedWeapon) return (int)(score * 0.3);
                }
                break;

            case CharacterClass.Cleric:
                // Cleric fantasy is mace + shield. A 2H staff overrides that, so penalize 2H
                // main-hand weapons and boost mace/flail + shield.
                if (slot == EquipmentSlot.MainHand)
                {
                    if (item.Handedness == WeaponHandedness.TwoHanded) return (int)(score * 0.5);
                    if (item.WeaponType == WeaponType.Mace || item.WeaponType == WeaponType.Flail) return (int)(score * 1.4);
                }
                else if (slot == EquipmentSlot.OffHand)
                {
                    if (isShield) return (int)(score * 2.5);
                    if (isOneHandedWeapon) return (int)(score * 0.4);
                }
                break;

            case CharacterClass.Assassin:
            case CharacterClass.Abysswarden:
                // Assassins + Abysswardens scale off daggers (Backstab, Lethal Precision, Umbral Step). Prefer them in both hands.
                if (item.WeaponType == WeaponType.Dagger) return (int)(score * 1.5);
                if (slot == EquipmentSlot.MainHand || slot == EquipmentSlot.OffHand)
                    return (int)(score * 0.7);
                break;

            case CharacterClass.Ranger:
                if (slot == EquipmentSlot.MainHand && item.WeaponType == WeaponType.Bow)
                    return (int)(score * 1.5);
                break;

            case CharacterClass.Barbarian:
                // Barbarians favor big 2H weapons.
                if (slot == EquipmentSlot.MainHand && item.Handedness == WeaponHandedness.TwoHanded)
                    return (int)(score * 1.3);
                break;

            case CharacterClass.Magician:
            case CharacterClass.Sage:
            case CharacterClass.MysticShaman:
            case CharacterClass.Wavecaller:
                // Full casters: staves boost spell power.
                if (slot == EquipmentSlot.MainHand && item.WeaponType == WeaponType.Staff)
                    return (int)(score * 1.4);
                break;

            case CharacterClass.Bard:
                // Bard songs require instruments; prefer them over regular weapons.
                if (item.WeaponType == WeaponType.Instrument) return (int)(score * 1.5);
                break;

            case CharacterClass.Alchemist:
                // Alchemist is INT-scaling but not a pure caster — mild staff preference.
                if (slot == EquipmentSlot.MainHand && item.WeaponType == WeaponType.Staff)
                    return (int)(score * 1.2);
                break;
        }

        return score;
    }

    /// <summary>
    /// Show items from player inventory/equipment that match a specific slot, with full stats.
    /// Used by slot-based equip flow. Returns list of matching items.
    /// </summary>
    // v1.1.13: a pack entry carries its source Item, so the move takes that instance and not a same-named one
    protected List<(Equipment item, bool isEquipped, EquipmentSlot? fromSlot, Item? source)> GetItemsForSlot(
        EquipmentSlot targetSlot)
    {
        var items = new List<(Equipment item, bool isEquipped, EquipmentSlot? fromSlot, Item? source)>();

        // Add matching items from player's inventory
        foreach (var invItem in currentPlayer.Inventory)
        {
            var equipment = ConvertInventoryItemToEquipment(invItem);
            if (equipment == null) continue;

            if (ItemMatchesSlot(equipment, targetSlot))
                items.Add((equipment, false, null, invItem));
        }

        // Add matching items from player's equipped items
        foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
        {
            if (slot == EquipmentSlot.None) continue;
            var equipped = currentPlayer.GetEquipment(slot);
            if (equipped == null) continue;

            if (ItemMatchesSlot(equipped, targetSlot))
                items.Add((equipped, true, slot, null));
        }

        return items;
    }

    /// <summary>
    /// Check if an equipment item can go in the specified slot.
    /// Handles weapons (MainHand/OffHand), rings (LFinger/RFinger), and exact slot matches.
    /// </summary>
    private static bool ItemMatchesSlot(Equipment item, EquipmentSlot targetSlot)
    {
        // Weapons can go in MainHand; one-handed weapons can also go in OffHand
        if (targetSlot == EquipmentSlot.MainHand)
            return item.Slot == EquipmentSlot.MainHand;

        if (targetSlot == EquipmentSlot.OffHand)
        {
            // Shields always go to off-hand
            if (item.Slot == EquipmentSlot.OffHand) return true;
            // One-handed weapons can go to off-hand (dual wield)
            if (item.Slot == EquipmentSlot.MainHand && item.Handedness == WeaponHandedness.OneHanded)
                return true;
            return false;
        }

        // Rings can go in either finger slot
        if (targetSlot == EquipmentSlot.LFinger || targetSlot == EquipmentSlot.RFinger)
            return item.Slot == EquipmentSlot.LFinger || item.Slot == EquipmentSlot.RFinger;

        // Exact match for all other slots
        return item.Slot == targetSlot;
    }

    /// <summary>
    /// Display a list of equipment items with full stat summaries and numbering.
    /// Returns the displayed items for selection. Handles unidentified items.
    /// </summary>
    protected void DisplayEquipmentItemList(
        List<(Equipment item, bool isEquipped, EquipmentSlot? fromSlot, Item? source)> items,
        Character target, EquipmentSlot targetSlot)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var (item, isEquipped, fromSlot, _) = items[i];
            terminal.SetColor("bright_yellow");
            terminal.Write($"  {i + 1}. ");

            if (!item.IsIdentified)
            {
                terminal.SetColor("magenta");
                terminal.Write(Loc.Get("base.unidentified_slot", item.Slot.GetDisplayName()) + " ");
            }
            else
            {
                terminal.SetColor(item.GetRarityColor());
                terminal.Write(ItemNames.Display(item));
                WriteEquipmentStatSummary(item);
            }

            // v1.2.5: the slot and refusal notes continue the tail, wrapped under the item name
            int nameColumn = 5 + (i + 1).ToString().Length - 1;

            // Show if currently equipped by player
            if (isEquipped)
                UIHelper.WriteTail(terminal, nameColumn, ("cyan", $" {Loc.Get("base.your_slot", fromSlot?.GetDisplayName() ?? "")}"));

            // Check if target can use it
            if (item.IsIdentified && !item.CanEquip(target, out string reason))
                UIHelper.WriteTail(terminal, nameColumn, ("red", $" [{reason}]"));

            terminal.WriteLine("");
            if (item.IsIdentified)
                EquipmentComparison.WriteOutfit(terminal, target, targetSlot, item);
        }
    }

    /// <summary>
    /// Convert a legacy Item to an Equipment object for equipping to teammates/companions/spouses.
    /// Returns null if the item is not equippable (potions, food, etc.).
    /// </summary>
    protected Equipment? ConvertInventoryItemToEquipment(Item invItem)
    {
        // Skip non-equippable item types
        if (invItem.Type == ObjType.Food || invItem.Type == ObjType.Drink ||
            invItem.Type == ObjType.Potion)
            return null;

        // Skip magic items that aren't equippable (rings, necklaces, belts are OK)
        if (invItem.Type == ObjType.Magic)
        {
            int magicType = (int)invItem.MagicType;
            if (magicType != 5 && magicType != 10 && magicType != 9) // Fingers, Neck, Waist
                return null;
        }

        // Determine slot from ObjType
        var slot = invItem.Type switch
        {
            ObjType.Weapon => EquipmentSlot.MainHand,
            ObjType.Shield => EquipmentSlot.OffHand,
            ObjType.Body => EquipmentSlot.Body,
            ObjType.Head => EquipmentSlot.Head,
            ObjType.Arms => EquipmentSlot.Arms,
            ObjType.Hands => EquipmentSlot.Hands,
            ObjType.Legs => EquipmentSlot.Legs,
            ObjType.Feet => EquipmentSlot.Feet,
            ObjType.Waist => EquipmentSlot.Waist,
            ObjType.Neck => EquipmentSlot.Neck,
            ObjType.Face => EquipmentSlot.Face,
            ObjType.Fingers => EquipmentSlot.LFinger,
            ObjType.Abody => EquipmentSlot.Cloak,
            ObjType.Magic => (int)invItem.MagicType switch
            {
                5 => EquipmentSlot.LFinger,
                10 => EquipmentSlot.Neck,
                9 => EquipmentSlot.Waist,
                _ => EquipmentSlot.None
            },
            _ => EquipmentSlot.None
        };

        if (slot == EquipmentSlot.None)
            return null; // Unknown item type — can't convert to equipment

        // Use the same handedness as the player's inventory and slot picker.
        InventorySystem.GetHandedness(invItem, out var handedness, out var weaponType);
        if (invItem.Type == ObjType.Shield)
            weaponType = ShopItemGenerator.InferShieldType(invItem.Name);

        // Infer weight class for armor pieces
        var weightClass = ArmorWeightClass.None;
        if (slot.IsArmorSlot() && invItem.Type != ObjType.Weapon && invItem.Type != ObjType.Shield)
            weightClass = ShopItemGenerator.InferArmorWeightClass(GearSetFamilyResolver.ArmorTemplateOf(invItem));

        // Shared builder (single source of truth; carries every stat + LootEffects -- issue #112).
        return Character.BuildEquipmentFromItem(invItem, slot, handedness, weaponType, weightClass);
    }

    /// <summary>
    /// Filtered sell flow - lets players sell backpack items matching filters:
    /// by level gap, by Common rarity only, or by max gold value.
    /// Skips cursed and unidentified items automatically.
    /// </summary>
    protected async Task<bool> FilteredSellFromBackpack(ObjType[] validTypes, float fenceModifier)
    {
        if (currentPlayer.Inventory == null || currentPlayer.Inventory.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("shop.filter_none_found"));
            await terminal.WaitForKey();
            return false;
        }

        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("shop.filtered_sell_header"), "bright_yellow");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("shop.filter_menu_prompt"));
        terminal.WriteLine("");

        int defaultLevelGap = 5;
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  {Loc.Get("shop.filter_level_option", defaultLevelGap)}");
        terminal.WriteLine($"  {Loc.Get("shop.filter_value_option")}");
        terminal.WriteLine($"  {Loc.Get("shop.filter_rarity_option")}");
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("shop.filter_cancel")}");
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("ui.choice"));
        terminal.SetColor("white");
        var filterChoice = (await terminal.GetInput("")).Trim().ToUpper();

        List<Item> filtered;

        switch (filterChoice)
        {
            case "L":
                {
                    // Level-based filter
                    terminal.WriteLine("");
                    terminal.SetColor("white");
                    terminal.Write(Loc.Get("shop.filter_enter_level_gap", defaultLevelGap));
                    var gapInput = (await terminal.GetInput("")).Trim();
                    int levelGap = int.TryParse(gapInput, out int g) && g > 0 ? g : defaultLevelGap;
                    int maxItemLevel = Math.Max(1, currentPlayer.Level - levelGap);

                    filtered = currentPlayer.Inventory
                        .Where(i => i.IsIdentified && !i.IsCursed &&
                               validTypes.Contains(i.Type) &&
                               i.MinLevel <= maxItemLevel && i.MinLevel > 0)
                        .ToList();

                    if (filtered.Count == 0)
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine("");
                        terminal.WriteLine(Loc.Get("shop.filter_none_found"));
                        terminal.WriteLine(Loc.Get("shop.filter_level_label", maxItemLevel));
                        await terminal.WaitForKey();
                        return false;
                    }

                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("shop.filter_level_label", maxItemLevel));
                    break;
                }

            case "V":
                {
                    // Value-based filter
                    terminal.WriteLine("");
                    terminal.SetColor("white");
                    terminal.Write(Loc.Get("shop.filter_enter_max_value"));
                    var valInput = (await terminal.GetInput("")).Trim();
                    if (!long.TryParse(valInput, out long maxValue) || maxValue <= 0)
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine(Loc.Get("ui.cancelled"));
                        await terminal.WaitForKey();
                        return false;
                    }

                    filtered = currentPlayer.Inventory
                        .Where(i => i.IsIdentified && !i.IsCursed &&
                               validTypes.Contains(i.Type) &&
                               i.Value < maxValue)
                        .ToList();

                    if (filtered.Count == 0)
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine("");
                        terminal.WriteLine(Loc.Get("shop.filter_none_found"));
                        await terminal.WaitForKey();
                        return false;
                    }
                    break;
                }

            case "C":
                {
                    // Common rarity only - items with no special enchantments or loot effects
                    filtered = currentPlayer.Inventory
                        .Where(i => i.IsIdentified && !i.IsCursed &&
                               validTypes.Contains(i.Type) &&
                               (i.LootEffects == null || i.LootEffects.Count == 0) &&
                               !i.IsArtifact)
                        .ToList();

                    if (filtered.Count == 0)
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine("");
                        terminal.WriteLine(Loc.Get("shop.filter_none_found"));
                        await terminal.WaitForKey();
                        return false;
                    }
                    break;
                }

            default:
                return false;
        }

        // Show preview
        long totalGold = filtered.Sum(i => (long)((i.Value / 2) * fenceModifier));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("shop.filter_preview", filtered.Count, totalGold.ToString("N0")));
        terminal.WriteLine("");

        // List items being sold
        for (int i = 0; i < Math.Min(filtered.Count, 20); i++)
        {
            terminal.SetColor("gray");
            terminal.Write("  ");
            terminal.SetColor("white");
            terminal.Write(filtered[i].Name);
            terminal.SetColor("darkgray");
            long itemPrice = (long)((filtered[i].Value / 2) * fenceModifier);
            terminal.WriteLine($" - {itemPrice:N0}g");
        }
        if (filtered.Count > 20)
        {
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("shop.filter_more", filtered.Count - 20));
        }

        terminal.WriteLine("");
        terminal.SetColor("yellow");
        terminal.Write(Loc.Get("shop.filter_confirm", filtered.Count, totalGold.ToString("N0")));
        if (await terminal.AskYesNoAsync(""))
        {
            foreach (var item in filtered)
                currentPlayer.Inventory.Remove(item);
            currentPlayer.Gold += totalGold;
            currentPlayer.Statistics.RecordSale(totalGold, filtered.Count);
            DebugLogger.Instance.LogInfo("GOLD", $"FILTERED SELL: {currentPlayer.DisplayName} sold {filtered.Count} items for {totalGold:N0}g (gold now {currentPlayer.Gold:N0})");
            currentPlayer.RecalculateStats();

            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("shop.filter_sold", filtered.Count, totalGold.ToString("N0")));

            await SaveSystem.Instance.AutoSave(currentPlayer);
            await terminal.WaitForKey();
            return true;
        }

        return false;
    }
}
