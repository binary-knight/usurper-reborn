using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.BBS;
using UsurperRemake;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// Armor Shop Location - Modern RPG slot-based armor system
/// Sells armor pieces for each body slot (Head, Body, Arms, Hands, Legs, Feet, Waist, Face, Cloak)
/// </summary>
public class ArmorShopLocation : BaseLocation
{
    private string shopkeeperName = "Reese";
    private EquipmentSlot? currentSlotCategory = null;
    private int currentPage = 0;
    private const int ItemsPerPage = 15;
    private List<int> pageStarts = new() { 0 };   // v1.2.5: the first item of each page of the list last shown

    // Armor slots sold in this shop (accessories are in the Magic Shop)
    private static readonly EquipmentSlot[] ArmorSlots = new[]
    {
        EquipmentSlot.Head,
        EquipmentSlot.Body,
        EquipmentSlot.Arms,
        EquipmentSlot.Hands,
        EquipmentSlot.Legs,
        EquipmentSlot.Feet,
        EquipmentSlot.Waist,
        EquipmentSlot.Face,
        EquipmentSlot.Cloak
    };

    public ArmorShopLocation() : base(
        GameLocation.ArmorShop,
        "Armor Shop",
        "You enter the armor shop and notice a strange but appealing smell."
    ) { }

    protected override void SetupLocation()
    {
        base.SetupLocation();
        shopkeeperName = "Reese";
    }
    protected override string[]? GetAmbientMessages() => new[]
    {
        Loc.Get("armor_shop.ambient_chainmail"),
        Loc.Get("armor_shop.ambient_leather"),
        Loc.Get("armor_shop.ambient_polish"),
        Loc.Get("armor_shop.ambient_hammer"),
        Loc.Get("armor_shop.ambient_stand"),
    };

    protected override void DisplayLocation()
    {
        if (IsScreenReader && currentPlayer != null && !currentPlayer.IsBarredFromArmorShop(GameEngine.Instance.SessionCurrentDay))
        {
            if (currentSlotCategory == null) { DisplayLocationSR(); return; }
        }

        if (IsBBSSession && currentPlayer != null && !currentPlayer.IsBarredFromArmorShop(GameEngine.Instance.SessionCurrentDay))
        {
            if (currentSlotCategory == null) { DisplayLocationBBS(); return; }
        }

        terminal.ClearScreen();

        if (currentPlayer == null) return;

        // Check if player has been kicked out for bad haggling
        if (currentPlayer.IsBarredFromArmorShop(GameEngine.Instance.SessionCurrentDay))
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_1"));
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_2"));
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_3"));
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_return"), "yellow");
            return;
        }

        // Phase 4: Electron mode emits Armor Shop top-level slot picker.
        // Sub-screens (per-slot browse list, buy, sell, auto-buy wizard) still
        // text-mode. Pattern B for entry only.
        if (GameConfig.ElectronMode && currentSlotCategory == null)
        {
            EmitElectronEvents();
            return;
        }

