using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake.Systems;
using UsurperRemake.BBS;

/// <summary>
/// The Golden Bow, Healing Hut - run by Jadu The Fat
/// Based on HEALERC.PAS - provides HP restoration, potion sales, disease healing,
/// poison curing, and cursed item removal services
/// </summary>
public class HealerLocation : BaseLocation
{
    private const string HealerName = "The Golden Bow, Healing Hut";
    private const string Manager = "Jadu";

    // Disease BASE costs (scaled with diminishing formula to prevent endgame punishment)
    // Formula: baseCost * (1 + level^0.6) - this gives reasonable scaling:
    // Level 1: ~2x base, Level 50: ~13x base, Level 100: ~17x base
    private const int BlindnessBaseCost = 1500;
    private const int PlagueBaseCost = 2000;
    private const int SmallpoxBaseCost = 2500;
    private const int MeaslesBaseCost = 3000;
    private const int LeprosyBaseCost = 3500;
    private const int LoversBaneBaseCost = 1000;  // STD from Love Street
    private const int CursedItemBaseCost = 500;
    private const int PoisonBaseCost = 200;

    // Healing costs
    private const int FullHealCostPerHP = 2;       // Cost per HP restored

    /// <summary>1.3.10: the gold an HP of healing costs here: nothing while Blessed Rain falls.</summary>
    internal static long HealCostPerHP => WorldEventSystem.Instance.HealingIsFree ? 0 : FullHealCostPerHP;

    /// <summary>1.3.10: a healing price with its taxes; free healing carries no tax (the tax has a 1 gold floor).</summary>
    private static (long kingTax, long cityTax, long total) Taxed(long price) =>
        price > 0 ? CityControlSystem.CalculateHealingTaxedPrice(price) : (0, 0, 0);

    /// <summary>
    /// 1.3.11 (K11, his pick): what the player pays here before tax. Members of The Faith pay less by
    /// FactionSystem.GetHealingPriceModifier, 15 to 35 percent by rank (FactionSystem.Instance is this session's online);
    /// everyone else pays the base price. Every Healer price and every menu line goes through this, so they agree.
    /// A free price stays free.
    /// </summary>
    internal static long FaithPrice(long basePrice) =>
        basePrice > 0 ? Math.Max(1, (long)Math.Round(basePrice * FaithShare, MidpointRounding.AwayFromZero)) : basePrice;

    private static decimal FaithShare => (decimal)UsurperRemake.Systems.FactionSystem.Instance.GetHealingPriceModifier();

    /// <summary>1.3.11 (K11): the gold an HP costs as the menu states it: 2, or for a member 1.7 at rank 0 down to 1.3 at rank 8.</summary>
    private static string HpRateText() => (FullHealCostPerHP * FaithShare).ToString("0.##");

    /// <summary>1.3.11 (K11): the most HP the gold pays for, tax included. 1.3.22: used for everyone, since the tax rounds on
    /// the whole order and a member's rate is not a whole number of gold.</summary>
    private static long FaithAffordableHp(long gold, long hpNeeded, long perHp)
    {
        long fullPrice = Taxed(FaithPrice(hpNeeded * perHp)).total;
        long hp = fullPrice > 0 ? Math.Min(hpNeeded, (long)(gold * (decimal)hpNeeded / fullPrice)) : hpNeeded;
        while (hp > 0 && Taxed(FaithPrice(hp * perHp)).total > gold) hp--;
        while (hp < hpNeeded && Taxed(FaithPrice((hp + 1) * perHp)).total <= gold) hp++;
        return hp;
    }

    // Tax rounds on the full order. The displayed single-item price cannot predict every total.
    internal static int AffordableSupplies(long gold, int unitPrice, int capacity)
    {
        int low = 0, high = Math.Max(0, capacity);
        while (low < high)
        {
            int count = low + (high - low + 1) / 2;
            if (Taxed((long)unitPrice * count).total <= gold) low = count;
            else high = count - 1;
        }
        return low;
    }

    private async Task<bool> ConfirmSupplyPrice(long quotedUnit, int count, long total)
    {
        if (total == quotedUnit * count) return true;
        terminal.WriteLine(Loc.Get("healer.cost_line", $"{total:N0}"), "yellow");
        return await terminal.AskYesNoAsync(Loc.Get("healer.go_ahead_pay"));
    }

    /// <summary>1.3.11 (K11): the mana potion price here.</summary>
    private static int ManaPotionCost(int playerLevel) => (int)FaithPrice(GameConfig.GetManaPotionCost(playerLevel));

    /// <summary>1.3.11 (K11): the rehab price here before tax; its base and surcharge are each discounted, so the quote's parts add up.</summary>
    private static long RehabCost(Character player) =>
        FaithPrice(GameConfig.RehabBaseCost) + FaithPrice(player.Addict * GameConfig.RehabPerAddictionCost);

    /// <summary>
    /// Calculate healing potion cost scaled by player level.
    /// Uses GameConfig.HealingPotion* constants so Healer stays in sync with shops and dungeon merchants.
    /// </summary>
    private static int GetHealingPotionCost(int playerLevel)
    {
        return (int)FaithPrice(GameConfig.GetHealingPotionCost(playerLevel));
    }

    /// <summary>
    /// Calculate disease/ailment cure cost with diminishing scaling
    /// Uses level^0.6 curve instead of linear to prevent endgame punishment
    /// </summary>
    private long CalculateDiseaseCost(int baseCost, int playerLevel)
    {
        // Formula: baseCost * (1 + level^0.6)
        // Level 1: ~2x, Level 50: ~13x, Level 100: ~17x
        return FaithPrice((long)(baseCost * (1 + Math.Pow(playerLevel, 0.6))));
    }

    public HealerLocation() : base(
        GameLocation.Healer,
        "The Golden Bow",
        "You enter the healing hut. The smell of herbs and incense fills the air."
    ) { }

    protected override void SetupLocation()
    {
        PossibleExits = new List<GameLocation>
        {
            GameLocation.MainStreet
        };
    }

