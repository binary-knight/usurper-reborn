using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using UsurperRemake.BBS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

/// <summary>
/// The Inn location - social hub with Seth Able, drinking, and team activities
/// Based on Pascal INN.PAS and INNC.PAS
/// </summary>
public class InnLocation : BaseLocation
{
    private NPC sethAble = null!;
    private bool sethAbleAvailable = true;
    private int sethFightsToday = 0;     // Daily fight counter - max 3 per day
    // currentPlayer.SethDefeatsTotal removed — now persisted on Character.SethDefeatsTotal
    private int lastSethFightDay = -1;   // Track which game day the fights counter is for
    
    public InnLocation() : base(
        GameLocation.TheInn,
        "The Inn",
        "You enter the smoky tavern. The air is thick with the smell of ale and the sound of rowdy conversation."
    ) { }
    
    protected override string[]? GetAmbientMessages() => new[]
    {
        Loc.Get("inn.ambient_hearth"),
        Loc.Get("inn.ambient_laughter"),
        Loc.Get("inn.ambient_ale"),
        Loc.Get("inn.ambient_bard"),
        Loc.Get("inn.ambient_floorboards"),
        Loc.Get("inn.ambient_mug"),
        Loc.Get("inn.ambient_door"),
    };

    protected override void SetupLocation()
    {
        // Pascal-compatible exits from ONLINE.PAS onloc_theinn case
        PossibleExits = new List<GameLocation>
        {
            GameLocation.MainStreet    // loc1 - back to main street
        };
        
        // Inn-specific actions
        LocationActions = new List<string>
        {
            "Buy a drink (5 gold)",         // Drinking system
            "Challenge Seth Able",          // Fight Seth Able
            "Talk to patrons",              // Social interaction  
            "Play drinking game",           // Drinking competition
            "Listen to gossip",             // Information gathering (real simulation events)
            "Rest at table",                // Minor healing
            "Order food (10 gold)"          // Stamina boost
        };
        
        // Create Seth Able NPC
        CreateSethAble();
    }
    
    /// <summary>
    /// Create the famous Seth Able NPC
    /// </summary>
    private void CreateSethAble()
    {
        sethAble = new NPC("Seth Able", "drunk_fighter", CharacterClass.Warrior, 15)
        {
            IsSpecialNPC = true,
            SpecialScript = "drunk_fighter",
            IsHostile = false,
            CurrentLocation = "Inn"
        };
        
        // Set Seth Able's stats (he's tough!)
        sethAble.Strength = 45;
        sethAble.Defence = 35;
        sethAble.HP = 200;
        sethAble.MaxHP = 200;
        sethAble.Level = 15;
        sethAble.Experience = 50000;
        sethAble.Gold = 1000;
        
        // Seth is usually drunk
        sethAble.Mental = 30; // Poor mental state from drinking
        
        AddNPC(sethAble);
    }
    
    /// <summary>
    /// 1.3.24: Aldric's bandit defense event, on the way in (only once per session). It stood after the
    /// location loop, which is left by an exception, so it was never reached.
    /// </summary>
    protected override Task ShowEntryScene() => CheckAldricBanditEvent();

    /// <summary>
    /// Flag to track if bandit event already triggered this session
    /// </summary>
    private bool aldricBanditEventTriggered = false;

    /// <summary>
    /// Check if Aldric's recruitment event should trigger
    /// Aldric defends the player from bandits in the tavern
    /// </summary>
    private async Task CheckAldricBanditEvent()
    {
        // Only trigger if:
        // 1. Player is at least level 10 (Aldric's recruit level)
        // 2. Aldric has NOT been recruited yet
        // 3. Aldric is NOT dead
        // 4. Event hasn't triggered this session
        // 5. 20% chance each visit
        if (aldricBanditEventTriggered) return;

        var aldric = CompanionSystem.Instance.GetCompanion(CompanionId.Aldric);
        if (aldric == null || aldric.IsRecruited || aldric.IsDead || CompanionSystem.Instance.IsDeparted(CompanionId.Aldric)) return;
        if (currentPlayer.Level < aldric.RecruitLevel) return;

        // 20% chance to trigger the event
        var random = Random.Shared;
        if (random.NextDouble() > 0.20) return;

        aldricBanditEventTriggered = true;
        await TriggerAldricBanditEvent(aldric);
    }

