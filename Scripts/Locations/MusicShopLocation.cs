using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake.Systems;
using UsurperRemake.BBS;

/// <summary>
/// The Music Shop - run by Cadence, apprentice to Melodia the Songweaver
/// Provides instrument sales (Bard-only), performance buffs (all classes),
/// companion recruitment (Melodia), and Old God lore songs
/// </summary>
public class MusicShopLocation : BaseLocation
{
    private int currentPage = 0;
    private const int ItemsPerPage = 15;

    // Melodia state helpers -- determines shop dialogue and who's running things
    private enum MelodiaState { InShop, Adventuring, Dead }
    private MelodiaState GetMelodiaState()
    {
        var cs = CompanionSystem.Instance;
        if (cs == null) return MelodiaState.InShop;
        if (!cs.IsCompanionAlive(CompanionId.Melodia)) return MelodiaState.Dead;
        // 1.2.8: after a team betrayal she is away from the shop too
        if (cs.IsCompanionRecruited(CompanionId.Melodia) || cs.IsDeparted(CompanionId.Melodia)) return MelodiaState.Adventuring;
        return MelodiaState.InShop;
    }

    // Old God lore song data
    private static readonly (OldGodType God, string Title, string Color, string[] Verses)[] LoreSongs = new[]
    {
        (OldGodType.Maelketh, "The Broken Blade's Lament", "red", new[]
        {
            "Before the sundering, he was honor's champion,",
            "His blade rang true for justice and for right.",
            "But when corruption's whisper found him willing,",
            "The War God's steel turned black as endless night.",
            "Now rage is all he knows, and blood his anthem --",
            "A warrior who forgot what he once fought."
        }),
        (OldGodType.Veloura, "Whispers of the Veil", "magenta", new[]
        {
            "She wove the threads that bound all hearts together,",
            "The goddess born of love's eternal flame.",
            "Yet love, when twisted, turns to thorns and poison --",
            "And Veloura forgot her very name.",
            "Behind the veil she fades, a ghost of passion,",
            "Still reaching for a warmth she cannot claim."
        }),
        (OldGodType.Thorgrim, "The Hammer's Judgment", "bright_yellow", new[]
        {
            "His laws were carved in stone before the mountains,",
            "His judgment absolute, his verdict fair.",
            "But justice without mercy breeds a tyrant --",
            "And Thorgrim's hammer fell beyond repair.",
            "Now every soul is guilty in his courtroom,",
            "And innocence a word he will not spare."
        }),
        (OldGodType.Noctura, "Shadow's Lullaby", "gray", new[]
        {
            "She walks between the spaces, never resting,",
            "The shadow that remembers every light.",
            "Not evil, not benevolent -- just watching,",
            "A witness to the endless dance of night.",
            "Perhaps she is the wisest of the seven,",
            "For she alone still questions wrong and right."
        }),
        (OldGodType.Aurelion, "Dawn's Last Light", "bright_yellow", new[]
        {
            "He was the morning star, the hope of heaven,",
            "His light could heal the wounds that darkness made.",
            "But even suns must dim when left unaided --",
            "And Aurelion's dawn began to fade.",
            "He dreams of sunrise still, though bound in twilight,",
            "A dying god who prays he might be saved."
        }),
        (OldGodType.Terravok, "The Mountain's Memory", "green", new[]
        {
            "He held the world upon his ancient shoulders,",
            "The bedrock underneath all living things.",
            "When mountains crumble, even gods grow weary --",
            "And Terravok forgot what silence brings.",
            "He sleeps beneath the stone, a dormant giant,",
            "Still dreaming of the songs the deep earth sings."
        }),
        (OldGodType.Manwe, "The Ocean's Dream", "bright_cyan", new[]
        {
            "Before the seven, there was only Ocean --",
            "One vast and endless sea without a shore.",
            "He dreamed of waves, of separateness, of longing,",
            "And from that dream came everything and more.",
            "The Creator weeps for children he imprisoned,",
            "The dreamer who forgot what dreams are for.",
            "But every wave returns unto the Ocean --",
            "And every song must end where it began."
        }),
    };

    public MusicShopLocation() : base(
        GameLocation.MusicShop,
        "Music Shop",
        "You enter the Music Shop. Instruments line the walls and the air hums with faint melodies.")
    {
    }
    protected override void DisplayLocation()
    {
        if (IsScreenReader && currentPlayer != null)
        {
            DisplayLocationSR();
            return;
        }
        if (IsBBSSession && currentPlayer != null)
        {
            DisplayLocationBBS();
            return;
        }

        terminal.ClearScreen();
        if (currentPlayer == null) return;

        // Phase 4: Electron mode emits Music Shop top-level menu state.
        // Sub-screens (instrument browse, performance, lore songs, recruit
        // Melodia) still text-mode. Pattern B for entry.
        if (GameConfig.ElectronMode)
        {
            EmitElectronEvents();
            return;
        }

        var state = GetMelodiaState();

        // Header box -- matches Weapon/Armor/Healer pattern
        WriteBoxHeader(Loc.Get("music_shop.header"), "bright_cyan");
        terminal.WriteLine("");

        // Room description -- changes based on Melodia's state
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("music_shop.atmo1"));
        terminal.WriteLine(Loc.Get("music_shop.atmo2"));
        terminal.WriteLine(Loc.Get("music_shop.atmo3"));
        terminal.WriteLine("");

