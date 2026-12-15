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
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly Character follower = new()
    {
        Name1 = "Ally", Name2 = "Ally", Level = 30, Class = CharacterClass.Paladin,
        AI = CharacterAI.Human, HP = 1250, MaxHP = 1250
    };

    public FollowerSlots1318Tests()
    {
        GameConfig.Language = "en";
        GameConfig.ScreenReaderMode = true;
    }

    public void Dispose()
    {
        GameConfig.Language = language;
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
}