    protected override void DisplayLocation()
    {
        terminal.ClearScreen();

        if (IsScreenReader)
        {
            DisplayLocationSR();
            return;
        }

        if (IsBBSSession)
        {
            DisplayLocationBBS();
            return;
        }

        // Phase 4: Electron mode emits structured location/stats/menu state for
        // the graphical client; skip the entire text body. Same Pattern B as
        // MainStreetLocation. Menu items mirror what ShowMenu() renders so
        // graphical and text modes always agree on the available hotkeys.
        if (GameConfig.ElectronMode)
        {
            EmitElectronEvents();
            return;
        }

        WriteBoxHeader(Loc.Get("healer.header"), "bright_cyan", 77);
        terminal.WriteLine("");

        ShowShopkeeperMood(Manager,
            Loc.Get("healer.shopkeeper_mood", Manager));
        terminal.WriteLine("");

        ShowNPCsInLocation();

        // Mira companion teaser — level 5+ (v0.49.6)
        if (GetCurrentPlayer() is { } miraCheck && miraCheck.Level >= 5
            && CompanionSystem.Instance != null
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Mira)?.IsRecruited ?? true)
            && !(CompanionSystem.Instance.GetCompanion(CompanionId.Mira)?.IsDead ?? true)
            && !miraCheck.HintsShown.Contains(HintSystem.HINT_COMPANION_MIRA_TEASER))
        {
            miraCheck.HintsShown.Add(HintSystem.HINT_COMPANION_MIRA_TEASER);
            terminal.SetColor("dark_yellow");
            terminal.WriteLine($"  {Loc.Get("healer.mira_teaser1")}");
            terminal.WriteLine($"  {Loc.Get("healer.mira_teaser2")}");
            terminal.SetColor("white");
            terminal.WriteLine("");
        }

        ShowMenu();
        ShowPlayerHealthStatus();
    }

    /// <summary>
    /// BBS compact display for 80x25 terminal
    /// </summary>
    private void DisplayLocationBBS()
    {
        var player = GetCurrentPlayer();
        ShowBBSHeader(Loc.Get("healer.header"));
        // 1-line health status
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("healer.bbs_hp"));
        var hpPct = player.MaxHP > 0 ? (float)player.HP / player.MaxHP : 0f;
        terminal.SetColor(hpPct >= 0.7f ? "bright_green" : hpPct >= 0.3f ? "yellow" : "bright_red");
        terminal.Write($"{player.HP}/{player.MaxHP}");
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("healer.bbs_gold"));
        terminal.SetColor("yellow");
        terminal.Write($"{player.Gold:N0}");
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("healer.bbs_potions"));
        terminal.SetColor("green");
        terminal.Write($"{player.Healing}");
        // Show afflictions inline
        var afflictions = new List<string>();
        if (player.Poisoned) afflictions.Add(Loc.Get("healer.affliction_poison"));
        if (player.Blind) afflictions.Add(Loc.Get("healer.affliction_blind"));
        if (player.Plague) afflictions.Add(Loc.Get("healer.affliction_plague"));
        if (player.Smallpox) afflictions.Add(Loc.Get("healer.affliction_smallpox"));
        if (player.Measles) afflictions.Add(Loc.Get("healer.affliction_measles"));
        if (player.Leprosy) afflictions.Add(Loc.Get("healer.affliction_leprosy"));
        if (player.LoversBane) afflictions.Add(Loc.Get("healer.affliction_bane"));
        if (afflictions.Count > 0)
        {
            terminal.SetColor("bright_red");
            terminal.Write($"  [{string.Join(",", afflictions)}]");
        }
        terminal.WriteLine("");
        ShowBBSNPCs();
        // Menu rows
        ShowBBSMenuRow(("H", "bright_yellow", Loc.Get("healer.heal")), ("F", "bright_yellow", Loc.Get("healer.full_heal")), ("B", "bright_yellow", Loc.Get("healer.buy_potions")), ("M", "bright_yellow", Loc.Get("healer.mana_potions")));
        ShowBBSMenuRow(("P", "bright_yellow", Loc.Get("healer.cure_poison")), ("C", "bright_yellow", Loc.Get("healer.cure_disease")), ("D", "bright_yellow", Loc.Get("healer.decurse")), ("N", "bright_yellow", Loc.Get("healer.buy_antidotes")));
        ShowBBSMenuRow(("A", "bright_yellow", Loc.Get("healer.addiction")), ("T", "bright_yellow", Loc.Get("healer.therapy")), ("W", "bright_yellow", Loc.Get("healer.willow")));
        ShowBBSMenuRow(("S", "bright_yellow", Loc.Get("healer.status")), ("R", "bright_yellow", Loc.Get("healer.return")));
        ShowBBSFooter();
    }

    private void DisplayLocationSR()
    {
        terminal.WriteLine(Loc.Get("healer.sr_title"));
        terminal.WriteLine("");

        var player = GetCurrentPlayer();
        terminal.WriteLine($"{Loc.Get("combat.bar_hp")}: {player.HP}/{player.MaxHP}, {Loc.Get("ui.gold")}: {player.Gold:N0}, {Loc.Get("status.potions")}: {player.Healing}");

        // Show afflictions
        var afflictions = new List<string>();
        if (player.Poisoned) afflictions.Add(Loc.Get("healer.affliction_poisoned"));
        if (player.Blind) afflictions.Add(Loc.Get("healer.affliction_blind"));
        if (player.Plague) afflictions.Add(Loc.Get("healer.affliction_plague"));
        if (player.Smallpox) afflictions.Add(Loc.Get("healer.affliction_smallpox"));
        if (player.Measles) afflictions.Add(Loc.Get("healer.affliction_measles"));
        if (player.Leprosy) afflictions.Add(Loc.Get("healer.affliction_leprosy"));
        if (player.LoversBane) afflictions.Add(Loc.Get("healer.affliction_lovers_bane"));
        if (afflictions.Count > 0)
            terminal.WriteLine($"{Loc.Get("healer.afflictions_label")}: {string.Join(", ", afflictions)}");
        terminal.WriteLine("");

        ShowNPCsInLocation();

        terminal.WriteLine($"{Loc.Get("prefs.options")}");
        WriteSRMenuOption("H", Loc.Get("healer.heal"));
        WriteSRMenuOption("F", Loc.Get("healer.full_heal"));
        WriteSRMenuOption("B", Loc.Get("healer.buy_potions"));
        WriteSRMenuOption("M", Loc.Get("healer.mana_potions"));
        WriteSRMenuOption("P", Loc.Get("healer.cure_poison"));
        WriteSRMenuOption("C", Loc.Get("healer.cure_disease"));
        WriteSRMenuOption("D", Loc.Get("healer.decurse"));
        WriteSRMenuOption("N", Loc.Get("healer.buy_antidotes"));
        WriteSRMenuOption("A", Loc.Get("healer.addiction"));
        WriteSRMenuOption("T", Loc.Get("healer.therapy"));
        WriteSRMenuOption("W", Loc.Get("healer.willow"));
        WriteSRMenuOption("S", Loc.Get("healer.status"));
        WriteSRMenuOption("R", Loc.Get("healer.return"));
        terminal.WriteLine("");

        ShowStatusLine();
    }

    protected override async Task<bool> ProcessChoice(string choice)
    {
        // Handle global quick commands first
        var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
        if (handled) return shouldExit;

        switch (choice.ToUpper().Trim())
        {
            case "H":
                await HealHP();
                return false; // Stay in location
            case "F":
                await FullHeal();
                return false; // Stay in location
            case "B":
                await BuyPotions();
                return false; // Stay in location
            case "M":
                await BuyManaPotions();
                return false; // Stay in location
            case "N":
                await BuyAntidotes();
                return false;
            case "P":
                await CurePoison();
                return false; // Stay in location
            case "C":
                await CureDisease();
                return false; // Stay in location
            case "D":
                await RemoveCursedItem();
                return false; // Stay in location
            case "S":
                await DisplayPlayerStatus();
                return false; // Stay in location
            case "A":
                await CureAddiction();
                return false; // Stay in location
            case "T":
                await TalkTherapy();
                return false;
            case "W":
                await BuyWillowDraught();
                return false;
            case "R":
                await NavigateToLocation(GameLocation.MainStreet);
                return true; // Exit location (navigating away)
            case "?":
                ShowFullMenu();
                await terminal.PressAnyKey();
                return false; // Stay in location
            default:
                terminal.WriteLine(Loc.Get("healer.invalid_choice"), "red");
                await Pacing.Wait(1000);
                return false; // Stay in location
        }
    }

    protected override async Task<string> GetUserChoice()
    {
        var prompt = GetCurrentPlayer()?.Expert == true ?
            Loc.Get("healer.expert_prompt") :
            Loc.Get("ui.your_choice");

        terminal.SetColor("yellow");
        return await terminal.GetInput(prompt);
    }

    private void ShowMenu()
    {
        // 1.3.10: Blessed Rain makes healing free
        if (WorldEventSystem.Instance.HealingIsFree)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine($"  {Loc.Get("healer.blessed_rain_free")}");
        }

        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("healer.services_available"));
        terminal.WriteLine("");

        // 1.3.10 (play test B16): the rows as cells, laid out by MenuGridRows, so no label runs into the next key
        // ("[D] Decurse Item[N] Buy Antidotes") in any language
        foreach (var row in MenuGridRows(MenuRows(), 79))
        {
            foreach (var (key, label, pad) in row)
            {
                terminal.SetColor("darkgray");
                terminal.Write(" [");
                terminal.SetColor("bright_yellow");
                terminal.Write(key);
                terminal.SetColor("darkgray");
                terminal.Write("]");
                terminal.SetColor("white");
                terminal.Write(" " + label + new string(' ', pad));
            }
            terminal.WriteLine("");
        }
        terminal.WriteLine("");

        ShowStatusLine();
    }

    /// <summary>1.3.10 (play test B16): the visual menu's four rows of (key, label) cells.</summary>
    internal static List<List<(string Key, string Label)>> MenuRows()
    {
        (string, string) C(string key, string suffix) => (key, Loc.Get($"healer.menu_{suffix}_suffix").Trim());
        return new()
        {
            new() { C("H", "heal"), C("F", "full"), C("B", "potions"), C("M", "mana") },
            new() { C("P", "poison"), C("C", "disease"), C("D", "decurse"), C("N", "antidotes") },
            new() { C("A", "addiction"), C("T", "therapy"), C("W", "willow") },
            new() { C("S", "status"), C("R", "return") },
        };
    }

    /// <summary>
    /// 1.3.10 (play test B16): menu rows laid out as " [K] Label" cells, each cell followed by its padding. Columns are
    /// as wide as the widest label in them plus two spaces, when every row then fits the width; otherwise each row's
    /// cells are packed two spaces apart and wrap to a new line before the width. A cell never touches the next key.
    /// </summary>
    internal static List<List<(string Key, string Label, int Pad)>> MenuGridRows(List<List<(string Key, string Label)>> rows, int width)
    {
        int cols = rows.Max(r => r.Count);
        var colWidth = new int[cols];
        foreach (var r in rows)
            for (int i = 0; i < r.Count - 1; i++)
                colWidth[i] = Math.Max(colWidth[i], UsurperRemake.UI.TextWidth.Width(r[i].Label) + 2);
        bool fits = rows.All(r => r.Select((c, i) => i < r.Count - 1 ? 5 + colWidth[i] : 5 + UsurperRemake.UI.TextWidth.Width(c.Label)).Sum() <= width);
        var outRows = new List<List<(string, string, int)>>();
        foreach (var r in rows)
        {
            if (fits)
            {
                outRows.Add(r.Select((c, i) => (c.Key, c.Label, i < r.Count - 1 ? colWidth[i] - UsurperRemake.UI.TextWidth.Width(c.Label) : 0)).ToList());
                continue;
            }
            var line = new List<(string, string, int)>();
            int used = 0;
            foreach (var c in r)
            {
                int len = 5 + UsurperRemake.UI.TextWidth.Width(c.Label);
                if (line.Count > 0 && used + 2 + len > width)
                {
                    line[^1] = (line[^1].Item1, line[^1].Item2, 0);
                    outRows.Add(line);
                    line = new List<(string, string, int)>();
                    used = 0;
                }
                if (line.Count > 0) { line[^1] = (line[^1].Item1, line[^1].Item2, 2); used += 2; }
                line.Add((c.Key, c.Label, 0));
                used += len;
            }
            outRows.Add(line);
        }
        return outRows;
    }

    private void ShowFullMenu()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("healer.services_title", HealerName), "bright_magenta");
        terminal.WriteLine("");

        var player = GetCurrentPlayer();

        WriteSectionHeader(Loc.Get("healer.section_healing"), "cyan");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("healer.menu_heal_hp", HpRateText()));
        terminal.WriteLine(Loc.Get("healer.menu_full_heal"));
        terminal.WriteLine(Loc.Get("healer.menu_buy_potions", GetHealingPotionCost(player.Level)));
        terminal.WriteLine(Loc.Get("healer.menu_mana_potions", ManaPotionCost(player.Level)));
        terminal.WriteLine(Loc.Get("healer.menu_poison_cure", $"{CalculateDiseaseCost(PoisonBaseCost, player.Level):N0}"));
        terminal.WriteLine("");

        WriteSectionHeader(Loc.Get("healer.section_disease"), "cyan");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("healer.menu_cure_disease"));
        terminal.WriteLine("                   " + Loc.Get("healer.menu_blindness", CalculateDiseaseCost(BlindnessBaseCost, player.Level).ToString("N0")));
        terminal.WriteLine("                   " + Loc.Get("healer.menu_plague", CalculateDiseaseCost(PlagueBaseCost, player.Level).ToString("N0")));
        terminal.WriteLine("                   " + Loc.Get("healer.menu_smallpox", CalculateDiseaseCost(SmallpoxBaseCost, player.Level).ToString("N0")));
        terminal.WriteLine("                   " + Loc.Get("healer.menu_measles", CalculateDiseaseCost(MeaslesBaseCost, player.Level).ToString("N0")));
        terminal.WriteLine("                   " + Loc.Get("healer.menu_leprosy", CalculateDiseaseCost(LeprosyBaseCost, player.Level).ToString("N0")));
        terminal.WriteLine("                   " + Loc.Get("healer.menu_lovers_bane", CalculateDiseaseCost(LoversBaneBaseCost, player.Level).ToString("N0")));
        terminal.WriteLine("");

        WriteSectionHeader(Loc.Get("healer.section_other"), "cyan");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("healer.menu_decurse", $"{CalculateDiseaseCost(CursedItemBaseCost, player.Level):N0}"));
        long rehabCost = RehabCost(player);
        terminal.WriteLine(Loc.Get("healer.menu_addiction", $"{rehabCost:N0}"));
        terminal.WriteLine(Loc.Get("healer.menu_therapy", $"{CityControlSystem.CalculateHealingTaxedPrice(FaithPrice(MentalSystem.TherapyCost(player))).total:N0}"));
        terminal.WriteLine(Loc.Get("healer.menu_willow", $"{CityControlSystem.CalculateHealingTaxedPrice(FaithPrice(MentalSystem.WillowDraughtPrice(player.Level))).total:N0}", GameConfig.MentalWillowDraughtGain, GameConfig.MaxWillowDraughts));
        terminal.WriteLine(Loc.Get("healer.menu_status"));
        terminal.WriteLine(Loc.Get("healer.menu_return"));
        terminal.WriteLine("");
    }

    private void ShowPlayerHealthStatus()
    {
        var player = GetCurrentPlayer();

        terminal.SetColor("gray");
        terminal.Write($"{Loc.Get("combat.bar_hp")}: ");

        var hpPercent = (float)player.HP / player.MaxHP;
        if (hpPercent >= 0.7f)
            terminal.SetColor("green");
        else if (hpPercent >= 0.3f)
            terminal.SetColor("yellow");
        else
            terminal.SetColor("red");

        terminal.Write($"{player.HP}/{player.MaxHP}");

        terminal.SetColor("gray");
        terminal.Write($"  {Loc.Get("ui.gold")}: ");
        terminal.SetColor("yellow");
        terminal.Write($"{player.Gold:N0}");

        terminal.SetColor("gray");
        terminal.Write($"  {Loc.Get("status.potions")}: ");
        terminal.SetColor("green");
        terminal.WriteLine($"{player.Healing}");

        // Show afflictions
        var afflictions = new List<string>();
        if (player.Poisoned) afflictions.Add(Loc.Get("healer.affliction_poisoned"));
        if (player.Blind) afflictions.Add(Loc.Get("healer.affliction_blind"));
        if (player.Plague) afflictions.Add(Loc.Get("healer.affliction_plague"));
        if (player.Smallpox) afflictions.Add(Loc.Get("healer.affliction_smallpox"));
        if (player.Measles) afflictions.Add(Loc.Get("healer.affliction_measles"));
        if (player.Leprosy) afflictions.Add(Loc.Get("healer.affliction_leprosy"));
        if (player.LoversBane) afflictions.Add(Loc.Get("healer.affliction_lovers_bane"));

        if (afflictions.Count > 0)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"{Loc.Get("healer.afflictions_label")}: {string.Join(", ", afflictions)}");
        }

        terminal.WriteLine("");
    }

    /// <summary>
    /// Heal some HP for gold
    /// </summary>
    private async Task HealHP()
    {
        var player = GetCurrentPlayer();

        terminal.WriteLine("");

        if (player.HP >= player.MaxHP)
        {
            // HP is full, but check if mana needs restoring
            if (player.MaxMana > 0 && player.Mana < player.MaxMana)
            {
                player.Mana = player.MaxMana;
                terminal.WriteLine(Loc.Get("healer.mana_restored_to", player.Mana, player.MaxMana), "blue");
                await terminal.PressAnyKey();
                return;
            }
            terminal.WriteLine(Loc.Get("healer.already_full", player.Name2, Manager), "cyan");
            await terminal.PressAnyKey();
            return;
        }

        long hpNeeded = player.MaxHP - player.HP;
        long perHp = HealCostPerHP;   // 1.3.10: 0 while Blessed Rain falls
        long maxCost = FaithPrice(hpNeeded * perHp);
        var (_, _, maxCostWithTax) = Taxed(maxCost);
        // The HP the gold pays for, exact with tax on every path; the refusal below and (1.3.22) the line before the
        // prompt use it. Gold over the rounded-down per-HP rate overstated it, so the number shown could be refused.
        long canAfford = FaithAffordableHp(player.Gold, hpNeeded, perHp);

        terminal.WriteLine(Loc.Get("healer.how_much_hp"), "cyan");
        terminal.WriteLine(Loc.Get("healer.asks", Manager), "gray");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("shop.healing_cost", hpNeeded, $"{maxCostWithTax:N0}"), "gray");
        if (perHp == 0) terminal.WriteLine(Loc.Get("healer.blessed_rain_free"), "bright_green");
        else terminal.WriteLine(Loc.Get("healer.base_cost_info", HpRateText()), "gray");
        terminal.WriteLine("");
        // 1.3.22: when the gold does not cover the full heal, say how much it does before asking
        if (perHp > 0 && player.Gold < maxCostWithTax)
            terminal.WriteLine(Loc.Get("healer.can_afford_up_to", Math.Min(canAfford, hpNeeded)), "yellow");

        var input = await terminal.GetInput(Loc.Get("healer.hp_prompt"));

        if (!long.TryParse(input, out long hpToHeal) || hpToHeal <= 0)
        {
            terminal.WriteLine(Loc.Get("healer.come_back_healing"), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        // Cap at what they need
        if (hpToHeal > hpNeeded)
            hpToHeal = hpNeeded;

        long cost = FaithPrice(hpToHeal * perHp);
        var (healKingTax, healCityTax, healTotalWithTax) = Taxed(cost);

        if (player.Gold < healTotalWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.cant_afford_healing"), "red");
            terminal.WriteLine(Loc.Get("healer.can_afford_up_to", canAfford), "yellow");
            await terminal.PressAnyKey();
            return;
        }

        if (cost > 0) CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_healing"), cost, healing: true);

        // Perform healing
        player.Gold -= healTotalWithTax;
        player.Statistics.RecordGoldSpent(healTotalWithTax);
        player.Statistics.RecordHealthRestored(hpToHeal);
        if (cost > 0) CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);
        player.HP += (int)hpToHeal;
        if (player.HP > player.MaxHP) player.HP = player.MaxHP;

        // Also restore mana to full (healing magic restores the spirit too)
        long manaRestored = 0;
        if (player.MaxMana > 0 && player.Mana < player.MaxMana)
        {
            manaRestored = player.MaxMana - player.Mana;
            player.Mana = player.MaxMana;
        }

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.hands_on_wounds", Manager), "gray");
        await Pacing.Wait(1000);
        terminal.WriteLine(Loc.Get("healer.warm_light"), "bright_green");
        terminal.WriteLine(Loc.Get("healer.healed_hp", hpToHeal), "green");
        if (manaRestored > 0)
            terminal.WriteLine(Loc.Get("healer.mana_restored_to", player.Mana, player.MaxMana), "blue");
        terminal.WriteLine(Loc.Get("healer.cost_line", $"{healTotalWithTax:N0}"), "yellow");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Full heal - restore all HP
    /// </summary>
    private async Task FullHeal()
    {
        var player = GetCurrentPlayer();

        terminal.WriteLine("");

        if (player.HP >= player.MaxHP)
        {
            terminal.WriteLine(Loc.Get("healer.already_full2", player.Name2), "cyan");
            await terminal.PressAnyKey();
            return;
        }

        long hpNeeded = player.MaxHP - player.HP;
        long cost = FaithPrice(hpNeeded * HealCostPerHP);   // 1.3.10: 0 while Blessed Rain falls
        var (fullHealKingTax, fullHealCityTax, fullHealTotalWithTax) = Taxed(cost);

        terminal.WriteLine(Loc.Get("healer.full_restore_cost", $"{fullHealTotalWithTax:N0}", Manager), "cyan");
        if (cost == 0) terminal.WriteLine(Loc.Get("healer.blessed_rain_free"), "bright_green");
        terminal.WriteLine("");

        if (cost > 0) CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_full_healing"), cost, healing: true);

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync(Loc.Get("healer.proceed_full_heal")))
        {
            terminal.WriteLine(Loc.Get("healer.as_you_wish"), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        if (player.Gold < fullHealTotalWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.cant_afford"), "red");
            await terminal.PressAnyKey();
            return;
        }

        // Perform full heal
        player.Gold -= fullHealTotalWithTax;
        player.Statistics.RecordGoldSpent(fullHealTotalWithTax);
        player.Statistics.RecordHealthRestored(hpNeeded);
        if (cost > 0) CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);
        player.HP = player.MaxHP;
        // a wound left from a fight or a trap closes with the full heal; it would bleed on in the next fight
        bool wasBleeding = player.HasStatus(StatusEffect.Bleeding);
        player.RemoveStatus(StatusEffect.Bleeding);

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.begins_ritual", Manager), "gray");
        await Pacing.Wait(500);
        terminal.Write("...", "gray");
        await Pacing.Wait(500);
        terminal.Write("...", "gray");
        await Pacing.Wait(500);
        terminal.WriteLine("...", "gray");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.divine_light"), "bright_yellow");
        terminal.WriteLine(Loc.Get("healer.completely_healed"), "bright_green");
        if (wasBleeding) terminal.WriteLine(Loc.Get("status.end_bleeding", player.DisplayName), "green");
        terminal.WriteLine(Loc.Get("healer.hp_restored_to", player.HP, player.MaxHP), "green");

        // Full heal also restores mana
        if (player.Mana < player.MaxMana)
        {
            player.Mana = player.MaxMana;
            terminal.WriteLine(Loc.Get("healer.mana_restored_to", player.Mana, player.MaxMana), "blue");
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Buy healing potions
    /// </summary>
    private async Task BuyPotions()
    {
        var player = GetCurrentPlayer();

        int potionCost = GetHealingPotionCost(player.Level);

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        var (_, _, singlePotionWithTax) = CityControlSystem.CalculateHealingTaxedPrice(potionCost);
        terminal.WriteLine(Loc.Get("healer.potions_price", singlePotionWithTax, Manager));
        terminal.WriteLine("");

        int maxCanCarry = player.MaxPotions - (int)player.Healing;

        if (maxCanCarry <= 0)
        {
            terminal.WriteLine(Loc.Get("healer.max_potions", player.MaxPotions), "red");
            await terminal.PressAnyKey();
            return;
        }

        terminal.WriteLine(Loc.Get("healer.current_potions", player.Healing, player.MaxPotions), "gray");
        terminal.WriteLine(Loc.Get("healer.can_afford_potions", AffordableSupplies(player.Gold, potionCost, maxCanCarry)), "gray");
        terminal.WriteLine("");

        var input = await terminal.GetInput(Loc.Get("healer.how_many_potions"));

        if (!int.TryParse(input, out int quantity) || quantity <= 0)
        {
            terminal.WriteLine(Loc.Get("healer.come_back_supplies"), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        quantity = Math.Min(quantity, maxCanCarry);

        long cost = (long)quantity * potionCost;
        var (_, _, potionTotalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(cost);

        if (player.Gold < potionTotalWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.cant_afford_many"), "red");
            await terminal.PressAnyKey();
            return;
        }

        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_potions"), cost, healing: true);
        if (!await ConfirmSupplyPrice(singlePotionWithTax, quantity, potionTotalWithTax)) return;

        // Purchase potions
        player.Gold -= potionTotalWithTax;
        player.Statistics.RecordPurchase(potionTotalWithTax);
        AchievementSystem.CheckAchievements(player); // v0.61.3: immediate achievement check
        CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);
        player.Healing += quantity;

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.handed_potions", Manager, quantity, quantity > 1 ? "s" : ""), "gray");
        terminal.WriteLine(Loc.Get("healer.now_have_potions", player.Healing), "green");
        terminal.WriteLine(Loc.Get("healer.cost_line", $"{potionTotalWithTax:N0}"), "yellow");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Buy mana potions
    /// </summary>
    private async Task BuyManaPotions()
    {
        var player = GetCurrentPlayer();

        // v0.52.5: Non-casters can buy mana potions to give to teammates via Aid Ally
        // (restriction removed — was blocking non-mana classes entirely)

        int potionPrice = ManaPotionCost(player.Level);
        int manaRestored = 30 + player.Level * 5;
        var (_, _, singleManaWithTax) = CityControlSystem.CalculateHealingTaxedPrice(potionPrice);

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("healer.mana_price", singleManaWithTax, manaRestored, Manager));
        terminal.WriteLine("");

        int maxCanCarry = player.MaxManaPotions - (int)player.ManaPotions;

        terminal.WriteLine(Loc.Get("healer.current_mana_potions", player.ManaPotions, player.MaxManaPotions), "gray");
        terminal.WriteLine(Loc.Get("healer.can_afford_potions", AffordableSupplies(player.Gold, potionPrice, maxCanCarry)), "gray");
        terminal.WriteLine("");

        if (maxCanCarry <= 0)
        {
            terminal.WriteLine(Loc.Get("healer.max_mana_potions"), "red");
            await terminal.PressAnyKey();
            return;
        }

        var input = await terminal.GetInput(Loc.Get("healer.mana_how_many"));

        if (!int.TryParse(input, out int quantity) || quantity <= 0)
        {
            terminal.WriteLine(Loc.Get("healer.come_back_supplies"), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        quantity = Math.Min(quantity, maxCanCarry);

        long cost = (long)quantity * potionPrice;
        var (_, _, potionTotalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(cost);

        if (player.Gold < potionTotalWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.cant_afford_many"), "red");
            await terminal.PressAnyKey();
            return;
        }

        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_mana_potions"), cost, healing: true);
        if (!await ConfirmSupplyPrice(singleManaWithTax, quantity, potionTotalWithTax)) return;

        player.Gold -= potionTotalWithTax;
        player.Statistics.RecordPurchase(potionTotalWithTax);
        player.Statistics.RecordGoldSpent(potionTotalWithTax);
        AchievementSystem.CheckAchievements(player); // v0.61.3: immediate achievement check
        CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);
        player.ManaPotions += quantity;

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.handed_mana", Manager, quantity, quantity > 1 ? "s" : ""), "gray");
        terminal.WriteLine(Loc.Get("healer.now_have_mana", player.ManaPotions), "blue");
        terminal.WriteLine(Loc.Get("healer.cost_line", $"{potionTotalWithTax:N0}"), "yellow");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Buy antidotes for later use
    /// </summary>
    private async Task BuyAntidotes()
    {
        var player = GetCurrentPlayer();
        int antidoteBaseCost = (int)FaithPrice(75);
        var (_, _, antidotePriceWithTax) = CityControlSystem.CalculateHealingTaxedPrice(antidoteBaseCost);

        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("healer.antidote_intro", Manager));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("healer.antidote_price", antidotePriceWithTax));
        terminal.WriteLine("");

        int maxCanCarry = player.MaxAntidotes - player.Antidotes;
        if (maxCanCarry <= 0)
        {
            terminal.WriteLine(Loc.Get("healer.max_antidotes", player.MaxAntidotes), "red");
            await terminal.PressAnyKey();
            return;
        }

        terminal.WriteLine(Loc.Get("healer.current_antidotes", player.Antidotes, player.MaxAntidotes), "gray");
        terminal.WriteLine(Loc.Get("healer.can_afford_antidotes", AffordableSupplies(player.Gold, antidoteBaseCost, maxCanCarry)), "gray");
        terminal.WriteLine("");

        var input = await terminal.GetInput(Loc.Get("healer.how_many_antidotes"));
        if (!int.TryParse(input, out int quantity) || quantity <= 0)
        {
            terminal.WriteLine(Loc.Get("healer.come_back_supplies"), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        quantity = Math.Min(quantity, maxCanCarry);
        long cost = (long)quantity * antidoteBaseCost;
        var (_, _, totalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(cost);

        if (player.Gold < totalWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.cant_afford_many"), "red");
            await terminal.PressAnyKey();
            return;
        }

        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_antidotes"), cost, healing: true);
        if (!await ConfirmSupplyPrice(antidotePriceWithTax, quantity, totalWithTax)) return;

        player.Gold -= totalWithTax;
        player.Statistics.RecordPurchase(totalWithTax);
        AchievementSystem.CheckAchievements(player); // v0.61.3: immediate achievement check
        CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);
        player.Antidotes += quantity;

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.handed_antidotes", Manager, quantity, quantity > 1 ? "s" : ""), "gray");
        terminal.WriteLine(Loc.Get("healer.now_have_antidotes", player.Antidotes), "green");
        terminal.WriteLine(Loc.Get("healer.cost_line", $"{totalWithTax:N0}"), "yellow");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("healer.antidote_tip"));

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Cure poison
    /// </summary>
    private async Task CurePoison()
    {
        var player = GetCurrentPlayer();

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.check_poison", Manager), "cyan");
        terminal.WriteLine("");

        await Pacing.Wait(1000);

        if (!player.Poisoned && !player.HasStatus(StatusEffect.Poisoned))
        {
            terminal.WriteLine(Loc.Get("healer.not_poisoned"), "green");
            await terminal.PressAnyKey();
            return;
        }

        long cost = CalculateDiseaseCost(PoisonBaseCost, player.Level);
        var (poisonKingTax, poisonCityTax, poisonTotalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(cost);

        terminal.WriteLine(Loc.Get("healer.venom_found"), "cyan");
        terminal.WriteLine(Loc.Get("healer.purge_cost", $"{cost:N0}"), "cyan");
        terminal.WriteLine("");

        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_poison_cure"), cost, healing: true);

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync(Loc.Get("healer.cure_poison_prompt")))
        {
            terminal.WriteLine(Loc.Get("healer.careful_poison"), "yellow");
            await Pacing.Wait(1500);
            return;
        }

        if (player.Gold < poisonTotalWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.cant_afford_antidote"), "red");
            await terminal.PressAnyKey();
            return;
        }

        // Cure poison
        player.Gold -= poisonTotalWithTax;
        player.Statistics.RecordGoldSpent(poisonTotalWithTax);
        CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);
        player.Poison = 0;
        player.PoisonTurns = 0;
        player.RemoveStatus(StatusEffect.Poisoned);

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.mixing_antidote", Manager), "gray");
        await Pacing.Wait(1000);
        terminal.WriteLine(Loc.Get("healer.drink_mixture"), "gray");
        await Pacing.Wait(1000);
        terminal.WriteLine(Loc.Get("healer.poison_purged"), "bright_green");
        terminal.WriteLine(Loc.Get("healer.no_longer_poisoned"), "green");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Cure diseases - from Pascal HEALERC.PAS
    /// </summary>
    private async Task CureDisease()
    {
        var player = GetCurrentPlayer();

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.examine_diseases", Manager), "cyan");
        terminal.WriteLine("");

        // Check for diseases
        var diseases = new Dictionary<string, (string Name, long Cost, Action Cure)>();

        if (player.Blind)
            diseases["B"] = (Loc.Get("healer.disease_blindness"), CalculateDiseaseCost(BlindnessBaseCost, player.Level), () => player.Blind = false);
        if (player.Plague)
            diseases["P"] = (Loc.Get("healer.disease_plague"), CalculateDiseaseCost(PlagueBaseCost, player.Level), () => player.Plague = false);
        if (player.Smallpox)
            diseases["S"] = (Loc.Get("healer.disease_smallpox"), CalculateDiseaseCost(SmallpoxBaseCost, player.Level), () => player.Smallpox = false);
        if (player.Measles)
            diseases["M"] = (Loc.Get("healer.disease_measles"), CalculateDiseaseCost(MeaslesBaseCost, player.Level), () => player.Measles = false);
        if (player.Leprosy)
            diseases["L"] = (Loc.Get("healer.disease_leprosy"), CalculateDiseaseCost(LeprosyBaseCost, player.Level), () => player.Leprosy = false);
        if (player.LoversBane)
            diseases["V"] = (Loc.Get("healer.disease_lovers_bane"), CalculateDiseaseCost(LoversBaneBaseCost, player.Level), () => player.LoversBane = false);

        if (diseases.Count == 0)
        {
            terminal.WriteLine(Loc.Get("healer.no_diseases"), "green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("healer.wasting_time", Manager), "cyan");
            await terminal.PressAnyKey();
            return;
        }

        // Display diseases
        terminal.SetColor("magenta");
        terminal.WriteLine(Loc.Get("healer.affecting_diseases"));
        terminal.WriteLine("------------------");

        long totalCost = 0;
        foreach (var disease in diseases)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"({disease.Key}){disease.Value.Name} - {disease.Value.Cost:N0} {Loc.Get("healer.disease_gold")}");
            totalCost += disease.Value.Cost;
        }

        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("healer.cure_all", $"{totalCost:N0}"));
        terminal.WriteLine("");

        var choice = await terminal.GetInput(Loc.Get("healer.choose_disease"));
        choice = choice.ToUpper().Trim();

        if (choice == "R" || string.IsNullOrEmpty(choice))
        {
            terminal.WriteLine(Loc.Get("healer.come_back_treatment"), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        if (choice == "C")
        {
            // Cure all
            var (cureAllKingTax, cureAllCityTax, cureAllTotalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(totalCost);

            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("healer.complete_healing_cost", $"{totalCost:N0}", Manager), "cyan");

            CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_disease_cures"), totalCost, healing: true);

            // v1.1.15: yesno-convert-a, strict (Y/N)
            if (!await terminal.AskYesNoAsync(Loc.Get("healer.go_ahead_pay")))
            {
                return;
            }

            if (player.Gold < cureAllTotalWithTax)
            {
                terminal.WriteLine(Loc.Get("healer.cant_afford"), "red");
                await terminal.PressAnyKey();
                return;
            }

            player.Gold -= cureAllTotalWithTax;
            player.Statistics.RecordGoldSpent(cureAllTotalWithTax);
            CityControlSystem.Instance.ProcessSaleTax(totalCost, healing: true);
            foreach (var disease in diseases.Values)
            {
                disease.Cure();
                player.Statistics.RecordDiseaseCured();
            }

            await ShowHealingSequence();
        }
        else if (diseases.ContainsKey(choice))
        {
            // Cure single disease
            var disease = diseases[choice];
            var (cureOneKingTax, cureOneCityTax, cureOneTotalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(disease.Cost);

            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("healer.healing_disease_cost", disease.Name, $"{disease.Cost:N0}", Manager), "cyan");

            CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_disease_cure"), disease.Cost, healing: true);

            // v1.1.15: yesno-convert-a, strict (Y/N)
            if (!await terminal.AskYesNoAsync(Loc.Get("healer.go_ahead_pay")))
            {
                return;
            }

            if (player.Gold < cureOneTotalWithTax)
            {
                terminal.WriteLine(Loc.Get("healer.cant_afford"), "red");
                await terminal.PressAnyKey();
                return;
            }

            player.Gold -= cureOneTotalWithTax;
            player.Statistics.RecordGoldSpent(cureOneTotalWithTax);
            CityControlSystem.Instance.ProcessSaleTax(disease.Cost, healing: true);
            disease.Cure();
            player.Statistics.RecordDiseaseCured();

            await ShowHealingSequence();
        }
        else
        {
            terminal.WriteLine(Loc.Get("healer.invalid_choice_short"), "red");
            await Pacing.Wait(1000);
        }
    }

    /// <summary>
    /// Pascal healing sequence with delays
    /// </summary>
    private async Task ShowHealingSequence()
    {
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("healer.give_gold", Manager));
        terminal.WriteLine(Loc.Get("healer.bed_nearby"));
        terminal.Write(Loc.Get("healer.fall_asleep"));

        for (int i = 0; i < 4; i++)
        {
            await Pacing.Wait(800);
            terminal.Write("...");
        }

        terminal.WriteLine("");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.wake_up1"), "gray");
        terminal.WriteLine(Loc.Get("healer.wake_up2"), "green");
        terminal.WriteLine(Loc.Get("healer.walk_out", Manager), "gray");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Remove cursed items
    /// </summary>
    private async Task RemoveCursedItem()
    {
        var player = GetCurrentPlayer();

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.check_equipment", Manager), "cyan");
        terminal.WriteLine("");

        // Check equipped items for curses using BOTH legacy and modern equipment systems
        var cursedItems = new List<(string Name, string SlotName, Action RemoveAction)>();

        // Check modern EquippedItems system first
        foreach (var slot in player.EquippedItems.Keys.ToList())
        {
            var equipment = player.GetEquipment(slot);
            if (equipment != null && equipment.IsCursed)
            {
                var capturedSlot = slot;
                var capturedEquipment = equipment;
                cursedItems.Add((equipment.Name, slot.ToString(), () =>
                {
                    // Remove from modern equipment system
                    player.EquippedItems.Remove(capturedSlot);
                    // Also clear the curse flags if applicable
                    if (capturedSlot == EquipmentSlot.MainHand)
                        player.WeaponCursed = false;
                    else if (capturedSlot == EquipmentSlot.Body)
                        player.ArmorCursed = false;
                    else if (capturedSlot == EquipmentSlot.OffHand)
                        player.ShieldCursed = false;
                    player.RecalculateStats();
                }));
            }
        }

        // Also check legacy weapon (RHand slot) if not already found
        if (player.RHand > 0 && player.WeaponCursed &&
            !cursedItems.Any(c => c.SlotName == EquipmentSlot.MainHand.ToString()))
        {
            cursedItems.Add((player.WeaponName ?? Loc.Get("base.item_type_weapon"), "weapon", () =>
            {
                player.RHand = 0;
                player.WeaponCursed = false;
                player.RecalculateStats();
            }));
        }
        // Check legacy armor (Body slot)
        if (player.Body > 0 && player.ArmorCursed &&
            !cursedItems.Any(c => c.SlotName == EquipmentSlot.Body.ToString()))
        {
            cursedItems.Add((player.ArmorName ?? Loc.Get("base.item_type_armor"), "armor", () =>
            {
                player.Body = 0;
                player.ArmorCursed = false;
                player.RecalculateStats();
            }));
        }
        // Check legacy shield (Shield slot)
        if (player.Shield > 0 && player.ShieldCursed &&
            !cursedItems.Any(c => c.SlotName == EquipmentSlot.OffHand.ToString()))
        {
            cursedItems.Add((Loc.Get("base.item_type_shield"), "shield", () =>
            {
                player.Shield = 0;
                player.ShieldCursed = false;
                player.RecalculateStats();
            }));
        }

        if (cursedItems.Count == 0)
        {
            terminal.WriteLine(Loc.Get("healer.equipment_alright"), "cyan");
            terminal.WriteLine(Loc.Get("healer.nods_approvingly", Manager), "gray");
            await terminal.PressAnyKey();
            return;
        }

        long cost = CalculateDiseaseCost(CursedItemBaseCost, player.Level);
        var (curseKingTax, curseCityTax, curseTotalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(cost);

        foreach (var item in cursedItems)
        {
            terminal.WriteLine(Loc.Get("shop.cursed_item_healer", ItemNames.Display(item.Name)), "red");
            terminal.WriteLine(Loc.Get("healer.curse_cost", $"{cost:N0}"), "cyan");
            terminal.WriteLine(Loc.Get("healer.curse_warning"), "yellow");
            terminal.WriteLine("");

            CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_curse_removal"), cost, healing: true);

            // v1.1.15: yesno-convert-a, strict (Y/N)
            if (await terminal.AskYesNoAsync(Loc.Get("healer.remove_curse_prompt")))
            {
                if (player.Gold < curseTotalWithTax)
                {
                    terminal.WriteLine(Loc.Get("healer.cant_afford"), "red");
                    continue;
                }

                player.Gold -= curseTotalWithTax;
                player.Statistics.RecordGoldSpent(curseTotalWithTax);
                CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);

                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("healer.strange_spells", Manager), "gray");
                await Pacing.Wait(500);
                terminal.Write("...", "gray");
                await Pacing.Wait(500);
                terminal.Write("...", "gray");
                await Pacing.Wait(500);
                terminal.WriteLine("...", "gray");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("healer.suddenly"), "bright_yellow");
                terminal.WriteLine(Loc.Get("healer.disintegrates", ItemNames.Display(item.Name)), "red");
                terminal.WriteLine("");
                terminal.WriteLine(Loc.Get("healer.smiles_pay1", Manager), "gray");
                terminal.WriteLine(Loc.Get("healer.smiles_pay2"), "gray");

                // Remove the cursed item
                item.RemoveAction();
            }
        }

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Display full player status
    /// </summary>
    private async Task DisplayPlayerStatus()
    {
        var player = GetCurrentPlayer();

        terminal.ClearScreen();
        WriteBoxHeader(Loc.Get("healer.health_status"), "cyan");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.WriteLine($"{Loc.Get("ui.name_label")}:  {player.Name2}");
        terminal.WriteLine($"{Loc.Get("status.class")}: {player.ClassName}  {Loc.Get("status.race")}: {GameConfig.GetLocalizedRaceName(player.Race)}");
        terminal.WriteLine($"{Loc.Get("ui.level")}: {player.Level}");
        terminal.WriteLine("");

        // HP Bar
        terminal.Write($"{Loc.Get("combat.bar_hp")}:    ");
        var hpPercent = (float)player.HP / player.MaxHP;
        if (hpPercent >= 0.7f) terminal.SetColor("green");
        else if (hpPercent >= 0.3f) terminal.SetColor("yellow");
        else terminal.SetColor("red");
        terminal.Write($"{player.HP}/{player.MaxHP}");
        terminal.SetColor("gray");
        terminal.WriteLine($"  ({hpPercent * 100:F0}%)");

        terminal.SetColor("yellow");
        terminal.WriteLine($"{Loc.Get("ui.gold")}:  {player.Gold:N0}");

        terminal.SetColor("green");
        terminal.WriteLine($"{Loc.Get("healer.healing_potions_label")}: {player.Healing}");
        terminal.WriteLine("");

        // Afflictions
        terminal.SetColor("magenta");
        terminal.WriteLine($"{Loc.Get("healer.affecting_diseases")}:");
        terminal.WriteLine("=-=-=-=-=-=-=-=-=-=");

        bool hasAffliction = false;

        if (player.Poisoned)
        {
            terminal.WriteLine(Loc.Get("healer.status_poisoned"), "red");
            hasAffliction = true;
        }
        if (player.Blind)
        {
            terminal.WriteLine(Loc.Get("healer.status_blindness"), "red");
            hasAffliction = true;
        }
        if (player.Plague)
        {
            terminal.WriteLine(Loc.Get("healer.status_plague"), "red");
            hasAffliction = true;
        }
        if (player.Smallpox)
        {
            terminal.WriteLine(Loc.Get("healer.status_smallpox"), "red");
            hasAffliction = true;
        }
        if (player.Measles)
        {
            terminal.WriteLine(Loc.Get("healer.status_measles"), "red");
            hasAffliction = true;
        }
        if (player.Leprosy)
        {
            terminal.WriteLine(Loc.Get("healer.status_leprosy"), "red");
            hasAffliction = true;
        }
        if (player.LoversBane)
        {
            terminal.WriteLine(Loc.Get("healer.status_lovers_bane"), "red");
            hasAffliction = true;
        }

        if (!hasAffliction)
        {
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("healer.not_infected"), "green");
            terminal.WriteLine(Loc.Get("healer.stay_healthy"), "green");
        }

        // Drug & addiction status
        terminal.WriteLine("");
        terminal.SetColor("magenta");
        terminal.WriteLine(Loc.Get("healer.drug_status"));
        terminal.WriteLine("=-=-=-=-=-=");

        if (player.OnDrugs && player.ActiveDrug != DrugType.None)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("healer.active_drug", player.ActiveDrug, player.DrugEffectDays));
        }
        else
        {
            terminal.SetColor("green");
            terminal.WriteLine(Loc.Get("healer.no_drug_effects"));
        }

        if (player.IsAddicted)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("healer.addicted_level", player.Addict));
            long rehabCost = RehabCost(player);
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("healer.rehab_available", $"{rehabCost:N0}"));
        }

        terminal.WriteLine("");
        terminal.WriteLine("");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// v1.1.15 talk therapy: restores Mental to the maximum, even above the addiction cap, and
    /// clears the Broken affliction, for MentalSystem.TherapyCost gold plus the healing tax, as the
    /// Healer's other services charge. Nothing to treat charges nothing; short of gold for the
    /// taxed total is refused before the confirm.
    /// </summary>
    private async Task TalkTherapy()
    {
        var player = GetCurrentPlayer();
        terminal.WriteLine("");

        if (!MentalSystem.NeedsTherapy(player))
        {
            var grief = GriefSystem.Instance.GetActiveGriefDetails();
            string line = grief.Count == 0 ? Loc.Get("healer.therapy_nothing", player.Name2, Manager)
                : grief.Count == 1 && !string.IsNullOrWhiteSpace(grief[0].name)
                    ? Loc.Get("healer.tales_missing", Manager, grief[0].name)
                    : Loc.Get("healer.tales_listen", Manager);
            UsurperRemake.UI.UIHelper.WriteRow(terminal, line, "cyan");
            await terminal.PressAnyKey();
            return;
        }

        long cost = MentalSystem.TherapyCost(player);
        cost = FaithPrice(cost);
        var (_, _, costWithTax) = CityControlSystem.CalculateHealingTaxedPrice(cost);
        WriteSectionHeader(Loc.Get("healer.therapy_title"), "bright_magenta");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.therapy_intro", Manager), "cyan");
        terminal.WriteLine(Loc.Get("healer.therapy_quote", player.Mental, GameConfig.MaxMentalStability, $"{costWithTax:N0}"), "white");
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_therapy"), cost, healing: true);
        terminal.WriteLine("");

        if (player.Gold < costWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.therapy_cant_afford", player.Name2), "red");
            await terminal.PressAnyKey();
            return;
        }

        if (!await terminal.AskYesNoAsync(Loc.Get("healer.therapy_confirm")))
        {
            terminal.WriteLine(Loc.Get("healer.door_open", player.Name2), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        player.Gold -= costWithTax;
        player.Statistics.RecordGoldSpent(costWithTax);
        CityControlSystem.Instance.ProcessSaleTax(cost, healing: true);
        bool wasBroken = player.MentalBroken;
        int mentalBefore = player.Mental;
        int restored = MentalSystem.RestoreFull(player);

        terminal.WriteLine("");
        if (StrangerEncounterSystem.Instance?.TakeMemoryChoice() == true && GriefSystem.Instance?.IsGrieving == true)
            terminal.WriteLine(Loc.Get("healer.therapy_memory", Manager), "gray");
        else
            terminal.WriteLine(Loc.Get("healer.therapy_session", Manager), "gray");
        MentalUi.ReportGain(terminal, player, mentalBefore, restored);
        if (wasBroken)
            terminal.WriteLine(Loc.Get("mental.broken_cleared"), "bright_green");
        terminal.WriteLine(Loc.Get("healer.cost_line", $"{costWithTax:N0}"), "yellow");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// v1.1.15 Willow Draught: one per purchase at MentalSystem.WillowDraughtPrice (two healing
    /// potions) with the healing tax, as BuyPotions charges; refused at GameConfig.MaxWillowDraughts.
    /// Drunk in the dungeon for +MentalWillowDraughtGain Mental.
    /// </summary>
    private async Task BuyWillowDraught()
    {
        var player = GetCurrentPlayer();
        terminal.WriteLine("");

        if (player.WillowDraughts >= GameConfig.MaxWillowDraughts)
        {
            terminal.WriteLine(Loc.Get("healer.willow_max", GameConfig.MaxWillowDraughts), "red");
            await terminal.PressAnyKey();
            return;
        }

        long price = MentalSystem.WillowDraughtPrice(player.Level);
        price = FaithPrice(price);
        var (_, _, priceWithTax) = CityControlSystem.CalculateHealingTaxedPrice(price);
        terminal.WriteLine(Loc.Get("healer.willow_desc", Manager, GameConfig.MentalWillowDraughtGain), "cyan");
        terminal.WriteLine(Loc.Get("healer.willow_price", $"{priceWithTax:N0}", player.WillowDraughts, GameConfig.MaxWillowDraughts), "gray");

        if (player.Gold < priceWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.willow_cant_afford"), "red");
            await terminal.PressAnyKey();
            return;
        }

        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_willow"), price, healing: true);

        if (!await terminal.AskYesNoAsync(Loc.Get("healer.willow_confirm")))
            return;

        player.Gold -= priceWithTax;
        player.Statistics.RecordPurchase(priceWithTax);
        CityControlSystem.Instance.ProcessSaleTax(price, healing: true);
        player.WillowDraughts++;

        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("healer.willow_bought", player.WillowDraughts, GameConfig.MaxWillowDraughts), "green");
        terminal.WriteLine(Loc.Get("healer.cost_line", $"{priceWithTax:N0}"), "yellow");
        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Addiction rehabilitation - cures addiction, clears tolerance, clears active drug
    /// </summary>
    private async Task CureAddiction()
    {
        var player = GetCurrentPlayer();

        terminal.WriteLine("");

        if (!player.IsAddicted && !player.OnDrugs)
        {
            terminal.WriteLine(Loc.Get("healer.no_dependency", player.Name2, Manager), "cyan");
            await terminal.PressAnyKey();
            return;
        }

        long baseCost = FaithPrice(GameConfig.RehabBaseCost);
        long addictionCost = FaithPrice(player.Addict * GameConfig.RehabPerAddictionCost);
        long totalCost = baseCost + addictionCost;
        var (_, _, totalWithTax) = CityControlSystem.CalculateHealingTaxedPrice(totalCost);

        WriteSectionHeader(Loc.Get("healer.rehab_program"), "bright_magenta");
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("healer.substance_taken_hold", player.Name2, Manager));
        terminal.WriteLine("");

        terminal.SetColor("white");
        if (player.OnDrugs)
            terminal.WriteLine($"  {Loc.Get("healer.active_drug_display", player.ActiveDrug, player.DrugEffectDays)}");
        if (player.IsAddicted)
            terminal.WriteLine($"  {Loc.Get("healer.addiction_level_display", player.Addict)}");
        if (player.DrugTolerance != null && player.DrugTolerance.Count > 0)
            terminal.WriteLine($"  {Loc.Get("healer.drug_tolerances", player.DrugTolerance.Count)}");
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("healer.treatment_cost_quote", $"{totalCost:N0}"));
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("healer.base_cost_label", $"{baseCost:N0}")}");
        if (addictionCost > 0)
            terminal.WriteLine($"  {Loc.Get("healer.surcharge", $"{addictionCost:N0}")}");
        terminal.WriteLine("");

        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("healer.treatment_will"));
        terminal.WriteLine($"  {Loc.Get("healer.will_purge")}");
        terminal.WriteLine($"  {Loc.Get("healer.will_cure")}");
        terminal.WriteLine($"  {Loc.Get("healer.will_reset")}");
        terminal.WriteLine("");

        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("healer.tax_rehab"), totalCost, healing: true);

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync(Loc.Get("healer.proceed_rehab")))
        {
            terminal.WriteLine(Loc.Get("healer.door_open", player.Name2), "cyan");
            await Pacing.Wait(1000);
            return;
        }

        if (player.Gold < totalWithTax)
        {
            terminal.WriteLine(Loc.Get("healer.cant_afford_treatment"), "red");
            terminal.WriteLine(Loc.Get("healer.find_gold"), "cyan");
            await terminal.PressAnyKey();
            return;
        }

        // Perform rehabilitation
        player.Gold -= totalWithTax;
        player.Statistics.RecordGoldSpent(totalWithTax);
        CityControlSystem.Instance.ProcessSaleTax(totalCost, healing: true);

        // Clear active drug (OnDrugs is computed from ActiveDrug != None)
        player.ActiveDrug = DrugType.None;
        player.DrugEffectDays = 0;
        // v1.1.15: rehab forgives the pending Mental crash and the tolerance count
        player.MentalDrugBoost = 0;
        player.MentalDrugUses = 0;

        // Cure addiction
        player.Addict = 0;

        // Clear tolerance
        if (player.DrugTolerance != null)
            player.DrugTolerance.Clear();

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("healer.private_room", Manager));
        await Pacing.Wait(1000);
        terminal.WriteLine(Loc.Get("healer.purifying_herbs"));
        await Pacing.Wait(1000);
        terminal.Write(Loc.Get("healer.treatment_begins"));
        for (int i = 0; i < 4; i++)
        {
            await Pacing.Wait(800);
            terminal.Write("...");
        }
        terminal.WriteLine("");
        terminal.WriteLine("");
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("healer.painful_treatment"));
        await Pacing.Wait(1000);
        terminal.WriteLine(Loc.Get("healer.body_cleansed"), "green");
        terminal.WriteLine(Loc.Get("healer.addiction_cured"), "green");
        terminal.WriteLine(Loc.Get("healer.tolerances_reset"), "green");
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("healer.free_chains", player.Name2));
        terminal.WriteLine(Loc.Get("healer.stay_clean", Manager), "gray");

        // v1.1.15: Addict is 0 above, so the addiction cap has lifted; rehab then eases the mind and clears a collapse
        bool wasBrokenBeforeRehab = player.MentalBroken;
        int mentalBeforeRehab = player.Mental;
        MentalUi.ReportGain(terminal, player, mentalBeforeRehab, MentalSystem.ApplyRehab(player));
        if (wasBrokenBeforeRehab)
            terminal.WriteLine(Loc.Get("mental.broken_cleared"), "bright_green");

        await terminal.PressAnyKey();
    }

    /// <summary>
    /// Phase 4: emit structured location state for the Electron graphical client.
    /// Same pattern as MainStreetLocation.EmitElectronEvents — emits location
    /// banner + player stats + menu items + NPC list. Click handlers route the
    /// hotkey via stdin to the same ProcessChoice logic the text path uses.
    /// </summary>
    private void EmitElectronEvents()
    {
        var player = GetCurrentPlayer();
        if (player == null) return;

        ElectronBridge.EmitLocation(
            name: Loc.Get("healer.header"),
            description: Loc.Get("healer.shopkeeper_mood", Manager),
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
            new() { Key = "H", Label = Loc.Get("healer.menu_heal_suffix").Trim(' ', '[', ']'), Category = "service", Icon = "heal" },
            new() { Key = "F", Label = Loc.Get("healer.menu_full_suffix").Trim(' ', '[', ']'), Category = "service", Icon = "heal-full" },
            new() { Key = "B", Label = Loc.Get("healer.buy_potions"), Category = "shop", Icon = "potion" },
            new() { Key = "M", Label = Loc.Get("healer.electron_mana_potions"), Category = "shop", Icon = "mana-potion" },
            new() { Key = "N", Label = Loc.Get("healer.buy_antidotes"), Category = "shop", Icon = "antidote" },
            new() { Key = "P", Label = Loc.Get("healer.electron_cure_poison"), Category = "service", Icon = "cure-poison" },
            new() { Key = "C", Label = Loc.Get("healer.cure_disease"), Category = "service", Icon = "cure-disease" },
            new() { Key = "D", Label = Loc.Get("magic_shop.electron_remove_curse"), Category = "service", Icon = "cure-curse" },
            new() { Key = "A", Label = Loc.Get("healer.electron_cure_addiction"), Category = "service", Icon = "cure-addiction" },
            new() { Key = "S", Label = Loc.Get("healer.electron_status"), Category = "info", Icon = "info" },
            new() { Key = "R", Label = Loc.Get("ui.return"), Category = "navigate", Icon = "back" },
        };
        ElectronBridge.EmitMenu(menu);

        // NPC presence — reuses BaseLocation's NPC scanning so co-presence
        // (other online players + town NPCs) shows up in the graphical view.
        EmitNPCsInLocationToElectron();
    }
}