        switch (state)
        {
            case MelodiaState.InShop:
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("music_shop.state_inshop1"));
                terminal.WriteLine(Loc.Get("music_shop.state_inshop2"));
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("music_shop.state_inshop3"));
                break;
            case MelodiaState.Adventuring:
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("music_shop.state_adv1"));
                terminal.WriteLine(Loc.Get("music_shop.state_adv2"));
                terminal.WriteLine(Loc.Get("music_shop.state_adv3"));
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("music_shop.state_adv4"));
                break;
            case MelodiaState.Dead:
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("music_shop.state_dead1"));
                terminal.WriteLine(Loc.Get("music_shop.state_dead2"));
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("music_shop.state_dead3"));
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("music_shop.state_dead4"));
                break;
        }
        terminal.WriteLine("");

        ShowNPCsInLocation();

        // Gold display -- matches other shops
        terminal.SetColor("white");
        terminal.Write(Loc.Get("music_shop.you_have"));
        terminal.SetColor("yellow");
        terminal.Write(FormatNumber(currentPlayer.Gold));
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("music_shop.gold_crowns"));

        // Bard discount notice
        if (currentPlayer.Class == CharacterClass.Bard)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("music_shop.bard_discount"));
        }
        terminal.WriteLine("");

        // Menu options
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("music_shop.services"));
        terminal.WriteLine("");

        // Buy Instruments
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("B");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("music_shop.buy_instruments"));

        // Hire a Performance
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("P");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.Write(Loc.Get("music_shop.hire_performance"));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("music_shop.performance_desc"));

        // Talk to Melodia -- only visible when she's physically in the shop
        if (state == MelodiaState.InShop)
        {
            terminal.SetColor("darkgray");
            terminal.Write(" [");
            terminal.SetColor("bright_yellow");
            terminal.Write("T");
            terminal.SetColor("darkgray");
            terminal.Write("] ");
            if (currentPlayer.Level >= 20)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(Loc.Get("music_shop.talk_melodia_interested"));
            }
            else
            {
                terminal.SetColor("white");
                terminal.WriteLine(Loc.Get("music_shop.talk_melodia"));
            }
        }

        // Lore Songs
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("L");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("magenta");
        terminal.Write(Loc.Get("music_shop.lore_songs"));
        terminal.SetColor("gray");
        terminal.WriteLine($"  -- {Loc.Get("music_shop.lore_songs_ancient")}");

        // Return
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("R");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("white");
        terminal.WriteLine(Loc.Get("music_shop.return"));

        terminal.WriteLine("");
    }

    /// <summary>
    /// Screen reader accessible layout -- plain text, no box-drawing.
    /// </summary>
    private void DisplayLocationSR()
    {
        terminal.ClearScreen();
        var state = GetMelodiaState();

        terminal.SetColor("bright_cyan");
        terminal.WriteLine(Loc.Get("music_shop.header"));
        terminal.SetColor("gray");
        switch (state)
        {
            case MelodiaState.InShop:
                terminal.WriteLine(Loc.Get("music_shop.sr_inshop"));
                break;
            case MelodiaState.Adventuring:
                terminal.WriteLine(Loc.Get("music_shop.sr_adv"));
                break;
            case MelodiaState.Dead:
                terminal.WriteLine(Loc.Get("music_shop.sr_dead"));
                break;
        }
        terminal.WriteLine("");

        ShowNPCsInLocation();

        terminal.SetColor("yellow");
        terminal.WriteLine($"{Loc.Get("ui.gold")}: {FormatNumber(currentPlayer.Gold)}");
        if (currentPlayer.Class == CharacterClass.Bard)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine(Loc.Get("music_shop.sr_bard_discount"));
        }
        terminal.WriteLine("");

        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("music_shop.services"));
        WriteSRMenuOption("B", Loc.Get("music_shop.buy_instruments"));
        WriteSRMenuOption("P", Loc.Get("music_shop.performance"));
        if (state == MelodiaState.InShop)
            WriteSRMenuOption("T", Loc.Get("music_shop.talk_melodia"));
        WriteSRMenuOption("L", Loc.Get("music_shop.lore_songs"));
        WriteSRMenuOption("R", Loc.Get("music_shop.return"));
        terminal.WriteLine("");
    }

    private void DisplayLocationBBS()
    {
        terminal.ClearScreen();
        ShowBBSHeader(Loc.Get("music_shop.header"));

        var state = GetMelodiaState();
        terminal.SetColor("gray");
        switch (state)
        {
            case MelodiaState.InShop:
                terminal.Write(Loc.Get("music_shop.bbs_inshop"));
                break;
            case MelodiaState.Adventuring:
                terminal.Write(Loc.Get("music_shop.bbs_adv"));
                break;
            case MelodiaState.Dead:
                terminal.Write(Loc.Get("music_shop.bbs_dead"));
                break;
        }
        terminal.SetColor("yellow");
        terminal.Write(FormatNumber(currentPlayer.Gold));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("music_shop.bbs_gold"));

        ShowBBSNPCs();
        terminal.WriteLine("");

        ShowBBSMenuRow(
            ("B", "bright_yellow", Loc.Get("music_shop.bbs_buy_instruments")),
            ("P", "bright_yellow", Loc.Get("music_shop.bbs_performance")),
            ("L", "bright_yellow", Loc.Get("music_shop.bbs_lore_songs")));

        if (state == MelodiaState.InShop)
            ShowBBSMenuRow(("T", currentPlayer.Level >= 20 ? "bright_green" : "white", Loc.Get("music_shop.bbs_talk_melodia")), ("R", "bright_red", Loc.Get("music_shop.bbs_return")));
        else
            ShowBBSMenuRow(("R", "bright_red", Loc.Get("music_shop.bbs_return")));

        ShowBBSFooter();
    }

    protected override async Task<bool> ProcessChoice(string choice)
    {
        var (handled, shouldExit) = await TryProcessGlobalCommand(choice);
        if (handled) return shouldExit;

        switch (choice.ToUpper())
        {
            case "B":
                await BuyInstruments();
                return false;

            case "P":
                await HirePerformance();
                return false;

            case "T":
                await RecruitMelodia();
                return false;

            case "L":
                await ShowLoreSongs();
                return false;

            case "R":
                await NavigateToLocation(GameLocation.MainStreet);
                return true;

            default:
                // Handle numeric input for instrument purchasing
                if (int.TryParse(choice, out int itemNum) && itemNum >= 1)
                {
                    await BuyInstrumentByNumber(itemNum);
                    return false;
                }
                return false;
        }
    }

    // ═══════════════════════════════════════════════════════════════
    // BUY INSTRUMENTS (Bard-only)
    // ═══════════════════════════════════════════════════════════════

    private async Task BuyInstruments()
    {

        var instruments = EquipmentDatabase.GetShopWeapons(WeaponHandedness.OneHanded)
            .Where(w => w.WeaponType == WeaponType.Instrument)
            .OrderBy(i => i.MinLevel)
            .ThenBy(i => i.Value)
            .ToList();

        // v0.57.13 (Lumina report -- Lv.100 trying to buy an Old Lute for Melodia):
        // previous filter `MinLevel <= playerLevel + 30 && MinLevel >= playerLevel - 20`
        // hid every low-level instrument from a high-level player, so a Lv.100 player
        // shopping for a low-level companion literally couldn't browse to the instrument
        // they wanted. Weapon shop shows everything from level 1 on -- matching that.
        // Display still greys out items the player can't equip / can't afford, and
        // PurchaseInstrument enforces class + level at the point of sale.

        if (instruments.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("music_shop.no_instruments"));
            await terminal.PressAnyKey();
            return;
        }

        terminal.WriteLine("");
        WriteSectionHeader(Loc.Get("music_shop.instruments"), "bright_cyan");
        terminal.WriteLine("");

        // Show current weapon
        var currentWeapon = currentPlayer.GetEquipment(EquipmentSlot.MainHand);
        if (currentWeapon != null)
        {
            terminal.SetColor("cyan");
            terminal.Write(Loc.Get("music_shop.current"));
            terminal.SetColor("bright_white");
            terminal.Write(ItemNames.Display(currentWeapon));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("music_shop.pow_value", currentWeapon.WeaponPower, FormatNumber(currentWeapon.Value)));
            terminal.WriteLine("");
        }

        // Paginate
        int startIndex = currentPage * ItemsPerPage;
        var pageItems = instruments.Skip(startIndex).Take(ItemsPerPage).ToList();
        int totalPages = (instruments.Count + ItemsPerPage - 1) / ItemsPerPage;

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("music_shop.page_info", currentPage + 1, totalPages, instruments.Count));
        terminal.WriteLine("");

        terminal.SetColor("bright_blue");
        terminal.WriteLine(Loc.Get("music_shop.col_header"));
        WriteDivider(64);

        int num = 1;
        foreach (var item in pageItems)
        {
            var (_, _, price) = CityControlSystem.CalculateTaxedPrice(item.Value);   // what PurchaseInstrument asks
            bool canAfford = currentPlayer.Gold >= price;
            bool meetsLevel = currentPlayer.Level >= item.MinLevel;
            bool canBuy = canAfford && meetsLevel;

            terminal.SetColor(canBuy ? "bright_cyan" : "darkgray");
            terminal.Write($"{num,3}. ");

            terminal.SetColor(canBuy ? "white" : "darkgray");
            terminal.Write(ItemNames.Column(item, 26));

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

            terminal.SetColor(canBuy ? "bright_cyan" : "darkgray");
            terminal.Write($"{item.WeaponPower,4}  ");

            terminal.SetColor(canBuy ? "yellow" : "darkgray");
            terminal.Write($"{FormatNumber(price),10}  ");

            // Show bonus stats
            var bonuses = new List<string>();
            if (item.CharismaBonus > 0) bonuses.Add($"CHA+{item.CharismaBonus}");
            if (item.WisdomBonus > 0) bonuses.Add($"WIS+{item.WisdomBonus}");
            if (item.IntelligenceBonus > 0) bonuses.Add($"INT+{item.IntelligenceBonus}");
            if (item.ConstitutionBonus > 0) bonuses.Add($"CON+{item.ConstitutionBonus}");
            if (item.MaxManaBonus > 0) bonuses.Add($"Mana+{item.MaxManaBonus}");
            if (item.MaxHPBonus > 0) bonuses.Add($"HP+{item.MaxHPBonus}");
            terminal.SetColor(canBuy ? "bright_green" : "darkgray");
            terminal.WriteLine(bonuses.Count > 0 ? string.Join(" ", bonuses) : "");

            num++;
        }

        terminal.SetColor("gray");
        terminal.WriteLine("");
        terminal.Write(Loc.Get("music_shop.enter_buy"));
        if (totalPages > 1)
        {
            terminal.Write(Loc.Get("music_shop.next_prev"));
        }
        terminal.WriteLine(Loc.Get("music_shop.or_quit"));

        string input = await GetChoice();

        // v0.57.13 (Lumina report -- "list just returns to the shop without any
        // announcement"): previously, pressing P on page 1 or N on the last page fell
        // through to int.TryParse, failed to match, reset currentPage and exited to
        // the main shop menu silently. Now boundary presses and unknown input stay on
        // the current page so the browser is actually navigable. Only Q or a valid
        // purchase exit (and a successful purchase resets to page 1 for the next
        // visit).

        if (string.IsNullOrEmpty(input))
        {
            await BuyInstruments();
            return;
        }

        string upper = input.ToUpper();
        if (upper == "Q")
        {
            currentPage = 0;
            return;
        }

        if (upper == "N")
        {
            if (currentPage < totalPages - 1) currentPage++;
            await BuyInstruments();
            return;
        }

        if (upper == "P")
        {
            if (currentPage > 0) currentPage--;
            await BuyInstruments();
            return;
        }

        if (int.TryParse(input, out int selection) && selection >= 1 && selection <= pageItems.Count)
        {
            await PurchaseInstrument(pageItems[selection - 1]);
            currentPage = 0;
            return;
        }

        // Unknown input -- stay on current page
        await BuyInstruments();
    }

    private async Task BuyInstrumentByNumber(int itemNum)
    {
        // Must match the order used by BuyInstruments() so that typing a number from
        // the visible list selects the correct instrument.
        var instruments = EquipmentDatabase.GetShopWeapons(WeaponHandedness.OneHanded)
            .Where(w => w.WeaponType == WeaponType.Instrument)
            .OrderBy(i => i.MinLevel)
            .ThenBy(i => i.Value)
            .ToList();

        if (itemNum > instruments.Count) return;
        await PurchaseInstrument(instruments[itemNum - 1]);
    }

    /// <summary>1.3.1: a bought instrument is put on at the counter for a Bard and for the five prestige
    /// classes (GameConfig.IsPrestigeClass). The Mystic Shaman, the last class value, is not one of them.</summary>
    internal static bool CanEquipInstrument(CharacterClass characterClass) =>
        characterClass == CharacterClass.Bard || GameConfig.IsPrestigeClass(characterClass);

    private async Task PurchaseInstrument(Equipment item)
    {
        // Instruments are bought for companions (Melodia) -- don't restrict by player level
        // The companion's level is what matters, and the shop already filters display by level range

        // Calculate tax
        var (kingTax, cityTax, totalCost) = CityControlSystem.CalculateTaxedPrice(item.Value);

        if (currentPlayer.Gold < totalCost)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("shop.insufficient_gold", FormatNumber(totalCost), FormatNumber(currentPlayer.Gold)));
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_yellow");
        terminal.Write($"\n{Loc.Get("music_shop.buy_confirm", ItemNames.Display(item))}");
        terminal.SetColor("yellow");
        terminal.Write(FormatNumber(totalCost));
        if (kingTax > 0 || cityTax > 0)
        {
            terminal.SetColor("gray");
            terminal.Write(Loc.Get("music_shop.incl_tax"));
        }
        terminal.WriteLine(Loc.Get("music_shop.gold_yn"));
        if (!await terminal.AskYesNoAsync(Loc.Get("ui.your_choice"))) return;

        // A bound main hand can prevent even a Bard from wearing the purchase.
        bool canEquipInstrument = CanEquipInstrument(currentPlayer.Class);
        // 1.3.22: refused, nothing paid, when the weapons that come off do not fit in the pack
        if (canEquipInstrument && !currentPlayer.CanEquipIntoPack(item, null, out string roomMsg, out bool noRoom) && noRoom)
        {
            terminal.SetColor("red");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, roomMsg);
            await terminal.PressAnyKey();
            return;
        }
        string message = "";
        bool equipped = canEquipInstrument && currentPlayer.EquipItem(item, null, out message);
        if (!equipped)
        {
            if (currentPlayer.IsInventoryFull)
            {
                terminal.SetColor("red");
                UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("party_inv.player_inventory_full"));
                await terminal.PressAnyKey();
                return;
            }
            currentPlayer.Inventory.Add(currentPlayer.ConvertEquipmentToLegacyItem(item));
        }

        currentPlayer.Gold -= totalCost;
        currentPlayer.Statistics?.RecordPurchase(totalCost);
        AchievementSystem.CheckAchievements(currentPlayer);
        CityControlSystem.Instance.ProcessSaleTax(item.Value);

        if (equipped)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine($"\n{Loc.Get("shop.purchased_equipped", ItemNames.Display(item))}");
            if (!string.IsNullOrEmpty(message))
            {
                terminal.SetColor("gray");
                UsurperRemake.UI.UIHelper.WriteRow(terminal, message);
            }
            currentPlayer.RecalculateStats();
        }
        else
        {
            terminal.SetColor("yellow");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, $"\n{Loc.Get("shop.purchased_inventory_alt", ItemNames.Display(item))}");
            terminal.SetColor("gray");
            UsurperRemake.UI.UIHelper.WriteRow(terminal, canEquipInstrument ? message : Loc.Get("music_shop.bard_only"));
        }

        terminal.SetColor("cyan");
        string seller = GetMelodiaState() == MelodiaState.InShop ? "Melodia" : "Cadence";
        terminal.WriteLine(Loc.Get("music_shop.seller_approve", seller));
        await terminal.PressAnyKey();
    }

    // ═══════════════════════════════════════════════════════════════
    // HIRE A PERFORMANCE (All players -- combat buffs)
    // ═══════════════════════════════════════════════════════════════

    // Performance song lyrics -- a mix of funny tavern songs and dramatic lore ballads.
    // Each song type has multiple possible performances chosen at random.
    // Intro text uses {PERFORMER} placeholder -- replaced at runtime with "Melodia" or "Cadence".
    private static readonly (string Title, string Intro, string Color, string[] Verses)[] WarMarchSongs = new[]
    {
        ("The Ballad of Tully's Anvil", "{PERFORMER} grins and strikes a thundering chord.", "red", new[]
        {
            "Old Tully swung his hammer down upon the goblin's head,",
            "The goblin said, 'That's rather rude!' -- and then the goblin's dead.",
            "He forged a sword so sharp it cut the wind clean in two,",
            "And sold it for a pittance to a hero just like you!",
            "So lift your blade and steady now, remember Tully's art --",
            "A good smith makes the weapon, but the fighter makes the heart."
        }),
        ("The March of the Last Legion", "{PERFORMER}'s voice drops low and the room grows still.", "red", new[]
        {
            "They marched at dawn, five hundred strong, through Maelketh's burning gate,",
            "No prayers upon their lips -- just steel, and the refusal to be late.",
            "The War God's horde outnumbered them a dozen men to one,",
            "But not a single soldier turned to face the rising sun.",
            "They held the line until the dusk, and when the field was clear,",
            "Just thirty stood -- but thirty was enough to break the fear.",
            "So when the darkness presses close and courage starts to fade,",
            "Remember those who held the line and were not afraid."
        }),
        ("The Orc Who Couldn't Count", "{PERFORMER} stifles a laugh before even starting.", "red", new[]
        {
            "An orc walked into battle with his club raised way up high,",
            "He counted all his enemies -- there were two! (There were five.)",
            "'I'll smash the first!' he bellowed. 'Then I'll smash the other one!'",
            "The three he didn't count for had already turned to run.",
            "The moral of this story? Doesn't matter if you're thick --",
            "Just hit hard enough and fast enough, and arithmetic won't stick!"
        }),
    };

    private static readonly (string Title, string Intro, string Color, string[] Verses)[] IronLullabySongs = new[]
    {
        ("The Shield-Mother's Promise", "{PERFORMER} plays a slow, gentle melody that feels like armor settling into place.", "bright_cyan", new[]
        {
            "Before you were a warrior, before you held a sword,",
            "Someone stood between you and the world you can't afford.",
            "A mother, or a stranger, or a wall of ancient stone --",
            "Something said, 'Not yet. Not here. You will not fall alone.'",
            "That promise lives inside your skin, beneath your blood and bone.",
            "So let the monsters come. You carry iron you have always known."
        }),
        ("Jadu's Lament (The Healer's Burden)", "{PERFORMER}'s tone turns bittersweet.", "bright_cyan", new[]
        {
            "Old Jadu mends what others break, from sunrise until dark,",
            "He's patched up every fool who thought they'd fight a dragon on a lark.",
            "\"Why do they always come back worse?\" he mutters to his tea.",
            "\"I fixed that arm LAST Tuesday. Now they've gone and lost a knee.\"",
            "But still he heals, and still he waits, because he knows the truth:",
            "The world needs someone stubborn enough to keep stitching up its youth."
        }),
        ("The Wall That Would Not Break", "{PERFORMER} closes her eyes and plays from memory.", "bright_cyan", new[]
        {
            "They built a wall before the pass when Thorgrim's army came,",
            "Not stone -- just farmers, merchants, and a blacksmith who was lame.",
            "No shields, no proper armor, just their bodies and their will.",
            "The army hit like thunder, but the wall was standing still.",
            "Three days they held with bleeding hands and backs against the rock.",
            "And on the fourth, the army left. They couldn't break the lock.",
            "Don't tell me walls need mortar. All a wall needs is the choice",
            "To plant your feet and say 'No more' in a steady voice."
        }),
    };

    private static readonly (string Title, string Intro, string Color, string[] Verses)[] FortuneSongs = new[]
    {
        ("The Merchant Prince of Anchor Road", "{PERFORMER} winks and plays a jaunty, jingling melody.", "bright_green", new[]
        {
            "There once was a man on Anchor Road who sold you what you've got,",
            "He'd buy it back for half the price and sell it for a lot.",
            "His pockets clinked, his coffers sang, his vault was never bare --",
            "He even charged the king a fee for breathing castle air!",
            "\"The secret,\" said the merchant prince, \"is simple as can be:",
            "Find what people think they need, and charge a modest fee.",
            "And if they haven't got the gold? Why, sell them debt instead!\"",
            "He died the richest man in town. (Nobody mourned. He's dead.)"
        }),
        ("The Dragon's Accountant", "{PERFORMER} plays a playful tune with a mischievous grin.", "bright_green", new[]
        {
            "A dragon sat upon his gold and counted every coin,",
            "He sorted them by vintage, weight, and kingdom of their join.",
            "A thief crept in at midnight with a sack and trembling nerve,",
            "The dragon said, 'You're off by three. Sit down. I'll teach you curves.'",
            "By morning light the thief was gone -- with more gold than he'd planned.",
            "It turns out dragons tip quite well when someone understands."
        }),
        ("Gold Remembers", "{PERFORMER}'s voice takes on an ancient, knowing tone.", "bright_green", new[]
        {
            "Every coin you find was lost by someone, once upon a time.",
            "A soldier's final payment, or a bribe, or wedding chime.",
            "Gold remembers every hand that held it, spent it, stole --",
            "It carries all their stories pressed into its little soul.",
            "So when you loot the fallen, spare a moment if you can.",
            "That gold served someone else before it came to serve your plan."
        }),
    };

    private static readonly (string Title, string Intro, string Color, string[] Verses)[] BattleHymnSongs = new[]
    {
        ("The Seven Who Stood at the Gate", "{PERFORMER} stands, and her voice fills every corner of the room.", "magenta", new[]
        {
            "Before the Old Gods fell, before the dreaming and the dark,",
            "Seven heroes stood before Manwe's gate and left their mark.",
            "Not warriors all -- a baker's son, a priest who'd lost her faith,",
            "A thief who'd sworn off stealing, and a knight who'd seen a wraith.",
            "A farmer with a pitchfork and a scholar with a pen,",
            "And one whose name is lost to us -- they say she'll come again.",
            "They didn't win. They couldn't win. The Ocean swallowed all.",
            "But they stood there. That's what matters.",
            "They stood there, and stood tall."
        }),
        ("Melodia's Own", "{MELODIA_OWN_INTRO}", "magenta", new[]
        {
            "We were young and very stupid and we thought we'd never die,",
            "We laughed at every warning sign and never wondered why.",
            "The dungeon took them one by one -- first Gareth, then the rest.",
            "Only one made it out alive. The one most blessed.",
            "Or cursed. She was never sure which.",
            "",
            "She kept their swords. She kept this shop. She played so she'd remember.",
            "And every hero who walked through that door -- she'd see them there.",
            "Still laughing. Still not knowing what's ahead.",
            "Be better than they were."
        }),
        ("The Hymn of the Sleeping Earth", "{PERFORMER} plays deep, resonant notes that you feel in your chest.", "magenta", new[]
        {
            "Terravok sleeps beneath the mountain, dreaming slow and deep,",
            "His heartbeat is the earthquake, and his breath the caverns' keep.",
            "They say if all the Old Gods fall, the mountain falls as well --",
            "And everything we've built on top goes tumbling down to hell.",
            "But I don't think that's true. I think the mountain holds because",
            "We stand on it. We fight on it. We give the bedrock cause.",
            "So sharpen blade and steady shield. The earth won't let you sink.",
            "Not while you've got the nerve to stand, and the stubbornness to think."
        }),
    };

    private async Task HirePerformance()
    {
        terminal.WriteLine("");
        WriteSectionHeader(Loc.Get("music_shop.hire_performance"), "bright_cyan");
        var state = GetMelodiaState();
        string performer = state == MelodiaState.InShop ? "Melodia" : "Cadence";

        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("music_shop.perf_intro", performer));
        terminal.WriteLine(Loc.Get("music_shop.perf_tales"));
        if (currentPlayer.HasActiveSongBuff)
        {
            terminal.SetColor("yellow");
            string currentSong = currentPlayer.SongBuffType switch
            {
                1 => Loc.Get("music_shop.song_war_march"),
                2 => Loc.Get("music_shop.song_iron"),
                3 => Loc.Get("music_shop.song_fortune"),
                4 => Loc.Get("music_shop.song_hymn"),
                _ => "Unknown"
            };
            terminal.WriteLine(Loc.Get("music_shop.active_buff", currentSong, currentPlayer.SongBuffCombats));
            terminal.SetColor("gray");
            terminal.WriteLine(Loc.Get("music_shop.replace_buff"));
        }
        terminal.WriteLine("");

        bool isBard = currentPlayer.Class == CharacterClass.Bard;
        float discount = isBard ? 0.75f : 1.0f;

        // Song 1: War March
        long warMarchPrice = (long)((200 + currentPlayer.Level * 10) * discount);
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("1");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("red");
        terminal.Write(Loc.Get("music_shop.song_war_march"));
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("music_shop.song_war_march_desc"));
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("music_shop.song_price", FormatNumber(warMarchPrice)));

        // Song 2: Lullaby of Iron
        long ironPrice = (long)((200 + currentPlayer.Level * 10) * discount);
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("2");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("bright_cyan");
        terminal.Write(Loc.Get("music_shop.song_iron"));
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("music_shop.song_iron_desc"));
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("music_shop.song_price", FormatNumber(ironPrice)));

        // Song 3: Fortune's Tune
        long fortunePrice = (long)((300 + currentPlayer.Level * 15) * discount);
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("3");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("bright_green");
        terminal.Write(Loc.Get("music_shop.song_fortune"));
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("music_shop.song_fortune_desc"));
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("music_shop.song_price", FormatNumber(fortunePrice)));

        // Song 4: Battle Hymn
        long hymnPrice = (long)((400 + currentPlayer.Level * 20) * discount);
        terminal.SetColor("darkgray");
        terminal.Write(" [");
        terminal.SetColor("bright_yellow");
        terminal.Write("4");
        terminal.SetColor("darkgray");
        terminal.Write("] ");
        terminal.SetColor("magenta");
        terminal.Write(Loc.Get("music_shop.song_hymn"));
        terminal.SetColor("gray");
        terminal.Write(Loc.Get("music_shop.song_hymn_desc"));
        terminal.SetColor("yellow");
        terminal.WriteLine(Loc.Get("music_shop.song_price", FormatNumber(hymnPrice)));

        if (isBard)
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine($"\n{Loc.Get("music_shop.bard_discount_perf")}");
        }

        terminal.SetColor("gray");
        terminal.WriteLine($"\n{Loc.Get("music_shop.song_prompt")}");

        string input = await GetChoice();
        if (string.IsNullOrEmpty(input) || input.ToUpper() == "Q") return;

        int songType = 0;
        long price = 0;
        float value1 = 0f;
        float value2 = 0f;
        string songName = "";
        // v0.60.10 (druidah Lv.9 Cleric report): the buff message used to read
        // "The War March stirs something in you. (+15% for 5 combats)" without
        // saying what the 15% applies to. Each song affects a different stat
        // (attack damage / defense / gold / both), so add a per-song effect
        // descriptor that the message and /health display both pick up.
        string songEffect = "";
        (string Title, string Intro, string Color, string[] Verses)[] songPool;

        switch (input)
        {
            case "1":
                songType = 1; price = warMarchPrice; value1 = GameConfig.SongWarMarchBonus;
                songName = Loc.Get("music_shop.song_war_march"); songPool = WarMarchSongs;
                songEffect = Loc.Get("music_shop.song_effect_war_march");
                break;
            case "2":
                songType = 2; price = ironPrice; value1 = GameConfig.SongIronLullabyBonus;
                songName = Loc.Get("music_shop.song_iron"); songPool = IronLullabySongs;
                songEffect = Loc.Get("music_shop.song_effect_iron");
                break;
            case "3":
                songType = 3; price = fortunePrice; value1 = GameConfig.SongFortuneBonus;
                songName = Loc.Get("music_shop.song_fortune"); songPool = FortuneSongs;
                songEffect = Loc.Get("music_shop.song_effect_fortune");
                break;
            case "4":
                songType = 4; price = hymnPrice;
                value1 = GameConfig.SongBattleHymnBonus; value2 = GameConfig.SongBattleHymnBonus;
                songName = Loc.Get("music_shop.song_hymn"); songPool = BattleHymnSongs;
                songEffect = Loc.Get("music_shop.song_effect_hymn");
                break;
            default:
                return;
        }

        if (currentPlayer.Gold < price)
        {
            terminal.SetColor("red");
            terminal.WriteLine(Loc.Get("ui.not_enough_gold_performance"));
            await terminal.PressAnyKey();
            return;
        }

        currentPlayer.Gold -= price;
        currentPlayer.Statistics?.RecordGoldSpent(price);
        currentPlayer.SongBuffType = songType;
        currentPlayer.SongBuffCombats = GameConfig.SongBuffDuration;
        currentPlayer.SongBuffValue = value1;
        currentPlayer.SongBuffValue2 = value2;

        // Pick a random performance from the pool
        var rng = Random.Shared;
        int songIdx = rng.Next(songPool.Length);
        var song = songPool[songIdx];
        // Localized song text. en.json carries the authoritative English (and the
        // other languages); the C# array is the fallback for any missing key.
        string poolKey = songType switch { 1 => "war_march", 2 => "iron", 3 => "fortune", 4 => "hymn", _ => "war_march" };
        string keyPre = $"music.song.{poolKey}.{songIdx}";

        // Resolve the intro text: replace performer name and handle special cases
        string introRaw = song.Intro == "{MELODIA_OWN_INTRO}" ? song.Intro : LocOr($"{keyPre}.intro", song.Intro);
        string introText = introRaw.Replace("{PERFORMER}", performer);
        if (introText == "{MELODIA_OWN_INTRO}")
        {
            introText = state == MelodiaState.InShop
                ? Loc.Get("music_shop.melodia_own_inshop")
                : state == MelodiaState.Adventuring
                    ? Loc.Get("music_shop.melodia_own_adv")
                    : Loc.Get("music_shop.melodia_own_dead");
        }

        // Play the performance scene
        terminal.WriteLine("");
        terminal.SetColor("gray");
        terminal.WriteLine(introText);
        await Pacing.Wait(600);
        terminal.SetColor("bright_cyan");
        terminal.WriteLine($"\n  \"{LocOr($"{keyPre}.title", song.Title)}\"");
        await Pacing.Wait(400);
        terminal.WriteLine("");

        // Sing the verses with atmospheric pacing
        terminal.SetColor(song.Color);
        for (int vi = 0; vi < song.Verses.Length; vi++)
        {
            var verse = song.Verses[vi];
            if (string.IsNullOrEmpty(verse))
            {
                terminal.WriteLine("");
                await Pacing.Wait(300);
            }
            else
            {
                terminal.WriteLine($"  {LocOr($"{keyPre}.verse.{vi}", verse)}");
                await Pacing.Wait(350);
            }
        }

        await Pacing.Wait(400);
        terminal.SetColor("gray");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("music_shop.notes_fade"));
        await Pacing.Wait(300);
        terminal.SetColor("bright_green");
        terminal.WriteLine(Loc.Get("music_shop.buff_gained", songName, (int)(value1 * 100), GameConfig.SongBuffDuration, songEffect));
        await FinishPerformance(keyPre, performer);
    }

    private async Task FinishPerformance(string songKey, string performer)
    {
        if (performer == "Cadence" && songKey == "music.song.hymn.2")
        {
            var question = await terminal.GetInput(Loc.Get("music_shop.cadence_tune"));
            if (!question.Trim().Equals("M", StringComparison.OrdinalIgnoreCase)) return;
            terminal.WriteLine(Loc.Get("music_shop.cadence_reply"), "cyan");
        }
        await terminal.PressAnyKey();
    }

    // ═══════════════════════════════════════════════════════════════
    // RECRUIT MELODIA (Companion)
    // ═══════════════════════════════════════════════════════════════

    private async Task RecruitMelodia()
    {
        var state = GetMelodiaState();

        // 1.2.8: she left after a team betrayal; only forgiveness at the Temple brings her back
        if (CompanionSystem.Instance?.IsDeparted(CompanionId.Melodia) == true)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("");
            foreach (var row in GameEngine.WrapRows(Loc.Get("betrayal.team_rejoin_hint", CompanionSystem.Instance.GetCompanion(CompanionId.Melodia)?.Name ?? "Melodia", GameConfig.TeamBetrayalRejoinLoyalty)))
                terminal.WriteLine(row);
            await terminal.PressAnyKey();
            return;
        }

        if (state == MelodiaState.Adventuring)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("");
            if (CompanionSystem.Instance.IsCompanionActive(CompanionId.Melodia))
                terminal.WriteLine(Loc.Get("music_shop.already_traveling"));
            else
                UsurperRemake.UI.UIHelper.WriteRow(terminal, Loc.Get("companion.reserve_switch"));
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("music_shop.cadence_handled"));
            await terminal.PressAnyKey();
            return;
        }

        if (state == MelodiaState.Dead)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"\n{Loc.Get("music_shop.cadence_portrait")}");
            await terminal.PressAnyKey();
            return;
        }

        if (currentPlayer.Level < 20)
        {
            terminal.SetColor("white");
            terminal.WriteLine("");
            terminal.WriteLine(Loc.Get("music_shop.recruit_curious_smile"));
            await Pacing.Wait(300);
            terminal.SetColor("cyan");
            if (currentPlayer.Level < 5)
            {
                terminal.WriteLine(Loc.Get("music_shop.recruit_new1"));
                terminal.WriteLine(Loc.Get("music_shop.recruit_new2"));
                await Pacing.Wait(300);
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("music_shop.recruit_new3"));
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("music_shop.recruit_new4"));
            }
            else if (currentPlayer.Level < 10)
            {
                terminal.WriteLine(Loc.Get("music_shop.recruit_mid1"));
                terminal.WriteLine(Loc.Get("music_shop.recruit_mid2"));
                terminal.WriteLine(Loc.Get("music_shop.recruit_mid3"));
                await Pacing.Wait(300);
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("music_shop.recruit_mid4"));
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("music_shop.recruit_mid5"));
                terminal.WriteLine(Loc.Get("music_shop.recruit_mid6"));
            }
            else
            {
                terminal.WriteLine(Loc.Get("music_shop.recruit_high1"));
                terminal.WriteLine(Loc.Get("music_shop.recruit_high2"));
                await Pacing.Wait(300);
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("music_shop.recruit_high3"));
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("music_shop.recruit_high4"));
                await Pacing.Wait(300);
                terminal.WriteLine(Loc.Get("music_shop.recruit_high5"));
            }
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("bright_cyan");
        terminal.WriteLine("");
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready1"));
        await Pacing.Wait(500);

        terminal.SetColor("cyan");
        terminal.WriteLine($"\n{Loc.Get("music_shop.recruit_ready2")}");
        await Pacing.Wait(300);
        var godName = StoryProgressionSystem.Instance.OldGodStates
            .Where(entry => entry.Value.HasBeenEncountered)
            .Select(entry => UsurperRemake.Data.OldGodsData.GetGodBossData(entry.Key).LocName())
            .FirstOrDefault();
        terminal.WriteLine(godName == null
            ? Loc.Get("music_shop.recruit_ready3")
            : Loc.Get("music_shop.recruit_met_god", godName));
        await Pacing.Wait(500);
        terminal.WriteLine($"\n{Loc.Get("music_shop.recruit_ready4")}");
        await Pacing.Wait(300);
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready5"));
        await Pacing.Wait(300);
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready6"));
        await Pacing.Wait(500);

        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"\n{Loc.Get("music_shop.recruit_ready7")}");
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready8"));
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready9"));
        await Pacing.Wait(300);

        terminal.SetColor("gray");
        terminal.WriteLine($"\n{Loc.Get("music_shop.recruit_ready10")}");
        terminal.SetColor("cyan");
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready11"));
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready12"));
        terminal.SetColor("gray");
        terminal.WriteLine(Loc.Get("music_shop.recruit_ready13"));
        await Pacing.Wait(300);

        terminal.SetColor("white");
        terminal.WriteLine($"\n{Loc.Get("music_shop.recruit_join_prompt")}");
        if (await terminal.AskYesNoAsync(Loc.Get("ui.your_choice")))
        {
            bool success = await CompanionSystem.Instance.RecruitCompanion(CompanionId.Melodia, currentPlayer, terminal);
            if (success && CompanionSystem.Instance.IsCompanionActive(CompanionId.Melodia))
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine($"\n{Loc.Get("music_shop.recruit_success1")}");
                terminal.SetColor("cyan");
                terminal.WriteLine(Loc.Get("music_shop.recruit_success2"));
                terminal.SetColor("gray");
                terminal.WriteLine(Loc.Get("music_shop.recruit_success3"));
            }
            else if (!success)
            {
                terminal.SetColor("yellow");
                terminal.WriteLine($"\n{Loc.Get("music_shop.party_full")}");
            }
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"\n{Loc.Get("music_shop.recruit_decline")}");
            terminal.SetColor("cyan");
            terminal.WriteLine(Loc.Get("music_shop.offer_stands"));
        }
        await terminal.PressAnyKey();
    }

    // ═══════════════════════════════════════════════════════════════
    // LORE SONGS OF THE OLD GODS
    // ═══════════════════════════════════════════════════════════════

    private async Task ShowLoreSongs()
    {
        var state = GetMelodiaState();

        terminal.WriteLine("");
        WriteSectionHeader(Loc.Get("music_shop.lore_songs"), "magenta");
        terminal.SetColor("gray");
        if (state == MelodiaState.Dead)
            terminal.WriteLine(Loc.Get("music_shop.lore_dead"));
        else if (state == MelodiaState.Adventuring)
            terminal.WriteLine(Loc.Get("music_shop.lore_adv"));
        else
            terminal.WriteLine(Loc.Get("music_shop.lore_inshop"));
        terminal.WriteLine(Loc.Get("music_shop.lore_unlock"));
        terminal.WriteLine("");

        var story = StoryProgressionSystem.Instance;
        int availableCount = 0;

        for (int i = 0; i < LoreSongs.Length; i++)
        {
            var (god, title, color, _) = LoreSongs[i];
            bool unlocked = IsGodSongUnlocked(god, story);

            terminal.SetColor("bright_yellow");
            terminal.Write($" [{i + 1}] ");

            if (unlocked)
            {
                terminal.SetColor(color);
                terminal.Write(LocOr($"music.lore.{god.ToString().ToLowerInvariant()}.title", title));
                bool heard = currentPlayer.HeardLoreSongs.Contains((int)god);
                if (!heard)
                {
                    terminal.SetColor("bright_green");
                    terminal.Write(Loc.Get("music_shop.lore_new"));
                }
                terminal.WriteLine("");
                availableCount++;
            }
            else
            {
                terminal.SetColor("darkgray");
                if (story.OldGodStates.TryGetValue(god, out var subject) && subject.HasBeenEncountered)
                {
                    var name = UsurperRemake.Data.OldGodsData.GetGodBossData(god).LocName();
                    terminal.WriteLine(subject.Status == GodStatus.Consumed
                        ? Loc.Get("music_shop.lore_silent", name)
                        : Loc.Get("music_shop.lore_unfinished", name));
                }
                else terminal.WriteLine(Loc.Get("music_shop.lore_locked"));
            }
        }

        if (availableCount == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"\n{Loc.Get("music_shop.lore_none")}");
            await terminal.PressAnyKey();
            return;
        }

        terminal.SetColor("gray");
        terminal.WriteLine($"\n{Loc.Get("music_shop.lore_prompt")}");
        string input = await GetChoice();
        if (string.IsNullOrEmpty(input) || input.ToUpper() == "Q") return;

        if (int.TryParse(input, out int selection) && selection >= 1 && selection <= LoreSongs.Length)
        {
            var (god, title, color, verses) = LoreSongs[selection - 1];
            if (IsGodSongUnlocked(god, story))
            {
                await PlayLoreSong(god, title, color, verses);
            }
            else
            {
                terminal.SetColor("darkgray");
                terminal.WriteLine($"\n{Loc.Get("music_shop.lore_not_unlocked")}");
                await terminal.PressAnyKey();
            }
        }
    }

    private bool IsGodSongUnlocked(OldGodType god, StoryProgressionSystem story)
    {
        if (!story.OldGodStates.TryGetValue(god, out var state)) return false;
        return state.Status == GodStatus.Defeated ||
               state.Status == GodStatus.Saved ||
               state.Status == GodStatus.Allied;
    }

    private async Task PlayLoreSong(OldGodType god, string title, string color, string[] verses)
    {
        terminal.WriteLine("");
        string lkey = $"music.lore.{god.ToString().ToLowerInvariant()}";
        WriteSectionHeader(LocOr($"{lkey}.title", title), color);
        terminal.SetColor("gray");
        terminal.WriteLine("");

        for (int vi = 0; vi < verses.Length; vi++)
        {
            terminal.SetColor(color);
            terminal.WriteLine($"  {LocOr($"{lkey}.verse.{vi}", verses[vi])}");
            await Pacing.Wait(600);
        }

        terminal.SetColor("gray");
        terminal.WriteLine("");

        // Grant awakening on first listen of each god's song
        bool firstTime = !currentPlayer.HeardLoreSongs.Contains((int)god);
        if (firstTime)
        {
            currentPlayer.HeardLoreSongs.Add((int)god);
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(Loc.Get("music_shop.lore_stirs"));

            try
            {
                // v1.1.12: each god's song is its own insight; the first song is also a moment
                OceanPhilosophySystem.Instance?.GainInsight("song:" + god);
                OceanPhilosophySystem.Instance?.ExperienceMoment(AwakeningMoment.HeardOldGodLoreSong);
            }
            catch { }
        }

        await terminal.PressAnyKey();
    }

    // Resolve a loc key, falling back to the hardcoded English when the key is
    // absent from every language file (e.g. a future song without keys yet).
    private static string LocOr(string key, string fallback)
    {
        var v = Loc.Get(key);
        return string.IsNullOrEmpty(v) || v == key ? fallback : v;
    }

    private string FormatNumber(long value)
    {
        if (value >= 1_000_000) return $"{value / 1_000_000.0:F1}M";
        if (value >= 1_000) return $"{value / 1_000.0:F1}K";
        return value.ToString();
    }

    /// <summary>
    /// Phase 4: emit Music Shop top-level menu for Electron client.
    /// Sub-screens (instruments, performance songs, lore unlock, Melodia
    /// recruitment dialogue) still text-mode.
    /// </summary>
    private void EmitElectronEvents()
    {
        var player = GetCurrentPlayer();
        if (player == null) return;

        ElectronBridge.EmitLocation(
            name: Loc.Get("music_shop.header"),
            description: Loc.Get("music_shop.atmo1"),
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
            new() { Key = "B", Label = Loc.Get("music_shop.buy_instruments"), Category = "browse", Icon = "instrument" },
            new() { Key = "P", Label = Loc.Get("music_shop.electron_performance"), Category = "service", Icon = "music" },
            new() { Key = "T", Label = Loc.Get("music_shop.talk_melodia"), Category = "social", Icon = "talk" },
            new() { Key = "L", Label = Loc.Get("music_shop.electron_lore_songs"), Category = "info", Icon = "scroll" },
            new() { Key = "R", Label = Loc.Get("ui.return"), Category = "navigate", Icon = "back" },
        };
        ElectronBridge.EmitMenu(menu);

        EmitNPCsInLocationToElectron();
    }
}
