using System.Text;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class SlotPaging1318Tests : IDisposable
{
    private readonly string language = GameConfig.Language;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly MemoryStream output = new();
    private readonly Character owner = new()
    {
        Name1 = "Hero", Name2 = "Hero", Level = 30, Class = CharacterClass.Barbarian,
        AI = CharacterAI.Human, HP = 1500, MaxHP = 1500, Strength = 180
    };

    public SlotPaging1318Tests()
    {
        GameConfig.Language = "en";
        GameConfig.ScreenReaderMode = true;
    }

    public void Dispose()
    {
        GameConfig.Language = language;
        GameConfig.ScreenReaderMode = reader;
        output.Dispose();
    }

    private Task Menu(Stream keys) => new InventorySystem(new TerminalEmulator(keys, output), owner).ShowInventory();
    private string Text => UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");

    // Hold the next line at a page boundary. A detached page handler used to
    // let the parent print its own prompt and queue a second read here.
    private sealed class PauseAtPage(string before, string after) : MemoryStream
    {
        private int reads;
        public readonly TaskCompletionSource Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            switch (reads++)
            {
                case 0: return Encoding.UTF8.GetBytes(before, buffer.Span);
                case 1:
                    Waiting.TrySetResult();
                    await Resume.Task.WaitAsync(token);
                    return Encoding.UTF8.GetBytes(after, buffer.Span);
                default: return 0;
            }
        }
    }

    private void Pack()
    {
        for (int i = 1; i <= 24; ++i)
            owner.Inventory.Add(new Item
            {
                Name = i == 16 ? "Marker Axe" : i == 24 ? "Marker Greatsword" : $"Spare {i}",
                Type = i <= 8 ? ObjType.Head : ObjType.Weapon, Attack = i, Value = i == 24 ? 37500 : 10200
            });
    }

    [Theory]
    [InlineData(">\n>\n", "Y")]
    [InlineData(".\n,\n.\n", "N")]
    public async Task PagedB16_ShowsAndActsOnTheSword(string turns, string confirm)
    {
        Pack();
        owner.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(new Equipment
        {
            Name = "Old Sword", Slot = EquipmentSlot.MainHand, Handedness = WeaponHandedness.OneHanded, WeaponPower = 5
        });
        using var input = new PauseAtPage("1\n" + turns, $"b16\ne\n{confirm}\nq\n");
        var menu = Menu(input);
        await input.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var page = Text;
        input.Resume.SetResult();
        await menu;
        page.Should().Contain("[B16] Marker Greatsword");
        page.Split(Loc.Get("inventory.prompt")).Length.Should().Be(2);
        var detail = Text[page.Length..].Split(Loc.Get("inventory.equip_confirm"))[0];
        detail.Should().Contain("Marker Greatsword").And.Contain("37,500").And.NotContain("Marker Axe");
        Text.Should().Contain(Loc.Get("inventory.equip_confirm"));
        owner.GetEquipment(EquipmentSlot.MainHand)!.Name.Should().Be(confirm == "Y" ? "Marker Greatsword" : "Old Sword");
        owner.Inventory[15].Name.Should().Be("Marker Axe");
        owner.Inventory.Should().HaveCount(24);
    }

    [Theory]
    [InlineData(">\n", 2)]
    [InlineData(">\n<\n", 1)]
    [InlineData(".\n,\n", 1)]
    public async Task OffHand_PagesWaitForTheNextSlotAnswer(string turns, int page)
    {
        for (int n = 1; n <= 18; ++n)
            owner.Inventory.Add(new Item { Name = $"Targe {n}", Type = ObjType.Shield, ShieldBonus = n });
        using var input = new PauseAtPage("2\n" + turns, "B18\nQ\nQ\n");
        var menu = Menu(input);
        await input.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiting = Text;
        input.Resume.SetResult();
        await menu;
        waiting.Split(Loc.Get("inventory.prompt")).Length.Should().Be(2);
        waiting.Split(Loc.Get("inventory.backpack")).Last().Should().StartWith($" ({page}/2)");
        Text[waiting.Length..].Split(Loc.Get("inventory.prompt"))[0].Should().Contain("Targe 18");
        owner.GetEquipment(EquipmentSlot.OffHand).Should().BeNull();
    }

    [Fact]
    public async Task ReturningToBackpack_RestoresItsOwnNumberingAndPage()
    {
        Pack();
        await Menu(new LineStream(new[] { ">", "1", ">", "Q", "B16", "Q", "Q" }));
        var item = Text.Split(Loc.Get("inventory.manage_item")).Last().Split(Loc.Get("inventory.equip_item"))[0];
        item.Should().Contain("Marker Axe").And.Contain("10,200").And.NotContain("Marker Greatsword");
        Text.Split(Loc.Get("inventory.prompt"))[2].Should().Contain("[B16] Marker Axe");
    }

    [Fact]
    public async Task LastPageDrop_ClampsBeforeRenderingAndReopeningASlotRebuildsItsList()
    {
        for (int i = 1; i <= 16; i++)
            owner.Inventory.Add(new Item { Name = $"Helm {i}", Type = ObjType.Head });
        await Menu(new LineStream(new[] { "3", "Q", ">", "D", "B16", "3", "Q", "Q" }));
        var after = Text.Split(Loc.Get("inventory.dropped_item", "Helm 16")).Last();
        var firstRender = after.Split(Loc.Get("inventory.prompt"))[0];
        firstRender.Should().Contain("[B1] Helm 1").And.Contain("[B15] Helm 15");
        after.Should().NotContain("Helm 16").And.NotContain("(2/2)");
        owner.Inventory.Should().HaveCount(15);
    }

    [Fact]
    public async Task EmptySlotOrUnrelatedMagic_NeverOpensAnotherSlotsItem()
    {
        owner.Inventory.Add(new Item { Type = ObjType.Magic, MagicType = MagicItemType.Fingers, Name = "Test Ring" });
        await Menu(new LineStream(new[] { "1", "B1", "Q", "R", "B1", "Q", "Q" }));
        Text.Should().Contain(Loc.Get("ui.invalid_choice"));
        Text.Split(Loc.Get("inventory.manage_item")).Length.Should().Be(2);
        Text.Split(Loc.Get("inventory.manage_item")).Last().Should().Contain("Test Ring");
    }

    [Theory]
    [InlineData("E", 1)]
    [InlineData("E", 2)]
    [InlineData("D", 2)]
    public async Task MissingItem_ReportsAnInvalidChoiceWithoutDroppingOrWearingItsReplacement(string action, int step)
    {
        owner.Inventory.Add(new Item { Name = "Former Helm", Type = ObjType.Head, Armor = 4 });
        var replacement = new Item { Name = "Other Helm", Type = ObjType.Head, Armor = 20 };
        var script = step == 1 ? new[] { "3", "B1", "Q" } : new[] { "3", "B1", action, "Q" };
        await Menu(new LineStream(script, line =>
        {
            if (line == step) owner.Inventory[0] = replacement;
        }));
        owner.GetEquipment(EquipmentSlot.Head).Should().BeNull();
        owner.Inventory.Should().ContainSingle().Which.Should().BeSameAs(replacement);
        Text.Should().Contain(Loc.Get("inventory.invalid_item"))
            .And.NotContain(Loc.Get("inventory.dropped_item", "Former Helm"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ChangedPack_KeepsTheSelectedItemThroughConfirmation(int step)
    {
        owner.EquippedItems[EquipmentSlot.Head] = EquipmentDatabase.RegisterDynamic(
            new Equipment { Name = "Old Helm", Slot = EquipmentSlot.Head, ArmorClass = 1 });
        owner.Inventory.Add(new Item { Name = "Chosen Helm", Type = ObjType.Head, Armor = 4 });
        var unexpected = new Item { Name = "Other Helm", Type = ObjType.Head, Armor = 20 };
        await Menu(new LineStream(new[] { "3", "B1", "E", "Y", "Q" }, line =>
        {
            if (line == step) owner.Inventory.Insert(0, unexpected);
        }));
        owner.GetEquipment(EquipmentSlot.Head)!.Name.Should().Be("Chosen Helm");
        owner.Inventory.Should().Contain(unexpected).And.NotContain(i => i.Name == "Chosen Helm");
    }
}
