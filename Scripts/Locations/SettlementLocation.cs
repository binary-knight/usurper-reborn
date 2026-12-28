using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake.Systems;
using UsurperRemake.BBS;
using UsurperRemake.UI;

/// <summary>
/// The Outskirts — an NPC-built autonomous settlement beyond the city gates.
/// NPCs migrate here based on personality traits, pool resources, and build structures.
/// Players can visit, contribute, and use services from completed buildings.
/// </summary>
public class SettlementLocation : BaseLocation
{

    /// <summary>
    /// Immediately persist settlement state to world_state in online mode.
    /// Prevents data loss if server restarts before the next world sim save cycle.
    /// </summary>
    private void PersistSettlementIfOnline()
    {
        if (!DoorMode.IsOnlineMode || OnlineStateManager.Instance == null) return;
        _ = OnlineStateManager.Instance.SaveSettlementToWorldState();
    }

    protected override void DisplayLocation()
    {
        if (IsBBSSession) { DisplayLocationBBS(); return; }

        terminal.ClearScreen();
        var state = SettlementSystem.Instance.State;
        int settlers = state.SettlerNames.Count;

        // Phase 5: Electron mode emits Settlement menu state. Pattern B.
        if (GameConfig.ElectronMode)
        {
            EmitElectronEvents(settlers);
            return;
        }

        // Header
        WriteBoxHeader(Loc.Get("settlement.header"), "bright_yellow", 70);
        terminal.WriteLine("");

        // v0.65.4: one-time first-visit explainer. Player feedback: "why would I donate gold to
        // something I don't understand?" The Outskirts never said what it was for. Shows once.
        if (currentPlayer != null && !currentPlayer.HintsShown.Contains("settlement_explained"))
        {
            currentPlayer.HintsShown.Add("settlement_explained");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"  {Loc.Get("settlement.explainer_1")}");
            terminal.WriteLine($"  {Loc.Get("settlement.explainer_2")}");
            terminal.WriteLine($"  {Loc.Get("settlement.explainer_3")}");
            terminal.SetColor("white");
            terminal.WriteLine("");
        }

        // Dynamic description based on settlement size
        terminal.SetColor("white");
        if (settlers < 8)
        {
            terminal.WriteLine(Loc.Get("settlement.desc_small_1"));
            terminal.WriteLine(Loc.Get("settlement.desc_small_2"));
        }
        else if (settlers < 12)
        {
            terminal.WriteLine(Loc.Get("settlement.desc_medium_1"));
            terminal.WriteLine(Loc.Get("settlement.desc_medium_2"));
        }
        else
        {
            terminal.WriteLine(Loc.Get("settlement.desc_large_1"));
            terminal.WriteLine(Loc.Get("settlement.desc_large_2"));
        }
        terminal.WriteLine("");

