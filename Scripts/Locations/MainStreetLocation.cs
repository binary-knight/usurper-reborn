using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using UsurperRemake.BBS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// Main Street location - central hub of the game
/// Based on Pascal main_menu procedure from GAMEC.PAS
/// </summary>
public partial class MainStreetLocation : BaseLocation
{
    public MainStreetLocation() : base(
        GameLocation.MainStreet,
        "Main Street",
        "You are standing on the main street of town. The bustling center of all activity."
    ) { }
    
    protected override void SetupLocation()
    {
        // Pascal-compatible exits from ONLINE.PAS onloc_mainstreet case
        PossibleExits = new List<GameLocation>
        {
            GameLocation.TheInn,       // loc1
            GameLocation.Church,       // loc2  
            GameLocation.Darkness,     // loc3
            GameLocation.Master,       // loc4
            GameLocation.MagicShop,    // loc5
            GameLocation.Dungeons,     // loc6
            GameLocation.WeaponShop,   // loc7
            GameLocation.ArmorShop,    // loc8
            GameLocation.Bank,         // loc9
            GameLocation.AuctionHouse,  // loc10
            GameLocation.DarkAlley,    // loc11
            GameLocation.ReportRoom,   // loc12
            GameLocation.Healer,       // loc13
            GameLocation.AnchorRoad,   // loc14
            GameLocation.Home,         // loc15
            GameLocation.TeamCorner    // loc16
        };
        
        // Location actions based on Pascal main menu
        LocationActions = new List<string>
        {
            "Status",              // (S)tatus
            "Good Deeds",          // (G)ood Deeds
            "Wilderness",          // (E)xplore the Wilderness
            "News",                // (N)ews
            "World Events",        // ($) World Events
            "List Characters",     // (L)ist Characters
            "Fame",                // (F)ame
            // "Relations",        // Removed — redundant with Status screen
            "Inventory"            // (*) Inventory
        };
    }
    /// <summary>
    /// Returns the menu disclosure tier based on player level.
    /// Tier 1 (Level 1-2): Core combat loop only
    /// Tier 2 (Level 3-4): Town services added
    /// Tier 3 (Level 5+): Full menu
    /// </summary>
    private int GetMenuTier()
    {
        if (currentPlayer == null) return 3;
        if (currentPlayer.Level >= GameConfig.MenuTier3Level) return 3;
        if (currentPlayer.Level >= GameConfig.MenuTier2Level) return 2;
        return 1;
    }

    private void ShowTierUnlockAnnouncement()
    {
        if (!UseClassicLayout) // v1.1.14: the districts notice and the switch-to-classic tip are for the districts only
        {
            string? notice = TakeDistrictsNotice(currentPlayer); // v1.1.13: once, for a character that knew the old menu
            if (notice != null) terminal.WriteLine(notice, "bright_cyan");
            string? tip = TakeClassicLayoutTip(currentPlayer, notice != null);
            if (tip != null) terminal.WriteLine(tip, "cyan");
        }
        foreach (string line in TakeTierUnlockAnnouncement(currentPlayer))
            terminal.WriteLine(line, "bright_green");
        terminal.SetColor("white");
    }

    protected override string[]? GetAmbientMessages() => new[]
    {
        Loc.Get("main_street.ambient_merchant"),
        Loc.Get("main_street.ambient_crowd"),
        Loc.Get("main_street.ambient_bell"),
        Loc.Get("main_street.ambient_cart"),
        Loc.Get("main_street.ambient_bread"),
        Loc.Get("main_street.ambient_dog"),
        Loc.Get("main_street.ambient_guards"),
    };

    protected override void DisplayLocation()
    {
        terminal.ClearScreen();

        // v1.0 release prep (B1a): funnel milestone 3 of 5 -- the player
        // reached Main Street (survived auth + character creation). Session-
        // gated so this fires one DB write per session at most; the table's
        // UNIQUE constraint dedups across sessions. Online-only.
        var funnelCtx = UsurperRemake.Server.SessionContext.Current;
        if (funnelCtx != null && !funnelCtx.OnboardingTownRecorded
            && UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            funnelCtx.OnboardingTownRecorded = true;
            try
            {
                (SaveSystem.Instance?.Backend as UsurperRemake.Systems.SqlSaveBackend)?.RecordOnboardingEvent(
                    funnelCtx.Username ?? "", "reached_town", funnelCtx.ConnectionType);
            }
            catch { /* telemetry is decoration */ }
        }

        if (IsBBSSession)
        {
            ShowTierUnlockAnnouncement(); // v1.1.13: above the BBS screen
            DisplayLocationBBS();
            return;
        }

        // (Electron ticker: EmitElectronEvents below carries the next-step string; JS render deferred.)

        // Phase 2: Electron mode short-circuits to the graphical Main Street
        // renderer. EmitElectronEvents fires location/stats/menu/npcs events
        // that the JS side maps to the town dock + status pane. Skip the
        // entire text body to keep it from bleeding underneath. State
        // mutations that need to fire on every location entry regardless of
        // mode (Aldric quest completion gold + achievement) are preserved
        // here without the text rendering — graphical client gets a
        // narration event instead via Phase 6 dialogue work, for now the
        // reward fires silently.
        if (GameConfig.ElectronMode)
        {
            EmitElectronEvents();

            // Aldric quest state mutations — preserve gold + achievement reward
            // without the text body. Graphical narration deferred to Phase 6.
            if (currentPlayer.HintsShown.Contains("aldric_quest_active")
                && currentPlayer.HintsShown.Contains("quest_scout_enter_dungeon")
                && currentPlayer.HintsShown.Contains("quest_scout_kill_monster")
                && currentPlayer.HintsShown.Contains("quest_scout_find_treasure")
                && !currentPlayer.HintsShown.Contains("quest_scout_return"))
            {
                currentPlayer.HintsShown.Add("quest_scout_return");
                currentPlayer.HintsShown.Remove("aldric_quest_active");
                currentPlayer.Gold += 500;
                AchievementSystem.TryUnlock(currentPlayer, "first_steps");
            }
            return;
        }

        // ASCII art header (simplified version)
        WriteBoxHeader(Loc.Get("main_street.header"), "bright_blue");
        terminal.WriteLine("");

        // Online status bar (only in online mode)
        if (DoorMode.IsOnlineMode && OnlineStateManager.Instance != null)
        {
            int onlineCount = OnlineStateManager.Instance.CachedOnlinePlayerCount;
            terminal.SetColor("darkgray");
            terminal.Write($" {Loc.Get("main_street.players_online")}: ");
            terminal.SetColor("bright_green");
            terminal.Write($"{onlineCount}");
            terminal.SetColor("darkgray");
            terminal.Write("  |  ");
            WriteSlashCommand("/say");
            terminal.SetColor("darkgray");
            terminal.Write($" {Loc.Get("main_street.to_chat")}  |  ");
            WriteSlashCommand("/who");
            terminal.SetColor("darkgray");
            terminal.WriteLine($" {Loc.Get("main_street.for_player_list")}");
        }

        // Location description with time/weather
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("main_street.desc_standing", GetTownName()));
        terminal.WriteLine(Loc.Get("main_street.desc_air", GetTimeOfDay(), GetWeather()));
        terminal.WriteLine("");

        // Show NPCs in location
        ShowNPCsInLocation();

        // v1.1.13: one line naming places a tier rise just opened
        ShowTierUnlockAnnouncement();

        // Main Street menu (Pascal-style layout)
        ShowMainStreetMenu();

        // Check for level eligibility message
        ShowLevelEligibilityMessage();

        // Status line
        ShowStatusLine();
        if (UseClassicLayout) base.ShowQuickCommandBar(); // v1.1.14: the classic screen kept the quick command bar

        // Electron emit was hoisted to the top of this method (Phase 2 — see comment there).

