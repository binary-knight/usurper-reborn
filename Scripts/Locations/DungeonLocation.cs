using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.Locations;
using UsurperRemake.Data;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using System;
using UsurperRemake.UI;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Channels;
using System.Threading.Tasks;

/// <summary>
/// Dungeon Location - Room-based exploration with atmosphere and tension
/// Features: Procedural floors, room navigation, feature interaction, combat, events
/// </summary>
public class DungeonLocation : BaseLocation
{
    internal List<Character> teammates = new();
    private int currentDungeonLevel = 1;
    // v0.60.7: max dungeon level reads GameConfig live so the admin-tunable
    // setting (server_config.max_dungeon_level) takes effect immediately
    // for the next floor change rather than being baked in at construction.
    private int maxDungeonLevel => GameConfig.MaxDungeonLevel;
    private Random dungeonRandom = Random.Shared;
    private DungeonTerrain currentTerrain = DungeonTerrain.Underground;

    // Legacy encounter chances (for old ExploreLevel fallback)
    private const float MonsterEncounterChance = 0.90f;
    private const float SpecialEventChance = 0.10f;

    // Current floor state
    private DungeonFloor currentFloor = null!;
    private bool inRoomMode = false; // Are we exploring a room?

    // 1.2.8: true while the player is on currentFloor in this visit (set once the floor is
    // generated or resumed, cleared at the next entry and on leaving). currentFloor itself is
    // kept as a cache after the player leaves, so a save may copy it only while this is true.
    private bool floorActiveForSave;

    /// <summary>
    /// v0.60.3: public accessor for the currently-occupied dungeon room. Used by
    /// LocationManager when building the GMCP Room.Info exits map and by other
    /// out-of-band emitters that need to read the live navigation graph without
    /// reaching into the private currentFloor field.
    /// </summary>
    public DungeonRoom? CurrentRoom => currentFloor?.GetCurrentRoom();

    // 1.3.24: the room the party walked into last and the room it came from. Kept in memory only: after a load, a
    // portal, the stairs or a step in from the entrance no way back is known, and RoomActions leaves Q open.
    private (int Floor, string Room, string From)? _cameFrom;

    // Player state tracking for tension
    private int consecutiveMonsterRooms = 0;
    private int roomsExploredThisFloor = 0;
    private bool hasCampedThisFloor = false;

    // Dungeon handles poison ticks on room movement, not on every menu input.
    // This prevents invalid keys and guide navigation from double-ticking poison.
    protected override bool SuppressBasePoisonTick => true;

    /// <summary>
    /// Invalidate the cached floor so it regenerates with current language on next entry.
    /// </summary>
    public void InvalidateFloorCache()
    {
        // Player report (Lv.73 Mystic Shaman, online): "If I change language in
        // /prefs from Hungarian to English while in the dungeon, I get an Object
        // reference not set to an instance of an object error." The /prefs flow
        // calls this method from BaseLocation.HandlePreferences, which can fire
        // from anywhere -- including while the player is standing in a dungeon
        // room. The dungeon location loop accesses currentFloor every redisplay
        // (room name, exits, status bar, action menu), and the loop never
        // re-enters EnterLocation after /prefs exits -- it just redraws.
        // Nulling currentFloor here therefore NREs on the next redisplay.
        //
        // A floor cached while in town may predate a reset scroll or a natural
        // respawn. Only a live visit owns changes, and a redraw is not a departure.
        if (floorActiveForSave && currentFloor != null && currentPlayer != null)
        {
            CopyFloorState(currentPlayer);
            var floorResult = GenerateOrRestoreFloor(currentPlayer, currentDungeonLevel);
            currentFloor = floorResult.Floor;
            roomsExploredThisFloor = currentFloor.Rooms.Count(r => r.IsExplored);
            hasCampedThisFloor = floorResult.RestedOnThisFloor; // v1.1.12
        }
        else
        {
            currentFloor = null!;
        }
    }

    // One-time tutorial flag stored in player.HintsShown
    private const string DUNGEON_TUTORIAL_FLAG = "dungeon_tutorial_v1";

    public DungeonLocation() : base(
        GameLocation.Dungeons,
        "The Dungeons",
        "You stand before the entrance to the ancient dungeons. Dark passages lead deep into the earth."
    ) { }

    protected override void SetupLocation()
    {
        base.SetupLocation();
        // Note: currentDungeonLevel is initialized in EnterLocation() when we have the actual player
    }

    public override async Task EnterLocation(Character player, TerminalEmulator term)
    {
        // Set base class fields so WriteSectionHeader/WriteDivider etc. work
        currentPlayer = player;
        terminal = term;
        _lastNavigationLine = null;
        _declinedCautious.Clear(); // v1.1.3: a new visit; the location object lives for the whole session
        _cameFrom = null;
        floorActiveForSave = false; // 1.2.8: a group follower or a blocked entry never owns currentFloor

        // Block entry if player is imprisoned
        if (player.DaysInPrison > 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.prisoner_blocked"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Prison);
            return;
        }

        // GROUP FOLLOWER CHECK: If this player is in a group but not the leader,
        // and the leader is already in the dungeon, enter as a follower instead.
        var group = GroupSystem.Instance?.GetGroupFor(player?.Name2 ?? "");
        if (group == null)
        {
            // Also check by username from session context
            var ctx = SessionContext.Current;
            if (ctx != null)
                group = GroupSystem.Instance?.GetGroupFor(ctx.Username);
        }
        if (group != null && !group.IsLeader(player?.Name2 ?? "") && !group.IsLeader(SessionContext.Current?.Username ?? ""))
        {
            if (group.IsInDungeon)
            {
                await EnterAsGroupFollower(player!, term, group);
                // After leaving the group dungeon, redirect to Main Street
                // (bare return would unwind the entire call stack and disconnect)
                throw new LocationExitException(GameLocation.MainStreet);
            }
            else
            {
                term.SetColor("yellow");
                term.WriteLine(Loc.Get("dungeon.group_leader_not_entered"));
                term.WriteLine(Loc.Get("dungeon.wait_for_leader"));
                await term.PressAnyKey();
                throw new LocationExitException(GameLocation.MainStreet);
            }
        }

        // CRITICAL: Clear teammates list at the start to prevent leaking from other saves
        // The list will be rebuilt by AddCompanionsToParty() and RestoreNPCTeammates()
        ForgetWaitMarks();   // 1.4.0 H: a wait never outlives the visit
        teammates.Clear();
        _lastCombatSplit = null;

        // Initialize dungeon level. Resume the floor the player was last on
        // (so leaving to shop / sell / regear and coming back drops you where
        // you left off, not at your character level). Falls back to character
        // level for a first-time entry (LastDungeonFloor == 0).
        // Player report: left at floor 40, regeared, re-entered and got snapped
        // to char level 50 and one-shot. Remembering the last floor fixes that.
        var playerLevel = player?.Level ?? 1;
        currentDungeonLevel = player != null && player.LastDungeonFloor > 0
            ? player.LastDungeonFloor
            : Math.Max(1, playerLevel);

        if (currentDungeonLevel > maxDungeonLevel)
            currentDungeonLevel = maxDungeonLevel;

        // Check if player is trying to skip an uncleared boss/seal floor
        // They can't enter floors beyond an uncleared special floor
        currentDungeonLevel = GetMaxAccessibleFloor(player, currentDungeonLevel);
        player!.CurrentLocation = $"Dungeon Floor {currentDungeonLevel}";
        player.LastDungeonFloor = currentDungeonLevel;

        // Generate or restore floor based on persistence state
        // CRITICAL: Also regenerate if we have a cached floor but no saved state for it
        // This handles the case where DungeonFloorStates was reset on game load but
        // currentFloor instance still exists from the previous session
        bool hasNoSavedState = !player.DungeonFloorStates.ContainsKey(currentDungeonLevel);

        // issue #108: a cached currentFloor can outlive a change made to the PERSISTED floor
        // state while the player was out of the dungeon. The Dungeon Reset Scroll (Magic Shop)
        // back-dates LastVisitedAt and clears RoomStates so monsters respawn, but it only
        // touches DungeonFloorStates, not this in-memory cache. Reusing the stale cache here
        // would leave isNewFloor=false, skip GenerateOrRestoreFloor, and silently ignore the
        // reset on re-entry (and a later SaveFloorState could overwrite the reset from the
        // stale, still-cleared cache, losing it permanently even across a relog). When the
        // persisted state says this floor should respawn, force a regenerate so the reset (or
        // a natural one-hour respawn that elapsed mid-session) actually takes effect. This is
        // narrower than nulling the cache on every dungeon exit: a plain town-and-back trip
        // with no pending respawn still resumes silently without replaying the entry screen.
        bool respawnPendingForCachedFloor = currentFloor != null
            && currentFloor.Level == currentDungeonLevel
            && !hasNoSavedState
            && player.DungeonFloorStates.TryGetValue(currentDungeonLevel, out var cachedFloorState)
            && !cachedFloorState.IsPermanentlyClear
            && cachedFloorState.ShouldRespawn();

        bool isNewFloor = currentFloor == null || currentFloor.Level != currentDungeonLevel || hasNoSavedState || respawnPendingForCachedFloor;
        if (isNewFloor)
        {
            // Check if we have saved state for this floor
            var floorResult = GenerateOrRestoreFloor(player, currentDungeonLevel);
            currentFloor = floorResult.Floor;
            bool wasRestored = floorResult.WasRestored;
            bool didRespawn = floorResult.DidRespawn;

            roomsExploredThisFloor = wasRestored ? currentFloor.Rooms.Count(r => r.IsExplored) : 0;
            // v1.1.12: the rest limit comes from the floor's saved state.
            hasCampedThisFloor = floorResult.RestedOnThisFloor;

            // Reset companion idle comment history so comments can repeat on new dungeon runs
            CompanionSystem.ResetIdleCommentHistory();

            // Track dungeon exploration statistics
            player.Statistics.RecordDungeonLevel(currentDungeonLevel);
            player.Statistics.RecordFloorExplored();

            // Track archetype - Explorer for dungeon exploration
            UsurperRemake.Systems.ArchetypeTracker.Instance.RecordDungeonExploration(currentDungeonLevel);

            // Show dramatic dungeon entrance art
            term.ClearScreen();
            if (GameConfig.ScreenReaderMode)
            {
                term.WriteLine("");
                term.SetColor("bright_red");
                term.WriteLine(Loc.Get("dungeon.sr_title"));
                term.SetColor("red");
                term.WriteLine(Loc.Get("dungeon.sr_subtitle"));
                term.WriteLine("");
            }
            else
            {
                await UsurperRemake.UI.ANSIArt.DisplayArtAnimated(
                    term,
                    UsurperRemake.UI.ANSIArt.DungeonEntranceFor(
                        Loc.Get("dungeon.sr_title"), Loc.Get("dungeon.sr_subtitle")),
                    40);
                term.WriteLine("");
            }
            term.SetColor("cyan");
            term.WriteLine($"  {Loc.Get("dungeon.floor", currentDungeonLevel)} - {GetThemeShortName(currentFloor.Theme)}");
            term.SetColor("gray");
            term.WriteLine($"  {GetThemeDescription(currentFloor.Theme)}");

            // v0.65.6 floor danger rating: telegraph how far above the player's
            // level this floor runs. Telemetry showed real deaths came from deep
            // pushes (floor >= player level) the player had no warning about.
            if (player != null)
            {
                int levelGap = currentDungeonLevel - player.Level;
                if (levelGap >= 6)
                {
                    term.SetColor("bright_red");
                    term.WriteLine($"  {Loc.Get("dungeon.danger_deadly", levelGap)}");
                }
                else if (levelGap >= 3)
                {
                    term.SetColor("red");
                    term.WriteLine($"  {Loc.Get("dungeon.danger_dangerous", levelGap)}");
                }
                else if (levelGap >= 1)
                {
                    term.SetColor("yellow");
                    term.WriteLine($"  {Loc.Get("dungeon.danger_risky", levelGap)}");
                }
            }

            // Show persistence status
            if (wasRestored && !didRespawn)
            {
                term.SetColor("bright_green");
                term.WriteLine(Loc.Get("dungeon.continuing"));
            }
            else if (didRespawn)
            {
                term.SetColor("yellow");
                term.WriteLine(Loc.Get("dungeon.respawned"));
                BroadcastDungeonRespawn();
            }

            // Remind player of active god save quests
            var saveQuestStory = StoryProgressionSystem.Instance;
            if (saveQuestStory != null)
            {
                foreach (var god in saveQuestStory.OldGodStates)
                {
                    if (god.Value.Status != GodStatus.Awakened) continue;
                    string godName = god.Key.ToString();
                    // Check the correct artifact for each god's save quest
                    var requiredArtifact = god.Key switch
                    {
                        OldGodType.Veloura => ArtifactType.SoulweaversLoom,
                        OldGodType.Aurelion => ArtifactType.SunforgedBlade,
                        _ => (ArtifactType?)null
                    };
                    bool hasArtifact = requiredArtifact != null && ArtifactSystem.Instance.HasArtifact(requiredArtifact.Value);
                    term.SetColor("bright_magenta");
                    if (hasArtifact)
                        term.WriteLine(Loc.Get("dungeon.god_awaits_return", godName));
                    else
                        term.WriteLine(Loc.Get("dungeon.god_awaits_rescue", godName));
                }
            }

            term.WriteLine("");
            term.SetColor("darkgray");
            await term.PressAnyKey(Loc.Get("dungeon.press_enter_continue"));
        }

        // 1.2.8: the player now stands on currentFloor, so a save copies it first
        floorActiveForSave = true;

        // Refresh bounty board quests based on player level
        QuestSystem.RefreshBountyBoard(player?.Level ?? 1, player?.Statistics?.DeepestDungeonLevel ?? 0);

        // Update quest progress for reaching this floor (dungeon entry)
        QuestSystem.OnDungeonFloorReached(player!, currentDungeonLevel, beginVisit: true);

        // Check for story events at milestone floors
        await CheckFloorStoryEvents(player!, term);

        // Add active companions to the teammates list
        await AddCompanionsToParty(player, term);

        // Restore NPC teammates (spouses, team members, lovers) from saved state
        await RestoreNPCTeammates(term);

        // v0.61.0 Beast Taming: if the player's active pet is a Combat beast, attach
        // it as a 5th-slot teammate. Passive pets are handled out-of-combat elsewhere.
        AddActivePetToParty(player, term);

        // Restore player echoes ONLY if not in a real player group
        // (real group members join live via EnterAsGroupFollower, not as AI echoes)
        var myGroup = GroupSystem.Instance?.GetGroupFor(SessionContext.Current?.Username ?? "");
        if (myGroup == null)
        {
            await RestorePlayerTeammates(term);
        }

        // Add royal mercenaries (hired bodyguards for king players)
        AddRoyalMercenariesToParty(player, term);

        // Defensive deduplication after all team restoration methods
        DeduplicateTeammates();
        ForgetWaitMarks();   // 1.3.8 H: an NPC object kept from an earlier session never brings a mark in

        // v0.65.4 companion chains: reset the one-beat-per-companion-per-visit pacing guard
        chainBeatsFiredThisVisit.Clear();

        // Check for dungeon entry fees for overleveled teammates
        // Player can always enter - unaffordable allies simply stay behind
        await CheckAndPayEntryFees(player, term);

        // Setup group dungeon mode: notify followers, mark group in-dungeon
        await SetupGroupDungeon(player, term);

        // v0.65.4: entered_dungeon onboarding event (session-gated, online-only). Splits the
        // character_created -> first_kill funnel gap so we can measure where players are lost.
        var dungeonFunnelCtx = UsurperRemake.Server.SessionContext.Current;
        if (dungeonFunnelCtx != null && !dungeonFunnelCtx.OnboardingDungeonRecorded
            && UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            dungeonFunnelCtx.OnboardingDungeonRecorded = true;
            try
            {
                (SaveSystem.Instance?.Backend as UsurperRemake.Systems.SqlSaveBackend)?.RecordOnboardingEvent(
                    dungeonFunnelCtx.Username ?? "", "entered_dungeon", dungeonFunnelCtx.ConnectionType);
            }
            catch { /* telemetry is decoration */ }
        }

        // v0.65.4: the first-dungeon hint used to print here and then get wiped by the tutorial's
        // ClearScreen on the exact entry it displays. Only show the hint when the tutorial is NOT
        // about to run (later floor-1 re-entries, after the tutorial is done); first-timers get the
        // comprehensive tutorial instead.
        bool willRunTutorial = currentDungeonLevel == 1 && !player.HintsShown.Contains(DUNGEON_TUTORIAL_FLAG);
        if (willRunTutorial)
        {
            bool accepted = await RunDungeonTutorial(player, term);
            if (!accepted)
            {
                // v1.0.5: a player who declines the tutorial used to get no movement guidance
                // at all (the flag was set and the hint branch below never ran). Show the short
                // hint and hold it, since the room render that follows clears the screen.
                if (HintSystem.Instance.TryShowHint(HintSystem.HINT_FIRST_DUNGEON, term, player.HintsShown))
                    await term.PressAnyKey();
            }
        }
        else
        {
            // v1.0.5: same hold as the decline path; DisplayLocation clears the screen.
            if (HintSystem.Instance.TryShowHint(HintSystem.HINT_FIRST_DUNGEON, term, player.HintsShown))
                await term.PressAnyKey();
        }

        // v1.1.12: explain lives once, on the first dungeon entry (online permadeath only).
        if (HintSystem.Instance.TryShowLivesHint(player, term))
            await term.PressAnyKey();

        // Captain Aldric's Mission — dungeon entry objective
        if (player.HintsShown.Contains("aldric_quest_active") && !player.HintsShown.Contains("quest_scout_enter_dungeon"))
        {
            player.HintsShown.Add("quest_scout_enter_dungeon");
            term.WriteLine("");
            term.SetColor("bright_green");
            term.WriteLine($"  {Loc.Get("aldric_quest.dungeon_entered")}");
            term.SetColor("yellow");
            term.WriteLine($"  {Loc.Get("aldric_quest.dungeon_updated")}");
            term.SetColor("white");
            term.WriteLine("");
        }

        // Combat uses a snapshot. Keep this visit's roster in sync even if the player flees.
        var companions = CompanionSystem.Instance;
        companions.OnCompanionDeath += RemoveFallenCompanion;
        try
        {
            // Floor 5 Guardian - one-time mini-boss for new players (v0.52.0)
            if (currentDungeonLevel == 5 && !player.HintsShown.Contains("floor5_guardian_defeated"))
            {
                await ShowFloor5Guardian(player, term);
                // If the player died, don't continue into the dungeon
                if (player.HP <= 0) return;
            }

            // Show NG+ world modifiers on dungeon entry (v0.52.0)
            ShowNgPlusModifiers(term, StoryProgressionSystem.Instance?.CurrentCycle ?? 1);

            // Mark NPC teammates as engaged so the world sim won't kill them
            foreach (var mate in teammates)
            {
                if (mate is NPC npcMate) npcMate.IsInConversation = true;
            }

            // Call base to enter the location loop
            await base.EnterLocation(player, term);
        }
        finally
        {
            companions.OnCompanionDeath -= RemoveFallenCompanion;
            // 1.3.8 H: leaving the dungeon by any exit (town, death, teleport, rescue, log out, disconnect)
            // brings every waiting ally back, one line each.
            EndVisitWaits();

            // Release NPC teammates when leaving the dungeon.
            // v0.64.1 audit fix: ALSO release on the LIVE ActiveNPCs object
            // (v0.57.2 orphan pattern). In online mode a world-state reload
            // mid-dungeon rebuilds the NPC list; the party holds the OLD
            // orphaned object, so clearing only the held reference left the
            // live twin permanently flagged -- immune to world-sim death AND
            // un-interactable (CanInteract checks !IsInConversation) -- and
            // the WorldSimService reload-preservation would then re-assert it
            // forever.
            foreach (var mate in teammates)
            {
                if (mate is NPC npcMate)
                {
                    npcMate.IsInConversation = false;
                    var live = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ActiveNPCs?
                        .FirstOrDefault(n => n.ID == npcMate.ID);
                    if (live != null && !ReferenceEquals(live, npcMate))
                        live.IsInConversation = false;
                }
            }

            // Clean up group dungeon state when leader leaves
            CleanupGroupDungeonOnLeaderExit(player);
        }
    }

    /// <summary>
    /// Guided dungeon tutorial for new players — one-time, skippable.
    /// Teaches floor navigation, rooms, combat, potions, events, features, and rest.
    /// </summary>
    /// <returns>True if the player accepted and completed the tutorial, false if they declined.</returns>
    private async Task<bool> RunDungeonTutorial(Character player, TerminalEmulator term)
    {
        bool isSR = GameConfig.ScreenReaderMode;
        bool isBBS = IsBBSSession;

        // ── Ask if they want the tutorial ─────────────────────────────────────
        term.ClearScreen();
        if (isSR)
        {
            term.WriteLine($"=== {Loc.Get("dungeon.tut.welcome_title")} ===", "bright_yellow");
            term.WriteLine(Loc.Get("dungeon.tut.welcome_sr"), "white");
        }
        else
        {
            term.WriteLine("╔══════════════════════════════════════════════════════════╗", "bright_yellow");
            string wtitle = Loc.Get("dungeon.tut.welcome_title");
            int pad = Math.Max(0, (56 - TextWidth.Width(wtitle)) / 2);
            term.WriteLine("║ " + new string(' ', pad) + wtitle + new string(' ', Math.Max(0, 56 - pad - TextWidth.Width(wtitle))) + " ║", "bright_yellow");
            term.WriteLine("╚══════════════════════════════════════════════════════════╝", "bright_yellow");
        }
        term.WriteLine("");
        term.WriteLine(Loc.Get("dungeon.tut.intro1"), "white");
        term.WriteLine(Loc.Get("dungeon.tut.intro2"), "gray");
        term.WriteLine(Loc.Get("dungeon.tut.intro3"), "gray");
        term.WriteLine("");
        term.WriteLine(Loc.Get("dungeon.tut.intro_skip"), "darkgray");
        term.WriteLine("");

        // v1.1.15: yesno-convert-a, strict (Y/N)
        bool tutorialAns = await term.AskYesNoAsync(Loc.Get(isSR ? "dungeon.tut.prompt_sr" : "dungeon.tut.prompt"));

        // Mark as seen regardless of choice so we never ask again
        player.HintsShown.Add(DUNGEON_TUTORIAL_FLAG);

        if (!tutorialAns)
        {
            term.WriteLine(Loc.Get("dungeon.tut.declined"), "gray");
            await Pacing.Wait(1200);
            return false;
        }

        // Helper to show a tutorial page and wait for the player to continue
        async Task Page(string title, string titleColor, List<(string text, string color)> lines)
        {
            term.ClearScreen();
            if (isSR)
            {
                term.WriteLine($"=== {title.ToUpper()} ===", titleColor);
            }
            else
            {
                string bar = new string('─', Math.Min(TextWidth.Width(title) + 4, 60));
                term.WriteLine($"┌─ {title} ─" + new string('─', Math.Max(0, 56 - TextWidth.Width(title))) + "┐", titleColor);
            }
            term.WriteLine("");
            foreach (var (text, color) in lines)
                term.WriteLine(text, color);
            term.WriteLine("");
            await term.PressAnyKey();
        }

        // ── Screen 1: The Floor Map ────────────────────────────────────────────
        await Page(Loc.Get("dungeon.tut.p1.title"), "cyan", new()
        {
            (Loc.Get("dungeon.tut.p1.l1"), "white"),
            (Loc.Get("dungeon.tut.p1.l2"), "gray"),
            ("", "white"),
            (Loc.Get(isBBS ? "dungeon.tut.p1.map_here_bbs" : "dungeon.tut.p1.map_here"), "bright_yellow"),
            (Loc.Get(isBBS ? "dungeon.tut.p1.map_unexplored_bbs" : "dungeon.tut.p1.map_unexplored"), "darkgray"),
            (Loc.Get(isBBS ? "dungeon.tut.p1.map_cleared_bbs" : "dungeon.tut.p1.map_cleared"), "green"),
            (Loc.Get(isBBS ? "dungeon.tut.p1.map_monsters_bbs" : "dungeon.tut.p1.map_monsters"), "red"),
            (Loc.Get(isBBS ? "dungeon.tut.p1.map_stairs_bbs" : "dungeon.tut.p1.map_stairs"), "blue"),
            (Loc.Get(isBBS ? "dungeon.tut.p1.map_boss_bbs" : "dungeon.tut.p1.map_boss"), "bright_red"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p1.move1"), "gray"),
            (Loc.Get("dungeon.tut.p1.move2"), "white"),
        });

        // ── Screen 2: Entering a Room ──────────────────────────────────────────
        await Page(Loc.Get("dungeon.tut.p2.title"), "cyan", new()
        {
            (Loc.Get("dungeon.tut.p2.l1"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p2.mon"), "red"),
            (Loc.Get("dungeon.tut.p2.tre"), "bright_yellow"),
            (Loc.Get("dungeon.tut.p2.evt"), "magenta"),
            (Loc.Get("dungeon.tut.p2.feat"), "cyan"),
            (Loc.Get("dungeon.tut.p2.stairs"), "blue"),
            (Loc.Get("dungeon.tut.p2.safe"), "green"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p2.l8"), "gray"),
            (Loc.Get("dungeon.tut.p2.l9"), "gray"),
        });

        // ── Screen 3: Combat ──────────────────────────────────────────────────
        await Page(Loc.Get("dungeon.tut.p3.title"), "cyan", new()
        {
            (Loc.Get("dungeon.tut.p3.l1"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p3.a"), "bright_green"),
            (Loc.Get("dungeon.tut.p3.d"), "bright_green"),
            (Loc.Get("dungeon.tut.p3.p"), "bright_green"),
            (Loc.Get("dungeon.tut.p3.s"), "bright_green"),
            (Loc.Get("dungeon.tut.p3.t"), "bright_green"),
            (Loc.Get("dungeon.tut.p3.e"), "bright_green"),
            (Loc.Get("dungeon.tut.p3.num"), "bright_green"),
            (Loc.Get("dungeon.tut.p3.r"), "yellow"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p3.tip"), "darkgray"),
        });

        // ── Screen 4: Potions & Healing ───────────────────────────────────────
        await Page(Loc.Get("dungeon.tut.p4.title"), "cyan", new()
        {
            (Loc.Get("dungeon.tut.p4.l1"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p4.l2"), "bright_green"),
            (Loc.Get("dungeon.tut.p4.l3"), "bright_green"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p4.l4"), "gray"),
            (Loc.Get("dungeon.tut.p4.src1"), "white"),
            (Loc.Get("dungeon.tut.p4.src2"), "white"),
            (Loc.Get("dungeon.tut.p4.src3"), "white"),
            (Loc.Get("dungeon.tut.p4.src4"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p4.l9"), "darkgray"),
        });

        // ── Screen 5: Healing Teammates ───────────────────────────────────────
        await Page(Loc.Get("dungeon.tut.p5.title"), "cyan", new()
        {
            (Loc.Get("dungeon.tut.p5.l1"), "white"),
            (Loc.Get("dungeon.tut.p5.l2"), "gray"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p5.aid"), "bright_green"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p5.l4"), "gray"),
            (Loc.Get("dungeon.tut.p5.l5"), "red"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p5.l6"), "darkgray"),
            (Loc.Get("dungeon.tut.p5.l7"), "darkgray"),
        });

        // ── Screen 6: Events & Investigate ───────────────────────────────────
        await Page(Loc.Get("dungeon.tut.p6.title"), "cyan", new()
        {
            (Loc.Get("dungeon.tut.p6.l1"), "white"),
            (Loc.Get("dungeon.tut.p6.l2"), "bright_green"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p6.l3"), "gray"),
            (Loc.Get("dungeon.tut.p6.e1"), "white"),
            (Loc.Get("dungeon.tut.p6.e2"), "white"),
            (Loc.Get("dungeon.tut.p6.e3"), "white"),
            (Loc.Get("dungeon.tut.p6.e4"), "white"),
            (Loc.Get("dungeon.tut.p6.e5"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p6.l9"), "gray"),
            (Loc.Get("dungeon.tut.p6.l10"), "darkgray"),
        });

        // ── Screen 7: Examine Features ────────────────────────────────────────
        await Page(Loc.Get("dungeon.tut.p7.title"), "cyan", new()
        {
            (Loc.Get("dungeon.tut.p7.l1"), "white"),
            (Loc.Get("dungeon.tut.p7.l2"), "bright_green"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p7.l3"), "gray"),
            (Loc.Get("dungeon.tut.p7.f1"), "white"),
            (Loc.Get("dungeon.tut.p7.f2"), "white"),
            (Loc.Get("dungeon.tut.p7.f3"), "white"),
            (Loc.Get("dungeon.tut.p7.f4"), "white"),
            (Loc.Get("dungeon.tut.p7.f5"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p7.l9"), "darkgray"),
        });

        // ── Screen 8: Rest, Return & Tips ─────────────────────────────────────
        // 1.3.10 (play test B11): the reach rule from the table the level change uses (it said +-10 for every level)
        var reachLines = FloorReachRuleLines(73);
        var reachRows = reachLines.Select((l, i) => (i == 0 ? Loc.Get("dungeon.tut.p8.t1", l) : "    " + l, "white")).ToList();
        await Page(Loc.Get("dungeon.tut.p8.title"), "cyan", new List<(string text, string color)>
        {
            (Loc.Get("dungeon.tut.p8.l1"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p8.camp"), "bright_green"),
            (Loc.Get("dungeon.tut.p8.quit"), "bright_green"),
            (Loc.Get("dungeon.tut.p8.map"), "bright_green"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p8.tips"), "gray"),
        }.Concat(reachRows).Concat(new List<(string text, string color)>
        {
            (Loc.Get("dungeon.tut.p8.t2"), "white"),
            (Loc.Get("dungeon.tut.p8.t3"), "white"),
            (Loc.Get("dungeon.tut.p8.t4"), "white"),
            (Loc.Get("dungeon.tut.p8.t5"), "white"),
            (Loc.Get("dungeon.tut.p8.t6"), "white"),
            ("", "white"),
            (Loc.Get("dungeon.tut.p8.outro"), "bright_yellow"),
        }).ToList());

        term.WriteLine(Loc.Get("dungeon.tut.complete"), "bright_green");
        await Pacing.Wait(1500);
        return true;
    }

    /// <summary>Shows the NG+ world modifiers on dungeon entry (v0.52.0); nothing before cycle 2.</summary>
    private static void ShowNgPlusModifiers(TerminalEmulator term, int ngCycle)
    {
        if (ngCycle < 2) return;
        term.SetColor("bright_magenta");
        term.WriteLine("");
        term.WriteLine($"  {Loc.Get("dungeon.ngplus_active")}");
        term.WriteLine($"    {Loc.Get("dungeon.ngplus_empowered_line")}");
        if (ngCycle >= 3) term.WriteLine($"    {Loc.Get("dungeon.ngplus_ancient_line")}");
        if (ngCycle >= 4) term.WriteLine($"    {Loc.Get("dungeon.ngplus_convergence_line")}");
        term.SetColor("white");
        term.WriteLine("");
    }

    /// <summary>The Floor 5 Guardian's defeat lines and the gold it drops.</summary>
    private static void ShowGuardianVictory(TerminalEmulator term, long bonusGold)
    {
        term.WriteLine("");
        term.SetColor("bright_green");
        term.WriteLine($"  {Loc.Get("dungeon.guardian_falls")}");
        term.WriteLine("");
        term.SetColor("cyan");
        term.WriteLine($"  {Loc.Get("dungeon.guardian_proven_worthy")}");
        term.WriteLine($"  {Loc.Get("dungeon.guardian_deeper_await")}");
        term.WriteLine("");
        term.SetColor("bright_yellow");
        term.WriteLine($"  {Loc.Get("dungeon.guardian_drops_gold", $"{bonusGold:N0}")}");
        term.WriteLine("");
    }

    /// <summary>
    /// Floor 5 Dungeon Guardian — a one-time mini-boss encounter for new players.
    /// Gives an early boss-fight milestone before the deeper dungeon challenges.
    /// If the player flees, the guardian will appear again on next visit.
    /// </summary>
    private async Task ShowFloor5GuardianIntro(Character player, TerminalEmulator term)
    {
        term.ClearScreen();
        term.WriteLine("");
        term.SetColor("bright_red");
        term.WriteLine("  " + Loc.Get("dungeon.tut.guardian_blocks"));
        term.WriteLine("");
        term.SetColor("yellow");
        term.WriteLine("  " + Loc.Get("dungeon.tut.guardian_rises1"));
        term.WriteLine("  " + Loc.Get("dungeon.tut.guardian_rises2"));
        term.WriteLine("  " + Loc.Get("dungeon.tut.guardian_rises3"));
        term.WriteLine("");
        term.SetColor("gray");
        term.WriteLine("  " + Loc.Get("dungeon.tut.guardian_quote"));
        term.WriteLine("");
        // This fight can begin before the first dungeon prompt.
        ShowChangedCombatSplit(player);
        await term.PressAnyKey();
    }

    private async Task ShowFloor5Guardian(Character player, TerminalEmulator term)
    {
        await ShowFloor5GuardianIntro(player, term);

        // Generate the guardian as a regular monster scaled for floor 5 (not mini-boss — too hard for support classes)
        var guardian = MonsterGenerator.GenerateMonster(5, isBoss: false, isMiniBoss: false);
        guardian.Name = MonsterNames.FromKey("dungeon.guardian_name");   // v1.2.5: stored English, shown by MonsterNames
        guardian.MonsterColor = "bright_red";
        guardian.CanSpeak = true;
        guardian.Phrase = Loc.Get("dungeon.guardian_phrase");
        guardian.PhraseInLanguage = () => Loc.Get("dungeon.guardian_phrase");

        // Run full combat using the same pattern as room combat
        var combatEngine = new CombatEngine(terminal);
        var combatResult = await combatEngine.PlayerVsMonsters(player, new List<Monster> { guardian }, teammates);
        DropFallenGroupedPlayers(); // v1.2 (design item B)
        await FinishFloor5Guardian(player, term, combatResult);
    }

    internal async Task FinishFloor5Guardian(Character player, TerminalEmulator term, CombatResult combatResult)
    {

        if (combatResult.Outcome == CombatOutcome.Victory)
        {
            // Mark as defeated so the guardian won't appear again
            player.HintsShown.Add("floor5_guardian_defeated");

            // Bonus gold reward
            long bonusGold = 1000;
            player.Gold += bonusGold;
            player.Statistics.RecordGoldChange(player.Gold);
            ShowGuardianVictory(term, bonusGold);

            await term.PressAnyKey();

            // Unlock achievement
            AchievementSystem.TryUnlock(player, "guardian_slayer");
        }
        else if (combatResult.ShouldReturnToTemple)
        {
            // Player died and was resurrected — exit dungeon
            term.SetColor("yellow");
            term.WriteLine(Loc.Get("dungeon.awaken_temple"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Temple);
            return;
        }
        // If fled, they'll encounter the guardian again next time (no flag set)
    }

    /// <summary>
    /// Check and trigger story events when entering key dungeon floors
    /// This ensures the player experiences the main narrative at appropriate levels
    /// </summary>
    private async Task CheckFloorStoryEvents(Character player, TerminalEmulator term)
    {
        // 1.3.10: a quest target placed on this floor is announced on arrival
        if (QuestSystem.FindPlacedTarget(player, currentDungeonLevel) is { } placedHere)
        {
            term.SetColor("bright_cyan");
            UsurperRemake.UI.UIHelper.WriteWrapped(term, Loc.Get("quest.placed.floor_hint", QuestSystem.PlacedTargetName(placedHere.Objective)));
        }

        // Check for PreFloor70 Stranger encounter on floors 60-69
        if (currentDungeonLevel >= 60 && currentDungeonLevel <= 69)
        {
            var strangerSystem = UsurperRemake.Systems.StrangerEncounterSystem.Instance;
            // Only queue if Noctura encounter is pending (floor 70 not yet cleared)
            var story70 = StoryProgressionSystem.Instance;
            bool nocturaNotYetFaced = !story70.HasStoryFlag("noctura_combat_start") &&
                                       !story70.HasStoryFlag("noctura_ally");
            if (nocturaNotYetFaced &&
                !strangerSystem.CompletedScriptedEncounters.Contains(UsurperRemake.Systems.ScriptedEncounterType.PreFloor70) &&
                strangerSystem.EncountersHad >= 3)
            {
                strangerSystem.QueueScriptedEncounter(UsurperRemake.Systems.ScriptedEncounterType.PreFloor70);
            }

            // Check if a scripted encounter is ready right now (dungeon location)
            var scriptedEncounter = strangerSystem.GetPendingScriptedEncounter("Dungeon", player);
            if (scriptedEncounter != null)
            {
                await DisplayScriptedStrangerEncounter(scriptedEncounter);
            }
        }

        // Also queue TheMidgameLesson and TheRevelation based on player level
        {
            var strangerSystem = UsurperRemake.Systems.StrangerEncounterSystem.Instance;
            if (player.Level >= 40 && strangerSystem.EncountersHad >= 3 &&
                !strangerSystem.CompletedScriptedEncounters.Contains(UsurperRemake.Systems.ScriptedEncounterType.TheMidgameLesson))
            {
                strangerSystem.QueueScriptedEncounter(UsurperRemake.Systems.ScriptedEncounterType.TheMidgameLesson);
            }

            int resolvedGods = StoryProgressionSystem.Instance?.OldGodStates?.Count(g => g.Value.Status != GodStatus.Unknown) ?? 0;
            if (player.Level >= 55 && strangerSystem.EncountersHad >= 5 && resolvedGods >= 2 &&
                !strangerSystem.CompletedScriptedEncounters.Contains(UsurperRemake.Systems.ScriptedEncounterType.TheRevelation))
            {
                strangerSystem.QueueScriptedEncounter(UsurperRemake.Systems.ScriptedEncounterType.TheRevelation);
            }
        }

        // Check if there's a Seal on this floor that the player hasn't collected
        var sealSystem = SevenSealsSystem.Instance;
        var sealType = sealSystem.GetSealForFloor(currentDungeonLevel);

        // Debug: Show seal status for seal floors
        int[] sealFloors = { 15, 30, 45, 60, 80, 99 };
        var story = StoryProgressionSystem.Instance;
        if (sealFloors.Contains(currentDungeonLevel))
        {
            // Count seal-appropriate rooms on this floor
            int sealRoomCount = currentFloor.Rooms.Count(r =>
                r.Type == RoomType.Shrine ||
                r.Type == RoomType.LoreLibrary ||
                r.Type == RoomType.SecretVault ||
                r.Type == RoomType.MeditationChamber);

            // Show seal info to player on seal floors (if seal not yet collected)
            if (sealType.HasValue)
            {
                term.SetColor("bright_yellow");
                term.WriteLine(Loc.Get("dungeon.seal_on_floor", sealSystem.GetSeal(sealType.Value)!.Name));
                term.WriteLine(Loc.Get("dungeon.seal_rooms_available", sealRoomCount));
                term.SetColor("white");
            }
            else
            {
                term.SetColor("gray");
                term.WriteLine(Loc.Get("dungeon.seal_already_collected"));
                term.SetColor("white");
            }
        }

        if (sealType.HasValue)
        {
            // Mark that this floor has an uncollected seal - will be found during exploration
            currentFloor.HasUncollectedSeal = true;
            currentFloor.SealType = sealType.Value;
        }

        // Trigger story events at milestone floors (first time only)
        string floorVisitedFlag = $"dungeon_floor_{currentDungeonLevel}_visited";

        if (!story!.HasStoryFlag(floorVisitedFlag))
        {
            story.SetStoryFlag(floorVisitedFlag, true);

            // Story milestone events
            await TriggerFloorStoryEvent(player, term);
        }

        // Quest-dependent events that must fire on every entry (not just first visit)
        // because the quest flag may not exist yet when the floor is first visited
        await CheckQuestDependentFloorEvents(player, term);
    }

    /// <summary>
    /// Floor events that depend on quest state and must re-check on every entry,
    /// not just the first visit. Handles cases where a player visits a floor before
    /// having the required quest flag, then returns later with it active.
    /// </summary>
    private async Task CheckQuestDependentFloorEvents(Character player, TerminalEmulator term)
    {
        // 1.3.10: the moral paradoxes of floors 25, 65 and 80 are offered on any entry once their
        // prerequisite is met (a seal, an artifact, a god's fate), not only on a first visit
        await OfferFloorParadox(player, term);

        switch (currentDungeonLevel)
        {
            case 85:
                // Aurelion save quest return - triggers when entering floor 85 with the Sunforged Blade
                {
                    var story85 = StoryProgressionSystem.Instance;
                    if (story85.OldGodStates.TryGetValue(OldGodType.Aurelion, out var aurelionState) &&
                        aurelionState.Status == GodStatus.Awakened &&
                        ArtifactSystem.Instance.HasArtifact(ArtifactType.SunforgedBlade))
                    {
                        term.WriteLine("");
                        term.SetColor("bright_yellow");
                        term.WriteLine(Loc.Get("dungeon.sunforged_corridor"));
                        await Pacing.Wait(1500);
                        term.SetColor("bright_cyan");
                        term.WriteLine(Loc.Get("dungeon.sunforged_humming"));
                        await Pacing.Wait(1500);
                        term.WriteLine("");

                        var saveResult = await OldGodBossSystem.Instance.CompleteSaveQuest(player, OldGodType.Aurelion, term);
                        await HandleGodEncounterResult(saveResult, player, term);

                        if (saveResult.Outcome == BossOutcome.Saved && currentFloor != null)
                        {
                            currentFloor.BossDefeated = true;
                        }
                    }
                }
                break;

            case 90:
                // Sunforged Blade discovery - triggered by Aurelion's save quest
                if (StoryProgressionSystem.Instance.HasStoryFlag("aurelion_save_quest") &&
                    !ArtifactSystem.Instance.HasArtifact(ArtifactType.SunforgedBlade))
                {
                    await ShowStoryMoment(term, Loc.Get("dungeon.sunforged_title"),
                        new[] {
                            Loc.Get("dungeon.sunforged_1"),
                            Loc.Get("dungeon.sunforged_2"),
                            Loc.Get("dungeon.sunforged_3"),
                            "",
                            Loc.Get("dungeon.sunforged_4"),
                            Loc.Get("dungeon.sunforged_5"),
                        }, "bright_yellow");

                    // Grant the artifact
                    await ArtifactSystem.Instance.CollectArtifact(player, ArtifactType.SunforgedBlade, term);

                    term.WriteLine("");
                    term.SetColor("bright_yellow");
                    term.WriteLine(Loc.Get("dungeon.sunforged_warm"));
                    term.WriteLine(Loc.Get("dungeon.sunforged_return"), "yellow");
                }
                break;

            case 95:
                // Moral Paradox: Destroy Darkness (requires Sunforged Blade)
                if (MoralParadoxSystem.Instance.IsParadoxAvailable("destroy_darkness", player))
                {
                    await MoralParadoxSystem.Instance.PresentParadox("destroy_darkness", player, term);
                }
                break;
        }
    }

    /// <summary>1.3.10: the paradox each floor offers on any entry (floor 95 keeps its own two checks below).</summary>
    internal static string? FloorParadoxId(int floor) => floor switch
    {
        25 => "possessed_child",
        65 => "velouras_cure",
        80 => "free_terravok",
        _ => null
    };

    /// <summary>1.3.10: offers this floor's paradox when it is available; floor 65 keeps its lead-in moment.</summary>
    private async Task OfferFloorParadox(Character player, TerminalEmulator term)
    {
        var id = FloorParadoxId(currentDungeonLevel);
        if (id == null || !MoralParadoxSystem.Instance.IsParadoxAvailable(id, player))
            return;
        if (id == "velouras_cure")
        {
            term.WriteLine("");
            await ShowStoryMoment(term, Loc.Get("dungeon.story_soulweaver_price_title"),
                new[] {
                    Loc.Get("dungeon.story_soulweaver_price_1"),
                    Loc.Get("dungeon.story_soulweaver_price_2"),
                }, "bright_magenta");
        }
        await MoralParadoxSystem.Instance.PresentParadox(id, player, term);
    }

    /// <summary>
    /// Trigger narrative events at key dungeon floors
    /// </summary>
    private async Task TriggerFloorStoryEvent(Character player, TerminalEmulator term)
    {
        switch (currentDungeonLevel)
        {
            case 10:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_depths_title"),
                    new[] {
                        Loc.Get("dungeon.story_depths_1"),
                        Loc.Get("dungeon.story_depths_2"),
                        "",
                        Loc.Get("dungeon.story_depths_3"),
                        Loc.Get("dungeon.story_depths_4"),
                        "",
                        Loc.Get("dungeon.story_depths_5")
                    }, "cyan");
                break;

            case 15:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_battlefield_title"),
                    new[] {
                        Loc.Get("dungeon.story_battlefield_1"),
                        Loc.Get("dungeon.story_battlefield_2"),
                        "",
                        Loc.Get("dungeon.story_battlefield_3"),
                        Loc.Get("dungeon.story_battlefield_4"),
                        "",
                        Loc.Get("dungeon.story_battlefield_5"),
                        "",
                        Loc.Get("dungeon.story_battlefield_6", SevenSealsSystem.Instance.GetSeal(SealType.FirstWar)!.Name),
                        Loc.Get("dungeon.story_battlefield_7")
                    }, "dark_red");
                StoryProgressionSystem.Instance.SetStoryFlag("knows_about_seals", true);
                break;

            case 25:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_whispers_title"),
                    new[] {
                        Loc.Get("dungeon.story_whispers_1"),
                        Loc.Get("dungeon.story_whispers_2"),
                        "",
                        Loc.Get("dungeon.story_whispers_3"),
                        Loc.Get("dungeon.story_whispers_4"),
                        "",
                        Loc.Get("dungeon.story_whispers_5"),
                        Loc.Get("dungeon.story_whispers_6")
                    }, "bright_cyan");
                StoryProgressionSystem.Instance.SetStoryFlag("heard_whispers", true);
                // 1.3.10: the Possessed Child is offered in CheckQuestDependentFloorEvents (every entry)
                break;

            case 30:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_shrine_title"),
                    new[] {
                        Loc.Get("dungeon.story_shrine_1"),
                        Loc.Get("dungeon.story_shrine_2"),
                        "",
                        Loc.Get("dungeon.story_shrine_3"),
                        Loc.Get("dungeon.story_shrine_4"),
                        Loc.Get("dungeon.story_shrine_5"),
                        "",
                        Loc.Get("dungeon.story_shrine_6"),
                        "",
                        Loc.Get("dungeon.story_shrine_7", SevenSealsSystem.Instance.GetSeal(SealType.Corruption)!.Name)
                    }, "dark_magenta");
                break;

            case 40:
                // Veloura save quest return - triggers when entering floor 40 with the Loom
                {
                    var story40 = StoryProgressionSystem.Instance;
                    if (story40.OldGodStates.TryGetValue(OldGodType.Veloura, out var velouraState) &&
                        velouraState.Status == GodStatus.Awakened &&
                        ArtifactSystem.Instance.HasArtifact(ArtifactType.SoulweaversLoom))
                    {
                        term.WriteLine("");
                        term.SetColor("bright_magenta");
                        term.WriteLine(Loc.Get("dungeon.veloura_warmth"));
                        await Pacing.Wait(1500);
                        term.SetColor("bright_cyan");
                        term.WriteLine(Loc.Get("dungeon.veloura_senses"));
                        await Pacing.Wait(1500);
                        term.WriteLine("");

                        var saveResult = await OldGodBossSystem.Instance.CompleteSaveQuest(player, OldGodType.Veloura, term);
                        await HandleGodEncounterResult(saveResult, player, term);

                        if (saveResult.Outcome == BossOutcome.Saved && currentFloor != null)
                        {
                            currentFloor.BossDefeated = true;
                        }
                    }
                }
                break;

            case 45:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_prison_title"),
                    new[] {
                        Loc.Get("dungeon.story_prison_1"),
                        Loc.Get("dungeon.story_prison_2"),
                        "",
                        Loc.Get("dungeon.story_prison_3"),
                        Loc.Get("dungeon.story_prison_4"),
                        "",
                        Loc.Get("dungeon.story_prison_5"),
                        Loc.Get("dungeon.story_prison_6"),
                        "",
                        Loc.Get("dungeon.story_prison_7", SevenSealsSystem.Instance.GetSeal(SealType.Imprisonment)!.Name)
                    }, "gray");
                StoryProgressionSystem.Instance.AdvanceChapter(StoryChapter.TheWhispers);
                break;

            case 60:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_oracle_title"),
                    new[] {
                        Loc.Get("dungeon.story_oracle_1"),
                        Loc.Get("dungeon.story_oracle_2"),
                        "",
                        Loc.Get("dungeon.story_oracle_3"),
                        Loc.Get("dungeon.story_oracle_4"),
                        Loc.Get("dungeon.story_oracle_5"),
                        "",
                        Loc.Get("dungeon.story_oracle_6"),
                        Loc.Get("dungeon.story_oracle_7"),
                        "",
                        Loc.Get("dungeon.story_oracle_8", SevenSealsSystem.Instance.GetSeal(SealType.Prophecy)!.Name)
                    }, "bright_cyan");
                StoryProgressionSystem.Instance.SetStoryFlag("knows_prophecy", true);

                // MAELKETH ENCOUNTER - First Old God boss
                if (OldGodBossSystem.Instance.CanEncounterBoss(player, OldGodType.Maelketh))
                {
                    term.WriteLine("");
                    term.WriteLine(Loc.Get("dungeon.ground_trembles"), "bright_red");
                    await Pacing.Wait(2000);

                    term.WriteLine(Loc.Get("dungeon.face_maelketh"), "yellow");
                    // v1.1.15: yesno-convert-a, strict (Y/N)
                    if (await term.AskYesNoAsync("> "))
                    {
                        var result = await OldGodBossSystem.Instance.StartBossEncounter(player, OldGodType.Maelketh, term, teammates);
                        await HandleGodEncounterResult(result, player, term);
                    }
                    else
                    {
                        term.WriteLine(Loc.Get("dungeon.god_retreats"), "gray");
                    }
                }
                break;

            // 1.3.10: floor 65 (Veloura's Cure) moved to CheckQuestDependentFloorEvents (every entry)

            case 75:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_echoes_title"),
                    new[] {
                        Loc.Get("dungeon.story_echoes_1"),
                        Loc.Get("dungeon.story_echoes_2"),
                        "",
                        Loc.Get("dungeon.story_echoes_3"),
                        Loc.Get("dungeon.story_echoes_4"),
                        "",
                        Loc.Get("dungeon.story_echoes_5"),
                        Loc.Get("dungeon.story_echoes_6"),
                        Loc.Get("dungeon.story_echoes_7"),
                        "",
                        Loc.Get("dungeon.story_echoes_8"),
                        Loc.Get("dungeon.story_echoes_9")
                    }, "bright_magenta");
                AmnesiaSystem.Instance?.RecoverMemory(MemoryFragment.TheDecision);
                break;

            case 80:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_mourning_title"),
                    new[] {
                        Loc.Get("dungeon.story_mourning_1"),
                        Loc.Get("dungeon.story_mourning_2"),
                        "",
                        Loc.Get("dungeon.story_mourning_3"),
                        Loc.Get("dungeon.story_mourning_4"),
                        "",
                        Loc.Get("dungeon.story_mourning_5"),
                        Loc.Get("dungeon.story_mourning_6"),
                        "",
                        Loc.Get("dungeon.story_mourning_7"),
                        "",
                        Loc.Get("dungeon.story_mourning_8", SevenSealsSystem.Instance.GetSeal(SealType.Regret)!.Name)
                    }, "bright_blue");
                // 1.3.10: Free Terravok is offered in CheckQuestDependentFloorEvents (every entry)
                break;

            // Cases 85 and 90 moved to CheckQuestDependentFloorEvents() — they depend on
            // quest state that may not exist on first visit (aurelion_save_quest flag)

            case 95:
                // Moral Paradox story text (first-visit only); actual paradox check is in CheckQuestDependentFloorEvents
                if (MoralParadoxSystem.Instance.IsParadoxAvailable("destroy_darkness", player))
                {
                    await ShowStoryMoment(term, Loc.Get("dungeon.story_purging_title"),
                        new[] {
                            Loc.Get("dungeon.story_purging_1"),
                            Loc.Get("dungeon.story_purging_2"),
                            "",
                            Loc.Get("dungeon.story_purging_3"),
                            Loc.Get("dungeon.story_purging_4")
                        }, "bright_yellow");
                    await MoralParadoxSystem.Instance.PresentParadox("destroy_darkness", player, term);
                }
                break;

            case 99:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_threshold_title"),
                    new[] {
                        Loc.Get("dungeon.story_threshold_1"),
                        Loc.Get("dungeon.story_threshold_2"),
                        "",
                        Loc.Get("dungeon.story_threshold_3"),
                        Loc.Get("dungeon.story_threshold_4"),
                        "",
                        Loc.Get("dungeon.story_threshold_5"),
                        Loc.Get("dungeon.story_threshold_6"),
                        "",
                        Loc.Get("dungeon.story_threshold_7"),
                        Loc.Get("dungeon.story_threshold_8")
                    }, "white");
                break;

            case 100:
                await ShowStoryMoment(term, Loc.Get("dungeon.story_end_title"),
                    new[] {
                        Loc.Get("dungeon.story_end_1"),
                        "",
                        Loc.Get("dungeon.story_end_2"),
                        Loc.Get("dungeon.story_end_3"),
                        Loc.Get("dungeon.story_end_4"),
                        Loc.Get("dungeon.story_end_5"),
                        "",
                        Loc.Get("dungeon.story_end_6"),
                        Loc.Get("dungeon.story_end_7"),
                        Loc.Get("dungeon.story_end_8"),
                        Loc.Get("dungeon.story_end_9"),
                        "",
                        Loc.Get("dungeon.story_end_10"),
                        Loc.Get("dungeon.story_end_11"),
                        "",
                        Loc.Get("dungeon.story_end_12")
                    }, "bright_yellow");
                StoryProgressionSystem.Instance.AdvanceChapter(StoryChapter.FinalConfrontation);
                break;
        }
    }

    internal void RemoveFallenCompanion(CompanionId id, DeathType type)
    {
        lock (teammates)
            teammates.RemoveAll(t => t.IsCompanion && t.CompanionId == id);
    }

    /// <summary>
    /// Add active companions to the party's teammates list for combat
    /// </summary>
    private async Task AddCompanionsToParty(Character player, TerminalEmulator term)
    {
        var companionSystem = UsurperRemake.Systems.CompanionSystem.Instance;
        var companionCharacters = companionSystem.GetCompanionsAsCharacters();

        // Clear the previous roster even when the last companion has fallen.
        teammates.RemoveAll(t => t.IsCompanion);

        // Add companions to teammates list (with defensive CompanionId dedup)
        foreach (var companion in companionCharacters)
        {
            if (companion.IsAlive && !teammates.Any(t => t.CompanionId == companion.CompanionId))
            {
                teammates.Add(companion);
            }
        }

        // Show companion status if any are present
        if (companionCharacters.Count > 0)
        {
            term.WriteLine("");
            WriteSectionHeader(Loc.Get("dungeon.section_companions"), "bright_cyan");
            foreach (var companion in companionCharacters)
            {
                var companionData = companionSystem.GetCompanion(companion.CompanionId!.Value);
                term.SetColor("white");
                term.Write($"  {companion.DisplayName}");
                term.SetColor("gray");
                term.Write($" ({companionData?.CombatRole}) ");
                term.SetColor(companion.HP > companion.MaxHP / 2 ? "green" : "yellow");
                term.WriteLine($"{Loc.Get("combat.bar_hp")}: {companion.HP}/{companion.MaxHP}");
            }
            term.WriteLine("");
            await Pacing.Wait(1500);
        }
    }

    /// <summary>
    /// v0.61.0 Beast Taming: attach the player's active Combat-role pet (Dire Wolf,
    /// Storm Eagle) as a teammate. Sits in a dedicated 5th slot outside the normal
    /// 4-teammate cap. Stats scale with player level. The Character wrapper has
    /// IsPet=true so social / relationship flows skip it. HP restores to full
    /// automatically at combat end (handled in CombatEngine end-of-combat cleanup).
    /// </summary>
    private void AddActivePetToParty(Character player, TerminalEmulator term)
    {
        var pet = player.GetActivePet();
        if (pet == null) return;
        var def = pet.GetDefinition();
        if (def == null) return;
        if (def.Role != UsurperRemake.Data.BeastData.BeastRole.Combat) return; // Passive pets don't enter combat.

        // Skip if already in the teammates list (e.g., we re-entered the dungeon mid-session).
        if (teammates.Any(t => t.IsPet && string.Equals(t.Name, pet.Name, StringComparison.OrdinalIgnoreCase)))
            return;

        // Stat scaling: pet level matters somewhat, player level matters more (the bond grows).
        // Effective level = max(pet.Level, player.Level / 2).
        int effLevel = Math.Max(pet.Level, (int)player.Level / 2);
        var wrapper = UsurperRemake.Data.BeastData.BuildCombatWrapper(def, effLevel, pet.Name);   // 1.2.0: shared with Sylvana's Miracle

        teammates.Add(wrapper);
        term.SetColor("bright_yellow");
        term.WriteLine(Loc.Get("dungeon.pet_joins_party", pet.Name, def.LocSpecies()));
    }

    /// <summary>
    /// 1.3.18: a saved NPC rejoins the party only while on the player's team, or as the player's spouse or lover
    /// (the party takes those two from off the team as well). Before, the saved ids came back with no team check,
    /// so a member the player had sacked, or the world sim had trimmed from a team over the cap, came back.
    /// The spouse and lovers are matched as the party's add path matches them (NPCSpawnSystem.ResolvePartnerNpc, by
    /// ID, then by name).
    /// </summary>
    internal static bool MayRejoinSavedParty(NPC npc, Character? player)
    {
        if (player != null && !string.IsNullOrEmpty(player.Team) && npc.Team == player.Team) return true;
        var romance = UsurperRemake.Systems.RomanceTracker.Instance;
        var spawn = UsurperRemake.Systems.NPCSpawnSystem.Instance;
        if (romance == null || spawn == null) return false;
        bool Partner(string id, string name) => ReferenceEquals(spawn.ResolvePartnerNpc(id, name), npc);
        return romance.Spouses.Any(s => Partner(s.NPCId, s.NPCName))
            || romance.CurrentLovers.Any(l => Partner(l.NPCId, l.NPCName));
    }

    // 1.3.24: the saved allies the party had no room for when it was last restored
    private readonly HashSet<string> _noRoomFor = new();

    /// <summary>
    /// 1.3.24: the saved allies who could not come along: dead, jailed, or without room. They stay in the saved party
    /// when it changes, so the next trip says why they are missing or brings them back. One dead for good does not stay, and
    /// one sent away by hand left the list before (ForgetSavedAlly).
    /// </summary>
    private List<string> SavedAlliesAway(List<string> present)
    {
        var saved = GameEngine.Instance?.DungeonPartyNPCIds;
        if (saved == null || saved.Count == 0) return new List<string>();
        var roster = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ActiveNPCs?.ToList() ?? new List<NPC>();
        return saved.Distinct().Where(id => !present.Contains(id) &&
            (_noRoomFor.Contains(id) || roster.Any(n => n.ID == id && !n.IsAgedDeath && !n.IsPermaDead && (!n.IsAlive || n.DaysInPrison > 0)))).ToList();
    }

    private static void ForgetSavedAlly(string npcId) => GameEngine.Instance?.DungeonPartyNPCIds.Remove(npcId);

    /// <summary>
    /// Restore NPC teammates (spouses, team members, lovers) from saved state.
    /// Respects party cap of 4 - companions are added first and take priority.
    /// </summary>
    private async Task RestoreNPCTeammates(TerminalEmulator term)
    {
        var savedNPCIds = GameEngine.Instance?.DungeonPartyNPCIds;
        if (savedNPCIds == null || savedNPCIds.Count == 0)
            return;

        var npcSystem = UsurperRemake.Systems.NPCSpawnSystem.Instance;
        if (npcSystem == null)
            return;

        int restoredCount = 0;
        _noRoomFor.Clear();
        var waitingNames = new List<string>();
        var arrestedNames = new List<string>();
        var deadNames = new List<string>();   // 1.3.2
        var leftNames = new List<string>();   // 1.3.18
        var leftIds = new List<string>();
        var player = GetCurrentPlayer();
        const int maxPartySize = 4;

        foreach (var npcId in savedNPCIds.Distinct())
        {
            var npc = npcSystem.ActiveNPCs?.FirstOrDefault(n => n.ID == npcId && n.IsAlive);

            // 1.3.2: a saved ally who is dead stays in the saved party (as before) and rejoins after coming back to
            // life; say so instead of leaving them out without a word
            if (npc == null)
            {
                var fallen = npcSystem.ActiveNPCs?.FirstOrDefault(n => n.ID == npcId);
                if (fallen != null) deadNames.Add(fallen.DisplayName);
                continue;
            }

            if (!teammates.Any(t => t is NPC existingNpc && existingNpc.ID == npcId))
            {
                // v0.57.11 (Coosh report): teammates arrested between sessions
                // (via Castle imprisonment, King's orders, etc.) must not silently
                // rejoin the party on dungeon re-entry. Eject them with a notice
                // so the player knows why their teammate disappeared.
                if (npc.DaysInPrison > 0)
                {
                    arrestedNames.Add(npc.DisplayName);
                    continue;
                }

                // 1.3.18: one who left the team since (sacked, or trimmed by the world sim) does not come back with
                // the saved party, and leaves the saved list
                if (!MayRejoinSavedParty(npc, player))
                {
                    leftNames.Add(npc.DisplayName);
                    leftIds.Add(npcId);
                    continue;
                }

                // A full party explains only the absence of an otherwise available ally.
                if (teammates.Count >= maxPartySize)
                {
                    waitingNames.Add(npc.DisplayName);
                    _noRoomFor.Add(npcId);
                    continue;
                }

                LevelMasterLocation.EnsureClassStatsForLevel(npc); // Retroactively fix legacy stat gaps
                teammates.Add(npc);
                npc.UpdateLocation("Dungeon");
                restoredCount++;
            }
        }

        foreach (var id in leftIds) savedNPCIds.Remove(id);

        // 1.3.18: one line for each saved ally who is no longer on the team
        if (leftNames.Count > 0)
        {
            term.WriteLine("");
            term.SetColor("yellow");
            foreach (var name in leftNames)
                term.WriteLine(Loc.Get("dungeon.teammate_left_team", name));
            term.WriteLine("");
            await Pacing.Wait(1500);
        }

        // v0.57.11: surface arrested teammates so the player isn't mystified
        // about why their party shrank.
        if (arrestedNames.Count > 0)
        {
            term.WriteLine("");
            term.SetColor("yellow");
            foreach (var name in arrestedNames)
                UIHelper.WriteRow(term, Loc.Get("dungeon.teammate_arrested", name));
            term.WriteLine("");
            await Pacing.Wait(1500);
        }

        // 1.3.2: beside the arrested line, one line for each saved ally who is dead
        if (deadNames.Count > 0)
        {
            term.WriteLine("");
            term.SetColor("yellow");
            foreach (var name in deadNames)
                UIHelper.WriteRow(term, Loc.Get("dungeon.teammate_dead", name));
            term.WriteLine("");
            await Pacing.Wait(1500);
        }

        if (restoredCount > 0)
        {
            term.WriteLine("");
            WriteSectionHeader(Loc.Get("dungeon.party_restored"), "bright_cyan");
            term.SetColor("green");
            term.WriteLine(Loc.Get("dungeon.allies_rejoin", restoredCount));
            term.WriteLine("");
            await Pacing.Wait(1500);
        }

        // Notify if some allies couldn't join due to party cap
        if (waitingNames.Count > 0)
        {
            term.SetColor("yellow");
            foreach (var name in waitingNames)
                UIHelper.WriteRow(term, Loc.Get("dungeon.allies_skipped", name, maxPartySize));
            term.WriteLine(Loc.Get("dungeon.use_party_management"));
            term.WriteLine("");
            await Pacing.Wait(1500);
        }
    }

    /// <summary>
    /// Restore player echoes from database for cooperative dungeon runs.
    /// Player allies are loaded as AI-controlled Characters with IsEcho = true.
    /// </summary>
    private async Task RestorePlayerTeammates(TerminalEmulator term)
    {
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode) return;

        var playerNames = GameEngine.Instance?.DungeonPartyPlayerNames;
        if (playerNames == null || playerNames.Count == 0) return;

        var backend = SaveSystem.Instance.Backend as SqlSaveBackend;
        if (backend == null) return;

        const int maxPartySize = 4;
        int restoredCount = 0;
        int skippedCount = 0;

        // Player report (Lv.12 Elf Sage): recruited an echo, never appeared in the
        // dungeon, but Team Corner kept refusing re-recruit with "echo already in
        // party." Root cause: when an echo couldn't be loaded for non-cap reasons
        // (save data missing, team mismatch, load exception), the name stayed
        // permanently in DungeonPartyPlayerNames. Re-entering the dungeon would
        // hit the same failure forever. Now we track stuck names and prune them
        // after the loop so Team Corner reflects reality.
        var stuckNames = new List<string>();
        // v1.1.12: the viewer's own save is never echoed
        string viewerKey = currentPlayer != null ? GameEngine.InheritanceKey(currentPlayer) : "";

        foreach (var name in playerNames)
        {
            // Skip if already in party (v1.1.12: by save key; never an NPC's name)
            if (EchoAlreadyInParty(teammates, name, name.ToLowerInvariant()))
                continue;

            try
            {
                var (saveData, echoKey) = await LoadEchoSave(backend, name, viewerKey);
                if (saveData?.Player == null)
                {
                    term.SetColor("yellow");
                    term.WriteLine(Loc.Get("dungeon.echo_no_save", name));
                    stuckNames.Add(name);
                    continue;
                }
                // v1.1.12: an older entry (a display name) resolved to a key; skip it if that echo is already here
                if (EchoAlreadyInParty(teammates, name, echoKey!))
                    continue;

                // Verify they're still on the same team
                if (currentPlayer != null && !string.IsNullOrEmpty(currentPlayer.Team))
                {
                    if (saveData.Player.Team != currentPlayer.Team)
                    {
                        term.SetColor("yellow");
                        term.WriteLine(Loc.Get("dungeon.not_on_team", saveData.Player.Name2 ?? name));
                        stuckNames.Add(name);
                        continue;
                    }
                }

                // Cap check moved AFTER duplicate / save-data / team filters so
                // the "X echoes couldn't join" count only reflects echoes that
                // would have fit but were squeezed out by the party cap.
                // Otherwise dead / off-team / unloadable echoes inflate the
                // warning ("5 couldn't join" when only 1 was actually capped).
                if (teammates.Count >= maxPartySize)
                {
                    skippedCount++;
                    continue;
                }

                // Create echo character
                var ally = PlayerCharacterLoader.CreateFromSaveData(saveData.Player, name, isEcho: true);
                ally.EchoSaveKey = echoKey ?? "";   // v1.1.12: kept in the recruit list by this key
                teammates.Add(ally);
                restoredCount++;

                term.SetColor("bright_cyan");
                term.WriteLine(Loc.Get("dungeon.echo_materializes", ally.DisplayName));
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("DUNGEON", $"Failed to load player echo '{name}': {ex.Message}");
                term.SetColor("yellow");
                term.WriteLine(Loc.Get("dungeon.echo_load_error", name));
                stuckNames.Add(name);
            }
        }

        if (restoredCount > 0)
        {
            term.SetColor("gray");
            term.WriteLine(Loc.Get("dungeon.echoes_info"));
            term.WriteLine("");
            await Pacing.Wait(1500);
        }

        // Player report (Lv.68 Voidreaver): echoes recruited at Team Corner silently
        // failed to load into the dungeon party. Companions fill the maxPartySize=4 cap
        // before this method runs, so the break-on-cap above was invisible. Mirror
        // the NPC-teammate overflow warning pattern so the player understands what
        // happened and how to make room.
        if (skippedCount > 0)
        {
            term.WriteLine("");
            term.SetColor("yellow");
            term.WriteLine(Loc.Get("dungeon.echoes_skipped", skippedCount, maxPartySize));
            term.WriteLine(Loc.Get("dungeon.echoes_skipped_hint"));
            term.WriteLine("");
            await Pacing.Wait(2000);
        }

        // Prune stuck echoes (save missing / team mismatch / load error) from the
        // persistent recruit list so Team Corner stops claiming they're "in party."
        // Cap-skipped echoes are kept -- they're still valid recruits, just deferred.
        if (stuckNames.Count > 0)
        {
            var cleaned = playerNames.Where(n => !stuckNames.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            GameEngine.Instance?.SetDungeonPartyPlayers(cleaned);
            term.WriteLine("");
            term.SetColor("gray");
            term.WriteLine(Loc.Get("dungeon.echoes_pruned", stuckNames.Count));
            term.WriteLine("");
            await Pacing.Wait(1500);
        }
    }

    /// <summary>
    /// Add royal mercenaries (hired bodyguards) to dungeon party for king players.
    /// </summary>
    private void AddRoyalMercenariesToParty(Character player, TerminalEmulator term)
    {
        if (!player.King || player.RoyalMercenaries == null || player.RoyalMercenaries.Count == 0) return;

        const int maxPartySize = 4;
        int addedCount = 0;

        foreach (var merc in player.RoyalMercenaries)
        {
            if (teammates.Count >= maxPartySize) break;
            if (merc.HP <= 0) continue; // Dead mercenaries don't join

            // Skip if already in party (shouldn't happen since teammates is cleared on entry)
            if (teammates.Any(t => t.IsMercenary && t.MercenaryName == merc.Name)) continue;

            var character = new Character
            {
                Name2 = merc.Name,
                Class = merc.Class,
                Sex = merc.Sex,
                Level = merc.Level,
                HP = merc.HP,
                MaxHP = merc.MaxHP,
                Mana = merc.Mana,
                MaxMana = merc.MaxMana,
                Strength = merc.Strength,
                Defence = merc.Defence,
                WeapPow = merc.WeapPow,
                ArmPow = merc.ArmPow,
                Agility = merc.Agility,
                Dexterity = merc.Dexterity,
                Wisdom = merc.Wisdom,
                Intelligence = merc.Intelligence,
                Constitution = merc.Constitution,
                Healing = merc.Healing,
                AI = CharacterAI.Computer,
                IsMercenary = true,
                MercenaryName = merc.Name,
                // Set Base* fields so RecalculateStats won't zero them
                BaseMaxHP = merc.MaxHP,
                BaseMaxMana = merc.MaxMana,
                BaseStrength = merc.Strength,
                BaseDefence = merc.Defence,
                BaseAgility = merc.Agility,
                BaseDexterity = merc.Dexterity,
                BaseWisdom = merc.Wisdom,
                BaseIntelligence = merc.Intelligence,
                BaseConstitution = merc.Constitution,
                Stamina = 5 + merc.Level * 2
            };

            teammates.Add(character);
            addedCount++;
        }

        if (addedCount > 0)
        {
            term.SetColor("bright_cyan");
            term.WriteLine(Loc.Get("dungeon.bodyguards_join", addedCount));
            foreach (var t in teammates.Where(t => t.IsMercenary))
            {
                term.SetColor("white");
                term.Write($"    {t.DisplayName}");
                term.SetColor("gray");
                term.WriteLine(Loc.Get("dungeon.merc_level_class", t.Level, GameConfig.GetLocalizedClassName(t.Class)));
            }
            term.WriteLine("");
        }
    }

    /// <summary>
    /// v1.1.12: whether the echo a recruit-list entry names is already in the party. Only echoes count: by save key,
    /// or by display name when the entry is an older one holding a name (it did not load under its own text).
    /// An NPC is never matched, so a key "robin" still loads beside an NPC named "Robin".
    /// </summary>
    internal static bool EchoAlreadyInParty(IEnumerable<Character> party, string entry, string echoKey)
    {
        bool legacyName = !echoKey.Equals(entry, StringComparison.OrdinalIgnoreCase);
        return party.Any(t => t.IsEcho && !t.IsCompanion && !t.IsGroupedPlayer
            && (t.EchoSaveKey.Equals(echoKey, StringComparison.OrdinalIgnoreCase)
                || (legacyName && t.DisplayName.Equals(entry, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>
    /// v1.1.12: the save an echo entry names, and the key it was read under. The entry is the teammate's save key
    /// (players.username, recruited since v1.1.12) or, in an older recruit list, a display name: a direct read,
    /// then the name resolved to a username (a surnamed display name). Null when nothing loads or when the save
    /// found is the viewer's own (an account "robin" playing "Alice" beside a teammate named "Robin").
    /// </summary>
    internal static async Task<(SaveGameData? Save, string? Key)> LoadEchoSave(SqlSaveBackend backend, string entry, string viewerKey)
    {
        bool IsViewer(string key) => !string.IsNullOrEmpty(viewerKey) && key.Equals(viewerKey, StringComparison.OrdinalIgnoreCase);
        string key = entry.ToLowerInvariant();
        var saveData = IsViewer(key) ? null : await backend.ReadGameData(key);
        if (saveData?.Player == null)
        {
            var resolvedUser = backend.ResolvePlayerUsername(entry);
            if (string.IsNullOrEmpty(resolvedUser) || resolvedUser.Equals(entry, StringComparison.OrdinalIgnoreCase)) return (null, null);
            key = resolvedUser.ToLowerInvariant();
            if (IsViewer(key)) return (null, null);
            saveData = await backend.ReadGameData(key);
        }
        return saveData?.Player == null ? (null, null) : (saveData, key);
    }

    /// <summary>
    /// Sync the current dungeon party to GameEngine for persistence.
    ///
    /// Player report: removing a player echo from the party did NOT remove their name
    /// from `DungeonPartyPlayerNames` (this method only synced NPC IDs). On next
    /// dungeon entry `RestorePlayerTeammates` re-read the still-present name list and
    /// the echo materialized again. Now both lists — NPC IDs and player-echo names —
    /// are rebuilt from the live `teammates` collection so removals stick.
    /// Companions and grouped players are excluded; companions persist via
    /// `CompanionSystem`, grouped players join live and aren't echoes.
    /// </summary>
    private void SyncNPCTeammatesToGameEngine()
    {
        DropMarksOfLeavers();   // 1.3.8 H: an ally who left the party while waiting loses its mark
        var npcIds = teammates
            .OfType<NPC>()
            .Select(n => n.ID)
            .ToList();
        npcIds.AddRange(SavedAlliesAway(npcIds));
        GameEngine.Instance?.SetDungeonPartyNPCs(npcIds);

        var echoNames = teammates
            .Where(t => t.IsEcho && !t.IsCompanion && !t.IsGroupedPlayer)
            .Select(t => string.IsNullOrEmpty(t.EchoSaveKey) ? t.DisplayName : t.EchoSaveKey)   // v1.1.12: the save key
            .Where(n => !string.IsNullOrEmpty(n))
            .ToList();
        GameEngine.Instance?.SetDungeonPartyPlayers(echoNames);

        // v0.64.1 spouse-death fix: re-assert world-sim protection on every
        // party mutation. The IsInConversation=true sweep at dungeon entry
        // (EnterLocation, before base.EnterLocation) only covers NPCs who were
        // in the party AT ENTRY. A spouse/lover/team NPC added mid-dungeon via
        // [Y] Party never got the flag, so the world sim freely simulated them
        // (their own dungeon runs, NPC-NPC revenge attacks) and could kill
        // them while they walked beside the player. This method is called
        // after every party mutation, making it the single chokepoint to
        // re-protect the current roster. The release sweep in EnterLocation's
        // finally iterates the final teammates list, so everyone flagged here
        // is correctly released on exit.
        // Audit fix: also flag the LIVE ActiveNPCs object -- after an online
        // world-state reload the party reference may be an orphan, and the
        // world sim only consults the live twin.
        foreach (var mate in teammates)
        {
            if (mate is NPC npcMate)
            {
                npcMate.IsInConversation = true;
                var liveMate = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ActiveNPCs?
                    .FirstOrDefault(n => n.ID == npcMate.ID);
                if (liveMate != null && !ReferenceEquals(liveMate, npcMate))
                    liveMate.IsInConversation = true;
            }
        }
    }

    // World reloads replace NPC objects. A legacy NPC with no ID can only match itself.
    private static object PartyNpcKey(NPC npc) =>
        string.IsNullOrEmpty(npc.ID) ? npc : $"npc:{npc.ID}";

    /// <summary>
    /// Remove duplicate entries from the teammates list.
    /// Uses NPC ID for NPCs, CompanionId for companions, and DisplayName for others.
    /// </summary>
    private void DeduplicateTeammates()
    {
        var seen = new HashSet<object>();
        int removed = 0;

        for (int i = teammates.Count - 1; i >= 0; i--)
        {
            var t = teammates[i];
            object key;

            if (t is NPC npc)
                key = PartyNpcKey(npc);
            else if (t.IsCompanion && t.CompanionId.HasValue)
                key = $"comp:{t.CompanionId.Value}";
            else
                key = $"name:{t.DisplayName}";

            if (!seen.Add(key))
            {
                teammates.RemoveAt(i);
                removed++;
            }
        }

        if (removed > 0)
        {
            DebugLogger.Instance.Log(DebugLogger.LogLevel.Warning, "DUNGEON",
                $"Removed {removed} duplicate teammate(s) from party list");
        }
    }

    /// <summary>
    /// Check for dungeon entry fees for overleveled teammates
    /// Displays fee breakdown and asks player to confirm payment
    /// Returns true if entry is allowed (no fees, or player paid)
    /// </summary>
    private async Task<bool> CheckAndPayEntryFees(Character player, TerminalEmulator term)
    {
        var balanceSystem = UsurperRemake.Systems.TeamBalanceSystem.Instance;
        long totalFee = balanceSystem.CalculateTotalEntryFees(player, teammates);

        // No fees needed
        if (totalFee == 0)
        {
            // Still show XP penalty info if applicable
            float xpMult = balanceSystem.CalculateXPMultiplier(player, teammates);
            if (xpMult < 1.0f)
            {
                await balanceSystem.DisplayFeeInfo(term, player, teammates);
            }
            return true;
        }

        // Display fee information
        await balanceSystem.DisplayFeeInfo(term, player, teammates);

        // Check if player can afford all fees
        if (player.Gold < totalFee)
        {
            term.SetColor("yellow");
            term.WriteLine(Loc.Get("dungeon.need_gold_fee", totalFee.ToString("N0"), player.Gold.ToString("N0")));
            term.WriteLine("");

            // Remove teammates player can't afford, starting with most expensive
            var breakdown = balanceSystem.GetFeeBreakdown(player, teammates).OrderByDescending(b => b.fee).ToList();
            long remainingGold = player.Gold;
            var affordableTeammates = new List<NPC>();
            var unaffordableTeammates = new List<(NPC npc, long fee)>();

            foreach (var (npc, fee, _) in breakdown)
            {
                if (fee == 0)
                {
                    // Free teammates always come
                    affordableTeammates.Add(npc);
                }
                else if (remainingGold >= fee)
                {
                    // Can afford this one
                    affordableTeammates.Add(npc);
                    remainingGold -= fee;
                }
                else
                {
                    // Can't afford
                    unaffordableTeammates.Add((npc, fee));
                }
            }

            if (unaffordableTeammates.Count > 0)
            {
                term.SetColor("gray");
                term.WriteLine(Loc.Get("dungeon.allies_too_expensive"));
                foreach (var (npc, fee) in unaffordableTeammates)
                {
                    term.WriteLine($"  {Loc.Get("dungeon.ally_fee_line", npc.Name, $"{fee:N0}")}", "darkgray");
                }
                term.WriteLine("");
            }

            // Calculate what player CAN afford
            long affordableFee = player.Gold - remainingGold;

            if (affordableFee > 0 && affordableTeammates.Any(t => breakdown.Any(b => b.npc == t && b.fee > 0)))
            {
                term.SetColor("cyan");
                // v1.1.15: yesno-convert-a, strict (Y/N)
                if (await term.AskYesNoAsync(Loc.Get("dungeon.pay_affordable", affordableFee.ToString("N0"))))
                {
                    player.Gold -= affordableFee;
                    term.SetColor("green");
                    term.WriteLine(Loc.Get("dungeon.paid_gold", affordableFee.ToString("N0")));
                }
                else
                {
                    // Don't pay - remove all paid allies
                    foreach (var (npc, fee, _) in breakdown.Where(b => b.fee > 0))
                    {
                        if (affordableTeammates.Contains(npc))
                        {
                            affordableTeammates.Remove(npc);
                            unaffordableTeammates.Add((npc, fee));
                        }
                    }
                }
            }

            // Only the fee NPCs gold cannot cover stay behind; allies that pay no fee come along
            foreach (var (npc, _) in unaffordableTeammates)
            {
                teammates.Remove(npc);
            }

            if (unaffordableTeammates.Count > 0)
            {
                term.SetColor("gray");
                term.WriteLine(Loc.Get("dungeon.staying_behind"));
                foreach (var (npc, _) in unaffordableTeammates)
                {
                    term.WriteLine(Loc.Get("dungeon.waits_at_entrance", npc.Name), "darkgray");
                }
            }

            SyncNPCTeammatesToGameEngine();
            await Pacing.Wait(1500);
            return true; // Allow entry with whoever player can afford
        }

        // Player can afford all fees - ask for confirmation
        term.SetColor("cyan");
        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (await term.AskYesNoAsync(Loc.Get("dungeon.pay_all_allies", totalFee.ToString("N0"))))
        {
            player.Gold -= totalFee;
            term.SetColor("green");
            term.WriteLine(Loc.Get("dungeon.paid_allies_prepare", totalFee.ToString("N0")));
            term.SetColor("gray");
            term.WriteLine(Loc.Get("dungeon.remaining_gold", player.Gold.ToString("N0")));
            await Pacing.Wait(1000);
            return true;
        }
        else
        {
            term.SetColor("gray");
            term.WriteLine(Loc.Get("dungeon.decline_pay"));

            // Remove overleveled NPCs from party
            var breakdown = balanceSystem.GetFeeBreakdown(player, teammates);
            foreach (var (npc, fee, _) in breakdown.Where(b => b.fee > 0))
            {
                teammates.Remove(npc);
                term.WriteLine(Loc.Get("dungeon.stays_behind", npc.Name), "darkgray");
            }

            SyncNPCTeammatesToGameEngine();
            await Pacing.Wait(1000);
            return true; // Still allow entry, just without the expensive teammates
        }
    }

    /// <summary>
    /// Display a story moment with dramatic formatting
    /// </summary>
    private async Task ShowStoryMoment(TerminalEmulator term, string title, string[] lines, string color)
    {
        term.ClearScreen();
        term.WriteLine("");
        term.SetColor(color);
        if (GameConfig.ScreenReaderMode)
        {
            term.WriteLine(title);
        }
        else
        {
            term.WriteLine($"╔{'═'.ToString().PadRight(58, '═')}╗");
            term.WriteLine($"║  {TextWidth.PadRight(TextWidth.Truncate(title, 55), 55)} ║");
            term.WriteLine($"╚{'═'.ToString().PadRight(58, '═')}╝");
        }
        term.WriteLine("");

        await Pacing.Wait(1000);

        foreach (var line in lines)
        {
            if (string.IsNullOrEmpty(line))
            {
                term.WriteLine("");
            }
            else
            {
                term.SetColor("white");
                term.WriteLine($"  {line}");
            }
            await Pacing.Wait(200);
        }

        term.WriteLine("");
        term.SetColor("gray");
        await term.PressAnyKey(Loc.Get("dungeon.press_enter_continue"));
    }

    /// <summary>
    /// Handle the result of an Old God boss encounter
    /// </summary>
    /// <summary>1.2.0 Temple gods piece 7: set while an Old God fought at the Temple is resolved here.</summary>
    private bool _resolvingAtTemple;

    /// <summary>
    /// 1.2.0 Temple gods piece 7: Aurelion is fought in the Temple's Deep Temple; his result is resolved
    /// by the same handling as a floor fight (artifact, alignment, God Slayer surge, forced save, the
    /// town's reaction), with the online news naming the Deep Temple instead of a floor.
    /// </summary>
    internal async Task ResolveOldGodAtTemple(BossEncounterResult result, Character player, TerminalEmulator term)
    {
        _resolvingAtTemple = true;
        try { await HandleGodEncounterResult(result, player, term); }
        finally { _resolvingAtTemple = false; }
    }

    /// <summary>
    /// 1.2.0 Temple gods piece 7: true while Aurelion waits at the Temple, so his floor points the
    /// player there: not yet resolved (defeated, saved, allied, consumed) and not awakened (an older
    /// save's quest, which still ends on his floor with the Sunforged Blade).
    /// </summary>
    internal static bool AurelionAwaitsAtTemple()
    {
        var story = StoryProgressionSystem.Instance;
        if (!story.OldGodStates.TryGetValue(OldGodType.Aurelion, out var s)) return true;
        return s.Status != GodStatus.Defeated && s.Status != GodStatus.Saved && s.Status != GodStatus.Allied &&
               s.Status != GodStatus.Consumed && s.Status != GodStatus.Awakened;
    }

    internal static void WriteArtifactReceipt(TerminalEmulator term, ArtifactType type)
    {
        if (ArtifactSystem.Instance.GetArtifact(type) is { } artifact)
            UIHelper.WriteRow(term, Loc.Get("dungeon.obtained_artifact", artifact.LocName()), "bright_magenta");
    }

    private async Task HandleGodEncounterResult(BossEncounterResult result, Character player, TerminalEmulator term)
    {
        if (result == null) return;
        if (!_resolvingAtTemple)
        {
            DropFallenGroupedPlayers();
            if (result.ShouldReturnToTemple)
            {
                term.WriteLine(Loc.Get("dungeon.awaken_temple"), "yellow");
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }
        }
        if (!result.Success) return;

        switch (result.Outcome)
        {
            case BossOutcome.Defeated:
                term.WriteLine("");
                term.WriteLine(Loc.Get("dungeon.god_fallen"), "bright_yellow");

                // Grant artifact based on god defeated
                var artifactType = GetArtifactForGod(result.God);
                if (artifactType.HasValue)
                {
                    WriteArtifactReceipt(term, artifactType.Value);
                    // 1.2.0: the artifact's stats too, unless the defeat already collected it
                    ArtifactSystem.Instance.GrantArtifactIfMissing(player, artifactType.Value);
                }

                // v1.1.11: the XP and gold were paid by OldGodBossSystem.HandleBossDefeated; adding
                // result.XPGained and GoldGained here paid them again

                // Chivalry impact — v0.57.12: paired movement (killing an Old God is evil, lowers chivalry)
                AlignmentSystem.Instance.ChangeAndReport(player, 100, false, "dungeon.old_god_killed", term, "red", "dungeon.darkness_deepens");

                // Check achievements
                AchievementSystem.CheckAchievements(player);
                await AchievementSystem.ShowPendingNotifications(term, player);

                // Online news: Old God defeated
                if (UsurperRemake.Systems.OnlineStateManager.IsActive)
                {
                    var godDisplayName = player.Name2 ?? player.Name1;
                    _ = UsurperRemake.Systems.OnlineStateManager.Instance!.AddNews(
                        _resolvingAtTemple
                            ? Loc.Get("dungeon.news_old_god_slain_temple", godDisplayName, result.God)
                            : Loc.Get("dungeon.news_old_god_slain_floor", godDisplayName, result.God, currentDungeonLevel), "combat");
                }
                break;

            case BossOutcome.Saved:
                term.WriteLine("");
                term.WriteLine(Loc.Get("dungeon.god_corruption_lifts"), "bright_cyan");
                term.WriteLine(Loc.Get("dungeon.divine_gratitude"), "white");

                AlignmentSystem.Instance.ChangeAndReport(player, 150, true, "dungeon.old_god_saved", term, "bright_green", "dungeon.chivalry_grows");

                // Ocean Philosophy moment
                OceanPhilosophySystem.Instance.CollectFragment(WaveFragment.TheCycle);

                // Online news: Old God saved
                if (UsurperRemake.Systems.OnlineStateManager.IsActive)
                {
                    var saviorName = player.Name2 ?? player.Name1;
                    _ = UsurperRemake.Systems.OnlineStateManager.Instance!.AddNews(
                        Loc.Get("dungeon.news_old_god_saved", saviorName, result.God), "quest");
                }
                break;

            case BossOutcome.Allied:
                term.WriteLine("");
                term.WriteLine(Loc.Get("dungeon.god_alliance"), "bright_magenta");
                term.WriteLine(Loc.Get("dungeon.forged_alliance"), "white");

                AlignmentSystem.Instance.ChangeAndReport(player, 50, true, "dungeon.old_god_allied", term, "bright_green");
                player.GrantPermanentStat(StatKind.Wisdom, 2); // 1.2.0: lasting, written to Base
                break;

            case BossOutcome.Spared:
                term.WriteLine("");
                term.WriteLine(Loc.Get("dungeon.god_spared_hope"), "bright_cyan");
                term.WriteLine(Loc.Get("dungeon.god_spared_lingers"), "white");
                term.WriteLine("");

                term.WriteLine(Loc.Get("dungeon.chivalry_mercy"), "bright_green");
                AlignmentSystem.Instance.ChangeAndReport(player, 75, true, "dungeon.old_god_spared", term, "bright_green");

                // Online news
                if (UsurperRemake.Systems.OnlineStateManager.IsActive)
                {
                    var sparerName = player.Name2 ?? player.Name1;
                    _ = UsurperRemake.Systems.OnlineStateManager.Instance!.AddNews(
                        Loc.Get("dungeon.news_old_god_spared", sparerName, result.God), "quest");
                }
                break;

            case BossOutcome.Fled:
                term.WriteLine("");
                term.WriteLine(Loc.Get("dungeon.god_fled_retreat"), "gray");
                term.WriteLine(Loc.Get("dungeon.god_fled_wait"), "dark_gray");
                break;

            case BossOutcome.NotFought:
                // v1.1.15: the fight was not entered (Mental 0); nothing to resolve, the loop collapses the player
                break;
        }

        await Pacing.Wait(3000);

        // Auto-return to town with reaction scene for resolved encounters (not Manwe — has own ending)
        if (result.God != OldGodType.Manwe &&
            result.Outcome != BossOutcome.Fled &&
            result.Outcome != BossOutcome.NotFought &&
            result.Outcome != BossOutcome.PlayerDefeated)
        {
            // Grant God Slayer buff — temporary divine power surge (v0.49.3)
            player.GodSlayerCombats = GameConfig.GodSlayerBuffDuration;
            player.GodSlayerDamageBonus = GameConfig.GodSlayerDamageBonus;
            player.GodSlayerDefenseBonus = GameConfig.GodSlayerDefenseBonus;
            term.WriteLine("");
            term.SetColor("bright_yellow");
            term.WriteLine(Loc.Get("dungeon.god_slayer_buff", (int)(GameConfig.GodSlayerDamageBonus * 100), (int)(GameConfig.GodSlayerDefenseBonus * 100), GameConfig.GodSlayerBuffDuration));
            await Pacing.Wait(2000);

            ClearSettledGodRoom(currentFloor, currentDungeonLevel);   // 1.3.24: before the save and the way out to town

            // Force save after Old God encounter — bypass autosave throttle
            // so buff, artifacts, and story state aren't lost on disconnect
            SaveSystem.Instance.ResetAutoSaveThrottle();
            await GameEngine.Instance.SaveCurrentGame();

            await ShowTownReactionScene(result, player, term);
            throw new LocationExitException(GameLocation.MainStreet);
        }
    }

    /// <summary>
    /// 1.3.24: the chamber of an Old God who is settled for good (defeated, saved, allied, consumed) is empty, so its
    /// room counts as cleared: when it is settled, and on a floor loaded later (settled in the Temple, or in an older
    /// save). Not a spared god, who can be met again, and not Manwe, whose ending follows his fight.
    /// </summary>
    private void ClearSettledGodRoom(DungeonFloor? floor, int level)
    {
        if (floor == null || GetOldGodForFloor(level) is not { } god || god == OldGodType.Manwe) return;
        if (!StoryProgressionSystem.Instance.OldGodStates.TryGetValue(god, out var state) ||
            state.Status is not (GodStatus.Defeated or GodStatus.Saved or GodStatus.Allied or GodStatus.Consumed)) return;
        foreach (var room in floor.Rooms.Where(r => r.IsBossRoom)) room.IsCleared = true;
        floor.BossDefeated = true;
    }

    /// <summary>
    /// Cinematic scene when the player emerges from the dungeon after an Old God encounter.
    /// Townsfolk react based on the god encountered, the outcome, and the player's approach.
    /// </summary>
    private async Task ShowTownReactionScene(BossEncounterResult result, Character player, TerminalEmulator term)
    {
        var godData = OldGodsData.GetGodBossData(result.God);
        var playerName = player.Name2 ?? player.Name1;

        // v1.2.5: a line longer than the row wraps under its own indent, so no row is wider than 79 columns
        void WriteRows(string text, string color)
        {
            string indent = new string(' ', text.Length - text.TrimStart(' ').Length);
            foreach (var row in UsurperRemake.UI.UIHelper.WordWrap(text.TrimStart(' '), 79 - TextWidth.Width(indent)))
                term.WriteLine(indent + row, color);
        }

        term.Clear();
        term.WriteLine("");

        // Beat 1: Emergence from the dungeon
        WriteRows(Loc.Get("dungeon.emerge_steps"), "white");
        await Pacing.Wait(1500);
        WriteRows(Loc.Get("dungeon.emerge_sunlight"), "bright_yellow");
        await Pacing.Wait(1500);
        term.WriteLine("");

        WriteRows(Loc.Get("dungeon.word_spread"), "gray");
        await Pacing.Wait(1200);

        string godName = godData.LocName();
        string outcome = result.Outcome switch
        {
            BossOutcome.Defeated => Loc.Get("dungeon.outcome_slain", godName),
            BossOutcome.Saved => Loc.Get("dungeon.outcome_saved", godName),
            BossOutcome.Allied => Loc.Get("dungeon.outcome_allied", godName),
            BossOutcome.Spared => Loc.Get("dungeon.outcome_mercy", godName),
            _ => Loc.Get("dungeon.outcome_faced", godName)
        };
        WriteRows(Loc.Get("dungeon.they_know_what_you_did"), "gray");
        WriteRows(outcome, "gray");
        await Pacing.Wait(2000);
        term.WriteLine("");

        // Beat 2: Crowd reactions
        var reactions = GetTownReactionLines(result.God, result.Outcome, result.ApproachType, godData);
        foreach (var (line, color) in reactions)
        {
            // v1.2.5: a reaction longer than the row wraps, so no row is wider than 79 columns
            foreach (var row in UsurperRemake.UI.UIHelper.WordWrap(line, 77))
                term.WriteLine($"  {row}", color);
            await Pacing.Wait(1800);
        }

        term.WriteLine("");
        await Pacing.Wait(1000);

        // Beat 3: Closing reflection
        string closing = result.Outcome switch
        {
            BossOutcome.Defeated => Loc.Get("dungeon.closing_defeated"),
            BossOutcome.Saved => Loc.Get("dungeon.closing_saved"),
            BossOutcome.Allied => Loc.Get("dungeon.closing_allied"),
            BossOutcome.Spared => Loc.Get("dungeon.closing_spared"),
            _ => Loc.Get("dungeon.closing_default")
        };
        foreach (var row in UsurperRemake.UI.UIHelper.WordWrap(closing, 77))
            term.WriteLine($"  {row}", "white");
        await Pacing.Wait(2000);

        // Next god breadcrumb — hint at what lies deeper (v0.49.3)
        var nextGod = GetNextUnencounteredGod(result.God);
        if (nextGod != null)
        {
            var nextGodData = OldGodsData.GetGodBossData(nextGod.Value);
            term.WriteLine("");
            await Pacing.Wait(1500);
            term.SetColor("dark_cyan");
            term.WriteLine(Loc.Get("dungeon.breadcrumb_old_woman"));
            await Pacing.Wait(1500);
            term.SetColor("gray");
            term.WriteLine(Loc.Get("dungeon.breadcrumb_next_god", nextGodData.Name));
            await Pacing.Wait(2000);
        }

        term.WriteLine("");
        await term.PressAnyKey();
    }

    /// <summary>
    /// Get the next Old God in floor order that hasn't been encountered yet.
    /// Returns null if all gods have been dealt with (or only Manwe remains).
    /// </summary>
    private static OldGodType? GetNextUnencounteredGod(OldGodType justEncountered)
    {
        // Gods in floor order (excluding Manwe who has his own ending sequence)
        OldGodType[] godOrder = {
            OldGodType.Maelketh,  // Floor 25
            OldGodType.Veloura,   // Floor 40
            OldGodType.Thorgrim,  // Floor 55
            OldGodType.Noctura,   // Floor 70
            OldGodType.Aurelion,  // Floor 85
            OldGodType.Terravok   // Floor 95
        };

        var story = StoryProgressionSystem.Instance;
        bool passedCurrent = false;

        foreach (var god in godOrder)
        {
            if (god == justEncountered)
            {
                passedCurrent = true;
                continue;
            }
            if (!passedCurrent) continue;

            // Check if this god hasn't been encountered yet
            if (story.OldGodStates.TryGetValue(god, out var state))
            {
                if (state.Status == GodStatus.Unknown)
                    return god;
            }
            else
            {
                return god; // No state entry means never encountered
            }
        }

        return null;
    }

    /// <summary>
    /// Get crowd reaction lines based on god, outcome, and dialogue approach.
    /// Returns tuples of (text, color).
    /// </summary>
    private List<(string text, string color)> GetTownReactionLines(
        OldGodType god, BossOutcome outcome, string approach, OldGodBossData godData)
    {
        var lines = new List<(string, string)>();

        switch (god)
        {
            case OldGodType.Maelketh:
                if (outcome == BossOutcome.Defeated)
                {
                    if (approach == "aggressive" || approach == "enraged")
                    {
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_agg_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_agg_2"), godData.ThemeColor));
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_agg_3"), "gray"));
                    }
                    else if (approach == "humble" || approach == "teaching")
                    {
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_hum_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_hum_2"), "white"));
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_hum_3"), "bright_yellow"));
                    }
                    else
                    {
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_def_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_maelketh_def_def_2"), "white"));
                    }
                }
                else if (outcome == BossOutcome.Saved)
                {
                    lines.Add((Loc.Get("dungeon.react_maelketh_sav_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_maelketh_sav_2"), "bright_green"));
                    lines.Add((Loc.Get("dungeon.react_maelketh_sav_3"), "bright_cyan"));
                }
                else // Allied/Spared
                {
                    lines.Add((Loc.Get("dungeon.react_maelketh_other_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_maelketh_other_2"), "white"));
                }
                break;

            case OldGodType.Veloura:
                if (outcome == BossOutcome.Defeated)
                {
                    if (approach == "aggressive")
                    {
                        lines.Add((Loc.Get("dungeon.react_veloura_def_agg_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_veloura_def_agg_2"), godData.ThemeColor));
                        lines.Add((Loc.Get("dungeon.react_veloura_def_agg_3"), "gray"));
                    }
                    else if (approach == "merciful" || approach == "diplomatic" || approach == "reluctant")
                    {
                        lines.Add((Loc.Get("dungeon.react_veloura_def_merc_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_veloura_def_merc_2"), "white"));
                    }
                    else
                    {
                        lines.Add((Loc.Get("dungeon.react_veloura_def_def_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_veloura_def_def_2"), "white"));
                    }
                }
                else if (outcome == BossOutcome.Saved)
                {
                    lines.Add((Loc.Get("dungeon.react_veloura_sav_1"), "bright_yellow"));
                    lines.Add((Loc.Get("dungeon.react_veloura_sav_2"), "bright_magenta"));
                    lines.Add((Loc.Get("dungeon.react_veloura_sav_3"), "bright_cyan"));
                }
                else
                {
                    lines.Add((Loc.Get("dungeon.react_veloura_other_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_veloura_other_2"), "white"));
                }
                // Mira's personal reaction to Veloura's fate
                if (CompanionSystem.Instance?.IsCompanionActive(CompanionId.Mira) == true)
                {
                    lines.Add(("", "white")); // blank line
                    if (outcome == BossOutcome.Saved)
                    {
                        lines.Add((Loc.Get("dungeon.react_veloura_mira_saved_1"), "white"));
                        lines.Add((Loc.Get("dungeon.react_veloura_mira_saved_2"), "bright_cyan"));
                        lines.Add((Loc.Get("dungeon.react_veloura_mira_saved_3"), "bright_cyan"));
                        lines.Add((Loc.Get("dungeon.react_veloura_mira_saved_4"), "white"));
                    }
                    else if (outcome == BossOutcome.Defeated)
                    {
                        if (approach == "aggressive")
                        {
                            lines.Add((Loc.Get("dungeon.react_veloura_mira_aggressive_1"), "white"));
                            lines.Add((Loc.Get("dungeon.react_veloura_mira_aggressive_2"), "bright_cyan"));
                            lines.Add((Loc.Get("dungeon.react_veloura_mira_aggressive_3"), "gray"));
                        }
                        else
                        {
                            lines.Add((Loc.Get("dungeon.react_veloura_mira_mercy_1"), "white"));
                            lines.Add((Loc.Get("dungeon.react_veloura_mira_mercy_2"), "bright_cyan"));
                            lines.Add((Loc.Get("dungeon.react_veloura_mira_mercy_3"), "bright_cyan"));
                        }
                    }
                    else if (outcome == BossOutcome.Allied)
                    {
                        lines.Add((Loc.Get("dungeon.react_veloura_mira_allied_1"), "bright_cyan"));
                        lines.Add((Loc.Get("dungeon.react_veloura_mira_allied_2"), "bright_cyan"));
                        lines.Add((Loc.Get("dungeon.react_veloura_mira_allied_3"), "bright_cyan"));
                    }
                }
                break;

            case OldGodType.Thorgrim:
                if (outcome == BossOutcome.Defeated)
                {
                    if (approach == "defiant")
                    {
                        lines.Add((Loc.Get("dungeon.react_thorgrim_def_defy_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_thorgrim_def_defy_2"), godData.ThemeColor));
                        lines.Add((Loc.Get("dungeon.react_thorgrim_def_defy_3"), "white"));
                    }
                    else if (approach == "honorable" || approach == "cunning")
                    {
                        lines.Add((Loc.Get("dungeon.react_thorgrim_def_hon_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_thorgrim_def_hon_2"), "bright_yellow"));
                    }
                    else
                    {
                        lines.Add((Loc.Get("dungeon.react_thorgrim_def_def_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_thorgrim_def_def_2"), "white"));
                    }
                }
                else if (outcome == BossOutcome.Saved)
                {
                    lines.Add((Loc.Get("dungeon.react_thorgrim_sav_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_thorgrim_sav_2"), "bright_cyan"));
                    lines.Add((Loc.Get("dungeon.react_thorgrim_sav_3"), "bright_green"));
                }
                else
                {
                    lines.Add((Loc.Get("dungeon.react_thorgrim_other_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_thorgrim_other_2"), "white"));
                }
                break;

            case OldGodType.Noctura:
                if (outcome == BossOutcome.Allied)
                {
                    lines.Add((Loc.Get("dungeon.react_noctura_ally_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_noctura_ally_2"), "dark_gray"));
                    lines.Add((Loc.Get("dungeon.react_noctura_ally_3"), godData.ThemeColor));
                }
                else if (outcome == BossOutcome.Defeated)
                {
                    if (approach == "aggressive")
                    {
                        lines.Add((Loc.Get("dungeon.react_noctura_def_agg_1"), "bright_yellow"));
                        lines.Add((Loc.Get("dungeon.react_noctura_def_agg_2"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_noctura_def_agg_3"), "dark_gray"));
                    }
                    else
                    {
                        lines.Add((Loc.Get("dungeon.react_noctura_def_def_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_noctura_def_def_2"), "white"));
                    }
                }
                else if (outcome == BossOutcome.Saved)
                {
                    lines.Add((Loc.Get("dungeon.react_noctura_sav_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_noctura_sav_2"), "white"));
                    lines.Add((Loc.Get("dungeon.react_noctura_sav_3"), godData.ThemeColor));
                }
                else
                {
                    lines.Add((Loc.Get("dungeon.react_noctura_other_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_noctura_other_2"), "white"));
                }
                break;

            case OldGodType.Aurelion:
                if (outcome == BossOutcome.Defeated)
                {
                    if (approach == "compassionate" || approach == "righteous")
                    {
                        lines.Add((Loc.Get("dungeon.react_aurelion_def_comp_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_aurelion_def_comp_2"), "bright_yellow"));
                        lines.Add((Loc.Get("dungeon.react_aurelion_def_comp_3"), "white"));
                    }
                    else
                    {
                        lines.Add((Loc.Get("dungeon.react_aurelion_def_def_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_aurelion_def_def_2"), godData.ThemeColor));
                        lines.Add((Loc.Get("dungeon.react_aurelion_def_def_3"), "dark_gray"));
                    }
                }
                else if (outcome == BossOutcome.Saved)
                {
                    lines.Add((Loc.Get("dungeon.react_aurelion_sav_1"), "bright_yellow"));
                    lines.Add((Loc.Get("dungeon.react_aurelion_sav_2"), "white"));
                    lines.Add((Loc.Get("dungeon.react_aurelion_sav_3"), "bright_yellow"));
                    lines.Add((Loc.Get("dungeon.react_aurelion_sav_4"), "bright_cyan"));
                }
                else
                {
                    lines.Add((Loc.Get("dungeon.react_aurelion_other_1"), "bright_yellow"));
                    lines.Add((Loc.Get("dungeon.react_aurelion_other_2"), "gray"));
                }
                break;

            case OldGodType.Terravok:
                if (outcome == BossOutcome.Defeated)
                {
                    if (approach == "respectful")
                    {
                        lines.Add((Loc.Get("dungeon.react_terravok_def_resp_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_terravok_def_resp_2"), "white"));
                    }
                    else
                    {
                        lines.Add((Loc.Get("dungeon.react_terravok_def_def_1"), "gray"));
                        lines.Add((Loc.Get("dungeon.react_terravok_def_def_2"), godData.ThemeColor));
                        lines.Add((Loc.Get("dungeon.react_terravok_def_def_3"), "white"));
                    }
                }
                else if (outcome == BossOutcome.Saved)
                {
                    lines.Add((Loc.Get("dungeon.react_terravok_sav_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_terravok_sav_2"), "bright_green"));
                    lines.Add((Loc.Get("dungeon.react_terravok_sav_3"), "bright_cyan"));
                }
                else
                {
                    lines.Add((Loc.Get("dungeon.react_terravok_other_1"), "gray"));
                    lines.Add((Loc.Get("dungeon.react_terravok_other_2"), "white"));
                }
                break;

            default:
                lines.Add((Loc.Get("dungeon.react_default_1"), "gray"));
                lines.Add((Loc.Get("dungeon.react_default_2"), "white"));
                break;
        }

        return lines;
    }

    /// <summary>
    /// Get the artifact dropped by a specific Old God
    /// </summary>
    private ArtifactType? GetArtifactForGod(OldGodType god)
    {
        return god switch
        {
            OldGodType.Maelketh => ArtifactType.CreatorsEye,
            OldGodType.Veloura => ArtifactType.SoulweaversLoom,
            OldGodType.Thorgrim => ArtifactType.ScalesOfLaw,
            OldGodType.Noctura => ArtifactType.ShadowCrown,
            OldGodType.Aurelion => ArtifactType.SunforgedBlade,
            OldGodType.Terravok => ArtifactType.Worldstone,
            OldGodType.Manwe => null, // Manwe is the creator, no artifact
            _ => null
        };
    }

    // The prompt follows both a full redraw and a streamed MUD action. Show the final
    // roster after restoration, fees and group limits, then only changes during this visit.
    private List<string>? _lastCombatSplit;

    protected override Task<string> GetUserChoice()
    {
        ShowChangedCombatSplit(GetCurrentPlayer());
        return base.GetUserChoice();
    }

    private void ShowChangedCombatSplit(Character player)
    {
        if (player.TeamXPIsExplicit && !player.TeamXPEvenSplit)
            ShowCombatSplit(player, PresentTeammates(), onlyChanges: true);
        else _lastCombatSplit = null;
    }

    protected override string GetMudPromptName() => Loc.Get("dungeon.mud_prompt", currentDungeonLevel);

    protected override string[]? GetAmbientMessages() => new[]
    {
        Loc.Get("dungeon.ambient_drips"),
        Loc.Get("dungeon.ambient_torch"),
        Loc.Get("dungeon.ambient_skitters"),
        Loc.Get("dungeon.ambient_draft"),
        Loc.Get("dungeon.ambient_groan"),
        Loc.Get("dungeon.ambient_clang"),
        Loc.Get("dungeon.ambient_shadows"),
    };

    protected override void DisplayLocation()
    {
        terminal.ClearScreen();
        SweepWaitMarks();   // 1.3.8 H: any floor change, whatever moved the player

        // Get current room
        var room = currentFloor?.GetCurrentRoom();

        if (room != null && inRoomMode)
        {
            // 1.3.9: every room view carries its exits, so a client knows them in a level's first
            // room, after a teleport or a load, and when the room is drawn again after a fight
            EmitRoomInfo(room);
            DisplayRoomView(room);
            // 2.0: the web client's room detail and room menu, from this session's own draw only
            EmitRoomDetail(room);
            EmitWebMapForRoom();
            EmitRoomMenu(room);
        }
        else
        {
            DisplayFloorOverview();
        }
    }

    /// <summary>
    /// GMCP Room.Info for a dungeon room: id, name, floor and its cardinal exits.
    /// Cheap no-op when GMCP isn't negotiated.
    /// </summary>
    private void EmitRoomInfo(DungeonRoom room)
    {
        if (!UsurperRemake.Server.GmcpBridge.IsActive)
            return;
        var exits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (room.Exits != null)
        {
            foreach (var (direction, exit) in room.Exits)
                exits[direction.ToString().ToLowerInvariant()] = exit.TargetRoomId;
        }
        UsurperRemake.Server.GmcpBridge.Emit("Room.Info", new
        {
            num = room.Id,
            name = room.Name ?? "Dungeon Room",
            area = $"Dungeon Floor {currentDungeonLevel}",
            exits
        });
    }

    /// <summary>
    /// 2.0 phase 1: GMCP Room.Detail for the web client: what this session's room text shows and nothing more. The
    /// header's level and theme ("Level 6 | Catacombs") and danger rating out of 3 (ShowDangerIndicators prints both),
    /// the cleared, danger and boss tags it prints, each exit with the state its line shows (no target room, nothing
    /// about rooms not yet seen), and the features listed under "You notice". No trap: the text names one only on a
    /// random roll. The compact (BBS) view prints no exit descriptions and no "Level 6 | theme" line, so for it those
    /// are left out and the exit state is the compact line's. Phase 3a adds themeId, the DungeonTheme name, which is
    /// the same in every language (theme is the translated short name). Web client sessions only.
    /// </summary>
    private void EmitRoomDetail(DungeonRoom room)
    {
        if (!UsurperRemake.Server.GmcpBridge.IsWebClientActive || currentFloor == null) return;
        bool compact = IsBBSSession;
        // fully cleared shows on the screen reader exit list, and on the other lists under the global screen reader mode
        bool fullyClearedShown = compact ? GameConfig.ScreenReaderMode : IsScreenReader || GameConfig.ScreenReaderMode;
        var exits = room.Exits.Select(e =>
        {
            var state = ShownExitState(room, e.Value, fullyClearedShown);
            return new
            {
                key = GetDirectionKey(e.Key),
                description = compact ? null : e.Value.Description,
                state = state switch
                {
                    ExitShown.FullyCleared => "fully_cleared",
                    ExitShown.Cleared => "cleared",
                    ExitShown.Explored => "explored",
                    ExitShown.Unknown => "unknown",
                    _ => null,
                },
                stateLabel = state == ExitShown.Nothing ? null : compact ? BbsExitStateLabel(state) : ExitStateLabel(state),
            };
        }).ToList();
        string theme = GetThemeShortName(currentFloor.Theme);
        UsurperRemake.Server.GmcpBridge.EmitWebClient("Room.Detail", new
        {
            name = room.Name,
            level = currentDungeonLevel,
            theme,
            themeId = currentFloor.Theme.ToString(),   // 2.0 phase 3a: the language neutral theme, for the scene art
            header = compact ? null : $"{Loc.Get("dungeon.bbs_level")} {currentDungeonLevel} | {theme}",
            danger = new { rating = room.DangerRating, max = 3 },
            status = room.IsCleared ? "cleared" : room.HasMonsters ? "danger" : null,
            boss = room.IsBossRoom,
            exits,
            features = ExaminableFeatures(room).Select(ResolveFeatureName).ToList(),
        });
    }

    /// <summary>
    /// 2.0 phase 1: the room's Client.Menu: its exits, then RoomActions (the list the room key handler reads). An exit
    /// is labelled with the description its line shows; the compact (BBS) view shows none, so there it is the direction.
    /// </summary>
    private void EmitRoomMenu(DungeonRoom room)
    {
        bool compact = IsBBSSession;
        UsurperRemake.Server.WebClientMenu.Emit(UsurperRemake.Server.WebClientMenu.DungeonRoom, () => new List<UsurperRemake.Server.WebMenuGroup>
        {
            new(Loc.Get("web.menu.exits"), room.Exits.Select(e => new UsurperRemake.Server.WebMenuItem(GetDirectionKey(e.Key),
                compact ? Loc.Get($"dungeon.dir_{e.Key.ToString().ToLowerInvariant()}") : e.Value.Description, IsExitOpen(room, e.Key))).ToList()),
            // 1.3.10 (play test B10): each action sends the key the room prints (DrawKey: * and % for I and =); the
            // handler takes both
            new(Loc.Get("web.menu.actions"), RoomActions(room).Select(a => new UsurperRemake.Server.WebMenuItem(a.DrawKey, a.Label, a.Enabled)).ToList()),
        });
    }

    /// <summary>
    /// Display when player is in a specific room - the main exploration view
    /// </summary>
    private void DisplayRoomView(DungeonRoom room)
    {
        // v0.65.1: keep grouped followers' screens in sync with the leader. This fires on
        // every room render -- including the redraw the moment the dungeon loop resumes after
        // combat -- which fixes followers being stuck on the combat screen until they move.
        // PushRoomToFollowers self-guards (no-op for solo players / non-leaders / no followers).
        PushRoomToFollowers(room);
        if (IsBBSSession) { DisplayRoomViewBBS(room); return; }

        var player = GetCurrentPlayer();

        // Phase 2: Electron mode short-circuits to the graphical room renderer.
        // EmitDungeonEvents fires room/menu/stats events that the JS side maps
        // to the dungeon room overlay + action buttons. Skip the entire text
        // body to keep it from bleeding underneath. Cost: text-fallback users
        // who switch graphical → terminal mid-room won't see the room until
        // their next move. Acceptable for the hybrid model.
        if (GameConfig.ElectronMode)
        {
            EmitDungeonEvents(room, player);
            return;
        }

        // Room header with theme color
        terminal.SetColor(GetThemeColor(currentFloor.Theme));
        if (GameConfig.ScreenReaderMode)
        {
            terminal.WriteLine(room.Name);
        }
        else
        {
            terminal.WriteLine($"╔{new string('═', 55)}╗");
            terminal.WriteLine($"║  {TextWidth.PadRight(TextWidth.Truncate(room.Name, 52), 52)} ║");
            terminal.WriteLine($"╚{new string('═', 55)}╝");
        }

        // Show danger indicators
        ShowDangerIndicators(room);

        terminal.WriteLine("");

        // Blood Moon atmosphere (v0.52.0)
        if (currentPlayer != null && currentPlayer.IsBloodMoon)
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.blood_moon_atmosphere"), "  ");
            terminal.WriteLine("");
        }

        // Room description
        // v1.1.14: wrap at word boundaries, not at the terminal's 80th column.
        terminal.SetColor("white");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, room.Description);
        terminal.WriteLine("");

        // Atmospheric text (builds tension)
        terminal.SetColor("gray");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, room.AtmosphereText);
        terminal.WriteLine("");

        // Mystery breadcrumbs — early floors hint at something deeper (v0.49.6)
        if (currentDungeonLevel <= 5 && Random.Shared.Next(100) < 20)
        {
            var breadcrumbs = new[]
            {
                Loc.Get("dungeon.breadcrumb_1"),
                Loc.Get("dungeon.breadcrumb_2"),
                Loc.Get("dungeon.breadcrumb_3"),
                Loc.Get("dungeon.breadcrumb_4"),
                Loc.Get("dungeon.breadcrumb_5"),
                Loc.Get("dungeon.breadcrumb_6"),
                Loc.Get("dungeon.breadcrumb_7"),
                Loc.Get("dungeon.breadcrumb_8"),
            };
            terminal.SetColor("dark_magenta");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, breadcrumbs[Random.Shared.Next(breadcrumbs.Length)], "  ");
            terminal.SetColor("white");
            terminal.WriteLine("");
        }

        // Show what's in the room
        ShowRoomContents(room);

        // Show exits
        ShowExits(room);

        // Persistent mini-map (player request): compact floor map that redraws with
        // every room view. Preference-gated; SR players use the navigator instead.
        if (player?.DungeonAutoMap == true && !GameConfig.ScreenReaderMode)
            RenderMiniMap();

        // v0.65.4: point a brand-new zero-kill player at their first fight (no-op otherwise).
        ShowFirstFightGuidance(room, player);

        // Show room actions
        ShowRoomActions(room);

        // Quick status bar
        ShowQuickStatus(player);

        // Show level eligibility notification
        ShowLevelEligibilityMessage();

        // Electron emit was hoisted to the top of this method (Phase 2 — see comment there).
    }

    /// <summary>
    /// BBS compact room view - fits within 25 rows on an 80x25 terminal
    /// </summary>
    private void DisplayRoomViewBBS(DungeonRoom room)
    {
        var player = GetCurrentPlayer();

        // Line 1: Header with floor + room name
        string dangerIndicator = GameConfig.ScreenReaderMode
            ? Loc.Get("dungeon.danger_of", room.DangerRating, 3)
            : new string('*', room.DangerRating) + new string('.', 3 - room.DangerRating);
        string roomStatus = room.IsCleared ? Loc.Get("dungeon.tag_cleared") : room.HasMonsters ? Loc.Get("dungeon.tag_danger") : "";
        string bossTag = room.IsBossRoom ? " " + Loc.Get("dungeon.tag_boss") : "";
        ShowBBSHeader($"{Loc.Get("dungeon.floor", currentDungeonLevel)} - {room.Name} {dangerIndicator}{bossTag} {roomStatus}");

        // Line 2: Theme
        terminal.SetColor(GetThemeColor(currentFloor.Theme));
        string themeName = GetThemeShortName(currentFloor.Theme);
        terminal.Write($" {themeName}");
        terminal.SetColor("gray");
        // v1.1.14: wrap the description at word boundaries after the theme prefix.
        var descLines = UsurperRemake.UI.UIHelper.WordWrap(room.Description, UsurperRemake.UI.UIHelper.WrapWidth - 1, TextWidth.Width(themeName) + 3);
        terminal.WriteLine($" | {descLines[0]}");
        foreach (var line in descLines.Skip(1))
            terminal.WriteLine($" {line}");

        // Blood Moon atmosphere (v0.52.0)
        if (player != null && player.IsBloodMoon)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("dungeon.blood_moon_atmosphere_bbs")}");
        }

        // Lines 3-6: Room contents (compact, 1 line each)
        if (room.HasMonsters && !room.IsCleared)
        {
            terminal.SetColor("red");
            terminal.WriteLine(room.IsBossRoom
                ? Loc.Get("dungeon.bbs_boss_presence")
                : Loc.Get("dungeon.bbs_hostile_creatures"));
        }
        if (room.HasTreasure && !room.TreasureLooted)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.bbs_treasure_glints"));
        }
        if (room.HasEvent && !room.EventCompleted)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine($" >> {GetEventHint(room.EventType).TrimStart('>', ' ').TrimEnd('<', '>', ' ')} <<");
        }
        if (room.HasStairsDown)
        {
            terminal.SetColor("blue");
            terminal.WriteLine(Loc.Get("dungeon.bbs_stairs_down"));
        }

        // Features (1 line)
        var uninteractedFeatures = ExaminableFeatures(room);
        if (uninteractedFeatures.Any())
        {
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("dungeon.bbs_notice"));
            terminal.SetColor("white");
            terminal.WriteLine(string.Join(", ", uninteractedFeatures.Select(f => ResolveFeatureName(f))));
        }

        // Exits (1 line)
        terminal.SetColor("white");
        terminal.Write(Loc.Get("dungeon.bbs_exits"));
        foreach (var exit in room.Exits)
        {
            var dirKey = GetDirectionKey(exit.Key);
            string status = BbsExitStateLabel(ShownExitState(room, exit.Value, GameConfig.ScreenReaderMode));
            terminal.SetColor("darkgray");
            terminal.Write(" [");
            terminal.SetColor(IsExitOpen(room, exit.Key) ? "bright_cyan" : "darkgray");
            terminal.Write(dirKey);
            terminal.SetColor("darkgray");
            terminal.Write("]");
            terminal.SetColor("gray");
            terminal.Write(status);
        }
        terminal.WriteLine("");

        ShowGuardedLine(room);

        // Party info (1 line)
        if (teammates.Count > 0)
        {
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("dungeon.bbs_party_count", 1 + teammates.Count));
            terminal.SetColor("white");
            terminal.WriteLine(string.Join(", ", teammates.Select(t => t.Name2)));
        }

        // v0.65.4: first-fight guidance for brand-new zero-kill players (no-op otherwise).
        ShowFirstFightGuidance(room, player);

        terminal.WriteLine("");

        // Actions - context-sensitive rows; 2.0: what shows is decided by RoomActions, the list the key handler reads
        var acts = RoomActions(room).ToDictionary(a => a.Key);
        string KeyColor(string key) => acts[key].Guarded ? "darkgray" : "bright_yellow";
        var row1 = new List<(string key, string color, string label)>();
        if (acts["F"].Drawn)
            row1.Add(("F", "bright_yellow", Loc.Get("dungeon.bbs_fight")));
        if (acts["T"].Drawn)
            row1.Add(("T", "bright_yellow", Loc.Get("dungeon.bbs_treasure")));
        if (acts["V"].Drawn)
            row1.Add(("V", KeyColor("V"), Loc.Get("dungeon.bbs_investigate")));
        if (acts["X"].Drawn)
            row1.Add(("X", KeyColor("X"), Loc.Get("dungeon.bbs_examine")));
        if (acts["D"].Drawn)
            row1.Add(("D", "bright_yellow", Loc.Get("dungeon.bbs_descend")));
        if (acts["R"].Drawn)
            row1.Add(("R", "bright_yellow", Loc.Get("dungeon.bbs_camp")));
        if (acts["U"].Drawn)
            row1.Add(("U", "bright_yellow", Loc.Get("dungeon.bbs_willow", player.WillowDraughts)));

        if (row1.Count > 0)
            ShowBBSMenuRow(row1.ToArray());

        ShowBBSMenuRow(
            ("M", "bright_yellow", Loc.Get("dungeon.bbs_map_label")),
            ("G", "bright_yellow", Loc.Get("dungeon.bbs_guide_label")),
            ("I", "bright_yellow", Loc.Get("dungeon.bbs_inv")),
            ("P", "bright_yellow", Loc.Get("dungeon.bbs_potions_label")),
            ("=", "bright_yellow", Loc.Get("dungeon.bbs_status_label")),
            ("Q", KeyColor("Q"), Loc.Get("dungeon.bbs_leave"))
        );

        // Status line
        terminal.SetColor("darkgray");
        terminal.Write($" {Loc.Get("combat.bar_hp")}:");
        float hpPct = player.MaxHP > 0 ? (float)player.HP / player.MaxHP : 0;
        terminal.SetColor(hpPct > 0.5f ? "bright_green" : hpPct > 0.25f ? "yellow" : "bright_red");
        terminal.Write($"{player.HP}/{player.MaxHP}");
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("dungeon.bbs_potions")); // the key carries its own leading space and colon
        terminal.SetColor("green");
        terminal.Write($"{player.Healing}/{player.MaxPotions}");
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("dungeon.bbs_gold")); // the key carries its own leading space and colon
        terminal.SetColor("yellow");
        terminal.Write($"{player.Gold:N0}");
        if (player.MaxMana > 0)
        {
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("dungeon.bbs_mana")); // the key carries its own leading space and colon
            terminal.SetColor("blue");
            terminal.Write($"{player.Mana}/{player.MaxMana}");
        }
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("dungeon.bbs_lv")); // the key carries its own leading space and colon
        terminal.SetColor("cyan");
        terminal.WriteLine($"{player.Level}");

        // Training points reminder only shown on Main Street (where Level Master is accessible)

        // Electron graphical client events
        EmitDungeonEvents(room, player);
    }

    /// <summary>
    /// BBS compact floor overview - fits within 25 rows on an 80x25 terminal
    /// </summary>
    private void DisplayFloorOverviewBBS()
    {
        var player = GetCurrentPlayer();

        // Line 1: Header
        ShowBBSHeader($"{Loc.Get("dungeon.floor", currentDungeonLevel).ToUpper()} - {GetThemeShortName(currentFloor.Theme)}");

        // Line 2: Floor stats
        int explored = currentFloor.Rooms.Count(r => r.IsExplored);
        int cleared = currentFloor.Rooms.Count(r => r.IsCleared);
        terminal.SetColor("white");
        terminal.Write($" {Loc.Get("dungeon.rooms")}:{currentFloor.Rooms.Count}");
        terminal.SetColor("gray");
        terminal.Write($" {Loc.Get("dungeon.explored_count")}:");
        terminal.SetColor(explored == currentFloor.Rooms.Count ? "bright_green" : "yellow");
        terminal.Write($"{explored}/{currentFloor.Rooms.Count}");
        terminal.SetColor("gray");
        terminal.Write($" {Loc.Get("dungeon.cleared_count")}:");
        terminal.SetColor(cleared == currentFloor.Rooms.Count ? "bright_green" : "yellow");
        terminal.Write($"{cleared}/{currentFloor.Rooms.Count}");
        terminal.SetColor("gray");
        terminal.Write($" {Loc.Get("dungeon.danger_level")}:");
        terminal.SetColor(currentFloor.DangerLevel >= 7 ? "red" : currentFloor.DangerLevel >= 4 ? "yellow" : "green");
        terminal.WriteLine($"{currentFloor.DangerLevel}/10");

        // Line 3: Party
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("dungeon.your_party", 1 + teammates.Count));
        if (teammates.Count > 0)
        {
            terminal.SetColor("white");
            terminal.Write($" ({string.Join(", ", teammates.Select(t => t.Name2))})");
        }
        terminal.WriteLine("");

        // Line 4: Seal hint (if applicable)
        if (currentFloor.HasUncollectedSeal && !currentFloor.SealCollected)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("dungeon.seal_hint"));
        }

        // Line 5: Floor guidance hint (reuse the existing logic in compact form)
        ShowFloorGuidanceBBS(currentDungeonLevel);

        // Line 6: Level eligibility
        if (player != null && player.Level < GameConfig.MaxLevel)
        {
            long experienceNeeded = GameConfig.GetExperienceForLevel(player.Level + 1);
            if (player.Experience >= experienceNeeded)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("dungeon.level_raise"));
            }
        }

        terminal.WriteLine("");

        // Menu rows
        ShowBBSMenuRow(
            ("E", "bright_yellow", Loc.Get("dungeon.bbs_enter")),
            ("J", "bright_yellow", Loc.Get("dungeon.bbs_journal")),
            ("T", "bright_yellow", Loc.Get("dungeon.bbs_party")),
            ("S", "bright_yellow", Loc.Get("dungeon.bbs_status_label"))
        );
        ShowBBSMenuRow(
            ("L", "bright_yellow", Loc.Get("dungeon.bbs_level_change")),
            ("R", "bright_yellow", Loc.Get("dungeon.bbs_return"))
        );

        // Footer status
        ShowBBSFooter();
    }

    /// <summary>
    /// Compact floor guidance for BBS mode (1 line max)
    /// </summary>
    private void ShowFloorGuidanceBBS(int floor)
    {
        var story = StoryProgressionSystem.Instance;
        string? hint = null;
        string color = "gray";

        // Seal and boss floors
        if (floor == 15 && !story.CollectedSeals.Contains(SealType.FirstWar))
        { hint = Loc.Get("dungeon.guide_seal_2"); color = "bright_cyan"; }
        else if (floor == 25 && !story.GodHintCleared(OldGodType.Maelketh))
        { hint = Loc.Get("dungeon.guide_maelketh"); color = "bright_red"; }
        else if (floor == 30 && !story.CollectedSeals.Contains(SealType.Corruption))
        { hint = Loc.Get("dungeon.guide_seal_3"); color = "bright_cyan"; }
        else if (floor == 40 && !story.GodHintCleared(OldGodType.Veloura))
        { hint = Loc.Get("dungeon.guide_veloura"); color = "bright_magenta"; }
        else if (floor == 45 && !story.CollectedSeals.Contains(SealType.Imprisonment))
        { hint = Loc.Get("dungeon.guide_seal_4"); color = "bright_cyan"; }
        else if (floor == 55 && !story.GodHintCleared(OldGodType.Thorgrim))
        { hint = Loc.Get("dungeon.guide_thorgrim"); color = "bright_cyan"; }
        else if (floor == 60 && !story.CollectedSeals.Contains(SealType.Prophecy))
        { hint = Loc.Get("dungeon.guide_seal_5"); color = "bright_cyan"; }
        else if (floor == 70 && !story.GodHintCleared(OldGodType.Noctura))
        { hint = Loc.Get("dungeon.guide_noctura"); color = "bright_magenta"; }
        else if (floor == 80 && !story.CollectedSeals.Contains(SealType.Regret))
        { hint = Loc.Get("dungeon.guide_seal_6"); color = "bright_cyan"; }
        else if (floor == 85 && !story.GodHintCleared(OldGodType.Aurelion))
        { hint = Loc.Get("dungeon.guide_aurelion"); color = "bright_yellow"; }
        else if (floor == 95 && !story.GodHintCleared(OldGodType.Terravok))
        { hint = Loc.Get("dungeon.guide_terravok"); color = "bright_yellow"; }
        else if (floor == 99 && !story.CollectedSeals.Contains(SealType.Truth))
        { hint = Loc.Get("dungeon.guide_seal_final"); color = "bright_cyan"; }
        else if (floor == 100)
        { hint = Loc.Get("dungeon.guide_manwe"); color = "bright_white"; }

        if (hint != null)
        {
            terminal.SetColor(color);
            terminal.WriteLine($" {hint}");
        }
    }

    private void ShowDangerIndicators(DungeonRoom room)
    {
        terminal.SetColor("darkgray");
        terminal.Write($"{Loc.Get("dungeon.bbs_level")} {currentDungeonLevel} | ");

        // Show floor theme
        terminal.SetColor(GetThemeColor(currentFloor.Theme));
        terminal.Write($"{GetThemeShortName(currentFloor.Theme)} | ");

        // Danger rating
        terminal.SetColor(room.DangerRating >= 3 ? "red" : room.DangerRating >= 2 ? "yellow" : "green");
        if (GameConfig.ScreenReaderMode)
        {
            terminal.Write(Loc.Get("dungeon.danger_of", room.DangerRating, 3));
        }
        else
        {
            terminal.Write(Loc.Get("dungeon.bbs_danger")); // v1.1.14: the label already ends in ": "
            for (int i = 0; i < room.DangerRating; i++) terminal.Write("*");
            for (int i = room.DangerRating; i < 3; i++) terminal.Write(".");
        }

        // Room status
        if (room.IsCleared)
        {
            terminal.SetColor("green");
            terminal.Write($" {Loc.Get("dungeon.tag_cleared")}");
        }
        else if (room.HasMonsters)
        {
            terminal.SetColor("red");
            terminal.Write($" {Loc.Get("dungeon.tag_danger")}");
        }

        if (room.IsBossRoom)
        {
            terminal.SetColor("bright_red");
            terminal.Write($" {Loc.Get("dungeon.tag_boss")}");
        }

        terminal.WriteLine("");
    }

    private void ShowRoomContents(DungeonRoom room)
    {
        bool hasAnything = false;

        // Monsters present (not yet cleared)
        if (room.HasMonsters && !room.IsCleared)
        {
            terminal.SetColor("red");
            if (room.IsBossRoom)
            {
                terminal.WriteLine(Loc.Get("dungeon.room_boss_presence"));
            }
            else
            {
                var monsterHints = new[]
                {
                    Loc.Get("dungeon.monster_hint_1"),
                    Loc.Get("dungeon.monster_hint_2"),
                    Loc.Get("dungeon.monster_hint_3"),
                    Loc.Get("dungeon.monster_hint_4")
                };
                terminal.WriteLine(monsterHints[dungeonRandom.Next(monsterHints.Length)]);
            }
            hasAnything = true;
        }

        // Treasure
        if (room.HasTreasure && !room.TreasureLooted)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.room_treasure_glints"));
            hasAnything = true;
        }

        // Trap detection hint — class-specific detection chance
        if (room.HasTrap && !room.TrapTriggered)
        {
            double detectChance = currentPlayer.Class switch
            {
                CharacterClass.Assassin => 0.65,  // Trained to spot traps
                CharacterClass.Ranger => 0.50,    // Wilderness instincts
                CharacterClass.Jester => 0.40,    // Street-smart awareness
                CharacterClass.Bard => 0.35,      // Perceptive
                _ => 0.25                          // General awareness
            };
            if (dungeonRandom.NextDouble() < detectChance)
            {
                terminal.SetColor("magenta");
                if (currentPlayer.Class == CharacterClass.Assassin)
                    terminal.WriteLine(Loc.Get("dungeon.trap_detect_assassin"));
                else if (currentPlayer.Class == CharacterClass.Ranger)
                    terminal.WriteLine(Loc.Get("dungeon.trap_detect_ranger"));
                else
                    terminal.WriteLine(Loc.Get("dungeon.trap_detect_general"));
                hasAnything = true;
            }
        }

        // Event
        if (room.HasEvent && !room.EventCompleted)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(GetEventHint(room.EventType));
            hasAnything = true;
        }

        // Stairs
        if (room.HasStairsDown)
        {
            terminal.SetColor("blue");
            terminal.WriteLine(Loc.Get("dungeon.room_stairs_down"));
            hasAnything = true;
        }

        // Features to examine
        if (HasExaminableFeatures(room))
        {
            terminal.SetColor("cyan");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.you_notice"));
            foreach (var feature in ExaminableFeatures(room))
            {
                terminal.Write("  - ");
                terminal.SetColor("white");
                terminal.WriteLine(ResolveFeatureName(feature));
                terminal.SetColor("cyan");
            }
            hasAnything = true;
        }

        if (hasAnything)
            terminal.WriteLine("");
    }

    private string GetEventHint(DungeonEventType eventType) => Loc.Get(EventHintKey(eventType));

    /// <summary>1.2.4: the event hint in `lang`, for a follower's room view.</summary>
    private static string GetEventHintIn(DungeonEventType eventType, string lang) => Loc.GetIn(lang, EventHintKey(eventType));

    private static string EventHintKey(DungeonEventType eventType)
    {
        return eventType switch
        {
            DungeonEventType.TreasureChest => "dungeon.event_hint_chest",
            DungeonEventType.Merchant => "dungeon.event_hint_merchant",
            DungeonEventType.Shrine => "dungeon.event_hint_shrine",
            DungeonEventType.NPCEncounter => "dungeon.event_hint_npc",
            DungeonEventType.Puzzle => "dungeon.event_hint_puzzle",
            DungeonEventType.RestSpot => "dungeon.event_hint_rest",
            DungeonEventType.MysteryEvent => "dungeon.event_hint_mystery",
            DungeonEventType.Settlement => "dungeon.event_hint_settlement",
            _ => "dungeon.event_hint_default"
        };
    }

    /// <summary>2.0: what an exit's line says about the room behind it. Nothing: the target room is not on the floor.</summary>
    internal enum ExitShown { Nothing, Unknown, Explored, Cleared, FullyCleared }

    /// <summary>
    /// 2.0: the state an exit line shows, as the room text decides it: fully cleared only where that text says it
    /// (fullyClearedShown), else cleared, explored or unknown. The room text and Room.Detail both read this.
    /// </summary>
    private ExitShown ShownExitState(DungeonRoom room, RoomExit exit, bool fullyClearedShown)
    {
        var targetRoom = currentFloor.GetRoom(exit.TargetRoomId);
        if (targetRoom == null) return ExitShown.Nothing;
        if (targetRoom.IsCleared)
            return fullyClearedShown && IsDirectionFullyCleared(exit.TargetRoomId, room.Id) ? ExitShown.FullyCleared : ExitShown.Cleared;
        return targetRoom.IsExplored ? ExitShown.Explored : ExitShown.Unknown;
    }

    /// <summary>2.0: the status the compact (BBS) exit line prints after the key.</summary>
    private static string BbsExitStateLabel(ExitShown state) => state switch
    {
        ExitShown.FullyCleared => Loc.Get("dungeon.exit_all_clear"),
        ExitShown.Cleared => Loc.Get("dungeon.exit_cleared"),
        ExitShown.Explored => Loc.Get("dungeon.exit_explored"),
        ExitShown.Unknown => "(?)",
        _ => "",
    };

    private static string ExitStateLabel(ExitShown state) => state switch
    {
        ExitShown.FullyCleared => Loc.Get("dungeon.fully_cleared"),
        ExitShown.Cleared => Loc.Get("dungeon.cleared"),
        ExitShown.Explored => Loc.Get("dungeon.explored"),
        ExitShown.Unknown => Loc.Get("dungeon.unknown"),
        _ => "",
    };

    private void ShowExits(DungeonRoom room)
    {
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.exits"));

        foreach (var exit in room.Exits)
        {
            var dirKey = GetDirectionKey(exit.Key);

            if (IsScreenReader)
            {
                var state = ShownExitState(room, exit.Value, fullyClearedShown: true);
                string status = state == ExitShown.Nothing ? "" : $" ({ExitStateLabel(state)})";
                if (!IsExitOpen(room, exit.Key)) status += $" ({Loc.Get("dungeon.guarded_tag")})";
                terminal.WriteLine($"{dirKey}. {exit.Value.Description}{status}");
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor(IsExitOpen(room, exit.Key) ? "bright_cyan" : "darkgray");
                terminal.Write(dirKey);
                terminal.SetColor("darkgray");
                terminal.Write("] ");

                terminal.SetColor("gray");
                terminal.Write(exit.Value.Description);

                // Show target room status
                var state = ShownExitState(room, exit.Value, GameConfig.ScreenReaderMode);
                if (state != ExitShown.Nothing)
                {
                    terminal.SetColor(state == ExitShown.Explored ? "yellow" : state == ExitShown.Unknown ? "darkgray" : "green");
                    terminal.Write($" ({ExitStateLabel(state)})");
                }

                terminal.WriteLine("");
            }
        }
        terminal.WriteLine("");
    }

    /// <summary>
    /// 1.3.24: true when living monsters shut the room: until they are beaten only the fight, the door the party came
    /// in by and the party's own things (potions, herbs, gear, map, guide, status) are open. Not the boss room of the
    /// god who is met in the Temple: no fight can be had there, so it shuts nothing.
    /// </summary>
    private bool IsGuarded(DungeonRoom room) =>
        room.HasMonsters && !room.IsCleared && !(room.IsBossRoom && currentDungeonLevel == 85 && AurelionAwaitsAtTemple());

    /// <summary>1.3.24: the exit that leads to the room the party came from, or null when none is known or there is none.</summary>
    private Direction? WayBack(DungeonRoom room)
    {
        if (_cameFrom is not { } came || came.Floor != currentDungeonLevel || came.Room != room.Id) return null;
        foreach (var (direction, exit) in room.Exits)
            if (exit.TargetRoomId == came.From && currentFloor.GetRoom(came.From) != null) return direction;
        return null;
    }

    /// <summary>1.3.24: whether the party may take this exit: in a guarded room only the way back.</summary>
    private bool IsExitOpen(DungeonRoom room, Direction direction) => !IsGuarded(room) || WayBack(room) == direction;

    /// <summary>1.3.24: a guarded room holds the party in the dungeon only while a safe room lies behind it.</summary>
    private bool MayLeaveDungeon(DungeonRoom room) =>
        !IsGuarded(room) || WayBack(room) is not { } back || IsGuarded(currentFloor.GetRoom(room.Exits[back].TargetRoomId)!);

    /// <summary>1.3.24: the line that says what a guarded room allows, in `lang`; null in a room that is not guarded.</summary>
    private string? GuardedLine(DungeonRoom room, string lang)
    {
        if (!IsGuarded(room)) return null;
        return WayBack(room) is { } back
            ? Loc.GetIn(lang, "dungeon.guarded_back", GetDirectionKey(back))
            : Loc.GetIn(lang, "dungeon.guarded_leave");
    }

    private void ShowGuardedLine(DungeonRoom room)
    {
        if (GuardedLine(room, GameConfig.Language) is { } line) terminal.WriteLine($"  {line}", "yellow");
    }

    /// <summary>
    /// 1.3.24: a fight in this room ended and its monsters still stand: the party falls back to the room it came from.
    /// Without a way back it stays where it is.
    /// </summary>
    private void FallBackToLastRoom(DungeonRoom room)
    {
        if (currentPlayer == null || currentPlayer.HP <= 0 || currentFloor.CurrentRoomId != room.Id) return;
        if (WayBack(room) is not { } back) return;
        var last = currentFloor.GetRoom(room.Exits[back].TargetRoomId)!;
        currentFloor.CurrentRoomId = last.Id;
        _cameFrom = (currentDungeonLevel, last.Id, room.Id);
        terminal.WriteLine(Loc.Get("dungeon.you_return_room", last.Name), "yellow");
        RejoinWaitersIn(last.Id);
        EmitRoomInfo(last);
        PushRoomToFollowers(last);
    }

    /// <summary>
    /// 2.0: one action of the room menu. Key is the key the room handler takes (ProcessRoomChoice); DrawKey is the key the
    /// visual and screen reader menus print (the global * and % for I and =). Enabled is the handler's own condition for
    /// doing the action (otherwise it says why not); Drawn is whether the menus show it; Contextual actions get a line each.
    /// 1.3.24: Guarded is an action the room has and its monsters shut: drawn gray, and refused with GuardedLine.
    /// </summary>
    internal sealed record RoomAction(string Key, string DrawKey, string Label, string Color, bool Enabled, bool Drawn, bool Contextual, bool Guarded = false);

    /// <summary>
    /// 2.0: the room's actions, in menu order. The one list the room menus (visual, screen reader, BBS), the room key
    /// handler and the web client's Client.Menu read, so the keys shown and the keys taken cannot drift apart.
    /// </summary>
    internal List<RoomAction> RoomActions(DungeonRoom room)
    {
        bool monstersHere = room.HasMonsters && !room.IsCleared;
        bool safe = room.IsCleared || !room.HasMonsters;
        bool treasure = room.HasTreasure && !room.TreasureLooted && safe;
        bool roomEvent = room.HasEvent && !room.EventCompleted;
        bool examine = HasExaminableFeatures(room);
        bool stairs = room.HasStairsDown && safe;
        bool camp = safe && !hasCampedThisFloor;
        int herbs = currentPlayer.TotalHerbCount;
        int willow = currentPlayer.WillowDraughts;
        bool party = teammates.Count > 0;
        bool guarded = IsGuarded(room);
        bool leave = MayLeaveDungeon(room);
        RoomAction Here(string key, string labelKey, bool can) => new(key, key, Loc.Get(labelKey), "white", can, can, true);
        RoomAction HereOnceClear(string key, string labelKey, bool has) => new(key, key, Loc.Get(labelKey), "white", has && !guarded, has, true, has && guarded);
        RoomAction Always(string key, string drawKey, string labelKey) => new(key, drawKey, Loc.Get(labelKey), "white", true, true, false);
        return new List<RoomAction>
        {
            Here("F", "dungeon.fight", monstersHere),
            Here("T", "dungeon.collect_treasure", treasure),
            HereOnceClear("V", "dungeon.investigate", roomEvent),
            HereOnceClear("X", "dungeon.examine", examine),
            Here("D", "dungeon.descend_stairs", stairs),
            Here("R", "dungeon.make_camp", camp),
            Always("M", "M", "dungeon.map"),
            Always("G", "G", "dungeon.guide"),
            Always("I", "*", "dungeon.inventory"),
            Always("P", "P", "dungeon.potions"),
            // J and U are taken with none carried too; the herb pouch and DrinkWillowDraught then say so
            new("J", "J", Loc.Get("dungeon.herbs", herbs.ToString()), "bright_green", herbs > 0, herbs > 0, false),
            new("U", "U", Loc.Get("dungeon.willow", willow.ToString()), "bright_cyan",
                willow > 0 && currentPlayer.Mental < MentalSystem.GetCap(currentPlayer), willow > 0, false),
            new("Y", "Y", Loc.Get("dungeon.party"), "white", party, party, false),
            Always("=", "%", "dungeon.status"),
            new("Q", "Q", Loc.Get("dungeon.leave_dungeon"), "white", leave, true, false, !leave),
        };
    }

    private void ShowRoomActions(DungeonRoom room)
    {
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.actions"));

        var drawn = RoomActions(room).Where(a => a.Drawn).ToList();

        if (IsScreenReader)
        {
            // Screen reader: plain text menu
            foreach (var a in drawn.Select(a => a.Guarded ? a with { Label = $"{a.Label} ({Loc.Get("dungeon.guarded_tag")})" } : a))
                WriteSRMenuOption(a.DrawKey, a.Label);
            ShowGuardedLine(room);
            terminal.WriteLine("");
            return;
        }

        // The room's own actions (fight, treasure, event, examine, stairs, camp), a line each
        foreach (var a in drawn.Where(a => a.Contextual))
        {
            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor(a.Guarded ? "darkgray" : "bright_yellow");
            terminal.Write(a.DrawKey);
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor(a.Guarded ? "darkgray" : a.Color);
            terminal.WriteLine(a.Label);
        }

        // General options, on one line
        var general = drawn.Where(a => !a.Contextual).ToList();
        for (int i = 0; i < general.Count; i++)
        {
            var a = general[i];
            terminal.SetColor("darkgray");
            terminal.Write(i == 0 ? "  [" : "[");
            terminal.SetColor(a.Guarded ? "darkgray" : "bright_yellow");
            terminal.Write(a.DrawKey);
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor(a.Guarded ? "darkgray" : a.Color);
            if (i == general.Count - 1) terminal.WriteLine(a.Label);
            else terminal.Write($"{a.Label}  ");
        }

        ShowGuardedLine(room);
        terminal.WriteLine("");
    }

    /// <summary>
    /// Helper: emit a choice prompt for the Electron graphical client before a GetInput call.
    /// No-op if not in Electron mode.
    /// </summary>
    /// <summary>v1.2.5: the theme id sent when there is no floor; the client picks its default art by it, so it
    /// stays this English id in every language.</summary>
    private const string UnknownThemeId = "Unknown";

    private void EmitChoices(string context, string title, params (string key, string label, string style)[] options)
    {
        if (!GameConfig.ElectronMode) return;
        var choiceList = options.Select(o => new ElectronBridge.ChoiceOption { Key = o.key, Label = o.label, Style = o.style }).ToList();
        ElectronBridge.EmitChoicePrompt(context, title, choiceList);
    }

    /// <summary>
    /// Emit structured dungeon state for the Electron graphical client
    /// </summary>
    private void EmitDungeonEvents(DungeonRoom room, Character player)
    {
        if (!GameConfig.ElectronMode) return;

        // Room state
        var exitData = room.Exits.Select(e =>
        {
            var targetRoom = currentFloor?.Rooms?.FirstOrDefault(r => r.Id == e.Value.TargetRoomId);
            return new
            {
                dir = e.Key.ToString().Substring(0, 1),
                label = e.Key.ToString(),
                cleared = targetRoom?.IsCleared ?? false,
                desc = e.Value.Description ?? ""
            };
        }).ToList();

        ElectronBridge.Emit("dungeon_room", new
        {
            floor = currentDungeonLevel,
            theme = currentFloor?.Theme.ToString() ?? UnknownThemeId,
            roomName = room.Name,
            description = room.Description,
            atmosphere = room.AtmosphereText,
            hasMonsters = room.HasMonsters,
            monsterCount = room.Monsters?.Count ?? 0,
            isCleared = room.IsCleared,
            hasEvent = room.HasEvent,
            hasTreasure = room.HasTreasure,
            hasFeatures = room.Features?.Count > 0,
            features = room.Features?.Select(f => f.Name).ToList() ?? new List<string>(),
            dangerRating = room.DangerRating,
            exits = exitData,
            potions = player is Player pp ? pp.Healing : 0,
            maxPotions = player is Player pp2 ? pp2.MaxPotions : 0,
        });

        // Actions available
        var actions = new List<ElectronBridge.MenuItemData>();
        if (room.HasMonsters && !room.IsCleared)
            actions.Add(new() { Key = "F", Label = "Fight", Category = "combat", Icon = "fight" });
        if (room.HasTreasure)
            actions.Add(new() { Key = "T", Label = "Treasure", Category = "interact", Icon = "treasure" });
        bool guarded = IsGuarded(room);
        if (room.HasEvent && !guarded)
            actions.Add(new() { Key = "V", Label = "Event", Category = "interact", Icon = "event" });
        if (room.Features?.Count > 0 && !guarded)
            actions.Add(new() { Key = "X", Label = "Examine", Category = "interact", Icon = "examine" });

        // Navigation from room exits
        foreach (var dir in room.Exits.Keys.Where(d => IsExitOpen(room, d)))
        {
            string key = dir.ToString().Substring(0, 1);
            actions.Add(new() { Key = key, Label = dir.ToString(), Category = "move", Icon = dir.ToString().ToLower() });
        }

        // Utility
        actions.Add(new() { Key = "R", Label = "Rest", Category = "utility", Icon = "rest" });
        actions.Add(new() { Key = "M", Label = "Map", Category = "utility", Icon = "map" });
        if (MayLeaveDungeon(room))
            actions.Add(new() { Key = "Q", Label = "Leave", Category = "utility", Icon = "leave" });

        ElectronBridge.EmitMenu(actions);

        // Player stats
        bool isManaClass = player is Player p && p.IsManaClass;
        ElectronBridge.EmitStats(
            player.HP, player.MaxHP,
            isManaClass ? player.Mana : 0, isManaClass ? player.MaxMana : 0,
            isManaClass ? 0 : player.Stamina, isManaClass ? 0 : player.BaseStamina,
            player.Gold, player.Level,
            player.ClassName, player.Race.ToString(),
            player.DisplayName);
    }

    private void ShowQuickStatus(Character player)
    {
        if (!GameConfig.ScreenReaderMode)
        {
            terminal.SetColor("darkgray");
            terminal.Write(new string('─', 57));
            terminal.WriteLine("");
        }

        // v1.1.15: visible column on the current line, tracked from each plain string actually
        // written (not a guess), so every segment below (HP, Potions, Gold, XP, then the trailing
        // tags) wraps correctly regardless of language, screen-reader mode (no bar) or stat width
        // (HP/gold/XP digits can each run much wider at high level than at level 1).
        int col = 0;

        // v1.1.15: every segment wraps to a new line whenever appending it (plus its "  "
        // separator) would push the line past 80 visible columns. A segment that still would not
        // fit alone at the start of a fresh line is written anyway (nothing shorter to fall back
        // to); that has not happened with any current segment or tag text. `write` performs the
        // segment's own SetColor/Write calls so a multi-part segment (the HP bar) is never split
        // across the wrap point.
        void AppendSegment(int width, Action write)
        {
            int sep = col > 0 ? 2 : 0;
            if (col > 0 && col + sep + width > 80)
            {
                terminal.WriteLine("");
                col = 0;
                sep = 0;
            }
            if (sep > 0) terminal.Write("  ");
            write();
            col += sep + width;
        }

        // Health bar
        string hpLabel = $"{Loc.Get("status.hp")}: ";
        string hpValue = $" {player.HP}/{player.MaxHP}";
        int hpBarWidth = GameConfig.ScreenReaderMode ? 0 : 22; // "[" + 20 fill chars + "]"; DrawBar itself no-ops under screen reader
        AppendSegment(TextWidth.Width(hpLabel) + hpBarWidth + TextWidth.Width(hpValue), () =>
        {
            terminal.SetColor("white");
            terminal.Write(hpLabel);
            DrawBar(player.HP, player.MaxHP, 20, "red", "darkgray");
            terminal.SetColor("white");
            terminal.Write(hpValue);
        });

        // Potions
        string potionsText = $"{Loc.Get("status.potions")}: {player.Healing}/{player.MaxPotions}";
        AppendSegment(TextWidth.Width(potionsText), () =>
        {
            terminal.SetColor("green");
            terminal.Write(potionsText);
        });

        // Gold
        string goldText = $"{Loc.Get("status.gold_label")}: {player.Gold:N0}";
        AppendSegment(TextWidth.Width(goldText), () =>
        {
            terminal.SetColor("yellow");
            terminal.Write(goldText);
        });

        // v0.65.4: ambient XP progress -- makes every fight visibly count toward the next level,
        // the cheapest lever on the "one more fight before I log off" impulse (and the L1-3 stall).
        string xpText = player.Level < 100
            ? Loc.Get("status.xp_compact", player.Level, player.Experience, GameConfig.GetExperienceForLevel(player.Level + 1))
            : Loc.Get("status.xp_max", player.Level);
        AppendSegment(TextWidth.Width(xpText), () =>
        {
            terminal.SetColor("bright_cyan");
            terminal.Write(xpText);
        });

        // Trailing tags (fatigue, mental, danger) go through the same wrap.
        void AppendTag(string text, string color)
        {
            if (string.IsNullOrEmpty(text)) return;
            AppendSegment(TextWidth.Width(text), () =>
            {
                terminal.SetColor(color);
                terminal.Write(text);
            });
        }

        // Fatigue indicator (only when Tired or Exhausted)
        var (fatigueLabel, fatigueColor) = player.GetFatigueTier();
        if (!string.IsNullOrEmpty(fatigueLabel) && fatigueLabel != "Well-Rested")
            AppendTag(fatigueLabel, fatigueColor);

        // Mental band tag (v1.1.15), both modes; empty at Stable
        var (mentalTagLabel, mentalTagColor) = MentalUi.GetMentalTag(player);
        AppendTag(mentalTagLabel, mentalTagColor);

        // v0.65.6 compact floor danger tag: persistent room-bar reminder whenever
        // the floor runs above the player's level (all floor-change paths -- entry,
        // stairs, level select -- render through this bar, so no path is missed).
        int dangerGap = currentDungeonLevel - player.Level;
        if (dangerGap >= 1)
        {
            string dangerColor = dangerGap >= 6 ? "bright_red" : dangerGap >= 3 ? "red" : "yellow";
            string dangerText = Loc.Get(dangerGap >= 6 ? "dungeon.danger_tag_deadly"
                : dangerGap >= 3 ? "dungeon.danger_tag_dangerous"
                : "dungeon.danger_tag_risky", dangerGap);
            AppendTag(dangerText, dangerColor);
        }

        terminal.WriteLine("");
    }

    private void DrawBar(long current, long max, int width, string fillColor, string emptyColor)
    {
        if (GameConfig.ScreenReaderMode) return;

        int filled = max > 0 ? (int)((current * width) / max) : 0;
        filled = Math.Max(0, Math.Min(width, filled));

        terminal.Write("[");
        terminal.SetColor(fillColor);
        terminal.Write(new string('█', filled));
        terminal.SetColor(emptyColor);
        terminal.Write(new string('░', width - filled));
        terminal.SetColor("white");
        terminal.Write("]");
    }

    private string GetDirectionKey(Direction dir)
    {
        return dir switch
        {
            Direction.North => "N",
            Direction.South => "S",
            Direction.East => "E",
            Direction.West => "W",
            _ => "?"
        };
    }

    internal static string GetThemeShortName(DungeonTheme theme)
    {
        string? key = ThemeShortKey(theme);
        return key == null ? theme.ToString() : Loc.Get(key);
    }

    /// <summary>1.2.4: the theme's short name in `lang`, for a follower's room view and broadcasts.</summary>
    internal static string GetThemeShortNameIn(DungeonTheme theme, string lang)
    {
        string? key = ThemeShortKey(theme);
        return key == null ? theme.ToString() : Loc.GetIn(lang, key);
    }

    private static string? ThemeShortKey(DungeonTheme theme)
    {
        return theme switch
        {
            DungeonTheme.Catacombs => "dungeon.theme_short.catacombs",
            DungeonTheme.Sewers => "dungeon.theme_short.sewers",
            DungeonTheme.Caverns => "dungeon.theme_short.caverns",
            DungeonTheme.AncientRuins => "dungeon.theme_short.ancient_ruins",
            DungeonTheme.DemonLair => "dungeon.theme_short.demon_lair",
            DungeonTheme.FrozenDepths => "dungeon.theme_short.frozen_depths",
            DungeonTheme.VolcanicPit => "dungeon.theme_short.volcanic_pit",
            DungeonTheme.AbyssalVoid => "dungeon.theme_short.abyssal_void",
            _ => null
        };
    }

    private string GetThemeDescription(DungeonTheme theme)
    {
        return theme switch
        {
            DungeonTheme.Catacombs => Loc.Get("dungeon.theme_catacombs"),
            DungeonTheme.Sewers => Loc.Get("dungeon.theme_sewers"),
            DungeonTheme.Caverns => Loc.Get("dungeon.theme_caverns"),
            DungeonTheme.AncientRuins => Loc.Get("dungeon.theme_ruins"),
            DungeonTheme.DemonLair => Loc.Get("dungeon.theme_demon"),
            DungeonTheme.FrozenDepths => Loc.Get("dungeon.theme_frozen"),
            DungeonTheme.VolcanicPit => Loc.Get("dungeon.theme_volcanic"),
            DungeonTheme.AbyssalVoid => Loc.Get("dungeon.theme_abyssal"),
            _ => Loc.Get("dungeon.theme_unknown")
        };
    }

    private string GetThemeColor(DungeonTheme theme)
    {
        return theme switch
        {
            DungeonTheme.Catacombs => "gray",
            DungeonTheme.Sewers => "green",
            DungeonTheme.Caverns => "cyan",
            DungeonTheme.AncientRuins => "yellow",
            DungeonTheme.DemonLair => "red",
            DungeonTheme.FrozenDepths => "bright_cyan",
            DungeonTheme.VolcanicPit => "bright_red",
            DungeonTheme.AbyssalVoid => "magenta",
            _ => "white"
        };
    }

    private static string GetAnsiThemeColor(DungeonTheme theme) => theme switch
    {
        DungeonTheme.Catacombs => "\u001b[37m",
        DungeonTheme.Sewers => "\u001b[32m",
        DungeonTheme.Caverns => "\u001b[36m",
        DungeonTheme.AncientRuins => "\u001b[33m",
        DungeonTheme.DemonLair => "\u001b[31m",
        DungeonTheme.FrozenDepths => "\u001b[96m",
        DungeonTheme.VolcanicPit => "\u001b[91m",
        DungeonTheme.AbyssalVoid => "\u001b[35m",
        _ => "\u001b[37m"
    };

    /// <summary>
    /// Display floor overview before entering
    /// </summary>
    private void DisplayFloorOverview()
    {
        if (IsBBSSession) { DisplayFloorOverviewBBS(); return; }

        if (IsScreenReader) { DisplayFloorOverviewSR(); return; }

        ShowBreadcrumb();

        // Header - standardized format
        WriteBoxHeader($"{Loc.Get("dungeon.dungeon_level", currentDungeonLevel)}", "bright_cyan", 77);
        terminal.WriteLine("");
        terminal.SetColor(GetThemeColor(currentFloor.Theme));
        terminal.WriteLine($"{Loc.Get("dungeon.theme")}: {GetThemeShortName(currentFloor.Theme)}");
        terminal.WriteLine("");

        // Floor stats
        terminal.SetColor("white");
        terminal.WriteLine($"{Loc.Get("dungeon.rooms")}: {currentFloor.Rooms.Count}");
        terminal.WriteLine($"{Loc.Get("dungeon.danger_level")}: {currentFloor.DangerLevel}/10");

        int explored = currentFloor.Rooms.Count(r => r.IsExplored);
        int cleared = currentFloor.Rooms.Count(r => r.IsCleared);
        terminal.WriteLine($"{Loc.Get("dungeon.explored_count")}: {explored}/{currentFloor.Rooms.Count}");
        terminal.WriteLine($"{Loc.Get("dungeon.cleared_count")}: {cleared}/{currentFloor.Rooms.Count}");
        terminal.WriteLine("");

        // Floor flavor
        terminal.SetColor("gray");
        terminal.WriteLine(GetFloorFlavorText(currentFloor.Theme));
        terminal.WriteLine("");

        // Team info
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.your_party", 1 + teammates.Count));
        terminal.WriteLine("");

        // Show seal hint if this floor has an uncollected seal
        if (currentFloor.HasUncollectedSeal && !currentFloor.SealCollected)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("dungeon.seal_hint"));
            terminal.WriteLine("");
        }

        // Show level eligibility notification
        ShowLevelEligibilityMessage();

        // Show floor-specific guidance
        ShowFloorGuidance(currentDungeonLevel);

        // Options - standardized format
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.actions"));
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("E");
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("dungeon.enter_dungeon_label"));

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("J");
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.journal_label"));

        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("T");
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("dungeon.party_mgmt_label"));

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("S");
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.status_label"));

        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("L");
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("dungeon.level_change_label"));

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("R");
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.return_town_label"));
        terminal.WriteLine("");
    }

    /// <summary>
    /// Screen reader friendly floor overview
    /// </summary>
    private void DisplayFloorOverviewSR()
    {
        terminal.WriteLine(Loc.Get("dungeon.dungeon_level", currentDungeonLevel), "bright_cyan");
        terminal.WriteLine("");

        terminal.WriteLine($"{Loc.Get("dungeon.theme")}: {currentFloor.Theme}", GetThemeColor(currentFloor.Theme));
        terminal.WriteLine("");

        int explored = currentFloor.Rooms.Count(r => r.IsExplored);
        int cleared = currentFloor.Rooms.Count(r => r.IsCleared);
        terminal.SetColor("white");
        terminal.WriteLine($"{Loc.Get("dungeon.rooms")}: {currentFloor.Rooms.Count}, {Loc.Get("dungeon.explored_count")}: {explored}, {Loc.Get("dungeon.cleared_count")}: {cleared}");
        terminal.WriteLine($"{Loc.Get("dungeon.danger_level")}: {currentFloor.DangerLevel}/10");
        terminal.WriteLine("");

        terminal.WriteLine(GetFloorFlavorText(currentFloor.Theme), "gray");
        terminal.WriteLine("");

        terminal.WriteLine(Loc.Get("dungeon.your_party", 1 + teammates.Count), "cyan");
        terminal.WriteLine("");

        if (currentFloor.HasUncollectedSeal && !currentFloor.SealCollected)
        {
            terminal.WriteLine(Loc.Get("dungeon.seal_hint"), "bright_yellow");
            terminal.WriteLine("");
        }

        ShowLevelEligibilityMessage();
        ShowFloorGuidance(currentDungeonLevel);

        terminal.WriteLine(Loc.Get("dungeon.actions"), "cyan");
        terminal.WriteLine($"  E. {Loc.Get("dungeon.enter_dungeon")}", "white");
        terminal.WriteLine($"  J. {Loc.Get("dungeon.journal")}", "white");
        terminal.WriteLine($"  T. {Loc.Get("dungeon.party_mgmt")}", "white");
        terminal.WriteLine($"  S. {Loc.Get("menu.action.status")}", "white");
        terminal.WriteLine($"  L. {Loc.Get("dungeon.level_change")}", "white");
        terminal.WriteLine($"  R. {Loc.Get("dungeon.return_town")}", "white");
        terminal.WriteLine("");
    }

    private string GetFloorFlavorText(DungeonTheme theme)
    {
        return theme switch
        {
            DungeonTheme.Catacombs => Loc.Get("dungeon.flavor_catacombs"),
            DungeonTheme.Sewers => Loc.Get("dungeon.flavor_sewers"),
            DungeonTheme.Caverns => Loc.Get("dungeon.flavor_caverns"),
            DungeonTheme.AncientRuins => Loc.Get("dungeon.flavor_ruins"),
            DungeonTheme.DemonLair => Loc.Get("dungeon.flavor_demon"),
            DungeonTheme.FrozenDepths => Loc.Get("dungeon.flavor_frozen"),
            DungeonTheme.VolcanicPit => Loc.Get("dungeon.flavor_volcanic"),
            DungeonTheme.AbyssalVoid => Loc.Get("dungeon.flavor_abyssal"),
            _ => Loc.Get("dungeon.flavor_default")
        };
    }

    /// <summary>
    /// Show floor-specific guidance to help players understand what's coming
    /// </summary>
    private void ShowFloorGuidance(int floor)
    {
        var story = StoryProgressionSystem.Instance;
        string? hint = null;
        string color = "gray";

        // Special floor hints - Seal floors match SevenSealsSystem.cs
        // Seal 1 (Creation) = Temple (floor 0), Seal 2 (FirstWar) = 15, Seal 3 (Corruption) = 30
        // Seal 4 (Imprisonment) = 45, Seal 5 (Prophecy) = 60, Seal 6 (Regret) = 80, Seal 7 (Truth) = 99
        if (floor == 15 && !story.CollectedSeals.Contains(SealType.FirstWar))
        {
            hint = Loc.Get("dungeon.hint_seal_2");
            color = "bright_cyan";
        }
        else if (floor == 25)
        {
            // Only show paradox hint if it's actually available
            var player = GetCurrentPlayer();
            if (player != null && MoralParadoxSystem.Instance.IsParadoxAvailable("possessed_child", player))
            {
                hint = Loc.Get("dungeon.hint_paradox_child");
                color = "bright_magenta";
            }
            else if (!story.GodHintCleared(OldGodType.Maelketh))
            {
                hint = Loc.Get("dungeon.hint_maelketh");
                color = "bright_red";
            }
        }
        else if (floor == 30 && !story.CollectedSeals.Contains(SealType.Corruption))
        {
            hint = Loc.Get("dungeon.hint_seal_3");
            color = "bright_cyan";
        }
        else if (floor == 40 && !story.GodHintCleared(OldGodType.Veloura))
        {
            hint = Loc.Get("dungeon.hint_veloura");
            color = "bright_magenta";
        }
        else if (floor == 45 && !story.CollectedSeals.Contains(SealType.Imprisonment))
        {
            hint = Loc.Get("dungeon.hint_seal_4");
            color = "bright_cyan";
        }
        else if (floor == 55 && !story.GodHintCleared(OldGodType.Thorgrim))
        {
            hint = Loc.Get("dungeon.hint_thorgrim");
            color = "bright_cyan";
        }
        else if (floor == 60)
        {
            if (!story.CollectedSeals.Contains(SealType.Prophecy))
            {
                hint = Loc.Get("dungeon.hint_seal_5");
                color = "bright_cyan";
            }
        }
        else if (floor == 65)
        {
            var player65 = GetCurrentPlayer();
            if (player65 != null && MoralParadoxSystem.Instance.IsParadoxAvailable("velouras_cure", player65))
            {
                hint = Loc.Get("dungeon.hint_soulweaver_price");
                color = "bright_magenta";
            }
        }
        else if (floor == 70 && !story.GodHintCleared(OldGodType.Noctura))
        {
            hint = Loc.Get("dungeon.hint_noctura");
            color = "bright_magenta";
        }
        else if (floor == 75)
        {
            hint = Loc.Get("dungeon.hint_memory");
            color = "bright_blue";
        }
        else if (floor == 80 && !story.CollectedSeals.Contains(SealType.Regret))
        {
            hint = Loc.Get("dungeon.hint_seal_6");
            color = "bright_cyan";
        }
        else if (floor == 85 && !story.GodHintCleared(OldGodType.Aurelion))
        {
            hint = Loc.Get("dungeon.hint_aurelion");
            color = "bright_yellow";
        }
        else if (floor == 90)
        {
            var player90 = GetCurrentPlayer();
            if (player90 != null &&
                StoryProgressionSystem.Instance.HasStoryFlag("aurelion_save_quest") &&
                !ArtifactSystem.Instance.HasArtifact(ArtifactType.SunforgedBlade))
            {
                hint = Loc.Get("dungeon.hint_sunforged_blade");
                color = "bright_yellow";
            }
        }
        else if (floor == 95)
        {
            var player95 = GetCurrentPlayer();
            if (player95 != null && MoralParadoxSystem.Instance.IsParadoxAvailable("destroy_darkness", player95))
            {
                hint = Loc.Get("dungeon.hint_destroy_darkness");
                color = "bright_magenta";
            }
            else if (!story.GodHintCleared(OldGodType.Terravok))
            {
                hint = Loc.Get("dungeon.hint_terravok");
                color = "bright_yellow";
            }
        }
        else if (floor == 99 && !story.CollectedSeals.Contains(SealType.Truth))
        {
            hint = Loc.Get("dungeon.hint_seal_final");
            color = "bright_cyan";
        }
        else if (floor == 100)
        {
            hint = Loc.Get("dungeon.hint_manwe");
            color = "bright_white";
        }
        else if (floor >= 50 && floor < 60)
        {
            hint = Loc.Get("dungeon.hint_something_stirs");
            color = "yellow";
        }
        else if (floor >= 70 && floor < 80)
        {
            hint = Loc.Get("dungeon.hint_ancient_power");
            color = "yellow";
        }

        if (hint != null)
        {
            terminal.SetColor(color);
            terminal.WriteLine(hint);
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Shows a message if the player is eligible for a level raise
    /// </summary>
    private void ShowLevelEligibilityMessage()
    {
        if (currentPlayer == null || currentPlayer.Level >= GameConfig.MaxLevel)
            return;

        long experienceNeeded = GameConfig.GetExperienceForLevel(currentPlayer.Level + 1);

        if (currentPlayer.Experience >= experienceNeeded)
        {
            terminal.WriteLine("");
            WriteBoxHeader(Loc.Get("dungeon.level_raise"), "bright_yellow");
            terminal.WriteLine("");
        }
    }

    protected override string GetBreadcrumbPath()
    {
        var room = currentFloor?.GetCurrentRoom();
        if (room != null && inRoomMode)
        {
            return Loc.Get("dungeon.breadcrumb_room", currentDungeonLevel, room.Name);
        }
        return Loc.Get("dungeon.breadcrumb_floor", currentDungeonLevel);
    }

    /// <summary>
    /// Override to save floor state before leaving dungeon
    /// </summary>
    protected override async Task NavigateToLocation(GameLocation destination)
    {
        // Save current floor state before leaving
        var player = GetCurrentPlayer();
        if (player != null)
        {
            SaveFloorState(player);
        }
        floorActiveForSave = false; // 1.2.8: left the floor; the cache is no longer live

        await base.NavigateToLocation(destination);
    }

    protected override async Task<bool> ProcessChoice(string choice)
    {
        // Handle global quick commands first
        var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
        if (handled) return shouldExit;

        if (string.IsNullOrWhiteSpace(choice))
            return false;

        var upperChoice = choice.ToUpper().Trim();

        // Different handling based on whether we're in room mode or floor overview
        if (inRoomMode)
        {
            return await ProcessRoomChoice(upperChoice);
        }
        else
        {
            return await ProcessOverviewChoice(upperChoice);
        }
    }

    /// <summary>
    /// Process input when viewing floor overview
    /// </summary>
    private async Task<bool> ProcessOverviewChoice(string choice)
    {
        switch (choice)
        {
            case "E":
                // Enter the dungeon - go to first room
                inRoomMode = true;
                currentFloor.CurrentRoomId = currentFloor.EntranceRoomId;
                _cameFrom = null;
                RejoinWaitersIn(currentFloor.CurrentRoomId);   // 1.3.8 H
                var entranceRoom = currentFloor.GetCurrentRoom();
                if (entranceRoom != null)
                {
                    entranceRoom.IsExplored = true;
                    roomsExploredThisFloor++;
                    // Auto-clear rooms without monsters
                    if (!entranceRoom.HasMonsters)
                    {
                        entranceRoom.IsCleared = true;
                    }
                    // v0.61.0 Beast Taming: Forest Hawk active pet reveals ~5% of the
                    // floor's rooms at entry (scouted from above). Doesn't clear them,
                    // just marks them visible on the map.
                    var hawkOwner = GetCurrentPlayer();
                    if (hawkOwner != null && hawkOwner.HasActivePet("forest_hawk") && currentFloor.Rooms != null)
                    {
                        var allRooms = currentFloor.Rooms.ToList();
                        int revealCount = Math.Max(1, allRooms.Count / 20); // 5%
                        var rng = new Random();
                        for (int i = 0; i < revealCount && allRooms.Count > 0; i++)
                        {
                            var idx = rng.Next(allRooms.Count);
                            allRooms[idx].IsExplored = true;
                            allRooms.RemoveAt(idx);
                        }
                        terminal.SetColor("dark_yellow");
                        terminal.WriteLine(Loc.Get("dungeon.hawk_scout", revealCount));
                    }
                    // v0.61.1 Beast Taming: Marsh Toad active pet hands the player one
                    // free antidote per day. Fires on first dungeon entry of the day.
                    if (hawkOwner != null && hawkOwner.HasActivePet("marsh_toad") && !hawkOwner.MarshToadAntidoteClaimedToday)
                    {
                        hawkOwner.Antidotes++;
                        hawkOwner.MarshToadAntidoteClaimedToday = true;
                        terminal.SetColor("bright_green");
                        terminal.WriteLine(Loc.Get("dungeon.toad_antidote_gift"));
                    }
                }
                terminal.WriteLine(Loc.Get("dungeon.entering_dungeon"), "gray");
                await Pacing.Wait(1500);

                // Rare encounter check on dungeon entry
                var player = GetCurrentPlayer();
                if (player != null)
                {
                    await RareEncounters.TryRareEncounter(
                        terminal,
                        player,
                        currentFloor.Theme,
                        currentDungeonLevel
                    );
                }
                RequestRedisplay();
                return false;

            case "J":
                await ShowStoryJournal();
                return false;

            case "T":
                await ManageTeam();
                return false;

            case "S":
            case "=":
                await ShowStatus();
                return false;

            case "L":
                await ChangeDungeonLevel();
                return false;

            case "R":
            case "Q":
                // Players can always leave to town - they may need to gear up, get companions, etc.
                // Floor locking only prevents ascending to PREVIOUS floors within the dungeon
                // Confirm exit to prevent accidental dungeon departure (e.g. pressing Q through submenus)
                terminal.SetColor("yellow");
                terminal.Write(Loc.Get("dungeon.confirm_leave"));
                terminal.SetColor("white");
                // v1.1.15: yesno-convert-a, strict (Y/N)
                if (await terminal.AskYesNoAsync(""))
                {
                    await NavigateToLocation(GameLocation.MainStreet);
                    return true;
                }
                return false;

            default:
                terminal.WriteLine(Loc.Get("dungeon.invalid_choice"), "red");
                await Pacing.Wait(1000);
                return false;
        }
    }

    /// <summary>
    /// Show the Story Journal - helps players understand their current objectives
    /// </summary>
    private async Task ShowStoryJournal()
    {
        var player = GetCurrentPlayer();
        var story = StoryProgressionSystem.Instance;
        var seals = SevenSealsSystem.Instance;

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("dungeon.story_journal"), "bright_cyan", 60);
        terminal.WriteLine("");

        // Current chapter
        terminal.SetColor("white");
        terminal.Write(Loc.Get("dungeon.current_chapter"));
        terminal.SetColor("yellow");
        terminal.WriteLine(GetChapterName(JournalChapter(story)));
        terminal.WriteLine("");

        // The main objective
        WriteSectionHeader(Loc.Get("dungeon.section_quest"), "bright_white");
        terminal.SetColor("white");
        terminal.WriteLine(GetCurrentObjective(story, player!));
        terminal.WriteLine("");

        // Seals progress
        WriteSectionHeader(Loc.Get("dungeon.seals_header", story.CollectedSeals.Count), "bright_yellow");
        terminal.SetColor("gray");

        foreach (var seal in seals.GetAllSeals())
        {
            if (story.CollectedSeals.Contains(seal.Type))
            {
                terminal.SetColor("green");
                if (IsScreenReader)
                    terminal.WriteLine(Loc.Get("dungeon.seal_collected_sr", seal.Name, seal.Title));
                else
                    terminal.WriteLine($"  [X] {seal.Name} - {seal.Title}");
            }
            else
            {
                terminal.SetColor("gray");
                string locationText = seal.DungeonFloor == 0 ? Loc.Get("dungeon.seal_hidden_town") : Loc.Get("dungeon.seal_hidden_dungeon");
                if (IsScreenReader)
                    terminal.WriteLine(Loc.Get("dungeon.seal_not_collected_sr", seal.Name, locationText));
                else
                    terminal.WriteLine($"  [ ] {seal.Name} - {locationText}");
                terminal.SetColor("dark_cyan");
                terminal.WriteLine($"      {seal.LocationHint}");
            }
        }
        terminal.WriteLine("");

        // Active quests from Quest Hall
        {
            var questPlayerName = player?.Name2 ?? player?.DisplayName ?? "";
            var activeQuests = QuestSystem.GetActiveQuestsForPlayer(questPlayerName);
            if (activeQuests != null && activeQuests.Count > 0)
            {
                WriteSectionHeader(Loc.Get("quest_hall.active"), "bright_cyan");
                foreach (var quest in activeQuests.Take(5))
                {
                    terminal.SetColor("bright_yellow");
                    terminal.Write($"  • {quest.GetDisplayTitle()}");

                    // Show objective summary inline
                    if (quest.Objectives != null && quest.Objectives.Count > 0)
                    {
                        int done = quest.Objectives.Count(o => o.IsComplete);
                        int total = quest.Objectives.Count;
                        terminal.SetColor(done == total ? "green" : "white");
                        terminal.WriteLine($"  {Loc.Get("dungeon.quest_objectives_count", done, total)}");
                        foreach (var obj in quest.Objectives)
                        {
                            string check = obj.IsComplete ? "X" : " ";
                            string progress = obj.RequiredProgress > 1
                                ? $" ({obj.CurrentProgress}/{obj.RequiredProgress})"
                                : "";
                            terminal.SetColor(obj.IsComplete ? "green" : "gray");
                            terminal.WriteLine($"    [{check}] {obj.GetDisplayDescription()}{progress}");
                        }
                    }
                    else
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine($"  - {quest.GetTargetDescription()}");
                    }
                }
                terminal.WriteLine("");
            }
        }

        // 1.3.10: the artifact floors, once a past cycle revealed them (the NG+ flag or the Artifact Memory unlock)
        var artifactRows = ArtifactLocationRows(story);
        if (artifactRows.Count > 0)
        {
            WriteSectionHeader(Loc.Get("dungeon.section_artifact_locations"), "bright_magenta");
            terminal.SetColor("white");
            foreach (var row in artifactRows) terminal.WriteLine(row);
            terminal.WriteLine("");
        }

        // What you know so far
        WriteSectionHeader(Loc.Get("dungeon.section_learned"), "bright_magenta");
        terminal.SetColor("white");
        ShowKnownLore(story);
        terminal.WriteLine("");

        // Ocean Philosophy / Awakening progress
        ShowOceanProgress();
        terminal.WriteLine("");

        // Old God status
        ShowOldGodStatus(story);
        terminal.WriteLine("");

        // Town NPC stories progress
        ShowTownStoriesProgress();
        terminal.WriteLine("");

        // Companion status
        ShowCompanionStatus();
        terminal.WriteLine("");

        // Next steps
        WriteSectionHeader(Loc.Get("dungeon.section_next_steps"), "bright_green");
        terminal.SetColor("white");
        ShowSuggestedSteps(story, player, seals);
        terminal.WriteLine("");

        terminal.SetColor("gray");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// The journal lists each artifact not yet held with the site of the Old God
    /// who gives it (as the wiki lists it), and the Void Key, which comes once the other six are held. Empty
    /// unless the NG+ cycle bonus set knows_artifact_locations or the Artifact Memory unlock is held.
    /// </summary>
    internal static List<string> ArtifactLocationRows(StoryProgressionSystem story)
    {
        var rows = new List<string>();
        if (!story.HasStoryFlag("knows_artifact_locations") && !MetaProgressionSystem.Instance.ShouldRevealArtifactLocations())
            return rows;
        var gods = UsurperRemake.Data.OldGodsData.GetAllOldGods();
        foreach (var artifact in ArtifactSystem.Instance.GetAllArtifacts().OrderBy(a => a.Type))
        {
            if (story.CollectedArtifacts.Contains(artifact.Type)) continue;
            if (artifact.Type == ArtifactType.VoidKey)
            {
                rows.Add(Loc.Get("dungeon.artifact_location_void_key", artifact.LocName()));
                continue;
            }
            var god = gods.Where(g => g.Type != OldGodType.Manwe && g.ArtifactDropped == artifact.Type)
                .OrderBy(g => g.DungeonFloor).FirstOrDefault();
            if (god != null) rows.Add(Loc.Get("dungeon.artifact_location_row", artifact.LocName(), GodSite(god.Type, god.DungeonFloor)));
        }
        return rows;
    }

    private static string GodSite(OldGodType god, int floor) =>
        god == OldGodType.Aurelion ? Loc.Get("temple.room.deep") : Loc.Get("dungeon.floor", floor);

    /// <summary>
    /// 1.3.24: the chapter the journal names. The First Seal is over once a second seal is held; the two chapters after it
    /// (the choice of a faction, then building strength) are never entered by the story itself. Only the name shown:
    /// the stored chapter also decides betrayals and is left alone.
    /// </summary>
    internal static StoryChapter JournalChapter(StoryProgressionSystem story)
    {
        if (story.CurrentChapter != StoryChapter.TheFirstSeal || story.CollectedSeals.Count < 2) return story.CurrentChapter;
        return FactionSystem.Instance.PlayerFaction == null ? StoryChapter.FactionChoice : StoryChapter.RisingPower;
    }

    private string GetChapterName(StoryChapter chapter)
    {
        return chapter switch
        {
            StoryChapter.Awakening => Loc.Get("dungeon.chapter_awakening"),
            StoryChapter.FirstBlood => Loc.Get("dungeon.chapter_first_blood"),
            StoryChapter.TheStranger => Loc.Get("dungeon.chapter_stranger"),
            StoryChapter.TheFirstSeal => Loc.Get("dungeon.chapter_first_seal"),
            StoryChapter.FactionChoice => Loc.Get("dungeon.chapter_faction"),
            StoryChapter.RisingPower => Loc.Get("dungeon.chapter_rising"),
            StoryChapter.TheWhispers => Loc.Get("dungeon.chapter_whispers"),
            StoryChapter.FirstGod => Loc.Get("dungeon.chapter_first_god"),
            StoryChapter.GodWar => Loc.Get("dungeon.chapter_god_war"),
            StoryChapter.TheChoice => Loc.Get("dungeon.chapter_choice"),
            StoryChapter.Ascension => Loc.Get("dungeon.chapter_ascension"),
            StoryChapter.TheFinalConfrontation or StoryChapter.FinalConfrontation => Loc.Get("dungeon.chapter_final"),
            StoryChapter.Epilogue => Loc.Get("dungeon.chapter_epilogue"),
            _ => Loc.Get("dungeon.chapter_unknown")
        };
    }

    private string GetCurrentObjective(StoryProgressionSystem story, Character player)
    {
        var level = player?.Level ?? 1;

        if (level < 10)
            return Loc.Get("dungeon.objective_explore");
        if (story.CollectedSeals.Count == 0)
            return Loc.Get("dungeon.objective_find_seals");
        if (story.CollectedSeals.Count < 4)
            return Loc.Get("dungeon.objective_more_seals");
        if (story.CollectedSeals.Count < 7)
            return Loc.Get("dungeon.objective_deeper");
        if (!story.HasStoryFlag("manwe_destroyed") && !story.HasStoryFlag("manwe_saved"))
            return Loc.Get("dungeon.objective_face_manwe");
        return Loc.Get("dungeon.objective_ending");
    }

    private void ShowKnownLore(StoryProgressionSystem story)
    {
        var lorePoints = new List<string>();

        if (story.HasStoryFlag("knows_about_seals"))
            lorePoints.Add(Loc.Get("dungeon.lore_seals"));
        if (story.HasStoryFlag("heard_whispers"))
            lorePoints.Add(Loc.Get("dungeon.lore_wave"));
        if (story.HasStoryFlag("knows_prophecy"))
            lorePoints.Add(Loc.Get("dungeon.lore_prophecy"));
        if (story.CollectedSeals.Count >= 3)
            lorePoints.Add(Loc.Get("dungeon.lore_corruption"));
        if (story.CollectedSeals.Count >= 5)
            lorePoints.Add(Loc.Get("dungeon.lore_imprisonment"));
        if (story.CollectedSeals.Count >= 7)
            lorePoints.Add(Loc.Get("dungeon.lore_ocean"));
        if (story.HasStoryFlag("all_seals_collected"))
            lorePoints.Add(Loc.Get("dungeon.lore_all_seals"));

        if (lorePoints.Count == 0)
        {
            terminal.WriteLine(Loc.Get("dungeon.lore_none_1"));
            terminal.WriteLine(Loc.Get("dungeon.lore_none_2"));
        }
        else
        {
            foreach (var point in lorePoints)
            {
                terminal.WriteLine($"  {point}");
            }
        }
    }

    private void ShowSuggestedSteps(StoryProgressionSystem story, Character player, SevenSealsSystem seals)
    {
        var level = player?.Level ?? 1;
        var steps = new List<string>();

        // Suggest next seal to find
        var nextSeal = seals.GetAllSeals()
            .Where(s => !story.CollectedSeals.Contains(s.Type))
            .OrderBy(s => s.DungeonFloor)
            .FirstOrDefault();

        if (nextSeal != null)
        {
            if (nextSeal.DungeonFloor == 0)
            {
                steps.Add(Loc.Get("dungeon.step_seal_town", nextSeal.Name));
            }
            else
            {
                steps.Add(Loc.Get("dungeon.step_seal_dungeon", nextSeal.Name));
            }
        }

        // Level suggestions
        if (level < 15)
            steps.Add(Loc.Get("dungeon.step_grow"));
        else if (level < 50)
            steps.Add(Loc.Get("dungeon.step_level"));
        else if (level < 100)
            steps.Add(Loc.Get("dungeon.step_descend"));

        // Story suggestions
        if (!story.HasStoryFlag(OpeningSequenceSystem.MetFlag))   // 1.3.10: the flag the Stranger scene writes
            steps.Add(Loc.Get("dungeon.step_stranger"));
        if (story.CollectedSeals.Count < 7 && level >= 50)
            steps.Add(Loc.Get("dungeon.step_all_seals"));

        if (steps.Count == 0)
        {
            steps.Add(Loc.Get("dungeon.step_ready"));
        }

        foreach (var step in steps.Take(4))
        {
            terminal.WriteLine($"  {step}");
        }
    }

    private void ShowOceanProgress()
    {
        var ocean = OceanPhilosophySystem.Instance;

        WriteSectionHeader(Loc.Get("dungeon.ocean_header", ocean.AwakeningLevel), "bright_blue");

        // Show awakening level description
        terminal.SetColor("cyan");
        string awakeningDesc = ocean.AwakeningLevel switch
        {
            0 => Loc.Get("dungeon.awakening_0"),
            1 => Loc.Get("dungeon.awakening_1"),
            2 => Loc.Get("dungeon.awakening_2"),
            3 => Loc.Get("dungeon.awakening_3"),
            4 => Loc.Get("dungeon.awakening_4"),
            5 => Loc.Get("dungeon.awakening_5"),
            6 => Loc.Get("dungeon.awakening_6"),
            7 => Loc.Get("dungeon.awakening_7"),
            _ => Loc.Get("dungeon.awakening_unknown")
        };
        terminal.WriteLine($"  {awakeningDesc}");

        // Show wave fragments collected
        int fragmentCount = ocean.CollectedFragments.Count;
        int totalFragments = 10; // Total Wave Fragments
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.wave_fragments", fragmentCount, totalFragments));

        if (fragmentCount > 0)
        {
            terminal.SetColor("dark_cyan");
            foreach (var fragment in ocean.CollectedFragments.OrderBy(f => (int)f))
            {
                if (OceanPhilosophySystem.FragmentData.TryGetValue(fragment, out var data))
                {
                    terminal.WriteLine($"    - {data.Title}");
                }
            }
        }
    }

    private void ShowOldGodStatus(StoryProgressionSystem story)
    {
        WriteSectionHeader(Loc.Get("dungeon.section_old_gods"), "bright_red");

        // Define Old Gods and their floors
        var gods = new (OldGodType type, string name, int floor)[]
        {
            (OldGodType.Maelketh, Loc.Get("dungeon.god_name_maelketh"), 25),
            (OldGodType.Veloura, Loc.Get("dungeon.god_name_veloura"), 40),
            (OldGodType.Thorgrim, Loc.Get("dungeon.god_name_thorgrim"), 55),
            (OldGodType.Noctura, Loc.Get("dungeon.god_name_noctura"), 70),
            (OldGodType.Aurelion, Loc.Get("dungeon.god_name_aurelion"), 85),
            (OldGodType.Terravok, Loc.Get("dungeon.god_name_terravok"), 95),
            (OldGodType.Manwe, Loc.Get("dungeon.god_name_manwe"), 100)
        };

        foreach (var (godType, godName, floor) in gods)
        {
            if (story.OldGodStates.TryGetValue(godType, out var state) &&
                state.Status != GodStatus.Unknown)
            {
                string statusText = state.Status switch
                {
                    GodStatus.Imprisoned => Loc.Get("dungeon.god_status_imprisoned"),
                    GodStatus.Dormant => Loc.Get("dungeon.god_status_dormant"),
                    GodStatus.Dying => Loc.Get("dungeon.god_status_dying"),
                    GodStatus.Corrupted => Loc.Get("dungeon.god_status_corrupted"),
                    GodStatus.Neutral => Loc.Get("dungeon.god_status_neutral"),
                    GodStatus.Awakened => Loc.Get("dungeon.god_status_awakened"),
                    GodStatus.Hostile => Loc.Get("dungeon.god_status_hostile"),
                    GodStatus.Allied => Loc.Get("dungeon.god_status_allied"),
                    GodStatus.Saved => Loc.Get("dungeon.god_status_saved"),
                    GodStatus.Defeated => Loc.Get("dungeon.god_status_defeated"),
                    GodStatus.Consumed => Loc.Get("dungeon.god_status_consumed"),
                    _ => Loc.Get("dungeon.god_status_unknown")
                };

                string color = state.Status switch
                {
                    GodStatus.Allied or GodStatus.Saved => "green",
                    GodStatus.Defeated or GodStatus.Consumed => "red",
                    _ => "yellow"
                };

                terminal.SetColor(color);
                terminal.WriteLine(Loc.Get("dungeon.god_floor_status", GodSite(godType, floor), godName, statusText));
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("dungeon.god_unknown_stirs"));
            }
        }
    }

    private void ShowTownStoriesProgress()
    {
        var storySystem = TownNPCStorySystem.Instance;

        WriteSectionHeader(Loc.Get("dungeon.section_stories"), "bright_yellow");

        bool anyProgress = false;
        foreach (var (id, npc) in TownNPCStorySystem.MemorableNPCs)
        {
            if (!storySystem.NPCStates.TryGetValue(id, out var state)) continue;

            // Negative stages are alternate endings. Completing stage -1 sets
            // CurrentStage back to zero, so read the recorded stages themselves.
            bool failed = state.CompletedStages.Any(stage => stage < 0);
            int total = npc.StoryStages.Count(stage => stage.StageId >= 0);
            int completed = npc.StoryStages.Count(stage => stage.StageId >= 0 && state.CompletedStages.Contains(stage.StageId));
            if (completed == 0 && !failed && !state.IsCompleted) continue;

            anyProgress = true;
            string name = TownNPCStorySystem.GetLocalizedName(id, npc);
            if (failed)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get(IsScreenReader ? "dungeon.story_failed_sr" : "dungeon.story_failed", name));
            }
            else if (state.IsCompleted || completed == total)
            {
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get(IsScreenReader ? "dungeon.story_complete_sr" : "dungeon.story_complete", name));
            }
            else
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get(IsScreenReader ? "dungeon.story_in_progress_sr" : "dungeon.story_in_progress", name, completed, total));
            }
        }

        if (!anyProgress)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.no_story_progress"));
            terminal.WriteLine(Loc.Get("dungeon.explore_town_hint"));
        }
    }

    private void ShowCompanionStatus()
    {
        var companions = CompanionSystem.Instance;

        WriteSectionHeader(Loc.Get("dungeon.section_companions_journal"), "bright_white");

        var recruited = companions.GetRecruitedCompanions().ToList();
        var active = companions.GetActiveCompanions().ToList();
        var fallen = companions.GetFallenCompanions().ToList();

        if (recruited.Count == 0 && fallen.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.no_companions"));
            terminal.WriteLine(Loc.Get("dungeon.visit_inn_hint"));
            return;
        }

        // Show active companions
        if (active.Count > 0)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("dungeon.active_party"));
            foreach (var companion in active)
            {
                int hp = companions.GetCompanionHP(companion.Id);
                int maxHP = companions.GetCompanionMaxHP(companion);
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.companion_hp", companion.Name, hp, maxHP));
            }
        }

        // Show inactive recruited companions
        var inactive = companions.GetInactiveCompanions().ToList();
        if (inactive.Count > 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.at_the_inn"));
            foreach (var companion in inactive)
            {
                terminal.WriteLine($"    {companion.Name}");
            }
        }

        // Show fallen companions
        if (fallen.Count > 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.fallen_companions"));
            foreach (var (companion, death) in fallen)
            {
                // v1.2.5: the stored English circumstance in the player's language, rows under the text at 79 columns
                string fallenPrefix = $"    {companion.Name} - ";
                var fallenRows = UsurperRemake.UI.UIHelper.WrapAfterPrefix(fallenPrefix, CompanionSystem.CircumstanceLabel(death.Circumstance));
                for (int r = 0; r < fallenRows.Count; r++)
                    terminal.WriteLine((r == 0 ? fallenPrefix : new string(' ', fallenPrefix.Length)) + fallenRows[r]);
            }
        }
    }

    /// <summary>
    /// Process input when exploring a room
    /// </summary>
    private async Task<bool> ProcessRoomChoice(string choice)
    {
        var room = currentFloor.GetCurrentRoom();
        if (room == null) return false;

        // Check for directional movement
        var direction = choice switch
        {
            "N" => Direction.North,
            "S" => Direction.South,
            "E" => Direction.East,
            "W" => Direction.West,
            _ => (Direction?)null
        };

        if (direction.HasValue && room.Exits.ContainsKey(direction.Value))
        {
            if (!IsExitOpen(room, direction.Value))
            {
                ShowGuardedLine(room);
                await Pacing.Wait(800);
                return false;
            }
            await MoveToRoom(room.Exits[direction.Value].TargetRoomId);
            // Poison ticks on room movement (base loop poison is suppressed for dungeon)
            if (currentPlayer?.Poison > 0)
                await ApplyPoisonDamage();
            return false;
        }

        // 2.0: the room's actions are RoomActions, the list the room menus draw; a key that is not one is not a room key
        var act = RoomActions(room).FirstOrDefault(a => a.Key == choice);
        if (act == null)
        {
            terminal.WriteLine(Loc.Get("dungeon.invalid_choice"), "red");
            await Pacing.Wait(1000);
            return false;
        }

        if (act.Guarded)
        {
            ShowGuardedLine(room);
            await Pacing.Wait(800);
            return false;
        }

        // Action-based commands
        switch (choice)
        {
            // v1.1.13: an action that cannot be done here says why, instead of doing nothing
            case "F":
                if (act.Enabled)
                {
                    await FightRoomMonsters(room);
                }
                else await ExplainNoAction("dungeon.no_action_fight");
                return false;

            case "T":
                if (act.Enabled)
                {
                    await CollectTreasure(room);
                }
                else await ExplainNoAction(room.HasTreasure && !room.TreasureLooted ? "dungeon.no_action_guarded" : "dungeon.no_action_treasure");
                return false;

            case "V":
                if (act.Enabled)
                {
                    await HandleRoomEvent(room);
                    RequestRedisplay();
                }
                else await ExplainNoAction("dungeon.no_action_event");
                return false;

            case "X":
                if (act.Enabled)
                {
                    await ExamineFeatures(room);
                    RequestRedisplay();
                }
                else await ExplainNoAction("dungeon.no_action_examine");
                return false;

            case "D":
                if (act.Enabled)
                {
                    await DescendStairs();
                }
                else await ExplainNoAction(room.HasStairsDown ? "dungeon.no_action_guarded" : "dungeon.no_action_stairs");
                return false;

            case "R":
                if (act.Enabled)
                {
                    await RestInRoom();
                    RequestRedisplay();
                }
                else await ExplainNoAction(hasCampedThisFloor ? "dungeon.rest_once_per_floor" : "dungeon.no_action_rest");
                return false;

            case "M":
                await ShowDungeonMap();
                return false;

            case "G":
                await ShowDungeonNavigator();
                return false;

            case "I":
                await ShowInventory();
                return false;

            case "P":
                await UsePotions();
                RequestRedisplay();
                return false;

            case "J":
                await HomeLocation.UseHerbMenu(currentPlayer, terminal);
                RequestRedisplay();
                return false;

            case "U":
                await DrinkWillowDraught();
                RequestRedisplay();
                return false;

            case "Y":
                if (act.Enabled)
                {
                    await ManagePartyInDungeon();
                    RequestRedisplay();
                }
                return false;

            case "=":
                await ShowStatus();
                return false;

            case "Q":
                // Leave dungeon
                inRoomMode = false;
                RequestRedisplay();
                return false;

            default:
                terminal.WriteLine(Loc.Get("dungeon.invalid_choice"), "red");
                await Pacing.Wait(1000);
                return false;
        }
    }

    /// <summary>
    /// v1.1.15: Mental strain for entering a new room, floor x GameConfig.MentalRoomStrainPerFloor per
    /// mille, on the player and on every living grouped human follower (NPC teammates and companions
    /// are skipped by MentalSystem). Living story companions in the party cut the strain. Each player
    /// whose Mental changed gets the band announcement on their own terminal.
    /// </summary>
    internal void ApplyRoomMentalStrain()
    {
        var player = GetCurrentPlayer();
        if (player == null) return;
        int companions = MentalSystem.CountStoryCompanions(PresentTeammates());   // 1.3.8 H: a waiting companion is not here
        int before = player.Mental;
        if (MentalSystem.ApplyRoomStrain(player, currentDungeonLevel, companions) > 0)
            MentalUi.AnnounceMentalChange(terminal, player, before);
        foreach (var mate in teammates.ToList())
        {
            if (mate == null || !mate.IsGroupedPlayer || !mate.IsAlive || mate.IsNPC || ReferenceEquals(mate, player)) continue;
            int mateBefore = mate.Mental;
            if (MentalSystem.ApplyRoomStrain(mate, currentDungeonLevel, companions) > 0 && mate.RemoteTerminal != null)
                MentalUi.AnnounceMentalChange(mate.RemoteTerminal, mate, mateBefore);
        }
    }

    /// <summary>
    /// v1.1.15: the Mental band's room line for a new room (MentalSystem.PickRoomLine): an uneasy
    /// line while Strained, a harmless hallucination while Shaken or worse. Rolled for the player and
    /// for every living grouped human follower from their own Mental, printed as plain text on their
    /// own terminal. Nothing changes; flavour only.
    /// </summary>
    internal void ShowRoomMindLines()
    {
        var player = GetCurrentPlayer();
        if (player == null) return;
        var key = MentalSystem.PickRoomLine(player, dungeonRandom);
        if (key != null)
        {
            terminal.SetColor("magenta");
            terminal.WriteLine(Loc.Get(key));
        }
        foreach (var mate in teammates.ToList())
        {
            if (mate == null || !mate.IsGroupedPlayer || !mate.IsAlive || mate.IsNPC || ReferenceEquals(mate, player) || mate.RemoteTerminal == null) continue;
            var mateKey = MentalSystem.PickRoomLine(mate, dungeonRandom);
            if (mateKey == null) continue;
            mate.RemoteTerminal.SetColor("magenta");
            mate.RemoteTerminal.WriteLine(Loc.Get(mateKey));
        }
    }

    /// <summary>
    /// v1.1.15: the Mental check before going deeper, shared by every path that moves the player to a
    /// deeper floor (the stairs, a jump to a deeper floor, the portal). The Broken affliction refuses
    /// it outright. Breaking asks two yes/no questions (AskYesNoAsync) and either no turns the player
    /// back. portal picks the portal wording. Returns true when the descent may go ahead.
    /// DungeonMentalDescentGate1115Tests fails when a floor change in this file is not preceded by it.
    /// </summary>
    internal async Task<bool> ConfirmMentalDescent(Character? player, bool portal = false)
    {
        if (player == null) return true;
        var rule = MentalSystem.GetDescentRule(player);
        if (rule == MentalDescent.Refused)
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("mental.descend_refused"), "bright_red");
            await Pacing.Wait(1500);
            return false;
        }
        if (rule != MentalDescent.AskTwice) return true;
        terminal.WriteLine("");
        if (await terminal.AskYesNoAsync(Loc.Get(portal ? "mental.portal_confirm_1" : "mental.descend_confirm_1"))
            && await terminal.AskYesNoAsync(Loc.Get("mental.descend_confirm_2")))
            return true;
        terminal.WriteLine(Loc.Get(portal ? "mental.portal_turned_back" : "mental.descend_turned_back"), "gray");
        await Pacing.Wait(1000);
        return false;
    }

    /// <summary>
    /// v1.1.15: Mental recovery for a dungeon rest (camp or Safe Haven), gain Mental up to the cap, on
    /// the player and on every living grouped human follower resting with them (NPC teammates and
    /// companions are skipped by MentalSystem). Rides the one-rest-per-floor limit the callers
    /// already enforce; no daily flag. Each player who gained gets the gain line and the band
    /// announcement on their own terminal.
    /// </summary>
    internal void ApplyRestMentalRecovery(int gain)
    {
        var player = GetCurrentPlayer();
        if (player == null) return;
        int before = player.Mental;
        MentalUi.ReportGain(terminal, player, before, MentalSystem.Change(player, gain));
        foreach (var mate in teammates.ToList())
        {
            if (mate == null || !mate.IsGroupedPlayer || !mate.IsAlive || mate.IsNPC || ReferenceEquals(mate, player)) continue;
            int mateBefore = mate.Mental;
            int applied = MentalSystem.Change(mate, gain);
            if (mate.RemoteTerminal != null)
                MentalUi.ReportGain(mate.RemoteTerminal, mate, mateBefore, applied);
        }
    }

    /// <summary>
    /// Move to another room
    /// </summary>
    private async Task MoveToRoom(string targetRoomId)
    {
        var targetRoom = currentFloor.GetRoom(targetRoomId);
        if (targetRoom == null) return;

        // Moving transition
        // In screen reader mode, skip the ClearScreen here — the transition text flows
        // naturally in the buffer, and DisplayLocation's single ClearScreen (separator)
        // will cleanly introduce the room view. Double separators confuse screen readers.
        if (!GameConfig.ScreenReaderMode)
            terminal.ClearScreen();
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.move_passage"));
        await Pacing.Wait(800);

        // Check for trap on entering unexplored room
        if (!targetRoom.IsExplored && targetRoom.HasTrap && !targetRoom.TrapTriggered)
        {
            await TriggerTrap(targetRoom);
        }

        // Check for backtrack into fully-cleared branch before updating current room
        string? previousRoomId = currentFloor.CurrentRoomId;

        // Update current room
        currentFloor.CurrentRoomId = targetRoomId;
        _cameFrom = string.IsNullOrEmpty(previousRoomId) ? null : (currentDungeonLevel, targetRoomId, previousRoomId);
        // 1.3.8 H: an ally waiting in this room rejoins
        if (RejoinWaitersIn(targetRoomId)) await Pacing.Wait(1000);

        // v0.60.3: GMCP Room.Info push so MUD client mappers (Mudlet etc.) see the
        // new room with its real cardinal exits the moment the player crosses the
        // threshold, not just at top-level location entry.
        EmitRoomInfo(targetRoom);

        // Auto-clear rooms without monsters on entry (even if already explored from
        // knowledge events or floor respawn — IsCleared resets on respawn but IsExplored persists)
        if (!targetRoom.IsCleared && !targetRoom.HasMonsters)
        {
            targetRoom.IsCleared = true;
        }

        // Companion snarky comment when backtracking into a fully-cleared area
        if (!_followingRoute && targetRoom.IsExplored && targetRoom.IsCleared && previousRoomId != null
            && IsDirectionFullyCleared(targetRoomId, previousRoomId))
        {
            await TryCompanionBacktrackComment();
        }

        // Always push room view to followers (they need to see every room the leader enters)
        PushRoomToFollowers(targetRoom);

        // 1.3.17: the seal check below runs only on a room's first entry, so a seal floor whose rooms
        // were all explored (a seal missing from the story while the floor's explored rooms are kept, or a
        // floor left before the seal turned up) could never give its seal. Re-entering an explored room
        // tries again under the same rules (a sure find once 75 percent of the floor is explored).
        if (targetRoom.IsExplored && SealRetryOnExploredRoom(currentFloor))
        {
            var sealPlayer = GetCurrentPlayer();
            if (sealPlayer != null && await TryDiscoverSeal(sealPlayer, targetRoom))
                await Pacing.Wait(500);
        }

        if (!targetRoom.IsExplored)
        {
            targetRoom.IsExplored = true;
            roomsExploredThisFloor++;
            // v0.60.0 alpha audit: track rooms explored. Counter was always 0
            // because nothing ever incremented it.
            currentPlayer?.Statistics?.RecordRoomExplored();
            // v0.62.x Phase 4 (Mercenary board): tick ExploreRooms-objective merc contracts
            // (e.g. crown_guard_relief). Per-new-room counter; doesn't double-count revisits.
            if (currentPlayer != null) QuestSystem.OnRoomExplored(currentPlayer);

            // Advance game time for room exploration (single-player)
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                var timePlayer = GetCurrentPlayer();
                if (timePlayer != null)
                {
                    DailySystemManager.Instance.AdvanceGameTime(timePlayer, GameConfig.MinutesPerDungeonRoom);
                    // Dungeon room fatigue scaled by armor weight
                    float dungeonArmorFatigueMult = timePlayer.GetArmorWeightTier() switch
                    {
                        ArmorWeightClass.Light => GameConfig.LightArmorFatigueMult,
                        ArmorWeightClass.Medium => GameConfig.MediumArmorFatigueMult,
                        _ => GameConfig.HeavyArmorFatigueMult
                    };
                    int dungeonFatigueCost = Math.Max(1, (int)(GameConfig.FatigueCostDungeonRoom * dungeonArmorFatigueMult));
                    // v0.61.1 Beast Taming: Mountain Goat active pet reduces fatigue gain
                    // per room by 1 (floored at 0). The goat carries pack weight cheerfully.
                    if (timePlayer.HasActivePet("mountain_goat"))
                        dungeonFatigueCost = Math.Max(0, dungeonFatigueCost - 1);
                    timePlayer.Fatigue = Math.Min(100, timePlayer.Fatigue + dungeonFatigueCost);
                }
            }

            // Room discovery message
            terminal.SetColor(GetThemeColor(currentFloor.Theme));
            terminal.WriteLine(Loc.Get("dungeon.you_enter_room", targetRoom.Name));
            // v1.1.15: Mental strain for a new room, both modes, leader and grouped followers
            ApplyRoomMentalStrain();
            // v1.1.15: a band's room line (Strained uneasy, Shaken and worse hallucinations), each from their own Mental
            ShowRoomMindLines();
            await Pacing.Wait(500);

            // Check for seal discovery on this floor
            var player = GetCurrentPlayer();
            if (player != null && await TryDiscoverSeal(player, targetRoom))
            {
                // Seal was found - give player time to process
                await Pacing.Wait(500);
            }

            // Auto-trigger riddles and puzzles when entering special rooms for the first time
            if (targetRoom.HasEvent && !targetRoom.EventCompleted)
            {
                // Riddle Gates and Puzzle Rooms require solving to proceed
                if (targetRoom.Type == RoomType.RiddleGate || targetRoom.Type == RoomType.PuzzleRoom)
                {
                    await HandleRoomEvent(targetRoom);
                }
            }

            // Rare encounter check on first visit to a room
            if (player != null)
            {
                bool hadEncounter = await RareEncounters.TryRareEncounter(
                    terminal,
                    player,
                    currentFloor.Theme,
                    currentDungeonLevel
                );

                if (hadEncounter)
                {
                    // Give a brief pause after rare encounter before showing room
                    await Pacing.Wait(500);
                }

                // Check for dungeon visions (narrative environmental beats)
                var vision = DreamSystem.Instance.GetDungeonVision(currentDungeonLevel, player);
                if (vision != null)
                {
                    await DisplayDungeonVision(vision);
                }
            }
            else
            {
                // Already-explored room: still announce the room name so the player
                // knows where they are (especially important for screen reader users)
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("dungeon.you_return_room", targetRoom.Name));
            }

            // v0.57.13 (Lumina report — Lv.100 Magician who recruited Melodia after
            // clearing floors 50-60): companion personal-quest encounters now run on
            // every room entry, not just first visits. Before this change, a player
            // who cleared a quest's floor range before recruiting the companion (or
            // before the companion hit the loyalty threshold to start the quest) was
            // permanently locked out — the 15%/room chance never got a shot. Each
            // quest has its own one-shot story-flag guard (melodia_quest_opus_found,
            // lyris_quest_artifact_found, aldric_quest_demon_confronted,
            // mira_quest_choice_made), so firing on re-entry can't double-trigger.
            // Vex is unaffected (no floor range, can trigger anywhere).
            if (player != null)
            {
                // v0.65.4 companion chains: earlier story beats fire BEFORE the final-quest check so
                // a beat and a final never stack in one room (the beat returns true when it played).
                bool beatPlayed = await CheckCompanionChainBeats(player, Random.Shared);
                if (!beatPlayed)
                    await CheckCompanionQuestEncounters(player, targetRoom);
            }

            if (IdleSpeaker(Random.Shared) is CompanionId speaker &&
                CompanionSystem.GetCompanionIdleComment(speaker, currentDungeonLevel, GetCurrentPlayer(), false) is string comment)
            {
                UIHelper.WriteRow(terminal, "  " + comment, "dark_cyan");
                terminal.SetColor("white");
            }
        }

        // Check for Old God save quest return visit (god is Awakened, player has artifact)
        // This triggers on room entry so the player doesn't need to "fight" a cleared boss room
        if (targetRoom.IsBossRoom)
        {
            var player2 = GetCurrentPlayer();
            if (player2 != null)
            {
                OldGodType? returnGodType = currentDungeonLevel switch
                {
                    25 => OldGodType.Maelketh,
                    40 => OldGodType.Veloura,
                    55 => OldGodType.Thorgrim,
                    70 => OldGodType.Noctura,
                    85 => OldGodType.Aurelion,
                    95 => OldGodType.Terravok,
                    100 => OldGodType.Manwe,
                    _ => null
                };

                if (returnGodType != null)
                {
                    var returnStory = StoryProgressionSystem.Instance;
                    if (returnStory.OldGodStates.TryGetValue(returnGodType.Value, out var returnGodState) &&
                        returnGodState.Status == GodStatus.Awakened &&
                        OldGodBossSystem.Instance.CanEncounterBoss(player2, returnGodType.Value))
                    {
                        var saveResult = await OldGodBossSystem.Instance.CompleteSaveQuest(player2, returnGodType.Value, terminal);
                        await HandleGodEncounterResult(saveResult, player2, terminal);

                        if (saveResult.Outcome == BossOutcome.Saved)
                        {
                            targetRoom.IsCleared = true;
                            currentFloor.BossDefeated = true;
                        }

                        await terminal.PressAnyKey();
                    }
                }
            }
        }

        // 1.3.10: a quest's named target waits in its room on its floor (QuestSystem.PlaceTargets)
        if (await TryFightPlacedTarget(targetRoom))
        {
            RequestRedisplay();
            return;
        }

        // If room has monsters and player enters, auto-engage (ambush chance)
        if (targetRoom.HasMonsters && !targetRoom.IsCleared)
        {
            consecutiveMonsterRooms++;

            if (dungeonRandom.NextDouble() < 0.3 && !targetRoom.IsBossRoom)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.ambush"));
                await Pacing.Wait(1000);
                await FightRoomMonsters(targetRoom, isAmbush: true);
            }
        }
        else
        {
            consecutiveMonsterRooms = 0;
        }

        // MUD streaming mode: entering a new room is a content change — show the room view
        // on the next loop iteration instead of just re-showing the prompt
        RequestRedisplay();
    }

    /// <summary>
    /// Display a dungeon vision (environmental narrative beat)
    /// </summary>
    private async Task DisplayDungeonVision(DungeonVision vision)
    {
        terminal.WriteLine("");
        terminal.SetColor("dark_magenta");
        terminal.WriteLine($"=== {vision.LocDescription()} ===");
        terminal.WriteLine("");

        terminal.SetColor("magenta");
        foreach (var line in vision.LocContentLines())
        {
            terminal.WriteLine($"  {line}");
            await Pacing.Wait(1200);
        }
        terminal.WriteLine("");

        // Apply awakening gain if any
        if (vision.AwakeningGain > 0)
        {
            OceanPhilosophySystem.Instance.GainInsight("vision:" + vision.Id); // v1.1.12: one insight per vision
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("dungeon.vision_memory_stirs"));
        }

        // Grant wave fragment if any
        if (vision.WaveFragment.HasValue)
        {
            OceanPhilosophySystem.Instance.CollectFragment(vision.WaveFragment.Value);
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("dungeon.vision_fragment_settles"));
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Check for crafting material drops after dungeon combat victory.
    /// Materials only drop from monsters within specific floor ranges.
    /// </summary>
    private async Task CheckForMaterialDrop(Character player, bool isBoss, bool isMiniBoss)
    {
        var eligibleMaterials = GameConfig.GetMaterialsForFloor(currentDungeonLevel);
        if (eligibleMaterials.Count == 0) return;

        double dropChance;
        int dropCount = 1;

        if (isBoss)
        {
            dropChance = 1.0;
            dropCount = dungeonRandom.Next(GameConfig.MaterialDropCountBossMin, GameConfig.MaterialDropCountBossMax + 1);
        }
        else if (isMiniBoss)
        {
            dropChance = GameConfig.MaterialDropChanceMiniBoss;
        }
        else
        {
            dropChance = GameConfig.MaterialDropChanceRegular;
        }

        if (dungeonRandom.NextDouble() < dropChance)
        {
            var material = eligibleMaterials[dungeonRandom.Next(eligibleMaterials.Count)];
            player.AddMaterial(material.Id, dropCount);
            await DisplayMaterialDrop(material, dropCount);
        }
    }

    /// <summary>
    /// Display a dramatic material drop notification
    /// </summary>
    private async Task DisplayMaterialDrop(GameConfig.CraftingMaterialDef material, int count)
    {
        terminal.WriteLine("");
        WriteThickDivider(42);
        terminal.SetColor(material.Color);
        terminal.WriteLine(Loc.Get("dungeon.rare_material_found"));
        WriteThickDivider(42);
        terminal.SetColor(material.Color);
        terminal.WriteLine($"    {material.LocName}" + (count > 1 ? $" x{count}" : ""));
        terminal.SetColor("gray");
        foreach (var row in material.QuotedDescriptionRows("    ")) terminal.WriteLine(row);
        WriteThickDivider(42);
        terminal.WriteLine("");
        await Pacing.Wait(1500);
    }

    /// <summary>
    /// Check if player evades a trap based on agility
    /// Returns true if trap is evaded, false if it hits
    /// </summary>
    /// <summary>
    /// v1.1.13: the chance a chest search finds what is wrong with it. The same shape as TryEvadeTrap
    /// (a stat base, harder on deeper floors, the trap classes' bonuses, 5-85%), with a careful eye
    /// (Dexterity and Wisdom) in place of quick feet.
    /// </summary>
    internal static int ChestTrapSearchChance(Character player, int floor)
    {
        int chance = (int)Math.Min(75, (player.Dexterity + player.Wisdom) / 6);
        chance -= floor / 5;
        if (player.Class == CharacterClass.Assassin)
            chance += 15 + (int)(player.Dexterity / 8);
        else if (player.Class == CharacterClass.Ranger)
            chance += 10 + (int)(player.Dexterity / 12);
        else if (player.Class == CharacterClass.Jester || player.Class == CharacterClass.Bard)
            chance += 5;
        return Math.Clamp(chance, 5, 85);
    }

    /// <summary>
    /// v1.1.13: [S] Search for Traps on a chest. A found trap is disarmed and the chest is safe to open
    /// (its treasure is still inside); a found mimic is revealed; a clean chest or a missed search reads
    /// the same. Returns the chest's roll after the search (0-6 treasure, 7-8 trap, 9 mimic).
    /// </summary>
    private int SearchChestForTraps(Character player, int chestRoll)
    {
        terminal.WriteLine(Loc.Get("dungeon.chest_search_start"), "cyan");
        bool found = dungeonRandom.Next(100) < ChestTrapSearchChance(player, currentDungeonLevel);
        if (found && chestRoll is 7 or 8)
        {
            terminal.WriteLine(Loc.Get("dungeon.chest_search_disarmed"), "green");
            return 0;
        }
        if (found && chestRoll == 9)
        {
            terminal.WriteLine(Loc.Get("dungeon.chest_search_mimic"), "bright_red");
            return chestRoll;
        }
        terminal.WriteLine(Loc.Get("dungeon.chest_search_nothing"), "gray");
        return chestRoll;
    }

    private bool TryEvadeTrap(Character player, int trapDifficulty = 50)
    {
        // Base evasion chance: Agility / 3, capped at 75%
        // Higher agility = better chance to dodge
        // trapDifficulty modifies the roll (higher = harder to evade)
        int evasionChance = (int)Math.Min(75, player.Agility / 3);

        // Dungeon level makes traps harder to evade
        evasionChance -= currentDungeonLevel / 5;

        // Assassins get strong trap evasion: +15 base + Dexterity scaling
        if (player.Class == CharacterClass.Assassin)
            evasionChance += 15 + (int)(player.Dexterity / 8);

        // Rangers get moderate trap evasion: +10 base + Dexterity scaling
        else if (player.Class == CharacterClass.Ranger)
            evasionChance += 10 + (int)(player.Dexterity / 12);

        // Jester/Bard get minor bonus from nimbleness
        else if (player.Class == CharacterClass.Jester || player.Class == CharacterClass.Bard)
            evasionChance += 5;

        // Minimum 5% chance to evade, cap at 85%
        evasionChance = Math.Clamp(evasionChance, 5, 85);

        int roll = dungeonRandom.Next(100);
        return roll < evasionChance;
    }

    /// <summary>
    /// The evasion chance a trap is rolled against, without rolling it.
    /// Lets the outcome line report the real odds on a FAILURE as well as a
    /// success -- see TrapMitigationCheck for why that matters.
    /// </summary>
    private int GetTrapEvasionChance(Character player)
    {
        int evasionChance = (int)Math.Min(75, player.Agility / 3);
        evasionChance -= currentDungeonLevel / 5;
        if (player.Class == CharacterClass.Assassin)
            evasionChance += 15 + (int)(player.Dexterity / 8);
        else if (player.Class == CharacterClass.Ranger)
            evasionChance += 10 + (int)(player.Dexterity / 12);
        else if (player.Class == CharacterClass.Jester || player.Class == CharacterClass.Bard)
            evasionChance += 5;
        return Math.Clamp(evasionChance, 5, 85);
    }

    /// <summary>
    /// v1.0.2: the single shape every trap now resolves through.
    ///
    /// Player report: "Traps have inconsistent risk-reward and skill roll
    /// displays. Sometimes they happen, sometimes they don't." Both halves were
    /// accurate. Only 2 of the 6 traps rolled any check at all, and the two that
    /// did printed the governing stat ONLY when the player succeeded -- a
    /// failure said "You couldn't react in time!" with no stat and no odds. So a
    /// stat readout appeared sporadically and vanished exactly when the player
    /// most wanted to understand what happened.
    ///
    /// Every trap now rolls one mitigation check against a thematically
    /// appropriate stat and reports it the same way whether it passes or fails:
    /// which stat, its value, and the real percentage. Passing halves the
    /// effect (or negates it outright for the curse).
    /// </summary>
    /// <returns>True when the player mitigated the trap.</returns>
    private bool TrapMitigationCheck(Character player, long statValue, string statNameKey)
    {
        // Same shape as evasion: stat/3, harder the deeper you are, clamped so
        // there is always a chance either way.
        int chance = (int)Math.Min(70, statValue / 3);
        chance -= currentDungeonLevel / 6;
        chance = Math.Clamp(chance, 5, 80);

        bool passed = dungeonRandom.Next(100) < chance;
        string statName = Loc.Get(statNameKey);

        if (passed)
        {
            terminal.SetColor(ColorRole.Success);
            terminal.WriteLine(Loc.Get("dungeon.trap_check_passed", statName, statValue, chance));
        }
        else
        {
            terminal.SetColor(ColorRole.Derived);
            terminal.WriteLine(Loc.Get("dungeon.trap_check_failed", statName, statValue, chance));
        }
        return passed;
    }

    // The room trap and the exploration event use the same roll and receipts.
    // A successful save only blocks this application. Prior poison keeps ticking.
    private void PoisonDarts(Character player)
    {
        int damage = ApplyTrapResistBuff(player, currentDungeonLevel * 2 + dungeonRandom.Next(8));
        bool resisted = TrapMitigationCheck(player, player.Constitution, "ui.stat_constitution");
        if (resisted) damage /= 2;
        long before = player.HP;
        player.HP = Math.Max(1, before - damage);
        long lost = Math.Max(0, before - player.HP);
        string name = player.Name2;
        UIHelper.WriteRow(terminal, Loc.Get("dungeon.trap_darts", lost), "red");
        BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_trap_darts", name, lost)}\u001b[0m");

        if (resisted)
        {
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.dart_resist"), "bright_green");
            BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_darts_resisted", name)}\u001b[0m");
        }
        else if (player.TryResistPoison(dungeonRandom))
        {
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.toad_resist_poison"), "bright_green");
            BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_darts_toad", name)}\u001b[0m");
        }
        else
        {
            player.Poison = Math.Max(player.Poison, 1);
            player.PoisonTurns = Math.Max(player.PoisonTurns, 5 + currentDungeonLevel / 5);
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.chest_poisoned"), "magenta");
            BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_darts_poisoned", name)}\u001b[0m");
        }
    }

    /// <summary>
    /// Trigger a trap when entering a room
    /// </summary>
    private async Task TriggerTrap(DungeonRoom room)
    {
        room.TrapTriggered = true;
        var player = GetCurrentPlayer();

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("dungeon.trap_triggered"));
        BroadcastDungeonEvent(lang => $"\u001b[1;31m  *** {Loc.GetIn(lang, "dungeon.bc_trap")} ***\u001b[0m");
        await Pacing.Wait(500);

        // Check for evasion based on agility. v1.0.2: the odds are reported on
        // BOTH outcomes now -- a failure used to give no stat and no number, so
        // players could not tell whether Agility was doing anything at all.
        int evadeChance = GetTrapEvasionChance(player!);
        if (TryEvadeTrap(player!))
        {
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.trap_evade_reflexes"));
            terminal.WriteLine(Loc.Get("dungeon.trap_evade_agility", player.Agility, evadeChance));
            BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_trap_evaded", player!.Name2)}\u001b[0m");
            await Pacing.Wait(1500);
            return;
        }

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.trap_no_react", player.Agility, evadeChance));
        await Pacing.Wait(300);

        var trapType = dungeonRandom.Next(6);
        switch (trapType)
        {
            case 0:
                var pitDmg = currentDungeonLevel * 3 + dungeonRandom.Next(10);
                pitDmg = ApplyTrapResistBuff(player, pitDmg);   // 1.3.2: the Prison buff, before the stat check
                if (TrapMitigationCheck(player, player.Agility, "ui.stat_agility")) pitDmg /= 2;
                player.HP = Math.Max(1, player.HP - pitDmg);
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.trap_pit", pitDmg));
                BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_trap_pit", player!.Name2, pitDmg)}\u001b[0m");
                break;

            case 1:
                PoisonDarts(player);
                break;

            case 2:
                var fireDmg = currentDungeonLevel * 4 + dungeonRandom.Next(12);
                fireDmg = ApplyTrapResistBuff(player, fireDmg);
                if (TrapMitigationCheck(player, player.Dexterity, "ui.stat_dexterity")) fireDmg /= 2;
                player.HP = Math.Max(1, player.HP - fireDmg);
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.trap_fire", fireDmg));
                BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_trap_fire", player!.Name2, fireDmg)}\u001b[0m");
                break;

            case 3:
                // v1.0.2: was a flat 10% of gold, the only trap that scaled on the
                // player's WEALTH rather than the floor -- ruinous when rich, free
                // when poor. Capped to a floor-scaled amount so it lands like the
                // damage traps do.
                long acidCap = currentDungeonLevel * 150L;
                var goldLost = Math.Min(player.Gold / 10, acidCap);
                if (TrapMitigationCheck(player, player.Dexterity, "ui.stat_dexterity")) goldLost /= 2;
                player.Gold -= goldLost;
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.trap_acid", goldLost));
                BroadcastDungeonEvent(lang => $"\u001b[33m  {Loc.GetIn(lang, "dungeon.bc_trap_acid", player!.Name2, goldLost)}\u001b[0m");
                break;

            case 4:
                // Wisdom fully negates the curse. Routed through the shared helper so
                // the roll is reported identically to every other trap.
                if (TrapMitigationCheck(player, player.Wisdom, "ui.stat_wisdom"))
                {
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine(Loc.Get("dungeon.trap_curse_resist", player.Wisdom));
                    BroadcastDungeonEvent(lang => $"\u001b[36m  {Loc.GetIn(lang, "dungeon.bc_trap_curse_resisted", player!.Name2)}\u001b[0m");
                }
                else
                {
                    // XP drain: capped to 5% of current XP or level*25, whichever is lower
                    long baseExpLost = currentDungeonLevel * 50;
                    long maxDrain = Math.Max(50, (long)(player.Experience * 0.05));
                    long levelCap = (long)player.Level * 25;
                    var expLost = (long)Math.Min(baseExpLost, Math.Min(maxDrain, levelCap));
                    // Constitution reduces the drain by up to 40%
                    float conReduction = Math.Min(0.4f, player.Constitution / 100f);
                    expLost = (long)(expLost * (1f - conReduction));
                    expLost = Math.Max(10, expLost);
                    player.Experience = Math.Max(0, player.Experience - expLost);
                    terminal.WriteLine(Loc.Get("dungeon.trap_curse_drain", expLost));
                    BroadcastDungeonEvent(lang => $"\u001b[35m  {Loc.GetIn(lang, "dungeon.bc_trap_curse_drain", player!.Name2, expLost)}\u001b[0m");
                }
                break;

            case 5:
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.trap_broken"));
                long bonusGold = currentDungeonLevel * 20;
                player.Gold += bonusGold;
                terminal.WriteLine(Loc.Get("dungeon.trap_salvage", bonusGold));
                BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_trap_salvage", player!.Name2, bonusGold)}\u001b[0m");
                break;
        }

        await Pacing.Wait(2000);
    }

    /// <summary>
    /// Fight the monsters in a room
    /// </summary>
    // v1.1.3: allies whose Cautious offer the player declined this dungeon visit; the warning still
    // prints. Cleared in EnterLocation: one DungeonLocation serves every visit of the session.
    private readonly HashSet<string> _declinedCautious = new();

    /// <summary>v1.1.3 (council ruling 5): eleven or more levels below the player.</summary>
    internal static bool IsOutleveled(Character player, Character ally) => player.Level - ally.Level >= 11;

    /// <summary>v1.1.3 (council ruling 5): allies below thirty percent, for the pre-fight warning.</summary>
    internal static List<Character> LowHealthAllies(IEnumerable<Character> party) =>
        party.Where(t => t != null && t.IsAlive && !t.IsWaiting && !t.IsGroupedPlayer && t.MaxHP > 0 && t.HP * 10 < t.MaxHP * 3).ToList();

    internal void PrepareRoom(IList<Monster> monsters) =>
        DungeonBalance.PrepareRoom(currentDungeonLevel, monsters, teammates, GetCurrentPlayer());

    private async Task FightRoomMonsters(DungeonRoom room, bool isAmbush = false)
    {
        var player = GetCurrentPlayer();
        // v1.1.3 (council ruling 5): a voluntary fight with a badly hurt ally asks first. Ambushes stay ambushes.
        if (!isAmbush)
        {
            List<Character> low;
            lock (teammates) { low = LowHealthAllies(teammates); }
            if (low.Count > 0)
            {
                terminal.WriteLine("");
                foreach (var t in low)
                    terminal.WriteLine($"  {Loc.Get("dungeon.ally_low_hp_warning", t.DisplayName, (int)(100.0 * t.HP / t.MaxHP))}", "yellow");
                // v1.1.15: yesno-convert-a, strict (Y/N)
                if (!await terminal.AskYesNoAsync(Loc.Get("dungeon.fight_anyway_prompt"))) return;
            }
        }

        if (!GameConfig.ScreenReaderMode)
            terminal.ClearScreen();
        terminal.SetColor("red");

        if (room.IsBossRoom)
        {
            WriteBoxHeader(Loc.Get("dungeon.boss_encounter"), "red", 51);
            terminal.WriteLine("");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, room.Description); // v1.1.14

            // 1.2.0 Temple gods piece 7: Aurelion's one site is the Temple's Deep Temple; his floor
            // points the player there (no fight here, the room stays as it is). The Temple's own T
            // needs OldGodBossSystem.CanEncounterBoss (level 75 and three Old Gods faced), so a player
            // who is not ready yet hears the path is sealed, not a pointer to a door they cannot open.
            if (currentDungeonLevel == 85 && AurelionAwaitsAtTemple())
            {
                terminal.SetColor("bright_yellow");
                UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.aurelion_at_temple"));
                terminal.SetColor("gray");
                if (OldGodBossSystem.Instance.CanEncounterBoss(player!, OldGodType.Aurelion))
                {
                    UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.aurelion_at_temple_hint"));
                }
                else
                {
                    UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("temple.deep_temple_sealed"));
                    UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("temple.deep_temple_prove"));
                }
                terminal.WriteLine("");
                await terminal.PressAnyKey();
                return;
            }

            // Check for Old God boss encounters on specific floors
            bool hadOldGodEncounter = await TryOldGodBossEncounter(player!, room);
            if (hadOldGodEncounter)
            {
                return; // Old God encounter handled the room
            }

            // If this is an Old God floor but the boss can't be encountered
            // (already defeated/saved/allied), mark room as cleared without combat
            OldGodType? godType = currentDungeonLevel switch
            {
                25 => OldGodType.Maelketh,
                40 => OldGodType.Veloura,
                55 => OldGodType.Thorgrim,
                70 => OldGodType.Noctura,
                85 => OldGodType.Aurelion,
                95 => OldGodType.Terravok,
                100 => OldGodType.Manwe,
                _ => null
            };

            if (godType != null)
            {
                // Check if the Old God was actually resolved (defeated, saved, allied, etc.)
                var story = StoryProgressionSystem.Instance;
                bool godResolved = story.OldGodStates.TryGetValue(godType.Value, out var state) &&
                    (state.Status == GodStatus.Defeated ||
                     state.Status == GodStatus.Saved ||
                     state.Status == GodStatus.Allied ||
                     state.Status == GodStatus.Consumed);

                if (godResolved)
                {
                    // Old God was already dealt with - room is empty
                    room.IsCleared = true;
                    currentFloor.BossDefeated = true;
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("dungeon.chamber_empty"));
                    await Pacing.Wait(1500);
                    return;
                }
                else
                {
                    // God exists but prerequisites not met - hint that something ancient lurks here
                    terminal.SetColor("dark_magenta");
                    terminal.WriteLine(Loc.Get("dungeon.ancient_presence_sealed"));
                    terminal.WriteLine(Loc.Get("dungeon.prove_yourself_hint"), "gray");
                    terminal.WriteLine("");
                    await Pacing.Wait(2000);
                }
                // Fall through to generate normal boss monsters as placeholder
            }
        }
        else
        {
            WriteSectionHeader(Loc.Get("dungeon.section_combat"));
        }

        terminal.WriteLine("");
        await Pacing.Wait(1000);

        // Straggler encounters: chance of weaker monsters from upper floors (v0.49.3)
        int effectiveMonsterLevel = currentDungeonLevel;
        if (currentDungeonLevel >= GameConfig.StragglerMinFloor && !room.IsBossRoom
            && dungeonRandom.NextDouble() < GameConfig.StragglerEncounterChance)
        {
            effectiveMonsterLevel = Math.Max(1, currentDungeonLevel - dungeonRandom.Next(GameConfig.StragglerLevelReductionMin, GameConfig.StragglerLevelReductionMax));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.straggler_appears"));
            terminal.WriteLine("");
        }

        // Generate monsters appropriate for this room
        // 1.2.8: the rules carry the real floor; a straggler room keeps its lower monster level. A boss room
        // passes no rules, so its group is drawn as before 1.2.8.
        var monsters = MonsterGenerator.GenerateMonsterGroup(effectiveMonsterLevel, dungeonRandom, MonsterGenerator.OldGodApproachScale(currentDungeonLevel), RoomEncounterRules(currentDungeonLevel, room.IsBossRoom));

        // v0.61.3 (player report, post-v0.61.2 cleared floors): "champions
        // typically have more HP than the floor boss, regular enemies often
        // have equal to the boss." Pre-fix this method called
        // GenerateMonsterGroup (which generates regulars at 1.0x HP or, 10%
        // of the time, a champion at 2.2x HP — but NEVER a true boss) and
        // then patched up the boss room by multiplying every monster's HP
        // by 1.5x and flipping IsBoss=true on monsters[0] AFTER stats had
        // already been calculated. Because CalculateMonsterStats branches
        // on the `isBoss` parameter at construction time (2.8x HP), the
        // post-hoc flag flip missed the boss-tier multiplier entirely.
        //
        // Net effect of the pre-fix code:
        //   * Floor "boss":        1.0x * 1.5x = 1.5x HP  (should be 2.8x)
        //   * Champion in room:    2.2x * 1.5x = 3.3x HP  (should be 2.2x)
        //   * Regular in room:     1.0x * 1.5x = 1.5x HP  (equal to "boss")
        //
        // So a champion that happened to spawn near the boss outclassed the
        // boss, and regulars in the boss room matched the boss tick for tick.
        //
        // Fix: regenerate the lead slot via GenerateMonster(isBoss: true) so
        // the boss-tier 2.8x HP / 1.25x damage / 1.2x defense multipliers
        // actually land. Drop the universal 1.5x HP boost to bystanders: the
        // boss room should be dangerous because the BOSS is dangerous, not
        // because every minion is also buffed. Champions in boss rooms now
        // sit at their intended 2.2x, regulars at 1.0x, boss at 2.8x.
        if (room.IsBossRoom)
        {
            if (!monsters.Any(m => m.IsBoss))
            {
                var boss = MonsterGenerator.GenerateMonster(effectiveMonsterLevel, isBoss: true, random: dungeonRandom);
                boss.Name = GetBossName(currentFloor.Theme);
                boss.ArtFamily = BossArtFamily(currentFloor.Theme);   // 1.3.11 (N6): drawn as its theme's boss, not the family drawn for its level
                GiveFloorBossPhrase(boss, currentFloor.Theme);
                if (monsters.Count == 0)
                    monsters.Add(boss);
                else
                    monsters[0] = boss;
            }
        }

        PrepareRoom(monsters);

        // Display what we're fighting - handle mixed encounters properly
        if (monsters.Count == 1)
        {
            var monster = monsters[0];
            terminal.SetColor(monster.MonsterColor);
            // v0.62.1 article fix: route the monster name through ArticulateForLanguage
            // so English emits "An Ooze attacks!" / "A Wolf attacks!" instead of "A Ooze".
            // Non-English templates carry their own locale-appropriate article unchanged.
            terminal.WriteLine(Loc.Get("dungeon.monster_attacks", GameConfig.ArticulateForLanguage(MonsterNames.Display(monster))));
        }
        else
        {
            // Group monsters by name to handle mixed encounters
            var monsterGroups = monsters.GroupBy(m => m.Name)
                .Select(g => new { Name = g.Key, Count = g.Count(), Color = g.First().MonsterColor, Sample = g.First() })
                .ToList();

            terminal.SetColor("yellow");
            if (monsterGroups.Count == 1)
            {
                // All same type
                var group = monsterGroups[0];
                string plural = MonsterNames.Count(group.Count, group.Sample, GetPluralName);   // v1.2.5: the reader's language
                terminal.WriteLine(Loc.Get("dungeon.face_monsters", group.Count, plural));
            }
            else
            {
                // Mixed encounter (1.2.8: one row, wrapped at 79 columns when it is longer)
                WriteMixedEncounterLine(terminal, monsters, GetPluralName);
            }
        }
        WriteEliteIntro(monsters);   // 1.2.8: the elite of the group and what its affixes do

        terminal.WriteLine("");

        // Broadcast combat encounter to group followers
        {
            // v1.2.5: each follower reads the monster names in their own language
            var summaryGroups = monsters.GroupBy(m => m.Name).Select(g => (Count: g.Count(), Sample: g.First())).ToList();
            string MonsterSummary(string lang) => string.Join(", ", summaryGroups
                .Select(g => g.Count > 1 ? $"{g.Count} {MonsterNames.CountIn(lang, g.Count, g.Sample, GetPluralName)}" : MonsterNames.DisplayIn(lang, g.Sample)));
            bool bossRoom = room.IsBossRoom;
            BroadcastDungeonEvent(lang => bossRoom
                ? $"\u001b[1;31m  *** {Loc.GetIn(lang, "dungeon.bc_boss_encounter", MonsterSummary(lang))} ***\u001b[0m"
                : $"\u001b[1;33m  {Loc.GetIn(lang, "dungeon.bc_combat", MonsterSummary(lang))}\u001b[0m");
            // 1.2.8: the elite's line, in each follower's language
            if (monsters.Any(m => m.IsElite)) BroadcastDungeonEvent(EliteBroadcast(monsters));
        }

        await Pacing.Wait(1500);

        // Check for divine punishment before combat
        var (punishmentApplied, damageModifier, defenseModifier) = await CheckDivinePunishment(player!);

        // Combat
        var combatEngine = new CombatEngine(terminal);
        // 1.3.2: divine wrath's cut holds for this fight at the percent the screen states (the fight-start
        // reset cleared the old TempAttackBonus and TempDefenseBonus cut); damage and defence are the same size
        combatEngine.DivineWrathPct = punishmentApplied ? Math.Abs(damageModifier) : 0;
        // 1.2.8: the room's cleared state is set at the win, before the victory autosave and the loot
        // screens, so a save there (or the disconnect save of a player who drops at them) keeps the
        // room cleared; the check after the fight then sets nothing twice
        // (a boss room's two BossDefeated flags too, so a reload keeps the boss dead; its rewards
        // stay after the fight)
        bool roomClearedAtVictory = false;
        var fightFloor = currentFloor;
        int fightLevel = currentDungeonLevel;
        void RecordVictory()
        {
            if (roomClearedAtVictory || player.HP <= 0) return;
            roomClearedAtVictory = true;
            RecordRoomVictory(player, fightFloor, fightLevel, room, monsters.Count);
        }
        combatEngine.VictoryPreSaveHook = _ => RecordVictory();
        var combatResult = await combatEngine.PlayerVsMonsters(player, monsters, teammates, offerMonkEncounter: true, isAmbush: isAmbush);
        DropFallenGroupedPlayers(); // v1.2 (design item B)

        // Check if player should return to temple after resurrection
        if (combatResult.ShouldReturnToTemple)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Temple);
            return;
        }

        // Check if player survived AND won (fleeing doesn't clear the room)
        if (player.HP > 0 && combatResult.Outcome == CombatOutcome.Victory)
        {
            RecordVictory();

            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.room_cleared"));
            await TryCompanionNavigationComment(room);

            if (room.IsBossRoom)
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("dungeon.boss_defeated"));
                terminal.WriteLine("");

                // Bonus rewards for boss
                long bossGold = currentDungeonLevel * 500 + dungeonRandom.Next(1000);
                long bossExp = currentDungeonLevel * 300;

                var (bossXPShare, bossGoldShare) = AwardDungeonReward(bossExp, bossGold, "dungeon.reward_src_boss_defeated", fromCombat: true);

                if (teammates.Count > 0)
                {
                    terminal.WriteLine(Loc.Get("dungeon.boss_bonus_share", bossGold, bossExp, bossGoldShare, bossXPShare));
                    BroadcastDungeonEvent(lang => $"\u001b[1;33m  *** {Loc.GetIn(lang, "combat.boss_defeated")} ***\u001b[0m");
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.boss_bonus", bossGold, bossXPShare)); // v1.1.11: what was paid, with Training
                }

                // Artifact drop chance for specific floor bosses
                await CheckArtifactDrop(player, currentDungeonLevel);
            }

            // Check for rare crafting material drops
            bool hadBoss = room.IsBossRoom;
            bool hadMiniBoss = monsters.Any(m => m.IsMiniBoss);
            await CheckForMaterialDrop(player, hadBoss, hadMiniBoss);

            await Pacing.Wait(2000);
        }
        else if (!combatResult.MentalCollapseNotFought)
            FallBackToLastRoom(room);

        RequestRedisplay();
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// 1.3.10: when the player enters the room where a held quest's named target waits on this floor, the target
    /// fights them (the room's own monsters stay for afterwards). Killing it completes the objective through the
    /// combat engine's kill credit (QuestSystem.OnMonsterKilled). Returns true when the fight ran.
    /// </summary>
    private async Task<bool> TryFightPlacedTarget(DungeonRoom room)
    {
        var player = GetCurrentPlayer();
        if (player == null || currentFloor == null) return false;
        if (QuestSystem.FindPlacedTarget(player, currentDungeonLevel) is not { } placed) return false;
        if (QuestSystem.PlacedTargetRoomId(currentFloor, placed.Quest) != room.Id) return false;

        var target = QuestSystem.CreatePlacedTargetMonster(placed.Quest, placed.Objective, dungeonRandom);
        if (!GameConfig.ScreenReaderMode)
            terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("dungeon.section_combat"));
        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("quest.placed.appears", MonsterNames.Display(target)));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        var monsters = new List<Monster> { target };
        PrepareRoom(monsters);
        var combatEngine = new CombatEngine(terminal);
        var combatResult = await combatEngine.PlayerVsMonsters(player, monsters, teammates);
        DropFallenGroupedPlayers();

        if (combatResult.ShouldReturnToTemple)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Temple);
            return true;
        }

        if (player.HP > 0 && combatResult.Outcome == CombatOutcome.Victory && placed.Objective.IsComplete)
        {
            terminal.SetColor("bright_green");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("quest.placed.slain", MonsterNames.Display(target)));
        }
        else if (combatResult.Outcome != CombatOutcome.Victory && !combatResult.MentalCollapseNotFought)
            FallBackToLastRoom(room);
        await terminal.PressAnyKey();
        return true;
    }

    private static readonly Dictionary<DungeonTheme, string[]> BossNamePool = new()
    {
        { DungeonTheme.Catacombs, new[] { "Bone Lord", "Crypt Warden", "Skull Revenant", "Tomb Sentinel", "Ossuary King" } },
        { DungeonTheme.Sewers, new[] { "Sludge Abomination", "Bile Crawler", "Plague Broodmother", "Sewer Hydra", "Filth Colossus" } },
        { DungeonTheme.Caverns, new[] { "Crystal Guardian", "Stone Colossus", "Deep Wurm", "Stalactite Horror", "Cave Drake" } },
        { DungeonTheme.AncientRuins, new[] { "Awakened Golem", "Ruined Sentinel", "Arcane Construct", "Timeworn Pharaoh", "Relic Guardian" } },
        { DungeonTheme.DemonLair, new[] { "Pit Fiend", "Infernal Tyrant", "Doom Bringer", "Hellfire Warden", "Abyssal Overlord" } },
        { DungeonTheme.FrozenDepths, new[] { "Frost Wyrm", "Glacial Titan", "Permafrost Revenant", "Blizzard Elemental", "Ice Lich" } },
        { DungeonTheme.VolcanicPit, new[] { "Magma Elemental", "Volcanic Behemoth", "Molten Serpent", "Cinder Lord", "Lava Golem" } },
        { DungeonTheme.AbyssalVoid, new[] { "Void Horror", "Entropy Weaver", "Null Devourer", "Shadow Sovereign", "Abyssal Maw" } },
    };

    /// <summary>1.3.11 (N6): the monster family whose picture a floor boss of the theme is drawn with (art only; the boss keeps the family it was generated with).</summary>
    internal static string BossArtFamily(DungeonTheme theme) => theme switch
    {
        DungeonTheme.Catacombs => "Undead",
        DungeonTheme.Sewers => "Aberration",
        DungeonTheme.Caverns => "Elemental",
        DungeonTheme.AncientRuins => "Construct",
        DungeonTheme.DemonLair => "Demonic",
        DungeonTheme.FrozenDepths => "Elemental",
        DungeonTheme.VolcanicPit => "Elemental",
        DungeonTheme.AbyssalVoid => "Shadow",
        _ => ""
    };

    private string GetBossName(DungeonTheme theme)
    {
        if (BossNamePool.TryGetValue(theme, out var names))
        {
            // Use floor level as seed so the same floor always has the same boss name
            int index = currentDungeonLevel % names.Length;
            return names[index];
        }
        return "Dungeon Boss";
    }

    /// <summary>
    /// The floor boss's spoken line for the theme, in the reader's language. 1.3.10 (B16): the boss speaks it, so the
    /// fight opens with "Tomb Sentinel says: ..." and not "Tomb Sentinel The dead do not rest here..." (a monster that
    /// cannot speak has its phrase printed after its name as an action).
    /// </summary>
    internal static void GiveFloorBossPhrase(Monster boss, DungeonTheme theme)
    {
        boss.Phrase = GetBossPhrase(theme);
        boss.CanSpeak = true;
        var bossTheme = theme;
        boss.PhraseInLanguage = () => GetBossPhrase(bossTheme);
    }

    private static string GetBossPhrase(DungeonTheme theme)
    {
        return theme switch
        {
            DungeonTheme.Catacombs => Loc.Get("dungeon.boss_phrase_catacombs"),
            DungeonTheme.Sewers => Loc.Get("dungeon.boss_phrase_sewers"),
            DungeonTheme.Caverns => Loc.Get("dungeon.boss_phrase_caverns"),
            DungeonTheme.AncientRuins => Loc.Get("dungeon.boss_phrase_ruins"),
            DungeonTheme.DemonLair => Loc.Get("dungeon.boss_phrase_demon"),
            DungeonTheme.FrozenDepths => Loc.Get("dungeon.boss_phrase_frozen"),
            DungeonTheme.VolcanicPit => Loc.Get("dungeon.boss_phrase_volcanic"),
            DungeonTheme.AbyssalVoid => Loc.Get("dungeon.boss_phrase_abyssal"),
            _ => Loc.Get("dungeon.boss_phrase_default")
        };
    }

    /// <summary>
    /// Check for and handle Old God boss encounters on specific floors
    /// Returns true if an Old God encounter was triggered (regardless of outcome)
    /// </summary>
    private async Task<bool> TryOldGodBossEncounter(Character player, DungeonRoom room)
    {
        OldGodType? godType = currentDungeonLevel switch
        {
            25 => OldGodType.Maelketh,   // The Broken Blade - God of War
            40 => OldGodType.Veloura,    // The Fading Heart - Goddess of Love (saveable)
            55 => OldGodType.Thorgrim,   // The Unjust Judge - God of Law
            70 => OldGodType.Noctura,    // The Shadow Queen - Goddess of Shadows (ally-able)
            85 => OldGodType.Aurelion,   // The Dimming Light - God of Light (saveable)
            95 => OldGodType.Terravok,   // The Worldbreaker - God of Earth (awakenable)
            100 => OldGodType.Manwe,     // The Creator - Final Boss
            _ => null
        };

        if (godType == null)
            return false;

        // Check if this is a save quest return visit (god is Awakened and player has artifact)
        var story = StoryProgressionSystem.Instance;
        if (story.OldGodStates.TryGetValue(godType.Value, out var godState) &&
            godState.Status == GodStatus.Awakened)
        {
            // Player has the artifact - complete the save quest
            if (OldGodBossSystem.Instance.CanEncounterBoss(player, godType.Value))
            {
                var saveResult = await OldGodBossSystem.Instance.CompleteSaveQuest(player, godType.Value, terminal);
                await HandleGodEncounterResult(saveResult, player, terminal);

                if (saveResult.Outcome == BossOutcome.Saved)
                {
                    room.IsCleared = true;
                    currentFloor.BossDefeated = true;
                }

                await terminal.PressAnyKey();
                return true;
            }
            // No artifact yet - don't trigger encounter, player needs to find it first
            return false;
        }

        if (!OldGodBossSystem.Instance.CanEncounterBoss(player, godType.Value))
            return false;

        // Display Old God encounter intro based on which god
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        switch (godType.Value)
        {
            case OldGodType.Maelketh:
                terminal.SetColor("bright_red");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_maelketh_1"));
                await Pacing.Wait(1500);
                terminal.WriteLine(Loc.Get("dungeon.god_intro_maelketh_2"), "bright_red");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_maelketh_3"), "yellow");
                terminal.WriteLine(godState?.HasBeenEncountered == true
                    ? Loc.Get("dungeon.god_return_maelketh")
                    : Loc.Get("dungeon.god_intro_maelketh_4"), "red");
                break;

            case OldGodType.Veloura:
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_veloura_1"));
                await Pacing.Wait(1500);
                terminal.WriteLine(Loc.Get("dungeon.god_intro_veloura_2"), "bright_magenta");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_veloura_3"), "magenta");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_veloura_4"), "bright_magenta");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_veloura_5"), "magenta");
                break;

            case OldGodType.Thorgrim:
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_thorgrim_1"));
                await Pacing.Wait(1500);
                terminal.WriteLine(Loc.Get("dungeon.god_intro_thorgrim_2"), "white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_thorgrim_3"), "gray");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_thorgrim_4"), "white");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_thorgrim_5"), "gray");
                break;

            case OldGodType.Noctura:
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_noctura_1"));
                await Pacing.Wait(1500);
                terminal.WriteLine(Loc.Get("dungeon.god_intro_noctura_2"), "bright_cyan");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_noctura_3"), "cyan");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_noctura_4"), "bright_cyan");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_noctura_5"), "cyan");
                break;

            case OldGodType.Aurelion:
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_aurelion_1"));
                await Pacing.Wait(1500);
                terminal.WriteLine(Loc.Get("dungeon.god_intro_aurelion_2"), "bright_yellow");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_aurelion_3"), "yellow");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_aurelion_4"), "bright_yellow");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_aurelion_5"), "yellow");
                break;

            case OldGodType.Terravok:
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_terravok_1"));
                await Pacing.Wait(1500);
                terminal.WriteLine(Loc.Get("dungeon.god_intro_terravok_2"), "bright_yellow");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_terravok_3"), "yellow");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_terravok_4"), "yellow");
                break;

            case OldGodType.Manwe:
                terminal.SetColor("bright_white");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_manwe_1"));
                await Pacing.Wait(2000);
                terminal.WriteLine(Loc.Get("dungeon.god_intro_manwe_2"), "bright_white");
                terminal.WriteLine("");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_manwe_3"));
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("dungeon.god_intro_manwe_4"));
                terminal.WriteLine(Loc.Get("dungeon.god_intro_manwe_5"));
                terminal.WriteLine(Loc.Get("dungeon.god_intro_manwe_6"));
                break;
        }

        terminal.WriteLine("");
        await Pacing.Wait(1500);

        string godName = godType.Value switch
        {
            OldGodType.Maelketh => Loc.Get("dungeon.god_title_maelketh"),
            OldGodType.Veloura => Loc.Get("dungeon.god_title_veloura"),
            OldGodType.Thorgrim => Loc.Get("dungeon.god_title_thorgrim"),
            OldGodType.Noctura => Loc.Get("dungeon.god_title_noctura"),
            OldGodType.Aurelion => Loc.Get("dungeon.god_title_aurelion"),
            OldGodType.Terravok => Loc.Get("dungeon.god_title_terravok"),
            OldGodType.Manwe => Loc.Get("dungeon.god_title_manwe"),
            _ => Loc.Get("dungeon.god_title_default")
        };

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("dungeon.face_god_prompt", godName));
        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (await terminal.AskYesNoAsync("> "))
        {
            var result = await OldGodBossSystem.Instance.StartBossEncounter(player, godType.Value, terminal, teammates);
            await HandleGodEncounterResult(result, player, terminal);
            if (result.Outcome == BossOutcome.Fled) FallBackToLastRoom(room);

            // Mark room as cleared if defeated or alternate outcome achieved
            if (result.Outcome != BossOutcome.Fled && result.Outcome != BossOutcome.NotFought && result.Outcome != BossOutcome.PlayerDefeated)
            {
                room.IsCleared = true;
                currentFloor.BossDefeated = true;
            }

            // Special handling for Manwe - trigger the full ending sequence (cinematic ending, credits, NG+ offer)
            if (godType.Value == OldGodType.Manwe && (result.Outcome == BossOutcome.Defeated || result.Outcome == BossOutcome.Saved || result.Outcome == BossOutcome.Allied))
            {
                var endingType = EndingsSystem.Instance.DetermineEnding(player);
                bool dissolved = await EndingsSystem.Instance.TriggerEnding(player, endingType, terminal);
                if (dissolved || GameEngine.Instance.PendingNewGamePlus || GameEngine.Instance.PendingImmortalAscension)
                    throw new LocationExitException(GameLocation.NoWhere);
                else
                    await NavigateToLocation(GameLocation.MainStreet);
            }

            RequestRedisplay();
            await terminal.PressAnyKey();
            return true;
        }
        else
        {
            terminal.SetColor("gray");
            string retreatMessage = godType.Value switch
            {
                OldGodType.Maelketh => Loc.Get("dungeon.god_retreat_maelketh"),
                OldGodType.Terravok => Loc.Get("dungeon.god_retreat_terravok"),
                OldGodType.Manwe => Loc.Get("dungeon.god_retreat_manwe"),
                _ => Loc.Get("dungeon.god_retreat_default")
            };
            terminal.WriteLine(retreatMessage);
            terminal.WriteLine(Loc.Get("dungeon.boss_room_unconquered"), "yellow");
            await terminal.PressAnyKey();
            return true; // Still return true - we don't want regular monsters
        }
    }

    /// <summary>
    /// Collect treasure from a cleared room
    /// </summary>
    private async Task CollectTreasure(DungeonRoom room)
    {
        var player = GetCurrentPlayer();
        room.TreasureLooted = true;
        currentFloor.TreasuresFound++;

        terminal.ClearScreen();

        // Display treasure art
        if (GameConfig.ScreenReaderMode)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("dungeon.treasure_found_sr"));
            terminal.WriteLine("");
        }
        else
        {
            await UsurperRemake.UI.ANSIArt.DisplayArtAnimated(terminal, UsurperRemake.UI.ANSIArt.Treasure, 30);
            terminal.WriteLine("");
        }

        // Scale rewards with level
        long goldFound = currentDungeonLevel * 100 + dungeonRandom.Next(currentDungeonLevel * 200);
        long expFound = currentDungeonLevel * 50 + dungeonRandom.Next(100);

        var (actualXP, actualGold) = AwardDungeonReward(expFound, goldFound, "dungeon.bbs_treasure");

        if (teammates.Count > 0)
        {
            terminal.WriteLine(Loc.Get("dungeon.treasure_party_finds", goldFound, expFound));
            terminal.WriteLine(Loc.Get("dungeon.treasure_your_share", actualGold, actualXP));
            BroadcastDungeonEvent(lang => $"\u001b[93m  {Loc.GetIn(lang, "dungeon.bc_party_treasure")}\u001b[0m");
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.treasure_gold_found", goldFound));
            terminal.WriteLine(Loc.Get("dungeon.treasure_exp_found", expFound));
        }

        // Chance for bonus items
        if (dungeonRandom.NextDouble() < 0.3)
        {
            int potions = dungeonRandom.Next(1, 3);
            int hpRoom = player.MaxPotions - (int)player.Healing;
            int hpGained = Math.Min(potions, Math.Max(0, hpRoom));
            int leftover = potions - hpGained;

            if (hpGained > 0)
            {
                player.Healing += hpGained;
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.treasure_potions", hpGained));
            }
            // Mana class overflow: leftover potions become mana potions
            if (leftover > 0 && player.IsManaClass)
            {
                int mpRoom = player.MaxManaPotions - (int)player.ManaPotions;
                int mpGained = Math.Min(leftover, Math.Max(0, mpRoom));
                if (mpGained > 0)
                {
                    player.ManaPotions += mpGained;
                    terminal.SetColor("blue");
                    terminal.WriteLine(Loc.Get("dungeon.find_mana_potions", mpGained));
                }
            }
        }

        CountAldricsTreasure(player);

        // Auto-save after finding treasure
        await SaveSystem.Instance.AutoSave(player);

        await Pacing.Wait(2500);
        await terminal.PressAnyKey();
    }

    /// <summary>Captain Aldric's Mission, treasure objective: a room's treasure, and (1.3.24) a treasure chest opened.</summary>
    private void CountAldricsTreasure(Character player)
    {
        if (player.HintsShown.Contains("aldric_quest_active") && !player.HintsShown.Contains("quest_scout_find_treasure"))
        {
            player.HintsShown.Add("quest_scout_find_treasure");
            terminal.WriteLine("");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.treasure_found")}");
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.treasure_updated")}");

            // Check if all dungeon objectives are done
            if (player.HintsShown.Contains("quest_scout_enter_dungeon") && player.HintsShown.Contains("quest_scout_kill_monster"))
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("aldric_quest.all_complete")}");
            }
            terminal.SetColor("white");
        }
    }

    /// <summary>
    /// Handle room-specific events
    /// </summary>
    private async Task HandleRoomEvent(DungeonRoom room)
    {
        // v1.1.13: the chest and the shrine are spent by the player's choice (SpendRoomEvent), not before
        // the prompt, so a typo does not use them up. The other events are spent up front as before.
        // v1.1.15: the secret boss is spent only by a win (SecretBossEncounter), so a flee, a loss, a
        // death or a fight not entered at Mental 0 leaves it to try again.
        bool spentByChoice = room.EventType is DungeonEventType.TreasureChest or DungeonEventType.Shrine;
        if (spentByChoice) _roomEventAwaitingChoice = room;
        else if (room.EventType != DungeonEventType.SecretBoss) room.EventCompleted = true;
        try
        {
            await RunRoomEvent(room);
        }
        catch (LocationExitException)
        {
            SpendRoomEvent();
            throw;
        }
        catch
        {
            _roomEventAwaitingChoice = null; // a lost connection at the prompt leaves the event for later
            throw;
        }
        SpendRoomEvent();
    }

    // v1.1.13: the room whose event is spent when the player makes a valid choice
    private DungeonRoom? _roomEventAwaitingChoice;

    /// <summary>v1.1.13: marks the room event now being played as spent; no-op outside a room event.</summary>
    private void SpendRoomEvent()
    {
        if (_roomEventAwaitingChoice == null) return;
        _roomEventAwaitingChoice.EventCompleted = true;
        _roomEventAwaitingChoice = null;
    }

    /// <summary>v1.1.13: why a room action cannot be done here, in place of a silent no-op.</summary>
    private async Task ExplainNoAction(string key)
    {
        terminal.WriteLine($"  {Loc.Get(key)}", "gray");
        await Pacing.Wait(800);
    }

    /// <summary>
    /// v1.1.15: drink a Willow Draught bought at the Healer, room key U. None carried, or Mental
    /// already at the cap, says so and keeps the draught; otherwise MentalSystem.DrinkWillowDraught.
    /// </summary>
    private async Task DrinkWillowDraught()
    {
        var player = currentPlayer;
        if (player == null) return;
        if (player.WillowDraughts <= 0)
        {
            await ExplainNoAction("dungeon.no_willow");
            return;
        }
        if (player.Mental >= MentalSystem.GetCap(player))
        {
            await ExplainNoAction("dungeon.willow_at_cap");
            return;
        }
        int mentalBefore = player.Mental;
        int applied = MentalSystem.DrinkWillowDraught(player);
        terminal.WriteLine($"  {Loc.Get("dungeon.willow_drink", player.WillowDraughts)}", "bright_cyan");
        MentalUi.ReportGain(terminal, player, mentalBefore, applied);
        await terminal.PressAnyKey();
    }

    private async Task RunRoomEvent(DungeonRoom room)
    {

        // Broadcast room event type to followers
        string? eventDesc = room.EventType switch
        {
            DungeonEventType.TreasureChest => Loc.Get("dungeon.event_desc_treasure"),
            DungeonEventType.Merchant => Loc.Get("dungeon.event_desc_merchant"),
            DungeonEventType.Shrine => Loc.Get("dungeon.event_desc_shrine"),
            DungeonEventType.NPCEncounter => Loc.Get("dungeon.event_desc_npc"),
            DungeonEventType.Puzzle => Loc.Get("dungeon.event_desc_puzzle"),
            DungeonEventType.RestSpot => Loc.Get("dungeon.event_desc_rest"),
            DungeonEventType.MysteryEvent => Loc.Get("dungeon.event_desc_mystery"),
            DungeonEventType.Riddle => Loc.Get("dungeon.event_desc_riddle"),
            DungeonEventType.LoreDiscovery => Loc.Get("dungeon.event_desc_lore"),
            DungeonEventType.MemoryFlash => Loc.Get("dungeon.event_desc_memory"),
            DungeonEventType.SecretBoss => Loc.Get("dungeon.event_desc_secret_boss"),
            _ => Loc.Get("dungeon.event_desc_default")
        };
        var player = GetCurrentPlayer();
        BroadcastDungeonEvent($"\u001b[96m  {player?.Name2} {eventDesc}...\u001b[0m");

        switch (room.EventType)
        {
            case DungeonEventType.TreasureChest:
                await TreasureChestEncounter();
                break;
            case DungeonEventType.Merchant:
                await MerchantEncounter();
                break;
            case DungeonEventType.Shrine:
                await MysteriousShrine();
                break;
            case DungeonEventType.NPCEncounter:
                await NPCEncounter();
                break;
            case DungeonEventType.Puzzle:
                await PuzzleEncounter();
                break;
            case DungeonEventType.RestSpot:
                await RestSpotEncounter();
                break;
            case DungeonEventType.MysteryEvent:
                await MysteryEventEncounter();
                break;
            case DungeonEventType.Riddle:
                await RiddleGateEncounter();
                break;
            case DungeonEventType.LoreDiscovery:
                await LoreLibraryEncounter();
                break;
            case DungeonEventType.MemoryFlash:
                await MemoryFragmentEncounter();
                break;
            case DungeonEventType.SecretBoss:
                await SecretBossEncounter(room);
                break;
            case DungeonEventType.Settlement:
                await SettlementEncounter(room);
                break;
            default:
                await RandomDungeonEvent(room);   // v1.1.14: a chest or shrine it picks waits for the choice
                break;
        }
    }

    /// <summary>
    /// Examine room features
    /// </summary>
    // v0.62.0 Discovery helpers.
    private bool IsFoundOneTimeDiscovery(RoomFeature f, Character player)
    {
        if (player == null || string.IsNullOrEmpty(f.DiscoveryId)) return false;
        var def = DiscoveryCatalog.ById(f.DiscoveryId);
        return def != null && def.OneTime && player.DiscoveredFeatureIds.Contains(def.Id);
    }

    private string ResolveFeatureName(RoomFeature f)
    {
        if (string.IsNullOrEmpty(f.DiscoveryId)) return f.Name;
        string key = $"discovery.{f.DiscoveryId}.name";
        string v = Loc.Get(key);
        return (string.IsNullOrEmpty(v) || v == key) ? f.Name : v;
    }

    /// <summary>1.2.4: the feature's name in `lang` (a discovery's key), else its generated name.</summary>
    private static string ResolveFeatureNameIn(RoomFeature f, string lang)
    {
        if (string.IsNullOrEmpty(f.FeatureKey)) return f.Name;
        string key = string.IsNullOrEmpty(f.DiscoveryId) ? f.ThemeKey + ".n" : $"discovery.{f.DiscoveryId}.name";
        string v = Loc.GetIn(lang, key);
        return (string.IsNullOrEmpty(v) || v == key) ? f.Name : v;
    }

    private string ResolveFeatureDesc(RoomFeature f)
    {
        if (string.IsNullOrEmpty(f.DiscoveryId)) return f.Description;
        string key = $"discovery.{f.DiscoveryId}.desc";
        string v = Loc.Get(key);
        return (string.IsNullOrEmpty(v) || v == key) ? f.Description : v;
    }

    // v0.62.0: the single source of truth for "what can the player actually examine here." Must
    // match ExamineFeatures' filter exactly -- a feature is hidden if already interacted with, OR
    // if it is a one-time discovery this character already found. The room-menu gates and the
    // "you notice" line all use this so the [X] Examine action never shows when pressing it would
    // do nothing (player report: [X] appeared on a room whose only feature was an already-found
    // one-time discovery, and nothing happened).
    private List<RoomFeature> ExaminableFeatures(DungeonRoom room)
    {
        if (room?.Features == null) return new List<RoomFeature>();
        var p = GetCurrentPlayer();
        return room.Features.Where(f => !f.IsInteracted && !IsFoundOneTimeDiscovery(f, p)).ToList();
    }

    private bool HasExaminableFeatures(DungeonRoom room) => ExaminableFeatures(room).Count > 0;

    private async Task ExamineFeatures(DungeonRoom room)
    {
        // v0.62.0: hide one-time Discoveries this character has already found (they don't re-trigger).
        var unexamined = ExaminableFeatures(room);
        if (unexamined.Count == 0) return;

        terminal.ClearScreen();
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.examine_what"));
        terminal.WriteLine("");

        for (int i = 0; i < unexamined.Count; i++)
        {
            terminal.SetColor("white");
            terminal.Write($"[{i + 1}] ");
            terminal.SetColor("yellow");
            terminal.Write(ResolveFeatureName(unexamined[i]));
            terminal.SetColor("gray");
            terminal.WriteLine($" ({unexamined[i].Interaction})");
            // Discoveries carry a one-line teaser to entice; show it in dark gray under the entry.
            if (!string.IsNullOrEmpty(unexamined[i].DiscoveryId))
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine($"    {ResolveFeatureDesc(unexamined[i])}");
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("0");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("ui.cancel"));
        terminal.WriteLine("");

        // v1.1.13: an invalid number (a stale one after the list renumbered) asks again instead of leaving
        int idx = await terminal.GetValidNumber(Loc.Get("ui.choice"), unexamined.Count);
        if (idx >= 1)
        {
            await InteractWithFeature(unexamined[idx - 1]);
        }
    }

    /// <summary>
    /// Interact with a specific feature using the enhanced FeatureInteractionSystem
    /// </summary>
    private async Task InteractWithFeature(RoomFeature feature)
    {
        feature.IsInteracted = true;
        var player = GetCurrentPlayer();

        // Map terrain to theme for the feature system
        var theme = currentTerrain switch
        {
            DungeonTerrain.Underground => DungeonTheme.Catacombs,
            DungeonTerrain.Mountains => DungeonTheme.FrozenDepths,
            DungeonTerrain.Desert => DungeonTheme.AncientRuins,
            DungeonTerrain.Forest => DungeonTheme.Caverns,
            DungeonTerrain.Caves => DungeonTheme.Sewers,
            _ => DungeonTheme.Catacombs
        };

        // v0.62.0: a catalog Discovery runs its own bespoke scripted beat (DiscoverySystem).
        // Everything else falls back to the legacy generic-outcome FeatureInteractionSystem.
        FeatureOutcome outcome;
        var def = string.IsNullOrEmpty(feature.DiscoveryId) ? null : DiscoveryCatalog.ById(feature.DiscoveryId);
        if (def != null)
        {
            outcome = await DiscoverySystem.Instance.RunDiscovery(def, player!, currentDungeonLevel, terminal,
                PresentTeammates(), currentFloor?.CurrentRoomId, settleInDungeon: true);
            // One-time set-pieces are recorded so they never re-trigger for this character.
            if (def.OneTime && player != null)
                player.DiscoveredFeatureIds.Add(def.Id);
        }
        else
        {
            // Legacy generic feature interaction. teammates is passed through so class-specific
            // bonuses can apply party-wide effects (e.g. Cleric/Paladin "divine presence" heal).
            outcome = await FeatureInteractionSystem.Instance.InteractWithFeature(
                feature,
                player!,
                currentDungeonLevel,
                theme,
                terminal,
                PresentTeammates(), settleInDungeon: true
            );
        }

        SplitFeatureOutcome(player!, feature, outcome);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Show the shared event before the receipts. Gold goes to grouped players,
    /// experience follows the group rules and living companions and NPCs get 75% XP.
    /// </summary>
    private void SplitFeatureOutcome(Character player, RoomFeature feature, FeatureOutcome outcome)
    {
        // Post-hoc reward split: FeatureInteractionSystem already awarded full amount to leader.
        // Reduce leader to their share and distribute to grouped players.
        //
        // Player report (Lv.52 Barbarian): feature said "+12,000g" but only a
        // small portion landed in the player's wallet. Root cause: the original
        // code split gold across ALL alive teammates (companions, NPC mercs,
        // echoes, pets, royal bodyguards). Those have their own Gold field
        // separate from the player -- giving them gold "vanished" from the
        // player's pocket. Only IsGroupedPlayer (real human co-op players)
        // hold separate wallets that should share the loot. Companions and
        // NPCs are extensions of the player's party, not independent recipients.
        // Fix: filter the gold-split list to grouped players only, mirroring
        // ShareEventRewardsWithGroup's pattern. XP still splits to NPC mates
        // at 0.75x (gives them progression). 1.3.5: a living companion takes the
        // same 0.75x, paid to its own Companion record with its level up check.
        var party = PresentTeammates();
        party.RemoveAll(t => !t.IsAlive);
        if (!party.Any(t => t.IsGroupedPlayer))
            foreach (string line in outcome.SoloGoldLines) UIHelper.WriteRow(terminal, line, "bright_yellow");
        if (party.Count == 0)
        {
            FinishExplorationXP(player, outcome.ExperienceGained);
            return;
        }

        string examiner = player.Name2 ?? "";
        BroadcastDungeonEvent(lang => FeatureExamineBroadcast(lang, examiner, feature,
            outcome.LoreDiscovered, outcome.DamageTaken, outcome.OceanInsightGained, outcome.LoreLines),
            outcome.IsBattleRecord ? recipient => outcome.RememberRecord(recipient.Story, feature) : null);

        if (outcome.GoldGained > 0 || outcome.ExperienceGained > 0)
        {
            var groupedPlayers = party.Where(t => t.IsGroupedPlayer).ToList();
            int totalGoldRecipients = 1 + groupedPlayers.Count;
            long goldPerMember = outcome.GoldGained > 0 ? outcome.GoldGained / totalGoldRecipients : 0;

            // Split gold ONLY with grouped players (real human co-op).
            // Companions and NPCs do not receive a share -- they share the
            // player's loot pool conceptually, so the player keeps it all
            // when only companions are present.
            if (outcome.GoldGained > 0 && groupedPlayers.Count > 0)
            {
                player!.Gold -= (outcome.GoldGained - goldPerMember);
                foreach (var t in groupedPlayers)
                    t.Gold += goldPerMember;
                UIHelper.WriteRow(terminal, Loc.Get("dungeon.shared_find", outcome.GoldGained, goldPerMember), "bright_yellow");
            }

            // Split XP and send personalized reward notifications
            int highestLevel = Math.Max(player!.Level, party.Max(t => t.Level));
            foreach (var t in party)
            {
                if (t.IsGroupedPlayer)
                {
                    long xpShare = 0;
                    if (outcome.ExperienceGained > 0)
                    {
                        float mult = GroupSystem.GetGroupXPMultiplier(t.Level, highestLevel);
                        xpShare = (long)(outcome.ExperienceGained * mult);
                        t.Experience += xpShare; // hq-training: out (room feature, not combat)
                    }

                    // Notify grouped player of their share (gold, XP, or both)
                    var session = GroupSystem.GetSession(t.GroupPlayerUsername ?? "");
                    string shareLang = session?.Context?.Language ?? "en";
                    var parts = new System.Collections.Generic.List<string>();
                    if (goldPerMember > 0) parts.Add(Loc.GetIn(shareLang, "feature.reward_gold_plus", $"{goldPerMember:N0}"));
                    if (xpShare > 0) parts.Add(Loc.GetIn(shareLang, "feature.plus_xp", $"{xpShare:N0}"));
                    if (parts.Count > 0)
                    {
                        session?.EnqueueMessage(
                            $"\u001b[1;32m  ═══ {Loc.GetIn(shareLang, "dungeon.feature_your_share", ResolveFeatureNameIn(feature, shareLang))} ═══\u001b[0m\n" +
                            $"\u001b[33m  {string.Join("  ", parts)}\u001b[0m");
                    }
                    FinishExplorationXP(t, xpShare);
                }
                else if (t.IsCompanion && !t.IsEcho)
                {
                    // 1.3.5: the NPC teammate's share, on the Companion's own record (the wrapper's Experience is not it).
                    if (outcome.ExperienceGained > 0)
                        CompanionSystem.Instance?.AwardSpecificCompanionXP(t.DisplayName, (long)(outcome.ExperienceGained * 0.75), terminal);
                }
                else if (!t.IsCompanion && !t.IsEcho)
                {
                    if (outcome.ExperienceGained > 0)
                        t.Experience += (long)(outcome.ExperienceGained * 0.75); // hq-training: out (room feature, NPC teammate share)
                }
            }

            if (outcome.ExperienceGained > 0)
                CompanionSystem.Instance?.SyncCompanionLevelToWrappers(party);
            FinishExplorationXP(player, outcome.ExperienceGained);
        }
    }

    /// <summary>
    /// 1.2.4: what the group sees when the leader examines a feature, in the follower's language.
    /// </summary>
    internal static string FeatureExamineBroadcast(string lang, string examiner, RoomFeature feature,
        bool lore, long damage, bool insight, IReadOnlyList<string>? loreLines = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"\u001b[96m  {Loc.GetIn(lang, "dungeon.examine_bc_examines", examiner, ResolveFeatureNameIn(feature, lang))}\u001b[0m");
        if (loreLines is { Count: > 0 })
        {
            if (feature.ThemeKey == "dg.feat.cav.1")
                sb.AppendLine($"\u001b[36m  {Loc.GetIn(lang, "dungeon.examine_crystal_writing")}\u001b[0m");
            foreach (string line in loreLines)
                foreach (string row in UIHelper.MessageRows("  " + FeatureInteractionSystem.ResolveLoreLineIn(lang, line)))
                    sb.AppendLine($"\u001b[35m{row}\u001b[0m");
        }
        else if (lore)
            sb.AppendLine($"\u001b[35m  {Loc.GetIn(lang, "dungeon.examine_bc_lore")}\u001b[0m");
        if (damage > 0)
            sb.AppendLine($"\u001b[31m  {Loc.GetIn(lang, "dungeon.examine_bc_damage", examiner, damage)}\u001b[0m");
        if (insight)
            sb.AppendLine($"\u001b[36m  {Loc.GetIn(lang, "dungeon.examine_bc_insight")}\u001b[0m");
        return sb.ToString();
    }

    // Floors that require full clear before leaving
    private static readonly int[] SealFloors = { 15, 30, 45, 60, 80, 99 };
    private static readonly int[] SecretBossFloors = { 25, 50, 75, 99 };

    // Old God boss floors. Public so other systems (MagicShop reset scroll,
    // SettlementSystem, AlignmentSystem) can reference the single canonical
    // list rather than duplicating literals -- v0.60.8 cleanup.
    public static readonly int[] OldGodFloors = { 25, 40, 55, 70, 85, 95, 100 };

    // Combined list of all special floors for easy lookup (includes Old God floors)
    private static readonly int[] AllSpecialFloors = { 15, 25, 30, 40, 45, 50, 55, 60, 70, 75, 80, 85, 95, 99, 100 };

    // Rate-limit dungeon respawn broadcasts to one per 30 minutes
    private static DateTime _lastDungeonRespawnBroadcast = DateTime.MinValue;
    private static readonly object _respawnBroadcastLock = new();
    // 1.2.3: Loc keys, looked up when the message is sent (a static array would freeze one language).
    private static readonly string[] DungeonRespawnMessages = {
        "dungeon.respawn_news_1",
        "dungeon.respawn_news_2",
        "dungeon.respawn_news_3",
        "dungeon.respawn_news_4",
        "dungeon.respawn_news_5",
        "dungeon.respawn_news_6",
        "dungeon.respawn_news_7",
        "dungeon.respawn_news_8",
        "dungeon.respawn_news_9",
        "dungeon.respawn_news_10",
        "dungeon.respawn_news_11",
        "dungeon.respawn_news_12",
    };

    /// <summary>
    /// Broadcast a random dungeon respawn flavor message to all players (rate-limited)
    /// </summary>
    private static void BroadcastDungeonRespawn()
    {
        lock (_respawnBroadcastLock)
        {
            if ((DateTime.Now - _lastDungeonRespawnBroadcast).TotalMinutes < 30)
                return;
            _lastDungeonRespawnBroadcast = DateTime.Now;
        }
        var msg = Loc.Get(DungeonRespawnMessages[Random.Shared.Next(DungeonRespawnMessages.Length)]);
        try { NewsSystem.Instance?.Newsy(msg); } catch (Exception ex) { DebugLogger.Instance.LogError("DUNGEON", $"[BroadcastDungeonRespawn] Failed to broadcast respawn message: {ex.Message}"); }
    }

    /// <summary>
    /// Check if a floor has an Old God boss encounter
    /// </summary>
    private static bool IsOldGodFloor(int floorLevel)
    {
        return OldGodFloors.Contains(floorLevel);
    }

    /// <summary>
    /// Get the Old God type for a specific floor level
    /// </summary>
    private static OldGodType? GetOldGodForFloor(int floorLevel)
    {
        return floorLevel switch
        {
            25 => OldGodType.Maelketh,
            40 => OldGodType.Veloura,
            55 => OldGodType.Thorgrim,
            70 => OldGodType.Noctura,
            85 => OldGodType.Aurelion,
            95 => OldGodType.Terravok,
            100 => OldGodType.Manwe,
            _ => null
        };
    }

    /// <summary>
    /// Result of floor generation/restoration
    /// </summary>
    private struct FloorGenerationResult
    {
        public DungeonFloor Floor;
        public bool WasRestored;  // True if floor was restored from save
        public bool DidRespawn;   // True if monsters respawned
        public bool RestedOnThisFloor; // v1.1.12: the floor's one rest is already spent
    }

    /// <summary>
    /// v1.1.12: spend the floor's one rest, in memory and in the floor's saved state,
    /// so a logout and login on the same floor does not give a second rest.
    /// </summary>
    private void MarkRestedOnThisFloor(Character? player)
    {
        hasCampedThisFloor = true;
        if (player?.DungeonFloorStates != null && player.DungeonFloorStates.TryGetValue(currentDungeonLevel, out var floorState))
            floorState.RestedOnThisFloor = true;
    }

    /// <summary>
    /// Generate a new floor or restore from saved state with respawn logic
    /// - If no saved state: generate fresh floor
    /// - If saved state exists and <24h: restore exactly as saved
    /// - If saved state exists and >24h: restore but respawn monsters (keep treasure looted)
    /// - Boss/seal floors: never respawn once cleared
    /// </summary>
    private FloorGenerationResult GenerateOrRestoreFloor(Character player, int floorLevel)
    {
        // Check if we have saved state for this floor
        if (player.DungeonFloorStates.TryGetValue(floorLevel, out var savedState))
        {
            // Generate fresh floor structure (layout is deterministic per level)
            var floor = DungeonGenerator.GenerateFloor(floorLevel);

            bool shouldRespawn = savedState.ShouldRespawn();

            // v1.1.12: a respawned floor is fresh, so its rest is available again.
            if (shouldRespawn)
            {
                savedState.RestedOnThisFloor = false;
                if (!IsOldGodFloor(floorLevel)) savedState.BossDefeated = false;
            }

            // Restore room states
            foreach (var room in floor.Rooms)
            {
                if (savedState.RoomStates.TryGetValue(room.Id, out var roomState))
                {
                    room.IsExplored = roomState.IsExplored;

                    // A floor change, language switch or reconnect is not a fresh visit.
                    // Clear spent entries only on the existing floor reset. One-time
                    // discoveries still have their separate character record.
                    if (shouldRespawn)
                        roomState.ExaminedFeatures = null;
                    else if (roomState.ExaminedFeatures is { Count: > 0 } examined)
                        foreach (var feature in room.Features)
                            feature.IsInteracted = examined.Contains(feature.FeatureKey);

                    // Monster clear status resets on respawn (unless permanent).
                    // v0.57.10 (Lumina report — "25/25 explored, 24/25 cleared,
                    // no known destinations"): only respawn rooms that actually
                    // had monsters. Rooms with HasMonsters=false (settlements,
                    // meditation chambers, puzzle rooms, riddle gates, trap
                    // gauntlets, memory fragments, lore libraries, treasure
                    // chests) have nothing to re-clear — their IsCleared comes
                    // from auto-clear on entry, not from combat. If we blank
                    // IsCleared on them too, they sit at IsExplored=true /
                    // IsCleared=false / HasMonsters=false forever unless the
                    // player physically re-enters, and the nav guide's
                    // uncleared filter (which requires HasMonsters) silently
                    // hides them. Player sees "N-1 / N cleared" with no way
                    // to find the missing room.
                    //
                    // Net effect: respawn now only resets IsCleared on
                    // monster rooms. No-monster rooms stay cleared across
                    // respawns, matching the actual gameplay meaning.
                    // The entry prompt precedes the first live-floor save. Keep the reset
                    // in the character snapshot too if the player disconnects at that prompt.
                    if (shouldRespawn && room.HasMonsters)
                        roomState.IsCleared = false;
                    room.IsCleared = roomState.IsCleared;

                    // These are permanent - never respawn
                    room.TreasureLooted = roomState.TreasureLooted;
                    room.TrapTriggered = roomState.TrapTriggered;
                    room.EventCompleted = roomState.EventCompleted;
                    room.PuzzleSolved = roomState.PuzzleSolved;
                    room.RiddleAnswered = roomState.RiddleAnswered;
                    room.LoreCollected = roomState.LoreCollected;
                    room.InsightGranted = roomState.InsightGranted;
                    room.MemoryTriggered = roomState.MemoryTriggered;
                    room.SecretBossDefeated = roomState.SecretBossDefeated;

                    // v0.57.10 self-heal: saves from pre-v0.57.10 may already
                    // have the bad state (IsExplored=true, IsCleared=false,
                    // HasMonsters=false) from a previous respawn. Those rooms
                    // should be cleared — they have nothing to re-clear. Patch
                    // them here on load so Lumina's floor 95 (and every other
                    // floor with the phantom uncleared room) heals itself
                    // without needing manual intervention.
                    if (room.IsExplored && !room.IsCleared && !room.HasMonsters)
                    {
                        room.IsCleared = true;
                    }
                }

                // CRITICAL: Boss rooms should NEVER be marked cleared unless the actual boss
                // was defeated. This prevents bugs where save corruption, non-deterministic
                // generation, or defeating non-boss-room monsters with IsBoss=true incorrectly
                // marks the boss room as cleared.
                if (room.IsBossRoom)
                {
                    if (IsOldGodFloor(floorLevel))
                    {
                        // Old God floors: Check if the god was actually resolved
                        var godType = GetOldGodForFloor(floorLevel);
                        if (godType != null)
                        {
                            var story = StoryProgressionSystem.Instance;
                            bool godResolved = story.OldGodStates.TryGetValue(godType.Value, out var state) &&
                                (state.Status == GodStatus.Defeated ||
                                 state.Status == GodStatus.Saved ||
                                 state.Status == GodStatus.Allied ||
                                 state.Status == GodStatus.Awakened ||
                                 state.Status == GodStatus.Consumed);

                            if (!godResolved)
                            {
                                // Force boss room to be uncleared if Old God wasn't resolved
                                room.IsCleared = false;
                            }
                        }
                    }
                    else
                    {
                        // Non-Old-God floors: Boss room should ONLY be cleared if we have proof
                        // that the actual boss room boss was defeated (BossDefeated flag).
                        // This prevents any false clears from mini-bosses or save corruption.
                        if (!savedState.BossDefeated) room.IsCleared = false;
                        floor.BossDefeated = room.IsCleared;
                    }
                }
            }

            // Restore current room position
            if (!string.IsNullOrEmpty(savedState.CurrentRoomId))
            {
                floor.CurrentRoomId = savedState.CurrentRoomId;
            }

            ClearSettledGodRoom(floor, floorLevel);

            // Update visit time
            savedState.LastVisitedAt = DateTime.Now;

            return new FloorGenerationResult
            {
                Floor = floor,
                WasRestored = true,
                DidRespawn = shouldRespawn && !savedState.IsPermanentlyClear,
                RestedOnThisFloor = savedState.RestedOnThisFloor
            };
        }

        // No saved state - generate fresh floor
        var newFloor = DungeonGenerator.GenerateFloor(floorLevel);
        ClearSettledGodRoom(newFloor, floorLevel);

        // Create initial floor state
        bool isSpecialFloor = SealFloors.Contains(floorLevel) || SecretBossFloors.Contains(floorLevel);
        player.DungeonFloorStates[floorLevel] = new DungeonFloorState
        {
            FloorLevel = floorLevel,
            LastVisitedAt = DateTime.Now,
            IsPermanentlyClear = false, // Will be set true when cleared if special floor
            RoomStates = new Dictionary<string, DungeonRoomState>()
        };

        return new FloorGenerationResult
        {
            Floor = newFloor,
            WasRestored = false,
            DidRespawn = false
        };
    }

    /// <summary>
    /// Save current floor state to player's persistent data
    /// Called when leaving dungeon or changing floors
    /// 1.2.8: the copy step (CopyFloorState) and the clear step (RecordFloorClear), so a save
    /// can copy the floor without the clear step's quest notice.
    /// </summary>
    private void SaveFloorState(Character player)
    {
        var floorState = CopyFloorState(player);
        if (floorState == null) return;
        RecordFloorClear(floorState, currentDungeonLevel);
    }

    /// <summary>
    /// 1.2.8: before a save serializes DungeonFloorStates, copy the floor the player is standing
    /// on into it (the copy step only: no clear flags, no OnDungeonFloorCleared). Without this a
    /// save taken mid-floor (the disconnect save above all) wrote no room progress for the
    /// current floor, and the reload rebuilt it fresh. Runs only when this session's location is
    /// the dungeon, its floor is live (floorActiveForSave) and the saved character is the one in
    /// it. Never throws: a failed copy must not stop the save.
    /// </summary>
    internal static void FlushActiveFloorForSave(Character player)
    {
        try
        {
            if (player == null) return;
            var manager = LocationManager.Existing;
            if (manager == null || manager.GetCurrentLocation() != GameLocation.Dungeons) return;
            if (manager.GetLocation(GameLocation.Dungeons) is not DungeonLocation dungeon) return;
            dungeon.FlushFloorForSave(player);
        }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogWarning("SAVE", $"Dungeon floor copy before save failed: {ex.Message}");
        }
    }

    private void FlushFloorForSave(Character player)
    {
        if (!floorActiveForSave || currentFloor == null || currentFloor.Level != currentDungeonLevel) return;
        if (!ReferenceEquals(player, currentPlayer)) return;
        CopyFloorState(player);
    }

    /// <summary>1.2.8: the copy step of SaveFloorState: visit time, current room and room states.</summary>
    private DungeonFloorState? CopyFloorState(Character player)
    {
        if (currentFloor == null || player == null) return null;

        var floorLevel = currentDungeonLevel;

        // Get or create floor state
        if (!player.DungeonFloorStates.TryGetValue(floorLevel, out var floorState))
        {
            floorState = new DungeonFloorState { FloorLevel = floorLevel };
            player.DungeonFloorStates[floorLevel] = floorState;
        }

        floorState.LastVisitedAt = DateTime.Now;
        floorState.CurrentRoomId = currentFloor.CurrentRoomId;

        // Save room states
        floorState.RoomStates.Clear();
        foreach (var room in currentFloor.Rooms)
        {
            List<string>? examined = null;
            foreach (var feature in room.Features)
                if (feature.IsInteracted && feature.FeatureKey is { Length: > 0 } key)
                    (examined ??= new()).Add(key);

            floorState.RoomStates[room.Id] = new DungeonRoomState
            {
                RoomId = room.Id,
                IsExplored = room.IsExplored,
                IsCleared = room.IsCleared,
                TreasureLooted = room.TreasureLooted,
                TrapTriggered = room.TrapTriggered,
                EventCompleted = room.EventCompleted,
                PuzzleSolved = room.PuzzleSolved,
                RiddleAnswered = room.RiddleAnswered,
                LoreCollected = room.LoreCollected,
                InsightGranted = room.InsightGranted,
                MemoryTriggered = room.MemoryTriggered,
                SecretBossDefeated = room.SecretBossDefeated,
                ExaminedFeatures = examined
            };
        }
        return floorState;
    }

    private static bool AllMonsterRoomsCleared(DungeonFloor floor) =>
        floor.Rooms.All(r => !r.HasMonsters || r.IsCleared);

    // Update the Journal before the victory save. The stairs still award the
    // one-time completion bonus.
    internal void RecordRoomVictory(Character player, DungeonFloor floor, int level, DungeonRoom room, int killed)
    {
        room.IsCleared = true;
        floor.MonstersKilled += killed;
        if (room.IsBossRoom)
        {
            floor.BossDefeated = true;
            if (player.DungeonFloorStates.TryGetValue(level, out var state))
                state.BossDefeated = true;
        }

        if (!AllSpecialFloors.Contains(level) && AllMonsterRoomsCleared(floor))
            QuestSystem.OnLastMonsterRoomWon(player, level);
    }

    /// <summary>1.2.8: the clear step of SaveFloorState: the cleared flags and the quest notice.</summary>
    private void RecordFloorClear(DungeonFloorState floorState, int floorLevel)
    {
        // Check if floor is now fully cleared
        bool isNowCleared = IsFloorCleared();
        if (isNowCleared)
        {
            if (!floorState.EverCleared)
            {
                floorState.EverCleared = true;

                // Special floors stay permanently cleared
                if (SealFloors.Contains(floorLevel) || SecretBossFloors.Contains(floorLevel))
                {
                    floorState.IsPermanentlyClear = true;
                }
            }

            floorState.LastClearedAt = DateTime.Now;

            // Always notify quest system — player may have taken the quest after first clear
            var questPlayer = GetCurrentPlayer();
            if (questPlayer != null)
            {
                QuestSystem.OnDungeonFloorCleared(questPlayer, floorLevel);
            }
        }
    }

    /// <summary>
    /// Old God floors can be entered but block further travel. Old saves recorded
    /// successful encounters in ClearedSpecialFloors before tracking each god.
    /// Seal floors do not restrict travel.
    /// </summary>
    private static bool OldGodBlocksTravel(Character? player, int floor) =>
        GetOldGodForFloor(floor) is { } god && !StoryProgressionSystem.Instance.IsGodResolved(god)
            && player?.ClearedSpecialFloors.Contains(floor) != true;

    // Gods and seals use story outcomes instead of room victories. A floor
    // that stays cleared can report completion simply by leaving it again.
    internal static bool CanAssignFloorClear(Character player, int floor) =>
        !OldGodFloors.Contains(floor) && !SealFloors.Contains(floor) &&
        !player.ClearedSpecialFloors.Contains(floor) &&
        !(player.DungeonFloorStates.TryGetValue(floor, out var state) && state.IsPermanentlyClear);

    internal static int GetMaxAccessibleFloor(Character? player, int requestedFloor)
    {
        if (player == null) return requestedFloor;

        foreach (int floor in OldGodFloors.OrderBy(f => f))
            if (floor < requestedFloor && OldGodBlocksTravel(player, floor))
                return floor;

        return requestedFloor;
    }

    /// <summary>
    /// Migration helper: Sync collected seals with ClearedSpecialFloors
    /// This fixes saves where seals were collected before the floor tracking fix
    /// </summary>
    private void SyncCollectedSealsWithClearedFloors(Character player)
    {
        var story = StoryProgressionSystem.Instance;
        var sealSystem = SevenSealsSystem.Instance;

        // Check each collected seal and ensure its floor is in ClearedSpecialFloors
        foreach (var sealType in story.CollectedSeals)
        {
            var sealData = sealSystem.GetSeal(sealType);
            if (sealData != null && sealData.DungeonFloor > 0)
            {
                if (!player.ClearedSpecialFloors.Contains(sealData.DungeonFloor))
                {
                    player.ClearedSpecialFloors.Add(sealData.DungeonFloor);
                }
            }
        }
    }

    /// <summary>
    /// Check if current floor is fully cleared
    /// For Old God floors: check if the god has been defeated/resolved
    /// For Seal floors: check if seal has been collected
    /// For other special floors: check if all monster rooms are cleared
    /// </summary>
    private bool IsFloorCleared()
    {
        if (currentFloor == null) return true;

        // Encounter rewards require the story outcome, even for a legacy travel unlock.
        if (GetOldGodForFloor(currentDungeonLevel) is { } god)
            return StoryProgressionSystem.Instance.IsGodResolved(god);

        // Seal floors - check if the seal has been collected
        if (SealFloors.Contains(currentDungeonLevel))
        {
            var player = GetCurrentPlayer();
            if (player != null)
            {
                // Check if player has collected this seal
                return player.ClearedSpecialFloors.Contains(currentDungeonLevel);
            }
        }

        // Default: all monster rooms must be cleared
        return AllMonsterRoomsCleared(currentFloor);
    }

    private void ShowTravelGate(int floor)
    {
        var god = GetOldGodForFloor(floor);
        var name = god.HasValue
            ? Loc.Get($"dungeon.god_name_{god.Value.ToString().ToLowerInvariant()}")
            : Loc.Get("dungeon.an_old_god");
        UIHelper.WriteRow(terminal, Loc.Get("dungeon.must_defeat_god_floor", name, floor), "yellow");
        if (god == OldGodType.Aurelion)
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.aurelion_at_temple_hint"), "cyan");
    }

    /// <summary>
    /// Award bonus XP and gold for fully clearing a floor
    /// Only awards bonus on FIRST clear - respawned floors don't give bonus again
    /// </summary>
    private async Task AwardFloorCompletionBonus(Character player, int floorLevel)
    {
        // Check if the completion bonus has already been paid out for this floor
        // Note: EverCleared can be set by seal collection before the bonus is awarded,
        // so we use a separate CompletionBonusAwarded flag to track payout.
        if (player.DungeonFloorStates.TryGetValue(floorLevel, out var floorState) && floorState.CompletionBonusAwarded)
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.floor_recleared"), "gray");
            terminal.WriteLine(Loc.Get("dungeon.first_clear_only"), "darkgray");
            terminal.WriteLine("");
            await Pacing.Wait(1500);
            return;
        }

        // Base bonus scales with floor level
        int baseXP = (int)(50 * Math.Pow(floorLevel, 1.2));
        int baseGold = (int)(25 * Math.Pow(floorLevel, 1.15));

        // Boss/seal floors give 3x bonus
        bool isSpecialFloor = SealFloors.Contains(floorLevel) || SecretBossFloors.Contains(floorLevel);
        float multiplier = isSpecialFloor ? 3.0f : 1.0f;

        int xpBonus = (int)(baseXP * multiplier);
        int goldBonus = (int)(baseGold * multiplier);

        // Award the bonus
        var (clearXP, clearGold) = AwardDungeonReward(xpBonus, goldBonus, "dungeon.reward_src_floor_cleared");

        // Display the bonus
        terminal.WriteLine("");
        if (isSpecialFloor)
        {
            WriteBoxHeader(Loc.Get("dungeon.floor_conquered"), "bright_yellow", 38);
            terminal.WriteLine(Loc.Get("dungeon.proven_sacred_floor"), "bright_magenta");
        }
        else
        {
            WriteSectionHeader(Loc.Get("dungeon.section_floor_cleared"), "bright_green");
            terminal.WriteLine(Loc.Get("dungeon.vanquished_all_foes"), "green");
        }
        if (teammates.Count > 0)
        {
            terminal.WriteLine(Loc.Get("dungeon.bonus_xp_share", $"{xpBonus:N0}", $"{clearXP:N0}"), "bright_cyan");
            terminal.WriteLine(Loc.Get("dungeon.bonus_gold_share", $"{goldBonus:N0}", $"{clearGold:N0}"), "bright_yellow");
            BroadcastDungeonEvent(lang => $"\u001b[1;33m  ═══ {Loc.GetIn(lang, "dungeon.section_floor_cleared")} ═══\u001b[0m");
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.bonus_xp", $"{xpBonus:N0}"), "bright_cyan");
            terminal.WriteLine(Loc.Get("dungeon.bonus_gold", $"{goldBonus:N0}"), "bright_yellow");
        }
        terminal.WriteLine("");

        // Mark special floors as cleared in persistent player data
        if (isSpecialFloor)
        {
            player.ClearedSpecialFloors.Add(floorLevel);
        }

        // Mark the completion bonus as paid so we don't award it again on re-clears
        if (!player.DungeonFloorStates.TryGetValue(floorLevel, out var bonusFloorState))
        {
            bonusFloorState = new DungeonFloorState { FloorLevel = floorLevel };
            player.DungeonFloorStates[floorLevel] = bonusFloorState;
        }
        bonusFloorState.CompletionBonusAwarded = true;

        await Pacing.Wait(2500);
    }

    // Joining and changing floors share the roster lock. A new follower either
    // travels from the old floor or starts on the new one, never both.
    internal bool TryJoinParty(Character player, TerminalEmulator term, PlayerSession session, PlayerSession leader)
    {
        lock (teammates)
        {
            if (teammates.Count >= 4 || teammates.Contains(player)) return false;
            player.StampMetaStatMultiplier();
            AwakeningBonus.Stamp(player);
            player.RemoteTerminal = term;
            player.GroupPlayerUsername = session.Username;
            player.CombatInputChannel = Channel.CreateBounded<string>(1);
            session.IsGroupFollower = true;
            session.GroupLeaderSession = leader;
            teammates.Add(player);
            RecordTravel(player, beginVisit: true);
            return true;
        }
    }

    // The personal resume floor, map, Seals and god choices still belong to
    // the leader. Only the travel record and floor objectives are shared.
    private void RecordTravel(Character traveler, bool beginVisit = false)
    {
        QuestSystem.OnDungeonFloorReached(traveler, currentDungeonLevel, beginVisit);
        traveler.Statistics?.RecordDungeonLevel(currentDungeonLevel);
    }

    private void RecordPartyArrival(Character? leader)
    {
        if (leader == null) return;
        RecordTravel(leader);
        var username = SessionContext.Current?.Username;
        var group = username == null ? null : GroupSystem.Instance?.GetGroupFor(username);
        if (group == null || !group.IsLeader(username!) || !group.IsInDungeon) return;
        group.CurrentFloor = currentDungeonLevel;
        foreach (var member in teammates)
        {
            if (member == null || !member.IsGroupedPlayer || !member.IsAlive || member.IsNPC ||
                member.IsWaiting || member.PendingGroupDeath != null || member.PendingMentalRescue ||
                member.GroupPlayerUsername is not { } id || ReferenceEquals(member, leader)) continue;
            var session = GroupSystem.GetSession(id);
            if (session?.IsGroupFollower != true || session.Context?.Terminal != member.RemoteTerminal ||
                GroupSystem.Instance?.GetGroupFor(id) != group) continue;
            RecordTravel(member);
        }
    }

    /// <summary>
    /// Descend to the next floor
    /// </summary>
    private async Task DescendStairs()
    {
        var player = GetCurrentPlayer();
        var playerLevel = player?.Level ?? 1;
        int maxAccessible = Math.Min(maxDungeonLevel, playerLevel + GetFloorReachAllowance(playerLevel));

        // The stairs and level picker share the same travel rule.
        if (OldGodBlocksTravel(player, currentDungeonLevel))
        {
            terminal.WriteLine("", "red");
            terminal.WriteLine(Loc.Get("dungeon.presence_blocks_descent"), "bright_red");
            ShowTravelGate(currentDungeonLevel);
            terminal.WriteLine(Loc.Get("dungeon.may_ascend"), "cyan");
            await Pacing.Wait(2500);
            return;
        }

        // Check level restriction (player level + 10)
        if (currentDungeonLevel >= maxAccessible)
        {
            terminal.WriteLine(Loc.Get("dungeon.cannot_venture_deeper", maxAccessible), "yellow");
            terminal.WriteLine(Loc.Get("dungeon.level_up_hint"), "gray");
            await Pacing.Wait(2000);
            return;
        }

        if (currentDungeonLevel >= maxDungeonLevel)
        {
            terminal.WriteLine(Loc.Get("dungeon.deepest_level"), "red");
            terminal.WriteLine(Loc.Get("dungeon.nowhere_descend"), "yellow");
            await Pacing.Wait(2000);
            return;
        }

        // v1.1.15: Mental at the stairs (Breaking asks twice)
        if (!await ConfirmMentalDescent(player))
            return;

        // v1.1.3 (council ruling 5): the floor guard. An ally eleven or more levels below the
        // player gets a warning and the offer of Cautious; nothing is switched silently.
        if (player != null)
        {
            List<Character> behind;
            lock (teammates) { behind = teammates.Where(t => t != null && t.IsAlive && TeammateStances.TakesOrders(t) && IsOutleveled(player, t)).ToList(); }
            foreach (var t in behind)
            {
                if (TeammateStances.Get(player, t) == TeammateStance.Cautious) continue;
                terminal.WriteLine("");
                terminal.WriteLine($"  {Loc.Get("dungeon.ally_outleveled_warning", t.DisplayName, player.Level - t.Level)}", "yellow");
                if (_declinedCautious.Contains(TeammateStances.KeyFor(t))) continue; // warned, asked once this visit
                // v1.1.15: yesno-convert-a, strict (Y/N)
                if (!await terminal.AskYesNoAsync(Loc.Get("dungeon.offer_cautious_prompt", t.DisplayName))) { _declinedCautious.Add(TeammateStances.KeyFor(t)); continue; }
                TeammateStances.Set(player, TeammateStances.KeyFor(t), TeammateStance.Cautious);
                terminal.WriteLine(Loc.Get("dungeon.stance_set", t.DisplayName, Loc.Get(TeammateStances.NameKey(TeammateStance.Cautious))), "bright_green");
                try { await SaveSystem.Instance.AutoSave(player); } catch { /* best-effort */ }
            }
        }

        // Award floor completion bonus if fully cleared (optional for non-boss floors)
        if (IsFloorCleared() && player != null)
        {
            await AwardFloorCompletionBonus(player, currentDungeonLevel);
        }

        // Save current floor state before leaving
        if (player != null)
        {
            SaveFloorState(player);
        }

        // Dungeon descent broadcast removed — too spammy with multiple players online.

        // Screen reader mode: skip ClearScreen to avoid double separators.
        // Transition text flows naturally; DisplayLocation adds one clean separator.
        if (!GameConfig.ScreenReaderMode)
            terminal.ClearScreen();
        terminal.SetColor("blue");
        terminal.WriteLine(Loc.Get("dungeon.descend_stairs"));
        terminal.WriteLine(Loc.Get("dungeon.darkness_deeper"));
        terminal.WriteLine(Loc.Get("dungeon.air_colder"));
        await Pacing.Wait(2000);

        // Generate or restore the next floor
        int nextLevel = currentDungeonLevel + 1;
        var floorResult = GenerateOrRestoreFloor(player, nextLevel);
        currentFloor = floorResult.Floor;
        _cameFrom = null;
        lock (teammates)
        {
            currentDungeonLevel = nextLevel;
            RecordPartyArrival(player);
            player?.Statistics?.RecordFloorExplored();
        }
        if (player != null) { player.CurrentLocation = $"Dungeon Floor {currentDungeonLevel}"; player.LastDungeonFloor = currentDungeonLevel; }
        EndAllWaits();   // 1.3.8 H: the stairs end every wait
        roomsExploredThisFloor = floorResult.WasRestored ? currentFloor.Rooms.Count(r => r.IsExplored) : 0;
        hasCampedThisFloor = floorResult.RestedOnThisFloor; // v1.1.12
        consecutiveMonsterRooms = 0;

        // Start in entrance room (or restored position)
        if (!floorResult.WasRestored || string.IsNullOrEmpty(currentFloor.CurrentRoomId))
        {
            currentFloor.CurrentRoomId = currentFloor.EntranceRoomId;
            var entranceRoom = currentFloor.GetCurrentRoom();
            if (entranceRoom != null)
            {
                entranceRoom.IsExplored = true;
                roomsExploredThisFloor++;
                // Auto-clear rooms without monsters
                if (!entranceRoom.HasMonsters)
                {
                    entranceRoom.IsCleared = true;
                }
            }
        }

        terminal.SetColor(GetThemeColor(currentFloor.Theme));
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.arrive_at_level", currentDungeonLevel));
        terminal.WriteLine(Loc.Get("dungeon.theme_display", currentFloor.Theme));
        BroadcastDungeonEvent(lang => $"\u001b[34m  {Loc.GetIn(lang, "dungeon.bc_descends", currentDungeonLevel, GetThemeShortNameIn(currentFloor.Theme, lang))}\u001b[0m");

        // Show followers the entrance room on the new floor
        var newFloorRoom = currentFloor.GetRoom(currentFloor.CurrentRoomId);
        if (newFloorRoom != null) PushRoomToFollowers(newFloorRoom);

        // Show restoration status
        if (floorResult.WasRestored && !floorResult.DidRespawn)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("dungeon.continuing_where_left_off"));
        }
        else if (floorResult.DidRespawn)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.new_creatures_emerged"));
            BroadcastDungeonRespawn();
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(GetFloorFlavorText(currentFloor.Theme));

        // Check for story events (seals, narrative moments) on this new floor
        await CheckFloorStoryEvents(player, terminal);

        await Pacing.Wait(2500);
        RequestRedisplay();
    }

    private bool sawMelodiaAtCamp;

    // The necklace may have come from any drop. The reflection needs only the worn amulet.
    internal string? MelodiaAtCamp(IEnumerable<Character> party)
    {
        static bool Warding(Equipment? item) => item is { IsIdentified: true } &&
            (item.Family == "Amulet of Warding" || item.Name == "Amulet of Warding");

        if (sawMelodiaAtCamp || !party.Any(m => m is { IsCompanion: true, CompanionId: CompanionId.Melodia, IsAlive: true } &&
            (Warding(m.GetEquipment(EquipmentSlot.Neck)) || Warding(m.GetEquipment(EquipmentSlot.Neck2)))))
            return null;
        sawMelodiaAtCamp = true;
        return Loc.Get("dungeon.tales_camp_light");
    }

    /// <summary>
    /// Rest in a cleared room (once per floor)
    /// </summary>
    private async Task RestInRoom()
    {
        var player = GetCurrentPlayer();

        if (!GameConfig.ScreenReaderMode)
            terminal.ClearScreen();
        terminal.SetColor("green");
        terminal.WriteLine(Loc.Get("dungeon.make_camp"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        player.OnRest();   // 1.2.0: a rest ends the rest buffs

        // Blood Price rest penalty — dark memories reduce rest effectiveness
        float restEfficiency = 1.0f;
        if (player.MurderWeight >= 6f) restEfficiency = 0.50f;
        else if (player.MurderWeight >= 3f) restEfficiency = 0.75f;

        var (healAmount, manaAmount, staminaAmount) = DungeonRecovery.Rest(player, sanctuary: false, efficiency: restEfficiency);

        terminal.WriteLine(Loc.Get("dungeon.recover_hp", healAmount));
        if (manaAmount > 0)
            terminal.WriteLine(Loc.Get("dungeon.recover_mana", manaAmount));
        if (staminaAmount > 0)
            terminal.WriteLine(Loc.Get("dungeon.recover_stamina", staminaAmount));

        // Heal grouped followers (+25% HP/MP/ST, no blood price penalty)
        if (teammates.Count > 0)
        {
            List<Character> teamSnap = PresentTeammates();   // 1.3.8 H: a waiting ally does not rest with you

            foreach (var mate in teamSnap)
            {
                if (mate == null || !mate.IsAlive) continue;

                var (mateHeal, mateMana, mateSta) = DungeonRecovery.Rest(mate, sanctuary: false);
                GmcpBridge.EmitVitalsToFollower(mate);   // 1.3.9: a grouped player's own client sees the rest

                if (mate.IsGroupedPlayer)
                {
                    var session = GroupSystem.GetSession(mate.GroupPlayerUsername ?? "");
                    if (session != null)
                    {
                        var lang = session.Context?.Language ?? "en";
                        var sb = new System.Text.StringBuilder();
                        sb.AppendLine($"\u001b[32m  {Loc.GetIn(lang, "dungeon.make_camp")}\u001b[0m");
                        sb.AppendLine($"\u001b[32m  {Loc.GetIn(lang, "dungeon.recover_hp", mateHeal)}\u001b[0m");
                        if (mateMana > 0)
                            sb.AppendLine($"\u001b[32m  {Loc.GetIn(lang, "dungeon.recover_mana", mateMana)}\u001b[0m");
                        if (mateSta > 0)
                            sb.AppendLine($"\u001b[32m  {Loc.GetIn(lang, "dungeon.recover_stamina", mateSta)}\u001b[0m");
                        sb.Append($"\u001b[36m  {Loc.GetIn(lang, "dungeon.hp_label")}: {mate.HP}/{mate.MaxHP}  " +
                            $"{Loc.GetIn(lang, "dungeon.mp_label")}: {mate.Mana}/{mate.MaxMana}  " +
                            $"{Loc.GetIn(lang, "stats.sta")}: {mate.CurrentCombatStamina}/{mate.MaxCombatStamina}\u001b[0m");
                        session.EnqueueMessage(sb.ToString());
                    }
                }
            }
            if (MelodiaAtCamp(teamSnap) is string light)
                UIHelper.WriteRow(terminal, light, "cyan");
        }

        if (restEfficiency < 1.0f)
        {
            terminal.SetColor("dark_red");
            terminal.WriteLine(Loc.Get("dungeon.troubled_rest"));
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine($"{Loc.Get("combat.bar_hp")}: {player.HP}/{player.MaxHP}  {Loc.Get("combat.bar_mp")}: {player.Mana}/{player.MaxMana}  {Loc.Get("combat.bar_st")}: {player.CurrentCombatStamina}/{player.MaxCombatStamina}");

        ApplyRestMentalRecovery(GameConfig.MentalDungeonCampGain);

        MarkRestedOnThisFloor(player);
        // v1.1.12: the camp and a sanctuary share one rest per floor.
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.rest_once_per_floor"));

        // Advance game time for camping (single-player only)
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            DailySystemManager.Instance.AdvanceGameTime(player, 120); // 2 hours of rest

            // Reduce fatigue from dungeon camping
            int oldFatigue = player.Fatigue;
            player.Fatigue = Math.Max(0, player.Fatigue - GameConfig.FatigueReductionDungeonRest);
            if (oldFatigue > 0 && player.Fatigue < oldFatigue)
                terminal.WriteLine(Loc.Get("dungeon.fatigue_reduced", oldFatigue - player.Fatigue), "bright_green");
        }

        // Check for nightmares in the dungeon
        var dream = UsurperRemake.Systems.DreamSystem.Instance.GetDreamForRest(player, currentDungeonLevel);
        if (dream != null)
        {
            terminal.WriteLine("");
            terminal.SetColor("dark_magenta");
            terminal.WriteLine(Loc.Get("dungeon.dream_takes_shape"));
            terminal.WriteLine("");
            await Pacing.Wait(1500);

            await ShowRestDream(dream);
        }
        else
        {
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.break_camp"));
        }

        await Pacing.Wait(2500);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Change dungeon level from overview
    /// </summary>
    /// <summary>
    /// v0.60.0 alpha balance review: scaled floor-reach allowance. The flat
    /// +10 was lenient enough that a Lv.3 player could enter Floor 13 and get
    /// one-shot by a Drake (Miyabi's death in alpha). Newbies need a tighter
    /// leash; veterans keep the +10 they had. Curve: +3 at Lv.1-5, +5 at
    /// Lv.6-15, +8 at Lv.16-30, +10 at Lv.31+.
    /// </summary>
    private static int GetFloorReachAllowance(int playerLevel)
    {
        foreach (var (maxLevel, allowance) in FloorReachBands)
            if (playerLevel <= maxLevel) return allowance;
        return FloorReachTopAllowance;
    }

    /// <summary>1.3.10 (play test B11): the reach bands, highest level of each band and its allowance; above the last band
    /// the allowance is FloorReachTopAllowance. One table for the rule, the level change screen and the tutorial.</summary>
    internal static readonly (int MaxLevel, int Allowance)[] FloorReachBands = { (5, 3), (15, 5), (30, 8) };
    internal const int FloorReachTopAllowance = 10;

    /// <summary>1.3.10 (play test B11): the reach rule in words, from FloorReachBands, wrapped to the given width.</summary>
    internal static List<string> FloorReachRuleLines(int width)
    {
        var b = FloorReachBands;
        string rule = Loc.Get("dungeon.reach_rule", b[0].Allowance, b[0].MaxLevel, b[1].Allowance, b[1].MaxLevel,
            b[2].Allowance, b[2].MaxLevel, FloorReachTopAllowance);
        return HintSystem.WordWrap(rule, width);
    }

    private async Task ChangeDungeonLevel()
    {
        var player = GetCurrentPlayer();
        var playerLevel = player?.Level ?? 1;

        // v0.60.0 beta: scaled-floor-reach. Allowance is +3 at Lv.1-5, +5 at
        // Lv.6-15, +8 at Lv.16-30, +10 at Lv.31+. Pass actual allowance to
        // the loc string so the parenthetical ("your level + N") matches the
        // real number instead of hard-coding "+10" (Coosh report at Lv.12).
        int reachAllowance = GetFloorReachAllowance(playerLevel);
        int levelLimit = Math.Min(maxDungeonLevel, playerLevel + reachAllowance);
        int maxAccessible = GetMaxAccessibleFloor(player, levelLimit);

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.current_level", currentDungeonLevel), "white");
        terminal.WriteLine(Loc.Get("dungeon.your_level", playerLevel), "cyan");
        string reach = maxAccessible < levelLimit
            ? Loc.Get("dungeon.guardian_limit", levelLimit, reachAllowance, maxAccessible)
            : Loc.Get("dungeon.deepest_accessible", maxAccessible, reachAllowance);
        UIHelper.WriteRow(terminal, reach, "yellow");
        foreach (var line in FloorReachRuleLines(77)) terminal.WriteLine($"  {line}", "gray");   // 1.3.10 (B11): the whole rule
        terminal.WriteLine("");

        var input = await terminal.GetInput(Loc.Get("dungeon.enter_target_level"));
        if (terminal.Column > 0) terminal.WriteLine("");

        int targetLevel = currentDungeonLevel;

        if (input.StartsWith("+") && int.TryParse(input.Substring(1), out int plus))
        {
            targetLevel = currentDungeonLevel + plus;
        }
        else if (input.StartsWith("-") && int.TryParse(input.Substring(1), out int minus))
        {
            targetLevel = currentDungeonLevel - minus;
        }
        else if (int.TryParse(input, out int absolute))
        {
            targetLevel = absolute;
        }

        // Travelling up or cancelling never forces a move to an earlier gate.
        targetLevel = Math.Max(1, targetLevel);
        if (targetLevel > currentDungeonLevel)
        {
            int requested = Math.Min(levelLimit, targetLevel);
            int destination = GetMaxAccessibleFloor(player, requested);
            if (destination < requested)
            {
                terminal.WriteLine(Loc.Get("dungeon.presence_blocks"), "bright_red");
                ShowTravelGate(destination);
                if (destination <= currentDungeonLevel)
                {
                    terminal.WriteLine(Loc.Get("dungeon.may_still_ascend"), "cyan");
                    await Pacing.Wait(2500);
                    return;
                }
            }
            targetLevel = Math.Max(currentDungeonLevel, destination);
        }

        if (targetLevel != currentDungeonLevel)
        {
            // v1.1.15: Mental before a jump deeper (Breaking asks twice); going up is never asked
            if (targetLevel > currentDungeonLevel && !await ConfirmMentalDescent(player))
                return;

            // Save current floor state before leaving
            if (player != null)
            {
                SaveFloorState(player);
            }

            // Generate or restore the target floor
            int previousLevel = currentDungeonLevel;
            var floorResult = GenerateOrRestoreFloor(player, targetLevel);
            currentFloor = floorResult.Floor;
            _cameFrom = null;
            lock (teammates)
            {
                currentDungeonLevel = targetLevel;
                RecordPartyArrival(player);
                player?.Statistics?.RecordFloorExplored();
            }
            if (player != null) { player.CurrentLocation = $"Dungeon Floor {currentDungeonLevel}"; player.LastDungeonFloor = currentDungeonLevel; }
            EndAllWaits();   // 1.3.8 H
            roomsExploredThisFloor = floorResult.WasRestored ? currentFloor.Rooms.Count(r => r.IsExplored) : 0;
            hasCampedThisFloor = floorResult.RestedOnThisFloor; // v1.1.12
            consecutiveMonsterRooms = 0;

            // Log floor change
            UsurperRemake.Systems.DebugLogger.Instance.LogDungeonFloorChange(player?.Name ?? "Player", previousLevel, currentDungeonLevel);

            terminal.WriteLine(Loc.Get("dungeon.level_set_to", currentDungeonLevel), "green");

            // Show restoration status
            if (floorResult.WasRestored && !floorResult.DidRespawn)
            {
                terminal.WriteLine(Loc.Get("dungeon.continuing_where_left_off"), "bright_green");
            }
            else if (floorResult.DidRespawn)
            {
                terminal.WriteLine(Loc.Get("dungeon.new_creatures_emerged"), "yellow");
                BroadcastDungeonRespawn();
            }

            // Check for story events (seals, narrative moments) on this new floor
            if (player != null)
            {
                await CheckFloorStoryEvents(player, terminal);
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.no_level_change"), "gray");
        }

        await Pacing.Wait(1500);
        RequestRedisplay();
    }

    /// <summary>
    /// Main exploration mechanic - Pascal encounter system
    /// </summary>
    private async Task ExploreLevel()
    {
        var currentPlayer = GetCurrentPlayer();

        // No turn/fight limits in the new persistent system - explore freely!

        if (!GameConfig.ScreenReaderMode)
            terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("dungeon.section_exploring"), "yellow");
        terminal.WriteLine("");

        // Atmospheric exploration text
        await ShowExplorationText();

        // Determine encounter type: 90% monsters, 10% special events
        var encounterRoll = dungeonRandom.NextDouble();

        if (encounterRoll < MonsterEncounterChance)
        {
            await MonsterEncounter();
            await Pacing.Wait(1000);
            await terminal.PressAnyKey();
        }
        else
        {
            await SpecialEventEncounter();   // 1.3.10 (B7): each event ends with its own Enter prompt
        }
    }
    
    /// <summary>
    /// 1.2.8: the encounter rules of a room fight. A regular room passes the dungeon rules with the real
    /// floor; a boss room passes none, on every floor, so the group around its boss is drawn exactly as
    /// before 1.2.8 (no template size, budget or caster).
    /// </summary>
    internal static EncounterRules? RoomEncounterRules(int realFloor, bool bossRoom) =>
        bossRoom ? null : EncounterRules.Dungeon(realFloor);

    /// <summary>
    /// 1.2.8: the line that names the elite of an encounter and says what its affixes do, in the given
    /// language; null when the encounter has no elite. Two descriptions (from floor 51) are joined by the
    /// encounter line's own "and". The line can be longer than 79 columns: both writers wrap it.
    /// </summary>
    internal static string? EliteIntro(string lang, IReadOnlyList<Monster> monsters)
    {
        var elite = monsters.FirstOrDefault(m => m.IsElite);
        if (elite == null) return null;
        string does = string.Join(Loc.GetIn(lang, "dungeon.and_separator"),
            elite.EliteAffixes.Select(affix => Loc.GetIn(lang, "monster.elite_desc." + affix)));
        return Loc.GetIn(lang, monsters.Count > 1 ? "dungeon.elite_appears" : "dungeon.elite_appears_alone",
            MonsterNames.DisplayIn(lang, elite), does);
    }

    /// <summary>
    /// 1.2.8: the room fight's line for a group of more than one name ("You face 1 A, 1 B and 1 C!"), in the
    /// reader's language, as one row. It can be longer than 79 columns with four or five long names on the
    /// deep floors: the caller writes it through UIHelper.WriteRow, which leaves a row that fits as it is.
    /// </summary>
    internal static string MixedEncounterLine(IReadOnlyList<Monster> monsters, Func<string, string> englishPlural)
    {
        var groups = monsters.GroupBy(m => m.Name).Select(g => (Count: g.Count(), Sample: g.First())).ToList();
        var line = new System.Text.StringBuilder(Loc.Get("dungeon.you_face_prefix"));
        for (int i = 0; i < groups.Count; i++)
        {
            if (i > 0 && i == groups.Count - 1)
                line.Append(Loc.Get("dungeon.and_separator"));
            else if (i > 0)
                line.Append(", ");
            line.Append($"{groups[i].Count} {MonsterNames.Count(groups[i].Count, groups[i].Sample, englishPlural)}");
        }
        return line.Append('!').ToString();
    }

    /// <summary>1.2.8: writes MixedEncounterLine in the terminal's current colour through UIHelper.WriteRow:
    /// one row when it fits 79 columns, word-wrapped rows when it does not.</summary>
    internal static void WriteMixedEncounterLine(TerminalEmulator terminal, IReadOnlyList<Monster> monsters, Func<string, string> englishPlural) =>
        UsurperRemake.UI.UIHelper.WriteRow(terminal, MixedEncounterLine(monsters, englishPlural));

    /// <summary>
    /// 1.2.8: the wandering encounter's line for a group of more than one name ("You encounter 1 A, 1 B and
    /// 1 C!"), in the reader's language, as the rows it is written in; each row is its pieces in order, a
    /// group's piece inside its own [colour]...[/] pair. A line that fits 79 visible columns is one row with
    /// the pieces as they were written before 1.2.8. A longer line is cut where UIHelper.MessageRows wraps
    /// its text without the markup; a group cut by a row end gets a whole pair on each row.
    /// </summary>
    internal static List<List<string>> WanderingEncounterRows(IReadOnlyList<Monster> monsters, Func<string, string> englishPlural)
    {
        var groups = monsters.GroupBy(m => m.Name).Select(g => (Count: g.Count(), Color: g.First().MonsterColor, Sample: g.First())).ToList();
        var pieces = new List<(string Text, string? Color)> { (Loc.Get("dungeon.you_encounter"), null) };
        for (int i = 0; i < groups.Count; i++)
        {
            if (i > 0 && i == groups.Count - 1)
                pieces.Add((Loc.Get("dungeon.and_separator"), null));
            else if (i > 0)
                pieces.Add((", ", null));
            pieces.Add(($"{groups[i].Count} {MonsterNames.Count(groups[i].Count, groups[i].Sample, englishPlural)}", groups[i].Color));
        }
        pieces.Add(("!", null));
        static string Marked(string text, string? color) => color == null ? text : $"[{color}]{text}[/]";

        string plain = string.Concat(pieces.Select(p => p.Text));
        var wrapped = UsurperRemake.UI.UIHelper.MessageRows(plain);
        if (wrapped.Count == 1 || string.Join(" ", wrapped) != plain)
            return new List<List<string>> { pieces.Select(p => Marked(p.Text, p.Color)).ToList() };

        var rows = new List<List<string>>();
        int rowStart = 0;
        foreach (string row in wrapped)
        {
            int rowEnd = rowStart + row.Length, pieceStart = 0;
            var parts = new List<string>();
            foreach (var (text, color) in pieces)
            {
                int from = Math.Max(pieceStart, rowStart), to = Math.Min(pieceStart + text.Length, rowEnd);
                if (from < to) parts.Add(Marked(plain.Substring(from, to - from), color));
                pieceStart += text.Length;
            }
            rows.Add(parts);
            rowStart = rowEnd + 1;   // the space the wrap replaced
        }
        return rows;
    }

    /// <summary>1.2.8: writes WanderingEncounterRows piece by piece in the terminal's current colour, as before
    /// 1.2.8, and leaves the last row open: the caller ends it.</summary>
    internal static void WriteWanderingEncounterLine(TerminalEmulator terminal, IReadOnlyList<Monster> monsters, Func<string, string> englishPlural)
    {
        var rows = WanderingEncounterRows(monsters, englishPlural);
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) terminal.WriteLine("");
            foreach (string piece in rows[i]) terminal.Write(piece);
        }
    }

    /// <summary>1.2.8: the elite's line as a group follower reads it, built in the follower's language
    /// (BroadcastDungeonEvent wraps it to 79 columns).</summary>
    internal static Func<string, string> EliteBroadcast(IReadOnlyList<Monster> monsters) =>
        lang => $"\u001b[1;35m  {EliteIntro(lang, monsters)}\u001b[0m";

    /// <summary>1.2.8: writes the elite's line to the player, wrapped to 79 columns; nothing without an elite.</summary>
    private void WriteEliteIntro(List<Monster> monsters)
    {
        if (EliteIntro(GameConfig.Language, monsters) is not string intro) return;
        terminal.SetColor("bright_magenta");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, intro);
    }

    /// <summary>
    /// Monster encounter - Pascal DUNGEVC.PAS mechanics
    /// </summary>
    private async Task MonsterEncounter()
    {
        terminal.SetColor("red");
        terminal.WriteLine(GameConfig.ScreenReaderMode ? Loc.Get("dungeon.monster_encounter_sr") : Loc.Get("dungeon.monster_encounter_visual"));
        terminal.WriteLine("");

        // Use new MonsterGenerator to create level-appropriate monsters
        var monsters = MonsterGenerator.GenerateMonsterGroup(currentDungeonLevel, dungeonRandom, MonsterGenerator.OldGodApproachScale(currentDungeonLevel), EncounterRules.Dungeon(currentDungeonLevel));
        PrepareRoom(monsters);

        var combatEngine = new CombatEngine(terminal);

        // Display encounter message with color
        if (monsters.Count == 1)
        {
            var monster = monsters[0];
            if (monster.IsBoss)
            {
                terminal.SetColor("bright_red");
                // v0.62.1 article fix. GetIndefiniteArticle reads past the color-markup
                // wrapper to the actual first letter of the name. "A powerful Ancient
                // Dragon" stays as-is via the helper's silent-h/yu-sound exception list;
                // "An Archfiend" comes out correctly.
                string bossNameWithArticle = GameConfig.Language == "en"
                    ? $"{GameConfig.GetIndefiniteArticle(MonsterNames.Display(monster))} {Loc.Get("dungeon.boss_powerful")} [{monster.MonsterColor}]{MonsterNames.Display(monster)}[/]"
                    : $"[{monster.MonsterColor}]{MonsterNames.Display(monster)}[/]";
                terminal.WriteLine(GameConfig.ScreenReaderMode
                    ? Loc.Get("dungeon.boss_blocks_path_sr", bossNameWithArticle)
                    : Loc.Get("dungeon.boss_blocks_path_visual", bossNameWithArticle));
            }
            else
            {
                terminal.SetColor(monster.MonsterColor);
                // v0.62.1 article fix: see dungeon.monster_attacks comment above.
                string monsterNameWithArticle = GameConfig.Language == "en"
                    ? $"{GameConfig.GetIndefiniteArticle(monster.Name)} [{monster.MonsterColor}]{monster.Name}[/]"
                    : $"[{monster.MonsterColor}]{MonsterNames.Display(monster)}[/]";
                terminal.WriteLine(Loc.Get("dungeon.monster_appears", monsterNameWithArticle));
            }
        }
        else
        {
            // Group monsters by name to handle mixed encounters properly
            var monsterGroups = monsters.GroupBy(m => m.Name)
                .Select(g => new { Name = g.Key, Count = g.Count(), Color = g.First().MonsterColor, Sample = g.First() })
                .ToList();

            terminal.SetColor("yellow");
            if (monsterGroups.Count == 1)
            {
                // All monsters are the same type
                var group = monsterGroups[0];
                string plural = MonsterNames.Count(group.Count, group.Sample, GetPluralName);   // v1.2.5: the reader's language
                if (monsters[0].FamilyName != "")
                {
                    terminal.Write(Loc.Get("dungeon.encounter_group_family", $"[{group.Color}]{group.Count} {plural}[/]", MonsterNames.Family(monsters[0].FamilyName)));
                }
                else
                {
                    terminal.Write(Loc.Get("dungeon.encounter_group", $"[{group.Color}]{group.Count} {plural}[/]"));
                }
            }
            else
            {
                // Mixed encounter - show all monster types (1.2.8: wrapped at 79 columns when it is longer)
                WriteWanderingEncounterLine(terminal, monsters, GetPluralName);
            }
            terminal.WriteLine("");
        }
        WriteEliteIntro(monsters);   // 1.2.8: the elite of the group and what its affixes do

        // Show difficulty assessment
        var currentPlayer = GetCurrentPlayer();
        ShowDifficultyAssessment(monsters, currentPlayer);

        terminal.WriteLine("");
        await Pacing.Wait(2000);

        // Check for divine punishment before combat
        var (punishmentApplied, damageModifier, defenseModifier) = await CheckDivinePunishment(currentPlayer);

        // 1.3.2: divine wrath's cut holds for this fight at the percent the screen states (the fight-start
        // reset cleared the old TempAttackBonus and TempDefenseBonus cut); damage and defence are the same size
        combatEngine.DivineWrathPct = punishmentApplied ? Math.Abs(damageModifier) : 0;

        // Use new PlayerVsMonsters method - ALL monsters fight at once!
        // Monk will appear after ALL monsters are defeated
        var combatResult = await combatEngine.PlayerVsMonsters(currentPlayer, monsters, teammates, offerMonkEncounter: true);
        DropFallenGroupedPlayers(); // v1.2 (design item B)

        // Check if player should return to temple after resurrection
        if (combatResult.ShouldReturnToTemple)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Temple);
            return;
        }
    }

    /// <summary>
    /// Show difficulty assessment before combat
    /// </summary>
    private void ShowDifficultyAssessment(List<Monster> monsters, Character player)
    {
        // Calculate total monster threat
        long totalMonsterHP = monsters.Sum(m => m.HP);
        long totalMonsterStr = monsters.Sum(m => m.Strength);
        int avgMonsterLevel = (int)monsters.Average(m => m.Level);

        // Calculate player power
        long playerPower = player.Strength + player.WeapPow + (player.Level * 5);
        long monsterPower = totalMonsterStr + avgMonsterLevel * 5;

        // Estimate difficulty
        float powerRatio = monsterPower > 0 ? (float)playerPower / monsterPower : 2f;
        float hpRatio = player.MaxHP > 0 ? (float)totalMonsterHP / player.MaxHP : 1f;

        string difficulty;
        string diffColor;
        string xpHint;

        // Calculate estimated XP
        long estXP = monsters.Sum(m => (long)(Math.Pow(m.Level, 1.5) * 15));
        estXP = DifficultySystem.ApplyExperienceMultiplier(estXP);

        if (powerRatio > 2.0f && hpRatio < 0.5f)
        {
            difficulty = Loc.Get("dungeon.difficulty_trivial");
            diffColor = "darkgray";
            xpHint = Loc.Get("dungeon.xp_hint_not_worth", estXP);
        }
        else if (powerRatio > 1.5f && hpRatio < 1.0f)
        {
            difficulty = Loc.Get("dungeon.difficulty_easy");
            diffColor = "bright_green";
            xpHint = Loc.Get("dungeon.xp_hint_plain", estXP);
        }
        else if (powerRatio > 1.0f && hpRatio < 1.5f)
        {
            difficulty = Loc.Get("dungeon.difficulty_fair");
            diffColor = "green";
            xpHint = Loc.Get("dungeon.xp_hint_plain", estXP);
        }
        else if (powerRatio > 0.7f && hpRatio < 2.5f)
        {
            difficulty = Loc.Get("dungeon.difficulty_challenging");
            diffColor = "yellow";
            xpHint = Loc.Get("dungeon.xp_hint_bring_potions", estXP);
        }
        else if (powerRatio > 0.5f)
        {
            difficulty = Loc.Get("dungeon.difficulty_dangerous");
            diffColor = "bright_yellow";
            xpHint = Loc.Get("dungeon.xp_hint_high_risk", estXP);
        }
        else
        {
            difficulty = Loc.Get("dungeon.difficulty_deadly");
            diffColor = "bright_red";
            xpHint = Loc.Get("dungeon.xp_hint_flee", estXP);
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("dungeon.threat_label"));
        terminal.SetColor(diffColor);
        terminal.Write(difficulty);
        terminal.SetColor("gray");
        terminal.WriteLine($"  |  {xpHint}");
    }
    
    /// <summary>
    /// Magic scroll encounter - Pascal scroll mechanics
    /// </summary>
    private async Task HandleMagicScroll()
    {
        terminal.WriteLine(Loc.Get("dungeon.scroll_found"));
        terminal.WriteLine("");

        var scrollType = dungeonRandom.Next(3);
        var currentPlayer = GetCurrentPlayer();

        switch (scrollType)
        {
            case 0: // Blessing scroll
                terminal.SetColor("bright_white");
                terminal.WriteLine(Loc.Get("dungeon.scroll_blessing_words"));
                terminal.WriteLine(Loc.Get("dungeon.scroll_blessing_hint"));
                break;

            case 1: // Undead summon scroll
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.scroll_undead_words"));
                terminal.WriteLine(Loc.Get("dungeon.scroll_undead_hint"));
                break;

            case 2: // Secret cave scroll
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("dungeon.scroll_secret_words"));
                terminal.WriteLine(Loc.Get("dungeon.scroll_secret_hint"));
                break;
        }

        terminal.WriteLine("");
        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (await terminal.AskYesNoAsync(Loc.Get("dungeon.recite_scroll_prompt")))
        {
            await ExecuteScrollMagic(scrollType, currentPlayer);
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.scroll_stored"), "gray");
        }
    }
    
    /// <summary>
    /// Execute scroll magic effects
    /// </summary>
    private async Task ExecuteScrollMagic(int scrollType, Character player)
    {
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.scroll_words_resonate"), "bright_white");
        await Pacing.Wait(2000);

        switch (scrollType)
        {
            case 0: // Blessing
                {
                    long chivalryGain = dungeonRandom.Next(500) + 50;
                    terminal.SetColor("bright_yellow");
                    terminal.WriteLine(Loc.Get("dungeon.scroll_divine_light"));
                    AlignmentSystem.Instance.ChangeAndReport(player, (int)chivalryGain, true, "dungeon.scroll_blessing", terminal, "bright_yellow");
                }
                break;

            case 1: // Undead summon (triggers combat)
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("dungeon.scroll_ground_trembles"));
                    await Pacing.Wait(2000);

                    // Create undead monster
                    var undead = CreateUndeadMonster();
                    terminal.WriteLine(Loc.Get("dungeon.scroll_summoned_undead", MonsterNames.Display(undead)));
                    GodDeedSystem.Record(player, GodAct.UndeadRaised, terminal);   // 1.2.0 Temple gods: Death taboo
                    
                    // Fight the undead
                    var combatEngine = new CombatEngine(terminal);
                    var combatResult = await combatEngine.PlayerVsMonster(player, undead, teammates);

                    // Check if player should return to temple after resurrection
                    if (combatResult.ShouldReturnToTemple)
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                        await Pacing.Wait(2000);
                        await NavigateToLocation(GameLocation.Temple);
                        return;
                    }
                }
                break;
                
            case 2: // Secret opportunity
                {
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine(Loc.Get("dungeon.scroll_hidden_passage"));

                    // Track secret found for achievements
                    player.Statistics.RecordSecretFound();

                    long bonusGold = currentDungeonLevel * 2000;
                    player.Gold += bonusGold;

                    terminal.WriteLine(Loc.Get("dungeon.scroll_secret_gold", bonusGold));
                }
                break;
        }
    }
    
    /// <summary>
    /// Special event encounters - Based on Pascal DUNGEVC.PAS and DUNGEV2.PAS
    /// Includes positive, negative, and neutral events for variety
    /// </summary>
    private async Task SpecialEventEncounter()
    {
        // 16 different event types (12 original + 4 new mid-game events)
        var eventType = dungeonRandom.Next(16);

        switch (eventType)
        {
            case 0:
                await TreasureChestEncounter();
                break;
            case 1:
                await PotionCacheEncounter();
                break;
            case 2:
                await MerchantEncounter();
                break;
            case 3:
                await WitchDoctorEncounter();
                break;
            case 4:
                await BeggarEncounter();
                break;
            case 5:
                await StrangersEncounter();
                break;
            case 6:
                await HarassedWomanEncounter();
                break;
            case 7:
                await WoundedManEncounter();
                break;
            case 8:
                await MysteriousShrine();
                break;
            case 9:
                await TrapEncounter();
                break;
            case 10:
                await AncientScrollEncounter();
                break;
            case 11:
                await GamblingGhostEncounter();
                break;
            case 12:
                await FallenAdventurerEncounter();
                break;
            case 13:
                await EchoingVoicesEncounter();
                break;
            case 14:
                await MysteriousPortalEncounter();
                break;
            case 15:
                await ChallengingDuelistEncounter();
                break;
        }
    }

    /// <summary>
    /// Fallen adventurer encounter - discover a deceased adventurer with their journal
    /// </summary>
    private async Task FallenAdventurerEncounter()
    {
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.fallen_adventurer_header"));
        terminal.WriteLine("");

        var currentPlayer = GetCurrentPlayer();
        var adventurerClasses = new[] { "warrior", "mage", "cleric", "rogue", "paladin" };
        var adventurerClass = adventurerClasses[dungeonRandom.Next(adventurerClasses.Length)];

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.fallen_adventurer_remains", Loc.Get($"dungeon.fallen_class.{adventurerClass}")));
        terminal.WriteLine(Loc.Get("dungeon.fallen_adventurer_journal"));
        terminal.WriteLine("");

        // Generate lore entries based on dungeon level
        string[] journalEntries;
        if (currentDungeonLevel < 30)
        {
            journalEntries = new[]
            {
                Loc.Get("dungeon.journal_shallow_1"),
                Loc.Get("dungeon.journal_shallow_2"),
                Loc.Get("dungeon.journal_shallow_3"),
                Loc.Get("dungeon.journal_shallow_4")
            };
        }
        else if (currentDungeonLevel < 60)
        {
            journalEntries = new[]
            {
                Loc.Get("dungeon.journal_middle_1"),
                Loc.Get("dungeon.journal_middle_2"),
                Loc.Get("dungeon.journal_middle_3"),
                Loc.Get("dungeon.journal_middle_4")
            };
        }
        else
        {
            journalEntries = new[]
            {
                Loc.Get("dungeon.journal_deep_1"),
                Loc.Get("dungeon.journal_deep_2"),
                Loc.Get("dungeon.journal_deep_3"),
                Loc.Get("dungeon.journal_deep_4")
            };
        }

        terminal.SetColor("cyan");
        terminal.WriteLine(journalEntries[dungeonRandom.Next(journalEntries.Length)]);
        terminal.WriteLine("");

        // Chance to find supplies
        EmitChoices("fallen_adventurer", Loc.Get("dungeon.choice.fallen_adventurer.title"),
            ("S", Loc.Get("dungeon.choice.fallen_adventurer.search_remains"), "treasure"),
            ("P", Loc.Get("dungeon.choice.fallen_adventurer.pray_for_the_fallen"), "info"));
        var choice = await terminal.GetInput(Loc.Get("dungeon.fallen_adventurer_choice"));

        if (choice.ToUpper() == "S")
        {
            int roll = dungeonRandom.Next(100);
            if (roll < 40)
            {
                // Gold scaled to level - roughly 1-2 monster kills worth
                long goldFound = currentDungeonLevel * 30 + dungeonRandom.Next(currentDungeonLevel * 20);
                currentPlayer.Gold += goldFound;
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.find_gold_coins", goldFound));
            }
            else if (roll < 70)
            {
                int potions = dungeonRandom.Next(1, 4);
                int hpRoom = currentPlayer.MaxPotions - (int)currentPlayer.Healing;
                int hpGained = Math.Min(potions, Math.Max(0, hpRoom));
                int leftover = potions - hpGained;

                if (hpGained > 0)
                {
                    currentPlayer.Healing += hpGained;
                    terminal.SetColor("magenta");
                    terminal.WriteLine(Loc.Get("dungeon.find_healing_potions", hpGained));
                }
                // Mana class overflow: leftover potions become mana potions
                if (leftover > 0 && currentPlayer.IsManaClass)
                {
                    int mpRoom = currentPlayer.MaxManaPotions - (int)currentPlayer.ManaPotions;
                    int mpGained = Math.Min(leftover, Math.Max(0, mpRoom));
                    if (mpGained > 0)
                    {
                        currentPlayer.ManaPotions += mpGained;
                        terminal.SetColor("blue");
                        terminal.WriteLine(Loc.Get("dungeon.find_mana_potions", mpGained));
                    }
                }
                if (hpGained == 0 && (leftover == 0 || !currentPlayer.IsManaClass))
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.potions_fully_stocked"));
                }
            }
            else if (roll < 90)
            {
                // XP scaled to roughly 1 monster kill
                long xp = (long)(Math.Pow(currentDungeonLevel, 1.5) * 15);
                currentPlayer.Experience += xp;
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("dungeon.notes_teach_something", xp));
                FinishExplorationXP(currentPlayer, xp);
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.corpse_animates"));
                await Pacing.Wait(1000);

                var undead = Monster.CreateMonster(
                    currentDungeonLevel, $"Undead {GameConfig.CapitalizeFirst(adventurerClass)}",
                    currentDungeonLevel * 12, currentDungeonLevel * 3, 0,
                    Loc.Get("dungeon.cry.join_me"), false, false, Loc.Get("dungeon.gear.rusty_blade"), Loc.Get("dungeon.gear.tattered_armor"),
                    false, false, currentDungeonLevel * 4, currentDungeonLevel * 2, currentDungeonLevel * 2
                );
                undead.Level = currentDungeonLevel;

                var combatEngine = new CombatEngine(terminal);
                var combatResult = await combatEngine.PlayerVsMonster(currentPlayer, undead, teammates);

                // Check if player should return to temple after resurrection
                if (combatResult.ShouldReturnToTemple)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                    await Pacing.Wait(2000);
                    await NavigateToLocation(GameLocation.Temple);
                    return;
                }
            }
        }
        else
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.pray_for_fallen"));
            AlignmentSystem.Instance.ChangeAndReport(currentPlayer, 2, true, "dungeon.pray_fallen", terminal, "green");
            terminal.SetColor("green");
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Echoing voices encounter - hear whispers that reveal hints
    /// </summary>
    private async Task EchoingVoicesEncounter()
    {
        terminal.SetColor("magenta");
        terminal.WriteLine(Loc.Get("dungeon.echoing_voices_header"));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.whispers_echo"));
        terminal.WriteLine("");

        await Pacing.Wait(1500);

        // Different whispers based on floor and player state
        var currentPlayer = GetCurrentPlayer();
        string[] whispers;

        if (currentPlayer.HP < currentPlayer.MaxHP / 3)
        {
            whispers = new[]
            {
                Loc.Get("dungeon.whisper_weary_1"),
                Loc.Get("dungeon.whisper_weary_2"),
                Loc.Get("dungeon.whisper_weary_3")
            };
        }
        else if (currentDungeonLevel >= 80)
        {
            whispers = new[]
            {
                Loc.Get("dungeon.whisper_deep_1"),
                Loc.Get("dungeon.whisper_deep_2"),
                Loc.Get("dungeon.whisper_deep_3")
            };
        }
        else
        {
            whispers = new[]
            {
                Loc.Get("dungeon.whisper_1"),
                Loc.Get("dungeon.whisper_2"),
                Loc.Get("dungeon.whisper_3"),
                Loc.Get("dungeon.whisper_4"),
                Loc.Get("dungeon.whisper_5")
            };
        }

        terminal.SetColor("dark_gray");
        terminal.WriteLine(whispers[dungeonRandom.Next(whispers.Length)]);
        terminal.WriteLine("");

        // Small XP for experiencing the mystery
        long xpGain = currentDungeonLevel * 50;
        currentPlayer.Experience += xpGain;
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.encounter_wiser", xpGain));
        FinishExplorationXP(currentPlayer, xpGain);

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Mysterious portal encounter - quick travel or danger
    /// </summary>
    private async Task MysteriousPortalEncounter()
    {
        terminal.SetColor("blue");
        terminal.WriteLine(Loc.Get("dungeon.portal_header"));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.portal_description_1"));
        terminal.WriteLine(Loc.Get("dungeon.portal_description_2"));
        terminal.WriteLine("");

        EmitChoices("portal", Loc.Get("dungeon.choice.portal.title"),
            ("E", Loc.Get("dungeon.choice.portal.enter_the_portal"), "event"),
            ("S", Loc.Get("dungeon.choice.portal.study_it_carefully"), "info"));
        var choice = await terminal.GetInput(Loc.Get("dungeon.portal_choice"));
        var currentPlayer = GetCurrentPlayer();

        if (choice.ToUpper() == "E")
        {
            int roll = dungeonRandom.Next(100);
            if (roll < 50)
            {
                // Teleport deeper (5-10 floors)
                int floorsDown = dungeonRandom.Next(5, 11);
                int newFloor = Math.Min(currentDungeonLevel + floorsDown, GameConfig.MaxDungeonLevel);
                newFloor = Math.Max(currentDungeonLevel, GetMaxAccessibleFloor(currentPlayer, newFloor));
                // v1.1.15: Mental before the portal takes the player deeper (Broken refuses, Breaking asks twice)
                if (newFloor > currentDungeonLevel && !await ConfirmMentalDescent(currentPlayer, portal: true))
                    return;
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("dungeon.portal_whisks_deeper"));
                terminal.WriteLine(Loc.Get("dungeon.portal_emerge_floor", newFloor));
                lock (teammates)
                {
                    if (currentDungeonLevel != newFloor)
                    {
                        currentDungeonLevel = newFloor;
                        RecordPartyArrival(currentPlayer);
                    }
                }
                if (currentPlayer != null) { currentPlayer.CurrentLocation = $"Dungeon Floor {currentDungeonLevel}"; currentPlayer.LastDungeonFloor = currentDungeonLevel; }
                EndAllWaits();   // 1.3.8 H
            }
            else if (roll < 75)
            {
                // Teleport back up (safe)
                int floorsUp = dungeonRandom.Next(3, 8);
                int newFloor = Math.Max(currentDungeonLevel - floorsUp, 1);
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.portal_carries_upward"));
                terminal.WriteLine(Loc.Get("dungeon.portal_emerge_floor", newFloor));
                lock (teammates)
                {
                    if (currentDungeonLevel != newFloor)
                    {
                        currentDungeonLevel = newFloor;
                        RecordPartyArrival(currentPlayer);
                    }
                }
                if (currentPlayer != null) { currentPlayer.CurrentLocation = $"Dungeon Floor {currentDungeonLevel}"; currentPlayer.LastDungeonFloor = currentDungeonLevel; }
                EndAllWaits();   // 1.3.8 H
            }
            else if (roll < 90)
            {
                // Treasure dimension - rare event, give more generous gold (5-8 monster kills worth)
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.portal_treasure_dimension"));
                long goldFound = (long)(Math.Pow(currentDungeonLevel, 1.5) * 60) + dungeonRandom.Next(currentDungeonLevel * 30);
                currentPlayer.Gold += goldFound;
                terminal.WriteLine(Loc.Get("dungeon.portal_grab_gold", goldFound));
            }
            else
            {
                // Hostile dimension - fight
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.portal_hostile_dimension"));
                await Pacing.Wait(1000);

                var guardian = Monster.CreateMonster(
                    currentDungeonLevel + 5, "Portal Guardian",
                    currentDungeonLevel * 18, currentDungeonLevel * 5, 0,
                    Loc.Get("dungeon.cry.not_be_here"), false, false, Loc.Get("dungeon.gear.void_blade"), Loc.Get("dungeon.gear.dimensional_armor"),
                    true, false, currentDungeonLevel * 6, currentDungeonLevel * 4, currentDungeonLevel * 3
                );
                guardian.Level = currentDungeonLevel + 5;
                guardian.IsMiniBoss = true;  // Portal guardians are elite encounters, not floor bosses

                var combatEngine = new CombatEngine(terminal);
                var result = await combatEngine.PlayerVsMonster(currentPlayer, guardian, teammates);

                // Check if player should return to temple after resurrection
                if (result.ShouldReturnToTemple)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                    await Pacing.Wait(2000);
                    await NavigateToLocation(GameLocation.Temple);
                    return;
                }

                if (result.Outcome == CombatOutcome.Victory && currentPlayer.IsAlive && !result.IsPermadeath)
                {
                    // Boss-level rewards - roughly 3x normal monster
                    terminal.SetColor("green");
                    long bonusGold = (long)(Math.Pow(currentDungeonLevel, 1.5) * 36);
                    long bonusXp = TeamHQBonus.ApplyXP(currentPlayer, (long)(Math.Pow(currentDungeonLevel, 1.5) * 45)); // v1.1.11: Team HQ Training
                    currentPlayer.Gold += bonusGold;
                    currentPlayer.Experience += bonusXp;
                    UIHelper.WriteRow(terminal, Loc.Get("dungeon.portal_guardian_crystal", bonusGold, bonusXp));
                    FinishExplorationXP(currentPlayer, bonusXp);
                }
            }
        }
        else if (choice.ToUpper() == "S")
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("dungeon.portal_study"));
            // Small XP for studying - about half a monster kill
            long xpGain = (long)(Math.Pow(currentDungeonLevel, 1.5) * 8);
            currentPlayer.Experience += xpGain; // hq-training: out (portal study, no fight)
            terminal.WriteLine(Loc.Get("dungeon.portal_learn_magic", xpGain));
            FinishExplorationXP(currentPlayer, xpGain);
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.portal_avoid"));
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Challenging duelist encounter - recurring named rivals with memory
    /// </summary>
    private async Task ChallengingDuelistEncounter()
    {
        var currentPlayer = GetCurrentPlayer();

        // Get or create a recurring duelist for this player
        var duelist = GetOrCreateRecurringDuelist(currentPlayer);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.duelist_header"));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.duelist_emerges", duelist.Name));
        terminal.WriteLine("");

        // Different dialogue based on encounter history
        if (duelist.TimesEncountered == 0)
        {
            // First meeting
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("dungeon.duelist_first_1", currentPlayer.Name));
            terminal.WriteLine(Loc.Get("dungeon.duelist_first_2", duelist.Name));
            terminal.WriteLine(Loc.Get("dungeon.duelist_first_3"));
        }
        else if (duelist.PlayerWins > duelist.PlayerLosses)
        {
            // Player has been winning
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.duelist_winning_1", currentPlayer.Name));
            terminal.WriteLine(Loc.Get("dungeon.duelist_winning_2", duelist.PlayerWins, duelist.PlayerLosses));
            terminal.WriteLine(Loc.Get("dungeon.duelist_winning_3"));
        }
        else if (duelist.PlayerLosses > duelist.PlayerWins)
        {
            // Duelist has been winning
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.duelist_losing_1", currentPlayer.Name));
            terminal.WriteLine(Loc.Get("dungeon.duelist_losing_2", duelist.PlayerLosses));
            terminal.WriteLine(Loc.Get("dungeon.duelist_losing_3"));
        }
        else
        {
            // Evenly matched
            terminal.SetColor("magenta");
            terminal.WriteLine(Loc.Get("dungeon.duelist_even_1", currentPlayer.Name));
            terminal.WriteLine(Loc.Get("dungeon.duelist_even_2", duelist.PlayerWins));
            terminal.WriteLine(Loc.Get("dungeon.duelist_even_3"));
        }

        // Show duelist info for returning encounters
        if (duelist.TimesEncountered > 0)
        {
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.duelist_record", duelist.TimesEncountered, duelist.PlayerWins, duelist.PlayerLosses));
            terminal.WriteLine(Loc.Get("dungeon.duelist_strength", duelist.Name, duelist.Level));
        }

        terminal.WriteLine("");
        EmitChoices("duelist", Loc.Get("dungeon.choice.duelist.title"),
            ("A", Loc.Get("dungeon.choice.duelist.accept_challenge"), "danger"),
            ("D", Loc.Get("dungeon.choice.duelist.decline"), "info"));
        var choice = await terminal.GetInput(Loc.Get("dungeon.duelist_choice"));

        if (choice.ToUpper() == "A")
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("dungeon.duelist_accept", duelist.Name));
            terminal.WriteLine(Loc.Get("dungeon.duelist_steel_clashes"));
            await Pacing.Wait(1500);

            // Duelist scales with player but gets stronger each encounter
            int duelistLevel = Math.Max(currentPlayer.Level, duelist.Level);
            float strengthMod = 0.8f + (duelist.TimesEncountered * 0.05f); // Gets harder each time
            strengthMod = Math.Min(strengthMod, 1.2f); // Cap at 120%

            var duelistMonster = Monster.CreateMonster(
                duelistLevel, duelist.Name,
                (long)(currentPlayer.MaxHP * strengthMod), (long)(currentPlayer.Strength * strengthMod), 0,
                duelist.GetBattleCry(), false, false, ShownDuelistWeapon(duelist.Weapon), Loc.Get("dungeon.gear.duelist_garb"),
                false, false, (long)(currentPlayer.Dexterity * strengthMod), (long)(currentPlayer.Wisdom * 0.8), 0
            );
            duelistMonster.Level = duelistLevel;
            duelistMonster.IsProperName = true;
            duelistMonster.CanSpeak = true;

            var combatEngine = new CombatEngine(terminal) { DuelResult = CombatEngine.NpcDuelResult.Yield };
            var result = await combatEngine.PlayerVsMonster(currentPlayer, duelistMonster, null);

            // Check if player should return to temple after resurrection
            if (result.ShouldReturnToTemple)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }

            duelist.TimesEncountered++;
            duelist.Level = Math.Max(duelist.Level, currentPlayer.Level); // Duelist keeps up

            if (result.Outcome == CombatOutcome.Victory)
            {
                duelist.PlayerWins++;
                terminal.SetColor("green");

                if (duelist.PlayerWins == 1)
                {
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win1_1", duelist.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win1_2"));
                }
                else if (duelist.PlayerWins == 3)
                {
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win3_1", duelist.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win3_2", currentPlayer.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win3_3"));
                }
                else if (duelist.PlayerWins >= 5)
                {
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win5_1", duelist.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win5_2"));
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win_default_1", duelist.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_win_default_2"));
                }

                // Rewards scale with rivalry intensity - roughly 2-4 monster kills based on rivalry
                int rivalryBonus = 1 + duelist.TimesEncountered / 3;
                long goldReward = (long)(Math.Pow(currentDungeonLevel, 1.5) * 24 * rivalryBonus);
                long xpReward = TeamHQBonus.ApplyXP(currentPlayer, (long)(Math.Pow(currentDungeonLevel, 1.5) * 15 * (1 + rivalryBonus * 0.5))); // v1.1.11: Team HQ Training
                currentPlayer.Gold += goldReward;
                currentPlayer.Experience += xpReward;
                AlignmentSystem.Instance.ChangeAndReport(currentPlayer, 5, true, "dungeon.duelist_victory", terminal, "white");

                terminal.WriteLine(Loc.Get("dungeon.duelist_rewards", goldReward, xpReward));
                FinishExplorationXP(currentPlayer, xpReward);
            }
            else if (currentPlayer.IsAlive)
            {
                duelist.PlayerLosses++;
                terminal.SetColor("yellow");

                if (duelist.PlayerLosses == 1)
                {
                    terminal.WriteLine(Loc.Get("dungeon.duelist_loss1_1", duelist.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_loss1_2"));
                }
                else if (duelist.PlayerLosses >= 3)
                {
                    terminal.WriteLine(Loc.Get("dungeon.duelist_loss3_1", duelist.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_loss3_2"));
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.duelist_loss_default_1", duelist.Name));
                    terminal.WriteLine(Loc.Get("dungeon.duelist_loss_default_2"));
                }
            }

            // Save duelist progress
            SaveDuelistProgress(currentPlayer, duelist);
        }
        else if (choice.ToUpper() == "D")
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.duelist_decline"));

            if (duelist.TimesEncountered > 0)
            {
                terminal.WriteLine(Loc.Get("dungeon.duelist_decline_known_1", duelist.Name));
                terminal.WriteLine(Loc.Get("dungeon.duelist_decline_known_2"));
            }
            else
            {
                terminal.WriteLine(Loc.Get("dungeon.duelist_decline_new_1", duelist.Name));
                terminal.WriteLine(Loc.Get("dungeon.duelist_decline_new_2"));
            }
            AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 1, isGood: true, "dungeon.duelist_decline"); // v0.57.12: paired movement
        }
        else if (choice.ToUpper() == "I")
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.duelist_insult"));

            if (duelist.TimesEncountered > 0 && duelist.PlayerWins > 0)
            {
                terminal.WriteLine(Loc.Get("dungeon.duelist_insult_known_1", duelist.Name));
                terminal.WriteLine(Loc.Get("dungeon.duelist_insult_known_2"));
                terminal.WriteLine(Loc.Get("dungeon.duelist_insult_known_3"));
            }
            else
            {
                terminal.WriteLine(Loc.Get("dungeon.duelist_insult_new_1", duelist.Name));
                terminal.WriteLine(Loc.Get("dungeon.duelist_insult_new_2"));
            }
            await Pacing.Wait(1000);

            AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 3, isGood: false, "dungeon.duelist_insult"); // v0.57.12: paired movement
            duelist.WasInsulted = true;

            // Enraged duelist is much stronger
            int rageLevel = currentPlayer.Level + 3 + (duelist.TimesEncountered / 2);
            var angryDuelist = Monster.CreateMonster(
                rageLevel, MonsterNames.FromKey("dungeon.duelist_enraged_name", duelist.Name),   // v1.2.5: stored English, shown by MonsterNames
                (long)(currentPlayer.MaxHP * 1.3), (long)(currentPlayer.Strength * 1.3), 0,
                Loc.Get("dungeon.cry.die_enraged"), false, false, ShownDuelistWeapon(duelist.Weapon), Loc.Get("dungeon.gear.duelist_garb"),
                false, false, currentPlayer.Dexterity, currentPlayer.Wisdom, 0
            );
            angryDuelist.Level = rageLevel;
            angryDuelist.IsProperName = true;
            angryDuelist.CanSpeak = true;

            var combatEngine = new CombatEngine(terminal);
            var result = await combatEngine.PlayerVsMonster(currentPlayer, angryDuelist, teammates);

            // Check if player should return to temple after resurrection
            if (result.ShouldReturnToTemple)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }

            duelist.TimesEncountered++;
            if (result.Outcome == CombatOutcome.Victory)
            {
                duelist.PlayerWins++;
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.duelist_slain", duelist.Name));
                terminal.WriteLine(Loc.Get("dungeon.duelist_spirit_haunts"));
                AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 5, isGood: false, "dungeon.duelist_slain"); // v0.57.12: paired movement

                // Kill them permanently - they won't return
                duelist.IsDead = true;
            }
            else if (currentPlayer.IsAlive)
            {
                duelist.PlayerLosses++;
            }

            SaveDuelistProgress(currentPlayer, duelist);
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.duelist_walk_away", duelist.Name));
            if (duelist.TimesEncountered > 0)
            {
                terminal.WriteLine(Loc.Get("dungeon.duelist_coward"));
            }
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Recurring duelist data - stored per player
    /// </summary>
    private class RecurringDuelist
    {
        public string Name { get; set; } = "";
        public string Weapon { get; set; } = "Dueling Blade";
        public int Level { get; set; } = 1;
        public int TimesEncountered { get; set; } = 0;
        public int PlayerWins { get; set; } = 0;
        public int PlayerLosses { get; set; } = 0;
        public bool WasInsulted { get; set; } = false;
        public bool IsDead { get; set; } = false;

        public string GetBattleCry()
        {
            if (WasInsulted) return Loc.Get("dungeon.cry.duelist_insulted");
            if (PlayerWins > PlayerLosses + 2) return Loc.Get("dungeon.cry.duelist_different");
            if (PlayerLosses > PlayerWins + 2) return Loc.Get("dungeon.cry.duelist_cannot_defeat");
            return Loc.Get("dungeon.cry.duelist_honorable");
        }
    }

    // Static storage for recurring duelists per player
    private static Dictionary<string, RecurringDuelist> _playerDuelists = new();
    private const int MaxPlayerDuelists = 200;

    private RecurringDuelist GetOrCreateRecurringDuelist(Character player)
    {
        string playerId = player.ID ?? player.Name;

        if (_playerDuelists.TryGetValue(playerId, out var existing))
        {
            if (!existing.IsDead)
                return existing;
            // If dead, create a new rival
        }

        // Create a new recurring duelist for this player
        var duelistTemplates = new[]
        {
            ("Sir Varen the Unyielding", "dungeon.duelist_weapon_longsword"),
            ("Lady Seraphina Dawnblade", "dungeon.duelist_weapon_rapier"),
            ("Grimjaw the Ironclad", "dungeon.duelist_weapon_war_axe"),
            ("The Masked Challenger", "dungeon.duelist_weapon_shadow_blade"),
            ("Kira Shadowstep", "dungeon.duelist_weapon_twin_daggers"),
            ("Marcus Steelwind", "dungeon.duelist_weapon_greatsword"),
            ("Yuki the Swift", "dungeon.duelist_weapon_katana"),
            ("Bartholomew the Bold", "dungeon.duelist_weapon_mace")
        };

        var template = duelistTemplates[dungeonRandom.Next(duelistTemplates.Length)];

        var newDuelist = new RecurringDuelist
        {
            Name = template.Item1,
            Weapon = template.Item2,
            Level = Math.Max(1, player.Level - 2)
        };

        // Evict oldest entries if over cap
        if (_playerDuelists.Count >= MaxPlayerDuelists)
        {
            var firstKey = _playerDuelists.Keys.First();
            _playerDuelists.Remove(firstKey);
        }
        _playerDuelists[playerId] = newDuelist;
        return newDuelist;
    }

    /// <summary>
    /// 1.2.3: a duelist's weapon is saved as a Loc key and shown in the player's language.
    /// Saves from before 1.2.3 hold the English name, which is shown as it is.
    /// </summary>
    internal static string ShownDuelistWeapon(string weapon) =>
        !string.IsNullOrEmpty(weapon) && Loc.Has(weapon) ? Loc.Get(weapon) : weapon;

    private void SaveDuelistProgress(Character player, RecurringDuelist duelist)
    {
        string playerId = player.ID ?? player.Name;
        _playerDuelists[playerId] = duelist;
    }

    /// <summary>
    /// Get recurring duelist data for save system (public accessor)
    /// </summary>
    public static (string Name, string Weapon, int Level, int TimesEncountered, int PlayerWins, int PlayerLosses, bool WasInsulted, bool IsDead)? GetRecurringDuelist(string playerId)
    {
        if (_playerDuelists.TryGetValue(playerId, out var duelist))
        {
            return (duelist.Name, duelist.Weapon, duelist.Level, duelist.TimesEncountered,
                    duelist.PlayerWins, duelist.PlayerLosses, duelist.WasInsulted, duelist.IsDead);
        }
        return null;
    }

    /// <summary>
    /// Restore recurring duelist data from save system
    /// </summary>
    public static void RestoreRecurringDuelist(string playerId, string name, string weapon, int level,
                                                int timesEncountered, int playerWins, int playerLosses,
                                                bool wasInsulted, bool isDead)
    {
        _playerDuelists[playerId] = new RecurringDuelist
        {
            Name = name,
            Weapon = weapon,
            Level = level,
            TimesEncountered = timesEncountered,
            PlayerWins = playerWins,
            PlayerLosses = playerLosses,
            WasInsulted = wasInsulted,
            IsDead = isDead
        };
    }

    /// <summary>
    /// Treasure chest encounter - Classic Pascal treasure mechanics
    /// </summary>
    private async Task TreasureChestEncounter()
    {
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.treasure_chest_header"));
        terminal.WriteLine("");

        terminal.WriteLine(Loc.Get("dungeon.treasure_chest_discover"), "cyan");
        terminal.WriteLine("");

        var currentPlayer = GetCurrentPlayer();

        // 70% good, 20% trap, 10% mimic. v1.1.13: rolled before the prompt, so a search finds what is there.
        var chestRoll = dungeonRandom.Next(10);
        bool searched = false;
        string choice;
        while (true)
        {
            if (searched)
                EmitChoices("treasure_chest", Loc.Get("dungeon.choice.treasure_chest.title"), ("O", Loc.Get("dungeon.choice.treasure_chest.open"), "treasure"), ("L", Loc.Get("dungeon.choice.treasure_chest.leave_it"), "info"));
            else
                EmitChoices("treasure_chest", Loc.Get("dungeon.choice.treasure_chest.title"),
                    ("O", Loc.Get("dungeon.choice.treasure_chest.open"), "treasure"),
                    ("S", Loc.Get("dungeon.choice.treasure_chest.search_for_traps"), "info"),
                    ("L", Loc.Get("dungeon.choice.treasure_chest.leave_it"), "info"));
            choice = await terminal.GetValidChoice(
                Loc.Get(searched ? "dungeon.treasure_chest_choice_searched" : "dungeon.treasure_chest_choice"),
                searched ? new[] { "O", "L" } : new[] { "O", "S", "L" }, "L");
            if (choice != "S") break;
            // v1.1.13: Search for Traps, once per chest; costs nothing
            searched = true;
            chestRoll = SearchChestForTraps(currentPlayer, chestRoll);
        }
        SpendRoomEvent();

        if (choice == "O")
        {
            // Track chest opened for achievements
            currentPlayer.Statistics.RecordChestOpened();

            if (chestRoll < 7)
            {
                // Good treasure!
                // XP scaled to be roughly equivalent to 1-2 monster kills at this level
                // Monster XP at level L = L^1.5 * 15, so chest gives about 1.5x that
                long goldFound = currentDungeonLevel * 150 + dungeonRandom.Next(currentDungeonLevel * 100);
                long expGained = (long)(Math.Pow(currentDungeonLevel, 1.5) * 20) + dungeonRandom.Next(currentDungeonLevel * 5);

                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.chest_opens_treasure"));

                var (chestXP, chestGold) = AwardDungeonReward(expGained, goldFound, "dungeon.reward_src_treasure_chest");

                if (teammates.Count > 0)
                {
                    terminal.WriteLine(Loc.Get("dungeon.chest_party_finds", goldFound, expGained));
                    terminal.WriteLine(Loc.Get("dungeon.chest_your_share", $"{chestGold:N0}", $"{chestXP:N0}"));
                    BroadcastDungeonEvent(lang => $"\u001b[93m  {Loc.GetIn(lang, "dungeon.bc_chest_opened")}\u001b[0m");
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.chest_find_gold", goldFound));
                    terminal.WriteLine(Loc.Get("dungeon.chest_gain_exp", expGained));
                }

                // Crafting material chance from treasure chests
                var eligibleMaterials = GameConfig.GetMaterialsForFloor(currentDungeonLevel);
                if (eligibleMaterials.Count > 0 && dungeonRandom.NextDouble() < GameConfig.MaterialDropChanceTreasure)
                {
                    var material = eligibleMaterials[dungeonRandom.Next(eligibleMaterials.Count)];
                    currentPlayer.AddMaterial(material.Id, 1);
                    terminal.WriteLine("");
                    terminal.SetColor(material.Color);
                    terminal.WriteLine(Loc.Get("dungeon.chest_discover_material", material.LocName));
                    terminal.SetColor("gray");
                    foreach (var row in material.QuotedDescriptionRows("")) terminal.WriteLine(row);
                }
                CountAldricsTreasure(currentPlayer);
            }
            else if (chestRoll < 9)
            {
                // Trap!
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.chest_trap"));
                BroadcastDungeonEvent(lang => $"\u001b[91m  {Loc.GetIn(lang, "dungeon.bc_chest_trapped")}\u001b[0m");

                // Check for evasion based on agility
                if (TryEvadeTrap(currentPlayer))
                {
                    terminal.SetColor("green");
                    terminal.WriteLine(Loc.Get("dungeon.chest_leap_back"));
                    terminal.WriteLine(Loc.Get("dungeon.chest_reflexes_saved", currentPlayer.Agility));
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.chest_no_react"), "yellow");
                    var trapType = dungeonRandom.Next(3);
                    switch (trapType)
                    {
                        case 0:
                            var poisonDmg = ApplyTrapResistBuff(currentPlayer, currentDungeonLevel * 5);   // 1.3.2: the Prison buff
                            currentPlayer.HP = Math.Max(1, currentPlayer.HP - poisonDmg);
                            terminal.WriteLine(Loc.Get("dungeon.chest_poison_gas", poisonDmg));
                            // v0.61.1 Marsh Toad rolls to absorb.
                            if (currentPlayer.TryResistPoison())
                            {
                                terminal.WriteLine(Loc.Get("dungeon.toad_resist_poison"), "bright_green");
                            }
                            else
                            {
                                currentPlayer.Poison = Math.Max(currentPlayer.Poison, 1);
                                currentPlayer.PoisonTurns = Math.Max(currentPlayer.PoisonTurns, 5 + currentDungeonLevel / 5);
                                terminal.WriteLine(Loc.Get("dungeon.chest_poisoned"), "magenta");
                            }
                            break;
                        case 1:
                            var spikeDmg = ApplyTrapResistBuff(currentPlayer, currentDungeonLevel * 8);
                            currentPlayer.HP = Math.Max(1, currentPlayer.HP - spikeDmg);
                            terminal.WriteLine(Loc.Get("dungeon.chest_spikes", spikeDmg));
                            break;
                        case 2:
                            var goldLost = currentPlayer.Gold / 10;
                            currentPlayer.Gold -= goldLost;
                            terminal.WriteLine(Loc.Get("dungeon.chest_acid", goldLost));
                            break;
                    }
                }
            }
            else
            {
                // Mimic! (triggers combat)
                terminal.SetColor("bright_red");
                terminal.WriteLine(Loc.Get("dungeon.chest_mimic"));
                BroadcastDungeonEvent(lang => $"\u001b[91m  {Loc.GetIn(lang, "dungeon.bc_chest_mimic")}\u001b[0m");
                await Pacing.Wait(1500);

                // Use MonsterGenerator stats so mimics scale like other mini-bosses
                int mimicLevel = currentDungeonLevel;
                long mimicBaseHP = (long)((50 * mimicLevel) + Math.Pow(mimicLevel, 1.2) * 15);
                long mimicHP = (long)(mimicBaseHP * 1.5f); // mini-boss multiplier
                long mimicStr = (long)(((2 * mimicLevel) + Math.Pow(mimicLevel, 1.05) * 1.5) * 1.5f);
                long mimicDef = (long)(((mimicLevel) + Math.Pow(mimicLevel, 1.02) * 0.5) * 1.5f);
                long mimicPunch = (long)(((mimicLevel) + Math.Pow(mimicLevel, 1.02) * 0.5) * 1.5f);
                long mimicWeapPow = (long)(((1.5 * mimicLevel) + Math.Pow(mimicLevel, 1.05) * 1) * 1.5f);
                long mimicArmPow = (long)(((0.5 * mimicLevel) + Math.Pow(mimicLevel, 1.02) * 0.3) * 1.5f * 0.7f);
                var mimic = Monster.CreateMonster(
                    mimicLevel, "Mimic",
                    mimicHP, mimicStr, mimicDef,
                    Loc.Get("dungeon.cry.fooled_you"), false, false, Loc.Get("dungeon.gear.teeth"), Loc.Get("dungeon.gear.wooden_shell"),
                    false, false, mimicPunch, mimicArmPow, mimicWeapPow
                );
                mimic.IsMiniBoss = true;  // Mimics are elite encounters, not floor bosses
                mimic.Level = mimicLevel;

                var combatEngine = new CombatEngine(terminal);
                var combatResult = await combatEngine.PlayerVsMonster(currentPlayer, mimic, teammates);

                // Check if player should return to temple after resurrection
                if (combatResult.ShouldReturnToTemple)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                    await Pacing.Wait(2000);
                    await NavigateToLocation(GameLocation.Temple);
                    return;
                }
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.chest_leave_alone"), "gray");
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Strangers encounter - Band of rogues/orcs (from Pascal DUNGEV2.PAS)
    /// </summary>
    private async Task StrangersEncounter()
    {
        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("dungeon.strangers_header"));
        terminal.WriteLine("");

        var currentPlayer = GetCurrentPlayer();
        var groupType = dungeonRandom.Next(4);
        string groupName;
        string groupKey;   // v1.2.5: the leader's stored name is built from the English group word
        string[] memberTypes;

        switch (groupType)
        {
            case 0:
                groupName = Loc.Get("dungeon.strangers_orcs");
                groupKey = "dungeon.strangers_orcs";
                memberTypes = new[] { "Orc", "Half-Orc", "Orc Raider" };
                terminal.WriteLine(Loc.Get("dungeon.strangers_orcs_desc"), "gray");
                terminal.WriteLine(Loc.Get("dungeon.strangers_orcs_arms"), "gray");
                break;
            case 1:
                groupName = Loc.Get("dungeon.strangers_trolls");
                groupKey = "dungeon.strangers_trolls";
                memberTypes = new[] { "Troll", "Half-Troll", "Lumber-Troll" };
                terminal.WriteLine(Loc.Get("dungeon.strangers_trolls_desc"), "green");
                terminal.WriteLine(Loc.Get("dungeon.strangers_trolls_arms"), "gray");
                break;
            case 2:
                groupName = Loc.Get("dungeon.strangers_rogues");
                groupKey = "dungeon.strangers_rogues";
                memberTypes = new[] { "Rogue", "Thief", "Pirate" };
                terminal.WriteLine(Loc.Get("dungeon.strangers_rogues_desc"), "cyan");
                terminal.WriteLine(Loc.Get("dungeon.strangers_rogues_arms"), "gray");
                break;
            default:
                groupName = Loc.Get("dungeon.strangers_dwarves");
                groupKey = "dungeon.strangers_dwarves";
                memberTypes = new[] { "Dwarf", "Dwarf Warrior", "Dwarf Scout" };
                terminal.WriteLine(Loc.Get("dungeon.strangers_dwarves_desc"), "yellow");
                terminal.WriteLine(Loc.Get("dungeon.strangers_dwarves_arms"), "gray");
                break;
        }

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.strangers_demand_gold"), "white");
        terminal.WriteLine("");

        var choice = await terminal.GetValidChoice(Loc.Get("dungeon.strangers_choice"), new[] { "F", "P", "E" }, "E"); // v1.1.13: a typo asks again

        if (choice.ToUpper() == "F")
        {
            terminal.WriteLine(Loc.Get("dungeon.strangers_draw_weapon"), "yellow");
            await Pacing.Wait(1500);

            // Create the group
            int groupSize = dungeonRandom.Next(3, 6);
            var monsters = new List<Monster>();

            for (int i = 0; i < groupSize; i++)
            {
                var name = memberTypes[dungeonRandom.Next(memberTypes.Length)];
                if (i == 0) name = name + " Leader";

                var monster = Monster.CreateMonster(
                    currentDungeonLevel, name,
                    currentDungeonLevel * (i == 0 ? 8 : 4),
                    currentDungeonLevel * 2, 0,
                    Loc.Get("dungeon.phrase_default_2"), false, false, Loc.Get("item.slot.weapon"), Loc.Get("item.slot.armor"),
                    false, false, currentDungeonLevel * 2, currentDungeonLevel, currentDungeonLevel * 2
                );
                monster.Level = currentDungeonLevel;
                if (i == 0) monster.IsMiniBoss = true;  // Group leaders are elites, not floor bosses
                monsters.Add(monster);
            }

            PrepareRoom(monsters);
            var combatEngine = new CombatEngine(terminal);
            var combatResult = await combatEngine.PlayerVsMonsters(currentPlayer, monsters, teammates, offerMonkEncounter: false);
            DropFallenGroupedPlayers(); // v1.2 (design item B)

            // Check if player should return to temple after resurrection
            if (combatResult.ShouldReturnToTemple)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }
        }
        else if (choice.ToUpper() == "P")
        {
            long bribe = currentDungeonLevel * 500 + dungeonRandom.Next(1000);
            if (currentPlayer.Gold >= bribe)
            {
                currentPlayer.Gold -= bribe;
                terminal.WriteLine(Loc.Get("dungeon.strangers_pay_bribe", bribe), "yellow");
                terminal.WriteLine(Loc.Get("dungeon.strangers_leave_peace", groupName), "gray");
            }
            else
            {
                terminal.WriteLine(Loc.Get("ui.not_enough_gold"), "red");
                terminal.WriteLine(Loc.Get("dungeon.strangers_attack_anyway"), "red");
                await Pacing.Wait(1500);
                // Trigger simplified combat
                var monster = Monster.CreateMonster(
                    currentDungeonLevel, $"{Loc.GetIn("en", groupKey).Substring(0, 1).ToUpper()}{Loc.GetIn("en", groupKey).Substring(1)} Leader",   // v1.2.5: English, shown by MonsterNames
                    currentDungeonLevel * 10, currentDungeonLevel * 3, 0,
                    Loc.Get("dungeon.cry.no_gold_death"), false, false, Loc.Get("item.slot.weapon"), Loc.Get("item.slot.armor"),
                    false, false, currentDungeonLevel * 3, currentDungeonLevel * 2, currentDungeonLevel * 2
                );
                var attackers = new List<Monster> { monster };
                PrepareRoom(attackers);
                var combatEngine = new CombatEngine(terminal);
                var combatResult = await combatEngine.PlayerVsMonsters(currentPlayer, attackers, teammates);

                // Check if player should return to temple after resurrection
                if (combatResult.ShouldReturnToTemple)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                    await Pacing.Wait(2000);
                    await NavigateToLocation(GameLocation.Temple);
                    return;
                }
            }
        }
        else
        {
            // Escape attempt - 60% chance
            if (dungeonRandom.NextDouble() < 0.6)
            {
                terminal.WriteLine(Loc.Get("dungeon.strangers_escape_success"), "green");
            }
            else
            {
                terminal.WriteLine(Loc.Get("dungeon.strangers_escape_fail"), "red");
                long stolen = currentPlayer.Gold / 5;
                currentPlayer.Gold -= stolen;
                terminal.WriteLine(Loc.Get("dungeon.strangers_steal_gold", stolen), "red");
            }
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Harassed woman encounter - Moral choice event (from Pascal DUNGEVC.PAS)
    /// </summary>
    private async Task HarassedWomanEncounter()
    {
        terminal.SetColor("magenta");
        terminal.WriteLine(GameConfig.ScreenReaderMode ? Loc.Get("dungeon.damsel_header_sr") : Loc.Get("dungeon.damsel_header_visual"));
        terminal.WriteLine("");

        terminal.WriteLine(Loc.Get("dungeon.damsel_screams"), "white");
        terminal.WriteLine(Loc.Get("dungeon.damsel_harassed"), "gray");
        terminal.WriteLine("");

        var choice = await terminal.GetValidChoice(Loc.Get("dungeon.damsel_choice"), new[] { "H", "I", "J" }, "I"); // v1.1.13: a typo asks again

        var currentPlayer = GetCurrentPlayer();

        if (choice.ToUpper() == "H")
        {
            terminal.WriteLine(Loc.Get("dungeon.damsel_rush_defense"), "green");
            terminal.WriteLine(Loc.Get("dungeon.damsel_unhand_her"), "yellow");
            await Pacing.Wait(1500);

            // Fight ruffians
            var monsters = new List<Monster>();
            int count = dungeonRandom.Next(2, 4);
            for (int i = 0; i < count; i++)
            {
                var name = i == 0 ? "Ruffian Leader" : "Ruffian";
                var monster = Monster.CreateMonster(
                    currentDungeonLevel, name,
                    currentDungeonLevel * (i == 0 ? 6 : 3), currentDungeonLevel * 2, 0,
                    Loc.Get("dungeon.cry.mind_business"), false, false, Loc.Get("dungeon.gear.knife"), Loc.Get("dungeon.gear.rags"),
                    false, false, currentDungeonLevel * 2, currentDungeonLevel, currentDungeonLevel
                );
                monster.Level = currentDungeonLevel;
                monsters.Add(monster);
            }

            PrepareRoom(monsters);
            var combatEngine = new CombatEngine(terminal);
            var combatResult = await combatEngine.PlayerVsMonsters(currentPlayer, monsters, teammates, offerMonkEncounter: false);
            DropFallenGroupedPlayers(); // v1.2 (design item B)

            // Check if player should return to temple after resurrection
            if (combatResult.ShouldReturnToTemple)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }

            // 1.3.18: her thanks are for a won fight, not for leaving it alive
            if (currentPlayer.HP > 0 && combatResult.Outcome == CombatOutcome.Victory)
            {
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.damsel_thanks"), "cyan");
                long reward = currentDungeonLevel * 300 + dungeonRandom.Next(500);
                long chivGain = dungeonRandom.Next(50) + 30;

                terminal.WriteLine(Loc.Get("dungeon.damsel_reward", reward), "yellow");

                currentPlayer.Gold += reward;
                AlignmentSystem.Instance.ChangeAndReport(currentPlayer, (int)chivGain, true, "dungeon.damsel_rescue", terminal, "white");
            }
        }
        else if (choice.ToUpper() == "J")
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.damsel_join_ruffians"));
            terminal.WriteLine(Loc.Get("dungeon.damsel_shameful"));

            long stolen = dungeonRandom.Next(200) + 50;
            long darkGain = dungeonRandom.Next(75) + 50;

            currentPlayer.Gold += stolen;
            AlignmentSystem.Instance.ChangeAndReport(currentPlayer, (int)darkGain, false, "dungeon.damsel_ruffian", terminal, "magenta");

            terminal.WriteLine(Loc.Get("dungeon.damsel_steal", stolen), "yellow");
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.damsel_ignore_1"), "gray");
            terminal.WriteLine(Loc.Get("dungeon.damsel_ignore_2"), "gray");
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Wounded man encounter - Healing quest (from Pascal DUNGEVC.PAS)
    /// </summary>
    private async Task WoundedManEncounter()
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(GameConfig.ScreenReaderMode ? Loc.Get("dungeon.wounded_header_sr") : Loc.Get("dungeon.wounded_header_visual"));
        terminal.WriteLine("");

        terminal.WriteLine(Loc.Get("dungeon.wounded_find"), "white");
        terminal.WriteLine(Loc.Get("dungeon.wounded_bleeding"), "gray");
        terminal.WriteLine(Loc.Get("dungeon.wounded_begs"), "yellow");
        terminal.WriteLine("");

        EmitChoices("wounded_man", Loc.Get("dungeon.choice.wounded_man.title"),
            ("H", Loc.Get("dungeon.choice.wounded_man.heal_him"), "info"),
            ("R", Loc.Get("dungeon.choice.wounded_man.rob_him"), "danger"),
            ("I", Loc.Get("dungeon.choice.wounded_man.ignore"), "info"));
        var choice = await terminal.GetInput(Loc.Get("dungeon.wounded_choice"));

        var currentPlayer = GetCurrentPlayer();

        if (choice.ToUpper() == "H")
        {
            if (currentPlayer.Healing > 0)
            {
                currentPlayer.Healing--;
                terminal.WriteLine(Loc.Get("dungeon.wounded_heal_potion"), "green");
                terminal.WriteLine(Loc.Get("dungeon.wounded_recovers"), "white");

                long reward = currentDungeonLevel * 500 + dungeonRandom.Next(1000);
                long chivGain = dungeonRandom.Next(40) + 20;

                terminal.WriteLine(Loc.Get("dungeon.wounded_reward", reward), "yellow");

                currentPlayer.Gold += reward;
                AlignmentSystem.Instance.ChangeAndReport(currentPlayer, (int)chivGain, true, "dungeon.wounded_heal", terminal, "white");
            }
            else
            {
                terminal.WriteLine(Loc.Get("ui.no_healing_potions_spare"), "red");
                terminal.WriteLine(Loc.Get("dungeon.wounded_bandage"), "gray");

                if (dungeonRandom.NextDouble() < 0.5)
                {
                    terminal.WriteLine(Loc.Get("dungeon.wounded_helps"), "green");
                    AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 10, isGood: true, "dungeon.wounded_bandage"); // v0.57.12: paired movement
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.wounded_dies"), "red");
                }
            }
        }
        else if (choice.ToUpper() == "R")
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.wounded_rob"));

            long stolen = dungeonRandom.Next(500) + 100;
            long darkGain = dungeonRandom.Next(80) + 60;

            terminal.WriteLine(Loc.Get("dungeon.wounded_rob_gold", stolen), "yellow");

            currentPlayer.Gold += stolen;
            AlignmentSystem.Instance.ChangeAndReport(currentPlayer, (int)darkGain, false, "dungeon.wounded_rob", terminal, "magenta");

            terminal.WriteLine(Loc.Get("dungeon.wounded_dies_cursing"), "gray");
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.wounded_leave_1"), "gray");
            terminal.WriteLine(Loc.Get("dungeon.wounded_leave_2"), "gray");
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Mysterious shrine - Random buff or debuff
    /// Also handles Lyris companion recruitment on floor 15
    /// </summary>
    private async Task MysteriousShrine()
    {
        var currentPlayer = GetCurrentPlayer();

        // Check for Lyris companion encounter on floor 15
        if (currentDungeonLevel == 15 && await TryLyrisRecruitment(currentPlayer))
        {
            return; // Lyris encounter handled
        }

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(GameConfig.ScreenReaderMode ? Loc.Get("dungeon.shrine_header_sr") : Loc.Get("dungeon.shrine_header_visual"));
        terminal.WriteLine("");

        terminal.WriteLine(Loc.Get("dungeon.shrine_discover"), "white");
        terminal.WriteLine(Loc.Get("dungeon.shrine_offerings"), "gray");
        terminal.WriteLine("");

        EmitChoices("shrine", Loc.Get("dungeon.choice.shrine.title"),
            ("P", Loc.Get("dungeon.choice.shrine.pray"), "info"),
            ("D", Loc.Get("dungeon.choice.shrine.desecrate"), "danger"),
            ("L", Loc.Get("dungeon.choice.shrine.leave"), "info"));
        var choice = await terminal.GetValidChoice(Loc.Get("dungeon.shrine_choice"), new[] { "P", "D", "L" }, "L"); // v1.1.13: a typo asks again
        SpendRoomEvent();

        if (choice.ToUpper() == "P")
        {
            terminal.WriteLine(Loc.Get("dungeon.shrine_kneel"), "cyan");
            await Pacing.Wait(1500);

            // Random blessing or curse
            var outcome = dungeonRandom.Next(6);
            switch (outcome)
            {
                case 0:
                    terminal.WriteLine(Loc.Get("dungeon.shrine_divine_light"), "bright_yellow");
                    currentPlayer.HP = currentPlayer.MaxHP;
                    terminal.WriteLine(Loc.Get("dungeon.shrine_fully_healed"), "green");
                    BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_shrine_healed", currentPlayer.Name2)}\u001b[0m");
                    break;
                case 1:
                    var strBonus = dungeonRandom.Next(5) + 1;
                    currentPlayer.GrantPermanentStat(StatKind.Strength, strBonus); // 1.2.0: lasting, written to Base
                    terminal.WriteLine(Loc.Get("dungeon.shrine_stronger", strBonus), "green");
                    BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_shrine_strength", currentPlayer.Name2, strBonus)}\u001b[0m");
                    break;
                case 2:
                    var expBonus = 50 + currentDungeonLevel * 15;
                    currentPlayer.Experience += expBonus;
                    terminal.WriteLine(Loc.Get("dungeon.shrine_wisdom", expBonus), "yellow");
                    ShareEventRewardsWithGroup(currentPlayer, 0, expBonus, "dungeon.reward_src_mysterious_shrine");
                    BroadcastDungeonEvent(lang => $"\u001b[33m  {Loc.GetIn(lang, "dungeon.bc_shrine_exp", currentPlayer.Name2, expBonus)}\u001b[0m");
                    break;
                case 3:
                    terminal.WriteLine(Loc.Get("dungeon.shrine_silent"), "gray");
                    terminal.WriteLine(Loc.Get("dungeon.shrine_nothing"), "gray");
                    BroadcastDungeonEvent(lang => $"\u001b[90m  {Loc.GetIn(lang, "dungeon.bc_shrine_nothing", currentPlayer.Name2)}\u001b[0m");
                    break;
                case 4:
                    var hpLoss = currentPlayer.HP / 4;
                    currentPlayer.HP = Math.Max(1, currentPlayer.HP - hpLoss);
                    terminal.WriteLine(Loc.Get("dungeon.shrine_drains"), "red");
                    terminal.WriteLine(Loc.Get("dungeon.shrine_lose_hp", hpLoss), "red");
                    BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_shrine_hp", currentPlayer.Name2, hpLoss)}\u001b[0m");
                    break;
                case 5:
                    var goldLoss = currentPlayer.Gold / 5;
                    currentPlayer.Gold -= goldLoss;
                    terminal.WriteLine(Loc.Get("dungeon.shrine_gold_dissolves"), "red");
                    terminal.WriteLine(Loc.Get("dungeon.shrine_lose_gold", goldLoss), "red");
                    BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_shrine_gold", currentPlayer.Name2, goldLoss)}\u001b[0m");
                    break;
            }
        }
        else if (choice.ToUpper() == "D")
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.shrine_desecrate"));

            long stolen = currentDungeonLevel * 200 + dungeonRandom.Next(500);
            long darkGain = dungeonRandom.Next(50) + 30;

            currentPlayer.Gold += stolen;
            AlignmentSystem.Instance.ChangeAndReport(currentPlayer, (int)darkGain, false, "dungeon.shrine_desecrate", terminal, "magenta");
            stolen = ShareEventRewardsWithGroup(currentPlayer, stolen, 0, "dungeon.reward_src_desecrated_shrine");
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.shrine_desecrate_gold", stolen), "yellow");

            // Chance of angering spirits
            if (dungeonRandom.NextDouble() < 0.3)
            {
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.shrine_angry_spirit"), "bright_red");
                await Pacing.Wait(1500);

                var spirit = Monster.CreateMonster(
                    currentDungeonLevel + 5, "Vengeful Spirit",
                    currentDungeonLevel * 12, currentDungeonLevel * 4, 0,
                    Loc.Get("dungeon.cry.sacrilege"), false, false, Loc.Get("dungeon.gear.spectral_claws"), Loc.Get("dungeon.gear.ethereal_form"),
                    false, false, currentDungeonLevel * 4, currentDungeonLevel * 3, currentDungeonLevel * 3
                );
                spirit.IsMiniBoss = true;  // Vengeful spirits are elite encounters, not floor bosses

                var combatEngine = new CombatEngine(terminal);
                var combatResult = await combatEngine.PlayerVsMonster(currentPlayer, spirit, teammates);

                // Check if player should return to temple after resurrection
                if (combatResult.ShouldReturnToTemple)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                    await Pacing.Wait(2000);
                    await NavigateToLocation(GameLocation.Temple);
                    return;
                }
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.shrine_leave"), "gray");
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Try to recruit Lyris at a floor 15 shrine
    /// Returns true if the encounter was triggered (regardless of recruitment outcome)
    /// </summary>
    private async Task<bool> TryLyrisRecruitment(Character player)
    {
        var companionSystem = UsurperRemake.Systems.CompanionSystem.Instance;
        var lyris = companionSystem.GetCompanion(UsurperRemake.Systems.CompanionId.Lyris);

        // Check if Lyris can be recruited
        if (lyris == null || lyris.IsRecruited || lyris.IsDead || player.Level < lyris.RecruitLevel
            || companionSystem.IsDeparted(UsurperRemake.Systems.CompanionId.Lyris))
        {
            return false;
        }

        // Check if we've already encountered her on this playthrough (story flag)
        var story = StoryProgressionSystem.Instance;
        if (story.HasStoryFlag("lyris_shrine_encounter_complete"))
        {
            return false;
        }

        // Show the encounter
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("dungeon.forgotten_shrine"), "bright_magenta", 66);
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.intro_1"));
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.intro_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.woman_1"));
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.woman_2"));
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.woman_3"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_cyan");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, $"\"{lyris.LocDialogueHint(0)}\"");   // v1.2.5: in the player's language
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.studies"));
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, $"\"{lyris.LocDialogueHint(1)}\"");
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        // Show her details
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.this_is", lyris.Name, lyris.LocTitle));
        terminal.WriteLine(Loc.Get("quest.lyris_shrine.role", InnLocation.RoleName(lyris.CombatRole)));
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("quest.lyris_shrine.abilities", string.Join(", ", lyris.LocAbilities)));
        terminal.WriteLine("");

        terminal.SetColor("gray");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, lyris.LocBackstory);
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_yellow");
        if (IsScreenReader)
        {
            WriteSRMenuOption("R", Loc.Get("dungeon.ask_join"));
            WriteSRMenuOption("T", Loc.Get("dungeon.talk_more"));
            WriteSRMenuOption("L", Loc.Get("dungeon.leave_prayers"));
        }
        else
        {
            terminal.WriteLine($"[R] {Loc.Get("quest.lyris_shrine.option_join")}");
            terminal.WriteLine($"[T] {Loc.Get("quest.lyris_shrine.option_talk")}");
            terminal.WriteLine($"[L] {Loc.Get("quest.lyris_shrine.option_leave")}");
        }
        terminal.WriteLine("");

        var choice = await GetChoice();

        switch (choice.ToUpper())
        {
            case "R":
                bool success = await TryRecruitCompanionInDungeon(
                    UsurperRemake.Systems.CompanionId.Lyris, player);
                if (success)
                {
                    terminal.SetColor("bright_green");
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("quest.lyris_shrine.rises", lyris.Name));
                    terminal.WriteLine(Loc.Get("quest.lyris_shrine.rises_quote"));
                    terminal.WriteLine("");
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("quest.lyris_shrine.warning"));

                    // Generate news
                    NewsSystem.Instance.Newsy(false, Loc.Get("dungeon.news_lyris_found", player.Name2, lyris.Name));
                }
                break;

            case "T":
                terminal.WriteLine("");
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.lyris_shrine.speaks", lyris.Name));
                terminal.WriteLine("");
                terminal.SetColor("white");
                UsurperRemake.UI.UIHelper.WriteWrapped(terminal, lyris.LocDescription);
                terminal.WriteLine("");
                if (!string.IsNullOrEmpty(lyris.PersonalQuestDescription))
                {
                    terminal.SetColor("bright_magenta");
                    terminal.WriteLine(Loc.Get("quest.lyris_shrine.personal_quest", lyris.LocQuestName));
                    UsurperRemake.UI.UIHelper.WriteWrapped(terminal, $"\"{lyris.LocQuestInvitation}\"");
                    terminal.WriteLine("");
                }
                terminal.SetColor("cyan");
                UsurperRemake.UI.UIHelper.WriteWrapped(terminal, $"\"{lyris.LocDialogueHint(2)}\"");
                terminal.WriteLine("");

                // v1.1.15: yesno-convert-a, strict (Y/N)
                if (await terminal.AskYesNoAsync(Loc.Get("quest.lyris_shrine.ask_join_yn")))
                {
                    await TryRecruitCompanionInDungeon(
                        UsurperRemake.Systems.CompanionId.Lyris, player);
                }
                break;

            default:
                terminal.SetColor("gray");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.lyris_shrine.nod_leave", lyris.Name));
                terminal.WriteLine(Loc.Get("quest.lyris_shrine.meet_again"));
                break;
        }

        // Mark encounter as complete
        story.SetStoryFlag("lyris_shrine_encounter_complete", true);
        await terminal.PressAnyKey();
        return true;
    }

    /// <summary>
    /// Apply the Settlement Prison TrapResist buff to incoming trap / puzzle /
    /// riddle damage if active. Player report (v0.61.5): "Prison says -50%
    /// trap damage for 5 combats. I never saw traps in combats." Root cause
    /// was that this buff was only being applied at riddle-failure and
    /// puzzle-failure sites, never at the actual trap-room handler where
    /// real damaging traps live (floor collapse, poison darts, explosive
    /// runes). This helper centralises the mitigation so all five damaging
    /// sites stay in sync and the buff actually does what its description
    /// says. Each call that mitigates decrements the buff charge.
    /// 1.3.2: those sites were the dead TrapEncounter; the live room traps (TriggerTrap: pit, darts, fire) and
    /// chest traps (gas, spikes) now call it too. Gold and experience losses are not damage and are not reduced.
    /// </summary>
    private int ApplyTrapResistBuff(Character player, int rawDamage)
    {
        if (!player.HasSettlementBuff) return rawDamage;
        if (player.SettlementBuffType != (int)UsurperRemake.Systems.SettlementBuffType.TrapResist) return rawDamage;
        if (rawDamage <= 0) return rawDamage;

        int mitigated = (int)(rawDamage * (1f - player.SettlementBuffValue));
        player.SettlementBuffCombats--;
        if (player.SettlementBuffCombats <= 0)
        {
            player.SettlementBuffType = 0;
            player.SettlementBuffValue = 0f;
        }
        return mitigated;
    }

    /// <summary>
    /// Trap encounter - Various dungeon hazards
    /// </summary>
    private async Task TrapEncounter()
    {
        terminal.SetColor("red");
        terminal.WriteLine(GameConfig.ScreenReaderMode ? Loc.Get("dungeon.trap_header_sr") : Loc.Get("dungeon.trap_header_visual"));
        terminal.WriteLine("");

        var currentPlayer = GetCurrentPlayer();

        // Check for evasion based on agility. v1.0.2: trap_no_react gained the
        // stat + odds arguments, and this second trap handler must pass them
        // too or the placeholders render literally.
        int evadeChance = GetTrapEvasionChance(currentPlayer);
        if (TryEvadeTrap(currentPlayer))
        {
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.trap_reflexes_save"));
            terminal.WriteLine(Loc.Get("dungeon.trap_dodge_entirely", currentPlayer.Agility));
            await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
            return;
        }

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.trap_no_react", currentPlayer.Agility, evadeChance));
        await Pacing.Wait(300);

        var trapType = dungeonRandom.Next(5);

        switch (trapType)
        {
            case 0:
                terminal.WriteLine(Loc.Get("dungeon.trap_floor_gives_way"), "white");
                var fallDmg = currentDungeonLevel * 3 + dungeonRandom.Next(10);
                fallDmg = ApplyTrapResistBuff(currentPlayer, fallDmg);
                if (TrapMitigationCheck(currentPlayer, currentPlayer.Agility, "ui.stat_agility")) fallDmg /= 2;
                currentPlayer.HP = Math.Max(1, currentPlayer.HP - fallDmg);
                terminal.WriteLine(Loc.Get("dungeon.trap_fall_damage", fallDmg), "red");
                break;
            case 1:
                PoisonDarts(currentPlayer);
                break;

            case 2:
                terminal.WriteLine(Loc.Get("dungeon.trap_rune_explodes"), "bright_magenta");
                var runeDmg = currentDungeonLevel * 5 + dungeonRandom.Next(15);
                runeDmg = ApplyTrapResistBuff(currentPlayer, runeDmg);
                if (TrapMitigationCheck(currentPlayer, currentPlayer.Wisdom, "ui.stat_wisdom")) runeDmg /= 2;
                currentPlayer.HP = Math.Max(1, currentPlayer.HP - runeDmg);
                terminal.WriteLine(Loc.Get("dungeon.trap_magic_damage", runeDmg), "red");
                break;
            case 3:
                terminal.WriteLine(Loc.Get("dungeon.trap_net_falls"), "white");
                terminal.WriteLine(Loc.Get("dungeon.trap_struggle_free"), "gray");
                // Could implement time/turn penalty here
                break;
            case 4:
                terminal.WriteLine(Loc.Get("dungeon.trap_tripwire"), "white");
                terminal.WriteLine(Loc.Get("dungeon.trap_broken_nothing"), "green");
                terminal.WriteLine(Loc.Get("dungeon.trap_find_gold"), "yellow");
                currentPlayer.Gold += currentDungeonLevel * 50;
                break;
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Ancient scroll encounter - Magic scroll discovery
    /// </summary>
    private async Task AncientScrollEncounter()
    {
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.ancient_scroll_header"));
        terminal.WriteLine("");

        terminal.WriteLine(Loc.Get("dungeon.ancient_scroll_discover"), "white");
        terminal.WriteLine(Loc.Get("dungeon.ancient_scroll_symbols"), "gray");

        await HandleMagicScroll();

        await terminal.PressAnyKey();   // 1.3.11 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Gambling ghost encounter - Risk/reward minigame
    /// </summary>
    private async Task GamblingGhostEncounter()
    {
        terminal.SetColor("bright_white");
        terminal.WriteLine(Loc.Get("dungeon.ghost_header"));
        terminal.WriteLine("");

        terminal.WriteLine(Loc.Get("dungeon.ghost_appears"), "cyan");
        terminal.WriteLine(Loc.Get("dungeon.ghost_dice"), "gray");
        terminal.WriteLine("");

        var currentPlayer = GetCurrentPlayer();
        long minBet = 100;
        long maxBet = currentPlayer.Gold / 2;

        if (maxBet < minBet)
        {
            terminal.WriteLine(Loc.Get("dungeon.ghost_no_gold", minBet * 2), "yellow");
            terminal.WriteLine(Loc.Get("dungeon.ghost_fades_disappointed"), "gray");
            await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
            return;
        }

        terminal.WriteLine(Loc.Get("dungeon.ghost_place_bet", minBet, maxBet), "yellow");
        var betStr = await terminal.GetInput(Loc.Get("dungeon.ghost_bet_prompt"));

        bool parsed = long.TryParse(betStr, out long bet);
        if (!parsed || bet < minBet || bet > maxBet)
        {
            if (!parsed || bet != 0)
                terminal.WriteLine(Loc.Get("dungeon.ghost_invalid_bet"), "yellow");
            terminal.WriteLine(Loc.Get("dungeon.ghost_fades"), "gray");
            await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
            return;
        }

        terminal.WriteLine(Loc.Get("dungeon.ghost_you_bet", bet), "white");
        terminal.WriteLine(Loc.Get("dungeon.ghost_rolls"), "gray");
        await Pacing.Wait(1500);

        var ghostRoll = dungeonRandom.Next(1, 7) + dungeonRandom.Next(1, 7);
        terminal.WriteLine(Loc.Get("dungeon.ghost_roll_result", ghostRoll), "cyan");

        terminal.WriteLine(Loc.Get("dungeon.ghost_your_turn"), "gray");
        await Pacing.Wait(1000);

        var playerRoll = dungeonRandom.Next(1, 7) + dungeonRandom.Next(1, 7);
        terminal.WriteLine(Loc.Get("dungeon.ghost_player_roll", playerRoll), "yellow");

        if (playerRoll > ghostRoll)
        {
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.ghost_you_win"));
            terminal.WriteLine(Loc.Get("dungeon.ghost_pays", bet), "yellow");
            currentPlayer.Gold += bet;
        }
        else if (playerRoll < ghostRoll)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.ghost_you_lose"));
            terminal.WriteLine(Loc.Get("dungeon.ghost_cackles"), "yellow");
            currentPlayer.Gold -= bet;
        }
        else
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.ghost_tie"));
        }

        terminal.WriteLine(Loc.Get("dungeon.ghost_fades_shadows"), "gray");
        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    /// <summary>
    /// Potion cache encounter - find random potions
    /// </summary>
    private async Task PotionCacheEncounter()
    {
        terminal.SetColor("bright_green");
        terminal.WriteLine(GameConfig.ScreenReaderMode ? Loc.Get("dungeon.potion_cache_header_sr") : $"✚ {Loc.Get("dungeon.potion_cache_header")} ✚");
        terminal.WriteLine("");

        var currentPlayer = GetCurrentPlayer();

        // Random potion messages
        string[] messages = new[]
        {
            Loc.Get("dungeon.potion_cache_msg_1"),
            Loc.Get("dungeon.potion_cache_msg_2"),
            Loc.Get("dungeon.potion_cache_msg_3"),
            Loc.Get("dungeon.potion_cache_msg_4"),
            Loc.Get("dungeon.potion_cache_msg_5")
        };

        terminal.WriteLine(messages[dungeonRandom.Next(messages.Length)], "cyan");
        terminal.WriteLine("");

        // Give 1-5 potions, but don't exceed max
        // Mana classes can find mana potions too — healing potions prioritized, overflow goes to mana
        int potionsFound = dungeonRandom.Next(1, 6);
        int hpRoom = currentPlayer.MaxPotions - (int)currentPlayer.Healing;
        int mpRoom = currentPlayer.IsManaClass ? currentPlayer.MaxManaPotions - (int)currentPlayer.ManaPotions : 0;

        if (hpRoom <= 0 && mpRoom <= 0)
        {
            terminal.WriteLine(Loc.Get("dungeon.potion_cache_max"), "yellow");
            terminal.WriteLine(Loc.Get("dungeon.potion_cache_leave"), "gray");
        }
        else
        {
            int hpGained = Math.Min(potionsFound, Math.Max(0, hpRoom));
            int leftover = potionsFound - hpGained;
            int mpGained = Math.Min(leftover, Math.Max(0, mpRoom));

            if (hpGained > 0)
            {
                currentPlayer.Healing += hpGained;
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.potion_cache_collect", hpGained));
            }
            if (mpGained > 0)
            {
                currentPlayer.ManaPotions += mpGained;
                terminal.SetColor("blue");
                terminal.WriteLine(Loc.Get("dungeon.find_mana_potions", mpGained));
            }

            terminal.WriteLine(Loc.Get("dungeon.potion_cache_count", currentPlayer.Healing, currentPlayer.MaxPotions), "cyan");
            if (currentPlayer.IsManaClass)
                terminal.WriteLine(Loc.Get("dungeon.mana_potions_count", currentPlayer.ManaPotions, currentPlayer.MaxManaPotions), "bright_blue");

            int totalGained = hpGained + mpGained;
            if (totalGained < potionsFound)
            {
                terminal.WriteLine(Loc.Get("dungeon.potion_cache_left_behind", potionsFound - totalGained), "gray");
            }
        }

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }
    
    /// <summary>
    /// Merchant encounter - Pascal DUNGEV2.PAS
    /// </summary>
    private async Task MerchantEncounter()
    {
        var player = GetCurrentPlayer();

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("dungeon.merchant"), "green", 55);
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.merchant_appears"));
        terminal.WriteLine(Loc.Get("dungeon.merchant_greeting_text"));
        terminal.WriteLine("");

        string choice;
        while (true)
        {
            choice = (await terminal.GetInput(Loc.Get("dungeon.merchant_trade_or_attack"))).ToUpper();
            if (choice == "T" || choice == "A" || choice == "L" || choice == "")
                break;
        }

        if (choice == "T")
        {
            await MerchantTradeMenu(player);
        }
        else if (choice == "A")
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.merchant_rob"));
            terminal.WriteLine("");
            await Pacing.Wait(1000);

            // Create merchant monster for combat
            var merchant = CreateMerchantMonster();
            var combatEngine = new CombatEngine(terminal);
            var result = await combatEngine.PlayerVsMonster(player, merchant, teammates);

            // Check if player should return to temple after resurrection
            if (result.ShouldReturnToTemple)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }

            if (result.Outcome == CombatOutcome.Victory)
            {
                // Loot the merchant — split among group if in a party
                long totalLoot = currentDungeonLevel * 100 + dungeonRandom.Next(200);
                var aliveGroupMembers = teammates.Where(t => t != null && t.IsAlive && t.IsGroupedPlayer).ToList();

                if (aliveGroupMembers.Count > 0)
                {
                    int totalMembers = 1 + aliveGroupMembers.Count;
                    long goldPerMember = totalLoot / totalMembers;

                    player.Gold += goldPerMember;
                    player.Healing = Math.Min(player.MaxPotions, player.Healing + 3);
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.merchant_loot_split", goldPerMember, totalMembers));

                    foreach (var mate in aliveGroupMembers)
                    {
                        mate.Gold += goldPerMember;
                        mate.Healing = Math.Min(mate.MaxPotions, mate.Healing + 3);
                        mate.Statistics?.RecordGoldChange(mate.Gold);
                        var language = GroupSystem.GetSession(mate.GroupPlayerUsername ?? "")?.Context?.Language ?? GameConfig.Language;
                        mate.RemoteTerminal?.WriteLine(Loc.GetIn(language, "dungeon.merchant_loot", goldPerMember), "yellow");
                        ReportMerchantAttack(mate, mate.RemoteTerminal, language, grouped: true);
                    }
                }
                else
                {
                    player.Gold += totalLoot;
                    player.Healing = Math.Min(player.MaxPotions, player.Healing + 3);
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.merchant_loot", totalLoot));
                }
            }

            // Evil deed (leader always gets darkness — group members handled above) — v0.57.12: paired movement
            ReportMerchantAttack(player, terminal, GameConfig.Language, grouped: false);
        }
        else // L or empty — leave peacefully
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.merchant_goodbye"));
        }

        await terminal.PressAnyKey();
    }

    internal static void ReportMerchantAttack(Character member, TerminalEmulator? screen, string language, bool grouped)
    {
        using var scope = Loc.RenderLanguage(language);
        screen?.WriteLine(Loc.Get("dungeon.merchant_darkness"), "red");
        AlignmentSystem.Instance.ChangeAndReport(member, 10, false,
            grouped ? "dungeon.merchant_rob_group" : "dungeon.merchant_rob_leader", screen, "red");
    }

    private async Task MerchantTradeMenu(Character player)
    {
        // 1.3.11 (K9): the town healing potion price for the player's level, minus 15: level 1 85g, level 50 1335g,
        // level 100 5085g on any floor. The mega potion and the rare items stay by floor.
        int potionPrice = (int)GameConfig.GetHealingPotionCost(player.Level) - 15;
        int megaPotionPrice = currentDungeonLevel * 100;
        int antidotePrice = 75;

        // Generate rare items based on dungeon level
        var rareItems = GenerateMerchantRareItems(currentDungeonLevel);

        bool trading = true;
        while (trading)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("dungeon.merchant_wares"), "green", 55);
            terminal.WriteLine("");

            terminal.SetColor("yellow");
            terminal.WriteLine($"{Loc.Get("ui.gold")}: {player.Gold:N0}");
            terminal.WriteLine($"{Loc.Get("status.potions")}: {player.Healing}/{player.MaxPotions}");
            terminal.SetColor("white");
            terminal.WriteLine($"{Loc.Get("ui.weapon_power")}: {player.WeapPow}  |  {Loc.Get("combat.status_armor_power")}: {player.ArmPow}");
            terminal.WriteLine("");

            WriteSectionHeader(Loc.Get("dungeon.section_supplies"), "white");
            terminal.WriteLine("");

            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("green");
            terminal.Write("1");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.merchant_healing_potion", potionPrice));

            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("bright_green");
            terminal.Write("2");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.merchant_mega_potion", megaPotionPrice));

            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("cyan");
            terminal.Write("3");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.merchant_antidote", antidotePrice, player.Antidotes, player.MaxAntidotes));

            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("yellow");
            terminal.Write("4");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            int potionsToMax = (int)Math.Max(0, player.MaxPotions - player.Healing);
            terminal.WriteLine(potionsToMax > 0
                ? Loc.Get("dungeon.merchant_buy_max", potionPrice * potionsToMax)
                : Loc.Get("dungeon.merchant_buy_max_full"));

            terminal.WriteLine("");
            WriteSectionHeader(Loc.Get("dungeon.section_rare_items"), "bright_magenta");
            terminal.WriteLine("");

            for (int i = 0; i < rareItems.Count; i++)
            {
                var item = rareItems[i];
                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor("bright_magenta");
                terminal.Write($"{(char)('A' + i)}");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor(item.Sold ? "darkgray" : "bright_yellow");
                // v1.2.5: the ware's name in the reader's language; a row too long wraps under the name (one that fits is unchanged)
                string ware = item.Sold
                    ? $"{MerchantItemName(item)} - {Loc.Get("dungeon.sold")}"
                    : $"{MerchantItemName(item)} ({item.Price:N0}g) - {item.Description}";
                var wareRows = UsurperRemake.UI.UIHelper.VisibleLength(ware) + 6 <= UsurperRemake.UI.UIHelper.WrapWidth
                    ? new List<string> { ware }
                    : UsurperRemake.UI.UIHelper.WordWrap(ware, UsurperRemake.UI.UIHelper.WrapWidth, firstLineOffset: 6);
                terminal.WriteLine(wareRows[0]);
                foreach (var more in wareRows.Skip(1)) terminal.WriteLine("      " + more);
            }

            terminal.WriteLine("");
            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("red");
            terminal.Write("L");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.merchant_leave_shop"));

            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("ui.choice"));
            terminal.SetColor("white");

            var choice = (await terminal.GetInput("")).Trim().ToUpper();

            switch (choice)
            {
                case "1":
                    if (player.Healing >= player.MaxPotions)
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("dungeon.merchant_cant_carry_potions"));
                    }
                    else if (player.Gold >= potionPrice)
                    {
                        player.Gold -= potionPrice;
                        player.Healing++;
                        terminal.SetColor("green");
                        terminal.WriteLine(Loc.Get("dungeon.merchant_purchased_potion", player.Healing, player.MaxPotions));
                    }
                    else
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("ui.not_enough_gold_friend"));
                    }
                    await Pacing.Wait(1500);
                    break;

                case "2":
                    if (player.Gold >= megaPotionPrice)
                    {
                        player.Gold -= megaPotionPrice;
                        player.HP = player.MaxHP;
                        terminal.SetColor("bright_green");
                        terminal.WriteLine(Loc.Get("dungeon.merchant_mega_full_heal"));
                        terminal.WriteLine($"{Loc.Get("combat.bar_hp")}: {player.HP}/{player.MaxHP}");
                    }
                    else
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("ui.not_enough_gold_friend"));
                    }
                    await Pacing.Wait(1500);
                    break;

                case "3":
                    if (player.Antidotes >= player.MaxAntidotes)
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("dungeon.merchant_cant_carry_antidotes"));
                    }
                    else if (player.Gold >= antidotePrice)
                    {
                        player.Gold -= antidotePrice;
                        if (player.Poison > 0)
                        {
                            // If poisoned, use immediately
                            player.Poison = 0;
                            player.PoisonTurns = 0;
                            terminal.SetColor("green");
                            terminal.WriteLine(Loc.Get("dungeon.merchant_antidote_cure"));
                        }
                        else
                        {
                            // Store for later use
                            player.Antidotes++;
                            terminal.SetColor("green");
                            terminal.WriteLine(Loc.Get("dungeon.merchant_purchased_antidote", player.Antidotes, player.MaxAntidotes));
                        }
                    }
                    else
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("ui.not_enough_gold_friend"));
                    }
                    await Pacing.Wait(1500);
                    break;

                case "4":
                    int potionsNeeded = Math.Max(0, player.MaxPotions - (int)player.Healing);
                    if (potionsNeeded <= 0)
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("dungeon.merchant_full_potions"));
                    }
                    else
                    {
                        long totalCost = potionsNeeded * potionPrice;
                        if (player.Gold >= totalCost)
                        {
                            player.Gold -= totalCost;
                            player.Healing = player.MaxPotions;
                            terminal.SetColor("green");
                            terminal.WriteLine(Loc.Get("dungeon.merchant_purchased_potions", potionsNeeded, totalCost));
                            terminal.WriteLine(Loc.Get("dungeon.merchant_potions_count", player.Healing, player.MaxPotions));
                        }
                        else
                        {
                            int canAfford = Math.Min((int)(player.Gold / potionPrice), potionsNeeded);
                            if (canAfford > 0)
                            {
                                player.Gold -= canAfford * potionPrice;
                                player.Healing += canAfford;
                                terminal.SetColor("yellow");
                                terminal.WriteLine(Loc.Get("dungeon.merchant_afford_partial", canAfford));
                                terminal.WriteLine(Loc.Get("dungeon.merchant_potions_count", player.Healing, player.MaxPotions));
                            }
                            else
                            {
                                terminal.SetColor("red");
                                terminal.WriteLine(Loc.Get("ui.not_enough_gold_friend"));
                            }
                        }
                    }
                    await Pacing.Wait(1500);
                    break;

                case "A":
                case "B":
                case "C":
                case "D":
                    int itemIndex = choice[0] - 'A';
                    if (itemIndex >= 0 && itemIndex < rareItems.Count)
                    {
                        await PurchaseRareItem(player, rareItems[itemIndex]);
                    }
                    break;

                case "L":
                case "":
                    trading = false;
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("dungeon.merchant_safe_travels"));
                    await Pacing.Wait(1000);
                    break;

                default:
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("dungeon.merchant_invalid"));
                    await Pacing.Wait(1000);
                    break;
            }
        }
    }

    /// <summary>v1.2.5: a merchant ware's name in the reader's language; Name stays the stored English name
    /// (compared for duplicates when the wares are drawn).</summary>
    private static string MerchantItemName(MerchantRareItem item) =>
        item.LootItem != null ? ItemNames.Display(item.LootItem) : ItemNames.Display(item.Name);

    private class MerchantRareItem
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public long Price { get; set; }
        public string Type { get; set; } = ""; // weapon, armor, accessory
        public bool Sold { get; set; } = false;
        public Item? LootItem { get; set; }
    }

    private List<MerchantRareItem> GenerateMerchantRareItems(int level)
    {
        var items = new List<MerchantRareItem>();
        var player = GetCurrentPlayer();
        var playerClass = player.Class;

        // Generate 4 real loot items at guaranteed Uncommon+ rarity
        // Merchant has curated goods — better than random drops but at a premium price
        int attempts = 0;
        int maxAttempts = 50;

        // Item 1: Weapon
        while (attempts++ < maxAttempts)
        {
            var item = LootGenerator.GenerateWeapon(level, playerClass);
            if (item != null && item.Attack > 0)
            {
                item.IsIdentified = true; // Merchant items are always identified
                long merchantPrice = Math.Max(500, (long)(item.Value * 1.5));
                items.Add(new MerchantRareItem
                {
                    Name = item.Name,
                    Description = Loc.Get("dungeon.merchant_stat_atk", item.Attack) + FormatItemBonuses(item),
                    Price = merchantPrice,
                    Type = "weapon",
                    LootItem = item
                });
                break;
            }
        }

        // Item 2: Armor (body/head/legs/etc.)
        attempts = 0;
        while (attempts++ < maxAttempts)
        {
            var item = LootGenerator.GenerateArmor(level, playerClass);
            if (item != null && item.Armor > 0)
            {
                item.IsIdentified = true; // Merchant items are always identified
                long merchantPrice = Math.Max(500, (long)(item.Value * 1.5));
                items.Add(new MerchantRareItem
                {
                    Name = item.Name,
                    Description = Loc.Get("dungeon.merchant_stat_ac", item.Armor) + FormatItemBonuses(item),
                    Price = merchantPrice,
                    Type = "armor",
                    LootItem = item
                });
                break;
            }
        }

        // Item 3: Another weapon or armor (variety)
        attempts = 0;
        while (attempts++ < maxAttempts)
        {
            var item = LootGenerator.GenerateDungeonLoot(level, playerClass);
            if (item != null && (item.Attack > 0 || item.Armor > 0))
            {
                // Avoid duplicates
                if (items.Any(i => i.Name == item.Name)) continue;

                item.IsIdentified = true; // Merchant items are always identified
                long merchantPrice = Math.Max(500, (long)(item.Value * 1.5));
                string stats = item.Type == ObjType.Weapon
                    ? Loc.Get("dungeon.merchant_stat_atk", item.Attack) + FormatItemBonuses(item)
                    : Loc.Get("dungeon.merchant_stat_ac", item.Armor) + FormatItemBonuses(item);
                items.Add(new MerchantRareItem
                {
                    Name = item.Name,
                    Description = stats,
                    Price = merchantPrice,
                    Type = item.Type == ObjType.Weapon ? "weapon" : "armor",
                    LootItem = item
                });
                break;
            }
        }

        // Item 4: Ring or Necklace
        attempts = 0;
        while (attempts++ < maxAttempts)
        {
            Item item;
            if (dungeonRandom.NextDouble() < 0.5)
                item = LootGenerator.GenerateRing(level);
            else
                item = LootGenerator.GenerateNecklace(level);

            if (item != null)
            {
                item.IsIdentified = true; // Merchant items are always identified
                long merchantPrice = Math.Max(300, (long)(item.Value * 1.5));
                string stats = FormatAccessoryStats(item);
                items.Add(new MerchantRareItem
                {
                    Name = item.Name,
                    Description = stats,
                    Price = merchantPrice,
                    Type = "accessory",
                    LootItem = item
                });
                break;
            }
        }

        return items;
    }

    private static string FormatItemBonuses(Item item)
    {
        var bonuses = StatBonusLabels(item);
        if (bonuses.Count > 0) return ", " + string.Join(", ", bonuses);
        return "";
    }

    private static string FormatAccessoryStats(Item item)
    {
        var stats = new List<string>();
        if (item.Attack > 0) stats.Add(Loc.Get("dungeon.merchant_stat_atk", item.Attack));
        if (item.Armor > 0) stats.Add(Loc.Get("dungeon.merchant_stat_ac", item.Armor));
        stats.AddRange(StatBonusLabels(item));
        return stats.Count > 0 ? string.Join(", ", stats) : Loc.Get("dungeon.merchant_accessory");
    }

    /// <summary>1.2.4: an item's stat bonuses ("STR +3"), labelled in the player's language.</summary>
    private static List<string> StatBonusLabels(Item item)
    {
        var bonuses = new List<string>();
        void Add(string key, long value) { if (value != 0) bonuses.Add($"{Loc.Get(key)} {value:+#;-#;0}"); }
        Add("stats.str", item.Strength);
        Add("stats.def", item.Defence);
        Add("stats.dex", item.Dexterity);
        Add("stats.wis", item.Wisdom);
        Add("stats.agi", item.Agility);
        Add("stats.cha", item.Charisma);
        // CON and INT are stored in LootEffects, not as direct Item properties
        Add("stats.con", item.LootEffects?.Where(e => e.EffectType == (int)LootGenerator.SpecialEffect.Constitution).Sum(e => e.Value) ?? 0);
        Add("stats.int", item.LootEffects?.Where(e => e.EffectType == (int)LootGenerator.SpecialEffect.Intelligence).Sum(e => e.Value) ?? 0);
        Add("ui.stat_hp", item.HP);
        Add("ui.stat_mana", item.Mana);
        Add("stats.sta", item.Stamina);
        return bonuses;
    }

    private async Task PurchaseRareItem(Character player, MerchantRareItem item)
    {
        if (item.Sold)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.merchant_item_sold"));
            await Pacing.Wait(1500);
            return;
        }

        if (player.Gold < item.Price)
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.merchant_need_gold", item.Price, MerchantItemName(item)));   // v1.2.5: a long name wraps
            terminal.WriteLine(Loc.Get("dungeon.merchant_come_back"));
            await Pacing.Wait(2000);
            return;
        }

        // 1.3.22: refused before payment when the pack has no room; the merchant keeps the item
        if (item.LootItem != null && !player.HasPackRoom(1, out string packMsg))
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, packMsg);
            await Pacing.Wait(2000);
            return;
        }

        // Show item comparison if it's a weapon or armor
        if (item.LootItem != null)
        {
            terminal.SetColor("white");
            terminal.WriteLine("");
            terminal.WriteLine($"  {MerchantItemName(item)}");
            terminal.SetColor("cyan");
            // 1.2.4: a long stat list wraps at 79 (a row that fits is unchanged).
            foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(item.Description, UsurperRemake.UI.UIHelper.WrapWidth - 2))
                terminal.WriteLine($"  {line}");

            // v1.1.12: the same per-slot comparison as combat loot, not the raw WeapPow/ArmPow totals.
            if (item.LootItem.Type == ObjType.Weapon || item.LootItem.Armor > 0)
                CombatEngine.ShowEquipmentComparison(terminal, item.LootItem, player);
            terminal.WriteLine("");
        }

        terminal.SetColor("cyan");
        // v1.2.4: a long item name and price wrap at 79 (a row that fits is unchanged)
        foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(Loc.Get("dungeon.merchant_purchase_confirm", MerchantItemName(item), item.Price)))
            terminal.WriteLine(line);
        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (await terminal.AskYesNoAsync(""))
        {
            player.Gold -= item.Price;
            item.Sold = true;
            player.Statistics?.RecordPurchase(item.Price);
            player.Statistics?.RecordGoldSpent(item.Price);
            player.Statistics?.RecordGoldChange(player.Gold);
            AchievementSystem.CheckAchievements(player); // v0.61.3: immediate achievement check

            if (item.LootItem != null)
            {
                player.Inventory.Add(item.LootItem);
            }

            terminal.SetColor("bright_yellow");
            terminal.WriteLine("");
            WriteThickDivider(39);
            terminal.SetColor("bright_yellow");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.merchant_acquired", MerchantItemName(item).ToUpper()), "  ");   // v1.2.5: a long name wraps
            WriteThickDivider(39);
            terminal.SetColor("green");
            foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(item.Description, UsurperRemake.UI.UIHelper.WrapWidth))
                terminal.WriteLine(line);
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.merchant_added_inventory"));
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.merchant_fine_choice"));
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.merchant_another_time"));
        }

        await Pacing.Wait(2000);
    }
    
    /// <summary>
    /// Witch Doctor encounter - Pascal DUNGEV2.PAS
    /// </summary>
    private async Task WitchDoctorEncounter()
    {
        terminal.SetColor("magenta");
        terminal.WriteLine(Loc.Get("dungeon.witch_doctor_header"));
        terminal.WriteLine("");

        var currentPlayer = GetCurrentPlayer();
        long cost = currentPlayer.Level * 12500;

        if (currentPlayer.Gold >= cost)
        {
            terminal.WriteLine(Loc.Get("dungeon.witch_doctor_meet"));
            terminal.WriteLine(Loc.Get("dungeon.witch_doctor_demand", cost));
            terminal.WriteLine("");

            var choice = await terminal.GetInput(Loc.Get("dungeon.witch_doctor_prompt"));

            if (choice.ToUpper() == "P")
            {
                currentPlayer.Gold -= cost;
                terminal.WriteLine(Loc.Get("dungeon.witch_doctor_pay"), "yellow");
                terminal.WriteLine(Loc.Get("dungeon.witch_doctor_vanish"));
            }
            else
            {
                // 50% chance to escape
                if (dungeonRandom.Next(2) == 0)
                {
                    terminal.WriteLine(Loc.Get("dungeon.witch_doctor_flee"), "green");
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.witch_doctor_cursed"), "red");

                    // Random curse effect
                    var curseType = dungeonRandom.Next(3);
                    switch (curseType)
                    {
                        case 0:
                            var expLoss = currentPlayer.Level * 1500;
                            currentPlayer.Experience = Math.Max(0, currentPlayer.Experience - expLoss);
                            terminal.WriteLine(Loc.Get("dungeon.witch_doctor_lose_exp", expLoss));
                            break;
                        case 1:
                            var fightLoss = dungeonRandom.Next(5) + 1;
                            currentPlayer.Fights = Math.Max(0, currentPlayer.Fights - fightLoss);
                            terminal.WriteLine(Loc.Get("dungeon.witch_doctor_lose_fights", fightLoss));
                            break;
                        case 2:
                            var pfightLoss = dungeonRandom.Next(3) + 1;
                            currentPlayer.PFights = Math.Max(0, currentPlayer.PFights - pfightLoss);
                            terminal.WriteLine(Loc.Get("dungeon.witch_doctor_lose_pfights", pfightLoss));
                            break;
                    }
                }
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.witch_doctor_no_gold"), "gray");
        }
        
        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }
    
    /// <summary>
    /// Get the plural form of a monster name for display purposes.
    /// Handles common English pluralization rules.
    /// </summary>
    private string GetPluralName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return name;

        // Handle special cases
        var lowerName = name.ToLower();

        // Irregular plurals
        if (lowerName.EndsWith("wolf")) return name.Substring(0, name.Length - 1) + "ves";
        if (lowerName.EndsWith("thief")) return name.Substring(0, name.Length - 1) + "ves";
        if (lowerName.EndsWith("elf")) return name.Substring(0, name.Length - 1) + "ves";
        if (lowerName == "dwarf") return name + "s"; // Dwarfs or Dwarves both acceptable
        if (lowerName.EndsWith("man")) return name.Substring(0, name.Length - 2) + "en";

        // Words ending in s, x, z, ch, sh - add "es"
        if (lowerName.EndsWith("s") || lowerName.EndsWith("x") || lowerName.EndsWith("z") ||
            lowerName.EndsWith("ch") || lowerName.EndsWith("sh"))
            return name + "es";

        // Words ending in consonant + y - change y to ies
        if (lowerName.EndsWith("y") && lowerName.Length > 1)
        {
            char beforeY = lowerName[lowerName.Length - 2];
            if (!"aeiou".Contains(beforeY))
                return name.Substring(0, name.Length - 1) + "ies";
        }

        // Default: just add s
        return name + "s";
    }
    
    // Additional helper methods
    private async Task ShowExplorationText()
    {
        var explorationTexts = new[]
        {
            Loc.Get("dungeon.explore_1"),
            Loc.Get("dungeon.explore_2"),
            Loc.Get("dungeon.explore_3"),
            Loc.Get("dungeon.explore_4"),
            Loc.Get("dungeon.explore_5")
        };

        terminal.WriteLine(explorationTexts[dungeonRandom.Next(explorationTexts.Length)], "gray");
        await Pacing.Wait(2000);
    }
    
    private string GetTerrainDescription(DungeonTerrain terrain)
    {
        return terrain switch
        {
            DungeonTerrain.Underground => Loc.Get("dungeon.terrain_underground"),
            DungeonTerrain.Mountains => Loc.Get("dungeon.terrain_mountains"),
            DungeonTerrain.Desert => Loc.Get("dungeon.terrain_desert"),
            DungeonTerrain.Forest => Loc.Get("dungeon.terrain_forest"),
            DungeonTerrain.Caves => Loc.Get("dungeon.terrain_caves"),
            _ => Loc.Get("dungeon.terrain_unknown")
        };
    }
    
    // Placeholder methods for features to implement
    private async Task DescendDeeper()
    {
        var player = GetCurrentPlayer();
        var playerLevel = player?.Level ?? 1;
        int maxAccessible = Math.Min(maxDungeonLevel, playerLevel + GetFloorReachAllowance(playerLevel));

        // The stairs and level picker share the same travel rule.
        if (OldGodBlocksTravel(player, currentDungeonLevel))
        {
            terminal.WriteLine("", "red");
            terminal.WriteLine(Loc.Get("dungeon.presence_blocks"), "bright_red");
            ShowTravelGate(currentDungeonLevel);
            await Pacing.Wait(2500);
            return;
        }

        // Check if player can descend (limited to player level + 10)
        if (currentDungeonLevel >= maxAccessible)
        {
            terminal.WriteLine(Loc.Get("dungeon.cant_venture_deeper", maxAccessible), "yellow");
            terminal.WriteLine(Loc.Get("dungeon.level_up_access"), "gray");
        }
        else if (currentDungeonLevel < maxDungeonLevel)
        {
            // v1.1.15: Mental before going deeper
            if (!await ConfirmMentalDescent(player))
                return;
            int nextLevel = currentDungeonLevel + 1;
            var floorResult = GenerateOrRestoreFloor(player, nextLevel);
            currentFloor = floorResult.Floor;
            _cameFrom = null;
            lock (teammates)
            {
                currentDungeonLevel = nextLevel;
                RecordPartyArrival(player);
            }
            hasCampedThisFloor = floorResult.RestedOnThisFloor; // v1.1.12: this path never reset it
            if (player != null) { player.CurrentLocation = $"Dungeon Floor {currentDungeonLevel}"; player.LastDungeonFloor = currentDungeonLevel; }
            EndAllWaits();   // 1.3.8 H
            terminal.WriteLine(Loc.Get("dungeon.descend_to", currentDungeonLevel), "yellow");
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.deepest_level"), "red");
        }
        await Pacing.Wait(1500);
        RequestRedisplay();
    }

    private async Task AscendToSurface()
    {
        // No level restrictions for ascending
        if (currentDungeonLevel > 1)
        {
            lock (teammates)
            {
                currentDungeonLevel--;
                RecordPartyArrival(GetCurrentPlayer());
            }
            terminal.WriteLine(Loc.Get("dungeon.ascend_to", currentDungeonLevel), "green");
            EndAllWaits();   // 1.3.8 H
        }
        else
        {
            await NavigateToLocation(GameLocation.MainStreet);
        }
        await Pacing.Wait(1500);
        RequestRedisplay();
    }

    private async Task ManageTeam()
    {
        var player = GetCurrentPlayer();

        // Defensive deduplication — remove any duplicate entries that slipped in
        DeduplicateTeammates();

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("dungeon.party_management"), "bright_cyan", 51);
        terminal.WriteLine("");

        // Check if player has any potential party members (team, spouse, or companions)
        bool hasTeam = !string.IsNullOrEmpty(player.Team);
        bool hasSpouse = UsurperRemake.Systems.RomanceTracker.Instance?.IsMarried == true;
        var companionSystem = UsurperRemake.Systems.CompanionSystem.Instance;
        bool hasAnyCompanions = companionSystem?.GetRecruitedCompanions()?.Any() == true;

        // An empty party can still have saved slot percentages to review or clear.
        bool customSplit = player.TeamXPIsExplicit && !player.TeamXPEvenSplit;
        if (!hasTeam && !hasSpouse && !hasAnyCompanions && teammates.Count == 0 && !customSplit)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.no_one_to_bring"));
            terminal.WriteLine(Loc.Get("dungeon.get_team"));
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("white");
        if (hasTeam)
        {
            terminal.WriteLine(Loc.Get("dungeon.team_label", player.Team));
            terminal.WriteLine(Loc.Get("dungeon.team_turf", (player.CTurf ? Loc.Get("ui.yes") : Loc.Get("ui.no"))));
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.no_team_loved_ones"));
        }
        terminal.WriteLine("");

        // Show current dungeon party
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.current_dungeon_party"));
        terminal.WriteLine(Loc.Get("dungeon.party_line_you", player.DisplayName, player.Level, player.ClassName));
        for (int i = 0; i < teammates.Count; i++)
        {
            var tm = teammates[i];
            string status = tm.IsAlive ? $"{Loc.Get("combat.bar_hp")}: {tm.HP}/{tm.MaxHP}" : Loc.Get("combat.injured");
            string tag = tm.IsGroupedPlayer ? " " + Loc.Get("dungeon.party_tag_player")
                : tm.IsWaiting ? " " + Loc.Get("dungeon.wait_tag") : "";   // 1.3.8 H
            if (tm.IsGroupedPlayer) terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("dungeon.party_line_member", i + 2, tm.DisplayName, tag, tm.Level, tm.ClassName, status));
            if (tm.IsGroupedPlayer) terminal.SetColor("cyan");
        }
        terminal.WriteLine("");

        // Get available NPC teammates from same team (only if player has a team).
        // v0.57.11 (Coosh report: "Lysandra Dawnwhisper is supposed to be in
        // prison but she is also out in a dungeon with spudman"): filter out
        // NPCs with DaysInPrison > 0. Before this fix, an imprisoned NPC
        // still appeared as a recruitable teammate and could be restored
        // onto a dungeon party — producing the contradictory state where the
        // Castle prison list and another player's active dungeon party both
        // showed the same NPC.
        // A world reload may replace the active NPC but the party keeps its wounded original.
        HashSet<object> listedNpcs;
        lock (teammates)
            listedNpcs = teammates.OfType<NPC>().Select(PartyNpcKey).ToHashSet();
        var npcTeammates = new List<NPC>();
        if (!string.IsNullOrEmpty(player.Team))
        {
            npcTeammates = UsurperRemake.Systems.NPCSpawnSystem.Instance.ActiveNPCs
                .Where(n => n.Team == player.Team && n.IsAlive && n.DaysInPrison == 0 && listedNpcs.Add(PartyNpcKey(n)))
                .ToList();
        }

        // Add spouse as potential teammate (if married) — spouse can always join
        // unless dead or imprisoned. Your spouse getting arrested doesn't grant
        // jailbreak privileges.
        NPC? spouseNpc = null;
        var romance = UsurperRemake.Systems.RomanceTracker.Instance;
        if (romance?.IsMarried == true)
        {
            var spouse = romance.PrimarySpouse;
            if (spouse != null)
            {
                var resolvedSpouse = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ResolvePartnerNpc(spouse.NPCId, spouse.NPCName);
                if (resolvedSpouse != null && resolvedSpouse.IsAlive && !resolvedSpouse.IsDead && resolvedSpouse.DaysInPrison == 0
                    && listedNpcs.Add(PartyNpcKey(resolvedSpouse)))
                {
                    spouseNpc = resolvedSpouse;
                    npcTeammates.Insert(0, spouseNpc); // Spouse first in list
                }
            }
        }

        // Add lovers as potential party members too.
        // Dead or imprisoned NPCs cannot join the party (v0.57.11).
        if (romance != null)
        {
            foreach (var lover in romance.CurrentLovers)
            {
                var loverNpc = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ResolvePartnerNpc(lover.NPCId, lover.NPCName);
                if (loverNpc != null && loverNpc.IsAlive && !loverNpc.IsDead && loverNpc.DaysInPrison == 0
                    && listedNpcs.Add(PartyNpcKey(loverNpc)))
                {
                    npcTeammates.Add(loverNpc);
                }
            }
        }

        // Get inactive companions (recruited but not currently in party)
        var inactiveCompanions = companionSystem?.GetInactiveCompanions()?.ToList() ?? new List<UsurperRemake.Systems.Companion>();

        // Show available companions section
        if (inactiveCompanions.Count > 0)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("dungeon.available_companions"));
            for (int i = 0; i < inactiveCompanions.Count; i++)
            {
                var comp = inactiveCompanions[i];
                terminal.SetColor("cyan");
                terminal.WriteLine($"  [C{i + 1}] {comp.Name} ({comp.CombatRole}) - {Loc.Get("dungeon.level_label")} {comp.Level}");
            }
            terminal.WriteLine("");
        }

        if (npcTeammates.Count > 0)
        {
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.available_allies"));
            var balanceSystem = UsurperRemake.Systems.TeamBalanceSystem.Instance;
            for (int i = 0; i < npcTeammates.Count; i++)
            {
                var npc = npcTeammates[i];
                bool isSpouse = spouseNpc != null && npc.ID == spouseNpc.ID;
                bool isLover = romance?.CurrentLovers?.Any(l => l.NPCId == npc.ID) == true;
                long fee = balanceSystem.CalculateEntryFee(player, npc);
                string feeStr = fee > 0 ? $" [{Loc.Get("dungeon.fee_label", fee)}]" : "";

                if (isSpouse)
                {
                    terminal.SetColor("bright_magenta");
                    terminal.WriteLine($"  [{i + 1}] <3 {npc.DisplayName} ({Loc.Get("dungeon.spouse")}) - {Loc.Get("dungeon.level_label")} {npc.Level} {npc.ClassName}");
                    terminal.Write($"      {Loc.Get("dungeon.hp_label")}: {npc.HP}/{npc.MaxHP}");
                    if (fee > 0) { terminal.SetColor("yellow"); terminal.Write(feeStr); }
                    terminal.WriteLine("");
                    terminal.SetColor("green");
                }
                else if (isLover)
                {
                    terminal.SetColor("magenta");
                    terminal.WriteLine($"  [{i + 1}] <3 {npc.DisplayName} ({Loc.Get("dungeon.lover")}) - {Loc.Get("dungeon.level_label")} {npc.Level} {npc.ClassName}");
                    terminal.Write($"      {Loc.Get("dungeon.hp_label")}: {npc.HP}/{npc.MaxHP}");
                    if (fee > 0) { terminal.SetColor("yellow"); terminal.Write(feeStr); }
                    terminal.WriteLine("");
                    terminal.SetColor("green");
                }
                else
                {
                    terminal.WriteLine($"  [{i + 1}] {npc.DisplayName} - {Loc.Get("dungeon.level_label")} {npc.Level} {npc.ClassName}");
                    terminal.Write($"      {Loc.Get("dungeon.hp_label")}: {npc.HP}/{npc.MaxHP}");
                    if (fee > 0) { terminal.SetColor("yellow"); terminal.Write(feeStr); }
                    terminal.WriteLine("");
                    terminal.SetColor("green");
                }
            }
            terminal.WriteLine("");
        }
        else if (teammates.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.no_allies_available"));
            terminal.WriteLine("");
        }

        // Show options
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.options"));
        if (inactiveCompanions.Count > 0 && teammates.Count < 4)
        {
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("C1");
            terminal.SetColor("white");
            terminal.Write("-");
            terminal.SetColor("bright_yellow");
            terminal.Write("C" + inactiveCompanions.Count);
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.add_companion_party"));
        }
        if (npcTeammates.Count > 0 && teammates.Count < 4) // Max 4 teammates + player = 5
        {
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("A");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.add_ally"));
        }
        if (teammates.Count > 0)
        {
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("R");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.remove_ally"));
        }
        if (teammates.Count > 0)
        {
            // Literal [S] label (not the first-letter-as-hotkey pattern) so the loc
            // string is the same in every language and not coupled to the letter S.
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("S");
            terminal.SetColor("white");
            terminal.WriteLine($"] {Loc.Get("dungeon.skills_member_option")}");
        }
        // Match the editor's allocation, including saved percentages on vacant slots.
        int totalPct = customSplit ? player.TeamXPPercent.Sum() : 100;
        terminal.Write("  [");
        terminal.SetColor("bright_yellow");
        terminal.Write("X");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.xp_distribution_pct", totalPct));
        if (customSplit) ShowCombatSplit(player, PresentTeammates());
        terminal.Write("  [");
        terminal.SetColor("bright_yellow");
        terminal.Write("B");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.back_dungeon_menu"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("ui.choice"));
        choice = choice.ToUpper().Trim();

        // Handle companion add (C1, C2, etc.)
        if (choice.StartsWith("C") && choice.Length >= 2)
        {
            if (int.TryParse(choice.Substring(1), out int compIndex) && compIndex >= 1 && compIndex <= inactiveCompanions.Count)
            {
                if (teammates.Count >= 4)
                {
                    terminal.WriteLine(Loc.Get("dungeon.party_full_max4"), "yellow");
                    await Pacing.Wait(1500);
                }
                else
                {
                    await AddCompanionToParty(inactiveCompanions[compIndex - 1]);
                }
            }
            else
            {
                terminal.WriteLine(Loc.Get("dungeon.invalid_companion"), "red");
                await Pacing.Wait(1500);
            }
            return;
        }

        switch (choice)
        {
            case "A":
                if (npcTeammates.Count > 0 && teammates.Count < 4)
                {
                    await AddTeammateToParty(npcTeammates);
                }
                else if (teammates.Count >= 4)
                {
                    terminal.WriteLine(Loc.Get("dungeon.party_full_max4"), "yellow");
                    await Pacing.Wait(1500);
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.no_team_members"), "gray");
                    await Pacing.Wait(1500);
                }
                break;

            case "R":
                if (teammates.Count > 0)
                {
                    await RemoveTeammateFromParty();
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.no_teammates_remove"), "gray");
                    await Pacing.Wait(1500);
                }
                break;

            case "S":
                if (teammates.Count > 0)
                    await PromptManageTeammateSkills();
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.no_teammates_skills"), "gray");
                    await Pacing.Wait(1500);
                }
                return;

            case "X":
                await ShowXPDistributionMenu();
                return;

            case "B":
            default:
                break;
        }
    }

    /// <summary>
    /// Add an inactive companion back to the active party
    /// </summary>
    private async Task AddCompanionToParty(UsurperRemake.Systems.Companion companion)
    {
        var companionSystem = UsurperRemake.Systems.CompanionSystem.Instance;

        // Activate the companion
        if (companionSystem.ActivateCompanion(companion.Id))
        {
            // Get the companion as a Character and add to teammates
            var companionCharacters = companionSystem.GetCompanionsAsCharacters();
            var compChar = companionCharacters.FirstOrDefault(c => c.CompanionId == companion.Id);

            if (compChar != null && !teammates.Any(t => t.CompanionId == companion.Id))
            {
                teammates.Add(compChar);
            }

            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("dungeon.companion_rejoins", companion.Name));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.companion_role", companion.CombatRole));
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.could_not_add", companion.Name));
        }

        await Pacing.Wait(1500);
    }

    // ---------- 1.3.8 H: wait here ----------
    // An ally told to wait keeps its party slot (the cap of 4, the saved id lists and the world sim flag all
    // count it) and carries a runtime mark, Character.WaitingAt (never saved). No fight holds it: the fight
    // copies the party without it (CombatEngine.PlayerVsMonsters). It rejoins when the player walks into its
    // room or calls it back, and catches up when the player leaves the floor or the dungeon, or the session ends.

    /// <summary>Every character this visit marked as waiting, so a mark is dropped even after its owner left
    /// the party.</summary>
    private readonly HashSet<Character> _waitMarked = new(ReferenceEqualityComparer.Instance);

    /// <summary>The allies with the party now: the party list without the ones told to wait.</summary>
    internal List<Character> PresentTeammates()
    {
        List<Character> snap;
        lock (teammates) { snap = new List<Character>(teammates); }
        snap.RemoveAll(t => t == null || t.IsWaiting);
        return snap;
    }

    /// <summary>The party members told to wait, in party order.</summary>
    internal List<Character> WaitingTeammates()
    {
        List<Character> snap;
        lock (teammates) { snap = new List<Character>(teammates); }
        return snap.Where(t => t != null && t.IsWaiting).ToList();
    }

    /// <summary>Who may be told to wait here: only in a cleared room, and only a living ally with the party
    /// that takes orders (not a grouped player, an echo or a mercenary).</summary>
    internal List<Character> AlliesWhoMayWait()
    {
        var room = inRoomMode ? currentFloor?.GetCurrentRoom() : null;
        if (room == null || !room.IsCleared) return new List<Character>();
        return PresentTeammates().Where(t => t.IsAlive && TeammateStances.TakesOrders(t)).ToList();
    }

    private void OrderWait(Character ally)
    {
        var room = currentFloor?.GetCurrentRoom();
        if (room == null) return;
        ally.WaitingAt = new WaitMark(currentDungeonLevel, room.Id);
        _waitMarked.Add(ally);
        terminal.WriteLine(Loc.Get("dungeon.wait_order", ally.DisplayName), "bright_green");
    }

    private void EndWait(Character ally, string key, string color)
    {
        ally.WaitingAt = null;
        _waitMarked.Remove(ally);
        terminal.WriteLine(Loc.Get(key, ally.DisplayName), color);
    }

    /// <summary>The player arrived in a room: an ally waiting there rejoins, one line each.</summary>
    internal bool RejoinWaitersIn(string roomId)
    {
        bool any = false;
        foreach (var t in WaitingTeammates())
        {
            if (t.WaitingAt!.Floor != currentDungeonLevel || t.WaitingAt.RoomId != roomId) continue;
            EndWait(t, "dungeon.wait_rejoins", "bright_green");
            any = true;
        }
        return any;
    }

    /// <summary>The player left the floor or the dungeon: every waiting ally catches up, one line each.</summary>
    internal void EndAllWaits()
    {
        foreach (var t in WaitingTeammates()) EndWait(t, "dungeon.wait_catches_up", "green");
        DropMarksOfLeavers();
    }

    /// <summary>A mark on a character who is no longer in the party is dropped, silently.</summary>
    private void DropMarksOfLeavers()
    {
        foreach (var c in _waitMarked.ToList())
        {
            bool inParty;
            lock (teammates) { inParty = teammates.Contains(c); }
            if (inParty && c.IsWaiting) continue;
            c.WaitingAt = null;
            _waitMarked.Remove(c);
        }
    }

    /// <summary>Before each screen: a waiting ally on another floor catches up (any floor change, whatever moved
    /// the player), and a leaver's mark is dropped.</summary>
    internal void SweepWaitMarks()
    {
        DropMarksOfLeavers();
        foreach (var t in WaitingTeammates())
            if (t.WaitingAt!.Floor != currentDungeonLevel) EndWait(t, "dungeon.wait_catches_up", "green");
    }

    /// <summary>The end of a dungeon visit, whatever ended it: every waiting ally catches up with a line, then
    /// every mark of the visit goes.</summary>
    internal void EndVisitWaits()
    {
        try { EndAllWaits(); } catch { /* the terminal may be gone (a disconnect) */ }
        ForgetWaitMarks();
    }

    /// <summary>Every mark of this visit and of the party list goes, with no line (the start and end of a visit).</summary>
    private void ForgetWaitMarks()
    {
        List<Character> snap;
        lock (teammates) { snap = new List<Character>(teammates); }
        foreach (var c in snap.Concat(_waitMarked))
            if (c != null) c.WaitingAt = null;
        _waitMarked.Clear();
    }

    private async Task PromptWaitHere(List<Character> eligible)
    {
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.wait_pick"), "white");
        for (int i = 0; i < eligible.Count; i++)
        {
            terminal.SetColor("bright_yellow"); terminal.Write($"  [{i + 1}] ");
            terminal.SetColor("white"); terminal.WriteLine(eligible[i].DisplayName);
        }
        terminal.SetColor("cyan");
        var input = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim();
        if (!int.TryParse(input, out int idx) || idx < 1 || idx > eligible.Count) return;
        OrderWait(eligible[idx - 1]);
        await Pacing.Wait(1200);
    }

    private async Task PromptCallBack(List<Character> waiting)
    {
        var ally = waiting.Count == 1 ? waiting[0] : null;
        if (ally == null)
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.wait_call_pick"), "white");
            for (int i = 0; i < waiting.Count; i++)
            {
                terminal.SetColor("bright_yellow"); terminal.Write($"  [{i + 1}] ");
                terminal.SetColor("white"); terminal.WriteLine(waiting[i].DisplayName);
            }
            terminal.SetColor("cyan");
            var input = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim();
            if (!int.TryParse(input, out int idx) || idx < 1 || idx > waiting.Count) return;
            ally = waiting[idx - 1];
        }
        EndWait(ally, "dungeon.wait_called_back", "bright_green");
        await Pacing.Wait(1200);
    }

    /// <summary>
    /// In-dungeon party management: view party stats and manage equipment between fights.
    /// </summary>
    private async Task ManagePartyInDungeon()
    {
        // Electron graphical client — emit party data
        if (GameConfig.ElectronMode)
        {
            var partyData = teammates.Select((tm, i) => new
            {
                index = i + 1,
                name = tm.DisplayName,
                level = tm.Level,
                className = tm.ClassName,
                hp = tm.HP, maxHp = tm.MaxHP,
                mana = tm.IsManaClass ? tm.Mana : 0,
                maxMana = tm.IsManaClass ? tm.MaxMana : 0,
                isManaClass = tm.IsManaClass,
                weapon = tm.GetEquipment(EquipmentSlot.MainHand)?.Name ?? "(none)",
                armor = tm.GetEquipment(EquipmentSlot.Body)?.Name ?? "(none)",
                isCompanion = !tm.IsGroupedPlayer && !tm.IsEcho && !tm.IsMercenary && !tm.IsPet,
            }).ToList();

            ElectronBridge.Emit("party_status", new { members = partyData });

            // Skip text rendering in Electron mode
            ElectronBridge.EmitPressAnyKey();
            await terminal.GetInput(""); // v1.1.14: pause-exempt: Electron branch (shelved client); the overlay already got EmitPressAnyKey
            return;
        }

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("dungeon.party_management_header"), "bright_cyan", 57);
            terminal.WriteLine("");

            // List party members with key stats
            for (int i = 0; i < teammates.Count; i++)
            {
                var tm = teammates[i];
                string hpColor = tm.HP < tm.MaxHP * 0.3 ? "red" : tm.HP < tm.MaxHP * 0.7 ? "yellow" : "bright_green";

                terminal.SetColor("bright_yellow");
                terminal.Write($"  {i + 1}. ");
                terminal.SetColor("white");
                terminal.Write($"{tm.DisplayName} ");
                terminal.SetColor("gray");
                terminal.Write($"{Loc.Get("dungeon.lv_label")}{tm.Level} {tm.ClassName}  ");
                terminal.SetColor(hpColor);
                terminal.Write($"{Loc.Get("dungeon.hp_label")}:{tm.HP}/{tm.MaxHP}");
                if (tm.IsManaClass)
                {
                    terminal.SetColor("cyan");
                    terminal.Write($"  {Loc.Get("dungeon.mp_label")}:{tm.Mana}/{tm.MaxMana}");
                }
                if (tm.IsWaiting)
                {
                    terminal.SetColor("yellow");   // 1.3.8 H: in the stance's place, so the row keeps its width
                    terminal.Write($"  {Loc.Get("dungeon.wait_tag")}");
                }
                else if (TeammateStances.TakesOrders(tm))
                {
                    terminal.SetColor("gray");
                    terminal.Write($"  {Loc.Get("dungeon.stance_label", Loc.Get(TeammateStances.NameKey(TeammateStances.Get(GetCurrentPlayer(), tm))))}");
                }
                terminal.WriteLine("");

                // Show equipped weapon and body armor on one line
                var mainHand = tm.GetEquipment(EquipmentSlot.MainHand);
                var body = tm.GetEquipment(EquipmentSlot.Body);
                terminal.SetColor("darkgray");
                terminal.Write("     ");
                if (mainHand != null)
                {
                    terminal.Write($"{Loc.Get("dungeon.wpn_label")}: ");
                    terminal.SetColor("gray");
                    terminal.Write($"{(mainHand.IsIdentified ? mainHand.Name : "???")}");
                    terminal.SetColor("darkgray");
                }
                if (body != null)
                {
                    terminal.Write($"  {Loc.Get("dungeon.armor_label")}: ");
                    terminal.SetColor("gray");
                    terminal.Write($"{(body.IsIdentified ? body.Name : "???")}");
                }
                terminal.WriteLine("");
            }

            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.WriteLine($"  [B] {Loc.Get("dungeon.belt_option", Loc.Get(GetCurrentPlayer().SharedPotionBelt ? "ui.on" : "ui.off"))}");
            terminal.WriteLine($"  [#] {Loc.Get("dungeon.view_equip_member")}  [S] {Loc.Get("dungeon.skills_member_option")}  [T] {Loc.Get("dungeon.tactics_member_option")}  [I] {Loc.Get("party_inv.menu_dungeon")}  [Q] {Loc.Get("dungeon.back")}");
            // 1.3.8 H: wait here (only in a cleared room, only an ally that takes orders) and call back
            var mayWait = AlliesWhoMayWait();
            var waiting = WaitingTeammates();
            if (mayWait.Count > 0)
                terminal.WriteLine($"  [W] {Loc.Get("dungeon.wait_option")}");
            if (waiting.Count > 0)
                terminal.WriteLine($"  [C] {(waiting.Count == 1 ? Loc.Get("dungeon.wait_call_option", waiting[0].DisplayName) : Loc.Get("dungeon.wait_call_any"))}");
            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("ui.choice"));
            terminal.SetColor("white");

            var choice = (await terminal.ReadLineAsync()).Trim().ToUpper();

            if (choice == "Q" || string.IsNullOrEmpty(choice))
                return;

            if (choice == "W" && mayWait.Count > 0)
            {
                await PromptWaitHere(mayWait);
                continue;
            }
            if (choice == "C" && waiting.Count > 0)
            {
                await PromptCallBack(waiting);
                continue;
            }

            if (choice == "I")
            {
                await ShowPartyInventoryViewer(teammates.ToList());
                continue;
            }

            if (choice == "S")
            {
                await PromptManageTeammateSkills();
                continue;
            }
            if (choice == "T")
            {
                await PromptManageTeammateStance(); // v1.1.3
                continue;
            }
            if (choice == "B")
            {
                var owner = GetCurrentPlayer();
                owner.SharedPotionBelt = !owner.SharedPotionBelt; // v1.1.3 (council ruling 4)
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("dungeon.belt_set", Loc.Get(owner.SharedPotionBelt ? "ui.on" : "ui.off")));
                try { await SaveSystem.Instance.AutoSave(owner); } catch { /* best-effort */ }
                await Pacing.Wait(1500);
                continue;
            }

            if (int.TryParse(choice, out int idx) && idx >= 1 && idx <= teammates.Count)
            {
                var selectedMember = teammates[idx - 1];

                // Other players manage their own gear. Temporary allies cannot keep it.
                if (selectedMember.IsGroupedPlayer)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.other_players_manage_own"));
                    await Pacing.Wait(1500);
                    continue;
                }
                if (selectedMember.IsEcho)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.echo_cannot_manage"));
                    await Pacing.Wait(1500);
                    continue;
                }
                if (selectedMember.IsMercenary || selectedMember.IsPet)
                {
                    terminal.SetColor("yellow");
                    UIHelper.WriteRow(terminal, Loc.Get(selectedMember.IsPet
                        ? "dungeon.beast_cannot_equip" : "dungeon.bodyguard_cannot_equip"));
                    await Pacing.Wait(1500);
                    continue;
                }

                await ManagePartyMemberEquipment(selectedMember);
            }
        }
    }

    /// <summary>
    /// v0.65.1: pick a party member and edit which combat skills they may use. Works for
    /// companions (edits the Companion, consistent with the Inn) and for Team Corner NPCs,
    /// spouses, and echoes (edits the player's per-teammate toggles). Grouped live players
    /// are excluded -- they control their own skills.
    /// </summary>
    /// <summary>v1.1.3 (council ruling 1): pick a party member and set their tactics.</summary>
    private async Task PromptManageTeammateStance()
    {
        var owner = GetCurrentPlayer();
        var eligible = teammates.Where(t => t != null && TeammateStances.TakesOrders(t)).ToList();
        if (eligible.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.skills_no_members"));
            await Pacing.Wait(1500);
            return;
        }
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("dungeon.tactics_pick_header"), "bright_cyan", 51);
        terminal.WriteLine("");
        for (int i = 0; i < eligible.Count; i++)
        {
            var t = eligible[i];
            terminal.SetColor("bright_yellow"); terminal.Write($"  [{i + 1}] ");
            terminal.SetColor("white");
            terminal.WriteLine($"{t.DisplayName} - {Loc.Get(TeammateStances.NameKey(TeammateStances.Get(owner, t)))}");
        }
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        var input = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim();
        if (!int.TryParse(input, out int idx) || idx < 1 || idx > eligible.Count) return;
        var member = eligible[idx - 1];
        var chosen = await PromptStanceChoice(member.DisplayName);
        if (chosen == null) return;
        TeammateStances.Set(owner, TeammateStances.KeyFor(member), chosen.Value);
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("dungeon.stance_set", member.DisplayName, Loc.Get(TeammateStances.NameKey(chosen.Value))));
        try { await SaveSystem.Instance.AutoSave(owner); } catch { /* best-effort */ }
        await Pacing.Wait(1200);
    }

    /// <summary>
    /// 1.3.8 SW: the rows of one stance choice, "  [N] name  description", each at most 79 columns. A row that fits is one
    /// row; a longer description continues on rows indented under its start (the quickbar wrap).
    /// </summary>
    internal static List<string> StanceDescriptionRows(string key, string name, string desc)
    {
        int lead = UsurperRemake.UI.TextWidth.Width($"  [{key}] {name}  ");
        return CombatEngine.WrapQuickbarText(desc, UsurperRemake.UI.UIHelper.WrapWidth - lead);
    }

    /// <summary>1.3.8 SW: write one stance choice row (the dungeon party menu and the Inn share it).</summary>
    internal static void WriteStanceRow(TerminalEmulator terminal, string key, TeammateStance stance)
    {
        string name = Loc.Get(TeammateStances.NameKey(stance));
        var parts = StanceDescriptionRows(key, name, Loc.Get(TeammateStances.NameKey(stance) + ".desc"));
        string pad = new string(' ', UsurperRemake.UI.TextWidth.Width($"  [{key}] {name}  "));
        terminal.SetColor("bright_yellow"); terminal.Write($"  [{key}] ");
        terminal.SetColor("white"); terminal.Write(name);
        terminal.SetColor("gray"); terminal.WriteLine($"  {parts[0]}");
        for (int i = 1; i < parts.Count; i++) terminal.WriteLine(pad + parts[i]);
    }

    /// <summary>The three presets with one line each; null when the player backs out.</summary>
    internal async Task<TeammateStance?> PromptStanceChoice(string memberName)
    {
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.stance_prompt", memberName));
        foreach (var (key, stance) in new[] { ("1", TeammateStance.Aggressive), ("2", TeammateStance.Balanced), ("3", TeammateStance.Cautious) })
        {
            WriteStanceRow(terminal, key, stance);
        }
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        var pick = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim();
        return pick switch { "1" => TeammateStance.Aggressive, "2" => TeammateStance.Balanced, "3" => TeammateStance.Cautious, _ => null };
    }

    private async Task PromptManageTeammateSkills()
    {
        // Grouped LIVE players control their own skills; non-companions need a stable
        // toggle key (companions persist via the Companion object regardless).
        var eligible = teammates.Where(t => t != null && !t.IsGroupedPlayer
            && (t.IsCompanion || !string.IsNullOrEmpty(t.GetSkillToggleKey()))).ToList();
        if (eligible.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.skills_no_members"));
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("dungeon.skills_pick_header"), "bright_cyan", 51);
        terminal.WriteLine("");
        for (int i = 0; i < eligible.Count; i++)
        {
            var t = eligible[i];
            terminal.SetColor("bright_yellow"); terminal.Write($"  [{i + 1}] ");
            terminal.SetColor("white");
            terminal.WriteLine($"{t.DisplayName} - {Loc.Get("dungeon.level_label")} {t.Level} {t.ClassName}");
        }
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        var input = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim();
        if (int.TryParse(input, out int idx) && idx >= 1 && idx <= eligible.Count)
            await ManageTeammateSkills(eligible[idx - 1]);
    }

    /// <summary>
    /// v0.65.1: per-teammate combat-skill editor. Toggling a skill OFF stops the teammate's
    /// AI from using it (it falls back to other skills / basic attacks). Companion edits go
    /// to the Companion object (same store the Inn uses); non-companion edits live on the
    /// player keyed by GetSkillToggleKey. A single AutoSave persists both.
    /// </summary>
    private async Task ManageTeammateSkills(Character teammate)
    {
        var owner = GetCurrentPlayer();
        bool isCompanion = teammate.IsCompanion && teammate.CompanionId.HasValue;
        var companion = isCompanion
            ? UsurperRemake.Systems.CompanionSystem.Instance?.GetCompanion(teammate.CompanionId!.Value)
            : null;
        isCompanion = companion != null;
        string key = teammate.GetSkillToggleKey();

        // Working sets. For a companion these reference the live Companion sets (mutated in
        // place, like the Inn). For non-companions they are copies of the player's stored
        // lists, written back on exit.
        var disabledAbilities = isCompanion
            ? companion!.DisabledAbilities
            : new HashSet<string>(owner.TeammateDisabledAbilities.TryGetValue(key, out var savedA) ? savedA : new List<string>());
        var disabledSpells = isCompanion
            ? companion!.DisabledSpells
            : new HashSet<string>(owner.TeammateDisabledSpells.TryGetValue(key, out var savedS) ? savedS : new List<string>());
        SpellSystem.RemapLegacySageDisabledSpells(teammate, disabledSpells); // v1.1.15: renamed Sage spells show under their new names

        var abilities = ClassAbilitySystem.GetAvailableAbilities(teammate) ?? new();
        var spells = SpellSystem.GetAllSpellsForClass(teammate.Class)
            ?.Where(s => teammate.Level >= SpellSystem.GetLevelRequired(teammate.Class, s.Level))
            .OrderBy(s => s.Level).ToList() ?? new List<SpellSystem.SpellInfo>();

        if (abilities.Count == 0 && spells.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.skills_none", teammate.DisplayName));
            await terminal.PressAnyKey();
            return;
        }

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("dungeon.skills_header", teammate.DisplayName.ToUpper()), "bright_cyan", 57);
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("dungeon.skills_hint")}");
            terminal.WriteLine("");

            int row = 0;
            if (abilities.Count > 0)
            {
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("inn.skills_abilities_header")}");
                foreach (var ab in abilities)
                {
                    row++;
                    WriteSkillToggleRow(row, ab.DisplayName, ab.DisplayDescription, disabledAbilities.Contains(ab.Id));
                }
            }
            if (spells.Count > 0)
            {
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("inn.skills_spells_header")}");
                foreach (var sp in spells)
                {
                    row++;
                    WriteSkillToggleRow(row, sp.DisplayName, sp.DisplayDescription, disabledSpells.Contains(sp.Name));
                }
            }

            terminal.WriteLine("");
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("dungeon.skills_options")}");
            var input = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim().ToUpperInvariant();

            if (input == "" || input == "Q" || input == "B" || input == "0") break;
            if (input == "A") { disabledAbilities.Clear(); disabledSpells.Clear(); continue; }

            if (int.TryParse(input, out int pick) && pick >= 1 && pick <= abilities.Count + spells.Count)
            {
                if (pick <= abilities.Count)
                {
                    var id = abilities[pick - 1].Id;
                    if (!disabledAbilities.Remove(id)) disabledAbilities.Add(id);
                }
                else
                {
                    var nm = spells[pick - 1 - abilities.Count].Name;
                    if (!disabledSpells.Remove(nm)) disabledSpells.Add(nm);
                }
            }
        }

        if (!isCompanion)
        {
            // Write the copies back to the owner dicts; prune empties to keep them tidy.
            if (disabledAbilities.Count > 0) owner.TeammateDisabledAbilities[key] = disabledAbilities.ToList();
            else owner.TeammateDisabledAbilities.Remove(key);
            if (disabledSpells.Count > 0) owner.TeammateDisabledSpells[key] = disabledSpells.ToList();
            else owner.TeammateDisabledSpells.Remove(key);
        }
        // One AutoSave persists companion edits (CompanionSaveData) AND the player dicts.
        try { await SaveSystem.Instance.AutoSave(owner); } catch { /* best-effort */ }
    }

    private void WriteSkillToggleRow(int n, string name, string desc, bool off)
    {
        terminal.SetColor("bright_yellow");
        terminal.Write($"  [{n,2}] ");
        terminal.SetColor(off ? "darkgray" : "bright_green");
        string on = Loc.Get("dungeon.skill_on"), offTag = Loc.Get("dungeon.skill_off");
        int tagWidth = Math.Max(6, Math.Max(TextWidth.Width(on), TextWidth.Width(offTag)) + 1);
        terminal.Write(TextWidth.PadRight(off ? offTag : on, tagWidth));
        terminal.SetColor(off ? "gray" : "white");
        int nameWidth = Math.Max(22, TextWidth.Width(name));
        terminal.Write(TextWidth.PadRight(name, nameWidth));
        terminal.SetColor("darkgray");
        string d = desc ?? "";
        // 1.2.4: the description gets what is left of 79 columns (34 at most), so a long
        // translated name cannot push the row past 79. Widths are display columns, not chars.
        int used = 7 + tagWidth + nameWidth + 1;
        int room = Math.Max(0, Math.Min(34, UsurperRemake.UI.UIHelper.WrapWidth - used));
        if (!IsScreenReader) d = TextWidth.Truncate(d, room);
        terminal.WriteLine($" {d}");
    }

    /// <summary>
    /// Equipment management screen for a single party member in the dungeon.
    /// Uses the shared slot-based equip flow from BaseLocation.
    /// </summary>
    private async Task ManagePartyMemberEquipment(Character target)
    {
        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader($"{Loc.Get("dungeon.equipment_header")}: {target.DisplayName.ToUpper()}", "bright_cyan", 57);
            terminal.WriteLine("");

            // Show target's stats
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("dungeon.level_label")}: {target.Level}  {Loc.Get("dungeon.class_label")}: {target.ClassName}  {Loc.Get("dungeon.race_label")}: {GameConfig.GetLocalizedRaceName(target.Race)}");
            string hpColor = target.HP < target.MaxHP * 0.3 ? "red" : target.HP < target.MaxHP * 0.7 ? "yellow" : "bright_green";
            terminal.SetColor(hpColor);
            terminal.Write($"  {Loc.Get("dungeon.hp_label")}: {target.HP}/{target.MaxHP}");
            if (target.IsManaClass)
            {
                terminal.SetColor("cyan");
                terminal.Write($"  {Loc.Get("dungeon.mp_label")}: {target.Mana}/{target.MaxMana}");
            }
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("stats.str")}: {target.Strength}  {Loc.Get("stats.dex")}: {target.Dexterity}  {Loc.Get("stats.agi")}: {target.Agility}  {Loc.Get("stats.con")}: {target.Constitution}");
            terminal.WriteLine($"  {Loc.Get("stats.int")}: {target.Intelligence}  {Loc.Get("stats.wis")}: {target.Wisdom}  {Loc.Get("stats.cha")}: {target.Charisma}  {Loc.Get("stats.def")}: {target.Defence}");
            terminal.WriteLine("");

            // Show current equipment with stats
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  {Loc.Get("dungeon.equipment_label")}:");
            terminal.SetColor("white");

            DisplayEquipmentSlotWithStats(target, EquipmentSlot.MainHand);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.OffHand);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Head);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Body);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Arms);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Hands);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Legs);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Feet);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Waist);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Face);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Cloak);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.Neck);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.LFinger);
            DisplayEquipmentSlotWithStats(target, EquipmentSlot.RFinger);
            terminal.WriteLine("");

            // Options
            terminal.SetColor("cyan");
            terminal.WriteLine($"  [E] {Loc.Get("dungeon.equip_item")}  [B] {Loc.Get("inn.equip_best")}  [U] {Loc.Get("dungeon.unequip_item")}  [Q] {Loc.Get("dungeon.back")}");
            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("ui.choice"));
            terminal.SetColor("white");

            var choice = (await terminal.ReadLineAsync()).Trim().ToUpper();

            switch (choice)
            {
                case "E":
                    await DungeonEquipItemToMember(target);
                    break;
                case "B":
                    // v0.64.2 (player request): auto-equip best from backpack
                    await RunEquipBestGear(target);
                    break;
                case "U":
                    await DungeonUnequipItemFromMember(target);
                    break;
                case "Q":
                case "":
                    return;
            }
        }
    }

    /// <summary>
    /// Slot-based equip flow for dungeon party members.
    /// </summary>
    private async Task DungeonEquipItemToMember(Character target)
    {
        // v0.64.2 (player request): loop back to the SLOT PICKER after each
        // equip instead of kicking out to the parent menu -- outfitting a
        // naked recruit means many equips in a row. Cancel at the slot picker
        // (Q / 0 / invalid) exits the whole flow.
        while (true)
        {

            terminal.ClearScreen();
            WriteBoxHeader($"{Loc.Get("dungeon.equip_to_header")} {target.DisplayName.ToUpper()}", "bright_cyan", 57);
            terminal.WriteLine("");

            // Step 1: Pick a slot
            var selectedSlot = await PromptForEquipmentSlot(target);
            if (selectedSlot == null) return; // exit: cancel at slot picker

            // Step 2: Get items that match this slot
            var equipmentItems = GetItemsForSlot(selectedSlot.Value);

            if (equipmentItems.Count == 0)
            {
                terminal.WriteLine("");
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.no_items_for_slot"));
                await Pacing.Wait(2000);
                continue;
            }

            // Step 3: Show current item in slot
            terminal.WriteLine("");
            var currentItem = target.GetEquipment(selectedSlot.Value);
            terminal.SetColor("white");
            terminal.Write($"  {Loc.Get("dungeon.current_label")}: ");
            if (currentItem != null)
            {
                terminal.SetColor(currentItem.IsIdentified ? currentItem.GetRarityColor() : "magenta");
                terminal.Write(currentItem.IsIdentified ? ItemNames.Display(currentItem) : Loc.Get("dungeon.unidentified"));
                if (currentItem.IsIdentified) WriteEquipmentStatSummary(currentItem);
                terminal.WriteLine("");
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(Loc.Get("dungeon.empty"));
            }
            terminal.WriteLine("");

            // Step 4: Display matching items with full stats
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("dungeon.available_items")}:");
            terminal.WriteLine("");
            DisplayEquipmentItemList(equipmentItems, target, selectedSlot.Value);

            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.Write($"  {Loc.Get("dungeon.item_number_prompt")}: ");
            terminal.SetColor("white");

            var input = await terminal.ReadLineAsync();
            if (!int.TryParse(input, out int itemIdx) || itemIdx < 1 || itemIdx > equipmentItems.Count)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("ui.cancelled"));
                await Pacing.Wait(1000);
                continue;
            }

            var (selectedItem, wasEquipped, sourceSlot, sourceItem) = equipmentItems[itemIdx - 1];

            // Block unidentified items
            if (!selectedItem.IsIdentified)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.must_identify_first"));
                await Pacing.Wait(2000);
                continue;
            }

            if (!CanGiveGear(target, selectedItem, selectedSlot.Value, wasEquipped))
            {
                await Pacing.Wait(2000);
                continue;
            }

            EquipmentSlot? targetSlot = selectedSlot.Value;

            // Remove from player. v1.1.13: the listed instance, and nothing is equipped if nothing came off
            if (!TakeFromPlayerForEquip(selectedItem, wasEquipped, sourceSlot, sourceItem))
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("team.equip_item_gone", ItemNames.Display(selectedItem)));
                await Pacing.Wait(2000);
                continue;
            }

            // Track displaced items
            var targetInventoryBefore = target.Inventory.Count;

            var result = target.EquipAndRecalculate(selectedItem, targetSlot, out string message);

            if (result)
            {
                // v1.1.13: the give is saved first (player, then NPC) with the displaced items still in the target's
                // bag; then they come back to the player, saved NPC side first. A companion is one player save.
                await SaveGearGivenToNpc(target);
                if (target.Inventory.Count > targetInventoryBefore)
                {
                    var displacedItems = target.Inventory.Skip(targetInventoryBefore).ToList();
                    foreach (var displaced in displacedItems)
                    {
                        target.Inventory.Remove(displaced);
                        currentPlayer.Inventory.Add(displaced);
                    }
                    await SaveGearTakenFromNpc(target);
                }

                terminal.WriteLine("");
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("dungeon.equipped_item", target.DisplayName, ItemNames.Display(selectedItem))}");
                if (!string.IsNullOrEmpty(message))
                {
                    terminal.SetColor("yellow");
                    UsurperRemake.UI.UIHelper.WriteRow(terminal, $"  {message}");
                }
            }
            else
            {
                // Failed - return item to player (v1.1.13: the pack item itself when it came from the pack)
                currentPlayer.Inventory.Add(sourceItem ?? currentPlayer.ConvertEquipmentToLegacyItem(selectedItem));
                terminal.SetColor("red");
                UsurperRemake.UI.UIHelper.WriteRow(terminal, $"  {Loc.Get("dungeon.equip_failed", message)}");
            }

            await Pacing.Wait(2000);
        }
    }

    /// <summary>
    /// Unequip an item from a dungeon party member.
    /// </summary>
    private async Task DungeonUnequipItemFromMember(Character target)
    {
        terminal.ClearScreen();
        WriteBoxHeader($"{Loc.Get("dungeon.unequip_from_header")} {target.DisplayName.ToUpper()}", "bright_cyan", 57);
        terminal.WriteLine("");

        var equippedSlots = new List<(EquipmentSlot slot, Equipment item)>();
        foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
        {
            if (slot == EquipmentSlot.None) continue;
            var item = target.GetEquipment(slot);
            if (item != null)
                equippedSlots.Add((slot, item));
        }

        if (equippedSlots.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.no_equipment", target.DisplayName));
            await Pacing.Wait(2000);
            return;
        }

        int slotWidth = Math.Max(12,
            equippedSlots.Max(s => TextWidth.Width(s.slot.GetDisplayName())));
        for (int i = 0; i < equippedSlots.Count; i++)
        {
            var (slot, item) = equippedSlots[i];
            terminal.SetColor("bright_yellow");
            terminal.Write($"  {i + 1}. ");
            terminal.SetColor("gray");
            terminal.Write(TextWidth.PadRight(slot.GetDisplayName(), slotWidth) + ": ");
            terminal.SetColor(item.GetRarityColor());
            terminal.Write(ItemNames.Display(item));
            WriteEquipmentStatSummary(item);
            terminal.WriteLine("");
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write($"  {Loc.Get("dungeon.unequip_number_prompt")}: ");
        terminal.SetColor("white");

        var input = await terminal.ReadLineAsync();
        if (!int.TryParse(input, out int idx) || idx < 1 || idx > equippedSlots.Count)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.cancelled"));
            await Pacing.Wait(1000);
            return;
        }

        var (selectedSlot, selectedItem) = equippedSlots[idx - 1];

        // 1.3.22: the piece stays on the character when the pack has no room
        if (!currentPlayer.HasPackRoom(1, out string packMsg))
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, packMsg);
            await Pacing.Wait(1500);
            return;
        }

        // Unequip and give to player. v1.1.13: only what came off (a cursed item stays on, and was copied).
        // v1.1.14: and only once this process's claim on the piece lands
        var unequipped = ClaimGearRecovery(target, selectedSlot, selectedItem.Name) ? target.UnequipSlot(selectedSlot) : null;
        if (unequipped == null)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("team.unequip_failed"));
            await Pacing.Wait(1500);
            return;
        }
        target.RecalculateStats();

        var legacyItem = currentPlayer.ConvertEquipmentToLegacyItem(unequipped);
        currentPlayer.Inventory.Add(legacyItem);
        await SaveGearTakenFromNpc(target);   // v1.1.13: NPC side first, then the player (a companion: one player save)

        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("dungeon.took_item_from", ItemNames.Display(selectedItem), target.DisplayName));
        await Pacing.Wait(1500);
    }

    private async Task AddTeammateToParty(List<NPC> available)
    {
        var player = GetCurrentPlayer();
        terminal.WriteLine("");
        terminal.SetColor("white");
        var input = await terminal.GetInput(Loc.Get("dungeon.enter_team_number", available.Count));

        if (int.TryParse(input, out int index) && index >= 1 && index <= available.Count)
        {
            var npc = available[index - 1];
            bool AlreadyJoined() => teammates.OfType<NPC>().Select(PartyNpcKey).Contains(PartyNpcKey(npc));
            lock (teammates)
            {
                if (AlreadyJoined()) return;
            }

            // Check for dungeon entry fee for overleveled NPCs
            var balanceSystem = UsurperRemake.Systems.TeamBalanceSystem.Instance;
            long fee = balanceSystem.CalculateEntryFee(player, npc);

            if (fee > 0)
            {
                // Show fee info
                int levelGap = npc.Level - player.Level;
                terminal.WriteLine("");
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.npc_higher_level", npc.DisplayName, levelGap));
                terminal.WriteLine(Loc.Get("dungeon.npc_demand_fee", fee));
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("dungeon.your_gold", player.Gold));

                if (player.Gold < fee)
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("dungeon.cannot_afford_fee"));
                    await Pacing.Wait(2000);
                    return;
                }

                terminal.WriteLine("");
                terminal.SetColor("cyan");
                // v1.1.15: yesno-convert-a, strict (Y/N)
                if (!await terminal.AskYesNoAsync(Loc.Get("dungeon.pay_fee_confirm", fee)))
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("dungeon.npc_shrugs", npc.DisplayName));
                    await Pacing.Wait(1500);
                    return;
                }
            }

            // v1.2.8 (H3): an NPC that is not on the team comes under the ward by joining the party; told once,
            // here at the joining (asked before it is in the party, so a team member gets no second row)
            bool wardedBeforeJoining = WardSystem.IsWarded(npc);

            // The roster can change while the fee confirmation is on screen.
            lock (teammates)
            {
                if (AlreadyJoined()) return;
                teammates.Add(npc);
                player.Gold -= fee;
            }

            if (fee > 0)
            {
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.paid_fee", fee));
            }

            // Move NPC to dungeon
            npc.UpdateLocation("Dungeon");

            // Sync to GameEngine for persistence
            SyncNPCTeammatesToGameEngine();

            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.npc_joins", npc.DisplayName));
            terminal.WriteLine(Loc.Get("dungeon.fight_alongside"));
            if (!wardedBeforeJoining && WardSystem.IsWarded(npc, teammates))
            {
                terminal.SetColor("cyan");
                terminal.WriteLine(WardSystem.PartyJoinRow(npc.DisplayName));   // v1.2.8 (H3)
            }

            // Show the new ally's share for the party that would fight now.
            var present = PresentTeammates();
            int slot = CombatEngine.TeamXPSlotOwners(present).TakeWhile(t => t != npc).Count() + 1;
            int share = CombatEngine.ResolveTeamXPShares(player, present).ElementAtOrDefault(slot);
            terminal.WriteLine(Loc.Get("dungeon.ally_xp_share", npc.DisplayName, share), "cyan");

            float xpMult = balanceSystem.CalculateXPMultiplier(player, present);
            if (xpMult < 1.0f)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.xp_penalty_warning", (int)(xpMult * 100)));
            }
            else if (CombatEngine.QualifiesForTeamBonus(present))
            {
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("dungeon.team_bonus"));
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("ui.invalid_selection"), "red");
        }
        await Pacing.Wait(2000);
    }

    private async Task RemoveTeammateFromParty()
    {
        terminal.WriteLine("");
        // Show who can be removed
        terminal.SetColor("cyan");
        for (int i = 0; i < teammates.Count; i++)
        {
            var tm = teammates[i];
            string tag = tm.IsGroupedPlayer ? " " + Loc.Get("dungeon.party_tag_player")
                : tm.IsWaiting ? " " + Loc.Get("dungeon.wait_tag") : "";   // 1.3.8 H
            terminal.WriteLine(Loc.Get("dungeon.party_line_member_short", i + 2, tm.DisplayName, tag, tm.Level, tm.ClassName));
        }
        terminal.SetColor("white");
        var input = await terminal.GetInput(Loc.Get("dungeon.enter_party_remove", teammates.Count + 1));

        // Convert from party number (2-based) to teammates index (0-based)
        // Party #2 = teammates[0], Party #3 = teammates[1], etc.
        if (int.TryParse(input, out int partyNumber) && partyNumber >= 2 && partyNumber <= teammates.Count + 1)
        {
            int index = partyNumber - 2;
            var member = teammates[index];

            // Grouped players cannot be removed via party management — they must /leave
            if (member.IsGroupedPlayer)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.grouped_player_leave", member.DisplayName));
                await Pacing.Wait(2000);
                return;
            }

            teammates.RemoveAt(index);

            // v0.64.1 spouse-death fix companion: release world-sim protection
            // on mid-dungeon removal. SyncNPCTeammatesToGameEngine re-asserts
            // IsInConversation=true for the CURRENT roster; an NPC removed here
            // would otherwise stay flagged until dungeon exit's finally sweep,
            // which iterates the final roster -- the removed NPC isn't in it,
            // so they'd be stuck protected (and un-interactable, since
            // CanInteract checks !IsInConversation) until next server restart.
            // Audit fix: also release on the LIVE ActiveNPCs object (the held
            // reference may be a reload orphan).
            if (member is NPC removedNpc)
            {
                ForgetSavedAlly(removedNpc.ID);
                removedNpc.IsInConversation = false;
                var liveRemoved = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ActiveNPCs?
                    .FirstOrDefault(n => n.ID == removedNpc.ID);
                if (liveRemoved != null && !ReferenceEquals(liveRemoved, removedNpc))
                    liveRemoved.IsInConversation = false;
            }

            // Handle companion removal - put them on standby, not "return to town"
            if (member.IsCompanion && member.CompanionId.HasValue)
            {
                var companionSystem = UsurperRemake.Systems.CompanionSystem.Instance;
                companionSystem.DeactivateCompanion(member.CompanionId.Value);

                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.companion_steps_back", member.DisplayName));
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("dungeon.companion_available"));
            }
            else if (member is NPC npc)
            {
                // Move NPC back to town
                npc.UpdateLocation("Main Street");
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.npc_returns_town", member.DisplayName));
            }
            else
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.member_leaves_party", member.DisplayName));
            }

            // Sync to GameEngine for persistence
            SyncNPCTeammatesToGameEngine();
        }
        else
        {
            terminal.WriteLine(Loc.Get("ui.invalid_selection"), "red");
        }
        await Pacing.Wait(1500);
    }

    private void ShowCombatSplit(Character player, List<Character> present, bool onlyChanges = false)
    {
        var shares = CombatEngine.ResolveTeamXPShares(player, present);
        var names = CombatEngine.TeamXPSlotOwners(present).Select(t => t.DisplayName).Prepend(Loc.Get("dungeon.xp_you"));
        var lines = new List<string>();
        string line = Loc.Get("dungeon.xp_now");
        int slot = 0;
        foreach (var name in names)
        {
            // Keep the name and its percentage together when wrapping a full party.
            string item = Loc.Get("dungeon.xp_now_slot", slot, TextWidth.Truncate(name, 64), shares.ElementAtOrDefault(slot));
            if (TextWidth.Width(line) + 2 + TextWidth.Width(item) > UIHelper.WrapWidth)
            {
                lines.Add(line);
                line = item;
            }
            else line += "  " + item;
            slot++;
        }
        lines.Add(line);
        if (player.TeamXPPercent.Sum() > 100) lines.Add(Loc.Get("dungeon.xp_overallocated"));
        if (onlyChanges)
        {
            if (_lastCombatSplit != null && _lastCombatSplit.SequenceEqual(lines)) return;
            _lastCombatSplit = lines;
        }
        foreach (var row in lines) terminal.WriteLine(row, "bright_cyan");
    }

    private async Task ShowXPDistributionMenu()
    {
        var player = GetCurrentPlayer();

        while (true)
        {
            var present = PresentTeammates();
            var xpTeammates = CombatEngine.TeamXPSlotOwners(present).ToList();

            // v1.0.4: even mode shows the even split over the party (a dead member's share is
            // redistributed at combat time, see ResolveTeamXPShares); custom mode shows the
            // player's own numbers. Combat never writes these back.
            bool evenMode = player.TeamXPEvenSplit || !player.TeamXPIsExplicit;
            var partyEven = CombatEngine.PartyEvenXPSplit(1 + xpTeammates.Count);
            var shown = evenMode ? partyEven : player.TeamXPPercent;

            terminal.ClearScreen();
            WriteSectionHeader(Loc.Get("dungeon.section_xp_dist"), "bright_cyan");
            terminal.WriteLine("");

            // Show grouped players note if any
            int groupedCount = present.Count(t => t.IsGroupedPlayer);
            if (groupedCount > 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("dungeon.grouped_independent", groupedCount)}");
                terminal.WriteLine("");
            }

            // Show current party with percentages
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get(evenMode ? "dungeon.current_party_xp" : "dungeon.xp_saved_slots"));

            // Slot 0 — Player
            terminal.SetColor("bright_white");
            string youLabel = "  " + Loc.Get("dungeon.xp_label_you", player.ClassName, player.Level);
            terminal.Write(TextWidth.PadRight(youLabel, 40));
            terminal.SetColor("bright_green");
            terminal.WriteLine($": {shown[0],3}%");

            // Slots 1-4 — XP-eligible teammates only
            for (int i = 0; i < TeamXPConfig.MaxTeamSlots - 1; i++)
            {
                int slotIndex = i + 1;
                int pct = slotIndex < shown.Length ? shown[slotIndex] : 0;

                if (i < xpTeammates.Count)
                {
                    var tm = xpTeammates[i];
                    string tmLabel = tm.IsCompanion
                        ? "  " + Loc.Get("dungeon.xp_label_companion", slotIndex, tm.DisplayName, tm.Level)
                        : "  " + Loc.Get("dungeon.xp_label_npc", slotIndex, tm.DisplayName, tm.Level, tm.ClassName);
                    terminal.SetColor("cyan");
                    terminal.Write(TextWidth.PadRight(TextWidth.Truncate(tmLabel, UIHelper.WrapWidth - 6), 40));
                    terminal.SetColor("bright_green");
                    terminal.WriteLine($": {pct,3}%");
                }
                else
                {
                    terminal.SetColor("gray");
                    string emptyLabel = "  " + Loc.Get("dungeon.xp_label_empty", slotIndex);
                    terminal.Write(TextWidth.PadRight(emptyLabel, 40));
                    terminal.WriteLine($": {pct,3}%");
                }
            }

            // Vacated shares are still paid via redistribution and still count toward 100%.
            int total = shown.Sum();
            terminal.SetColor("white");
            terminal.Write("".PadRight(40));
            string totalColor = total > 100 ? "red" : total == 100 ? "bright_green" : "yellow";
            terminal.SetColor(totalColor);
            terminal.WriteLine($"  {Loc.Get("dungeon.xp_total", total)}");

            if (total < 100)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine($"  {Loc.Get("dungeon.xp_unallocated", 100 - total)}");
            }

            terminal.WriteLine("");
            terminal.SetColor("gray");
            string autoRedistStatus = currentPlayer.AutoRedistributeXP ? Loc.Get("ui.on") : Loc.Get("ui.off");
            terminal.WriteLine($"  {Loc.Get("dungeon.xp_auto_redist", autoRedistStatus)}");
            terminal.WriteLine($"  {Loc.Get(evenMode ? "dungeon.xp_mode_even" : "dungeon.xp_mode_custom")}");
            if (!evenMode) ShowCombatSplit(player, present);
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.xp_adjust_prompt"));
            terminal.WriteLine("");

            var input = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim().ToUpper();

            if (input == "B" || string.IsNullOrEmpty(input))
            {
                break;
            }
            else if (input == "R")
            {
                currentPlayer.AutoRedistributeXP = !currentPlayer.AutoRedistributeXP;
                string newStatus = currentPlayer.AutoRedistributeXP ? Loc.Get("ui.on") : Loc.Get("ui.off");
                terminal.SetColor("green");
                terminal.WriteLine($"  {Loc.Get("dungeon.xp_auto_redist_toggled", newStatus)}");
                await GameEngine.Instance.SaveCurrentGame();
                await Pacing.Wait(1000);
            }
            else if (input == "E")
            {
                // v1.0.4: even split is a MODE, not numbers. It is recomputed every combat from
                // whoever is alive in the party, so it survives recruits, deaths, and solo fights.
                player.TeamXPEvenSplit = true;
                player.TeamXPIsExplicit = true;
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.xp_even_split", partyEven[0], xpTeammates.Count > 0 ? partyEven[1] : 0));
                await GameEngine.Instance.SaveCurrentGame();
                await Pacing.Wait(1500);
            }
            else if (int.TryParse(input, out int slot) && slot >= 0 && slot < TeamXPConfig.MaxTeamSlots)
            {
                // An empty slot with a saved share can be reduced or cleared.
                bool vacant = slot > xpTeammates.Count;
                if (slot >= shown.Length || (vacant && shown[slot] == 0))
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("dungeon.xp_slot_empty"));
                    await Pacing.Wait(1500);
                    continue;
                }

                string slotName = slot == 0 ? Loc.Get("dungeon.xp_you") : (slot <= xpTeammates.Count ? xpTeammates[slot - 1].DisplayName : Loc.Get("dungeon.xp_empty_name"));

                int currentSlotPct = shown[slot];
                int otherSlotsTotal = total - currentSlotPct;
                int maxAllowed = Math.Max(0, 100 - otherSlotsTotal);
                if (vacant) maxAllowed = Math.Min(maxAllowed, currentSlotPct);

                terminal.SetColor("cyan");
                var pctInput = await terminal.GetInput(Loc.Get("dungeon.xp_set_prompt", slotName, maxAllowed, currentSlotPct));

                if (int.TryParse(pctInput, out int newPct) && newPct >= 0)
                {
                    // Player slot must always get at least 10% XP
                    if (slot == 0 && newPct < 10)
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("dungeon.xp_min_self"));
                        await Pacing.Wait(2000);
                    }
                    else if (vacant && newPct > currentSlotPct)
                    {
                        terminal.WriteLine(Loc.Get("dungeon.xp_slot_empty"), "red");
                        await Pacing.Wait(1500);
                    }
                    else if (newPct > maxAllowed)
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("dungeon.xp_total_exceeded", (long)otherSlotsTotal + newPct));
                        await Pacing.Wait(2000);
                    }
                    else
                    {
                        // Seed a custom split from the displayed party only on a valid edit.
                        if (evenMode)
                            Array.Copy(partyEven, player.TeamXPPercent, Math.Min(partyEven.Length, player.TeamXPPercent.Length));
                        player.TeamXPPercent[slot] = newPct;
                        player.TeamXPIsExplicit = true;  // v0.57.2: player touched the UI — honor going forward
                        player.TeamXPEvenSplit = false;  // v1.0.4: custom numbers from here on
                        terminal.SetColor("green");
                        terminal.WriteLine(Loc.Get("dungeon.xp_set_to", slotName, newPct));
                        await GameEngine.Instance.SaveCurrentGame();
                        await Pacing.Wait(1000);
                    }
                }
                else if (pctInput.Trim().ToUpperInvariant() is not ("" or "B"))   // 1.3.24: leaving the question is no error
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("dungeon.invalid_percentage"));
                    await Pacing.Wait(1500);
                }
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("ui.invalid_choice"));
                await Pacing.Wait(1000);
            }
        }
    }

    /// <summary>
    /// Attempt to recruit a companion in the dungeon. Handles party full scenario.
    /// </summary>
    /// <param name="companionId">The companion to recruit</param>
    /// <param name="player">The player character</param>
    /// <returns>True if recruitment was successful</returns>
    private async Task<bool> TryRecruitCompanionInDungeon(UsurperRemake.Systems.CompanionId companionId, Character player)
    {
        var companionSystem = UsurperRemake.Systems.CompanionSystem.Instance;
        var companion = companionSystem.GetCompanion(companionId);

        if (companion == null || companion.IsRecruited || companion.IsDead || companionSystem.IsDeparted(companionId))
            return false;

        // Count non-companion teammates (NPCs, spouse, etc.)
        int nonCompanionCount = teammates.Count(t => !t.IsCompanion);

        // Check if adding this companion would exceed the party cap
        // Max 4 teammates total. Companions are special but still count toward limit.
        if (teammates.Count >= 4)
        {
            terminal.WriteLine("");
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.party_full_allies"));
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.make_room", companion.Name));
            terminal.WriteLine("");

            // Show current party members
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("dungeon.current_party_members"));
            for (int i = 0; i < teammates.Count; i++)
            {
                var tm = teammates[i];
                string type = tm.IsCompanion ? Loc.Get("dungeon.party_type_companion") : Loc.Get("dungeon.party_type_ally");
                terminal.WriteLine(Loc.Get("dungeon.party_line_typed", i + 1, tm.DisplayName, tm.Level, type));
            }
            terminal.WriteLine("");

            terminal.SetColor("bright_yellow");
            if (IsScreenReader)
            {
                WriteSRMenuOption("R", Loc.Get("dungeon.remove_member"));
                WriteSRMenuOption("C", Loc.Get("dungeon.cancel_recruit"));
            }
            else
            {
                terminal.WriteLine(Loc.Get("dungeon.remove_make_room"));
                terminal.WriteLine(Loc.Get("dungeon.cancel_recruitment"));
            }
            terminal.WriteLine("");

            var removeChoice = await GetChoice();

            if (removeChoice.ToUpper() == "R")
            {
                terminal.WriteLine("");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.who_should_leave"));
                terminal.WriteLine(Loc.Get("dungeon.companions_readd"));
                terminal.WriteLine("");

                var removeInput = await terminal.GetInput(Loc.Get("dungeon.enter_remove_number", teammates.Count));

                if (int.TryParse(removeInput, out int removeIndex) && removeIndex >= 1 && removeIndex <= teammates.Count)
                {
                    var memberToRemove = teammates[removeIndex - 1];
                    teammates.RemoveAt(removeIndex - 1);

                    // Handle removal based on type
                    if (memberToRemove is NPC npc)
                    {
                        ForgetSavedAlly(npc.ID);
                        npc.UpdateLocation("Main Street");
                        // v0.64.1 spouse-death fix companion: release world-sim
                        // protection so the removed NPC isn't stuck flagged
                        // (see the other RemoveAt site for full rationale).
                        // Audit fix: also release on the LIVE ActiveNPCs object.
                        npc.IsInConversation = false;
                        var liveNpc = UsurperRemake.Systems.NPCSpawnSystem.Instance?.ActiveNPCs?
                            .FirstOrDefault(n => n.ID == npc.ID);
                        if (liveNpc != null && !ReferenceEquals(liveNpc, npc))
                            liveNpc.IsInConversation = false;
                    }

                    // If it was a companion, just deactivate them (they're still recruited)
                    if (memberToRemove.IsCompanion && memberToRemove.CompanionId.HasValue)
                    {
                        companionSystem.DeactivateCompanion(memberToRemove.CompanionId.Value);
                    }

                    SyncNPCTeammatesToGameEngine();

                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("dungeon.member_leaves_party", memberToRemove.DisplayName));
                    await Pacing.Wait(1000);
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.invalid_cancelled"), "red");
                    await Pacing.Wait(1500);
                    return false;
                }
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("dungeon.recruitment_cancelled"));
                await Pacing.Wait(1000);
                return false;
            }
        }

        // Now recruit the companion
        bool success = await companionSystem.RecruitCompanion(companionId, player, terminal);

        if (success)
        {
            // Add the companion to the dungeon party teammates list
            var companionCharacters = companionSystem.GetCompanionsAsCharacters();
            var newCompanionChar = companionCharacters.FirstOrDefault(c => c.CompanionId == companionId);

            if (newCompanionChar != null && !teammates.Any(t => t.CompanionId == companionId))
            {
                teammates.Add(newCompanionChar);
            }
        }

        return success;
    }

    private async Task ShowDungeonStatus()
    {
        await ShowStatus();
    }
    
    private async Task UsePotions()
    {
        var player = GetCurrentPlayer();

        // Electron graphical client — emit potions data
        if (GameConfig.ElectronMode)
        {
            var allMembers = GetAllPartyMembers();
            var memberData = allMembers.Select(m => new
            {
                name = m.DisplayName,
                hp = m.HP, maxHp = m.MaxHP,
                mana = m.IsManaClass ? m.Mana : 0,
                maxMana = m.IsManaClass ? m.MaxMana : 0,
                isManaClass = m.IsManaClass,
            }).ToList();

            ElectronBridge.Emit("potions_menu", new
            {
                playerHp = player.HP, playerMaxHp = player.MaxHP,
                potions = player is Player pp ? pp.Healing : 0,
                maxPotions = player is Player pp2 ? pp2.MaxPotions : 0,
                gold = player.Gold,
                healAmount = PotionBonus.ApplyOwnerBonuses(player, DifficultySystem.ApplyHealingMultiplier(player.MaxHP / 4)), // v1.1.11: Infirmary; 1.3.2: the difficulty multiplier first
                potionCost = 50 + (player.Level * 10),
                teammates = memberData,
            });
            // Don't skip text for potions — user needs the interactive menu
        }

        // Get all party members: NPC teammates + Companions
        var allPartyMembers = GetAllPartyMembers();

        while (true)
        {
            // Refresh party members each loop (in case HP changed)
            allPartyMembers = GetAllPartyMembers();

            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("dungeon.potions_menu"), "cyan", 55);
            terminal.WriteLine("");

            // Show player status
            WriteSectionHeader(Loc.Get("dungeon.section_your_status"), "bright_white");
            terminal.SetColor("white");
            terminal.Write($"{Loc.Get("combat.bar_hp")}: ");
            DrawBar(player.HP, player.MaxHP, 25, "red", "darkgray");
            terminal.WriteLine($" {player.HP}/{player.MaxHP}");

            terminal.SetColor("yellow");
            terminal.WriteLine($"{Loc.Get("ui.healing_potions")}: {player.Healing}/{player.MaxPotions}");
            terminal.WriteLine($"{Loc.Get("ui.gold")}: {player.Gold:N0}");
            terminal.WriteLine("");

            // Show teammate status if we have party members. 1.3.24: the fallen are named too, as in Party Management;
            // the choices below stay with allPartyMembers
            List<Character> statusRows;
            lock (teammates) statusRows = allPartyMembers.Concat(teammates.Where(t => t != null && !t.IsAlive)).ToList();
            if (statusRows.Count > 0)
            {
                WriteSectionHeader(Loc.Get("dungeon.section_team_status"), "bright_cyan");
                int partyNameWidth = Math.Max(18,
                    statusRows.Max(m => TextWidth.Width(m.DisplayName)));
                foreach (var member in statusRows)
                {
                    int hpPercent = member.MaxHP > 0 ? (int)(100 * member.HP / member.MaxHP) : 100;
                    string hpColor = hpPercent < 25 ? "red" : hpPercent < 50 ? "yellow" : hpPercent < 100 ? "bright_green" : "green";
                    terminal.SetColor(hpColor);
                    terminal.Write("  " + TextWidth.PadRight(member.DisplayName, partyNameWidth) + " ");
                    DrawBar(member.HP, member.MaxHP, 15, hpColor, "darkgray");
                    string status = !member.IsAlive ? Loc.Get("team.member_dead_tag") : hpPercent >= 100 ? Loc.Get("combat.full_status") : "";
                    string hpText = $" {member.HP}/{member.MaxHP}{status}";
                    terminal.Write(hpText);
                    // Show mana for casters
                    if (member.IsAlive && member.MaxMana > 0)
                    {
                        terminal.SetColor("bright_cyan");
                        string mpText = $"  {Loc.Get("dungeon.mp_label")}:{member.Mana}/{member.MaxMana}";
                        // 1.2.3: a long name with six-digit HP and mana puts the mana on its own row, within 79 columns.
                        int used = 2 + partyNameWidth + 1 + (GameConfig.ScreenReaderMode ? 0 : 17) + TextWidth.Width(hpText);
                        if (used + TextWidth.Width(mpText) > UsurperRemake.UI.UIHelper.WrapWidth)
                        {
                            terminal.WriteLine("");
                            mpText = "    " + mpText.TrimStart();
                        }
                        terminal.Write(mpText);
                    }
                    terminal.WriteLine("");
                }
                terminal.WriteLine("");
            }

            // Calculate heal amount (potions heal 25% of max HP)
            long healAmount = player.MaxHP / 4;
            healAmount = DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
            healAmount = PotionBonus.ApplyOwnerBonuses(player, healAmount); // v1.1.11: Infirmary

            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.options"));
            terminal.WriteLine("");

            // Calculate costs for display
            int costPerPotion = 50 + (player.Level * 10);

            if (IsScreenReader)
            {
                // Screen reader: plain text menu
                if (player.Healing > 0)
                    WriteSRMenuOption("U", Loc.Get("dungeon.use_potion_self", healAmount));
                else
                    WriteSRMenuOption("U", Loc.Get("dungeon.no_potions"));
                WriteSRMenuOption("B", Loc.Get("dungeon.buy_potions_monk", costPerPotion, GameConfig.GetManaPotionCost(player.Level)));
                if (player.Healing > 0 && player.HP < player.MaxHP)
                    WriteSRMenuOption("H", Loc.Get("dungeon.heal_full"));
                if (allPartyMembers.Count > 0 && player.Healing > 0)
                    WriteSRMenuOption("T", Loc.Get("dungeon.heal_teammate"));
                bool anyTeammateInjured = allPartyMembers.Any(c => c.HP < c.MaxHP);
                if (allPartyMembers.Count > 0 && player.Healing > 0 && (player.HP < player.MaxHP || anyTeammateInjured))
                    WriteSRMenuOption("A", Loc.Get("dungeon.heal_all"));
                if (player.IsManaClass && player.MaxMana > 0)
                {
                    long srManaPerPotion = 30 + player.Level * 5;
                    if (player.ManaPotions > 0 && player.Mana < player.MaxMana)
                        WriteSRMenuOption("M", Loc.Get("dungeon.use_mana_potion_self", srManaPerPotion, player.ManaPotions));
                    else if (player.ManaPotions > 0)
                        WriteSRMenuOption("M", Loc.Get("dungeon.mana_full"));
                    else
                        WriteSRMenuOption("M", Loc.Get("dungeon.no_mana_potions"));
                }
                if (player.ManaPotions > 0 && allPartyMembers.Any(m => CanReceiveManaPotion(player, m)))
                    WriteSRMenuOption("G", Loc.Get("dungeon.give_mana_teammate", player.ManaPotions));
                // v0.61.3: gift potions to teammate stash (so their AI auto-heal works mid-fight).
                // Distinct from [T] / [G] which drink the potion to instant-heal/restore.
                if ((player.Healing > 0 || player.ManaPotions > 0) && allPartyMembers.Count > 0)
                    WriteSRMenuOption("I", Loc.Get("dungeon.issue_potion_teammate"));
                if (player.Antidotes > 0 && player.Poison > 0)
                    WriteSRMenuOption("D", Loc.Get("dungeon.use_antidote", player.Antidotes));
                else if (player.Antidotes > 0)
                    WriteSRMenuOption("D", Loc.Get("dungeon.use_antidote_not_poisoned", player.Antidotes));
                terminal.WriteLine("");
                WriteSRMenuOption("Q", Loc.Get("dungeon.return_dungeon"));
            }
            else
            {
                // Use potion option
                if (player.Healing > 0)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("U");
                    terminal.SetColor("darkgray");
                    terminal.Write("] ");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("dungeon.use_potion_self", healAmount));
                }
                else
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine($"  [U] {Loc.Get("dungeon.no_potions_potion_menu")}");
                }

                // Buy potions option
                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor("bright_yellow");
                terminal.Write("B");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.buy_potions_monk", costPerPotion, GameConfig.GetManaPotionCost(player.Level)));

                // Quick heal - use potions until full
                if (player.Healing > 0 && player.HP < player.MaxHP)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("H");
                    terminal.SetColor("darkgray");
                    terminal.Write("] ");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("dungeon.heal_full"));
                }

                // Heal teammate option
                if (allPartyMembers.Count > 0 && player.Healing > 0)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("T");
                    terminal.SetColor("darkgray");
                    terminal.Write("] ");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("dungeon.heal_teammate"));
                }

                // Heal entire party option
                bool anyTeammateInjured = allPartyMembers.Any(c => c.HP < c.MaxHP);
                if (allPartyMembers.Count > 0 && player.Healing > 0 && (player.HP < player.MaxHP || anyTeammateInjured))
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("A");
                    terminal.SetColor("darkgray");
                    terminal.Write("] ");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("dungeon.heal_all"));
                }

                // Mana potion option (mana classes only)
                if (player.IsManaClass && player.MaxMana > 0)
                {
                    long manaPerPotion = 30 + player.Level * 5;
                    if (player.ManaPotions > 0 && player.Mana < player.MaxMana)
                    {
                        terminal.SetColor("darkgray");
                        terminal.Write("  [");
                        terminal.SetColor("bright_cyan");
                        terminal.Write("M");
                        terminal.SetColor("darkgray");
                        terminal.Write("] ");
                        terminal.SetColor("white");
                        terminal.WriteLine(Loc.Get("dungeon.use_mana_potion_self", manaPerPotion, player.ManaPotions));
                    }
                    else if (player.ManaPotions > 0)
                    {
                        terminal.SetColor("darkgray");
                        terminal.WriteLine($"  [M] {Loc.Get("dungeon.mana_full")}");
                    }
                    else
                    {
                        terminal.SetColor("darkgray");
                        terminal.WriteLine($"  [M] {Loc.Get("dungeon.no_mana_potions")}");
                    }
                }

                // Give mana potion to teammate option
                if (player.ManaPotions > 0 && allPartyMembers.Any(m => CanReceiveManaPotion(player, m)))
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_cyan");
                    terminal.Write("G");
                    terminal.SetColor("darkgray");
                    terminal.Write("] ");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("dungeon.give_mana_teammate", player.ManaPotions));
                }

                // v0.61.3: Issue potions to teammate stash. Distinct from [T] /
                // [G] which drink the player's potion to instant-restore the
                // teammate's HP/MP. [I] transfers the potion to the teammate's
                // own stash so their combat AI can self-heal at <30% HP later.
                if ((player.Healing > 0 || player.ManaPotions > 0) && allPartyMembers.Count > 0)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_green");
                    terminal.Write("I");
                    terminal.SetColor("darkgray");
                    terminal.Write("] ");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("dungeon.issue_potion_teammate"));
                }

                // Antidote option
                if (player.Antidotes > 0 && player.Poison > 0)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write("  [");
                    terminal.SetColor("bright_green");
                    terminal.Write("D");
                    terminal.SetColor("darkgray");
                    terminal.Write("] ");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("dungeon.use_antidote", player.Antidotes));
                }
                else if (player.Antidotes > 0)
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine($"  [D] {Loc.Get("dungeon.use_antidote_not_poisoned", player.Antidotes)}");
                }

                terminal.WriteLine("");
                terminal.SetColor("darkgray");
                terminal.Write("  [");
                terminal.SetColor("bright_yellow");
                terminal.Write("Q");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.return_dungeon"));
            }

            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("ui.choice"));
            terminal.SetColor("white");

            string choice = (await terminal.GetInput("")).Trim().ToUpper();

            switch (choice)
            {
                case "U":
                    if (player.Healing > 0)
                    {
                        await UseHealingPotion(player);
                    }
                    else
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("dungeon.no_healing_potions"));
                        await Pacing.Wait(1500);
                    }
                    break;

                case "B":
                    await BuyPotionsFromMonk(player);
                    break;

                case "H":
                    if (player.Healing > 0 && player.HP < player.MaxHP)
                    {
                        await HealToFull(player);
                    }
                    break;

                case "T":
                    if (allPartyMembers.Count > 0 && player.Healing > 0)
                    {
                        await HealTeammate(player, allPartyMembers);
                    }
                    break;

                case "A":
                    if (allPartyMembers.Count > 0 && player.Healing > 0)
                    {
                        await HealEntireParty(player, allPartyMembers);
                    }
                    break;

                case "M":
                    if (player.IsManaClass && player.MaxMana > 0 && player.ManaPotions > 0 && player.Mana < player.MaxMana)
                    {
                        long manaPerPotion = 30 + player.Level * 5;
                        long manaRestored = Math.Min(manaPerPotion, player.MaxMana - player.Mana);
                        player.Mana += manaRestored;
                        player.ManaPotions--;
                        player.Statistics?.RecordManaPotionUsed(manaRestored);
                        terminal.SetColor("bright_cyan");
                        terminal.WriteLine(Loc.Get("dungeon.mana_potion_used", manaRestored, player.Mana, player.MaxMana, player.ManaPotions));
                        await Pacing.Wait(1500);
                    }
                    else if (player.IsManaClass && player.ManaPotions > 0)
                    {
                        terminal.SetColor("cyan");
                        terminal.WriteLine(Loc.Get("dungeon.mana_full"));
                        await Pacing.Wait(1000);
                    }
                    else if (player.IsManaClass && player.ManaPotions <= 0)
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("dungeon.no_mana_potions"));
                        await Pacing.Wait(1000);
                    }
                    break;

                case "G":
                    if (player.ManaPotions > 0)
                    {
                        await GiveManaPotsToTeammate(player, GetAllPartyMembers());
                    }
                    break;

                case "I":
                    if ((player.Healing > 0 || player.ManaPotions > 0) && allPartyMembers.Count > 0)
                    {
                        await IssuePotionToTeammateStash(player, allPartyMembers);
                    }
                    break;

                case "D":
                    if (player.Antidotes > 0 && (player.Poison > 0 || player.HasStatus(StatusEffect.Poisoned)))
                    {
                        player.Antidotes--;
                        player.Poison = 0;
                        player.PoisonTurns = 0;
                        player.RemoveStatus(StatusEffect.Poisoned);
                        terminal.SetColor("bright_green");
                        terminal.WriteLine(Loc.Get("dungeon.antidote_cure_poison"));
                        await Pacing.Wait(1500);
                    }
                    else if (player.Antidotes > 0)
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("dungeon.not_poisoned"));
                        await Pacing.Wait(1000);
                    }
                    else
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("dungeon.no_antidotes"));
                        await Pacing.Wait(1000);
                    }
                    break;

                case "Q":
                case "":
                    return;

                default:
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("ui.invalid_choice"));
                    await Pacing.Wait(1000);
                    break;
            }
        }
    }

    /// <summary>
    /// Get all party members (NPC teammates + Companions) as Characters
    /// </summary>
    private List<Character> GetAllPartyMembers()
    {
        // Snapshot once. A fresh wrapper must not replace a waiting or fallen ally.
        List<Character> roster;
        lock (teammates) roster = teammates.Where(t => t != null).ToList();
        var result = roster.Where(t => t.IsAlive && !t.IsWaiting && !t.IsDowned).ToList();
        var rosterIds = roster.Where(t => t.CompanionId.HasValue).Select(t => t.CompanionId!.Value).ToHashSet();
        var companions = CompanionSystem.Instance.GetCompanionsAsCharacters();
        foreach (var companion in companions)
        {
            if (!companion.IsAlive || (companion.CompanionId.HasValue && rosterIds.Contains(companion.CompanionId.Value))) continue;
            // Avoid duplicates (if somehow an NPC is also tracked as a companion)
            if (!result.Any(r => r.DisplayName == companion.DisplayName))
            {
                result.Add(companion);
            }
        }

        return result;
    }

    private static bool CanReceiveManaPotion(Character giver, Character target) =>
        target != giver && target.IsAlive && !target.IsDowned && !target.IsWaiting
        && target.MaxMana > 0 && target.Mana < target.MaxMana;

    private async Task GiveManaPotsToTeammate(Character player, List<Character> partyMembers)
    {
        // Keep a remote player's choice tied to this dungeon visit across both prompts.
        var manaTeammates = partyMembers.Where(m => CanReceiveManaPotion(player, m))
            .Select(m => (Target: m, m.RemoteTerminal, m.CombatInputChannel)).ToList();
        if (manaTeammates.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.no_teammates_need_mana"));
            await Pacing.Wait(1500);
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.give_mana_potions_to"));
        terminal.WriteLine("");

        int manaNameWidth = Math.Max(18, manaTeammates.Max(m => TextWidth.Width(m.Target.DisplayName)));
        for (int i = 0; i < manaTeammates.Count; i++)
        {
            var tm = manaTeammates[i].Target;
            int mpPercent = tm.MaxMana > 0 ? (int)(100 * tm.Mana / tm.MaxMana) : 100;
            string mpColor = mpPercent < 25 ? "red" : mpPercent < 50 ? "yellow" : "bright_cyan";
            terminal.SetColor("white");
            terminal.Write($"  [{i + 1,2}] " + TextWidth.PadRight(tm.DisplayName, manaNameWidth) + " ");
            terminal.SetColor(mpColor);
            terminal.WriteLine($"{Loc.Get("dungeon.mp_label")}: {tm.Mana}/{tm.MaxMana}");
        }

        terminal.SetColor("gray");
        terminal.WriteLine($"  [0] {Loc.Get("dungeon.cancel")}");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("ui.choice"));
        string input = (await terminal.GetInput("")).Trim();

        if (!int.TryParse(input, out int idx) || idx < 1 || idx > manaTeammates.Count)
            return;

        var (target, remote, channel) = manaTeammates[idx - 1];
        bool StillEligible() => player.ManaPotions > 0 && CanReceiveManaPotion(player, target)
            && target.RemoteTerminal == remote && target.CombatInputChannel == channel
            && (target.IsCompanion || teammates.Contains(target));
        async Task Unavailable()
        {
            terminal.WriteLine(Loc.Get("combat.follower_aid_unavailable"), "yellow");
            await Pacing.Wait(1000);
        }
        bool eligible;
        lock (teammates) eligible = StillEligible();
        if (!eligible) { await Unavailable(); return; }
        long missingMP = target.MaxMana - target.Mana;
        int restorePerPotion = 20 + player.Level * 3 + 15;
        int potionsNeeded = (int)Math.Ceiling((double)missingMP / restorePerPotion);
        potionsNeeded = Math.Min(potionsNeeded, (int)player.ManaPotions);

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.missing_mp_info", target.DisplayName, missingMP, restorePerPotion));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine($"[1] {Loc.Get("dungeon.give_1_potion")}");
        if (potionsNeeded > 1)
            terminal.WriteLine($"[F] {Loc.Get("dungeon.fully_restore_potions", potionsNeeded)}");
        terminal.SetColor("gray");
        terminal.WriteLine($"[0] {Loc.Get("dungeon.cancel")}");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("ui.choice"));
        string potChoice = (await terminal.GetInput("")).Trim().ToUpper();

        if (potChoice == "0" || string.IsNullOrEmpty(potChoice))
            return;

        int potionsToUse = 1;
        if (potChoice == "F" && potionsNeeded > 1)
            potionsToUse = potionsNeeded;
        else if (potChoice != "1")
            return;

        int used = 0;
        long totalRestore;
        lock (teammates)
        {
            eligible = StillEligible();
            long oldMana = target.Mana;
            while (eligible && used < potionsToUse && player.ManaPotions > 0 && target.Mana < target.MaxMana)
            {
                player.ManaPotions--;
                used++;
                int restoreAmount = 20 + player.Level * 3 + dungeonRandom.Next(5, 25);
                target.Mana = Math.Min(target.MaxMana, target.Mana + restoreAmount);
            }
            totalRestore = target.Mana - oldMana;
        }
        if (used == 0) { await Unavailable(); return; }
        if (target.IsCompanion) CompanionSystem.Instance.SyncCompanionVitals(target);

        string receipt = used > 1
            ? Loc.Get("dungeon.give_mana_potions_many", used, target.DisplayName, totalRestore, target.Mana, target.MaxMana)
            : Loc.Get("dungeon.give_mana_potion_one", target.DisplayName, totalRestore, target.Mana, target.MaxMana);
        UIHelper.WriteRow(terminal, receipt, "bright_blue");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.mana_potions_remaining", player.ManaPotions));
        await Pacing.Wait(1500);
    }

    /// <summary>
    /// v0.61.3: Transfer a potion from the player's stash to a teammate's
    /// stash (rather than drinking it for an instant heal). The teammate's
    /// AI then uses the potion during combat when their HP / MP drops
    /// below the threshold. Companion potion counts flow back via
    /// CompanionSystem.SyncCompanionPotions; NPC teammates are real
    /// references in NPCSpawnSystem.ActiveNPCs so the mutation persists
    /// directly. Online mode triggers SaveAllSharedState so the NPC
    /// change reaches world_state.npcs (per v0.61.3 serialization fix).
    /// </summary>
    private async Task IssuePotionToTeammateStash(Character player, List<Character> partyMembers)
    {
        if (player.Healing <= 0 && player.ManaPotions <= 0) return;
        if (partyMembers.Count == 0) return;

        // Step 1: pick potion type
        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.issue_pick_type"));
        terminal.WriteLine("");
        terminal.SetColor("white");
        if (player.Healing > 0)
            terminal.WriteLine($"  [1] {Loc.Get("dungeon.issue_type_healing", player.Healing)}");
        if (player.ManaPotions > 0)
            terminal.WriteLine($"  [2] {Loc.Get("dungeon.issue_type_mana", player.ManaPotions)}");
        terminal.SetColor("gray");
        terminal.WriteLine($"  [0] {Loc.Get("dungeon.cancel")}");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("ui.choice"));
        string typeChoice = (await terminal.GetInput("")).Trim();
        if (typeChoice == "0" || string.IsNullOrEmpty(typeChoice)) return;

        bool givingMana;
        if (typeChoice == "1" && player.Healing > 0) givingMana = false;
        else if (typeChoice == "2" && player.ManaPotions > 0) givingMana = true;
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("ui.invalid_choice"));
            await Pacing.Wait(1000);
            return;
        }

        // Step 2: filter teammates and pick target. Mana potions are only
        // useful to caster teammates (mana classes); healing potions are
        // useful to everyone but cap at the teammate's MaxHealingPotions /
        // MaxManaPotions so we don't overflow their stash.
        var candidates = partyMembers
            .Where(m => givingMana ? m.IsManaClass : true)
            .Where(m => HasStashRoom(m, givingMana))
            .ToList();
        if (candidates.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get(givingMana
                ? "dungeon.issue_no_mana_candidates"
                : "dungeon.issue_no_healing_candidates"));
            await Pacing.Wait(1500);
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.issue_pick_teammate"));
        terminal.WriteLine("");
        int issueNameWidth = Math.Max(20, candidates.Max(m => TextWidth.Width(m.DisplayName)));
        for (int i = 0; i < candidates.Count; i++)
        {
            var m = candidates[i];
            (int stash, int max) = GetStashState(m, givingMana);
            terminal.SetColor("white");
            terminal.WriteLine($"  [{i + 1,2}] " + TextWidth.PadRight(m.DisplayName, issueNameWidth)
                + $" ({Loc.Get("dungeon.issue_stash_count", stash, max)})");
        }
        terminal.SetColor("gray");
        terminal.WriteLine($"  [0] {Loc.Get("dungeon.cancel")}");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("ui.choice"));
        string targetChoice = (await terminal.GetInput("")).Trim();
        if (!int.TryParse(targetChoice, out int targetIdx) || targetIdx < 1 || targetIdx > candidates.Count) return;
        var target = candidates[targetIdx - 1];

        // Step 3: how many to give. Cap at min(player has, room in their stash).
        int playerHas = givingMana ? (int)player.ManaPotions : (int)player.Healing;
        (int stashHas, int stashMax) = GetStashState(target, givingMana);
        int roomLeft = stashMax - stashHas;
        int maxGiveable = System.Math.Min(playerHas, roomLeft);

        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine($"  [1] {Loc.Get("dungeon.issue_give_one")}");
        if (maxGiveable > 1)
        {
            terminal.WriteLine($"  [F] {Loc.Get("dungeon.issue_give_full", maxGiveable)}");
            terminal.WriteLine($"  [N] {Loc.Get("dungeon.issue_give_n", maxGiveable, playerHas)}"); // v1.1.3: bulk give
        }
        terminal.SetColor("gray");
        terminal.WriteLine($"  [0] {Loc.Get("dungeon.cancel")}");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("ui.choice"));
        string countChoice = (await terminal.GetInput("")).Trim().ToUpper();
        if (countChoice == "0" || string.IsNullOrEmpty(countChoice)) return;

        int give = 1;
        if (countChoice == "F" && maxGiveable > 1) give = maxGiveable;
        else if (countChoice == "N" && maxGiveable > 1)
        {
            // v1.1.3 (council ruling 4): a deliberate gift of N; the belt's reserve does not apply here
            var raw = (await terminal.GetInput(Loc.Get("dungeon.issue_give_n_prompt", maxGiveable))).Trim();
            if (!int.TryParse(raw, out give) || give < 1) return;
            give = System.Math.Min(give, maxGiveable);
        }
        else if (countChoice != "1") return;
        give = System.Math.Min(give, maxGiveable);
        if (give <= 0) return;

        // Step 4: execute the transfer.
        // Base the teammate's new total on the AUTHORITATIVE stash (stashHas came from
        // GetStashState, which reads the real Companion.HealingPotions/ManaPotions for
        // companions), NOT on the wrapper's own Healing/ManaPotions field. The dungeon keeps a
        // long-lived party wrapper per companion, and its potion fields can drift from the
        // companion (e.g. after an out-of-combat refill that updated the Companion but not this
        // wrapper). With `+= give` on a stale wrapper, SyncCompanionPotions then wrote the wrong
        // total back, clobbering the companion's real count down to roughly `give` (reported: a
        // companion holding 11, given 4, ended at 4/15 instead of 15). Writing `stashHas + give`
        // keeps the transfer consistent with what the player was shown and re-syncs the wrapper
        // to the companion's true count. `give` is already capped so this never exceeds the cap.
        if (givingMana)
        {
            player.ManaPotions -= give;
            target.ManaPotions = stashHas + give;
        }
        else
        {
            player.Healing -= give;
            target.Healing = stashHas + give;
        }

        // Step 5: persist. Companions need explicit sync (the wrapper's
        // Healing/ManaPotions don't auto-flow back to Companion.HealingPotions).
        // NPCs are real references; the mutation is already on the live object.
        // Online: nudge SaveAllSharedState so world_state.npcs picks up the
        // change before the next world-sim reload could clobber it.
        if (target.IsCompanion)
            UsurperRemake.Systems.CompanionSystem.Instance?.SyncCompanionPotions(target);

        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            try
            {
                _ = UsurperRemake.Systems.OnlineStateManager.Instance?.SaveAllSharedState();
            }
            catch (Exception ex)
            {
                UsurperRemake.Systems.DebugLogger.Instance.LogError("DUNGEON",
                    $"[IssuePotionToTeammateStash] SaveAllSharedState failed: {ex.Message}");
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get(givingMana
            ? "dungeon.issue_gave_mana"
            : "dungeon.issue_gave_healing",
            give, target.DisplayName));
        terminal.SetColor("cyan");
        (int newStash, int newMax) = GetStashState(target, givingMana);
        terminal.WriteLine(Loc.Get("dungeon.issue_stash_now", target.DisplayName, newStash, newMax));
        await Pacing.Wait(1500);
    }

    /// <summary>v0.61.3 helper: read a teammate's potion stash + cap for the chosen type.</summary>
    private (int stash, int max) GetStashState(Character target, bool mana)
    {
        if (target.IsCompanion && target.CompanionId.HasValue
            && UsurperRemake.Systems.CompanionSystem.Instance != null
            && UsurperRemake.Systems.CompanionSystem.Instance.GetCompanion(target.CompanionId.Value) is { } companion)
        {
            return mana
                ? (companion.ManaPotions, companion.MaxManaPotions)
                : (companion.HealingPotions, companion.MaxHealingPotions);
        }
        // NPC teammate path: NPC inherits Character.Healing / Character.ManaPotions (long).
        // Cap mirrors Companion's MaxHealing / MaxMana formula so the math is consistent.
        int maxHealing = 5 + target.Level;
        int maxMana = 3 + (int)target.Level / 2;
        return mana
            ? ((int)target.ManaPotions, maxMana)
            : ((int)target.Healing, maxHealing);
    }

    /// <summary>v0.61.3 helper: does this teammate have room for one more of the given potion type?</summary>
    private bool HasStashRoom(Character target, bool mana)
    {
        var (stash, max) = GetStashState(target, mana);
        return stash < max;
    }

    private async Task HealTeammate(Character player, List<Character> companions)
    {
        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.select_teammate_heal"));
        terminal.WriteLine("");

        for (int i = 0; i < companions.Count; i++)
        {
            var companion = companions[i];
            int hpPercent = companion.MaxHP > 0 ? (int)(100 * companion.HP / companion.MaxHP) : 100;
            string hpColor = hpPercent < 25 ? "red" : hpPercent < 50 ? "yellow" : hpPercent < 100 ? "bright_green" : "green";
            terminal.SetColor(hpColor);
            string status = hpPercent >= 100 ? $" ({Loc.Get("dungeon.full")})" : "";
            terminal.WriteLine($"  [{i + 1}] {companion.DisplayName} - {Loc.Get("dungeon.hp_label")}: {companion.HP}/{companion.MaxHP} ({hpPercent}%){status}");
        }
        terminal.SetColor("darkgray");
        terminal.Write("  [");
        terminal.SetColor("bright_yellow");
        terminal.Write("0");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.cancel"));
        terminal.WriteLine("");

        terminal.SetColor("white");
        var input = await terminal.GetInput(Loc.Get("dungeon.choose"));

        if (!int.TryParse(input, out int targetChoice) || targetChoice == 0)
        {
            return;
        }

        if (targetChoice < 1 || targetChoice > companions.Count)
        {
            terminal.WriteLine(Loc.Get("dungeon.merchant_invalid"), "red");
            await Pacing.Wait(1000);
            return;
        }

        var target = companions[targetChoice - 1];

        if (target.HP >= target.MaxHP)
        {
            terminal.WriteLine(Loc.Get("dungeon.already_full_health_name", target.DisplayName), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        // Calculate potions needed
        long missingHP = target.MaxHP - target.HP;
        int healPerPotion = (int)PotionBonus.AverageHeal(player, target); // 1.2.8: scaled by the teammate's MaxHP
        healPerPotion = (int)DifficultySystem.ApplyHealingMultiplier(healPerPotion); // 1.3.2: the difficulty multiplier, before the owner bonuses
        healPerPotion = (int)PotionBonus.ApplyOwnerBonuses(player, healPerPotion); // v1.1.11: the giver's Infirmary
        int potionsNeeded = (int)Math.Ceiling((double)missingHP / healPerPotion);
        potionsNeeded = Math.Min(potionsNeeded, (int)player.Healing);

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.missing_hp", target.DisplayName, missingHP));
        terminal.WriteLine(Loc.Get("dungeon.each_potion_heals", healPerPotion));
        terminal.WriteLine("");
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.use_1_potion"));
        if (potionsNeeded > 1)
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("F");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("dungeon.fully_heal_potions", potionsNeeded));
        }
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("0");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.cancel"));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("ui.choice"));
        var potionChoice = (await terminal.GetInput("")).Trim().ToUpper();

        if (string.IsNullOrEmpty(potionChoice) || potionChoice == "0")
        {
            return;
        }

        int potionsToUse = 1;
        if (potionChoice == "F" && potionsNeeded > 1)
        {
            potionsToUse = potionsNeeded;
        }
        else if (potionChoice != "1")
        {
            terminal.WriteLine(Loc.Get("ui.invalid_choice"), "red");
            await Pacing.Wait(1000);
            return;
        }

        // Apply healing
        long oldHP = target.HP;
        for (int i = 0; i < potionsToUse && target.HP < target.MaxHP; i++)
        {
            player.Healing--;
            int healAmount = (int)PotionBonus.BaseHeal(player, dungeonRandom, 31, target); // 1.2.8: at least 20% of the teammate's MaxHP
            healAmount = (int)DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
            healAmount = (int)PotionBonus.ApplyOwnerBonuses(player, healAmount); // v1.1.11: the giver's Infirmary
            target.HP = Math.Min(target.MaxHP, target.HP + healAmount);
        }
        long totalHeal = target.HP - oldHP;

        // Track statistics
        player.Statistics.RecordPotionUsed(totalHeal);

        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        if (potionsToUse == 1)
        {
            terminal.WriteLine(Loc.Get("dungeon.give_potion_one", target.DisplayName));
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.give_potions_many", potionsToUse, target.DisplayName));
        }
        terminal.WriteLine(Loc.Get("dungeon.recovers_hp", target.DisplayName, totalHeal));

        if (target.HP >= target.MaxHP)
        {
            terminal.WriteLine(Loc.Get("dungeon.fully_healed_name", target.DisplayName), "bright_green");
        }

        // Sync companion HP
        if (target.IsCompanion && target.CompanionId.HasValue)
        {
            UsurperRemake.Systems.CompanionSystem.Instance.SyncCompanionHP(target);
        }

        await Pacing.Wait(2000);
    }

    /// <summary>
    /// Heal the entire party to full using player's potions
    /// </summary>
    private async Task HealEntireParty(Character player, List<Character> companions)
    {
        // 1.2.8: the estimate per receiver, scaled by that receiver's MaxHP; v1.1.11: the giver's Infirmary
        // 1.3.2: the difficulty multiplier before the owner bonuses, so the count matches the heal
        int HealPerPotion(Character receiver) => (int)PotionBonus.ApplyOwnerBonuses(player, DifficultySystem.ApplyHealingMultiplier(PotionBonus.AverageHeal(player, receiver)));
        int totalPotionsUsed = 0;
        long totalHealing = 0;

        // Calculate total potions needed
        long playerMissing = player.MaxHP - player.HP;
        int playerPotionsNeeded = playerMissing > 0 ? (int)Math.Ceiling((double)playerMissing / HealPerPotion(player)) : 0;

        int teammatesPotionsNeeded = 0;
        foreach (var companion in companions)
        {
            long missing = companion.MaxHP - companion.HP;
            if (missing > 0)
            {
                teammatesPotionsNeeded += (int)Math.Ceiling((double)missing / HealPerPotion(companion));
            }
        }

        int totalPotionsNeeded = playerPotionsNeeded + teammatesPotionsNeeded;

        if (totalPotionsNeeded == 0)
        {
            terminal.WriteLine(Loc.Get("dungeon.everyone_full_health"), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        int potionsAvailable = (int)player.Healing;

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.heal_party_requires", totalPotionsNeeded));
        terminal.WriteLine(Loc.Get("dungeon.you_have_potions", potionsAvailable));
        terminal.WriteLine("");

        if (potionsAvailable < totalPotionsNeeded)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.not_enough_potions_warning", potionsAvailable));
            terminal.WriteLine("");
        }

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("Y");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.yes_heal_party", potionsAvailable));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("N");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.cancel"));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("ui.choice"));
        // v1.1.15: yesno-convert-a, a Y/N menu, strict
        if (!await terminal.AskYesNoAsync(""))
        {
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("dungeon.distributing_potions"));
        terminal.WriteLine("");

        // Heal player first
        if (player.HP < player.MaxHP && player.Healing > 0)
        {
            long oldHP = player.HP;
            while (player.HP < player.MaxHP && player.Healing > 0)
            {
                player.Healing--;
                totalPotionsUsed++;
                int healAmount = (int)PotionBonus.BaseHeal(player, dungeonRandom, 31); // 1.2.8: at least 20% of MaxHP
                healAmount = (int)DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
                healAmount = (int)PotionBonus.ApplyOwnerBonuses(player, healAmount); // v1.1.11: Infirmary
                player.HP = Math.Min(player.MaxHP, player.HP + healAmount);
            }
            long healed = player.HP - oldHP;
            totalHealing += healed;
            terminal.SetColor("green");
            terminal.WriteLine($"  {Loc.Get("dungeon.you_recover_hp", healed)}");
        }

        // Heal companions
        foreach (var companion in companions)
        {
            if (companion.HP < companion.MaxHP && player.Healing > 0)
            {
                long oldHP = companion.HP;
                while (companion.HP < companion.MaxHP && player.Healing > 0)
                {
                    player.Healing--;
                    totalPotionsUsed++;
                    int healAmount = (int)PotionBonus.BaseHeal(player, dungeonRandom, 31, companion); // 1.2.8: at least 20% of the companion's MaxHP
                    healAmount = (int)DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
                    healAmount = (int)PotionBonus.ApplyOwnerBonuses(player, healAmount); // v1.1.11: the giver's Infirmary
                    companion.HP = Math.Min(companion.MaxHP, companion.HP + healAmount);
                }
                long healed = companion.HP - oldHP;
                totalHealing += healed;
                terminal.SetColor("green");
                terminal.WriteLine($"  {Loc.Get("dungeon.teammate_recovers", companion.DisplayName, healed)}");

                // Sync companion HP
                if (companion.IsCompanion && companion.CompanionId.HasValue)
                {
                    UsurperRemake.Systems.CompanionSystem.Instance.SyncCompanionHP(companion);
                }
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("dungeon.used_potions_total", totalPotionsUsed, totalHealing));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.potions_remaining", player.Healing, player.MaxPotions));

        // Track statistics for total healing done
        if (totalPotionsUsed > 0)
        {
            // Record each potion used with average healing per potion
            for (int i = 0; i < totalPotionsUsed; i++)
            {
                player.Statistics.RecordPotionUsed(totalHealing / totalPotionsUsed);
            }
        }

        await Pacing.Wait(2500);
    }

    private async Task UseHealingPotion(Character player)
    {
        if (player.Healing <= 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.no_healing_potions"));
            await Pacing.Wait(1500);
            return;
        }

        if (player.HP >= player.MaxHP)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.already_full_health"));
            await Pacing.Wait(1500);
            return;
        }

        // Use one potion
        player.Healing--;
        long healAmount = player.MaxHP / 4;
        healAmount = DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
        healAmount = PotionBonus.ApplyOwnerBonuses(player, healAmount); // v1.1.11: Infirmary, before the cap
        long oldHP = player.HP;
        player.HP = Math.Min(player.MaxHP, player.HP + healAmount);
        long actualHeal = player.HP - oldHP;

        // Track statistics
        player.Statistics.RecordPotionUsed(actualHeal);

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.potion_glug"));
        terminal.WriteLine(Loc.Get("dungeon.drink_potion_recover", actualHeal));
        terminal.Write($"{Loc.Get("combat.bar_hp")}: ");
        DrawBar(player.HP, player.MaxHP, 25, "red", "darkgray");
        terminal.WriteLine($" {player.HP}/{player.MaxHP}");
        terminal.SetColor("gray");
        terminal.WriteLine($"{Loc.Get("ui.potions_remaining")}: {player.Healing}/{player.MaxPotions}");

        await Pacing.Wait(2000);
    }

    private async Task HealToFull(Character player)
    {
        if (player.Healing <= 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("dungeon.no_healing_potions"));
            await Pacing.Wait(1500);
            return;
        }

        if (player.HP >= player.MaxHP)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.already_full_health"));
            await Pacing.Wait(1500);
            return;
        }

        long healAmount = player.MaxHP / 4;
        healAmount = DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
        healAmount = PotionBonus.ApplyOwnerBonuses(player, healAmount); // v1.1.11: Infirmary, so potionsNeeded matches
        int potionsNeeded = (int)Math.Ceiling((double)(player.MaxHP - player.HP) / healAmount);
        int potionsToUse = Math.Min(potionsNeeded, (int)player.Healing);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.will_use_potions", potionsToUse));
        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync(""))
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.cancelled"));
            await Pacing.Wait(1000);
            return;
        }

        long oldHP = player.HP;
        int actualPotionsUsed = 0;
        for (int i = 0; i < potionsToUse; i++)
        {
            player.Healing--;
            actualPotionsUsed++;
            player.HP = Math.Min(player.MaxHP, player.HP + healAmount);
            if (player.HP >= player.MaxHP) break;
        }
        long actualHeal = player.HP - oldHP;

        // Track statistics
        player.Statistics.RecordPotionUsed(actualHeal);

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.potions_glug"));
        terminal.WriteLine(Loc.Get("dungeon.drink_potions_recover", actualPotionsUsed, actualHeal));
        terminal.Write($"{Loc.Get("combat.bar_hp")}: ");
        DrawBar(player.HP, player.MaxHP, 25, "red", "darkgray");
        terminal.WriteLine($" {player.HP}/{player.MaxHP}");
        terminal.SetColor("gray");
        terminal.WriteLine($"{Loc.Get("ui.potions_remaining")}: {player.Healing}/{player.MaxPotions}");

        await Pacing.Wait(2000);
    }

    private async Task BuyPotionsFromMonk(Character player)
    {
        bool canBuyHealing = player.Healing < player.MaxPotions;
        bool canBuyMana = player.ManaPotions < player.MaxManaPotions; // v0.52.5: non-casters can buy for teammates

        terminal.ClearScreen();
        terminal.SetColor("cyan");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.monk_appears"));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.monk_greeting"));
        terminal.WriteLine("");

        // Calculate costs
        int healCost = 50 + (player.Level * 10);
        int manaCost = (int)GameConfig.GetManaPotionCost(player.Level);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.monk_your_gold", player.Gold));
        terminal.WriteLine("");

        if (canBuyHealing)
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("H");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.monk_healing_option", healCost, player.Healing, player.MaxPotions));
        }
        else
        {
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("dungeon.monk_healing_full", player.Healing, player.MaxPotions));
        }

        if (canBuyMana)
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("M");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("blue");
            terminal.WriteLine(Loc.Get("dungeon.monk_mana_option", manaCost, player.ManaPotions, player.MaxManaPotions));
        }
        else if (SpellSystem.HasSpells(player))
        {
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("dungeon.monk_mana_full", player.ManaPotions, player.MaxManaPotions));
        }

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("C");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.cancel"));
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("ui.choice"));
        terminal.SetColor("white");
        var choice = (await terminal.GetInput("")).Trim().ToUpper();

        if (choice == "H" && canBuyHealing)
        {
            await MonkBuyPotionTypeInDungeon(player, "healing", healCost,
                (int)player.Healing, player.MaxPotions,
                bought => { player.Healing += bought; });
        }
        else if (choice == "M" && canBuyMana)
        {
            await MonkBuyPotionTypeInDungeon(player, "mana", manaCost,
                (int)player.ManaPotions, player.MaxManaPotions,
                bought => { player.ManaPotions += bought; });
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.monk_another_time"));
            await Pacing.Wait(1500);
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.monk_fades"));
        await Pacing.Wait(2000);
    }

    private async Task MonkBuyPotionTypeInDungeon(Character player, string potionType, int costPerPotion,
        int currentCount, int maxCount, Action<int> applyPurchase)
    {
        int roomForPotions = maxCount - currentCount;
        int maxAffordable = (int)(player.Gold / costPerPotion);
        int maxCanBuy = Math.Min(roomForPotions, maxAffordable);

        if (maxCanBuy <= 0)
        {
            if (roomForPotions <= 0)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.monk_max_potions", potionType));
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("dungeon.monk_no_gold"));
            }
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.monk_how_many", potionType, maxCanBuy));
        terminal.Write("> ");
        terminal.SetColor("white");

        var amountInput = await terminal.GetInput("");

        if (!int.TryParse(amountInput.Trim(), out int amount) || amount < 1)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.monk_cancel"));
            await Pacing.Wait(1500);
            return;
        }

        if (amount > maxCanBuy)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.monk_only_provide", maxCanBuy));
            amount = maxCanBuy;
        }

        long totalCost = amount * costPerPotion;
        player.Gold -= totalCost;
        applyPurchase(amount);
        player.Statistics?.RecordPurchase(totalCost);
        player.Statistics?.RecordGoldSpent(totalCost);
        AchievementSystem.CheckAchievements(player); // v0.61.3: immediate achievement check

        string color = potionType == "mana" ? "blue" : "bright_green";
        terminal.WriteLine("");
        terminal.SetColor(color);
        terminal.WriteLine(Loc.Get("dungeon.monk_purchased", amount, potionType, totalCost));
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.monk_gold_remaining", player.Gold));
    }
    
    private async Task ShowDungeonMap()
    {
        if (currentFloor == null)
        {
            terminal.WriteLine(Loc.Get("dungeon.no_floor_map"), "gray");
            await Pacing.Wait(1500);
            return;
        }

        // Electron graphical client — emit map data
        if (GameConfig.ElectronMode)
        {
            var mapPositions = BuildRoomPositionMap();
            if (mapPositions.Count > 0)
            {
                var rooms = mapPositions.Select(kvp =>
                {
                    var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == kvp.Key);
                    if (room == null) return null;
                    bool isCurrent = room.Id == currentFloor.CurrentRoomId;
                    return new
                    {
                        id = room.Id,
                        x = kvp.Value.x,
                        y = kvp.Value.y,
                        name = room.Name,
                        symbol = GetRoomMapChar(room).ToString(),
                        type = isCurrent ? "player" :
                               !room.IsExplored ? "unknown" :
                               room.IsBossRoom && !room.IsCleared ? "boss" :
                               room.HasStairsDown ? "stairs" :
                               room.IsCleared ? "cleared" :
                               room.HasMonsters ? "monsters" : "safe",
                        explored = room.IsExplored,
                        cleared = room.IsCleared,
                        hasMonsters = room.HasMonsters,
                        isBoss = room.IsBossRoom,
                        hasStairs = room.HasStairsDown,
                        hasTreasure = room.HasTreasure,
                        hasEvent = room.HasEvent,
                        exits = room.Exits.Keys.Select(d => d.ToString().Substring(0, 1)).ToList()
                    };
                }).Where(r => r != null).ToList();

                int mapExplored = currentFloor.Rooms.Count(r => r.IsExplored);
                int mapCleared = currentFloor.Rooms.Count(r => r.IsCleared);
                int mapTotal = currentFloor.Rooms.Count;

                ElectronBridge.Emit("dungeon_map", new
                {
                    floor = currentDungeonLevel,
                    theme = currentFloor.Theme.ToString(),
                    rooms,
                    explored = mapExplored,
                    cleared = mapCleared,
                    total = mapTotal,
                    bossDefeated = currentFloor.BossDefeated,
                    currentRoomName = currentFloor.GetCurrentRoom()?.Name ?? Loc.Get("dungeon.electron_room_unknown")
                });

                // In Electron mode, skip text rendering — graphical overlay handles it
                ElectronBridge.EmitPressAnyKey();
                await terminal.GetInput(""); // v1.1.14: pause-exempt: Electron branch (shelved client); the overlay already got EmitPressAnyKey
                return;
            }
        }

        if (GameConfig.ScreenReaderMode)
        {
            await ShowDungeonMapScreenReader();
            return;
        }

        terminal.ClearScreen();

        // Build spatial map from room connections
        var roomPositions = BuildRoomPositionMap();

        if (roomPositions.Count == 0)
        {
            terminal.WriteLine(Loc.Get("dungeon.map_unavailable"), "gray");
            await terminal.PressAnyKey();
            return;
        }

        // Find bounds
        int minX = roomPositions.Values.Min(p => p.x);
        int maxX = roomPositions.Values.Max(p => p.x);
        int minY = roomPositions.Values.Min(p => p.y);
        int maxY = roomPositions.Values.Max(p => p.y);

        // Create position lookup
        var posToRoom = new Dictionary<(int x, int y), DungeonRoom>();
        foreach (var kvp in roomPositions)
        {
            var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == kvp.Key);
            if (room != null)
                posToRoom[kvp.Value] = room;
        }

        // Map dimensions for the grid (each room = 4 chars wide, 2 rows tall)
        int mapWidth = (maxX - minX + 1) * 4 + 1;

        // Header line
        string themeColor = GetThemeColor(currentFloor.Theme);
        terminal.SetColor(themeColor);
        int explored = currentFloor.Rooms.Count(r => r.IsExplored);
        int cleared = currentFloor.Rooms.Count(r => r.IsCleared);
        int total = currentFloor.Rooms.Count;
        terminal.WriteLine($" {Loc.Get("dungeon.map_header", currentDungeonLevel, GetThemeShortName(currentFloor.Theme), explored, total, cleared)}");
        terminal.SetColor("darkgray");
        terminal.WriteLine(new string('─', 78));

        // Render compact roguelike map
        // Each room: 1 char symbol, connections: ─ (horizontal), │ (vertical)
        // Layout: 4 chars per room column (room + padding), 2 rows per room row (room + vertical connector)
        int legendRow = 0;
        // 1.2.3: the legend rows (a blank row, the title, a blank row, seven symbols, a blank row)
        // are drawn by RenderLegendEntry in the player's language; this is only their count.
        const int legendRows = 11;

        for (int y = minY; y <= maxY; y++)
        {
            // === Room row ===
            // Left padding for centering (map area is left ~50 chars, legend on right)
            terminal.Write("  ");
            for (int x = minX; x <= maxX; x++)
            {
                if (posToRoom.TryGetValue((x, y), out var room))
                {
                    // West connector — only draw if target room is at adjacent grid position
                    bool hasWest = room.Exits.TryGetValue(Direction.West, out var westExit)
                        && roomPositions.TryGetValue(westExit.TargetRoomId, out var westPos)
                        && westPos == (x - 1, y);
                    if (hasWest && room.IsExplored)
                    {
                        terminal.SetColor("darkgray");
                        terminal.Write("───");
                    }
                    else if (x > minX)
                    {
                        terminal.Write("   ");
                    }
                    else
                    {
                        terminal.Write("  ");
                    }

                    // Room symbol (1 char, colored)
                    char sym = GetRoomMapChar(room);
                    string color = GetRoomMapColor(room);
                    terminal.SetColor(color);
                    terminal.Write(sym.ToString());
                }
                else
                {
                    // Empty cell
                    terminal.Write(x > minX ? "    " : "   ");
                }
            }

            // Right-side legend
            if (legendRow < legendRows)
                RenderLegendEntry(legendRow, 50);
            legendRow++;
            terminal.WriteLine("");

            // === Vertical connector row ===
            if (y < maxY)
            {
                terminal.Write("  ");
                for (int x = minX; x <= maxX; x++)
                {
                    if (posToRoom.TryGetValue((x, y), out var room))
                    {
                        // South connector — only draw if target room is at grid position below
                        bool hasSouth = room.Exits.TryGetValue(Direction.South, out var southExit)
                            && roomPositions.TryGetValue(southExit.TargetRoomId, out var southPos)
                            && southPos == (x, y + 1);
                        if (hasSouth && room.IsExplored)
                        {
                            terminal.SetColor("darkgray");
                            if (x == minX)
                                terminal.Write("  │");
                            else
                                terminal.Write("   │");
                        }
                        else
                        {
                            terminal.Write(x == minX ? "   " : "    ");
                        }
                    }
                    else
                    {
                        terminal.Write(x == minX ? "   " : "    ");
                    }
                }

                if (legendRow < legendRows)
                    RenderLegendEntry(legendRow, 50);
                legendRow++;
                terminal.WriteLine("");
            }
        }

        // Print remaining legend entries if map was small. 1.3.10 (play test R13): they start at the column the rows
        // beside the map put theirs, the map's width (every room row and connector row is mapWidth wide), not at 50
        while (legendRow < legendRows)
        {
            terminal.Write(new string(' ', mapWidth));
            RenderLegendEntry(legendRow, 0);
            legendRow++;
            terminal.WriteLine("");
        }

        terminal.SetColor("darkgray");
        terminal.WriteLine(new string('─', 78));

        // Current room info + boss status on one line
        var currentRoom = currentFloor.GetCurrentRoom();
        terminal.SetColor("white");
        terminal.Write($" {Loc.Get("dungeon.location_label")}: ");
        terminal.SetColor("yellow");
        terminal.Write(currentRoom?.Name ?? Loc.Get("dungeon.unknown"));
        if (currentFloor.BossDefeated)
        {
            terminal.SetColor("bright_green");
            terminal.Write(GameConfig.ScreenReaderMode ? $"  * {Loc.Get("dungeon.boss_defeated_label")}" : $"  \u2605 {Loc.Get("dungeon.boss_defeated_label")}");
        }
        terminal.WriteLine("");
        // 2.0 phase 3a: the web client's map, the rooms and corridors just drawn (web client sessions only)
        EmitWebMap(roomPositions, explored, total, cleared);

        terminal.WriteLine("");
        terminal.SetColor("gray");

        // Persistent mini-map toggle, surfaced where map users already are. BBS/compact
        // sessions never render the mini-map, so don't advertise the toggle there.
        var mapPlayer = GetCurrentPlayer();
        if (!IsBBSSession && mapPlayer != null)
        {
            terminal.WriteLine($" {Loc.Get("dungeon.automap_toggle_hint", mapPlayer.DungeonAutoMap ? Loc.Get("prefs.on") : Loc.Get("prefs.off"))}");
            terminal.WriteLine($" {Loc.Get("dungeon.press_enter_continue")}");
            var mapInput = await terminal.GetInput("");
            if (mapInput.Trim().ToUpperInvariant() == "P")
            {
                mapPlayer.DungeonAutoMap = !mapPlayer.DungeonAutoMap;
                terminal.WriteLine(Loc.Get(mapPlayer.DungeonAutoMap ? "dungeon.automap_enabled" : "dungeon.automap_disabled"), "green");
                await GameEngine.Instance.SaveCurrentGame();
                await Pacing.Wait(800);
            }
            return;
        }

        await terminal.PressAnyKey(Loc.Get("dungeon.press_enter_continue"));
    }

    /// <summary>
    /// 2.0 phase 3a: Client.Map with each room draw, so the web client's map follows the player from room to room.
    /// Not for the screen reader, whose map screen draws no map. The web client check comes before any position work.
    /// </summary>
    private void EmitWebMapForRoom()
    {
        if (!UsurperRemake.Server.GmcpBridge.IsWebClientActive || currentFloor == null || GameConfig.ScreenReaderMode) return;
        var roomPositions = BuildRoomPositionMap();
        if (roomPositions.Count == 0) return;
        EmitWebMap(roomPositions, currentFloor.Rooms.Count(r => r.IsExplored), currentFloor.Rooms.Count, currentFloor.Rooms.Count(r => r.IsCleared));
    }

    /// <summary>
    /// 2.0 phase 3a: GMCP Client.Map for the web client, sent from the map screen (M) as it draws and with each room
    /// draw (EmitWebMapForRoom). Rooms at their BuildRoomPositionMap places, each with the symbol the text map prints
    /// (GetRoomMapChar), and the corridors the text map draws (from an explored room, west or south, to the room placed
    /// beside it). Explored rooms and the room the player stands in are always listed. An unexplored room, a "?" on the
    /// text map, is listed as "unknown" with nothing else about it, but only when it can be reached through exits that
    /// are not hidden and unrevealed, from the entrance or from a room the player has seen; a corridor through a hidden,
    /// unrevealed exit is never listed. So the frame names no secret way and no room that only a secret way leads to,
    /// though the text map draws both. The header's counts (explored, total, cleared), the floor and the location line
    /// as the text prints them; room is the current room's id, as Room.Info sends it. Web client sessions only.
    /// </summary>
    private void EmitWebMap(Dictionary<string, (int x, int y)> roomPositions, int explored, int total, int cleared)
    {
        if (!UsurperRemake.Server.GmcpBridge.IsWebClientActive || currentFloor == null) return;
        static bool Open(RoomExit e) => !(e.IsHidden && !e.IsRevealed);
        // the rooms reachable without a secret way: from the entrance and every room the player has seen, over open exits
        var byId = new Dictionary<string, DungeonRoom>();
        foreach (var r in currentFloor.Rooms) byId.TryAdd(r.Id, r);
        var reachable = new HashSet<string>();
        var queue = new Queue<string>();
        void Seed(string? id) { if (!string.IsNullOrEmpty(id) && byId.ContainsKey(id) && reachable.Add(id)) queue.Enqueue(id); }
        Seed(string.IsNullOrEmpty(currentFloor.EntranceRoomId) ? currentFloor.Rooms.FirstOrDefault()?.Id : currentFloor.EntranceRoomId);
        Seed(currentFloor.CurrentRoomId);
        foreach (var r in currentFloor.Rooms) if (r.IsExplored) Seed(r.Id);
        while (queue.Count > 0)
            foreach (var exit in byId[queue.Dequeue()].Exits.Values)
                if (Open(exit)) Seed(exit.TargetRoomId);
        var listed = new Dictionary<string, (DungeonRoom room, int x, int y)>();
        foreach (var (id, pos) in roomPositions)
        {
            if (!byId.TryGetValue(id, out var room)) continue;
            if (room.IsExplored || room.Id == currentFloor.CurrentRoomId || reachable.Contains(id)) listed[id] = (room, pos.x, pos.y);
        }
        var links = new List<object>();
        foreach (var (room, x, y) in listed.Values)
        {
            if (!room.IsExplored) continue;   // the text draws a corridor only from an explored room
            foreach (var (dir, dx, dy) in new[] { (Direction.West, -1, 0), (Direction.South, 0, 1) })
            {
                if (room.Exits.TryGetValue(dir, out var exit) && Open(exit)
                    && listed.TryGetValue(exit.TargetRoomId, out var to) && to.x == x + dx && to.y == y + dy)
                    links.Add(new { x1 = x, y1 = y, x2 = to.x, y2 = to.y });
            }
        }
        var current = currentFloor.GetCurrentRoom();
        UsurperRemake.Server.GmcpBridge.EmitWebClient("Client.Map", new
        {
            level = currentDungeonLevel,
            theme = GetThemeShortName(currentFloor.Theme),
            themeId = currentFloor.Theme.ToString(),
            explored,
            total,
            cleared,
            room = currentFloor.CurrentRoomId,
            location = current?.Name ?? Loc.Get("dungeon.unknown"),
            bossDefeated = currentFloor.BossDefeated,
            rooms = listed.Values.Select(r => new
            {
                x = r.x,
                y = r.y,
                kind = GetRoomMapChar(r.room) switch
                {
                    '@' => "here",
                    'B' => "boss",
                    '>' => "stairs",
                    '#' => "cleared",
                    '\u2588' => "monsters",
                    '?' => "unknown",   // GetRoomMapChar gives '?' before boss, stairs or monsters: nothing else of it
                    _ => "safe",
                },
            }).ToList(),
            links,
        });
    }

    private async Task ShowDungeonMapScreenReader()
    {
        await ShowDungeonNavigator();
    }

    /// <summary>
    /// v0.65.4: BFS from the current room to the nearest room that still has monsters (explored or
    /// not -- a first-time player "hears" it through the walls), returning the first-step direction
    /// and the distance in rooms. Used to point brand-new zero-kill players at their first fight,
    /// since all the Main Street onboarding guidance stops at the dungeon door.
    /// </summary>
    private bool TryFindNearestFightDirection(out Direction firstStep, out int distance)
    {
        firstStep = default;
        distance = 0;
        if (currentFloor == null) return false;
        var current = currentFloor.GetCurrentRoom();
        if (current == null) return false;

        var parent = new Dictionary<string, (string parentId, Direction dir)>();
        var visited = new HashSet<string> { current.Id };
        var queue = new Queue<string>();
        queue.Enqueue(current.Id);
        string? foundId = null;
        while (queue.Count > 0 && foundId == null)
        {
            var roomId = queue.Dequeue();
            var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == roomId);
            if (room == null) continue;
            foreach (var kvp in room.Exits.OrderBy(e => e.Key))
            {
                var targetId = kvp.Value.TargetRoomId;
                if (visited.Contains(targetId)) continue;
                var target = currentFloor.Rooms.FirstOrDefault(r => r.Id == targetId);
                if (target == null) continue;
                visited.Add(targetId);
                parent[targetId] = (roomId, kvp.Key);
                if (target.HasMonsters && !target.IsCleared) { foundId = targetId; break; }
                queue.Enqueue(targetId);
            }
        }
        if (foundId == null) return false;

        var steps = new List<Direction>();
        string cursor = foundId;
        while (cursor != current.Id && parent.ContainsKey(cursor))
        {
            var (pid, dir) = parent[cursor];
            steps.Add(dir);
            cursor = pid;
        }
        if (steps.Count == 0) return false;
        steps.Reverse();
        firstStep = steps[0];
        distance = steps.Count;
        return true;
    }

    /// <summary>
    /// v0.65.4: one diegetic line pointing a brand-new zero-kill player at their first fight. Only
    /// fires for a level-1 player with no kills on floor 1, and only when the current room isn't
    /// already a fight (if it is, the fight is right here). Kept aesthetic-friendly: a sound in the
    /// dark, not a tutorial arrow.
    /// </summary>
    private void ShowFirstFightGuidance(DungeonRoom room, Character? player)
    {
        if (player == null || player.MKills > 0 || player.Level > 1 || currentDungeonLevel != 1) return;
        if (room.HasMonsters && !room.IsCleared) return;
        if (!TryFindNearestFightDirection(out var dir, out int dist)) return;

        string dirName = Loc.Get($"dungeon.dir_{dir.ToString().ToLowerInvariant()}");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  {Loc.Get("dungeon.first_fight_guidance", dirName, dist)}");
        terminal.SetColor("white");
    }

    private async Task ShowDungeonNavigator()
    {
        if (currentFloor == null)
        {
            terminal.WriteLine(Loc.Get("dungeon.no_floor_data"), "gray");
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();

        int explored = currentFloor!.Rooms.Count(r => r.IsExplored);
        int cleared = currentFloor.Rooms.Count(r => r.IsCleared);
        int total = currentFloor.Rooms.Count;

        var current = currentFloor.GetCurrentRoom();
        terminal.WriteLine(Loc.Get("dungeon.guide_title", currentDungeonLevel, currentFloor.Theme), "bright_yellow");
        if (current != null)
        {
            terminal.Write(Loc.Get("dungeon.you_are_in", current.Name), "white");
            terminal.WriteLine($" ({GetRoomStatusText(current)})", "gray");
            var exitDirs = current.Exits.Keys.OrderBy(d => d).Select(d => d.ToString());
            terminal.WriteLine(Loc.Get("dungeon.guide_exits", string.Join(", ", exitDirs)), "gray");
        }
        if (current != null) ShowGuardedLine(current);
        terminal.WriteLine(Loc.Get("dungeon.explored_cleared_count", explored, total, cleared, total), "gray");
        if (currentFloor.BossDefeated)
            terminal.WriteLine(Loc.Get("dungeon.boss_defeated"), "bright_green");
        terminal.WriteLine("");

        // Build BFS parent map from current room through explored rooms
        var parentMap = new Dictionary<string, (string parentId, Direction direction)>();
        var bfsQueue = new Queue<string>();
        var bfsVisited = new HashSet<string>();
        string startId = current?.Id ?? "";
        if (!string.IsNullOrEmpty(startId))
        {
            bfsVisited.Add(startId);
            bfsQueue.Enqueue(startId);
        }
        while (bfsQueue.Count > 0)
        {
            var roomId = bfsQueue.Dequeue();
            var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == roomId);
            if (room == null) continue;
            foreach (var kvp in room.Exits)
            {
                if (bfsVisited.Contains(kvp.Value.TargetRoomId)) continue;
                if (roomId == startId && !IsExitOpen(room, kvp.Key)) continue;   // 1.3.24: a guarded room is left by the way back
                var target = currentFloor.Rooms.FirstOrDefault(r => r.Id == kvp.Value.TargetRoomId);
                if (target == null) continue;
                bfsVisited.Add(kvp.Value.TargetRoomId);
                parentMap[kvp.Value.TargetRoomId] = (roomId, kvp.Key);
                // Only continue BFS through explored rooms — unexplored rooms are reachable but not waypoints
                if (target.IsExplored)
                    bfsQueue.Enqueue(kvp.Value.TargetRoomId);
            }
        }

        // Find targets
        string? stairsRoomId = null;
        string? bossRoomId = null;
        string? nearestUnexploredId = null;
        string? nearestUnclearedId = null;
        string? outpostId = null;

        // BFS order guarantees nearest first, so iterate parentMap keys in insertion order
        foreach (var roomId in bfsVisited)
        {
            if (roomId == startId) continue;
            var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == roomId);
            if (room == null) continue;

            if (stairsRoomId == null && room.HasStairsDown && room.IsExplored)
                stairsRoomId = roomId;
            if (bossRoomId == null && room.IsBossRoom && !room.IsCleared && room.IsExplored)
                bossRoomId = roomId;
            if (nearestUnexploredId == null && !room.IsExplored)
                nearestUnexploredId = roomId;
            if (nearestUnclearedId == null && room.IsExplored && !room.IsCleared && room.HasMonsters)
                nearestUnclearedId = roomId;
            if (outpostId == null && room.IsExplored && room.HasEvent && !room.EventCompleted
                && room.EventType == DungeonEventType.Settlement)
                outpostId = roomId;
        }

        // Menu
        var options = new List<(string key, string label, string? targetId)>();
        if (nearestUnexploredId != null)
            options.Add(("U", Loc.Get("dungeon.nav_unexplored"), nearestUnexploredId));
        if (nearestUnclearedId != null)
            options.Add(("C", Loc.Get("dungeon.nav_uncleared"), nearestUnclearedId));
        if (stairsRoomId != null)
            options.Add(("S", Loc.Get("dungeon.nav_stairs"), stairsRoomId));
        if (bossRoomId != null)
            options.Add(("B", Loc.Get("dungeon.nav_boss"), bossRoomId));
        if (outpostId != null)
            options.Add(("O", Loc.Get("dungeon.nav_outpost"), outpostId));

        if (options.Count == 0)
        {
            bool finished = explored == total && cleared == total && currentFloor.BossDefeated;
            terminal.WriteLine(Loc.Get(finished ? "dungeon.floor_cleared" : "dungeon.no_known_destinations"), "gray");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        terminal.WriteLine(Loc.Get("dungeon.directions_to"), "white");
        foreach (var opt in options)
        {
            var path = BuildDirectionPath(opt.targetId!, startId, parentMap);
            var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == opt.targetId);
            string roomName = room?.Name ?? "unknown";
            string dist = path != null
                ? Loc.Get(path.Count == 1 ? "dungeon.nav_room_away" : "dungeon.nav_rooms_away", path.Count)
                : "?";
            UIHelper.WriteRow(terminal, $"  [{opt.key}] {opt.label} - {roomName}, {dist}", "bright_cyan");
        }
        terminal.WriteLine($"  [{Loc.Get("dungeon.enter_key")}] {Loc.Get("dungeon.return_to_dungeon")}", "gray");
        terminal.WriteLine("");

        string choice = (await terminal.GetInput(Loc.Get("dungeon.navigate_to_prompt"))).Trim().ToUpperInvariant();

        var selected = options.FirstOrDefault(o => o.key == choice);
        if (selected.targetId != null)
        {
            var roomIdPath = BuildRoomIdPath(selected.targetId, startId, parentMap);
            if (roomIdPath != null && roomIdPath.Count > 0)
            {
                long startHP = currentPlayer.HP;
                foreach (var roomId in roomIdPath)
                {
                    _followingRoute = true;
                    try { await MoveToRoom(roomId); }
                    finally { _followingRoute = false; }
                    if (currentFloor.CurrentRoomId != roomId) break;   // 1.3.24: the party ran back from a fight on the way
                    // MoveToRoom handles traps, events, combat — stop if anything happened
                    if (currentPlayer.HP <= 0) break;
                    if (currentPlayer.HP < startHP) break;
                    // Apply poison tick for each room traversed
                    if (currentPlayer.Poison > 0)
                    {
                        await ApplyPoisonDamage();
                        if (currentPlayer.HP <= 0) break;
                    }
                    var rm = currentFloor.GetCurrentRoom();
                    if (rm != null && rm.HasMonsters && !rm.IsCleared) break;
                }
                RequestRedisplay();
            }
        }
    }

    private List<Direction>? BuildDirectionPath(string targetId, string startId,
        Dictionary<string, (string parentId, Direction direction)> parentMap)
    {
        if (!parentMap.ContainsKey(targetId)) return null;

        var path = new List<Direction>();
        string current = targetId;
        while (current != startId && parentMap.TryGetValue(current, out var parent))
        {
            path.Add(parent.direction);
            current = parent.parentId;
        }
        path.Reverse();
        return path;
    }

    private List<string>? BuildRoomIdPath(string targetId, string startId,
        Dictionary<string, (string parentId, Direction direction)> parentMap)
    {
        if (!parentMap.ContainsKey(targetId)) return null;

        var path = new List<string>();
        string current = targetId;
        while (current != startId && parentMap.TryGetValue(current, out var parent))
        {
            path.Add(current);
            current = parent.parentId;
        }
        if (current != startId) return null;
        path.Reverse();
        return path;
    }

    private string GetRoomStatusText(DungeonRoom room)
    {
        if (room.IsBossRoom && !room.IsCleared)
            return Loc.Get("dungeon.status_boss_uncleared");
        if (room.IsBossRoom && room.IsCleared)
            return Loc.Get("dungeon.status_boss_cleared");
        if (room.HasMonsters && !room.IsCleared)
            return Loc.Get("dungeon.status_monsters");
        if (room.HasStairsDown)
            return room.IsCleared ? Loc.Get("dungeon.status_stairs_cleared") : Loc.Get("dungeon.status_stairs");
        if (room.IsCleared)
            return Loc.Get("dungeon.status_cleared");
        return Loc.Get("dungeon.status_explored");
    }

    /// <summary>
    /// BFS from a room to check if all reachable explored rooms in that direction are cleared.
    /// Used in screen reader mode to mark exits as "fully cleared" so players know they can skip them.
    /// </summary>
    private bool IsDirectionFullyCleared(string startRoomId, string comingFromRoomId)
    {
        if (currentFloor == null) return false;
        var visited = new HashSet<string> { comingFromRoomId }; // don't path back
        var queue = new Queue<string>();
        visited.Add(startRoomId);
        queue.Enqueue(startRoomId);

        while (queue.Count > 0)
        {
            var roomId = queue.Dequeue();
            var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == roomId);
            if (room == null) continue;

            if (!room.IsExplored) return false; // unexplored room reachable — not fully cleared
            if (!room.IsCleared) return false;   // uncleared room — not fully cleared

            foreach (var exit in room.Exits.Values)
            {
                if (!visited.Contains(exit.TargetRoomId))
                {
                    visited.Add(exit.TargetRoomId);
                    queue.Enqueue(exit.TargetRoomId);
                }
            }
        }
        return true;
    }

    private bool _followingRoute;
    private Random _companionCommentRng = Random.Shared;
    private string? _lastNavigationLine;

    private Character? NavigationSpeaker()
    {
        var speakers = PresentTeammates().Where(t => t.IsAlive && !t.IsGroupedPlayer && !t.IsEcho
            && (t.IsCompanion || t is NPC)).ToList();
        return speakers.Count == 0 ? null : speakers[_companionCommentRng.Next(speakers.Count)];
    }

    private string NavigationLineKey(string prefix, int count)
    {
        int index = _companionCommentRng.Next(count);
        if (_lastNavigationLine == $"{prefix}.{index}")
            index = (index + 1) % count;
        _lastNavigationLine = $"{prefix}.{index}";
        return _lastNavigationLine;
    }

    /// <summary>
    /// After clearing a room, a companion may suggest which direction to go next.
    /// ~40% chance to fire, picks a random active companion with personality-appropriate lines.
    /// </summary>
    private async Task TryCompanionNavigationComment(DungeonRoom clearedRoom)
    {
        if (_followingRoute || teammates.Count == 0 || currentFloor == null) return;
        if (_companionCommentRng.Next(100) >= 40) return; // 40% chance

        // Find an uncleared or unexplored exit to suggest
        Direction? suggestDir = null;
        foreach (var exit in clearedRoom.Exits)
        {
            var target = currentFloor.GetRoom(exit.Value.TargetRoomId);
            if (target == null) continue;
            if (!target.IsExplored) { suggestDir = exit.Key; break; }
            if (!target.IsCleared) { suggestDir = exit.Key; break; }
        }
        if (suggestDir == null) return; // all exits cleared/explored, nothing to suggest

        string dir = Loc.Get($"companion.dir.{suggestDir.Value.ToString().ToLower()}");

        var speaker = NavigationSpeaker();
        if (speaker == null) return;
        string name = speaker.DisplayName ?? speaker.Name2 ?? Loc.Get("companion.generic_name");

        // Personality-based lines (localized; {0} = localized direction)
        var (navPrefix, navCount) = speaker.CompanionId switch
        {
            CompanionId.Vex => ("companion.nav.vex", 4),
            CompanionId.Lyris => ("companion.nav.lyris", 3),
            CompanionId.Aldric => ("companion.nav.aldric", 3),
            CompanionId.Mira => ("companion.nav.mira", 3),
            _ => ("companion.nav.generic", 3),
        };
        string line = Loc.Get(NavigationLineKey(navPrefix, navCount), dir);
        terminal.SetColor("cyan");
        terminal.WriteLine($"{name}: \"{line}\"");
        await Pacing.Wait(800);
    }

    /// <summary>
    /// When the player backtracks into a fully-cleared branch, a companion may comment.
    /// ~30% chance to fire.
    /// </summary>
    private async Task TryCompanionBacktrackComment()
    {
        if (teammates.Count == 0) return;
        if (_companionCommentRng.Next(100) >= 30) return; // 30% chance

        var speaker = NavigationSpeaker();
        if (speaker == null) return;
        string name = speaker.DisplayName ?? speaker.Name2 ?? Loc.Get("companion.generic_name");

        var (btPrefix, btCount) = speaker.CompanionId switch
        {
            CompanionId.Vex => ("companion.backtrack.vex", 4),
            CompanionId.Lyris => ("companion.backtrack.lyris", 3),
            CompanionId.Aldric => ("companion.backtrack.aldric", 3),
            CompanionId.Mira => ("companion.backtrack.mira", 3),
            _ => ("companion.backtrack.generic", 3),
        };
        string line = Loc.Get(NavigationLineKey(btPrefix, btCount));
        terminal.SetColor("cyan");
        terminal.WriteLine($"{name}: \"{line}\"");
        await Pacing.Wait(1000);
    }

    /// <summary>
    /// Get single-character map symbol for a room (roguelike style)
    /// </summary>
    /// <summary>
    /// Compact persistent version of the [M] map, rendered inline with the room view
    /// when the DungeonAutoMap preference is on. Same symbols and colors as
    /// ShowDungeonMap, but 2 chars per room column, no legend, and connector rows
    /// are only printed when a north/south link actually exists in that row.
    /// Callers gate on mode: the BBS/compact view never calls this (25-row budget),
    /// SR players get the navigator, Electron gets the graphical overlay.
    /// </summary>
    private void RenderMiniMap()
    {
        if (currentFloor == null)
            return;

        var roomPositions = BuildRoomPositionMap();
        if (roomPositions.Count == 0)
            return;

        var posToRoom = new Dictionary<(int x, int y), DungeonRoom>();
        foreach (var kvp in roomPositions)
        {
            var mapRoom = currentFloor.Rooms.FirstOrDefault(r => r.Id == kvp.Key);
            if (mapRoom != null)
                posToRoom[kvp.Value] = mapRoom;
        }

        int minX = roomPositions.Values.Min(p => p.x);
        int maxX = roomPositions.Values.Max(p => p.x);
        int minY = roomPositions.Values.Min(p => p.y);
        int maxY = roomPositions.Values.Max(p => p.y);

        int explored = currentFloor.Rooms.Count(r => r.IsExplored);
        int total = currentFloor.Rooms.Count;
        terminal.SetColor("darkgray");
        terminal.WriteLine($"  {Loc.Get("dungeon.automap_caption", explored, total)}");

        for (int y = minY; y <= maxY; y++)
        {
            terminal.Write("  ");
            for (int x = minX; x <= maxX; x++)
            {
                if (posToRoom.TryGetValue((x, y), out var room))
                {
                    if (x > minX)
                    {
                        bool hasWest = room.Exits.TryGetValue(Direction.West, out var westExit)
                            && roomPositions.TryGetValue(westExit.TargetRoomId, out var westPos)
                            && westPos == (x - 1, y);
                        terminal.SetColor("darkgray");
                        terminal.Write(hasWest && room.IsExplored ? "─" : " ");
                    }
                    terminal.SetColor(GetRoomMapColor(room));
                    terminal.Write(GetRoomMapChar(room).ToString());
                }
                else
                {
                    terminal.Write(x > minX ? "  " : " ");
                }
            }
            terminal.WriteLine("");

            // Connector row -- skipped entirely when no room in this row links south
            if (y < maxY)
            {
                var connectorRow = new System.Text.StringBuilder("  ");
                bool anySouth = false;
                for (int x = minX; x <= maxX; x++)
                {
                    if (x > minX)
                        connectorRow.Append(' ');
                    bool hasSouth = posToRoom.TryGetValue((x, y), out var rowRoom)
                        && rowRoom.IsExplored
                        && rowRoom.Exits.TryGetValue(Direction.South, out var southExit)
                        && roomPositions.TryGetValue(southExit.TargetRoomId, out var southPos)
                        && southPos == (x, y + 1);
                    connectorRow.Append(hasSouth ? '│' : ' ');
                    anySouth |= hasSouth;
                }
                if (anySouth)
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine(connectorRow.ToString());
                }
            }
        }

        terminal.WriteLine("");
    }

    private char GetRoomMapChar(DungeonRoom room)
    {
        bool isCurrentRoom = room.Id == currentFloor?.CurrentRoomId;

        if (isCurrentRoom)
            return '@';
        if (!room.IsExplored)
            return '?';
        if (room.IsBossRoom && !room.IsCleared)
            return 'B';
        if (room.HasStairsDown)
            return '>';
        if (room.IsCleared)
            return '#';
        if (room.HasMonsters)
            return '\u2588'; // █ solid block
        return '\u00B7'; // · middle dot (explored, safe)
    }

    /// <summary>
    /// Render a legend entry at the right side of the map
    /// </summary>
    private void RenderLegendEntry(int index, int padTo)
    {
        // Legend entries rendered manually with terminal colors
        switch (index)
        {
            case 1:
                terminal.SetColor("white");
                terminal.Write($"  {Loc.Get("dungeon.map_legend_title")}");
                break;
            case 3:
                terminal.SetColor("bright_yellow");
                terminal.Write("  @ ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("dungeon.map_legend_you"));
                break;
            case 4:
                terminal.SetColor("green");
                terminal.Write("  # ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("dungeon.map_legend_cleared"));
                break;
            case 5:
                terminal.SetColor("red");
                terminal.Write("  \u2588 ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("dungeon.map_legend_monsters"));
                break;
            case 6:
                terminal.SetColor("blue");
                terminal.Write("  > ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("dungeon.map_legend_stairs"));
                break;
            case 7:
                terminal.SetColor("bright_red");
                terminal.Write("  B ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("dungeon.map_legend_boss"));
                break;
            case 8:
                terminal.SetColor("cyan");
                terminal.Write("  \u00B7 ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("dungeon.map_legend_safe"));
                break;
            case 9:
                terminal.SetColor("darkgray");
                terminal.Write("  ? ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("dungeon.map_legend_unknown"));
                break;
        }
    }

    /// <summary>
    /// Build a spatial position map centered on the current room.
    /// Uses local BFS (max 3 hops) so directions always match exits.
    /// Collisions are skipped — rooms that don't fit simply aren't shown.
    /// </summary>
    private Dictionary<string, (int x, int y)> BuildRoomPositionMap()
    {
        var positions = new Dictionary<string, (int x, int y)>();

        if (currentFloor == null || currentFloor.Rooms.Count == 0)
            return positions;

        // Start from entrance at origin so the map is stable regardless of player position
        var startId = currentFloor.EntranceRoomId;
        if (string.IsNullOrEmpty(startId) && currentFloor.Rooms.Count > 0)
            startId = currentFloor.Rooms[0].Id;

        var occupiedPositions = new HashSet<(int x, int y)>();
        positions[startId] = (0, 0);
        occupiedPositions.Add((0, 0));
        var queue = new Queue<(string roomId, int x, int y)>();
        queue.Enqueue((startId, 0, 0));

        // BFS with no depth limit — show all explored rooms on the map.
        // Rooms are connected with spatially consistent directions, so grid
        // positions won't conflict. The occupiedPositions check is a safety net.
        while (queue.Count > 0)
        {
            var (roomId, x, y) = queue.Dequeue();

            var room = currentFloor.Rooms.FirstOrDefault(r => r.Id == roomId);
            if (room == null) continue;

            foreach (var exit in room.Exits)
            {
                var targetId = exit.Value.TargetRoomId;
                if (positions.ContainsKey(targetId)) continue;

                int newX = x, newY = y;
                switch (exit.Key)
                {
                    case Direction.North: newY--; break;
                    case Direction.South: newY++; break;
                    case Direction.East: newX++; break;
                    case Direction.West: newX--; break;
                }

                // Skip if position already taken (safety net for legacy saves)
                if (occupiedPositions.Contains((newX, newY)))
                    continue;

                positions[targetId] = (newX, newY);
                occupiedPositions.Add((newX, newY));
                queue.Enqueue((targetId, newX, newY));
            }
        }

        return positions;
    }

    /// <summary>
    /// Get the map symbol for a room (3 chars)
    /// </summary>
    private string GetRoomMapSymbol(DungeonRoom room)
    {
        bool isCurrentRoom = room.Id == currentFloor?.CurrentRoomId;

        if (isCurrentRoom)
            return "[@]";
        if (!room.IsExplored)
            return "[?]";
        if (room.IsBossRoom)
            return "[B]";
        if (room.HasStairsDown)
            return "[>]";
        if (room.IsCleared)
            return "[#]";
        if (room.HasMonsters)
            return "[!]";
        return "[.]";
    }

    /// <summary>
    /// Render a map line with proper colors for each room symbol
    /// </summary>
    private void RenderColoredMapLine(string line, Dictionary<(int x, int y), DungeonRoom> posToRoom, int minX, int maxX, int y)
    {
        int charIndex = 0;
        for (int x = minX; x <= maxX; x++)
        {
            if (posToRoom.TryGetValue((x, y), out var room))
            {
                // West corridor (1 char)
                terminal.SetColor("darkgray");
                terminal.Write(line.Substring(charIndex, 1));
                charIndex++;

                // Room symbol (3 chars) with color
                string color = GetRoomMapColor(room);
                terminal.SetColor(color);
                terminal.Write(line.Substring(charIndex, 3));
                charIndex += 3;

                // East corridor (1 char)
                terminal.SetColor("darkgray");
                terminal.Write(line.Substring(charIndex, 1));
                charIndex++;
            }
            else
            {
                // Empty space (5 chars)
                terminal.SetColor("darkgray");
                terminal.Write("     ");
                charIndex += 5;
            }
        }
        terminal.WriteLine("");
    }

    /// <summary>
    /// Get the color for a room's map symbol
    /// </summary>
    private string GetRoomMapColor(DungeonRoom room)
    {
        bool isCurrentRoom = room.Id == currentFloor?.CurrentRoomId;

        if (isCurrentRoom)
            return "bright_yellow";
        if (!room.IsExplored)
            return "darkgray";
        if (room.IsBossRoom)
            return "bright_red";
        if (room.HasStairsDown)
            return "blue";
        if (room.IsCleared)
            return "green";
        if (room.HasMonsters)
            return "red";
        return "cyan";
    }

    /// <summary>
    /// NPC encounter in dungeon
    /// </summary>
    private async Task NPCEncounter()
    {
        terminal.ClearScreen();
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.encounter_header"));
        terminal.WriteLine("");

        var player = GetCurrentPlayer();
        var npcType = dungeonRandom.Next(5);

        switch (npcType)
        {
            case 0: // Pixie encounter
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("dungeon.pixie_appears"));
                terminal.SetColor("magenta");
                terminal.WriteLine(Loc.Get("dungeon.pixie_giggles"));
                terminal.WriteLine("");

                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("C");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.pixie_catch"));
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("L");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.pixie_leave"));

                // Only C and L are advertised, so don't let a stray key silently commit
                // to "leave" (Italian players press S for "Si"). Re-prompt on anything
                // else, capped so a disconnected session that returns "" can't spin.
                string pixieChoice = "";
                for (int pixieTry = 0; pixieTry < 3; pixieTry++)
                {
                    pixieChoice = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim().ToUpper();
                    if (pixieChoice == "C" || pixieChoice == "L" || pixieChoice == "")
                        break;
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("ui.invalid_choice"));
                    await Pacing.Wait(1000);
                }
                // Exhausted tries cancel rather than letting the last bad key pick "leave".
                if (pixieChoice != "C" && pixieChoice != "L")
                    pixieChoice = "";
                if (pixieChoice == "C")
                {
                    // DEX-based catch chance: 35% base + 1% per DEX, capped at 85%
                    int catchChance = Math.Min(85, 35 + (int)player.Dexterity);
                    bool caught = dungeonRandom.Next(100) < catchChance;

                    terminal.WriteLine("");
                    if (caught)
                    {
                        terminal.SetColor("bright_magenta");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_caught"));
                        terminal.WriteLine("");
                        terminal.SetColor("magenta");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_eyes"));
                        terminal.SetColor("bright_magenta");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_kiss_quote"));
                        terminal.WriteLine("");

                        // Kiss - full HP/Mana restore
                        player.HP = player.MaxHP;
                        player.Mana = player.MaxMana;
                        terminal.SetColor("bright_green");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_restored"));

                        // Blessing - combat buff
                        if (player.WellRestedCombats <= 0)
                        {
                            player.WellRestedCombats = 5;
                            player.WellRestedBonus = 0.15f;
                            terminal.SetColor("cyan");
                            terminal.WriteLine(Loc.Get("dungeon.pixie_blessing"));
                        }
                        else
                        {
                            player.WellRestedCombats += 3;
                            terminal.SetColor("cyan");
                            terminal.WriteLine(Loc.Get("dungeon.pixie_blessing_stronger"));
                        }

                        // Gift - level-scaled gold
                        long pixieGold = currentDungeonLevel * 100 + dungeonRandom.Next(200);
                        player.Gold += pixieGold;
                        terminal.SetColor("yellow");
                        pixieGold = ShareEventRewardsWithGroup(player, pixieGold, 0, "dungeon.reward_src_pixie_gift");
                        UIHelper.WriteRow(terminal, Loc.Get("dungeon.pixie_gold", pixieGold));

                        terminal.SetColor("magenta");
                        terminal.WriteLine("");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_vanish"));
                        BroadcastDungeonEvent(lang => $"\u001b[35m  {Loc.GetIn(lang, "dungeon.bc_pixie_blessing", player.Name2)}\u001b[0m");
                    }
                    else
                    {
                        terminal.SetColor("bright_red");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_dodge"));
                        terminal.SetColor("magenta");
                        terminal.WriteLine("");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_clumsy"));
                        terminal.WriteLine("");

                        // Curse - poison + gold stolen
                        terminal.SetColor("dark_magenta");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_dust"));

                        // v0.61.1 Marsh Toad rolls to absorb the pixie's curse.
                        if (player.TryResistPoison())
                        {
                            terminal.SetColor("bright_green");
                            terminal.WriteLine(Loc.Get("dungeon.toad_resist_poison"));
                        }
                        else
                        {
                            player.Poison = Math.Max(player.Poison, 1);
                            player.PoisonTurns = Math.Max(player.PoisonTurns, 5 + currentDungeonLevel / 5);
                            terminal.SetColor("green");
                            terminal.WriteLine(Loc.Get("dungeon.pixie_poisoned"));
                        }

                        long stolenGold = Math.Min(player.Gold, currentDungeonLevel * 50 + dungeonRandom.Next(100));
                        if (stolenGold > 0)
                        {
                            player.Gold -= stolenGold;
                            terminal.SetColor("red");
                            terminal.WriteLine(Loc.Get("dungeon.pixie_steals", stolenGold));
                        }

                        terminal.SetColor("magenta");
                        terminal.WriteLine("");
                        terminal.WriteLine(Loc.Get("dungeon.pixie_cackles"));
                        BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_pixie_cursed", player.Name2)}\u001b[0m");
                    }
                }
                else
                {
                    terminal.SetColor("magenta");
                    terminal.WriteLine(Loc.Get("dungeon.pixie_watch"));
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("dungeon.pixie_alone"));
                }
                break;

            case 1: // Wounded adventurer
                terminal.WriteLine(Loc.Get("dungeon.wounded_adventurer"), "red");
                terminal.WriteLine(Loc.Get("dungeon.wounded_adventurer_map"), "yellow");
                terminal.WriteLine("");

                // Mark more rooms as explored
                foreach (var room in currentFloor.Rooms.Take(currentFloor.Rooms.Count / 2))
                {
                    room.IsExplored = true;
                    if (!room.HasMonsters)
                        room.IsCleared = true;
                }
                terminal.WriteLine(Loc.Get("dungeon.gain_knowledge"), "green");
                // Same gap as the Vision event: a half-floor reveal can push exploration
                // past 50% (or even 75%) without the player walking anywhere afterward,
                // and TryDiscoverSeal only runs from MoveToRoom. Re-attempt discovery in
                // the current room so the seal can land off the map-reveal directly.
                if (player != null)
                {
                    var mapRoom = currentFloor.GetCurrentRoom();
                    if (mapRoom != null)
                    {
                        await TryDiscoverSeal(player, mapRoom);
                    }
                }
                BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_map_revealed", player.Name2)}\u001b[0m");
                break;

            case 2: // Rival adventurer
                terminal.WriteLine(Loc.Get("dungeon.rival_blocks"), "red");
                terminal.WriteLine(Loc.Get("dungeon.rival_mine"), "yellow");
                terminal.WriteLine("");

                long bribe = currentDungeonLevel * 200L;
                var rivalChoice = await terminal.GetInput(Loc.Get("dungeon.rival_fight_prompt", bribe));
                if (rivalChoice.ToUpper() == "F")
                {
                    int rivalLevel = Math.Max(1, currentDungeonLevel);
                    var rival = Monster.CreateMonster(
                        rivalLevel, "Rival Adventurer",
                        80 + rivalLevel * 38,              // HP: comparable to real NPCs (80 + level*38)
                        10 + rivalLevel * 3,               // STR: scales with level
                        5 + rivalLevel * 2,                // DEF: real armor value
                        Loc.Get("dungeon.phrase_default_3"), false, false, Loc.Get("dungeon.gear.steel_sword"), Loc.Get("item.chain_mail"),
                        false, false,
                        5 + rivalLevel * 3,                // WeapPow
                        3 + rivalLevel * 2,                // ArmPow (left)
                        3 + rivalLevel * 2                 // ArmPow (right)
                    );
                    rival.Level = rivalLevel;

                    var combatEngine = new CombatEngine(terminal);
                    var combatResult = await combatEngine.PlayerVsMonster(player, rival, teammates);

                    // Check if player should return to temple after resurrection
                    if (combatResult.ShouldReturnToTemple)
                    {
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                        await Pacing.Wait(2000);
                        await NavigateToLocation(GameLocation.Temple);
                        return;
                    }
                }
                else if (rivalChoice.ToUpper() == "N")
                {
                    if (player.Gold >= bribe)
                    {
                        player.Gold -= bribe;
                        terminal.WriteLine(Loc.Get("dungeon.rival_bribe", bribe), "yellow");
                    }
                    else
                    {
                        terminal.WriteLine(Loc.Get("dungeon.rival_no_gold"), "red");
                    }
                }
                break;

            case 3: // Lost explorer
                terminal.WriteLine(Loc.Get("dungeon.lost_explorer"), "white");
                terminal.WriteLine(Loc.Get("dungeon.lost_explorer_thanks"), "yellow");
                terminal.WriteLine("");

                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("G");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.guide_to_safety"));
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("R");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.rob_and_leave"));
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("L");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("dungeon.leave_them"));

                var explorerChoice = await terminal.GetInput(Loc.Get("ui.choice"));
                long reward;
                if (explorerChoice.ToUpper() == "R")
                {
                    reward = currentDungeonLevel * 200;
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("dungeon.rob_explorer"), "red");
                    terminal.WriteLine(Loc.Get("dungeon.rob_explorer_cry"), "yellow");
                    player.Gold += reward;
                    AlignmentSystem.Instance.ChangeAndReport(player, 25, false, "dungeon.rob_explorer", terminal, "dark_magenta");
                    long share = ShareEventRewardsWithGroup(player, reward, 0, "dungeon.reward_src_robbed_explorer");
                    UIHelper.WriteRow(terminal, Loc.Get("dungeon.rob_explorer_gold", share), "red");
                    BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.bc_explorer_robbed", player.Name2, reward)}\u001b[0m");
                }
                else if (explorerChoice.ToUpper() != "L")
                {
                    // Default / G = guide to safety
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("dungeon.guide_explorer"), "green");
                    reward = currentDungeonLevel * 150;
                    player.Gold += reward;
                    AlignmentSystem.Instance.ChangeAndReport(player, 20, true, "dungeon.guide_explorer", terminal, "white");
                    long share = ShareEventRewardsWithGroup(player, reward, 0, "dungeon.reward_src_lost_explorer_rescue");
                    UIHelper.WriteRow(terminal, Loc.Get("dungeon.explorer_reward", share), "yellow");
                    BroadcastDungeonEvent(lang => $"\u001b[33m  {Loc.GetIn(lang, "dungeon.bc_explorer_rescued", player.Name2, reward)}\u001b[0m");
                }
                else
                {
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("dungeon.leave_explorer"), "gray");
                    terminal.WriteLine(Loc.Get("dungeon.explorer_plea"), "yellow");
                    terminal.WriteLine(Loc.Get("dungeon.explorer_fades"), "gray");
                }
                break;

            case 4: // Mysterious stranger
                terminal.WriteLine(Loc.Get("dungeon.cloaked_figure"), "magenta");
                terminal.WriteLine(Loc.Get("dungeon.cloaked_figure_fate"), "yellow");
                terminal.WriteLine("");

                if (dungeonRandom.NextDouble() < 0.5)
                {
                    terminal.WriteLine(Loc.Get("dungeon.cloaked_blessing"), "green");
                    player.HP = Math.Min(player.MaxHP, player.HP + player.MaxHP / 2);
                    terminal.WriteLine(Loc.Get("dungeon.cloaked_revitalized"));
                }
                else
                {
                    terminal.WriteLine(Loc.Get("dungeon.cloaked_beware"), "red");
                    terminal.WriteLine(Loc.Get("dungeon.cloaked_vanish"));
                }
                break;
        }

        await Pacing.Wait(2000);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Puzzle encounter
    /// </summary>
    private async Task PuzzleEncounter()
    {
        terminal.ClearScreen();
        var player = GetCurrentPlayer();

        // 50% chance for riddle, 50% for puzzle
        bool useRiddle = dungeonRandom.Next(100) < 50;

        if (useRiddle)
        {
            // Use the full RiddleDatabase
            await RiddleEncounter(player);
        }
        else
        {
            // Use the full PuzzleSystem
            await FullPuzzleEncounter(player);
        }
    }

    private async Task RiddleEncounter(Character player)
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.riddle_header"));
        terminal.WriteLine("");

        // Get a riddle appropriate for this dungeon level
        int difficulty = Math.Min(5, 1 + (currentDungeonLevel / 20));
        var riddle = RiddleDatabase.Instance.GetRandomRiddle(difficulty, currentFloor?.Theme);

        // Present the riddle using the full system. 1.3.2: a failure is charged once, there, the riddle's own
        // damage with the Settlement Prison buff applied; fleeing costs only what the riddle's flee rule says.
        var result = await RiddleDatabase.Instance.PresentRiddle(riddle, player, terminal, dmg => ApplyTrapResistBuff(player, dmg));

        if (result.Solved)
        {
            terminal.SetColor("green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.mechanism_unlocks"));

            // Rewards scale with difficulty and level
            // XP equivalent to 2-4 monster kills based on difficulty
            long goldReward = currentDungeonLevel * 50 + difficulty * currentDungeonLevel * 20;
            long expReward = (long)(Math.Pow(currentDungeonLevel, 1.5) * 15 * (1 + difficulty * 0.5));
            player.Gold += goldReward;
            player.Experience += expReward;
            goldReward = ShareEventRewardsWithGroup(player, goldReward, expReward, "dungeon.reward_src_riddle_solved");
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.puzzle_gold_xp", goldReward, expReward));

            // Chance for Ocean Philosophy fragment on high difficulty riddles
            if (difficulty >= 3 && dungeonRandom.Next(100) < 30)
            {
                terminal.WriteLine("");
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("dungeon.riddle_truth"));
                // Grant a random uncollected wave fragment
                var fragments = Enum.GetValues<WaveFragment>()
                    .Where(f => !OceanPhilosophySystem.Instance.CollectedFragments.Contains(f))
                    .ToList();
                if (fragments.Count > 0)
                {
                    var fragment = fragments[dungeonRandom.Next(fragments.Count)];
                    OceanPhilosophySystem.Instance.CollectFragment(fragment);
                    terminal.WriteLine(Loc.Get("dungeon.ocean_wisdom"), "bright_magenta");
                }
            }
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.gate_sealed"));
        }

        await terminal.PressAnyKey();
    }

    private async Task FullPuzzleEncounter(Character player)
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.puzzle_header"));
        terminal.WriteLine("");

        // Get puzzle type and difficulty based on floor level
        int difficulty = Math.Min(5, 1 + (currentDungeonLevel / 15));
        var puzzleType = PuzzleSystem.Instance.GetRandomPuzzleType(currentDungeonLevel);
        var theme = currentFloor?.Theme ?? DungeonTheme.Catacombs;

        var puzzle = PuzzleSystem.Instance.GeneratePuzzle(puzzleType, difficulty, theme);

        // Send the inscriptions once, before the leader's attempts. The answer
        // prompt and the retry loop belong to the reader at the mechanism.
        bool panels = puzzle.Type == PuzzleType.SymbolAlignment;
        if (panels)
        {
            BroadcastDungeonEvent(lang => string.Join("\n", PuzzleSystem.SymbolHintsIn(puzzle, lang)
                .Where(line => line.Length > 0).Select(line => $"\u001b[36m  {line.Trim()}\u001b[0m")));
        }

        UIHelper.WriteRow(terminal, puzzle.Description, "white");
        terminal.WriteLine("");

        // Show hints/clues if available
        if (puzzle.Hints.Count > 0)
        {
            terminal.SetColor("cyan");
            foreach (var hint in puzzle.Hints)
            {
                // Don't add bullet points - the hint formatting is already handled
                UIHelper.WriteRow(terminal, hint);
            }
            terminal.WriteLine("");
        }

        bool solved = false;
        int attempts = puzzle.AttemptsRemaining;

        while (attempts > 0 && !solved)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.attempts_remaining", attempts));
            terminal.WriteLine("");

            // Handle different puzzle types
            switch (puzzle.Type)
            {
                case PuzzleType.LeverSequence:
                    solved = await HandleLeverPuzzle(puzzle, player);
                    break;
                case PuzzleType.SymbolAlignment:
                    solved = await HandleSymbolPuzzle(puzzle, player);
                    break;
                case PuzzleType.NumberGrid:
                    solved = await HandleNumberPuzzle(puzzle, player);
                    break;
                case PuzzleType.MemoryMatch:
                    solved = await HandleMemoryPuzzle(puzzle, player);
                    break;
                case PuzzleType.PressurePlates:
                    solved = await HandlePressurePlatesPuzzle(puzzle, player);
                    break;
                default:
                    // Fallback to simple choice for other types
                    solved = await HandleSimplePuzzle(puzzle, player);
                    break;
            }

            if (!solved)
            {
                attempts--;
                if (attempts > 0)
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("dungeon.not_quite_right"));
                    terminal.WriteLine("");

                    // v1.0.2: reprint the clues on every retry. They were shown
                    // once before the loop, so after a wrong guess (or a screen
                    // clear in MUD mode) the player was being asked to reproduce
                    // a sequence whose only source had scrolled away. That is
                    // half of what "unsolvable" meant in the report.
                    if (puzzle.Hints.Count > 0)
                    {
                        terminal.SetColor("cyan");
                        foreach (var hint in puzzle.Hints)
                            UIHelper.WriteRow(terminal, hint);
                        terminal.WriteLine("");
                    }
                }
            }
        }

        if (solved)
        {
            terminal.SetColor("green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.puzzle_solved_header"));

            if (panels)
            {
                string ending = PuzzleSystem.SymbolEnding(puzzle);
                UIHelper.WriteRow(terminal, Loc.Get(ending), "bright_cyan");
                BroadcastDungeonEvent(lang => $"\u001b[36m  {Loc.GetIn(lang, ending)}\u001b[0m");
            }

            // Rewards scaled to dungeon level - roughly 2-3 monster kills worth
            long goldReward = currentDungeonLevel * 30 + difficulty * currentDungeonLevel * 15;
            long expReward = (long)(Math.Pow(currentDungeonLevel, 1.5) * 15 * (1 + difficulty * 0.3));
            player.Gold += goldReward;
            player.Experience += expReward;
            goldReward = ShareEventRewardsWithGroup(player, goldReward, expReward, "dungeon.reward_src_puzzle_solved");
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.puzzle_gain_gold_xp", goldReward, expReward));

            PuzzleSystem.Instance.MarkPuzzleSolved(currentDungeonLevel, puzzle.Title);
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.puzzle_failed"));
            if (panels)
                BroadcastDungeonEvent(lang => $"\u001b[31m  {Loc.GetIn(lang, "dungeon.puzzle_failed")}\u001b[0m");

            int damage = (int)(player.MaxHP * (puzzle.FailureDamagePercent / 100.0));
            damage = ApplyTrapResistBuff(player, damage);
            if (damage > 0)
            {
                player.HP = Math.Max(1, player.HP - damage);
                terminal.WriteLine(Loc.Get("dungeon.trap_springs", damage));
            }
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Builds the worked example shown in a sequence-puzzle prompt: "1,2,3" for
    /// three, "1,2,3,4,5" for five. v1.0.2 -- the example used to be a hardcoded
    /// three numbers for levers (and four for plates) no matter how many the
    /// puzzle actually had, while the handler rejects anything that is not
    /// exactly N entries. On a 5-lever puzzle the game demonstrated an input it
    /// would then refuse, and refused it by silently burning an attempt.
    /// </summary>
    private static string BuildSequenceExample(int count)
        => string.Join(",", Enumerable.Range(1, count));

    /// <summary>
    /// Reads a sequence of exactly <paramref name="count"/> numbers. Returns null
    /// if the player gave up (blank line). A wrong-length entry is a formatting
    /// mistake rather than a wrong guess, so it re-prompts with a specific
    /// message instead of consuming one of the puzzle's limited attempts.
    /// </summary>
    private async Task<List<string>?> ReadSequenceInput(int count, string promptKey)
    {
        while (true)
        {
            terminal.WriteLine(Loc.Get(promptKey, count, BuildSequenceExample(count)), "white");

            var input = await terminal.GetInput("> ");
            var parts = input.Split(',', ' ')
                             .Select(s => s.Trim())
                             .Where(s => !string.IsNullOrEmpty(s))
                             .ToList();

            if (parts.Count == 0) return null;          // blank line = give up, costs the attempt
            if (parts.Count == count) return parts;

            terminal.WriteLine(Loc.Get("dungeon.puzzle_wrong_count", count, parts.Count), "yellow");
        }
    }

    private async Task<bool> HandleLeverPuzzle(PuzzleInstance puzzle, Character player)
    {
        int leverCount = puzzle.Solution.Count;

        var parts = await ReadSequenceInput(leverCount, "dungeon.lever_puzzle");
        if (parts == null) return false;

        for (int i = 0; i < leverCount; i++)
        {
            if (!int.TryParse(parts[i], out int lever)) return false;
            if (lever.ToString() != puzzle.Solution[i]) return false;
        }

        return true;
    }

    // v0.61.3: dedicated handler for PressurePlates puzzles. Player report:
    // "I just pressed think carefully and deduce the answer, option 1, and it
    // autofilled itself. Was this supposed to happen? It wrote the plates so
    // i thought i needed to remember them or something?" Confirmed: the puzzle
    // generator (PuzzleSystem.GeneratePressurePuzzle) builds a real solution
    // sequence of plate numbers and wear-pattern hints that reveal it, but
    // PuzzleType.PressurePlates had no case in the dispatch switch -- it fell
    // through to HandleSimplePuzzle's [1] / [2] / [3] menu, which just rolls
    // an Intelligence check. So the player saw "study the wear patterns to
    // determine the safe path" and a list of hints, then got a generic menu
    // instead of the sequence input prompt. Solution structure is identical
    // to lever sequences (List<string> of 1-indexed numbers), so the handler
    // mirrors HandleLeverPuzzle.
    private async Task<bool> HandlePressurePlatesPuzzle(PuzzleInstance puzzle, Character player)
    {
        int plateCount = puzzle.Solution.Count;

        var parts = await ReadSequenceInput(plateCount, "dungeon.pressure_plates_prompt");
        if (parts == null) return false;

        for (int i = 0; i < plateCount; i++)
        {
            if (!int.TryParse(parts[i], out int plate)) return false;
            if (plate.ToString() != puzzle.Solution[i]) return false;
        }

        return true;
    }

    private async Task<bool> HandleSymbolPuzzle(PuzzleInstance puzzle, Character player)
    {
        UIHelper.WriteRow(terminal, Loc.Get("dungeon.symbol_puzzle", string.Join(", ", puzzle.AvailableChoices)), "white");
        UIHelper.WriteRow(terminal, Loc.Get("dungeon.symbol_enter", puzzle.Solution.Count), "white");

        var input = await terminal.GetInput("> ");
        if (terminal.Column > 0) terminal.WriteLine("");
        var parts = input.Split(',', ' ').Select(s => s.Trim().ToLower()).Where(s => !string.IsNullOrEmpty(s)).ToList();

        if (parts.Count != puzzle.Solution.Count) return false;

        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i] != puzzle.Solution[i].ToLower()) return false;
        }

        return true;
    }

    private async Task<bool> HandleNumberPuzzle(PuzzleInstance puzzle, Character player)
    {
        terminal.WriteLine(Loc.Get("dungeon.number_target", puzzle.TargetNumber), "white");
        terminal.WriteLine(Loc.Get("dungeon.number_available", string.Join(", ", puzzle.AvailableNumbers)), "white");
        terminal.WriteLine(Loc.Get("dungeon.number_enter"), "white");

        var input = await terminal.GetInput("> ");
        var parts = input.Split(',', ' ', '+').Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();

        int sum = 0;
        foreach (var part in parts)
        {
            if (int.TryParse(part, out int num))
                sum += num;
        }

        return sum == puzzle.TargetNumber;
    }

    private async Task<bool> HandleMemoryPuzzle(PuzzleInstance puzzle, Character player)
    {
        // Show the sequence briefly
        terminal.WriteLine(Loc.Get("dungeon.memorize"), "yellow");
        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine("  " + string.Join(" - ", puzzle.Solution));

        // Scale display time: 2 seconds + 0.5s per symbol (harder puzzles have more symbols)
        int displayMs = 2000 + (puzzle.Solution.Count * 500);
        await Task.Delay(displayMs);

        // Clear the sequence and ask about a random position
        terminal.ClearScreen();
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.memory_puzzle_header"));
        terminal.WriteLine("");

        // Ask 2 questions about specific positions to prevent lucky guesses
        int questionsNeeded = Math.Min(2, puzzle.Solution.Count);
        var askedPositions = new HashSet<int>();
        var random = Random.Shared;

        for (int q = 0; q < questionsNeeded; q++)
        {
            int pos;
            do { pos = random.Next(puzzle.Solution.Count); } while (askedPositions.Contains(pos));
            askedPositions.Add(pos);

            terminal.WriteLine(Loc.Get("dungeon.memory_what_symbol", pos + 1), "white");
            var input = await terminal.GetInput("> ");

            if (string.IsNullOrWhiteSpace(input) ||
                !input.Trim().Equals(puzzle.Solution[pos], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (q < questionsNeeded - 1)
                terminal.WriteLine(Loc.Get("dungeon.correct"), "bright_green");
        }

        return true;
    }

    private async Task<bool> HandleSimplePuzzle(PuzzleInstance puzzle, Character player)
    {
        // Generic handler for other puzzle types - use Intelligence check
        terminal.WriteLine(Loc.Get("dungeon.careful_thought"), "white");
        terminal.WriteLine("");
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.examine_carefully"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.try_random"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("3");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.give_up"));

        var choice = await terminal.GetInput("> ");

        if (choice == "1")
        {
            // Intelligence-based success chance
            int intBonus = (int)((player.Intelligence - 10) / 2); // Simple INT modifier
            int baseChance = 40 + intBonus;
            return dungeonRandom.Next(100) < baseChance;
        }
        else if (choice == "2")
        {
            // Low random chance
            return dungeonRandom.Next(100) < 20;
        }

        return false;
    }

    // ═══════════════════════════════════════════════════════════════
    // DUNGEON SETTLEMENTS — safe outpost hubs at theme boundaries
    // ═══════════════════════════════════════════════════════════════

    /// <summary>
    /// Settlement encounter — safe outpost with NPC, healing, trading, lore
    /// </summary>
    private async Task SettlementEncounter(DungeonRoom? room = null)
    {
        var player = GetCurrentPlayer();
        var settlement = DungeonSettlementData.GetSettlement(currentDungeonLevel);
        if (settlement == null) { await RandomDungeonEvent(room); return; }   // v1.1.14: the room, as in RunRoomEvent

        // Track first visit
        bool firstVisit = !player.VisitedSettlements.Contains(settlement.Id);
        if (firstVisit) player.VisitedSettlements.Add(settlement.Id);

        // Broadcast to group
        BroadcastDungeonEvent(lang => $"\u001b[33m  {Loc.GetIn(lang, "dungeon.bc_settlement_arrive", settlement.Name)}\u001b[0m");

        bool stayInSettlement = true;
        while (stayInSettlement)
        {
            terminal.ClearScreen();
            terminal.SetColor(settlement.ThemeColor);
            if (GameConfig.ScreenReaderMode)
            {
                terminal.WriteLine(settlement.Name);
            }
            else
            {
                int settlementWidth = TextWidth.Width(settlement.Name) + 4;
                terminal.WriteLine($"╔{new string('═', settlementWidth)}╗");
                terminal.WriteLine($"║  {settlement.Name}  ║");
                terminal.WriteLine($"╚{new string('═', settlementWidth)}╝");
            }
            terminal.WriteLine("");

            // Description
            terminal.SetColor("white");
            foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(settlement.LocDescription()))
                terminal.WriteLine(line);
            terminal.WriteLine("");

            // NPC greeting
            terminal.SetColor("bright_cyan");
            terminal.Write($"{settlement.NPCName}");
            terminal.SetColor("gray");
            terminal.WriteLine($" ({settlement.LocNPCTitle()})");
            terminal.SetColor("white");
            string greeting = firstVisit ? settlement.LocFirstGreeting() : settlement.LocReturnGreeting();
            foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(greeting))
                terminal.WriteLine(line);
            firstVisit = false; // Only show first greeting once per visit
            terminal.WriteLine("");

            // Menu
            terminal.SetColor("bright_yellow");
            if (IsScreenReader)
            {
                if (settlement.HasHealing)
                {
                    long healCost = CalculateSettlementHealCost(player, settlement);
                    WriteSRMenuOption("H", Loc.Get("dungeon.settlement_heal_option", healCost));
                }
                if (settlement.HasTrading)
                    WriteSRMenuOption("T", Loc.Get("dungeon.trade_supplies"));
                if (settlement.HasLore)
                {
                    int totalLore = settlement.LoreFragments.Length;
                    int readLore = 0;
                    foreach (var frag in settlement.LoreFragments)
                    {
                        string loreKey = $"{settlement.Id}_{System.Array.IndexOf(settlement.LoreFragments, frag)}";
                        if (player.SettlementLoreRead.Contains(loreKey)) readLore++;
                    }
                    WriteSRMenuOption("L", Loc.Get("dungeon.settlement_lore_option", readLore, totalLore));
                }
                terminal.SetColor("gray");
                WriteSRMenuOption("R", Loc.Get("dungeon.return"));
            }
            else
            {
                if (settlement.HasHealing)
                {
                    long healCost = CalculateSettlementHealCost(player, settlement);
                    terminal.WriteLine($"[H] {Loc.Get("dungeon.settlement_heal_option", healCost)}");
                }
                if (settlement.HasTrading)
                    terminal.WriteLine($"[T] {Loc.Get("dungeon.trade_supplies")}");
                if (settlement.HasLore)
                {
                    int totalLore = settlement.LoreFragments.Length;
                    int readLore = 0;
                    foreach (var frag in settlement.LoreFragments)
                    {
                        string loreKey = $"{settlement.Id}_{System.Array.IndexOf(settlement.LoreFragments, frag)}";
                        if (player.SettlementLoreRead.Contains(loreKey)) readLore++;
                    }
                    terminal.WriteLine($"[L] {Loc.Get("dungeon.settlement_lore_option", readLore, totalLore)}");
                }
                terminal.SetColor("gray");
                terminal.WriteLine($"[R] {Loc.Get("dungeon.return_to_dungeon")}");
            }
            terminal.WriteLine("");

            ShowStatusLine();

            var choice = await GetChoice();

            switch (choice.ToUpper())
            {
                case "H":
                    if (settlement.HasHealing)
                        await SettlementHeal(player, settlement);
                    break;
                case "T":
                    if (settlement.HasTrading)
                        await SettlementTrade(player, settlement);
                    break;
                case "L":
                    if (settlement.HasLore)
                        await SettlementLore(player, settlement);
                    break;
                case "R":
                case "0":
                case "Q":
                    stayInSettlement = false;
                    terminal.SetColor("gray");
                    terminal.WriteLine($"\"{(settlement.Id == "last_hearth" ? Loc.Get("dungeon.settlement_farewell_hearth") : Loc.Get("dungeon.settlement_farewell"))}\"", "cyan");
                    await Pacing.Wait(1500);
                    break;
            }
        }
    }

    private long CalculateSettlementHealCost(Character player, DungeonSettlement settlement)
    {
        // Cheaper than town healer, scaled to floor level
        long baseCost = 10 + (currentDungeonLevel * 5);
        return (long)(baseCost * settlement.HealCostMultiplier);
    }

    private async Task SettlementHeal(Character player, DungeonSettlement settlement)
    {
        long cost = CalculateSettlementHealCost(player, settlement);

        if (player.Gold < cost)
        {
            terminal.WriteLine($"\"{(settlement.Id == "rat_king_market" ? Loc.Get("dungeon.settlement_no_gold_rat") : Loc.Get("dungeon.settlement_no_gold"))}\"", "yellow");
            await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
            return;
        }

        if (player.HP >= player.MaxHP && player.Mana >= player.MaxMana)
        {
            terminal.WriteLine(Loc.Get("dungeon.settlement_no_heal_needed"), "cyan");
            await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
            return;
        }

        player.Gold -= cost;

        long hpHealed = (long)((player.MaxHP - player.HP) * settlement.HealEffectiveness);
        long manaHealed = (long)((player.MaxMana - player.Mana) * settlement.HealEffectiveness);

        player.HP = Math.Min(player.MaxHP, player.HP + hpHealed);
        player.Mana = Math.Min(player.MaxMana, player.Mana + manaHealed);

        // Cure poison at settlements
        if (player.Poison > 0)
        {
            player.Poison = 0;
            player.PoisonTurns = 0;
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("dungeon.settlement_poison_cured"));
        }

        terminal.SetColor("green");
        if (hpHealed > 0) terminal.WriteLine(Loc.Get("dungeon.settlement_hp_restored", hpHealed));
        if (manaHealed > 0) terminal.WriteLine(Loc.Get("dungeon.settlement_mana_restored", manaHealed));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("church.blood_gold_cost", cost));

        // Broadcast to group
        BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_settlement_healed", player.Name, settlement.Name)}\u001b[0m");

        await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
    }

    private async Task SettlementTrade(Character player, DungeonSettlement settlement)
    {
        bool shopping = true;
        while (shopping)
        {
            terminal.ClearScreen();
            terminal.SetColor(settlement.ThemeColor);
            terminal.WriteLine(Loc.Get("dungeon.settlement_wares", settlement.NPCName));
            if (!GameConfig.ScreenReaderMode)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(new string('─', 40));
            }
            terminal.WriteLine("");

            // Generate trade items based on floor level
            var items = GetSettlementTradeItems(settlement);
            int nameWidth = items.Count > 0 ? Math.Max(25, items.Max(it => TextWidth.Width(it.name))) : 25;   // 1.3.11 (K8): names that state their effect run longer; the prices stay in one column

            for (int i = 0; i < items.Count; i++)
            {
                terminal.SetColor("white");
                terminal.WriteLine($"  [{i + 1}] {TextWidth.PadRight(items[i].name, nameWidth)} {items[i].cost:N0}g");
            }

            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("dungeon.settlement_your_gold", player.Gold.ToString("N0")));
            terminal.SetColor("gray");
            if (IsScreenReader)
                WriteSRMenuOption("0", Loc.Get("ui.done_shopping"));
            else
                terminal.WriteLine($"[0] {Loc.Get("ui.done_shopping")}");
            terminal.WriteLine("");

            var choice = await terminal.GetInput(Loc.Get("dungeon.settlement_buy_prompt"));

            if (choice == "0" || choice.ToUpper() == "R" || choice.ToUpper() == "Q")
            {
                shopping = false;
                continue;
            }

            if (int.TryParse(choice, out int idx) && idx >= 1 && idx <= items.Count)
            {
                var item = items[idx - 1];
                string? carryFull = SettlementCarryFullLine(player, item.id);   // 1.3.10 (D3): the carry limit before the charge
                if (carryFull != null)
                {
                    terminal.WriteLine(carryFull, "yellow");
                    await terminal.PressAnyKey();
                }
                else if (player.Gold < item.cost)
                {
                    terminal.WriteLine(Loc.Get("ui.not_enough_gold"), "red");
                    await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
                }
                else
                {
                    player.Gold -= item.cost;
                    ApplySettlementPurchase(player, item.id);
                    terminal.SetColor("green");
                    terminal.WriteLine(Loc.Get("dungeon.settlement_purchased", item.name));
                    if (item.id == "antidote")
                        terminal.WriteLine(Loc.Get("healer.current_antidotes", player.Antidotes, player.MaxAntidotes));
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("church.blood_gold_cost", item.cost));
                    await terminal.PressAnyKey();   // 1.3.10 (B7): the result stays on screen until Enter
                }
            }
        }
    }

    /// <summary>1.3.10 (P12): the outpost goods priced from the town curve at the buyer's level, not from the floor.</summary>
    internal static readonly string[] SettlementTownPricedGoods = { "heal_potion", "mana_potion" };

    private List<(string id, string name, long cost)> GetSettlementTradeItems(DungeonSettlement settlement)
    {
        var items = new List<(string id, string name, long cost)>();
        long priceScale = 1 + (currentDungeonLevel / 10);
        // 1.3.10 (P12): potions cost the town price for the buyer's level times GameConfig.SettlementPotionPriceMultiplier
        int buyerLevel = Math.Max(1, currentPlayer?.Level ?? 1);

        foreach (var itemName in settlement.TradeItems)
        {
            switch (itemName)
            {
                case "Healing Potion":
                    items.Add(("heal_potion", Loc.Get("street_encounter.merchant.item.healing_potion"), GameConfig.GetSettlementHealingPotionCost(buyerLevel)));
                    break;
                case "Mana Potion":
                    items.Add(("mana_potion", Loc.Get("world_boss.mana_potion"), GameConfig.GetSettlementManaPotionCost(buyerLevel)));
                    break;
                case "Antidote":
                    items.Add(("antidote", Loc.Get("street_encounter.merchant.item.antidote"), 20 * priceScale));
                    break;
                case "Healing Herb":
                    items.Add(("healing_herb", Loc.Get("herb.healing_herb.name"), 40 * priceScale));
                    break;
                case "Starbloom Essence":
                    items.Add(("starbloom", Loc.Get("herb.starbloom_essence.name"), 80 * priceScale));
                    break;
                case "Firebloom Petal":
                    items.Add(("firebloom", Loc.Get("herb.firebloom_petal.name"), 60 * priceScale));
                    break;
                case "Torch":
                    items.Add(("torch", Loc.Get("dungeon.settlement_item_torch"), 15 * priceScale));
                    break;
                case "Lockpick":
                    items.Add(("lockpick", Loc.Get("dungeon.settlement_item_lockpick"), 50 * priceScale));
                    break;
                case "Smoke Bomb":
                    items.Add(("smoke_bomb", Loc.Get("dungeon.settlement_item_smoke_bomb"), 35 * priceScale));
                    break;
            }
        }

        return items;
    }

    /// <summary>
    /// 1.3.10 (D3): the line that refuses a carried item already at its carry limit (the Healer's and the herb pouch's
    /// lines), or null when one more fits. The trade checks it before it takes the gold; it took the gold and gave nothing.
    /// </summary>
    internal static string? SettlementCarryFullLine(Character player, string itemId) => itemId switch
    {
        "heal_potion" when player.Healing >= player.MaxPotions => Loc.Get("healer.max_potions", player.MaxPotions),
        "mana_potion" when player.ManaPotions >= player.MaxManaPotions => Loc.Get("healer.max_mana_potions"),
        "antidote" when player.Antidotes >= player.MaxAntidotes => Loc.Get("healer.max_antidotes", player.MaxAntidotes),
        "healing_herb" when player.HerbHealing >= GameConfig.HerbMaxCarry[(int)HerbType.HealingHerb] => Loc.Get("wilderness.herb_pouch_full"),
        "starbloom" when player.HerbStarbloom >= GameConfig.HerbMaxCarry[(int)HerbType.StarbloomEssence] => Loc.Get("wilderness.herb_pouch_full"),
        "firebloom" when player.HerbFirebloom >= GameConfig.HerbMaxCarry[(int)HerbType.FirebloomPetal] => Loc.Get("wilderness.herb_pouch_full"),
        _ => null,
    };

    private void ApplySettlementPurchase(Character player, string itemId)
    {
        switch (itemId)
        {
            case "heal_potion":
                player.Healing = Math.Min(player.Healing + 1, player.MaxPotions);
                break;
            case "mana_potion":
                player.ManaPotions = Math.Min(player.ManaPotions + 1, player.MaxManaPotions);
                break;
            case "antidote":
                player.Antidotes = Math.Min(player.Antidotes + 1, player.MaxAntidotes);
                break;
            case "healing_herb":
                if (player.HerbHealing < GameConfig.HerbMaxCarry[(int)HerbType.HealingHerb])
                    player.HerbHealing++;
                break;
            case "starbloom":
                if (player.HerbStarbloom < GameConfig.HerbMaxCarry[(int)HerbType.StarbloomEssence])
                    player.HerbStarbloom++;
                break;
            case "firebloom":
                if (player.HerbFirebloom < GameConfig.HerbMaxCarry[(int)HerbType.FirebloomPetal])
                    player.HerbFirebloom++;
                break;
            case "torch":
                // Torch: small temporary buff — not implemented as item, just heal 10 HP as flavor
                player.HP = Math.Min(player.MaxHP, player.HP + 10);
                break;
            case "lockpick":
                // Lockpick: +2 Dexterity through the next fight (1.2.0: a timed buff, applied in RecalculateStats)
                player.AddTimedStatBuff("settlement_lockpick", StatKind.Dexterity, 2, StatBuffEnd.Combats, 1);
                break;
            case "smoke_bomb":
                // Smoke bomb: +2 Agility through the next fight
                player.AddTimedStatBuff("settlement_smoke_bomb", StatKind.Agility, 2, StatBuffEnd.Combats, 1);
                break;
        }
    }

    private async Task SettlementLore(Character player, DungeonSettlement settlement)
    {
        // Find the next unread lore fragment
        string? unreadKey = null;
        string? unreadText = null;

        for (int i = 0; i < settlement.LoreFragments.Length; i++)
        {
            string key = $"{settlement.Id}_{i}";
            if (!player.SettlementLoreRead.Contains(key))
            {
                unreadKey = key;
                unreadText = settlement.LocLore(i);
                break;
            }
        }

        if (unreadText == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.settlement_lore_exhausted_1", settlement.NPCName), "cyan");
            terminal.WriteLine(Loc.Get("dungeon.settlement_lore_exhausted_2"), "white");
            terminal.WriteLine(Loc.Get("dungeon.settlement_lore_exhausted_3"), "white");
            await terminal.PressAnyKey();
            return;
        }

        // Mark as read
        player.SettlementLoreRead.Add(unreadKey!);

        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.settlement_npc_speaks", settlement.NPCName));
        if (!GameConfig.ScreenReaderMode)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(new string('─', 40));
        }
        terminal.WriteLine("");

        terminal.SetColor("white");
        foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(unreadText))
            terminal.WriteLine(line);

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.lore_fragment_discovered"));

        // Broadcast to group
        BroadcastDungeonEvent(lang => $"\u001b[36m  {Loc.GetIn(lang, "dungeon.bc_settlement_lore", settlement.NPCName)}\u001b[0m");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Rest spot encounter - now triggers dream sequences via AmnesiaSystem
    /// </summary>
    private async Task RestSpotEncounter()
    {
        terminal.ClearScreen();
        terminal.SetColor("green");
        terminal.WriteLine(Loc.Get("dungeon.safe_haven_header"));
        terminal.WriteLine("");

        var player = GetCurrentPlayer();

        terminal.WriteLine(Loc.Get("dungeon.sanctuary_discover"), "white");
        terminal.WriteLine(Loc.Get("dungeon.sanctuary_calm"), "gray");
        terminal.WriteLine("");

        if (!hasCampedThisFloor)
        {
            terminal.WriteLine(Loc.Get("dungeon.sanctuary_camp"), "green");

            // Sanctuary provides better recovery - 33% of max stats
            var (healAmount, manaAmount, staminaAmount) = DungeonRecovery.Rest(player, sanctuary: true);
            terminal.WriteLine(Loc.Get("dungeon.sanctuary_hp", healAmount));
            if (manaAmount > 0)
                terminal.WriteLine(Loc.Get("dungeon.sanctuary_mana", manaAmount));
            if (staminaAmount > 0)
                terminal.WriteLine(Loc.Get("dungeon.sanctuary_stamina", staminaAmount));

            // Cure poison
            if (player.Poison > 0)
            {
                player.Poison = 0;
                player.PoisonTurns = 0;
                terminal.WriteLine(Loc.Get("dungeon.sanctuary_cure_poison"), "cyan");
            }

            ApplyRestMentalRecovery(GameConfig.MentalSafeHavenGain);

            MarkRestedOnThisFloor(player);
            // v1.1.12: the sanctuary and the [R] camp share one rest per floor.
            terminal.WriteLine(Loc.Get("dungeon.rest_once_per_floor"), "gray");

            // Reduce fatigue from dungeon rest (single-player only)
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                int oldFatigue = player.Fatigue;
                player.Fatigue = Math.Max(0, player.Fatigue - GameConfig.FatigueReductionDungeonRest);
                if (oldFatigue > 0 && player.Fatigue < oldFatigue)
                    terminal.WriteLine(Loc.Get("dungeon.fatigue_reduced", oldFatigue - player.Fatigue), "bright_green");
            }

            // Share rest healing with the WHOLE party -- companions, NPC teammates, AND grouped
            // players. Bug (player report): this used to heal only grouped human followers
            // (`t.IsGroupedPlayer`), so a solo player's companions / NPC teammates never recovered
            // at a rest spot. The camp action (RestInRoom) already heals everyone; match it here.
            if (teammates != null)
            {
                List<Character> teamSnap = PresentTeammates();   // 1.3.8 H: a waiting ally does not rest with you

                bool anyTeammateHealed = false;
                foreach (var mate in teamSnap)
                {
                    if (mate == null || !mate.IsAlive) continue;

                    var (mateHeal, mateMana, mateSta) = DungeonRecovery.Rest(mate, sanctuary: true);
                    if (mate.Poison > 0) { mate.Poison = 0; mate.PoisonTurns = 0; }
                    anyTeammateHealed = true;
                    GmcpBridge.EmitVitalsToFollower(mate);   // 1.3.9: a grouped player's own client sees the rest

                    // Companions / NPC teammates have no session of their own; only grouped human
                    // players get the recovery message in their own terminal.
                    if (mate.IsGroupedPlayer)
                    {
                        var session = GroupSystem.GetSession(mate.GroupPlayerUsername ?? "");
                        string campLang = session?.Context?.Language ?? "en";
                        session?.EnqueueMessage(
                            $"\u001b[32m  ═══ {Loc.GetIn(campLang, "dungeon.camp_header")} ═══\u001b[0m\n" +
                            $"\u001b[32m  +{mateHeal} {Loc.GetIn(campLang, "dungeon.hp_label")}" +
                            (mateMana > 0 ? $"  +{mateMana} {Loc.GetIn(campLang, "dungeon.mp_label")}" : "") +
                            (mateSta > 0 ? $"  +{mateSta} {Loc.GetIn(campLang, "stats.sta")}" : "") + "\u001b[0m");
                    }
                }

                // Let the resting player know their party recovered too.
                if (anyTeammateHealed)
                    terminal.WriteLine(Loc.Get("dungeon.sanctuary_party_recovers"), "green");
            }
            BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_safe_haven_rest")}\u001b[0m");

            // Trigger dream sequences through the Amnesia System
            // Dreams reveal the player's forgotten past as a fragment of Manwe
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.sanctuary_close_eyes"));
            await Pacing.Wait(1000);

            await AmnesiaSystem.Instance.OnPlayerRest(terminal, player);

            // Survivor's Guilt NG+ perk: fallen companions appear as ghost advisors
            if (MetaProgressionSystem.Instance.HasSurvivorsGuilt)
            {
                var fallen = CompanionSystem.Instance?.GetFallenCompanions()?.ToList();
                if (fallen != null && fallen.Count > 0)
                {
                    var ghost = fallen[dungeonRandom.Next(fallen.Count)];
                    terminal.WriteLine("");
                    terminal.SetColor("dark_cyan");
                    terminal.WriteLine(Loc.Get("dungeon.ghost_companion_appears"));
                    await Pacing.Wait(1000);
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine($"  {ghost.Companion.Name}: \"{Loc.Get("dungeon.ghost_companion_fighting")}\"");
                    await Pacing.Wait(1000);

                    // Grant a small combat buff
                    var ghostBuff = dungeonRandom.Next(3);
                    if (ghostBuff == 0)
                    {
                        player.AddSlotBonus(BonusSlot.Attack, "ghost_companion", 15, 3);   // 1.3.6 G4 (the fight start clears it, as before)
                        terminal.WriteLine($"  {ghost.Companion.Name}: \"{Loc.Get("dungeon.ghost_companion_strength")}\"");
                        terminal.SetColor("green");
                        terminal.WriteLine(Loc.Get("dungeon.ghost_companion_atk_buff"));
                    }
                    else if (ghostBuff == 1)
                    {
                        player.AddSlotBonus(BonusSlot.Defense, "ghost_companion", 15, 3);   // 1.3.6 G4 (the fight start clears it, as before)
                        terminal.WriteLine($"  {ghost.Companion.Name}: \"{Loc.Get("dungeon.ghost_companion_watch_back")}\"");
                        terminal.SetColor("green");
                        terminal.WriteLine(Loc.Get("dungeon.ghost_companion_def_buff"));
                    }
                    else
                    {
                        long ghostHeal = player.MaxHP / 5;
                        player.HP = Math.Min(player.MaxHP, player.HP + ghostHeal);
                        terminal.WriteLine($"  {ghost.Companion.Name}: \"{Loc.Get("dungeon.ghost_companion_rest")}\"");
                        terminal.SetColor("green");
                        terminal.WriteLine(Loc.Get("dungeon.ghost_companion_hp_buff", ghostHeal));
                    }
                    await Pacing.Wait(1500);
                }
            }

            // Alethia's ghost appears at rest spots on floors 60-85 (near Noctura/Aurelion)
            if (currentDungeonLevel >= 60 && currentDungeonLevel <= 85 && dungeonRandom.Next(100) < 25)
            {
                terminal.WriteLine("");
                terminal.SetColor("bright_white");
                terminal.WriteLine(Loc.Get("dungeon.alethia_warmth"));
                await Pacing.Wait(1500);
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("dungeon.alethia_appears_1"));
                terminal.WriteLine(Loc.Get("dungeon.alethia_appears_2"));
                await Pacing.Wait(1500);

                var alethiaLines = new[]
                {
                    new[] {
                        $"  \"{Loc.Get("dungeon.alethia_line_1a")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_1b")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_1c")}\""
                    },
                    new[] {
                        $"  \"{Loc.Get("dungeon.alethia_line_2a")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_2b")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_2c")}\""
                    },
                    new[] {
                        $"  \"{Loc.Get("dungeon.alethia_line_3a")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_3b")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_3c")}\""
                    },
                    new[] {
                        $"  \"{Loc.Get("dungeon.alethia_line_4a")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_4b")}\"",
                        $"  \"{Loc.Get("dungeon.alethia_line_4c")}\""
                    }
                };

                var lines = alethiaLines[dungeonRandom.Next(alethiaLines.Length)];
                terminal.SetColor("bright_cyan");
                foreach (var line in lines)
                {
                    terminal.WriteLine(line);
                    await Pacing.Wait(1200);
                }

                // Grant healing and a small buff
                long alethiaHeal = player.MaxHP / 3;
                player.HP = Math.Min(player.MaxHP, player.HP + alethiaHeal);
                if (player.MaxMana > 0)
                    player.Mana = Math.Min(player.MaxMana, player.Mana + player.MaxMana / 3);

                await Pacing.Wait(1000);
                terminal.SetColor("bright_white");
                terminal.WriteLine(Loc.Get("dungeon.alethia_touch"));
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("dungeon.alethia_restore", alethiaHeal));
                await Pacing.Wait(1500);

                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("dungeon.alethia_fades"));
                await terminal.PressAnyKey();
            }

            // In single-player, dungeon rest can advance the day if it's nighttime
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && DailySystemManager.CanRestForNight(player))
            {
                terminal.WriteLine("");
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("dungeon.sanctuary_sleep_deep"));
                await Pacing.Wait(1500);
                await DailySystemManager.Instance.RestAndAdvanceToMorning(player);
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.sanctuary_new_day", DailySystemManager.Instance.CurrentDay));
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("dungeon.sanctuary_already_rested"), "gray");
            terminal.WriteLine(Loc.Get("dungeon.sanctuary_no_benefit"));
            // v1.1.12: say why: a camp or an earlier sanctuary used this floor's rest.
            terminal.WriteLine(Loc.Get("dungeon.rest_once_per_floor"), "gray");
        }

        await Pacing.Wait(1500);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Mystery event encounter
    /// </summary>
    private async Task MysteryEventEncounter()
    {
        terminal.ClearScreen();
        terminal.SetColor("magenta");
        terminal.WriteLine(Loc.Get("dungeon.mystery_header"));
        terminal.WriteLine("");

        var player = GetCurrentPlayer();
        var mysteryType = dungeonRandom.Next(5);

        switch (mysteryType)
        {
            case 0: // Vision
                terminal.WriteLine(Loc.Get("dungeon.vision_overtakes"), "cyan");
                await Pacing.Wait(1500);
                terminal.WriteLine(Loc.Get("dungeon.vision_layout"), "yellow");
                foreach (var room in currentFloor.Rooms)
                {
                    room.IsExplored = true;
                    if (!room.HasMonsters)
                        room.IsCleared = true;
                }
                terminal.WriteLine(Loc.Get("dungeon.rooms_revealed"), "green");
                // Seal discovery is gated on entering a new room via MoveToRoom, so a
                // map-reveal that pushes exploration to 100% wouldn't actually find the
                // seal until the player happened to walk somewhere afterward (Zengazu
                // floor-80 Regret-seal report -- vision fires, exploration is now 100%,
                // guaranteedDiscovery would be true in TryDiscoverSeal, but the player
                // is still standing in the same room and never moves through the trigger
                // path). Re-run discovery on the current room now that everything is lit.
                if (player != null)
                {
                    var visionRoom = currentFloor.GetCurrentRoom();
                    if (visionRoom != null)
                    {
                        await TryDiscoverSeal(player, visionRoom);
                    }
                }
                BroadcastDungeonEvent(lang => $"\u001b[36m  {Loc.GetIn(lang, "dungeon.bc_vision_floor")}\u001b[0m");
                break;

            case 1: // Time warp
                terminal.WriteLine(Loc.Get("dungeon.reality_warps"), "red");
                await Pacing.Wait(1000);
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("dungeon.feel_stronger"));
                // XP equivalent to about 1.5 monster kills
                long timeWarpXp = (long)(Math.Pow(currentDungeonLevel, 1.5) * 22);
                player.Experience += timeWarpXp;
                terminal.WriteLine(Loc.Get("dungeon.mystery_xp_plus", timeWarpXp));
                ShareEventRewardsWithGroup(player, 0, timeWarpXp, "encounter.timewarp.title");
                BroadcastDungeonEvent(lang => $"\u001b[32m  {Loc.GetIn(lang, "dungeon.bc_time_warp", player.Name2, timeWarpXp)}\u001b[0m");
                break;

            case 2: // Ghostly message
                terminal.WriteLine(Loc.Get("dungeon.ghost_appears_room"), "white");
                UIHelper.WriteRow(terminal, Loc.Get("dungeon.ghost_seek_chamber"), "yellow");
                UIHelper.WriteRow(terminal, Loc.Get("dungeon.ghost_find_seek"), "yellow");
                await Pacing.Wait(1500);
                UIHelper.WriteRow(terminal, Loc.Get("dungeon.ghost_points"), "gray");
                break;

            case 3: // Random teleport
                terminal.WriteLine(Loc.Get("dungeon.portal_opens"), "bright_magenta");
                await Pacing.Wait(1000);
                var randomRoom = currentFloor.Rooms[dungeonRandom.Next(currentFloor.Rooms.Count)];
                currentFloor.CurrentRoomId = randomRoom.Id;
                _cameFrom = null;
                RejoinWaitersIn(randomRoom.Id);   // 1.3.8 H
                randomRoom.IsExplored = true;
                // Auto-clear rooms without monsters
                if (!randomRoom.HasMonsters)
                {
                    randomRoom.IsCleared = true;
                }
                terminal.WriteLine(Loc.Get("dungeon.transported_to", randomRoom.Name), "yellow");
                break;

            case 4: // Treasure rain
                terminal.WriteLine(Loc.Get("dungeon.gold_rains"), "yellow");
                long goldRain = currentDungeonLevel * 100 + dungeonRandom.Next(500);
                player.Gold += goldRain;
                long rainShare = ShareEventRewardsWithGroup(player, goldRain, 0, "dungeon.reward_src_treasure_rain");
                UIHelper.WriteRow(terminal, Loc.Get("dungeon.gather_gold", rainShare));
                BroadcastDungeonEvent(lang => $"\u001b[33m  {Loc.GetIn(lang, "dungeon.bc_gold_rain", player.Name2, goldRain)}\u001b[0m");
                break;
        }

        await Pacing.Wait(2500);
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Random fallback dungeon event
    /// </summary>
    private async Task RandomDungeonEvent(DungeonRoom? room = null)
    {
        // Pick a random existing event
        var eventType = dungeonRandom.Next(6);
        // v1.1.14: a chest or shrine picked here is spent by the player's choice, as a chest or shrine room
        // is (HandleRoomEvent), and not before the prompt; a lost connection there leaves it for later
        if (room != null && eventType is 0 or 2)
        {
            room.EventCompleted = false;
            _roomEventAwaitingChoice = room;
        }
        switch (eventType)
        {
            case 0: await TreasureChestEncounter(); break;
            case 1: await PotionCacheEncounter(); break;
            case 2: await MysteriousShrine(); break;
            case 3: await GamblingGhostEncounter(); break;
            case 4: await BeggarEncounter(); break;
            case 5: await WoundedManEncounter(); break;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // OCEAN PHILOSOPHY ROOM ENCOUNTERS
    // These rooms reveal the Wave/Ocean truth through gameplay
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Lore Library encounter - find Wave Fragments and Ocean Philosophy
    /// </summary>
    private async Task LoreLibraryEncounter()
    {
        terminal.ClearScreen();
        terminal.SetColor("dark_cyan");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        terminal.WriteLine("              " + Loc.Get("dungeon.lore_library_header"));
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        terminal.WriteLine("");

        var player = GetCurrentPlayer();
        var ocean = OceanPhilosophySystem.Instance;

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.lore_library_1"));
        terminal.WriteLine(Loc.Get("dungeon.lore_library_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        // Determine which fragment to reveal based on awakening level
        var availableFragments = OceanPhilosophySystem.FragmentData
            .Where(f => !ocean.CollectedFragments.Contains(f.Key))
            .Where(f => f.Value.RequiredAwakening <= ocean.AwakeningLevel + 2)
            .ToList();

        if (availableFragments.Count > 0)
        {
            var fragment = availableFragments[dungeonRandom.Next(availableFragments.Count)];
            var fragmentData = fragment.Value;

            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("dungeon.lore_library_tome"));
            terminal.WriteLine("");
            await Pacing.Wait(1000);

            terminal.SetColor("yellow");
            terminal.WriteLine($"  \"{fragmentData.Title}\"");
            terminal.WriteLine("");
            terminal.SetColor("cyan");

            // Display the lore text with dramatic pacing
            var words = fragmentData.Text.Split(' ');
            string currentLine = "  ";
            foreach (var word in words)
            {
                if (currentLine.Length + word.Length > 60)
                {
                    terminal.WriteLine(currentLine);
                    currentLine = "  " + word + " ";
                }
                else
                {
                    currentLine += word + " ";
                }
            }
            if (currentLine.Trim().Length > 0)
                terminal.WriteLine(currentLine);

            terminal.WriteLine("");
            await Pacing.Wait(2000);

            // Collect the fragment
            ocean.CollectFragment(fragment.Key);

            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("dungeon.lore_library_burns"));
            terminal.WriteLine(Loc.Get("dungeon.wave_fragment_collected", fragmentData.Title));

            // Grant awakening progress
            if (fragmentData.RequiredAwakening >= 5)
            {
                terminal.WriteLine("");
                terminal.SetColor("magenta");
                terminal.WriteLine(Loc.Get("dungeon.lore_library_stirs"));
            }
        }
        else
        {
            // All fragments collected - give ambient wisdom instead
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.lore_library_nothing"));
            terminal.WriteLine(Loc.Get("dungeon.lore_library_known"));

            if (ocean.AwakeningLevel >= 5)
            {
                terminal.WriteLine("");
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("dungeon.lore_library_always_did"));
            }
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Memory Fragment encounter - trigger Amnesia System memory recovery
    /// </summary>
    private async Task MemoryFragmentEncounter()
    {
        terminal.ClearScreen();
        terminal.SetColor("magenta");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        terminal.WriteLine("              " + Loc.Get("dungeon.memory_chamber_header"));
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        terminal.WriteLine("");

        var player = GetCurrentPlayer();
        var amnesia = AmnesiaSystem.Instance;

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.memory_mirrors_1"));
        terminal.WriteLine(Loc.Get("dungeon.memory_mirrors_2"));
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        // Check for floor-based memory triggers (only if player is valid)
        if (player != null)
        {
            if (currentDungeonLevel >= 10 && currentDungeonLevel < 25)
            {
                amnesia.CheckMemoryTrigger(TriggerType.DungeonFloor10, player);
            }
            else if (currentDungeonLevel >= 25 && currentDungeonLevel < 50)
            {
                amnesia.CheckMemoryTrigger(TriggerType.DungeonFloor25, player);
            }
            else if (currentDungeonLevel >= 50 && currentDungeonLevel < 75)
            {
                amnesia.CheckMemoryTrigger(TriggerType.DungeonFloor50, player);
            }
            else if (currentDungeonLevel >= 75)
            {
                amnesia.CheckMemoryTrigger(TriggerType.DungeonFloor75, player);
            }
        }

        // Display a recovered memory if available
        var newMemory = AmnesiaSystem.MemoryData
            .Where(m => amnesia.RecoveredMemories.Contains(m.Key))
            .OrderByDescending(m => m.Value.RequiredLevel)
            .FirstOrDefault();

        if (newMemory.Value != null)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("dungeon.memory_surfaces", newMemory.Value.Title));
            terminal.WriteLine("");

            terminal.SetColor("magenta");
            foreach (var line in newMemory.Value.Lines)
            {
                terminal.WriteLine($"  {line}");
                await Pacing.Wait(1200);
            }

            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.memory_fades"));
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.memory_fragments"));
            terminal.WriteLine(Loc.Get("dungeon.memory_not_yet"));
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Riddle Gate encounter - use RiddleDatabase for puzzle challenge
    /// </summary>
    private async Task RiddleGateEncounter()
    {
        terminal.ClearScreen();
        terminal.SetColor("yellow");
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        terminal.WriteLine("              " + Loc.Get("dungeon.riddle_gate_header"));
        if (!GameConfig.ScreenReaderMode)
            terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
        terminal.WriteLine("");

        var player = GetCurrentPlayer();
        var ocean = OceanPhilosophySystem.Instance;

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.stone_door"));
        terminal.WriteLine(Loc.Get("dungeon.stone_face"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("dungeon.stone_riddle"));
        terminal.WriteLine("");
        await Pacing.Wait(500);

        // Get appropriate riddle based on level
        int difficulty = Math.Min(5, currentDungeonLevel / 20 + 1);

        // Use Ocean Philosophy riddle at high awakening levels
        Riddle riddle;
        if (ocean.AwakeningLevel >= 4 && dungeonRandom.Next(100) < 40)
        {
            riddle = RiddleDatabase.Instance.GetOceanPhilosophyRiddle();
        }
        else
        {
            riddle = RiddleDatabase.Instance.GetRandomRiddle(difficulty);
        }

        // Present the riddle
        var result = await RiddleDatabase.Instance.PresentRiddle(riddle, player, terminal);

        terminal.ClearScreen();
        if (result.Solved)
        {
            terminal.SetColor("green");
            if (!GameConfig.ScreenReaderMode)
                terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
            terminal.WriteLine("              " + Loc.Get("dungeon.riddle_solved_header"));
            if (!GameConfig.ScreenReaderMode)
                terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.stone_correct"));
            terminal.WriteLine(Loc.Get("dungeon.stone_open"));
            terminal.WriteLine("");

            // Reward based on riddle difficulty
            // XP equivalent to 2-4 monster kills based on difficulty
            long xpReward = (long)(Math.Pow(currentDungeonLevel, 1.5) * 15 * (1 + riddle.Difficulty * 0.5));
            player.Experience += xpReward;
            terminal.WriteLine(Loc.Get("dungeon.riddle_xp", xpReward), "cyan");
            ShareEventRewardsWithGroup(player, 0, xpReward, "dungeon.reward_src_riddle_gate_solved");

            // Ocean philosophy riddles grant awakening insight
            if (riddle.IsOceanPhilosophy)
            {
                ocean.GainInsight("riddle:" + riddle.Id); // v1.1.12
                terminal.WriteLine(Loc.Get("dungeon.riddle_deeper"), "magenta");
            }
        }
        else
        {
            terminal.SetColor("red");
            if (!GameConfig.ScreenReaderMode)
                terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
            terminal.WriteLine("              " + Loc.Get("dungeon.riddle_failed_header"));
            if (!GameConfig.ScreenReaderMode)
                terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.riddle_foolish_mortal"));
            terminal.WriteLine("");

            // Trigger combat with a guardian
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("dungeon.gate_guardian"));
            await Pacing.Wait(1500);

            // Create a riddle guardian monster and fight
            var guardian = CreateRiddleGuardian();
            var combatEngine = new CombatEngine(terminal);
            var combatResult = await combatEngine.PlayerVsMonster(player, guardian, teammates);

            // Check if player should return to temple after resurrection
            if (combatResult.ShouldReturnToTemple)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Create a riddle guardian monster
    /// </summary>
    private Monster CreateRiddleGuardian()
    {
        int level = currentDungeonLevel + 5;
        return Monster.CreateMonster(
            level,
            "Riddle Guardian",
            level * 50,
            level * 8,
            level * 4,
            Loc.Get("dungeon.cry.ignorance_doom"),
            false,
            true, // Can cast spells
            Loc.Get("dungeon.gear.stone_fist"),
            "Ancient Stone", // English on purpose: GrabArm is set, so it can become a saved Item.Name (CombatEngine armor pickup)
            false, // canHurt
            false, // isUndead
            level * 30,  // armpow
            level * 20,  // weappow
            level * 5    // gold
        );
    }

    /// <summary>
    /// Secret Boss encounter - epic hidden bosses with deep lore.
    /// v1.1.15: only a win spends the room (FinishSecretBoss); a flee, a loss, a death or a fight not
    /// entered at Mental 0 leaves the boss to try again, and nothing is granted at the fight start.
    /// </summary>
    private async Task SecretBossEncounter(DungeonRoom room)
    {
        var player = GetCurrentPlayer();
        var bossMgr = SecretBossManager.Instance;

        // v1.1.15: a boss already beaten here is not fought (or paid) again
        if (room.SecretBossDefeated)
        {
            room.EventCompleted = true;
            return;
        }

        // Check if there's a secret boss for this floor
        var bossType = bossMgr.GetBossForFloor(currentDungeonLevel);

        if (bossType == null)
        {
            room.EventCompleted = true;   // nothing to fight: the chamber is spent by the visit

            // No boss for this floor - give atmospheric message instead
            terminal.ClearScreen();
            terminal.SetColor("dark_magenta");
            if (!GameConfig.ScreenReaderMode)
                terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
            terminal.WriteLine("              " + Loc.Get("dungeon.hidden_chamber_header"));
            if (!GameConfig.ScreenReaderMode)
                terminal.WriteLine("━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━");
            terminal.WriteLine("");

            // Track secret found for achievements (finding a hidden chamber counts as a secret)
            player.Statistics.RecordSecretFound();

            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("dungeon.sense_power"));
            terminal.WriteLine(Loc.Get("dungeon.moved_on"));
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.perhaps_deeper"));
            await terminal.PressAnyKey();
            return;
        }

        // Encounter the secret boss (displays intro and dialogue)
        var encounterResult = await bossMgr.EncounterBoss(bossType.Value, player, terminal);

        if (!encounterResult.Encountered)
            return;

        // Create the boss monster for actual combat (a wrong pre-fight choice hits harder this fight)
        var bossMonster = bossMgr.CreateBossMonster(bossType.Value, player.Level, encounterResult.WrongChoice ? 1.5 : 1.0);

        // v1.1.15: the grouped players in the party when the fight starts (a follower who dies or
        // leaves is removed from teammates during the fight)
        List<Character> groupedAtStart;
        lock (teammates)
            groupedAtStart = teammates.Where(t => t != null && t.IsGroupedPlayer).ToList();

        // Engage in combat with the secret boss
        var combatEngine = new CombatEngine(terminal);
        var combatResult = await combatEngine.PlayerVsMonster(player, bossMonster, teammates);

        await FinishSecretBoss(room, bossType.Value, player, bossMonster, combatResult, groupedAtStart);
    }

    /// <summary>
    /// v1.1.15: the end of a secret boss fight. A win marks the room spent and the boss defeated before
    /// the rewards, so a dropped connection during the victory text cannot pay the win twice; any other
    /// end leaves the room as it was.
    /// </summary>
    private async Task FinishSecretBoss(DungeonRoom room, SecretBossType bossType, Character player, Monster bossMonster, CombatResult combatResult, List<Character> groupedAtStart)
    {
        var bossMgr = SecretBossManager.Instance;

        if (combatResult.MentalCollapseNotFought)
        {
            terminal.WriteLine(Loc.Get("mental.collapse_before_fight"), "gray");
            terminal.WriteLine(Loc.Get("dungeon.secret_boss_remains"), "gray");
            await terminal.PressAnyKey();
            return;
        }

        // Check if player should return to temple after resurrection
        if (combatResult.ShouldReturnToTemple)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("dungeon.awaken_temple"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Temple);
            return;
        }

        // Check if player won (player is still alive and boss is dead)
        if (player.HP > 0 && bossMonster.HP <= 0)
        {
            room.EventCompleted = true;
            room.SecretBossDefeated = true;

            // Finding and beating a secret boss chamber counts as discovering a secret
            player.Statistics.RecordSecretFound();

            // v1.1.15: every grouped player who fought and is standing at the end gets the chamber
            // spent in their own floor state and the separate victory reward once.
            // A follower can already be alive again in town when the others win.
            // Combat removes a fallen or retreating fighter from its own roster.
            foreach (var mate in groupedAtStart.Intersect(combatResult.Teammates))
                if (mate != null && mate.IsGroupedPlayer && mate.IsAlive && !ReferenceEquals(mate, player))
                    RewardSecretBossParticipant(mate, bossType, room.Id);

            // Player won - handle victory through the SecretBossManager
            await bossMgr.HandleVictory(bossType, player, terminal);

            // Additional memory trigger for secret boss defeat
            var bossData = bossMgr.GetBoss(bossType);
            if (bossData?.TriggersMemoryFlash == true)
            {
                await Pacing.Wait(1000);
                terminal.ClearScreen();
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("dungeon.battle_breaks_open"));
                await Pacing.Wait(1500);
                AmnesiaSystem.Instance.CheckMemoryTrigger(TriggerType.SecretBossDefeated, player);
            }
            return;
        }

        terminal.WriteLine(Loc.Get("dungeon.secret_boss_remains"), "gray");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// v1.1.15: a grouped player's part of a secret boss win: the chamber marked in their own floor
    /// state (and in their own cached floor, so a later save of that floor does not undo it), the
    /// secret counted, and RewardXP and RewardGold paid once, as the leader's victory screen pays them.
    /// </summary>
    private void RewardSecretBossParticipant(Character mate, SecretBossType bossType, string roomId)
    {
        var session = GroupSystem.GetSession(mate.GroupPlayerUsername ?? "");
        var theirDungeon = session?.Context?.LocationManager?.GetLocation(GameLocation.Dungeons) as DungeonLocation;
        MarkSecretBossWon(mate, theirDungeon, currentDungeonLevel, roomId);
        mate.Statistics.RecordSecretFound();

        var boss = SecretBossManager.Instance.GetBoss(bossType);
        if (boss == null) return;
        long xp = TeamHQBonus.ApplyXP(mate, boss.RewardXP);
        mate.Experience += xp;
        mate.Gold += boss.RewardGold;
        int levels = mate.AutoLevelUp ? LevelMasterLocation.CheckAutoLevelUp(mate) : 0;

        if (session == null) return;
        using var language = Loc.RenderLanguage(session.Context?.Language);
        var notice = new List<string>();
        foreach (string line in boss.WitnessFarewell())
            notice.Add(UIHelper.AnsiRows("\u001b[36m", $"  {line}"));
        notice.Add(UIHelper.AnsiRows("\u001b[1;33m", $"  {Loc.Get("secretboss.group_share", MonsterNames.Display(boss.Name), xp, boss.RewardGold)}"));
        if (levels > 0)
        {
            notice.Add(UIHelper.AnsiRows("\u001b[1;35m", $"  {Loc.Get("combat.group_level_up", mate.Level)}"));
            notice.Add(UIHelper.AnsiRows("\u001b[35m", $"  {Loc.Get("combat.group_levelup_restored")}"));
        }
        session.EnqueueMessage(string.Join("\n", notice));
    }

    /// <summary>
    /// v1.1.15: mark a won secret boss chamber in one player's saved floor state, and in that player's
    /// own cached floor when it is the same floor.
    /// </summary>
    private static void MarkSecretBossWon(Character who, DungeonLocation? theirDungeon, int floorLevel, string roomId)
    {
        if (!who.DungeonFloorStates.TryGetValue(floorLevel, out var floorState))
        {
            floorState = new DungeonFloorState
            {
                FloorLevel = floorLevel,
                LastVisitedAt = DateTime.Now,
                RoomStates = new Dictionary<string, DungeonRoomState>()
            };
            who.DungeonFloorStates[floorLevel] = floorState;
        }
        if (!floorState.RoomStates.TryGetValue(roomId, out var roomState))
        {
            roomState = new DungeonRoomState { RoomId = roomId };
            floorState.RoomStates[roomId] = roomState;
        }
        roomState.EventCompleted = true;
        roomState.SecretBossDefeated = true;

        var cached = theirDungeon?.currentFloor;
        if (cached != null && cached.Level == floorLevel)
        {
            var cachedRoom = cached.Rooms.FirstOrDefault(r => r.Id == roomId);
            if (cachedRoom != null)
            {
                cachedRoom.EventCompleted = true;
                cachedRoom.SecretBossDefeated = true;
            }
        }
    }

    private async Task QuitToDungeon()
    {
        await NavigateToLocation(GameLocation.MainStreet);
    }
    
    private async Task ShowDungeonHelp()
    {
        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("dungeon.help_title"));
        terminal.WriteLine("============");
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.help_explore"));
        terminal.WriteLine(Loc.Get("dungeon.help_descend"));
        terminal.WriteLine(Loc.Get("dungeon.help_ascend"));
        terminal.WriteLine(Loc.Get("dungeon.help_team"));
        terminal.WriteLine(Loc.Get("dungeon.help_status"));
        terminal.WriteLine(Loc.Get("dungeon.help_potions"));
        terminal.WriteLine(Loc.Get("dungeon.help_map"));
        terminal.WriteLine(Loc.Get("dungeon.help_guide"));
        terminal.WriteLine(Loc.Get("dungeon.help_quit"));
        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }
    
    /// <summary>
    /// Increase dungeon level directly (limited to player level +10).
    /// </summary>
    private async Task IncreaseDifficulty()
    {
        var playerLevel = GetCurrentPlayer()?.Level ?? 1;
        int maxAccessible = Math.Min(maxDungeonLevel, playerLevel + GetFloorReachAllowance(playerLevel));

        // Jump 10 floors deeper, but capped at player level + 10
        int targetLevel = Math.Max(currentDungeonLevel, GetMaxAccessibleFloor(GetCurrentPlayer(), Math.Min(currentDungeonLevel + 10, maxAccessible)));

        if (targetLevel == currentDungeonLevel)
        {
            if (currentDungeonLevel >= maxAccessible)
            {
                terminal.WriteLine(Loc.Get("dungeon.cant_venture_deeper", maxAccessible), "yellow");
                terminal.WriteLine(Loc.Get("dungeon.level_up_access"), "gray");
            }
            else
            {
                terminal.WriteLine(Loc.Get("dungeon.deepest_level"), "yellow");
            }
        }
        else
        {
            // v1.1.15: Mental before the jump deeper
            if (!await ConfirmMentalDescent(GetCurrentPlayer()))
                return;
            lock (teammates)
            {
                currentDungeonLevel = targetLevel;
                RecordPartyArrival(currentPlayer);
            }
            if (currentPlayer != null) { currentPlayer.CurrentLocation = $"Dungeon Floor {currentDungeonLevel}"; currentPlayer.LastDungeonFloor = currentDungeonLevel; }
            terminal.WriteLine(Loc.Get("dungeon.steel_nerves", currentDungeonLevel), "magenta");
            EndAllWaits();   // 1.3.8 H
        }

        await Pacing.Wait(1500);
    }
    
    // Additional encounter methods
    private async Task BeggarEncounter()
    {
        var currentPlayer = GetCurrentPlayer();

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("dungeon.beggar_header"));
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.beggar_appears"));
        terminal.WriteLine(Loc.Get("dungeon.beggar_plea"));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.beggar_give_label"));
        terminal.WriteLine(Loc.Get("dungeon.beggar_rob_label"));
        terminal.WriteLine(Loc.Get("dungeon.beggar_ignore_label"));
        terminal.WriteLine("");

        var choice = (await GetChoice()).ToUpper().Trim();

        if (choice == "G")
        {
            int giveAmount = Math.Max(10, currentPlayer.Level * 2);
            if (currentPlayer.Gold >= giveAmount)
            {
                currentPlayer.Gold -= giveAmount;
                AlignmentSystem.Instance.ChangeAndReport(currentPlayer, 5, true, "dungeon.beggar_give", terminal, "bright_green");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.beggar_give", giveAmount), "green");
                terminal.WriteLine(Loc.Get("dungeon.beggar_bless"), "green");

                // Small chance the beggar rewards your kindness
                if (dungeonRandom.Next(100) < 15)
                {
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("dungeon.beggar_bonus"), "yellow");
                    int bonusGold = giveAmount * 3 + dungeonRandom.Next(50, 150);
                    currentPlayer.Gold += bonusGold;
                    terminal.WriteLine(Loc.Get("dungeon.beggar_bonus_gold", bonusGold), "bright_yellow");
                    terminal.WriteLine(Loc.Get("dungeon.beggar_test"), "cyan");
                }
            }
            else
            {
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("ui.not_enough_gold_spare"), "red");
            }
        }
        else if (choice == "R")
        {
            int stolenGold = 5 + dungeonRandom.Next(currentPlayer.Level, currentPlayer.Level * 3);
            currentPlayer.Gold += stolenGold;
            AlignmentSystem.Instance.ChangeAndReport(currentPlayer, 10, false, "dungeon.beggar_rob", terminal, "bright_red");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.beggar_rob"), "red");
            terminal.WriteLine(Loc.Get("dungeon.beggar_rob_gold", stolenGold), "yellow");
            currentPlayer.Statistics?.RecordGoldChange(currentPlayer.Gold);

            // Chance the beggar fights back
            if (dungeonRandom.Next(100) < 20)
            {
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("dungeon.beggar_fights_back"), "bright_red");
                int damage = Math.Max(5, currentPlayer.Level + dungeonRandom.Next(5, 15));
                currentPlayer.HP -= damage;
                terminal.WriteLine(Loc.Get("dungeon.beggar_damage", damage), "red");
                if (currentPlayer.HP <= 0) currentPlayer.HP = 1; // Don't kill from this
            }
        }
        else
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("dungeon.beggar_ignore"), "gray");
            terminal.WriteLine(Loc.Get("dungeon.beggar_eyes"), "gray");
        }

        await terminal.PressAnyKey();
    }
    
    private Monster CreateMerchantMonster()
    {
        int level = Math.Max(1, currentDungeonLevel);
        long hp = 40 + level * 15;
        long str = 8 + level * 2;
        long def = 5 + level;
        long punch = 3 + level;
        long armPow = 1 + level / 2;
        long weapPow = 2 + level;
        return Monster.CreateMonster(level, "Traveling Merchant", hp, str, def,
            Loc.Get("dungeon.cry.regret_this"), false, false, Loc.Get("dungeon.gear.merchant_blade"), Loc.Get("item.leather_armor"),
            false, false, punch, armPow, weapPow);
    }
    
    private Monster CreateUndeadMonster()
    {
        var names = new[] { "Undead", "Zombie", "Skeleton Warrior" };
        var name = names[dungeonRandom.Next(names.Length)];

        var undead = Monster.CreateMonster(currentDungeonLevel, name,
            currentDungeonLevel * 5, currentDungeonLevel * 2, 0,
            "...", false, false, Loc.Get("dungeon.gear.rusty_sword"), Loc.Get("dungeon.gear.tattered_armor"),
            false, false, currentDungeonLevel * 70, 0, currentDungeonLevel * 2);
        // 1.3.5: CreateMonster leaves the class Normal, so every undead check in combat (holy enchant,
        // Turn Undead, Sunforged, Divine Resolve) missed the summoned dead. Mark them undead.
        undead.MonsterClass = MonsterClass.Undead;
        undead.Undead = 1;
        return undead;
    }

    /// <summary>1.3.17: whether entering an already explored room should try the floor's seal again.</summary>
    internal static bool SealRetryOnExploredRoom(DungeonFloor? floor) =>
        floor != null && floor.HasUncollectedSeal && !floor.SealCollected && floor.SealType.HasValue;

    /// <summary>
    /// Try to discover a Seal when exploring a room on a floor that has one
    /// Seals are found in special rooms (shrines, libraries, secret vaults) or boss rooms
    /// Guaranteed discovery after exploring 75%+ of the floor to prevent frustration
    /// </summary>
    private async Task<bool> TryDiscoverSeal(Character player, DungeonRoom room)
    {
        // Check if this floor has an uncollected seal
        if (!currentFloor.HasUncollectedSeal || currentFloor.SealCollected || !currentFloor.SealType.HasValue)
            return false;

        // Calculate exploration progress
        float explorationProgress = (float)currentFloor.Rooms.Count(r => r.IsExplored) / currentFloor.Rooms.Count;

        // GUARANTEED discovery after 75% exploration - player has earned it
        bool guaranteedDiscovery = explorationProgress >= 0.75;

        // Seals are found in thematically appropriate rooms
        bool isSealRoom = room.Type == RoomType.Shrine ||
                          room.Type == RoomType.LoreLibrary ||
                          room.Type == RoomType.SecretVault ||
                          room.Type == RoomType.MeditationChamber ||
                          room.IsBossRoom ||
                          (room.Type == RoomType.Chamber && dungeonRandom.NextDouble() < 0.20) ||
                          (room.HasEvent && room.EventType == DungeonEventType.Shrine);

        // Higher chance in cleared rooms and special rooms
        if (!isSealRoom && !guaranteedDiscovery)
        {
            // Scaling chance based on exploration: 15% at 50%, 25% at 60%, etc.
            if (explorationProgress < 0.5)
                return false;
            double scaledChance = 0.15 + (explorationProgress - 0.5) * 0.4; // 15% to 35% based on exploration
            if (dungeonRandom.NextDouble() > scaledChance)
                return false;
        }

        // Found the seal!
        currentFloor.SealCollected = true;
        currentFloor.SealRoomId = room.Id;

        // Dramatic discovery sequence
        terminal.ClearScreen();
        terminal.SetColor("bright_yellow");
        terminal.WriteLine("");
        WriteThickDivider(62);
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.seal_ancient_power"));
        terminal.WriteLine("");
        WriteThickDivider(62);
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("dungeon.seal_stone_tablet"));
        terminal.WriteLine(Loc.Get("dungeon.seal_divine_energy"));
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.seal_seven_seals"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("gray");
        await terminal.PressAnyKey(Loc.Get("dungeon.seal_press_enter"));

        // Collect the seal using the SevenSealsSystem
        var sealSystem = SevenSealsSystem.Instance;
        await sealSystem.CollectSeal(player, currentFloor.SealType.Value, terminal);

        // Online news: seal discovered
        if (UsurperRemake.Systems.OnlineStateManager.IsActive)
        {
            var sealFinderName = player.Name2 ?? player.Name1;
            var sealCount = StoryProgressionSystem.Instance.CollectedSeals.Count;
            _ = UsurperRemake.Systems.OnlineStateManager.Instance!.AddNews(
                Loc.Get("dungeon.news_seal_found", sealFinderName, sealCount), "quest");
        }

        // Mark this seal floor as cleared so player can progress to deeper floors
        // This is required because IsFloorCleared() and GetMaxAccessibleFloor() check ClearedSpecialFloors
        player.ClearedSpecialFloors.Add(currentDungeonLevel);

        // Also mark the floor as cleared in the persistence system
        if (player.DungeonFloorStates.TryGetValue(currentDungeonLevel, out var floorState))
        {
            floorState.EverCleared = true;
            floorState.IsPermanentlyClear = true;
            floorState.LastClearedAt = DateTime.Now;
        }

        return true;
    }

    /// <summary>
    /// Check if boss defeat drops an artifact based on floor level
    /// NOTE: This is a legacy function. All artifacts now drop from Old God encounters
    /// which are handled by OldGodBossSystem.HandleBossDefeated() using the boss's
    /// ArtifactDropped property from OldGodsData.cs. Old God floors (25, 40, 55, 70, 85, 95, 100)
    /// return early from TryOldGodBossEncounter, so this function only runs for non-Old-God bosses.
    /// </summary>
    private async Task CheckArtifactDrop(Character player, int floorLevel)
    {
        // All artifacts drop from Old Gods and are handled by OldGodBossSystem
        // Old God floors: 25=Maelketh, 40=Veloura, 55=Thorgrim, 70=Noctura, 85=Aurelion, 95=Terravok, 100=Manwe
        // Non-Old-God secret boss floors (50, 75, 99) don't have unique artifacts
        var artifactFloors = new Dictionary<int, UsurperRemake.Systems.ArtifactType>();

        if (!artifactFloors.TryGetValue(floorLevel, out var artifactType))
            return;

        // Check if already collected
        if (UsurperRemake.Systems.ArtifactSystem.Instance.HasArtifact(artifactType))
            return;

        // Collect the artifact!
        terminal.WriteLine("");
        terminal.SetColor("bright_magenta");
        WriteThickDivider(62);
        terminal.WriteLine(Loc.Get("dungeon.artifact_header"));
        WriteThickDivider(62);
        terminal.WriteLine("");

        await UsurperRemake.Systems.ArtifactSystem.Instance.CollectArtifact(player, artifactType, terminal);

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    #region Companion Quest Chain Beats (v0.65.4 "The Long Road")

    // At most one chain beat per companion per dungeon visit -- a floor-70 catch-up player gets one
    // beat per delve (reads as pacing) instead of Beat 1 and Beat 2 two rooms apart. Transient.
    private readonly HashSet<UsurperRemake.Systems.CompanionId> chainBeatsFiredThisVisit = new();

    /// <summary>
    /// Chain beat definition: line counts drive the loc-keyed scene renderer (cbeat.{comp}{beat}.*),
    /// HasFight inserts a real CombatEngine fight after the intro (fled/died = beat defers to a
    /// later roll), ChoiceLoyalty is the per-choice loyalty delta.
    /// </summary>
    private readonly struct ChainBeatDef
    {
        public int IntroLines { get; init; }
        public bool HasFight { get; init; }
        public int PostLines { get; init; }
        public int[] ChoiceLoyalty { get; init; }
    }

    private static readonly Dictionary<(UsurperRemake.Systems.CompanionId id, int beat), ChainBeatDef> ChainBeats = new()
    {
        [(UsurperRemake.Systems.CompanionId.Aldric, 1)] = new ChainBeatDef { IntroLines = 4, HasFight = true, PostLines = 6, ChoiceLoyalty = new[] { 10, 6, 2 } },
        [(UsurperRemake.Systems.CompanionId.Aldric, 2)] = new ChainBeatDef { IntroLines = 5, HasFight = false, PostLines = 6, ChoiceLoyalty = new[] { 12, 8, 4 } },
        [(UsurperRemake.Systems.CompanionId.Vex, 1)] = new ChainBeatDef { IntroLines = 5, HasFight = false, PostLines = 6, ChoiceLoyalty = new[] { 10, 6, 4 } },
        [(UsurperRemake.Systems.CompanionId.Vex, 2)] = new ChainBeatDef { IntroLines = 4, HasFight = true, PostLines = 6, ChoiceLoyalty = new[] { 12, 5, 10 } },
        [(UsurperRemake.Systems.CompanionId.Lyris, 1)] = new ChainBeatDef { IntroLines = 4, HasFight = true, PostLines = 6, ChoiceLoyalty = new[] { 8, 8, 3 } },
        [(UsurperRemake.Systems.CompanionId.Lyris, 2)] = new ChainBeatDef { IntroLines = 5, HasFight = false, PostLines = 6, ChoiceLoyalty = new[] { 12, 8, 4 } },
        [(UsurperRemake.Systems.CompanionId.Mira, 1)] = new ChainBeatDef { IntroLines = 5, HasFight = false, PostLines = 6, ChoiceLoyalty = new[] { 10, 7, 8 } },
        [(UsurperRemake.Systems.CompanionId.Mira, 2)] = new ChainBeatDef { IntroLines = 4, HasFight = true, PostLines = 6, ChoiceLoyalty = new[] { 12, 6, 9 } },
        [(UsurperRemake.Systems.CompanionId.Melodia, 1)] = new ChainBeatDef { IntroLines = 5, HasFight = false, PostLines = 6, ChoiceLoyalty = new[] { 10, 8, 6 } },
        [(UsurperRemake.Systems.CompanionId.Melodia, 2)] = new ChainBeatDef { IntroLines = 4, HasFight = true, PostLines = 6, ChoiceLoyalty = new[] { 12, 9, 8 } },
    };

    // An active companion may have stayed behind to make room for a player.
    // Check both the story roster and the living party in this room.
    private List<Companion> RoomCompanions()
    {
        var party = PresentTeammates();
        var system = CompanionSystem.Instance;
        return system.GetActiveCompanions()
            .Where(c => c.IsRecruited && !system.IsDeparted(c.Id) &&
                party.Any(t => t.IsCompanion && t.CompanionId == c.Id && t.IsAlive))
            .ToList();
    }

    internal CompanionId? IdleSpeaker(Random random)
    {
        if (random.Next(100) >= 15) return null;
        var speakers = RoomCompanions();
        return speakers.Count == 0 ? null : speakers[random.Next(speakers.Count)].Id;
    }

    /// <summary>
    /// v0.65.4: fire the next chain beat for an eligible active companion. Beats are the earlier
    /// story episodes that lead into each companion's (untouched) final personal quest -- the fix for
    /// "companions have nothing to say for 40+ floors after recruitment." Gating: previous beat done,
    /// floor >= the beat's band start (no upper bound, so beats can't be missed by out-leveling),
    /// final quest not yet completed (setup scenes after the payoff would read as bugs), not an Old
    /// God floor, 12% per-room roll, one beat per companion per dungeon visit.
    /// Returns true when a beat scene played (caller skips the final-quest check for this room).
    /// </summary>
    private async Task<bool> CheckCompanionChainBeats(Character player, Random chance)
    {
        if (UsurperRemake.Systems.ProgressionRoadmap.OldGodFloors.Contains(currentDungeonLevel))
            return false;

        foreach (var companion in RoomCompanions())
        {
            if (companion.PersonalQuestCompleted) continue;      // deliberate cutoff after the final
            if (companion.PersonalQuestBeat >= 2) continue;
            if (chainBeatsFiredThisVisit.Contains(companion.Id)) continue;

            int nextBeat = companion.PersonalQuestBeat + 1;
            int minFloor = UsurperRemake.Systems.CompanionSystem.GetChainBeatMinFloor(companion.Id, nextBeat);
            if (minFloor <= 0 || currentDungeonLevel < minFloor) continue;
            if (!ChainBeats.ContainsKey((companion.Id, nextBeat))) continue;
            if (chance.Next(100) >= 12) continue;

            chainBeatsFiredThisVisit.Add(companion.Id);
            await RunChainBeat(player, companion, nextBeat);
            return true; // one scene per room, whether the beat completed or deferred (fled)
        }
        return false;
    }

    private async Task RunChainBeat(Character player, UsurperRemake.Systems.Companion companion, int beat)
    {
        var def = ChainBeats[(companion.Id, beat)];
        string k = companion.ChainSceneKey(beat);

        terminal.WriteLine("");
        WriteSectionHeader(Loc.Get($"{k}.title"), "bright_magenta");
        terminal.WriteLine("");
        terminal.SetColor("white");
        for (int i = 0; i < def.IntroLines; i++)
        {
            UIHelper.WriteRow(terminal, $"  {Loc.Get($"{k}.i{i}")}");
            await Pacing.Wait(600);
        }

        if (def.HasFight)
        {
            string fightName = Loc.Get($"{k}.fight");
            terminal.WriteLine("");
            terminal.SetColor("red");
            UIHelper.WriteRow(terminal, $"  {Loc.Get("cbeat.fight_approaches", fightName)}");
            terminal.SetColor("white");
            await terminal.PressAnyKey();

            // Plain level-appropriate monster (no champion/boss multipliers) -- the scene is the
            // occasion, the fight is ordinary. Real CombatEngine combat per the v0.47.4 house rule.
            var monster = MonsterGenerator.GenerateMonster(currentDungeonLevel, approachScale: MonsterGenerator.OldGodApproachScale(currentDungeonLevel));
            monster.Name = MonsterNames.FromKey($"{k}.fight");   // v1.2.5: stored English, shown by MonsterNames
            var enemies = new List<Monster> { monster };
            PrepareRoom(enemies);
            var beatCombatEngine = new CombatEngine(terminal);
            var result = await beatCombatEngine.PlayerVsMonsters(currentPlayer, enemies, teammates);
            if (result.Outcome != CombatOutcome.Victory)
                return; // fled or died: the beat defers to a later roll, nothing is set
            terminal.WriteLine("");
        }

        terminal.SetColor("white");
        for (int i = 0; i < def.PostLines; i++)
        {
            string lineKey = $"{k}.p{i}";
            // Mira Beat 2: Oralie's "Veloura weeps below" line goes stale if Veloura is already
            // resolved -- swap in the past-tense variant for that one line.
            if (companion.Id == UsurperRemake.Systems.CompanionId.Mira && beat == 2 && i == 4 && IsVelouraResolved())
                lineKey = $"{k}.p4_alt";
            UIHelper.WriteRow(terminal, $"  {Loc.Get(lineKey)}");
            await Pacing.Wait(600);
        }

        // Choice
        terminal.WriteLine("");
        for (int c = 1; c <= 3; c++)
        {
            terminal.SetColor("bright_cyan");
            UIHelper.WriteRow(terminal, $"  [{c}] {Loc.Get($"{k}.c{c}")}");
        }
        terminal.SetColor("white");
        terminal.WriteLine("");
        var input = (await terminal.GetInput(Loc.Get("cbeat.prompt"))).Trim();
        int choice = input == "2" ? 2 : input == "3" ? 3 : 1;

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        string lines = companion.Id == CompanionId.Melodia && beat == 1 && choice == 1 ? "abcdef" : "ab";
        foreach (char line in lines)
        {
            if (line != 'a') await Pacing.Wait(600);
            UIHelper.WriteRow(terminal, $"  {Loc.Get($"{k}.r{choice}{line}")}");
        }
        terminal.WriteLine("");

        RecordChainChoice(companion, beat, choice);
        ApplyChainBeatReward(player, companion, beat);

        terminal.SetColor("bright_green");
        UIHelper.WriteRow(terminal, $"  {Loc.Get($"{k}.reward")}");
        terminal.SetColor("white");

        companion.PersonalQuestBeat = beat;
        UsurperRemake.Systems.CompanionSystem.Instance.QueueChainNotification(companion);
        await terminal.PressAnyKey();
    }

    internal static void RecordChainChoice(Companion companion, int beat, int choice)
    {
        var loyalty = ChainBeats[(companion.Id, beat)].ChoiceLoyalty[choice - 1];
        // Store the selected option's key so the history can follow the reader's language.
        CompanionSystem.Instance.ModifyLoyalty(companion.Id, loyalty, $"{companion.ChainSceneKey(beat)}.c{choice}");
    }

    /// <summary>Per-beat tangible rewards. All one-shot (gated by the beat counter); none touch
    /// player combat stats. Companion stat bumps mirror the finals' pattern at quarter scale.</summary>
    private void ApplyChainBeatReward(Character player, UsurperRemake.Systems.Companion companion, int beat)
    {
        switch (companion.Id, beat)
        {
            case (UsurperRemake.Systems.CompanionId.Aldric, 2):
                companion.BaseStats.Defense += 5;
                break;
            case (UsurperRemake.Systems.CompanionId.Vex, 1):
                long gold = currentDungeonLevel * 40L;
                player.Gold += gold;
                player.Statistics?.RecordGoldChange(player.Gold);
                break;
            case (UsurperRemake.Systems.CompanionId.Vex, 2):
                player.Healing = Math.Min(player.MaxPotions, player.Healing + 3);
                break;
            case (UsurperRemake.Systems.CompanionId.Lyris, 1):
                player.HerbHealing += 2;
                break;
            case (UsurperRemake.Systems.CompanionId.Lyris, 2):
                companion.BaseStats.Speed += 5;
                break;
            case (UsurperRemake.Systems.CompanionId.Mira, 1):
                player.HP = player.MaxHP;
                break;
            case (UsurperRemake.Systems.CompanionId.Mira, 2):
                companion.BaseStats.HealingPower += 5;
                break;
            case (UsurperRemake.Systems.CompanionId.Melodia, 1):
                player.SongBuffType = 1; // War March
                player.SongBuffCombats = GameConfig.SongBuffDuration;
                player.SongBuffValue = GameConfig.SongWarMarchBonus;
                break;
            case (UsurperRemake.Systems.CompanionId.Melodia, 2):
                companion.BaseStats.MagicPower += 5;
                break;
            // Aldric beat 1: the badge is flavor -- no tangible reward by design.
        }
    }

    private static bool IsVelouraResolved()
    {
        var story = UsurperRemake.Systems.StoryProgressionSystem.Instance;
        if (story == null) return false;
        if (!story.OldGodStates.TryGetValue(OldGodType.Veloura, out var state)) return false;
        return state.Status == GodStatus.Defeated || state.Status == GodStatus.Saved
            || state.Status == GodStatus.Allied || state.Status == GodStatus.Consumed;
    }

    #endregion

    #region Companion Personal Quest Encounters

    /// <summary>
    /// Check for companion personal quest encounters based on dungeon conditions
    /// </summary>
    private async Task CheckCompanionQuestEncounters(Character player, DungeonRoom room)
    {
        var story = UsurperRemake.Systems.StoryProgressionSystem.Instance;
        foreach (var companion in RoomCompanions())
        {
            if (!companion.PersonalQuestStarted || companion.PersonalQuestCompleted)
                continue;

            bool triggered = companion.Id switch
            {
                UsurperRemake.Systems.CompanionId.Lyris => await CheckLyrisQuestEncounter(player, companion, room, story),
                UsurperRemake.Systems.CompanionId.Aldric => await CheckAldricQuestEncounter(player, companion, room, story),
                UsurperRemake.Systems.CompanionId.Mira => await CheckMiraQuestEncounter(player, companion, room, story),
                UsurperRemake.Systems.CompanionId.Vex => await CheckVexQuestEncounter(player, companion, room, story),
                UsurperRemake.Systems.CompanionId.Melodia => await CheckMelodiaQuestEncounter(player, companion, room, story),
                _ => false
            };

            if (triggered)
            {
                await Pacing.Wait(500);
                break; // Only one quest encounter per room
            }
        }
    }

    /// <summary>
    /// Lyris Quest: "The Deepwood's Heart" - Find the mother-tree seed
    /// Triggers on floors 80-90
    /// </summary>
    private async Task<bool> CheckLyrisQuestEncounter(Character player, UsurperRemake.Systems.Companion lyris,
        DungeonRoom room, UsurperRemake.Systems.StoryProgressionSystem story)
    {
        // Lyris's quest triggers near Aurelion's floor (85)
        if (currentDungeonLevel < 80 || currentDungeonLevel > 90)
            return false;

        // Only trigger once
        if (story.HasStoryFlag("lyris_quest_artifact_found"))
            return false;

        // 15% chance per room on correct floors
        if (dungeonRandom.NextDouble() > 0.15)
            return false;

        // Trigger the quest event
        terminal.ClearScreen();
        terminal.SetColor("bright_magenta");
        WriteThickDivider();
        terminal.WriteLine($"                    {Loc.Get("quest.lyris_light.title")}                                        ");
        WriteThickDivider();
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.lyris_light.stops"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.lyris_light.feels_it"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.lyris_light.wall_1"));
        terminal.WriteLine(Loc.Get("quest.lyris_light.wall_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("quest.lyris_light.chamber_1"));
        terminal.WriteLine(Loc.Get("quest.lyris_light.chamber_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.lyris_light.heart_1"));
        terminal.WriteLine(Loc.Get("quest.lyris_light.heart_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.lyris_light.hesitates"));
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.lyris_light.option_1"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.lyris_light.option_2"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("3");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.lyris_light.option_3"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("quest.lyris_light.what_do"));

        switch (choice)
        {
            case "1":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c1_encourage"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c1_lifts"));
                terminal.WriteLine(Loc.Get("quest.lyris_light.c1_once_was"));
                terminal.WriteLine("");
                await Pacing.Wait(1500);

                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c1_feel_1"));
                terminal.WriteLine(Loc.Get("quest.lyris_light.c1_feel_2"));
                terminal.WriteLine(Loc.Get("quest.lyris_light.c1_feel_3"));
                terminal.WriteLine("");

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Lyris, 20, "Trusted her with Aurelion's Heart");
                break;

            case "2":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c2_careful"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c2_right"));
                terminal.WriteLine(Loc.Get("quest.lyris_light.c2_worth"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c2_lifts"));
                terminal.WriteLine(Loc.Get("quest.lyris_light.c2_warmth"));
                terminal.WriteLine("");

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Lyris, 10, "Showed concern for her safety");
                break;

            case "3":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c3_reach"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c3_pain"));
                var orbDmg = player.MaxHP / 4;
                player.HP = Math.Max(1, player.HP - orbDmg);
                terminal.WriteLine(Loc.Get("quest.lyris_light.c3_damage", orbDmg));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.lyris_light.c3_responds_1"));
                terminal.WriteLine(Loc.Get("quest.lyris_light.c3_responds_2"));
                terminal.WriteLine("");

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Lyris, -5, "Tried to take her artifact");
                break;
        }

        await Pacing.Wait(1500);

        terminal.SetColor("bright_green");
        WriteThickDivider();
        terminal.WriteLine($"           {Loc.Get("quest.lyris_light.complete_title")}                                 ");
        WriteThickDivider();
        terminal.WriteLine("");

        story.SetStoryFlag("lyris_quest_artifact_found", true);
        UsurperRemake.Systems.CompanionSystem.Instance.CompletePersonalQuest(
            UsurperRemake.Systems.CompanionId.Lyris, true);

        // Bonus: Lyris gains power
        lyris.BaseStats.Attack += 20;
        lyris.BaseStats.Speed += 15;
        lyris.BaseStats.HealingPower += 10;
        terminal.WriteLine(Loc.Get("quest.lyris_light.bonus"), "bright_cyan");

        await terminal.PressAnyKey();
        return true;
    }

    /// <summary>
    /// Aldric Quest: "Ghosts of the Guard" - Confront the demon that killed his unit
    /// Triggers on floor 55-65 (demonic territory)
    /// </summary>
    private async Task<bool> CheckAldricQuestEncounter(Character player, UsurperRemake.Systems.Companion aldric,
        DungeonRoom room, UsurperRemake.Systems.StoryProgressionSystem story)
    {
        // Aldric's quest triggers in demonic territory
        if (currentDungeonLevel < 55 || currentDungeonLevel > 65)
            return false;

        if (story.HasStoryFlag("aldric_quest_demon_confronted"))
            return false;

        // 15% chance per room
        if (dungeonRandom.NextDouble() > 0.15)
            return false;

        terminal.ClearScreen();
        terminal.SetColor("dark_red");
        WriteThickDivider();
        terminal.WriteLine($"                    {Loc.Get("quest.aldric_ghosts.title")}                                       ");
        WriteThickDivider();
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.freezes"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.smell_1"));
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.smell_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.emerges_1"));
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.emerges_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.malachar_speaks"));
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.malachar_1"));
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.malachar_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.trembles"));
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.option_1"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.option_2"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("3");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.option_3"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("quest.aldric_ghosts.what_say"));

        switch (choice)
        {
            case "1":
                terminal.SetColor("bright_cyan");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.aldric_ghosts.c1_together"));
                terminal.WriteLine(Loc.Get("quest.aldric_ghosts.c1_wont_fail"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                await FightMalachar(player, aldric, true);

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Aldric, 25, "Fought beside him against his demon");
                break;

            case "2":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.aldric_ghosts.c2_understand"));
                terminal.WriteLine(Loc.Get("quest.aldric_ghosts.c2_thanks"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                await FightMalachar(player, aldric, false);

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Aldric, 15, "Respected his need to face his demon alone");
                break;

            case "3":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.aldric_ghosts.c3_no"));
                terminal.WriteLine(Loc.Get("quest.aldric_ghosts.c3_ends"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                await FightMalachar(player, aldric, true);

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Aldric, -10, "Suggested retreating from his demon");
                break;
        }

        return true;
    }

    /// <summary>
    /// Boss fight with Malachar for Aldric's quest
    /// </summary>
    private async Task FightMalachar(Character player, UsurperRemake.Systems.Companion aldric, bool playerJoins)
    {
        terminal.ClearScreen();
        terminal.SetColor("red");
        WriteThickDivider();
        terminal.WriteLine($"                    {Loc.Get("quest.aldric_ghosts.boss_title")}                                 ");
        WriteThickDivider();
        terminal.WriteLine("");

        // Create Malachar as a boss monster
        var malachar = new Monster
        {
            Name = "Malachar the Slayer",
            Level = 60,
            HP = 8000,
            MaxHP = 8000,
            Strength = 180,
            Defence = 120,
            MonsterColor = "dark_red"
        };

        // Aldric gets a proper HP pool for this scripted fight (not his tiny BaseStats.HP)
        int aldricMaxHP = 2000 + (player.Level * 50);
        int aldricHP = aldricMaxHP;

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("quest.aldric_ghosts.malachar_hp", malachar.HP, malachar.MaxHP));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        // Simplified boss fight
        int rounds = 0;
        while (malachar.HP > 0 && player.HP > 0 && aldricHP > 0 && rounds < 15)
        {
            rounds++;

            // Player attacks if joined
            if (playerJoins)
            {
                long playerDmg = player.Strength + player.WeapPow + dungeonRandom.Next(50);
                playerDmg = TeamHQBonus.ApplyAttack(player, playerDmg); // v1.1.11: Team HQ Armory, last.
                malachar.HP -= (int)playerDmg;
                terminal.WriteLine(Loc.Get("quest.aldric_ghosts.player_strike", playerDmg), "bright_cyan");
            }

            // Aldric attacks with determination — hits harder when fighting alone
            int aldricAtkBonus = playerJoins ? 0 : 150;
            int aldricDmg = aldric.BaseStats.Attack * 2 + aldricAtkBonus + dungeonRandom.Next(100);
            malachar.HP -= aldricDmg;
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.aldric_fury", aldricDmg), "bright_yellow");

            if (malachar.HP <= 0) break;

            // Malachar attacks Aldric — less damage when player is drawing aggro
            int demonBaseDmg = playerJoins ? 50 : 120;
            int demonDmg = demonBaseDmg + dungeonRandom.Next(80);
            aldricHP -= demonDmg;
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.malachar_claws", demonDmg), "red");

            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.malachar_hp", Math.Max(0, malachar.HP), malachar.MaxHP), "red");
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.aldric_hp", Math.Max(0, aldricHP)), "yellow");
            await Pacing.Wait(800);
            terminal.WriteLine("");
        }

        if (malachar.HP <= 0)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.falls"));
            terminal.WriteLine("");
            await Pacing.Wait(1500);

            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.tears"));
            terminal.WriteLine("");
            await Pacing.Wait(1000);

            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.done_1"));
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.done_2"));
            terminal.WriteLine("");
            await Pacing.Wait(1500);

            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.peace_1"));
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.peace_2"));
            terminal.WriteLine("");

            terminal.SetColor("bright_green");
            WriteThickDivider();
            terminal.WriteLine($"           {Loc.Get("quest.aldric_ghosts.complete_title")}                               ");
            WriteThickDivider();
            terminal.WriteLine("");

            var story = UsurperRemake.Systems.StoryProgressionSystem.Instance;
            story.SetStoryFlag("aldric_quest_demon_confronted", true);
            UsurperRemake.Systems.CompanionSystem.Instance.CompletePersonalQuest(
                UsurperRemake.Systems.CompanionId.Aldric, true);

            // Bonus: Aldric's guilt is lifted, gaining stats
            aldric.BaseStats.Defense += 30;
            aldric.BaseStats.HP += 200;
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.bonus"), "bright_cyan");

            // XP reward
            long malacharXP = TeamHQBonus.ApplyXP(player, 25000); // v1.1.11: Team HQ Training
            player.Experience += malacharXP;
            terminal.WriteLine(Loc.Get("quest.aldric_ghosts.xp_reward", $"{malacharXP:N0}"), "bright_green");
            FinishExplorationXP(player, malacharXP);
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Mira Quest: "The Meaning of Mercy" - Help her find purpose in healing
    /// Triggers on floor 40-50 (where suffering is greatest)
    /// </summary>
    private async Task<bool> CheckMiraQuestEncounter(Character player, UsurperRemake.Systems.Companion mira,
        DungeonRoom room, UsurperRemake.Systems.StoryProgressionSystem story)
    {
        if (currentDungeonLevel < 40 || currentDungeonLevel > 50)
            return false;

        if (story.HasStoryFlag("mira_quest_choice_made"))
            return false;

        if (dungeonRandom.NextDouble() > 0.15)
            return false;

        terminal.ClearScreen();
        terminal.SetColor("bright_green");
        WriteThickDivider();
        terminal.WriteLine($"                    {Loc.Get("quest.mira_mercy.title")}                                      ");
        WriteThickDivider();
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.scene_1"));
        terminal.WriteLine(Loc.Get("quest.mira_mercy.scene_2"));
        terminal.WriteLine(Loc.Get("quest.mira_mercy.scene_3"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.kneels_1"));
        terminal.WriteLine(Loc.Get("quest.mira_mercy.kneels_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.save_1"));
        terminal.WriteLine(Loc.Get("quest.mira_mercy.save_2"));
        terminal.WriteLine(Loc.Get("quest.mira_mercy.save_3"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.mother"));
        terminal.WriteLine(Loc.Get("quest.mira_mercy.youngman"));
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.option_1"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.option_2"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("3");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.option_3"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("quest.mira_mercy.what_say"));

        switch (choice)
        {
            case "1":
                terminal.SetColor("bright_green");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c1_nods"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c1_gasps"));
                terminal.WriteLine("");
                await Pacing.Wait(1500);

                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c1_sobs"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c1_broken"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c1_saved"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c1_hates"));
                story.SetStoryFlag("mira_chose_life", true);
                break;

            case "2":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c2_fades"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c2_here"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c2_smiles"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c2_wails"));
                terminal.WriteLine("");
                await Pacing.Wait(1500);

                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c2_kindest_1"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c2_kindest_2"));
                story.SetStoryFlag("mira_chose_peace", true);
                break;

            case "3":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c3_looks"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c3_noone"));
                terminal.WriteLine("");
                await Pacing.Wait(1500);

                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c3_healer_1"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c3_healer_2"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c3_heals"));
                terminal.WriteLine(Loc.Get("quest.mira_mercy.c3_slips"));
                terminal.WriteLine("");
                story.SetStoryFlag("mira_chose_middle", true);
                break;
        }

        await Pacing.Wait(1500);

        terminal.SetColor("bright_green");
        WriteThickDivider();
        terminal.WriteLine($"           {Loc.Get("quest.mira_mercy.complete_title")}                               ");
        WriteThickDivider();
        terminal.WriteLine("");

        story.SetStoryFlag("mira_quest_choice_made", true);
        UsurperRemake.Systems.CompanionSystem.Instance.CompletePersonalQuest(
            UsurperRemake.Systems.CompanionId.Mira, true);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.mira_mercy.thanks_1"));
        terminal.WriteLine(Loc.Get("quest.mira_mercy.thanks_2"));
        terminal.WriteLine("");

        // Bonus: Mira gains wisdom
        mira.BaseStats.HealingPower += 40;
        mira.BaseStats.MagicPower += 20;
        terminal.WriteLine(Loc.Get("quest.mira_mercy.bonus"), "bright_cyan");

        UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
            UsurperRemake.Systems.CompanionId.Mira, 20, "Helped her find meaning");

        await terminal.PressAnyKey();
        return true;
    }

    /// <summary>
    /// Vex Quest: "One More Sunrise" - Help him complete his bucket list
    /// Triggers progressively as he nears death
    /// </summary>
    private async Task<bool> CheckVexQuestEncounter(Character player, UsurperRemake.Systems.Companion vex,
        DungeonRoom room, UsurperRemake.Systems.StoryProgressionSystem story)
    {
        // Vex's quest can trigger anywhere, but depends on how close he is to death
        int daysWithVex = vex.RecruitedDate != DateTime.MinValue
            ? Math.Max(0, (int)(DateTime.UtcNow - vex.RecruitedDate).TotalDays)
            : Math.Max(0, UsurperRemake.Systems.StoryProgressionSystem.Instance.CurrentGameDay - vex.RecruitedDay);

        // v0.57.10 (Lumina report — Lv.100 floor 100 and Vex's quest never
        // triggered): Aldric / Mira / Lyris all gate on floor ranges
        // (40-50, 55-65, 80-90). Vex was the odd one out — "10 days with
        // player" only. Two things break that gate in practice: (1) in
        // online mode, `StoryProgressionSystem.CurrentGameDay` is a
        // process-wide singleton that's overwritten on login and doesn't
        // advance cleanly per-player (same root cause as the v0.57.6 child-
        // parenting fix), so the fallback game-day counter drifts low
        // regardless of real-world playtime; (2) legacy saves that predate
        // the `RecruitedDate` field get their `RecruitedDate` reset to
        // `DateTime.UtcNow` on every login by the heal at
        // `CompanionSystem.cs:1643`, which means the wall-clock path also
        // reads 0 forever. Either way, late-game players never see Vex's
        // bucket list.
        //
        // Parallel floor gate: if the player is deep enough in the dungeon
        // (floor 70+), they've earned Vex's quest regardless of what the
        // day counter says. He's dying anyway — the narrative still lands.
        // Day gate still fires normally for players who hit it organically
        // (short-session single-player, or anyone whose CurrentGameDay
        // advances cleanly).
        bool dayGateReady = daysWithVex >= 10;
        bool floorGateReady = currentDungeonLevel >= 70;
        // v0.65.4 chain gate: Beat 2 of Vex's chain ("The Last Cure") is narratively him DECIDING to
        // start the bucket list, so completing it mechanically unlocks the list -- most players now
        // reach the final via the chain instead of waiting for floor 70 or the unreliable day counter.
        bool chainGateReady = vex.PersonalQuestBeat >= 2;
        if (!dayGateReady && !floorGateReady && !chainGateReady)
            return false;

        // Check which bucket list items are done
        int itemsDone = 0;
        if (story.HasStoryFlag("vex_bucket_treasure")) itemsDone++;
        if (story.HasStoryFlag("vex_bucket_joke")) itemsDone++;
        if (story.HasStoryFlag("vex_bucket_truth")) itemsDone++;

        // All items complete = quest done
        if (itemsDone >= 3)
            return false;

        // 10% chance per room
        if (dungeonRandom.NextDouble() > 0.10)
            return false;

        terminal.ClearScreen();
        terminal.SetColor("bright_yellow");
        WriteThickDivider();
        terminal.WriteLine($"                    {Loc.Get("quest.vex_sunrise.title")}                                          ");
        WriteThickDivider();
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        // Determine which event to trigger
        if (!story.HasStoryFlag("vex_bucket_treasure"))
        {
            await VexBucketTreasure(player, vex, story);
        }
        else if (!story.HasStoryFlag("vex_bucket_joke"))
        {
            await VexBucketJoke(player, vex, story);
        }
        else if (!story.HasStoryFlag("vex_bucket_truth"))
        {
            await VexBucketTruth(player, vex, story);
        }

        // Check if quest is now complete
        itemsDone = 0;
        if (story.HasStoryFlag("vex_bucket_treasure")) itemsDone++;
        if (story.HasStoryFlag("vex_bucket_joke")) itemsDone++;
        if (story.HasStoryFlag("vex_bucket_truth")) itemsDone++;

        if (itemsDone >= 3)
        {
            terminal.SetColor("bright_green");
            WriteThickDivider();
            terminal.WriteLine($"           {Loc.Get("quest.vex_sunrise.complete_title")}                                   ");
            WriteThickDivider();
            terminal.WriteLine("");

            UsurperRemake.Systems.CompanionSystem.Instance.CompletePersonalQuest(
                UsurperRemake.Systems.CompanionId.Vex, true);

            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.complete_1"));
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.complete_2"));
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.complete_3"));
            terminal.WriteLine("");
        }

        await terminal.PressAnyKey();
        return true;
    }

    private async Task VexBucketTreasure(Character player, UsurperRemake.Systems.Companion vex,
        UsurperRemake.Systems.StoryProgressionSystem story)
    {
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_stops"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_wanted_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_wanted_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_points_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_points_2"));
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_option_1"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_option_2"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("ui.choice"));

        terminal.SetColor("bright_yellow");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_opens"));
        terminal.WriteLine("");

        long gold = 50000 + dungeonRandom.Next(25000);
        player.Gold += gold;
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_found_gold", gold), "bright_green");
        terminal.WriteLine("");

        if (choice == "1")
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_together_1"));
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_together_2"));
            UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                UsurperRemake.Systems.CompanionId.Vex, 15, "Shared treasure discovery");
        }
        else
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_alone_1"));
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_alone_2"));
            UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                UsurperRemake.Systems.CompanionId.Vex, 10, "Let him have his moment");
        }

        story.SetStoryFlag("vex_bucket_treasure", true);
        terminal.SetColor("gray");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.t_bucket"));
    }

    private async Task VexBucketJoke(Character player, UsurperRemake.Systems.Companion vex,
        UsurperRemake.Systems.StoryProgressionSystem story)
    {
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_encounter"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_steps"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_joke_1"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_confused"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_what"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_punchline_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_punchline_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_stare"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_laughing"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_terrible"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_getout"));
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_beaming"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_triumph_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_triumph_2"));
        terminal.WriteLine("");

        story.SetStoryFlag("vex_bucket_joke", true);
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.j_bucket"));

        UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
            UsurperRemake.Systems.CompanionId.Vex, 10, "Witnessed his triumph");
    }

    private async Task VexBucketTruth(Character player, UsurperRemake.Systems.Companion vex,
        UsurperRemake.Systems.StoryProgressionSystem story)
    {
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_quiet"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_tell_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_tell_2"));
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_option_1"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_option_2"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("quest.vex_sunrise.truth_prompt"));

        terminal.SetColor("white");
        terminal.WriteLine("");
        if (choice == "1")
        {
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_sit"));
        }
        else
        {
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_need"));
        }
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_act_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_act_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_cracks"));
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_terrified"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_want_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_want_2"));
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_laughs"));
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_jokes_1"));
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_jokes_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        if (choice == "1")
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_shoulder"));
            UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                UsurperRemake.Systems.CompanionId.Vex, 20, "Listened to his truth");
        }
        else
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_wipes"));
            terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_alone"));
            UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                UsurperRemake.Systems.CompanionId.Vex, 15, "Respected his truth");
        }

        story.SetStoryFlag("vex_bucket_truth", true);
        terminal.SetColor("gray");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("quest.vex_sunrise.truth_bucket"));
    }

    /// <summary>
    /// Melodia Quest: "The Lost Opus" - Recover a legendary musical score
    /// Triggers on floors 50-60
    /// </summary>
    private async Task<bool> CheckMelodiaQuestEncounter(Character player, UsurperRemake.Systems.Companion melodia,
        DungeonRoom room, UsurperRemake.Systems.StoryProgressionSystem story)
    {
        // Melodia's quest triggers on floors 50-60
        if (currentDungeonLevel < 50 || currentDungeonLevel > 60)
            return false;

        // Only trigger once
        if (story.HasStoryFlag("melodia_quest_opus_found"))
            return false;

        // 15% chance per room on correct floors
        if (dungeonRandom.NextDouble() > 0.15)
            return false;

        // Trigger the quest event
        terminal.ClearScreen();
        terminal.SetColor("bright_magenta");
        WriteThickDivider();
        terminal.WriteLine($"                       {Loc.Get("quest.melodia_opus.title")}                                        ");
        WriteThickDivider();
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.melody_1"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.melody_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.hear_1"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.hear_2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.follows_1"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.follows_2"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.follows_3"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.chamber_1"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.chamber_2"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.chamber_3"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.breathes_1"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.breathes_2"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.breathes_3"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.reaches_1"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.reaches_2"));
        terminal.WriteLine(Loc.Get("quest.melodia_opus.reaches_3"));
        terminal.WriteLine("");

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.option_1"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.option_2"));
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("3");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.option_3"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("quest.melodia_opus.what_do"));

        switch (choice)
        {
            case "1":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c1_take"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c1_lifts_1"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c1_lifts_2"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c1_lifts_3"));
                terminal.WriteLine("");
                await Pacing.Wait(1500);

                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c1_hear_1"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c1_hear_2"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c1_hear_3"));
                terminal.WriteLine("");

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Melodia, 20, "Trusted her with the Lost Opus");
                break;

            case "2":
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_work"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_brilliant_1"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_brilliant_2"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_brilliant_3"));
                terminal.WriteLine("");
                await Pacing.Wait(1500);

                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_plays_1"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_plays_2"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_plays_3"));
                terminal.WriteLine("");
                await Pacing.Wait(1500);

                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_saved_1"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c2_saved_2"));
                terminal.WriteLine("");

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Melodia, 25, "Helped transcribe the Lost Opus together");
                break;

            case "3":
            default:
                terminal.SetColor("white");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c3_reach_1"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c3_reach_2"));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("red");
                var opusDmg = player.MaxHP / 5;
                player.HP = Math.Max(1, player.HP - opusDmg);
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c3_damage", opusDmg));
                terminal.WriteLine("");
                await Pacing.Wait(1000);

                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c3_takes_1"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c3_takes_2"));
                terminal.WriteLine(Loc.Get("quest.melodia_opus.c3_takes_3"));
                terminal.WriteLine("");

                UsurperRemake.Systems.CompanionSystem.Instance.ModifyLoyalty(
                    UsurperRemake.Systems.CompanionId.Melodia, -5, "Tried to take the Opus");
                break;
        }

        await Pacing.Wait(1500);

        terminal.SetColor("bright_green");
        WriteThickDivider();
        terminal.WriteLine($"              {Loc.Get("quest.melodia_opus.complete_title")}                                  ");
        WriteThickDivider();
        terminal.WriteLine("");

        story.SetStoryFlag("melodia_quest_opus_found", true);
        UsurperRemake.Systems.CompanionSystem.Instance.CompletePersonalQuest(
            UsurperRemake.Systems.CompanionId.Melodia, true);

        // Bonus: Melodia gains power from understanding the world's true song
        melodia.BaseStats.MagicPower += 30;
        melodia.BaseStats.HealingPower += 20;
        terminal.WriteLine(Loc.Get("quest.melodia_opus.bonus_1"), "bright_cyan");
        terminal.WriteLine(Loc.Get("quest.melodia_opus.bonus_2"), "bright_cyan");

        await terminal.PressAnyKey();
        return true;
    }

    #endregion

    #region Divine Punishment System

    /// <summary>
    /// Check if divine punishment should trigger and apply effects before combat
    /// Returns true if punishment was applied, along with combat modifiers
    /// </summary>
    private async Task<(bool applied, int damageModifier, int defenseModifier)> CheckDivinePunishment(Character player)
    {
        if (!player.DivineWrathPending || player.DivineWrathLevel <= 0)
        {
            return (false, 0, 0);
        }

        // Chance to trigger based on wrath level: 20%/40%/60% per combat
        int triggerChance = player.DivineWrathLevel * 20;
        if (dungeonRandom.Next(100) >= triggerChance)
        {
            // No punishment this time, but tick the wrath timer
            player.TickDivineWrath();
            return (false, 0, 0);
        }

        // Divine punishment triggers!
        terminal.WriteLine("");
        WriteBoxHeader(Loc.Get("dungeon.divine_wrath"), "bright_red", 64);
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        // Choose punishment based on wrath level
        int damageModifier = 0;
        int defenseModifier = 0;

        switch (player.DivineWrathLevel)
        {
            case 1: // Minor punishment - stat debuff
                await ApplyMinorDivinePunishment(player);
                damageModifier = -10; // 10% less damage dealt
                defenseModifier = -10; // 10% less defense
                break;

            case 2: // Moderate punishment - HP damage + debuff
                await ApplyModerateDivinePunishment(player);
                damageModifier = -20;
                defenseModifier = -20;
                break;

            case 3: // Severe punishment - Major damage + severe debuffs
                await ApplySevereDivinePunishment(player);
                damageModifier = -30;
                defenseModifier = -30;
                break;
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.divine_combat_penalties", damageModifier, defenseModifier));
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        // Clear the wrath after punishment (or reduce level for severe cases)
        if (player.DivineWrathLevel >= 3)
        {
            player.DivineWrathLevel = 1; // Severe punishment reduces but doesn't fully clear
            player.DivineWrathTurnsRemaining = 30;
        }
        else
        {
            player.ClearDivineWrath();
        }

        return (true, damageModifier, defenseModifier);
    }

    private async Task ApplyMinorDivinePunishment(Character player)
    {
        string godName = player.AngeredGodName;
        string betrayedFor = player.BetrayedForGodName;

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("dungeon.divine_cold_presence"));
        await Pacing.Wait(1000);

        terminal.SetColor("bright_magenta");
        terminal.WriteLine(Loc.Get("dungeon.divine_dare_worship", player.Name2));
        await Pacing.Wait(1500);

        terminal.SetColor("red");
        var punishments = new[]
        {
            Loc.Get("dungeon.divine_minor_1", godName),
            Loc.Get("dungeon.divine_minor_2", godName),
            Loc.Get("dungeon.divine_minor_3", godName)
        };
        terminal.WriteLine(punishments[dungeonRandom.Next(punishments.Length)]);
        await Pacing.Wait(1500);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.divine_attacks_weakened"));
    }

    private async Task ApplyModerateDivinePunishment(Character player)
    {
        string godName = player.AngeredGodName;
        string betrayedFor = player.BetrayedForGodName;

        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("dungeon.divine_moderate_trembles"));
        await Pacing.Wait(1000);

        terminal.SetColor("bright_magenta");
        terminal.WriteLine(Loc.Get("dungeon.divine_moderate_faithless", betrayedFor));
        await Pacing.Wait(1500);

        // Deal HP damage
        long damage = Math.Max(1, player.HP / 4); // 25% current HP
        player.HP = Math.Max(1, player.HP - damage);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("dungeon.divine_lightning_damage", damage));
        terminal.WriteLine($"{Loc.Get("combat.bar_hp")}: {player.HP}/{player.MaxHP}");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_magenta");
        terminal.WriteLine(Loc.Get("dungeon.divine_broken_vows"));
        await Pacing.Wait(1000);

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("dungeon.divine_strength_defense_reduced"));
    }

    private async Task ApplySevereDivinePunishment(Character player)
    {
        string godName = player.AngeredGodName;
        string betrayedFor = player.BetrayedForGodName;

        terminal.SetColor("bright_red");
        WriteThickDivider(66, "bright_red");
        terminal.SetColor("bright_red");
        terminal.WriteLine($"              {Loc.Get("dungeon.divine_heavens_rage")}");
        WriteThickDivider(66, "bright_red");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_magenta");
        terminal.WriteLine(Loc.Get("dungeon.divine_severe_traitor", betrayedFor.ToUpper()));
        await Pacing.Wait(1500);

        // Severe HP damage
        long damage = Math.Max(1, player.HP / 2); // 50% current HP
        player.HP = Math.Max(1, player.HP - damage);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("dungeon.divine_fire_damage", damage));
        terminal.WriteLine($"{Loc.Get("combat.bar_hp")}: {player.HP}/{player.MaxHP}");
        await Pacing.Wait(1000);

        // Mana drain
        if (player.Mana > 0)
        {
            long manaDrain = player.Mana / 2;
            player.Mana = Math.Max(0, player.Mana - manaDrain);
            terminal.WriteLine(Loc.Get("dungeon.divine_mana_torn", manaDrain));
        }
        await Pacing.Wait(1000);

        // Random disease or curse
        if (dungeonRandom.Next(100) < 50)
        {
            var diseases = new[] { "Blind", "Plague", "Measles" };
            string disease = diseases[dungeonRandom.Next(diseases.Length)];
            switch (disease)
            {
                case "Blind":
                    player.Blind = true;
                    terminal.WriteLine(Loc.Get("dungeon.divine_blinded"));
                    break;
                case "Plague":
                    player.Plague = true;
                    terminal.WriteLine(Loc.Get("dungeon.divine_plague"));
                    break;
                case "Measles":
                    player.Measles = true;
                    terminal.WriteLine(Loc.Get("dungeon.divine_measles"));
                    break;
            }
            await Pacing.Wait(1000);
        }

        terminal.SetColor("bright_magenta");
        // 1.2.3: wrapped, so a 30-character name keeps the line within 79 columns.
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.divine_remember_agony", player.Name2));
        await Pacing.Wait(1500);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("dungeon.divine_severely_weakened"));
    }

    #endregion

    #region Group Dungeon System

    /// <summary>
    /// Broadcast a dungeon event message to all group followers (not the leader).
    /// Leader sees the event via their own terminal; followers get it via EnqueueMessage.
    /// </summary>
    private void BroadcastDungeonEvent(string message)
    {
        var ctx = SessionContext.Current;
        if (ctx == null) return;
        var group = GroupSystem.Instance?.GetGroupFor(ctx.Username);
        if (group == null || !group.IsLeader(ctx.Username)) return;
        // inDungeonOnly: members who left to town shouldn't see dungeon events.
        GroupSystem.Instance!.BroadcastToAllGroupSessions(group, message,
            excludeUsername: ctx.Username, inDungeonOnly: true);
    }

    /// <summary>
    /// 1.2.3: BroadcastDungeonEvent rendered per follower. `buildMessage` receives each
    /// follower's language code, so every group member reads the event in their own language.
    /// </summary>
    private void BroadcastDungeonEvent(Func<string, string> buildMessage, Action<SessionContext>? onDelivery = null)
    {
        var ctx = SessionContext.Current;
        if (ctx == null) return;
        var group = GroupSystem.Instance?.GetGroupFor(ctx.Username);
        if (group == null || !group.IsLeader(ctx.Username)) return;
        GroupSystem.Instance!.BroadcastToAllGroupSessionsLocalized(group, FollowerMessage(buildMessage),
            excludeUsername: ctx.Username, inDungeonOnly: true, onDelivery: onDelivery);
    }

    /// <summary>1.2.3: a follower's broadcast, built in their language and wrapped to 79 columns.</summary>
    internal static Func<string, string> FollowerMessage(Func<string, string> buildMessage) =>
        lang => WrapBroadcast(buildMessage(lang));

    private static readonly System.Text.RegularExpressions.Regex BroadcastLead =
        new System.Text.RegularExpressions.Regex("^((?:\u001b\\[[0-9;?]*[A-Za-z])*)( *)");
    private static readonly System.Text.RegularExpressions.Regex BroadcastEscape =
        new System.Text.RegularExpressions.Regex("\u001b\\[[0-9;?]*[A-Za-z]");

    /// <summary>The color escape still active at the end of `text`, or "" after a reset.</summary>
    private static string ActiveEscape(string text, string current)
    {
        var all = BroadcastEscape.Matches(text);
        if (all.Count == 0) return current;
        string last = all[all.Count - 1].Value;
        return last == "\u001b[0m" ? "" : last;
    }

    /// <summary>
    /// 1.2.3: wraps a group broadcast to 79 visible columns per row. A row that fits is left as it is.
    /// A longer row is word-wrapped: every continuation row repeats the color active at the break and
    /// the row's leading indent, and ends with a reset. ANSI escapes are not counted.
    /// </summary>
    internal static string WrapBroadcast(string message)
    {
        if (string.IsNullOrEmpty(message)) return message;
        const string reset = "\u001b[0m";
        int width = UsurperRemake.UI.UIHelper.WrapWidth;
        var sb = new System.Text.StringBuilder();
        var rows = message.Split('\n');
        for (int r = 0; r < rows.Length; r++)
        {
            if (r > 0) sb.Append('\n');
            string row = rows[r];
            if (UsurperRemake.UI.UIHelper.VisibleLength(row) <= width) { sb.Append(row); continue; }
            var lead = BroadcastLead.Match(row);
            string colors = lead.Groups[1].Value, indent = lead.Groups[2].Value;
            string body = row.Substring(lead.Length);
            bool endsWithReset = body.EndsWith(reset);
            if (endsWithReset) body = body.Substring(0, body.Length - reset.Length);
            var parts = UsurperRemake.UI.UIHelper.WordWrap(body, width - indent.Length);
            string active = ActiveEscape(colors, "");
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(i == 0 ? colors : active).Append(indent).Append(parts[i]);
                if (endsWithReset || i < parts.Count - 1) sb.Append(reset);
                active = ActiveEscape(parts[i], active);
            }
        }
        return sb.ToString();
    }

    // The dungeon can start another encounter before the outer location loop runs.
    // Take the level gap snapshot before paying anyone, then check each live recipient.
    private void FinishExplorationXP(Character who, long award)
    {
        if (award <= 0 || !who.AutoLevelUp || !who.IsAlive || who.AI != CharacterAI.Human ||
            who.Level >= GameConfig.MaxLevel || who.Experience < GameConfig.GetExperienceForLevel(who.Level + 1))
            return;

        if (!who.IsGroupedPlayer)
        {
            int levels = LevelMasterLocation.CheckAutoLevelUp(who);
            if (levels > 0) ShowLocalLevelUp(who, levels);
            return;
        }

        // Level-up notifications, achievements and the quickbar belong to this session.
        var session = GroupSystem.GetSession(who.GroupPlayerUsername ?? "");
        var context = session?.Context;
        if (context == null || context.Player != who || context.Terminal != who.RemoteTerminal) return;
        var previous = SessionContext.Current;
        try
        {
            SessionContext.Current = context;
            using var language = Loc.RenderLanguage(context.Language);
            int levels = LevelMasterLocation.CheckAutoLevelUp(who);
            if (levels <= 0) return;
            var lines = new List<string>
            {
                UIHelper.AnsiRows("\u001b[1;35m", $"  {Loc.Get("combat.group_level_up", who.Level)}"),
                UIHelper.AnsiRows("\u001b[35m", $"  {Loc.Get("combat.group_levelup_restored")}")
            };
            foreach (var unlock in ProgressionRoadmap.GetAllUnlocks(who)
                .Where(u => u.Level > who.Level - levels && u.Level <= who.Level))
                lines.Add(UIHelper.AnsiRows("\u001b[96m", $"  {Loc.Get(unlock.IsSpell ? "base.new_spell_unlocked" : "base.new_ability_unlocked", unlock.Name)}"));
            session!.EnqueueMessage(string.Join("\n", lines));
            GmcpBridge.EmitSkillsList(who);
        }
        finally { SessionContext.Current = previous; }
    }

    /// <summary>
    /// Share gold and/or XP from a dungeon event with all grouped players.
    /// The leader has already received the full amount — this gives each grouped player their share
    /// and reduces the leader's gold to their fair share. XP uses level-gap multiplier.
    /// </summary>
    private long ShareEventRewardsWithGroup(Character leader, long goldAmount, long xpAmount, string sourceKey)
    {
        if (goldAmount <= 0 && xpAmount <= 0) return goldAmount;
        var groupedPlayers = PresentTeammates().Where(t => t.IsAlive && t.IsGroupedPlayer).ToList();
        if (groupedPlayers.Count == 0)
        {
            FinishExplorationXP(leader, xpAmount);
            return goldAmount;
        }

        int totalMembers = 1 + groupedPlayers.Count;

        // Split gold
        long goldPerMember = goldAmount > 0 ? goldAmount / totalMembers : 0;
        if (goldAmount > 0)
        {
            leader.Gold -= (goldAmount - goldPerMember); // Reduce leader to their share
        }

        // Calculate XP for each grouped player and notify
        int highestLevel = Math.Max(leader.Level, groupedPlayers.Max(t => t.Level));
        foreach (var mate in groupedPlayers)
        {
            if (goldPerMember > 0)
            {
                mate.Gold += goldPerMember;
                mate.Statistics?.RecordGoldChange(mate.Gold);
            }

            long xpShare = 0;
            if (xpAmount > 0)
            {
                float mult = GroupSystem.GetGroupXPMultiplier(mate.Level, highestLevel);
                xpShare = (long)(xpAmount * mult);
                mate.Experience += xpShare;
            }

            // Notify grouped player of their share, in their language
            var session = GroupSystem.GetSession(mate.GroupPlayerUsername ?? "");
            string shareLang = session?.Context?.Language ?? "en";
            var parts = new System.Collections.Generic.List<string>();
            if (goldPerMember > 0) parts.Add(Loc.GetIn(shareLang, "feature.reward_gold_plus", $"{goldPerMember:N0}"));
            if (xpShare > 0) parts.Add(Loc.GetIn(shareLang, "feature.plus_xp", $"{xpShare:N0}"));
            if (parts.Count > 0)
            {
                session?.EnqueueMessage(
                    $"\u001b[1;32m  ═══ {Loc.GetIn(shareLang, "dungeon.feature_your_share", Loc.GetIn(shareLang, sourceKey))} ═══\u001b[0m\n" +
                    $"\u001b[33m  {string.Join("  ", parts)}\u001b[0m");
            }
            FinishExplorationXP(mate, xpShare);
        }

        // The caller's narrative prints only the amount that reached this purse.
        if (goldAmount > 0)
            UIHelper.WriteRow(terminal, Loc.Get("dungeon.shared_pool", goldAmount, totalMembers), "gray");
        FinishExplorationXP(leader, xpAmount);
        return goldPerMember;
    }

    /// <summary>
    /// Push a full room view to each group follower's terminal, clearing their screen first.
    /// Each follower gets a personalized display with their own HP/gold status bar.
    /// Called from the leader's thread when the leader moves to a new room or descends floors.
    /// </summary>
    private void PushRoomToFollowers(DungeonRoom room)
    {
        var ctx = SessionContext.Current;
        if (ctx == null) return;
        var group = GroupSystem.Instance?.GetGroupFor(ctx.Username);
        if (group == null || !group.IsLeader(ctx.Username)) return;

        // Build the shared room portion once per follower language
        var roomAnsiByLang = new Dictionary<string, string>();

        // Snapshot teammates for thread safety
        List<Character> teamSnap;
        lock (teammates) { teamSnap = new List<Character>(teammates); }

        foreach (var mate in teamSnap)
        {
            if (mate == null || !mate.IsGroupedPlayer) continue;
            // Show the leader's CHARACTER name in the follower footer, not the raw
            // account username (privacy: account names are not meant to be public).
            string lang = GroupSystem.GetSession(mate.GroupPlayerUsername ?? "")?.Context?.Language ?? "en";
            if (!roomAnsiByLang.TryGetValue(lang, out var roomAnsi))
                roomAnsiByLang[lang] = roomAnsi = BuildRoomAnsi(room, ctx.Username, lang);
            PushRoomToSingleFollower(mate, roomAnsi, currentPlayer?.DisplayName ?? ctx.Username, lang);
        }
    }

    /// <summary>
    /// Push a room view to a single follower's terminal. Clear screen + room + personal status.
    /// </summary>
    private static void PushRoomToSingleFollower(Character follower, string roomAnsi, string leaderName, string lang)
    {
        var followerTerm = follower.RemoteTerminal;
        if (followerTerm == null) return;

        var sb = new System.Text.StringBuilder();
        sb.Append("\x1b[2J\x1b[H"); // Clear screen + cursor home

        // Room content (shared)
        sb.Append(roomAnsi);

        // Personal status bar
        sb.Append(BuildFollowerStatusAnsi(follower, leaderName, lang));
        sb.AppendLine();

        followerTerm.WriteRawAnsi(sb.ToString());
    }

    /// <summary>
    /// 1.2.4: the follower's own status rows under the room view, in the follower's language. The HP
    /// row and the footer each stay on one row when they fit in 79 columns; a longer one breaks in
    /// two (gold and potions on their own row; the key hints under "Following").
    /// </summary>
    internal static string BuildFollowerStatusAnsi(Character follower, string leaderName, string lang)
    {
        var sb = new System.Text.StringBuilder();
        int width = UsurperRemake.UI.UIHelper.WrapWidth;
        sb.AppendLine($"\u001b[90m  {new string('─', 55)}\u001b[0m");
        int hpPct = follower.MaxHP > 0 ? (int)(follower.HP * 20 / follower.MaxHP) : 0;
        hpPct = Math.Clamp(hpPct, 0, 20);
        string hpBar = new string('#', hpPct) + new string('.', 20 - hpPct);
        string hpPart = $"\u001b[37m  {Loc.GetIn(lang, "dungeon.hp_label")}: \u001b[31m[{hpBar}]\u001b[37m {follower.HP}/{follower.MaxHP}";
        string goldPart = $"\u001b[33m{Loc.GetIn(lang, "dungeon.follower_bar_gold", $"{follower.Gold:N0}")}  \u001b[32m{Loc.GetIn(lang, "dungeon.potion_cache_count", follower.Healing, follower.MaxPotions)}\u001b[0m";
        string hpRow = $"{hpPart}  {goldPart}";
        if (UsurperRemake.UI.UIHelper.VisibleLength(hpRow) <= width) sb.AppendLine(hpRow);
        else { sb.AppendLine($"{hpPart}\u001b[0m"); sb.AppendLine($"  {goldPart}"); }

        string following = $"\u001b[90m  {Loc.GetIn(lang, "dungeon.follower_bar_following", $"\u001b[97m{leaderName}\u001b[90m")}";
        string keys = $"{Loc.GetIn(lang, "dungeon.follower_bar_keys")} | /party /help /say\u001b[0m";
        string footer = $"{following} | {keys}";
        if (UsurperRemake.UI.UIHelper.VisibleLength(footer) <= width) sb.AppendLine(footer);
        else { sb.AppendLine($"{following}\u001b[0m"); sb.AppendLine($"\u001b[90m  {keys}"); }
        return sb.ToString();
    }

    /// <summary>
    /// Build the ANSI room description string shared by all followers.
    /// </summary>
    private string BuildRoomAnsi(DungeonRoom room, string leaderName, string lang)
    {
        var sb = new System.Text.StringBuilder();
        string tc = GetAnsiThemeColor(currentFloor.Theme);

        // Room header
        sb.AppendLine($"{tc}  ╔{new string('═', 55)}╗\u001b[0m");
        sb.AppendLine($"{tc}  ║  {TextWidth.PadRight(TextWidth.Truncate(room.Name, 52), 52)} ║\u001b[0m");
        sb.AppendLine($"{tc}  ╚{new string('═', 55)}╝\u001b[0m");

        // Floor/theme/danger/status line
        string stars = new string('*', room.DangerRating) + new string('.', 3 - room.DangerRating);
        string dc = room.DangerRating >= 3 ? "\u001b[91m" : room.DangerRating >= 2 ? "\u001b[93m" : "\u001b[92m";
        string status = room.IsBossRoom ? $"\u001b[91m{Loc.GetIn(lang, "dungeon.tag_boss")}\u001b[0m"
            : room.IsCleared ? $" \u001b[92m{Loc.GetIn(lang, "dungeon.tag_cleared")}\u001b[0m"
            : room.HasMonsters ? $" \u001b[91m{Loc.GetIn(lang, "dungeon.tag_danger")}\u001b[0m" : "";
        sb.AppendLine($"\u001b[90m  {Loc.GetIn(lang, "dungeon.floor", currentDungeonLevel)} | {tc}{GetThemeShortNameIn(currentFloor.Theme, lang)}\u001b[90m | {dc}{stars}\u001b[0m{status}");
        sb.AppendLine();

        // Description + atmosphere
        // v1.1.14: word-wrapped, two-space indent on every line.
        if (!string.IsNullOrEmpty(room.Description))
            foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(room.Description, UsurperRemake.UI.UIHelper.WrapWidth - 2))
                sb.AppendLine($"\u001b[37m  {line}\u001b[0m");
        if (!string.IsNullOrEmpty(room.AtmosphereText))
            foreach (var line in UsurperRemake.UI.UIHelper.WordWrap(room.AtmosphereText, UsurperRemake.UI.UIHelper.WrapWidth - 2))
                sb.AppendLine($"\u001b[90m  {line}\u001b[0m");
        sb.AppendLine();

        // Room contents
        if (room.HasMonsters && !room.IsCleared)
            sb.AppendLine(room.IsBossRoom
                ? $"\u001b[91m  {Loc.GetIn(lang, "dungeon.room_boss_presence")}\u001b[0m"
                : $"\u001b[91m  {Loc.GetIn(lang, "dungeon.follower_hint_hostile")}\u001b[0m");
        if (room.HasTreasure && !room.TreasureLooted)
            sb.AppendLine($"\u001b[93m  {Loc.GetIn(lang, "dungeon.follower_hint_treasure")}\u001b[0m");
        if (room.HasEvent && !room.EventCompleted)
            sb.AppendLine($"\u001b[96m  >> {GetEventHintIn(room.EventType, lang).Replace(">>", "").Replace("<<", "").Trim()} <<\u001b[0m");
        if (room.HasStairsDown)
            sb.AppendLine($"\u001b[94m  {Loc.GetIn(lang, "dungeon.room_stairs_down")}\u001b[0m");

        // Followers see what the leader can examine, including after a respawn.
        var unexamined = ExaminableFeatures(room);
        if (unexamined.Count > 0)
        {
            sb.AppendLine($"\u001b[96m  {Loc.GetIn(lang, "dungeon.you_notice")}\u001b[0m");
            foreach (var f in unexamined)
                sb.AppendLine($"\u001b[37m    - {ResolveFeatureNameIn(f, lang)}\u001b[0m");
        }

        // Exits
        if (room.Exits.Count > 0)
        {
            sb.Append($"\u001b[37m  {Loc.GetIn(lang, "dungeon.exits")}");
            foreach (var exit in room.Exits)
            {
                var target = currentFloor.GetRoom(exit.Value.TargetRoomId);
                string dirKey = GetDirectionKey(exit.Key);
                string st = target == null ? "" : target.IsCleared ? " " + Loc.GetIn(lang, "dungeon.exit_tag_cleared")
                    : target.IsExplored ? " " + Loc.GetIn(lang, "dungeon.exit_tag_explored") : " ?";
                sb.Append($" \u001b[90m[\u001b[96m{dirKey}\u001b[90m{st}\u001b[90m]");
            }
            sb.AppendLine("\u001b[0m");
        }
        if (GuardedLine(room, lang) is { } guardedLine)
            sb.AppendLine($"\u001b[93m  {guardedLine}\u001b[0m");

        return sb.ToString();
    }

    /// <summary>
    /// Split dungeon bonuses when a living grouped player is present.
    /// Gold follows the same recipients as the gold from combat.
    /// XP for grouped players: full XP with level gap penalty.
    /// XP for NPC teammates: 75% of total XP (matches AwardTeammateExperience rate).
    /// 1.3.5: a living companion takes the same 0.75, paid to its Companion record by CompanionSystem.
    /// Returns (leaderXP, leaderGold).
    /// </summary>
    private (long leaderXP, long leaderGold) SplitPartyRewards(long totalXP, long totalGold, string sourceKey, bool fromCombat = false)
    {
        var player = GetCurrentPlayer();
        if (player == null) return (totalXP, totalGold);

        // Use the same visit for the group check, the level gap and the payouts.
        var teamSnap = PresentTeammates();
        teamSnap.RemoveAll(t => !t.IsAlive);
        if (!teamSnap.Any(t => t.IsGroupedPlayer)) return (totalXP, totalGold);

        var recipients = teamSnap.Where(CombatEngine.TakesPartyGold).ToList();
        long goldPerMember = totalGold / (1 + recipients.Count);
        foreach (var recipient in recipients)
            recipient.Gold += goldPerMember;

        int highestLevel = Math.Max(player.Level, teamSnap.Max(t => t.Level));
        foreach (var teammate in teamSnap)
        {
            if (teammate.IsGroupedPlayer)
            {
                // Real players: full XP with level gap penalty
                float groupXPMult = GroupSystem.GetGroupXPMultiplier(teammate.Level, highestLevel);
                long memberXP = (long)(totalXP * groupXPMult);
                // v1.1.11: a combat reward carries this player's own Team HQ Training.
                if (fromCombat) memberXP = TeamHQBonus.ApplyXP(teammate, memberXP);
                teammate.Experience += memberXP;
                teammate.Statistics.RecordGoldChange(teammate.Gold);

                var session = GroupSystem.GetSession(teammate.GroupPlayerUsername ?? "");
                if (session != null)
                {
                    string penalty = groupXPMult < 1.0f ? $" ({(int)(groupXPMult * 100)}%)" : "";
                    string shareLang = session.Context?.Language ?? "en";
                    session.EnqueueMessage(
                        $"\u001b[1;32m  ═══ {Loc.GetIn(shareLang, "dungeon.feature_your_share", Loc.GetIn(shareLang, sourceKey))} ═══\u001b[0m\n" +
                        $"\u001b[33m  {Loc.GetIn(shareLang, "dungeon.share_gold_xp", $"{goldPerMember:N0}", $"{memberXP:N0}", penalty)}\u001b[0m");
                }
                FinishExplorationXP(teammate, memberXP);
            }
            else if (teammate.IsCompanion && !teammate.IsEcho)
            {
                // 1.3.5: a companion takes the NPC teammate's 0.75, on its own Companion record.
                CompanionSystem.Instance?.AwardSpecificCompanionXP(teammate.DisplayName, (long)(totalXP * 0.75), terminal, fromCombat);
            }
            else if (!teammate.IsCompanion && !teammate.IsEcho)
            {
                // NPC teammates (spouses, mercenaries): 75% XP
                long npcXP = (long)(totalXP * 0.75);
                teammate.Experience += npcXP; // hq-training: out (NPC teammate share, never the leader's bonus)
            }
        }

        if (totalXP > 0)
            CompanionSystem.Instance?.SyncCompanionLevelToWrappers(teamSnap);

        // Leader's share
        float leaderMult = GroupSystem.GetGroupXPMultiplier(player.Level, highestLevel);
        long leaderXP = (long)(totalXP * leaderMult);

        return (leaderXP, goldPerMember);
    }

    /// <summary>
    /// Award XP and gold to the leader, splitting among party if in a group.
    /// Returns actual (xp, gold) awarded to the leader.
    /// v1.1.11: fromCombat (the floor boss only) adds each real player's Team HQ Training to their own XP.
    /// </summary>
    private (long xp, long gold) AwardDungeonReward(long xp, long gold, string sourceKey, bool fromCombat = false)
    {
        var player = GetCurrentPlayer();
        if (player == null) return (xp, gold);

        var (leaderXP, leaderGold) = SplitPartyRewards(xp, gold, sourceKey, fromCombat);
        if (fromCombat) leaderXP = TeamHQBonus.ApplyXP(player, leaderXP);
        player.Gold += leaderGold;
        player.Experience += leaderXP;
        FinishExplorationXP(player, leaderXP);
        return (leaderXP, leaderGold);
    }

    /// <summary>
    /// Called by the leader's EnterLocation() to mark the group as in-dungeon and notify followers.
    /// </summary>
    private async Task SetupGroupDungeon(Character player, TerminalEmulator term)
    {
        var ctx = SessionContext.Current;
        if (ctx == null) return;

        var group = GroupSystem.Instance?.GetGroupFor(ctx.Username);
        if (group == null || !group.IsLeader(ctx.Username)) return;

        group.IsInDungeon = true;
        group.CurrentFloor = currentDungeonLevel;

        // Notify group followers that leader has entered the dungeon
        string enteringLeader = currentPlayer?.DisplayName ?? ctx.Username;
        GroupSystem.Instance!.NotifyGroup(group, FollowerMessage(lang =>
            $"\u001b[1;33m  {Loc.GetIn(lang, "dungeon.grp_leader_entered", enteringLeader, currentDungeonLevel)}\u001b[0m" +
            $"\n\u001b[1;33m  {Loc.GetIn(lang, "dungeon.grp_go_join")}\u001b[0m"),
            excludeUsername: ctx.Username);

        // Show leader how many slots are available for NPCs
        List<string> members;
        lock (group.MemberUsernames)
        {
            members = new List<string>(group.MemberUsernames);
        }

        int groupedPlayerCount = members.Count - 1; // exclude leader
        int npcSlots = 4 - groupedPlayerCount; // 4 teammate cap

        // Cap existing NPC teammates if group members take up slots
        if (groupedPlayerCount > 0 && teammates.Count > npcSlots)
        {
            var excess = teammates.Count - npcSlots;
            var removed = teammates.GetRange(teammates.Count - excess, excess);
            teammates.RemoveRange(teammates.Count - excess, excess);
            if (removed.Count > 0)
            {
                term.SetColor("yellow");
                foreach (var r in removed)
                    term.WriteLine($"  {Loc.Get("dungeon.grp_stays_behind", r.Name2)}");
            }
        }
    }

    /// <summary>
    /// Enter the dungeon as a group follower. Attaches to the leader's session,
    /// adds this player's Character to the leader's teammates, sets up output forwarding,
    /// and enters a simple follower loop.
    /// </summary>
    private async Task EnterAsGroupFollower(Character player, TerminalEmulator term, DungeonGroup group)
    {
        var ctx = SessionContext.Current;
        if (ctx == null) return;

        var mySession = GroupSystem.GetSession(ctx.Username);
        if (mySession == null) return;

        // Find the leader's session and dungeon location
        var leaderSession = GroupSystem.GetSession(group.LeaderUsername);
        if (leaderSession?.Context?.LocationManager == null)
        {
            term.SetColor("red");
            term.WriteLine($"  {Loc.Get("dungeon.grp_no_connect")}");
            await term.PressAnyKey();
            return;
        }

        var leaderDungeon = leaderSession.Context.LocationManager.GetLocation(GameLocation.Dungeons) as DungeonLocation;
        if (leaderDungeon == null)
        {
            term.SetColor("red");
            term.WriteLine($"  {Loc.Get("dungeon.grp_leader_not_in")}");
            await term.PressAnyKey();
            return;
        }

        if (!leaderDungeon.TryJoinParty(player, term, mySession, leaderSession))
        {
            term.SetColor("yellow");
            term.WriteLine($"  {Loc.Get("dungeon.grp_party_full")}");
            await term.PressAnyKey();
            return;
        }

        // v1.0.5: every player-visible string here uses character names. The
        // footer already did; the join notices and the /who location string
        // leaked the raw account username.
        string leaderName = leaderSession.Context?.Engine?.CurrentPlayer?.DisplayName ?? group.LeaderUsername;
        string myName = player.DisplayName;

        // Update online location. 1.2.4: kept English, like every other online_players.location
        // value (BaseLocation stores the English Name): the row is shared, so /who and the website
        // show it to every viewer whatever their language.
        ctx.OnlineState?.UpdateLocation($"Dungeon (Group: {leaderName})");

        // Notify leader and group
        leaderSession.EnqueueMessage(FollowerMessage(lang =>
            $"\u001b[1;32m  {Loc.GetIn(lang, "dungeon.grp_joined_your", myName)}\u001b[0m")(leaderSession.Context?.Language ?? "en"));
        GroupSystem.Instance?.NotifyGroup(group, FollowerMessage(lang =>
            $"\u001b[1;32m  {Loc.GetIn(lang, "dungeon.grp_entered_with", myName)}\u001b[0m"),
            excludeUsername: ctx.Username);

        // Show the current room the leader is in (so follower immediately feels "in" the dungeon)
        var leaderRoom = leaderDungeon.currentFloor?.GetCurrentRoom();
        if (leaderRoom != null)
        {
            string roomAnsi = leaderDungeon.BuildRoomAnsi(leaderRoom, group.LeaderUsername, GameConfig.Language);
            PushRoomToSingleFollower(player, roomAnsi, leaderName, GameConfig.Language);
        }
        else
        {
            // Fallback if room not available
            term.ClearScreen();
            term.SetColor("gray");
            term.WriteLine($"  {Loc.Get("dungeon.grp_you_join", leaderName)}");
            term.WriteLine("");
        }

        try
        {
            await GroupFollowerLoop(player, term, group, mySession, leaderSession, leaderDungeon);
        }
        finally
        {
            // Clean up: remove from leader's party
            CleanupGroupFollower(player, term, mySession, leaderSession, leaderDungeon);
        }

        // v1.2 (design item B): the follower died in the leader's fight. Now that this is the
        // follower's own session and context, run their death and send them to the Temple.
        if (player.PendingGroupDeath is string killer)
        {
            bool alive = await UsurperRemake.Server.GroupFollowerDeath.Resolve(player, term, killer);
            if (!alive) throw new GameExitException();
            throw new LocationExitException(GameLocation.Temple);
        }
        // v1.1.15: the follower collapsed on a shallow floor in the leader's fight; the rescue is
        // applied (CombatEngine.ApplyFollowerCollapse), now carry them to the Healer
        if (player.PendingMentalRescue)
        {
            player.PendingMentalRescue = false;
            throw new LocationExitException(GameLocation.Healer);
        }
    }

    /// <summary>
    /// Follower loop — active input loop (MUD model).
    /// The follower reads from their own terminal. During combat, input is forwarded
    /// to the CombatInputChannel which the combat engine reads. Between combats,
    /// the follower sees dungeon events via EnqueueMessage broadcasts and can use
    /// slash commands or Q to leave.
    /// </summary>
    private async Task GroupFollowerLoop(
        Character player, TerminalEmulator term, DungeonGroup group,
        PlayerSession mySession, PlayerSession leaderSession,
        DungeonLocation leaderDungeon)
    {
        try
        {
            // A late joiner can miss the invitation. Explain the personal discoveries before the first prompt.
            term.SetColor("cyan");
            UIHelper.WriteWrapped(term, Loc.Get("group.follower_seals"), "  ");
            if (!GameConfig.OnlinePermadeathEnabled)
            {
                term.SetColor("yellow");
                UIHelper.WriteWrapped(term, Loc.Get("group.follower_revive_rule"), "  ");
            }

            bool Following() => mySession.IsGroupFollower && leaderSession.Context != null &&
                player.PendingGroupDeath == null && !player.PendingMentalRescue;
            var followerGuard = new TerminalEmulator.InputGuard(() => !Following(), () => Task.FromResult(Following()));

            // A combat or loot prompt can open while an inventory or potion read is in flight.
            // Keep one reader on the follower's stream and never wait for a full reply queue.
            bool ForwardReply(string reply)
            {
                if (!player.IsAwaitingCombatInput || player.CombatInputChannel is not { } channel) return false;
                channel.Writer.TryWrite(reply);
                return true;
            }

            while (Following())
            {
                // Active read from follower's own terminal — message pump is active,
                // so EnqueueMessage broadcasts appear at the prompt
                string? input;
                var previousGuard = term.CurrentInputGuard;
                try
                {
                    term.CurrentInputGuard = followerGuard;
                    input = await term.GetInput("");
                }
                catch (TerminalEmulator.InputClosedException)
                {
                    term.FlushIncomingMessages();
                    break;
                }
                catch (Exception ex)
                {
                    // A follower disconnecting mid-loop throws an IOException (broken pipe /
                    // connection reset). That is a normal disconnect, not a server error, so log
                    // it quietly -- previously it was logged at Error level and paged the
                    // server-monitor Discord on every dropped follower. Real stream errors still
                    // log at Error.
                    bool benignDisconnect = ex is System.IO.IOException
                        || ex is System.Net.Sockets.SocketException
                        || ex.Message.Contains("Broken pipe")
                        || ex.Message.Contains("Connection reset")
                        || ex.Message.Contains("transport connection");
                    if (benignDisconnect)
                        DebugLogger.Instance.LogInfo("DUNGEON", $"[GroupFollowerLoop] Follower disconnected: {ex.Message}");
                    else
                        DebugLogger.Instance.LogError("DUNGEON", $"[GroupFollowerLoop] Follower input stream error: {ex.Message}");
                    break; // disconnect or stream error
                }
                finally
                {
                    term.CurrentInputGuard = previousGuard;
                }

                if (input == null) break; // disconnect
                if (!Following()) break; // The visit may have ended while the read was pending.

                var trimmed = input.Trim();

                // Q = leave group dungeon
                if (trimmed.Equals("Q", StringComparison.OrdinalIgnoreCase))
                    break;

                if (ForwardReply(trimmed)) continue;

                // Slash commands — both chat and game commands
                if (trimmed.StartsWith("/"))
                {
                    bool handled = await ProcessFollowerSlashCommand(trimmed, player, term, leaderDungeon);
                    if (!handled)
                        await MudChatSystem.TryProcessCommand(trimmed, term);
                    continue;
                }

                bool inventory = trimmed == "*" || trimmed.Equals("I", StringComparison.OrdinalIgnoreCase);
                bool potion = trimmed.Equals("P", StringComparison.OrdinalIgnoreCase);
                if (inventory || potion || trimmed is "%" or "=")
                {
                    string? reply = null;
                    try
                    {
                        // Leave the menu when the visit ends, even if nobody presses Enter.
                        term.CurrentInputGuard = followerGuard;
                        if (inventory) reply = await ShowFollowerInventory(player, term);
                        else if (potion) reply = await UseFollowerPotion(player, term);
                        else await ShowFollowerStatus(player, term);
                    }
                    catch (TerminalEmulator.InputClosedException)
                    {
                        term.FlushIncomingMessages();
                        break;
                    }
                    finally
                    {
                        term.CurrentInputGuard = previousGuard;
                    }
                    if (!Following()) break;
                    // Enter dismisses the local menu. Leave the leader's pending
                    // prompt and its original deadline alone until an actual reply.
                    if (!string.IsNullOrWhiteSpace(reply))
                    {
                        if (reply.Trim().Equals("Q", StringComparison.OrdinalIgnoreCase)) break;
                        ForwardReply(reply.Trim());
                    }
                    else if (!player.IsAwaitingCombatInput)
                        RePushRoomToFollower(player, leaderDungeon, group);
                    continue;
                }

                // Invalid input feedback (between combats)
                if (trimmed.Length > 0)
                {
                    term.SetColor("gray");
                    term.WriteLine($"  {Loc.Get("dungeon.follower_unknown_cmd", trimmed)}");
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MUD] [{mySession.Username}] GroupFollowerLoop error: {ex.Message}");
        }
    }

    /// <summary>
    /// Re-push the current room view to a single follower (after they dismiss an overlay like inventory/status).
    /// </summary>
    private static void RePushRoomToFollower(Character follower, DungeonLocation leaderDungeon, DungeonGroup group)
    {
        var room = leaderDungeon.currentFloor?.GetCurrentRoom();
        if (room != null)
        {
            string roomAnsi = leaderDungeon.BuildRoomAnsi(room, group.LeaderUsername, GameConfig.Language);
            PushRoomToSingleFollower(follower, roomAnsi, leaderDungeon.currentPlayer?.DisplayName ?? group.LeaderUsername, GameConfig.Language);
        }
    }

    /// <summary>
    /// v0.65.1: render a live party HP/MP panel -- the leader plus every combat teammate
    /// (grouped players + the leader's NPC/companion/pet allies). Used by the group /party
    /// command so a healer can see who needs healing. `viewer` is tagged "(you)".
    /// </summary>
    private static void RenderPartyStatus(TerminalEmulator term, Character? leader, List<Character>? teammates, Character? viewer)
    {
        if (GameConfig.ScreenReaderMode)
            term.WriteLine(Loc.Get("party.status_header"), "bright_cyan");
        else
            term.WriteLine($"=== {Loc.Get("party.status_header")} ===", "bright_cyan");

        void Row(Character c, bool isLeader)
        {
            int hpPct = c.MaxHP > 0 ? (int)(c.HP * 100 / c.MaxHP) : 0;
            string hpColor = hpPct > 50 ? "green" : hpPct > 25 ? "yellow" : "red";
            term.SetColor("gray");
            term.Write("  ");
            term.SetColor(hpColor);
            term.Write(c.DisplayName);
            string tag = isLeader ? $" {Loc.Get("party.tag_leader")}"
                : (!c.IsGroupedPlayer ? $" {Loc.Get("party.tag_ally")}" : "");
            if (viewer != null && c == viewer) tag += $" {Loc.Get("party.tag_you")}";
            if (c.IsWaiting) tag += $" {Loc.Get("dungeon.wait_tag")}";   // 1.3.8 H: not in the fight
            term.SetColor("darkgray");
            if (!string.IsNullOrEmpty(tag)) term.Write(tag);
            if (!c.IsAlive)
            {
                term.SetColor("red");
                term.WriteLine($"  {Loc.Get("party.member_down")}");
            }
            else
            {
                string mp = c.IsManaClass ? $"  {Loc.Get("dungeon.mp_label")}:{c.Mana}/{c.MaxMana}" : "";
                term.SetColor("gray");
                term.WriteLine($"  {Loc.Get("dungeon.hp_label")}:{c.HP}/{c.MaxHP} ({hpPct}%){mp}");
            }
        }

        if (leader != null) Row(leader, true);
        if (teammates != null)
        {
            List<Character> snap;
            lock (teammates) { snap = new List<Character>(teammates); }
            foreach (var t in snap)
                if (t != null && t != leader) Row(t, false);
        }
    }

    /// <summary>
    /// Process game-specific slash commands for a group follower.
    /// Returns true if the command was handled, false to fall through to MudChatSystem.
    /// </summary>
    private static async Task<bool> ProcessFollowerSlashCommand(string input, Character player, TerminalEmulator term, DungeonLocation leaderDungeon)
    {
        var command = input.Substring(1).ToLower().Trim();
        switch (command)
        {
            case "":
            case "?":
            case "help":
            case "commands":
                if (GameConfig.ScreenReaderMode)
                    term.WriteLine(Loc.Get("dungeon.follower_help_title"), "bright_cyan");
                else
                    term.WriteLine($"═══ {Loc.Get("dungeon.follower_help_title")} ═══", "bright_cyan");
                term.SetColor("white");
                term.WriteLine($"  {Loc.Get("dungeon.follower_help_between")}");
                term.SetColor("yellow");
                term.Write("    I");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.follower_help_inventory")}");
                term.SetColor("yellow");
                term.Write("    P");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.follower_help_potion_any")}");
                term.SetColor("yellow");
                term.Write("    =");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.follower_help_status")}");
                term.SetColor("yellow");
                term.Write("    Q");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.leave_dungeon")}");
                term.SetColor("white");
                term.WriteLine($"  {Loc.Get("dungeon.follower_help_in_combat")}");
                term.SetColor("yellow");
                term.Write("    A");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.follower_help_attack")}");
                term.SetColor("yellow");
                term.Write("    C");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.follower_help_cast")}");
                term.SetColor("yellow");
                term.Write("    D");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("combat.defend")}");
                term.SetColor("yellow");
                term.Write("    I");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.follower_help_potion")}");
                term.SetColor("yellow");
                term.Write("    H");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("dungeon.follower_help_heal")}");
                term.SetColor("yellow");
                term.Write("    R");
                term.SetColor("gray");
                term.WriteLine($"  - {Loc.Get("combat.bbs_retreat")}");
                term.SetColor("yellow");
                term.Write("    1-9");
                term.SetColor("gray");
                term.WriteLine($" - {Loc.Get("dungeon.follower_help_quickbar")}");
                term.SetColor("darkgray");
                term.WriteLine($"  {Loc.Get("dungeon.follower_help_heal_targets")}");
                term.SetColor("white");
                term.WriteLine($"  {Loc.Get("dungeon.follower_slash_commands")}:");
                term.SetColor("gray");
                term.WriteLine("    /party  /stats  /health  /gold  /quests");
                term.WriteLine("    /say  /tell  /who  /help");
                term.WriteLine("");
                return true;

            case "s":
            case "st":
            case "stats":
            case "status":
                term.SetColor("bright_cyan");
                term.WriteLine($"  {player.DisplayName} -- {Loc.Get("dungeon.level_label")} {player.Level} {GameConfig.GetLocalizedRaceName(player.Race)} {player.ClassName}");
                term.SetColor("white");
                term.WriteLine($"  {Loc.Get("dungeon.hp_label")}: {player.HP}/{player.MaxHP}  {Loc.Get("dungeon.mana_label")}: {player.Mana}/{player.MaxMana}  {Loc.Get("dungeon.sta_label")}: {player.CurrentCombatStamina}/{player.Stamina}");
                term.SetColor("gray");
                term.WriteLine($"  {Loc.Get("stats.str")}:{player.Strength} {Loc.Get("stats.def")}:{player.Defense} {Loc.Get("stats.dex")}:{player.Dexterity} {Loc.Get("stats.agi")}:{player.Agility}");
                term.WriteLine($"  {Loc.Get("stats.con")}:{player.Constitution} {Loc.Get("stats.int")}:{player.Intelligence} {Loc.Get("stats.wis")}:{player.Wisdom} {Loc.Get("stats.cha")}:{player.Charisma}");
                term.WriteLine($"  {Loc.Get("dungeon.xp_label")}: {player.Experience:N0}  {Loc.Get("ui.gold")}: {player.Gold:N0}");
                return true;

            case "h":
            case "hp":
            case "health":
                int hpPct = player.MaxHP > 0 ? (int)(player.HP * 100 / player.MaxHP) : 0;
                int mpPct = player.MaxMana > 0 ? (int)(player.Mana * 100 / player.MaxMana) : 0;
                string hpColor = hpPct > 50 ? "green" : hpPct > 25 ? "yellow" : "red";
                term.SetColor(hpColor);
                term.WriteLine($"  {Loc.Get("dungeon.hp_label")}: {player.HP}/{player.MaxHP} ({hpPct}%)");
                term.SetColor("blue");
                term.WriteLine($"  {Loc.Get("dungeon.mp_label")}: {player.Mana}/{player.MaxMana} ({mpPct}%)");
                term.SetColor("yellow");
                term.WriteLine($"  {Loc.Get("dungeon.potions_label")}: {Loc.Get("dungeon.hp_label")}={player.Healing}  {Loc.Get("dungeon.mp_label")}={player.ManaPotions}");
                return true;

            case "g":
            case "gold":
                term.SetColor("yellow");
                term.WriteLine($"  {Loc.Get("dungeon.gold_on_hand")}: {player.Gold:N0}");
                term.SetColor("gray");
                term.WriteLine($"  {Loc.Get("dungeon.bank_balance")}: {player.BankGold:N0}");
                return true;

            case "p":
            case "party":
            case "group":
            {
                // v0.65.1: live party HP panel -- the whole combat party (leader + grouped
                // players + the leader's NPC/companion/pet allies), each with HP/MP, so a
                // healer always knows who needs healing. Reads the leader's live teammates.
                RenderPartyStatus(term, leaderDungeon.currentPlayer, leaderDungeon.teammates, player);
                return true;
            }

            case "q":
            case "quest":
            case "quests":
                var activeQuests = QuestSystem.GetActiveQuestsForPlayer(player.DisplayName);
                if (activeQuests == null || activeQuests.Count == 0)
                {
                    term.SetColor("gray");
                    term.WriteLine($"  {Loc.Get("dungeon.follower_no_quests")}");
                }
                else
                {
                    term.SetColor("bright_cyan");
                    term.WriteLine($"  {Loc.Get("quest_hall.active")} ({activeQuests.Count}):");
                    foreach (var quest in activeQuests.Take(5))
                    {
                        term.SetColor("yellow");
                        term.Write($"    - {quest.GetDisplayTitle()}");
                        term.SetColor("gray");
                        term.WriteLine($" ({quest.GetDifficultyString()})");
                    }
                    if (activeQuests.Count > 5)
                    {
                        term.SetColor("gray");
                        term.WriteLine($"  {Loc.Get("shop.filter_more", activeQuests.Count - 5)}");
                    }
                }
                return true;

            default:
                return false; // Not a game command, let MudChatSystem try
        }
    }

    /// <summary>
    /// Return a reply meant for a turn or loot offer that opened while reading the inventory.
    /// </summary>
    private static async Task<string?> ShowFollowerInventory(Character player, TerminalEmulator term)
    {
        // v1.3.5: an item name ends each list row; a name longer than the rest of the row in this language
        // (a world boss drop in Spanish) is cut with a closing period, so the row fits 79 columns. No English
        // name is that long.
        static string FitRow(string shown, int used)
        {
            int room = UsurperRemake.UI.UIHelper.WrapWidth - used;
            return TextWidth.Width(shown) <= room
                ? shown
                : TextWidth.Truncate(shown, room - 1).TrimEnd() + ".";
        }

        while (!player.IsAwaitingCombatInput && term.CurrentInputGuard?.Expired() != true)
        {
            term.ClearScreen();
            if (GameConfig.ScreenReaderMode)
                term.WriteLine(Loc.Get("inventory.title"), "bright_cyan");
            else
                term.WriteLine($"═══ {Loc.Get("inventory.title")} ═══", "bright_cyan");
            term.WriteLine("");

            // Equipped items
            term.SetColor("white");
            term.WriteLine($"  {Loc.Get("magic_shop.equipped_label")}");
            var slotNames = new (EquipmentSlot slot, string name)[]
            {
                (EquipmentSlot.MainHand, Loc.Get("inn.equip_slot_weapon")),
                (EquipmentSlot.OffHand, Loc.Get("inn.equip_slot_off_hand")),
                (EquipmentSlot.Head, Loc.Get("ui.head")),
                (EquipmentSlot.Body, Loc.Get("ui.body")),
                (EquipmentSlot.Arms, Loc.Get("ui.arms")),
                (EquipmentSlot.Hands, Loc.Get("ui.hands")),
                (EquipmentSlot.Legs, Loc.Get("ui.legs")),
                (EquipmentSlot.Feet, Loc.Get("ui.feet")),
                (EquipmentSlot.Cloak, Loc.Get("ui.cloak")),
                (EquipmentSlot.Waist, Loc.Get("ui.waist")),
                (EquipmentSlot.Neck, Loc.Get("ui.neck")),
                (EquipmentSlot.LFinger, Loc.Get("dungeon.slot_l_ring")),
                (EquipmentSlot.RFinger, Loc.Get("dungeon.slot_r_ring")),
                (EquipmentSlot.Face, Loc.Get("ui.face")),
                (EquipmentSlot.Neck2, Loc.Get("ui.neck_2")),
            };

            var equippedList = new List<(EquipmentSlot slot, string name, Equipment equip)>();
            foreach (var (slot, name) in slotNames)
            {
                var equip = player.GetEquipment(slot);
                if (equip != null)
                    equippedList.Add((slot, name, equip));
            }

            if (equippedList.Count == 0)
            {
                term.SetColor("gray");
                term.WriteLine($"    {Loc.Get("dungeon.follower_nothing_equipped")}");
            }
            else
            {
                // Ten columns as before, wider where a slot name in this language is longer.
                int slotWidth = Math.Max(10, slotNames.Max(s => TextWidth.Width(s.name)) + 1);
                foreach (var (slot, name, equip) in equippedList)
                {
                    term.SetColor("gray");
                    term.Write($"    {TextWidth.PadRight(name, slotWidth)}");
                    term.SetColor("yellow");
                    term.WriteLine(FitRow(ItemNames.Display(equip), 4 + slotWidth));
                }
            }

            // Backpack
            term.WriteLine("");
            term.SetColor("white");
            term.WriteLine($"  {Loc.Get("dungeon.follower_backpack")}");
            // Keep the item that was shown at each number. A group drop can
            // change this pack while the player is deciding.
            var pack = player.Inventory.ToArray();
            if (pack.Length == 0)
            {
                term.SetColor("gray");
                term.WriteLine($"  {Loc.Get("inventory.backpack_empty")}");
            }
            else
            {
                for (int i = 0; i < pack.Length; i++)
                {
                    term.SetColor("gray");
                    string number = $"    {i + 1}. ";
                    term.Write(number);
                    term.SetColor("cyan");
                    term.WriteLine(FitRow(ItemNames.Display(pack[i]), number.Length));
                }
            }

            term.WriteLine("");
            term.SetColor("yellow");
            term.WriteLine($"  {Loc.Get("dungeon.follower_inv_totals", $"{player.Gold:N0}", player.Healing, player.ManaPotions)}");

            // Show equip/unequip options
            bool hasBackpackItems = pack.Length > 0;
            bool hasEquippedItems = equippedList.Count > 0;

            if (hasBackpackItems || hasEquippedItems)
            {
                term.WriteLine("");
                term.SetColor("white");
                if (hasBackpackItems)
                    term.Write($"  [#] {Loc.Get("dungeon.equip_item")}");
                if (hasEquippedItems)
                {
                    if (hasBackpackItems) term.Write("  ");
                    term.Write($"[U] {Loc.Get("dungeon.unequip_label")}");
                }
                term.WriteLine("");
            }

            term.SetColor("gray");
            term.WriteLine($"  [{Loc.Get("dungeon.enter_key")}] {Loc.Get("dungeon.close")}");
            term.Write("  > ");
            var choice = await term.GetInput("");
            if (player.IsAwaitingCombatInput) return choice;
            var trimChoice = choice.Trim();

            if (string.IsNullOrEmpty(trimChoice))
                break;

            // Equip from backpack by number
            if (int.TryParse(trimChoice, out int itemNum) && itemNum >= 1 && itemNum <= pack.Length)
            {
                var item = pack[itemNum - 1];
                if (!player.Inventory.Contains(item))
                {
                    term.WriteLine(Loc.Get("inventory.invalid_item"), "red");
                    continue;
                }
                if (!item.CanUse(player))
                {
                    term.SetColor("red");
                    UsurperRemake.UI.UIHelper.WriteRow(term, Loc.Get("dungeon.cannot_equip_item", ItemNames.Display(item)));
                    await Pacing.Wait(1500);
                    continue;
                }

                // Two drops can have the same name and different powers. Build
                // from this item, just like the regular backpack menu.
                var gear = InventorySystem.PreviewEquipment(item);
                if (gear.Slot == EquipmentSlot.None)
                {
                    UIHelper.WriteRow(term, $"  {Loc.Get("dungeon.follower_cannot_be_equipped", ItemNames.Display(item))}", "red");
                }
                else if (InventorySystem.TryEquipFromPack(player, item, gear, null, out string equipMsg))
                {
                    UIHelper.WriteRow(term, Loc.Get("dungeon.equipped_item_self", ItemNames.Display(gear)), "bright_green");
                    if (!string.IsNullOrEmpty(equipMsg))
                        UIHelper.WriteRow(term, $"  {equipMsg}", "gray");
                }
                else
                {
                    UIHelper.WriteRow(term, $"  {Loc.Get("inventory.cannot_equip", equipMsg)}", "red");
                }
                await Pacing.Wait(1500);
                continue;
            }

            // Unequip
            if (trimChoice.Equals("U", StringComparison.OrdinalIgnoreCase) && hasEquippedItems)
            {
                term.SetColor("white");
                term.WriteLine($"  {Loc.Get("dungeon.follower_choose_unequip")}");
                for (int i = 0; i < equippedList.Count; i++)
                {
                    term.SetColor("gray");
                    string number = $"    {i + 1}. ", slotLabel = $"{equippedList[i].name}: ";
                    term.Write(number);
                    term.SetColor("yellow");
                    term.Write(slotLabel);
                    term.SetColor("cyan");
                    term.WriteLine(FitRow(ItemNames.Display(equippedList[i].equip), TextWidth.Width(number) + TextWidth.Width(slotLabel)));
                }
                term.SetColor("gray");
                term.Write($"  {Loc.Get("dungeon.follower_unequip_prompt")}");
                var unequipChoice = await term.GetInput("");
                if (player.IsAwaitingCombatInput) return unequipChoice;
                if (int.TryParse(unequipChoice.Trim(), out int slotNum) &&
                    slotNum >= 1 && slotNum <= equippedList.Count)
                {
                    var (uSlot, _, uEquip) = equippedList[slotNum - 1];
                    // The leader can resolve a drop while this prompt is open.
                    if (!ReferenceEquals(player.GetEquipment(uSlot), uEquip))
                    {
                        term.WriteLine(Loc.Get("inventory.invalid_item"), "red");
                        continue;
                    }
                    if (player.IsInventoryFull)
                    {
                        UIHelper.WriteRow(term, Loc.Get("party_inv.player_inventory_full"), "red");
                        continue;
                    }
                    var unequipped = player.UnequipSlot(uSlot);
                    if (unequipped != null)
                    {
                        var legacyItem = player.ConvertEquipmentToLegacyItem(unequipped);
                        player.Inventory.Add(legacyItem);
                        player.RecalculateStats();

                        term.SetColor("bright_yellow");
                        UsurperRemake.UI.UIHelper.WriteRow(term, $"  {Loc.Get("dungeon.follower_unequipped", ItemNames.Display(unequipped))}");
                    }
                    else
                    {
                        term.SetColor("red");
                        term.WriteLine($"  {Loc.Get("dungeon.follower_cannot_unequip")}");
                    }
                    await Pacing.Wait(1000);
                }
                continue;
            }
        }
        return null;
    }

    /// <summary>
    /// Use a healing or mana potion for a group follower.
    /// If player has both types, prompts for choice; otherwise auto-uses the available type.
    /// </summary>
    private static async Task<string?> UseFollowerPotion(Character player, TerminalEmulator term)
    {
        term.WriteLine("");
        bool hasHealPots = player.Healing > 0 && player.HP < player.MaxHP;
        bool hasManaPots = player.ManaPotions > 0 && player.Mana < player.MaxMana;

        if (!hasHealPots && !hasManaPots)
        {
            if (player.Healing <= 0 && player.ManaPotions <= 0)
            {
                term.SetColor("red");
                term.WriteLine($"  {Loc.Get("dungeon.follower_no_potions")}");
            }
            else
            {
                term.SetColor("green");
                term.WriteLine($"  {Loc.Get("dungeon.follower_hp_mana_full")}");
            }
            await Pacing.Wait(1500);
            return null;
        }

        bool useMana = false;
        if (hasHealPots && hasManaPots)
        {
            term.SetColor("white");
            term.WriteLine($"  {Loc.Get("dungeon.follower_potion_choice", player.Healing, player.ManaPotions)}");
            term.SetColor("gray");
            term.Write($"  {Loc.Get("dungeon.choose")}");
            var choice = await term.GetInput("");
            if (player.IsAwaitingCombatInput) return choice;
            useMana = choice.Trim().Equals("M", StringComparison.OrdinalIgnoreCase);
        }
        else if (hasManaPots)
        {
            useMana = true;
        }

        if (useMana)
        {
            long oldMana = player.Mana;
            int manaAmount = 20 + player.Level * 3 + Random.Shared.Next(5, 21);
            player.Mana = Math.Min(player.MaxMana, player.Mana + manaAmount);
            long actualMana = player.Mana - oldMana;
            player.ManaPotions--;

            term.SetColor("bright_blue");
            term.WriteLine($"  {Loc.Get("combat.drink_mana_potion", $"{actualMana:N0}")}");
            term.SetColor("cyan");
            term.WriteLine($"  {Loc.Get("dungeon.follower_mana_line", player.Mana, player.MaxMana, player.ManaPotions)}");
        }
        else
        {
            long oldHP = player.HP;
            int healAmount = (int)PotionBonus.BaseHeal(player, Random.Shared, 31); // 1.2.8: at least 20% of MaxHP
            healAmount = (int)DifficultySystem.ApplyHealingMultiplier(healAmount); // 1.3.2: the difficulty multiplier, before the owner bonuses
            healAmount = (int)PotionBonus.ApplyOwnerBonuses(player, healAmount); // v1.1.11: the follower's own Infirmary
            player.HP = Math.Min(player.MaxHP, player.HP + healAmount);
            long actualHeal = player.HP - oldHP;
            player.Healing--;
            player.Statistics.RecordPotionUsed(actualHeal);

            term.SetColor("bright_green");
            term.WriteLine(Loc.Get("dungeon.follower_drink_potion", actualHeal));
            term.SetColor("cyan");
            term.WriteLine($"  {Loc.Get("dungeon.hp_label")}: {player.HP}/{player.MaxHP}    {Loc.Get("dungeon.potions_label")}: {player.Healing}/{player.MaxPotions}");
        }
        await Pacing.Wait(1500);
        return null;
    }

    /// <summary>
    /// Show a follower's character status on their terminal.
    /// </summary>
    private static async Task ShowFollowerStatus(Character player, TerminalEmulator term)
    {
        term.ClearScreen();
        if (GameConfig.ScreenReaderMode)
            term.WriteLine(Loc.Get("dungeon.character_status_header"), "bright_cyan");
        else
            term.WriteLine($"\u2550\u2550\u2550 {Loc.Get("dungeon.character_status_header")} \u2550\u2550\u2550", "bright_cyan");
        term.WriteLine("");

        term.SetColor("white");
        term.WriteLine($"  {player.DisplayName}");
        term.SetColor("gray");
        term.WriteLine($"  {Loc.Get("dungeon.level_label")} {player.Level} {GameConfig.GetLocalizedRaceName(player.Race)} {player.ClassName}");
        term.WriteLine("");

        // HP bar
        int hpPct = player.MaxHP > 0 ? (int)(player.HP * 20 / player.MaxHP) : 0;
        hpPct = Math.Clamp(hpPct, 0, 20);
        string hpBar = new string('#', hpPct) + new string('.', 20 - hpPct);
        term.SetColor("white");
        term.Write($"  {Loc.Get("dungeon.hp_label")}:   ");
        term.SetColor("red");
        term.Write($"[{hpBar}]");
        term.SetColor("white");
        term.WriteLine($" {player.HP}/{player.MaxHP}");

        // MP bar
        int mpPct = player.MaxMana > 0 ? (int)(player.Mana * 20 / player.MaxMana) : 0;
        mpPct = Math.Clamp(mpPct, 0, 20);
        string mpBar = new string('#', mpPct) + new string('.', 20 - mpPct);
        term.Write($"  {Loc.Get("dungeon.mana_label")}: ");
        term.SetColor("blue");
        term.Write($"[{mpBar}]");
        term.SetColor("white");
        term.WriteLine($" {player.Mana}/{player.MaxMana}");

        // Stamina bar
        int stPct = player.MaxCombatStamina > 0 ? (int)(player.CurrentCombatStamina * 20 / player.MaxCombatStamina) : 0;
        stPct = Math.Clamp(stPct, 0, 20);
        string stBar = new string('#', stPct) + new string('.', 20 - stPct);
        term.Write($"  {Loc.Get("dungeon.sta_label")}: ");
        term.SetColor("green");
        term.Write($"[{stBar}]");
        term.SetColor("white");
        term.WriteLine($" {player.CurrentCombatStamina}/{player.MaxCombatStamina}");

        term.WriteLine("");
        term.SetColor("gray");
        term.WriteLine($"  {Loc.Get("stats.str")}: {player.Strength,-5} {Loc.Get("stats.def")}: {player.Defence,-5} {Loc.Get("stats.dex")}: {player.Dexterity,-5} {Loc.Get("stats.agi")}: {player.Agility}");
        term.WriteLine($"  {Loc.Get("stats.con")}: {player.Constitution,-5} {Loc.Get("stats.int")}: {player.Intelligence,-5} {Loc.Get("stats.wis")}: {player.Wisdom,-5} {Loc.Get("stats.cha")}: {player.Charisma}");
        term.WriteLine("");
        term.SetColor("yellow");
        term.WriteLine($"  {Loc.Get("ui.gold")}: {player.Gold:N0}    {Loc.Get("dungeon.xp_label")}: {player.Experience:N0}");
        term.SetColor("green");
        term.WriteLine($"  {Loc.Get("dungeon.potions_label")}: {player.Healing}/{player.MaxPotions}");
        term.WriteLine("");
        await term.PressAnyKey();
    }

    /// <summary>
    /// Clean up when a group follower exits the dungeon (voluntarily, disconnect, or group disband).
    /// </summary>
    /// <summary>
    /// v1.2 (design item B): a grouped follower who died is removed from the leader's fight by
    /// CombatEngine, but the dungeon roster only loses them when their own session exits its
    /// follower loop, which needs a keypress. Drop them here so the next fight does not list them.
    /// </summary>
    private void DropFallenGroupedPlayers()
    {
        lock (teammates)
        {
            teammates.RemoveAll(t => t.IsGroupedPlayer && !t.IsAlive);
        }
    }

    private void CleanupGroupFollower(
        Character player, TerminalEmulator term,
        PlayerSession mySession, PlayerSession leaderSession,
        DungeonLocation? leaderDungeon)
    {
        // Remove from leader's teammates
        if (leaderDungeon != null)
        {
            lock (leaderDungeon.teammates)
            {
                leaderDungeon.teammates.Remove(player);
            }
        }

        // End this visit before waking any outstanding combat or loot read.
        var channel = player.CombatInputChannel;
        lock (player.FollowerFightLock)
        {
            player.FinishFollowerFight();
            player.RemoteTerminal = null;
        }
        player.GroupPlayerUsername = null;
        player.CombatInputChannel = null;
        player.IsAwaitingCombatInput = false;
        term.SetFollowerPrompt(null);
        channel?.Writer.TryComplete();
        mySession.IsGroupFollower = false;
        mySession.GroupLeaderSession = null;

        // Notify leader (follower left the dungeon, not necessarily the group)
        // 1.2.3: in the leader's language (this runs in the follower's session).
        string leaderLang = leaderSession.Context?.Language ?? "en";
        leaderSession.EnqueueMessage(WrapBroadcast(player.PendingGroupDeath != null
            ? $"\u001b[1;31m  {Loc.GetIn(leaderLang, "group.follower_left_dead", player.DisplayName)}\u001b[0m"
            : $"\u001b[1;33m  {Loc.GetIn(leaderLang, "dungeon.grp_member_left", player.DisplayName)}\u001b[0m"));
    }

    /// <summary>
    /// Clean up group state when the leader exits the dungeon.
    /// Returns followers to town but keeps the group intact for regrouping.
    /// </summary>
    private void CleanupGroupDungeonOnLeaderExit(Character player)
    {
        var ctx = SessionContext.Current;
        if (ctx == null) return;

        var group = GroupSystem.Instance?.GetGroupFor(ctx.Username);
        if (group == null || !group.IsLeader(ctx.Username)) return;

        if (group.IsInDungeon)
        {
            // Snapshot grouped followers before removing from teammates
            List<Character> groupedFollowers;
            lock (teammates)
            {
                groupedFollowers = teammates.Where(t => t.IsGroupedPlayer).ToList();
                teammates.RemoveAll(t => t.IsGroupedPlayer);
            }

            group.IsInDungeon = false;

            // Signal each follower to exit the dungeon (breaks their GroupFollowerLoop)
            // but do NOT disband the group — they stay grouped for regrouping later
            foreach (var follower in groupedFollowers)
            {
                var followerSession = GroupSystem.GetSession(follower.GroupPlayerUsername ?? "");
                if (followerSession != null)
                {
                    followerSession.IsGroupFollower = false; // breaks the while loop
                    followerSession.EnqueueMessage(
                        $"\u001b[1;33m  {Loc.GetIn(followerSession.Context?.Language ?? "en", "dungeon.grp_leader_left")}\u001b[0m");
                }
            }

            // Notify group (including non-dungeon members)
            GroupSystem.Instance?.NotifyGroup(group, FollowerMessage(lang =>
                $"\u001b[1;33m  {Loc.GetIn(lang, "dungeon.grp_run_over", player.DisplayName)}\u001b[0m"),
                excludeUsername: ctx.Username);
        }
    }

    #endregion
}

/// <summary>
/// Dungeon terrain types affecting encounters
/// </summary>
public enum DungeonTerrain
{
    Underground,
    Mountains, 
    Desert,
    Forest,
    Caves
} 
