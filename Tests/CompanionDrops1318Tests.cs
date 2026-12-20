using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed partial class CompanionDrops1318Tests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo Fallback = typeof(CompanionSystem).GetField("_fallbackInstance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly FieldInfo Saves = typeof(SaveSystem).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? originalSystem = Fallback.GetValue(null);
    private readonly object? originalSaves = Saves.GetValue(null);
    private readonly Character owner = TeamCornerRig.Hero("Owner");
    private readonly CompanionSystem system = new();
    private readonly List<string> writes = new();

    public CompanionDrops1318Tests()
    {
        SaveSystem.InitializeWithBackend(DispatchProxy.Create<ISaveBackend, MagicShopBulkSell123Tests.NullBackend>());
        BaseLocation.GearSaveHookForTests = step => { writes.Add(step); return Task.CompletedTask; };
        owner.Level = 60;
        owner.BaseMaxHP = owner.MaxHP;
    }

    public void Dispose()
    {
        BaseLocation.GearSaveHookForTests = null;
        Saves.SetValue(null, originalSaves);
        Fallback.SetValue(null, originalSystem);
    }

    private static string Plain(TerminalEmulator term, MemoryStream output)
    {
        term.StreamWriterInternal!.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), @"\x1b\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    private async Task<string> Show(Character ally, Item item, string keys, Character? follower = null, Action<int>? before = null)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(keys.Select(c => c.ToString()), before), output);
        var engine = new CombatEngine(term);
        var team = new List<Character> { ally };
        if (follower != null) team.Add(follower);
        typeof(CombatEngine).GetField("currentPlayer", Hidden)!.SetValue(engine, owner);
        typeof(CombatEngine).GetField("currentTeammates", Hidden)!.SetValue(engine, team);
        var drop = (Task)typeof(CombatEngine).GetMethod("DisplayEquipmentDrop", Hidden)!.Invoke(engine,
            new object[] { item, new Monster { Name = "Sprite" }, follower ?? owner })!;
        if (follower?.CombatInputChannel != null)
        {
            Assert.True(follower.IsAwaitingCombatInput);
            Assert.True(follower.CombatInputChannel.Writer.TryWrite("P"));
        }
        await drop;
        return Plain(term, output);
    }

    private async Task<string> Menu(BaseLocation loc, string method, Character ally, params string[] lines)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(lines), output);
        typeof(BaseLocation).GetField("currentPlayer", Hidden)!.SetValue(loc, owner);
        typeof(BaseLocation).GetField("terminal", Hidden)!.SetValue(loc, term);
        await (Task)loc.GetType().GetMethod(method, Hidden)!.Invoke(loc, new object[] { ally })!;
        return Plain(term, output);
    }

    private void Fill(int count)
    {
        while (owner.Inventory.Count < count) owner.Inventory.Add(new Item { Name = "Filler", Type = ObjType.Food });
    }

    private Character Ally(CompanionId id, bool belt = false)
    {
        var record = system.GetCompanion(id)!;
        record.IsRecruited = true;
        record.Level = id == CompanionId.Melodia ? 25 : 60;
        record.BaseStats = new CompanionStats { Attack = 60, Defense = 59, HP = 768, MagicPower = 30 };
        record.Dexterity = 65;
        record.Agility = 54;
        record.Constitution = 46;
        record.EquippedItems.Clear();
        Assert.True(system.SetActiveCompanions(new List<CompanionId> { id }));
        var ally = Rebuild();
        if (belt)
        {
            var old = Equipment.CreateArmor(0, "Leather Belt", EquipmentSlot.Waist, ArmorType.Leather, 5, 10);
            old.AgilityBonus = old.DefenceBonus = old.DexterityBonus = 1;
            ally.EquippedItems[EquipmentSlot.Waist] = EquipmentDatabase.RegisterDynamic(old);
            ally.EquippedItems[EquipmentSlot.Neck] = EquipmentDatabase.RegisterDynamic(new Equipment
                { Name = "Titan's Leather Cord", Slot = EquipmentSlot.Neck, DefenceBonus = 1, IntelligenceBonus = 1 });
        }
        ally.RecalculateStats();
        ally.HP = 686;
        ally.Mana = ally.IsManaClass ? 58 : 0;
        system.SyncCompanionState(ally);
        return ally;
    }

    private Character Rebuild() => system.GetCompanionsAsCharacters().Single();

    private static Item Belt()
    {
        var item = new Item { Name = "Reinforced Belt of the Storm", Family = "Reinforced Belt",
            Type = ObjType.Waist, Armor = 22, Defence = 3, Value = 1760, MinLevel = 11 };
        item.LootEffects.Add(((int)LootGenerator.SpecialEffect.Constitution, 2));
        return item;
    }

    [Theory]
    [InlineData("<EPN")]
    [InlineData(">PY")]
    public async Task LeatherSetAndDerivedStatsUpdateBeforeTheNextAction(string keys)
    {
        var bard = Ally(CompanionId.Melodia, true);
        Assert.Equal(961, bard.MaxHP);
        Fill(49);
        var receipt = await Show(bard, Belt(), keys);
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Equal("Leather Belt", owner.Inventory.Last().Name);
        Assert.Contains("Leather Belt", receipt);
        Assert.Empty(bard.Inventory);
        var inn = (Character)typeof(InnLocation).GetMethod("CreateCompanionCharacterWrapper", Hidden)!
            .Invoke(new InnLocation(), new object[] { system.GetCompanion(CompanionId.Melodia)! })!;
        foreach (var sheet in new[] { bard, Rebuild(), inn })
        {
            Assert.Equal(Belt().Name, sheet.GetEquipment(EquipmentSlot.Waist)?.Name);
            Assert.Equal(957, sheet.MaxHP);
            Assert.Equal(686, sheet.HP);
            Assert.Equal(77, sheet.Defence);
        }
        Assert.Equal(0, bard.Mana);
        owner.Inventory.RemoveAt(0);
        var sleeves = new Item { Name = "Fine Iron Vambraces", Type = ObjType.Arms, Armor = 16, Defence = 2 };
        sleeves.LootEffects.Add(((int)LootGenerator.SpecialEffect.Constitution, 1));
        owner.Inventory.Add(sleeves);
        await Menu(new DungeonLocation(), "DungeonEquipItemToMember", bard, "5", "1", "Q");
        Assert.Equal(960, bard.MaxHP);
        Assert.Equal(79, bard.Defence);
        Assert.Equal(686, bard.HP);
        Assert.Equal(960, Rebuild().MaxHP);
    }

    [Theory]
    [InlineData("en", "<EPN")]
    [InlineData("hu", "<EPN")]
    [InlineData("en", "PY")]
    public async Task FullPackKeepsOldGearAndSuppressesTheSwap(string lang, string keys)
    {
        using var language = Loc.RenderLanguage(lang);
        var bard = Ally(CompanionId.Melodia, true);
        var old = bard.GetEquipment(EquipmentSlot.Waist);
        Fill(50);
        var before = owner.Inventory.ToArray();
        string text = await Show(bard, Belt(), keys);
        Assert.Same(old, bard.GetEquipment(EquipmentSlot.Waist));
        Assert.Same(old, Rebuild().GetEquipment(EquipmentSlot.Waist));
        Assert.Equal(before, owner.Inventory);
        Assert.Empty(bard.Inventory);
        Assert.Equal(961, bard.MaxHP);
        Assert.Contains(Loc.Get("equip.swap_space", 1, 0), Regex.Replace(text, @"\s+", " "));
        Assert.DoesNotContain(Loc.Get("combat.loot_equip_on_companion_option", bard.DisplayName), text);
        Assert.DoesNotContain(Loc.Get("combat.loot_ally_confirm_prompt", bard.DisplayName), text);
    }

    [Fact]
    public async Task RecheckCapacityWhenTheUpgradeIsAccepted()
    {
        var ally = DualWielder();
        Fill(48);
        await Show(ally, Bow(), "PY", before: line => { if (line == 1) Fill(49); });
        Assert.Equal(49, owner.Inventory.Count);
        Assert.True(ally.IsDualWielding);
        Assert.Empty(ally.Inventory);
    }

    [Fact]
    public async Task UnknownOffHandCannotBeOverwritten()
    {
        var ally = DualWielder();
        ally.EquippedItems[EquipmentSlot.OffHand] = int.MaxValue;
        await Show(ally, Bow(), ">EPN");
        Assert.Equal(int.MaxValue, ally.EquippedItems[EquipmentSlot.OffHand]);
        Assert.Equal("First Dagger", ally.GetEquipment(EquipmentSlot.MainHand)?.Name);
        Assert.Empty(owner.Inventory);
    }

    private static (BaseLocation Location, string Method) GearMenu(string route) => route switch
    {
        "Home" => (new HomeLocation(), "EquipItemToCharacter"),
        "Team" => (new TeamCornerLocation(), "EquipItemToCharacter"),
        "Inn" => (new InnLocation(), "CompanionEquipItemToCharacter"),
        "Best" => (new DungeonLocation(), "RunEquipBestGear"),
        _ => (new DungeonLocation(), "DungeonEquipItemToMember")
    };

    [Theory]
    [InlineData("Home")]
    [InlineData("Inn")]
    [InlineData("Dungeon")]
    [InlineData("Team")]
    [InlineData("Best")]
    public async Task ManualSwap_ReplacingEqualBonusesKeepsTheWearersInjuryAndMana(string route)
    {
        var ally = Ally(CompanionId.Mira);
        var old = new Equipment { Name = "Old Sleeves", Slot = EquipmentSlot.Arms, MaxHPBonus = 30, MaxManaBonus = 30 };
        ally.EquippedItems[EquipmentSlot.Arms] = EquipmentDatabase.RegisterDynamic(old);
        ally.RecalculateStats();
        long hp = ally.HP = ally.MaxHP - 2;
        long mana = ally.Mana = ally.MaxMana - 3;
        system.SyncCompanionState(ally);
        var replacement = new Item { Name = "New Sleeves", Type = ObjType.Arms, Armor = 16, HP = 30, Mana = 30 };
        owner.Inventory.Add(replacement);
        var (location, method) = GearMenu(route);
        await Menu(location, method, ally, route == "Best" ? new[] { "Y" } : new[] { "5", "1", "Q" });
        Assert.Equal(replacement.Name, ally.GetEquipment(EquipmentSlot.Arms)?.Name);
        Assert.Equal(old.Name, Assert.Single(owner.Inventory).Name);
        Assert.Equal((hp, mana), (ally.HP, ally.Mana));
        var rebuilt = Rebuild();
        Assert.Equal((hp, mana), (rebuilt.HP, rebuilt.Mana));
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(49, true)]
    public async Task HomePack_TwoHeldItemsNeedTwoFreeSlotsAfterTakingTheBow(int count, bool fits)
    {
        WieldBoth(owner);
        var bow = new Item { Name = "Oak Longbow", Type = ObjType.Weapon, Attack = 44 };
        owner.Inventory.Add(bow);
        Fill(count);
        await HomePack(null, "1", " ");
        Assert.Equal(fits, owner.IsTwoHanding);
        Assert.Equal(!fits, owner.Inventory.Contains(bow));
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Equal(fits ? 2 : 0, owner.Inventory.Count(i => i.Name.StartsWith("Dagger ")));
    }

    [Theory]
    [InlineData(MagicItemType.Fingers, EquipmentSlot.RFinger, true)]
    [InlineData(MagicItemType.Fingers, EquipmentSlot.RFinger, false)]
    [InlineData(MagicItemType.Neck, EquipmentSlot.Neck, true)]
    [InlineData(MagicItemType.Neck, EquipmentSlot.Neck, false)]
    [InlineData(MagicItemType.Waist, EquipmentSlot.Waist, true)]
    [InlineData(MagicItemType.Waist, EquipmentSlot.Waist, false)]
    public async Task HomePack_SameMagicEquipmentFitsInBothMenus(MagicItemType type, EquipmentSlot slot, bool home)
    {
        var item = new Item { Type = ObjType.Magic, MagicType = type, Name = "Silver " + type, HP = 3 };
        owner.Inventory.Add(item);
        bool ring = slot == EquipmentSlot.RFinger;
        if (home) await HomePack(null, ring ? new[] { "1", "R", " " } : new[] { "1", " " });
        else await Electron(null, ring ? new[] { "EQUIP:0", "EQUIP:0:RFinger" } : new[] { "EQUIP:0" });
        Assert.Equal(item.Name, owner.GetEquipment(slot)?.Name);
        Assert.Empty(owner.Inventory);
    }

    [Fact]
    public async Task HomePack_EquipACloakInsteadOfConsumingIt()
    {
        var cloak = new Item { Name = "Rain Cloak", Type = ObjType.Abody, Armor = 6 };
        owner.Inventory.Add(cloak);
        await HomePack(null, "1", " ");
        Assert.Empty(owner.Inventory);
        Assert.Equal(cloak.Name, owner.GetEquipment(EquipmentSlot.Cloak)?.Name);
    }

    [Fact]
    public async Task HomePack_DoNotEquipADifferentItemAtTheSameNumber()
    {
        var cloak = new Item { Name = "Rain Cloak", Type = ObjType.Abody, Armor = 6 };
        var sleeves = new Item { Name = "Old Sleeves", Type = ObjType.Arms, Armor = 5 };
        owner.Inventory.Add(cloak);
        await HomePack(i => { if (i == 0) owner.Inventory[0] = sleeves; }, "1", " ");
        Assert.Same(sleeves, Assert.Single(owner.Inventory));
        Assert.Null(owner.GetEquipment(EquipmentSlot.Cloak));
        Assert.Null(owner.GetEquipment(EquipmentSlot.Arms));
    }

    [Fact]
    public async Task HomePack_TheChosenFingerWinsEvenWhenTheOtherOneIsFree()
    {
        var old = new Equipment { Name = "Ruby Ring", Slot = EquipmentSlot.LFinger, MaxHPBonus = 10 };
        owner.EquippedItems[EquipmentSlot.LFinger] = EquipmentDatabase.RegisterDynamic(old);
        var ring = new Item { Name = "Topaz Ring", Type = ObjType.Fingers, HP = 10 };
        owner.Inventory.Add(ring);
        await HomePack(null, "1", "L", " ");
        Assert.Equal(ring.Name, owner.GetEquipment(EquipmentSlot.LFinger)?.Name);
        Assert.Null(owner.GetEquipment(EquipmentSlot.RFinger));
        Assert.Equal(old.Name, Assert.Single(owner.Inventory).Name);
    }

    [Fact]
    public async Task HomePack_TheFingerPromptDoesNotAuthorizeAnotherItem()
    {
        var ring = new Item { Name = "Moon Ring", Type = ObjType.Fingers, HP = 7 };
        var other = new Item { Name = ring.Name, Type = ring.Type, HP = 2 };
        owner.Inventory.Add(ring);
        await HomePack(i => { if (i == 1) owner.Inventory[0] = other; }, "1", "R", " ");
        Assert.Same(other, Assert.Single(owner.Inventory));
        Assert.Null(owner.GetEquipment(EquipmentSlot.RFinger));
        Assert.Null(owner.GetEquipment(EquipmentSlot.LFinger));
    }

    private async Task HomePack(Action<int>? before, params string[] lines)
    {
        var location = new HomeLocation();
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(lines, before), output);
        typeof(BaseLocation).GetField("currentPlayer", Hidden)!.SetValue(location, owner);
        typeof(BaseLocation).GetField("terminal", Hidden)!.SetValue(location, term);
        await (Task)typeof(HomeLocation).GetMethod("EquipItemFromInventory", Hidden)!.Invoke(location, null)!;
    }

    [Fact]
    public async Task OnlyTheFinalMaximumCanClampHealthAndMana()
    {
        var ally = Ally(CompanionId.Mira);
        var old = new Equipment { Name = "Old Ring", Slot = EquipmentSlot.LFinger, MaxHPBonus = 30, MaxManaBonus = 30 };
        ally.EquippedItems[EquipmentSlot.LFinger] = EquipmentDatabase.RegisterDynamic(old);
        ally.EquippedItems[EquipmentSlot.RFinger] = EquipmentDatabase.RegisterDynamic(new Equipment { Name = "Other Ring", Slot = EquipmentSlot.LFinger });
        ally.RecalculateStats();
        long hp = ally.HP = ally.MaxHP - 2;
        long mana = ally.Mana = ally.MaxMana - 2;
        var ring = new Item { Name = "New Ring", Type = ObjType.Fingers, HP = 32, Mana = 23 };
        await Show(ally, ring, ">ELPN");
        Assert.Equal("Old Ring", Assert.Single(owner.Inventory).Name);
        Assert.Equal(hp, ally.HP);
        Assert.True(ally.MaxMana < mana);
        Assert.Equal(ally.MaxMana, ally.Mana);
    }

    [Fact]
    public async Task TransferAfterRefusalGoesToTheSelectedBagExactlyOnce()
    {
        var ally = Ally(CompanionId.Melodia, true);
        var drop = Belt();
        Fill(50);
        await Show(ally, drop, "<ETPN");
        Assert.Same(drop, Assert.Single(Rebuild().Inventory));
        Assert.Equal("Leather Belt", ally.GetEquipment(EquipmentSlot.Waist)?.Name);
        Assert.DoesNotContain(drop, owner.Inventory);
    }

    [Fact]
    public async Task EmptySlotFitsAtCapacityAndRefreshesManaAndHealth()
    {
        var ally = Ally(CompanionId.Mira);
        Fill(50);
        var necklace = new Item { Name = "Silver Chain", Type = ObjType.Neck };
        necklace.LootEffects.Add(((int)LootGenerator.SpecialEffect.Intelligence, 6));
        necklace.LootEffects.Add(((int)LootGenerator.SpecialEffect.Constitution, 1));
        long maxHP = ally.MaxHP, maxMana = ally.MaxMana;
        await Show(ally, necklace, ">EPN");
        Assert.True(ally.MaxHP > maxHP);
        Assert.True(ally.MaxMana > maxMana);
        Assert.Equal(686, ally.HP);
        Assert.Equal(58, ally.Mana);
        Assert.Equal(Rebuild().MaxMana, ally.MaxMana);
        Assert.Equal(50, owner.Inventory.Count);
    }

    private Character DualWielder(bool bound = false)
    {
        var ally = Ally(CompanionId.Lyris);
        var first = Equipment.CreateWeapon(0, "First Dagger", WeaponHandedness.OneHanded, WeaponType.Dagger, 3, 10);
        var second = Equipment.CreateWeapon(0, "Second Dagger", WeaponHandedness.OneHanded, WeaponType.Dagger, 4, 10);
        second.IsCursed = bound;
        ally.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(first);
        ally.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(second);
        ally.RecalculateStats();
        system.SyncCompanionEquipment(ally);
        return ally;
    }

    private static Item Bow() => new() { Name = "Short Bow", Type = ObjType.Weapon, Attack = 44, Value = 500 };

    [Theory]
    [InlineData(48, ">EPN", false)]
    [InlineData(49, ">EPN", false)]
    [InlineData(50, ">EPN", false)]
    [InlineData(48, "PY", false)]
    [InlineData(49, "PY", false)]
    [InlineData(48, ">EPN", true)]
    public async Task BothHandsReturnTogetherOrNeitherDoes(int used, string keys, bool bound)
    {
        var ally = DualWielder(bound);
        Fill(used);
        await Show(ally, Bow(), keys);
        bool equipped = used == 48 && !bound;
        Assert.Equal(equipped, Rebuild().IsTwoHanding);
        Assert.Equal(!equipped, ally.IsDualWielding);
        Assert.Equal(equipped ? new[] { "First Dagger", "Second Dagger" } : Array.Empty<string>(),
            owner.Inventory.Skip(used).Select(i => i.Name));
        Assert.Empty(ally.Inventory);
    }

    [Theory]
    [InlineData(48)]
    [InlineData(49)]
    public async Task FollowerPassReturnsBothPiecesToTheCompanionOwner(int count)
    {
        var ally = DualWielder();
        var follower = TeamCornerRig.Hero("Follower");
        follower.RemoteTerminal = new TerminalEmulator(Stream.Null, Stream.Null);
        follower.CombatInputChannel = Channel.CreateBounded<string>(1);
        Fill(count);
        await Show(ally, Bow(), "Y", follower);
        Assert.Equal(count == 48, ally.IsTwoHanding);
        Assert.Equal(count == 48 ? 50 : count, owner.Inventory.Count);
        Assert.Empty(follower.Inventory);
        Assert.Empty(ally.Inventory);
    }

    [Fact]
    public async Task DeclinedSuggestionLeavesGearAndBagsUntouched()
    {
        var ally = DualWielder();
        var old = ally.EquippedItems.ToArray();
        await Show(ally, Bow(), ">PN");
        Assert.Equal(old, ally.EquippedItems.ToArray());
        Assert.Empty(owner.Inventory);
        Assert.Empty(ally.Inventory);
    }

    [Theory]
    [InlineData("Dungeon", 50)]
    [InlineData("Home", 50)]
    [InlineData("Inn", 50)]
    [InlineData("Team", 50)]
    [InlineData("Best", 50)]
    [InlineData("Dungeon", 49)]
    [InlineData("Best", 49)]
    public async Task PackSourceFreesOnlyOneSlotBeforeGivingABow(string route, int count)
    {
        var ally = DualWielder();
        var item = Bow();
        owner.Inventory.Add(item);
        Fill(count);
        var (location, method) = GearMenu(route);
        await Menu(location, method, ally, route == "Best" ? new[] { "Y" } : new[] { "1", "1", "Q" });
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Equal(count == 49, ally.IsTwoHanding);
        Assert.Equal(count == 50, owner.Inventory.Contains(item));
        Assert.Equal(count == 50, writes.Count == 0);
        Assert.Empty(ally.Inventory);
    }

    [Fact]
    public async Task BoundDestinationLeavesTheSourceOnTheOwner()
    {
        var ally = DualWielder(bound: true);
        var bow = CombatEngine.ConvertLootItemToEquipment(Bow());
        owner.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(bow);
        await Menu(new DungeonLocation(), "DungeonEquipItemToMember", ally, "1", "1", "Q");
        Assert.Same(bow, owner.GetEquipment(EquipmentSlot.MainHand));
        Assert.True(ally.IsDualWielding);
        Assert.Empty(owner.Inventory);
        Assert.Empty(writes);
    }

    [Fact]
    public async Task TakingOffGearRecomputesTheBrokenSetAndPersistsTheRemoval()
    {
        var bard = Ally(CompanionId.Melodia, true);
        await Menu(new DungeonLocation(), "DungeonUnequipItemFromMember", bard, "1");
        Assert.Single(owner.Inventory);
        Assert.Equal(951, bard.MaxHP);
        Assert.Equal(686, bard.HP);
        Assert.Equal(bard.MaxHP, Rebuild().MaxHP);
        Assert.Single(Rebuild().EquippedItems);
    }

    [Fact]
    public async Task ShieldNeedsSpaceForATwoHanderEvenWithTheOffHandEmpty()
    {
        var ally = Ally(CompanionId.Aldric);
        var weapon = Equipment.CreateWeapon(0, "Greatsword", WeaponHandedness.TwoHanded, WeaponType.Greatsword, 10, 1);
        ally.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(weapon);
        var shield = new Item { Name = "Wooden Shield", Type = ObjType.Shield, ShieldBonus = 8 };
        Fill(50);
        await Show(ally, shield, ">EPN");
        Assert.True(ally.IsTwoHanding);
        Assert.Null(ally.GetEquipment(EquipmentSlot.OffHand));
        owner.Inventory.RemoveAt(0);
        await Show(ally, shield, ">EPN");
        Assert.Equal(weapon.Name, owner.Inventory.Last().Name);
        Assert.Null(ally.GetEquipment(EquipmentSlot.MainHand));
        Assert.Equal(shield.Name, ally.GetEquipment(EquipmentSlot.OffHand)?.Name);
    }

    [Theory]
    [InlineData("M", true)]
    [InlineData("0", false)]
    public async Task EmptyOffHandCanTakeShiftedWeaponAndCancelCannotOverfill(string slot, bool equip)
    {
        var ally = Ally(CompanionId.Vex);
        var old = Equipment.CreateWeapon(0, "Old Dagger", WeaponHandedness.OneHanded, WeaponType.Dagger, 10, 1);
        ally.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(old);
        Fill(50);
        await Show(ally, new Item { Name = "Dagger", Type = ObjType.Weapon, Attack = 6 }, ">E" + slot + "PN");
        Assert.Equal(equip, ally.IsDualWielding);
        Assert.Same(old, ally.GetEquipment(equip ? EquipmentSlot.OffHand : EquipmentSlot.MainHand));
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Empty(ally.Inventory);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task RestrictionNamesTheWearerAndSourceSlotStillBelongsToPlayer(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var scout = Ally(CompanionId.Lyris);
        var helm = new Equipment { Name = "Iron Helm of the Sentinel", Slot = EquipmentSlot.Head, WeightClass = ArmorWeightClass.Heavy };
        owner.EquippedItems[EquipmentSlot.Head] = EquipmentDatabase.RegisterDynamic(helm);
        string view = await Menu(new DungeonLocation(), "DungeonEquipItemToMember", scout, "3", "0", "Q");
        string refusal = Loc.Get("equip.companion_weight", scout.DisplayName, Loc.Get("equip.weight.heavy"));
        string flat = Regex.Replace(view, @"\s+", " ");
        Assert.Contains(refusal, flat);
        Assert.Contains(Loc.Get("base.your_slot", EquipmentSlot.Head.GetDisplayName()), flat);
        Assert.DoesNotContain(Loc.Get("ui.cannot_wear_weight", ArmorWeightClass.Heavy), flat);
        Assert.Same(helm, owner.GetEquipment(EquipmentSlot.Head));
        var tank = Ally(CompanionId.Aldric);
        Assert.True(helm.CanEquip(tank, out _));
        Assert.DoesNotContain(refusal, await Menu(new DungeonLocation(), "DungeonEquipItemToMember", tank, "3", "0", "Q"));
        Assert.All(view.Split('\n').Where(line => line.Contains(scout.DisplayName)), row => Assert.True(row.Length <= 79, row));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void AbilityWarningNamesBardAndUsesLocalizedWeaponTypes(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        var bard = Ally(CompanionId.Melodia);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(Stream.Null, output);
        CombatEngine.ShowEquipmentComparison(term, new Item { Name = "Longsword", Type = ObjType.Weapon, Attack = 5 }, bard);
        var text = Plain(term, output);
        Assert.Contains(Loc.Get("combat.loot_ability_req_warning", bard.DisplayName, BaseLocation.WeaponTypeLabel(WeaponType.Instrument)), text);
        Assert.Contains(Loc.Get("combat.loot_ability_req_block", BaseLocation.WeaponTypeLabel(WeaponType.Sword)), text);
        Assert.DoesNotContain("your main hand", text);
        Assert.All(text.Split('\n'), row => Assert.True(row.Length <= 79, row));
    }

    private static void WieldBoth(Character who)
    {
        foreach (var slot in new[] { EquipmentSlot.MainHand, EquipmentSlot.OffHand })
        {
            var weapon = Equipment.CreateWeapon(0, $"Dagger {slot}", WeaponHandedness.OneHanded, WeaponType.Dagger, 4, 10);
            who.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(weapon);
        }
    }

    [Theory]
    [InlineData(false, 49, false)]
    [InlineData(true, 49, false)]
    [InlineData(false, 48, true)]
    [InlineData(true, 48, true)]
    [InlineData(false, 48, false)]
    [InlineData(true, 48, false)]
    public async Task PickerCapacity_ChecksTheWearersOwnPackAgainAtCommit(bool grouped, int count, bool late)
    {
        var ally = TeamCornerRig.Hero("Scout");
        ally.RemoteTerminal = new TerminalEmulator(Stream.Null, Stream.Null);
        var wearer = grouped ? ally : owner;
        WieldBoth(wearer);
        while (wearer.Inventory.Count < count) wearer.Inventory.Add(new Item { Name = "Filler" });
        var output = await Show(ally, Bow(), grouped ? ">ETP" : "ETP", before: i =>
        {
            if (late && i == (grouped ? 1 : 0)) wearer.Inventory.Add(new Item { Name = "Last" });
        });
        bool equipped = count == 48 && !late;
        Assert.Equal(equipped, wearer.IsTwoHanding);
        Assert.Equal(!equipped, wearer.IsDualWielding);
        Assert.Equal(50, wearer.Inventory.Count);
        Assert.Empty((grouped ? owner : ally).Inventory);
        if (!equipped)
        {
            Assert.Equal("Short Bow", wearer.Inventory.Last().Name);
            if (!grouped && !late) Assert.DoesNotContain(Loc.Get("combat.loot_equip_option"), output);
            Assert.Contains(Loc.Get("equip.swap_space", 2, 1), Regex.Replace(output, @"\s+", " "));
        }
        else Assert.Equal(2, wearer.Inventory.Count(i => i.Name.StartsWith("Dagger ")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PickerCapacity_AFullPackAllowsAShiftButNoDisplacedShield(bool shield)
    {
        var ally = Ally(CompanionId.Lyris);
        var held = Equipment.CreateWeapon(0, "Held Dagger", WeaponHandedness.OneHanded, WeaponType.Dagger, 5, 10);
        owner.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(held);
        if (shield)
            owner.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(new Equipment
                { Name = "Oak Shield", Slot = EquipmentSlot.OffHand, Handedness = WeaponHandedness.OffHandOnly,
                    WeaponType = WeaponType.Shield, ShieldBonus = 6 });
        Fill(50);
        var drop = new Item { Name = "Fresh Dagger", Type = ObjType.Weapon, Attack = 7 };
        await Show(ally, drop, "EMPN");
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Equal(shield ? held.Name : drop.Name, owner.GetEquipment(EquipmentSlot.MainHand)?.Name);
        Assert.Equal(shield ? "Oak Shield" : held.Name, owner.GetEquipment(EquipmentSlot.OffHand)?.Name);
    }

    [Fact]
    public async Task FullPackCancel_KeepsSelectedRecipientForTheNextChoice()
    {
        var ally = Ally(CompanionId.Lyris);
        Fill(50);
        var item = new Item { Type = ObjType.Weapon, Name = "Iron Dagger", Attack = 5 };
        await Show(ally, item, ">E0TPN");
        Assert.Same(item, Assert.Single(ally.Inventory));
        Assert.Null(ally.GetEquipment(EquipmentSlot.MainHand));
        Assert.DoesNotContain(item, owner.Inventory);
    }

    private async Task<string> Pack(string method, string reply, Action<int>? before, params object[] args)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { reply }, before), output);
        var inventory = new InventorySystem(term, owner);
        await (Task)typeof(InventorySystem).GetMethod(method, Hidden)!.Invoke(inventory, args)!;
        return Plain(term, output);
    }

    [Theory]
    [InlineData(50, "Y", false)]
    [InlineData(49, "Y", true)]
    [InlineData(49, "Y", false)]
    [InlineData(49, "N", false)]
    public async Task PackCapacity_CreditsOneConfirmedSourceAndRechecksAfterInput(int count, string reply, bool late)
    {
        WieldBoth(owner);
        var bow = Bow();
        owner.Inventory.Add(bow);
        Fill(count);
        var text = await Pack("EquipFromBackpack", reply, _ => { if (late) Fill(50); }, 0, EquipmentSlot.MainHand);
        bool equipped = count == 49 && reply == "Y" && !late;
        Assert.Equal(equipped, owner.IsTwoHanding);
        Assert.Equal(!equipped, owner.Inventory.Contains(bow));
        Assert.Equal(!equipped, owner.IsDualWielding);
        Assert.Equal(reply == "Y" ? 50 : count, owner.Inventory.Count);
        if (!equipped && reply == "Y") Assert.Contains(Loc.Get("equip.swap_space", 2, 1), text);
    }

    [Theory]
    [InlineData(false, 50)]
    [InlineData(true, 50)]
    [InlineData(true, 49)]
    public async Task RemoveCapacity_StopsBeforeRemovingAnotherHeldPiece(bool all, int count)
    {
        WieldBoth(owner);
        Fill(count);
        string text = all ? await Pack("UnequipAll", "", null)
            : await Pack("HandleUnequipItem", "", null, EquipmentSlot.OffHand);
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Equal(2 - (50 - count), owner.EquippedItems.Values.Count(id => id > 0));
        Assert.Equal(50 - count, owner.Inventory.Count(i => i.Name.StartsWith("Dagger ")));
        Assert.Contains(Loc.Get("party_inv.player_inventory_full"), text);
    }

    [Theory]
    [InlineData("E")]
    [InlineData("T")]
    public async Task TemporaryBodyguard_CannotReceiveAnItemItsRosterWillLose(string choice)
    {
        owner.King = true;
        owner.RoyalMercenaries.Add(new RoyalMercenary
            { Name = "Watchman", Class = CharacterClass.Warrior, Level = 60, HP = 200, MaxHP = 200 });
        var dungeon = new DungeonLocation();
        typeof(DungeonLocation).GetMethod("AddRoyalMercenariesToParty", Hidden)!.Invoke(dungeon,
            new object[] { owner, new TerminalEmulator(Stream.Null, Stream.Null) });
        var guard = Assert.Single(dungeon.teammates);
        Assert.True(guard.IsMercenary);
        var item = Belt();
        await Show(guard, item, ">" + choice + "P");
        Assert.Empty(guard.Inventory);
        Assert.Null(guard.GetEquipment(EquipmentSlot.Waist));
        if (choice == "E") Assert.Equal(item.Name, owner.GetEquipment(EquipmentSlot.Waist)?.Name);
        else Assert.Same(item, Assert.Single(owner.Inventory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UncommittedPackSwap_DoesNotAllocateAnEquipmentId(bool missing)
    {
        WieldBoth(owner);
        var bow = Bow();
        if (!missing) owner.Inventory.Add(bow);
        Fill(missing ? 1 : 50);
        var preview = InventorySystem.PreviewEquipment(bow);
        Assert.False(InventorySystem.TryEquipFromPack(owner, bow, preview, EquipmentSlot.MainHand, out string message));
        Assert.Equal(missing ? Loc.Get("inventory.invalid_item") : Loc.Get("equip.swap_space", 2, 1), message);
        Assert.Equal(0, preview.Id);
        Assert.True(owner.IsDualWielding);
    }

    [Theory]
    [InlineData(">E")]
    [InlineData(">T")]
    [InlineData("PY")]
    public async Task TemporaryBeast_CannotReceiveDropsOrSuggestedUpgrades(string keys)
    {
        var wolf = UsurperRemake.Data.BeastData.BuildCombatWrapper(
            UsurperRemake.Data.BeastData.GetById("dire_wolf")!, 60, "Wolf");
        var item = Belt();
        await Show(wolf, item, keys + "P");
        Assert.Empty(wolf.Inventory);
        Assert.Null(wolf.GetEquipment(EquipmentSlot.Waist));
        if (keys == ">E") Assert.Equal(item.Name, owner.GetEquipment(EquipmentSlot.Waist)?.Name);
        else if (keys == ">T") Assert.Same(item, Assert.Single(owner.Inventory));
        else Assert.Empty(owner.Inventory);
    }

    [Fact]
    public async Task PackCapacity_OneForOneSwapFitsInAFullBag()
    {
        WieldBoth(owner);
        owner.Inventory.Add(new Item { Type = ObjType.Shield, Name = "Wooden Shield", ShieldBonus = 4 });
        Fill(50);
        await Pack("EquipFromBackpack", "Y", null, 0, EquipmentSlot.OffHand);
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Equal("Dagger OffHand", owner.Inventory.Last().Name);
        Assert.Equal("Dagger MainHand", owner.GetEquipment(EquipmentSlot.MainHand)?.Name);
        Assert.Equal("Wooden Shield", owner.GetEquipment(EquipmentSlot.OffHand)?.Name);
    }

    [Fact]
    public async Task ElectronCapacity_UnresolvedWornIdSurvivesRemoval()
    {
        owner.EquippedItems[EquipmentSlot.OffHand] = int.MaxValue;
        await Electron(null, "UNEQUIP:OffHand");
        Assert.Equal(int.MaxValue, owner.EquippedItems[EquipmentSlot.OffHand]);
        Assert.Empty(owner.Inventory);
    }

    private async Task Electron(Action<int>? before, params string[] lines)
    {
        var term = new TerminalEmulator(new LineStream(lines.Append("Q"), before), Stream.Null);
        var inventory = new InventorySystem(term, owner);
        await (Task)typeof(InventorySystem).GetMethod("RunElectronInventory", Hidden)!.Invoke(inventory, null)!;
    }

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task ElectronCapacity_BothHandsMoveTogetherAndTheFullPackBlocksRemoval(int count)
    {
        WieldBoth(owner);
        var bow = Bow();
        owner.Inventory.Add(bow);
        Fill(count);
        await Electron(null, "EQUIP:0", "UNEQUIP:MainHand");
        Assert.Equal(50, owner.Inventory.Count);
        Assert.Equal(count == 50, owner.Inventory.Contains(bow));
        Assert.Equal(count == 49, owner.IsTwoHanding);
        Assert.Equal(count == 50, owner.IsDualWielding);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ElectronCapacity_AnOffHandChoiceCannotEquipAChangedRow(bool changed)
    {
        var item = new Item { Name = "Iron Dagger", Type = ObjType.Weapon, Attack = 5 };
        owner.Inventory.Add(item);
        owner.Inventory.Add(new Item { Name = "Next Dagger", Type = ObjType.Weapon, Attack = 7 });
        Fill(50);
        await Electron(i => { if (changed && i == 1) owner.Inventory.Remove(item); }, "EQUIP:0", "EQUIP:0:OffHand");
        Assert.Equal(49, owner.Inventory.Count);
        Assert.Equal("Next Dagger", owner.Inventory[0].Name);
        Assert.Null(owner.GetEquipment(EquipmentSlot.MainHand));
        Assert.Equal(changed ? null : item.Name, owner.GetEquipment(EquipmentSlot.OffHand)?.Name);
        if (!changed)
        {
            await Electron(null, "UNEQUIP:OffHand");
            Assert.Null(owner.GetEquipment(EquipmentSlot.OffHand));
            Assert.Equal(item.Name, owner.Inventory.Last().Name);
        }
    }
}