    /// <summary>
    /// Trigger the Aldric bandit defense event
    /// </summary>
    private async Task TriggerAldricBanditEvent(Companion aldric)
    {
        terminal.ClearScreen();

        // Dramatic encounter
        WriteBoxHeader(Loc.Get("inn.trouble"), "red");
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.bandit.sitting_at_bar"));
        UIHelper.WriteRow(terminal, Loc.Get("inn.bandit.bandits_enter"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("inn.bandit.leader_threat1"));
        terminal.WriteLine(Loc.Get("inn.bandit.leader_threat2"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.bandit.draw_weapons"));
        UIHelper.WriteRow(terminal, Loc.Get("inn.bandit.patrons_scatter"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        // Aldric intervenes
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.bandit.chair_scrapes"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("inn.bandit.stranger_rises"));
        terminal.WriteLine(Loc.Get("inn.bandit.tattered_armor"));
        terminal.WriteLine(Loc.Get("inn.bandit.battered_shield"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_sporting"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("inn.bandit.leader_stay_out"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_i_am_trouble"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        // Battle description
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.bandit.stranger_efficiency"));
        terminal.WriteLine(Loc.Get("inn.bandit.shield_deflects"));
        terminal.WriteLine(Loc.Get("inn.bandit.strike_sprawling"));
        terminal.WriteLine(Loc.Get("inn.bandit.leader_flees"));
        terminal.WriteLine("");
        await Pacing.Wait(2000);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.bandit.wipes_blood"));
        terminal.WriteLine("");
        await Pacing.Wait(1000);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_you_alright", currentPlayer.Name2 ?? currentPlayer.Name1));
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_reputation"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("inn.bandit.extends_hand"));
        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_name"));
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_purpose"));
        terminal.WriteLine("");
        await Pacing.Wait(1500);

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.bandit.glances_appraisingly"));
        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_shield_back"));
        terminal.WriteLine(Loc.Get("inn.bandit.aldric_protecting"));
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        // Recruitment choice
        terminal.SetColor("bright_yellow");
        if (IsScreenReader)
        {
            terminal.WriteLine($"Y. {Loc.Get("inn.bandit.accept_aldric")}");
            terminal.WriteLine($"N. {Loc.Get("inn.bandit.decline_aldric")}");
        }
        else
        {
            terminal.WriteLine($"[Y] {Loc.Get("inn.bandit.accept_aldric")}");
            terminal.WriteLine($"[N] {Loc.Get("inn.bandit.decline_aldric")}");
        }
        terminal.WriteLine("");

        if (await terminal.AskYesNoAsync(Loc.Get("ui.your_choice")))
        {
            bool success = await CompanionSystem.Instance.RecruitCompanion(CompanionId.Aldric, currentPlayer, terminal);
            if (success && aldric.IsActive)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("inn.bandit.aldric_nods_solemnly"));
                terminal.WriteLine("");
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("inn.bandit.aldric_find_trouble"));
                terminal.WriteLine(Loc.Get("inn.bandit.aldric_got_your_back"));
                terminal.WriteLine("");
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.bandit.aldric_joined"));
                terminal.WriteLine("");
                terminal.SetColor("gray");
                UIHelper.WriteRow(terminal, Loc.Get("inn.bandit.aldric_tank_hint"));
            }
        }
        else
        {
            terminal.SetColor("cyan");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("inn.bandit.aldric_disappointed"));
            terminal.WriteLine("");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("inn.bandit.aldric_understand"));
            terminal.WriteLine(Loc.Get("inn.bandit.aldric_change_mind"));
            terminal.WriteLine("");
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.bandit.aldric_recruit_later"));
        }

        await terminal.PressAnyKey();
    }

    protected override void DisplayLocation()
    {
        if (IsBBSSession) { DisplayLocationBBS(); return; }

        terminal.ClearScreen();

        // Phase 4: Electron mode emits Inn menu state. Pattern B (top-level only).
        // Sub-screens (rooms, companions, dreams, sparring) still render text.
        if (GameConfig.ElectronMode)
        {
            EmitElectronEvents();
            return;
        }

        // Inn header - standardized format
        WriteBoxHeader(Loc.Get("inn.header"), "bright_cyan", 77);
        terminal.WriteLine("");
        
        // Atmospheric description
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.desc_dimly_lit"));
        terminal.WriteLine(Loc.Get("inn.desc_bartender"));
        terminal.WriteLine("");

        // Special Seth Able description
        WakeSethOnNewDay();
        if (sethAbleAvailable)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.desc_seth_hunched"));
            terminal.WriteLine(Loc.Get("inn.desc_seth_bloodshot"));
            terminal.WriteLine("");
        }
        
        // Show other NPCs
        ShowNPCsInLocation();

        // Aldric companion teaser — one-time sighting before recruitment level (v0.49.6)
        if (currentPlayer != null && currentPlayer.Level >= 3 && CompanionSystem.Instance != null
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Aldric)?.IsRecruited ?? true)
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Aldric)?.IsDead ?? true)
            && !CompanionSystem.Instance.IsDeparted(CompanionId.Aldric)
            && !currentPlayer.HintsShown.Contains(HintSystem.HINT_COMPANION_ALDRIC_TEASER))
        {
            currentPlayer.HintsShown.Add(HintSystem.HINT_COMPANION_ALDRIC_TEASER);
            terminal.SetColor("dark_yellow");
            terminal.WriteLine($"  {Loc.Get("inn.teaser_scarred_soldier")}");
            terminal.WriteLine($"  {Loc.Get("inn.teaser_seen_fights")}");
            terminal.SetColor("white");
            terminal.WriteLine("");
        }

        // Show inn-specific menu
        ShowInnMenu();

        // Status line
        ShowStatusLine();
    }
    
    /// <summary>
    /// Show Inn-specific menu options
    /// </summary>
    private void ShowInnMenu()
    {
        // Check for recruitable companions (needed by both branches)
        var recruitableCompanions = CompanionSystem.Instance.GetRecruitableCompanions(currentPlayer?.Level ?? 1).ToList();
        var recruitedCompanions = CompanionSystem.Instance.GetAllCompanions()
            .Where(c => c.IsRecruited && !c.IsDead).ToList();

        if (IsScreenReader)
        {
            terminal.WriteLine(Loc.Get("inn.activities"));
            terminal.WriteLine("");
            WriteSRMenuOption("D", $"{Loc.Get("inn.drink")} (5 {Loc.Get("status.gold_label")})");
            WriteSRMenuOption("B", Loc.Get("inn.bartender"));
            WriteSRMenuOption("T", Loc.Get("inn.talk"));
            WriteSRMenuOption("F", Loc.Get("inn.fight_seth"));
            WriteSRMenuOption("G", Loc.Get("inn.drinking_game"));
            WriteSRMenuOption("U", Loc.Get("inn.gossip"));
            WriteSRMenuOption("E", Loc.Get("inn.rest"));
            WriteSRMenuOption("O", Loc.Get("inn.order_food"));   // 1.3.10: the meals cost 15 gold and up, by level; the visual menu names no price
            terminal.WriteLine("");

            if (recruitableCompanions.Any())
                terminal.WriteLine(Loc.Get("inn.stranger_noticed"));
            if (recruitedCompanions.Any())
                terminal.WriteLine(Loc.Get("inn.companions_resting", recruitedCompanions.Count));
            if (recruitableCompanions.Any() || recruitedCompanions.Any())
                terminal.WriteLine("");

            terminal.WriteLine(Loc.Get("inn.special_areas"));
            WriteSRMenuOption("W", Loc.Get("inn.train"));
            WriteSRMenuOption("L", Loc.Get("inn.gambling"));
            if (recruitableCompanions.Any())
                WriteSRMenuOption("A", Loc.Get("inn.approach_stranger", recruitableCompanions.Count));
            if (recruitedCompanions.Any())
                WriteSRMenuOption("P", Loc.Get("inn.manage_party", recruitedCompanions.Count));
            terminal.WriteLine("");

            if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                long roomCost = (long)(currentPlayer.Level * GameConfig.InnRoomCostPerLevel);
                WriteSRMenuOption("N", Loc.Get("inn.rent_room_logout", roomCost));
                WriteSRMenuOption("K", Loc.Get("inn.attack_sleeper"));
            }
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
            {
                if (DailySystemManager.CanRestForNight(currentPlayer))
                    WriteSRMenuOption("Z", Loc.Get("inn.sleep_morning"));
                else
                    WriteSRMenuOption("Z", Loc.Get("inn.wait_night"));
            }

            terminal.WriteLine(Loc.Get("inn.navigation"));
            WriteSRMenuOption("R", Loc.Get("inn.return"));
            WriteSRMenuOption("S", Loc.Get("menu.action.status"));
            WriteSRMenuOption("?", Loc.Get("menu.action.help"));
            terminal.WriteLine("");
        }
        else
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.activities"));
            terminal.WriteLine("");

            // Two-column menu with dynamic padding
            void InnMenuRow(string key1, string label1, string key2, string label2)
            {
                const int col = 34;
                string left = $"[{key1}] {label1}";
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write(key1);
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.Write(TextWidth.PadRight(label1, col - key1.Length - 4));
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write(key2);
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.WriteLine(label2);
            }

            InnMenuRow("D", $"{Loc.Get("inn.drink")} (5 {Loc.Get("status.gold_label")})", "B", Loc.Get("inn.bartender"));
            InnMenuRow("T", Loc.Get("inn.talk"), "F", Loc.Get("inn.fight_seth"));
            InnMenuRow("G", Loc.Get("inn.drinking_game"), "U", Loc.Get("inn.gossip"));
            InnMenuRow("E", Loc.Get("inn.rest"), "O", Loc.Get("inn.order_food"));
            terminal.WriteLine("");

            if (recruitableCompanions.Any())
            {
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("inn.stranger_noticed"));
                terminal.WriteLine("");
            }

            if (recruitedCompanions.Any())
            {
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("inn.companions_resting", recruitedCompanions.Count));
                terminal.WriteLine("");
            }

            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("inn.special_areas"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("W");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.train"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("L");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.gambling"));

            // Show companion option if available
            if (recruitableCompanions.Any())
            {
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("A");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("inn.approach_stranger", recruitableCompanions.Count));
            }

            // Show party management if player has companions
            if (recruitedCompanions.Any())
            {
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("P");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("inn.manage_party", recruitedCompanions.Count));
            }
            terminal.WriteLine("");

            // Online mode options: Rent a Room + Attack a Sleeper
            if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
            {
                long roomCost = (long)(currentPlayer.Level * GameConfig.InnRoomCostPerLevel);
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("N");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("bright_green");
                terminal.Write($"{Loc.Get("inn.rent_room_logout", roomCost)}    ");

                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("K");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("inn.attack_sleeper"));
            }

            // Single-player: Sleep/Wait option
            if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
            {
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write("Z");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                if (DailySystemManager.CanRestForNight(currentPlayer))
                {
                    terminal.SetColor("bright_green");
                    terminal.WriteLine(Loc.Get("inn.sleep_morning"));
                }
                else
                {
                    terminal.SetColor("dark_cyan");
                    terminal.WriteLine(Loc.Get("inn.wait_night"));
                }
            }

            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.navigation"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("R");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("red");
            terminal.Write($"{Loc.Get("inn.return")}    ");

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("S");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.Write($"{Loc.Get("menu.action.status")}    ");

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("?");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("menu.action.help"));
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Compact BBS display for 80x25 terminals.
    /// </summary>
    private void DisplayLocationBBS()
    {
        terminal.ClearScreen();

        // Header
        ShowBBSHeader(Loc.Get("inn.header"));

        // 1-line description
        terminal.SetColor("white");
        terminal.WriteLine($" {Loc.Get("inn.bbs_desc")}");

        // NPCs
        ShowBBSNPCs();

        // Companions hint
        var recruitableCompanions = CompanionSystem.Instance.GetRecruitableCompanions(currentPlayer?.Level ?? 1).ToList();
        var recruitedCompanions = CompanionSystem.Instance.GetAllCompanions()
            .Where(c => c.IsRecruited && !c.IsDead).ToList();
        if (recruitableCompanions.Any())
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine($" {Loc.Get("inn.stranger_noticed")}");
        }
        if (recruitedCompanions.Any())
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($" {Loc.Get("inn.companions_resting", recruitedCompanions.Count)}");
        }

        terminal.WriteLine("");

        // Menu rows
        terminal.SetColor("yellow");
        terminal.WriteLine($" {Loc.Get("inn.activities")}");
        ShowBBSMenuRow(("D", "bright_yellow", Loc.Get("inn.bbs_drink")), ("B", "bright_yellow", Loc.Get("inn.bbs_bartender")), ("F", "bright_yellow", Loc.Get("inn.bbs_seth")), ("T", "bright_yellow", Loc.Get("inn.bbs_talk")));
        ShowBBSMenuRow(("G", "bright_yellow", Loc.Get("inn.bbs_drinking_game")), ("U", "bright_yellow", Loc.Get("inn.bbs_gossip")), ("E", "bright_yellow", Loc.Get("inn.bbs_rest")), ("O", "bright_yellow", Loc.Get("inn.bbs_food")));

        terminal.SetColor("cyan");
        terminal.WriteLine($" {Loc.Get("inn.special_areas")}");
        ShowBBSMenuRow(("W", "bright_yellow", Loc.Get("inn.bbs_train")), ("L", "bright_yellow", Loc.Get("inn.bbs_gambling")));
        if (recruitableCompanions.Any() || recruitedCompanions.Any())
        {
            var items = new List<(string, string, string)>();
            if (recruitableCompanions.Any())
                items.Add(("A", "bright_yellow", Loc.Get("inn.bbs_stranger", recruitableCompanions.Count)));
            if (recruitedCompanions.Any())
                items.Add(("P", "bright_yellow", Loc.Get("inn.bbs_party", recruitedCompanions.Count)));
            ShowBBSMenuRow(items.ToArray());
        }

        // Online-mode options
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            long roomCost = (long)(currentPlayer.Level * GameConfig.InnRoomCostPerLevel);
            ShowBBSMenuRow(("N", "bright_yellow", Loc.Get("inn.bbs_room", roomCost)), ("K", "bright_yellow", Loc.Get("inn.bbs_attack_sleeper")));
        }

        // Single-player: Sleep/Wait option
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
        {
            string zLabel = DailySystemManager.CanRestForNight(currentPlayer) ? Loc.Get("inn.bbs_sleep") : Loc.Get("inn.bbs_wait");
            ShowBBSMenuRow(("Z", "bright_yellow", zLabel), ("R", "bright_yellow", Loc.Get("inn.return")));
        }
        else
        {
            ShowBBSMenuRow(("R", "bright_yellow", Loc.Get("inn.return")));
        }

        // Footer: status + quick commands
        ShowBBSFooter();
    }

    protected override async Task<bool> ProcessChoice(string choice)
    {
        // Handle global quick commands first
        var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
        if (handled) return shouldExit;

        if (string.IsNullOrWhiteSpace(choice))
            return false;

        var upperChoice = choice.ToUpper().Trim();

        switch (upperChoice)
        {
            case "D":
                await BuyDrink();
                return false;

            case "B":
                await TalkToBartender();
                return false;

            case "F":
                await ChallengeSethAble();
                return false;
                
            case "T":
                await TalkToPatrons();
                return false;
                
            case "G":
                await PlayDrinkingGame();
                return false;
                
            case "U":
                await ListenToRumors();
                return false;

            case "R":
                await NavigateToLocation(GameLocation.MainStreet);
                return true;

            case "E":
                await RestAtTable();
                return false;
                
            case "O":
                await OrderFood();
                return false;
                
            case "A":
                await ApproachCompanions();
                return false;

            case "P":
                await ManageParty();
                return false;

            case "W":
                await HandleStatTraining();
                return false;

            case "L":
                await HandleGamblingDen();
                return false;

            case "N":
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    await RentRoom();
                return false;

            case "K":
                if (UsurperRemake.BBS.DoorMode.IsOnlineMode)
                    await AttackInnSleeper();
                return false;

            case "Z":
                if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer != null)
                {
                    if (DailySystemManager.CanRestForNight(currentPlayer))
                        await SleepAtInn();
                    else
                        await DailySystemManager.Instance.WaitUntilEvening(currentPlayer, terminal);
                }
                return false;

            case "Q":
            case "M":
                await NavigateToLocation(GameLocation.MainStreet);
                return true;

            case "S":
                await ShowStatus();
                return false;
                
            case "?":
                // Menu already shown
                return false;

            case "0":
                // Talk to NPC (standard "0" option from BaseLocation)
                await TalkToPatrons();
                return false;

            default:
                terminal.WriteLine(Loc.Get("inn.invalid_choice"), "red");
                await Pacing.Wait(1500);
                return false;
        }
    }
    
    /// <summary>
    /// Buy a drink at the inn
    /// </summary>
    /// <summary>1.2.0: the source of the ale's temporary stat buffs (one per stat, refreshed by a repeat).</summary>
    internal const string AleBuffSource = "inn_ale";

    private async Task BuyDrink()
    {
        long drinkBasePrice = 5;
        var (drinkKingTax, drinkCityTax, drinkTotalWithTax) = CityControlSystem.CalculateTaxedPrice(drinkBasePrice);

        if (currentPlayer.Gold < drinkTotalWithTax)
        {
            terminal.WriteLine(Loc.Get("ui.not_enough_gold_drink"), "red");
            await Pacing.Wait(2000);
            return;
        }

        // Show tax breakdown
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("inn.tax_drink"), drinkBasePrice);

        currentPlayer.Gold -= drinkTotalWithTax;
        CityControlSystem.Instance.ProcessSaleTax(drinkBasePrice);
        currentPlayer.DrinksLeft--;
        
        terminal.SetColor("green");
        terminal.WriteLine(Loc.Get("inn.drink_order_ale"));
        terminal.WriteLine(Loc.Get("inn.drink_bitter_brew"));

        // Random drink effects
        var effect = Random.Shared.Next(1, 5);
        switch (effect)
        {
            case 1:
                terminal.WriteLine(Loc.Get("inn.drink_effect_charisma"));
                currentPlayer.AddTimedStatBuff(AleBuffSource, StatKind.Charisma, 2, StatBuffEnd.Rest);   // 1.2.0: until the next rest; a repeat refreshes
                break;
            case 2:
                terminal.WriteLine(Loc.Get("inn.drink_effect_strength"));
                currentPlayer.AddTimedStatBuff(AleBuffSource, StatKind.Strength, 1, StatBuffEnd.Rest);
                break;
            case 3:
                terminal.WriteLine(Loc.Get("inn.drink_effect_wisdom"));
                currentPlayer.AddTimedStatBuff(AleBuffSource, StatKind.Wisdom, -1, StatBuffEnd.Rest);
                break;
            case 4:
                terminal.WriteLine(Loc.Get("inn.drink_effect_hp"));
                currentPlayer.HP = Math.Min(currentPlayer.MaxHP, currentPlayer.HP + 5);
                break;
        }
        
        await Pacing.Wait(2500);
    }
    
    /// <summary>
    /// Challenge Seth Able to a fight
    /// Max 3 fights per game day. Seth scales to player level so he's always a challenge.
    /// </summary>
    private async Task ChallengeSethAble()
    {
        WakeSethOnNewDay();
        if (!sethAbleAvailable)
        {
            terminal.WriteLine(Loc.Get("inn.seth_passed_out"), "gray");
            await Pacing.Wait(1500);
            return;
        }

        // Daily fight limit: 3 per day
        var sethFights = DoorMode.IsOnlineMode ? currentPlayer.SethFightsToday : sethFightsToday;
        if (sethFights >= 3)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.seth_waves_off"));
            terminal.WriteLine(Loc.Get("inn.seth_enough"), "yellow");
            terminal.WriteLine(Loc.Get("inn.seth_come_back"), "yellow");
            await Pacing.Wait(2000);
            return;
        }

        // Calculate Seth's level for display - he scales with player
        int sethLevel = GetSethLevel();

        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.challenging_seth"), "red");
        terminal.WriteLine("");

        // Seth's drunken response
        var responses = new[]
        {
            Loc.Get("inn.seth_taunt1"),
            Loc.Get("inn.seth_taunt2"),
            Loc.Get("inn.seth_taunt3"),
            Loc.Get("inn.seth_taunt4"),
            Loc.Get("inn.seth_taunt5"),
        };

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.seth_says", responses[Random.Shared.Next(0, responses.Length)]));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.seth_warning"));
        terminal.WriteLine(Loc.Get("inn.seth_stats_display", sethLevel, GetSethHP(sethLevel)));
        terminal.WriteLine(Loc.Get("inn.seth_player_stats", currentPlayer.Level, currentPlayer.HP, currentPlayer.MaxHP));
        if (sethFights > 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.seth_fights_today", sethFights));
        }
        terminal.WriteLine("");

        if (await terminal.AskYesNoAsync(Loc.Get("ui.confirm_fight"), enterDefault: false))
        {
            await FightSethAble();
        }
        else
        {
            terminal.WriteLine(Loc.Get("inn.seth_coward"), "yellow");
            await Pacing.Wait(2000);
        }
    }

    /// <summary>
    /// 1.3.24: a new day resets the count of fights and puts Seth back on his stool. Asked before the menu is drawn
    /// and before a challenge; the check that he is passed out used to come first, so once beaten he never woke.
    /// Online the day is the session's own.
    /// </summary>
    private void WakeSethOnNewDay()
    {
        int today = (DoorMode.IsOnlineMode ? GameEngine.Instance?.SessionCurrentDay : DailySystemManager.Instance?.CurrentDay) ?? 0;
        if (today == lastSethFightDay) return;
        sethFightsToday = 0;
        lastSethFightDay = today;
        if (sethAbleAvailable) return;
        sethAbleAvailable = true;
        sethAble.SetState(NPCState.Idle);
    }

    /// <summary>
    /// Get Seth's effective level - scales with player but always 2-5 levels ahead
    /// Minimum level 15 (his base), scales to always be a challenge
    /// </summary>
    private int GetSethLevel()
    {
        int playerLevel = (int)currentPlayer.Level;
        // Seth is always 3 levels above player, minimum 15, max 80
        return Math.Clamp(playerLevel + 3, 15, 80);
    }

    /// <summary>
    /// Get Seth's HP for a given level
    /// </summary>
    private static long GetSethHP(int sethLevel)
    {
        return 100 + sethLevel * 12;
    }

    /// <summary>
    /// Build Seth Able for the fight. 1.2.8: he fights at the level the challenge screen shows
    /// (GetSethLevel). nr:1 still feeds CreateMonster so his stats keep their old shape; Level is
    /// set afterwards. CallerPaysReward keeps the engine from paying XP, gold or loot: the flat
    /// reward in FightSethAble is all a win pays.
    /// </summary>
    internal Monster CreateSethMonster()
    {
        int sethLevel = GetSethLevel();
        long sethHP = GetSethHP(sethLevel);
        // Stats scale with level: always a tough brawler
        long sethStr = 20 + sethLevel;
        long sethDef = 10 + sethLevel / 2;
        long sethPunch = 20 + sethLevel;
        long sethArmPow = 8 + sethLevel / 3;
        long sethWeapPow = 15 + sethLevel / 2;

        var sethMonster = Monster.CreateMonster(
            nr: 1,
            name: "Seth Able",
            hps: sethHP,
            strength: sethStr,
            defence: sethDef,
            phrase: Loc.Get("inn.seth_phrase"),
            grabweap: false,
            grabarm: false,
            weapon: Loc.Get("inn.seth_weapon"),
            armor: Loc.Get("inn.seth_armor"),
            poisoned: false,
            disease: false,
            punch: sethPunch,
            armpow: sethArmPow,
            weappow: sethWeapPow
        );

        sethMonster.Level = sethLevel;           // 1.2.8: the level the challenge screen shows, for to-hit and abilities too
        sethMonster.CallerPaysReward = true;     // 1.2.8: the flat reward below is the whole reward, and no loot roll
        sethMonster.IsUnique = true;
        sethMonster.IsBoss = false;
        sethMonster.CanSpeak = true;
        return sethMonster;
    }

    /// <summary>
    /// Fight Seth Able using full combat engine.
    /// Seth scales to player level so he's always a genuine challenge.
    /// </summary>
    private async Task FightSethAble()
    {
        terminal.WriteLine(Loc.Get("inn.seth_inn_falls_silent"), "red");
        await Pacing.Wait(2000);

        var sethMonster = CreateSethMonster();

        var combatEngine = new CombatEngine(terminal) { DuelResult = CombatEngine.NpcDuelResult.Knockout };
        var result = await combatEngine.PlayerVsMonster(currentPlayer, sethMonster);

        if (DoorMode.IsOnlineMode)
            currentPlayer.SethFightsToday++;
        else
            sethFightsToday++;

        if (result.ShouldReturnToTemple)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.awaken_temple"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Temple);
            return;
        }

        switch (result.Outcome)
        {
            case CombatOutcome.Victory:
                currentPlayer.SethDefeatsTotal++;
                terminal.SetColor("bright_green");
                terminal.WriteLine("");

                if (currentPlayer.SethDefeatsTotal == 1)
                {
                    terminal.WriteLine(Loc.Get("inn.seth_incredible"));
                    terminal.WriteLine(Loc.Get("inn.seth_shocked_silence"));
                    terminal.WriteLine(Loc.Get("inn.seth_bartender_drops"));
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("inn.seth_legend"));
                    currentPlayer.PKills++;
                    currentPlayer.Fame += 10;
                    AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 5, isGood: true, "inn.seth_defeated"); // v0.57.12: paired movement
                }
                else
                {
                    terminal.WriteLine(Loc.Get("inn.seth_beaten_again"));
                    terminal.WriteLine(Loc.Get("inn.seth_patrons_cheer"));
                    // Diminishing fame - 1 point after first win
                    currentPlayer.Fame += 1;
                }

                // Flat reward: modest XP and gold. 1.2.8: the engine pays none (CallerPaysReward), so this is all of it
                long xpReward = currentPlayer.Level * 200;
                long goldReward = 50 + currentPlayer.Level * 5;

                // Diminishing returns: halve rewards after 3rd lifetime win
                if (currentPlayer.SethDefeatsTotal > 3)
                {
                    xpReward /= 2;
                    goldReward /= 2;
                }
                xpReward = TeamHQBonus.ApplyXP(currentPlayer, xpReward); // v1.1.11: Team HQ Training, after the cut

                currentPlayer.Experience += xpReward;
                currentPlayer.Gold += goldReward;

                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("inn.seth_earn_reward", $"{xpReward:N0}", $"{goldReward:N0}"));

                // Seth is knocked out for the rest of the day
                sethAbleAvailable = false;
                sethAble.SetState(NPCState.Unconscious);
                break;

            case CombatOutcome.PlayerDied:
                terminal.SetColor("red");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("inn.seth_knocks_out"));
                terminal.WriteLine(Loc.Get("inn.seth_massive_headache"));
                currentPlayer.HP = 1;
                currentPlayer.PDefeats++;
                break;

            case CombatOutcome.PlayerEscaped when result.MentalCollapseNotFought:
                // v1.1.15: not entered (Mental 0), not fled
                terminal.SetColor("gray");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("mental.collapse_before_fight"));
                break;

            case CombatOutcome.PlayerEscaped:
                terminal.SetColor("yellow");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("inn.seth_back_away"));
                terminal.WriteLine(Loc.Get("inn.seth_walk_away"));
                terminal.WriteLine(Loc.Get("inn.seth_chuckle_retreat"));
                break;

            default:
                terminal.SetColor("red");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("inn.seth_fist_connects"));
                terminal.WriteLine(Loc.Get("inn.seth_crash_table"));
                terminal.WriteLine(Loc.Get("inn.seth_patrons_laugh"));
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("inn.seth_next_time"));
                currentPlayer.PDefeats++;
                break;
        }

        await Pacing.Wait(3000);
    }
    
    /// <summary>
    /// Override base TalkToNPC so the global [0] command routes through the Inn's
    /// patron interaction flow instead of the generic base location Talk screen.
    /// Without this, [0] in TryProcessGlobalCommand calls base TalkToNPC() directly,
    /// bypassing the Inn's TalkToPatrons() and showing stale relationship labels.
    /// </summary>
    protected override async Task TalkToNPC()
    {
        await TalkToPatrons();
    }

    /// <summary>
    /// Talk to other patrons - now with interactive NPC selection
    /// </summary>
    private async Task TalkToPatrons()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.mingle_patrons"), "cyan");
        terminal.WriteLine("");

        // Get live NPCs at the Inn
        var npcsHere = GetLiveNPCsAtLocation();

        if (npcsHere.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.patrons_quiet"));
            await terminal.PressAnyKey();
            return;
        }

        // v1.1.10: every patron is reachable. The list used to stop at the first eight, and its order
        // never changes, so on a busy night the rest could not be spoken to at all, including the
        // target of a contract (player report). Now it pages, a number counts across pages, a typed
        // name finds someone, and the targets of your own contracts are listed first and marked.
        var targets = QuestSystem.GetPlayerQuests(currentPlayer.Name2)
            .Where(q => !string.IsNullOrEmpty(q.TargetNPCName))
            .Select(q => q.TargetNPCName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool IsTarget(NPC n) => targets.Contains(n.Name2 ?? "");
        var ordered = npcsHere.Where(IsTarget).Concat(npcsHere.Where(n => !IsTarget(n))).ToList();

        const int pageSize = 10;
        var shown = ordered;
        string? filter = null;
        int pageIndex = 0;
        while (true)
        {
            int totalPages = Math.Max(1, (shown.Count + pageSize - 1) / pageSize);
            pageIndex = Math.Clamp(pageIndex, 0, totalPages - 1);
            var pageRows = shown.Skip(pageIndex * pageSize).Take(pageSize).ToList();

            terminal.ClearScreen();
            WriteSectionHeader(Loc.Get("inn.mingle_patrons"), "cyan");
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(filter == null
                ? $"{Loc.Get("inn.patrons_following")} ({shown.Count})"
                : Loc.Get("inn.patrons_matching", filter));
            terminal.WriteLine("");

            for (int i = 0; i < pageRows.Count; i++)
            {
                var npc = pageRows[i];
                int number = pageIndex * pageSize + i + 1;
                var alignColor = npc.Darkness > npc.Chivalry ? "red" : (npc.Chivalry > 500 ? "bright_green" : "cyan");
                string contract = IsTarget(npc) ? $" {Loc.Get("inn.patrons_contract")}" : "";
                terminal.SetColor(alignColor);
                terminal.WriteLine(IsScreenReader
                    ? $"  {number}. {npc.Name2} - {Loc.Get("inn.npc_level_class", npc.Level, npc.ClassName)} ({GetAlignmentDisplay(npc)}){contract}"
                    : $"  [{number}] {npc.Name2} - {Loc.Get("inn.npc_level_class", npc.Level, npc.ClassName)} ({GetAlignmentDisplay(npc)}){contract}");
            }

            terminal.WriteLine("");
            if (totalPages > 1)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(Loc.Get("team.recruit_page_footer", pageIndex * pageSize + 1, pageIndex * pageSize + pageRows.Count, shown.Count, pageIndex + 1, totalPages));
            }
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(IsScreenReader ? $"0. {Loc.Get("inn.return_to_menu")}" : $"[0] {Loc.Get("inn.return_to_menu")}");
            terminal.WriteLine("");

            string input = ((await terminal.GetInput(Loc.Get(totalPages > 1 ? "inn.patrons_nav_pages" : "inn.patrons_nav"))) ?? "").Trim();
            // with a name filter on, an empty line goes back to everyone; otherwise it leaves
            if (input.Length == 0 && filter != null) { shown = ordered; filter = null; pageIndex = 0; continue; }
            if (input.Length == 0 || input == "0") return;
            string upper = input.ToUpperInvariant();
            if (upper == "N") { if (pageIndex + 1 < totalPages) pageIndex++; continue; }
            if (upper == "P") { if (pageIndex > 0) pageIndex--; continue; }

            if (int.TryParse(input, out int pick))
            {
                if (pick >= 1 && pick <= shown.Count) { await InteractWithNPC(shown[pick - 1]); return; }
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("inn.patrons_no_number", pick, shown.Count));
                await terminal.PressAnyKey();
                continue;
            }

            // A name, or the start of one: a single match goes straight to that patron.
            var matches = ordered.Where(n => (n.Name2 ?? "").StartsWith(input, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
                matches = ordered.Where(n => (n.Name2 ?? "").Contains(input, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 1) { await InteractWithNPC(matches[0]); return; }
            if (matches.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("inn.patrons_no_match", input));
                await terminal.PressAnyKey();
                continue;
            }
            shown = matches; filter = input; pageIndex = 0;
        }
    }

    /// <summary>
    /// Interactive menu for NPC interaction (Inn-specific override)
    /// Uses the VisualNovelDialogueSystem for full romance features
    /// </summary>
    protected override async Task InteractWithNPC(NPC npc)
    {
        bool continueInteraction = true;

        // 1.3.10: a dying wish message for this patron is delivered as the player sits down with them
        if (NPCPetitionSystem.DeliverDyingMessages(currentPlayer, npc, terminal)) await terminal.PressAnyKey();

        while (continueInteraction)
        {
            terminal.ClearScreen();
            WriteSectionHeader(Loc.Get("inn.interacting_with", WithRulerTitle(npc, npc.Name2)), "bright_cyan");
            terminal.WriteLine("");

            // Show NPC info
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("inn.npc_level_class", npc.Level, GameConfig.GetLocalizedClassName(npc.Class))}");
            terminal.WriteLine($"  {GetNPCMood(npc)}");
            terminal.WriteLine("");

            // Get relationship status
            var relationship = RelationshipSystem.GetRelationshipStatus(currentPlayer, npc);
            terminal.SetColor(GetRelationshipColor(relationship));
            terminal.WriteLine($"  {Loc.Get("inn.interact_relationship", GetRelationshipText(relationship))}");

            // Show alignment compatibility
            var reactionMod = AlignmentSystem.Instance.GetNPCReactionModifier(currentPlayer, npc);
            if (reactionMod >= 1.3f)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("inn.alignment_kindred")}");
            }
            else if (reactionMod >= 1.0f)
            {
                terminal.SetColor("green");
                terminal.WriteLine($"  {Loc.Get("inn.alignment_compatible")}");
            }
            else if (reactionMod >= 0.7f)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine($"  {Loc.Get("inn.alignment_neutral")}");
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine($"  {Loc.Get("inn.alignment_opposing")}");
            }
            terminal.WriteLine("");

            // Show interaction options
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.what_to_do"));
            terminal.WriteLine("");

            terminal.SetColor("bright_yellow");
            terminal.Write("[T]");
            terminal.SetColor("white");
            terminal.WriteLine($" {Loc.Get("inn.option_talk_deep")}");
            terminal.SetColor("bright_yellow");
            terminal.Write("[C]");
            terminal.SetColor("white");
            terminal.WriteLine($" {Loc.Get("inn.option_challenge_duel")}");
            terminal.SetColor("bright_yellow");
            terminal.Write("[G]");
            terminal.SetColor("white");
            terminal.WriteLine($" {Loc.Get("inn.option_gift_cost")}");

            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.Write("[0]");
            terminal.SetColor("gray");
            terminal.WriteLine($" {Loc.Get("ui.return")}");
            terminal.WriteLine("");

            var choice = await GetChoice();

            switch (choice.ToUpper())
            {
                case "T":
                    // Use the full VisualNovelDialogueSystem for all conversation/romance features
                    await UsurperRemake.Systems.VisualNovelDialogueSystem.Instance.StartConversation(currentPlayer, npc, terminal);
                    break;
                case "C":
                    await ChallengeNPC(npc);
                    continueInteraction = false; // Exit after combat
                    break;
                case "G":
                    await GiveGiftToNPC(npc);
                    break;
                case "0":
                    continueInteraction = false;
                    break;
            }
        }
    }

    /// <summary>
    /// Challenge an NPC to a duel
    /// </summary>
    private async Task ChallengeNPC(NPC npc)
    {
        // Seth Able has a dedicated challenge system with daily limits and flat rewards.
        // Redirect to it regardless of how the player reached this point.
        if (npc.IsSpecialNPC && npc.SpecialScript == "drunk_fighter")
        {
            await ChallengeSethAble();
            return;
        }

        terminal.ClearScreen();
        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("inn.challenging_npc", npc.Name2));
        terminal.WriteLine("");

        // Daily duel limit: prevent XP farming by dueling the same NPCs repeatedly (separate from Seth fights).
        // 1.2.8: one cap shared with town honor duels (BaseLocation.ChallengeNPC)
        if (currentPlayer.InnDuelsToday >= GameConfig.MaxNpcDuelsPerDay)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.too_many_duels"));
            await terminal.PressAnyKey();
            return;
        }

        // Check if they'll accept
        bool accepts = npc.Darkness > 300 || Random.Shared.Next(100) < 50;

        if (!accepts)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.npc_declines_duel", npc.Name2));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.npc_accepts_challenge", npc.Name2));
        terminal.WriteLine(Loc.Get("inn.npc_regret_decision"));
        terminal.WriteLine("");

        if (!await terminal.AskYesNoAsync(Loc.Get("inn.fight_now_prompt"), enterDefault: false))
        {
            terminal.WriteLine(Loc.Get("inn.npc_changed_mind", npc.Name2), "gray");
            await Pacing.Wait(2000);
            return;
        }

        // Create monster from NPC for combat. v0.57.2 — use MaxHP, not current HP. If the NPC
        // was recently defeated in world sim and is awaiting respawn (HP=0), using current HP
        // would spawn the combat monster dead — Mystic reported this exact symptom, winning
        // against Astrid Juniper in 2 rounds for 0 XP / 0 gold.
        var npcMonster = Monster.CreateMonster(
            nr: npc.Level,
            name: npc.Name2,
            hps: npc.MaxHP > 0 ? npc.MaxHP : Math.Max(1, npc.HP),
            strength: npc.Strength,
            defence: npc.Defence,
            phrase: Loc.Get("inn.npc_readies", npc.Name2),
            grabweap: false,
            grabarm: false,
            weapon: Loc.Get("inn.npc_weapon"),
            armor: Loc.Get("inn.npc_armor"),
            poisoned: false,
            disease: false,
            punch: npc.Strength / 2,
            armpow: npc.ArmPow,
            weappow: npc.WeapPow
        );
        npcMonster.IsProperName = true;
        npcMonster.CanSpeak = true;

        var combatEngine = new CombatEngine(terminal) { DuelResult = CombatEngine.NpcDuelResult.Yield };
        var result = await combatEngine.PlayerVsMonster(currentPlayer, npcMonster);

        // Check if player should return to temple after resurrection
        if (result.ShouldReturnToTemple)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.awaken_temple"));
            await Pacing.Wait(2000);
            await NavigateToLocation(GameLocation.Temple);
            return;
        }

        if (result.Outcome == CombatOutcome.Victory)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("inn.defeated_npc", npc.Name2));
            terminal.WriteLine(Loc.Get("inn.victory_spreads"));

            // XP already awarded by combat engine — no double reward
            currentPlayer.PKills++;

            // v1.1.11: a bounty or Defeat objective on this patron is met (player report: a WANTED target
            // beaten four times stayed at 0/1)
            long innBounty = QuestSystem.RecordNPCDefeat(currentPlayer, npc, killed: false);   // a brawl: the patron lives
            if (innBounty > 0)
                terminal.WriteLine(Loc.Get("street.fight.bounty_collected", innBounty.ToString("N0")), "bright_yellow");
            currentPlayer.InnDuelsToday++; // Count toward daily NPC duel limit (separate from Seth fights)

            // Update relationship negatively
            RelationshipSystem.UpdateRelationship(currentPlayer, npc, -1, 5, false, false);

            // Record defeat memory on NPC for consequence encounters
            npc.Memory?.RecordEvent(new MemoryEvent
            {
                Type = MemoryType.Defeated,
                Description = Loc.GetIn("en", "inn.memory_defeated_duel", currentPlayer.Name2),   // v1.2.5: stored English like every other memory
                InvolvedCharacter = currentPlayer.Name2,
                Importance = 0.8f,
                EmotionalImpact = -0.7f,
                Location = "Inn"
            });

            // Generate news
            NewsSystem.Instance?.Newsy(true, Loc.Get("inn.news_defeated_brawl", currentPlayer.Name, npc.Name2));
        }
        else if (result.Outcome == CombatOutcome.PlayerDied)
        {
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("inn.npc_knocks_unconscious", npc.Name2));
            currentPlayer.HP = 1; // Inn fights don't kill
            currentPlayer.PDefeats++;
        }

        await Pacing.Wait(3000);
    }

    /// <summary>
    /// Give a gift to an NPC
    /// </summary>
    private async Task GiveGiftToNPC(NPC npc)
    {
        if (currentPlayer.Gold < 50)
        {
            terminal.WriteLine(Loc.Get("ui.not_enough_gold_gift"), "red");
            await Pacing.Wait(2000);
            return;
        }

        terminal.ClearScreen();
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.giving_gift", npc.Name2));
        terminal.WriteLine("");

        currentPlayer.Gold -= 50;

        var random = Random.Shared;
        var responses = new[] {
            Loc.Get("inn.gift_response1", npc.Name2),
            Loc.Get("inn.gift_response2", npc.Name2),
            Loc.Get("inn.gift_response3", npc.Name2),
        };

        terminal.SetColor("white");
        terminal.WriteLine(responses[random.Next(responses.Length)]);
        terminal.WriteLine("");

        // Big relationship boost
        RelationshipSystem.UpdateRelationship(currentPlayer, npc, 1, 5, false, false);
        terminal.SetColor("green");
        terminal.WriteLine(Loc.Get("inn.relationship_improves"));
        terminal.WriteLine(Loc.Get("inn.gift_cost"));

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Get NPC mood description
    /// </summary>
    private string GetNPCMood(NPC npc)
    {
        if (npc.Darkness > npc.Chivalry + 200) return Loc.Get("inn.mood_aggressive");
        if (npc.Chivalry > npc.Darkness + 200) return Loc.Get("inn.mood_friendly");
        if (npc.HP < npc.MaxHP / 2) return Loc.Get("inn.mood_tired");
        return Loc.Get("inn.mood_relaxed");
    }

    /// <summary>
    /// Get relationship status text
    /// </summary>
    private string GetRelationshipText(int relationship)
    {
        // Lower numbers are better relationships in Pascal system
        if (relationship <= GameConfig.RelationMarried) return Loc.Get("inn.rel_married");
        if (relationship <= GameConfig.RelationLove) return Loc.Get("inn.rel_in_love");
        if (relationship <= GameConfig.RelationFriendship) return Loc.Get("inn.rel_close_friend");
        if (relationship <= GameConfig.RelationNormal) return Loc.Get("inn.rel_neutral");
        if (relationship <= GameConfig.RelationEnemy) return Loc.Get("inn.rel_disliked");
        return Loc.Get("inn.rel_hated");
    }

    /// <summary>
    /// Get relationship color
    /// </summary>
    private string GetRelationshipColor(int relationship)
    {
        // Lower numbers are better relationships in Pascal system
        if (relationship <= GameConfig.RelationLove) return "bright_magenta";
        if (relationship <= GameConfig.RelationFriendship) return "green";
        if (relationship <= GameConfig.RelationNormal) return "gray";
        if (relationship <= GameConfig.RelationEnemy) return "bright_red";
        return "red";
    }
    
    /// <summary>
    /// Play drinking game - full minigame based on original Pascal DRINKING.PAS
    /// Up to 5 NPC opponents, drink choice, soberness tracking, drunk comments, player input per round
    /// </summary>
    private async Task PlayDrinkingGame()
    {
        // v0.57.17 — daily cap. Player report: high STR/CON wins consistently for
        // level*700 XP per ~30 seconds, no limit, no carry-over. With the cap each
        // session is still rewarding (5 plays × level*700 = 3500 × level XP/day max)
        // but the inn isn't a dedicated leveling track.
        if (currentPlayer.DrinkingGamesToday >= GameConfig.MaxDrinkingGamesPerDay)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.drinking_daily_cap", GameConfig.MaxDrinkingGamesPerDay));
            await Pacing.Wait(2000);
            return;
        }

        if (currentPlayer.Gold < 20)
        {
            terminal.WriteLine(Loc.Get("inn.drinking_need_gold"), "red");
            await Pacing.Wait(1500);
            return;
        }

        // Gather living NPCs as potential opponents
        var maxOpponents = 5;
        var allNPCs = NPCSpawnSystem.Instance?.ActiveNPCs?
            .Where(n => !n.IsDead && n.HP > 0 && n.Name2 != currentPlayer.Name2)
            .OrderBy(_ => (float)Random.Shared.NextDouble())
            .Take(maxOpponents)
            .ToList() ?? new List<NPC>();

        if (allNPCs.Count < 2)
        {
            terminal.WriteLine(Loc.Get("inn.drinking_not_enough_patrons"), "red");
            await Pacing.Wait(1500);
            return;
        }

        currentPlayer.Gold -= 20;
        currentPlayer.DrinkingGamesToday++;
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("inn.drinking_remaining_today",
            GameConfig.MaxDrinkingGamesPerDay - currentPlayer.DrinkingGamesToday,
            GameConfig.MaxDrinkingGamesPerDay));

        // --- Intro ---
        terminal.ClearScreen();
        terminal.WriteLine("");
        WriteBoxHeader(Loc.Get("inn.drinking_contest"), "bright_yellow");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.drinking_jump_bar"));
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.drinking_challenge_shout"));
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("inn.drinking_silence"));
        await Pacing.Wait(600);
        terminal.Write("...");
        await Pacing.Wait(600);
        terminal.WriteLine("...");
        await Pacing.Wait(400);
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.drinking_rowdy_approach"));
        terminal.WriteLine("");

        // Show opponents joining
        var howdyLines = new[]
        {
            Loc.Get("inn.drinking_howdy1"),
            Loc.Get("inn.drinking_howdy2"),
            Loc.Get("inn.drinking_howdy3"),
            Loc.Get("inn.drinking_howdy4"),
            Loc.Get("inn.drinking_howdy5"),
            Loc.Get("inn.drinking_howdy6"),
            Loc.Get("inn.drinking_howdy7"),
            Loc.Get("inn.drinking_howdy8"),
            Loc.Get("inn.drinking_howdy9"),
            Loc.Get("inn.drinking_howdy10"),
        };

        foreach (var npc in allNPCs)
        {
            var line = howdyLines[Random.Shared.Next(0, howdyLines.Length)];
            line = string.Format(line, currentPlayer.Name2);
            terminal.SetColor("bright_green");
            terminal.Write($"  {npc.Name2}");
            terminal.SetColor("white");
            terminal.WriteLine(line);
            await Pacing.Wait(400);
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();

        // --- Drink Choice ---
        terminal.ClearScreen();
        terminal.WriteLine("");
        if (IsScreenReader)
        {
            terminal.WriteLine(Loc.Get("inn.drinking_choose_drink"));
            terminal.WriteLine("");
            WriteSRMenuOption("A", Loc.Get("inn.drink_ale"));
            WriteSRMenuOption("S", Loc.Get("inn.drink_stout"));
            WriteSRMenuOption("K", Loc.Get("inn.drink_bomber"));
        }
        else
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("inn.drinking_choose_drink"));
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.Write("  [A] ");
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.drink_ale_desc"));
            terminal.SetColor("bright_yellow");
            terminal.Write("  [S] ");
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.drink_stout_desc"));
            terminal.SetColor("bright_yellow");
            terminal.Write("  [K] ");
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.drink_bomber_desc"));
        }
        terminal.WriteLine("");

        string drinkName;
        int drinkStrength;
        string drinkReaction;
        var drinkChoice = (await GetChoice()).Trim().ToUpperInvariant();

        switch (drinkChoice)
        {
            case "S":
                drinkName = Loc.Get("inn.drinking_drink_stout");
                drinkStrength = 3;
                drinkReaction = Loc.Get("inn.drinking_reaction_stout");
                break;
            case "K":
                drinkName = Loc.Get("inn.drinking_drink_bomber");
                drinkStrength = 6;
                drinkReaction = Loc.Get("inn.drinking_reaction_bomber");
                break;
            default: // A or anything else
                drinkName = Loc.Get("inn.drinking_drink_ale");
                drinkStrength = 2;
                drinkReaction = Loc.Get("inn.drinking_reaction_ale");
                break;
        }

        terminal.SetColor("bright_white");
        terminal.WriteLine($"  {drinkName}!");
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine($"  {drinkReaction}");
        terminal.WriteLine("");
        await terminal.PressAnyKey();

        // --- Calculate soberness values ---
        // Based on original: (stamina + strength + charisma + 10) / 10, capped at 100
        long playerSoberness = Math.Min(100, (currentPlayer.Stamina + currentPlayer.Strength + currentPlayer.Constitution + 10) / 10);
        if (playerSoberness < 5) playerSoberness = 5; // minimum floor

        var opponents = new List<(string Name, long Soberness, bool Male)>();
        foreach (var npc in allNPCs)
        {
            long sob = Math.Min(100, (npc.Stamina + npc.Strength + npc.Constitution + 10) / 10);
            if (sob < 3) sob = 3;
            opponents.Add((npc.Name2, sob, npc.Sex == CharacterSex.Male));
        }

        // Rank and show favourite
        var allSob = opponents.Select(o => (o.Name, o.Soberness)).ToList();
        allSob.Add((currentPlayer.Name2, playerSoberness));
        allSob.Sort((a, b) => b.Soberness.CompareTo(a.Soberness));

        terminal.ClearScreen();
        terminal.WriteLine("");
        terminal.SetColor("bright_magenta");
        terminal.Write(Loc.Get("inn.drinking_favourite"));
        terminal.SetColor("bright_white");
        terminal.WriteLine($"{allSob[0].Name}!");
        terminal.WriteLine("");
        await terminal.PressAnyKey();

        // --- Main contest loop ---
        int round = 0;
        bool playerAlive = true;
        int playerRounds = 0;

        while (true)
        {
            round++;

            // Count remaining contestants
            int remaining = opponents.Count(o => o.Soberness > 0) + (playerAlive ? 1 : 0);
            if (remaining <= 1) break;

            terminal.ClearScreen();
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("inn.drinking_round", round, remaining));
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("inn.drinking_drink_name", drinkName));
            terminal.WriteLine("");

            // --- Player's turn ---
            if (playerAlive)
            {
                // Player chooses: drink or try to bow out
                terminal.SetColor("bright_white");
                terminal.WriteLine(Loc.Get("inn.drinking_soberness", GetSobernessBar(playerSoberness)));
                terminal.WriteLine("");
                terminal.SetColor("bright_yellow");
                terminal.Write("  [D]");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("inn.drinking_down"));
                terminal.SetColor("bright_yellow");
                terminal.Write("  [Q]");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("inn.drinking_bow_out"));
                terminal.WriteLine("");

                var action = (await terminal.GetInput(Loc.Get("inn.drinking_what_do"))).Trim().ToUpperInvariant();

                if (action == "Q")
                {
                    // CON check to bow out without embarrassment
                    int bowOutChance = 30 + (int)(currentPlayer.Constitution / 2);
                    if (bowOutChance > 80) bowOutChance = 80;
                    if (Random.Shared.Next(1, 101) <= bowOutChance)
                    {
                        terminal.SetColor("green");
                        terminal.WriteLine(Loc.Get("inn.drinking_bow_success1"));
                        terminal.WriteLine(Loc.Get("inn.drinking_bow_success2"));
                        terminal.SetColor("gray");
                        terminal.WriteLine(Loc.Get("inn.drinking_bow_success3"));
                        playerAlive = false;
                        playerRounds = round;
                        terminal.WriteLine("");
                        await terminal.PressAnyKey();
                        continue;
                    }
                    else
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("inn.drinking_bow_fail1"));
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("inn.drinking_bow_fail2"));
                        terminal.SetColor("gray");
                        terminal.WriteLine(Loc.Get("inn.drinking_bow_fail3"));
                        terminal.WriteLine("");
                        await Pacing.Wait(800);
                        // Falls through to drinking
                    }
                }

                // Drink!
                terminal.SetColor("bright_cyan");
                terminal.Write(Loc.Get("inn.drinking_take_beer"));
                await Pacing.Wait(300);
                terminal.Write(Loc.Get("inn.drinking_glugg"));
                await Pacing.Wait(200);
                terminal.Write(Loc.Get("inn.drinking_glugg"));
                await Pacing.Wait(200);
                terminal.WriteLine(Loc.Get("inn.drinking_glugg_end"));

                // Reduce soberness: random(23 + drinkStrength)
                long reduction = Random.Shared.Next(1, (22 + drinkStrength) + 1);
                playerSoberness -= reduction;

                if (playerSoberness <= 0)
                {
                    playerSoberness = 0;
                    playerAlive = false;
                    playerRounds = round;
                    terminal.WriteLine("");
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("inn.drinking_spinning"));
                    terminal.WriteLine(Loc.Get("inn.drinking_laughter"));
                    terminal.WriteLine(Loc.Get("inn.drinking_fall"));
                    terminal.SetColor("bright_red");
                    terminal.WriteLine(Loc.Get("inn.drinking_failed"));
                    terminal.WriteLine("");
                    await terminal.PressAnyKey();
                }
                else
                {
                    await Pacing.Wait(300);
                }
            }

            // --- Opponents' turns ---
            for (int i = 0; i < opponents.Count; i++)
            {
                var opp = opponents[i];
                if (opp.Soberness <= 0) continue;

                long oppReduction = Random.Shared.Next(1, (22 + drinkStrength) + 1);
                var newSob = opp.Soberness - oppReduction;

                if (playerAlive || round == playerRounds) // Only show if player is conscious
                {
                    terminal.SetColor("bright_green");
                    terminal.Write($"  {opp.Name}");
                    terminal.SetColor("white");
                    terminal.Write(opp.Male ? Loc.Get("inn.drinking_takes_his") : Loc.Get("inn.drinking_takes_her"));
                    await Pacing.Wait(200);
                    terminal.Write(Loc.Get("inn.drinking_glugg"));
                    await Pacing.Wait(150);
                    terminal.Write(Loc.Get("inn.drinking_glugg"));
                    await Pacing.Wait(150);
                    terminal.WriteLine(Loc.Get("inn.drinking_glugg_end"));

                    if (newSob <= 0)
                    {
                        terminal.SetColor("yellow");
                        terminal.Write($"  {opp.Name}");
                        terminal.SetColor("white");
                        terminal.WriteLine(Loc.Get("inn.drinking_opp_reels"));
                        terminal.SetColor("gray");
                        terminal.WriteLine(Loc.Get("inn.drinking_opp_falls", opp.Name));
                        terminal.SetColor("bright_yellow");
                        terminal.WriteLine(Loc.Get("inn.drinking_bites_dust"));
                        terminal.WriteLine("");
                        await Pacing.Wait(500);
                    }
                }

                opponents[i] = (opp.Name, Math.Max(0, newSob), opp.Male);
            }

            // --- Soberness report ---
            if (playerAlive)
            {
                terminal.WriteLine("");
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("inn.drinking_soberness_eval"));
                terminal.WriteLine("");
                terminal.SetColor("bright_cyan");
                terminal.Write(Loc.Get("inn.drinking_you_dash"));
                terminal.SetColor("white");
                terminal.WriteLine(GetDrunkComment(playerSoberness));

                foreach (var opp in opponents)
                {
                    if (opp.Soberness > 0)
                    {
                        terminal.SetColor("bright_green");
                        terminal.Write($"  {opp.Name} - ");
                        terminal.SetColor("white");
                        terminal.WriteLine(GetDrunkComment(opp.Soberness));
                    }
                }

                terminal.WriteLine("");
                await terminal.PressAnyKey();
            }

            // Check if contest is over
            remaining = opponents.Count(o => o.Soberness > 0) + (playerAlive ? 1 : 0);
            if (remaining <= 1) break;
        }

        // --- Results ---
        terminal.ClearScreen();
        terminal.WriteLine("");
        WriteBoxHeader(Loc.Get("inn.contest_results"), "bright_yellow");
        terminal.WriteLine("");

        // Determine winner
        string winnerName = "";
        if (playerAlive)
        {
            winnerName = currentPlayer.Name2;
        }
        else
        {
            var npcWinner = opponents.FirstOrDefault(o => o.Soberness > 0);
            if (npcWinner.Name != null)
                winnerName = npcWinner.Name;
        }

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.contest_lasted", round, drinkName));
        terminal.WriteLine("");

        if (playerAlive)
        {
            // Player won!
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.contest_congrats"));
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.contest_stayed_sober"));
            terminal.SetColor("bright_yellow");
            terminal.Write(Loc.Get("inn.contest_three_cheers"));
            await Pacing.Wait(400);
            terminal.Write(Loc.Get("inn.drinking_hooray"));
            await Pacing.Wait(400);
            terminal.Write(Loc.Get("inn.drinking_hooray"));
            await Pacing.Wait(400);
            terminal.WriteLine(Loc.Get("inn.drinking_hooray_end"));
            terminal.WriteLine("");

            // XP reward: level * 700 (from original Pascal)
            long xpReward = currentPlayer.Level * 700;
            long goldReward = 50 + currentPlayer.Level * 10;
            currentPlayer.Experience += xpReward;
            currentPlayer.Gold += goldReward;

            terminal.SetColor("bright_white");
            terminal.WriteLine(Loc.Get("inn.contest_xp_reward", xpReward));
            terminal.WriteLine(Loc.Get("inn.contest_gold_reward", goldReward));

            currentPlayer.Statistics?.RecordGoldChange(currentPlayer.Gold);
        }
        else
        {
            // Player lost
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.contest_passed_out", playerRounds));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.contest_headache"));

            if (!string.IsNullOrEmpty(winnerName))
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("inn.contest_winner", winnerName, round));
            }
            else
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.contest_no_winner"));
            }

            // Small consolation XP for participating
            long consolationXP = currentPlayer.Level * 100;
            currentPlayer.Experience += consolationXP;
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.contest_consolation_xp", consolationXP));
        }

        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Get a soberness bar visual indicator
    /// </summary>
    private static string GetSobernessBar(long soberness)
    {
        int bars = (int)(soberness / 5);
        if (bars < 0) bars = 0;
        if (bars > 20) bars = 20;
        string filled = new string('#', bars);
        string empty = new string('-', 20 - bars);
        string label;
        if (soberness > 60) label = Loc.Get("inn.sober_sober");
        else if (soberness > 40) label = Loc.Get("inn.sober_tipsy");
        else if (soberness > 20) label = Loc.Get("inn.sober_dizzy");
        else if (soberness > 5) label = Loc.Get("inn.sober_wasted");
        else label = Loc.Get("inn.sober_blind_drunk");
        return $"[{filled}{empty}] {soberness}% - {label}";
    }

    /// <summary>
    /// Get a drunk comment based on soberness level (from original Pascal Drunk_Comment)
    /// </summary>
    private static string GetDrunkComment(long soberness)
    {
        if (soberness <= 0) return Loc.Get("inn.drunk_blind");
        if (soberness <= 1) return Loc.Get("inn.drunk_level1");
        if (soberness <= 4) return Loc.Get("inn.drunk_level4");
        if (soberness <= 8) return Loc.Get("inn.drunk_level8");
        if (soberness <= 12) return Loc.Get("inn.drunk_level12");
        if (soberness <= 15) return Loc.Get("inn.drunk_level15");
        if (soberness <= 18) return Loc.Get("inn.drunk_level18");
        if (soberness <= 24) return Loc.Get("inn.drunk_level24");
        if (soberness <= 30) return Loc.Get("inn.drunk_level30");
        if (soberness <= 35) return Loc.Get("inn.drunk_level35");
        if (soberness <= 40) return Loc.Get("inn.drunk_level40");
        if (soberness <= 50) return Loc.Get("inn.drunk_level50");
        if (soberness <= 55) return Loc.Get("inn.drunk_level55");
        if (soberness <= 60) return Loc.Get("inn.drunk_level60");
        return Loc.Get("inn.drunk_level_high");
    }
    
    /// <summary>
    /// Listen to rumors
    /// </summary>
    private async Task ListenToRumors()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.tavern_gossip"), "bright_yellow");
        terminal.WriteLine("");

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("inn.gossip_lean_back"));
        terminal.WriteLine("");

        var gossip = NewsSystem.Instance?.GetRecentGossip(4) ?? new List<string>();

        if (gossip.Count > 0)
        {
            var gossipPrefixes = new[]
            {
                Loc.Get("inn.gossip_prefix1"),
                Loc.Get("inn.gossip_prefix2"),
                Loc.Get("inn.gossip_prefix3"),
                Loc.Get("inn.gossip_prefix4"),
                Loc.Get("inn.gossip_prefix5"),
                Loc.Get("inn.gossip_prefix6"),
                Loc.Get("inn.gossip_prefix7"),
            };

            foreach (var item in gossip)
            {
                terminal.SetColor("white");
                var text = NewsSystem.SpokenNews(item);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var prefix = gossipPrefixes[Random.Shared.Next(0, gossipPrefixes.Length)];
                terminal.Write($"  {prefix} ");
                terminal.SetColor("bright_white");
                // 1.3.24: the text keeps its first letter (most begin with a name) and wraps at 79 columns
                var rows = UIHelper.WordWrap($"{text}\"", UIHelper.WrapWidth - 2, TextWidth.Width(prefix) + 1);
                terminal.WriteLine(rows[0]);
                foreach (var row in rows.Skip(1)) terminal.WriteLine($"  {row}");
                terminal.WriteLine("");
            }
        }
        else
        {
            // Fallback to static rumors when no simulation events exist yet
            var staticRumors = new[]
            {
                Loc.Get("inn.static_rumor1"),
                Loc.Get("inn.static_rumor2"),
                Loc.Get("inn.static_rumor3"),
                Loc.Get("inn.static_rumor4"),
                Loc.Get("inn.static_rumor5"),
            };

            terminal.SetColor("white");
            for (int i = 0; i < 3; i++)
            {
                terminal.WriteLine($"  {staticRumors[Random.Shared.Next(0, staticRumors.Length)]}");
                terminal.WriteLine("");
            }
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Talk to X-bit, the bartender. Offers drinks, rumors, and NPC intel.
    /// </summary>
    private async Task TalkToBartender()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.bartender_header"), "bright_yellow");
        terminal.WriteLine("");

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("inn.bartender_desc"));
        terminal.WriteLine("");

        // Random greeting
        var greetings = new[]
        {
            Loc.Get("inn.bartender_greeting1"),
            Loc.Get("inn.bartender_greeting2"),
            Loc.Get("inn.bartender_greeting3"),
        };
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"{Loc.Get("inn.bartender_name")}: {greetings[Random.Shared.Next(greetings.Length)]}");
        terminal.WriteLine("");

        // Menu
        if (IsScreenReader)
        {
            WriteSRMenuOption("1", Loc.Get("inn.bartender_option_drink"));
            WriteSRMenuOption("2", Loc.Get("inn.bartender_option_rumors"));
            WriteSRMenuOption("3", Loc.Get("inn.bartender_option_ask_about"));
            WriteSRMenuOption("0", Loc.Get("inn.bartender_option_leave"));
        }
        else
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("1");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.bartender_option_drink"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("2");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.bartender_option_rumors"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("3");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.bartender_option_ask_about"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("0");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.bartender_option_leave"));
        }
        terminal.WriteLine("");

        var choice = (await GetChoice()).Trim();

        switch (choice)
        {
            case "1":
                await BuyDrink();
                break;
            case "2":
                await BartenderRumors();
                break;
            case "3":
                await BartenderAskAbout();
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Bartender shares a rumor based on game state.
    /// </summary>
    private async Task BartenderRumors()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.bartender_header"), "bright_yellow");
        terminal.WriteLine("");

        terminal.SetColor("bright_yellow");
        string rumor = GetBartenderRumor();
        UIHelper.WriteWrapped(terminal, $"{Loc.Get("inn.bartender_name")}: {rumor}");
        terminal.WriteLine("");

        await terminal.PressAnyKey();
    }

    private int bartenderRumorsTold = 0;

    /// <summary>
    /// 1.3.24: what the bartender says next. He goes round everything he has to say today, in this order:
    /// Old Gods -> companions -> marriage -> NPC death -> random wisdom. He used to stop at the first, so
    /// until every Old God was dealt with he never said anything but the hint on the next one.
    /// </summary>
    private string GetBartenderRumor()
    {
        var topics = new List<string>();
        if (GetBartenderGodHint() is { } hint) topics.Add(hint);
        topics.AddRange(GetBartenderTownTalk());
        return topics[bartenderRumorsTold++ % topics.Count];
    }

    /// <summary>The hint on the next Old God, or null when none is left.</summary>
    private string? GetBartenderGodHint()
    {
        var story = StoryProgressionSystem.Instance;

        // Check Old God progression
        if (story != null)
        {
            // Map gods to their floors in order
            var godFloorMap = new (OldGodType God, int Floor, string Name)[]
            {
                (OldGodType.Maelketh, 25, "Maelketh"),
                (OldGodType.Veloura, 40, "Veloura"),
                (OldGodType.Thorgrim, 55, "Thorgrim"),
                (OldGodType.Noctura, 70, "Noctura"),
                (OldGodType.Aurelion, 85, "Aurelion"),
                (OldGodType.Terravok, 95, "Terravok"),
                (OldGodType.Manwe, 100, "Manwe"),
            };

            bool anyDefeated = false;
            foreach (var entry in godFloorMap)
            {
                if (story.OldGodStates.TryGetValue(entry.God, out var state) && state.Status == GodStatus.Defeated)
                {
                    anyDefeated = true;
                    continue;
                }

                // Found the next undefeated god
                if (anyDefeated)
                {
                    // Aurelion's site is the Temple's Deep Temple, not a dungeon floor
                    if (entry.God == OldGodType.Aurelion)
                        return Loc.Get("inn.bartender_rumor_next_god_temple");
                    // Hint about the next god
                    return Loc.Get("inn.bartender_rumor_next_god", entry.Floor, entry.Name);
                }
                else
                {
                    // No gods defeated yet -- hint about floor 25
                    return Loc.Get("inn.bartender_rumor_floor25");
                }
            }
        }
        return null;
    }

    /// <summary>What he says of the player's companions, the marriage and the dead, and a piece of tavern wisdom (always one).</summary>
    private List<string> GetBartenderTownTalk()
    {
        var talk = new List<string>();

        // Check for recruited companions
        var companions = CompanionSystem.Instance?.GetRecruitedCompanions()?.ToList();
        if (companions != null && companions.Count > 0)
        {
            // Pick a random recruited companion to comment on
            var comp = companions[Random.Shared.Next(companions.Count)];
            string key = comp.Id switch
            {
                CompanionId.Aldric => "inn.bartender_rumor_companion_aldric",
                CompanionId.Vex => "inn.bartender_rumor_companion_vex",
                CompanionId.Lyris => "inn.bartender_rumor_companion_lyris",
                CompanionId.Mira => "inn.bartender_rumor_companion_mira",
                CompanionId.Melodia => "inn.bartender_rumor_companion_melodia",
                _ => "inn.bartender_rumor_wisdom1",
            };
            talk.Add(Loc.Get(key));
        }

        // Check for marriage
        if (currentPlayer.IsMarried && !string.IsNullOrEmpty(currentPlayer.SpouseName))
        {
            talk.Add(Loc.Get("inn.bartender_rumor_married", currentPlayer.SpouseName));
        }

        // Check for recent NPC death
        var npcs = NPCSpawnSystem.Instance?.ActiveNPCs;
        if (npcs != null)
        {
            var recentlyDead = npcs.FirstOrDefault(n => n.IsDead);
            if (recentlyDead != null)
            {
                talk.Add(Loc.Get("inn.bartender_rumor_death", recentlyDead.Name2));
            }
        }

        // Random tavern wisdom
        var wisdomKeys = new[]
        {
            Loc.Get("inn.bartender_rumor_wisdom1"),
            Loc.Get("inn.bartender_rumor_wisdom2"),
            Loc.Get("inn.bartender_rumor_wisdom3"),
            Loc.Get("inn.bartender_rumor_wisdom4"),
            Loc.Get("inn.bartender_rumor_wisdom5"),
            Loc.Get("inn.bartender_rumor_wisdom6"),
        };
        talk.Add(wisdomKeys[Random.Shared.Next(wisdomKeys.Length)]);
        return talk;
    }

    /// <summary>
    /// Bartender shares what he knows about a named NPC.
    /// </summary>
    private async Task BartenderAskAbout()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.bartender_header"), "bright_yellow");
        terminal.WriteLine("");

        terminal.SetColor("white");
        var nameInput = (await terminal.GetInput(Loc.Get("inn.bartender_ask_prompt"))).Trim();

        if (string.IsNullOrWhiteSpace(nameInput))
            return;

        terminal.WriteLine("");

        // Special case: asking about Seth Able
        if (nameInput.Equals("Seth", StringComparison.OrdinalIgnoreCase) ||
            nameInput.Equals("Seth Able", StringComparison.OrdinalIgnoreCase))
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"{Loc.Get("inn.bartender_name")}: {Loc.Get("inn.bartender_ask_seth")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        // Special case: asking about the bartender
        if (nameInput.Equals("X-bit", StringComparison.OrdinalIgnoreCase) ||
            nameInput.Equals("Xbit", StringComparison.OrdinalIgnoreCase) ||
            nameInput.Equals("Bartender", StringComparison.OrdinalIgnoreCase))
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"{Loc.Get("inn.bartender_name")}: {Loc.Get("inn.bartender_ask_self")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        // Look up the NPC
        var npc = NPCSpawnSystem.Instance?.GetNPCByName(nameInput, includeDead: true);

        if (npc == null)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"{Loc.Get("inn.bartender_name")}: {Loc.Get("inn.bartender_ask_nobody")}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        // NPC found -- bartender shares info
        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"{Loc.Get("inn.bartender_name")}: {Loc.Get("inn.bartender_ask_name", npc.Name2)}");
        terminal.WriteLine("");

        // Check if dead
        if (npc.IsDead)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("inn.bartender_ask_dead", npc.Name2)}");
            terminal.WriteLine("");
            await terminal.PressAnyKey();
            return;
        }

        // Class and level
        string archetype = !string.IsNullOrEmpty(npc.Archetype) ? Loc.Get("inn.bartender_ask_archetype", npc.Archetype) : "";
        terminal.SetColor("white");
        terminal.WriteLine($"  {Loc.Get("inn.bartender_ask_class", npc.ClassName, npc.Level, archetype)}");

        // Faction
        if (npc.NPCFaction != null)
        {
            string factionLine = npc.NPCFaction.Value switch
            {
                Faction.TheCrown => Loc.Get("inn.bartender_ask_faction_crown"),
                Faction.TheShadows => Loc.Get("inn.bartender_ask_faction_shadows"),
                Faction.TheFaith => Loc.Get("inn.bartender_ask_faction_faith"),
                _ => Loc.Get("inn.bartender_ask_no_faction"),
            };
            terminal.SetColor("cyan");
            terminal.WriteLine($"  {factionLine}");
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("inn.bartender_ask_no_faction")}");
        }

        // Location
        if (!string.IsNullOrEmpty(npc.CurrentLocation))
        {
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("inn.bartender_ask_location", npc.CurrentLocation)}");
        }

        // Mood
        string moodLine;
        if (npc.Darkness > npc.Chivalry + 200)
            moodLine = Loc.Get("inn.bartender_ask_mood_dark");
        else if (npc.Chivalry > npc.Darkness + 200)
            moodLine = Loc.Get("inn.bartender_ask_mood_bright");
        else
            moodLine = Loc.Get("inn.bartender_ask_mood_normal");

        terminal.SetColor("gray");
        terminal.WriteLine($"  {moodLine}");
        terminal.WriteLine("");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Rest at table for minor healing
    /// </summary>
    private async Task RestAtTable()
    {
        terminal.WriteLine(Loc.Get("inn.rest_quiet_corner"), "green");
        await Pacing.Wait(2000);

        // Groggo's Shadow Blessing fades on rest (v0.41.0); 1.2.0: OnRest clears it and recalculates
        if (currentPlayer.GroggoShadowBlessingDex > 0)
            terminal.WriteLine(Loc.Get("inn.rest_shadow_fades"), "gray");
        currentPlayer.OnRest();   // 1.2.0: a rest ends the rest buffs

        // Blood Price rest penalty — dark memories reduce rest effectiveness
        float restEfficiency = 1.0f;
        if (currentPlayer.MurderWeight >= 6f) restEfficiency = 0.50f;
        else if (currentPlayer.MurderWeight >= 3f) restEfficiency = 0.75f;

        // Recover 50% of missing HP and mana
        long missingHP = currentPlayer.MaxHP - currentPlayer.HP;
        long missingMana = currentPlayer.MaxMana - currentPlayer.Mana;
        var healing = (long)(missingHP * 0.50f * restEfficiency);
        var manaRecovery = (long)(missingMana * 0.50f * restEfficiency);

        if (healing > 0 || manaRecovery > 0)
        {
            if (healing > 0)
            {
                currentPlayer.HP += healing;
                terminal.WriteLine(Loc.Get("inn.rest_recover_hp", healing), "green");
            }
            if (manaRecovery > 0)
            {
                currentPlayer.Mana += manaRecovery;
                terminal.WriteLine(Loc.Get("inn.rest_recover_mana", manaRecovery), "blue");
            }
            if (restEfficiency < 1.0f)
            {
                terminal.SetColor("dark_red");
                terminal.WriteLine(Loc.Get("inn.rest_dark_memories"));
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("inn.rest_full_health"), "white");
        }

        // Reduce fatigue from inn rest (single-player only)
        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode && currentPlayer.Fatigue > 0)
        {
            int oldFatigue = currentPlayer.Fatigue;
            currentPlayer.Fatigue = Math.Max(0, currentPlayer.Fatigue - GameConfig.FatigueReductionInnRest);
            if (currentPlayer.Fatigue < oldFatigue)
                terminal.WriteLine(Loc.Get("inn.rest_fatigue_reduced", oldFatigue - currentPlayer.Fatigue), "bright_green");
        }

        // v1.1.15: Mental, once a day; more with an NPC friend at the table (InnTable and InnFriend share the day).
        int mentalBeforeTable = currentPlayer.Mental;
        MentalUi.ReportGain(terminal, currentPlayer, mentalBeforeTable, MentalSystem.ApplyInnTable(currentPlayer, GetLiveNPCsAtLocation()));

        // Check for dreams during rest (nightmares take priority if MurderWeight > 0)
        var dream = DreamSystem.Instance.GetDreamForRest(currentPlayer, 0);
        if (dream != null)
        {
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.SetColor("dark_magenta");
            terminal.WriteLine(Loc.Get("inn.rest_dream_begins"));
            terminal.WriteLine("");
            await Pacing.Wait(1500);

            await ShowRestDream(dream);
            await terminal.PressAnyKey();
        }
        else
        {
            await Pacing.Wait(2000);
            await terminal.PressAnyKey();
        }
    }

    /// <summary>A night in a room closes a bleeding wound left from a fight or a trap, and says so.</summary>
    private void StopBleedingOvernight()
    {
        if (!currentPlayer.HasStatus(StatusEffect.Bleeding)) return;
        currentPlayer.RemoveStatus(StatusEffect.Bleeding);
        terminal.WriteLine(Loc.Get("status.end_bleeding", currentPlayer.DisplayName), "green");
    }

    /// <summary>
    /// Sleep at the Inn to advance the day (single-player only).
    /// Full HP/Mana/Stamina recovery, dreams, no Well-Rested bonus (that's Home-only).
    /// </summary>
    private async Task SleepAtInn()
    {
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode || currentPlayer == null)
            return;

        if (!DailySystemManager.CanRestForNight(currentPlayer))
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.sleep_not_late"));
            await terminal.WaitForKey();
            return;
        }

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("inn.sleep_room_shown"), "gray");
        await Pacing.Wait(1500);
        terminal.WriteLine(Loc.Get("inn.sleep_settle_in"), "gray");
        await Pacing.Wait(1500);

        // Full HP/Mana/Stamina recovery with Blood Price penalty
        float restEfficiency = 1.0f;
        if (currentPlayer.MurderWeight >= 6f) restEfficiency = 0.50f;
        else if (currentPlayer.MurderWeight >= 3f) restEfficiency = 0.75f;

        long healAmount = (long)((currentPlayer.MaxHP - currentPlayer.HP) * restEfficiency);
        long manaAmount = (long)((currentPlayer.MaxMana - currentPlayer.Mana) * restEfficiency);
        long staminaAmount = (long)((currentPlayer.MaxCombatStamina - currentPlayer.CurrentCombatStamina) * restEfficiency);
        currentPlayer.HP = Math.Min(currentPlayer.MaxHP, currentPlayer.HP + healAmount);
        currentPlayer.Mana = Math.Min(currentPlayer.MaxMana, currentPlayer.Mana + manaAmount);
        currentPlayer.CurrentCombatStamina = Math.Min(currentPlayer.MaxCombatStamina, currentPlayer.CurrentCombatStamina + staminaAmount);
        StopBleedingOvernight();

        // v0.61.3: refill companion + NPC-teammate potion stashes when the
        // player sleeps at the Inn. Pre-fix the comment on
        // RefillCompanionPotions claimed "called on recruit, rest, new day"
        // but only the recruit caller existed -- party AI auto-heal stash
        // monotonically decreased over a character's lifetime once burned.
        CompanionSystem.Instance?.RefillAllPartyPotions(currentPlayer);

        // v0.65.3: a night's sleep also heals the party to full (player report: companions/team NPCs
        // never recovered HP in town, forcing dungeon trips just to hand them potions).
        CompanionSystem.Instance?.RestoreAllPartyHP(currentPlayer, terminal);

        // 1.3.24: told in the order it happens: asleep, the dreams, the new day (named once, by the daily reset), awake
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("inn.sleep_drift_off"), "gray");
        await Pacing.Wait(2000);

        if (currentPlayer.MurderWeight >= 3f)
        {
            terminal.WriteLine(Loc.Get("inn.sleep_dark_memories"), "dark_red");
        }

        // Check for dreams
        var dream = DreamSystem.Instance.GetDreamForRest(currentPlayer, 0);
        if (dream != null)
        {
            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.SetColor("dark_magenta");
            terminal.WriteLine(Loc.Get("inn.sleep_dreams_unfold"));
            terminal.WriteLine("");
            await Pacing.Wait(1500);

            await ShowRestDream(dream);
        }

        // v1.1.15: a night's sleep eases the mind (no daily flag beyond the sleep itself).
        int mentalBeforeSleep = currentPlayer.Mental;
        MentalUi.ReportGain(terminal, currentPlayer, mentalBeforeSleep, MentalSystem.Change(currentPlayer, GameConfig.MentalInnSleepGain));

        // Advance to morning
        await DailySystemManager.Instance.RestAndAdvanceToMorning(currentPlayer);

        if (restEfficiency >= 1.0f)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.sleep_refreshed"));
        }
        else
        {
            terminal.SetColor("green");
            if (currentPlayer.IsManaClass)
                terminal.WriteLine(Loc.Get("inn.sleep_recover_mana", healAmount, manaAmount, (int)(restEfficiency * 100)));
            else
                terminal.WriteLine(Loc.Get("inn.sleep_recover_stamina", healAmount, staminaAmount, (int)(restEfficiency * 100)));
        }
        await Pacing.Wait(1500);

        await terminal.WaitForKey();
    }

    /// <summary>
    /// Order food — multiple dishes with temporary combat buffs (replaces old +5 stamina exploit).
    /// Only one food buff active at a time; limit 3 meals per day.
    /// Prices scale with level: basePrice + level * 2.
    /// </summary>
    private async Task OrderFood()
    {
        const int maxMealsPerDay = 3;
        if (currentPlayer.MealsToday >= maxMealsPerDay)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.bartender_enough_food"));
            await terminal.PressAnyKey();
            return;
        }

        int level = currentPlayer.Level;

        // Base prices scale with level
        long priceStew = 15 + level * 2;
        long priceDragonSteak = 50 + level * 2;
        long priceHoneyBread = 35 + level * 2;
        long priceIronRations = 40 + level * 2;
        long priceMushroomSoup = 45 + level * 2;
        long priceMysteryMeat = 25 + level * 2;

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("inn.food_header"), "bright_yellow");
        terminal.WriteLine("");

        if (currentPlayer.HasActiveFoodBuff)
        {
            string activeName = currentPlayer.FoodBuffType switch
            {
                1 => Loc.Get("inn.food_name_dragon_steak"), 2 => Loc.Get("inn.food_name_honey_bread"), 3 => Loc.Get("inn.food_name_iron_rations"),
                4 => Loc.Get("inn.food_name_mushroom_soup"), 5 => Loc.Get("inn.food_name_food_poisoning"), _ => Loc.Get("inn.food_name_food")
            };
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.food_active_buff", activeName, currentPlayer.FoodBuffCombats));
            terminal.WriteLine(Loc.Get("inn.food_replace_warning"));
            terminal.WriteLine("");
        }

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.food_meals_remaining", maxMealsPerDay - currentPlayer.MealsToday));
        terminal.WriteLine("");

        // Menu
        terminal.SetColor("bright_cyan");
        terminal.Write("  [1] "); terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.food_menu_stew", priceStew));
        terminal.SetColor("bright_cyan");
        terminal.Write("  [2] "); terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.food_menu_dragon_steak", priceDragonSteak));
        terminal.SetColor("bright_cyan");
        terminal.Write("  [3] "); terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.food_menu_honey_bread", priceHoneyBread));
        terminal.SetColor("bright_cyan");
        terminal.Write("  [4] "); terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.food_menu_iron_rations", priceIronRations));
        terminal.SetColor("bright_cyan");
        terminal.Write("  [5] "); terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.food_menu_mushroom_soup", priceMushroomSoup));
        terminal.SetColor("bright_cyan");
        terminal.Write("  [6] "); terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.food_menu_mystery_meat", priceMysteryMeat));
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.Write("  [R] "); terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("inn.food_return"));
        terminal.WriteLine("");

        string choice = await GetChoice();
        if (string.IsNullOrWhiteSpace(choice) || choice.ToUpper() == "R") return;

        long basePrice;
        string dishName;
        int buffType = 0;
        int buffCombats = 5;
        float buffValue = 0f;
        bool isHealOnly = false;

        switch (choice)
        {
            case "1":
                basePrice = priceStew;
                dishName = Loc.Get("inn.food_name_stew");
                isHealOnly = true;
                break;
            case "2":
                basePrice = priceDragonSteak;
                dishName = Loc.Get("inn.food_name_dragon_steak");
                buffType = 1; // +damage
                buffValue = 0.10f;
                break;
            case "3":
                basePrice = priceHoneyBread;
                dishName = Loc.Get("inn.food_name_honey_bread");
                buffType = 2; // +defense
                buffValue = 0.10f;
                break;
            case "4":
                basePrice = priceIronRations;
                dishName = Loc.Get("inn.food_name_iron_rations");
                buffType = 3; // +maxHP
                buffValue = 0.15f;
                break;
            case "5":
                basePrice = priceMushroomSoup;
                dishName = Loc.Get("inn.food_name_mushroom_soup");
                buffType = 4; // +spell damage
                buffValue = 0.15f;
                break;
            case "6":
                basePrice = priceMysteryMeat;
                dishName = Loc.Get("inn.food_name_mystery_meat");
                // Random effect resolved after purchase
                break;
            default:
                return;
        }

        var (kingTax, cityTax, totalWithTax) = CityControlSystem.CalculateTaxedPrice(basePrice);

        if (currentPlayer.Gold < totalWithTax)
        {
            terminal.WriteLine(Loc.Get("ui.not_enough_gold_meal"), "red");
            await Pacing.Wait(2000);
            return;
        }

        // Show tax breakdown and deduct gold
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, dishName, basePrice);
        currentPlayer.Gold -= totalWithTax;
        CityControlSystem.Instance.ProcessSaleTax(basePrice);
        currentPlayer.Statistics?.RecordGoldSpent(totalWithTax);
        currentPlayer.MealsToday++;

        terminal.WriteLine("");

        if (isHealOnly)
        {
            // Hearty Stew: restore 10% HP, no combat buff
            long healAmount = Math.Max(1, currentPlayer.MaxHP / 10);
            long actualHeal = Math.Min(healAmount, currentPlayer.MaxHP - currentPlayer.HP);
            if (actualHeal > 0)
            {
                currentPlayer.HP += actualHeal;
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("inn.food_stew_eat", actualHeal));
            }
            else
            {
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("inn.food_stew_full"));
            }
            await terminal.PressAnyKey();
            return;
        }

        // Mystery Meat: resolve random effect
        if (choice == "6")
        {
            int roll = Random.Shared.Next(6); // 0-5
            switch (roll)
            {
                case 0: // Heals like stew
                    long mysteryHeal = Math.Max(1, currentPlayer.MaxHP / 10);
                    long actualMysteryHeal = Math.Min(mysteryHeal, currentPlayer.MaxHP - currentPlayer.HP);
                    if (actualMysteryHeal > 0) currentPlayer.HP += actualMysteryHeal;
                    terminal.SetColor("green");
                    terminal.WriteLine(Loc.Get("inn.food_mystery_heal", actualMysteryHeal));
                    await terminal.PressAnyKey();
                    return;
                case 1: buffType = 1; buffValue = 0.10f; dishName = Loc.Get("inn.food_mystery_dragon"); break;
                case 2: buffType = 2; buffValue = 0.10f; dishName = Loc.Get("inn.food_mystery_honey"); break;
                case 3: buffType = 3; buffValue = 0.15f; dishName = Loc.Get("inn.food_mystery_rations"); break;
                case 4: buffType = 4; buffValue = 0.15f; dishName = Loc.Get("inn.food_mystery_mushroom"); break;
                case 5: // Food poisoning!
                    buffType = 5; buffValue = -0.05f; buffCombats = 3;
                    dishName = Loc.Get("inn.food_mystery_poison");
                    break;
            }
        }

        // Apply food buff (replaces any existing food buff)
        currentPlayer.FoodBuffType = buffType;
        currentPlayer.FoodBuffCombats = buffCombats;
        currentPlayer.FoodBuffValue = buffValue;

        // Display result
        switch (buffType)
        {
            case 1:
                terminal.SetColor("bright_red");
                terminal.WriteLine(Loc.Get("inn.food_buff_damage", dishName));
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.food_buff_damage_desc", buffCombats));
                break;
            case 2:
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("inn.food_buff_defense", dishName));
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.food_buff_defense_desc", buffCombats));
                break;
            case 3:
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("inn.food_buff_maxhp", dishName));
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.food_buff_maxhp_desc", buffCombats));
                break;
            case 4:
                terminal.SetColor("bright_magenta");
                terminal.WriteLine(Loc.Get("inn.food_buff_spell", dishName));
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.food_buff_spell_desc", buffCombats));
                break;
            case 5:
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("inn.food_poison"));
                terminal.SetColor("dark_red");
                terminal.WriteLine(Loc.Get("inn.food_poison_desc", buffCombats));
                break;
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Approach potential companions in the inn
    /// </summary>
    private async Task ApproachCompanions()
    {
        var recruitableCompanions = CompanionSystem.Instance.GetRecruitableCompanions(currentPlayer.Level).ToList();

        if (!recruitableCompanions.Any())
        {
            terminal.WriteLine(Loc.Get("inn.no_companions_available"), "gray");
            await terminal.PressAnyKey();
            return;
        }

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("inn.companions"), "bright_magenta");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.companions_watching"));
        terminal.WriteLine("");

        int index = 1;
        foreach (var companion in recruitableCompanions)
        {
            terminal.SetColor("yellow");
            terminal.Write($"[{index}] ");
            terminal.SetColor("bright_cyan");
            terminal.Write($"{companion.Name} - {companion.LocTitle}");
            terminal.SetColor("gray");
            terminal.WriteLine($" ({RoleName(companion.CombatRole)})");
            terminal.SetColor("dark_gray");
            terminal.WriteLine($"    {companion.LocDescription.Substring(0, Math.Min(70, companion.LocDescription.Length))}...");
            terminal.WriteLine("    " + Loc.Get("inn.recruit_req_trust", companion.RecruitLevel, companion.TrustLevel));
            terminal.WriteLine("");
            index++;
        }

        terminal.SetColor("bright_yellow");
        terminal.Write("[0]");
        terminal.SetColor("yellow");
        terminal.WriteLine($" {Loc.Get("inn.return_to_bar")}");
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("inn.approach_who"));

        if (int.TryParse(choice, out int selection) && selection > 0 && selection <= recruitableCompanions.Count)
        {
            var selectedCompanion = recruitableCompanions[selection - 1];
            await AttemptCompanionRecruitment(selectedCompanion);
        }
    }

    /// <summary>
    /// Attempt to recruit a specific companion
    /// </summary>
    private async Task AttemptCompanionRecruitment(Companion companion)
    {
        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.you_approach", companion.Name, companion.LocTitle));
        terminal.WriteLine("");

        // Show companion's introduction from DialogueHints
        terminal.SetColor("white");
        if (companion.DialogueHints.Length > 0)
        {
            UIHelper.WriteWrapped(terminal, $"\"{companion.LocDialogueHint(0)}\"");   // v1.2.5: fits 79 columns
        }
        else
        {
            terminal.WriteLine(Loc.Get("inn.greetings_traveler"));
        }
        terminal.WriteLine("");

        // Show companion details
        terminal.SetColor("gray");
        WriteUnder("", Loc.Get("inn.background_label", companion.LocBackstory));   // v1.2.5: fits 79 columns
        terminal.WriteLine("");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.combat_role_label", RoleName(companion.CombatRole)));
        WriteUnder("", Loc.Get("inn.abilities_label", companion.StartingAbilities));   // v1.2.5: fits 79 columns
        terminal.WriteLine("");

        terminal.SetColor("bright_yellow");
        if (IsScreenReader)
        {
            terminal.WriteLine($"R. {Loc.Get("inn.recruit_companion")}");
            terminal.WriteLine($"T. {Loc.Get("inn.talk_more")}");
            terminal.WriteLine($"0. {Loc.Get("inn.leave_them_be")}");
        }
        else
        {
            terminal.WriteLine($"[R] {Loc.Get("inn.recruit_companion")}");
            terminal.WriteLine($"[T] {Loc.Get("inn.talk_more")}");
            terminal.WriteLine($"[0] {Loc.Get("inn.leave_them_be")}");
        }
        terminal.WriteLine("");

        var choice = await GetChoice();

        switch (choice.ToUpper())
        {
            case "R":
                bool success = await CompanionSystem.Instance.RecruitCompanion(companion.Id, currentPlayer, terminal);
                if (success)
                {
                    terminal.SetColor("bright_green");
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("inn.companion_joined", companion.Name));
                    if (companion.IsActive)
                        terminal.WriteLine(Loc.Get("inn.companion_fight_by_side"));
                    terminal.WriteLine("");
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("inn.companion_die_warning"));
                }
                break;

            case "T":
                terminal.WriteLine("");
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("inn.companion_shares_story", companion.Name));
                terminal.WriteLine("");
                terminal.SetColor("white");
                string story = companion.Id == CompanionId.Vex ? Loc.Get("inn.tales_vex_apple") : companion.LocDialogueHint(1);
                UIHelper.WriteWrapped(terminal, $"\"{story}\"");
                if (!string.IsNullOrEmpty(companion.PersonalQuestDescription))
                {
                    terminal.WriteLine("");
                    terminal.SetColor("bright_magenta");
                    terminal.WriteLine(Loc.Get("inn.personal_quest_label", companion.LocQuestName));
                    UIHelper.WriteWrapped(terminal, $"\"{companion.LocQuestInvitation}\"");   // v1.2.5: fits 79 columns
                }
                break;

            default:
                terminal.WriteLine(Loc.Get("inn.nod_return", companion.Name), "gray");
                break;
        }

        await terminal.PressAnyKey();
    }

    #region Party Management

    /// <summary>
    /// Manage your recruited companions
    /// </summary>
    /// <summary>v1.1.3 (council ruling 1): set a recruited companion's tactics from the Inn.</summary>
    private async Task SetCompanionTactics(List<Companion> companions)
    {
        terminal.WriteLine("");
        for (int i = 0; i < companions.Count; i++)
        {
            var stance = currentPlayer.TeammateStances.TryGetValue(TeammateStances.KeyForCompanion(companions[i].Id), out int raw) && Enum.IsDefined(typeof(TeammateStance), raw)
                ? (TeammateStance)raw : TeammateStance.Balanced;
            terminal.SetColor("bright_yellow"); terminal.Write($"  [{i + 1}] ");
            terminal.SetColor("white"); terminal.WriteLine($"{companions[i].Name} - {Loc.Get(TeammateStances.NameKey(stance))}");
        }
        terminal.WriteLine("");
        var input = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim();
        if (!int.TryParse(input, out int idx) || idx < 1 || idx > companions.Count) return;
        var c = companions[idx - 1];
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.stance_prompt", c.Name), "white");
        foreach (var (key, stance) in new[] { ("1", TeammateStance.Aggressive), ("2", TeammateStance.Balanced), ("3", TeammateStance.Cautious) })
        {
            DungeonLocation.WriteStanceRow(terminal, key, stance);
        }
        var pick = (await terminal.GetInput(Loc.Get("ui.choice"))).Trim();
        TeammateStance? chosen = pick switch { "1" => TeammateStance.Aggressive, "2" => TeammateStance.Balanced, "3" => TeammateStance.Cautious, _ => null };
        if (chosen == null) return;
        TeammateStances.Set(currentPlayer, TeammateStances.KeyForCompanion(c.Id), chosen.Value);
        terminal.WriteLine(Loc.Get("dungeon.stance_set", c.Name, Loc.Get(TeammateStances.NameKey(chosen.Value))), "bright_green");
        try { await SaveSystem.Instance.AutoSave(currentPlayer); } catch { /* best-effort */ }
        await Pacing.Wait(1200);
    }

    private async Task ManageParty()
    {
        var allCompanions = CompanionSystem.Instance.GetAllCompanions()
            .Where(c => c.IsRecruited && !c.IsDead).ToList();

        if (!allCompanions.Any())
        {
            terminal.WriteLine(Loc.Get("inn.no_companions_yet"), "gray");
            await terminal.PressAnyKey();
            return;
        }

        while (true)
        {
            terminal.ClearScreen();

            // Show pending notifications first
            if (CompanionSystem.Instance.HasPendingNotifications)
            {
                WriteBoxHeader(Loc.Get("inn.notifications"), "bright_yellow");
                terminal.WriteLine("");

                foreach (var notification in CompanionSystem.Instance.GetAndClearNotifications())
                {
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine(notification);
                    terminal.WriteLine("");
                }

                terminal.SetColor("gray");
                await terminal.PressAnyKey();
                terminal.ClearScreen();
            }

            WriteBoxHeader(Loc.Get("inn.party_management"), "bright_cyan");
            terminal.WriteLine("");

            // Show active companions
            var activeCompanions = CompanionSystem.Instance.GetActiveCompanions().ToList();
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.active_companions", activeCompanions.Count, CompanionSystem.MaxActiveCompanions));
            terminal.WriteLine("");

            if (activeCompanions.Any())
            {
                foreach (var companion in activeCompanions)
                {
                    DisplayCompanionSummary(companion, true);
                }
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("inn.no_active_companions")}");
            }
            terminal.WriteLine("");

            // Show reserved companions
            var reserveCompanions = allCompanions.Where(c => !c.IsActive).ToList();
            if (reserveCompanions.Any())
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.reserve_companions"));
                terminal.WriteLine("");
                foreach (var companion in reserveCompanions)
                {
                    DisplayCompanionSummary(companion, false);
                }
                terminal.WriteLine("");
            }

            // Show fallen companions
            var fallen = CompanionSystem.Instance.GetFallenCompanions().ToList();
            if (fallen.Any())
            {
                terminal.SetColor("dark_red");
                terminal.WriteLine(Loc.Get("inn.fallen_companions"));
                foreach (var (companion, death) in fallen)
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine($"  {companion.Name} - {companion.LocTitle}");
                    terminal.SetColor("dark_gray");
                    WriteUnder("    ", CompanionSystem.CircumstanceLabel(death.Circumstance));
                }
                terminal.WriteLine("");
            }

            // Menu options
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.options"));
            terminal.SetColor("white");
            int index = 1;
            foreach (var companion in allCompanions)
            {
                terminal.WriteLine($"  [{index}] {Loc.Get("inn.talk_to", companion.Name)}");
                index++;
            }
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.Write("  [S]");
            terminal.SetColor("cyan");
            terminal.WriteLine($" {Loc.Get("inn.switch_companions")}");
            terminal.SetColor("bright_yellow");
            terminal.Write("  [T]");
            terminal.SetColor("cyan");
            terminal.WriteLine($" {Loc.Get("inn.tactics_option")}");
            terminal.SetColor("bright_yellow");
            terminal.Write("  [0]");
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.return_to_bar"));
            terminal.WriteLine("");

            var choice = await terminal.GetInput(Loc.Get("ui.choice"));

            if (choice == "0" || string.IsNullOrWhiteSpace(choice))
                break;

            if (choice.ToUpper() == "S")
            {
                await SwitchActiveCompanions(allCompanions);
                continue;
            }
            if (choice.ToUpper() == "T")
            {
                await SetCompanionTactics(allCompanions); // v1.1.3
                continue;
            }

            if (int.TryParse(choice, out int selection) && selection > 0 && selection <= allCompanions.Count)
            {
                await TalkToRecruitedCompanion(allCompanions[selection - 1]);
            }
        }
    }

    /// <summary>
    /// Display a companion's summary in the party menu
    /// </summary>
    private void DisplayCompanionSummary(Companion companion, bool isActive)
    {
        var companionSystem = CompanionSystem.Instance;
        int maxHP = companionSystem.GetCompanionMaxHP(companion);
        int currentHP = Math.Min(maxHP, companionSystem.GetCompanionHP(companion.Id));

        // Name and title
        terminal.SetColor(isActive ? "bright_white" : "white");
        terminal.Write($"  {companion.Name}");
        terminal.SetColor("gray");
        terminal.WriteLine($" - {companion.LocTitle}");

        // Stats line
        terminal.SetColor("dark_gray");
        terminal.Write("    " + Loc.Get("inn.lvl_role_bar", companion.Level, RoleName(companion.CombatRole)));

        // HP with color coding
        terminal.SetColor(currentHP > maxHP / 2 ? "green" : currentHP > maxHP / 4 ? "yellow" : "red");
        terminal.Write($"{Loc.Get("combat.bar_hp")}: {currentHP}/{maxHP}");
        terminal.SetColor("dark_gray");
        terminal.WriteLine("");

        // Loyalty and trust
        string loyaltyColor = companion.LoyaltyLevel >= 75 ? "bright_green" :
                              companion.LoyaltyLevel >= 50 ? "yellow" :
                              companion.LoyaltyLevel >= 25 ? "orange" : "red";
        terminal.SetColor("dark_gray");
        terminal.Write(Loc.Get("inn.loyalty_label"));
        terminal.SetColor(loyaltyColor);
        terminal.Write($"{companion.LoyaltyLevel}%");
        terminal.SetColor("dark_gray");
        terminal.Write(Loc.Get("inn.trust_label"));
        terminal.SetColor("cyan");
        terminal.WriteLine($"{companion.TrustLevel}%");

        // Personal quest status
        if (companion.PersonalQuestCompleted)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine("    " + Loc.Get("inn.quest_row_complete", companion.LocQuestName));
        }
        else if (companion.PersonalQuestStarted)
        {
            terminal.SetColor("magenta");
            terminal.WriteLine("    " + Loc.Get("inn.quest_row_in_progress", companion.LocQuestName));
            if (!string.IsNullOrEmpty(companion.PersonalQuestLocationHint))
            {
                terminal.SetColor("gray");
                WriteUnder("      -> ", companion.LocQuestHint);   // v1.2.5: the hint in the player's language
            }
        }
        else if (companion.LoyaltyLevel >= 50 || companion.PersonalQuestAvailable)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine("    " + Loc.Get("inn.quest_row_unlocked", companion.LocQuestName));
        }
        else
        {
            terminal.SetColor("dark_gray");
            terminal.WriteLine("    " + Loc.Get("inn.quest_row_build_loyalty", companion.LoyaltyLevel));
        }

        // Romance level (if applicable)
        if (companion.RomanceAvailable && companion.RomanceLevel > 0)
        {
            terminal.SetColor("bright_magenta");
            string hearts = new string('*', Math.Min(companion.RomanceLevel, 10));
            terminal.WriteLine("    " + Loc.Get("inn.romance_row", hearts, companion.RomanceLevel));
        }

        terminal.WriteLine("");
    }

    /// <summary>
    /// Switch which companions are active in dungeon
    /// </summary>
    private async Task SwitchActiveCompanions(List<Companion> allCompanions)
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("inn.select_companions"), "cyan");
        terminal.WriteLine("");

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("inn.companion_limit", CompanionSystem.MaxActiveCompanions));
        terminal.WriteLine(Loc.Get("inn.companion_warning"));
        terminal.WriteLine("");

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.select_to_activate"));
        terminal.WriteLine("");

        int index = 1;
        foreach (var companion in allCompanions)
        {
            bool isCurrentlyActive = companion.IsActive;
            terminal.SetColor(isCurrentlyActive ? "bright_green" : "white");
            terminal.Write($"  [{index}] {companion.Name}");
            terminal.SetColor("gray");
            terminal.Write($" ({RoleName(companion.CombatRole)})");
            if (isCurrentlyActive)
            {
                terminal.SetColor("bright_green");
                terminal.Write(Loc.Get("inn.active_label"));
            }
            terminal.WriteLine("");
            index++;
        }

        terminal.WriteLine("");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.example_activate"));
        terminal.WriteLine(Loc.Get("inn.enter_nothing"));
        terminal.WriteLine("");

        var input = await terminal.GetInput(Loc.Get("inn.activate_prompt"));

        if (string.IsNullOrWhiteSpace(input))
        {
            terminal.WriteLine(Loc.Get("inn.no_changes"), "gray");
            await Pacing.Wait(1000);
            return;
        }

        // Parse selection
        var selections = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var selectedIds = new List<CompanionId>();

        foreach (var sel in selections)
        {
            if (int.TryParse(sel.Trim(), out int num) && num > 0 && num <= allCompanions.Count)
            {
                if (selectedIds.Count < CompanionSystem.MaxActiveCompanions)
                {
                    selectedIds.Add(allCompanions[num - 1].Id);
                }
            }
        }

        if (selectedIds.Count == 0)
        {
            terminal.WriteLine(Loc.Get("inn.no_valid_selected"), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        // Apply selection
        bool success = CompanionSystem.Instance.SetActiveCompanions(selectedIds);
        if (success)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("inn.party_updated"));
            foreach (var id in selectedIds)
            {
                var c = CompanionSystem.Instance.GetCompanion(id);
                terminal.WriteLine($"  {Loc.Get("inn.now_active", c?.Name)}");
            }
        }
        else
        {
            terminal.WriteLine(Loc.Get("inn.update_failed"), "red");
        }

        await Pacing.Wait(2000);
    }

    /// <summary>
    /// Have a conversation with a recruited companion
    /// </summary>
    private async Task TalkToRecruitedCompanion(Companion companion)
    {
        terminal.ClearScreen();
        WriteBoxHeader($"{companion.Name} - {companion.LocTitle}", "bright_cyan", 76);
        terminal.WriteLine("");

        // Show full description
        terminal.SetColor("white");
        UIHelper.WriteWrapped(terminal, companion.LocDescription);   // v1.2.5: fits 79 columns
        terminal.WriteLine("");

        // Show backstory
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("inn.background"));
        terminal.SetColor("dark_cyan");
        UIHelper.WriteWrapped(terminal, companion.LocBackstory);   // v1.2.5: fits 79 columns
        terminal.WriteLine("");

        // Dialogue based on loyalty level
        terminal.SetColor("cyan");
        string dialogueHint = GetCompanionDialogue(companion);
        UIHelper.WriteWrapped(terminal, $"\"{dialogueHint}\"");   // v1.2.5: fits 79 columns
        terminal.WriteLine("");

        // Show stats — always use effective stats (gear included)
        var tempChar = CreateCompanionCharacterWrapper(companion);
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.stats"));
        terminal.SetColor("white");
        terminal.WriteLine($"  {Loc.Get("inn.level_role", companion.Level, RoleName(companion.CombatRole))}");
        WriteUnder("  ", Loc.Get("inn.hp_atk_def", $"{tempChar.HP}/{tempChar.MaxHP}", tempChar.Strength, tempChar.Defence));
        terminal.WriteLine("  " + Loc.Get("inn.stat_row_physical", tempChar.Strength, tempChar.Dexterity, tempChar.Agility, tempChar.Constitution));
        terminal.WriteLine("  " + Loc.Get("inn.stat_row_mental", tempChar.Intelligence, tempChar.Wisdom, tempChar.Charisma, tempChar.Stamina));
        if (companion.EquippedItems.Count > 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("inn.items_equipped", companion.EquippedItems.Count, companion.EquippedItems.Count != 1 ? "s" : "")}");
        }

        // Show abilities from class ability system (matches toggle menu)
        var companionAbilities = ClassAbilitySystem.GetAvailableAbilities(tempChar);
        terminal.SetColor("white");
        WriteUnder("  ", Loc.Get("inn.abilities_count_label", companionAbilities.Count, string.Join(", ", companionAbilities.Select(a => a.DisplayName))));
        terminal.WriteLine("");

        // Menu options
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.options"));
        terminal.SetColor("white");

        bool sr = GameConfig.ScreenReaderMode;

        bool sitWithMira = companion.Id == CompanionId.Mira;
        if (sitWithMira)
            terminal.WriteLine($"  {(sr ? "S." : "[S]")} {Loc.Get("inn.tales_mira_sit")}", "cyan");

        if (companion.Id == CompanionId.Vex)
            terminal.WriteLine($"  {(sr ? "S." : "[S]")} {Loc.Get("inn.memory_vex_sit")}", "cyan");

        bool shareDream = sitWithMira && DreamSystem.Instance?.ExperiencedDreams.Contains("dream_with_mira") == true;
        if (shareDream)
            terminal.WriteLine($"  {(sr ? "D." : "[D]")} {Loc.Get("inn.tales_mira_dream")}", "cyan");

        // Show personal quest option if available
        if (!companion.PersonalQuestStarted && companion.LoyaltyLevel >= 50)
        {
            if (sr)
                terminal.WriteLine($"  Q. {Loc.Get("inn.begin_quest", companion.LocQuestName)}", "bright_magenta");
            else
            {
                terminal.SetColor("bright_yellow"); terminal.Write("  [Q]");
                terminal.SetColor("bright_magenta"); terminal.WriteLine($" {Loc.Get("inn.begin_quest", companion.LocQuestName)}");
            }
        }
        else if (companion.PersonalQuestStarted && !companion.PersonalQuestCompleted)
        {
            if (sr)
                terminal.WriteLine($"  Q. {Loc.Get("inn.discuss_progress")}", "magenta");
            else
            {
                terminal.SetColor("bright_yellow"); terminal.Write("  [Q]");
                terminal.SetColor("magenta"); terminal.WriteLine($" {Loc.Get("inn.discuss_progress")}");
            }
        }

        if (companion.RomanceAvailable)
        {
            string bondLabel = companion.RomancedToday ? Loc.Get("inn.deepen_bond_today")
                : companion.RomanceLevel >= 10 ? Loc.Get("inn.spend_time_max")
                : Loc.Get("inn.deepen_bond");
            string bondColor = companion.RomancedToday ? "dark_gray" : companion.RomanceLevel >= 10 ? "gray" : "bright_magenta";
            if (sr)
                terminal.WriteLine($"  R. {bondLabel}", bondColor);
            else
            {
                terminal.SetColor("bright_yellow"); terminal.Write("  [R]");
                terminal.SetColor(bondColor); terminal.WriteLine($" {bondLabel}");
            }
        }

        if (sr)
        {
            terminal.WriteLine($"  G. {Loc.Get("inn.give_a_gift")}", "white");
            terminal.WriteLine($"  H. {Loc.Get("inn.view_history")}", "white");
            terminal.WriteLine($"  E. {Loc.Get("inn.manage_equipment")}", "white");
        }
        else
        {
            terminal.SetColor("bright_yellow"); terminal.Write("  [G]");
            terminal.SetColor("white"); terminal.WriteLine($" {Loc.Get("inn.give_a_gift")}");
            terminal.SetColor("bright_yellow"); terminal.Write("  [H]");
            terminal.SetColor("white"); terminal.WriteLine($" {Loc.Get("inn.view_history")}");
            terminal.SetColor("bright_yellow"); terminal.Write("  [E]");
            terminal.SetColor("white"); terminal.WriteLine($" {Loc.Get("inn.manage_equipment")}");
        }
        terminal.SetColor("bright_yellow");
        terminal.Write("  [A]");
        terminal.SetColor("white");
        terminal.WriteLine($" {Loc.Get("inn.manage_skills")}");
        terminal.SetColor("bright_yellow");
        terminal.Write("  [0]");
        terminal.SetColor("yellow");
        terminal.WriteLine($" {Loc.Get("inn.return")}");
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("ui.choice"));

        switch (choice.ToUpper())
        {
            case "S" when companion.Id == CompanionId.Vex:
                await VexAtTheWindow();
                break;
            case "D" when shareDream:
                terminal.WriteLine("");
                UIHelper.WriteRow(terminal, Loc.Get("inn.tales_mira_bandage"), "cyan");
                UIHelper.WriteRow(terminal, Loc.Get("inn.memory_mira_question"), "white");
                await terminal.PressAnyKey();
                break;
            case "S" when sitWithMira:
                terminal.WriteLine("");
                UIHelper.WriteRow(terminal, MiraAtTheTable(companion), "cyan");
                await terminal.PressAnyKey();
                break;
            case "Q":
                await HandlePersonalQuestInteraction(companion);
                break;
            case "R":
                if (companion.RomanceAvailable)
                    await HandleRomanceInteraction(companion);
                break;
            case "G":
                await HandleGiveGift(companion);
                break;
            case "H":
                await ShowCompanionHistory(companion);
                break;
            case "E":
                await ManageCompanionEquipment(companion);
                break;
            case "A":
                await ManageCompanionAbilities(companion);
                break;
        }
    }

    private async Task VexAtTheWindow()
    {
        bool remembers = DreamSystem.Instance?.ExperiencedDreams.Contains("dream_with_vex") == true;
        terminal.WriteLine("");
        UIHelper.WriteRow(terminal, Loc.Get("inn.memory_vex_roof"), "cyan");
        void Option(string key, string label) =>
            UIHelper.WriteRow(terminal, $"  {(IsScreenReader ? key + "." : $"[{key}]")} {Loc.Get(label)}", "white");
        Option("1", "inn.memory_vex_yes");
        if (remembers) Option("2", "inn.memory_vex_edge");
        Option("0", "inn.memory_vex_no");
        string? reply = (await terminal.GetInput(Loc.Get("ui.choice")))?.Trim() switch
        {
            "1" => "inn.memory_vex_seat",
            "2" when remembers => "inn.memory_vex_already",
            "0" => "inn.memory_vex_ladder",
            _ => null
        };
        if (reply == null) return;
        UIHelper.WriteRow(terminal, Loc.Get(reply), "cyan");
        await terminal.PressAnyKey();
    }

    private static string MiraAtTheTable(Companion mira)
    {
        // The memorial survives after grief ends. A buckler by itself has no known owner.
        if (mira.History.Any(e => e.Description == "cbeat.mira1.c3") &&
            CompanionSystem.Instance.GetFallenCompanions().Any(f => f.Companion.Id == CompanionId.Aldric && f.Companion.IsDead))
            return Loc.Get("inn.tales_mira_empty_chair");
        return Loc.Get("inn.tales_mira_quiet");
    }

    /// <summary>
    /// Get contextual dialogue based on companion's state
    /// </summary>
    private string GetCompanionDialogue(Companion companion)
    {
        // High loyalty dialogue
        if (companion.LoyaltyLevel >= 80)
        {
            return companion.Id switch
            {
                CompanionId.Lyris => Loc.Get("inn.companion_high_lyris"),
                CompanionId.Aldric => Loc.Get("inn.companion_high_aldric"),
                CompanionId.Mira => Loc.Get("inn.companion_high_mira"),
                CompanionId.Vex => Loc.Get("inn.companion_high_vex"),
                CompanionId.Melodia => Loc.Get("inn.companion_high_melodia"),
                _ => Loc.Get("inn.companion_high_default")
            };
        }
        // Medium loyalty
        else if (companion.LoyaltyLevel >= 50)
        {
            return companion.Id switch
            {
                CompanionId.Lyris => Loc.Get("inn.companion_mid_lyris"),
                CompanionId.Aldric => Loc.Get("inn.companion_mid_aldric"),
                CompanionId.Mira => companion.History.Any(e => e.Description == "cbeat.mira1.c1")
                    ? Loc.Get("inn.tales_mira_hands") : Loc.Get("inn.companion_mid_mira"),
                CompanionId.Vex => Loc.Get("inn.companion_mid_vex"),
                CompanionId.Melodia => Loc.Get("inn.companion_mid_melodia"),
                _ => Loc.Get("inn.companion_mid_default")
            };
        }
        // Low loyalty - use default hints
        else if (companion.DialogueHints.Length > 0)
        {
            int hintIndex = Math.Min(companion.LoyaltyLevel / 20, companion.DialogueHints.Length - 1);
            return companion.LocDialogueHint(hintIndex);
        }

        return "...";
    }

    /// <summary>
    /// Handle personal quest interaction
    /// </summary>
    private async Task HandlePersonalQuestInteraction(Companion companion)
    {
        terminal.ClearScreen();
        WriteSectionHeader(companion.LocQuestName, "bright_magenta");
        terminal.WriteLine("");

        if (!companion.PersonalQuestStarted)
        {
            // Start the quest
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.speaks_quietly", companion.Name));
            terminal.WriteLine("");
            terminal.SetColor("cyan");
            UIHelper.WriteWrapped(terminal, $"\"{companion.LocQuestInvitation}\"");   // v1.2.5: fits 79 columns
            terminal.WriteLine("");

            terminal.SetColor("bright_yellow");
            terminal.Write("[Y]");
            terminal.SetColor("yellow");
            terminal.WriteLine($" {Loc.Get("inn.accept_quest")}");
            terminal.SetColor("bright_yellow");
            terminal.Write("[N]");
            terminal.SetColor("yellow");
            terminal.WriteLine($" {Loc.Get("inn.not_yet")}");
            terminal.WriteLine("");

            if (await terminal.AskYesNoAsync(Loc.Get("inn.will_you_help")))
            {
                bool started = CompanionSystem.Instance.StartPersonalQuest(companion.Id);
                if (started)
                {
                    terminal.SetColor("bright_green");
                    terminal.WriteLine("");
                    terminal.WriteLine(Loc.Get("inn.quest_begun", companion.LocQuestName));
                    terminal.WriteLine("");
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.nods_gratefully", companion.Name));
                    CompanionSystem.Instance.ModifyLoyalty(companion.Id, 10, "accepted_personal_quest");
                }
            }
        }
        else
        {
            // Quest in progress - show status
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.quest_in_progress"));
            terminal.WriteLine("");
            terminal.SetColor("gray");
            UIHelper.WriteWrapped(terminal, companion.LocQuestDescription);   // v1.2.5: fits 79 columns
            terminal.WriteLine("");
            terminal.SetColor("yellow");
            if (!string.IsNullOrEmpty(companion.LocQuestHint))
                UIHelper.WriteWrapped(terminal, Loc.Get("companion.quest_unlocked_location", companion.LocQuestHint));
            else
                terminal.WriteLine(Loc.Get("inn.seek_clues"));
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Handle romance interaction
    /// </summary>
    private async Task HandleRomanceInteraction(Companion companion)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.quiet_moment"), "bright_magenta");
        terminal.WriteLine("");

        // Already romanced today — once per day limit
        if (companion.RomancedToday)
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.already_spent_time", companion.Name));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.perhaps_tomorrow"));
            await terminal.PressAnyKey();
            return;
        }

        // Mark as used for today
        companion.RomancedToday = true;

        if (companion.RomanceLevel < 1)
        {
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.quiet_corner", companion.Name));
            terminal.WriteLine(Loc.Get("inn.tavern_fades"));
            terminal.WriteLine("");
            terminal.SetColor("cyan");
            UIHelper.WriteWrapped(terminal, $"\"{companion.LocDialogueHint(0)}\"");   // v1.2.5: fits 79 columns
        }
        else
        {
            string milestone = companion.RomanceLevel switch
            {
                1 => Loc.Get("inn.romance_1", companion.Name),
                2 => Loc.Get("inn.romance_2"),
                3 => Loc.Get("inn.romance_3", companion.Name),
                4 => Loc.Get("inn.romance_4"),
                5 => Loc.Get("inn.romance_5", companion.Name),
                _ => Loc.Get("inn.romance_default", companion.Name)
            };
            terminal.SetColor("white");
            terminal.WriteLine(milestone);
        }

        terminal.WriteLine("");

        // Advance romance if loyalty is high enough
        if (companion.RomanceLevel >= 10)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("inn.bond_max", companion.Name));
        }
        else if (companion.LoyaltyLevel >= 60)
        {
            // CHA-based success chance: 30% base + 1% per CHA point, cap 80%
            int charisma = (int)(currentPlayer?.Charisma ?? 10);
            int successChance = Math.Min(80, 30 + charisma);
            int roll = Random.Shared.Next(100);

            if (roll < successChance)
            {
                bool advanced = CompanionSystem.Instance.AdvanceRomance(companion.Id, 1);
                if (advanced)
                {
                    terminal.SetColor("bright_magenta");
                    terminal.WriteLine(Loc.Get("inn.bond_stronger"));
                    terminal.SetColor("gray");
                    terminal.WriteLine("  " + Loc.Get("inn.romance_level_tag", companion.RomanceLevel));
                }
            }
            else
            {
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("inn.seems_distracted", companion.Name));
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("inn.higher_cha"));
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.build_trust"));
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Give a gift to a companion
    /// </summary>
    private async Task HandleGiveGift(Companion companion)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.give_gift"), "yellow");
        terminal.WriteLine("");

        if (currentPlayer.Gold < 50)
        {
            terminal.WriteLine(Loc.Get("ui.not_enough_gold_gift_need"), "red");
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.gift_options"));
        terminal.WriteLine("");
        var gifts = new[]
        {
            (Cost: 50, Loyalty: 3, Label: "inn.gift_simple", Item: "inn.gift_trinket"),
            (Cost: 200, Loyalty: 8, Label: "inn.gift_fine", Item: "inn.gift_jewelry"),
            (Cost: 500, Loyalty: 15, Label: "inn.gift_rare", Item: "inn.gift_artifact")
        };
        for (int i = 0; i < gifts.Length; i++)
        {
            var gift = gifts[i];
            if (i == 2 && currentPlayer.Gold < gift.Cost) continue;
            int gain = CompanionSystem.LoyaltyAfter(companion, gift.Loyalty) - companion.LoyaltyLevel;
            terminal.Write($"  [{i + 1}]", "bright_yellow");
            terminal.WriteLine($" {Loc.Get(gift.Label, gift.Cost, gain)}", "white");
        }

        terminal.SetColor("bright_yellow");
        terminal.Write("  [0]");
        terminal.SetColor("white");
        terminal.WriteLine($" {Loc.Get("inn.cancel")}");
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("inn.choose"));

        int index = choice switch { "1" => 0, "2" => 1, "3" => 2, _ => -1 };
        if (index >= 0 && currentPlayer.Gold >= gifts[index].Cost)
        {
            var gift = gifts[index];
            string giftDesc = Loc.Get(gift.Item);
            currentPlayer.Gold -= gift.Cost;
            int before = companion.LoyaltyLevel;
            CompanionSystem.Instance.ModifyLoyalty(companion.Id, gift.Loyalty,
                Loc.GetIn("en", "inn.gift_history", Loc.GetIn("en", gift.Item)));
            int loyaltyGain = companion.LoyaltyLevel - before;

            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("inn.give_gift_desc", companion.Name, giftDesc));
            terminal.WriteLine(Loc.Get("inn.gift_smile", companion.Name, loyaltyGain));
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Show history with this companion
    /// </summary>
    private async Task ShowCompanionHistory(Companion companion)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.history_with", companion.Name), "cyan");
        terminal.WriteLine("");

        if (companion.History.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.journey_begun"));
        }
        else
        {
            terminal.SetColor("white");
            // Quest acceptance records both a visible quest start and a loyalty reason.
            // Keep both in the save, counting the acceptance once in the ten displayed events.
            var recentHistory = companion.History
                .Where(e => e.Type != CompanionEventType.LoyaltyChange || e.Description != "accepted_personal_quest")
                .TakeLast(10).Reverse();
            foreach (var evt in recentHistory)
            {
                terminal.SetColor("gray");
                string when = $"  {GameConfig.FormatShortDate(evt.Timestamp, currentPlayer.DateFormatPreference)} - ";
                terminal.Write(when);
                terminal.SetColor("white");
                var rows = UIHelper.WrapAfterPrefix(when, CompanionSystem.HistoryLabel(companion, evt));   // v1.2.5: stored English, shown translated
                for (int r = 0; r < rows.Count; r++)
                    terminal.WriteLine((r == 0 ? "" : new string(' ', when.Length)) + rows[r]);
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("yellow");
        terminal.WriteLine($"{Loc.Get("inn.loyalty_label").TrimStart()}{companion.LoyaltyLevel}%");

        await terminal.PressAnyKey();
    }

    #region Companion Equipment & Abilities

    /// <summary>
    /// Create a Character wrapper from a Companion for equipment management UI
    /// </summary>
    private Character CreateCompanionCharacterWrapper(Companion companion)
    {
        // Use combat's scaled stats and persistent bag. Displaced items stay in that bag
        // until the transfer back to the player is saved.
        var wrapper = CompanionSystem.BuildCombatCharacter(companion);
        wrapper.IsCompanion = true;
        wrapper.CompanionId = companion.Id;
        wrapper.HP = Math.Min(wrapper.MaxHP, CompanionSystem.Instance.GetCompanionHP(companion.Id));
        wrapper.Mana = companion.ManaFor(wrapper.MaxMana);

        return wrapper;
    }

    /// <summary>
    /// Manage equipment for a companion via Character wrapper
    /// </summary>
    private async Task ManageCompanionEquipment(Companion companion)
    {
        var wrapper = CreateCompanionCharacterWrapper(companion);

        await ManageCompanionCharacterEquipment(wrapper);

        // Sync equipment changes back to the companion
        companion.EquippedItems.Clear();
        foreach (var kvp in wrapper.EquippedItems)
        {
            if (kvp.Value > 0)
                companion.EquippedItems[kvp.Key] = kvp.Value;
        }

        SaveSystem.Instance.ResetAutoSaveThrottle();
        await SaveSystem.Instance.AutoSave(currentPlayer);

        // Online mode: persist companion equipment to shared state so it survives world-sim reloads
        if (UsurperRemake.BBS.DoorMode.IsOnlineMode && OnlineStateManager.Instance != null)
        {
            try { await OnlineStateManager.Instance.SaveAllSharedState(); }
            catch (Exception ex) { DebugLogger.Instance.LogError("INN", $"SaveAllSharedState failed after companion equipment change: {ex.Message}"); }
        }
    }

    /// <summary>
    /// Manage equipment for a specific character (companion wrapper)
    /// Based on TeamCornerLocation.ManageCharacterEquipment
    /// </summary>
    private async Task ManageCompanionCharacterEquipment(Character target)
    {
        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("team.equip_header_label", target.DisplayName.ToUpper()), "bright_cyan");
            terminal.WriteLine("");

            // Swapping gear may temporarily clamp the wrapper's HP while the old item is off.
            if (target.CompanionId is CompanionId id)
            {
                target.HP = Math.Min(target.MaxHP, CompanionSystem.Instance.GetCompanionHP(id));
                if (CompanionSystem.Instance.GetCompanion(id) is Companion companion)
                    target.Mana = companion.ManaFor(target.MaxMana);
            }
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.npc_stat_line", target.Level, target.ClassName, target.Race));
            terminal.WriteLine(Loc.Get("inn.npc_hp_mp_line", target.HP, target.MaxHP, target.Mana, target.MaxMana));
            terminal.WriteLine(Loc.Get("inn.npc_str_dex_line", target.Strength, target.Dexterity, target.Agility, target.Constitution));
            terminal.WriteLine(Loc.Get("inn.npc_int_wis_line", target.Intelligence, target.Wisdom, target.Charisma, target.Defence));
            terminal.WriteLine("");

            // Show current equipment
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("inn.current_equipment"));
            terminal.SetColor("white");

            CompanionDisplayEquipmentSlot(target, EquipmentSlot.MainHand, Loc.Get("inn.slot_main_hand"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.OffHand, Loc.Get("inn.slot_off_hand"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Head, Loc.Get("inn.slot_head"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Body, Loc.Get("inn.slot_body"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Arms, Loc.Get("inn.slot_arms"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Hands, Loc.Get("inn.slot_hands"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Legs, Loc.Get("inn.slot_legs"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Feet, Loc.Get("inn.slot_feet"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Waist, Loc.Get("inn.slot_belt"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Face, Loc.Get("inn.slot_face"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Cloak, Loc.Get("inn.slot_cloak"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.Neck, Loc.Get("inn.slot_neck"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.LFinger, Loc.Get("inn.slot_left_ring"));
            CompanionDisplayEquipmentSlot(target, EquipmentSlot.RFinger, Loc.Get("inn.slot_right_ring"));
            terminal.WriteLine("");

            // Show options
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("inn.options"));
            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("E");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.equip_from_inventory"));
            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("U");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.unequip_item"));
            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("T");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.take_all_equipment"));
            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("B");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.equip_best"));
            terminal.SetColor("darkgray");
            terminal.Write("  [");
            terminal.SetColor("bright_yellow");
            terminal.Write("Q");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.done_return"));
            terminal.WriteLine("");

            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("ui.choice"));
            terminal.SetColor("white");

            var choice = (await terminal.ReadLineAsync()).ToUpper().Trim();

            switch (choice)
            {
                case "E":
                    await CompanionEquipItemToCharacter(target);
                    break;
                case "U":
                    await CompanionUnequipItemFromCharacter(target);
                    break;
                case "T":
                    await CompanionTakeAllEquipment(target);
                    break;
                case "B":
                    await RunEquipBestGear(target); // v0.64.2: promoted to BaseLocation, shared across Inn/Home/TeamCorner/Dungeon
                    break;
                case "Q":
                case "":
                    return;
            }
        }
    }

    /// <summary>
    /// Get display name for an equipment item, hiding real name if unidentified
    /// </summary>
    private static string GetEquipmentDisplayName(Equipment item)
    {
        if (item.IsIdentified) return ItemNames.Display(item);
        return item.Slot switch
        {
            EquipmentSlot.MainHand => Loc.Get("inn.unid_weapon"),
            EquipmentSlot.OffHand => item.WeaponPower > 0 ? Loc.Get("inn.unid_weapon") : Loc.Get("inn.unid_shield"),
            EquipmentSlot.Head => Loc.Get("inn.unid_helm"),
            EquipmentSlot.Body => Loc.Get("inn.unid_armor"),
            EquipmentSlot.Arms => Loc.Get("inn.unid_bracers"),
            EquipmentSlot.Hands => Loc.Get("inn.unid_gauntlets"),
            EquipmentSlot.Legs => Loc.Get("inn.unid_greaves"),
            EquipmentSlot.Feet => Loc.Get("inn.unid_boots"),
            EquipmentSlot.Waist => Loc.Get("inn.unid_belt"),
            EquipmentSlot.Face => Loc.Get("inn.unid_mask"),
            EquipmentSlot.Cloak => Loc.Get("inn.unid_cloak"),
            EquipmentSlot.Neck => Loc.Get("inn.unid_amulet"),
            EquipmentSlot.LFinger or EquipmentSlot.RFinger => Loc.Get("inn.unid_ring"),
            _ => Loc.Get("inn.unid_item")
        };
    }

    private void CompanionDisplayEquipmentSlot(Character target, EquipmentSlot slot, string label)
    {
        var item = target.GetEquipment(slot);
        terminal.SetColor("gray");
        terminal.Write($"  {label,-12}: ");
        if (item != null)
        {
            if (!item.IsIdentified)
            {
                terminal.SetColor("magenta");
                terminal.WriteLine(GetEquipmentDisplayName(item));
            }
            else
            {
                terminal.SetColor(item.GetRarityColor());
                terminal.Write(ItemNames.Display(item));

                // Build compact stat summary
                var stats = new List<string>();
                if (item.WeaponPower > 0) stats.Add($"{Loc.Get("ui.stat_wp")}:{item.WeaponPower}");
                if (item.ArmorClass > 0) stats.Add($"{Loc.Get("ui.stat_ac")}:{item.ArmorClass}");
                EquipmentComparison.AddShieldStats(stats, item);
                if (item.DefenceBonus > 0) stats.Add($"{Loc.Get("ui.stat_def")}:{item.DefenceBonus}");
                if (item.StrengthBonus != 0) stats.Add($"{Loc.Get("ui.stat_str")}:{item.StrengthBonus:+#;-#}");
                if (item.DexterityBonus != 0) stats.Add($"{Loc.Get("ui.stat_dex")}:{item.DexterityBonus:+#;-#}");
                if (item.AgilityBonus != 0) stats.Add($"{Loc.Get("ui.stat_agi")}:{item.AgilityBonus:+#;-#}");
                if (item.ConstitutionBonus != 0) stats.Add($"{Loc.Get("ui.stat_con")}:{item.ConstitutionBonus:+#;-#}");
                if (item.IntelligenceBonus != 0) stats.Add($"{Loc.Get("ui.stat_int")}:{item.IntelligenceBonus:+#;-#}");
                if (item.WisdomBonus != 0) stats.Add($"{Loc.Get("ui.stat_wis")}:{item.WisdomBonus:+#;-#}");
                if (item.CharismaBonus != 0) stats.Add($"{Loc.Get("ui.stat_cha")}:{item.CharismaBonus:+#;-#}");
                if (item.MaxHPBonus > 0) stats.Add($"{Loc.Get("ui.stat_hp")}:{item.MaxHPBonus:+#}");
                if (item.MaxManaBonus > 0) stats.Add($"{Loc.Get("ui.stat_mp")}:{item.MaxManaBonus:+#}");
                if (item.CriticalChanceBonus > 0) stats.Add($"{Loc.Get("ui.stat_crit")}:{item.CriticalChanceBonus}%");
                if (item.LifeSteal > 0) stats.Add($"{Loc.Get("ui.stat_leech")}:{item.LifeSteal}%");
                if (item.MagicResistance != 0) stats.Add($"{Loc.Get("ui.stat_mr")}:{item.MagicResistance:+#;-#;0}");
                if (item.PoisonDamage > 0) stats.Add($"{Loc.Get("ui.stat_psn")}:{item.PoisonDamage}");

                // v0.62.1 stat-order consistency.
                stats.Sort(System.StringComparer.Ordinal);
                if (stats.Count > 0)
                {
                    terminal.SetColor("darkgray");
                    terminal.Write($" [{string.Join(" ", stats)}]");
                }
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
                    terminal.WriteLine(Loc.Get("inn.using_2h_weapon"));
                    return;
                }
            }
            terminal.SetColor("darkgray");
            terminal.WriteLine(Loc.Get("inn.slot_empty"));
        }
    }

    private async Task CompanionEquipItemToCharacter(Character target)
    {
        // v0.64.2 (player request): loop back to the SLOT PICKER after each
        // equip instead of kicking out to the parent menu -- outfitting a
        // naked recruit means many equips in a row. Cancel at the slot picker
        // (Q / 0 / invalid) exits the whole flow.
        while (true)
        {

            terminal.ClearScreen();
            WriteSectionHeader(Loc.Get("home.equip_to_header", target.DisplayName.ToUpper()), "bright_cyan");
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
                terminal.WriteLine($"  {Loc.Get("home.no_items_slot")}");
                await Pacing.Wait(2000);
                continue;
            }

            // Step 3: Show current item in slot
            terminal.WriteLine("");
            var currentItem = target.GetEquipment(selectedSlot.Value);
            terminal.SetColor("white");
            terminal.Write($"  {Loc.Get("home.equip_current")} ");
            if (currentItem != null)
            {
                if (!currentItem.IsIdentified)
                {
                    terminal.SetColor("magenta");
                    terminal.WriteLine(GetEquipmentDisplayName(currentItem));
                }
                else
                {
                    terminal.SetColor(currentItem.GetRarityColor());
                    terminal.Write(ItemNames.Display(currentItem));
                    WriteEquipmentStatSummary(currentItem);
                    terminal.WriteLine("");
                }
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine(Loc.Get("inn.slot_empty"));
            }
            terminal.WriteLine("");

            // Step 4: Display matching items with full stats
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.available_equipment"));
            terminal.WriteLine("");
            DisplayEquipmentItemList(equipmentItems, target, selectedSlot.Value);

            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("inn.select_item"));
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
                terminal.WriteLine(Loc.Get("inn.must_identify"));
                await Pacing.Wait(2000);
                continue;
            }

            if (!CanGiveGear(target, selectedItem, selectedSlot.Value, wasEquipped))
            {
                await Pacing.Wait(2000);
                continue;
            }

            // Use the slot the player already picked (no need to ask which hand)
            EquipmentSlot? targetSlot = selectedSlot.Value;

            // Remove from player. v1.1.13: the listed instance, and nothing is equipped if nothing came off
            if (!TakeFromPlayerForEquip(selectedItem, wasEquipped, sourceSlot, sourceItem))
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("team.equip_item_gone", ItemNames.Display(selectedItem)));
                await Pacing.Wait(2000);
                continue;
            }

            // Track items in target's inventory BEFORE equipping, so we can move displaced items to player
            var targetInventoryBefore = target.Inventory.Count;

            // Equip to target - EquipItem adds displaced items to target's inventory
            var result = target.EquipAndRecalculate(selectedItem, targetSlot, out string message);

            if (result)
            {
                // v1.1.13: saved at once; a companion's gear is in the player's save, so each save is one atomic
                // write (the helpers copy the wrapper back to the Companion first)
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
                terminal.WriteLine(Loc.Get("inn.equipped_item", target.DisplayName, ItemNames.Display(selectedItem)));
                if (!string.IsNullOrEmpty(message))
                {
                    terminal.SetColor("yellow");
                    UIHelper.WriteRow(terminal, message);
                }
            }
            else
            {
                // Failed - return item to player (v1.1.13: the pack item itself when it came from the pack)
                currentPlayer.Inventory.Add(sourceItem ?? CompanionConvertEquipmentToItem(selectedItem));
                terminal.SetColor("red");
                UIHelper.WriteRow(terminal, Loc.Get("inn.failed_equip", message));
            }

            await Pacing.Wait(2000);
        }
    }

    private async Task CompanionUnequipItemFromCharacter(Character target)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("team.unequip_header", target.DisplayName.ToUpper()), "bright_cyan");
        terminal.WriteLine("");

        // Get all equipped slots
        var equippedSlots = new List<(EquipmentSlot slot, Equipment item)>();
        foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
        {
            if (slot == EquipmentSlot.None) continue;
            var item = target.GetEquipment(slot);
            if (item != null)
            {
                equippedSlots.Add((slot, item));
            }
        }

        if (equippedSlots.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("team.no_equipment_unequip", target.DisplayName));
            await Pacing.Wait(2000);
            return;
        }

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.equipped_items"));
        terminal.WriteLine("");

        for (int i = 0; i < equippedSlots.Count; i++)
        {
            var (slot, item) = equippedSlots[i];
            terminal.SetColor("bright_yellow");
            terminal.Write($"  {i + 1}. ");
            terminal.SetColor("gray");
            terminal.Write($"[{slot.GetDisplayName(),-12}] ");
            terminal.SetColor(item.IsIdentified ? "white" : "magenta");
            terminal.Write(GetEquipmentDisplayName(item));
            if (item.IsCursed)
            {
                terminal.SetColor("red");
                terminal.Write(Loc.Get("inn.cursed_label"));
            }
            terminal.WriteLine("");
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("inn.select_unequip"));
        terminal.SetColor("white");

        var input = await terminal.ReadLineAsync();
        if (!int.TryParse(input, out int slotIdx) || slotIdx < 1 || slotIdx > equippedSlots.Count)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.cancelled"));
            await Pacing.Wait(1000);
            return;
        }

        var (selectedSlot, selectedItem) = equippedSlots[slotIdx - 1];

        // Check if cursed
        if (selectedItem.IsCursed)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.cursed_cannot_remove", ItemNames.Display(selectedItem)));
            await Pacing.Wait(2000);
            return;
        }

        // 1.3.22: the piece stays on the character when the pack has no room
        if (!currentPlayer.HasPackRoom(1, out string packMsg))
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, packMsg);
            await Pacing.Wait(2000);
            return;
        }

        // Unequip and add to player inventory
        var unequipped = target.UnequipSlot(selectedSlot);
        if (unequipped != null)
        {
            target.RecalculateStats();
            // v0.57.7 — sync wrapper unequip back to Companion (Hesperos report)
            if (target.IsCompanion)
                CompanionSystem.Instance?.SyncCompanionEquipment(target);
            var legacyItem = CompanionConvertEquipmentToItem(unequipped);
            currentPlayer.Inventory.Add(legacyItem);
            await SaveGearTakenFromNpc(target);   // v1.1.13: saved at once (a companion: one player save)

            terminal.WriteLine("");
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.took_from", ItemNames.Display(unequipped), target.DisplayName));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("inn.added_inventory"));
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.failed_unequip"));
        }

        await Pacing.Wait(2000);
    }

    private async Task CompanionTakeAllEquipment(Character target)
    {
        terminal.WriteLine("");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.take_all_confirm", target.DisplayName));
        terminal.Write(Loc.Get("inn.leave_nothing"));
        terminal.SetColor("white");

        if (!await terminal.AskYesNoAsync(""))
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.cancelled"));
            await Pacing.Wait(1000);
            return;
        }

        int itemsTaken = 0, itemsLeft = 0;
        var cursedItems = new List<string>();

        foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
        {
            if (slot == EquipmentSlot.None) continue;
            var item = target.GetEquipment(slot);
            if (item != null)
            {
                if (item.IsCursed)
                {
                    cursedItems.Add(GetEquipmentDisplayName(item));
                    continue;
                }
                if (currentPlayer.IsInventoryFull) { itemsLeft++; continue; }   // 1.3.22: what does not fit stays on

                var unequipped = target.UnequipSlot(slot);
                if (unequipped != null)
                {
                    var legacyItem = CompanionConvertEquipmentToItem(unequipped);
                    currentPlayer.Inventory.Add(legacyItem);
                    itemsTaken++;
                }
            }
        }

        target.RecalculateStats();
        // v0.57.7 — sync wrapper take-all back to Companion (Hesperos report)
        if (itemsTaken > 0 && target.IsCompanion)
            CompanionSystem.Instance?.SyncCompanionEquipment(target);
        if (itemsTaken > 0) await SaveGearTakenFromNpc(target);   // v1.1.13: saved at once (a companion: one player save)

        terminal.WriteLine("");
        if (itemsTaken > 0)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.took_items", itemsTaken, itemsTaken != 1 ? "s" : "", target.DisplayName));
        }
        else
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.no_equipment_to_take", target.DisplayName));
        }

        if (cursedItems.Count > 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.cursed_not_removed", string.Join(", ", cursedItems)));
        }
        if (itemsLeft > 0)
        {
            terminal.SetColor("yellow");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("pack.take_some", itemsTaken, itemsLeft));
        }

        await Pacing.Wait(2000);
    }







    private Item CompanionConvertEquipmentToItem(Equipment equipment)
    {
        // Delegate to the canonical implementation that preserves LootEffects
        // (INT, CON, enchantments, proc effects)
        return currentPlayer.ConvertEquipmentToLegacyItem(equipment);
    }

    private ObjType CompanionSlotToObjType(EquipmentSlot slot) => slot switch
    {
        EquipmentSlot.Head => ObjType.Head,
        EquipmentSlot.Body => ObjType.Body,
        EquipmentSlot.Arms => ObjType.Arms,
        EquipmentSlot.Hands => ObjType.Hands,
        EquipmentSlot.Legs => ObjType.Legs,
        EquipmentSlot.Feet => ObjType.Feet,
        EquipmentSlot.MainHand => ObjType.Weapon,
        EquipmentSlot.OffHand => ObjType.Shield,
        EquipmentSlot.Neck => ObjType.Neck,
        EquipmentSlot.Neck2 => ObjType.Neck,
        EquipmentSlot.LFinger => ObjType.Fingers,
        EquipmentSlot.RFinger => ObjType.Fingers,
        EquipmentSlot.Cloak => ObjType.Abody,
        EquipmentSlot.Waist => ObjType.Waist,
        _ => ObjType.Magic
    };

    /// <summary>
    /// Manage combat abilities for a companion - toggle on/off
    /// </summary>
    private async Task ManageCompanionAbilities(Companion companion)
    {
        // Map CombatRole to CharacterClass (same as GetCompanionsAsCharacters)
        var charClass = companion.CombatClass;

        while (true)
        {
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("dungeon.skills_header", companion.Name.ToUpper()), "bright_cyan");
            terminal.SetColor("white");
            terminal.WriteLine("  " + Loc.Get("inn.skills_role_line", RoleName(companion.CombatRole), GameConfig.GetLocalizedClassName(charClass), companion.Level));
            terminal.WriteLine("");

            // Get all abilities for this class at this level
            var tempChar = new Character { Class = charClass, Level = companion.Level };
            var abilities = ClassAbilitySystem.GetAvailableAbilities(tempChar);

            // v0.57.11: also show spells the companion can cast. Players
            // reported (Glamdring) that Mira was casting group heal regardless
            // of which abilities they disabled, because spells were a parallel
            // system the Inn UI never exposed. Now we list both.
            var spells = SpellSystem.GetAllSpellsForClass(charClass)
                ?.Where(s => companion.Level >= SpellSystem.GetLevelRequired(charClass, s.Level))
                .OrderBy(s => s.Level)
                .ToList() ?? new List<SpellSystem.SpellInfo>();

            if (abilities.Count == 0 && spells.Count == 0)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.no_abilities_yet"));
                await terminal.PressAnyKey();
                return;
            }

            int enabledCount = 0;
            int enabledSpells = 0;
            // 1.2.8: the mana shown is what a cast charges this companion in a fight (its Wisdom lowers it)
            var caster = CompanionSystem.BuildCombatCharacter(companion);
            var layout = SkillLayout.For(
                abilities.Select(a => (a.DisplayName, SkillCost("inn.skill_cost_st", ClassAbilitySystem.GetEffectiveStaminaCost(a)), Loc.Get("ability.level_tag", a.LevelRequired)))
                    .Concat(spells.Select(sp => (sp.DisplayName, SkillCost("inn.skill_cost_mp", SpellSystem.CalculateManaCost(sp, caster)), Loc.Get("ability.level_tag", SpellSystem.GetLevelRequired(charClass, sp.Level))))));

            // --- Abilities section ---
            if (abilities.Count > 0)
            {
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("inn.skills_abilities_header")}");
                terminal.SetColor("gray");

                for (int i = 0; i < abilities.Count; i++)
                {
                    var ability = abilities[i];
                    bool isDisabled = companion.DisabledAbilities.Contains(ability.Id);
                    if (!isDisabled) enabledCount++;

                    WriteSkillRow(layout, i + 1, isDisabled, ability.DisplayName,
                        SkillCost("inn.skill_cost_st", ClassAbilitySystem.GetEffectiveStaminaCost(ability)),
                        Loc.Get("ability.level_tag", ability.LevelRequired), ability.DisplayDescription);
                }
            }

            // --- Spells section ---
            if (spells.Count > 0)
            {
                if (abilities.Count > 0)
                    terminal.WriteLine("");
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  {Loc.Get("inn.skills_spells_header")}");
                terminal.SetColor("gray");

                for (int i = 0; i < spells.Count; i++)
                {
                    var spell = spells[i];
                    int displayIdx = abilities.Count + i + 1;
                    bool isDisabled = companion.DisabledSpells.Contains(spell.Name);
                    if (!isDisabled) enabledSpells++;

                    WriteSkillRow(layout, displayIdx, isDisabled, spell.DisplayName,
                        SkillCost("inn.skill_cost_mp", SpellSystem.CalculateManaCost(spell, caster)),
                        Loc.Get("ability.level_tag", SpellSystem.GetLevelRequired(charClass, spell.Level)), spell.DisplayDescription);
                }
            }

            terminal.WriteLine("");
            terminal.SetColor("gray");
            if (abilities.Count > 0 && spells.Count > 0)
                terminal.WriteLine("  " + Loc.Get("inn.abilities_spells_enabled", enabledCount, abilities.Count, enabledSpells, spells.Count));
            else if (abilities.Count > 0)
                terminal.WriteLine("  " + Loc.Get("inn.abilities_enabled", enabledCount, abilities.Count));
            else
                terminal.WriteLine("  " + Loc.Get("inn.spells_enabled", enabledSpells, spells.Count));
            terminal.WriteLine("");
            terminal.SetColor("yellow");
            terminal.WriteLine("  " + Loc.Get(IsScreenReader ? "inn.skills_options_sr" : "inn.skills_options"));
            terminal.WriteLine("");

            var input = await terminal.GetInput(Loc.Get("ui.choice"));
            if (string.IsNullOrWhiteSpace(input) || input.Trim() == "0") break;

            if (input.Trim().ToUpper() == "A")
            {
                companion.DisabledAbilities.Clear();
                companion.DisabledSpells.Clear();
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("inn.all_abilities_enabled"));
                await Pacing.Wait(800);
                continue;
            }

            // Indices 1..abilities.Count toggle abilities; indices beyond toggle spells.
            if (int.TryParse(input.Trim(), out int idx) && idx >= 1 && idx <= abilities.Count + spells.Count)
            {
                if (idx <= abilities.Count)
                {
                    var ability = abilities[idx - 1];
                    if (companion.DisabledAbilities.Contains(ability.Id))
                    {
                        companion.DisabledAbilities.Remove(ability.Id);
                        terminal.SetColor("bright_green");
                        terminal.WriteLine("  " + Loc.Get("inn.enabled", ability.DisplayName));
                    }
                    else
                    {
                        companion.DisabledAbilities.Add(ability.Id);
                        terminal.SetColor("red");
                        terminal.WriteLine("  " + Loc.Get("inn.disabled", ability.DisplayName));
                    }
                }
                else
                {
                    var spell = spells[idx - abilities.Count - 1];
                    if (companion.DisabledSpells.Contains(spell.Name))
                    {
                        companion.DisabledSpells.Remove(spell.Name);
                        terminal.SetColor("bright_green");
                        terminal.WriteLine("  " + Loc.Get("inn.enabled", spell.DisplayName));
                    }
                    else
                    {
                        companion.DisabledSpells.Add(spell.Name);
                        terminal.SetColor("red");
                        terminal.WriteLine("  " + Loc.Get("inn.disabled", spell.DisplayName));
                    }
                }
                await Pacing.Wait(600);
            }
        }

        await SaveSystem.Instance.AutoSave(currentPlayer);
    }

    #endregion

    #endregion

    #region Stat Training

    private async Task HandleStatTraining()
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("inn.master_trainer"), "bright_yellow");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.trainer_intro1"));
        terminal.WriteLine(Loc.Get("inn.trainer_intro2"));
        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.trainer_quote1"));
        terminal.WriteLine(Loc.Get("inn.trainer_quote2"));
        terminal.WriteLine(Loc.Get("inn.trainer_quote3"));
        terminal.WriteLine("");

        var statNames = new[] { "STR", "DEX", "CON", "INT", "WIS", "CHA", "AGI", "STA" };
        var statLabels = new[] { Loc.Get("inn.train_stat_strength"), Loc.Get("inn.train_stat_dexterity"), Loc.Get("inn.train_stat_constitution"), Loc.Get("inn.train_stat_intelligence"), Loc.Get("inn.train_stat_wisdom"), Loc.Get("inn.train_stat_charisma"), Loc.Get("inn.train_stat_agility"), Loc.Get("inn.train_stat_stamina") };

        terminal.SetColor("cyan");
        terminal.WriteLine($"{Cell(Loc.Get("inn.train_header_num"), 4)} {Cell(Loc.Get("inn.train_header_stat"), 16)} {Cell(Loc.Get("inn.train_header_current"), 10)} {Cell(Loc.Get("inn.train_header_trained"), 10)} {Cell(Loc.Get("inn.train_header_next_cost"), 12)}");
        WriteDivider(55, "darkgray");

        for (int i = 0; i < statNames.Length; i++)
        {
            int timesTrained = 0;
            currentPlayer.StatTrainingCounts?.TryGetValue(statNames[i], out timesTrained);

            long currentVal = GetStatValue(statNames[i]);
            string trainedStr = $"{timesTrained}/{GameConfig.MaxStatTrainingsPerStat}";

            if (timesTrained >= GameConfig.MaxStatTrainingsPerStat)
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine($"{Cell((i + 1).ToString(), 4)} {Cell(statLabels[i], 16)} {Cell(currentVal.ToString(), 10)} {Cell(trainedStr, 10)} {Cell(Loc.Get("inn.train_maxed"), 12)}");
            }
            else
            {
                long cost = CalculateTrainingCost(timesTrained);
                terminal.SetColor("white");
                string trainRow = $"{Cell((i + 1).ToString(), 4)} {Cell(statLabels[i], 16)} {Cell(currentVal.ToString(), 10)} {Cell(trainedStr, 10)} {cost:N0}g";
                terminal.Write(trainRow);

                // Show material requirements for 4th/5th training
                var matReqs = GetTrainingMaterialRequirements(timesTrained);
                if (matReqs != null)
                {
                    // v1.2.5: the materials go on a second row, under the stat, when they would pass 79 columns
                    if (TextWidth.Width(trainRow) + 2 + TrainingMaterialsWidth(matReqs) > 79)
                    {
                        terminal.WriteLine("");
                        terminal.Write("   ");
                    }
                    terminal.Write("  ");
                    for (int j = 0; j < matReqs.Length; j++)
                    {
                        var mat = GameConfig.GetMaterialById(matReqs[j].materialId);
                        bool has = currentPlayer.HasMaterial(matReqs[j].materialId, matReqs[j].count);
                        terminal.SetColor(has ? "bright_green" : "red");
                        terminal.Write($"{matReqs[j].count}x {mat?.LocName ?? matReqs[j].materialId}");
                        if (j < matReqs.Length - 1)
                        {
                            terminal.SetColor("gray");
                            terminal.Write(" + ");
                        }
                    }
                }
                terminal.WriteLine("");
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.your_gold", currentPlayer.Gold.ToString("N0")));
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("inn.train_prompt"));
        terminal.SetColor("white");
        string input = await terminal.ReadLineAsync();

        if (int.TryParse(input, out int choice) && choice >= 1 && choice <= 8)
        {
            string statKey = statNames[choice - 1];
            string statLabel = statLabels[choice - 1];

            int timesTrained = 0;
            currentPlayer.StatTrainingCounts?.TryGetValue(statKey, out timesTrained);

            if (timesTrained >= GameConfig.MaxStatTrainingsPerStat)
            {
                terminal.WriteLine("");
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("inn.stat_maxed_quote", statLabel));
                terminal.WriteLine(Loc.Get("inn.find_other_ways"));
                await terminal.PressAnyKey();
                return;
            }

            long cost = CalculateTrainingCost(timesTrained);

            if (currentPlayer.Gold < cost)
            {
                terminal.WriteLine("");
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("inn.need_gold_train", cost.ToString("N0"), currentPlayer.Gold.ToString("N0")));
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("inn.come_back_afford"));
                await terminal.PressAnyKey();
                return;
            }

            // Check material requirements for 4th/5th training
            var trainingMatReqs = GetTrainingMaterialRequirements(timesTrained);
            if (trainingMatReqs != null)
            {
                var missing = trainingMatReqs.Where(r => !currentPlayer.HasMaterial(r.materialId, r.count)).ToList();
                if (missing.Count > 0)
                {
                    terminal.WriteLine("");
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine(Loc.Get("inn.need_materials"));
                    foreach (var req in missing)
                    {
                        var mat = GameConfig.GetMaterialById(req.materialId);
                        terminal.SetColor("red");
                        terminal.WriteLine($"  {Loc.Get("inn.missing_material", req.count, mat?.LocName ?? req.materialId)}");
                    }
                    terminal.SetColor("darkgray");
                    terminal.WriteLine($"  {Loc.Get("inn.materials_dungeon")}");
                    await terminal.PressAnyKey();
                    return;
                }
            }

            // Pay and train
            currentPlayer.Gold -= cost;
            currentPlayer.Statistics?.RecordGoldSpent(cost);

            // Consume materials
            if (trainingMatReqs != null)
            {
                foreach (var req in trainingMatReqs)
                {
                    currentPlayer.ConsumeMaterial(req.materialId, req.count);
                    var mat = GameConfig.GetMaterialById(req.materialId);
                    terminal.SetColor(mat?.Color ?? "white");
                    WriteUnder("  ", Loc.Get("inn.material_dissolves", mat?.LocName ?? req.materialId));
                }
                await Pacing.Wait(500);
            }

            // Apply the +1 stat bonus
            ApplyStatBonus(statKey);

            // Record training
            currentPlayer.StatTrainingCounts ??= new Dictionary<string, int>();
            currentPlayer.StatTrainingCounts[statKey] = timesTrained + 1;

            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("inn.pay_trainer", cost.ToString("N0")));
            terminal.WriteLine("");

            // Training narrative
            switch (statKey)
            {
                case "STR":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_str"));
                    break;
                case "DEX":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_dex"));
                    break;
                case "CON":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_con"));
                    break;
                case "INT":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_int"));
                    break;
                case "WIS":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_wis"));
                    break;
                case "CHA":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_cha"));
                    break;
                case "AGI":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_agi"));
                    break;
                case "STA":
                    terminal.SetColor("white");
                    terminal.WriteLine(Loc.Get("inn.train_sta"));
                    break;
            }

            await Pacing.Wait(1500);
            terminal.WriteLine("");
            terminal.SetColor("bright_green");
            long newVal = GetStatValue(statKey);
            terminal.WriteLine(Loc.Get("inn.stat_increased", statLabel, newVal));
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("inn.sessions_remaining", GameConfig.MaxStatTrainingsPerStat - timesTrained - 1, statLabel));
        }

        await terminal.PressAnyKey();
    }

    private long CalculateTrainingCost(int timesTrained)
    {
        long baseCost = currentPlayer.Level * GameConfig.StatTrainingBaseCostPerLevel;
        return baseCost * (long)((timesTrained + 1) * (timesTrained + 1));
    }

    /// <summary>
    /// Returns material requirements for the Nth stat training (0-indexed).
    /// 4th training (index 3) requires Heart of the Ocean.
    /// 5th training (index 4) requires Heart of the Ocean + Eye of Manwe.
    /// </summary>
    /// <summary>v1.2.5: the visible width of "1x Name + 1x Name" for a training's materials, in the reader's language.</summary>
    internal static int TrainingMaterialsWidth((string materialId, int count)[] reqs) =>
        reqs.Sum(r => $"{r.count}x {GameConfig.GetMaterialById(r.materialId)?.LocName ?? r.materialId}".Length) + 3 * (reqs.Length - 1);

    internal static (string materialId, int count)[]? GetTrainingMaterialRequirements(int timesTrained)
    {
        return timesTrained switch
        {
            3 => new[] { ("heart_of_the_ocean", 1) },
            4 => new[] { ("heart_of_the_ocean", 1), ("eye_of_manwe", 1) },
            _ => null
        };
    }

    private long GetStatValue(string statKey)
    {
        return statKey switch
        {
            "STR" => currentPlayer.Strength,
            "DEX" => currentPlayer.Dexterity,
            "CON" => currentPlayer.Constitution,
            "INT" => currentPlayer.Intelligence,
            "WIS" => currentPlayer.Wisdom,
            "CHA" => currentPlayer.Charisma,
            "AGI" => currentPlayer.Agility,
            "STA" => currentPlayer.Stamina,
            _ => 0
        };
    }

    private void ApplyStatBonus(string statKey)
    {
        switch (statKey)
        {
            case "STR": currentPlayer.BaseStrength++; currentPlayer.Strength++; break;
            case "DEX": currentPlayer.BaseDexterity++; currentPlayer.Dexterity++; break;
            case "CON": currentPlayer.BaseConstitution++; currentPlayer.Constitution++; break;
            case "INT": currentPlayer.BaseIntelligence++; currentPlayer.Intelligence++; break;
            case "WIS": currentPlayer.BaseWisdom++; currentPlayer.Wisdom++; break;
            case "CHA": currentPlayer.BaseCharisma++; currentPlayer.Charisma++; break;
            case "AGI": currentPlayer.BaseAgility++; currentPlayer.Agility++; break;
            case "STA": currentPlayer.BaseStamina++; currentPlayer.Stamina++; break;
        }
    }

    #endregion

    #region Gambling Den

    private async Task HandleGamblingDen()
    {
        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("inn.gambling_den"), "bright_red");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.gambling_intro1"));
        terminal.WriteLine(Loc.Get("inn.gambling_intro2"));
        terminal.WriteLine("");

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.your_gold", currentPlayer.Gold.ToString("N0")));
        terminal.WriteLine("");

        var armWrestles = currentPlayer.ArmWrestlesToday;

        if (IsScreenReader)
        {
            terminal.WriteLine(Loc.Get("inn.games_available"));
            terminal.WriteLine("");
            WriteSRMenuOption("1", Loc.Get("inn.game_dice"));
            WriteSRMenuOption("2", Loc.Get("inn.game_bones"));
            WriteSRMenuOption("3", Loc.Get("inn.game_arm_wrestling", armWrestles, GameConfig.MaxArmWrestlesPerDay));
        }
        else
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("inn.games_available"));
            terminal.WriteLine("");

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("1");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.game_highlow"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("2");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.game_skulls"));

            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("3");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            terminal.SetColor("white");
            terminal.WriteLine(Loc.Get("inn.game_arm_wrestling", armWrestles, GameConfig.MaxArmWrestlesPerDay));
        }

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("inn.choose_game"));
        terminal.SetColor("white");
        string input = await terminal.ReadLineAsync();

        switch (input?.Trim())
        {
            case "1":
                await PlayHighLowDice();
                break;
            case "2":
                await PlaySkullAndBones();
                break;
            case "3":
                await PlayArmWrestling();
                break;
        }
    }

    private async Task PlayHighLowDice()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.high_low_dice"), "bright_yellow");
        terminal.WriteLine("");

        if (currentPlayer.Gold <= 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.no_gold_wager"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.gold_on_hand", currentPlayer.Gold.ToString("N0")));
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("inn.how_much_wager"));
        terminal.SetColor("white");
        string betInput = await terminal.ReadLineAsync();

        if (!long.TryParse(betInput, out long bet) || bet <= 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.invalid_bet"));
            await terminal.PressAnyKey();
            return;
        }

        if (bet > currentPlayer.Gold)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.not_enough_gold_wager"));
            await terminal.PressAnyKey();
            return;
        }

        // v1.0.4: the stake leaves the purse now, and the running pot is house money until the
        // player collects it. Before, nothing was debited up front and a loss after a double-down
        // subtracted the WHOLE pot (stake plus winnings the player had never been paid) from real
        // gold, so betting everything and losing after two doubles left a player at -2.24x their
        // purse. Reported live at almost -1,000,000 gold. Now the most a round can cost is the
        // stake, so doubling never needs an affordability check and gold cannot go negative.
        long stake = bet;
        currentPlayer.Gold -= stake;
        long pot = stake;

        var rng = Random.Shared;
        int doubleDownCount = 0;

        while (true)
        {
            int firstRoll = rng.Next(1, 7);
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("inn.dealer_rolls", firstRoll));
            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("inn.hl_will_next_be"));
            terminal.SetColor("bright_yellow");
            terminal.Write("[H]");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("inn.hl_igher_or"));
            terminal.SetColor("bright_yellow");
            terminal.Write("[L]");
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("inn.hl_ower"));
            terminal.SetColor("white");
            string guess = (await terminal.ReadLineAsync()).ToUpper().Trim();

            if (guess != "H" && guess != "L")
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("inn.invalid_forfeited"));
                currentPlayer.Statistics?.RecordGoldSpent(stake); // the stake is already gone
                break;
            }

            int secondRoll = rng.Next(1, 7);
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("inn.next_roll", secondRoll));
            await Pacing.Wait(800);

            if (secondRoll == firstRoll)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("inn.tie_returned"));
                currentPlayer.Gold += pot; // push: whatever was riding comes back
                break;
            }

            bool guessedHigher = guess == "H";
            bool wasHigher = secondRoll > firstRoll;

            if (guessedHigher == wasHigher)
            {
                long winnings = (long)(pot * GameConfig.HighLowPayoutMultiplier) - pot;
                pot += winnings;
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("inn.you_win", winnings.ToString("N0")));
                doubleDownCount++;

                if (doubleDownCount < GameConfig.GamblingMaxDoubleDown)
                {
                    terminal.WriteLine("");
                    terminal.SetColor("cyan");
                    terminal.Write(Loc.Get("inn.double_nothing", pot.ToString("N0")));
                    terminal.SetColor("bright_yellow");
                    terminal.Write("[Y]");
                    terminal.SetColor("cyan");
                    terminal.Write("/");
                    terminal.SetColor("bright_yellow");
                    terminal.Write("[N]");
                    terminal.SetColor("cyan");
                    terminal.Write(" ");
                    terminal.SetColor("white");
                    if (await terminal.AskYesNoAsync(""))
                        continue; // the pot rides; only the stake was ever real money

                    currentPlayer.Gold += pot;
                    break;
                }
                else
                {
                    currentPlayer.Gold += pot;
                    terminal.SetColor("yellow");
                    terminal.WriteLine(Loc.Get("inn.max_double_down"));
                    break;
                }
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("inn.you_lose", pot.ToString("N0"))); // the figure the player was just asked to risk
                currentPlayer.Statistics?.RecordGoldSpent(stake); // the pot is gone; the purse already paid the stake
                break;
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.gold_remaining", currentPlayer.Gold.ToString("N0")));
        await terminal.PressAnyKey();
    }

    private async Task PlaySkullAndBones()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.skull_bones"), "bright_cyan");
        terminal.WriteLine("");

        if (currentPlayer.Gold <= 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.no_gold_wager"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.sb_rules1"));
        terminal.WriteLine(Loc.Get("inn.sb_rules2"));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.gold_on_hand", currentPlayer.Gold.ToString("N0")));
        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("inn.how_much_wager"));
        terminal.SetColor("white");
        string betInput = await terminal.ReadLineAsync();

        if (!long.TryParse(betInput, out long bet) || bet <= 0 || bet > currentPlayer.Gold)
        {
            terminal.SetColor("red");
            terminal.WriteLine(bet > currentPlayer.Gold ? Loc.Get("inn.not_enough_gold_bet") : Loc.Get("inn.invalid_bet"));
            await terminal.PressAnyKey();
            return;
        }

        var rng = Random.Shared;
        string[] faceTiles = { Loc.Get("inn.tile_skull"), Loc.Get("inn.tile_crown"), Loc.Get("inn.tile_sword") };

        // Player's turn
        int playerTotal = 0;
        int playerCards = 0;
        var playerHand = new List<string>();

        int DrawTile()
        {
            int val = rng.Next(1, 11);
            if (val == 10)
            {
                string face = faceTiles[rng.Next(faceTiles.Length)];
                playerHand.Add(face);
            }
            else
            {
                playerHand.Add(val.ToString());
            }
            return val;
        }

        // Initial two tiles
        int tile1 = DrawTile();
        playerTotal += tile1;
        playerCards++;
        int tile2 = DrawTile();
        playerTotal += tile2;
        playerCards++;

        // Check for blackjack
        bool playerBlackjack = playerTotal == 21 && playerCards == 2;

        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.sb_your_tiles", string.Join(", ", playerHand), playerTotal));

        if (playerBlackjack)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.sb_natural21"));
        }

        // Player draws
        while (playerTotal < 21 && !playerBlackjack)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_yellow");
            terminal.Write(Loc.Get("inn.sb_hit"));
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("inn.sb_or"));
            terminal.SetColor("bright_yellow");
            terminal.Write(Loc.Get("inn.sb_stand"));
            terminal.SetColor("cyan");
            terminal.Write("? ");
            terminal.SetColor("white");
            string action = (await terminal.ReadLineAsync()).ToUpper().Trim();

            if (action == "H")
            {
                int newTile = rng.Next(1, 11);
                string tileName = newTile == 10 ? faceTiles[rng.Next(faceTiles.Length)] : newTile.ToString();
                playerHand.Add(tileName);
                playerTotal += newTile;
                playerCards++;
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("inn.sb_drew", tileName, newTile, playerTotal));

                if (playerTotal > 21)
                {
                    terminal.SetColor("red");
                    terminal.WriteLine(Loc.Get("inn.sb_bust"));
                    currentPlayer.Gold -= bet;
                    currentPlayer.Statistics?.RecordGoldSpent(bet);
                    terminal.WriteLine(Loc.Get("inn.sb_bust_lose", bet.ToString("N0"), currentPlayer.Gold.ToString("N0")));
                    await terminal.PressAnyKey();
                    return;
                }
            }
            else
            {
                break;
            }
        }

        // Dealer's turn
        terminal.WriteLine("");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.sb_dealer_turn"));
        await Pacing.Wait(800);

        int dealerTotal = 0;
        int dealerCards = 0;
        while (dealerTotal < 17)
        {
            int tile = rng.Next(1, 11);
            dealerTotal += tile;
            dealerCards++;
        }

        bool dealerBlackjack = dealerTotal == 21 && dealerCards == 2;
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.sb_dealer_total", dealerTotal));
        await Pacing.Wait(500);

        // Determine winner
        terminal.WriteLine("");
        if (dealerTotal > 21)
        {
            terminal.SetColor("bright_green");
            long winnings = playerBlackjack ? (long)(bet * GameConfig.BlackjackBonusPayout) - bet : bet;
            terminal.WriteLine(Loc.Get("inn.sb_dealer_busts", winnings.ToString("N0")));
            currentPlayer.Gold += winnings;
        }
        else if (playerBlackjack && !dealerBlackjack)
        {
            long winnings = (long)(bet * GameConfig.BlackjackBonusPayout) - bet;
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.sb_beats_dealer", winnings.ToString("N0")));
            currentPlayer.Gold += winnings;
        }
        else if (playerTotal > dealerTotal)
        {
            long winnings = (long)(bet * GameConfig.BlackjackPayoutMultiplier) - bet;
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.sb_you_beat", winnings.ToString("N0")));
            currentPlayer.Gold += winnings;
        }
        else if (playerTotal == dealerTotal)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.sb_push"));
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.sb_dealer_wins", bet.ToString("N0")));
            currentPlayer.Gold -= bet;
            currentPlayer.Statistics?.RecordGoldSpent(bet);
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.gold_remaining", currentPlayer.Gold.ToString("N0")));
        await terminal.PressAnyKey();
    }

    private async Task PlayArmWrestling()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("inn.arm_wrestling"), "bright_red");
        terminal.WriteLine("");

        var armWrestles = currentPlayer.ArmWrestlesToday;
        if (armWrestles >= GameConfig.MaxArmWrestlesPerDay)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.aw_enough_today"));
            await terminal.PressAnyKey();
            return;
        }

        // Find an NPC to wrestle
        var allNPCs = NPCSpawnSystem.Instance?.ActiveNPCs;
        if (allNPCs == null || allNPCs.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.aw_no_interested"));
            await terminal.PressAnyKey();
            return;
        }

        var rng = Random.Shared;
        var candidates = allNPCs.Where(n => n.IsAlive && !n.IsDead).ToList();
        if (candidates.Count == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.aw_no_interested"));
            await terminal.PressAnyKey();
            return;
        }

        var opponent = candidates[rng.Next(candidates.Count)];
        long wagerAmount = opponent.Level * GameConfig.ArmWrestleBetPerLevel;

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.aw_challenger_slams", opponent.DisplayName, opponent.Level, opponent.Strength));
        terminal.WriteLine(Loc.Get("inn.aw_challenger_grins"));
        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("inn.aw_wager_challenge", wagerAmount.ToString("N0")));
        terminal.WriteLine("");

        if (currentPlayer.Gold < wagerAmount)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.aw_need_gold", wagerAmount.ToString("N0")));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("cyan");
        terminal.Write(Loc.Get("inn.aw_accept_challenge", wagerAmount.ToString("N0")));
        terminal.SetColor("bright_yellow");
        terminal.Write("[Y]");
        terminal.SetColor("cyan");
        terminal.Write("/");
        terminal.SetColor("bright_yellow");
        terminal.Write("[N]");
        terminal.SetColor("cyan");
        terminal.Write(" ");
        terminal.SetColor("white");
        if (!await terminal.AskYesNoAsync(""))
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.aw_back_away"));
            await terminal.PressAnyKey();
            return;
        }

        // v0.65.3: single-player previously tracked this in a transient InnLocation field
        // (_armWrestlesToday) that the daily reset never cleared, so the cap stuck at 3/3 after
        // sleeping until the location object was recreated on reload. Now both modes use the
        // persisted, daily-reset Character counter.
        currentPlayer.ArmWrestlesToday++;

        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.aw_clasp_hands"));
        await Pacing.Wait(1000);
        terminal.WriteLine(Loc.Get("inn.aw_three_two_one"));
        await Pacing.Wait(800);

        // STR contest with randomness
        double playerScore = currentPlayer.Strength * (0.7 + rng.NextDouble() * 0.6);
        double npcScore = opponent.Strength * (0.7 + rng.NextDouble() * 0.6);

        terminal.WriteLine("");
        if (playerScore > npcScore)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.aw_you_slam", opponent.DisplayName));
            terminal.WriteLine(Loc.Get("inn.aw_you_win", wagerAmount.ToString("N0")));
            currentPlayer.Gold += wagerAmount;
            opponent.Gold = Math.Max(0, opponent.Gold - wagerAmount); // v1.1.1: the wager was minted, not transferred

            // Positive impression
            if (opponent.Brain?.Memory != null && currentPlayer.Name2 != null)
            {
                var impr = opponent.Brain.Memory.CharacterImpressions;
                impr[currentPlayer.Name2] = (impr.TryGetValue(currentPlayer.Name2, out float c1) ? c1 : 0f) + 0.1f;
            }
        }
        else if (playerScore < npcScore)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("inn.aw_they_slam", opponent.DisplayName));
            terminal.WriteLine(Loc.Get("inn.aw_you_lose", wagerAmount.ToString("N0")));
            currentPlayer.Gold -= wagerAmount;
            opponent.Gold += wagerAmount; // v1.1.1: the loss was destroyed, not paid
            currentPlayer.Statistics?.RecordGoldSpent(wagerAmount);

            // Slightly negative impression
            if (opponent.Brain?.Memory != null && currentPlayer.Name2 != null)
            {
                var impr = opponent.Brain.Memory.CharacterImpressions;
                impr[currentPlayer.Name2] = (impr.TryGetValue(currentPlayer.Name2, out float c2) ? c2 : 0f) - 0.1f;
            }
        }
        else
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.aw_draw"));
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("inn.gold_remaining", currentPlayer.Gold.ToString("N0")));
        terminal.SetColor("darkgray");
        var armWrestlesDone = currentPlayer.ArmWrestlesToday;
        terminal.WriteLine(Loc.Get("inn.aw_matches_today", armWrestlesDone, GameConfig.MaxArmWrestlesPerDay));
        await terminal.PressAnyKey();
    }

    #endregion

    #region Rent a Room (Online Mode)

    /// <summary>
    /// 1.2.5: the room's gold summary ("Your gold: ... | Room: ... | Total: ...") as rows of at most 79 columns. It
    /// stays one row when it fits; otherwise a new row, indented as the first, starts at a "  |  " separator.
    /// </summary>
    internal static List<string> RentSummaryRows(string text)
    {
        var rows = new List<string>();
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            if (line.Length <= 79) { rows.Add(line); continue; }
            string indent = new string(' ', line.Length - line.TrimStart().Length);
            string current = "";
            foreach (var part in line.Trim().Split("  |  "))
            {
                if (current.Length == 0) current = indent + part;
                else if (current.Length + 5 + part.Length <= 79) current += "  |  " + part;
                else { rows.Add(current); current = indent + part; }
            }
            rows.Add(current);
        }
        return rows;
    }

    /// <summary>1.2.5: a sleeper list entry, wrapped at 79 columns with later rows under the text.</summary>
    internal static List<string> SleeperRows(int number, string text)
    {
        string prefix = $"  {number}. ";
        return UIHelper.WrapAfterPrefix(prefix, text, 79)
            .Select((row, i) => (i == 0 ? prefix : new string(' ', prefix.Length)) + row).ToList();
    }

    /// <summary>1.2.5: the mail a murdered sleeper gets, in the given language; the item name is the stored name.</summary>
    internal static string SleepMurderMail(string lang, string murderer, long gold, string? itemName, string? itemFamily = null) => itemName != null
        ? Loc.GetIn(lang, "inn.mail_sleep_murder_item", murderer, $"{gold:N0}", ItemNames.DisplayIn(lang, itemName, itemFamily))   // v1.2.5
        : Loc.GetIn(lang, "inn.mail_sleep_murder", murderer, $"{gold:N0}");

    /// <summary>1.2.5: a companion's combat role in the player's language (inn.role_tank and so on).</summary>
    internal static string RoleName(CombatRole role) => Loc.Get($"inn.role_{role.ToString().ToLowerInvariant()}");

    /// <summary>1.2.5: writes text after a prefix, word-wrapped at 79 columns, later rows under the text.</summary>
    private void WriteUnder(string prefix, string text)
    {
        var rows = UIHelper.WrapAfterPrefix(prefix, text, 79);
        for (int i = 0; i < rows.Count; i++)
            terminal.WriteLine((i == 0 ? prefix : new string(' ', prefix.Length)) + rows[i]);
    }

    /// <summary>
    /// 1.2.5: the columns of the companion combat skills list, from the longest on/off tag, name, cost and level
    /// text in the player's language. English keeps the old widths (name 24, level 5).
    /// </summary>
    internal sealed record SkillLayout(int TagWidth, int NameWidth, int CostWidth, int LevelWidth)
    {
        internal const int Width = 79;
        internal const int ContinuationIndent = 8;

        internal static SkillLayout For(IEnumerable<(string name, string cost, string level)> rows)
        {
            var list = rows.ToList();
            return new SkillLayout(
                Math.Max(TextWidth.Width(Loc.Get("inn.skill_off")), TextWidth.Width(Loc.Get("inn.skill_on"))) + 2,
                Math.Max(24, list.Select(r => TextWidth.Width(r.name)).DefaultIfEmpty(0).Max()),
                list.Select(r => TextWidth.Width(r.cost)).DefaultIfEmpty(0).Max(),
                Math.Max(5, list.Select(r => TextWidth.Width(r.level)).DefaultIfEmpty(0).Max()));
        }

        /// <summary>The column the description starts at: "  [NN] " + tag + name + " " + cost + "  " + level + "  ".</summary>
        internal int DescColumn => 7 + TagWidth + 1 + NameWidth + 1 + CostWidth + 2 + LevelWidth + 2;

        /// <summary>The description split into the part on the skill's row and the rows under it.</summary>
        internal (string first, List<string> rest) SplitDescription(string desc)
        {
            int room = Width - DescColumn;
            var words = (desc ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int taken = 0, used = 0;
            while (room >= 12 && taken < words.Length && used + (taken > 0 ? 1 : 0) + UsurperRemake.UI.TextWidth.Width(words[taken]) <= room)
            {
                used += (taken > 0 ? 1 : 0) + UsurperRemake.UI.TextWidth.Width(words[taken]);
                taken++;
            }
            string first = string.Join(" ", words.Take(taken));
            var rest = taken < words.Length
                ? UIHelper.WordWrap(string.Join(" ", words.Skip(taken)), Width - ContinuationIndent)
                : new List<string>();
            return (first, rest);
        }
    }

    /// <summary>A stamina or mana cost, the number right-aligned in two columns as before.</summary>
    private static string SkillCost(string key, int cost) => Loc.Get(key, $"{cost,2}");

    private void WriteSkillRow(SkillLayout layout, int index, bool isDisabled, string name, string cost, string level, string desc)
    {
        terminal.SetColor("bright_yellow");
        terminal.Write($"  [{index,2}] ");
        terminal.SetColor(isDisabled ? "darkgray" : "bright_green");
        terminal.Write(TextWidth.PadRight($"[{Loc.Get(isDisabled ? "inn.skill_off" : "inn.skill_on")}]", layout.TagWidth + 1));
        terminal.SetColor(isDisabled ? "gray" : "white");
        terminal.Write(TextWidth.PadRight(name, layout.NameWidth));
        terminal.SetColor("darkgray");
        terminal.Write($" {TextWidth.PadLeft(cost, layout.CostWidth)}  {TextWidth.PadRight(level, layout.LevelWidth)}  ");
        terminal.SetColor(isDisabled ? "darkgray" : "gray");
        if (IsScreenReader)
        {
            terminal.WriteLine(desc);
            return;
        }
        var (first, rest) = layout.SplitDescription(desc);
        terminal.WriteLine(first);
        terminal.SetColor("dark_gray");
        foreach (var row in rest)
            terminal.WriteLine(new string(' ', SkillLayout.ContinuationIndent) + row);
    }

    /// <summary>v1.2.5: the Loc key of a sleep guard type's name; an unknown type (the castle's royal guards) is a Guard.</summary>
    internal static string GuardNameKey(string? type) => type switch
    {
        "rookie_npc" => "inn.guard_rookie",
        "veteran_npc" => "inn.guard_veteran",
        "elite_npc" => "inn.guard_elite",
        "hound" => "inn.guard_hound",
        "troll" => "inn.guard_troll",
        "drake" => "inn.guard_drake",
        _ => "inn.guard_default"
    };

    private static readonly string[] GuardNameKeys =
        { "inn.guard_rookie", "inn.guard_veteran", "inn.guard_elite", "inn.guard_hound", "inn.guard_troll", "inn.guard_drake", "inn.guard_default" };

    /// <summary>
    /// v1.2.5: the name stored for a sleep guard in sleeping_players.GuardsJson: English, whatever the hirer's
    /// language. The row is read by another player's attack and by the world simulation.
    /// </summary>
    internal static string GuardStoredName(string? type) => Loc.GetIn("en", GuardNameKey(type));

    /// <summary>
    /// v1.2.5: a sleep guard's name in the given language. A stored name that is the English of a guard key,
    /// or no stored name, shows through that key (the type's key when there is no name); any other stored name
    /// (a row saved before 1.2.5 in its writer's language) shows as stored.
    /// </summary>
    internal static string GuardNameIn(string lang, string? type, string? storedName)
    {
        if (string.IsNullOrEmpty(storedName)) return Loc.GetIn(lang, GuardNameKey(type));
        foreach (var key in GuardNameKeys)
            if (Loc.GetIn("en", key) == storedName) return Loc.GetIn(lang, key);
        return storedName;
    }

    /// <summary>GuardNameIn in the reader's language.</summary>
    internal static string GuardName(string? type, string? storedName) => GuardNameIn(GameConfig.Language, type, storedName);

    /// <summary>v1.2.5: the GuardsJson of a new room's hired guards: type, English name and HP ("[]" for none).</summary>
    internal static string HiredGuardsJson(IEnumerable<(string type, int hp)> guards)
    {
        var list = guards.Select(g => new { type = g.type, name = GuardStoredName(g.type), hp = g.hp, maxHp = g.hp }).ToList();
        return list.Count == 0 ? "[]" : JsonSerializer.Serialize(list);
    }

    /// <summary>
    /// v1.2.5: the guards of a GuardsJson row as a player's attack reads them, the stored name kept as it is
    /// (null when the row has none). A row that does not parse has no guards, as before.
    /// </summary>
    internal static List<(string type, string? name, int hp, int maxHp)> ParseAttackGuards(string? json)
    {
        var guards = new List<(string type, string? name, int hp, int maxHp)>();
        try
        {
            if (JsonNode.Parse(json ?? "[]") is JsonArray guardArray)
            {
                foreach (var g in guardArray)
                {
                    if (g == null) continue;
                    string gType = g["type"]?.GetValue<string>() ?? "rookie_npc";
                    string? gName = g["name"]?.GetValue<string>();
                    int gHp = g["hp"]?.GetValue<int>() ?? 50;
                    int gMaxHp = (g["maxHp"] ?? g["max_hp"])?.GetValue<int>() ?? gHp;   // v1.2.5: the hire writes maxHp, an older attack max_hp
                    guards.Add((gType, gName, gHp, gMaxHp));
                }
            }
        }
        catch { }
        return guards;
    }

    /// <summary>
    /// v1.2.5: the guards left after a player's attack, written back with the stored name (English when the row
    /// had none) and maxHp, the key the hire and the world simulation use (before, max_hp, which the world
    /// simulation could not read, so its NPC attacks skipped the surviving guards).
    /// </summary>
    internal static string AttackedGuardsJson(IEnumerable<(string type, string? name, int hp, int maxHp)> guards) =>
        JsonSerializer.Serialize(guards.Select(g => new { type = g.type, name = g.name ?? GuardStoredName(g.type), hp = g.hp, maxHp = g.maxHp }));

    private static (string type, string name, int baseCost, int baseHp)[] GetGuardOptions() => new[]
    {
        ("rookie_npc",  Loc.Get("inn.guard_rookie"),  GameConfig.GuardRookieBaseCost,  80),
        ("veteran_npc", Loc.Get("inn.guard_veteran"), GameConfig.GuardVeteranBaseCost, 150),
        ("elite_npc",   Loc.Get("inn.guard_elite"),   GameConfig.GuardEliteBaseCost,   250),
        ("hound",       Loc.Get("inn.guard_hound"),   GameConfig.GuardHoundBaseCost,   60),
        ("troll",       Loc.Get("inn.guard_troll"),    GameConfig.GuardTrollBaseCost,   200),
        ("drake",       Loc.Get("inn.guard_drake"),    GameConfig.GuardDrakeBaseCost,   300),
    };

    private async Task RentRoom()
    {
        long roomCost = (long)(currentPlayer.Level * GameConfig.InnRoomCostPerLevel);
        long totalAvailable = currentPlayer.Gold + currentPlayer.BankGold;
        if (totalAvailable < roomCost)
        {
            terminal.WriteLine(Loc.Get("inn.rent_need_gold", roomCost.ToString("N0"), currentPlayer.Gold.ToString("N0"), currentPlayer.BankGold.ToString("N0")), "red");
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("inn.rent_room"), "bright_cyan");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("inn.rent_room_cost", roomCost.ToString("N0")));
        terminal.WriteLine(Loc.Get("inn.rent_healed_logout"));
        terminal.SetColor("green");
        terminal.WriteLine(Loc.Get("inn.rent_sleep_bonus"));

        // Guard hiring loop
        var hiredGuards = new List<(string type, string name, int hp)>();
        float levelMultiplier = 1.0f + currentPlayer.Level / 10.0f;
        long totalGuardCost = 0;

        while (hiredGuards.Count < GameConfig.MaxSleepGuards)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("inn.rent_guards_hired", hiredGuards.Count, GameConfig.MaxSleepGuards));
            if (hiredGuards.Count > 0)
            {
                terminal.SetColor("cyan");
                foreach (var g in hiredGuards)
                    terminal.WriteLine("    - " + Loc.Get("inn.guard_name_hp", g.name, g.hp));
            }
            terminal.WriteLine("");

            var guardOptions = GetGuardOptions();
            int guardNameWidth = Math.Max(16, guardOptions.Max(o => TextWidth.Width(o.name)));
            terminal.SetColor("white");
            for (int i = 0; i < guardOptions.Length; i++)
            {
                var opt = guardOptions[i];
                int cost = GetGuardCost(opt.baseCost, levelMultiplier, hiredGuards.Count);
                int hp = (int)(opt.baseHp * levelMultiplier);
                bool canAfford = currentPlayer.Gold + currentPlayer.BankGold - roomCost - totalGuardCost >= cost;
                terminal.SetColor(canAfford ? "white" : "dark_red");
                terminal.WriteLine($"  [{i + 1}] {TextWidth.PadRight(opt.name, guardNameWidth)} {Loc.Get("magic_shop.gold_short", $"{cost,6:N0}")}  {Loc.Get("inn.guard_hp_tag", hp)}");
            }
            terminal.SetColor("bright_yellow");
            terminal.Write("  [D]");
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("inn.rent_done_hiring"));
            terminal.SetColor("white");
            foreach (var row in RentSummaryRows(Loc.Get("inn.rent_gold_summary", currentPlayer.Gold.ToString("N0"), currentPlayer.BankGold.ToString("N0"), roomCost.ToString("N0"), totalGuardCost.ToString("N0"), (roomCost + totalGuardCost).ToString("N0"))))
                terminal.WriteLine(row);

            var input = await terminal.GetInput("\n  " + Loc.Get("ui.choice"));
            if (string.IsNullOrWhiteSpace(input) || input.Trim().ToUpper() == "D")
                break;

            if (int.TryParse(input.Trim(), out int guardIdx) && guardIdx >= 1 && guardIdx <= guardOptions.Length)
            {
                var chosen = guardOptions[guardIdx - 1];
                int cost = GetGuardCost(chosen.baseCost, levelMultiplier, hiredGuards.Count);
                int hp = (int)(chosen.baseHp * levelMultiplier);

                if (currentPlayer.Gold + currentPlayer.BankGold - roomCost - totalGuardCost < cost)
                {
                    terminal.WriteLine(Loc.Get("inn.rent_cant_afford_guard"), "red");
                    await Pacing.Wait(1000);
                    continue;
                }

                totalGuardCost += cost;
                hiredGuards.Add((chosen.type, chosen.name, hp));
                terminal.WriteLine(Loc.Get("inn.rent_hired_guard", chosen.name, hp), "green");
                await Pacing.Wait(500);
            }
            terminal.ClearScreen();
            WriteBoxHeader(Loc.Get("inn.rent_room"), "bright_cyan");
            terminal.SetColor("white");
        }

        // v1.1.15: the room's Mental gain would apply nothing at the cap; say so before charging.
        if (!MentalSystem.GainAvailable(currentPlayer))
            terminal.WriteLine(Loc.Get("mental.no_gain_at_cap"), "gray");

        // Confirm total cost
        long totalCost = roomCost + totalGuardCost;
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("inn.rent_total_cost", totalCost.ToString("N0"), roomCost.ToString("N0"), totalGuardCost.ToString("N0")));
        if (!await terminal.AskYesNoAsync(Loc.Get("inn.rent_confirm"), enterDefault: false))
        {
            terminal.WriteLine(Loc.Get("inn.rent_cancelled"), "gray");
            await Pacing.Wait(1000);
            return;
        }

        if (currentPlayer.Gold + currentPlayer.BankGold < totalCost)
        {
            terminal.WriteLine(Loc.Get("inn.rent_cant_afford"), "red");
            await Pacing.Wait(1500);
            return;
        }

        // Pay from gold on hand first, then bank
        if (currentPlayer.Gold >= totalCost)
        {
            currentPlayer.Gold -= totalCost;
        }
        else
        {
            long shortfall = totalCost - currentPlayer.Gold;
            currentPlayer.Gold = 0;
            currentPlayer.BankGold -= shortfall;
            terminal.WriteLine(Loc.Get("inn.rent_bank_withdraw", shortfall.ToString("N0")), "gray");
        }

        // Groggo's Shadow Blessing fades on rest (v0.41.0); 1.2.0: OnRest clears it and recalculates
        if (currentPlayer.GroggoShadowBlessingDex > 0)
            terminal.WriteLine(Loc.Get("inn.rent_shadow_fades"), "gray");
        currentPlayer.OnRest();   // 1.2.0: a rest ends the rest buffs

        // Restore HP/Mana
        currentPlayer.HP = currentPlayer.MaxHP;
        currentPlayer.Mana = currentPlayer.MaxMana;
        StopBleedingOvernight();
        CompanionSystem.Instance?.RestoreActiveCompanionVitals();

        if (!UsurperRemake.BBS.DoorMode.IsOnlineMode)
        {
            await DailySystemManager.Instance.ForceDailyReset();
        }

        // v1.1.15: a rented room's sleep eases the mind (no daily flag beyond the sleep itself).
        int mentalBeforeRoom = currentPlayer.Mental;
        MentalUi.ReportGain(terminal, currentPlayer, mentalBeforeRoom, MentalSystem.Change(currentPlayer, GameConfig.MentalInnSleepGain));

        // Save game
        await GameEngine.Instance.SaveCurrentGame();

        // Build guards JSON
        var guardsJson = HiredGuardsJson(hiredGuards.Select(g => (g.type, g.hp)));   // v1.2.5: English names

        // Register as sleeping at the Inn (protected)
        var backend = SaveSystem.Instance.Backend as SqlSaveBackend;
        if (backend != null)
        {
            var username = UsurperRemake.BBS.DoorMode.OnlineUsername ?? currentPlayer.Name2;
            await backend.RegisterSleepingPlayer(username, "inn", guardsJson, 1);
        }

        terminal.ClearScreen();
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("inn.rent_room_desc1"));
        terminal.WriteLine(Loc.Get("inn.rent_room_desc2"));
        if (hiredGuards.Count > 0)
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(GuardPosition(hiredGuards.Count));
        }
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("inn.rent_deep_sleep"));
        await Pacing.Wait(2000);

        throw new LocationExitException(GameLocation.NoWhere);
    }

    internal static string GuardPosition(int count) => count == 1
        ? Loc.Get("inn.rent_guard_position")
        : Loc.Get("inn.rent_guards_position", count);

    private static int GetGuardCost(int baseCost, float levelMultiplier, int guardsAlreadyHired)
    {
        return (int)(baseCost * levelMultiplier * (1.0f + GameConfig.GuardCostMultiplierPerExtra * guardsAlreadyHired));
    }

    private async Task AttackInnSleeper()
    {
        var backend = SaveSystem.Instance.Backend as SqlSaveBackend;
        if (backend == null)
        {
            terminal.WriteLine(Loc.Get("inn.atk_not_available"), "gray");
            await Pacing.Wait(1000);
            return;
        }

        // Gather targets: sleeping NPCs at inn + offline players at inn
        var sleepingNPCNames = WorldSimulator.GetSleepingNPCsAt("inn");
        var offlineSleepers = await backend.GetSleepingPlayers();
        var innPlayerSleepers = offlineSleepers
            .Where(s => s.SleepLocation == "inn" && !s.IsDead)
            .Where(s => !s.Username.Equals(DoorMode.OnlineUsername ?? "", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (sleepingNPCNames.Count == 0 && innPlayerSleepers.Count == 0)
        {
            terminal.WriteLine(Loc.Get("inn.atk_no_sleepers"), "gray");
            await Pacing.Wait(1500);
            return;
        }

        terminal.ClearScreen();
        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("inn.atk_sleeping_guests"));
        terminal.WriteLine("");

        // Skip NPCs on the player's team or spouse/lover
        // Level filter: can only attack sleepers within ±5 levels
        string playerTeam = currentPlayer?.Team ?? "";
        string playerName = currentPlayer?.Name2 ?? currentPlayer?.Name1 ?? "";
        int attackerLevel = currentPlayer?.Level ?? 1;
        var targets = new List<(string name, bool isNPC)>();
        foreach (var npcName in sleepingNPCNames)
        {
            var npc = NPCSpawnSystem.Instance.GetNPCByName(npcName);
            if (npc != null && !string.IsNullOrEmpty(playerTeam) &&
                playerTeam.Equals(npc.Team, StringComparison.OrdinalIgnoreCase))
                continue;
            if (npc != null && (npc.SpouseName.Equals(playerName, StringComparison.OrdinalIgnoreCase)
                || RelationshipSystem.IsMarriedOrLover(npc, playerName)))
                continue;
            if (npc != null && Math.Abs(npc.Level - attackerLevel) > 5)
                continue;
            string lvlStr = npc != null ? $" ({Loc.Get("inn.sleeper_level", npc.Level)})" : "";
            foreach (var row in SleeperRows(targets.Count + 1, $"{npcName}{lvlStr} [{Loc.Get("inn.sleeping_npc")}]"))
                terminal.WriteLine(row, "yellow");
            targets.Add((npcName, true));
        }
        foreach (var s in innPlayerSleepers)
        {
            // Level filter: can only attack players within ±5 levels
            var targetSave = await backend.ReadGameData(s.Username);
            int targetLevel = targetSave?.Player?.Level ?? 1;
            if (Math.Abs(targetLevel - attackerLevel) > 5)
                continue;

            int guardCount = 0;
            try { guardCount = JsonSerializer.Deserialize<List<object>>(s.GuardsJson)?.Count ?? 0; } catch { }
            string guardLabel = guardCount > 0 ? $" [{Loc.Get(guardCount != 1 ? "inn.sleeper_guards" : "inn.sleeper_guard", guardCount)}]" : "";
            foreach (var row in SleeperRows(targets.Count + 1, $"{s.Username} ({Loc.Get("inn.sleeper_level", targetLevel)}){guardLabel} [{Loc.Get("inn.sleeping_player")}]"))
                terminal.WriteLine(row, "red");
            targets.Add((s.Username, false));
        }

        terminal.SetColor("white");
        var input = await terminal.GetInput(Loc.Get("inn.atk_who_attack"));
        if (string.IsNullOrWhiteSpace(input)) return;

        (string name, bool isNPC) chosen = default;
        if (int.TryParse(input, out int idx) && idx >= 1 && idx <= targets.Count)
            chosen = targets[idx - 1];
        else
        {
            var match = targets.FirstOrDefault(t => t.name.Equals(input, StringComparison.OrdinalIgnoreCase));
            if (match.name != null)
                chosen = match;
        }

        if (chosen.name == null)
        {
            terminal.WriteLine(Loc.Get("inn.atk_no_such_sleeper"), "red");
            await Pacing.Wait(1000);
            return;
        }

        if (chosen.isNPC)
            await AttackInnSleepingNPC(chosen.name);
        else
            await AttackInnSleepingPlayer(backend, chosen.name);
    }

    private async Task AttackInnSleepingNPC(string npcName)
    {
        var npc = NPCSpawnSystem.Instance.GetNPCByName(npcName);
        if (npc == null || !npc.IsAlive || npc.IsDead)
        {
            terminal.WriteLine(Loc.Get("inn.atk_no_longer_here"), "gray");
            await Pacing.Wait(1000);
            return;
        }

        terminal.ClearScreen();
        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("inn.atk_pick_lock", npcName));
        await Pacing.Wait(1500);

        AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 30, isGood: false, "inn.invade_room"); // v0.57.12: paired movement

        // Inn NPCs fight with defense boost (+50% STR/DEF, better rested)
        long origStr = npc.Strength;
        long origDef = npc.Defence;
        npc.Strength = (long)(npc.Strength * (1.0 + GameConfig.InnDefenseBoost));
        npc.Defence = (long)(npc.Defence * (1.0 + GameConfig.InnDefenseBoost));

        var combatEngine = new CombatEngine(terminal);
        // v1.1.1 (review): PlayerVsPlayer already takes half the defender's gold on a win and
        // this path then took its own cut, so an inn sleeper was robbed twice. Same shield as
        // the dormitory: the duel sees no gold, the theft below is the only one.
        long npcGoldBeforeFight = npc.Gold;
        npc.Gold = 0;
        CombatResult result;
        try
        {
            result = await combatEngine.PlayerVsPlayer(currentPlayer, npc);
        }
        finally
        {
            npc.Gold = npcGoldBeforeFight;
        }

        // Restore NPC stats
        npc.Strength = origStr;
        npc.Defence = origDef;

        if (result.Outcome == CombatOutcome.Victory)
        {
            long stolenGold = (long)(npc.Gold * GameConfig.SleeperGoldTheftPercent);
            if (stolenGold > 0)
            {
                currentPlayer.Gold += stolenGold;
                npc.Gold -= stolenGold;
                terminal.WriteLine(Loc.Get("inn.atk_steal_gold", stolenGold.ToString("N0")), "yellow");
            }

            terminal.SetColor("dark_red");
            terminal.WriteLine(Loc.Get("inn.atk_leave_body", npcName));

            // Record murder memory
            npc.Memory?.RecordEvent(new MemoryEvent
            {
                Type = MemoryType.Murdered,
                Description = Loc.GetIn("en", "inn.memory_murdered_sleep", currentPlayer.Name2),   // v1.2.5: stored English like every other memory
                InvolvedCharacter = currentPlayer.Name2,
                Importance = 1.0f,
                EmotionalImpact = -1.0f,
                Location = "Inn"
            });

            // Faction standing penalty — worse at the inn (civilized place)
            if (npc.NPCFaction.HasValue)
            {
                var factionSystem = UsurperRemake.Systems.FactionSystem.Instance;
                factionSystem?.ModifyReputation(npc.NPCFaction.Value, -250);
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("inn.atk_faction_plummet", UsurperRemake.Systems.FactionSystem.NameLabel(npc.NPCFaction.Value)));
            }

            // Witness memories for NPCs at the Inn
            foreach (var witness in LocationManager.Instance.GetNPCsInLocation(GameLocation.TheInn)
                .Where(n => n.IsAlive && n.Name2 != npcName))
            {
                witness.Memory?.RecordEvent(new MemoryEvent
                {
                    Type = MemoryType.SawDeath,
                    Description = Loc.GetIn("en", "inn.memory_witnessed_murder", currentPlayer.Name2, npcName),   // v1.2.5: stored English like every other memory
                    InvolvedCharacter = currentPlayer.Name2,
                    Importance = 0.8f,
                    EmotionalImpact = -0.6f,
                    Location = "Inn"
                });
            }

            WorldSimulator.WakeUpNPC(npcName);

            try { OnlineStateManager.Instance?.AddNews(Loc.Get("inn.news_murdered_sleep", currentPlayer.Name2, npcName), "combat"); } catch { }

            await Pacing.Wait(2000);
        }
        else if (result.Outcome == CombatOutcome.OpponentSpared)
        {
            // v0.64.1: mercy granted; spare narration already shown by the
            // combat engine. Skip the contradictory "fought you off" line.
            WorldSimulator.WakeUpNPC(npcName);
            await Pacing.Wait(1000);
        }
        else
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("inn.atk_fought_off", npcName));
            WorldSimulator.WakeUpNPC(npcName);
            await Pacing.Wait(2000);
        }
        await terminal.WaitForKeyPress();
    }

    private async Task AttackInnSleepingPlayer(SqlSaveBackend backend, string targetUsername)
    {
        var rng = Random.Shared;
        var target = (await backend.GetSleepingPlayers())
            .FirstOrDefault(s => s.Username.Equals(targetUsername, StringComparison.OrdinalIgnoreCase));
        if (target == null) return;

        var victimSave = await backend.ReadGameData(target.Username);
        if (victimSave?.Player == null)
        {
            terminal.WriteLine(Loc.Get("inn.atk_cant_load"), "red");
            await Pacing.Wait(1000);
            return;
        }

        terminal.ClearScreen();
        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("inn.atk_sneak_toward", target.Username));
        await Pacing.Wait(1500);

        // Fight through guards
        bool guardsRepelled = false;
        var guards = ParseAttackGuards(target.GuardsJson);   // v1.2.5: stored names kept, shown per reader

        int victimLevel = victimSave.Player.Level;

        for (int gi = 0; gi < guards.Count; gi++)
        {
            var (gType, gStoredName, gHp, gMaxHp) = guards[gi];
            string gName = GuardName(gType, gStoredName);   // v1.2.5: shown only
            terminal.SetColor("yellow");
            // v0.62.1 article fix.
            terminal.WriteLine(Loc.Get("inn.atk_guard_blocks", GameConfig.ArticulateForLanguage(gName)));
            await Pacing.Wait(1000);

            var guardChar = HeadlessCombatResolver.CreateGuardCharacter(gType, gHp, victimLevel, rng);
            if (!string.IsNullOrEmpty(gStoredName)) guardChar.Name2 = gStoredName;   // v1.2.5: a saved name fights under that name
            var guardCombat = new CombatEngine(terminal);
            var guardResult = await guardCombat.PlayerVsPlayer(currentPlayer, guardChar);

            if (guardResult.Outcome == CombatOutcome.Victory)
            {
                terminal.SetColor("green");
                terminal.WriteLine(Loc.Get("inn.atk_cut_down_guard", gName));
                guards.RemoveAt(gi);
                gi--;
                await Pacing.Wait(1000);
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("inn.atk_guard_repels", gName));
                int remainingHp = (int)Math.Max(1, guardChar.HP);
                guards[gi] = (gType, gStoredName, remainingHp, gMaxHp);
                guardsRepelled = true;
                await Pacing.Wait(2000);
                break;
            }
        }

        // Update guards in DB
        await backend.UpdateSleeperGuards(target.Username, AttackedGuardsJson(guards));

        if (guardsRepelled)
        {
            var failLog = JsonSerializer.Serialize(new
            {
                attacker = currentPlayer.Name2,
                type = "player",
                result = "guards_repelled"
            });
            await backend.AppendSleepAttackLog(target.Username, failLog);
            await terminal.WaitForKeyPress();
            return;
        }

        // Guards defeated — fight the sleeper with inn defense boost
        var victim = PlayerCharacterLoader.CreateFromSaveData(victimSave.Player, target.Username, story: victimSave.StorySystems);
        long victimGold = victim.Gold;
        victim.Gold = 0;

        if (target.InnDefenseBoost)
        {
            victim.Strength = (long)(victim.Strength * (1.0 + GameConfig.InnDefenseBoost));
            victim.Defence = (long)(victim.Defence * (1.0 + GameConfig.InnDefenseBoost));
        }

        terminal.SetColor("bright_red");
        terminal.WriteLine(Loc.Get("inn.atk_reach_target", target.Username));
        await Pacing.Wait(1000);

        AlignmentSystem.Instance.ChangeAlignment(currentPlayer, 30, isGood: false, "inn.attack_online_player"); // v0.57.12: paired movement

        var combatEngine = new CombatEngine(terminal);
        var result = await combatEngine.PlayerVsPlayer(currentPlayer, victim);

        if (result.Outcome == CombatOutcome.Victory)
        {
            // Item steal FIRST: StealRandomItem writes the victim's entire pre-combat
            // save blob back, which used to overwrite (and revert) the atomic gold
            // deduction below. Blob write first, json_set deductions after.
            var (stolenItemName, stolenItemFamily) = await StealRandomItem(backend, target.Username, victimSave);

            long stolenGold = (long)(victimGold * GameConfig.SleeperGoldTheftPercent);
            if (stolenGold > 0)
            {
                currentPlayer.Gold += stolenGold;
                await backend.DeductGoldFromPlayer(target.Username, stolenGold);
                terminal.WriteLine(Loc.Get("inn.atk_steal_gold", stolenGold.ToString("N0")), "yellow");
            }

            if (stolenItemName != null)
                terminal.WriteLine(Loc.Get("inn.atk_steal_item", ItemNames.DisplayIn(GameConfig.Language, stolenItemName, stolenItemFamily)), "yellow");

            long xpLoss = (long)(victimSave.Player.Experience * GameConfig.SleeperXPLossPercent / 100.0);
            if (xpLoss > 0)
                await DeductXPFromPlayer(backend, target.Username, xpLoss);

            await backend.MarkSleepingPlayerDead(target.Username);

            var logEntry = JsonSerializer.Serialize(new
            {
                attacker = currentPlayer.Name2,
                type = "player",
                result = "attacker_won",
                gold_stolen = stolenGold,
                item_stolen = stolenItemName ?? (object)null!,
                xp_lost = xpLoss
            });
            await backend.AppendSleepAttackLog(target.Username, logEntry);

            // 1.2.5: in the victim's account language. The item name is the stored (English) item name.
            string murderer = currentPlayer.Name2;
            await backend.SendMessageToKeyLocalized(murderer, target.Username, "sleep_attack",
                lang => SleepMurderMail(lang, murderer, stolenGold, stolenItemName, stolenItemFamily));

            terminal.SetColor("dark_red");
            terminal.WriteLine(Loc.Get("inn.atk_leave_body", target.Username));
            await Pacing.Wait(2000);
        }
        else
        {
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("inn.atk_player_fought_off", target.Username));
            // Don't leave the attacker walking around at 0 HP (see pit-fight fix).
            if (currentPlayer.HP <= 0) currentPlayer.HP = 1;
            await Pacing.Wait(2000);
        }
        await terminal.WaitForKeyPress();
    }

    private async Task<(string? name, string? family)> StealRandomItem(SqlSaveBackend backend, string username, SaveGameData saveData)
    {
        var rng = Random.Shared;
        try
        {
            var playerData = saveData.Player;
            if (playerData == null) return (null, null);

            var stealable = new List<(int index, string name)>();
            if (playerData.DynamicEquipment != null)
            {
                for (int i = 0; i < playerData.DynamicEquipment.Count; i++)
                {
                    var eq = playerData.DynamicEquipment[i];
                    if (eq != null && !string.IsNullOrEmpty(eq.Name))
                        stealable.Add((i, eq.Name));
                }
            }

            if (stealable.Count == 0) return (null, null);

            var (index, name) = stealable[rng.Next(stealable.Count)];
            var stolenEquip = playerData.DynamicEquipment![index];

            if (playerData.EquippedItems != null)
            {
                var slotToRemove = playerData.EquippedItems
                    .Where(kvp => kvp.Value == stolenEquip.Id)
                    .Select(kvp => kvp.Key)
                    .FirstOrDefault(-1);
                if (slotToRemove >= 0)
                    playerData.EquippedItems.Remove(slotToRemove);
            }

            playerData.DynamicEquipment.RemoveAt(index);
            await backend.WriteGameData(username, saveData);
            return (name, stolenEquip.Family);
        }
        catch { return (null, null); }
    }

    private async Task DeductXPFromPlayer(SqlSaveBackend backend, string username, long xpLoss)
    {
        try
        {
            var saveData = await backend.ReadGameData(username);
            if (saveData?.Player != null)
            {
                saveData.Player.Experience = Math.Max(0, saveData.Player.Experience - xpLoss);
                await backend.WriteGameData(username, saveData);
            }
        }
        catch { }
    }

    /// <summary>
    /// Phase 4: emit Inn menu state for the Electron client. Top-level menu
    /// only — sub-screens (rooms, companions, dreams, sparring) still render
    /// text. Pattern B.
    /// </summary>
    private void EmitElectronEvents()
    {
        var player = GetCurrentPlayer();
        if (player == null) return;

        ElectronBridge.EmitLocation(
            name: Loc.Get("inn.header"),
            description: Loc.Get("inn.desc_dimly_lit"),
            timeOfDay: "");

        bool isManaClass = player is Player p && p.IsManaClass;
        ElectronBridge.EmitStats(
            hp: player.HP, maxHp: player.MaxHP,
            mana: isManaClass ? player.Mana : 0, maxMana: isManaClass ? player.MaxMana : 0,
            stamina: isManaClass ? 0 : player.Stamina, maxStamina: isManaClass ? 0 : player.BaseStamina,
            gold: player.Gold, level: player.Level,
            className: player.ClassName, raceName: player.Race.ToString(),
            playerName: player.DisplayName);

        var menu = new List<ElectronBridge.MenuItemData>
        {
            new() { Key = "S", Label = Loc.Get("inn.electron_sleep"), Category = "service", Icon = "sleep" },
            new() { Key = "C", Label = Loc.Get("inn.companions"), Category = "social", Icon = "companions" },
            new() { Key = "T", Label = Loc.Get("inn.bbs_talk"), Category = "social", Icon = "talk" },
            new() { Key = "D", Label = Loc.Get("inn.bbs_drink"), Category = "social", Icon = "drink" },
            new() { Key = "G", Label = Loc.Get("inn.bbs_gambling"), Category = "social", Icon = "gambling" },
            new() { Key = "B", Label = Loc.Get("inn.electron_brawl"), Category = "combat", Icon = "brawl" },
            new() { Key = "M", Label = Loc.Get("inn.electron_mingle"), Category = "social", Icon = "mingle" },
            new() { Key = "Z", Label = Loc.Get("inn.electron_sparring"), Category = "combat", Icon = "spar" },
            new() { Key = "R", Label = Loc.Get("ui.return"), Category = "navigate", Icon = "back" },
        };
        ElectronBridge.EmitMenu(menu);

        EmitNPCsInLocationToElectron();
    }

    #endregion
}