        // Captain Aldric's Mission — quest completion when returning with all objectives done
        if (currentPlayer.HintsShown.Contains("aldric_quest_active")
            && currentPlayer.HintsShown.Contains("quest_scout_enter_dungeon")
            && currentPlayer.HintsShown.Contains("quest_scout_kill_monster")
            && currentPlayer.HintsShown.Contains("quest_scout_find_treasure")
            && !currentPlayer.HintsShown.Contains("quest_scout_return"))
        {
            currentPlayer.HintsShown.Add("quest_scout_return");
            currentPlayer.HintsShown.Remove("aldric_quest_active");

            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_approach")}");
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_made_it")}");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_scouts")}");
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_review")}");
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_good_work")}");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_handle")}");
            terminal.WriteLine("");
            terminal.SetColor("bright_green");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.quest_complete")}");
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.reward_gold", 500)}");
            currentPlayer.Gold += 500;
            terminal.SetColor("white");
            terminal.WriteLine("");

            AchievementSystem.TryUnlock(currentPlayer, "first_steps");
        }

        // Show dungeon guidance for brand-new players, or generic navigation hint otherwise
        if (currentPlayer.Level == 1 && currentPlayer.MKills == 0)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.Write("  >>> ");
            terminal.SetColor("bright_white");
            terminal.Write(Loc.Get("main_street.new_adventurer_prefix"));
            terminal.SetColor("bright_yellow");
            terminal.Write(Loc.Get("main_street.new_adventurer_key"));
            terminal.SetColor("bright_white");
            terminal.Write(Loc.Get("main_street.new_adventurer_suffix"));
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(" <<<");
            terminal.SetColor("white");
        }
        else
        {
            HintSystem.Instance.TryShowHint(HintSystem.HINT_MAIN_STREET_NAVIGATION, terminal, currentPlayer.HintsShown);
        }

        // Show low HP hint if player is below 25% health
        // v1.0.5: at most one newly shown hint per render. Each box is eight lines; a
        // first return from the dungeon at low HP with loot could otherwise stack four
        // boxes and push the menu off a 24-row screen. The rest fire on later visits.
        bool hintShown = false;
        if (currentPlayer.HP < currentPlayer.MaxHP * 0.25)
        {
            hintShown = HintSystem.Instance.TryShowHint(HintSystem.HINT_LOW_HP, terminal, currentPlayer);
        }

        // v1.0.5: three hints that were defined and localized when the hint system shipped but
        // never had a trigger. The level-up nudge only matters with auto-level off (on by
        // default); the inventory nudge fires the first time the player carries anything; the
        // save hint is single-player only (online autosaves and has no quit-to-save flow).
        if (!hintShown && !currentPlayer.AutoLevelUp && currentPlayer.Level < GameConfig.MaxLevel
            && currentPlayer.Experience >= GameConfig.GetExperienceForLevel(currentPlayer.Level + 1))
        {
            hintShown = HintSystem.Instance.TryShowHint(HintSystem.HINT_FIRST_LEVEL_UP, terminal, currentPlayer);
        }
        if (!hintShown && currentPlayer.Inventory.Count > 0)
        {
            hintShown = HintSystem.Instance.TryShowHint(HintSystem.HINT_INVENTORY, terminal, currentPlayer.HintsShown);
        }
        if (!hintShown && !DoorMode.IsOnlineMode && currentPlayer.MKills > 0)
        {
            hintShown = HintSystem.Instance.TryShowHint(HintSystem.HINT_SAVE_GAME, terminal, currentPlayer.HintsShown);
        }

        // Show mana/spells hint if player's class has spells but none learned yet
        // Exclude Mystic Shaman — they use mana for abilities, not spells, and can't learn spells at the Magic Shop
        if (!hintShown && currentPlayer.MaxMana > 0 && currentPlayer.Class != CharacterClass.MysticShaman
            && SpellSystem.GetAvailableSpells(currentPlayer).Count == 0)
        {
            hintShown = HintSystem.Instance.TryShowHint(HintSystem.HINT_MANA_SPELLS, terminal, currentPlayer);
        }

        // Show quest system hint for early players who have started fighting
        if (!hintShown && currentPlayer.Level <= 3 && currentPlayer.Statistics.TotalMonstersKilled >= 1)
        {
            HintSystem.Instance.TryShowHint(HintSystem.HINT_QUEST_SYSTEM, terminal, currentPlayer);
        }

        // NPC story notification — hint about NPCs with available story content (v0.49.3)
        string? npcNotification = null;
        if (currentPlayer.Level >= 3)
        {
            npcNotification = TownNPCStorySystem.Instance?.GetNextNotification(currentPlayer);
            if (npcNotification != null)
            {
                terminal.SetColor("cyan");
                terminal.WriteLine(npcNotification);
                terminal.SetColor("white");
            }
        }

        // Street micro-events — show real NPC activity from world simulation (v0.49.6)
        if (npcNotification == null)
        {
            var microEvent = GenerateStreetMicroEvent();
            if (microEvent != null)
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"  {microEvent}");
                terminal.SetColor("white");
            }
        }

        ShowNextStepTicker();

        // Companion teasers — one-time early sightings before recruitment level (v0.49.6)
        if (currentPlayer.Level >= 4 && CompanionSystem.Instance != null
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Vex)?.IsRecruited ?? true)
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Vex)?.IsDead ?? true)
            && !currentPlayer.HintsShown.Contains(HintSystem.HINT_COMPANION_VEX_TEASER))
        {
            currentPlayer.HintsShown.Add(HintSystem.HINT_COMPANION_VEX_TEASER);
            terminal.SetColor("dark_yellow");
            terminal.WriteLine(Loc.Get("main_street.vex_teaser1"));
            terminal.WriteLine(Loc.Get("main_street.vex_teaser2"));
            terminal.SetColor("white");
        }
        else if (currentPlayer.Level >= 5 && CompanionSystem.Instance != null
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Lyris)?.IsRecruited ?? true)
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Lyris)?.IsDead ?? true)
            && !currentPlayer.HintsShown.Contains(HintSystem.HINT_COMPANION_LYRIS_TEASER))
        {
            currentPlayer.HintsShown.Add(HintSystem.HINT_COMPANION_LYRIS_TEASER);
            terminal.SetColor("dark_yellow");
            terminal.WriteLine(Loc.Get("main_street.lyris_teaser1"));
            terminal.WriteLine(Loc.Get("main_street.lyris_teaser2"));
            terminal.SetColor("white");
        }

        // God Slayer buff reminder
        if (currentPlayer.HasGodSlayerBuff)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("main_street.god_slayer_buff", currentPlayer.GodSlayerCombats));
            terminal.SetColor("white");
        }
    }

    /// <summary>
    /// Compact Main Street display for BBS 80x25 terminals.
    /// Fits header, description, NPCs, menu, status, and prompt within 25 rows.
    /// </summary>
    /// <summary>
    /// v1.0 / Journal Slice 2 + v0.65.4 parity: the next-step ticker. /journal is pull-based -- a new
    /// player doesn't know it exists. This one line pushes the journal's NEXT STEP onto the first
    /// screen every player sees, on both the visual AND BBS/compact paths (it used to live only in the
    /// visual body, past the BBS early return). Suppressed for the default "go delve" rung so veterans
    /// with nothing pending see nothing. Zero DB cost: pure in-memory ladder.
    /// </summary>
    private void ShowNextStepTicker()
    {
        try
        {
            var tickerStep = UsurperRemake.Systems.JournalSystem.GetNextStep(currentPlayer);
            if (tickerStep.LocKey != "journal.next_delve"
                && tickerStep.LocKey != "journal.next_delve_resume")
            {
                terminal.SetColor("bright_yellow");
                tickerStep.WriteTicker(terminal, currentPlayer);
                terminal.SetColor("white");
            }
        }
        catch { /* ticker is decoration; never break Main Street */ }
    }

    private void DisplayLocationBBS()
    {
        // Line 1: Header
        if (IsScreenReader)
        {
            terminal.WriteLine(Loc.Get("main_street.bbs_main_street"), "bright_white");
        }
        else
        {
            terminal.SetColor("bright_blue");
            terminal.Write("╔════════════════════════════════ ");
            terminal.SetColor("bright_white");
            terminal.Write(Loc.Get("main_street.bbs_main_street"));
            terminal.SetColor("bright_blue");
            terminal.WriteLine(" ════════════════════════════════╗");
        }

        // Line 2: Description (one line)
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("main_street.bbs_desc", GetTimeOfDay(), GetTownName(), GetWeather()));

        // Line 3: NPCs (compressed to one line)
        var liveNPCs = GetLiveNPCsAtLocation();
        if (liveNPCs.Count > 0)
        {
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("main_street.you_notice"));
            terminal.SetColor("cyan");
            var names = liveNPCs.Take(2).Select(n => n.Name2).ToList();
            terminal.Write(string.Join(", ", names));
            if (liveNPCs.Count > 2)
            {
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("main_street.and_others", liveNPCs.Count - 2, liveNPCs.Count - 2 == 1 ? "" : "s"));
            }
            terminal.WriteLine("");
        }

        // v0.65.4: next-step ticker parity -- BBS/compact players got no onboarding guidance because
        // every hint lived in the visual body past the early return. Now they see it too.
        ShowNextStepTicker();

        // Line 4: blank
        terminal.WriteLine("");

        // Captain Aldric's Mission — quest completion (BBS path)
        if (currentPlayer.HintsShown.Contains("aldric_quest_active")
            && currentPlayer.HintsShown.Contains("quest_scout_enter_dungeon")
            && currentPlayer.HintsShown.Contains("quest_scout_kill_monster")
            && currentPlayer.HintsShown.Contains("quest_scout_find_treasure")
            && !currentPlayer.HintsShown.Contains("quest_scout_return"))
        {
            currentPlayer.HintsShown.Add("quest_scout_return");
            currentPlayer.HintsShown.Remove("aldric_quest_active");

            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_approach")}");
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.completion_bbs")}");
            terminal.SetColor("bright_green");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.quest_complete")}");
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("aldric_quest.reward_gold", 500)}");
            currentPlayer.Gold += 500;
            terminal.WriteLine("");

            AchievementSystem.TryUnlock(currentPlayer, "first_steps");
        }

        // v1.1.13: the district menu (one per line for a screen reader)
        if (UseClassicLayout)
        {
            WriteClassicLayoutBBSMenu(); // v1.1.14: the classic rows
        }
        else
        {
            var streetLines = MainStreetLines(CurrentStreetView(), OnlinePlayerCount());
            if (IsScreenReader) WriteStreetMenuPlain(streetLines);
            else WriteStreetMenuCompact(streetLines);
        }
        EmitWebMenu(); // 2.0: Client.Menu, web client only

        // Blank line
        terminal.WriteLine("");

        // Training points reminder (level-ups are now automatic)
        if (currentPlayer.TrainingPoints > 0)
        {
            terminal.SetColor("bright_yellow");
            terminal.Write(" >>> ");
            terminal.SetColor("bright_green");
            terminal.Write(Loc.Get("main_street.training_points", currentPlayer.TrainingPoints));
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(" <<<");
        }

        // New player dungeon guidance (Level 1 with zero kills)
        if (currentPlayer.Level == 1 && currentPlayer.MKills == 0)
        {
            terminal.SetColor("bright_yellow");
            terminal.Write(" >>> ");
            terminal.SetColor("bright_white");
            terminal.Write(Loc.Get("main_street.new_adventurer_prefix"));
            terminal.SetColor("bright_yellow");
            terminal.Write(Loc.Get("main_street.new_adventurer_key"));
            terminal.SetColor("bright_white");
            terminal.Write(Loc.Get("main_street.new_adventurer_suffix"));
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(" <<<");
        }

        // Line 14: Status line (compact)
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("main_street.status_hp"));
        float hpPct = currentPlayer.MaxHP > 0 ? (float)currentPlayer.HP / currentPlayer.MaxHP : 0;
        terminal.SetColor(hpPct > 0.5f ? "bright_green" : hpPct > 0.25f ? "yellow" : "bright_red");
        terminal.Write($"{currentPlayer.HP}/{currentPlayer.MaxHP}");
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("main_street.status_gold"));
        terminal.SetColor("yellow");
        terminal.Write($"{currentPlayer.Gold:N0}");
        if (currentPlayer.MaxMana > 0)
        {
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("main_street.status_mana"));
            terminal.SetColor("blue");
            terminal.Write($"{currentPlayer.Mana}/{currentPlayer.MaxMana}");
        }
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("main_street.status_lv"));
        terminal.SetColor("cyan");
        terminal.Write($"{currentPlayer.Level}");
        if (currentPlayer.Level < GameConfig.MaxLevel)
        {
            long curXP = currentPlayer.Experience;
            long nextXP = GameConfig.GetExperienceForLevel(currentPlayer.Level + 1);
            long prevXP = GameConfig.GetExperienceForLevel(currentPlayer.Level);
            long xpInto = curXP - prevXP;
            long xpNeed = nextXP - prevXP;
            int pct = xpNeed > 0 ? (int)((xpInto * 100) / xpNeed) : 0;
            pct = Math.Clamp(pct, 0, 100);
            terminal.SetColor("gray");
            terminal.Write($"({pct}%)");
        }
        terminal.WriteLine("");

        if (UseClassicLayout) WriteClassicLayoutBBSQuickCommands(liveNPCs.Count); // v1.1.14: classic line 15

        // Line 16: Bottom border
        if (!IsScreenReader)
        {
            terminal.SetColor("bright_blue");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
        }

        // Electron graphical client — emit structured game state
        EmitElectronEvents();
    }

    /// <summary>v1.2.5: a slash command as typed (never translated), in the command colour.</summary>
    private void WriteSlashCommand(string command)
    {
        terminal.SetColor("cyan");
        terminal.Write(command);
    }

    /// <summary>v1.2.5: a slash command help row; the command as typed, then its argument words and description.</summary>
    internal static string SlashHelpRow(string command, string args, string desc) =>
        $"  {(args.Length > 0 ? command + " " + args : command)} - {desc}";

    /// <summary>
    /// v1.2.5: an achievement row's " - description" after the given columns; words that would pass column 79
    /// continue on the next rows, indented 7.
    /// </summary>
    private void WriteAchievementTail(int used, string text)
    {
        var rows = WrapWords(text, 79 - used - 3, 79 - 7);
        terminal.WriteLine($" - {rows[0]}");
        foreach (var row in rows.Skip(1))
            terminal.WriteLine($"{new string(' ', 7)}{row}");
    }

    /// <summary>v1.2.5: words in rows: the first at most firstWidth wide, the others at most width.</summary>
    internal static List<string> WrapWords(string text, int firstWidth, int width)
    {
        var rows = new List<string>();
        string line = "";
        int avail = Math.Max(10, firstWidth);
        foreach (var word in (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && next.Length > avail)
            {
                rows.Add(line);
                line = word;
                avail = width;
            }
            else line = next;
        }
        rows.Add(line);
        return rows;
    }

    /// <summary>v1.2.5: the one-letter sex tag of the citizen list in the player's language.</summary>
    internal static string SexTag(CharacterSex sex) => Loc.Get(sex == CharacterSex.Male ? "main_street.sex_male" : "main_street.sex_female");

    /// <summary>v1.2.5: an achievement category name in the player's language; null is All.</summary>
    internal static string AchievementCategoryLabel(AchievementCategory? category) =>
        Loc.Get("main_street.achieve_cat_" + (category?.ToString().ToLowerInvariant() ?? "all"));

    /// <summary>
    /// v1.2.5: a citizen list row: marker, name (18 or longer), sex, level, class (10 or longer) and the tail
    /// (hit points, place or R.I.P.). A tail that would pass column 79 goes on the next row, indented.
    /// </summary>
    internal static List<string> CitizenRows(string marker, string name, string sex, int level, string className, string tail)
    {
        string head = $"  {marker} {CellWhole(name, 18)} {sex} {Loc.Get("main_street.citizen_lv", level)} {CellWhole(className, 10)}";
        if (TextWidth.Width(head) + 1 + TextWidth.Width(tail) <= 79)
            return new List<string> { $"{head} {tail}" };
        return new List<string> { head.TrimEnd(), $"{new string(' ', 6)}{tail}" };
    }

    /// <summary>
    /// Emit structured JSON events for the Electron graphical client
    /// </summary>
    private void EmitElectronEvents()
    {
        if (!GameConfig.ElectronMode) return;

        // Location
        // The client picks the Main Street scene by this English name (electron-client/src/game-ui.js sceneMap,
        // _setLocation, _applyScene), so it is an id and stays English.
        ElectronBridge.EmitLocation("Main Street",
            Loc.Get("main_street.desc_standing", GetTownName()),
            GetTimeOfDay());

        // Player stats
        bool isManaClass = currentPlayer.IsManaClass;
        ElectronBridge.EmitStats(
            currentPlayer.HP, currentPlayer.MaxHP,
            isManaClass ? currentPlayer.Mana : 0,
            isManaClass ? currentPlayer.MaxMana : 0,
            isManaClass ? 0 : currentPlayer.Stamina,
            isManaClass ? 0 : currentPlayer.BaseStamina,
            currentPlayer.Gold, currentPlayer.Level,
            currentPlayer.ClassName, currentPlayer.Race.ToString(),
            currentPlayer.DisplayName);

        // Menu items
        int tier = currentPlayer.Level <= 2 ? 1 : currentPlayer.Level <= 4 ? 2 : 3;
        var menuItems = new List<ElectronBridge.MenuItemData>
        {
            new() { Key = "D", Label = Loc.Get("menu.action.dungeon"), Category = "explore", Icon = "dungeon" },
        };
        if (tier >= 2)
        {
            menuItems.Add(new() { Key = "I", Label = Loc.Get("menu.action.inn"), Category = "services", Icon = "inn" });
            menuItems.Add(new() { Key = "W", Label = Loc.Get("menu.action.weapon_shop"), Category = "services", Icon = "weapons" });
            menuItems.Add(new() { Key = "A", Label = Loc.Get("menu.action.armor_shop"), Category = "services", Icon = "armor" });
            menuItems.Add(new() { Key = "M", Label = Loc.Get("menu.action.magic_shop"), Category = "services", Icon = "magic" });
            menuItems.Add(new() { Key = "B", Label = Loc.Get("menu.action.bank"), Category = "services", Icon = "bank" });
            menuItems.Add(new() { Key = "1", Label = Loc.Get("menu.action.healer"), Category = "services", Icon = "healer" });
            menuItems.Add(new() { Key = "T", Label = Loc.Get("menu.action.temple"), Category = "services", Icon = "temple" });
        }
        if (tier >= 3)
        {
            menuItems.Add(new() { Key = "E", Label = Loc.Get("location.name.Wilderness"), Category = "explore", Icon = "wilderness" });
            menuItems.Add(new() { Key = ">", Label = Loc.Get("menu.action.settlement"), Category = "explore", Icon = "outskirts" });
            menuItems.Add(new() { Key = "U", Label = Loc.Get("menu.action.music_shop"), Category = "services", Icon = "music" });
            menuItems.Add(new() { Key = "V", Label = Loc.Get("menu.action.level_master"), Category = "progress", Icon = "training" });
            menuItems.Add(new() { Key = "2", Label = Loc.Get("menu.action.quest_hall"), Category = "progress", Icon = "quests" });
            menuItems.Add(new() { Key = "H", Label = Loc.Get("menu.action.home"), Category = "progress", Icon = "home" });
        }
        menuItems.Add(new() { Key = "S", Label = Loc.Get("menu.action.status"), Category = "info", Icon = "status" });
        menuItems.Add(new() { Key = "Q", Label = Loc.Get("menu.action.quit_game"), Category = "info", Icon = "quit" });
        ElectronBridge.EmitMenu(menuItems);

        // NPCs present
        var liveNPCs = GetLiveNPCsAtLocation();
        var npcData = new List<ElectronBridge.NPCPresenceData>();
        foreach (var npc in liveNPCs.Take(10))
        {
            npcData.Add(new ElectronBridge.NPCPresenceData
            {
                Name = npc.Name2 ?? npc.Name1,
                Activity = GetNPCActivity(npc),
                Class = npc.Class.ToString(),
                Level = npc.Level
            });
        }
        ElectronBridge.EmitNPCList(npcData);
    }

    private string GetNPCActivity(NPC npc)
    {
        return Loc.Get("main_street.npc_activity_default");
    }

    /// <summary>
    /// Shows a message if the player is eligible for a level raise
    /// </summary>
    private void ShowLevelEligibilityMessage()
    {
        if (currentPlayer.Level >= GameConfig.MaxLevel)
            return;

        long experienceNeeded = GameConfig.GetExperienceForLevel(currentPlayer.Level + 1);

        if (currentPlayer.Experience >= experienceNeeded)
        {
            terminal.WriteLine("");
            if (IsScreenReader)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("main_street.level_eligible_sr"));
            }
            else
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗");
                terminal.SetColor("bright_green");
                terminal.WriteLine($"║{CellRight(Loc.Get("main_street.level_eligible"), 78)}║");
                terminal.SetColor("bright_yellow");
                terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
            }
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Show the Main Street menu - routes to appropriate style based on accessibility settings
    /// </summary>
    private void ShowMainStreetMenu()
    {
        if (UseClassicLayout) // v1.1.14: the classic layout, by preference
        {
            if (currentPlayer.ScreenReaderMode) ShowClassicLayoutScreenReaderMenu();
            else ShowClassicLayoutMenu();
            EmitWebMenu(); // 2.0: Client.Menu, web client only
            return;
        }
        if (currentPlayer.ScreenReaderMode)
        {
            ShowScreenReaderMenu();
        }
        else
        {
            ShowClassicMenu();
        }
        EmitWebMenu(); // 2.0: Client.Menu, web client only
    }

    /// <summary>
    /// v1.1.13: the visual Main Street menu: direct places, districts and hubs, then Settings, Help, Quit.
    /// Only unlocked places and districts are drawn, and only drawn keys work.
    /// </summary>
    private void ShowClassicMenu()
    {
        WriteStreetMenuGrid(MainStreetLines(CurrentStreetView(), OnlinePlayerCount()));
        terminal.SetColor("white");
        terminal.WriteLine("");
    }

    /// <summary>
    /// Show simplified menu for screen readers - plain text, one option per line
    /// </summary>
    private void ShowScreenReaderMenu()
    {
        WriteStreetMenuPlain(MainStreetLines(CurrentStreetView(), OnlinePlayerCount()));
    }

    protected override async Task<bool> ProcessChoice(string choice)
    {
        if (UseClassicLayout) return await ProcessClassicChoice(choice); // v1.1.14: the classic keys, by preference

        if (string.IsNullOrWhiteSpace(choice))
            return false;

        var upperChoice = choice.ToUpper().Trim();

        // v1.1.13: ? is Main Street's own help (where each place is); /help still lists the quick commands
        if (upperChoice == "?")
        {
            await ShowHelp();
            return false;
        }

        // Global quick commands: slash commands, * inventory, 0/TALK, ~/PREFS, % status, ! bug report
        var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
        if (handled) return shouldExit;

        // v1.1.13: a key works only when this screen draws it (locked places and old keys do nothing)
        var line = MainStreetLines(CurrentStreetView(), OnlinePlayerCount()).FirstOrDefault(l => l.Key == upperChoice);
        if (line?.Entry != null) return await VisitPlace(line.Entry.Place);
        if (line?.District != null) return await EnterDistrict(line.District);
        if (line?.Key == "Q") return await QuitGame();

        switch (upperChoice)
        {
            // v0.60.6 security removal: bare-word "SETTINGS" / "CONFIG" aliases
            // removed per security report. Both opened ShowSettingsMenu, which
            // exposes ALL-PLAYERS save management: Load Different Save, Delete
            // Save Files, Force Daily Reset, Change Daily Cycle Mode. In MUD /
            // online mode any non-admin user could delete the admin's save file
            // through this path. The visible [~] hotkey routes to the safe
            // per-player ShowPreferencesMenu in BaseLocation (combat speed,
            // auto-heal, intimate scenes, etc.) which is the only thing players
            // ever needed from "settings". ShowSettingsMenu now also has a
            // defense-in-depth guard so even direct callers can't reach the
            // save-management UI in any door / online / MUD mode.

            case "MAIL":
            case "CTRL+M":
            case "!M":
                await ShowMail();
                return false;

            // Dev menu removed in v0.53.7 — use admin console instead
            case "DEV":
            case "CHEATER":
            case "DEVMENU":
                terminal.WriteLine(Loc.Get("main_street.dev_menu_removed"), "gray");
                return false;

            default:
                terminal.WriteLine(Loc.Get("main_street.invalid_choice"), "red");
                await Pacing.Wait(1500);
                return false;
        }
    }
    
    // Main Street specific action implementations
    private async Task ShowGoodDeeds()
    {
        terminal.ClearScreen();
        terminal.SetColor("bright_white");
        terminal.WriteLine(Loc.Get("main_street.good_deeds_title"));
        terminal.WriteLine(Loc.Get("main_street.good_deeds_divider"));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("main_street.your_chivalry", currentPlayer.Chivalry));
        terminal.WriteLine(Loc.Get("main_street.deeds_left", currentPlayer.ChivNr));
        terminal.WriteLine("");
        
        if (currentPlayer.ChivNr > 0)
        {
            terminal.WriteLine(Loc.Get("main_street.available_deeds"));
            terminal.WriteLine(Loc.Get("main_street.deed_give_gold", AlmsCost(currentPlayer).ToString("N0")));
            terminal.WriteLine(Loc.Get("main_street.deed_help_temple"));
            terminal.WriteLine(Loc.Get("main_street.deed_orphanage"));
            terminal.WriteLine("");
            
            var choice = await terminal.GetInput(Loc.Get("main_street.deed_prompt"));
            await ProcessGoodDeed(choice);
        }
        else
        {
            terminal.WriteLine(Loc.Get("main_street.deed_done_today"), "yellow");
        }
        
        await terminal.PressAnyKey();
    }
    
    
    private async Task NavigateToTeamCorner()
    {
        terminal.WriteLine(Loc.Get("main_street.nav_team_corner"), "yellow");
        await Pacing.Wait(1000);
        
        // Navigate to TeamCornerLocation
        await NavigateToLocation(GameLocation.TeamCorner);
    }
    
    private async Task ShowFame()
    {
        // Get all characters (player + NPCs) and rank them
        var npcs = NPCSpawnSystem.Instance.ActiveNPCs;

        // If no NPCs, try to initialize them
        if (npcs == null || npcs.Count == 0)
        {
            await NPCSpawnSystem.Instance.InitializeClassicNPCs();
            npcs = NPCSpawnSystem.Instance.ActiveNPCs;
        }

        // Build a list of all characters for ranking (now includes location)
        var allCharacters = new List<(string Name, int Level, string Class, long Experience, string Location, bool IsPlayer, bool IsAlive)>();

        // Add player. Arena tier titles flow through NobleTitle, so what shows up
        // here is whichever title the player picked in Preferences > Title.
        string playerFameName = !string.IsNullOrEmpty(currentPlayer.NobleTitle)
            ? $"{currentPlayer.NobleTitle} {currentPlayer.DisplayName}"
            : currentPlayer.DisplayName;
        allCharacters.Add((playerFameName, currentPlayer.Level, GameConfig.GetLocalizedClassName(currentPlayer.Class), currentPlayer.Experience, Loc.Get("location.name.MainStreet"), true, currentPlayer.IsAlive));

        // Add other online players from the database
        if (UsurperRemake.Systems.OnlineStateManager.IsActive)
        {
            try
            {
                var onlinePlayers = await UsurperRemake.Systems.OnlineStateManager.Instance!.GetAllPlayerSummaries();
                foreach (var op in onlinePlayers)
                {
                    // Skip current player (already added above)
                    if (op.DisplayName.Equals(currentPlayer.DisplayName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string className = GameConfig.GetLocalizedClassName(op.ClassId);
                    string onlineTag = op.IsOnline ? Loc.Get("main_street.online_tag") : "";
                    // NobleTitle is the single source of truth for title display -- arena
                    // tiers, knighthood, and meta-progression titles all live here.
                    string fameDisplayName = !string.IsNullOrEmpty(op.NobleTitle)
                        ? $"{op.NobleTitle} {op.DisplayName}"
                        : op.DisplayName;
                    allCharacters.Add((fameDisplayName, op.Level, className, op.Experience, onlineTag, false, true));
                }
            }
            catch { /* If DB query fails, just show NPCs */ }
        }

        // Add NPCs
        if (npcs != null)
        {
            foreach (var npc in npcs)
            {
                string location = string.IsNullOrEmpty(npc.CurrentLocation) ? "???" : npc.CurrentLocation;
                allCharacters.Add((npc.Name, npc.Level, GameConfig.GetLocalizedClassName(npc.Class), npc.Experience, location, false, npc.IsAlive));
            }
        }

        // Sort by level (desc), then experience (desc), then name
        var ranked = allCharacters
            .Where(c => c.IsAlive)
            .OrderByDescending(c => c.Level)
            .ThenByDescending(c => c.Experience)
            .ThenBy(c => c.Name)
            .ToList();

        // Find player's rank
        int playerRank = ranked.FindIndex(c => c.IsPlayer) + 1;
        if (playerRank == 0) playerRank = ranked.Count + 1; // Player is dead

        int currentPage = 0;
        int itemsPerPage = 15;
        int totalPages = Math.Max(1, (ranked.Count + itemsPerPage - 1) / itemsPerPage);

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("main_street.hall_fame"), "bright_yellow");
            if (!IsScreenReader)
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("main_street.fame_subtitle"));
            }
            terminal.WriteLine("");

            // Show player's rank
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("main_street.fame_your_rank", playerRank, ranked.Count, currentPlayer.DisplayName, currentPlayer.Level));
            terminal.WriteLine("");

            // Column headers (adjusted for location)
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Cell(Loc.Get("main_street.fame_rank"), 5)} {Cell(Loc.Get("main_street.fame_name"), 18)} {CellRight(Loc.Get("main_street.fame_lv"), 3)} {Cell(Loc.Get("main_street.fame_class"), 10)} {Cell(Loc.Get("main_street.fame_location"), 12)} {CellRight(Loc.Get("main_street.fame_experience"), 10)}");
            WriteDivider(64);

            // Display current page
            int startIdx = currentPage * itemsPerPage;
            int endIdx = Math.Min(startIdx + itemsPerPage, ranked.Count);

            for (int i = startIdx; i < endIdx; i++)
            {
                var entry = ranked[i];
                int rank = i + 1;

                // Color coding
                string color;
                if (entry.IsPlayer)
                    color = "bright_green";
                else if (rank <= 3)
                    color = rank == 1 ? "bright_yellow" : (rank == 2 ? "white" : "yellow");
                else if (entry.Level > currentPlayer.Level)
                    color = "bright_red";
                else
                    color = "gray";

                terminal.SetColor(color);

                string rankStr = rank <= 3 ? $"#{rank}" : $"{rank}.";
                string marker = entry.IsPlayer ? "*" : " ";
                terminal.WriteLine($"  {Cell(rankStr, 5)}{marker}{Cell(TextWidth.Truncate(entry.Name, 17), 17)} {CellRight(entry.Level.ToString(), 3)} {Cell(TextWidth.Truncate(entry.Class, 10), 10)} {Cell(TextWidth.Truncate(entry.Location, 12), 12)} {CellRight(entry.Experience.ToString("N0"), 10)}");
            }

            terminal.WriteLine("");
            if (!IsScreenReader)
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
            }
            terminal.WriteLine("");

            // Navigation
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("main_street.fame_page", currentPage + 1, totalPages));
            var options = new List<string>();
            if (currentPage > 0) options.Add(Loc.Get("main_street.nav_prev"));
            if (currentPage < totalPages - 1) options.Add(Loc.Get("main_street.nav_next"));
            options.Add(Loc.Get("main_street.nav_return"));
            terminal.WriteLine($"  {string.Join("  ", options)}");

            string input = (await terminal.GetKeyInput()).ToUpperInvariant();

            if (input == "P" && currentPage > 0)
                currentPage--;
            else if (input == "N" && currentPage < totalPages - 1)
                currentPage++;
            else if (input == "R" || input == "Q" || input == "ESCAPE")
                break;
        }
    }
    
    private async Task ListCharacters()
    {
        // Get NPCs from the spawn system
        var npcs = NPCSpawnSystem.Instance.ActiveNPCs;

        // Debug: If no NPCs, try to initialize them
        if (npcs == null || npcs.Count == 0)
        {
            // GD.Print("[ListCharacters] No NPCs found, attempting to initialize...");
            await NPCSpawnSystem.Instance.InitializeClassicNPCs();
            npcs = NPCSpawnSystem.Instance.ActiveNPCs;
            // GD.Print($"[ListCharacters] After init: {npcs?.Count ?? 0} NPCs");
        }

        var aliveNPCs = npcs?.Where(n => n.IsAlive).OrderByDescending(n => n.Level).ThenBy(n => n.Name).ToList() ?? new List<NPC>();
        var deadNPCs = npcs?.Where(n => !n.IsAlive && !n.IsDowned).OrderByDescending(n => n.Level).ThenBy(n => n.Name).ToList() ?? new List<NPC>();

        int currentPage = 0;
        int itemsPerPage = 18;
        int totalAlivePages = (aliveNPCs.Count + itemsPerPage - 1) / itemsPerPage;
        int totalDeadPages = (deadNPCs.Count + itemsPerPage - 1) / itemsPerPage;
        bool viewingDead = false;

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("main_street.citizens"), "bright_cyan");
            terminal.WriteLine("");

            // Always show player first
            WriteSectionHeader(Loc.Get("main_street.section_players"), "bright_green");
            terminal.SetColor("yellow");
            string playerSex = SexTag(currentPlayer.Sex);
            // NobleTitle drives title display in the citizen list.
            string citizenName = !string.IsNullOrEmpty(currentPlayer.NobleTitle)
                ? $"{currentPlayer.NobleTitle} {currentPlayer.DisplayName}"
                : currentPlayer.DisplayName;
            foreach (var row in CitizenRows("*", citizenName, playerSex, currentPlayer.Level, GameConfig.GetLocalizedClassName(currentPlayer.Class),
                         $"{Loc.Get("main_street.citizen_hp", currentPlayer.HP, currentPlayer.MaxHP)} {Loc.Get("main_street.citizens_you_tag")}"))
                terminal.WriteLine(row);
            terminal.WriteLine("");

            if (!viewingDead)
            {
                // Show alive NPCs
                int totalPages = Math.Max(1, totalAlivePages);
                WriteSectionHeader(Loc.Get("main_street.citizens_adventurers", aliveNPCs.Count, currentPage + 1, totalPages), "bright_green");

                if (aliveNPCs.Count > 0)
                {
                    int startIdx = currentPage * itemsPerPage;
                    int endIdx = Math.Min(startIdx + itemsPerPage, aliveNPCs.Count);

                    for (int i = startIdx; i < endIdx; i++)
                    {
                        var npc = aliveNPCs[i];
                        // Color based on level relative to player
                        string color = npc.Level > currentPlayer.Level + 5 ? "bright_red" :
                                       npc.Level > currentPlayer.Level ? "yellow" :
                                       npc.Level > currentPlayer.Level - 5 ? "white" : "gray";

                        terminal.SetColor(color);
                        string classStr = GameConfig.GetLocalizedClassName(npc.Class);
                        string locationStr = string.IsNullOrEmpty(npc.CurrentLocation) ? "???" : npc.CurrentLocation;
                        foreach (var row in CitizenRows("-", npc.Name, SexTag(npc.Sex), npc.Level, classStr, $"@ {locationStr}"))
                            terminal.WriteLine(row);
                    }
                }
                else
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine($"  {Loc.Get("main_street.citizens_no_adventurers")}");
                }
            }
            else
            {
                // Show dead NPCs
                int totalPages = Math.Max(1, totalDeadPages);
                WriteSectionHeader(Loc.Get("main_street.citizens_fallen", deadNPCs.Count, currentPage + 1, totalPages), "dark_gray");

                if (deadNPCs.Count > 0)
                {
                    int startIdx = currentPage * itemsPerPage;
                    int endIdx = Math.Min(startIdx + itemsPerPage, deadNPCs.Count);

                    for (int i = startIdx; i < endIdx; i++)
                    {
                        var npc = deadNPCs[i];
                        terminal.SetColor("dark_gray");
                        string deathMarker = IsScreenReader ? Loc.Get("main_street.citizen_dead") : "†";
                        foreach (var row in CitizenRows(deathMarker, npc.Name, SexTag(npc.Sex), npc.Level, GameConfig.GetLocalizedClassName(npc.Class),
                                     $"- {Loc.Get("main_street.rip")}"))
                            terminal.WriteLine(row);
                    }
                }
                else
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine($"  {Loc.Get("main_street.citizens_no_fallen")}");
                }
            }

            terminal.WriteLine("");
            if (!IsScreenReader)
            {
                terminal.SetColor("bright_cyan");
                terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
            }
            terminal.WriteLine("");

            // Navigation options
            terminal.SetColor("cyan");
            var options = new List<string>();
            int maxPages = viewingDead ? totalDeadPages : totalAlivePages;
            if (currentPage > 0) options.Add(Loc.Get("main_street.nav_prev"));
            if (currentPage < maxPages - 1) options.Add(Loc.Get("main_street.nav_next"));
            if (!viewingDead && deadNPCs.Count > 0) options.Add(Loc.Get("main_street.nav_dead"));
            if (viewingDead) options.Add(Loc.Get("main_street.nav_alive"));
            options.Add(Loc.Get("main_street.nav_return"));

            terminal.WriteLine($"  {string.Join("  ", options)}");
            terminal.WriteLine("");

            string input = (await terminal.GetKeyInput()).ToUpperInvariant();

            if (input == "P" && currentPage > 0)
            {
                currentPage--;
            }
            else if (input == "N" && currentPage < maxPages - 1)
            {
                currentPage++;
            }
            else if (input == "D" && !viewingDead && deadNPCs.Count > 0)
            {
                viewingDead = true;
                currentPage = 0;
            }
            else if (input == "A" && viewingDead)
            {
                viewingDead = false;
                currentPage = 0;
            }
            else if (input == "R" || input == "Q" || input == "ESCAPE")
            {
                break;
            }
        }
    }
    
    /// <summary>
    /// Display comprehensive player statistics
    /// </summary>
    private async Task ShowStatistics()
    {
        var stats = currentPlayer.Statistics;
        stats.UpdateSessionTime(); // Ensure current session is counted

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("main_street.statistics"), "bright_cyan");
        terminal.WriteLine("");
        string L(string key, int width) => UIHelper.Cell(Loc.Get(key), width);
        string V(object value, int width, string? format = null) =>
            UIHelper.CellRight(format is null ? value?.ToString() ?? "" :
                string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0:" + format + "}", value), width);

        // Combat Stats
        WriteSectionHeader(Loc.Get("main_street.section_combat"), "bright_red");
        terminal.SetColor("white");
        terminal.WriteLine($"  {L("main_street.stat_monsters_slain", 21)} {V(stats.TotalMonstersKilled, 10, "N0")}     {L("main_street.stat_bosses_killed", 17)} {V(stats.TotalBossesKilled, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_unique_monsters", 21)} {V(stats.TotalUniquesKilled, 10, "N0")}     {L("main_street.stat_combat_win_rate", 17)} {V($"{stats.GetCombatWinRate():F1}%", 7)}");
        terminal.WriteLine($"  {L("main_street.stat_combats_won", 21)} {V(stats.TotalCombatsWon, 10, "N0")}     {L("main_street.stat_combats_lost", 17)} {V(stats.TotalCombatsLost, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_times_fled", 21)} {V(stats.TotalCombatsFled, 10, "N0")}     {L("main_street.stat_player_kills", 18)}{V(stats.TotalPlayerKills, 7, "N0")}");
        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  {L("main_street.stat_damage_dealt", 21)} {V(stats.TotalDamageDealt, 10, "N0")}     {L("main_street.stat_damage_taken", 17)} {V(stats.TotalDamageTaken, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_highest_hit", 21)} {V(stats.HighestSingleHit, 10, "N0")}     {L("main_street.stat_critical_hits", 17)} {V(stats.TotalCriticalHits, 8, "N0")}");
        terminal.WriteLine("");

        // Economic Stats
        WriteSectionHeader(Loc.Get("main_street.section_economy"), "bright_green");
        terminal.SetColor("white");
        terminal.WriteLine($"  {L("main_street.stat_gold_earned", 21)} {V(stats.TotalGoldEarned, 10, "N0")}     {L("main_street.stat_gold_monsters", 18)}{V(stats.TotalGoldFromMonsters, 7, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_gold_spent", 21)} {V(stats.TotalGoldSpent, 10, "N0")}     {L("main_street.stat_peak_gold", 17)} {V(stats.HighestGoldHeld, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_items_bought", 21)} {V(stats.TotalItemsBought, 10, "N0")}     {L("main_street.stat_items_sold", 17)} {V(stats.TotalItemsSold, 8, "N0")}");
        terminal.WriteLine("");

        // Experience Stats
        WriteSectionHeader(Loc.Get("main_street.section_experience"), "bright_magenta");
        terminal.SetColor("white");
        terminal.WriteLine($"  {L("main_street.stat_xp_earned", 21)} {V(stats.TotalExperienceEarned, 10, "N0")}     {L("main_street.stat_level_ups", 17)} {V(stats.TotalLevelUps, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_highest_level", 21)} {V(stats.HighestLevelReached, 10)}     {L("main_street.stat_current_level", 17)} {V(currentPlayer.Level, 8)}");
        terminal.WriteLine("");

        // Exploration Stats
        WriteSectionHeader(Loc.Get("main_street.section_exploration"), "bright_blue");
        terminal.SetColor("white");
        terminal.WriteLine($"  {L("main_street.stat_deepest_dungeon", 21)} {V(stats.DeepestDungeonLevel, 10)}     {L("main_street.stat_floors_explored", 17)} {V(stats.TotalDungeonFloorsCovered, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_chests_opened", 21)} {V(stats.TotalChestsOpened, 10, "N0")}     {L("main_street.stat_secrets_found", 17)} {V(stats.TotalSecretsFound, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_traps_triggered", 21)} {V(stats.TotalTrapsTriggered, 10, "N0")}     {L("main_street.stat_traps_disarmed", 17)} {V(stats.TotalTrapsDisarmed, 8, "N0")}");
        terminal.WriteLine("");

        // Survival Stats
        WriteSectionHeader(Loc.Get("main_street.section_survival"), "yellow");
        terminal.SetColor("white");
        terminal.WriteLine($"  {L("main_street.stat_deaths_monster", 21)} {V(stats.TotalMonsterDeaths, 10, "N0")}     {L("main_street.stat_deaths_pvp", 17)} {V(stats.TotalPlayerDeaths, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_potions_used", 21)} {V(stats.TotalHealingPotionsUsed, 10, "N0")}     {L("main_street.stat_health_restored", 17)} {V(stats.TotalHealthRestored, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_resurrections", 21)} {V(stats.TotalTimesResurrected, 10, "N0")}     {L("main_street.stat_diseases_cured", 17)} {V(stats.TotalDiseasesCured, 8, "N0")}");
        terminal.WriteLine("");

        // Time Stats
        WriteSectionHeader(Loc.Get("main_street.section_time"), "gray");
        terminal.SetColor("white");
        terminal.WriteLine($"  {L("main_street.stat_play_time", 21)} {V(stats.GetFormattedPlayTime(), 10)}     {L("main_street.stat_sessions", 17)} {V(stats.TotalSessionsPlayed, 8, "N0")}");
        terminal.WriteLine($"  {L("main_street.stat_created", 21)} {V(GameConfig.FormatDate(stats.CharacterCreated, currentPlayer.DateFormatPreference), 10)}     {L("main_street.stat_current_streak", 17)} {V(stats.CurrentStreak, 8)} {Loc.Get("main_street.stat_days")}");
        terminal.WriteLine($"  {L("main_street.stat_longest_streak", 21)} {V(stats.LongestStreak, 10)} {Loc.Get("main_street.stat_days")}");
        terminal.WriteLine("");

        // Difficulty indicator (v0.65.7: localized mode name).
        // Single-player only: online is always Normal, so the line is noise there.
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            terminal.SetColor(DifficultySystem.GetColor(currentPlayer.Difficulty));
            terminal.WriteLine(Loc.Get("main_street.stat_difficulty", DifficultySystem.GetLocalizedName(currentPlayer.Difficulty)));
            terminal.WriteLine("");
        }

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("ui.press_enter"));
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Display player achievements
    /// </summary>
    private async Task ShowAchievements()
    {
        // Initialize if needed
        AchievementSystem.Initialize();

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("main_street.achievements"), "bright_yellow");

        var achievements = currentPlayer.Achievements;
        int totalAchievements = AchievementSystem.TotalAchievements;
        int unlocked = achievements.UnlockedCount;

        // Summary line
        terminal.SetColor("white");
        terminal.WriteLine($"  {Loc.Get("main_street.achieve_unlocked", unlocked, totalAchievements, achievements.CompletionPercentage)}");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine($"  {Loc.Get("main_street.achieve_points", achievements.TotalPoints)}");
        terminal.WriteLine("");

        // Category selection
        if (IsScreenReader)
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("main_street.achieve_categories_label"));
            terminal.WriteLine(Loc.Get("main_street.achieve_combat"));
            terminal.WriteLine(Loc.Get("main_street.achieve_progression"));
            terminal.WriteLine(Loc.Get("main_street.achieve_economy"));
            terminal.WriteLine(Loc.Get("main_street.achieve_exploration"));
            terminal.WriteLine(Loc.Get("main_street.achieve_social"));
            terminal.WriteLine(Loc.Get("main_street.achieve_challenge"));
            terminal.WriteLine(Loc.Get("main_street.achieve_secret"));
            terminal.WriteLine(Loc.Get("main_street.achieve_all"));
        }
        else
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("main_street.achieve_categories_visual"));
            terminal.WriteLine(Loc.Get("main_street.achieve_categories_visual2"));
        }
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        var input = await terminal.GetInput(Loc.Get("main_street.achieve_select_prompt"));
        input = input.Trim().ToUpper();

        AchievementCategory? selectedCategory = input switch
        {
            "1" => AchievementCategory.Combat,
            "2" => AchievementCategory.Progression,
            "3" => AchievementCategory.Economy,
            "4" => AchievementCategory.Exploration,
            "5" => AchievementCategory.Social,
            "6" => AchievementCategory.Challenge,
            "7" => AchievementCategory.Secret,
            _ => null
        };

        // Display achievements
        terminal.ClearScreen();
        string categoryName = AchievementCategoryLabel(selectedCategory);
        string achievementsHeader = Loc.Get("main_street.achieve_header", categoryName).ToUpper();
        WriteBoxHeader(achievementsHeader, "bright_yellow");
        terminal.WriteLine("");

        var achievementsToShow = selectedCategory.HasValue
            ? AchievementSystem.GetByCategory(selectedCategory.Value)
            : AchievementSystem.GetAllAchievements();

        int displayCount = 0;
        foreach (var achievement in achievementsToShow.OrderBy(a => a.Tier).ThenBy(a => a.LocName()))
        {
            bool isUnlocked = achievements.IsUnlocked(achievement.Id);

            // Show tier symbol and name
            string tierSymbol = achievement.GetTierSymbol();
            terminal.SetColor(achievement.GetTierColor());
            terminal.Write($" {tierSymbol} ");

            if (isUnlocked)
            {
                terminal.SetColor("bright_green");
                terminal.Write("+ ");
                terminal.SetColor("white");
                terminal.Write(achievement.LocName());
                terminal.SetColor("gray");
                WriteAchievementTail(2 + tierSymbol.Length + 2 + achievement.LocName().Length, achievement.LocDescription());

                // Show unlock date
                var unlockDate = achievements.GetUnlockDate(achievement.Id);
                if (unlockDate.HasValue)
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine(Loc.Get("main_street.achieve_unlocked_date", GameConfig.FormatDate(unlockDate.Value, currentPlayer.DateFormatPreference), achievement.PointValue));
                }
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.Write("[ ] ");

                if (achievement.IsSecret)
                {
                    terminal.SetColor("gray");
                    terminal.Write("???");
                    terminal.SetColor("darkgray");
                    WriteAchievementTail(2 + tierSymbol.Length + 4 + 3, achievement.LocSecretHint());
                }
                else
                {
                    terminal.SetColor("gray");
                    terminal.Write(achievement.LocName());
                    terminal.SetColor("darkgray");
                    WriteAchievementTail(2 + tierSymbol.Length + 4 + achievement.LocName().Length, achievement.LocDescription());
                }
            }

            displayCount++;

            // Pagination
            if (displayCount > 0 && displayCount % 15 == 0)
            {
                terminal.WriteLine("");
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("main_street.achieve_more_prompt"));
                var key = await terminal.GetKeyInput();
                if (key?.ToUpper() == "Q") return;
                terminal.ClearScreen();
                WriteBoxHeader(achievementsHeader, "bright_yellow");
                terminal.WriteLine("");
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("ui.press_enter"));
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Attack another character in the current location
    /// </summary>
    private async Task AttackSomeone()
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("main_street.attack"), "bright_red");
        terminal.WriteLine("");

        // Get NPCs in the area
        var allNPCs = NPCSpawnSystem.Instance.ActiveNPCs ?? new List<NPC>();
        var npcsInArea = allNPCs
            .Where(n => n.IsAlive &&
                       (n.CurrentLocation?.Equals("Main Street", StringComparison.OrdinalIgnoreCase) == true ||
                        n.CurrentLocation?.Equals("MainStreet", StringComparison.OrdinalIgnoreCase) == true))
            .Take(10)
            .ToList();

        // Add some random targets if no NPCs found
        if (npcsInArea.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("main_street.attack_no_targets")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("main_street.attack_who_question")}");
        terminal.WriteLine("");

        terminal.SetColor("white");
        for (int i = 0; i < npcsInArea.Count; i++)
        {
            var npc = npcsInArea[i];
            terminal.SetColor("cyan");
            terminal.Write($"  [{i + 1}] ");
            terminal.SetColor("white");
            terminal.Write($"{npc.Name}");
            terminal.SetColor("gray");
            terminal.WriteLine($" - {Loc.Get("main_street.attack_npc_info", npc.Level, GameConfig.GetLocalizedClassName(npc.Class))}");
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("main_street.attack_cancel")}");
        terminal.WriteLine("");

        string choice = await terminal.GetInput(Loc.Get("main_street.attack_prompt"));

        if (int.TryParse(choice, out int targetIndex) && targetIndex >= 1 && targetIndex <= npcsInArea.Count)
        {
            var target = npcsInArea[targetIndex - 1];

            terminal.SetColor("red");
            terminal.WriteLine($"\n  {Loc.Get("main_street.attack_approach", target.Name)}");
            await Pacing.Wait(1000);

            // Warn about consequences
            terminal.SetColor("yellow");
            terminal.WriteLine($"\n  {Loc.Get("main_street.attack_warning")}");
            terminal.WriteLine($"  {Loc.Get("main_street.attack_confirm")}");

            if (await terminal.AskYesNoKeyAsync())
            {
                // Attack!
                var encounterResult = await StreetEncounterSystem.Instance.AttackCharacter(
                    currentPlayer, target, terminal);

                // Increase darkness for unprovoked attack — v0.57.12: paired movement
                AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 15, isGood: false, "main_street.unprovoked_attack");

                if (encounterResult.Victory)
                {
                    terminal.SetColor("green");
                    terminal.WriteLine($"\n  {Loc.Get("main_street.attack_victory", target.Name)}");
                    currentPlayer.PKills++;
                }
                else
                {
                    terminal.SetColor("red");
                    terminal.WriteLine($"\n  {Loc.Get("main_street.attack_defeat", target.Name)}");
                    currentPlayer.PDefeats++;
                    encounterResult.ReturnToTempleIfNeeded();
                }
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"\n  {Loc.Get("main_street.attack_cancel_decision")}");
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"\n  {Loc.Get("main_street.attack_change_mind")}");
        }

        await Pacing.Wait(1500);
    }

    private async Task<bool> QuitGame()
    {
        // Online mode: show sleep options with cancel
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  {Loc.Get("main_street.quit_where_sleep")}");
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("main_street.quit_dormitory_desc")}");
            terminal.WriteLine($"  {Loc.Get("main_street.quit_inn_desc")}");
            if (currentPlayer.HasReinforcedDoor)
                terminal.WriteLine($"  {Loc.Get("main_street.quit_home_desc")}");
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.Write("  [D] ");
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("main_street.menu_dormitory_padded"));
            terminal.SetColor("white");
            terminal.Write("[I] ");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("main_street.menu_inn"));
            if (currentPlayer.HasReinforcedDoor)
            {
                terminal.SetColor("white");
                terminal.Write("  [H] ");
                terminal.SetColor("gray");
                terminal.Write(Loc.Get("main_street.menu_home_padded"));
            }
            else
            {
                terminal.Write("              ");
            }
            terminal.SetColor("white");
            terminal.Write("[C] ");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("main_street.menu_cancel"));
            terminal.WriteLine("");

            var choice = (await terminal.GetInput($"  {Loc.Get("ui.your_choice")} ")).Trim().ToUpperInvariant();

            if (choice == "C" || string.IsNullOrEmpty(choice))
                return false; // Back to Main Street

            if (choice == "I")
            {
                await NavigateToLocation(GameLocation.TheInn);
                return true;
            }

            if (choice == "H" && currentPlayer.HasReinforcedDoor)
            {
                // Sleep at home — safe behind reinforced door
                currentPlayer.OnRest();   // 1.2.0: a rest ends the rest buffs
                currentPlayer.HP = currentPlayer.MaxHP;
                currentPlayer.Mana = currentPlayer.MaxMana;
                CompanionSystem.Instance?.RestoreActiveCompanionVitals();

                var backend = SaveSystem.Instance.Backend as UsurperRemake.Systems.SqlSaveBackend;
                if (backend != null)
                {
                    var username = UsurperRemake.BBS.DoorMode.OnlineUsername ?? currentPlayer.Name2;
                    await backend.RegisterSleepingPlayer(username, "home", "[]", 1);
                }

                // A standalone online session has no PlayerSession disconnect save.
                if (!DoorMode.IsMudServerMode) await GameEngine.Instance.SaveCurrentGame();

                terminal.SetColor("gray");
                terminal.WriteLine($"\n  {Loc.Get("main_street.quit_home_sleep")}");
                await ShowTomorrowForecast();
                throw new LocationExitException(GameLocation.NoWhere);
            }

            // Default: dormitory sleep
            long dormCost = GameConfig.DormitorySleepCost;
            bool isBroke = false;
            if (currentPlayer.Gold >= dormCost)
            {
                currentPlayer.Gold -= dormCost;
            }
            else if (currentPlayer.Gold + currentPlayer.BankGold >= dormCost)
            {
                long shortfall = dormCost - currentPlayer.Gold;
                currentPlayer.Gold = 0;
                currentPlayer.BankGold -= shortfall;
            }
            else
            {
                isBroke = true;
            }

            currentPlayer.OnRest();   // 1.2.0: a rest ends the rest buffs
            currentPlayer.HP = currentPlayer.MaxHP;
            currentPlayer.Mana = currentPlayer.MaxMana;

            var dormBackend = SaveSystem.Instance.Backend as UsurperRemake.Systems.SqlSaveBackend;
            if (dormBackend != null)
            {
                var username = UsurperRemake.BBS.DoorMode.OnlineUsername ?? currentPlayer.Name2;
                await dormBackend.RegisterSleepingPlayer(username, isBroke ? "street" : "dormitory", "[]", 0);
            }

            terminal.SetColor("gray");
            terminal.WriteLine(isBroke
                ? $"\n  {Loc.Get("main_street.quit_street_sleep")}"
                : $"\n  {Loc.Get("main_street.quit_dormitory_sleep")}");

            await ShowTomorrowForecast();
            throw new LocationExitException(GameLocation.NoWhere);
        }

        terminal.ClearScreen();

        // Display session summary
        if (currentPlayer?.Statistics != null)
        {
            var summary = currentPlayer.Statistics.GetSessionSummary();

            WriteBoxHeader(Loc.Get("main_street.session_summary"), "bright_cyan");
            terminal.WriteLine("");

            // Session duration
            terminal.SetColor("white");
            terminal.Write($"  {Loc.Get("main_street.session_duration")} ");
            terminal.SetColor("bright_yellow");
            if (summary.Duration.TotalHours >= 1)
                terminal.WriteLine($"{(int)summary.Duration.TotalHours}h {summary.Duration.Minutes}m");
            else
                terminal.WriteLine($"{summary.Duration.Minutes}m {summary.Duration.Seconds}s");

            terminal.WriteLine("");
            WriteDivider(59);
            terminal.WriteLine("");

            // Combat stats
            terminal.SetColor("bright_red");
            terminal.Write($"  {Loc.Get("main_street.session_monsters")} ");
            terminal.SetColor("white");
            terminal.WriteLine($"{summary.MonstersKilled:N0}");

            terminal.SetColor("bright_red");
            terminal.Write($"  {Loc.Get("main_street.session_damage")} ");
            terminal.SetColor("white");
            terminal.WriteLine($"{summary.DamageDealt:N0}");

            // Progress stats
            if (summary.LevelsGained > 0)
            {
                terminal.SetColor("bright_green");
                terminal.Write($"  {Loc.Get("main_street.session_levels")} ");
                terminal.SetColor("white");
                terminal.WriteLine($"+{summary.LevelsGained}");
            }

            terminal.SetColor("bright_magenta");
            terminal.Write($"  {Loc.Get("main_street.session_xp")} ");
            terminal.SetColor("white");
            terminal.WriteLine($"{summary.ExperienceGained:N0}");

            // Economy stats
            terminal.SetColor("bright_yellow");
            terminal.Write($"  {Loc.Get("main_street.session_gold")} ");
            terminal.SetColor("white");
            terminal.WriteLine($"{summary.GoldEarned:N0}");

            if (summary.ItemsBought > 0 || summary.ItemsSold > 0)
            {
                terminal.SetColor("cyan");
                terminal.Write($"  {Loc.Get("main_street.session_items")} ");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("main_street.session_items_detail", summary.ItemsBought, summary.ItemsSold));
            }

            // Exploration
            if (summary.RoomsExplored > 0)
            {
                terminal.SetColor("bright_blue");
                terminal.Write($"  {Loc.Get("main_street.session_rooms")} ");
                terminal.SetColor("white");
                terminal.WriteLine($"{summary.RoomsExplored:N0}");
            }

            terminal.WriteLine("");
            WriteDivider(59);
            terminal.WriteLine("");
        }

        // Tomorrow's Forecast
        await ShowTomorrowForecast();

        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("main_street.saving_progress")}");

        // Actually save the game before quitting!
        await GameEngine.Instance.SaveCurrentGame();

        // Final Steam stats sync at session end
        SteamIntegration.SyncCurrentPlayerStats();

        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {Loc.Get("main_street.thanks_playing")}");
        terminal.SetColor("gray");
        terminal.WriteLine("");
        terminal.WriteLine($"  {Loc.Get("main_street.press_exit")}");
        await terminal.PressAnyKey();

        // Signal game should quit
        throw new LocationExitException(GameLocation.NoWhere);
    }

    private async Task ShowTomorrowForecast()
    {
        if (currentPlayer == null) return;

        var forecasts = new List<string>();

        // Context-sensitive forecasts based on player state
        if (currentPlayer.Level < 10)
        {
            int nextFloor = Math.Min((currentPlayer.Statistics?.DeepestDungeonLevel ?? 1) + 2, 100);
            forecasts.Add(Loc.Get("forecast.ctx_dungeon", nextFloor));
        }

        if (currentPlayer.HerbsGatheredToday > 0)
            forecasts.Add(Loc.Get("forecast.ctx_herbs"));

        if (currentPlayer.Healing < 3)
            forecasts.Add(Loc.Get("forecast.ctx_potions"));

        if (currentPlayer.Gold > 0 && currentPlayer.BankGold == 0 && currentPlayer.Gold >= 500)
            forecasts.Add(Loc.Get("forecast.ctx_bank"));

        if (currentPlayer.Level >= 3 && currentPlayer.MKills > 0 && currentPlayer.MKills < 20)
            forecasts.Add(Loc.Get("forecast.ctx_quests"));

        // Generic forecasts (always available)
        var genericForecasts = new List<string>
        {
            Loc.Get("forecast.generic.0"),
            Loc.Get("forecast.generic.1"),
            Loc.Get("forecast.generic.2"),
            Loc.Get("forecast.generic.3"),
            Loc.Get("forecast.generic.4"),
            Loc.Get("forecast.generic.5"),
            Loc.Get("forecast.generic.6"),
        };

        var random = Random.Shared;
        forecasts.Add(genericForecasts[random.Next(genericForecasts.Count)]);

        // Pick up to 2 forecasts to display
        var toShow = forecasts.OrderBy(_ => random.Next()).Take(2).ToList();

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine($"  {Loc.Get("forecast.header")}");
        terminal.SetColor("gray");
        foreach (var forecast in toShow)
        {
            terminal.WriteLine($"    - {forecast}");
        }
        terminal.WriteLine("");

        await Task.CompletedTask;
    }

    // Helper methods
    /// <summary>1.3.10 (play test B17): the town the opening story names (opening_story.goal_dorashire); it said Usurper.</summary>
    internal const string TownName = "Dorashire";

    private string GetTownName() => TownName;
    
    private string GetTimeOfDay()
    {
        // Use game clock in single-player, real clock in online mode
        int hour;
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
            hour = currentPlayer.GameTimeMinutes / 60;
        else
            hour = DateTime.Now.Hour;

        // 1.3.24: the hours of the clock the header and the night messages go by
        return DailySystemManager.PeriodOfHour(hour) switch
        {
            DailySystemManager.GameTimePeriod.Dawn or DailySystemManager.GameTimePeriod.Morning => Loc.Get("main_street.time_morning"),
            DailySystemManager.GameTimePeriod.Afternoon => Loc.Get("main_street.time_afternoon"),
            DailySystemManager.GameTimePeriod.Evening => Loc.Get("main_street.time_evening"),
            _ => Loc.Get("main_street.time_night")
        };
    }
    
    private string GetWeather()
    {
        var weatherKeys = new[] { "main_street.weather_clear", "main_street.weather_cloudy", "main_street.weather_misty", "main_street.weather_cool", "main_street.weather_warm", "main_street.weather_breezy" };
        return Loc.Get(weatherKeys[Random.Shared.Next(0, weatherKeys.Length)]);
    }
    
    private int GetPlayerRank()
    {
        // Calculate real rank based on all characters
        var npcs = NPCSpawnSystem.Instance.ActiveNPCs;
        int rank = 1;

        if (npcs != null)
        {
            foreach (var npc in npcs.Where(n => n.IsAlive))
            {
                // NPC ranks higher if higher level, or same level with more XP
                if (npc.Level > currentPlayer.Level ||
                    (npc.Level == currentPlayer.Level && npc.Experience > currentPlayer.Experience))
                {
                    rank++;
                }
            }
        }

        return rank;
    }
    
    /// <summary>1.3.10 (P13): giving gold to the poor costs the player's level times 20 gold (it cost nothing).</summary>
    internal static long AlmsCost(Character player) => (long)Math.Max(1, player.Level) * GameConfig.GoodDeedAlmsGoldPerLevel;

    private async Task ProcessGoodDeed(string choice)
    {
        if (int.TryParse(choice, out int deed) && deed >= 1 && deed <= 3)
        {
            if (deed == 1)
            {
                // 1.3.10 (P13): the alms are paid, or the deed is refused and not spent
                long alms = AlmsCost(currentPlayer);
                if (currentPlayer.Gold < alms)
                {
                    terminal.WriteLine(Loc.Get("ui.not_enough_gold"), "red");
                    return;
                }
                currentPlayer.Gold -= alms;
                currentPlayer.Statistics?.RecordGoldSpent(alms);
            }
            currentPlayer.ChivNr--;
            
            var deedName = deed switch
            {
                1 => Loc.Get("main_street.deed_giving_gold"),
                2 => Loc.Get("main_street.deed_helping_temple"),
                3 => Loc.Get("main_street.deed_volunteering"),
                _ => Loc.Get("main_street.deed_generic")
            };

            terminal.WriteLine(Loc.Get("main_street.deed_done", deedName), "green");
            AlignmentSystem.Instance.ChangeAndReport(currentPlayer, 10, true, "main_street.good_deed", terminal, "green");
            await Pacing.Wait(1500);
        }
    }
    
    
    /// <summary>
    /// Test combat system (DEBUG)
    /// </summary>
    private async Task TestCombat()
    {
        terminal.ClearScreen();
        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("main_street.combat_test_header"));
        terminal.WriteLine("");
        
        // Create a test monster (Street Thug)
        var testMonster = Monster.CreateMonster(
            nr: 1,
            name: "Street Thug",
            hps: 50,
            strength: 15,
            defence: 8,
            phrase: "Give me your gold!",
            grabweap: true,
            grabarm: false,
            weapon: "Rusty Knife",
            armor: "Torn Clothes",
            poisoned: false,
            disease: false,
            punch: 12,
            armpow: 2,
            weappow: 8
        );
        
        terminal.WriteLine(Loc.Get("main_street.combat_test_intro"));
        terminal.WriteLine(Loc.Get("main_street.combat_test_weapon", testMonster.Name, testMonster.Weapon));
        terminal.WriteLine("");
        
        if (await terminal.AskYesNoAsync(Loc.Get("main_street.combat_test_confirm")))
        {
            // Initialize combat engine
            var combatEngine = new CombatEngine(terminal);
            
            // Execute combat
            var result = await combatEngine.PlayerVsMonster(currentPlayer, testMonster);

            // Check if player should return to temple after resurrection
            if (result.ShouldReturnToTemple)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("main_street.combat_test_temple"));
                await Pacing.Wait(2000);
                await NavigateToLocation(GameLocation.Temple);
                return;
            }

            // Display result summary
            terminal.ClearScreen();
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("main_street.combat_test_summary"));
            terminal.WriteLine("");
            
            foreach (var logEntry in result.CombatLog)
            {
                terminal.WriteLine($"- {logEntry}");
            }
            
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("main_street.combat_test_outcome", result.Outcome));
            
            if (result.Outcome == CombatOutcome.Victory)
            {
                terminal.WriteLine(Loc.Get("main_street.combat_test_victory"), "green");
            }
            else if (result.MentalCollapseNotFought)
            {
                terminal.WriteLine(Loc.Get("mental.collapse_before_fight"), "gray"); // v1.1.15: not entered, not fled
            }
            else if (result.Outcome == CombatOutcome.PlayerEscaped)
            {
                terminal.WriteLine(Loc.Get("main_street.combat_test_escaped"), "yellow");
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("main_street.combat_test_avoided"), "green");
        }
        
        await terminal.PressAnyKey();
    }
    

    /// <summary>
    /// Show player's mailbox using the MailSystem.
    /// </summary>
    private async Task ShowMail()
    {
        terminal.WriteLine(Loc.Get("main_street.mail_checking"), "cyan");
        await MailSystem.ReadPlayerMail(currentPlayer.Name2, terminal);
        await terminal.PressAnyKey(Loc.Get("main_street.mail_return"));
    }

    /// <summary>
    /// v1.1.13: Main Street's help: every unlocked place under the keys that reach it, then tips.
    /// </summary>
    private async Task ShowHelp()
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("main_street.help"), "bright_cyan");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("main_street.help_intro"));
        terminal.WriteLine("");
        foreach (string line in HelpMapLines(CurrentStreetView(), OnlinePlayerCount()))
            terminal.WriteLine($"  {line}");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("help.talk_npcs"));
        terminal.WriteLine("");

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("help.section_tips"));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("help.tip_dungeons"));
        terminal.WriteLine(Loc.Get("help.tip_level"));
        terminal.WriteLine(Loc.Get("help.tip_bank"));
        terminal.WriteLine(Loc.Get("help.tip_npcs"));
        terminal.WriteLine(Loc.Get("help.tip_alignment"));
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("main_street.help_quick_commands"));
        terminal.WriteLine("");

        await terminal.PressAnyKey(Loc.Get("main_street.press_return"));
    }

    /// <summary>
    /// Show current world events affecting the realm
    /// </summary>
    private async Task ShowWorldEvents()
    {
        terminal.ClearScreen();
        WorldEventSystem.Instance.DisplayWorldStatus(terminal);
        // v1.1.15: seeing a world disaster on the status screen, the Mental witness loss (once a day)
        if (WorldEventSystem.Instance.HasActiveDisaster)
        {
            int mentalBeforeWitness = currentPlayer.Mental;
            MentalSystem.ApplyWitnessLoss(currentPlayer);
            MentalUi.AnnounceMentalChange(terminal, currentPlayer, mentalBeforeWitness);
        }
        terminal.WriteLine("");
        await terminal.PressAnyKey(Loc.Get("ui.press_enter"));
    }

    /// <summary>
    /// Display the player's story progression - seals, gods, awakening, alignment
    /// </summary>
    private async Task ShowStoryProgress()
    {
        var story = StoryProgressionSystem.Instance;
        var ocean = OceanPhilosophySystem.Instance;
        var grief = GriefSystem.Instance;

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("main_street.journey"), "bright_cyan");
        terminal.WriteLine("");

        // === SEALS SECTION ===
        WriteSectionHeader(Loc.Get("main_street.section_seals"), "bright_yellow");
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("main_street.seals_desc")}");
        terminal.WriteLine("");

        // Seal status display
        var seals = SevenSealsSystem.Instance.GetAllSeals().ToArray();

        int sealsCollected = story.CollectedSeals?.Count ?? 0;
        terminal.SetColor("white");
        terminal.Write($"  {Loc.Get("main_street.seals_collected", sealsCollected)}   ");

        foreach (var seal in seals)
        {
            bool hasIt = story.CollectedSeals?.Contains(seal.Type) ?? false;
            if (hasIt)
            {
                terminal.SetColor("bright_green");
                terminal.Write("[X]");
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.Write("[ ]");
            }
        }
        terminal.WriteLine("");

        // Show detailed seal info (without floor numbers - let players discover them)
        foreach (var seal in seals)
        {
            bool hasIt = story.CollectedSeals?.Contains(seal.Type) ?? false;
            string status = hasIt ? "+" : " ";
            string color = hasIt ? "bright_green" : "darkgray";
            string locationHint = hasIt ? Loc.Get("main_street.story_seal_found") : Loc.Get("main_street.story_seal_hidden");
            terminal.SetColor(color);
            terminal.WriteLine(Loc.Get("main_street.seal_display", status, seal.Name, locationHint));
        }
        terminal.WriteLine("");

        // === GODS SECTION ===
        WriteSectionHeader(Loc.Get("main_street.section_old_gods"), "bright_magenta");
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("main_street.gods_desc")}");
        terminal.WriteLine("");

        // 1.2.0 Temple gods piece 7 leftover: Aurelion's site is the Deep Temple, not a dungeon floor.
        var allGods = new (OldGodType type, string name, int floor)[]
        {
            (OldGodType.Maelketh, "Maelketh",  25),
            (OldGodType.Veloura,  "Veloura",   40),
            (OldGodType.Thorgrim, "Thorgrim",  55),
            (OldGodType.Noctura,  "Noctura",   70),
            (OldGodType.Aurelion, "Aurelion",  85),
            (OldGodType.Terravok, "Terravok",  95),
            (OldGodType.Manwe,    "Manwe",    100),
        };

        var namedGod = JournalSystem.NextStoryStep(currentPlayer)?.NamedGod;
        foreach (var (godType, godName, floor) in allGods)
        {
            string site = godType == OldGodType.Aurelion ? Loc.Get("temple.room.deep") : Loc.Get("main_street.god_floor", floor);
            if (story.OldGodStates.TryGetValue(godType, out var godState) &&
                godState.HasBeenEncountered)
            {
                string statusText = godState.Status switch
                {
                    GodStatus.Defeated  => Loc.Get("main_street.god_defeated"),
                    GodStatus.Consumed  => Loc.Get("main_street.god_defeated"),
                    GodStatus.Saved     => Loc.Get("main_street.god_saved"),
                    GodStatus.Allied    => Loc.Get("main_street.god_saved"),
                    GodStatus.Hostile   => Loc.Get("main_street.god_encountered"),
                    GodStatus.Awakened  => Loc.Get("main_street.god_encountered"),
                    _                   => Loc.Get("main_street.god_encountered"),
                };
                string color = godState.Status switch
                {
                    GodStatus.Defeated or GodStatus.Consumed => "bright_green",
                    GodStatus.Saved    or GodStatus.Allied   => "cyan",
                    _                                        => "bright_yellow",
                };
                terminal.SetColor(color);
                terminal.WriteLine($"    {site,-7} {godName,-10} [{statusText}]");
            }
            else if (namedGod == godType)
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"    {site,-7} {godName,-10} [{Loc.Get("main_street.god_named")}]");
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine($"    {site,-7} {"????",-10} [{Loc.Get("main_street.god_unknown")}]");
            }
        }
        terminal.WriteLine("");

        // === AWAKENING SECTION ===
        WriteSectionHeader(Loc.Get("main_street.section_ocean"), "bright_blue");
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("main_street.ocean_desc")}");
        terminal.WriteLine("");

        // v1.1.12: the Ocean Journal, on the status screen's 0-7 scale
        AwakeningScreens.WriteJournalSummary(terminal);
        terminal.WriteLine("");
        // Show per-companion grief details
        var griefDetails = grief.GetActiveGriefDetails();
        if (griefDetails.Count > 0)
        {
            terminal.SetColor("dark_magenta");
            terminal.WriteLine($"  {Loc.Get("grief.health_grieving", griefDetails.Count)}");
            foreach (var (name, stage) in griefDetails)
            {
                string stageLabel = stage switch
                {
                    GriefStage.Denial => Loc.Get("grief.health_stage_denial"),
                    GriefStage.Anger => Loc.Get("grief.health_stage_anger"),
                    GriefStage.Bargaining => Loc.Get("grief.health_stage_bargaining"),
                    GriefStage.Depression => Loc.Get("grief.health_stage_depression"),
                    GriefStage.Acceptance => Loc.Get("grief.health_stage_acceptance"),
                    _ => Loc.Get("grief.health_stage_unknown")
                };
                terminal.SetColor("yellow");
                terminal.Write($"    {name}: ");
                terminal.SetColor(stage == GriefStage.Acceptance ? "bright_green" : "dark_magenta");
                terminal.WriteLine(stageLabel);
            }

            var griefFx = grief.GetCurrentEffects();
            var parts = new List<string>();
            if (griefFx.DamageModifier != 0)
                parts.Add(Loc.Get("main_street.grief_damage", griefFx.DamageModifier > 0 ? "+" : "", $"{griefFx.DamageModifier * 100:0}"));
            if (griefFx.DefenseModifier != 0)
                parts.Add(Loc.Get("main_street.grief_defense", griefFx.DefenseModifier > 0 ? "+" : "", $"{griefFx.DefenseModifier * 100:0}"));
            if (griefFx.CombatModifier != 0)
                parts.Add(Loc.Get("main_street.grief_combat", griefFx.CombatModifier > 0 ? "+" : "", $"{griefFx.CombatModifier * 100:0}"));
            if (griefFx.AllStatModifier != 0)
                parts.Add(Loc.Get("main_street.grief_all_stats", griefFx.AllStatModifier > 0 ? "+" : "", $"{griefFx.AllStatModifier * 100:0}"));
            if (griefFx.PermanentWisdomBonus > 0)
                parts.Add(Loc.Get("main_street.grief_wisdom", griefFx.PermanentWisdomBonus));
            if (parts.Count > 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("main_street.grief_combat_effects", string.Join(", ", parts)));
            }
        }
        else
        {
            string griefStatus = grief.CurrentStage switch
            {
                GriefStage.None => Loc.Get("main_street.grief_none"),
                GriefStage.Acceptance => Loc.Get("main_street.grief_acceptance"),
                _ => Loc.Get("main_street.awakening_unknown")
            };
            terminal.SetColor("bright_green");
            terminal.WriteLine($"  {Loc.Get("main_street.grief_label")} {griefStatus}");

            // 1.3.2: the Wisdom of completed griefs shows with or without a live grief
            int completedWisdom = grief.GetCurrentEffects().PermanentWisdomBonus;
            if (completedWisdom > 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("main_street.grief_combat_effects", Loc.Get("main_street.grief_wisdom", completedWisdom)));
            }
        }
        terminal.WriteLine("");

        // === ALIGNMENT SECTION ===
        WriteSectionHeader(Loc.Get("main_street.section_alignment"), "bright_white");

        long chivalry = currentPlayer.Chivalry;
        string alignmentDesc;
        string alignColor;
        // v0.57.0 — Balanced alignment is not representable by Chivalry alone; check the alignment
        // system first and short-circuit before the chivalry-scale bucketing.
        if (UsurperRemake.Systems.AlignmentSystem.Instance.IsBalanced(currentPlayer))
        {
            alignmentDesc = Loc.Get("alignment.balanced");
            alignColor = "bright_magenta";
        }
        else if (chivalry >= 100)
        {
            alignmentDesc = Loc.Get("main_street.align_paragon");
            alignColor = "bright_cyan";
        }
        else if (chivalry >= 50)
        {
            alignmentDesc = Loc.Get("main_street.align_noble");
            alignColor = "bright_green";
        }
        else if (chivalry >= 20)
        {
            alignmentDesc = Loc.Get("main_street.align_good");
            alignColor = "green";
        }
        else if (chivalry >= -20)
        {
            alignmentDesc = Loc.Get("main_street.align_neutral");
            alignColor = "gray";
        }
        else if (chivalry >= -50)
        {
            alignmentDesc = Loc.Get("main_street.align_questionable");
            alignColor = "yellow";
        }
        else if (chivalry >= -100)
        {
            alignmentDesc = Loc.Get("main_street.align_villain");
            alignColor = "red";
        }
        else
        {
            alignmentDesc = Loc.Get("main_street.align_usurper");
            alignColor = "bright_red";
        }

        terminal.SetColor(alignColor);
        terminal.WriteLine($"  {Loc.Get("main_street.chivalry_label")} {chivalry,4}  -  {alignmentDesc}");

        // Show Darkness and wanted status
        long darkness = currentPlayer.Darkness;
        string darkDesc;
        string darkColor;
        if (darkness > 100)
        {
            darkDesc = Loc.Get("main_street.dark_wanted");
            darkColor = "bright_red";
        }
        else if (darkness > 50)
        {
            darkDesc = Loc.Get("main_street.dark_suspicious");
            darkColor = "yellow";
        }
        else if (darkness > 20)
        {
            darkDesc = Loc.Get("main_street.dark_rumored");
            darkColor = "gray";
        }
        else
        {
            darkDesc = Loc.Get("main_street.dark_clean");
            darkColor = "bright_green";
        }
        terminal.SetColor(darkColor);
        terminal.WriteLine($"  {Loc.Get("main_street.darkness_label")} {darkness,4}  -  {darkDesc}");

        // Next objective hint (vague to encourage exploration)
        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        if (sealsCollected < 7)
        {
            terminal.WriteLine($"  {Loc.Get("main_street.hint_seals")}");
        }
        else if (!story.HasStoryFlag("manwe_destroyed") && !story.HasStoryFlag("manwe_saved"))
        {
            terminal.WriteLine($"  {Loc.Get("main_street.hint_creator")}");
        }
        else
        {
            terminal.WriteLine($"  {Loc.Get("main_street.hint_ending")}");
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        // v1.1.12: [J] opens the Ocean Journal's pages, any other key returns
        terminal.Write($"  {Loc.Get("ocean.journal_prompt")} ");
        string key = (await terminal.GetKeyInput())?.Trim().ToUpperInvariant() ?? "";
        if (key == "J")
            await AwakeningScreens.ShowJournal(terminal);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // World Boss — delegates to WorldBossSystem (v0.48.2)
    // ═══════════════════════════════════════════════════════════════════════════

    private async Task ShowWorldBossMenu()
    {
        await WorldBossSystem.Instance.ShowWorldBossUI(currentPlayer, terminal);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Street Micro-Events — surface real NPC simulation state (v0.49.6)
    // ═══════════════════════════════════════════════════════════════════════════

    private string? GenerateStreetMicroEvent()
    {
        var npcs = GetLiveNPCsAtLocation();
        if (npcs.Count < 1) return null;

        // Priority 1: Married/lover pair both at Main Street
        for (int i = 0; i < npcs.Count && i < 6; i++)
        {
            for (int j = i + 1; j < npcs.Count && j < 6; j++)
            {
                if (RelationshipSystem.AreMarried(npcs[i], npcs[j]))
                    return Loc.Get("main_street.micro_married_walk", npcs[i].Name2, npcs[j].Name2);
                int rel = RelationshipSystem.GetRelationshipLevel(npcs[i], npcs[j]);
                if (rel <= GameConfig.RelationLove)
                    return Loc.Get("main_street.micro_lovers_walk", npcs[i].Name2, npcs[j].Name2);
            }
        }

        // Priority 2-7: Check individual NPCs (shuffle for variety)
        var shuffled = npcs.OrderBy(_ => Random.Shared.Next()).ToList();
        foreach (var npc in shuffled)
        {
            var recentEvents = npc.Brain?.Memory?.GetRecentEvents(24);
            if (recentEvents != null)
            {
                // Won a fight recently
                var defeated = recentEvents.FirstOrDefault(e => e.Type == MemoryType.Defeated);
                if (defeated != null)
                    return Loc.Get("main_street.micro_fight_won", npc.Name2, defeated.InvolvedCharacter);

                // Witnessed a death
                var sawDeath = recentEvents.FirstOrDefault(e => e.Type == MemoryType.SawDeath);
                if (sawDeath != null)
                    return Loc.Get("main_street.micro_saw_death", npc.Name2);

                // Was attacked / in a fight
                var attacked = recentEvents.FirstOrDefault(e => e.Type == MemoryType.Attacked);
                if (attacked != null)
                    return Loc.Get("main_street.micro_was_attacked", npc.Name2);
            }

            // Emotional state checks
            if (npc.EmotionalState != null)
            {
                if (npc.EmotionalState.HasEmotion(EmotionType.Anger))
                    return Loc.Get("main_street.micro_angry", npc.Name2);
                if (npc.EmotionalState.HasEmotion(EmotionType.Joy))
                    return Loc.Get("main_street.micro_joyful", npc.Name2);
                if (npc.EmotionalState.HasEmotion(EmotionType.Sadness))
                    return Loc.Get("main_street.micro_sad", npc.Name2);
                if (npc.EmotionalState.HasEmotion(EmotionType.Fear))
                    return Loc.Get("main_street.micro_fearful", npc.Name2);
            }
        }

        // Priority 8: Gang members present together
        var gangNpcs = npcs.Where(n => !string.IsNullOrEmpty(n.GangId)).ToList();
        if (gangNpcs.Count >= 2)
            return Loc.Get("main_street.micro_gang_huddle");

        // Priority 9: Enemy pair
        for (int i = 0; i < npcs.Count && i < 5; i++)
        {
            for (int j = i + 1; j < npcs.Count && j < 5; j++)
            {
                if (RelationshipSystem.GetRelationshipLevel(npcs[i], npcs[j]) >= GameConfig.RelationEnemy)
                    return Loc.Get("main_street.micro_enemies_wary", npcs[i].Name2, npcs[j].Name2);
            }
        }

        // Priority 10: NPC with an emergent role
        foreach (var npc in shuffled)
        {
            if (!string.IsNullOrEmpty(npc.EmergentRole))
            {
                return npc.EmergentRole switch
                {
                    "Defender" => Loc.Get("main_street.micro_role_defender", npc.Name2),
                    "Merchant" => Loc.Get("main_street.micro_role_merchant", npc.Name2),
                    "Healer" => Loc.Get("main_street.micro_role_healer", npc.Name2),
                    "Explorer" => Loc.Get("main_street.micro_role_explorer", npc.Name2),
                    _ => null
                };
            }
        }

        return null;
    }

    /// <summary>
    /// Display the Guild Board — rankings, your guild status, and how to join/create.
    /// Online mode only.
    /// </summary>
    private async Task ShowGuildBoard()
    {
        var guild = GuildSystem.Instance;
        if (guild == null)
        {
            terminal.WriteLine($"  {Loc.Get("guild.online_only")}", "yellow");
            await terminal.PressAnyKey();
            return;
        }

        terminal.WriteLine("");
        string boardTitle = Loc.Get("guild.board_title");
        if (!IsScreenReader)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine("  ╔══════════════════════════════════════════════════╗");
            terminal.WriteLine($"  ║              {boardTitle,-36}║");
            terminal.WriteLine("  ╠══════════════════════════════════════════════════╣");
        }
        else
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  --- {boardTitle} ---");
        }

        // Get all guilds
        var allGuilds = guild.GetAllGuilds();

        if (allGuilds.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("guild.board_no_guilds")}");
            terminal.WriteLine($"  {Loc.Get("guild.board_hint_create")}");
        }
        else
        {
            // Guild rankings
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"  {Cell(Loc.Get("guild.board_col_rank"), 5)} {Cell(Loc.Get("guild.board_col_guild"), 22)} {Cell(Loc.Get("guild.board_col_members"), 9)} {Cell(Loc.Get("guild.board_col_leader"), 16)} {CellRight(Loc.Get("guild.board_col_bank"), 8)}");
            terminal.SetColor("gray");
            terminal.WriteLine("  " + new string('-', 62));

            int rank = 1;
            foreach (var g in allGuilds.Take(10))
            {
                // Check online members (use Name key, not DisplayName)
                var onlineMembers = guild.GetOnlineGuildMembers(g.Name);
                string memberStr = onlineMembers.Count > 0
                    ? Loc.Get("guild.board_online_suffix", g.MemberCount, onlineMembers.Count)
                    : $"{g.MemberCount}";

                // Truncate names for display
                string guildName = g.DisplayName.Length > 20 ? g.DisplayName[..20] + ".." : g.DisplayName;
                string leaderName = !string.IsNullOrEmpty(g.LeaderDisplayName) ? g.LeaderDisplayName : g.LeaderUsername;
                string leaderDisplay = leaderName.Length > 14 ? leaderName[..14] + ".." : leaderName;

                // Color based on rank
                string color = rank == 1 ? "bright_yellow" : rank <= 3 ? "bright_cyan" : "white";
                terminal.SetColor(color);
                terminal.WriteLine($"  {Cell("#" + rank, 5)} {Cell(TextWidth.Truncate(guildName, 22, ".."), 22)} {Cell(memberStr, 9)} {Cell(TextWidth.Truncate(leaderDisplay, 16, ".."), 16)} {CellRight(g.BankGold.ToString("N0") + "g", 8)}");
                rank++;
            }

            if (allGuilds.Count > 10)
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("guild.board_more_guilds", allGuilds.Count - 10)}");
            }
        }

        // Show player's guild status
        terminal.WriteLine("");
        string? playerGuild = guild.GetPlayerGuild(currentPlayer.Name1 ?? "");
        if (playerGuild != null)
        {
            var info = guild.GetGuildInfo(playerGuild);
            if (info != null)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("guild.board_your_guild", info.DisplayName)}");
                terminal.SetColor("white");
                double bonus = Math.Min(info.MemberCount * GuildSystem.GuildXPBonusPerMember, GuildSystem.MaxGuildXPBonus) * 100;
                terminal.WriteLine($"  {Loc.Get("guild.board_member_info", info.MemberCount, GuildSystem.MaxGuildMembers, info.BankGold.ToString("N0"), bonus.ToString("F0"))}");
                if (!string.IsNullOrEmpty(info.Motto))
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine($"  \"{info.Motto}\"");
                }
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("guild.board_not_in_guild")}");
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("guild.board_hint_create_short")}");
            terminal.WriteLine($"  {Loc.Get("guild.board_hint_invite")}");
        }

        if (!IsScreenReader)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine("  ╚══════════════════════════════════════════════════╝");
        }
        terminal.WriteLine("");

        await terminal.PressAnyKey();
    }
}