        // Settlement stats
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("settlement.stats", settlers, GameConfig.SettlementMaxNPCs, $"{state.CommunalTreasury:N0}"));
        terminal.WriteLine("");

        // Buildings status (compact)
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.buildings_label"));
        foreach (var kvp in state.Buildings.OrderByDescending(b => (int)b.Value.Tier))
        {
            var b = kvp.Value;
            string name = SettlementSystem.GetBuildingDisplayName(kvp.Key);
            bool isActive = state.ActiveBuilding == kvp.Key;
            // Show "In Progress" instead of "Not Started" when actively being built
            string tier = (isActive && b.Tier == BuildingTier.None && b.ResourcePool > 0)
                ? Loc.Get("settlement.in_progress")
                : SettlementSystem.GetTierDisplayName(b.Tier);
            string color = b.Tier switch
            {
                BuildingTier.Upgraded => "bright_green",
                BuildingTier.Built => "green",
                BuildingTier.Foundation => "yellow",
                _ => isActive ? "cyan" : "darkgray"
            };

            string active = isActive ? Loc.Get("settlement.building_active") : "";
            terminal.SetColor(color);
            terminal.Write("    " + TextWidth.PadRight(TextWidth.Truncate(name, 16), 16) + " ");
            terminal.SetColor("white");
            terminal.Write(TextWidth.PadRight(TextWidth.Truncate(tier, 12), 12));

            // Show progress bar for active building
            if (state.ActiveBuilding == kvp.Key)
            {
                int nextTier = (int)b.Tier + 1;
                if (nextTier <= (int)BuildingTier.Upgraded)
                {
                    long cost = GameConfig.SettlementBuildingCosts[nextTier];
                    float pct = cost > 0 ? Math.Min(1f, (float)b.ResourcePool / cost) : 0f;
                    int filled = (int)(pct * 15);
                    terminal.SetColor("bright_cyan");
                    if (IsScreenReader)
                        terminal.Write(Loc.Get("settlement.pct_complete", $"{pct * 100:F0}"));
                    else
                        terminal.Write($" [{"".PadRight(filled, '#').PadRight(15, '.')}] {pct * 100:F0}%");
                }
            }
            terminal.SetColor("yellow");
            terminal.Write(active);
            terminal.WriteLine("");
        }
        terminal.WriteLine("");

        // Settlers present
        terminal.SetColor("gray");
        if (settlers > 0)
        {
            terminal.Write(Loc.Get("settlement.settlers_label"));
            terminal.SetColor("white");
            var names = state.SettlerNames.Take(8).ToList();
            terminal.Write(string.Join(", ", names));
            if (settlers > 8) terminal.Write(Loc.Get("settlement.settlers_more", settlers - 8));
            terminal.WriteLine("");
            terminal.WriteLine("");
        }

        // Show NPC-proposed buildings
        var proposedBuilt = state.ProposedBuildings.Where(b => b.Value.Tier > BuildingTier.None).ToList();
        if (proposedBuilt.Count > 0)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("settlement.settler_built_label"));
            foreach (var kvp in proposedBuilt.OrderByDescending(b => (int)b.Value.Tier))
            {
                var template = SettlementSystem.Instance.GetProposalTemplate(kvp.Key);
                string name = template?.LocName ?? kvp.Key;
                string tier = SettlementSystem.GetTierDisplayName(kvp.Value.Tier);
                string color = kvp.Value.Tier switch
                {
                    BuildingTier.Upgraded => "bright_green",
                    BuildingTier.Built => "green",
                    _ => "yellow"
                };
                string active = state.ActiveProposedBuildingId == kvp.Key ? Loc.Get("settlement.building_active") : "";
                terminal.SetColor(color);
                terminal.Write("    " + TextWidth.PadRight(TextWidth.Truncate(name, 16), 16) + " ");
                terminal.SetColor("white");
                terminal.Write(TextWidth.PadRight(TextWidth.Truncate(tier, 12), 12));
                if (state.ActiveProposedBuildingId == kvp.Key)
                {
                    int nextTier = (int)kvp.Value.Tier + 1;
                    if (nextTier <= (int)BuildingTier.Upgraded)
                    {
                        long cost = GameConfig.SettlementBuildingCosts[nextTier];
                        float pct = cost > 0 ? Math.Min(1f, (float)kvp.Value.ResourcePool / cost) : 0f;
                        int filled = (int)(pct * 15);
                        terminal.SetColor("bright_cyan");
                        if (IsScreenReader)
                            terminal.Write(Loc.Get("settlement.pct_complete", $"{pct * 100:F0}"));
                        else
                            terminal.Write($" [{"".PadRight(filled, '#').PadRight(15, '.')}] {pct * 100:F0}%");
                    }
                }
                terminal.SetColor("yellow");
                terminal.Write(active);
                terminal.WriteLine("");
            }
            terminal.WriteLine("");
        }

        // Active proposal notification
        if (state.CurrentProposal != null)
        {
            var propTemplate = SettlementSystem.Instance.GetProposalTemplate(state.CurrentProposal.BuildingId);
            if (propTemplate != null)
            {
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("settlement.proposal_active", state.CurrentProposal.ProposerName, propTemplate.LocName));
                terminal.SetColor("gray");
                int dispFor = state.CurrentProposal.SupportVotes + Math.Max(0, state.CurrentProposal.PlayerVoteWeight);
                int dispAgainst = state.CurrentProposal.OpposeVotes + Math.Max(0, -state.CurrentProposal.PlayerVoteWeight);
                terminal.WriteLine(Loc.Get("settlement.proposal_votes", dispFor, dispAgainst, state.CurrentProposal.TicksRemaining));
                terminal.WriteLine("");
            }
        }

        // Menu
        terminal.SetColor("bright_yellow");
        if (IsScreenReader)
        {
            terminal.WriteLine(Loc.Get("settlement.menu_view_sr"));
            terminal.WriteLine(Loc.Get("settlement.menu_contribute_sr"));
            terminal.WriteLine(Loc.Get("settlement.menu_proposals_sr"));
        }
        else
        {
            terminal.WriteLine(Loc.Get("settlement.menu_view"));
            terminal.WriteLine(Loc.Get("settlement.menu_contribute"));
            terminal.WriteLine(Loc.Get("settlement.menu_proposals"));
        }

        var services = SettlementSystem.Instance.GetAvailableServices();
        var proposedServices = SettlementSystem.Instance.GetProposedServices();
        if (services.Count > 0 || proposedServices.Count > 0)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(IsScreenReader ? Loc.Get("settlement.menu_services_sr") : Loc.Get("settlement.menu_services"));
        }

        terminal.SetColor("gray");
        terminal.WriteLine(IsScreenReader ? Loc.Get("settlement.menu_return_sr") : Loc.Get("settlement.menu_return"));
        terminal.WriteLine("");

        ShowStatusLine();
    }

    private void DisplayLocationBBS()
    {
        terminal.ClearScreen();
        var state = SettlementSystem.Instance.State;
        int settlers = state.SettlerNames.Count;

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.bbs_header"));
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("settlement.bbs_stats", settlers, GameConfig.SettlementMaxNPCs, $"{state.CommunalTreasury:N0}"));

        // Compact building list
        foreach (var kvp in state.Buildings.Where(b => b.Value.Tier > BuildingTier.None || state.ActiveBuilding == b.Key))
        {
            string name = SettlementSystem.GetBuildingDisplayName(kvp.Key);
            string tier = SettlementSystem.GetTierDisplayName(kvp.Value.Tier);
            string active = state.ActiveBuilding == kvp.Key ? "*" : "";
            terminal.WriteLine($"  {name}: {tier}{active}");
        }

        if (state.ActiveBuilding != null)
        {
            var ab = state.Buildings[state.ActiveBuilding.Value];
            int nextTier = (int)ab.Tier + 1;
            if (nextTier <= (int)BuildingTier.Upgraded)
            {
                long cost = GameConfig.SettlementBuildingCosts[nextTier];
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("settlement.bbs_building", SettlementSystem.GetBuildingDisplayName(state.ActiveBuilding.Value), $"{ab.ResourcePool:N0}", $"{cost:N0}"));
            }
        }

        // NPC-proposed buildings (compact)
        foreach (var kvp in state.ProposedBuildings.Where(b => b.Value.Tier > BuildingTier.None))
        {
            var tmpl = SettlementSystem.Instance.GetProposalTemplate(kvp.Key);
            string nm = tmpl?.LocName ?? kvp.Key;
            string tr = SettlementSystem.GetTierDisplayName(kvp.Value.Tier);
            string act = state.ActiveProposedBuildingId == kvp.Key ? "*" : "";
            terminal.WriteLine($"  {nm}: {tr}{act}");
        }

        if (state.CurrentProposal != null)
        {
            var pt = SettlementSystem.Instance.GetProposalTemplate(state.CurrentProposal.BuildingId);
            if (pt != null)
            {
                terminal.SetColor("cyan");
                int bFor = state.CurrentProposal.SupportVotes + Math.Max(0, state.CurrentProposal.PlayerVoteWeight);
                int bAgainst = state.CurrentProposal.OpposeVotes + Math.Max(0, -state.CurrentProposal.PlayerVoteWeight);
                terminal.WriteLine(Loc.Get("settlement.bbs_proposal", pt.LocName, bFor, bAgainst));
            }
        }

        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("settlement.bbs_menu"));
        terminal.WriteLine("");
        ShowStatusLine();
    }

    protected override async Task<bool> ProcessChoice(string choice)
    {
        string upper = choice.ToUpper().Trim();

        switch (upper)
        {
            case "V":
                await ShowBuildingDetails();
                return false;

            case "C":
                await ContributeGold();
                return false;

            case "S":
                await ShowServices();
                return false;

            case "P":
                await ShowProposals();
                return false;

            case "R":
            case "Q":
                terminal.WriteLine(Loc.Get("settlement.return_to_main"), "gray");
                await Pacing.Wait(1000);
                throw new LocationExitException(GameLocation.MainStreet);

            default:
                var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
                if (handled) return shouldExit;
                return false;
        }
    }
    // ═══════════════════════════════════════════════════════════════
    // BUILDING DETAILS
    // ═══════════════════════════════════════════════════════════════

    private async Task ShowBuildingDetails()
    {
        var state = SettlementSystem.Instance.State;

        terminal.WriteLine("");
        WriteBoxHeader(Loc.Get("settlement.building_status"), "bright_yellow", 38);
        terminal.WriteLine("");

        foreach (SettlementBuilding building in Enum.GetValues(typeof(SettlementBuilding)))
        {
            var bs = state.Buildings[building];
            string name = SettlementSystem.GetBuildingDisplayName(building);
            string desc = SettlementSystem.GetBuildingDescription(building);
            bool isActive = state.ActiveBuilding == building;
            string tier = (isActive && bs.Tier == BuildingTier.None && bs.ResourcePool > 0)   // 1.3.24: as on the front page
                ? Loc.Get("settlement.in_progress")
                : SettlementSystem.GetTierDisplayName(bs.Tier);

            terminal.SetColor(bs.Tier > BuildingTier.None ? "bright_green" : "gray");
            terminal.WriteLine($"  {name} -- {tier}");
            terminal.SetColor("white");
            terminal.WriteLine($"    {desc}");

            if (isActive)
            {
                int nextTier = (int)bs.Tier + 1;
                if (nextTier <= (int)BuildingTier.Upgraded)
                {
                    long cost = GameConfig.SettlementBuildingCosts[nextTier];
                    float pct = cost > 0 ? Math.Min(1f, (float)bs.ResourcePool / cost) : 0f;
                    int filled = (int)(pct * 20);
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine(Loc.Get("settlement.building_progress", "".PadRight(filled, '#').PadRight(20, '.'), $"{bs.ResourcePool:N0}", $"{cost:N0}", $"{pct * 100:F0}"));
                }
            }

            terminal.WriteLine("");
        }

        await terminal.PressAnyKey();
    }

    // ═══════════════════════════════════════════════════════════════
    // CONTRIBUTE GOLD
    // ═══════════════════════════════════════════════════════════════

    private async Task ContributeGold()
    {
        terminal.WriteLine("");

        // v0.65.4: state the payoff at the spend prompt -- show what the currently-funded building
        // will give the player once finished, so donating isn't a leap of faith.
        var activeBuilding = SettlementSystem.Instance.State.ActiveBuilding;
        if (activeBuilding != null)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  {Loc.Get("settlement.contribute_building_payoff", SettlementSystem.GetBuildingDisplayName(activeBuilding.Value), SettlementSystem.GetBuildingDescription(activeBuilding.Value))}");
            terminal.WriteLine("");
        }

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("settlement.your_gold", $"{currentPlayer.Gold:N0}"));

        if (currentPlayer.Gold <= 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("ui.no_gold_to_contribute"));
            await terminal.PressAnyKey();
            return;
        }

        string input = await terminal.GetInput(Loc.Get("settlement.contribute_prompt"));
        if (!long.TryParse(input, out long amount) || amount <= 0)
        {
            terminal.WriteLine(Loc.Get("ui.cancelled"), "gray");
            return;
        }

        if (amount > currentPlayer.Gold)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("settlement.not_that_much_gold"));
            await terminal.PressAnyKey();
            return;
        }

        currentPlayer.Gold -= amount;
        SettlementSystem.Instance.ContributeGold(currentPlayer.Name, amount);
        GodDeedSystem.Record(currentPlayer, GodAct.SettlementWork, terminal);   // 1.2.0 Temple gods: Earth deed

        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("settlement.contribute_success", $"{amount:N0}"));
        terminal.SetColor("white");

        long totalContrib = SettlementSystem.Instance.State.PlayerContributions
            .GetValueOrDefault(currentPlayer.Name, 0);
        terminal.WriteLine(Loc.Get("settlement.total_contributions", $"{totalContrib:N0}"));

        currentPlayer.Statistics?.RecordGoldSpent(amount);
        PersistSettlementIfOnline();
        await terminal.PressAnyKey();
    }

    // ═══════════════════════════════════════════════════════════════
    // SERVICES
    // ═══════════════════════════════════════════════════════════════

    private async Task ShowServices()
    {
        var services = SettlementSystem.Instance.GetAvailableServices();
        var proposedServices = SettlementSystem.Instance.GetProposedServices();

        if (services.Count == 0 && proposedServices.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("settlement.no_services"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("settlement.available_services"));
        terminal.SetColor("white");
        foreach (var (key, label, _) in services)
        {
            terminal.WriteLine(IsScreenReader ? $"  {key}. {label}" : $"  [{key}] {label}");
        }
        if (proposedServices.Count > 0)
        {
            terminal.SetColor("bright_cyan");
            foreach (var (key, label, _) in proposedServices)
            {
                terminal.WriteLine(IsScreenReader ? $"  {key}. {label}" : $"  [{key}] {label}");
            }
        }
        terminal.SetColor("gray");
        terminal.WriteLine(IsScreenReader ? Loc.Get("settlement.cancel_sr") : Loc.Get("settlement.cancel"));
        terminal.WriteLine("");

        string input = await GetChoice();
        input = input.Trim();
        if (input == "0") { terminal.WriteLine(Loc.Get("ui.cancelled"), "gray"); return; }

        // Check core services
        var service = services.FirstOrDefault(s => s.key == input);
        if (service.key != null)
        {
            await UseService(service.building);
            return;
        }

        // Check proposed building services
        var proposed = proposedServices.FirstOrDefault(s => s.key == input);
        if (proposed.key != null)
        {
            await UseProposedService(proposed.buildingId);
            return;
        }

        terminal.WriteLine(Loc.Get("ui.cancelled"), "gray");
    }

    private async Task UseService(SettlementBuilding building)
    {
        switch (building)
        {
            case SettlementBuilding.Tavern:
                await UseTavernService();
                break;
            case SettlementBuilding.Shrine:
                await UseShrineService();
                break;
            case SettlementBuilding.Palisade:
                await UsePalisadeService();
                break;
            case SettlementBuilding.Workshop:
                await UseWorkshopService();
                break;
            case SettlementBuilding.Watchtower:
                await UseWatchtowerService();
                break;
            case SettlementBuilding.CouncilHall:
                await UseCouncilHallService();
                break;
            case SettlementBuilding.MarketStall:
                await UseMarketService();
                break;
        }
    }

    private async Task UseTavernService()
    {
        if (currentPlayer.HasSettlementBuff)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("ui.settlement_buff_active"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.tavern_desc_1"));
        terminal.WriteLine(Loc.Get("settlement.tavern_desc_2"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_xp_buff", $"{GameConfig.SettlementXPBonus * 100:F0}", GameConfig.SettlementBuffDuration));

        currentPlayer.SettlementBuffType = (int)SettlementBuffType.XPBonus;
        currentPlayer.SettlementBuffCombats = GameConfig.SettlementBuffDuration;
        currentPlayer.SettlementBuffValue = GameConfig.SettlementXPBonus;

        await terminal.PressAnyKey();
    }

    private async Task UseShrineService()
    {
        if (currentPlayer.SettlementShrineUsedToday)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.shrine_spent"));
            await terminal.PressAnyKey();
            return;
        }

        if (currentPlayer.HP >= currentPlayer.MaxHP)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.already_full_hp"));
            await terminal.PressAnyKey();
            return;
        }

        int healAmount = (int)(currentPlayer.MaxHP * GameConfig.SettlementHealPercent);
        currentPlayer.HP = Math.Min(currentPlayer.MaxHP, currentPlayer.HP + healAmount);
        currentPlayer.Statistics?.RecordHealthRestored(healAmount);
        currentPlayer.SettlementShrineUsedToday = true;

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.shrine_desc_1"));
        terminal.WriteLine(Loc.Get("settlement.shrine_desc_2"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.healed_hp", healAmount, currentPlayer.HP, currentPlayer.MaxHP));

        await terminal.PressAnyKey();
    }

    private async Task UsePalisadeService()
    {
        if (currentPlayer.HasSettlementBuff)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("ui.settlement_buff_active"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.palisade_desc_1"));
        terminal.WriteLine(Loc.Get("settlement.palisade_desc_2"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_defense_buff", $"{GameConfig.SettlementDefenseBonus * 100:F0}", GameConfig.SettlementBuffDuration));

        currentPlayer.SettlementBuffType = (int)SettlementBuffType.DefenseBonus;
        currentPlayer.SettlementBuffCombats = GameConfig.SettlementBuffDuration;
        currentPlayer.SettlementBuffValue = GameConfig.SettlementDefenseBonus;

        await terminal.PressAnyKey();
    }

    private async Task UseWorkshopService()
    {
        if (currentPlayer.SettlementWorkshopUsedToday)
        {
            terminal.SetColor("yellow");
            UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.workshop_used_today"), "  ");
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.workshop_hone"), "  ");
        terminal.SetColor("bright_yellow");
        UsurperRemake.UI.UIHelper.WriteWrapped(terminal, Loc.Get("dungeon.workshop_sharpened"), "  ");

        currentPlayer.WorkshopBuffCombats = 10;
        currentPlayer.SettlementWorkshopUsedToday = true;

        await terminal.PressAnyKey();
    }

    private async Task UseWatchtowerService()
    {
        terminal.SetColor("cyan");
        terminal.WriteLine("");
        string input = await terminal.GetInput(Loc.Get("dungeon.scout_floor_prompt"));
        if (!int.TryParse(input, out int floor) || floor < 1 || floor > 100)
        {
            terminal.WriteLine(Loc.Get("ui.cancelled"), "gray");
            return;
        }

        // Generate the floor deterministically (same seed = same layout)
        var dungeonFloor = DungeonGenerator.GenerateFloor(floor);

        terminal.SetColor("bright_cyan");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.scout_report_header", floor));
        terminal.SetColor("white");

        // Special floor warnings
        int[] oldGodFloors = DungeonLocation.OldGodFloors;
        int[] sealFloors   = { 15, 30, 45, 60, 80, 99 };
        if (oldGodFloors.Contains(floor))
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("dungeon.scout_old_god_warning"));
            terminal.SetColor("white");
        }
        else if (sealFloors.Contains(floor))
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("dungeon.scout_seal_floor"));
            terminal.SetColor("white");
        }

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("dungeon.scout_floor_summary", DungeonLocation.GetThemeShortName(dungeonFloor.Theme), dungeonFloor.DangerLevel, dungeonFloor.Rooms.Count));
        terminal.WriteLine("");

        // Room-by-room breakdown
        int roomNum = 0;
        foreach (var room in dungeonFloor.Rooms)
        {
            roomNum++;
            string roomIcon = room.Type switch
            {
                RoomType.BossAntechamber => Loc.Get("dungeon.scout_icon_boss"),
                RoomType.SecretVault     => Loc.Get("dungeon.scout_icon_secret"),
                RoomType.Shrine          => Loc.Get("dungeon.scout_icon_shrine"),
                RoomType.MeditationChamber => Loc.Get("dungeon.scout_icon_meditate"),
                RoomType.LoreLibrary     => Loc.Get("dungeon.scout_icon_lore"),
                RoomType.ArenaRoom       => Loc.Get("dungeon.scout_icon_arena"),
                RoomType.MerchantDen     => Loc.Get("dungeon.scout_icon_merchant"),
                RoomType.Settlement      => Loc.Get("dungeon.scout_icon_outpost"),
                _                        => ""
            };

            // Build tags
            var tags = new System.Text.StringBuilder();
            if (room.HasMonsters)   tags.Append(' ').Append(Loc.Get("dungeon.scout_tag_monsters"));
            if (room.HasTrap)       tags.Append(' ').Append(Loc.Get("dungeon.scout_tag_trap"));
            if (room.HasTreasure)   tags.Append(' ').Append(Loc.Get("dungeon.scout_tag_treasure"));
            if (room.HasEvent)      tags.Append(' ').Append(Loc.Get("dungeon.scout_tag_event"));
            if (room.IsBossRoom)    tags.Append(' ').Append(Loc.Get("dungeon.scout_tag_boss_room"));
            if (room.IsSecretRoom)  tags.Append(' ').Append(Loc.Get("dungeon.scout_icon_secret"));
            if (room.HasStairsDown) tags.Append(' ').Append(Loc.Get("dungeon.scout_tag_stairs"));

            string tagStr = tags.Length > 0 ? " --" + tags : "";

            // Color by danger
            if (room.IsBossRoom)
                terminal.SetColor("bright_red");
            else if (room.HasMonsters && room.DangerRating >= 7)
                terminal.SetColor("red");
            else if (room.IsSecretRoom || room.HasTreasure)
                terminal.SetColor("bright_yellow");
            else if (room.Type == RoomType.Shrine || room.Type == RoomType.MeditationChamber)
                terminal.SetColor("bright_cyan");
            else if (room.Type == RoomType.MerchantDen)
                terminal.SetColor("bright_green");
            else
                terminal.SetColor("white");

            string label = roomIcon.Length > 0 ? $" {roomIcon}" : "";
            // v1.2.3: a long room name with many tags wraps; continuation rows indent under the name.
            string prefix = $"  {roomNum,2}. ";
            var rowLines = UsurperRemake.UI.UIHelper.WordWrap($"{room.Name}{label}{tagStr}", UsurperRemake.UI.UIHelper.WrapWidth - prefix.Length);
            for (int li = 0; li < rowLines.Count; li++)
                terminal.WriteLine((li == 0 ? prefix : new string(' ', prefix.Length)) + rowLines[li]);

            // Sample monster if present (Monsters list is empty at gen-time; generate a sample)
            if (room.HasMonsters)
            {
                terminal.SetColor("gray");
                if (room.Monsters.Count > 0)
                {
                    var m = room.Monsters[0];
                    string plural = room.Monsters.Count > 1 ? Loc.Get("settlement.settlers_more", room.Monsters.Count - 1) : "";
                    UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("dungeon.scout_monster", MonsterNames.Display(m), m.Level, plural));
                }
                else
                {
                    var sample = MonsterGenerator.GenerateMonster(floor);
                    if (sample != null)
                        UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("dungeon.scout_monster", MonsterNames.Display(sample), sample.Level, ""));
                }
            }
        }

        terminal.SetColor("gray");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("dungeon.scout_report_footer"));

        await terminal.PressAnyKey();
    }

    private async Task UseCouncilHallService()
    {
        var state = SettlementSystem.Instance.State;

        if (currentPlayer.SettlementGoldClaimedToday)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.council_claimed_today"));
            await terminal.PressAnyKey();
            return;
        }

        if (state.CommunalTreasury <= 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.treasury_empty"));
            await terminal.PressAnyKey();
            return;
        }

        // Player gets a share based on their contribution ratio
        long totalContrib = state.PlayerContributions.Values.Sum();
        long playerContrib = state.PlayerContributions.GetValueOrDefault(currentPlayer.Name, 0);

        long share;
        if (totalContrib <= 0 || playerContrib <= 0)
        {
            // Minimum share for visitors who haven't contributed
            share = Math.Min(state.CommunalTreasury, 50);
        }
        else
        {
            float ratio = Math.Min(1f, (float)playerContrib / totalContrib);
            share = (long)(state.CommunalTreasury * ratio * 0.1); // 10% of their proportional share
            share = Math.Max(50, share);
            share = Math.Min(share, state.CommunalTreasury);
        }

        state.CommunalTreasury -= share;
        share = GodBoonSystem.EarthYield(currentPlayer, share);   // 1.2.0 Temple gods piece 2: Terran's boon (the treasury pays only the base share)
        currentPlayer.Gold += share;
        currentPlayer.SettlementGoldClaimedToday = true;

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.council_elder"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.received_gold", $"{share:N0}"));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("settlement.remaining_treasury", $"{state.CommunalTreasury:N0}"));

        PersistSettlementIfOnline();
        await terminal.PressAnyKey();
    }

    /// <summary>The item kinds the stall buys: what the Weapon, Armor and Magic shops buy back.</summary>
    internal static readonly ObjType[] StallSellTypes =
    {
        ObjType.Weapon, ObjType.Shield,
        ObjType.Body, ObjType.Head, ObjType.Arms, ObjType.Hands, ObjType.Legs, ObjType.Feet, ObjType.Waist, ObjType.Face, ObjType.Abody,
        ObjType.Magic, ObjType.Fingers, ObjType.Neck,
    };

    /// <summary>
    /// 1.3.10 (P6): the Market Stall trade (it said "coming in a future update"). Buy healing and mana potions at the
    /// Healer's price for your level, tax included (the town price), up to what you can carry; sell an identified,
    /// uncursed weapon, armor piece or accessory from your backpack at the town shops' price, half its value (the
    /// Shadows fence bonus included). No new item kinds.
    /// </summary>
    private async Task UseMarketService()
    {
        while (true)
        {
            long heal = GameConfig.GetHealingPotionCost(currentPlayer.Level);
            long mana = GameConfig.GetManaPotionCost(currentPlayer.Level);
            var (_, _, healTaxed) = CityControlSystem.CalculateHealingTaxedPrice(heal);
            var (_, _, manaTaxed) = CityControlSystem.CalculateHealingTaxedPrice(mana);

            terminal.SetColor("bright_yellow");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("settlement.market_desc"));
            terminal.SetColor("white");
            StallOption("1", Loc.Get("settlement.market_buy_heal", $"{healTaxed:N0}", currentPlayer.Healing, currentPlayer.MaxPotions));
            StallOption("2", Loc.Get("settlement.market_buy_mana", $"{manaTaxed:N0}", currentPlayer.ManaPotions, currentPlayer.MaxManaPotions));
            StallOption("S", Loc.Get("settlement.market_sell"));
            terminal.SetColor("gray");
            StallOption("0", Loc.Get("ui.done_shopping"));
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("settlement.your_gold", $"{currentPlayer.Gold:N0}"));
            terminal.WriteLine("");

            string input = (await GetChoice()).Trim().ToUpperInvariant();
            if (input == "1") await BuyAtStall(false, heal, healTaxed);
            else if (input == "2") await BuyAtStall(true, mana, manaTaxed);
            else if (input == "S") await SellAtStall();
            else return;
        }
    }

    private void StallOption(string key, string label) =>
        terminal.WriteLine(IsScreenReader ? $"  {key}. {label}" : $"  [{key}] {label}");

    private async Task BuyAtStall(bool manaPotion, long basePrice, long taxedPrice)
    {
        string name = Loc.Get(manaPotion ? "world_boss.mana_potion" : "street_encounter.merchant.item.healing_potion");
        bool full = manaPotion ? currentPlayer.ManaPotions >= currentPlayer.MaxManaPotions : currentPlayer.Healing >= currentPlayer.MaxPotions;
        if (full)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.market_full", name));
        }
        else if (currentPlayer.Gold < taxedPrice)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("ui.not_enough_gold"));
        }
        else
        {
            currentPlayer.Gold -= taxedPrice;
            currentPlayer.Statistics?.RecordPurchase(taxedPrice);
            CityControlSystem.Instance.ProcessSaleTax(basePrice, healing: true);   // billed at the healing rates
            if (manaPotion) currentPlayer.ManaPotions++;
            else currentPlayer.Healing++;
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("settlement.market_bought", name, $"{taxedPrice:N0}"));
        }
        await terminal.PressAnyKey();
    }

    private async Task SellAtStall()
    {
        float fence = FactionSystem.Instance.GetFencePriceModifier();
        var items = currentPlayer.Inventory
            .Where(i => i != null && i.IsIdentified && !i.IsCursed && StallSellTypes.Contains(i.Type))
            .ToList();
        if (items.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("settlement.market_nothing_to_sell"));
            await terminal.PressAnyKey();
            return;
        }

        long Price(Item item) => (long)((item.Value / 2) * fence);
        terminal.SetColor("bright_yellow");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.market_sell_header"));
        terminal.SetColor("white");
        for (int i = 0; i < items.Count; i++)
        {
            string prefix = IsScreenReader ? $"  {i + 1}. " : $"  [{i + 1}] ";
            UsurperRemake.UI.UIHelper.WriteRow(terminal, prefix + Loc.Get("settlement.market_sell_row", ItemNames.Display(items[i]), $"{Price(items[i]):N0}"));
        }
        terminal.WriteLine("");

        string input = await terminal.GetInput(Loc.Get("settlement.market_sell_prompt"));
        if (!int.TryParse(input?.Trim(), out int pick) || pick < 1 || pick > items.Count)
        {
            terminal.WriteLine(Loc.Get("ui.cancelled"), "gray");
            return;
        }

        var item = items[pick - 1];
        long price = Price(item);
        string itemName = ItemNames.Display(item);
        if (!await terminal.AskYesNoAsync(Loc.Get("settlement.market_sell_confirm", itemName, $"{price:N0}")))
        {
            terminal.WriteLine(Loc.Get("ui.cancelled"), "gray");
            return;
        }

        currentPlayer.Inventory.Remove(item);
        currentPlayer.Gold += price;
        currentPlayer.Statistics?.RecordSale(price, 1);
        DebugLogger.Instance.LogInfo("GOLD", $"SETTLEMENT STALL SELL: {currentPlayer.DisplayName} sold {item.Name} for {price:N0}g (gold now {currentPlayer.Gold:N0})");
        currentPlayer.RecalculateStats();
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("settlement.market_sold", itemName, $"{price:N0}"));
        await terminal.PressAnyKey();
    }

    // ═══════════════════════════════════════════════════════════════
    // PROPOSALS
    // ═══════════════════════════════════════════════════════════════

    private async Task ShowProposals()
    {
        var state = SettlementSystem.Instance.State;
        var proposal = state.CurrentProposal;

        terminal.WriteLine("");
        WriteBoxHeader(Loc.Get("settlement.proposals"), "bright_cyan", 38);
        terminal.WriteLine("");

        if (proposal != null)
        {
            var template = SettlementSystem.Instance.GetProposalTemplate(proposal.BuildingId);
            if (template != null)
            {
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("settlement.active_proposal", template.LocName));
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("settlement.proposed_by", proposal.ProposerName));
                terminal.SetColor("gray");
                terminal.WriteLine($"  \"{template.LocDescription}\"");
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("settlement.proposal_effect", template.LocEffectDescription));
                terminal.WriteLine("");
                terminal.SetColor("cyan");

                int totalFor = proposal.SupportVotes + Math.Max(0, proposal.PlayerVoteWeight);
                int totalAgainst = proposal.OpposeVotes + Math.Max(0, -proposal.PlayerVoteWeight);
                terminal.WriteLine(Loc.Get("settlement.proposal_support_oppose", totalFor, totalAgainst, proposal.TicksRemaining));
                terminal.WriteLine("");

                terminal.SetColor("bright_green");
                terminal.WriteLine(IsScreenReader
                    ? Loc.Get("settlement.endorse_sr", $"{GameConfig.SettlementEndorsementCost:N0}")
                    : Loc.Get("settlement.endorse", $"{GameConfig.SettlementEndorsementCost:N0}"));
                terminal.SetColor("red");
                terminal.WriteLine(IsScreenReader
                    ? Loc.Get("settlement.oppose_sr")
                    : Loc.Get("settlement.oppose"));
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("settlement.no_active_proposals"));
        }

        // Show NPC-proposed buildings
        var proposed = state.ProposedBuildings.Where(b => b.Value.Tier > BuildingTier.None).ToList();
        if (proposed.Count > 0)
        {
            terminal.WriteLine("");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("settlement.settler_built_structures"));
            foreach (var kvp in proposed.OrderByDescending(b => (int)b.Value.Tier))
            {
                var tmpl = SettlementSystem.Instance.GetProposalTemplate(kvp.Key);
                string name = tmpl?.LocName ?? kvp.Key;
                string tier = SettlementSystem.GetTierDisplayName(kvp.Value.Tier);
                terminal.SetColor(kvp.Value.Tier >= BuildingTier.Built ? "bright_green" : "yellow");
                terminal.WriteLine("    " + TextWidth.PadRight(TextWidth.Truncate(name, 20), 20) + " " + tier);
                if (tmpl != null)
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine($"      {tmpl.LocEffectDescription}");
                }
            }
        }

        terminal.SetColor("gray");
        terminal.WriteLine("");
        terminal.WriteLine(IsScreenReader ? Loc.Get("settlement.back_sr") : Loc.Get("settlement.back"));
        terminal.WriteLine("");

        string input = await GetChoice();
        input = input.Trim().ToUpper();

        if (input == "E" && proposal != null)
        {
            string voterName = currentPlayer.Name;
            int myVote = proposal.PlayerVotes.GetValueOrDefault(voterName, 0);
            if (myVote != 0)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("settlement.already_voted"));
            }
            else if (currentPlayer.Gold < GameConfig.SettlementEndorsementCost)
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("settlement.need_gold_endorse", $"{GameConfig.SettlementEndorsementCost:N0}"));
            }
            else
            {
                currentPlayer.Gold -= GameConfig.SettlementEndorsementCost;
                SettlementSystem.Instance.VoteOnProposal(voterName, 2);
                currentPlayer.Statistics?.RecordGoldSpent(GameConfig.SettlementEndorsementCost);
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("settlement.endorse_success"));
                PersistSettlementIfOnline();
            }
            await terminal.PressAnyKey();
        }
        else if (input == "O" && proposal != null)
        {
            string voterName = currentPlayer.Name;
            int myVote = proposal.PlayerVotes.GetValueOrDefault(voterName, 0);
            if (myVote != 0)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("settlement.already_voted"));
            }
            else
            {
                SettlementSystem.Instance.VoteOnProposal(voterName, -2);
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("settlement.oppose_success"));
                PersistSettlementIfOnline();
            }
            await terminal.PressAnyKey();
        }
    }

    // ═══════════════════════════════════════════════════════════════
    // NPC-PROPOSED BUILDING SERVICES
    // ═══════════════════════════════════════════════════════════════

    private async Task UseProposedService(string buildingId)
    {
        switch (buildingId)
        {
            case "arena":
                await UseArenaService();
                break;
            case "thieves_den":
                await UseThievesDenService();
                break;
            case "mystic_circle":
                await UseMysticCircleService();
                break;
            case "prison":
                await UsePrisonService();
                break;
            case "scouts_lodge":
                await UseScoutsLodgeService();
                break;
            case "library":
                await UseLibraryService();
                break;
            case "herbalist_hut":
                await UseHerbalistHutService();
                break;
            case "gambling_hall":
                await UseGamblingHallService();
                break;
            case "oracles_sanctum":
                await UseOracleService();
                break;
            case "barracks":
                await UseBarracksService();
                break;
            case "smugglers_cache":
                await UseSmugglersCacheService();
                break;
            default:
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("settlement.service_not_available"));
                await terminal.PressAnyKey();
                break;
        }
    }

    private async Task UseArenaService()
    {
        if (currentPlayer.HasSettlementBuff)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("ui.settlement_buff_active"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.arena_desc"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_damage_buff", $"{GameConfig.SettlementDamageBonus * 100:F0}", GameConfig.SettlementBuffDuration));

        currentPlayer.SettlementBuffType = (int)SettlementBuffType.DamageBonus;
        currentPlayer.SettlementBuffCombats = GameConfig.SettlementBuffDuration;
        currentPlayer.SettlementBuffValue = GameConfig.SettlementDamageBonus;

        await terminal.PressAnyKey();
    }

    private async Task UseThievesDenService()
    {
        if (currentPlayer.HasSettlementBuff)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("ui.settlement_buff_active"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.thieves_desc"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_gold_buff", $"{GameConfig.SettlementGoldBonus * 100:F0}", GameConfig.SettlementBuffDuration));

        currentPlayer.SettlementBuffType = (int)SettlementBuffType.GoldBonus;
        currentPlayer.SettlementBuffCombats = GameConfig.SettlementBuffDuration;
        currentPlayer.SettlementBuffValue = GameConfig.SettlementGoldBonus;

        await terminal.PressAnyKey();
    }

    private async Task UseMysticCircleService()
    {
        if (currentPlayer.SettlementCircleUsedToday)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.mystic_depleted"));
            await terminal.PressAnyKey();
            return;
        }

        // 1.3.2: the day is spent only when something is restored; a full refusal leaves it for later
        if (currentPlayer.IsManaClass)
        {
            if (currentPlayer.Mana >= currentPlayer.MaxMana)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("settlement.mana_already_full"));
                await terminal.PressAnyKey();
                return;
            }

            currentPlayer.SettlementCircleUsedToday = true;
            long restoreAmount = (long)(currentPlayer.MaxMana * GameConfig.SettlementManaRestorePercent);
            currentPlayer.Mana = Math.Min(currentPlayer.MaxMana, currentPlayer.Mana + restoreAmount);

            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("settlement.mystic_mana_desc"));
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("settlement.restored_mp", restoreAmount, currentPlayer.Mana, currentPlayer.MaxMana));
        }
        else
        {
            // Non-casters get HP restoration instead
            if (currentPlayer.HP >= currentPlayer.MaxHP)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("settlement.already_full_hp"));
                await terminal.PressAnyKey();
                return;
            }

            currentPlayer.SettlementCircleUsedToday = true;
            long restoreAmount = (long)(currentPlayer.MaxHP * GameConfig.SettlementManaRestorePercent);
            currentPlayer.HP = Math.Min(currentPlayer.MaxHP, currentPlayer.HP + restoreAmount);

            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("settlement.mystic_hp_desc"));
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(Loc.Get("settlement.restored_hp", restoreAmount, currentPlayer.HP, currentPlayer.MaxHP));
        }

        await terminal.PressAnyKey();
    }

    private async Task UsePrisonService()
    {
        if (currentPlayer.HasSettlementBuff)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("ui.settlement_buff_active"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.prison_desc"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_trap_resist", $"{GameConfig.SettlementTrapResist * 100:F0}", GameConfig.SettlementBuffDuration));

        currentPlayer.SettlementBuffType = (int)SettlementBuffType.TrapResist;
        currentPlayer.SettlementBuffCombats = GameConfig.SettlementBuffDuration;
        currentPlayer.SettlementBuffValue = GameConfig.SettlementTrapResist;

        await terminal.PressAnyKey();
    }

    private async Task UseScoutsLodgeService()
    {
        terminal.SetColor("cyan");
        terminal.WriteLine("");
        string input = await terminal.GetInput(Loc.Get("settlement.scouts_prompt"));
        if (!int.TryParse(input, out int startFloor) || startFloor < 1 || startFloor > 98)
        {
            terminal.WriteLine(Loc.Get("ui.cancelled"), "gray");
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.scouts_report"));

        for (int f = startFloor; f <= Math.Min(startFloor + 2, 100); f++)
        {
            terminal.SetColor("white");
            var monster = MonsterGenerator.GenerateMonster(f);
            if (monster != null)
            {
                UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("settlement.scouts_floor", f, monster.Level, MonsterNames.Display(monster)));
            }
        }

        await terminal.PressAnyKey();
    }

    private async Task UseLibraryService()
    {
        if (currentPlayer.HasSettlementBuff)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("ui.settlement_buff_active"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.library_desc"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_library_xp", $"{GameConfig.SettlementLibraryXPBonus * 100:F0}", GameConfig.SettlementBuffDuration));

        currentPlayer.SettlementBuffType = (int)SettlementBuffType.LibraryXP;
        currentPlayer.SettlementBuffCombats = GameConfig.SettlementBuffDuration;
        currentPlayer.SettlementBuffValue = GameConfig.SettlementLibraryXPBonus;

        // v1.1.15: Library reading eases the mind, once a day (shared Learning day)
        int mentalBeforeReading = currentPlayer.Mental;
        MentalUi.ReportGain(terminal, currentPlayer, mentalBeforeReading, MentalSystem.ApplyLearning(currentPlayer));
        GodDeedSystem.Record(currentPlayer, GodAct.LibraryRead, terminal);   // 1.2.0 Temple gods: Magic deed

        await terminal.PressAnyKey();
    }

    private async Task UseHerbalistHutService()
    {
        if (currentPlayer.SettlementHerbClaimedToday)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.herbalist_claimed"));
            await terminal.PressAnyKey();
            return;
        }

        // Give a random herb among those below their carrying limit. 1.3.2: a herb at its limit used to give
        // nothing without spending the day, so the player tried again until one fit; the draw is now made among
        // the herbs that fit (the same odds, no retry), and only a pouch with every herb at its limit is refused.
        var herbTypes = Enum.GetValues(typeof(HerbType)).Cast<HerbType>()
            .Where(h => h != HerbType.None && currentPlayer.GetHerbCount(h) < GameConfig.HerbMaxCarry[(int)h])
            .ToArray();

        if (herbTypes.Length == 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.herbalist_all_full"));
            await terminal.PressAnyKey();
            return;
        }

        var herb = herbTypes[Random.Shared.Next(herbTypes.Length)];

        // Add herb
        currentPlayer.AddHerb(herb);
        currentPlayer.SettlementHerbClaimedToday = true;

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.herbalist_desc"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.herbalist_received", HerbData.LocName(herb)));
        terminal.SetColor("gray");
        terminal.WriteLine($"  ({HerbData.LocDescription(herb)})");

        await terminal.PressAnyKey();
    }

    private async Task UseGamblingHallService()
    {
        terminal.SetColor("bright_yellow");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.gambling_header"));
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("settlement.gambling_gold_info", $"{currentPlayer.Gold:N0}", $"{GameConfig.SettlementGambleMaxBet:N0}"));
        terminal.WriteLine("");

        string input = await terminal.GetInput(Loc.Get("settlement.gambling_prompt"));
        if (!long.TryParse(input, out long bet) || bet <= 0)
        {
            terminal.WriteLine(Loc.Get("settlement.gambling_walk_away"), "gray");
            return;
        }

        bet = Math.Min(bet, GameConfig.SettlementGambleMaxBet);
        if (bet > currentPlayer.Gold)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("settlement.not_that_much_gold"));
            await terminal.PressAnyKey();
            return;
        }

        currentPlayer.Gold -= bet;
        bool win = Random.Shared.NextDouble() < 0.5;

        if (win)
        {
            long winnings = bet * 2;
            currentPlayer.Gold += winnings;
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("settlement.gambling_win", $"{winnings:N0}"));
        }
        else
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("settlement.gambling_lose", $"{bet:N0}"));
        }

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("settlement.gambling_remaining", $"{currentPlayer.Gold:N0}"));
        await terminal.PressAnyKey();
    }

    /// <summary>1.3.10 (P6): the Barracks. A settler militia fighter joins each of the next fights (SettlementMilitia); it is
    /// one of the timed settlement buffs, so it waits while another is held.</summary>
    private async Task UseBarracksService()
    {
        if (currentPlayer.HasSettlementBuff)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("ui.settlement_buff_active"));
            await terminal.PressAnyKey();
            return;
        }

        currentPlayer.SettlementBuffType = (int)SettlementBuffType.Militia;
        currentPlayer.SettlementBuffCombats = GameConfig.SettlementMilitiaFights;
        currentPlayer.SettlementBuffValue = 0f;

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.barracks_desc"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_militia", SettlementMilitia.LevelFor(currentPlayer), GameConfig.SettlementMilitiaFights));

        await terminal.PressAnyKey();
    }

    /// <summary>1.3.10 (P6): the Smugglers' Cache. The next purchases in the town shops cost less (SmugglersCache); it is
    /// not a timed settlement buff, and a new run starts only when the last one is spent.</summary>
    private async Task UseSmugglersCacheService()
    {
        if (currentPlayer.SmugglersCachePurchases > 0)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("settlement.cache_still_active", currentPlayer.SmugglersCachePurchases));
            await terminal.PressAnyKey();
            return;
        }

        currentPlayer.SmugglersCachePurchases = GameConfig.SmugglersCachePurchases;

        terminal.SetColor("bright_green");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.cache_desc"));
        terminal.SetColor("bright_yellow");
        terminal.WriteLine(Loc.Get("settlement.gained_cache", $"{GameConfig.SmugglersCacheDiscount * 100:F0}", GameConfig.SmugglersCachePurchases));

        await terminal.PressAnyKey();
    }

    private async Task UseOracleService()
    {
        var hints = new[]
        {
            Loc.Get("settlement.oracle_hint_0"),
            Loc.Get("settlement.oracle_hint_1"),
            Loc.Get("settlement.oracle_hint_2"),
            Loc.Get("settlement.oracle_hint_3"),
            Loc.Get("settlement.oracle_hint_4"),
            Loc.Get("settlement.oracle_hint_5"),
            Loc.Get("settlement.oracle_hint_6"),
            Loc.Get("settlement.oracle_hint_7"),
            Loc.Get("settlement.oracle_hint_8"),
            Loc.Get("settlement.oracle_hint_9"),
        };

        string hint = hints[Random.Shared.Next(hints.Length)];

        terminal.SetColor("bright_cyan");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("settlement.oracle_intro"));
        terminal.SetColor("white");
        terminal.WriteLine($"  \"{hint}\"");
        terminal.WriteLine("");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Phase 5: emit Settlement menu state for the Electron client. Pattern B.
    /// </summary>
    private void EmitElectronEvents(int settlerCount)
    {
        var player = GetCurrentPlayer();
        if (player == null) return;

        ElectronBridge.EmitLocation(
            name: Loc.Get("settlement.header"),
            description: $"{settlerCount} settlers",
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
            new() { Key = "V", Label = Loc.Get("settlement.electron_view_buildings"), Category = "info", Icon = "buildings" },
            new() { Key = "C", Label = Loc.Get("settlement.electron_contribute"), Category = "service", Icon = "donate" },
            new() { Key = "P", Label = Loc.Get("settlement.electron_proposals"), Category = "team", Icon = "proposal" },
            // 1.3.10: S, the services the text menu offers (there was no T or O key)
            new() { Key = "S", Label = Loc.Get("settlement.electron_services"), Category = "service", Icon = "services" },
            new() { Key = "R", Label = Loc.Get("ui.return"), Category = "navigate", Icon = "back" },
        };
        ElectronBridge.EmitMenu(menu);

        EmitNPCsInLocationToElectron();
    }
}