        WriteBoxHeader(Loc.Get("armor_shop.header"), "bright_cyan");
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("armor_shop.run_by", shopkeeperName));
        terminal.WriteLine("");

        ShowNPCsInLocation();

        if (currentSlotCategory.HasValue)
        {
            // Show items for the selected slot
            ShowSlotItems(currentSlotCategory.Value);
        }
        else
        {
            // Show main menu with slot categories
            ShowMainMenu();
        }
    }

    private void ShowMainMenu()
    {
        ShowShopkeeperMood(shopkeeperName,
            Loc.Get("armor_shop.shopkeeper_greeting", shopkeeperName));
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.Write(Loc.Get("armor_shop.you_have"));
        terminal.SetColor("yellow");
        terminal.Write(FormatNumber(currentPlayer.Gold));
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("armor_shop.gold_crowns"));

        // Show alignment price modifier
        var alignmentModifier = AlignmentSystem.Instance.GetPriceModifier(currentPlayer, isShadyShop: false);
        if (alignmentModifier != 1.0f)
        {
            var (alignText, alignColor) = AlignmentSystem.Instance.GetAlignmentDisplay(currentPlayer);
            terminal.SetColor(alignColor);
            if (alignmentModifier < 1.0f)
                terminal.WriteLine(Loc.Get("armor_shop.align_discount", alignText, (int)((1.0f - alignmentModifier) * 100)));
            else
                terminal.WriteLine(Loc.Get("armor_shop.align_markup", alignText, (int)((alignmentModifier - 1.0f) * 100)));
        }

        // Show world event price modifier
        var worldEventModifier = WorldEventSystem.Instance.GlobalPriceModifier;
        if (Math.Abs(worldEventModifier - 1.0f) > 0.01f)
        {
            if (worldEventModifier < 1.0f)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("armor_shop.world_discount", (int)((1.0f - worldEventModifier) * 100)));
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(Loc.Get("armor_shop.world_markup", (int)((worldEventModifier - 1.0f) * 100)));
            }
        }
        terminal.WriteLine("");

        // Show current equipment summary
        ShowEquippedArmor();
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("shop.select_category"));
        terminal.WriteLine("");

        int num = 1;
        foreach (var slot in ArmorSlots)
        {
            var currentItem = currentPlayer.GetEquipment(slot);
            if (IsScreenReader)
            {
                string slotLabel = currentItem != null
                    ? $"{slot.GetDisplayName()} - {ItemNames.Display(currentItem)} {Loc.Get("armor_shop.ac_tag", currentItem.ArmorClass)}"
                    : $"{slot.GetDisplayName()} - {Loc.Get("shop.empty")}";
                WriteSRMenuOption($"{num}", slotLabel);
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.Write("[");
                terminal.SetColor("bright_yellow");
                terminal.Write($"{num}");
                terminal.SetColor("darkgray");
                terminal.Write("] ");
                terminal.SetColor("white");
                terminal.Write($"{slot.GetDisplayName().PadRight(12)}");

                if (currentItem != null)
                {
                    terminal.SetColor("gray");
                    terminal.Write(" - ");
                    terminal.SetColor("bright_cyan");
                    terminal.Write($"{ItemNames.Display(currentItem)}");
                    terminal.SetColor("gray");
                    terminal.Write(" " + Loc.Get("armor_shop.ac_tag", currentItem.ArmorClass));
                }
                else
                {
                    terminal.SetColor("darkgray");
                    terminal.Write($" - {Loc.Get("shop.empty")}");
                }
                terminal.WriteLine("");
            }
            num++;
        }

        terminal.WriteLine("");

        WriteSRMenuOption("S", Loc.Get("armor_shop.sell"));
        WriteSRMenuOption("A", Loc.Get("armor_shop.auto_buy"));

        terminal.WriteLine("");
        WriteSRMenuOption("R", Loc.Get("shop.return"));
        terminal.WriteLine("");

        ShowStatusLine();

        // Show first shop hint for new players
        HintSystem.Instance.TryShowHint(HintSystem.HINT_FIRST_SHOP, terminal, currentPlayer.HintsShown);
    }

    private void DisplayLocationSR()
    {
        terminal.ClearScreen();
        terminal.WriteLine(Loc.Get("armor_shop.header"));
        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.WriteLine($"{Loc.Get("armor_shop.run_by", shopkeeperName)} {Loc.Get("shop.you_have", FormatNumber(currentPlayer.Gold))}");

        // Total AC summary
        long totalAC = 0;
        foreach (var slot in ArmorSlots)
        {
            var item = currentPlayer.GetEquipment(slot);
            if (item != null) totalAC += item.ArmorClass;
        }
        terminal.WriteLine(Loc.Get("armor_shop.total_ac", totalAC.ToString()));
        terminal.WriteLine("");

        ShowNPCsInLocation();

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("armor_shop.armor_slots"));
        int num = 1;
        foreach (var slot in ArmorSlots)
        {
            var currentItem = currentPlayer.GetEquipment(slot);
            string slotLabel = currentItem != null
                ? $"{slot.GetDisplayName()} - {ItemNames.Display(currentItem)} {Loc.Get("armor_shop.ac_tag", currentItem.ArmorClass)}"
                : $"{slot.GetDisplayName()} - {Loc.Get("shop.empty")}";
            WriteSRMenuOption($"{num}", slotLabel);
            num++;
        }
        terminal.WriteLine("");
        WriteSRMenuOption("S", Loc.Get("armor_shop.sell"));
        WriteSRMenuOption("A", Loc.Get("armor_shop.auto_buy"));
        terminal.WriteLine("");
        WriteSRMenuOption("R", Loc.Get("shop.return"));
        terminal.WriteLine("");
        ShowStatusLine();
    }

    /// <summary>
    /// Compact BBS display for 80x25 terminals (main menu only).
    /// </summary>
    private void DisplayLocationBBS()
    {
        terminal.ClearScreen();

        // Header
        ShowBBSHeader(Loc.Get("armor_shop.header"));

        // 1-line description + gold
        terminal.SetColor("gray");
        terminal.Write($" {Loc.Get("armor_shop.run_by", shopkeeperName)} {Loc.Get("armor_shop.you_have")}");
        terminal.SetColor("yellow");
        terminal.Write(FormatNumber(currentPlayer.Gold));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("armor_shop.gold_suffix"));

        // Total AC summary
        long totalAC = 0;
        foreach (var slot in ArmorSlots)
        {
            var item = currentPlayer.GetEquipment(slot);
            if (item != null) totalAC += item.ArmorClass;
        }
        terminal.SetColor("gray");
        terminal.Write($" {Loc.Get("armor_shop.total_ac_label")} ");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine($"{totalAC}");

        // NPCs
        ShowBBSNPCs();
        terminal.WriteLine("");

        // Slot categories in compact rows (9 armor slots)
        terminal.SetColor("cyan");
        terminal.WriteLine($" {Loc.Get("armor_shop.armor_slots")}");
        ShowBBSMenuRow(("1", "bright_yellow", Loc.Get("ui.head")), ("2", "bright_yellow", Loc.Get("ui.body")), ("3", "bright_yellow", Loc.Get("ui.arms")), ("4", "bright_yellow", Loc.Get("ui.hands")));
        ShowBBSMenuRow(("5", "bright_yellow", Loc.Get("ui.legs")), ("6", "bright_yellow", Loc.Get("ui.feet")), ("7", "bright_yellow", Loc.Get("ui.waist")), ("8", "bright_yellow", Loc.Get("ui.face")));
        ShowBBSMenuRow(("9", "bright_yellow", Loc.Get("ui.cloak")));

        // Actions
        ShowBBSMenuRow(("S", "bright_green", Loc.Get("armor_shop.bbs_sell")), ("A", "bright_magenta", Loc.Get("armor_shop.bbs_auto_buy")), ("R", "bright_red", Loc.Get("armor_shop.bbs_return")));

        // Footer
        ShowBBSFooter();
    }

    private void ShowEquippedArmor()
    {
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("armor_shop.current_armor"));

        long totalAC = 0;
        foreach (var slot in ArmorSlots)
        {
            var item = currentPlayer.GetEquipment(slot);
            if (item != null)
            {
                totalAC += item.ArmorClass;
            }
        }

        terminal.SetColor("white");
        terminal.Write($"{Loc.Get("armor_shop.total_ac_label")} ");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine($"{totalAC}");
    }

    /// <summary>
    /// Get filtered shop armor for a slot, scoped to player level
    /// </summary>
    private List<Equipment> GetShopArmorForSlot(EquipmentSlot slot)
    {
        var items = EquipmentDatabase.GetShopArmor(slot);
        // Show all items — players can buy for inventory to equip on NPCs/companions
        return items;
    }

    private void ShowSlotItems(EquipmentSlot slot)
    {
        var items = GetShopArmorForSlot(slot);

        var currentItem = currentPlayer.GetEquipment(slot);

        WriteSectionHeader(Loc.Get("armor_shop.slot_armor", slot.GetDisplayName()), "bright_yellow");
        terminal.WriteLine("");

        if (currentItem != null)
        {
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("armor_shop.currently_equipped"));
            terminal.SetColor("bright_white");
            terminal.Write($"{ItemNames.Display(currentItem)}");
            terminal.SetColor("gray");
            terminal.WriteLine($" ({Loc.Get("ui.stat_ac")}: {currentItem.ArmorClass}, {Loc.Get("armor_shop.value_label")}: {FormatNumber(currentItem.Value)})");
            terminal.WriteLine("");
        }

        // Paginate items
        // v1.2.5: compact columns, one space apart, each as wide as its widest value or header word; a row
        // whose tail does not fit 79 wraps it under the bonus column, and a BBS page holds what fits 24 lines
        int valueWidth = Math.Max(7, items.Select(i => FormatNumber(ShopPricing.Total(currentPlayer, i.Value, weaponShop: false)).Length).DefaultIfEmpty(0).Max());
        var cols = UsurperRemake.UI.ShopColumns.From(Loc.Get("armor_shop.item_header"), 3, 4, valueWidth);
        pageStarts = PageStarts(items.Select(i => UsurperRemake.UI.UIHelper.TailRows(cols.BonusColumn, cols.BonusColumn,
            RowTail(i, currentItem, true, true)).Count).ToList(), ItemsPerPage, ShopLineBudget(terminal));
        currentPage = Math.Clamp(currentPage, 0, pageStarts.Count - 1);
        int startIndex = pageStarts[currentPage];
        var pageItems = items.Skip(startIndex).Take(PageEnd(currentPage, items.Count) - startIndex).ToList();
        int totalPages = pageStarts.Count;

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("armor_shop.page_info", currentPage + 1, totalPages, items.Count));
        terminal.WriteLine("");

        terminal.SetColor("bright_blue");
        terminal.WriteLine(cols.Header);
        WriteDivider(63);

        int num = 1;
        foreach (var item in pageItems)
        {
            long price = ShopPricing.Total(currentPlayer, item.Value, weaponShop: false);   // what the counter asks, tax included
            bool canAfford = currentPlayer.Gold >= price;
            bool meetsLevel = currentPlayer.Level >= item.MinLevel;
            bool meetsClass = MeetsClass(currentPlayer.Class, item);
            bool canBuy = canAfford && meetsLevel && meetsClass;

            terminal.SetColor(canBuy ? "bright_cyan" : "darkgray");
            terminal.Write($"{num,3}. ");

            terminal.SetColor(canBuy ? "white" : "darkgray");
            terminal.Write(ItemNames.Column(item, 26));

            // Level requirement
            if (item.MinLevel > 1)
            {
                terminal.SetColor(!meetsLevel ? "red" : (canBuy ? "bright_cyan" : "darkgray"));
                terminal.Write(cols.Cell(0, $"{item.MinLevel}"));
            }
            else
            {
                terminal.SetColor(canBuy ? "bright_cyan" : "darkgray");
                terminal.Write(cols.Cell(0, "--"));
            }

            terminal.SetColor(canBuy ? "bright_cyan" : "darkgray");
            terminal.Write(cols.Cell(1, $"{item.ArmorClass}"));

            terminal.SetColor(canBuy ? "yellow" : "darkgray");
            terminal.Write(cols.Cell(2, FormatNumber(price)));

            // bonus stats, class restriction, weight class and the upgrade mark, wrapped under the bonus column
            UsurperRemake.UI.UIHelper.WriteTail(terminal, cols.BonusColumn, RowTail(item, currentItem, canBuy, meetsClass));
            terminal.WriteLine("");
            num++;
        }

        terminal.WriteLine("");

        // Navigation
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("#");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("armor_shop.buy_item"));

        if (currentPage > 0)
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("P");
            terminal.SetColor("darkgray");
            terminal.Write($"] {Loc.Get("armor_shop.previous")}   ");
        }

        if (currentPage < totalPages - 1)
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("N");
            terminal.SetColor("darkgray");
            terminal.Write($"] {Loc.Get("armor_shop.next")}   ");
        }

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("B");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("armor_shop.back"));
        terminal.WriteLine("");
    }

    /// <summary>v1.2.5: the first item after page p (pageStarts from the last list shown).</summary>
    private int PageEnd(int p, int count) => p + 1 < pageStarts.Count ? pageStarts[p + 1] : count;

    /// <summary>v1.2.5: a list row's tail: bonuses, class tag, weight tag and the upgrade mark, each in its colour.</summary>
    private (string? Color, string Text)[] RowTail(Equipment item, Equipment? currentItem, bool canBuy, bool meetsClass)
    {
        bool isUpgrade = currentItem == null || item.ArmorClass > currentItem.ArmorClass;
        var tail = new List<(string? Color, string Text)>();
        var bonuses = GetBonusDescription(item);
        if (!string.IsNullOrEmpty(bonuses)) tail.Add((canBuy ? "green" : "darkgray", bonuses));
        var classTag = GetClassTag(item);
        if (!string.IsNullOrEmpty(classTag)) tail.Add((!meetsClass ? "red" : "gray", $" [{classTag}]"));
        if (item.WeightClass != ArmorWeightClass.None)
            tail.Add((canBuy ? item.WeightClass.GetWeightColor() : "darkgray", $" [{item.WeightClass.ShortTag()}]"));
        if (isUpgrade && canBuy) tail.Add(("bright_green", " ↑"));
        else if (!isUpgrade && currentItem != null) tail.Add(("red", " ↓"));
        return tail.ToArray();
    }

    private string GetBonusDescription(Equipment item)
    {
        var bonuses = new List<string>();

        if (item.StrengthBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_str")}+{item.StrengthBonus}");
        if (item.DexterityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_dex")}+{item.DexterityBonus}");
        if (item.IntelligenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_int")}+{item.IntelligenceBonus}");
        if (item.WisdomBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_wis")}+{item.WisdomBonus}");
        if (item.ConstitutionBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_con")}+{item.ConstitutionBonus}");
        if (item.CharismaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_cha")}+{item.CharismaBonus}");
        if (item.DefenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_def")}+{item.DefenceBonus}");
        if (item.AgilityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_agi")}+{item.AgilityBonus}");
        if (item.MaxHPBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_hp")}+{item.MaxHPBonus}");
        if (item.MaxManaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_mp")}+{item.MaxManaBonus}");
        if (item.StaminaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_sta")}+{item.StaminaBonus}");
        if (item.CriticalChanceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_crit")}+{item.CriticalChanceBonus}%");
        if (item.MagicResistance != 0) bonuses.Add($"{Loc.Get("ui.stat_mr")}+{item.MagicResistance}%");

        // v0.62.1 (player report): sort alphabetically so the WeaponShop, ArmorShop,
        // and combat-loot comparison all show stat bonuses in the same predictable order.
        bonuses.Sort(System.StringComparer.Ordinal);
        return string.Join(" ", bonuses);
    }

    // v1.2.5: the class tag is shown through keys (ClassRestrictionTag); the restriction itself stays the enum list
    private static string GetClassTag(Equipment item) => ClassRestrictionTag(item);

    /// <summary>1.3.1: the class mark of a shop row: the item's class list admits the class. Only the five
    /// prestige classes pass every list (GameConfig.IsPrestigeClass); the Mystic Shaman, the last class value,
    /// follows the lists.</summary>
    internal static bool MeetsClass(CharacterClass characterClass, Equipment item) =>
        GameConfig.IsPrestigeClass(characterClass) || item.ClassRestrictions == null
        || item.ClassRestrictions.Count == 0 || item.ClassRestrictions.Contains(characterClass);

    protected override async Task<bool> ProcessChoice(string choice)
    {
        // Handle global quick commands first
        var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
        if (handled) return shouldExit;

        if (currentPlayer == null) return true;

        if (currentPlayer.IsBarredFromArmorShop(GameEngine.Instance.SessionCurrentDay))
        {
            await NavigateToLocation(GameLocation.MainStreet);
            return true;
        }

        var upperChoice = choice.ToUpper().Trim();

        // In slot view
        if (currentSlotCategory.HasValue)
        {
            return await ProcessSlotChoice(upperChoice);
        }

        // In main menu
        switch (upperChoice)
        {
            case "R":
                await NavigateToLocation(GameLocation.MainStreet);
                return true;

            case "S":
                await SellArmor();
                return false;

            case "A":
                await AutoBuyBestArmor();
                return false;

            case "?":
                DisplayLocation();
                return false;

            default:
                // Try to parse as slot number
                if (int.TryParse(upperChoice, out int slotNum) && slotNum >= 1 && slotNum <= ArmorSlots.Length)
                {
                    currentSlotCategory = ArmorSlots[slotNum - 1];
                    currentPage = 0;
                    RequestRedisplay();
                    return false;
                }

                terminal.WriteLine(Loc.Get("ui.invalid_selection"), "red");
                await Pacing.Wait(1000);
                return false;
        }
    }

    private async Task<bool> ProcessSlotChoice(string choice)
    {
        switch (choice)
        {
            case "R":
                await NavigateToLocation(GameLocation.MainStreet);
                return true;

            case "X":
            case "B":
            case "Q": // v0.64.2: Q backs out one level everywhere (key-consistency feedback)
                currentSlotCategory = null;
                currentPage = 0;
                RequestRedisplay();
                return false;

            case "P":
                if (currentPage > 0) currentPage--;
                RequestRedisplay();
                return false;

            case "N":
                if (currentSlotCategory.HasValue)
                {
                    if (currentPage < pageStarts.Count - 1) currentPage++;
                }
                RequestRedisplay();
                return false;

            default:
                // Try to parse as item number
                if (currentSlotCategory.HasValue && int.TryParse(choice, out int itemNum) && itemNum >= 1)
                {
                    await BuyItem(currentSlotCategory.Value, itemNum);
                    RequestRedisplay();
                }
                return false;
        }
    }

    private async Task BuyItem(EquipmentSlot slot, int itemIndex)
    {
        var items = GetShopArmorForSlot(slot);

        int pageStart = currentPage < pageStarts.Count ? pageStarts[currentPage] : currentPage * ItemsPerPage;
        int actualIndex = pageStart + itemIndex - 1;
        if (actualIndex < 0 || actualIndex >= items.Count)
        {
            terminal.WriteLine(Loc.Get("ui.invalid_selection"), "red");
            await Pacing.Wait(1000);
            return;
        }

        var item = items[actualIndex];

        // 1.3.10 (D2): the one shop price (alignment, world event, city, faction, boon, difficulty)
        var alignmentModifier = AlignmentSystem.Instance.GetPriceModifier(currentPlayer, isShadyShop: false);
        var worldEventModifier = WorldEventSystem.Instance.GlobalPriceModifier;
        var totalModifier = alignmentModifier * worldEventModifier;
        long adjustedPrice = ShopPricing.Price(currentPlayer, item.Value, weaponShop: false);

        // Calculate total with tax
        var (armorKingTax, armorCityTax, armorTotalWithTax) = CityControlSystem.CalculateTaxedPrice(adjustedPrice);

        // v1.2 (design item C): a player who can afford only a haggled price may still try;
        // the real check runs after negotiation.
        bool mayHaggle = HagglingEngine.CanHaggle(currentPlayer, HagglingEngine.ShopType.Armor);
        long bestCaseTotal = mayHaggle ? CityControlSystem.CalculateTaxedPrice(adjustedPrice - adjustedPrice / 5).Item3 : armorTotalWithTax;
        if (currentPlayer.Gold < bestCaseTotal)
        {
            terminal.WriteLine("");
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("shop.insufficient_gold", FormatNumber(armorTotalWithTax), FormatNumber(currentPlayer.Gold)));
            await Pause();
            return;
        }

        // Check if player can personally equip this item
        bool canEquipPersonally = true;
        string cantEquipReason = "";

        if (!MeetsClass(currentPlayer.Class, item))
        {
            canEquipPersonally = false;
            cantEquipReason = Loc.Get("armor_shop.class_restriction", GetClassTag(item));
        }
        else if (item.RequiresGood && currentPlayer.Chivalry <= currentPlayer.Darkness)
        {
            canEquipPersonally = false;
            cantEquipReason = Loc.Get("ui.requires_good");
        }
        else if (item.RequiresEvil && currentPlayer.Darkness <= currentPlayer.Chivalry)
        {
            canEquipPersonally = false;
            cantEquipReason = Loc.Get("ui.requires_evil");
        }
        else if (currentPlayer.Level < item.MinLevel)
        {
            canEquipPersonally = false;
            cantEquipReason = Loc.Get("armor_shop.requires_level", item.MinLevel, currentPlayer.Level);
        }

        if (!canEquipPersonally)
        {
            terminal.WriteLine("");
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("armor_shop.warning_cant_equip", cantEquipReason));
            terminal.WriteLine(Loc.Get("shop.item_to_inventory"));
        }

        // Show tax breakdown
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, ItemNames.Display(item), adjustedPrice);

        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("armor_shop.buy_prompt_name", ItemNames.Display(item)));
        terminal.SetColor("yellow");
        terminal.Write(FormatNumber(armorTotalWithTax));
        terminal.SetColor("white");
        if (armorKingTax > 0 || armorCityTax > 0)
        {
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("armor_shop.incl_tax"));
            terminal.SetColor("white");
        }
        else if (Math.Abs(totalModifier - 1.0f) > 0.01f)
        {
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("armor_shop.was_price", FormatNumber(item.Value)));
            terminal.SetColor("white");
        }
        terminal.WriteLine("");

        // v1.2 (design item C): [H]aggle over the pre-tax price; tax is recomputed on the agreed amount
        while (true)
        {
            int attemptsLeft = HagglingEngine.GetHagglingAttemptsLeft(currentPlayer, HagglingEngine.ShopType.Armor);
            terminal.SetColor("white");
            terminal.Write(attemptsLeft > 0
                ? Loc.Get("shop.buy_prompt_haggle", FormatNumber(armorTotalWithTax), attemptsLeft)
                : Loc.Get("shop.buy_prompt_no_haggle", FormatNumber(armorTotalWithTax)));
            var confirm = (await terminal.GetInput("")).Trim().ToUpperInvariant();
            if (confirm == "H")
            {
                var haggle = await HagglingEngine.Haggle(currentPlayer, HagglingEngine.ShopType.Armor, adjustedPrice, shopkeeperName, terminal);
                if (haggle.Kicked)
                {
                    currentPlayer.ArmorShopBarredUntilDay = GameEngine.Instance.SessionCurrentDay + 1;
                    await NavigateToLocation(GameLocation.MainStreet);
                    return;
                }
                if (haggle.Price < adjustedPrice)
                {
                    adjustedPrice = haggle.Price;
                    (armorKingTax, armorCityTax, armorTotalWithTax) = CityControlSystem.CalculateTaxedPrice(adjustedPrice);
                    terminal.WriteLine(Loc.Get("shop.haggle_price_agreed", FormatNumber(adjustedPrice), FormatNumber(armorKingTax + armorCityTax)), "bright_green");
                }
                continue;
            }
            if (!GameConfig.IsAffirmative(confirm)) // v1.1.15: yesno-exempt: three-way haggle menu (H/Y/N), not a plain yes/no
            {
                return;
            }
            break;
        }

        if (currentPlayer.Gold < armorTotalWithTax)
        {
            terminal.WriteLine("");
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("shop.insufficient_gold", FormatNumber(armorTotalWithTax), FormatNumber(currentPlayer.Gold)));
            await Pause();
            return;
        }

        // 1.3.22: the equip question comes before payment, and the gold is taken only once what the purchase puts in
        // the pack is known to fit. A player with room ends each flow as before.
        bool toPack = !canEquipPersonally || currentPlayer.AutoEquipDisabled;
        bool askedToPack = false;
        if (!toPack)
        {
            // Ask whether to equip or send to inventory
            terminal.WriteLine("");
            terminal.SetColor("cyan");
            var equipChoice = await terminal.GetInput(Loc.Get("armor_shop.equip_or_inventory"));
            if (equipChoice.Trim().ToUpper().StartsWith("I")) toPack = askedToPack = true;
        }

        string refusal = "";
        if (toPack)
            currentPlayer.HasPackRoom(1, out refusal);
        else if (!currentPlayer.CanEquipIntoPack(item, null, out string why, out bool noRoom))
        {
            // what comes off does not fit; a failure for another reason keeps the old fallback to the pack when it has room
            if (noRoom || !currentPlayer.HasPackRoom(1, out _)) refusal = why;
        }
        if (refusal.Length > 0)
        {
            terminal.WriteLine("");
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, refusal);
            await Pause();
            return;
        }

        // Process purchase (total includes tax)
        currentPlayer.Gold -= armorTotalWithTax;
        currentPlayer.Statistics.RecordPurchase(armorTotalWithTax);
        AchievementSystem.CheckAchievements(currentPlayer); // v0.61.3: immediate achievement check

        // Show tax hint on first purchase
        HintSystem.Instance.TryShowHint(HintSystem.HINT_FIRST_PURCHASE_TAX, terminal, currentPlayer.HintsShown);

        // Process city tax share from this sale
        CityControlSystem.Instance.ProcessSaleTax(adjustedPrice);
        SmugglersCache.Spend(currentPlayer);   // 1.3.10 (P6)

        if (toPack)
        {
            // [I]nventory, or a piece the player cannot equip: to the pack for companions/NPCs
            var invItem = currentPlayer.ConvertEquipmentToLegacyItem(item);
            currentPlayer.Inventory.Add(invItem);
            terminal.SetColor("bright_green");
            if (!askedToPack) terminal.WriteLine("");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("shop.purchased_inventory", ItemNames.Display(item)));
        }
        else if (currentPlayer.EquipItem(item, out string message))
        {
            // Equip the item (will auto-unequip old item)
            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("shop.purchased_equipped", ItemNames.Display(item)));
            terminal.SetColor("gray");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, message);

            // Recalculate combat stats
            currentPlayer.RecalculateStats();
        }
        else if (currentPlayer.HasPackRoom(1, out string lateMsg))
        {
            // Equip failed: add to inventory instead
            var invItem = currentPlayer.ConvertEquipmentToLegacyItem(item);
            currentPlayer.Inventory.Add(invItem);
            terminal.SetColor("yellow");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("armor_shop.couldnt_equip", ItemNames.Display(item)));
        }
        else
        {
            // 1.3.22: a late equip failure with no room: the gold goes back and nothing is added.
            // It cannot be reached: EquipItemCore fails only in TryPlanEquip, which CanEquipIntoPack already ran before payment
            // with the same item and slot, and nothing in between (synchronous, no await) changes what TryPlanEquip reads.
            // It gives back the gold only; the purchase record, the sale tax and the Smugglers' Cache spend are not undone.
            currentPlayer.Gold += armorTotalWithTax;
            terminal.SetColor("red");
            terminal.WriteLine("");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, string.IsNullOrEmpty(message) ? lateMsg : message);
            await Pause();
            return;
        }

        QuestSystem.OnEquipmentPurchased(currentPlayer, item);

        // Auto-save after purchase
        await SaveSystem.Instance.AutoSave(currentPlayer);

        await Pause();
    }

    private async Task SellArmor()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("armor_shop.sell_armor"), "bright_yellow");
        terminal.WriteLine("");

        // Get Shadows faction fence bonus modifier (1.0 normal, 1.2 with Shadows)
        var fenceModifier = FactionSystem.Instance.GetFencePriceModifier();
        bool hasFenceBonus = fenceModifier > 1.0f;

        if (hasFenceBonus)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(Loc.Get("armor_shop.shadows_bonus"));
            terminal.WriteLine("");
        }

        // Track all sellable items - equipped and inventory
        var sellableItems = new List<(bool isEquipped, EquipmentSlot? slot, int? invIndex, string name, long value, bool isCursed)>();
        int num = 1;

        // Show equipped armor first
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("armor_shop.equipped_header"));

        foreach (var slot in ArmorSlots)
        {
            var item = currentPlayer.GetEquipment(slot);
            if (item != null)
            {
                sellableItems.Add((true, slot, null, ItemNames.Display(item), item.Value, item.IsCursed));
                long sellPrice = (long)((item.Value / 2) * fenceModifier);

                terminal.SetColor("bright_cyan");
                terminal.Write($"{num}. ");
                terminal.SetColor("white");
                terminal.Write($"{slot.GetDisplayName()}: {ItemNames.Display(item)}");
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("armor_shop.sell_for_gold", FormatNumber(sellPrice)));
                num++;
            }
        }

        // Show inventory armor items
        // Armor types: Head, Body, Arms, Hands, Legs, Feet, Waist, Face, Neck, Abody (cloak)
        var armorObjTypes = new[] { ObjType.Head, ObjType.Body, ObjType.Arms, ObjType.Hands,
                                     ObjType.Legs, ObjType.Feet, ObjType.Waist, ObjType.Face,
                                     ObjType.Neck, ObjType.Abody };

        var inventoryArmor = currentPlayer.Inventory?
            .Select((item, index) => (item, index))
            .Where(x => armorObjTypes.Contains(x.item.Type))
            .ToList() ?? new List<(Item item, int index)>();

        if (inventoryArmor.Count > 0)
        {
            terminal.WriteLine("");
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("armor_shop.inventory_header"));

            foreach (var (item, invIndex) in inventoryArmor)
            {
                if (!item.IsIdentified || item.IsCursed) continue; // v1.1.1: [A] sells only these; the list used to show more than it sold
                sellableItems.Add((false, null, invIndex, ItemNames.Display(item), item.Value, item.IsCursed));
                long displayPrice = (long)((item.Value / 2) * fenceModifier);
                terminal.SetColor("bright_cyan");
                terminal.Write($"{num}. ");
                terminal.SetColor("white");
                terminal.Write($"{ItemNames.Display(item)}");
                terminal.Write(" " + Loc.Get("armor_shop.ac_tag", item.Armor));
                terminal.SetColor("yellow");
                terminal.WriteLine(Loc.Get("armor_shop.sell_for_gold", FormatNumber(displayPrice)));
                num++;
            }
        }

        if (sellableItems.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("ui.no_armor_to_sell"));
            await Pause();
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("armor_shop.sell_prompt"));

        var input = (await terminal.GetInput("")).Trim().ToUpper();

        if (input == "A")
        {
            var armorTypes = new[] { ObjType.Body, ObjType.Head, ObjType.Arms, ObjType.Hands,
                ObjType.Legs, ObjType.Feet, ObjType.Waist, ObjType.Face, ObjType.Abody };
            var sellable = currentPlayer.Inventory
                .Where(i => i.IsIdentified && !i.IsCursed && armorTypes.Contains(i.Type))
                .ToList();

            if (sellable.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("armor_shop.no_sellable_armor"));
                await Pause();
                return;
            }

            long totalGold = sellable.Sum(i => (long)((i.Value / 2) * fenceModifier));
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("armor_shop.bulk_sell_confirm", sellable.Count, FormatNumber(totalGold)));
            if (await terminal.AskYesNoAsync(""))
            {
                foreach (var item in sellable)
                    currentPlayer.Inventory.Remove(item);
                currentPlayer.Gold += totalGold;
                currentPlayer.Statistics.RecordSale(totalGold, sellable.Count);
                DebugLogger.Instance.LogInfo("GOLD", $"SHOP SELL: {currentPlayer.DisplayName} sold {sellable.Count} armor for {totalGold:N0}g (gold now {currentPlayer.Gold:N0})");
                currentPlayer.RecalculateStats();

                terminal.SetColor("bright_green");
                terminal.WriteLine("");
                terminal.WriteLine(sellable.Count > 1 ? Loc.Get("shop.sold_bulk", sellable.Count, FormatNumber(totalGold)) : Loc.Get("shop.sold_bulk_one", sellable.Count, FormatNumber(totalGold)));
            }
            await Pause();
            return;
        }

        if (input == "F")
        {
            // Filtered sell - sell armor matching player-chosen criteria
            var armorFilterTypes = new[] { ObjType.Body, ObjType.Head, ObjType.Arms, ObjType.Hands,
                ObjType.Legs, ObjType.Feet, ObjType.Waist, ObjType.Face, ObjType.Abody };
            await FilteredSellFromBackpack(armorFilterTypes, fenceModifier);
            return;
        }

        if (!int.TryParse(input, out int sellChoice) || sellChoice < 1 || sellChoice > sellableItems.Count)
        {
            return;
        }

        var selected = sellableItems[sellChoice - 1];
        long price = (long)((selected.value / 2) * fenceModifier);

        // Check if cursed
        if (selected.isCursed)
        {
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("shop.cursed_cannot_sell", selected.name));
            await Pause();
            return;
        }

        terminal.SetColor("white");
        terminal.Write(Loc.Get("armor_shop.sell_confirm", selected.name, FormatNumber(price)));

        if (await terminal.AskYesNoAsync(""))
        {
            if (selected.isEquipped && selected.slot.HasValue)
            {
                // Unequip and sell equipped item
                currentPlayer.UnequipSlot(selected.slot.Value);
            }
            else if (selected.invIndex.HasValue)
            {
                // Remove from inventory
                currentPlayer.Inventory.RemoveAt(selected.invIndex.Value);
            }

            currentPlayer.Gold += price;
            currentPlayer.Statistics.RecordSale(price);
            DebugLogger.Instance.LogInfo("GOLD", $"SHOP SELL: {currentPlayer.DisplayName} sold armor for {price:N0}g (gold now {currentPlayer.Gold:N0})");
            currentPlayer.RecalculateStats();

            terminal.SetColor("bright_green");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("shop.sold_single", selected.name, FormatNumber(price)));
        }

        await Pause();
    }

    /// <summary>1.3.10 (play test N4): one piece the auto-buy plan would buy: its price after discounts and with tax.</summary>
    internal sealed record AutoBuyPick(EquipmentSlot Slot, Equipment Armor, long Price, long Total, int Gain);

    /// <summary>
    /// 1.3.10 (play test N4): what auto-buy buys when every offer is taken: at most one piece per slot, in ArmorSlots order.
    /// 1.3.24: of everything the gold pays for (tax included), the pieces that add the most armor class together, and of
    /// equals the cheapest. Taking the slots one after the other let an early slot use up the gold of better buys.
    /// </summary>
    internal List<AutoBuyPick> PlanAutoBuy()
    {
        long gold = currentPlayer.Gold;
        // per (pieces picked, armor class gained) the cheapest way there; the count is kept because the Smugglers' Cache
        // prices a piece by how many are bought ahead of it (P6)
        var best = new Dictionary<(int Count, int Gain), (long Cost, AutoBuyPick[] Picks)> { [(0, 0)] = (0, Array.Empty<AutoBuyPick>()) };
        foreach (var slot in ArmorSlots)
        {
            int currentAC = currentPlayer.GetEquipment(slot)?.ArmorClass ?? 0;
            var offers = AutoBuyOffers(slot, currentAC);
            // a piece that costs as much as a better one is never the choice
            offers = offers.Where((o, i) => !offers.Take(i).Any(better => better.Value <= o.Value)).ToList();
            if (offers.Count == 0) continue;
            var next = new Dictionary<(int Count, int Gain), (long Cost, AutoBuyPick[] Picks)>(best);   // the slot left as it is
            foreach (var ahead in best.GroupBy(b => b.Key.Count))
            {
                foreach (var armor in offers)
                {
                    long price = AutoBuyPrice(armor, ahead.Key);
                    var (_, _, total) = CityControlSystem.CalculateTaxedPrice(price);
                    if (total > gold) continue;
                    int gain = armor.ArmorClass - currentAC;
                    foreach (var (key, way) in ahead)
                    {
                        long cost = way.Cost + total;
                        var to = (key.Count + 1, key.Gain + gain);
                        if (cost > gold || (next.TryGetValue(to, out var known) && known.Cost <= cost)) continue;
                        next[to] = (cost, way.Picks.Append(new AutoBuyPick(slot, armor, price, total, gain)).ToArray());
                    }
                }
            }
            best = next;
        }
        return best.OrderByDescending(b => b.Key.Gain).ThenBy(b => b.Value.Cost).ThenBy(b => b.Key.Count).First().Value.Picks.ToList();
    }

    /// <summary>1.3.10: the upgrades auto-buy offers for a slot, best first (the filters the per-slot path used).
    /// 1.3.24: only what beats the piece worn and the best one for the slot that waits in the pack.</summary>
    private List<Equipment> AutoBuyOffers(EquipmentSlot slot, int currentAC)
    {
        int owned = Math.Max(currentAC, BestCarried(slot)?.ArmorClass ?? 0);
        return EquipmentDatabase.GetShopArmor(slot)
            .Where(i => i.ArmorClass > owned)
            .Where(i => i.CanEquip(currentPlayer, out _))
            .Where(i => !i.RequiresGood || currentPlayer.Chivalry > currentPlayer.Darkness)
            .Where(i => !i.RequiresEvil || currentPlayer.Darkness > currentPlayer.Chivalry)
            .OrderByDescending(i => i.ArmorClass)
            .ThenBy(i => i.Value)
            .ToList();
    }

    /// <summary>1.3.24: the best piece for a slot in the pack that the player could put on now, or null.</summary>
    private Equipment? BestCarried(EquipmentSlot slot) =>
        (currentPlayer.Inventory ?? new List<Item>())
            .Where(i => i.IsIdentified && !i.IsCursed)
            .Select(ConvertInventoryItemToEquipment)
            .Where(e => e != null && e.Slot == slot && e.CanEquip(currentPlayer, out _))
            .OrderByDescending(e => e!.ArmorClass)
            .FirstOrDefault();

    /// <summary>1.3.10: an armor's price before tax; (D2) the one shop price, as the direct buy charges it, and (P6) a
    /// Smugglers' Cache purchase only while one is left for the pieces already picked ahead of it.</summary>
    private long AutoBuyPrice(Equipment armor, int cachePurchasesAhead = 0) =>
        ShopPricing.Price(currentPlayer, armor.Value, weaponShop: false, cachePurchasesAhead);

    /// <summary>
    /// 1.3.10 (play test N4): auto-buy shows every piece it would buy and the total first, then asks once: buy all,
    /// pick slot by slot (the old path, one question per offer), or cancel. It asked Y for each slot before.
    /// </summary>
    private async Task AutoBuyBestArmor()
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("armor_shop.auto_buy"), "bright_magenta");
        terminal.WriteLine("");

        var plan = PlanAutoBuy();
        if (plan.Count == 0)
        {
            terminal.SetColor("gray");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_plan_none"));
            terminal.WriteLine("");
            await Pause();
            return;
        }

        terminal.SetColor("cyan");
        UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_plan_title"));
        foreach (var pick in plan)
        {
            terminal.SetColor("white");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_plan_row", pick.Slot.GetDisplayName(),
                ItemNames.Display(pick.Armor), pick.Armor.ArmorClass, pick.Gain, FormatNumber(pick.Total)));
        }
        long planTotal = plan.Sum(p => p.Total);
        terminal.WriteLine("");
        terminal.SetColor("bright_yellow");
        UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_plan_total", FormatNumber(planTotal), plan.Count,
            FormatNumber(currentPlayer.Gold - planTotal), FormatNumber(currentPlayer.Gold)));
        terminal.WriteLine("");
        terminal.SetColor("bright_white");
        terminal.WriteLine(Loc.Get("armor_shop.autobuy_plan_options"));
        terminal.WriteLine("");

        string choice = await terminal.GetValidChoice(Loc.Get("ui.your_choice"), new[] { "Y", "P", "C" }, "C");
        if (choice == "P")
        {
            await AutoBuyPerSlot();
            return;
        }
        if (choice != "Y")
        {
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("armor_shop.autobuy_cancelled"));
            await Pause();
            return;
        }

        int bought = 0;
        long spent = 0;
        foreach (var pick in plan)
        {
            if (pick.Total > currentPlayer.Gold) continue;
            // 1.3.22: piece by piece; a piece whose worn one does not fit in the pack is skipped, unpaid
            if (!currentPlayer.CanEquipIntoPack(pick.Armor, null, out string roomMsg, out bool noRoom) && noRoom)
            {
                terminal.SetColor("red");
                UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_cant_equip", roomMsg));
                continue;
            }
            currentPlayer.Gold -= pick.Total;
            if (currentPlayer.EquipItem(pick.Armor, out string equipMsg))
            {
                currentPlayer.Statistics.RecordPurchase(pick.Total);
                CityControlSystem.Instance.ProcessSaleTax(pick.Price);
                SmugglersCache.Spend(currentPlayer);   // 1.3.10 (P6)
                QuestSystem.OnEquipmentPurchased(currentPlayer, pick.Armor);
                bought++;
                spent += pick.Total;
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_purchased", ItemNames.Display(pick.Armor)));
            }
            else
            {
                currentPlayer.Gold += pick.Total;   // refunded, as the per-slot path does
                terminal.SetColor("red");
                UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_cant_equip", equipMsg));
            }
        }
        if (bought > 0) AchievementSystem.CheckAchievements(currentPlayer);

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("armor_shop.autobuy_summary", bought, FormatNumber(spent)));
        if (bought > 0)
        {
            currentPlayer.RecalculateStats();
            await SaveSystem.Instance.AutoSave(currentPlayer);
        }
        await Pause();
    }

    /// <summary>The per-slot auto-buy (before 1.3.10 the only one): each offer asked Y, N, S or C.</summary>
    private async Task AutoBuyPerSlot()
    {
        terminal.WriteLine("");

        int purchased = 0;
        long totalSpent = 0;
        bool cancelled = false;

        foreach (var slot in ArmorSlots)
        {
            if (cancelled) break;

            var currentItem = currentPlayer.GetEquipment(slot);
            int currentAC = currentItem?.ArmorClass ?? 0;

            // All upgrades for this slot, best first
            var affordableArmor = AutoBuyOffers(slot, currentAC);

            // Filter to only affordable items based on current gold. 1.3.10 (D2): the price it charges, with tax
            var currentlyAffordable = affordableArmor
                .Where(i => ShopPricing.Total(currentPlayer, i.Value, weaponShop: false) <= currentPlayer.Gold)
                .ToList();

            if (currentlyAffordable.Count == 0)
            {
                var carried = BestCarried(slot);
                var owned = carried != null && carried.ArmorClass > currentAC ? carried : currentItem;
                if (owned != null)
                {
                    terminal.SetColor("gray");
                    UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_already_best", slot.GetDisplayName(), ItemNames.Display(owned)));
                }
                else
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine(Loc.Get("armor_shop.autobuy_no_affordable", slot.GetDisplayName()));
                }
                continue;
            }

            int armorIndex = 0;
            bool slotHandled = false;

            while (!slotHandled && armorIndex < currentlyAffordable.Count)
            {
                // Re-check affordability since gold may have changed
                var armor = currentlyAffordable[armorIndex];
                long itemPrice = AutoBuyPrice(armor);   // 1.3.10 (D2): the one shop price

                // Calculate total with tax
                var (_, _, abItemTotal) = CityControlSystem.CalculateTaxedPrice(itemPrice);

                if (abItemTotal > currentPlayer.Gold)
                {
                    armorIndex++;
                    continue;
                }

                // Display current slot info
                terminal.WriteLine("");
                WriteSectionHeader(slot.GetDisplayName(), "bright_yellow");

                if (currentItem != null)
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine(Loc.Get("armor_shop.autobuy_current", ItemNames.Display(currentItem), currentItem.ArmorClass));
                }
                else
                {
                    terminal.SetColor("darkgray");
                    terminal.WriteLine(Loc.Get("armor_shop.autobuy_current_empty"));
                }

                // Show the armor offer
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_upgrade", ItemNames.Display(armor)));
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_ac", armor.ArmorClass, armor.ArmorClass - currentAC));
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_price", FormatNumber(itemPrice)));

                // Show tax breakdown
                CityControlSystem.Instance.DisplayTaxBreakdown(terminal, ItemNames.Display(armor), itemPrice);

                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_your_gold", FormatNumber(currentPlayer.Gold)));

                terminal.WriteLine("");
                terminal.SetColor("bright_white");
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_opt_buy"));
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_opt_skip"));
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_opt_skip_slot"));
                terminal.WriteLine(Loc.Get("armor_shop.autobuy_opt_cancel"));
                terminal.WriteLine("");

                terminal.SetColor("bright_cyan");
                terminal.Write(Loc.Get("ui.your_choice"));
                string choice = await terminal.GetInput("");

                switch (choice.ToUpper().Trim())
                {
                    case "Y":
                        // 1.3.22: refused, nothing paid, when the worn piece does not fit in the pack
                        if (!currentPlayer.CanEquipIntoPack(armor, null, out string roomMsg, out bool noRoom) && noRoom)
                        {
                            terminal.SetColor("red");
                            UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_cant_equip", roomMsg));
                            slotHandled = true;
                            break;
                        }
                        if (currentPlayer.EquipItem(armor, out string equipMsg))
                        {
                            currentPlayer.Gold -= abItemTotal;
                            currentPlayer.Statistics.RecordPurchase(abItemTotal);
                            AchievementSystem.CheckAchievements(currentPlayer);
                            totalSpent += abItemTotal;
                            purchased++;
                            CityControlSystem.Instance.ProcessSaleTax(itemPrice); // v1.1.1: after the equip check; a failed equip refunded the price but kept the tax
                            SmugglersCache.Spend(currentPlayer);   // 1.3.10 (P6)
                            terminal.SetColor("bright_green");
                            terminal.WriteLine(Loc.Get("armor_shop.autobuy_purchased", ItemNames.Display(armor)));

                            // Check for equipment quest completion
                            QuestSystem.OnEquipmentPurchased(currentPlayer, armor);
                        }
                        else
                        {
                            terminal.SetColor("red");
                            UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("armor_shop.autobuy_cant_equip", equipMsg));
                        }
                        slotHandled = true;
                        break;

                    case "N":
                        // Skip to next option for this slot
                        armorIndex++;
                        if (armorIndex >= currentlyAffordable.Count)
                        {
                            terminal.SetColor("gray");
                            terminal.WriteLine(Loc.Get("armor_shop.autobuy_no_more", slot.GetDisplayName()));
                            slotHandled = true;
                        }
                        break;

                    case "S":
                        // Skip this slot entirely, move to next body part
                        terminal.SetColor("gray");
                        terminal.WriteLine(Loc.Get("armor_shop.autobuy_skipping", slot.GetDisplayName()));
                        slotHandled = true;
                        break;

                    case "C":
                        // Cancel entire auto-buy
                        terminal.SetColor("yellow");
                        terminal.WriteLine(Loc.Get("armor_shop.autobuy_cancelled"));
                        cancelled = true;
                        slotHandled = true;
                        break;

                    default:
                        terminal.SetColor("red");
                        terminal.WriteLine(Loc.Get("armor_shop.autobuy_invalid"));
                        break;
                }
            }
        }

        terminal.WriteLine("");
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("armor_shop.autobuy_summary", purchased, FormatNumber(totalSpent)));

        if (purchased > 0)
        {
            currentPlayer.RecalculateStats();

            // Auto-save after purchase
            await SaveSystem.Instance.AutoSave(currentPlayer);
        }

        await Pause();
    }

    private async Task Pause()
    {
        terminal.SetColor("gray");
        await terminal.PressAnyKey();
    }

    private static string FormatNumber(long value)
    {
        return value.ToString("N0");
    }

    /// <summary>
    /// Phase 4: emit Armor Shop top-level slot picker for Electron client.
    /// 9 slot categories + Sell + Auto-Buy + Return. Sub-screens deferred.
    /// </summary>
    private void EmitElectronEvents()
    {
        var player = GetCurrentPlayer();
        if (player == null) return;

        ElectronBridge.EmitLocation(
            name: Loc.Get("armor_shop.header"),
            description: Loc.Get("armor_shop.run_by", shopkeeperName),
            timeOfDay: "");

        bool isManaClass = player is Player p && p.IsManaClass;
        ElectronBridge.EmitStats(
            hp: player.HP, maxHp: player.MaxHP,
            mana: isManaClass ? player.Mana : 0, maxMana: isManaClass ? player.MaxMana : 0,
            stamina: isManaClass ? 0 : player.Stamina, maxStamina: isManaClass ? 0 : player.BaseStamina,
            gold: player.Gold, level: player.Level,
            className: player.ClassName, raceName: player.Race.ToString(),
            playerName: player.DisplayName);

        ElectronBridge.EmitMenu(ElectronMenu());

        EmitNPCsInLocationToElectron();
    }

    /// <summary>
    /// The Electron and GMCP menu of the shop. 1.3.18: keys 1 and 2 follow ArmorSlots, as the terminal menu does
    /// (1 Head, 2 Body); before, their labels and icons were the other way round.
    /// </summary>
    internal static List<ElectronBridge.MenuItemData> ElectronMenu()
    {
        return new List<ElectronBridge.MenuItemData>
        {
            new() { Key = "1", Label = Loc.Get("ui.head"), Category = "browse", Icon = "armor-head" },
            new() { Key = "2", Label = Loc.Get("armor_shop.electron_body"), Category = "browse", Icon = "armor-body" },
            new() { Key = "3", Label = Loc.Get("ui.arms"), Category = "browse", Icon = "armor-arms" },
            new() { Key = "4", Label = Loc.Get("ui.hands"), Category = "browse", Icon = "armor-hands" },
            new() { Key = "5", Label = Loc.Get("ui.legs"), Category = "browse", Icon = "armor-legs" },
            new() { Key = "6", Label = Loc.Get("ui.feet"), Category = "browse", Icon = "armor-feet" },
            new() { Key = "7", Label = Loc.Get("ui.waist"), Category = "browse", Icon = "armor-waist" },
            new() { Key = "8", Label = Loc.Get("ui.face"), Category = "browse", Icon = "armor-face" },
            new() { Key = "9", Label = Loc.Get("ui.cloak"), Category = "browse", Icon = "armor-cloak" },
            new() { Key = "S", Label = Loc.Get("armor_shop.sell_armor"), Category = "sell", Icon = "sell" },
            new() { Key = "A", Label = Loc.Get("armor_shop.electron_auto_buy"), Category = "service", Icon = "auto-buy" },
            new() { Key = "R", Label = Loc.Get("ui.return"), Category = "navigate", Icon = "back" },
        };
    }
}
