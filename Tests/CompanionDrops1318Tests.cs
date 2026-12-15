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
public sealed class CompanionDrops1318Tests : IDisposable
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
        var (location, method) = route switch
        {
            "Home" => ((BaseLocation)new HomeLocation(), "EquipItemToCharacter"),
            "Team" => (new TeamCornerLocation(), "EquipItemToCharacter"),
            "Inn" => (new InnLocation(), "CompanionEquipItemToCharacter"),
            "Best" => (new DungeonLocation(), "RunEquipBestGear"),
            _ => (new DungeonLocation(), "DungeonEquipItemToMember")
        };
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
}
