using System.Reflection;
using System.Text;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class FollowerSlots1318Tests : IDisposable
{
    private readonly string language = GameConfig.Language;
    private readonly bool pacing = Pacing.Disabled;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly Character follower = new()
    {
        Name1 = "Ally", Name2 = "Ally", Level = 30, Class = CharacterClass.Paladin,
        AI = CharacterAI.Human, HP = 1250, MaxHP = 1250
    };

    public FollowerSlots1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
        GameConfig.ScreenReaderMode = true;
    }

    public void Dispose()
    {
        GameConfig.Language = language;
        Pacing.Disabled = pacing;
        GameConfig.ScreenReaderMode = reader;
    }

    private int Wear(EquipmentSlot slot, string name, bool bound = false)
    {
        var gear = new Equipment { Slot = slot, Name = name, ArmorClass = 18, MagicResistance = 4, IsCursed = bound };
        return follower.EquippedItems[slot] = EquipmentDatabase.RegisterDynamic(gear);
    }

    private async Task<string> Inventory(string[] keys, Action<int>? atPrompt = null)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(keys, atPrompt), output);
        var menu = typeof(DungeonLocation).GetMethod("ShowFollowerInventory", BindingFlags.Static | BindingFlags.NonPublic)!;
        await (Task)menu.Invoke(null, new object[] { follower, term })!;
        term.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
    }

    [Theory]
    [InlineData(EquipmentSlot.Face, "ui.face", ObjType.Face)]
    [InlineData(EquipmentSlot.Neck2, "ui.neck_2", ObjType.Neck)]
    public async Task SingleItem_CancelThenUnequipKeepsTheKindAndStats(EquipmentSlot slot, string key, ObjType kind)
    {
        int id = Wear(slot, "Pale Guard");
        string text = await Inventory(new[] { "U", "", "U", "1", "" }, i =>
        {
            if (i != 2) return;
            follower.EquippedItems[slot].Should().Be(id);
            follower.Inventory.Should().BeEmpty();
        });
        text.Should().Contain("1. " + Loc.Get(key) + ": Pale Guard").And.Contain(Loc.Get("dungeon.follower_unequipped", "Pale Guard"));
        follower.GetEquipment(slot).Should().BeNull();
        var bag = follower.Inventory.Should().ContainSingle().Which;
        bag.Type.Should().Be(kind);
        bag.Armor.Should().Be(18);
        InventorySystem.PreviewEquipment(bag).MagicResistance.Should().Be(4);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task FullSet_ShowsEachItemOncePerListAndKeepsBothRings(string lang)
    {
        GameConfig.Language = lang;
        foreach (var slot in Enum.GetValues<EquipmentSlot>().Where(s => s != EquipmentSlot.None))
            Wear(slot, $"Sample{(int)slot:D2}");
        var before = new Dictionary<EquipmentSlot, int>(follower.EquippedItems);
        string text = await Inventory(new[] { "U", "14", "" });
        var menu = text.Split(Loc.Get("dungeon.follower_unequip_prompt"))[0];
        foreach (var slot in before.Keys)
            menu.Split($"Sample{(int)slot:D2}").Should().HaveCount(3, "each item has one row in each list");
        menu.Should().Contain("14. " + Loc.Get("ui.face") + ": Sample10");
        menu.Replace("  > ", "\n").Split('\n').Should().OnlyContain(r => TextWidth.Width(r) <= 79);
        before.Remove(EquipmentSlot.Face);
        follower.EquippedItems.Should().BeEquivalentTo(before);
        follower.Inventory.Should().ContainSingle(i => i.Name == "Sample10");
    }

    [Fact]
    public async Task CursedFaceGear_CannotBeRemoved()
    {
        int id = Wear(EquipmentSlot.Face, "Bound Mask", bound: true);
        var text = await Inventory(new[] { "U", "1", "" });
        text.Should().Contain(Loc.Get("dungeon.follower_cannot_unequip"));
        follower.EquippedItems[EquipmentSlot.Face].Should().Be(id);
        follower.Inventory.Should().BeEmpty();
    }

    [Fact]
    public async Task ReplacedWhileChoosing_DoesNotRemoveTheNewMask()
    {
        Wear(EquipmentSlot.Face, "First Mask");
        string text = await Inventory(new[] { "U", "1", "" }, i =>
        {
            if (i == 1) Wear(EquipmentSlot.Face, "New Mask");
        });
        text.Should().Contain(Loc.Get("inventory.invalid_item"));
        follower.GetEquipment(EquipmentSlot.Face)!.Name.Should().Be("New Mask");
        follower.Inventory.Should().BeEmpty();
    }

    private void Fill(int space)
    {
        while (follower.Inventory.Count < GameConfig.MaxInventoryItems - space)
            follower.Inventory.Add(new Item { Name = "Filler" });
    }

    [Fact]
    public async Task FullPack_RejectsUnequipEvenWhenItFillsWhileChoosing()
    {
        int mask = Wear(EquipmentSlot.Face, "Follower Guard");
        Fill(1);
        var text = await Inventory(new[] { "U", "1", "" }, i =>
        {
            if (i == 1) follower.Inventory.Add(new Item { Name = "New Drop" });
        });
        text.Should().Contain(Loc.Get("party_inv.player_inventory_full"));
        follower.EquippedItems[EquipmentSlot.Face].Should().Be(mask);
        follower.Inventory.Should().HaveCount(GameConfig.MaxInventoryItems);
        follower.Inventory.Last().Name.Should().Be("New Drop");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoHands_ThePackItemFreesOnePlaceForTheTwoDisplacedPieces(bool room)
    {
        var first = Wear(EquipmentSlot.MainHand, "Follower Blade");
        var second = Wear(EquipmentSlot.OffHand, "Follower Shield");
        var bow = new Item { Type = ObjType.Weapon, Name = "Follower Longbow", Family = "Bow", Attack = 19 };
        follower.Inventory.Add(bow);
        Fill(room ? 1 : 0);
        var text = await Inventory(new[] { "1", "" });
        follower.Inventory.Should().HaveCount(GameConfig.MaxInventoryItems);
        if (room)
        {
            follower.GetEquipment(EquipmentSlot.MainHand)!.WeaponType.Should().Be(WeaponType.Bow);
            follower.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
            follower.Inventory.Should().NotContain(bow);
            follower.Inventory.Should().ContainSingle(item => item.Name == "Follower Blade");
            follower.Inventory.Should().ContainSingle(item => item.Name == "Follower Shield");
        }
        else
        {
            text.Should().Contain(Loc.Get("equip.swap_space", 2, 1));
            follower.EquippedItems[EquipmentSlot.MainHand].Should().Be(first);
            follower.EquippedItems[EquipmentSlot.OffHand].Should().Be(second);
            follower.Inventory[0].Should().BeSameAs(bow);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ListedItem_TheNumberFollowsTheActualObjectOrAsksAgain(bool removed)
    {
        var chosen = new Item { Name = "Follower Veil", Type = ObjType.Face, Armor = 17 };
        var different = new Item { Name = "Follower Veil", Type = ObjType.Face, Armor = 2 };
        follower.Inventory.Add(chosen);
        var text = await Inventory(new[] { "1", "" }, i =>
        {
            if (i != 0) return;
            if (removed) follower.Inventory.Remove(chosen);
            follower.Inventory.Insert(0, different);
        });
        follower.Inventory.Should().ContainSingle().Which.Should().BeSameAs(different);
        if (removed)
        {
            follower.GetEquipment(EquipmentSlot.Face).Should().BeNull();
            text.Should().Contain(Loc.Get("inventory.invalid_item"));
        }
        else follower.GetEquipment(EquipmentSlot.Face)!.ArmorClass.Should().Be(17);
    }

    [Fact]
    public async Task SameName_MaskRoundTripRetainsRolledStatsAndAnUnrelatedTwin()
    {
        int mask = Wear(EquipmentSlot.Face, "Follower Twin Veil");
        var twin = new Item { Name = "Follower Twin Veil", Type = ObjType.Face, Armor = 6, IsCursed = false };
        follower.Inventory.Add(twin);
        Fill(0);
        await Inventory(new[] { "1", "" });
        var now = follower.GetEquipment(EquipmentSlot.Face)!;
        now.Id.Should().NotBe(mask);
        now.ArmorClass.Should().Be(6);
        follower.Inventory.Should().HaveCount(GameConfig.MaxInventoryItems);
        var former = follower.Inventory.Last();
        former.Armor.Should().Be(18);
        former.Type.Should().Be(ObjType.Face);
        InventorySystem.PreviewEquipment(former).MagicResistance.Should().Be(4);
        await Inventory(new[] { GameConfig.MaxInventoryItems.ToString(), "" });
        now = follower.GetEquipment(EquipmentSlot.Face)!;
        now.ArmorClass.Should().Be(18);
        now.MagicResistance.Should().Be(4);
        follower.Inventory.Last().Armor.Should().Be(6);
    }
}
