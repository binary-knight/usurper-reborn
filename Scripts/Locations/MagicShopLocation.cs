using UsurperRemake;
using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.BBS;
using UsurperRemake.UI;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Magic Shop - Complete Pascal-compatible magical services
/// Features: Magic Items, Item Identification, Healing Potions, Trading
/// Based on Pascal MAGIC.PAS with full compatibility
/// </summary>
public partial class MagicShopLocation : BaseLocation
{
    private const string ShopTitle = "Magic Shop";
    private static string _ownerName = GameConfig.DefaultMagicShopOwner;

    /// <summary>
    /// Calculate level-scaled identification cost. Minimum 100 gold, scales with level.
    /// At level 1: 100 gold. At level 50: 2,600 gold. At level 100: 5,100 gold.
    /// </summary>
    private static long GetIdentificationCost(int playerLevel)
    {
        return Math.Max(100, 100 + (playerLevel * 50));
    }
    
    // Accessory category browsing state (matches weapon/armor shop pattern)
    private enum AccessoryCategory { Rings, Necklaces }
    private AccessoryCategory? _currentAccessoryCategory = null;
    private int _accessoryPage = 0;
    private const int AccessoryItemsPerPage = 15;

    private Random random = Random.Shared;
    
    // Local list to hold shop NPCs (replaces legacy global variable reference)
    private readonly List<NPC> npcs = new();
    
    public MagicShopLocation() : base(
        GameLocation.MagicShop,
        "Magic Shop",
        "A dark and dusty boutique filled with mysterious magical items."
    )
    {
        // Add shop owner NPC
        var shopOwner = CreateShopOwner();
        npcs.Add(shopOwner);
    }

    protected override void SetupLocation()
    {
        base.SetupLocation();
        _currentAccessoryCategory = null;
        _accessoryPage = 0;
    }
    protected override string[]? GetAmbientMessages() => new[]
    {
        Loc.Get("magic_shop.ambient_hum"),
        Loc.Get("magic_shop.ambient_pages"),
        Loc.Get("magic_shop.ambient_candle"),
        Loc.Get("magic_shop.ambient_vials"),
        Loc.Get("magic_shop.ambient_ozone"),
        Loc.Get("magic_shop.ambient_incantation"),
    };

    protected override void DisplayLocation()
    {
        // v1.2.4 (design item C, magic shop part): thrown out for bad haggling, barred for the day
        if (currentPlayer != null && currentPlayer.IsBarredFromMagicShop(GameEngine.Instance.SessionCurrentDay))
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_red");
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_1"));
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_2"));
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_3"));
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("armor_shop.kicked_out_return"), "yellow");
            return;
        }
        if (_currentAccessoryCategory.HasValue)
        {
            ShowAccessoryCategoryItems(_currentAccessoryCategory.Value);
            return;
        }
        // Phase 4: Electron mode emits Magic Shop top-level menu.
        // Accessory browse + identify + decurse sub-screens still text-mode.
        if (GameConfig.ElectronMode && currentPlayer != null)
        {
            EmitElectronEvents();
            return;
        }
        if (IsScreenReader && currentPlayer != null)
        {
            DisplayLocationSR();
            return;
        }
        if (IsBBSSession) { DisplayLocationBBS(); return; }
        DisplayMagicShopMenu(currentPlayer);
    }

    /// <summary>
    /// Screen reader accessible layout — plain text, no box-drawing.
    /// </summary>
    private void DisplayLocationSR()
    {
        terminal.ClearScreen();
        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("magic_shop.header"));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("magic_shop.run_by", _ownerName));
        terminal.WriteLine("");

        ShowNPCsInLocation();

        terminal.SetColor("yellow");
        terminal.WriteLine($"{Loc.Get("ui.gold")}: {currentPlayer.Gold:N0}");

        // Alignment price modifier
        var alignMod = AlignmentSystem.Instance.GetPriceModifier(currentPlayer, isShadyShop: false);
        if (alignMod != 1.0f)
        {
            var (alignText, alignColor) = AlignmentSystem.Instance.GetAlignmentDisplay(currentPlayer);
            if (alignMod < 1.0f)
                terminal.WriteLine(Loc.Get("magic_shop.align_discount", alignText, $"{(int)((1.0f - alignMod) * 100)}"));
            else
                terminal.WriteLine(Loc.Get("magic_shop.align_markup", alignText, $"{(int)((alignMod - 1.0f) * 100)}"));
        }

        // World event modifier
        var worldMod = WorldEventSystem.Instance.GlobalPriceModifier;
        if (Math.Abs(worldMod - 1.0f) > 0.01f)
        {
            if (worldMod < 1.0f)
                terminal.WriteLine(Loc.Get("magic_shop.world_discount", $"{(int)((1.0f - worldMod) * 100)}"));
            else
                terminal.WriteLine(Loc.Get("magic_shop.world_markup", $"{(int)((worldMod - 1.0f) * 100)}"));
        }

        // Loyalty discount
        float loyaltyDiscount = GetLoyaltyDiscount(currentPlayer);
        if (loyaltyDiscount < 1.0f)
        {
            int discountPct = (int)((1.0f - loyaltyDiscount) * 100);
            terminal.WriteLine(Loc.Get("magic_shop.loyalty_discount", $"{discountPct}"));
        }
        terminal.WriteLine("");

        // Shopping
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("magic_shop.shopping"));
        WriteSRMenuOption("1", Loc.Get("magic_shop.rings"));
        WriteSRMenuOption("2", Loc.Get("magic_shop.necklaces"));
        WriteSRMenuOption("S", Loc.Get("magic_shop.sell"));
        WriteSRMenuOption("I", Loc.Get("magic_shop.identify"));
        terminal.WriteLine("");

        // Enchanting
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("magic_shop.enchanting"));
        WriteSRMenuOption("E", Loc.Get("magic_shop.enchant"));
        WriteSRMenuOption("W", Loc.Get("magic_shop.remove_enchant"));
        WriteSRMenuOption("C", Loc.Get("magic_shop.curse_removal"));
        terminal.WriteLine("");

        // Potions
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("magic_shop.potions"));
        WriteSRMenuOption("H", Loc.Get("magic_shop.healing_potions"));
        WriteSRMenuOption("M", Loc.Get("magic_shop.mana_potions"));
        WriteSRMenuOption("D", Loc.Get("magic_shop.reset_scroll"));
        terminal.WriteLine("");

        // Arcane Arts
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("magic_shop.arcane"));
        WriteSRMenuOption("V", Loc.Get("magic_shop.love_spells"));
        WriteSRMenuOption("K", Loc.Get("magic_shop.dark_arts"));
        WriteSRMenuOption("Y", Loc.Get("magic_shop.study_spells"));
        WriteSRMenuOption("G", Loc.Get("magic_shop.scrying"));
        terminal.WriteLine("");

        // Other
        WriteSRMenuOption("T", Loc.Get("magic_shop.talk_to", _ownerName));
        WriteSRMenuOption("R", Loc.Get("shop.return"));
        terminal.WriteLine("");
    }

    /// <summary>
    /// Compact BBS display for 80x25 terminals.
    /// </summary>
    private void DisplayLocationBBS()
    {
        terminal.ClearScreen();

        // Header
        ShowBBSHeader(Loc.Get("magic_shop.header"));

        // 1-line description + gold
        terminal.SetColor("gray");
        // v1.1.1: shop.you_have carries the amount ("You have {0} gold crowns."); it was printed
        // with a raw {0} followed by the gold and a hard-coded " gold.".
        terminal.Write($" {Loc.Get("magic_shop.run_by", _ownerName)} ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("shop.you_have", $"{currentPlayer.Gold:N0}"));

        // NPCs
        ShowBBSNPCs();
        terminal.WriteLine("");

        // Menu rows - Shopping
        // v1.2.5: whole-word labels in the player's language, the key shown apart: "[S]ell" when the label starts
        // with its key letter (English), "[S] Eladás" otherwise (BaseLocation.MenuKeyLabel). The keys stay the typed commands.
        terminal.SetColor("cyan");
        terminal.WriteLine($" {Loc.Get("magic_shop.bbs_shopping")}");
        ShowBBSWordRow(("1", Loc.Get("magic_shop.rings")), ("2", Loc.Get("magic_shop.necklaces")), ("S", Loc.Get("shop.sell")), ("I", Loc.Get("magic_shop.bbs_word_identify")));

        // Potions & Scrolls
        terminal.SetColor("cyan");
        terminal.WriteLine($" {Loc.Get("magic_shop.bbs_potions_scrolls")}");
        ShowBBSWordRow(("H", Loc.Get("magic_shop.bbs_word_healing_pots")), ("M", Loc.Get("magic_shop.bbs_word_mana_pots")), ("D", Loc.Get("magic_shop.bbs_word_dungeon_reset")));

        // Enchanting & Arcane
        terminal.SetColor("cyan");
        terminal.WriteLine($" {Loc.Get("magic_shop.bbs_enchanting_arcane")}");
        ShowBBSWordRow(("E", Loc.Get("magic_shop.bbs_word_enchant")), ("W", Loc.Get("magic_shop.bbs_remove_ench")), ("C", Loc.Get("magic_shop.menu_curse_removal")));
        ShowBBSWordRow(("V", Loc.Get("magic_shop.bbs_love_spells")), ("K", Loc.Get("magic_shop.bbs_dark_arts")), ("Y", Loc.Get("magic_shop.bbs_study")), ("G", Loc.Get("magic_shop.bbs_scry")));

        // Talk & Return
        ShowBBSWordRow(("T", Loc.Get("magic_shop.talk_to", _ownerName)), ("R", Loc.Get("shop.return")));

        // Footer
        ShowBBSFooter();
    }

    /// <summary>v1.2.5: one compact BBS menu row, each key followed by its whole label (MenuKeyLabel), a space
    /// between items and none after the last, so a 30-character owner name still fits in 79 columns.</summary>
    private void ShowBBSWordRow(params (string key, string label)[] items)
    {
        terminal.Write(" ");
        for (int i = 0; i < items.Length; i++)
        {
            var (letter, tail) = MenuKeyLabel(items[i].key, items[i].label);
            terminal.SetColor("darkgray"); terminal.Write(i == 0 ? "[" : " [");
            terminal.SetColor("bright_yellow"); terminal.Write(letter);
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("white"); terminal.Write(tail);
        }
        terminal.WriteLine("");
    }

    protected override async Task<bool> ProcessChoice(string choice)
    {
        // Handle global quick commands first
        var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
        if (handled) return shouldExit;

        if (currentPlayer != null && currentPlayer.IsBarredFromMagicShop(GameEngine.Instance.SessionCurrentDay))
        {
            _currentAccessoryCategory = null;
            await NavigateToLocation(GameLocation.MainStreet);
            return true;
        }

        return await HandleMagicShopChoice(choice.ToUpper(), currentPlayer);
    }
    
    private NPC CreateShopOwner()
    {
        var owner = new NPC(_ownerName, "merchant", CharacterClass.Magician, 30);
        owner.Level = 30;
        owner.Gold = 1000000L;
        owner.HP = owner.MaxHP = 150;
        owner.Strength = 12;
        owner.Defence = 15;
        owner.Agility = 20;
        owner.Charisma = 25;
        owner.Wisdom = 35;
        owner.Dexterity = 22;
        owner.Mana = owner.MaxMana = 200;
        
        // Magic shop owner personality - mystical and knowledgeable
        owner.Brain.Personality.Intelligence = 0.9f;
        owner.Brain.Personality.Mysticism = 1.0f;
        owner.Brain.Personality.Greed = 0.7f;
        owner.Brain.Personality.Patience = 0.8f;
        
        return owner;
    }
    
    // Legacy static inventory removed in v0.49.2 — replaced by procedural inventory via ShopItemGenerator

    // Track daily love spell usage (NPC name -> times used today)
    private static HashSet<string> _bindingOfSoulsUsedToday = new();
    private static int _lastDailyResetDay = -1;

    private void ResetDailyTracking()
    {
        int currentDay = StoryProgressionSystem.Instance?.CurrentGameDay ?? 0;
        if (currentDay != _lastDailyResetDay)
        {
            _bindingOfSoulsUsedToday.Clear();
            _lastDailyResetDay = currentDay;
        }
    }

    /// <summary>
    /// Get loyalty discount based on total gold spent at magic shop
    /// </summary>
    private float GetLoyaltyDiscount(Character player)
    {
        long totalSpent = player.Statistics?.TotalMagicShopGoldSpent ?? 0;
        if (totalSpent >= 200000) return 0.85f;
        if (totalSpent >= 50000) return 0.90f;
        if (totalSpent >= 10000) return 0.95f;
        return 1.0f;
    }

    /// <summary>
    /// Apply all price modifiers (alignment, world event, faction, city control, loyalty)
    /// </summary>
    private long ApplyAllPriceModifiers(long basePrice, Character player)
    {
        var alignmentModifier = AlignmentSystem.Instance.GetPriceModifier(player, isShadyShop: false);
        var worldEventModifier = WorldEventSystem.Instance.GlobalPriceModifier;
        var factionModifier = FactionSystem.Instance.GetShopPriceModifier();
        var loyaltyModifier = GetLoyaltyDiscount(player);

        long adjusted = (long)(basePrice * alignmentModifier * worldEventModifier * factionModifier * loyaltyModifier);
        adjusted = CityControlSystem.Instance.ApplyDiscount(adjusted, player);
        adjusted = DifficultySystem.ApplyShopPriceMultiplier(adjusted);
        return Math.Max(1, adjusted);
    }

    private async Task<bool> HandleMagicShopChoice(string choice, Character player)
    {
        ResetDailyTracking();

        // If browsing a category, route to category handler
        if (_currentAccessoryCategory.HasValue)
            return await ProcessAccessoryCategoryChoice(choice, player);

        switch (choice)
        {
            case "1":
                _currentAccessoryCategory = AccessoryCategory.Rings;
                _accessoryPage = 0;
                RequestRedisplay();
                return false;
            case "2":
                _currentAccessoryCategory = AccessoryCategory.Necklaces;
                _accessoryPage = 0;
                RequestRedisplay();
                return false;
            case "S":
                await SellAccessory(player);
                return false;
            case "E":
                await EnchantEquipment(player);
                return false;
            case "I":
                await IdentifyItem(player);
                await terminal.WaitForKey();
                return false;
            case "C":
                await RemoveCurse(player);
                await terminal.WaitForKey();
                return false;
            case "W":
                await RemoveEnchantment(player);
                return false;
            case "H":
                BuyHealingPotions(player);
                await terminal.WaitForKey();
                return false;
            case "M":
                await BuyManaPotions(player);
                return false;
            case "D":
                await BuyDungeonResetScroll(player);
                return false;
            case "V":
                await CastLoveSpell(player);
                return false;
            case "K":
                await CastDeathSpell(player);
                return false;
            case "Y":
                await SpellLearningSystem.ShowSpellLearningMenu(player, terminal);
                return false;
            case "G":
                await ScryNPC(player);
                return false;
            case "T":
                await TalkToOwnerEnhanced(player);
                return false;
            case "R":
            case "Q":
                await NavigateToLocation(GameLocation.MainStreet);
                return true;
            default:
                return false;
        }
    }

    /// <summary>1.3.2: the inside width of this shop's framed headers; with the two edges the box is 79 columns.</summary>
    internal const int BoxInside = 77;

    /// <summary>1.3.2: a framed header 79 columns wide (the shared default drew 80). A title longer than the
    /// inside is cut with "..." so the box keeps its shape.</summary>
    private void WriteShopBox(string title, string color)
    {
        if (TextWidth.Width(title) > BoxInside - 2) title = TextWidth.Truncate(title, BoxInside - 5) + "...";
        WriteBoxHeader(title, color, BoxInside);
    }

    private void DisplayMagicShopMenu(Character player)
    {
        terminal.ClearScreen();

        // Shop header - standardized format
        WriteShopBox(Loc.Get("magic_shop.header"), "bright_cyan");
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.run_by", _ownerName), "gray");
        DisplayMessage("");

        ShowNPCsInLocation();

        // Shop description
        DisplayMessage(Loc.Get("magic_shop.desc_1"), "gray");
        DisplayMessage(Loc.Get("magic_shop.desc_2"), "gray");
        DisplayMessage(Loc.Get("magic_shop.desc_3"), "gray");
        DisplayMessage(Loc.Get("magic_shop.desc_4"), "gray");
        DisplayMessage("");

        // Greeting
        string raceGreeting = GetRaceGreeting(player.Race);
        DisplayMessage(Loc.Get("magic_shop.greeting", raceGreeting), "cyan");
        DisplayMessage("");

        // Player gold display
        DisplayMessage(Loc.Get("magic_shop.you_have_gold", $"{player.Gold:N0}"), "gray");

        // Show alignment price modifier
        var alignmentModifier = AlignmentSystem.Instance.GetPriceModifier(player, isShadyShop: false);
        if (alignmentModifier != 1.0f)
        {
            var (alignText, alignColor) = AlignmentSystem.Instance.GetAlignmentDisplay(player);
            if (alignmentModifier < 1.0f)
                DisplayMessage($"  {Loc.Get("magic_shop.visual_align_discount", alignText, $"{(int)((1.0f - alignmentModifier) * 100)}")}", alignColor);
            else
                DisplayMessage($"  {Loc.Get("magic_shop.visual_align_markup", alignText, $"{(int)((alignmentModifier - 1.0f) * 100)}")}", alignColor);
        }

        // Show world event price modifier
        var worldEventModifier = WorldEventSystem.Instance.GlobalPriceModifier;
        if (Math.Abs(worldEventModifier - 1.0f) > 0.01f)
        {
            if (worldEventModifier < 1.0f)
                DisplayMessage($"  {Loc.Get("magic_shop.world_discount", $"{(int)((1.0f - worldEventModifier) * 100)}")}", "bright_green");
            else
                DisplayMessage($"  {Loc.Get("magic_shop.world_markup", $"{(int)((worldEventModifier - 1.0f) * 100)}")}", "red");
        }
        DisplayMessage("");

        // Loyalty discount display
        float loyaltyDiscount = GetLoyaltyDiscount(player);
        if (loyaltyDiscount < 1.0f)
        {
            int discountPct = (int)((1.0f - loyaltyDiscount) * 100);
            DisplayMessage($"  {Loc.Get("magic_shop.visual_loyalty", $"{discountPct}")}", "bright_green");
        }
        DisplayMessage("");

        // Menu options - two-column layout
        // v1.2.5: whole-word labels in the player's language; a label that starts with its key letter shows as
        // "[E]nchant Equipment" (English unchanged), any other as "[E] Felszerelés bűvölése" (BaseLocation.MenuKeyLabel).
        DisplayMessage(MenuSectionRow("magic_shop.menu_sec_shopping", "magic_shop.menu_sec_enchanting"), "cyan");
        terminal.WriteLine("");
        WriteMenuRow("1", "bright_yellow", Loc.Get("magic_shop.rings"), "E", "bright_yellow", Loc.Get("magic_shop.enchant"));
        WriteMenuRow("2", "bright_yellow", Loc.Get("magic_shop.necklaces"), "W", "bright_yellow", Loc.Get("magic_shop.remove_enchant"));
        WriteMenuRow("S", "bright_yellow", Loc.Get("magic_shop.sell"), "C", "bright_yellow", Loc.Get("magic_shop.menu_curse_removal"));
        terminal.Write("  ");
        WriteMenuKey("I", "bright_yellow", Loc.Get("magic_shop.identify"));
        terminal.WriteLine("");
        terminal.WriteLine("");
        DisplayMessage(MenuSectionRow("magic_shop.menu_sec_potions", "magic_shop.menu_sec_arcane"), "cyan");
        terminal.WriteLine("");
        WriteMenuRow("H", "bright_yellow", Loc.Get("magic_shop.healing_potions"), "V", "bright_yellow", Loc.Get("magic_shop.love_spells"));
        WriteMenuRow("M", "bright_yellow", Loc.Get("magic_shop.mana_potions"), "K", "bright_yellow", Loc.Get("magic_shop.dark_arts"));
        WriteMenuRow("D", "bright_yellow", Loc.Get("magic_shop.reset_scroll"), "Y", "bright_yellow", Loc.Get("magic_shop.study_spells"));
        terminal.Write(new string(' ', 42));
        WriteMenuKey("G", "bright_yellow", Loc.Get("magic_shop.menu_scrying"));
        terminal.WriteLine("");
        terminal.WriteLine("");
        WriteMenuRow("T", "bright_yellow", Loc.Get("magic_shop.talk_to", _ownerName), "R", "bright_yellow", Loc.Get("shop.return"));
        terminal.WriteLine("");
        terminal.WriteLine("");

        ShowStatusLine();
    }
    
    private string GetRaceGreeting(CharacterRace race)
    {
        // Localized address word injected into the greeting templates ("Welcome, {0}").
        string key = race switch
        {
            CharacterRace.Human => "magic_shop.race_greeting.human",
            CharacterRace.Elf => "magic_shop.race_greeting.elf",
            CharacterRace.Dwarf => "magic_shop.race_greeting.dwarf",
            CharacterRace.Hobbit => "magic_shop.race_greeting.hobbit",
            CharacterRace.Gnome => "magic_shop.race_greeting.gnome",
            _ => "magic_shop.race_greeting.other"
        };
        return Loc.Get(key);
    }
    
    // Legacy curio listing/buying methods removed in v0.26.0 - replaced by modern Accessory Shop [A]
    
    
    private async Task IdentifyItem(Character player)
    {
        terminal.ClearScreen();   // 1.3.11 (R10): a new page, not rows under the shop menu
        DisplayMessage("");

        var unidentifiedItems = player.Inventory.Where(item => !item.IsIdentified).ToList();
        if (unidentifiedItems.Count == 0)
        {
            DisplayMessage(Loc.Get("magic_shop.no_unidentified"), "gray");
            return;
        }

        long identifyCost = GetIdentificationCost(player.Level);

        WriteSectionHeader(Loc.Get("magic_shop.unidentified_items", unidentifiedItems.Count.ToString()), "cyan");
        DisplayMessage(Loc.Get("magic_shop.identify_cost", $"{identifyCost:N0}", $"{player.Gold:N0}"), "gray");
        DisplayMessage("");

        for (int i = 0; i < unidentifiedItems.Count; i++)
        {
            string unidName = LootGenerator.GetUnidentifiedName(unidentifiedItems[i]);
            DisplayMessage($"  {i + 1}. {unidName}", "magenta");
        }

        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.identify_prompt"), "yellow", false);
        string input = terminal.GetInputSync("");

        if (int.TryParse(input, out int itemIndex) && itemIndex > 0 && itemIndex <= unidentifiedItems.Count)
        {
            var (idKingTax, idCityTax, idTotalWithTax) = CityControlSystem.CalculateTaxedPrice(identifyCost);

            if (player.Gold < idTotalWithTax)
            {
                DisplayMessage(Loc.Get("ui.not_enough_gold_identify"), "red");
                return;
            }

            var item = unidentifiedItems[itemIndex - 1];
            string unidName = LootGenerator.GetUnidentifiedName(item);
            CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.identification_label"), identifyCost);
            DisplayMessage(Loc.Get("magic_shop.identify_confirm", unidName, $"{idTotalWithTax:N0}"), "yellow", false);
            // v1.1.15: yesno-convert-a, strict (Y/N)
            bool confirm = await terminal.AskYesNoAsync("");
            DisplayMessage("");

            if (confirm)
            {
                player.Gold -= idTotalWithTax;
                CityControlSystem.Instance.ProcessSaleTax(identifyCost);
                item.IsIdentified = true;

                DisplayMessage(Loc.Get("magic_shop.identify_ritual", _ownerName), "gray");
                DisplayMessage("");
                DisplayMessage(Loc.Get("magic_shop.identify_result", ItemNames.Display(item)), "bright_green");
                DisplayMessage("");

                // Show full item details
                DisplayItemDetails(item);
            }
        }
    }
    
    private void DisplayItemDetails(Item item)
    {
        WriteSectionHeader(Loc.Get("magic_shop.item_properties"), "cyan");
        DisplayMessage($"{Loc.Get("ui.name_label")}: {ItemNames.Display(item)}", "white");
        DisplayMessage($"{Loc.Get("ui.value_label")}: {item.Value:N0} {Loc.Get("shop.gold_crowns")}", "yellow");
        
        if (item.Strength != 0) DisplayMessage($"{Loc.Get("ui.stat_strength")}: {(item.Strength > 0 ? "+" : "")}{item.Strength}", "green");
        if (item.Defence != 0) DisplayMessage($"{Loc.Get("ui.stat_defense")}: {(item.Defence > 0 ? "+" : "")}{item.Defence}", "green");
        if (item.Attack != 0) DisplayMessage($"{Loc.Get("ui.stat_attack")}: {(item.Attack > 0 ? "+" : "")}{item.Attack}", "green");
        if (item.Dexterity != 0) DisplayMessage($"{Loc.Get("ui.stat_dexterity")}: {(item.Dexterity > 0 ? "+" : "")}{item.Dexterity}", "green");
        if (item.Wisdom != 0) DisplayMessage($"{Loc.Get("ui.stat_wisdom")}: {(item.Wisdom > 0 ? "+" : "")}{item.Wisdom}", "green");
        if (item.MagicProperties.Mana != 0) DisplayMessage($"{Loc.Get("ui.stat_mana")}: {(item.MagicProperties.Mana > 0 ? "+" : "")}{item.MagicProperties.Mana}", "blue");
        
        if (item.StrengthRequired > 0) DisplayMessage($"{Loc.Get("ui.str_required")}: {item.StrengthRequired}", "red");
        
        // Disease curing
        if (item.MagicProperties.DiseaseImmunity != CureType.None)
        {
            string cureText = item.MagicProperties.DiseaseImmunity switch
            {
                CureType.All => Loc.Get("magic_shop.cures_all"),
                CureType.Blindness => Loc.Get("magic_shop.cures_blindness"),
                CureType.Plague => Loc.Get("magic_shop.cures_plague"),
                CureType.Smallpox => Loc.Get("magic_shop.cures_smallpox"),
                CureType.Measles => Loc.Get("magic_shop.cures_measles"),
                CureType.Leprosy => Loc.Get("magic_shop.cures_leprosy"),
                _ => ""
            };
            DisplayMessage(cureText, "green");
        }
        
        // Restrictions
        if (item.OnlyForGood) DisplayMessage(Loc.Get("shop.alignment_good_only"), "blue");
        if (item.OnlyForEvil) DisplayMessage(Loc.Get("shop.alignment_evil_only"), "red");
        if (item.IsCursed) DisplayMessage(Loc.Get("shop.cursed_warning", ItemNames.Display(item)), "darkred");
    }
    
    private void BuyHealingPotions(Character player)
    {
        DisplayMessage("");

        // Calculate potion price with all modifiers (alignment, world events, faction, city, loyalty)
        long potionPrice = ApplyAllPriceModifiers(GameConfig.GetHealingPotionCost(player.Level), player);
        var (_, _, hpPotionUnitWithTax) = CityControlSystem.CalculateTaxedPrice(potionPrice);
        int maxPotionsCanBuy = hpPotionUnitWithTax > 0 ? (int)(player.Gold / hpPotionUnitWithTax) : 0;
        int maxPotionsCanCarry = player.MaxPotions - (int)player.Healing;
        int maxPotions = Math.Min(maxPotionsCanBuy, maxPotionsCanCarry);

        if (player.Gold < hpPotionUnitWithTax)
        {
            DisplayMessage(Loc.Get("ui.not_enough_gold"), "red");
            return;
        }

        if (player.Healing >= player.MaxPotions)
        {
            DisplayMessage(Loc.Get("shop.max_potions"), "red");
            return;
        }

        if (maxPotions <= 0)
        {
            DisplayMessage(Loc.Get("shop.cant_afford_potions"), "red");
            return;
        }

        DisplayMessage(Loc.Get("magic_shop.potion_price", $"{potionPrice:N0}"), "gray");
        DisplayMessage(Loc.Get("magic_shop.potion_gold", $"{player.Gold:N0}"), "gray");
        DisplayMessage(Loc.Get("magic_shop.potion_current", $"{player.Healing}", $"{player.MaxPotions}"), "gray");
        DisplayMessage("");

        DisplayMessage(Loc.Get("magic_shop.potion_how_many", $"{maxPotions}"), "yellow", false);
        string input = terminal.GetInputSync("");

        if (int.TryParse(input, out int quantity) && quantity > 0 && quantity <= maxPotions)
        {
            long totalCost = quantity * potionPrice;
            var (hpKingTax, hpCityTax, hpTotalWithTax) = CityControlSystem.CalculateTaxedPrice(totalCost);

            if (player.Gold >= hpTotalWithTax)
            {
                CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.healing_potions"), totalCost);
                player.Gold -= hpTotalWithTax;
                player.Healing += quantity;
                SmugglersCache.Spend(player);   // 1.3.10 (P6)

                // Process city tax share from this sale
                CityControlSystem.Instance.ProcessSaleTax(totalCost);

                DisplayMessage(Loc.Get("magic_shop.potion_deal", "Ravanella", $"{quantity}"), "green");
                DisplayMessage(Loc.Get("magic_shop.potion_total", $"{hpTotalWithTax:N0}"), "gray");

                player.Statistics?.RecordGoldSpent(hpTotalWithTax);
                player.Statistics?.RecordMagicShopPurchase(hpTotalWithTax);
            }
            else
            {
                DisplayMessage(Loc.Get("magic_shop.potion_no_gold", _ownerName), "red");
            }
        }
        else
        {
            DisplayMessage(Loc.Get("ui.cancelled"), "red");
        }
    }
    
    // Legacy TalkToOwner removed in v0.26.0 - replaced by TalkToOwnerEnhanced [T]

    /// <summary>
    /// List magic items organized by category with pagination
    /// </summary>
    // Legacy ListMagicItemsByCategory removed in v0.26.0 - replaced by modern Accessory Shop [A]

    /// <summary>
    /// Remove curse from an item - expensive but essential service
    /// </summary>
    private async Task RemoveCurse(Character player)
    {
        terminal.ClearScreen();   // 1.3.11 (R10): a new page, not rows under the shop menu
        DisplayMessage("");
        WriteSectionHeader(Loc.Get("magic_shop.curse_removal"), "magenta");
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.curse_intro_1", _ownerName), "gray");
        DisplayMessage(Loc.Get("magic_shop.curse_intro_2"), "cyan");
        DisplayMessage(Loc.Get("magic_shop.curse_intro_3"), "cyan");
        DisplayMessage("");

        // Find cursed items in player inventory (backpack)
        var cursedItems = player.Inventory.Where(i => i.IsCursed).ToList();

        // Find cursed equipment WORN by the player
        var cursedPlayerGear = new List<(EquipmentSlot slot, Equipment equip)>();
        foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
        {
            if (slot == EquipmentSlot.None) continue;
            var equip = player.GetEquipment(slot);
            if (equip != null && equip.IsCursed)
                cursedPlayerGear.Add((slot, equip));
        }

        // Find cursed equipment on companions and NPC teammates
        var cursedTeamGear = new List<(string ownerName, EquipmentSlot slot, Equipment equip)>();

        // Check active companions
        if (CompanionSystem.Instance != null)
        {
            foreach (var companion in CompanionSystem.Instance.GetActiveCompanions())
            {
                foreach (var kvp in companion.EquippedItems)
                {
                    var equip = EquipmentDatabase.GetById(kvp.Value);
                    if (equip != null && equip.IsCursed)
                        cursedTeamGear.Add((companion.Name, kvp.Key, equip));
                }
            }
        }

        // Check NPC teammates (recruited NPCs in player's dungeon party)
        if (NPCSpawnSystem.Instance != null)
        {
            foreach (var npc in NPCSpawnSystem.Instance.ActiveNPCs)
            {
                if (!npc.IsDead && !string.IsNullOrEmpty(npc.Team) &&
                    !string.IsNullOrEmpty(currentPlayer.Team) && npc.Team == currentPlayer.Team)
                {
                    foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
                    {
                        if (slot == EquipmentSlot.None) continue;
                        var equip = npc.GetEquipment(slot);
                        if (equip != null && equip.IsCursed)
                            cursedTeamGear.Add((npc.DisplayName, slot, equip));
                    }
                }
            }
        }

        if (cursedItems.Count == 0 && cursedPlayerGear.Count == 0 && cursedTeamGear.Count == 0)
        {
            DisplayMessage(Loc.Get("magic_shop.no_cursed_items"), "gray");
            DisplayMessage(Loc.Get("magic_shop.curse_fortunate"), "cyan");
            return;
        }

        int displayNum = 0;

        // v0.57.9 (Lumina report): list now shows the *taxed* total (the price the
        // player will actually be charged), not the pre-tax base. Previously the list
        // showed e.g. "261,200 gold" while the gold-check at click time used the
        // tax-inclusive ~300,400 — so a player with 300,000 gold saw "you can afford
        // it" prices but kept getting "you lack the gold" rejections with no
        // explanation. Now the listed number IS the number that gets compared
        // against player.Gold, and the listed total matches the confirmation prompt.
        // List player's cursed backpack items
        if (cursedItems.Count > 0)
        {
            DisplayMessage(Loc.Get("magic_shop.cursed_items_list"), "darkred");
            for (int i = 0; i < cursedItems.Count; i++)
            {
                displayNum++;
                var item = cursedItems[i];
                long removalCost = CalculateCurseRemovalCost(item, player);
                var (_, _, listedTotal) = CityControlSystem.CalculateTaxedPrice(removalCost);
                DisplayMessage(Loc.Get("magic_shop.cursed_item_entry", $"{displayNum}", ItemNames.Display(item), $"{listedTotal:N0}"), "red");
                DisplayCurseDetails(item);
            }
        }

        // List player's cursed EQUIPPED items
        if (cursedPlayerGear.Count > 0)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.cursed_worn_list"), "darkred");
            for (int i = 0; i < cursedPlayerGear.Count; i++)
            {
                displayNum++;
                var (slot, equip) = cursedPlayerGear[i];
                long removalCost = CalculateEquipmentCurseRemovalCost(equip);
                var (_, _, listedTotal) = CityControlSystem.CalculateTaxedPrice(removalCost);
                DisplayMessage(Loc.Get("magic_shop.cursed_worn_entry", $"{displayNum}", ItemNames.Display(equip), slot.GetDisplayName(), $"{listedTotal:N0}"), "red");
                DisplayEquipmentCurseDetails(equip);
            }
        }

        // List team members' cursed equipment
        if (cursedTeamGear.Count > 0)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.cursed_team_list"), "darkred");
            for (int i = 0; i < cursedTeamGear.Count; i++)
            {
                displayNum++;
                var (ownerName, slot, equip) = cursedTeamGear[i];
                long removalCost = CalculateEquipmentCurseRemovalCost(equip);
                var (_, _, listedTotal) = CityControlSystem.CalculateTaxedPrice(removalCost);
                DisplayMessage(Loc.Get("magic_shop.cursed_team_entry", $"{displayNum}", ItemNames.Display(equip), ownerName, slot.GetDisplayName(), $"{listedTotal:N0}"), "red");
                DisplayEquipmentCurseDetails(equip);
            }
        }

        int totalEntries = displayNum;

        DisplayMessage("");
        var input = await terminal.GetInput(Loc.Get("magic_shop.uncurse_prompt"));

        if (!int.TryParse(input, out int itemIndex) || itemIndex <= 0 || itemIndex > totalEntries)
            return;

        // Determine which category this selection falls into
        if (itemIndex <= cursedItems.Count)
        {
            // Player backpack item
            var targetItem = cursedItems[itemIndex - 1];
            await RemoveCurseFromPlayerItem(player, targetItem);
        }
        else if (itemIndex <= cursedItems.Count + cursedPlayerGear.Count)
        {
            // Player equipped item
            int gearIdx = itemIndex - cursedItems.Count - 1;
            var (slot, targetEquip) = cursedPlayerGear[gearIdx];
            await RemoveCurseFromTeamEquipment(player, player.DisplayName, slot, targetEquip);
        }
        else
        {
            // Team member equipment
            int teamIdx = itemIndex - cursedItems.Count - cursedPlayerGear.Count - 1;
            var (ownerName, slot, targetEquip) = cursedTeamGear[teamIdx];
            await RemoveCurseFromTeamEquipment(player, ownerName, slot, targetEquip);
        }
    }

    // Remove the 125% curse boost, then keep 80% of the original power.
    // Keep the order and single precision of both steps before truncating.
    private static int PurifiedPower(int power) => (int)(power / 1.25f * 0.80f);

    private void PreviewPurification(string stat, int before, int after) =>
        DisplayMessage(Loc.Get("magic_shop.curse_preview", stat, before, after), "yellow");

    private async Task RemoveCurseFromPlayerItem(Character player, Item targetItem)
    {
        long cost = CalculateCurseRemovalCost(targetItem, player);
        var (curseKingTax, curseCityTax, curseTotalWithTax) = CityControlSystem.CalculateTaxedPrice(cost);

        if (player.Gold < curseTotalWithTax)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.curse_no_gold"), "cyan");
            // v0.57.9 (Lumina report): show the actual shortfall so the player can
            // see exactly how much more gold is needed instead of guessing whether
            // they're 1 gold short or 50,000 short.
            DisplayMessage(Loc.Get("magic_shop.curse_short_by", $"{curseTotalWithTax:N0}", $"{player.Gold:N0}", $"{curseTotalWithTax - player.Gold:N0}"), "darkgray");
            DisplayMessage(Loc.Get("magic_shop.curse_remains"), "red");
            return;
        }

        DisplayMessage("");
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.curse_removal"), cost);

        // Quote the exact values we will apply on acceptance. A backpack shield
        // keeps its separate shield bonus, even when its armor changes.
        int penalty = Math.Max(5, targetItem.Attack / 10);
        int attack = targetItem.Attack;
        int armor = targetItem.Armor;
        int strength = targetItem.Strength + penalty / 2;
        int hp = targetItem.HP;
        if (targetItem.Type == ObjType.Weapon)
        {
            attack = PurifiedPower(attack);
            PreviewPurification(Loc.Get("ui.weapon_power"), targetItem.Attack, attack);
        }
        else if (targetItem.Type is ObjType.Body or ObjType.Shield
                 or ObjType.Head or ObjType.Arms or ObjType.Hands or ObjType.Legs
                 or ObjType.Feet or ObjType.Waist or ObjType.Face or ObjType.Abody)
        {
            armor = PurifiedPower(armor);
            if (targetItem.Type != ObjType.Shield || targetItem.Armor != 0)
                PreviewPurification(Loc.Get("ui.armor_class"), targetItem.Armor, armor);
            if (targetItem.Type == ObjType.Shield && targetItem.ShieldBonus > 0)
                PreviewPurification(Loc.Get("magic_shop.shield_bonus"), targetItem.ShieldBonus, targetItem.ShieldBonus);
        }
        else if (targetItem.Type is ObjType.Fingers or ObjType.Neck)
        {
            // A backpack accessory uses a different boost, after restoring Strength.
            strength = (int)(strength / 1.3f * 0.80f);
            hp = (int)(hp / 1.3f * 0.80f);
            PreviewPurification(Loc.Get("ui.stat_strength"), targetItem.Strength, strength);
            PreviewPurification(Loc.Get("ui.max_hp"), targetItem.HP, hp);
        }

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (await terminal.AskYesNoAsync(UIHelper.PromptRows(terminal, Loc.Get("magic_shop.curse_confirm", ItemNames.Display(targetItem), $"{curseTotalWithTax:N0}"))))
        {
            player.Gold -= curseTotalWithTax;
            CityControlSystem.Instance.ProcessSaleTax(cost);

            // Dramatic curse removal scene
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.curse_scene_1", _ownerName, ItemNames.Display(targetItem)), "gray");
            DisplayMessage(Loc.Get("magic_shop.curse_scene_2"), "gray");
            await Pacing.Wait(500);
            DisplayMessage(Loc.Get("magic_shop.curse_scene_3"), "magenta");
            await Pacing.Wait(500);
            DisplayMessage(Loc.Get("magic_shop.curse_scene_4"), "white");
            await Pacing.Wait(300);
            DisplayMessage(Loc.Get("magic_shop.curse_scene_5"), "dark_yellow");
            DisplayMessage("");

            // Remove the curse
            targetItem.IsCursed = false;
            targetItem.Cursed = false;

            // Reverse curse stat penalties (mirrors LootGenerator.ApplyCursePenalties)
            targetItem.Strength = strength;
            targetItem.HP = hp;
            targetItem.Attack = attack;
            targetItem.Armor = armor;
            targetItem.Dexterity += penalty / 3;
            targetItem.Wisdom += penalty / 3;
            // Remove all negative stat LootEffects from curse (ApplyCursePenalties adds negative CON)
            targetItem.LootEffects.RemoveAll(e => PurifiedEffect(e) != null);

            // Value partially restored (curse halved it, purification recovers most but not all)
            targetItem.Value = (long)(targetItem.Value * 1.6); // 80% of original value (was halved, now x1.6)

            // Clean up curse-related name prefix, add "Purified" tag. v1.2.5: a name stored in another
            // language (a drop rolled before 1.2.5) gets that language's words (ItemNames.PurifiedName)
            if (targetItem.Name.StartsWith("Cursed "))
                targetItem.Name = "Purified " + targetItem.Name.Substring(7);
            else
                targetItem.Name = ItemNames.PurifiedName(targetItem.Name);

            // Fix curse description. v1.2.5: the item was cursed (its flag), so its curse line, in whatever
            // language it was stored, becomes the English purified line (shown by LootGenerator.DescriptionLine)
            if (targetItem.Description != null && targetItem.Description.Count > 1 &&
                !string.IsNullOrEmpty(targetItem.Description[1]))
                targetItem.Description[1] = LootGenerator.PurifiedLine;

            // Fix any negative magic resistance
            if (targetItem.MagicProperties.MagicResistance < 0)
                targetItem.MagicProperties.MagicResistance = Math.Abs(targetItem.MagicProperties.MagicResistance) / 2;

            DisplayMessage(Loc.Get("magic_shop.curse_success", ItemNames.Display(targetItem)), "bright_green");
            DisplayMessage(Loc.Get("magic_shop.curse_aftermath_1"), "cyan");
            DisplayMessage(Loc.Get("magic_shop.curse_aftermath_2"), "cyan");
            DisplayMessage(Loc.Get("magic_shop.curse_aftermath_3"), "cyan");

            player.Statistics?.RecordGoldSpent(curseTotalWithTax);
            player.Statistics?.RecordMagicShopPurchase(curseTotalWithTax);

            // Special Ocean lore for certain items
            if (targetItem.Name.Contains("Drowned") || targetItem.Name.Contains("Ocean") || targetItem.Name.Contains("Deep"))
            {
                DisplayMessage("");
                DisplayMessage(Loc.Get("shop.ocean_flavor"), "magenta");
                DisplayMessage(Loc.Get("magic_shop.ocean_homesick"), "magenta");
            }
        }
    }

    private async Task RemoveCurseFromTeamEquipment(Character player, string ownerName, EquipmentSlot slot, Equipment targetEquip)
    {
        long cost = CalculateEquipmentCurseRemovalCost(targetEquip);
        var (curseKingTax, curseCityTax, curseTotalWithTax) = CityControlSystem.CalculateTaxedPrice(cost);

        if (player.Gold < curseTotalWithTax)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.curse_no_gold"), "cyan");
            DisplayMessage(Loc.Get("magic_shop.curse_short_by", $"{curseTotalWithTax:N0}", $"{player.Gold:N0}", $"{curseTotalWithTax - player.Gold:N0}"), "darkgray");
            DisplayMessage(Loc.Get("magic_shop.curse_remains"), "red");
            return;
        }

        DisplayMessage("");
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.curse_removal"), cost);

        // Worn gear can have more than one power. Each positive one takes the cut.
        int penalty = Math.Max(5, Math.Max(targetEquip.WeaponPower, targetEquip.ArmorClass) / 10);
        int strength = targetEquip.StrengthBonus + penalty / 2;
        int hp = targetEquip.MaxHPBonus + penalty * 2;
        int weapon = targetEquip.WeaponPower;
        int armor = targetEquip.ArmorClass;
        int shield = targetEquip.ShieldBonus;
        if (weapon > 0)
        {
            weapon = PurifiedPower(weapon);
            PreviewPurification(Loc.Get("ui.weapon_power"), targetEquip.WeaponPower, weapon);
        }
        if (armor > 0)
        {
            armor = PurifiedPower(armor);
            PreviewPurification(Loc.Get("ui.armor_class"), targetEquip.ArmorClass, armor);
        }
        if (shield > 0)
        {
            shield = PurifiedPower(shield);
            PreviewPurification(Loc.Get("magic_shop.shield_bonus"), targetEquip.ShieldBonus, shield);
        }
        if (slot is EquipmentSlot.LFinger or EquipmentSlot.RFinger or EquipmentSlot.Neck)
        {
            PreviewPurification(Loc.Get("ui.stat_strength"), targetEquip.StrengthBonus, strength);
            PreviewPurification(Loc.Get("ui.max_hp"), targetEquip.MaxHPBonus, hp);
        }

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (await terminal.AskYesNoAsync(UIHelper.PromptRows(terminal, Loc.Get("magic_shop.curse_confirm_team", ownerName, ItemNames.Display(targetEquip), $"{curseTotalWithTax:N0}"))))
        {
            player.Gold -= curseTotalWithTax;
            CityControlSystem.Instance.ProcessSaleTax(cost);

            // Dramatic curse removal scene
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.curse_team_scene_1", _ownerName, ownerName, ItemNames.Display(targetEquip)), "gray");
            DisplayMessage(Loc.Get("magic_shop.curse_scene_2"), "gray");
            await Pacing.Wait(500);
            DisplayMessage(Loc.Get("magic_shop.curse_scene_3"), "magenta");
            await Pacing.Wait(500);
            DisplayMessage(Loc.Get("magic_shop.curse_scene_4"), "white");
            await Pacing.Wait(300);
            DisplayMessage(Loc.Get("magic_shop.curse_scene_5"), "dark_yellow");
            DisplayMessage("");

            // Remove the curse from equipment
            targetEquip.IsCursed = false;

            // Reverse curse stat penalties (adapted for Equipment properties)
            targetEquip.StrengthBonus = strength;
            targetEquip.DexterityBonus += penalty / 3;
            targetEquip.WisdomBonus += penalty / 3;
            targetEquip.MaxHPBonus = hp;
            targetEquip.WeaponPower = weapon;
            targetEquip.ArmorClass = armor;
            targetEquip.ShieldBonus = shield;

            // Value partially restored
            targetEquip.Value = (long)(targetEquip.Value * 1.6);

            // Clean up name. v1.2.5: a name stored in another language gets that language's words
            if (targetEquip.Name.StartsWith("Cursed "))
                targetEquip.Name = "Purified " + targetEquip.Name.Substring(7);
            else
                targetEquip.Name = ItemNames.PurifiedName(targetEquip.Name);

            // Fix any negative magic resistance
            if (targetEquip.MagicResistance < 0)
                targetEquip.MagicResistance = Math.Abs(targetEquip.MagicResistance) / 2;

            DisplayMessage(Loc.Get("magic_shop.curse_team_success", ownerName, ItemNames.Display(targetEquip)), "bright_green");
            DisplayMessage(Loc.Get("magic_shop.curse_aftermath_1"), "cyan");
            DisplayMessage(Loc.Get("magic_shop.curse_aftermath_2"), "cyan");
            DisplayMessage(Loc.Get("magic_shop.curse_team_relieved", ownerName), "cyan");

            player.Statistics?.RecordGoldSpent(curseTotalWithTax);
            player.Statistics?.RecordMagicShopPurchase(curseTotalWithTax);
        }
    }

    private long CalculateEquipmentCurseRemovalCost(Equipment equip)
    {
        long baseCost = equip.Value * 2;
        int cursePower = 0;
        if (equip.StrengthBonus < 0) cursePower += Math.Abs(equip.StrengthBonus) * 100;
        if (equip.DefenceBonus < 0) cursePower += Math.Abs(equip.DefenceBonus) * 100;
        if (equip.DexterityBonus < 0) cursePower += Math.Abs(equip.DexterityBonus) * 100;
        if (equip.WisdomBonus < 0) cursePower += Math.Abs(equip.WisdomBonus) * 100;
        baseCost += cursePower;
        return Math.Max(500, baseCost);
    }

    private void DisplayEquipmentCurseDetails(Equipment equip) =>
        DisplayCurseStats(equip.StrengthBonus, equip.DexterityBonus, equip.WisdomBonus,
            equip.MaxHPBonus, equip.MagicResistance);

    // Only the backpack path strips separate negative effects. Worn bonuses
    // are already combined, and purification does not touch their Constitution.
    private static string? PurifiedEffect((int EffectType, int Value) effect) =>
        effect.Value >= 0 ? null : (LootGenerator.SpecialEffect)effect.EffectType switch
        {
            LootGenerator.SpecialEffect.Constitution => "ui.stat_con",
            LootGenerator.SpecialEffect.Intelligence => "ui.stat_int",
            LootGenerator.SpecialEffect.AllStats => "item.effect.all_stats.name",
            _ => null
        };

    private void DisplayCurseStats(int strength, int dexterity, int wisdom, int hp, int resistance,
        List<(int EffectType, int Value)>? effects = null)
    {
        var negatives = new List<string>();
        void Add(string key, int value)
        {
            if (value < 0) negatives.Add($"{Loc.Get(key)}{value}");
        }
        Add("ui.stat_str", strength);
        Add("ui.stat_dex", dexterity);
        Add("ui.stat_wis", wisdom);
        Add("ui.stat_hp", hp);
        Add("ui.stat_mr", resistance);
        if (effects != null)
            foreach (var effect in effects)
                if (PurifiedEffect(effect) is string key) Add(key, effect.Value);

        if (negatives.Count > 0)
            DisplayMessage($"     {Loc.Get("magic_shop.curse_effect", string.Join(", ", negatives))}", "darkred");
    }

    private long CalculateCurseRemovalCost(Item item, Character player)
    {
        // Base cost is 2x the item's value
        long baseCost = item.Value * 2;

        // Powerful curses cost more (items with big negative stats)
        int cursePower = 0;
        if (item.Strength < 0) cursePower += Math.Abs(item.Strength) * 100;
        if (item.Defence < 0) cursePower += Math.Abs(item.Defence) * 100;
        if (item.Dexterity < 0) cursePower += Math.Abs(item.Dexterity) * 100;
        if (item.Wisdom < 0) cursePower += Math.Abs(item.Wisdom) * 100;

        baseCost += cursePower;

        // Minimum cost
        return Math.Max(500, baseCost);
    }

    private void DisplayCurseDetails(Item item)
    {
        DisplayCurseStats(item.Strength, item.Dexterity, item.Wisdom,
            item.Type is ObjType.Fingers or ObjType.Neck ? item.HP : 0,
            item.MagicProperties.MagicResistance, item.LootEffects);

        if (HasLoreDescription(item))
            DisplayMessage($"     \"{LootGenerator.DescriptionLine(item.Description[0])}\"", "gray");   // v1.2.5: in the reader's language
    }

    /// <summary>
    /// Helper to check if an item has a lore description
    /// </summary>
    private bool HasLoreDescription(Item item)
    {
        return item.Description != null &&
               item.Description.Count > 0 &&
               !string.IsNullOrEmpty(item.Description[0]);
    }

    /// <summary>
    /// Buy a Dungeon Reset Scroll to reset a dungeon floor's monsters.
    /// Permanently cleared floors (seal / secret boss) and Old God boss floors
    /// are excluded — those cannot be rolled back by a scroll.
    /// </summary>
    private async Task BuyDungeonResetScroll(Character player)
    {
        // Floors that must never be scroll-resettable:
        //   • IsPermanentlyClear  → seal floors (15,30,45,60,80,99) and secret-boss floors
        //   • Old God boss floors → hard progression gates that guard story content
        // v0.60.8: use the central DungeonLocation.OldGodFloors constant rather
        // than duplicating the literal here.

        terminal.ClearScreen();   // 1.3.11 (R10): a new page, not rows under the shop menu
        DisplayMessage("");
        WriteSectionHeader(Loc.Get("magic_shop.reset_scroll_header"), "magenta");
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.reset_scroll_intro1", _ownerName), "gray");
        DisplayMessage(Loc.Get("magic_shop.reset_scroll_intro2"), "cyan");
        DisplayMessage(Loc.Get("magic_shop.reset_scroll_intro3"), "cyan");
        DisplayMessage(Loc.Get("magic_shop.reset_scroll_intro4"), "cyan");
        DisplayMessage("");

        // Floors eligible for reset: cleared at least once, not permanently clear,
        // not already respawning naturally, and not an Old God or special floor.
        var clearedFloors = player.DungeonFloorStates
            .Where(kvp => kvp.Value.EverCleared
                && !kvp.Value.IsPermanentlyClear
                && !kvp.Value.ShouldRespawn()
                && !DungeonLocation.OldGodFloors.Contains(kvp.Key))
            .OrderBy(kvp => kvp.Key)
            .ToList();

        if (clearedFloors.Count == 0)
        {
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_no_eligible"), "gray");
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_no_eligible_hint"), "cyan");
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_no_eligible_come_back"), "cyan");
            return;
        }

        long scrollPrice = CalculateResetScrollPrice(player.Level);
        var (scrollKingTax, scrollCityTax, scrollTotalWithTax) = CityControlSystem.CalculateTaxedPrice(scrollPrice);

        DisplayMessage(Loc.Get("magic_shop.reset_scroll_price", scrollPrice.ToString("N0")), "yellow");
        DisplayMessage(Loc.Get("magic_shop.reset_scroll_you_have", player.Gold.ToString("N0")), "gray");
        DisplayMessage("");

        if (player.Gold < scrollTotalWithTax)
        {
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_too_expensive"), "red");
            return;
        }

        DisplayMessage(Loc.Get("magic_shop.reset_scroll_floors_avail"), "cyan");
        for (int i = 0; i < clearedFloors.Count; i++)
        {
            var floor = clearedFloors[i];
            var timeUntilRespawn = floor.Value.TimeUntilRespawn();
            int minsLeft = (int)Math.Ceiling(timeUntilRespawn.TotalMinutes);
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_floor_entry", (i + 1).ToString(), floor.Key.ToString(), minsLeft.ToString()), "white");
        }

        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.reset_scroll_prompt"), "yellow", false);
        string input = await terminal.GetInput("");

        if (!int.TryParse(input, out int floorChoice) || floorChoice <= 0 || floorChoice > clearedFloors.Count)
        {
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_cancelled"), "gray");
            return;
        }

        var selectedFloor = clearedFloors[floorChoice - 1];

        DisplayMessage("");
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.reset_scroll_tax_label"), scrollPrice);
        DisplayMessage(Loc.Get("magic_shop.reset_scroll_confirm", selectedFloor.Key.ToString(), scrollTotalWithTax.ToString("N0")), "yellow", false);
        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (await terminal.AskYesNoAsync(""))
        {
            player.Gold -= scrollTotalWithTax;
            CityControlSystem.Instance.ProcessSaleTax(scrollPrice);

            // Mark the floor as needing respawn by back-dating LastVisitedAt past
            // the RESPAWN_HOURS window — ShouldRespawn() checks that field.
            selectedFloor.Value.LastVisitedAt =
                DateTime.Now.AddHours(-(DungeonFloorState.RESPAWN_HOURS + 1));

            // Also directly clear room states so monsters are present immediately
            // on the next visit regardless of the ShouldRespawn path.
            foreach (var room in selectedFloor.Value.RoomStates.Values)
                room.IsCleared = false;

            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_unfurl1", _ownerName), "gray");
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_unfurl2"), "magenta");
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_success", selectedFloor.Key.ToString()), "bright_green");
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_success_desc"), "cyan");
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_success_flavor"), "gray");

            // Persist the reset (and the gold spent) immediately so it survives an
            // unexpected disconnect before the shop loop's next autosave (issue #108).
            // DungeonFloorStates rides the player save blob; SaveCurrentGame is the
            // online-aware persistence path used elsewhere for important state changes.
            await GameEngine.Instance.SaveCurrentGame();
        }
        else
        {
            DisplayMessage(Loc.Get("magic_shop.reset_scroll_decline"), "gray");
        }
    }

    /// <summary>
    /// Calculate the price of a dungeon reset scroll based on player level.
    /// Uses a quadratic curve (1000 + level² × 5) so low-level players
    /// pay a manageable amount while high-level players pay proportionally more.
    /// Level  10 →   1,500 gold
    /// Level  20 →   3,000 gold
    /// Level  50 →  13,500 gold
    /// Level  83 →  35,445 gold
    /// Level 100 →  51,000 gold
    /// </summary>
    private static long CalculateResetScrollPrice(int playerLevel)
        => 1000 + (playerLevel * playerLevel * 5L);

    /// <summary>
    /// Get current magic shop owner name
    /// </summary>
    public static string GetOwnerName()
    {
        return _ownerName;
    }
    
    /// <summary>
    /// Set magic shop owner name (from configuration)
    /// </summary>
    public static void SetOwnerName(string name)
    {
        if (!string.IsNullOrEmpty(name))
        {
            _ownerName = name;
        }
    }
    
    // Note: SetIdentificationCost is no longer used - identification cost now scales dynamically with player level
    // See GetIdentificationCost() method
    
    
    private void DisplayMessage(string message, string color = "white", bool newLine = true)
    {
        if (newLine)
            WrappedLine(message, color);
        else
            terminal.Write(message, color);
    }

    /// <summary>v1.2.5: a line that fits 79 columns is written as is; a wider one (a long item or NPC name,
    /// a longer translation) wraps at spaces, each later row under the text after the line's leading spaces.</summary>
    private void WrappedLine(string message, string color = "white")
    {
        foreach (var row in WrapRows(message))
            terminal.WriteLine(row, color);
    }

    internal static List<string> WrapRows(string message)
    {
        if (UIHelper.VisibleLength(message) <= UIHelper.WrapWidth) return new List<string> { message };
        string body = message.TrimStart(' ');
        string indent = new string(' ', Math.Min(message.Length - body.Length, 8));
        return UIHelper.WordWrap(body, UIHelper.WrapWidth - indent.Length).Select(r => indent + r).ToList();
    }

    /// <summary>v1.2.5: a translated template (fetched with "{0}", "{1}"... as its arguments, so the placeholders
    /// stay in place) whose {0}, {1}... are written in their own colours and the rest in
    /// baseColor, so a language can put the names in its own order; word-wrapped at 79 columns, later rows under
    /// the text after indent.</summary>
    private void WriteTemplate(string indent, string template, string baseColor, params (string text, string color)[] args)
    {
        foreach (var row in TemplateRows(indent, template, baseColor, args))
        {
            foreach (var (text, color) in row)
            {
                terminal.SetColor(color);
                terminal.Write(text);
            }
            terminal.WriteLine("");
        }
    }

    internal static List<List<(string text, string color)>> TemplateRows(string indent, string template, string baseColor,
        params (string text, string color)[] args)
    {
        var pieces = new List<(string text, string color)>();
        int pos = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(template, @"\{(\d+)\}"))
        {
            if (m.Index > pos) pieces.Add((template.Substring(pos, m.Index - pos), baseColor));
            int a = int.Parse(m.Groups[1].Value);
            pieces.Add(a < args.Length ? args[a] : (m.Value, baseColor));
            pos = m.Index + m.Length;
        }
        if (pos < template.Length) pieces.Add((template.Substring(pos), baseColor));

        // Words (split at spaces) keep the colour of each of their parts.
        var words = new List<List<(string text, string color)>>();
        var cur = new List<(string text, string color)>();
        foreach (var (text, color) in pieces)
        {
            var parts = text.Split(' ');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) { words.Add(cur); cur = new(); }
                if (parts[i].Length > 0) cur.Add((parts[i], color));
            }
        }
        words.Add(cur);

        var rows = new List<List<(string text, string color)>>();
        var row = new List<(string text, string color)> { (indent, baseColor) };
        int len = indent.Length;
        bool empty = true;
        foreach (var w in words.Where(w => w.Count > 0))
        {
            int wl = w.Sum(p => p.text.Length);
            if (!empty && len + 1 + wl > UIHelper.WrapWidth)
            {
                rows.Add(row);
                row = new() { (indent, baseColor) };
                len = indent.Length;
                empty = true;
            }
            if (!empty) { row.Add((" ", baseColor)); len++; }
            row.AddRange(w);
            len += wl;
            empty = false;
        }
        rows.Add(row);
        return rows;
    }

    /// <summary>v1.2.5: a menu section row, "  ═══ Shopping ═══" and the right column's title from column 40.</summary>
    internal static string MenuSectionRow(string leftKey, string rightKey)
    {
        string left = $"  ═══ {Loc.Get(leftKey)} ═══";
        return TextWidth.PadRight(left, 40) + $"═══ {Loc.Get(rightKey)} ═══";
    }

    /// <summary>v1.2.5: "[K]label" from a whole-word label: "[E]nchant Equipment" when the label starts with the
    /// key letter, "[1] Rings" otherwise (BaseLocation.MenuKeyLabel). The key letters stay the typed commands.</summary>
    private void WriteMenuKey(string key, string keyColor, string label)
    {
        var (letter, tail) = MenuKeyLabel(key, label);
        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor(keyColor);
        terminal.Write(letter);
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("white");
        terminal.Write(tail);
    }

    private void WriteMenuRow(string key1, string color1, string label1, string key2, string color2, string label2)
    {
        // Fixed-width two-column layout: left column 38 chars, right column starts at position 39
        terminal.Write("  ");
        WriteMenuKey(key1, color1, label1);
        // Calculate visible chars used: 2 (indent) + 3 ([X]) + the label after the key
        int leftUsed = 2 + 3 + MenuKeyLabel(key1, label1).Tail.Length;
        int padding = Math.Max(1, 40 - leftUsed);
        terminal.Write(new string(' ', padding));
        WriteMenuKey(key2, color2, label2);
        terminal.WriteLine("");
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // EQUIPMENT ENCHANTING - Enchant equipped weapons and armor
    // ═══════════════════════════════════════════════════════════════════════════

    // v1.2.5: name and description are Loc keys, resolved when shown (a static table holds no language). The
    // description takes the bonus as {0}. Nothing stores or matches a tier name: the item records its kind code
    // (GetEnchantKindCode) and an English suffix (see StatNames).
    private static readonly (string name, int bonus, long baseCost, int levelScale, int minLevel, string description)[] EnchantTiers = new[]
    {
        ("magic_shop.tier_minor",           2,  3000L,  100, 1,  "magic_shop.tier_desc_one_stat"),
        ("magic_shop.tier_standard",        4,  8000L,  200, 10, "magic_shop.tier_desc_one_stat"),
        ("magic_shop.tier_greater",         6,  20000L, 400, 20, "magic_shop.tier_desc_one_stat"),
        ("magic_shop.tier_superior",        8,  50000L, 800, 40, "magic_shop.tier_desc_one_stat"),
        ("magic_shop.tier_divine_blessing", 3,  35000L, 600, 30, "magic_shop.tier_desc_all_stats"),
        ("magic_shop.tier_oceans_touch",    0,  20000L, 300, 20, "magic_shop.tier_desc_ocean"),
        ("magic_shop.tier_ward",            0,  12000L, 200, 15, "magic_shop.tier_desc_ward"),
        ("magic_shop.tier_predator",        0,  25000L, 500, 30, "magic_shop.tier_desc_predator"),
        ("magic_shop.tier_lifedrinker",     6,  30000L, 500, 35, "magic_shop.tier_desc_lifedrinker"),   // 1.3.5: the life steal percent
        // New tiers (v0.30.9)
        ("magic_shop.tier_mythic",          24, 180000L, 2000, 55, "magic_shop.tier_desc_one_stat"),
        ("magic_shop.tier_legendary",       30, 300000L, 3000, 65, "magic_shop.tier_desc_one_stat"),
        ("magic_shop.tier_godforged",       38, 500000L, 5000, 75, "magic_shop.tier_desc_one_stat"),
        // 1.3.6: the weapon power an enchant from 1.3.6 adds (one from before carries 20, kind "fire" or "frost")
        ("magic_shop.tier_phoenix_fire",    GameConfig.ElementEnchantWeaponPower, 400000L, 4000, 60, "magic_shop.tier_desc_phoenix"),
        ("magic_shop.tier_frostbite",       GameConfig.ElementEnchantWeaponPower, 400000L, 4000, 60, "magic_shop.tier_desc_frostbite"),
        // 1.3.5: the god counters (CounterKindCodes), weapon only and one per weapon; they change no stat.
        ("magic_shop.tier_sunbane",         0,  300000L, 3000, 80, "magic_shop.tier_desc_sunbane"),     // Aurelion
        ("magic_shop.tier_stonebane",       0,  400000L, 4000, 88, "magic_shop.tier_desc_stonebane"),   // Terravok
        ("magic_shop.tier_godbane",         0,  500000L, 5000, 95, "magic_shop.tier_desc_godbane"),     // Manwe
    };

    /// <summary>1.3.5: the god counter tiers (1 based, Sunbane, Stonebane, Godbane) and the kind code each writes,
    /// in the same order. A counter goes on a main or off hand item only, and a weapon carries one at most.</summary>
    internal static readonly int[] CounterTiers = { 15, 16, 17 };
    internal static readonly string[] CounterKindCodes = { "sunbane", "stonebane", "godbane" };

    internal static bool IsCounterTier(int tierChoice) => Array.IndexOf(CounterTiers, tierChoice) >= 0;

    /// <summary>1.3.5: a shield, which a god counter never goes on: a shield weapon type, or a block value (a shield
    /// from the backpack arrives with no weapon type but keeps its ShieldBonus).</summary>
    internal static bool IsShieldForCounter(Equipment item) =>
        item.WeaponType is WeaponType.Shield or WeaponType.Buckler or WeaponType.TowerShield || item.ShieldBonus > 0;

    /// <summary>1.3.5: the counter kind code this item carries, or "" when it carries none.</summary>
    internal static string CarriedCounter(Equipment item) =>
        item.GetEnchantedKinds().FirstOrDefault(k => Array.IndexOf(CounterKindCodes, k) >= 0) ?? "";

    /// <summary>v1.2.5: a tier's name and description in the player's language.</summary>
    internal static string TierName(int index) => Loc.Get(EnchantTiers[index].name);
    internal static string TierDescription(int index) => EnchantTiers[index].description switch
    {
        // 1.3.6: Phoenix Fire and Frostbite also name their chance (and Phoenix Fire its share of the hit)
        "magic_shop.tier_desc_phoenix" => Loc.Get(EnchantTiers[index].description, EnchantTiers[index].bonus,
            Pct(GameConfig.PhoenixFireProcChance), Pct(GameConfig.PhoenixFireDamageMultiplier)),
        "magic_shop.tier_desc_frostbite" => Loc.Get(EnchantTiers[index].description, EnchantTiers[index].bonus,
            Pct(GameConfig.FrostbiteProcChance)),
        _ => Loc.Get(EnchantTiers[index].description, EnchantTiers[index].bonus),
    };

    private static int Pct(float share) => (int)Math.Round(share * 100);

    /// <summary>1.3.6: Phoenix Fire (13) and Frostbite (14), the element tiers: a main or off hand weapon only, never a
    /// shield, and one of each element per item.</summary>
    internal static bool IsElementTier(int tierChoice) => tierChoice == 13 || tierChoice == 14;

    /// <summary>1.3.6: the kind codes of Phoenix Fire and Frostbite. An enchant from 1.3.6 writes "phoenix" or
    /// "frostbite" and adds GameConfig.ElementEnchantWeaponPower; one from before carries "fire" or "frost" and
    /// GameConfig.LegacyElementEnchantWeaponPower. Both codes of an element are the same tier and the same enchant.</summary>
    internal const string LegacyFireKind = "fire", PhoenixKind = "phoenix", LegacyFrostKind = "frost", FrostbiteKind = "frostbite";

    /// <summary>1.3.6: a Phoenix Fire kind code, old or new (the proc rule reads it).</summary>
    internal static bool IsPhoenixKind(string kind) => kind == LegacyFireKind || kind == PhoenixKind;

    /// <summary>1.3.6: a Frostbite kind code, old or new (the proc rule reads it).</summary>
    internal static bool IsFrostbiteKind(string kind) => kind == LegacyFrostKind || kind == FrostbiteKind;

    /// <summary>1.3.6: the weapon power the Phoenix Fire or Frostbite of this kind code added: 20 for "fire" and
    /// "frost", 30 for "phoenix" and "frostbite", 0 for any other code.</summary>
    internal static int ElementKindWeaponPower(string kind) => kind switch
    {
        LegacyFireKind or LegacyFrostKind => GameConfig.LegacyElementEnchantWeaponPower,
        PhoenixKind or FrostbiteKind => GameConfig.ElementEnchantWeaponPower,
        _ => 0,
    };

    /// <summary>1.3.6: two kind codes are the same enchant: equal, or the two codes of one named tier.</summary>
    internal static bool SameEnchantKind(string a, string b) =>
        a == b || (NamedTierOf(a) > 0 && NamedTierOf(a) == NamedTierOf(b));

    // Material requirements for high-tier enchantments (0-indexed tier → required materials)
    private static readonly Dictionary<int, (string materialId, int count)[]> EnchantMaterialRequirements = new()
    {
        [9]  = new[] { ("fading_starlight_dust", 1) },                                         // Mythic
        [10] = new[] { ("heart_of_the_ocean", 1), ("shadow_silk_thread", 1) },                 // Legendary
        [11] = new[] { ("eye_of_manwe", 1), ("terravoks_heartstone", 1) },                     // Godforged
        [12] = new[] { ("crimson_war_shard", 1), ("fading_starlight_dust", 1) },               // Phoenix Fire
        [13] = new[] { ("shadow_silk_thread", 1), ("fading_starlight_dust", 1) },              // Frostbite
        [14] = new[] { ("fading_starlight_dust", 2), ("withered_heart_petal", 2) },             // Sunbane
        [15] = new[] { ("terravoks_heartstone", 2), ("iron_judgment_link", 2) },               // Stonebane
        [16] = new[] { ("eye_of_manwe", 2), ("heart_of_the_ocean", 1), ("withered_heart_petal", 1), ("iron_judgment_link", 1) },   // Godbane
    };

    // v1.2.5: the stat an enchant raises, in menu order (ApplyEquipmentStatBonus, GetEnchantKindCode). StatNames
    // holds the English three-letter code an enchant appends to the item's stored name (" +6 Dex"), in every
    // language: GearSetFamilyResolver.TrailingEnchant peels it and RemoveEnchantment strips it by pattern, and
    // the name is saved as is. StatLabelKeys are what the stat menu and the confirm line show.
    private static readonly string[] StatNames = { "Wea", "Str", "Dex", "Def", "Wis", "Arm", "Con", "Int", "Cha", "Agi", "Sta" };
    private static readonly string[] StatLabelKeys =
    {
        "ui.weapon_power", "ui.stat_strength", "ui.stat_dexterity", "combat.status_defence_label", "ui.stat_wisdom",
        "ui.armor_class", "ui.stat_constitution", "ui.stat_intelligence", "ui.stat_charisma", "ui.stat_agility", "ui.stat_stamina",
    };

    /// <summary>v1.2.5: what an enchant of this stat appends to the stored item name, English in every language.</summary>
    internal static string StatSuffix(int bonus, int statChoice) => $" +{bonus} {StatNames[statChoice - 1]}";

    /// <summary>v1.2.5: the English tag a named enchant appends to the item's stored name, by enchant tier
    /// (the enchant flow writes it from here), "" for a stat tier.
    /// RemoveEnchantment strips every tag this returns, so a new tag is stripped as soon as it is written.</summary>
    internal static string NamedEnchantTag(int tierChoice) =>
        NamedEnchantTags.FirstOrDefault(t => t.Tier == tierChoice).Tag ?? "";

    // v1.2.5: the named enchant tags by tier, the one list the enchant flow writes from and removal strips.
    private static readonly (int Tier, string Tag)[] NamedEnchantTags =
    {
        (5, " (Blessed)"),
        (6, " (Ocean-Touched)"),
        (7, " (Warded)"),
        (8, " (Predator)"),
        (9, " (Lifedrinker)"),
        (13, " (Phoenix Fire)"),
        (14, " (Frostbite)"),
    };

    /// <summary>v1.2.5: every named enchant tag (NamedEnchantTag over every tier).</summary>
    internal static IEnumerable<string> AllNamedEnchantTags() =>
        Enumerable.Range(1, EnchantTiers.Length).Select(NamedEnchantTag).Where(t => t.Length > 0);

    /// <summary>v1.2.5: the stored name with every enchant tag taken out: each named tag, each stat suffix
    /// (" +6 Dex", StatSuffix) and the bare " +N" the old enchant menu (removed in 1.3.5) wrote. Used by RemoveEnchantment.</summary>
    internal static string StripEnchantTags(string name)
    {
        foreach (var tag in AllNamedEnchantTags())
            name = name.Replace(tag, "");
        // Any three letters, as before and as GearSetFamilyResolver.TrailingEnchant reads it, so an older code still goes.
        return System.Text.RegularExpressions.Regex.Replace(name, @"\s\+\d+(?:\s\p{L}{3})?(?!\w)", "");
    }

    /// <summary>v1.2.5: a stat's name in the player's language, for the stat menu and the confirm line.</summary>
    internal static string StatLabel(int statChoice) => Loc.Get(StatLabelKeys[statChoice - 1]);

    /// <summary>v1.2.5: the slot column of the enchant list in the player's language. English as before
    /// ("Weapon", "OffHand", "L.Ring", "R.Ring", "Neck", the other slots by name, "Bag").</summary>
    internal static string EnchantSlotLabel(EquipmentSlot slot) => slot switch
    {
        EquipmentSlot.MainHand => Loc.Get("magic_shop.slot_weapon"),
        EquipmentSlot.OffHand => Loc.Get("magic_shop.slot_offhand"),
        EquipmentSlot.LFinger => Loc.Get("magic_shop.slot_lring"),
        EquipmentSlot.RFinger => Loc.Get("magic_shop.slot_rring"),
        EquipmentSlot.Neck => Loc.Get("magic_shop.slot_neck"),
        _ => slot.GetDisplayName()
    };

    private static readonly EquipmentSlot[] EnchantListSlots =
    {
        EquipmentSlot.MainHand, EquipmentSlot.OffHand, EquipmentSlot.Head, EquipmentSlot.Body,
        EquipmentSlot.Arms, EquipmentSlot.Hands, EquipmentSlot.Legs, EquipmentSlot.Feet,
        EquipmentSlot.Waist, EquipmentSlot.Face, EquipmentSlot.Cloak,
        EquipmentSlot.Neck, EquipmentSlot.LFinger, EquipmentSlot.RFinger
    };

    /// <summary>v1.2.5: the slot field, 9 columns or one more than the longest slot label in the player's language.</summary>
    internal static int EnchantSlotWidth() =>
        Math.Max(9, EnchantListSlots.Select(EnchantSlotLabel).Append(Loc.Get("magic_shop.slot_bag")).Append(Loc.Get("magic_shop.col_slot"))
            .Max(l => l.Length) + 1);

    /// <summary>v1.2.5: the enchant list header, each label over its field (number 7, slot, name 35, stats).</summary>
    internal static string EnchantListHeader(int slotWidth) =>
        "   #   " + Loc.Get("magic_shop.col_slot").PadRight(slotWidth) + Loc.Get("arena.col_name").PadRight(35) + Loc.Get("base.col_stats");

    /// <summary>v1.2.5: tokens joined by spaces into rows that each fit the columns left after startColumn.</summary>
    internal static List<string> WrapTokens(IReadOnlyList<string> tokens, int startColumn)
    {
        var rows = new List<string> { "" };
        int room = Math.Max(10, UIHelper.WrapWidth - startColumn);
        foreach (var t in tokens)
        {
            string cur = rows[^1];
            if (cur.Length == 0) rows[^1] = t;
            else if (cur.Length + 1 + t.Length <= room) rows[^1] = cur + " " + t;
            else rows.Add(t);
        }
        return rows;
    }

    /// <summary>v1.2.5: one section of the enchant menu (tiers from..to-1). The name and effect fields fit the
    /// section's longest entry in the player's language; the header labels sit in them. A level or Awakening
    /// requirement, or a material list, that would pass column 79 goes on the next row under the name.</summary>
    private void WriteTierSection(Character player, int from, int to, bool wide)
    {
        var range = Enumerable.Range(from, to - from).ToList();
        int nameW = Math.Max(TextWidth.Width(Loc.Get("magic_shop.col_tier")), range.Max(i => TextWidth.Width(TierName(i)))) + 1;
        int effW = Math.Max(TextWidth.Width(Loc.Get("magic_shop.col_effect")), range.Max(i => TextWidth.Width(TierDescription(i)))) + 1;
        int prefix = wide ? 7 : 6;
        int baseWidth = prefix + nameW + effW + 11;

        terminal.SetColor("darkgray");
        terminal.WriteLine("#".PadLeft(prefix - 2) + "  " + TextWidth.PadRight(Loc.Get("magic_shop.col_tier"), nameW)
            + TextWidth.PadRight(Loc.Get("magic_shop.col_effect"), effW) + TextWidth.PadLeft(Loc.Get("castle.header_cost"), 11));
        WriteDivider(baseWidth);

        foreach (int i in range)
        {
            var tier = EnchantTiers[i];
            long cost = ApplyAllPriceModifiers(tier.baseCost + (player.Level * tier.levelScale), player);
            bool canAfford = player.Gold >= cost;
            bool meetsLevel = player.Level >= tier.minLevel;
            bool meetsAwakening = i != 5 || (OceanPhilosophySystem.Instance?.AwakeningLevel ?? 0) >= 2;
            string name = TextWidth.PadRight(TierName(i), nameW);
            string effect = TextWidth.PadRight(TierDescription(i), effW);
            string price = TextWidth.PadLeft(Loc.Get("magic_shop.gold_short", $"{cost:N0}"), 11);

            terminal.SetColor("gray");
            terminal.Write(wide ? $"  [{i + 1,2}] " : $"  [{i + 1}] ");

            var tail = new List<(string text, string color)>();
            if (!meetsLevel || !meetsAwakening)
            {
                terminal.SetColor("darkgray");
                terminal.Write(name + effect + price);
                tail.Add(!meetsLevel
                    ? (Loc.Get("magic_shop.req_level", tier.minLevel), "red")
                    : (Loc.Get("magic_shop.req_awakening", 2), "magenta"));
            }
            else
            {
                terminal.SetColor(canAfford ? (wide ? "bright_magenta" : "white") : "red");
                terminal.Write(name);
                terminal.SetColor(canAfford ? "cyan" : "red");
                terminal.Write(effect);
                terminal.SetColor(canAfford ? "yellow" : "red");
                terminal.Write(price);

                // Show material requirements for high-tier enchants
                if (wide && EnchantMaterialRequirements.TryGetValue(i, out var reqs))
                {
                    for (int j = 0; j < reqs.Length; j++)
                    {
                        var r = reqs[j];
                        var mat = GameConfig.GetMaterialById(r.materialId);
                        if (j > 0) tail.Add((" + ", "gray"));
                        tail.Add(($"{r.count}x {mat?.LocName ?? r.materialId}", player.HasMaterial(r.materialId, r.count) ? "bright_green" : "red"));
                    }
                }
            }

            if (tail.Count > 0)
            {
                int tailLen = tail.Sum(t => t.text.Length);
                int col;
                if (baseWidth + 2 + tailLen > UIHelper.WrapWidth)
                {
                    terminal.WriteLine("");
                    terminal.Write(new string(' ', prefix));
                    col = prefix;
                }
                else
                {
                    terminal.Write("  ");
                    col = baseWidth + 2;
                }
                // 1.3.5: a material list longer than a row goes on after a " +" on the next row, under the name. A
                // material stays on its row only with room after it for the " +" a later material would need.
                for (int k = 0; k < tail.Count; k++)
                {
                    var (text, color) = tail[k];
                    int after = k + 2 < tail.Count ? 2 : 0;
                    if (text == " + " && k + 1 < tail.Count && col + text.Length + tail[k + 1].text.Length + after > UIHelper.WrapWidth)
                    {
                        terminal.SetColor(color);
                        terminal.WriteLine(" +");
                        terminal.Write(new string(' ', prefix));
                        col = prefix;
                        continue;
                    }
                    terminal.SetColor(color);
                    terminal.Write(text);
                    col += text.Length;
                }
            }
            terminal.WriteLine("");
        }
    }

    /// <summary>
    /// Whether an inventory item is enchantable. Weapons, shields, armor, and
    /// accessories occupy an equipment slot and can carry enchantments. Potions,
    /// scrolls, food, quest items, materials etc. cannot.
    /// </summary>
    private static bool IsEnchantableInventoryItem(global::Item item)
    {
        if (item == null) return false;
        switch (item.Type)
        {
            case ObjType.Weapon:
            case ObjType.Shield:
            case ObjType.Head:
            case ObjType.Body:
            case ObjType.Arms:
            case ObjType.Hands:
            case ObjType.Legs:
            case ObjType.Feet:
            case ObjType.Waist:
            case ObjType.Face:
            case ObjType.Abody:   // Cloak
            case ObjType.Neck:
            case ObjType.Fingers:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Build a transient Equipment view of an inventory Item for the enchantment
    /// flow. Mirrors the conversion in InventorySystem.EquipItem (LootEffects ->
    /// Equipment fields). The resulting Equipment is used for display and for the
    /// enchantment math; writeBack converts it back to an Item before storing.
    /// </summary>
    /// <summary>v1.1.7: an enchant adds the gold charged for it to the item's value, saturating at the bound.</summary>
    internal static void AddEnchantValue(Equipment enchanted, long charged)
    {
        // bound both operands first, so a corrupt value near long.MaxValue cannot wrap
        long value = Math.Clamp(enchanted.Value, 0, GameConfig.MaxItemValue);
        long add = Math.Clamp(charged, 0, GameConfig.MaxItemValue);
        enchanted.Value = Math.Min(GameConfig.MaxItemValue, value + add);
        enchanted.ClampStats();
    }

    private static Equipment ConvertInventoryItemToEquipmentForEnchant(global::Item item)
    {
        EquipmentSlot slot = item.Type switch
        {
            ObjType.Weapon  => EquipmentSlot.MainHand,
            ObjType.Shield  => EquipmentSlot.OffHand,
            ObjType.Head    => EquipmentSlot.Head,
            ObjType.Body    => EquipmentSlot.Body,
            ObjType.Arms    => EquipmentSlot.Arms,
            ObjType.Hands   => EquipmentSlot.Hands,
            ObjType.Legs    => EquipmentSlot.Legs,
            ObjType.Feet    => EquipmentSlot.Feet,
            ObjType.Waist   => EquipmentSlot.Waist,
            ObjType.Face    => EquipmentSlot.Face,
            ObjType.Abody   => EquipmentSlot.Cloak,
            ObjType.Neck    => EquipmentSlot.Neck,
            ObjType.Fingers => EquipmentSlot.LFinger,
            _ => EquipmentSlot.MainHand
        };

        // Shared builder (single source of truth; carries every stat + LootEffects -- issue #112).
        // This is a transient enchant view, so handedness/weaponType stay None as before.
        var equip = Character.BuildEquipmentFromItem(item, slot, WeaponHandedness.None, WeaponType.None);

        return equip;
    }

    private async Task EnchantEquipment(Character player)
    {
        terminal.ClearScreen();
        WriteShopBox(Loc.Get("magic_shop.enchant_header"), "magenta");
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.Write($"  {Loc.Get("magic_shop.enchant_examine", _ownerName)}");
        terminal.WriteLine("");
        terminal.SetColor("cyan");
        terminal.Write($"  {Loc.Get("magic_shop.enchant_offer")}");
        terminal.WriteLine("");
        terminal.WriteLine("");

        // Show equipped items
        var enchantableSlots = new[] {
            EquipmentSlot.MainHand, EquipmentSlot.OffHand, EquipmentSlot.Head, EquipmentSlot.Body,
            EquipmentSlot.Arms, EquipmentSlot.Hands, EquipmentSlot.Legs, EquipmentSlot.Feet,
            EquipmentSlot.Waist, EquipmentSlot.Face, EquipmentSlot.Cloak,
            EquipmentSlot.Neck, EquipmentSlot.LFinger, EquipmentSlot.RFinger
        };

        // Column header (v1.2.5: each label in its row's field; the slot field fits the longest slot label)
        int slotWidth = EnchantSlotWidth();
        terminal.SetColor("darkgray");
        terminal.WriteLine(EnchantListHeader(slotWidth));
        WriteDivider(72);

        // v0.60.11 hotfix: enchant targets unified across equipped + inventory. The
        // listing builds a flat list of (label, equip, writeBack) entries -- equipped
        // items get a writeBack that re-equips the modified copy, inventory items get
        // a writeBack that replaces the Item at its inventory index. Downstream
        // success and failure paths just call writeBack(modifiedEquip) without
        // needing to know which kind of source it was.
        var enchantTargets = new List<(string slotLabel, Equipment equip, System.Action<Equipment> writeBack)>();

        foreach (var slot in enchantableSlots)
        {
            var equip = player.GetEquipment(slot);
            if (equip == null) continue;
            string slotName = EnchantSlotLabel(slot);
            var capturedSlot = slot;
            enchantTargets.Add((slotName, equip, (newEq) =>
            {
                // 1.3.1: the changed copy goes straight back into the slot it came from. A worn item
                // stays worn whatever the equip check says of it now, and nothing else worn moves.
                EquipmentDatabase.RegisterDynamic(newEq);
                player.EquippedItems[capturedSlot] = newEq.Id;
                player.RecalculateStats();
            }));
        }

        int equippedCount = enchantTargets.Count;   // the rest are bag items

        // Inventory items that occupy an enchantable slot type (weapons, armor,
        // shields, accessories). Consumables / potions / quest items get filtered out.
        if (player.Inventory != null)
        {
            for (int i = 0; i < player.Inventory.Count; i++)
            {
                var item = player.Inventory[i];
                if (!IsEnchantableInventoryItem(item)) continue;
                var equipFromBag = ConvertInventoryItemToEquipmentForEnchant(item);
                var capturedIdx = i;
                enchantTargets.Add((Loc.Get("magic_shop.slot_bag"), equipFromBag, (newEq) =>
                {
                    // Convert the enchanted Equipment back into an Item (LootEffects
                    // and all) and replace at the original index so the player keeps
                    // the upgrade in their backpack rather than auto-equipping it.
                    EquipmentDatabase.RegisterDynamic(newEq);
                    if (capturedIdx >= 0 && capturedIdx < player.Inventory.Count)
                        player.Inventory[capturedIdx] = player.ConvertEquipmentToLegacyItem(newEq);
                }));
            }
        }

        int idx = 1;
        foreach (var (slotLabel, equip, _) in enchantTargets)
        {
            // Number
            terminal.SetColor("gray");
            terminal.Write($"  [{idx,2}] ");

            // Slot label -- the bag label for inventory items, the slot name for equipped.
            terminal.SetColor(idx > equippedCount ? "dark_yellow" : "darkgray");
            terminal.Write(TextWidth.PadRight(slotLabel, slotWidth));

            // Item name with enchant/cursed tags
            string enchTag = equip.GetEnchantmentCount() > 0 ? $" [E:{equip.GetEnchantmentCount()}/{GameConfig.MaxEnchantments}]" : "";
            string cursedTag = equip.IsCursed ? Loc.Get("shop.cursed_tag") : "";
            string displayName = ItemNames.Display(equip) + enchTag + cursedTag;
            if (displayName.Length > 34) displayName = displayName.Substring(0, 31) + "...";

            if (equip.IsCursed)
                terminal.SetColor("red");
            else if (equip.GetEnchantmentCount() >= GameConfig.MaxEnchantments)
                terminal.SetColor("darkgray");
            else
                terminal.SetColor(equip.GetRarityColor());
            terminal.Write($"{displayName,-35}");

            // Stats inline
            var stats = new List<string>();
            if (equip.WeaponPower > 0) stats.Add($"{Loc.Get("ui.stat_pow")}:{equip.WeaponPower}");
            if (equip.ArmorClass > 0) stats.Add($"{Loc.Get("ui.stat_ac")}:{equip.ArmorClass}");
            if (equip.StrengthBonus != 0) stats.Add($"{Loc.Get("ui.stat_str")}{(equip.StrengthBonus > 0 ? "+" : "")}{equip.StrengthBonus}");
            if (equip.DexterityBonus != 0) stats.Add($"{Loc.Get("ui.stat_dex")}{(equip.DexterityBonus > 0 ? "+" : "")}{equip.DexterityBonus}");
            if (equip.AgilityBonus != 0) stats.Add($"{Loc.Get("ui.stat_agi")}{(equip.AgilityBonus > 0 ? "+" : "")}{equip.AgilityBonus}");
            if (equip.ConstitutionBonus != 0) stats.Add($"{Loc.Get("ui.stat_con")}{(equip.ConstitutionBonus > 0 ? "+" : "")}{equip.ConstitutionBonus}");
            if (equip.IntelligenceBonus != 0) stats.Add($"{Loc.Get("ui.stat_int")}{(equip.IntelligenceBonus > 0 ? "+" : "")}{equip.IntelligenceBonus}");
            if (equip.WisdomBonus != 0) stats.Add($"{Loc.Get("ui.stat_wis")}{(equip.WisdomBonus > 0 ? "+" : "")}{equip.WisdomBonus}");
            if (equip.CharismaBonus != 0) stats.Add($"{Loc.Get("ui.stat_cha")}{(equip.CharismaBonus > 0 ? "+" : "")}{equip.CharismaBonus}");
            if (equip.DefenceBonus != 0) stats.Add($"{Loc.Get("ui.stat_def")}{(equip.DefenceBonus > 0 ? "+" : "")}{equip.DefenceBonus}");
            if (equip.MaxHPBonus != 0) stats.Add($"{Loc.Get("ui.stat_hp")}{(equip.MaxHPBonus > 0 ? "+" : "")}{equip.MaxHPBonus}");
            if (equip.MaxManaBonus != 0) stats.Add($"{Loc.Get("ui.stat_mana")}{(equip.MaxManaBonus > 0 ? "+" : "")}{equip.MaxManaBonus}");
            if (equip.StaminaBonus != 0) stats.Add($"{Loc.Get("ui.stat_sta")}{(equip.StaminaBonus > 0 ? "+" : "")}{equip.StaminaBonus}");
            // v0.62.1 stat-order consistency.
            stats.Sort(System.StringComparer.Ordinal);
            terminal.SetColor("green");
            // v1.2.5: stats that would pass column 79 continue on the next row, under the stats column.
            var statRows = WrapTokens(stats, 7 + slotWidth + 35);
            terminal.Write(statRows[0]);
            for (int r = 1; r < statRows.Count; r++)
            {
                terminal.WriteLine("");
                terminal.Write(new string(' ', 7 + slotWidth + 35) + statRows[r]);
            }

            terminal.WriteLine("");
            idx++;
        }

        if (enchantTargets.Count == 0)
        {
            terminal.WriteLine("");
            DisplayMessage($"  {Loc.Get("magic_shop.no_equipment_enchant")}", "gray");
            DisplayMessage($"  {Loc.Get("magic_shop.come_back_armed")}", "cyan");
            await terminal.WaitForKey();
            return;
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(IsScreenReader ? $"  0. {Loc.Get("ui.cancel")}" : $"  [0] {Loc.Get("ui.cancel")}");
        terminal.WriteLine("");
        var slotInput = await terminal.GetInput($"  {Loc.Get("magic_shop.select_item_enchant")}");
        if (!int.TryParse(slotInput, out int slotChoice) || slotChoice < 1 || slotChoice > enchantTargets.Count)
            return;

        var selectedTarget = enchantTargets[slotChoice - 1];
        var selectedEquip = selectedTarget.equip;
        var writeBack = selectedTarget.writeBack;

        if (selectedEquip.IsCursed)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.cursed_no_enchant"), "red");
            DisplayMessage(Loc.Get("magic_shop.remove_curse_first"), "cyan");
            await terminal.WaitForKey();
            return;
        }

        // 1.3.5: a full item goes on to the tier list only when it carries a stat enchant a higher tier can replace
        // (an upgrade does not add to the count); every other enchant on it is refused below with this same message.
        if (selectedEquip.GetEnchantmentCount() >= GameConfig.MaxEnchantments && !HasUpgradableStatEnchant(selectedEquip))
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("shop.max_enchantments", GameConfig.MaxEnchantments), "red");
            DisplayMessage(Loc.Get("magic_shop.beyond_limits"), "cyan");
            await terminal.WaitForKey();
            return;
        }

        // Show enchantment options
        terminal.ClearScreen();
        WriteShopBox(Loc.Get("magic_shop.enchanting_title", ItemNames.Display(selectedEquip)), "magenta");
        terminal.WriteLine("");

        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("magic_shop.you_have_gold", $"{player.Gold:N0}")}");
        terminal.WriteLine("");

        // v1.2.5: each section sizes its name and effect fields to its longest entry in the player's language,
        // the header labels sit in those fields, and a requirement or material list that would pass column 79
        // goes on the next row under the name.
        // Section: Stat enchants (tiers 1-4)
        WriteSectionHeader(Loc.Get("magic_shop.stat_enchant"), "white");
        WriteTierSection(player, 0, 4, false);

        // Section: Special enchants (tiers 5-9)
        terminal.WriteLine("");
        WriteSectionHeader(Loc.Get("magic_shop.special_enchant"), "white");
        WriteTierSection(player, 4, 9, false);

        // Section: High-tier and Elemental enchants, then the god counters (tiers 10-17)
        terminal.WriteLine("");
        WriteSectionHeader(Loc.Get("magic_shop.mythic_enchant"), "white");
        WriteTierSection(player, 9, EnchantTiers.Length, true);

        // Show warning about 4th/5th enchant failure risk
        int currentEnchants = selectedEquip.GetEnchantmentCount();
        if (currentEnchants >= 3 && currentEnchants < GameConfig.MaxEnchantments)
        {
            terminal.WriteLine("");
            float failChance = currentEnchants == 3 ? GameConfig.FourthEnchantFailChance : GameConfig.FifthEnchantFailChance;
            WrappedLine(Loc.Get("shop.enchant_warning", currentEnchants, $"{failChance * 100:N0}"), "bright_red");
            WrappedLine(Loc.Get("magic_shop.enchant_failure_warning"), "bright_red");
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(IsScreenReader ? $"  0. {Loc.Get("ui.cancel")}" : $"  [0] {Loc.Get("ui.cancel")}");
        terminal.WriteLine("");
        var tierInput = await terminal.GetInput($"  {Loc.Get("magic_shop.select_enchantment")}");
        if (!int.TryParse(tierInput, out int tierChoice) || tierChoice < 1 || tierChoice > EnchantTiers.Length)
            return;

        var selectedTier = EnchantTiers[tierChoice - 1];
        long enchantCost = ApplyAllPriceModifiers(selectedTier.baseCost + (player.Level * selectedTier.levelScale), player);

        if (player.Level < selectedTier.minLevel)
        {
            DisplayMessage(Loc.Get("shop.enchant_level_req", selectedTier.minLevel), "red");
            await terminal.WaitForKey();
            return;
        }

        // 1.3.5: a god counter goes on a main or off hand weapon only (never a shield), and one weapon carries one
        // counter at most (the same one or another). Refused before any gold or material is taken.
        if (IsCounterTier(tierChoice))
        {
            if (!selectedEquip.Slot.IsWeaponSlot())
            {
                DisplayMessage("");
                WrappedLine(Loc.Get("magic_shop.counter_weapon_only"), "red");
                await terminal.WaitForKey();
                return;
            }
            if (IsShieldForCounter(selectedEquip))
            {
                DisplayMessage("");
                WrappedLine(Loc.Get("magic_shop.counter_weapon_only"), "red");
                await terminal.WaitForKey();
                return;
            }
            if (CarriedCounter(selectedEquip).Length > 0)
            {
                DisplayMessage("");
                WrappedLine(Loc.Get("magic_shop.counter_one_per_weapon"), "red");
                await terminal.WaitForKey();
                return;
            }
        }

        // 1.3.6: Phoenix Fire and Frostbite go on a main or off hand weapon only (never a shield), as the counters.
        if (IsElementTier(tierChoice) && (!selectedEquip.Slot.IsWeaponSlot() || IsShieldForCounter(selectedEquip)))
        {
            DisplayMessage("");
            WrappedLine(Loc.Get("magic_shop.element_weapon_only"), "red");
            await terminal.WaitForKey();
            return;
        }

        if (tierChoice == 6 && (OceanPhilosophySystem.Instance?.AwakeningLevel ?? 0) < 2)
        {
            DisplayMessage(Loc.Get("magic_shop.ocean_requires_awakening"), "cyan");
            await terminal.WaitForKey();
            return;
        }

        if (player.Gold < enchantCost)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.need_gold_enchant"), "cyan");
            DisplayMessage(Loc.Get("shop.insufficient_gold_short", $"{enchantCost:N0}"), "red");
            await terminal.WaitForKey();
            return;
        }

        // Check material requirements for high-tier enchants
        if (EnchantMaterialRequirements.TryGetValue(tierChoice - 1, out var matReqs))
        {
            var missing = matReqs.Where(r => !player.HasMaterial(r.materialId, r.count)).ToList();
            if (missing.Count > 0)
            {
                DisplayMessage("");
                DisplayMessage(Loc.Get("magic_shop.needs_materials"), "cyan");
                foreach (var req in missing)
                {
                    var mat = GameConfig.GetMaterialById(req.materialId);
                    WrappedLine($"  {Loc.Get("magic_shop.missing_material", req.count, mat?.LocName ?? req.materialId)}", "red");
                }
                WrappedLine($"  {Loc.Get("magic_shop.materials_hint")}", "darkgray");
                await terminal.WaitForKey();
                return;
            }
        }

        // For stat-specific enchants (tiers 1-4, 10-12), let player choose stat
        int statChoice = -1;
        if ((tierChoice >= 1 && tierChoice <= 4) || (tierChoice >= 10 && tierChoice <= 12))
        {
            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine($"  {Loc.Get("magic_shop.choose_stat")}");
            terminal.WriteLine("");
            for (int i = 0; i < StatLabelKeys.Length; i++)
            {
                terminal.SetColor("gray");
                terminal.Write($"  [{i + 1}] ");
                terminal.SetColor("cyan");
                terminal.WriteLine(StatLabel(i + 1));
            }
            terminal.WriteLine("");
            var statInput = await terminal.GetInput($"  {Loc.Get("magic_shop.stat_choice_prompt")}");
            if (!int.TryParse(statInput, out statChoice) || statChoice < 1 || statChoice > StatLabelKeys.Length)
                return;
        }

        // Block stacking the same enchant kind on a single item. Pre-fix, a player
        // could put +6 Dex twice on the same piece (and similarly for the named
        // enchants -- 5x Divine Blessing was permitted). Each item can carry up
        // to MaxEnchantments different enchants, but the same kind can never be
        // applied twice. Refuse BEFORE gold deduction so it's a clean cancel.
        // 1.3.5: a stat tier whose bonus is higher than the one the item carries for that stat (CarriedStatBonus,
        // from the item's EnchantBase record) is an upgrade: it replaces the lower one, the count stays and no
        // failure roll is made. Equal or lower, or a bonus the item does not record, is refused as before.
        string enchantKindCode = GetEnchantKindCode(tierChoice, statChoice);
        int? upgradeFrom = null;
        if (!string.IsNullOrEmpty(enchantKindCode) &&
            selectedEquip.GetEnchantedKinds().Any(k => SameEnchantKind(k, enchantKindCode)))   // 1.3.6: both codes of an element
        {
            int? carried = statChoice > 0 ? CarriedStatBonus(selectedEquip, statChoice) : null;
            if (carried == null || selectedTier.bonus <= carried.Value)
            {
                DisplayMessage("");
                DisplayMessage(Loc.Get("magic_shop.enchant_duplicate_kind", _ownerName), "red");
                DisplayMessage(Loc.Get("magic_shop.enchant_duplicate_hint"), "cyan");
                await terminal.WaitForKey();
                return;
            }
            upgradeFrom = carried.Value;
        }
        // 1.3.6: one element per item: Phoenix Fire is refused on an item with a fire enchant from any source (a loot
        // fire weapon carries no kind code), Frostbite on one with frost. Before any gold is taken.
        if ((tierChoice == 13 && selectedEquip.HasFireEnchant) || (tierChoice == 14 && selectedEquip.HasFrostEnchant))
        {
            DisplayMessage("");
            WrappedLine(Loc.Get("magic_shop.element_one_per_item"), "red");
            await terminal.WaitForKey();
            return;
        }
        if (upgradeFrom == null && selectedEquip.GetEnchantmentCount() >= GameConfig.MaxEnchantments)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("shop.max_enchantments", GameConfig.MaxEnchantments), "red");
            DisplayMessage(Loc.Get("magic_shop.beyond_limits"), "cyan");
            await terminal.WaitForKey();
            return;
        }

        // Confirm
        string enchantDesc = (tierChoice <= 4 || (tierChoice >= 10 && tierChoice <= 12)) ? $"+{selectedTier.bonus} {StatLabel(statChoice)}" : TierDescription(tierChoice - 1);
        terminal.WriteLine("");
        WriteTemplate("  ", Loc.Get("magic_shop.enchant_confirm_line", "{0}", "{1}", "{2}"), "yellow",
            (ItemNames.Display(selectedEquip), selectedEquip.GetRarityColor()), (TierName(tierChoice - 1), "bright_magenta"), (enchantDesc, "yellow"));
        if (upgradeFrom != null)
            WrappedLine($"  {Loc.Get("magic_shop.enchant_upgrade_replaces", upgradeFrom.Value, StatLabel(statChoice))}", "cyan");
        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("magic_shop.enchant_cost", $"{enchantCost:N0}")}");
        // Show material cost in confirmation
        if (EnchantMaterialRequirements.TryGetValue(tierChoice - 1, out var confirmReqs))
        {
            terminal.SetColor("bright_magenta");
            var matList = confirmReqs.Select(r => {
                var mat = GameConfig.GetMaterialById(r.materialId);
                return $"{r.count}x {mat?.LocName ?? r.materialId}";
            });
            WrappedLine($"  {Loc.Get("magic_shop.materials_line", string.Join(" + ", matList))}", "bright_magenta");
        }
        // v0.60.0: pre-attempt warning when the weapon already has 3+ enchants.
        // Player report (Lumina, Lv.39 Wavecaller): "Adding enchantment to a
        // looted weapon removes existing enchantments... There was no warning
        // the weapon had too many enchantments." The failure mechanic at
        // 4th/5th enchant has always destroyed an existing enchant, but that
        // was only narrated AFTER the gold was spent. This block warns BEFORE
        // commit and forces an extra typed-Y confirmation when the risk is real.
        int existingEnchants = selectedEquip.GetEnchantmentCount();
        if (existingEnchants >= 3 && upgradeFrom == null)
        {
            float failPct = existingEnchants == 3
                ? GameConfig.FourthEnchantFailChance * 100f
                : GameConfig.FifthEnchantFailChance * 100f;
            terminal.WriteLine("");
            terminal.SetColor("bright_red");
            WrappedLine($"  {Loc.Get("magic_shop.enchant_risk_1", existingEnchants)}", "bright_red");
            WrappedLine($"  {Loc.Get("magic_shop.enchant_risk_2", $"{failPct:F0}")}", "yellow");
            WrappedLine($"  {Loc.Get("magic_shop.enchant_risk_3")}", "yellow");
            WrappedLine($"  {Loc.Get("magic_shop.enchant_risk_4")}", "yellow");
            terminal.WriteLine("");
            WrappedLine($"  {Loc.Get("magic_shop.enchant_risk_weave", _ownerName)}", "cyan");
            terminal.WriteLine("");
        }

        terminal.WriteLine("");
        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync($"  {Loc.Get("magic_shop.proceed_yn")}"))
            return;

        // Execute enchantment
        player.Gold -= enchantCost;
        SmugglersCache.Spend(player);   // 1.3.10 (P6)

        // Consume materials (even on failure for 4th/5th enchant)
        if (EnchantMaterialRequirements.TryGetValue(tierChoice - 1, out var consumeReqs))
        {
            foreach (var req in consumeReqs)
            {
                player.ConsumeMaterial(req.materialId, req.count);
                var mat = GameConfig.GetMaterialById(req.materialId);
                WrappedLine($"  {Loc.Get("magic_shop.material_dissolves", mat?.LocName ?? req.materialId)}", mat?.Color ?? "white");
            }
            await Pacing.Wait(500);
        }

        // Check for failure on 4th/5th enchantment
        int currentEnchantCount = selectedEquip.GetEnchantmentCount();
        if (currentEnchantCount >= 3 && upgradeFrom == null)
        {
            float failChance = currentEnchantCount == 3 ? GameConfig.FourthEnchantFailChance : GameConfig.FifthEnchantFailChance;
            var rng = EnchantRandom;
            if (rng.NextDouble() < failChance)
            {
                // FAILURE — gold consumed, random existing enchant destroyed
                DisplayMessage("");
                DisplayMessage(Loc.Get("magic_shop.fail_anvil", _ownerName), "gray");
                await Pacing.Wait(500);
                DisplayMessage(Loc.Get("magic_shop.fail_flare"), "bright_red");
                await Pacing.Wait(500);
                DisplayMessage(Loc.Get("magic_shop.fail_crack"), "bright_red");
                await Pacing.Wait(500);

                // 1.3.5: one existing enchant, picked at random, is destroyed whole (DestroyOneEnchant).
                writeBack(DestroyOneEnchant(selectedEquip, rng).Item);

                DisplayMessage("");
                DisplayMessage(Loc.Get("magic_shop.fail_destroyed"), "bright_red");
                DisplayMessage(Loc.Get("magic_shop.fail_warned"), "cyan");
                DisplayMessage(Loc.Get("magic_shop.fail_gold", $"{enchantCost:N0}"), "yellow");
                player.Statistics?.RecordGoldSpent(enchantCost);
                await terminal.WaitForKey();
                return;
            }
        }

        // Clone the equipment
        // 1.3.5: an upgrade starts from the item with the lower stat enchant taken off whole (WithoutStatEnchant).
        var enchanted = upgradeFrom != null ? WithoutStatEnchant(selectedEquip, statChoice, upgradeFrom.Value) : selectedEquip.Clone();
        enchanted.RecordEnchantBase();   // v1.2.5: before the first enchant, keep the item as it is, for full removal
        enchanted.IncrementEnchantmentCount();
        // Record which kind was applied so future enchant attempts can refuse a
        // duplicate of the same stat / named enchant on this item.
        if (!string.IsNullOrEmpty(enchantKindCode))
            enchanted.AddEnchantedKind(enchantKindCode);

        // Apply the enchantment
        string suffix;
        switch (tierChoice)
        {
            case 1: case 2: case 3: case 4: // Stat enchants
                ApplyEquipmentStatBonus(enchanted, statChoice, selectedTier.bonus);
                suffix = StatSuffix(selectedTier.bonus, statChoice);
                break;
            case 5: case 6: case 7: case 8: case 9: // Divine Blessing, Ocean's Touch, Ward, Predator, Lifedrinker
                ApplyNamedEnchant(enchanted, tierChoice);
                suffix = NamedEnchantTag(tierChoice);
                break;
            case 10: case 11: case 12: // Mythic/Legendary/Godforged stat enchants
                ApplyEquipmentStatBonus(enchanted, statChoice, selectedTier.bonus);
                suffix = StatSuffix(selectedTier.bonus, statChoice);
                break;
            case 13: case 14: // Phoenix Fire, Frostbite (1.3.6: kind "phoenix" or "frostbite", +30 weapon power)
                ApplyNamedKind(enchanted, enchantKindCode);
                suffix = NamedEnchantTag(tierChoice);
                break;
            case 15: case 16: case 17: // 1.3.5: Sunbane, Stonebane, Godbane: no stat and no name tag, the kind code is the whole effect
                suffix = "";
                break;
            default:
                suffix = "";
                break;
        }

        // Update name. The tag is kept off a name it would push to 40 or more (the enchant lists, the curse removal rows
        // and the Dash width rows are sized to that longest name); 1.3.7: the enchant itself is applied either way and the
        // player is told the tag was left off.
        bool tagFits = suffix.Length == 0 || enchanted.Name.Length + suffix.Length < 40;
        if (tagFits)
            enchanted.Name += suffix;

        // v1.1.7: the item gains the gold actually charged (after discounts, before tax), not half
        // again its own worth. The x1.5 compounded, and the enchant count that was meant to stop it
        // at five was lost on every trip through the backpack. Resale is at most 0.8 of value (the
        // best fence), so an enchant now always costs more than it adds.
        AddEnchantValue(enchanted, enchantCost);

        // Apply enchanted item back to its source (equipped slot or inventory index).
        writeBack(enchanted);

        // Dramatic enchantment scene
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.enchant_anvil", _ownerName, ItemNames.Display(selectedEquip)), "gray");
        await Pacing.Wait(500);
        DisplayMessage(Loc.Get("magic_shop.enchant_sparks"), "magenta");
        await Pacing.Wait(500);
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.enchant_result", ItemNames.Display(selectedEquip), ItemNames.Display(enchanted)), "bright_green");
        if (!tagFits)
            DisplayMessage(Loc.Get("magic_shop.enchant_tag_skipped"), "yellow");

        // Track stats
        player.Statistics?.RecordEnchantment(enchantCost);
        player.Statistics?.RecordGoldSpent(enchantCost);
        // no sale tax here: an enchantment is charged without tax, so there is none to hand to the crown and the city
        // Achievements
        AchievementSystem.TryUnlock(player, "first_enchant");
        if ((player.Statistics?.TotalEnchantmentsApplied ?? 0) >= 10)
            AchievementSystem.TryUnlock(player, "master_enchanter");

        await terminal.WaitForKey();
    }

    /// <summary>
    /// Map a (tierChoice, statChoice) pair to a stable enchant-kind code stored on
    /// the equipment via Equipment.AddEnchantedKind. Used to refuse a second
    /// enchant of the same kind on the same item. Stat tiers (1-4, 10-12) collapse
    /// to the chosen stat code so a player can't stack +6 Dex twice across two
    /// different tiers either. Named tiers map to the enchant name.
    /// </summary>
    private static string GetEnchantKindCode(int tierChoice, int statChoice)
    {
        // Stat-bearing tiers all share their stat code -- enchanting +Dex at tier 1
        // and then again at tier 10 is still "the same stat" and gets blocked.
        bool isStatTier = (tierChoice >= 1 && tierChoice <= 4) || (tierChoice >= 10 && tierChoice <= 12);
        if (isStatTier)
        {
            return statChoice switch
            {
                1  => "pow",
                2  => "str",
                3  => "dex",
                4  => "def",
                5  => "wis",
                6  => "arm",
                7  => "con",
                8  => "int",
                9  => "cha",
                10 => "agi",
                11 => "sta",
                _  => ""
            };
        }
        return tierChoice switch
        {
            5  => "bless",  // Divine Blessing
            6  => "ocean",  // Ocean's Touch
            7  => "ward",   // Ward
            8  => "pred",   // Predator
            9  => "life",   // Lifedrinker
            13 => PhoenixKind,     // Phoenix Fire (1.3.6; "fire" before)
            14 => FrostbiteKind,   // Frostbite (1.3.6; "frost" before)
            15 => "sunbane",    // 1.3.5: the god counters (CounterKindCodes)
            16 => "stonebane",
            17 => "godbane",
            _  => ""
        };
    }

    /// <summary>v1.2.5: what a named enchant tier adds to an item. 1.3.6: this is the form before 1.3.6, Phoenix Fire
    /// and Frostbite at GameConfig.LegacyElementEnchantWeaponPower (kind "fire" or "frost"); the enchant and the four
    /// sites that read what an enchant on an item added go through ApplyNamedKind, which reads the item's kind code.</summary>
    internal static void ApplyNamedEnchant(Equipment e, int tierChoice) =>
        ApplyNamedEnchant(e, tierChoice, GameConfig.LegacyElementEnchantWeaponPower);

    /// <summary>1.3.6: what the named enchant of this kind code adds: Phoenix Fire and Frostbite the weapon power of
    /// their code (ElementKindWeaponPower), every other named kind as its tier. A code of no named tier adds nothing.</summary>
    internal static void ApplyNamedKind(Equipment e, string kind)
    {
        int tier = NamedTierOf(kind);
        if (tier > 0) ApplyNamedEnchant(e, tier, ElementKindWeaponPower(kind));
    }

    /// <summary>1.3.6: what a named enchant tier writes now, as the shop does (its kind code from 1.3.6: Phoenix Fire
    /// and Frostbite "phoenix" and "frostbite", +30 weapon power). The wiki export reads it.</summary>
    internal static void ApplyNamedTier(Equipment e, int tier) => ApplyNamedKind(e, GetEnchantKindCode(tier, 0));

    private static void ApplyNamedEnchant(Equipment e, int tierChoice, int elementPower)
    {
        switch (tierChoice)
        {
            case 5: // Divine Blessing
                e.StrengthBonus += 3; e.DexterityBonus += 3; e.DefenceBonus += 3; e.WisdomBonus += 3;
                e.WeaponPower += 3; e.ArmorClass += 3;
                break;
            case 6: e.IntelligenceBonus += 6; e.WisdomBonus += 4; break;      // Ocean's Touch
            case 7: e.MagicResistance += 20; e.DefenceBonus += 2; break;      // Ward
            case 8: e.CriticalChanceBonus += 5; e.CriticalDamageBonus += 10; break;   // Predator
            case 9: e.LifeSteal += EnchantTiers[8].bonus; break;              // Lifedrinker (1.3.5: the table's bonus, as its description shows)
            case 13: e.WeaponPower += elementPower; e.HasFireEnchant = true; break;     // Phoenix Fire
            case 14: e.WeaponPower += elementPower; e.HasFrostEnchant = true; break;    // Frostbite
        }
    }

    // v1.2.5: the enchant-touched stats of a record as one vector, to compare an item with its template.
    private static int[] StatVector(Equipment.EnchantBaseRecord r) => new[]
    {
        r.WeaponPower, r.ArmorClass, r.StrengthBonus, r.DexterityBonus, r.ConstitutionBonus, r.IntelligenceBonus,
        r.WisdomBonus, r.CharismaBonus, r.DefenceBonus, r.StaminaBonus, r.AgilityBonus, r.CriticalChanceBonus,
        r.CriticalDamageBonus, r.MagicResistance, r.LifeSteal,
    };

    /// <summary>v1.2.5: the form enchant removal returns an item to. The record taken before its first enchant
    /// when there is one; for an item enchanted before 1.2.5 (no record), its built-in template, but only when
    /// the item is exactly that template plus the enchants its kind list names; otherwise null (unknown).</summary>
    internal static Equipment.EnchantBaseRecord? EnchantBaseOf(Equipment item)
    {
        var recorded = item.GetEnchantBase();
        if (recorded != null) return recorded;
        var template = VerifiedTemplate(item);
        return template?.ToEnchantBaseRecord();
    }

    /// <summary>v1.2.5: the built-in template (same name once the enchant tags are stripped, same slot) that this
    /// item is plus its recorded enchants and nothing else: every field an enchant never touches equal, the
    /// named enchants' exact amounts, each stat enchant one stat tier's bonus on its own stat. Failure damage,
    /// a rolled loot item or a kind list that does not match the enchant count all fail the check.</summary>
    internal static Equipment? VerifiedTemplate(Equipment item)
    {
        var kinds = item.GetEnchantedKinds();
        if (kinds.Count == 0 || kinds.Count != item.GetEnchantmentCount()) return null;
        string baseName = StripEnchantTags(item.Name);
        foreach (var t in EquipmentDatabase.GetBuiltInTemplates())
            if (t.Slot == item.Slot && t.Name == baseName && IsTemplatePlusKinds(item, t, kinds))
                return t;
        return null;
    }

    private static bool IsTemplatePlusKinds(Equipment item, Equipment t, List<string> kinds)
    {
        bool untouchedSame = item.Handedness == t.Handedness && item.WeaponType == t.WeaponType && item.ArmorType == t.ArmorType
            && item.Rarity == t.Rarity && item.MinLevel == t.MinLevel && item.MaxHPBonus == t.MaxHPBonus && item.MaxManaBonus == t.MaxManaBonus
            && item.ShieldBonus == t.ShieldBonus && item.BlockChance == t.BlockChance && item.PoisonDamage == t.PoisonDamage
            && item.ManaSteal == t.ManaSteal && item.ArmorPiercing == t.ArmorPiercing && item.Thorns == t.Thorns
            && item.HPRegen == t.HPRegen && item.ManaRegen == t.ManaRegen && item.HasLightningEnchant == t.HasLightningEnchant
            && item.HasPoisonEnchant == t.HasPoisonEnchant && item.HasHolyEnchant == t.HasHolyEnchant
            && item.HasShadowEnchant == t.HasShadowEnchant && item.HasBossSlayer == t.HasBossSlayer && item.HasTitanResolve == t.HasTitanResolve
            && item.Value >= t.Value;
        if (!untouchedSame) return false;

        // The template with every named enchant on the list applied, and each stat enchant's stat noted.
        var expected = t.Clone();
        var statTiers = Enumerable.Range(1, EnchantTiers.Length).Where(tier => tier <= 4 || (tier >= 10 && tier <= 12)).ToList();
        var statBonuses = statTiers.Select(tier => EnchantTiers[tier - 1].bonus).ToHashSet();
        var statFields = new List<int>();
        foreach (var kind in kinds)
        {
            int named = NamedTierOf(kind);
            if (named > 0) { ApplyNamedKind(expected, kind); continue; }   // 1.3.6: the delta of the item's own kind code
            if (Array.IndexOf(CounterKindCodes, kind) >= 0) continue;   // 1.3.5: a god counter adds no stat and no tag
            int stat = Enumerable.Range(1, StatNames.Length).FirstOrDefault(st => GetEnchantKindCode(1, st) == kind);
            if (stat == 0) return false;
            var unit = new Equipment();
            ApplyEquipmentStatBonus(unit, stat, 1);
            statFields.Add(Array.IndexOf(StatVector(unit.ToEnchantBaseRecord()), 1));
        }
        if (item.HasFireEnchant != expected.HasFireEnchant || item.HasFrostEnchant != expected.HasFrostEnchant) return false;
        var have = StatVector(item.ToEnchantBaseRecord());
        var want = StatVector(expected.ToEnchantBaseRecord());
        for (int i = 0; i < have.Length; i++)
        {
            int extra = have[i] - want[i];
            if (statFields.Contains(i) ? !statBonuses.Contains(extra) : extra != 0) return false;
        }
        return true;
    }

    /// <summary>1.3.5: the random source of the 4th and 5th enchant failure roll and of the enchant a failure
    /// destroys. A test sets its own and puts this back.</summary>
    internal static Random EnchantRandom = Random.Shared;

    // 1.3.6: both codes of an element are its tier: "fire" and "phoenix" 13, "frost" and "frostbite" 14.
    private static int NamedTierOf(string kind) =>
        kind == LegacyFireKind ? 13 : kind == LegacyFrostKind ? 14
        : NamedEnchantTags.Select(n => n.Tier).FirstOrDefault(tier => GetEnchantKindCode(tier, 0) == kind);

    private static int StatOf(string kind) =>
        Enumerable.Range(1, StatNames.Length).FirstOrDefault(st => GetEnchantKindCode(1, st) == kind);

    private static int GetEquipmentStat(Equipment e, int statChoice) => statChoice switch
    {
        1 => e.WeaponPower, 2 => e.StrengthBonus, 3 => e.DexterityBonus, 4 => e.DefenceBonus, 5 => e.WisdomBonus,
        6 => e.ArmorClass, 7 => e.ConstitutionBonus, 8 => e.IntelligenceBonus, 9 => e.CharismaBonus,
        10 => e.AgilityBonus, 11 => e.StaminaBonus, _ => 0,
    };

    // 1.3.5: the [E:N] count one lower (the marker goes at zero), and one code off the [ES:...] kind list.
    private static void DropOneFromCount(Equipment e)
    {
        int current = e.GetEnchantmentCount();
        if (current <= 0) return;
        string marker = current > 1 ? $" [E:{current - 1}]" : "";
        e.Description = System.Text.RegularExpressions.Regex.Replace(e.Description ?? "", @"\s*\[E:\d+\]", marker).Trim();
    }

    private static void RemoveKind(Equipment e, string code)
    {
        var kinds = e.GetEnchantedKinds();
        if (!kinds.Remove(code)) return;
        string marker = kinds.Count > 0 ? $" [ES:{string.Join(",", kinds)}]" : "";
        e.Description = System.Text.RegularExpressions.Regex.Replace(e.Description ?? "", @"\s*\[ES:[a-z,]+\]", marker).Trim();
    }

    /// <summary>1.3.5: a failed 4th or 5th enchant destroys one existing enchant picked at random, as
    /// enchant_failure_warning and enchant_risk_4 say. When the item's base form is known (EnchantBaseOf) and every
    /// counted enchant is on its kind list, the item keeps its base form plus every other enchant: the destroyed
    /// one's stats, fire or frost flag, name tag and kind go, and nothing else moves (the value keeps what was paid).
    /// A stat enchant's amount is its stat above the base form less what the named enchants on the list add to it.
    /// Otherwise (an item enchanted before 1.2.5 that matches no template, or a kind list shorter than the count) one
    /// of the counted enchants is picked: a named kind loses its own fixed amounts and its flag, a stat kind the amount
    /// in its name tag, or with no tag the largest stat tier bonus its stat still holds (all of it when
    /// that is less than the smallest), never below zero; an enchant
    /// the kind list never recorded lowers the count only. In every path the count drops by one.
    /// Returns the changed copy and the destroyed kind ("" for one the list never recorded).</summary>
    internal static (Equipment Item, string Kind) DestroyOneEnchant(Equipment item, Random rng)
    {
        var damaged = item.Clone();
        var kinds = item.GetEnchantedKinds();
        int count = item.GetEnchantmentCount();
        if (count <= 0) return (damaged, "");
        var baseForm = kinds.Count == count ? EnchantBaseOf(item) : null;
        string kind;
        if (baseForm != null)
            kind = kinds[rng.Next(kinds.Count)];
        else
        {
            int pick = rng.Next(count);
            kind = pick < kinds.Count ? kinds[pick] : "";
        }
        DropOneFromCount(damaged);
        if (kind.Length == 0) return (damaged, "");
        RemoveKind(damaged, kind);

        int named = NamedTierOf(kind);
        if (named > 0)
        {
            var delta = new Equipment();
            ApplyNamedKind(delta, kind);   // 1.3.6: the delta of the destroyed kind code (fire or frost 20, phoenix or frostbite 30)
            var now = damaged.ToEnchantBaseRecord();
            var off = delta.ToEnchantBaseRecord();
            foreach (var prop in typeof(Equipment.EnchantBaseRecord).GetProperties().Where(p => p.PropertyType == typeof(int)))
            {
                int v = (int)prop.GetValue(now)!, d = (int)prop.GetValue(off)!;
                prop.SetValue(now, baseForm != null ? v - d : Math.Max(Math.Min(v, 0), v - d));
            }
            damaged.ApplyEnchantBaseRecord(now);
            if (delta.HasFireEnchant) damaged.HasFireEnchant = baseForm?.HasFireEnchant ?? false;
            if (delta.HasFrostEnchant) damaged.HasFrostEnchant = baseForm?.HasFrostEnchant ?? false;
            string namedTag = NamedEnchantTag(named);
            int at = damaged.Name.IndexOf(namedTag, StringComparison.Ordinal);
            if (at >= 0) damaged.Name = damaged.Name.Remove(at, namedTag.Length);
            return (damaged, kind);
        }

        int stat = StatOf(kind);
        if (stat == 0) return (damaged, kind);
        var tag = System.Text.RegularExpressions.Regex.Match(damaged.Name, $@"\s\+(\d+) {StatNames[stat - 1]}(?!\w)");
        int have = GetEquipmentStat(item, stat);
        int amount;
        if (baseForm != null)
            amount = StatBonusOverBase(item, baseForm, stat);
        else
        {
            var statBonuses = Enumerable.Range(1, EnchantTiers.Length).Where(t => t <= 4 || (t >= 10 && t <= 12))
                .Select(t => EnchantTiers[t - 1].bonus);
            amount = tag.Success ? int.Parse(tag.Groups[1].Value)
                : statBonuses.Where(b => b <= have).DefaultIfEmpty(Math.Max(0, have)).Max();
            amount = Math.Min(amount, Math.Max(0, have));
        }
        ApplyEquipmentStatBonus(damaged, stat, -amount);
        if (tag.Success) damaged.Name = damaged.Name.Remove(tag.Index, tag.Length);
        return (damaged, kind);
    }

    /// <summary>1.3.5: what the stat enchant on this stat adds, from the item's base form: the stat less the base
    /// form's stat less what the named enchants on its kind list add to it, never below zero.</summary>
    private static int StatBonusOverBase(Equipment item, Equipment.EnchantBaseRecord baseForm, int stat)
    {
        var baseItem = new Equipment();
        baseItem.ApplyEnchantBaseRecord(baseForm);
        int namedOnStat = item.GetEnchantedKinds().Where(k => NamedTierOf(k) > 0)
            .Sum(k => { var d = new Equipment(); ApplyNamedKind(d, k); return GetEquipmentStat(d, stat); });   // 1.3.6: by kind code
        return Math.Max(0, GetEquipmentStat(item, stat) - GetEquipmentStat(baseItem, stat) - namedOnStat);
    }

    /// <summary>1.3.5: the bonus the item's stat enchant on this stat carries, read from its own record: the
    /// EnchantBase form (EnchantBaseOf) by DestroyOneEnchant's arithmetic, when every counted enchant is on the kind
    /// list and that stat's kind is on it; otherwise null (the item does not record it).</summary>
    internal static int? CarriedStatBonus(Equipment item, int stat)
    {
        var kinds = item.GetEnchantedKinds();
        if (stat < 1 || stat > StatNames.Length || !kinds.Contains(GetEnchantKindCode(1, stat))) return null;
        if (kinds.Count != item.GetEnchantmentCount()) return null;
        var baseForm = EnchantBaseOf(item);
        return baseForm == null ? null : StatBonusOverBase(item, baseForm, stat);
    }

    /// <summary>1.3.5: whether a full item still has a stat enchant a higher stat tier could replace.</summary>
    private static bool HasUpgradableStatEnchant(Equipment item)
    {
        int top = Enumerable.Range(1, EnchantTiers.Length).Where(t => t <= 4 || (t >= 10 && t <= 12)).Max(t => EnchantTiers[t - 1].bonus);
        return Enumerable.Range(1, StatNames.Length).Any(st => CarriedStatBonus(item, st) is int b && b < top);
    }

    /// <summary>1.3.5: a copy of the item with its stat enchant on this stat taken off whole, the way a failure
    /// destroys one: the bonus, the " +N Xxx" name tag, the kind code and one from the count; every other enchant
    /// and stat stays and the value keeps what was paid.</summary>
    internal static Equipment WithoutStatEnchant(Equipment item, int stat, int bonus)
    {
        var e = item.Clone();
        DropOneFromCount(e);
        RemoveKind(e, GetEnchantKindCode(1, stat));
        ApplyEquipmentStatBonus(e, stat, -bonus);
        var tag = System.Text.RegularExpressions.Regex.Match(e.Name, $@"\s\+\d+ {StatNames[stat - 1]}(?!\w)");
        if (tag.Success) e.Name = e.Name.Remove(tag.Index, tag.Length);
        return e;
    }

    private static void ApplyEquipmentStatBonus(Equipment equip, int statChoice, int bonus)
    {
        switch (statChoice)
        {
            case 1:  equip.WeaponPower       += bonus; break;
            case 2:  equip.StrengthBonus     += bonus; break;
            case 3:  equip.DexterityBonus    += bonus; break;
            case 4:  equip.DefenceBonus      += bonus; break;
            case 5:  equip.WisdomBonus       += bonus; break;
            case 6:  equip.ArmorClass        += bonus; break;
            case 7:  equip.ConstitutionBonus += bonus; break;
            case 8:  equip.IntelligenceBonus += bonus; break;
            case 9:  equip.CharismaBonus     += bonus; break;
            case 10: equip.AgilityBonus      += bonus; break;
            case 11: equip.StaminaBonus      += bonus; break;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // ENCHANTMENT REMOVAL - Remove enchantments from dynamic equipment
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>1.3.5: one row of the enchant removal list: number, slot label (EnchantSlotLabel, or the bag label),
    /// the shown name with its enchant count, and the cursed tag.</summary>
    internal static string RemovalRow(int number, string label, Equipment equip) =>
        $"  ({number}) {label}: {ItemNames.Display(equip)} [E:{equip.GetEnchantmentCount()}]{(equip.IsCursed ? Loc.Get("shop.cursed_tag") : "")}";

    private async Task RemoveEnchantment(Character player)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("magic_shop.enchant_removal"), "magenta");
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.remove_nods", _ownerName), "cyan");
        DisplayMessage("");

        // Find enchanted equipment
        var enchantableSlots = new[] {
            EquipmentSlot.MainHand, EquipmentSlot.OffHand, EquipmentSlot.Head, EquipmentSlot.Body,
            EquipmentSlot.Arms, EquipmentSlot.Hands, EquipmentSlot.Legs, EquipmentSlot.Feet,
            EquipmentSlot.Waist, EquipmentSlot.Face, EquipmentSlot.Cloak,
            EquipmentSlot.Neck, EquipmentSlot.LFinger, EquipmentSlot.RFinger
        };

        // 1.3.5: worn items first, then enchanted items in the backpack, each with a writeBack to where it came from
        // (the enchant list's pattern), labelled as the enchant list labels them.
        var enchantedItems = new List<(string label, Equipment equip, System.Action<Equipment> writeBack)>();
        foreach (var slot in enchantableSlots)
        {
            var equip = player.GetEquipment(slot);
            if (equip == null || equip.GetEnchantmentCount() <= 0) continue;
            var capturedSlot = slot;
            enchantedItems.Add((EnchantSlotLabel(slot), equip, (newEq) =>
            {
                // 1.3.1: straight back into the slot it came from, as the enchant write does.
                EquipmentDatabase.RegisterDynamic(newEq);
                player.EquippedItems[capturedSlot] = newEq.Id;
                player.RecalculateStats();
            }));
        }
        if (player.Inventory != null)
        {
            for (int i = 0; i < player.Inventory.Count; i++)
            {
                var item = player.Inventory[i];
                if (!IsEnchantableInventoryItem(item)) continue;
                var equipFromBag = ConvertInventoryItemToEquipmentForEnchant(item);
                if (equipFromBag.GetEnchantmentCount() <= 0) continue;
                var capturedIdx = i;
                enchantedItems.Add((Loc.Get("magic_shop.slot_bag"), equipFromBag, (newEq) =>
                {
                    EquipmentDatabase.RegisterDynamic(newEq);
                    if (capturedIdx >= 0 && capturedIdx < player.Inventory.Count)
                        player.Inventory[capturedIdx] = player.ConvertEquipmentToLegacyItem(newEq);
                }));
            }
        }
        for (int i = 0; i < enchantedItems.Count; i++)
            DisplayMessage(RemovalRow(i + 1, enchantedItems[i].label, enchantedItems[i].equip),
                enchantedItems[i].equip.IsCursed ? "red" : enchantedItems[i].equip.GetRarityColor());

        if (enchantedItems.Count == 0)
        {
            DisplayMessage(Loc.Get("magic_shop.no_enchanted_equipment"), "gray");
            await terminal.WaitForKey();
            return;
        }

        DisplayMessage("");
        DisplayMessage(Loc.Get("shop.strip_enchant_warning"), "red");
        long removalCost = ApplyAllPriceModifiers(5000 + (player.Level * 200), player);
        DisplayMessage(Loc.Get("magic_shop.removal_cost", $"{removalCost:N0}"), "yellow");
        DisplayMessage("");
        var input = await terminal.GetInput(Loc.Get("magic_shop.select_item_cancel"));
        if (!int.TryParse(input, out int choice) || choice < 1 || choice > enchantedItems.Count)
        {
            await terminal.WaitForKey();
            return;
        }

        var (_, rmEquip, rmWriteBack) = enchantedItems[choice - 1];
        // 1.3.2: a cursed item is refused here as it is for enchanting: nothing is charged or changed.
        if (rmEquip.IsCursed)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.cursed_no_enchant"), "red");
            DisplayMessage(Loc.Get("magic_shop.remove_curse_first"), "cyan");
            await terminal.WaitForKey();
            return;
        }

        // v1.2.5: removal returns the item to its base form; when that form is not known, nothing is done
        // and nothing is charged (clearing the count but keeping the powers would let enchants stack).
        var baseForm = EnchantBaseOf(rmEquip);
        if (baseForm == null)
        {
            DisplayMessage(Loc.Get("magic_shop.remove_no_base"), "red");
            await terminal.WaitForKey();
            return;
        }

        if (player.Gold < removalCost)
        {
            DisplayMessage(Loc.Get("magic_shop.remove_no_gold"), "red");
            await terminal.WaitForKey();
            return;
        }

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync(UIHelper.PromptRows(terminal, Loc.Get("magic_shop.remove_enchant_confirm", ItemNames.Display(rmEquip)))))
        {
            await terminal.WaitForKey();
            return;
        }

        player.Gold -= removalCost;
        SmugglersCache.Spend(player);   // 1.3.10 (P6)

        // v1.2.5: back to the base form: every stat, the fire and frost flags, the value and the name the
        // enchants changed. The record goes too, so a later first enchant records afresh.
        var stripped = rmEquip.Clone();
        stripped.ApplyEnchantBaseRecord(baseForm);
        stripped.EnchantBase = "";
        stripped.ClearEnchantMarkers();   // v1.1.7: the count and the kinds, so paid removal really frees the item

        // Strip every tag an enchant writes (v1.2.5: the list is NamedEnchantTag, so Phoenix Fire and
        // Frostbite are stripped too, and so is a stale tag on the base name)
        stripped.Name = StripEnchantTags(stripped.Name);

        // 1.3.1: straight back to where it came from (1.3.5: a worn slot or its backpack place).
        rmWriteBack(stripped);

        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.remove_dissolve"), "magenta");
        DisplayMessage(Loc.Get("magic_shop.remove_restored", ItemNames.Display(stripped)), "yellow");
        player.Statistics?.RecordGoldSpent(removalCost);

        await terminal.WaitForKey();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PROCEDURAL ACCESSORY SHOP - Rings/Necklaces from ShopItemGenerator
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Get filtered shop items for the given accessory category
    /// </summary>
    private List<Equipment> GetShopItemsForCategory(AccessoryCategory category)
    {
        var allItems = category == AccessoryCategory.Rings
            ? EquipmentDatabase.GetShopRings()
            : EquipmentDatabase.GetShopNecklaces();

        int playerLevel = currentPlayer?.Level ?? 1;
        return allItems
            .Where(e => e.MinLevel <= playerLevel + 15 && e.MinLevel >= Math.Max(1, playerLevel - 20))
            .ToList();
    }

    /// <summary>
    /// Display paginated accessory items for the selected category
    /// </summary>
    private void ShowAccessoryCategoryItems(AccessoryCategory category)
    {
        var player = currentPlayer;
        var items = GetShopItemsForCategory(category);
        string categoryName = category == AccessoryCategory.Rings ? Loc.Get("magic_shop.rings") : Loc.Get("magic_shop.necklaces");

        int totalPages = Math.Max(1, (items.Count + AccessoryItemsPerPage - 1) / AccessoryItemsPerPage);
        if (_accessoryPage >= totalPages) _accessoryPage = totalPages - 1;

        terminal.ClearScreen();

        // Header
        WriteSectionHeader(categoryName, "bright_yellow");
        terminal.WriteLine("");

        // Gold + item count + page
        terminal.SetColor("yellow");
        terminal.Write($"  {Loc.Get("ui.gold")}: ");
        terminal.SetColor("bright_yellow");
        terminal.Write($"{player.Gold:N0}");
        terminal.SetColor("gray");
        terminal.WriteLine($"     {Loc.Get("magic_shop.items_available", $"{items.Count}", $"{_accessoryPage + 1}", $"{totalPages}")}");
        terminal.WriteLine("");

        // Show currently equipped item
        Equipment? currentItem = null;
        if (category == AccessoryCategory.Rings)
        {
            var lf = player.GetEquipment(EquipmentSlot.LFinger);
            var rf = player.GetEquipment(EquipmentSlot.RFinger);
            if (lf != null)
            {
                terminal.SetColor("cyan");
                terminal.Write($"  {Loc.Get("inventory.slot_left_ring")}: ");
                terminal.SetColor("bright_white");
                terminal.Write(lf.Name);
                var lfStats = GetAccessoryBonusDescription(lf);
                if (!string.IsNullOrEmpty(lfStats)) { terminal.SetColor("green"); terminal.Write($"  {lfStats}"); }
                terminal.WriteLine("");
            }
            if (rf != null)
            {
                terminal.SetColor("cyan");
                terminal.Write($"  {Loc.Get("inventory.slot_right_ring")}: ");
                terminal.SetColor("bright_white");
                terminal.Write(rf.Name);
                var rfStats = GetAccessoryBonusDescription(rf);
                if (!string.IsNullOrEmpty(rfStats)) { terminal.SetColor("green"); terminal.Write($"  {rfStats}"); }
                terminal.WriteLine("");
            }
            currentItem = lf ?? rf;
        }
        else
        {
            currentItem = player.GetEquipment(EquipmentSlot.Neck);
            if (currentItem != null)
            {
                terminal.SetColor("cyan");
                terminal.Write($"  {Loc.Get("magic_shop.equipped_label")} ");
                terminal.SetColor("bright_white");
                terminal.Write(ItemNames.Display(currentItem));
                var eqStats = GetAccessoryBonusDescription(currentItem);
                if (!string.IsNullOrEmpty(eqStats)) { terminal.SetColor("green"); terminal.Write($"  {eqStats}"); }
                terminal.WriteLine("");
            }
        }
        terminal.WriteLine("");

        // Column header
        terminal.SetColor("bright_blue");
        terminal.WriteLine(Loc.Get("magic_shop.accessory_col_header"));
        WriteDivider(73);
        if (currentItem != null)
        {
            terminal.SetColor("darkgray");
            terminal.Write("  ");
            terminal.SetColor("bright_green");
            terminal.Write("[+]");
            terminal.SetColor("darkgray");
            terminal.Write($" {Loc.Get("magic_shop.legend_upgrade")}  ");
            terminal.SetColor("red");
            terminal.Write("[-]");
            terminal.SetColor("darkgray");
            terminal.WriteLine($" {Loc.Get("magic_shop.legend_downgrade")}");
        }

        // Items on this page
        int start = _accessoryPage * AccessoryItemsPerPage;
        int end = Math.Min(start + AccessoryItemsPerPage, items.Count);

        for (int i = start; i < end; i++)
        {
            var item = items[i];
            long price = ApplyAllPriceModifiers(item.Value, player);
            bool canAfford = player.Gold >= price;
            bool meetsLevel = player.Level >= item.MinLevel;
            bool canBuy = canAfford && meetsLevel;
            int displayNum = i - start + 1;

            // Number
            terminal.SetColor(canBuy ? "bright_cyan" : "darkgray");
            terminal.Write($" {displayNum,2}. ");

            // Name (colored by rarity if affordable, dim if not)
            terminal.SetColor(canBuy ? item.GetRarityColor() : "darkgray");
            terminal.Write(ItemNames.Column(item, 26));

            // Level requirement
            if (item.MinLevel > 1)
            {
                terminal.SetColor(!meetsLevel ? "red" : (canBuy ? "bright_cyan" : "darkgray"));
                terminal.Write($"{item.MinLevel,3}  ");
            }
            else
            {
                terminal.SetColor(canBuy ? "bright_cyan" : "darkgray");
                terminal.Write($"{"--",3}  ");
            }

            // Price
            terminal.SetColor(canBuy ? "yellow" : "darkgray");
            terminal.Write($"{price,10:N0}  ");

            // Bonus stats
            var bonuses = GetAccessoryBonusDescription(item);
            if (!string.IsNullOrEmpty(bonuses))
            {
                terminal.SetColor(canBuy ? "green" : "darkgray");
                terminal.Write(bonuses);
            }

            // Upgrade indicator
            if (canBuy && currentItem != null)
            {
                int itemScore = GetAccessoryScore(item);
                int currentScore = GetAccessoryScore(currentItem);
                if (itemScore > currentScore)
                {
                    terminal.SetColor("bright_green");
                    terminal.Write(" [+]");
                }
                else if (itemScore < currentScore)
                {
                    terminal.SetColor("red");
                    terminal.Write(" [-]");
                }
            }

            terminal.WriteLine("");
        }

        terminal.WriteLine("");

        // Navigation bar
        terminal.SetColor("darkgray");
        terminal.Write("  [");
        terminal.SetColor("bright_yellow");
        terminal.Write("#");
        terminal.SetColor("darkgray");
        terminal.Write($"]{Loc.Get("shop.buy")}  ");

        if (_accessoryPage > 0)
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("P");
            terminal.SetColor("darkgray");
            terminal.Write($"]{Loc.Get("magic_shop.menu_prev")}  ");
        }

        if (_accessoryPage < totalPages - 1)
        {
            terminal.SetColor("darkgray");
            terminal.Write("[");
            terminal.SetColor("bright_yellow");
            terminal.Write("N");
            terminal.SetColor("darkgray");
            terminal.Write($"]{Loc.Get("magic_shop.menu_next")}  ");
        }

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("S");
        terminal.SetColor("darkgray");
        terminal.Write($"]{Loc.Get("shop.sell")}  ");

        terminal.SetColor("darkgray");
        terminal.Write("[");
        terminal.SetColor("bright_yellow");
        terminal.Write("B");
        terminal.SetColor("darkgray");
        terminal.Write("]");
        terminal.SetColor("red");
        terminal.WriteLine(Loc.Get("inventory.back"));
        terminal.WriteLine("");

        ShowStatusLine();
    }

    /// <summary>
    /// Handle input while browsing an accessory category
    /// </summary>
    private async Task<bool> ProcessAccessoryCategoryChoice(string choice, Character player)
    {
        switch (choice)
        {
            case "R":
                _currentAccessoryCategory = null;
                _accessoryPage = 0;
                await NavigateToLocation(GameLocation.MainStreet);
                return true;

            case "B":
            case "X":
            case "Q": // v0.64.2: Q backs out one level everywhere (key-consistency feedback)
                _currentAccessoryCategory = null;
                _accessoryPage = 0;
                RequestRedisplay();
                return false;

            case "P":
                if (_accessoryPage > 0) _accessoryPage--;
                RequestRedisplay();
                return false;

            case "N":
            {
                var items = GetShopItemsForCategory(_currentAccessoryCategory!.Value);
                int totalPages = Math.Max(1, (items.Count + AccessoryItemsPerPage - 1) / AccessoryItemsPerPage);
                if (_accessoryPage < totalPages - 1) _accessoryPage++;
                RequestRedisplay();
                return false;
            }

            case "S":
                await SellAccessory(player);
                return false;

            default:
                if (int.TryParse(choice, out int itemNum) && itemNum >= 1 && _currentAccessoryCategory.HasValue)
                {
                    await BuyAccessoryItem(_currentAccessoryCategory.Value, itemNum, player);
                }
                return false;
        }
    }

    /// <summary>
    /// Purchase a specific accessory item by page-relative index
    /// </summary>
    private async Task BuyAccessoryItem(AccessoryCategory category, int itemIndex, Character player)
    {
        var items = GetShopItemsForCategory(category);
        int actualIdx = _accessoryPage * AccessoryItemsPerPage + itemIndex - 1;
        if (actualIdx < 0 || actualIdx >= items.Count) return;

        var item = items[actualIdx];
        long price = ApplyAllPriceModifiers(item.Value, player);
        var (kingTax, cityTax, totalWithTax) = CityControlSystem.CalculateTaxedPrice(price);

        // v1.2.4 (design item C): a player who can afford only a haggled price may still try;
        // the real check runs after negotiation.
        bool mayHaggle = HagglingEngine.CanHaggle(player, HagglingEngine.ShopType.Magic);
        long bestCaseTotal = mayHaggle ? CityControlSystem.CalculateTaxedPrice(price - price / 5).Item3 : totalWithTax;
        if (player.Gold < bestCaseTotal)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("magic_shop.cant_afford")}");
            await terminal.WaitForKey();
            return;
        }

        bool canEquipPersonally = player.Level >= item.MinLevel;

        if (!canEquipPersonally)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine($"  {Loc.Get("magic_shop.level_warning", $"{item.MinLevel}", $"{player.Level}")}");
            terminal.WriteLine($"  {Loc.Get("shop.item_to_inventory")}");
        }

        // Show item detail before purchase
        terminal.WriteLine("");
        terminal.SetColor("bright_white");
        terminal.WriteLine($"  {ItemNames.Display(item)}");
        terminal.SetColor("gray");
        terminal.Write($"  {Loc.Get("weapon_shop.reforge_rarity")}: ");
        terminal.SetColor(item.GetRarityColor());
        terminal.Write(InventorySystem.GetRarityName(item.Rarity));
        if (item.MinLevel > 0)
        {
            terminal.SetColor("gray");
            terminal.Write($"   {Loc.Get("ui.level")}: {item.MinLevel}+");
        }
        terminal.WriteLine("");
        var detailStats = GetAccessoryDetailedStats(item);
        if (!string.IsNullOrEmpty(detailStats))
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine($"  {detailStats}");
        }
        terminal.WriteLine("");

        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, ItemNames.Display(item), price);

        // v1.2.4 (design item C): [H]aggle over the pre-tax price; tax is recomputed on the agreed amount
        while (true)
        {
            int attemptsLeft = HagglingEngine.GetHagglingAttemptsLeft(player, HagglingEngine.ShopType.Magic);
            terminal.SetColor("white");
            terminal.Write("  " + (attemptsLeft > 0
                ? Loc.Get("shop.buy_prompt_haggle", $"{totalWithTax:N0}", attemptsLeft)
                : Loc.Get("shop.buy_prompt_no_haggle", $"{totalWithTax:N0}")));
            var confirm = (await terminal.GetInput("")).Trim().ToUpperInvariant();
            if (confirm == "H")
            {
                var haggle = await HagglingEngine.Haggle(player, HagglingEngine.ShopType.Magic, price, _ownerName, terminal);
                if (haggle.Kicked)
                {
                    player.MagicShopBarredUntilDay = GameEngine.Instance.SessionCurrentDay + 1;
                    _currentAccessoryCategory = null;
                    _accessoryPage = 0;
                    await NavigateToLocation(GameLocation.MainStreet);
                    return;
                }
                if (haggle.Price < price)
                {
                    price = haggle.Price;
                    (kingTax, cityTax, totalWithTax) = CityControlSystem.CalculateTaxedPrice(price);
                    terminal.WriteLine("  " + Loc.Get("shop.haggle_price_agreed", $"{price:N0}", $"{kingTax + cityTax:N0}"), "bright_green");
                }
                continue;
            }
            if (!GameConfig.IsAffirmative(confirm)) // v1.1.15: yesno-exempt: three-way haggle menu (H/Y/N), not a plain yes/no
            {
                return;
            }
            break;
        }

        if (player.Gold < totalWithTax)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("magic_shop.cant_afford")}");
            await terminal.WaitForKey();
            return;
        }

        // 1.3.22: the questions come before payment, and the gold is taken only once what the purchase puts in the pack
        // is known to fit. An accessory for an empty slot needs no room. A player with room ends each flow as before.
        bool toPack = !canEquipPersonally || player.AutoEquipDisabled;
        EquipmentSlot? targetSlot = null;
        if (!toPack)
        {
            // Ask whether to equip or send to inventory
            terminal.SetColor("cyan");
            var equipChoice = await terminal.GetInput($"  {Loc.Get("magic_shop.equip_or_inventory")}");
            if (equipChoice.Trim().ToUpper().StartsWith("I"))
            {
                toPack = true;
            }
            else if (category == AccessoryCategory.Rings)
            {
                // For rings, prompt which finger if both are occupied
                var lf = player.GetEquipment(EquipmentSlot.LFinger);
                var rf = player.GetEquipment(EquipmentSlot.RFinger);
                if (lf != null && rf != null)
                {
                    terminal.SetColor("cyan");
                    terminal.WriteLine($"  {Loc.Get("magic_shop.both_rings_occupied")}");
                    terminal.SetColor("white");
                    // the two labels share one width so the ring names line up in every language
                    string leftLabel = Loc.Get("magic_shop.ring_left") + ":";
                    string rightLabel = Loc.Get("magic_shop.ring_right") + ":";
                    int labelWidth = Math.Max(leftLabel.Length, rightLabel.Length) + 1;
                    if (IsScreenReader)
                    {
                        terminal.WriteLine($"    L. {TextWidth.PadRight(leftLabel, labelWidth)}{lf.Name}");
                        terminal.WriteLine($"    R. {TextWidth.PadRight(rightLabel, labelWidth)}{rf.Name}");
                        terminal.WriteLine($"    C. {Loc.Get("magic_shop.cancel_purchase")}");
                    }
                    else
                    {
                        terminal.WriteLine($"    [L] {TextWidth.PadRight(leftLabel, labelWidth)}{lf.Name}");
                        terminal.WriteLine($"    [R] {TextWidth.PadRight(rightLabel, labelWidth)}{rf.Name}");
                        terminal.WriteLine($"    [C] {Loc.Get("magic_shop.cancel_purchase")}");
                    }
                    var fingerChoice = await terminal.GetInput($"  {Loc.Get("magic_shop.replace_which_ring")}");
                    var fc = fingerChoice.Trim().ToUpper();
                    if (fc.StartsWith("C") || string.IsNullOrEmpty(fc))
                    {
                        // nothing was paid yet (before 1.3.22 the price was taken and handed back here)
                        terminal.SetColor("yellow");
                        terminal.WriteLine($"  {Loc.Get("ui.cancelled")}");
                        await terminal.WaitForKey();
                        return;
                    }
                    targetSlot = fc == "R"
                        ? EquipmentSlot.RFinger
                        : EquipmentSlot.LFinger;
                }
            }
        }

        string refusal = "";
        if (toPack)
            player.HasPackRoom(1, out refusal);
        else if (!player.CanEquipIntoPack(item, targetSlot, out string why, out bool noRoom))
        {
            // what comes off does not fit; a failure for another reason (a cursed piece worn) keeps the old fallback
            // to the pack when it has room
            if (noRoom || !player.HasPackRoom(1, out _)) refusal = why;
        }
        if (refusal.Length > 0)
        {
            terminal.SetColor("red");
            UIHelper.WriteRow(terminal, $"  {refusal}");
            await terminal.WaitForKey();
            return;
        }

        player.Gold -= totalWithTax;

        if (toPack)
        {
            // [I]nventory, or above the player's level: to the pack for companions/NPCs
            var invItem = player.ConvertEquipmentToLegacyItem(item);
            player.Inventory.Add(invItem);
            terminal.SetColor("bright_green");
            UIHelper.WriteRow(terminal, $"  {Loc.Get("shop.purchased_inventory", ItemNames.Display(item))}");
        }
        else
        {
            // If this exact item ID is already equipped (e.g., same ring on the other finger),
            // clone it as a new dynamic equipment entry so both slots have unique IDs.
            // Without this, the duplicate-ID guard in EquipItem/RecalculateStats removes one.
            var equipItem = item;
            if (player.EquippedItems.Values.Contains(item.Id))
            {
                equipItem = item.Clone();
                EquipmentDatabase.RegisterDynamic(equipItem);
            }

            if (player.EquipItem(equipItem, targetSlot, out string msg))
            {
                player.RecalculateStats();
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("magic_shop.now_wearing", ItemNames.Display(item))}");
            }
            else if (player.HasPackRoom(1, out string lateMsg))
            {
                // Equip failed: add to inventory instead
                var invItem = player.ConvertEquipmentToLegacyItem(item);
                player.Inventory.Add(invItem);
                terminal.SetColor("yellow");
                UIHelper.WriteRow(terminal, $"  {Loc.Get("shop.purchased_inventory", ItemNames.Display(item))}");
            }
            else
            {
                // 1.3.22: a late equip failure with no room: the gold goes back and nothing is added
                player.Gold += totalWithTax;
                terminal.SetColor("red");
                UIHelper.WriteRow(terminal, $"  {(string.IsNullOrEmpty(msg) ? lateMsg : msg)}");
                await terminal.WaitForKey();
                return;
            }
        }

        player.Statistics?.RecordPurchase(totalWithTax);
        player.Statistics?.RecordAccessoryPurchase(totalWithTax);
        AchievementSystem.CheckAchievements(player); // v0.61.3: immediate achievement check
        CityControlSystem.Instance.ProcessSaleTax(price);
        SmugglersCache.Spend(player);   // 1.3.10 (P6)
        // Check for equipment quest completion
        QuestSystem.OnEquipmentPurchased(player, item);

        // Check accessory collection achievement
        if (player.GetEquipment(EquipmentSlot.LFinger) != null &&
            player.GetEquipment(EquipmentSlot.RFinger) != null &&
            player.GetEquipment(EquipmentSlot.Neck) != null)
            AchievementSystem.TryUnlock(player, "accessory_collector");

        await SaveSystem.Instance.AutoSave(player);
        await terminal.WaitForKey();
    }

    /// <summary>
    /// Sell accessories from inventory (with Sell All option)
    /// </summary>
    private async Task SellAccessory(Character player)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("magic_shop.sell_accessories"), "bright_yellow");
        terminal.WriteLine("");

        // Find sellable accessories in inventory (non-equipped items)
        var sellable = new List<(Equipment item, long sellPrice)>();
        var sellableSource = new List<Item>(); // v1.1.1: the backpack item each row came from
        var fenceModifier = FactionSystem.Instance.GetFencePriceModifier();

        foreach (var invItem in player.Inventory)
        {
            // Check if this is an accessory (ring, necklace, or magic item)
            if (invItem.Type == ObjType.Magic || invItem.Type == ObjType.Fingers || invItem.Type == ObjType.Neck)
            {
                // v1.1.1: cursed and unidentified accessories were sellable at full appraisal
                // here while the weapon and armor shops refuse them.
                if (invItem.IsCursed || invItem.Cursed || !invItem.IsIdentified) continue;
                // Convert Item to Equipment for price calculation
                long sellPrice = (long)(Math.Max(1, invItem.Value / 2) * fenceModifier);
                // Use a temporary Equipment for display
                var equip = new Equipment { Name = invItem.Name, Value = invItem.Value };
                sellable.Add((equip, sellPrice));
                sellableSource.Add(invItem);
            }
        }

        // Also check for any Equipment-type accessories in inventory via equipped items scan
        // (accessories picked up from dungeon loot are Equipment objects stored differently)

        if (sellable.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("magic_shop.no_accessories_sell")}");
            await terminal.WaitForKey();
            return;
        }

        if (fenceModifier > 1.0f)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine($"  {Loc.Get("magic_shop.fence_bonus", (int)((fenceModifier - 1.0f) * 100))}");
            terminal.WriteLine("");
        }

        for (int i = 0; i < sellable.Count; i++)
        {
            var (item, sellPrice) = sellable[i];
            terminal.SetColor("bright_cyan");
            terminal.Write($"  {i + 1,2}. ");
            terminal.SetColor("white");
            terminal.Write(ItemNames.Column(item, 30));
            terminal.SetColor("yellow");
            terminal.WriteLine(Loc.Get("magic_shop.sell_for_gold", sellPrice.ToString("N0")));
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("magic_shop.sell_prompt")}");

        var input = await terminal.GetInput("  > ");
        var upper = input.Trim().ToUpper();

        if (upper == "0" || upper == "Q" || upper == "B") return;

        if (upper == "F")
        {
            // Filtered sell - sell accessories matching player-chosen criteria
            var accessoryTypes = new[] { ObjType.Magic, ObjType.Fingers, ObjType.Neck };
            await FilteredSellFromBackpack(accessoryTypes, fenceModifier);
            return;
        }

        if (upper == "A")
        {
            long totalGold = sellable.Sum(s => s.sellPrice);
            terminal.SetColor("yellow");
            terminal.Write($"  {Loc.Get("magic_shop.bulk_sell_confirm", sellable.Count, totalGold.ToString("N0"))}");
            // v1.1.15: yesno-convert-a, strict (Y/N)
            if (await terminal.AskYesNoAsync(""))
            {
                // v1.2.3: sell only the listed rows. This loop used to take every accessory,
                // including the cursed and unidentified ones the list skips, and pay more than it quoted.
                int soldCount = 0;
                for (int i = 0; i < sellableSource.Count; i++)
                {
                    if (!player.Inventory.Remove(sellableSource[i])) continue;
                    long sellPrice = sellable[i].sellPrice;
                    player.Gold += sellPrice;
                    player.Statistics?.RecordSale(sellPrice);
                    soldCount++;
                }
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  {Loc.Get("shop.sold_accessories", soldCount, $"{totalGold:N0}")}");
                await SaveSystem.Instance.AutoSave(player);
            }
        }
        else if (int.TryParse(input, out int idx) && idx >= 1 && idx <= sellable.Count)
        {
            var (item, sellPrice) = sellable[idx - 1];
            var source = sellableSource[idx - 1];
            // v1.1.1: matched by name, so with two same-named rings it paid for the one
            // selected and removed the first, which could be the other one.
            for (int i = 0; i < player.Inventory.Count; i++)
            {
                var invItem = player.Inventory[i];
                if (ReferenceEquals(invItem, source))
                {
                    player.Gold += sellPrice;
                    player.Statistics?.RecordSale(sellPrice);
                    player.Inventory.RemoveAt(i);
                    terminal.SetColor("bright_green");
                    terminal.WriteLine($"  {Loc.Get("shop.sold_single", ItemNames.Display(item), $"{sellPrice:N0}")}");
                    await SaveSystem.Instance.AutoSave(player);
                    break;
                }
            }
        }

        await terminal.WaitForKey();
    }

    /// <summary>
    /// Get compact bonus description for accessory display (max 3 bonuses to fit in column)
    /// </summary>
    internal static string GetAccessoryBonusDescription(Equipment item)
    {
        var bonuses = new List<string>();
        // v1.2.3: shop rings and necklaces from the basic material templates carry only armor,
        // so the row was blank. Armor goes first so the 4 bonus cap never drops it.
        if (item.ArmorClass != 0) bonuses.Add($"{Loc.Get("ui.stat_ac")}+{item.ArmorClass}");
        if (item.StrengthBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_str")}{(item.StrengthBonus > 0 ? "+" : "")}{item.StrengthBonus}");
        if (item.DexterityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_dex")}{(item.DexterityBonus > 0 ? "+" : "")}{item.DexterityBonus}");
        if (item.AgilityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_agi")}{(item.AgilityBonus > 0 ? "+" : "")}{item.AgilityBonus}");
        if (item.ConstitutionBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_con")}{(item.ConstitutionBonus > 0 ? "+" : "")}{item.ConstitutionBonus}");
        if (item.IntelligenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_int")}{(item.IntelligenceBonus > 0 ? "+" : "")}{item.IntelligenceBonus}");
        if (item.WisdomBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_wis")}{(item.WisdomBonus > 0 ? "+" : "")}{item.WisdomBonus}");
        if (item.CharismaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_cha")}{(item.CharismaBonus > 0 ? "+" : "")}{item.CharismaBonus}");
        if (item.DefenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_def")}{(item.DefenceBonus > 0 ? "+" : "")}{item.DefenceBonus}");
        if (item.MaxHPBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_hp")}+{item.MaxHPBonus}");
        if (item.MaxManaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_mp")}+{item.MaxManaBonus}");
        if (item.StaminaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_sta")}+{item.StaminaBonus}");
        if (item.MagicResistance != 0) bonuses.Add($"{Loc.Get("ui.stat_mr")}+{item.MagicResistance}");
        if (item.CriticalChanceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_crit")}+{item.CriticalChanceBonus}%");
        if (item.CriticalDamageBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_critd")}+{item.CriticalDamageBonus}%");
        if (item.LifeSteal != 0) bonuses.Add($"{Loc.Get("ui.stat_ls")}+{item.LifeSteal}%");
        return string.Join(" ", bonuses.Take(4));
    }

    /// <summary>
    /// Get detailed stats for purchase confirmation display (all bonuses shown)
    /// </summary>
    internal static string GetAccessoryDetailedStats(Equipment item)
    {
        var bonuses = new List<string>();
        if (item.ArmorClass != 0) bonuses.Add($"{Loc.Get("ui.stat_ac")}+{item.ArmorClass}");
        if (item.StrengthBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_str")}{(item.StrengthBonus > 0 ? "+" : "")}{item.StrengthBonus}");
        if (item.DexterityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_dex")}{(item.DexterityBonus > 0 ? "+" : "")}{item.DexterityBonus}");
        if (item.ConstitutionBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_con")}{(item.ConstitutionBonus > 0 ? "+" : "")}{item.ConstitutionBonus}");
        if (item.IntelligenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_int")}{(item.IntelligenceBonus > 0 ? "+" : "")}{item.IntelligenceBonus}");
        if (item.WisdomBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_wis")}{(item.WisdomBonus > 0 ? "+" : "")}{item.WisdomBonus}");
        if (item.DefenceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_def")}{(item.DefenceBonus > 0 ? "+" : "")}{item.DefenceBonus}");
        if (item.AgilityBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_agi")}{(item.AgilityBonus > 0 ? "+" : "")}{item.AgilityBonus}");
        if (item.CharismaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_cha")}{(item.CharismaBonus > 0 ? "+" : "")}{item.CharismaBonus}");
        if (item.MaxHPBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_hp")}+{item.MaxHPBonus}");
        if (item.MaxManaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_mp")}+{item.MaxManaBonus}");
        if (item.StaminaBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_sta")}{(item.StaminaBonus > 0 ? "+" : "")}{item.StaminaBonus}");
        if (item.MagicResistance != 0) bonuses.Add($"{Loc.Get("ui.stat_mr")}+{item.MagicResistance}");
        if (item.CriticalChanceBonus != 0) bonuses.Add($"{Loc.Get("ui.stat_crit")}+{item.CriticalChanceBonus}%");
        if (item.CriticalDamageBonus != 0) bonuses.Add($"{Loc.Get("ui.crit_damage")}+{item.CriticalDamageBonus}%");
        if (item.LifeSteal != 0) bonuses.Add($"{Loc.Get("ui.life_steal")}+{item.LifeSteal}%");
        // v0.62.1 stat-order consistency.
        bonuses.Sort(System.StringComparer.Ordinal);
        return string.Join("  ", bonuses);
    }

    /// <summary>
    /// Calculate a simple score for accessory comparison (upgrade/downgrade indicator)
    /// </summary>
    internal static int GetAccessoryScore(Equipment item)
    {
        return item.ArmorClass + item.StrengthBonus * 3 + item.DexterityBonus * 3 + item.ConstitutionBonus * 3
             + item.IntelligenceBonus * 3 + item.WisdomBonus * 3 + item.DefenceBonus * 3
             + item.AgilityBonus * 3 + item.CharismaBonus * 3 + item.StaminaBonus * 3
             + item.MaxHPBonus / 5 + item.MaxManaBonus / 5
             + item.MagicResistance + item.CriticalChanceBonus * 2
             + item.CriticalDamageBonus + item.LifeSteal * 3;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // LOVE SPELLS - Relationship magic
    // ═══════════════════════════════════════════════════════════════════════════

    // v1.2.5: name and effect are Loc keys, resolved when shown. Nothing stores or matches a spell name: the
    // daily Binding limit is kept by NPC name (_bindingOfSoulsUsedToday, LastBindingOfSoulsRealDate) and the
    // bypassCap flag, the statistics by gold.
    private static readonly (string name, int steps, long baseCost, int levelScale, int manaCost, int minLevel, bool bypassCap, string effect)[] LoveSpells = new[]
    {
        ("magic_shop.love_spell_fondness",   1, 300L,   30,  10, 3,  false, "magic_shop.love_spell_fondness_effect"),
        ("magic_shop.love_spell_attraction", 2, 1000L,  60,  20, 8,  false, "magic_shop.love_spell_attraction_effect"),
        ("magic_shop.love_spell_desire",     3, 3000L,  120, 40, 18, false, "magic_shop.love_spell_desire_effect"),
        ("magic_shop.love_spell_binding",    2, 8000L,  300, 80, 35, true,  "magic_shop.love_spell_binding_effect"),
    };

    /// <summary>v1.2.5: a spell row's second line, its effect, under the name (wrapped if a translation is long).</summary>
    private void WriteSpellEffect(string effect, string color)
    {
        terminal.SetColor(color);
        foreach (var row in UIHelper.WordWrap(effect, UIHelper.WrapWidth - 6))
            terminal.WriteLine("      " + row);
    }

    /// <summary>v1.2.5: the name field of a spell list, the longest name or the label, plus one.</summary>
    internal static int SpellNameWidth(IEnumerable<string> nameKeys) =>
        Math.Max(TextWidth.Width(Loc.Get("magic_shop.col_spell")), nameKeys.Max(k => TextWidth.Width(Loc.Get(k)))) + 1;

    /// <summary>v1.2.5: the love spell header, two rows like the spells: name, cost and mana, then the effect.</summary>
    internal static string[] LoveHeader(int nameW) => new[]
    {
        "   #  " + TextWidth.PadRight(Loc.Get("magic_shop.col_spell"), nameW) + TextWidth.PadLeft(Loc.Get("castle.header_cost"), 9) + " " + TextWidth.PadLeft(Loc.Get("ui.stat_mana"), 6),
        "      " + Loc.Get("magic_shop.col_effect"),
    };

    // v1.2.5: the relationship band in the player's language (the love_corner.rel_* names, English as before).
    private static string GetRelationshipDisplayName(int rel)
    {
        return Loc.Get(rel switch
        {
            <= 10 => "love_corner.rel_married",
            <= 20 => "love_corner.rel_love",
            <= 30 => "love_corner.rel_passion",
            <= 40 => "love_corner.rel_friendship",
            <= 50 => "love_corner.rel_trust",
            <= 60 => "love_corner.rel_respect",
            <= 70 => "love_corner.rel_neutral",
            <= 80 => "love_corner.rel_suspicious",
            <= 90 => "love_corner.rel_anger",
            <= 100 => "love_corner.rel_enemy",
            _ => "love_corner.rel_hate"
        });
    }

    private static string GetRelationshipColor(int rel)
    {
        return rel switch
        {
            <= 10 => "bright_yellow",  // Married
            <= 20 => "bright_magenta", // Love
            <= 30 => "magenta",        // Passion
            <= 40 => "bright_green",   // Friendship
            <= 50 => "green",          // Trust
            <= 60 => "cyan",           // Respect
            <= 70 => "white",          // Neutral
            <= 80 => "yellow",         // Suspicious
            <= 90 => "red",            // Anger
            <= 100 => "bright_red",    // Enemy
            _ => "bright_red"          // Hate
        };
    }

    /// <summary>v1.2.5: a picker command, "[N]ext" when the label starts with its key letter, "[N] Tovább" otherwise;
    /// "N. Next" for a screen reader. The typed letters stay N, P, S and C.</summary>
    private string PickerKey(string key, string labelKey)
    {
        string label = Loc.Get(labelKey);
        if (IsScreenReader) return $"{key}. {label}";
        var (letter, tail) = MenuKeyLabel(key, label);
        return $"[{letter}]{tail}";
    }

    internal static int PickerClassWidth(IEnumerable<NPC> shown) =>
        Math.Max(13, Math.Max(TextWidth.Width(Loc.Get("arena.col_class")), shown.Select(n => TextWidth.Width(n.ClassName)).DefaultIfEmpty(0).Max()) + 1);

    /// <summary>v1.2.5: the level field, 4 columns or one more than its label.</summary>
    internal static int PickerLevelWidth() => Math.Max(4, TextWidth.Width(Loc.Get("main_street.fame_lv")) + 1);

    /// <summary>v1.2.5: the picker's column header: number, name (28), class, level, relationship or status.</summary>
    internal static string PickerHeader(int classW, bool showRelationship, bool showLevel)
    {
        string h = "    #  " + TextWidth.PadRight(Loc.Get("arena.col_name"), 28) + TextWidth.PadRight(Loc.Get("arena.col_class"), classW);
        if (showLevel) h += TextWidth.PadRight(Loc.Get("main_street.fame_lv"), PickerLevelWidth());
        if (showRelationship) h += Loc.Get("magic_shop.col_relationship");
        else if (showLevel) h += Loc.Get("arena.col_status");
        return h.TrimEnd();
    }

    /// <summary>
    /// Paginated NPC picker with search. Shows 15 NPCs per page with [N]ext/[P]rev/[S]earch.
    /// Returns selected NPC or null if cancelled.
    /// </summary>
    private async Task<NPC?> PickNPCTarget(Character player, List<NPC> npcList, string title, bool showRelationship, bool showLevel)
    {
        const int perPage = 15;
        int page = 0;
        string? searchFilter = null;

        while (true)
        {
            var filtered = searchFilter != null
                ? npcList.Where(n => n.Name1.Contains(searchFilter, StringComparison.OrdinalIgnoreCase)).ToList()
                : npcList;

            int totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)perPage));
            if (page >= totalPages) page = totalPages - 1;
            if (page < 0) page = 0;

            int startIdx = page * perPage;
            int endIdx = Math.Min(startIdx + perPage, filtered.Count);

            terminal.ClearScreen();
            WriteShopBox(title, "magenta");

            if (searchFilter != null)
            {
                terminal.SetColor("yellow");
                WrappedLine($"  {Loc.Get("magic_shop.picker_search", searchFilter, filtered.Count)}", "yellow");
            }
            terminal.WriteLine("");

            // Column headers
            // v1.2.5: labels in the player's language over their fields; the class field fits the longest
            // class name on the page (13 columns at least, as before).
            int classW = PickerClassWidth(filtered.Skip(startIdx).Take(endIdx - startIdx));
            terminal.SetColor("darkgray");
            terminal.WriteLine(PickerHeader(classW, showRelationship, showLevel));
            WriteDivider(68);

            if (filtered.Count == 0)
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"  {Loc.Get("magic_shop.picker_none")}");
            }
            else
            {
                for (int i = startIdx; i < endIdx; i++)
                {
                    var npc = filtered[i];
                    int displayNum = i - startIdx + 1;

                    terminal.SetColor("gray");
                    terminal.Write($"  [{displayNum,2}] ");

                    bool dimmed = false;
                    if (showRelationship)
                    {
                        int rel = RelationshipSystem.GetRelationshipLevel(player, npc);
                        dimmed = rel <= 20; // at Love or better
                    }

                    terminal.SetColor(dimmed ? "darkgray" : "white");
                    string npcName = npc.Name1.Length > 27 ? npc.Name1.Substring(0, 24) + "..." : npc.Name1;
                    terminal.Write($"{npcName,-28}");

                    terminal.SetColor("darkgray");
                    terminal.Write(TextWidth.PadRight(npc.ClassName, classW));

                    if (showLevel)
                    {
                        terminal.SetColor("gray");
                        terminal.Write($"{npc.Level}".PadRight(PickerLevelWidth()));
                    }

                    if (showRelationship)
                    {
                        int rel = RelationshipSystem.GetRelationshipLevel(player, npc);
                        string relName = GetRelationshipDisplayName(rel);
                        string relColor = GetRelationshipColor(rel);
                        terminal.SetColor(relColor);
                        terminal.Write(relName);
                        if (rel <= 20)
                        {
                            terminal.SetColor("darkgray");
                            terminal.Write($" {Loc.Get("magic_shop.picker_max")}");
                        }
                    }
                    else if (showLevel)
                    {
                        terminal.SetColor(npc.IsDead ? "red" : "green");
                        terminal.Write(Loc.Get(npc.IsDead ? "team.status_dead_label" : "team.status_alive"));
                    }

                    terminal.WriteLine("");
                }
            }

            terminal.WriteLine("");
            // v1.2.5: the command bar; a command that would pass column 79 starts a new row.
            var bar = new List<(string text, string color)> { (IsScreenReader ? $"0. {Loc.Get("ui.cancel")}" : $"[0] {Loc.Get("ui.cancel")}", "gray") };
            if (totalPages > 1)
            {
                bar.Add((PickerKey("N", "magic_shop.picker_next"), "gray"));
                bar.Add((PickerKey("P", "magic_shop.picker_prev"), "gray"));
                bar.Add((Loc.Get("magic_shop.picker_page", page + 1, totalPages), "darkgray"));
            }
            bar.Add((PickerKey("S", "magic_shop.picker_search_key"), "darkgray"));
            if (searchFilter != null) bar.Add((PickerKey("C", "magic_shop.picker_clear"), "darkgray"));
            int col = 2;
            terminal.Write("  ");
            for (int b = 0; b < bar.Count; b++)
            {
                if (b > 0 && col + 3 + bar[b].text.Length > UIHelper.WrapWidth)
                {
                    terminal.WriteLine("");
                    terminal.Write("  ");
                    col = 2;
                }
                else if (b > 0)
                {
                    terminal.Write("   ");
                    col += 3;
                }
                terminal.SetColor(bar[b].color);
                terminal.Write(bar[b].text);
                col += bar[b].text.Length;
            }
            terminal.WriteLine("");
            terminal.WriteLine("");

            var input = await terminal.GetInput($"  {Loc.Get("magic_shop.picker_target_prompt")}");
            if (string.IsNullOrEmpty(input)) continue;

            string upper = input.Trim().ToUpper();
            if (upper == "0") return null;
            if (upper == "N" && totalPages > 1) { page = (page + 1) % totalPages; continue; }
            if (upper == "P" && totalPages > 1) { page = (page - 1 + totalPages) % totalPages; continue; }
            if (upper == "S")
            {
                var search = await terminal.GetInput($"  {Loc.Get("magic_shop.picker_search_prompt")}");
                if (!string.IsNullOrWhiteSpace(search))
                {
                    searchFilter = search.Trim();
                    page = 0;
                }
                continue;
            }
            if (upper == "C") { searchFilter = null; page = 0; continue; }

            if (int.TryParse(input, out int choice) && choice >= 1 && choice <= (endIdx - startIdx))
            {
                return filtered[startIdx + choice - 1];
            }
        }
    }

    private async Task CastLoveSpell(Character player)
    {
        terminal.ClearScreen();
        WriteShopBox(Loc.Get("magic_shop.romance_header"), "magenta");
        terminal.WriteLine("");
        WrappedLine($"  {Loc.Get("magic_shop.love_intro_vials", _ownerName)}", "gray");
        WrappedLine($"  {Loc.Get("magic_shop.love_intro_power")}", "cyan");

        // Ocean Philosophy warning
        if ((OceanPhilosophySystem.Instance?.AwakeningLevel ?? 0) >= 4)
        {
            terminal.WriteLine("");
            WrappedLine($"  {Loc.Get("magic_shop.love_ocean_1")}", "magenta");
            WrappedLine($"  {Loc.Get("magic_shop.love_ocean_2")}", "magenta");
        }
        terminal.WriteLine("");

        // Evil surcharge
        bool evilSurcharge = player.Darkness > player.Chivalry + 20;

        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("magic_shop.gold_and_mana", $"{player.Gold:N0}", $"{player.Mana}")}");
        terminal.WriteLine("");

        // Column header (v1.2.5: each spell takes two rows, name, cost and mana, then its effect, so a row fits
        // 79 columns in every language; it was one row of 82 to 90)
        int loveNameW = SpellNameWidth(LoveSpells.Select(sp => sp.name));
        terminal.SetColor("darkgray");
        foreach (var h in LoveHeader(loveNameW)) terminal.WriteLine(h);
        WriteDivider(Math.Min(UIHelper.WrapWidth, 6 + loveNameW + 16 + 10));

        for (int i = 0; i < LoveSpells.Length; i++)
        {
            var spell = LoveSpells[i];
            long cost = ApplyAllPriceModifiers(spell.baseCost + (player.Level * spell.levelScale), player);
            if (evilSurcharge) cost = (long)(cost * 1.2);
            bool meetsLevel = player.Level >= spell.minLevel;
            bool hasMana = player.Mana >= spell.manaCost;
            bool canAfford = player.Gold >= cost;

            terminal.SetColor("gray");
            terminal.Write($"  [{i + 1}] ");

            string spellName = TextWidth.PadRight(Loc.Get(spell.name), loveNameW);
            string spellEffect = Loc.Get(spell.effect);
            string price = TextWidth.PadLeft(Loc.Get("magic_shop.gold_short", $"{cost:N0}"), 9) + " ";
            string mana = TextWidth.PadLeft(Loc.Get("base.prompt_mp", spell.manaCost), 6);
            if (!meetsLevel)
            {
                terminal.SetColor("darkgray");
                terminal.Write(spellName + price + mana);
                terminal.SetColor("red");
                terminal.Write($"  {Loc.Get("magic_shop.req_level", spell.minLevel)}");
                terminal.WriteLine("");
                WriteSpellEffect(spellEffect, "darkgray");
            }
            else if (!hasMana)
            {
                terminal.SetColor("red");
                terminal.Write(spellName + price);
                terminal.SetColor("bright_red");
                terminal.Write(mana);
                terminal.WriteLine("");
                WriteSpellEffect(spellEffect, "red");
            }
            else
            {
                terminal.SetColor(canAfford ? "white" : "red");
                terminal.Write(spellName);
                terminal.SetColor(canAfford ? "yellow" : "red");
                terminal.Write(price);
                terminal.SetColor(canAfford ? "gray" : "red");
                terminal.Write(mana);
                terminal.WriteLine("");
                WriteSpellEffect(spellEffect, canAfford ? "cyan" : "red");
            }
        }

        if (evilSurcharge)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("magic_shop.dark_surcharge")}");
        }

        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(IsScreenReader ? $"  0. {Loc.Get("ui.cancel")}" : $"  [0] {Loc.Get("ui.cancel")}");
        terminal.WriteLine("");

        var spellInput = await terminal.GetInput($"  {Loc.Get("magic_shop.select_spell")}");
        if (!int.TryParse(spellInput, out int spellIdx) || spellIdx < 1 || spellIdx > LoveSpells.Length)
            return;

        var selected = LoveSpells[spellIdx - 1];
        long spellCost = ApplyAllPriceModifiers(selected.baseCost + (player.Level * selected.levelScale), player);
        if (evilSurcharge) spellCost = (long)(spellCost * 1.2);
        var (loveKingTax, loveCityTax, loveTotalWithTax) = CityControlSystem.CalculateTaxedPrice(spellCost);

        if (player.Level < selected.minLevel)
        {
            DisplayMessage($"  {Loc.Get("magic_shop.level_required", $"{selected.minLevel}")}", "red");
            await terminal.WaitForKey();
            return;
        }
        if (player.Mana < selected.manaCost)
        {
            DisplayMessage($"  {Loc.Get("magic_shop.insufficient_mana")}", "red");
            await terminal.WaitForKey();
            return;
        }
        if (player.Gold < loveTotalWithTax)
        {
            DisplayMessage($"  {Loc.Get("magic_shop.insufficient_gold")}", "red");
            await terminal.WaitForKey();
            return;
        }

        // Select target NPC - paginated picker with search. 1.3.24: only who may be courted
        var npcsAlive = NPCSpawnSystem.Instance?.ActiveNPCs?
            .Where(n => !n.IsDead && FamilySystem.Instance.MayBeCourted(n, player)).ToList() ?? new List<NPC>();
        if (npcsAlive.Count == 0)
        {
            DisplayMessage($"  {Loc.Get("magic_shop.no_npcs")}", "gray");
            await terminal.WaitForKey();
            return;
        }

        var targetNPC = await PickNPCTarget(player, npcsAlive, Loc.Get("magic_shop.picker_casting", Loc.Get(selected.name)), showRelationship: true, showLevel: false);
        if (targetNPC == null) return;

        // Check if already at Love or better
        int currentRel = RelationshipSystem.GetRelationshipLevel(player, targetNPC);
        if (currentRel <= 20)
        {
            WrappedLine($"  {Loc.Get("magic_shop.love_adores", targetNPC.Name1)}", "cyan");
            await terminal.WaitForKey();
            return;
        }

        // Check Binding of Souls daily limit
        if (selected.bypassCap)
        {
            bool alreadyUsedToday = false;
            if (DoorMode.IsOnlineMode)
            {
                var boundary = DailySystemManager.GetCurrentResetBoundary();
                alreadyUsedToday = player.LastBindingOfSoulsRealDate >= boundary;
            }
            else
            {
                alreadyUsedToday = _bindingOfSoulsUsedToday.Contains(targetNPC.Name1);
            }

            if (alreadyUsedToday)
            {
                WrappedLine($"  {Loc.Get("magic_shop.love_binding_once")}", "red");
                await terminal.WaitForKey();
                return;
            }
        }

        // Show confirmation with before/after preview
        string beforeName = GetRelationshipDisplayName(currentRel);
        // Where the relationship will end up, the daily limit and the highest feeling this spell reaches counted
        int projectedRel = RelationshipSystem.RelationAfterGain(player, targetNPC, selected.steps, selected.bypassCap);
        if (projectedRel == currentRel)
        {
            // the spell would change nothing: it fades, and no gold or mana is taken
            terminal.WriteLine("");
            WrappedLine($"  {Loc.Get("magic_shop.love_whisper", _ownerName)}", "gray");
            await Pacing.Wait(500);
            WrappedLine($"  {Loc.Get("magic_shop.love_dissipates")}", "yellow");
            await terminal.WaitForKey();
            return;
        }
        string afterName = GetRelationshipDisplayName(projectedRel);

        terminal.WriteLine("");
        WriteTemplate("  ", Loc.Get("magic_shop.love_cast_confirm", "{0}", "{1}"), "white",
            (Loc.Get(selected.name), "bright_magenta"), (targetNPC.Name1, "bright_magenta"));
        terminal.SetColor("gray");
        terminal.Write($"  {Loc.Get("magic_shop.relationship_label")} ");
        terminal.SetColor(GetRelationshipColor(currentRel));
        terminal.Write(beforeName);
        terminal.SetColor("gray");
        terminal.Write(" --> ");
        terminal.SetColor(GetRelationshipColor(projectedRel));
        terminal.WriteLine($"{afterName} ({Loc.Get("magic_shop.estimated")})");
        terminal.SetColor("yellow");
        terminal.WriteLine($"  {Loc.Get("magic_shop.cost_gold_mana", $"{spellCost:N0}", $"{selected.manaCost}")}");
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.love_spells"), spellCost);
        terminal.WriteLine("");

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync($"  {Loc.Get("magic_shop.proceed_yn")}"))
            return;

        // Deduct costs
        player.Gold -= loveTotalWithTax;
        CityControlSystem.Instance.ProcessSaleTax(spellCost);
        SmugglersCache.Spend(player);   // 1.3.10 (P6)
        player.Mana -= selected.manaCost;

        // Check resistance (high Commitment NPCs)
        float commitment = targetNPC.Brain?.Personality?.Commitment ?? 0.5f;
        if (commitment > 0.7f && random.Next(100) < 25)
        {
            terminal.WriteLine("");
            WrappedLine($"  {Loc.Get("magic_shop.love_whisper", _ownerName)}", "gray");
            await Pacing.Wait(500);
            WrappedLine($"  {Loc.Get("magic_shop.love_dissipates")}", "yellow");
            WrappedLine($"  {Loc.Get("magic_shop.love_resists", targetNPC.Name1)}", "red");
            WrappedLine($"  {Loc.Get("magic_shop.spell_still_consumed")}", "darkgray");
            player.Statistics?.RecordLoveSpellCast(loveTotalWithTax);
            player.Statistics?.RecordGoldSpent(loveTotalWithTax);
            await terminal.WaitForKey();
            return;
        }

        // Apply relationship change - direction 1 = IMPROVE (decrease relation number)
        if (selected.bypassCap)
        {
            // Binding of Souls - bypasses daily cap via overrideMaxFeeling
            RelationshipSystem.UpdateRelationship(player, targetNPC, 1, selected.steps, false, true);
            _bindingOfSoulsUsedToday.Add(targetNPC.Name1);
            if (DoorMode.IsOnlineMode)
                player.LastBindingOfSoulsRealDate = DateTime.UtcNow;
        }
        else
        {
            RelationshipSystem.UpdateRelationship(player, targetNPC, 1, selected.steps);
        }

        int newRel = RelationshipSystem.GetRelationshipLevel(player, targetNPC);
        string newRelName = GetRelationshipDisplayName(newRel);

        terminal.WriteLine("");
        WrappedLine($"  {Loc.Get("magic_shop.love_whisper", _ownerName)}", "gray");
        await Pacing.Wait(500);
        WrappedLine($"  {Loc.Get("magic_shop.love_shatter")}", "magenta");
        WrappedLine($"  {Loc.Get("magic_shop.love_connection")}", "white");
        terminal.WriteLine("");
        WrappedLine($"  {Loc.Get("magic_shop.love_improved", targetNPC.Name1)}", "bright_green");
        terminal.SetColor("gray");
        terminal.Write($"  {Loc.Get("magic_shop.relationship_label")} ");
        terminal.SetColor(GetRelationshipColor(currentRel));
        terminal.Write(beforeName);
        terminal.SetColor("gray");
        terminal.Write(" --> ");
        terminal.SetColor(GetRelationshipColor(newRel));
        terminal.WriteLine(newRelName);

        player.Statistics?.RecordLoveSpellCast(loveTotalWithTax);
        player.Statistics?.RecordGoldSpent(loveTotalWithTax);
        if ((player.Statistics?.TotalLoveSpellsCast ?? 0) >= 5)
            AchievementSystem.TryUnlock(player, "love_magician");

        await terminal.WaitForKey();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // DEATH SPELLS - Dark Arts
    // ═══════════════════════════════════════════════════════════════════════════

    // v1.2.5: name and description are Loc keys, resolved when shown; nothing stores or matches a spell name.
    private static readonly (string name, int baseSuccess, long baseCost, int levelScale, int manaCost, int minLevel, int darkShift, string desc)[] DeathSpells = new[]
    {
        ("magic_shop.dark_spell_hex",       40, 3000L,  200, 30,  15, 5,  "magic_shop.dark_spell_hex_desc"),
        ("magic_shop.dark_spell_touch",     60, 10000L, 500, 60,  25, 15, "magic_shop.dark_spell_touch_desc"),
        ("magic_shop.dark_spell_severance", 80, 30000L, 1000, 100, 40, 25, "magic_shop.dark_spell_severance_desc"),
    };

    /// <summary>v1.2.5: the chance field of the dark arts list, 4 columns or the label's width.</summary>
    internal static int DarkChanceWidth() => Math.Max(4, TextWidth.Width(Loc.Get("magic_shop.col_chance")));

    /// <summary>v1.2.5: the dark arts header, two rows like the spells: name, chance, cost, mana and darkness,
    /// then the effect.</summary>
    internal static string[] DarkHeader(int nameW) => new[]
    {
        "   #  " + TextWidth.PadRight(Loc.Get("magic_shop.col_spell"), nameW) + TextWidth.PadLeft(Loc.Get("magic_shop.col_chance"), DarkChanceWidth())
            + "  " + TextWidth.PadLeft(Loc.Get("castle.header_cost"), 11) + " " + TextWidth.PadLeft(Loc.Get("ui.stat_mana"), 6) + "  " + Loc.Get("magic_shop.col_dark"),
        "      " + Loc.Get("magic_shop.col_effect"),
    };

    // Shopkeepers and companions that cannot be targeted
    private static readonly HashSet<string> ProtectedNPCs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Tully", "Reese", "Ravanella",              // shopkeepers
        "Lyra", "Vex", "Kael", "Thorne",           // companions
    };

    /// <summary>Calculate death spell success chance. Uses INT with diminishing returns.</summary>
    private static int CalcDeathSpellSuccess(int baseSuccess, long intelligence)
    {
        // Diminishing returns: first 30 INT gives full bonus, after that halved
        int intBonus;
        if (intelligence <= 30)
            intBonus = (int)(intelligence / 3);       // 0-10 bonus from first 30 INT
        else
            intBonus = 10 + (int)((intelligence - 30) / 6);  // slower scaling after 30
        return Math.Min(90, baseSuccess + intBonus);
    }

    private async Task CastDeathSpell(Character player)
    {
        terminal.ClearScreen();
        WriteShopBox(Loc.Get("magic_shop.dark_arts_header"), "red");
        terminal.WriteLine("");
        WrappedLine($"  {Loc.Get("magic_shop.dark_eyes", _ownerName)}", "gray");
        WrappedLine($"  {Loc.Get("magic_shop.dark_price")}", "cyan");

        if ((OceanPhilosophySystem.Instance?.AwakeningLevel ?? 0) >= 3)
        {
            WrappedLine($"  {Loc.Get("magic_shop.dark_ocean")}", "magenta");
        }
        terminal.WriteLine("");

        bool isGood = player.Chivalry > player.Darkness + 20;

        terminal.SetColor("gray");
        terminal.WriteLine($"  {Loc.Get("magic_shop.gold_and_mana", $"{player.Gold:N0}", $"{player.Mana}")}");
        terminal.WriteLine("");

        // Column header (v1.2.5: two rows per spell, as the love spells; the one row was 87 columns)
        int darkNameW = SpellNameWidth(DeathSpells.Select(sp => sp.name));
        int chanceW = DarkChanceWidth();
        terminal.SetColor("darkgray");
        foreach (var h in DarkHeader(darkNameW)) terminal.WriteLine(h);
        WriteDivider(Math.Min(UIHelper.WrapWidth, 6 + darkNameW + chanceW + 2 + 11 + 7 + 2 + 8));

        for (int i = 0; i < DeathSpells.Length; i++)
        {
            var spell = DeathSpells[i];
            long cost = ApplyAllPriceModifiers(spell.baseCost + (player.Level * spell.levelScale), player);
            int displaySuccess = CalcDeathSpellSuccess(spell.baseSuccess, player.Intelligence);
            bool meetsLevel = player.Level >= spell.minLevel;
            bool canAfford = player.Gold >= cost && player.Mana >= spell.manaCost;
            int darkShift = isGood ? spell.darkShift * 2 : spell.darkShift;
            string spellName = TextWidth.PadRight(Loc.Get(spell.name), darkNameW);
            string spellDesc = Loc.Get(spell.desc);

            terminal.SetColor("gray");
            terminal.Write($"  [{i + 1}] ");

            if (!meetsLevel)
            {
                terminal.SetColor("darkgray");
                terminal.Write(spellName + "---".PadLeft(chanceW) + "  " + "---".PadLeft(11) + " " + "---".PadLeft(6) + "  ");
                terminal.Write($"[{Loc.Get("magic_shop.lv_tag", spell.minLevel)}]");
                terminal.WriteLine("");
                WriteSpellEffect(spellDesc, "darkgray");
            }
            else
            {
                terminal.SetColor(canAfford ? "bright_red" : "red");
                terminal.Write(spellName);
                terminal.SetColor(canAfford ? "white" : "darkgray");
                terminal.Write(TextWidth.PadLeft($"{displaySuccess}%", chanceW) + "  ");
                terminal.SetColor(canAfford ? "yellow" : "darkgray");
                terminal.Write(TextWidth.PadLeft($"{cost:N0}", 11));
                terminal.SetColor(canAfford ? "cyan" : "darkgray");
                terminal.Write(" " + Loc.Get("base.prompt_mp", spell.manaCost).PadLeft(6));
                terminal.SetColor("red");
                terminal.Write($"  +{darkShift}");
                terminal.WriteLine("");
                WriteSpellEffect(spellDesc, canAfford ? "gray" : "darkgray");
            }
        }

        terminal.WriteLine("");
        if (isGood)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("magic_shop.good_alignment_warning")}");
        }

        terminal.SetColor("gray");
        terminal.WriteLine(IsScreenReader ? $"  0. {Loc.Get("ui.cancel")}" : $"  [0] {Loc.Get("ui.cancel")}");
        terminal.WriteLine("");

        var spellInput = await terminal.GetInput($"  {Loc.Get("magic_shop.select_spell")}");
        if (!int.TryParse(spellInput, out int spellIdx) || spellIdx < 1 || spellIdx > DeathSpells.Length)
            return;

        var selected = DeathSpells[spellIdx - 1];
        long spellCost = ApplyAllPriceModifiers(selected.baseCost + (player.Level * selected.levelScale), player);
        var (deathKingTax, deathCityTax, deathTotalWithTax) = CityControlSystem.CalculateTaxedPrice(spellCost);

        if (player.Level < selected.minLevel)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("magic_shop.level_required", $"{selected.minLevel}")}");
            await terminal.WaitForKey();
            return;
        }
        if (player.Mana < selected.manaCost)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("magic_shop.insufficient_mana")}");
            await terminal.WaitForKey();
            return;
        }
        if (player.Gold < deathTotalWithTax)
        {
            terminal.SetColor("red");
            terminal.WriteLine($"  {Loc.Get("magic_shop.insufficient_gold")}");
            await terminal.WaitForKey();
            return;
        }

        // Alignment warning for good characters
        if (isGood)
        {
            terminal.WriteLine("");
            WrappedLine($"  {Loc.Get("magic_shop.dark_noble_resists")}", "blue");
            // v1.1.15: yesno-convert-a, strict (Y/N)
            if (!await terminal.AskYesNoAsync($"  {Loc.Get("magic_shop.proceed_yn")}")) return;
        }

        // Build target list: exclude protected NPCs, spouse, and current King
        var npcsAlive = NPCSpawnSystem.Instance?.ActiveNPCs?.Where(n => !n.IsDead).ToList() ?? new List<NPC>();
        var currentKing = CastleLocation.GetCurrentKing();
        string? kingName = currentKing?.Name;
        var validTargets = npcsAlive.Where(n =>
            !ProtectedNPCs.Contains(n.Name1) &&
            !(RelationshipSystem.GetSpouseName(player) == n.Name1) &&
            !(kingName != null && n.Name1.Equals(kingName, StringComparison.OrdinalIgnoreCase))
        ).ToList();

        if (validTargets.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {Loc.Get("magic_shop.no_valid_targets")}");
            await terminal.WaitForKey();
            return;
        }

        var targetNPC = await PickNPCTarget(player, validTargets, Loc.Get("magic_shop.picker_dark_arts", Loc.Get(selected.name)), showRelationship: false, showLevel: true);
        if (targetNPC == null) return;

        // Confirmation screen with full details
        int successChance = CalcDeathSpellSuccess(selected.baseSuccess, player.Intelligence);
        int darkShiftAmount = isGood ? selected.darkShift * 2 : selected.darkShift;

        terminal.ClearScreen();
        WriteShopBox(Loc.Get("magic_shop.dark_confirm_title", Loc.Get(selected.name)), "red");
        terminal.WriteLine("");

        terminal.SetColor("white");
        terminal.Write($"  {Loc.Get("magic_shop.dark_target")}   ");
        terminal.SetColor("bright_red");
        terminal.WriteLine($"{targetNPC.Name1} ({targetNPC.ClassName}, {Loc.Get("magic_shop.dark_level")} {targetNPC.Level})");

        terminal.SetColor("white");
        terminal.Write($"  {Loc.Get("magic_shop.dark_success")}  ");
        string chanceColor = successChance >= 70 ? "bright_green" : successChance >= 50 ? "yellow" : "red";
        terminal.SetColor(chanceColor);
        terminal.WriteLine($"{successChance}%");

        terminal.SetColor("white");
        terminal.Write($"  {Loc.Get("magic_shop.dark_cost_label")}     ");
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("magic_shop.cost_gold_mana", $"{spellCost:N0}", $"{selected.manaCost}"));
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.dark_arts"), spellCost);

        terminal.SetColor("white");
        terminal.Write($"  {Loc.Get("magic_shop.dark_darkness")} ");
        terminal.SetColor("red");
        terminal.WriteLine($"+{darkShiftAmount} {Loc.Get("magic_shop.alignment_shift")}{(isGood ? $" ({Loc.Get("magic_shop.doubled_good")})" : "")}");

        terminal.WriteLine("");
        terminal.SetColor("darkgray");
        terminal.WriteLine($"  {Loc.Get("magic_shop.dark_on_success")}");
        terminal.WriteLine($"  {Loc.Get("magic_shop.dark_on_failure")}");
        terminal.WriteLine("");

        // v1.1.15: yesno-convert-a, strict (Y/N)
        if (!await terminal.AskYesNoAsync($"  {Loc.Get("magic_shop.dark_proceed")}")) return;

        // Deduct costs
        player.Gold -= deathTotalWithTax;
        CityControlSystem.Instance.ProcessSaleTax(spellCost);
        SmugglersCache.Spend(player);   // 1.3.10 (P6)
        player.Mana -= selected.manaCost;

        // Calculate success
        bool success = random.Next(100) < successChance;

        terminal.WriteLine("");
        WrappedLine($"  {Loc.Get("magic_shop.dark_circle", _ownerName)}", "gray");
        await Pacing.Wait(800);
        WrappedLine($"  {Loc.Get("magic_shop.dark_gathers")}", "darkred");
        await Pacing.Wait(800);

        if (success)
        {
            WrappedLine($"  {Loc.Get("magic_shop.dark_candles")}", "gray");
            await Pacing.Wait(500);
            terminal.WriteLine("");
            WrappedLine($"  {Loc.Get("magic_shop.dark_done", targetNPC.Name1)}", "cyan");

            // Kill the NPC — will respawn after world sim cycle
            WorldSnapshotCounters.CountNpcDeath(targetNPC);   // O2: a death for the hourly world snapshot
            targetNPC.IsDead = true;
            // targetNPC.IsPermaDead = true;  // Disabled — NPCs now respawn after death
            targetNPC.HP = 0;
            WorldSimulator.RecordFamilyDeath(targetNPC, player.Name2);   // 1.3.10: the victim's kin remember

            // Blood price for dark magic kill
            WorldSimulator.ApplyBloodPrice(player, targetNPC, GameConfig.MurderWeightPerDarkMagicKill, isDeliberate: true);

            // Alignment shift -- v0.60.0 alignment audit: route through ChangeAlignment
            // for paired movement and DR (was raw Darkness += / Chivalry -=).
            long darkBefore = player.Darkness;
            UsurperRemake.Systems.AlignmentSystem.Instance.ChangeAlignment(player, darkShiftAmount, isGood: false, "magic_shop.death_spell");
            long darkActual = player.Darkness - darkBefore;
            WrappedLine($"  {Loc.Get("magic_shop.dark_shift", darkActual)}", "red");

            // Worsen relationships with ALL living NPCs (not just first 10)
            int affectedCount = 0;
            foreach (var npc in npcsAlive.Where(n => n != targetNPC && !n.IsDead))
            {
                int worsenSteps = random.Next(2, 4);
                RelationshipSystem.UpdateRelationship(player, npc, -1, worsenSteps);
                affectedCount++;
            }
            if (affectedCount > 0)
                WrappedLine($"  {Loc.Get("magic_shop.dark_news", affectedCount)}", "gray");

            player.Statistics?.RecordDeathSpellCast(deathTotalWithTax);
            AchievementSystem.TryUnlock(player, "dark_magician");
            if ((player.Statistics?.TotalDeathSpellsCast ?? 0) >= 5)
                AchievementSystem.TryUnlock(player, "angel_of_death");

            // Prevent save cheesing — persist negative outcomes immediately
            if (DoorMode.IsOnlineMode)
                _ = GameEngine.Instance.SaveCurrentGame();

            // === MURDER CONSEQUENCES — same as street murder ===
            await ApplyMurderConsequences(player, targetNPC);
        }
        else
        {
            WrappedLine($"  {Loc.Get("magic_shop.dark_failed")}", "yellow");
            WrappedLine($"  {Loc.Get("magic_shop.dark_resists", targetNPC.Name1)}", "white");
            terminal.WriteLine("");

            // Failure consequences: NPC becomes hostile
            RelationshipSystem.UpdateRelationship(player, targetNPC, -1, 5);
            WrappedLine($"  {Loc.Get("magic_shop.dark_furious", targetNPC.Name1)}", "red");

            // Still shift alignment (you tried) -- v0.60.0 alignment audit: route through ChangeAlignment
            long darkBefore2 = player.Darkness;
            UsurperRemake.Systems.AlignmentSystem.Instance.ChangeAlignment(player, darkShiftAmount / 2, isGood: false, "magic_shop.death_spell_failed");
            long darkActual2 = player.Darkness - darkBefore2;
            WrappedLine($"  {Loc.Get("magic_shop.dark_shift", darkActual2)}", "red");

            WrappedLine($"  {Loc.Get("magic_shop.spell_still_consumed")}", "darkgray");

            player.Statistics?.RecordDeathSpellCast(deathTotalWithTax);
        }

        player.Statistics?.RecordGoldSpent(deathTotalWithTax);
        await terminal.WaitForKey();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // MANA POTIONS - Unique to Magic Shop
    // ═══════════════════════════════════════════════════════════════════════════

    private async Task BuyManaPotions(Character player)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("magic_shop.mana_potions"), "blue");
        DisplayMessage("");

        int potionPrice = (int)ApplyAllPriceModifiers(GameConfig.GetManaPotionCost(player.Level), player);
        var (_, _, mpPotionUnitWithTax) = CityControlSystem.CalculateTaxedPrice(potionPrice);
        int maxCanBuy = mpPotionUnitWithTax > 0 ? (int)(player.Gold / mpPotionUnitWithTax) : 0;
        int maxCanCarry = player.MaxManaPotions - (int)player.ManaPotions;
        int maxPotions = Math.Min(maxCanBuy, maxCanCarry);
        int manaRestored = 30 + player.Level * 5;

        DisplayMessage(Loc.Get("magic_shop.mana_restore", $"{manaRestored}"), "cyan");
        DisplayMessage(Loc.Get("magic_shop.mana_price", $"{potionPrice:N0}"), "gray");
        DisplayMessage(Loc.Get("magic_shop.mana_gold", $"{player.Gold:N0}"), "gray");
        DisplayMessage(Loc.Get("magic_shop.mana_current", $"{player.ManaPotions}", $"{player.MaxManaPotions}"), "blue");
        DisplayMessage("");

        if (player.ManaPotions >= player.MaxManaPotions)
        {
            DisplayMessage(Loc.Get("magic_shop.mana_max"), "red");
            await terminal.WaitForKey();
            return;
        }
        if (maxPotions <= 0)
        {
            DisplayMessage(Loc.Get("shop.cant_afford_potions"), "red");
            await terminal.WaitForKey();
            return;
        }

        var input = await terminal.GetInput(Loc.Get("magic_shop.potion_how_many", $"{maxPotions}"));
        if (int.TryParse(input, out int qty) && qty > 0 && qty <= maxPotions)
        {
            long totalCost = qty * potionPrice;
            var (mpKingTax, mpCityTax, mpTotalWithTax) = CityControlSystem.CalculateTaxedPrice(totalCost);
            CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.mana_potions"), totalCost);
            player.Gold -= mpTotalWithTax;
            SmugglersCache.Spend(player);   // 1.3.10 (P6)
            player.ManaPotions += qty;

            DisplayMessage(Loc.Get("magic_shop.mana_deal", _ownerName, $"{qty}"), "bright_green");
            DisplayMessage(Loc.Get("magic_shop.potion_total", $"{mpTotalWithTax:N0}"), "gray");

            player.Statistics?.RecordGoldSpent(mpTotalWithTax);
            player.Statistics?.RecordMagicShopPurchase(mpTotalWithTax);
            CityControlSystem.Instance.ProcessSaleTax(totalCost);
        }
        else
        {
            DisplayMessage(Loc.Get("ui.cancelled"), "gray");
        }

        await terminal.WaitForKey();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCRYING SERVICE - NPC information
    // ═══════════════════════════════════════════════════════════════════════════

    private async Task ScryNPC(Character player)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("magic_shop.scrying"), "magenta");
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.scry_gaze", _ownerName), "gray");
        DisplayMessage(Loc.Get("magic_shop.scry_name_soul"), "cyan");
        DisplayMessage("");

        long scryCost = ApplyAllPriceModifiers(1000 + (player.Level * 50), player);
        var (scryKingTax, scryCityTax, scryTotalWithTax) = CityControlSystem.CalculateTaxedPrice(scryCost);
        DisplayMessage(Loc.Get("magic_shop.scry_cost", $"{scryCost:N0}"), "yellow");
        CityControlSystem.Instance.DisplayTaxBreakdown(terminal, Loc.Get("magic_shop.scrying"), scryCost);
        DisplayMessage("");

        if (player.Gold < scryTotalWithTax)
        {
            DisplayMessage(Loc.Get("magic_shop.insufficient_gold"), "red");
            await terminal.WaitForKey();
            return;
        }

        var allNPCs = NPCSpawnSystem.Instance?.ActiveNPCs?.ToList() ?? new List<NPC>();
        if (allNPCs.Count == 0)
        {
            DisplayMessage(Loc.Get("magic_shop.no_npcs"), "gray");
            await terminal.WaitForKey();
            return;
        }

        var target = await PickNPCTarget(player, allNPCs, Loc.Get("magic_shop.picker_scry_title"), showRelationship: true, showLevel: true);
        if (target == null) return;

        player.Gold -= scryTotalWithTax;
        CityControlSystem.Instance.ProcessSaleTax(scryCost);
        SmugglersCache.Spend(player);   // 1.3.10 (P6)

        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.scry_reveal"), "magenta");
        await Pacing.Wait(500);
        DisplayMessage("");
        WriteSectionHeader(target.Name1, "cyan");
        DisplayMessage($"  {Loc.Get("magic_shop.scry_class")} {target.ClassName}    {Loc.Get("magic_shop.dark_level")}: {target.Level}", "white");
        DisplayMessage($"  {Loc.Get("magic_shop.scry_status")} {(target.IsDead ? Loc.Get("magic_shop.scry_dead") : Loc.Get("magic_shop.scry_alive"))}", target.IsDead ? "red" : "green");

        int rel = RelationshipSystem.GetRelationshipLevel(player, target);
        string relName = GetRelationshipDisplayName(rel);
        string relColor = GetRelationshipColor(rel);
        DisplayMessage($"  {Loc.Get("magic_shop.relationship_label")} {relName}", relColor);

        string spouseName = RelationshipSystem.GetNpcSpouseName(target);
        if (!string.IsNullOrEmpty(spouseName))
            DisplayMessage($"  {Loc.Get("magic_shop.scry_married_to")} {spouseName}", "white");

        if (target.Brain?.Personality != null)
        {
            var p = target.Brain.Personality;
            string trait1 = Loc.Get(p.Romanticism > 0.7f ? "magic_shop.trait_romantic" : p.Aggression > 0.7f ? "magic_shop.trait_aggressive"
                : p.Intelligence > 0.7f ? "magic_shop.trait_scholarly" : "magic_shop.trait_practical");
            string trait2 = Loc.Get(p.Greed > 0.7f ? "magic_shop.trait_greedy" : p.Loyalty > 0.7f ? "magic_shop.trait_loyal"
                : p.Sociability > 0.7f ? "magic_shop.trait_social" : "magic_shop.trait_reserved");
            DisplayMessage($"  {Loc.Get("magic_shop.scry_personality")} {trait1}, {trait2}", "gray");
        }

        player.Statistics?.RecordGoldSpent(scryTotalWithTax);
        player.Statistics?.RecordMagicShopPurchase(scryTotalWithTax);

        await terminal.WaitForKey();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // ENHANCED SHOPKEEPER DIALOGUE + WAVE FRAGMENT
    // ═══════════════════════════════════════════════════════════════════════════

    private async Task TalkToOwnerEnhanced(Character player)
    {
        terminal.ClearScreen();
        WriteSectionHeader(Loc.Get("magic_shop.conversation_with", _ownerName), "cyan");
        DisplayMessage("");

        int awakeningLevel = OceanPhilosophySystem.Instance?.AwakeningLevel ?? 0;
        bool hasCorruptionFragment = OceanPhilosophySystem.Instance?.CollectedFragments?.Contains(WaveFragment.TheCorruption) ?? false;
        string playerAddress = hasCorruptionFragment ? Loc.Get("magic_shop.address_dreamer") : GetRaceGreeting(player.Race);
        long totalSpent = player.Statistics?.TotalMagicShopGoldSpent ?? 0;
        long deathSpells = player.Statistics?.TotalDeathSpellsCast ?? 0;

        // Context-aware greeting
        if (deathSpells > 0)
        {
            DisplayMessage(Loc.Get("magic_shop.talk_greet_dark", playerAddress), "gray");
            DisplayMessage(Loc.Get("magic_shop.talk_greet_dark_2", _ownerName), "gray");
        }
        else if (totalSpent >= 50000)
        {
            DisplayMessage(Loc.Get("magic_shop.talk_greet_valued", playerAddress), "cyan");
        }
        else
        {
            DisplayMessage(Loc.Get("magic_shop.talk_greet_normal", playerAddress, _ownerName), "cyan");
        }
        DisplayMessage("");

        // Class-specific commentary
        string classKey = player.Class switch
        {
            CharacterClass.Magician => "magic_shop.talk_class_magician",
            CharacterClass.Sage => "magic_shop.talk_class_sage",
            CharacterClass.Cleric => "magic_shop.talk_class_cleric",
            CharacterClass.Paladin => "magic_shop.talk_class_paladin",
            CharacterClass.Jester => "magic_shop.talk_class_jester",
            CharacterClass.Assassin => "magic_shop.talk_class_assassin",
            CharacterClass.Ranger => "magic_shop.talk_class_ranger",
            CharacterClass.Barbarian => "magic_shop.talk_class_barbarian",
            CharacterClass.Warrior => "magic_shop.talk_class_warrior",
            CharacterClass.Bard => "magic_shop.talk_class_bard",
            _ => "magic_shop.talk_class_other"
        };
        DisplayMessage(Loc.Get(classKey), "cyan");
        DisplayMessage("");

        // Story-aware comments
        var story = StoryProgressionSystem.Instance;
        if (story != null)
        {
            int godsDefeated = story.OldGodStates?.Count(kvp => kvp.Value?.Status == GodStatus.Defeated) ?? 0;
            if (godsDefeated >= 3)
                DisplayMessage(Loc.Get("magic_shop.talk_gods_3"), "magenta");
            else if (godsDefeated >= 1)
                DisplayMessage(Loc.Get("magic_shop.talk_gods_1"), "gray");
        }

        if (player.King)
            DisplayMessage(Loc.Get("magic_shop.talk_king"), "yellow");

        // Alignment commentary
        if (player.Darkness > 80)
            DisplayMessage(Loc.Get("magic_shop.talk_dark_align"), "darkred");
        else if (player.Chivalry > 80)
            DisplayMessage(Loc.Get("magic_shop.talk_noble_align"), "blue");

        // Awakening wisdom
        if (awakeningLevel >= 5)
        {
            string wisdom = OceanPhilosophySystem.Instance?.GetAmbientWisdom() ?? "";
            if (!string.IsNullOrEmpty(wisdom))
            {
                DisplayMessage("");
                DisplayMessage(Loc.Get("magic_shop.talk_wisdom", wisdom), "magenta");
            }
        }

        // Check for Wave Fragment trigger
        bool fragmentAvailable = awakeningLevel >= 3
            && (OceanPhilosophySystem.Instance?.CollectedFragments?.Count ?? 0) >= 3
            && deathSpells >= 1
            && !hasCorruptionFragment;

        if (fragmentAvailable)
        {
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.talk_fragment_troubled"), "magenta");
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.talk_fragment_option"), "bright_magenta");
        }

        // Loyalty discount info
        if (totalSpent >= 10000 && totalSpent < 200000)
        {
            long nextThreshold = totalSpent < 50000 ? 50000 : 200000;
            DisplayMessage("");
            DisplayMessage(Loc.Get("magic_shop.talk_loyalty_info", $"{totalSpent:N0}", $"{nextThreshold:N0}"), "gray");
        }

        DisplayMessage("");
        DisplayMessage($"(Q) {Loc.Get("magic_shop.end_conversation")}", "gray");

        var choice = await terminal.GetInput("> ");
        if (choice.ToUpper() == "F" && fragmentAvailable)
        {
            await ShowCorruptionFragment(player);
        }
    }

    private async Task ShowCorruptionFragment(Character player)
    {
        terminal.ClearScreen();
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.corrupt_grave", _ownerName), "gray");
        await Pacing.Wait(1000);
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.corrupt_1"), "cyan");
        DisplayMessage(Loc.Get("magic_shop.corrupt_2"), "cyan");
        await Pacing.Wait(1500);
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.corrupt_3"), "gray");
        DisplayMessage(Loc.Get("magic_shop.corrupt_4"), "magenta");
        await Pacing.Wait(1500);
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.corrupt_5"), "magenta");
        DisplayMessage(Loc.Get("magic_shop.corrupt_6"), "magenta");
        await Pacing.Wait(1500);
        DisplayMessage("");
        DisplayMessage(Loc.Get("magic_shop.corrupt_7"), "cyan");
        DisplayMessage(Loc.Get("magic_shop.corrupt_8"), "cyan");
        DisplayMessage(Loc.Get("magic_shop.corrupt_9"), "cyan");
        await Pacing.Wait(1000);
        DisplayMessage("");

        // Award the fragment
        OceanPhilosophySystem.Instance?.CollectFragment(WaveFragment.TheCorruption);

        DisplayMessage(Loc.Get("magic_shop.corrupt_received"), "bright_magenta");
        DisplayMessage(Loc.Get("magic_shop.corrupt_final"), "magenta");
        DisplayMessage("");

        AchievementSystem.TryUnlock(player, "corruption_fragment");

        await terminal.WaitForKey();
    }

    /// <summary>
    /// Phase 4: emit Magic Shop top-level menu for Electron client.
    /// Sub-screens (accessory browse, identify, decurse) still text-mode.
    /// </summary>
    private void EmitElectronEvents()
    {
        var player = GetCurrentPlayer();
        if (player == null) return;

        ElectronBridge.EmitLocation(
            name: Loc.Get("magic_shop.header"),
            description: Loc.Get("magic_shop.run_by", _ownerName),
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
            new() { Key = "1", Label = Loc.Get("magic_shop.rings"), Category = "browse", Icon = "ring" },
            new() { Key = "2", Label = Loc.Get("magic_shop.necklaces"), Category = "browse", Icon = "necklace" },
            new() { Key = "P", Label = Loc.Get("magic_shop.healing_potions"), Category = "shop", Icon = "potion" },
            new() { Key = "M", Label = Loc.Get("magic_shop.mana_potions"), Category = "shop", Icon = "mana-potion" },
            new() { Key = "I", Label = Loc.Get("magic_shop.identify"), Category = "service", Icon = "identify" },
            new() { Key = "C", Label = Loc.Get("magic_shop.electron_remove_curse"), Category = "service", Icon = "decurse" },
            new() { Key = "S", Label = Loc.Get("magic_shop.electron_sell"), Category = "sell", Icon = "sell" },
            new() { Key = "R", Label = Loc.Get("ui.return"), Category = "navigate", Icon = "back" },
        };
        ElectronBridge.EmitMenu(menu);

        EmitNPCsInLocationToElectron();
    }
} 
