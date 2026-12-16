using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private static readonly TimeSpan OverlayLimit = TimeSpan.FromSeconds(4);

    // The reader and the leader write on separate flows. Open the new prompt
    // only after the player can actually see the specified local menu.
    private async Task OpenFollowerMenu(string prompt)
    {
        follower.Mana = 12;
        follower.MaxMana = 100;
        follower.Healing = 5;
        follower.ManaPotions = 2;
        var mask = new Equipment { Slot = EquipmentSlot.Face, Name = "Old Mask", ArmorClass = 3 };
        follower.EquippedItems[EquipmentSlot.Face] = EquipmentDatabase.RegisterDynamic(mask);
        string key = prompt switch
        {
            "slot" => "dungeon.follower_unequip_prompt",
            "potion" => "dungeon.choose",
            "status" => "ui.press_enter",
            _ => "dungeon.close"
        };
        var visible = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string expected = Loc.GetIn("hu", key).Trim();
        screen.OnWrite = text => { if (text.Contains(expected)) visible.TrySetResult(); };
        try
        {
            Assert.True(input.Lines.Writer.TryWrite(prompt switch { "potion" => "P", "status" => "%", _ => "*" }));
            if (prompt == "slot") Assert.True(input.Lines.Writer.TryWrite("U"));
            await visible.Task.WaitAsync(OverlayLimit);
        }
        finally { screen.OnWrite = null; }
    }

    private async Task StopOverlay(Task loop)
    {
        actor.IsGroupFollower = false;
        follower.IsAwaitingCombatInput = false;
        input.Lines.Writer.TryWrite("");
        await loop.WaitAsync(OverlayLimit);
    }

    [Theory]
    [InlineData("bag", "A")]
    [InlineData("slot", "1")]
    [InlineData("potion", "M")]
    [InlineData("status", "D")]
    public async Task Overlay1318_ReplyGoesOnceToTheNewTurnAndLeavesGearAndPotionsAlone(string prompt, string reply)
    {
        var loop = Follow();
        try
        {
            await OpenFollowerMenu(prompt);
            follower.IsAwaitingCombatInput = true;
            Assert.True(input.Lines.Writer.TryWrite(reply));
            var channel = follower.CombatInputChannel!;
            Assert.Equal(reply, await channel.Reader.ReadAsync().AsTask().WaitAsync(OverlayLimit));
            Assert.True(input.Lines.Writer.TryWrite("Q"));
            await loop.WaitAsync(OverlayLimit);
            Assert.False(channel.Reader.TryRead(out _));
            Assert.Equal("Old Mask", follower.GetEquipment(EquipmentSlot.Face)!.Name);
            Assert.Empty(follower.Inventory);
            Assert.Equal(12, follower.Mana);
            Assert.Equal(2, follower.ManaPotions);
            Assert.Equal(5, follower.Healing);
        }
        finally { await StopOverlay(loop); }
    }

    [Theory]
    [InlineData("bag", false)]
    [InlineData("slot", false)]
    [InlineData("potion", false)]
    [InlineData("bag", true)]
    [InlineData("slot", true)]
    [InlineData("potion", true)]
    public async Task OverlayEnter1318_CloseOnlyTheMenuAndAnswerTheOriginalPrompt(string menu, bool loot)
    {
        lead.Context!.MetaProgression = new MetaProgressionSystem("test-overlay-1318");
        lead.Context.Story = new StoryProgressionSystem();
        var loop = Follow();
        try
        {
            await OpenFollowerMenu(menu);
            var item = Plate();
            var offer = loot ? Offer(item) : null;
            Task pending = (Task?)offer ?? Turn();
            Assert.True(follower.IsAwaitingCombatInput);
            var term = follower.RemoteTerminal!;
            var prompt = typeof(TerminalEmulator).GetField("_followerPrompt", Private)!;
            var original = Assert.IsType<Func<string>>(prompt.GetValue(term));

            // Observe the next dungeon read, after Enter has left the nested menu.
            // The same prompt closure owns the original countdown.
            Assert.True(input.Lines.Writer.TryWrite(""));
            await input.ReadAfterEnter.Task.WaitAsync(OverlayLimit);
            Assert.True(follower.IsAwaitingCombatInput);
            Assert.False(pending.IsCompleted);
            Assert.Same(original, prompt.GetValue(term));
            Assert.True(input.Lines.Writer.TryWrite(loot ? "T" : "D"));
            await pending.WaitAsync(OverlayLimit);
            Assert.False(follower.IsAwaitingCombatInput);
            Assert.Null(prompt.GetValue(term));
            if (offer != null)
            {
                Assert.True(await offer);
                Assert.Same(item, Assert.Single(follower.Inventory));
            }
            else
            {
                Assert.True(follower.IsDefending);
                Assert.Empty(follower.Inventory);
            }
            Assert.Equal("Old Mask", follower.GetEquipment(EquipmentSlot.Face)!.Name);
            Assert.Equal((12L, 2L, 5L), (follower.Mana, follower.ManaPotions, follower.Healing));
        }
        finally { await StopOverlay(loop); }
    }

    [Fact]
    public async Task OverlayLoot1318_TheRealOfferCanInterruptAnUnequipPrompt()
    {
        lead.Context!.Alignment = new AlignmentSystem();
        lead.Context.MetaProgression = new MetaProgressionSystem("test-overlay-1318");
        lead.Context.Story = new StoryProgressionSystem();
        var loop = Follow();
        try
        {
            await OpenFollowerMenu("slot");
            var item = Plate();
            var offer = Offer(item);
            Assert.True(follower.IsAwaitingCombatInput);
            Assert.True(input.Lines.Writer.TryWrite("T"));
            Assert.True(await offer.WaitAsync(OverlayLimit));
            Assert.Same(item, Assert.Single(follower.Inventory));
            Assert.Equal("Old Mask", follower.GetEquipment(EquipmentSlot.Face)!.Name);
        }
        finally { await StopOverlay(loop); }
    }

    [Theory]
    [InlineData("rescue", false)]
    [InlineData("rescue", true)]
    [InlineData("death", false)]
    [InlineData("death", true)]
    public async Task OverlayExit1318_DeathOrRescueReleasesTheMainPrompt(string reason, bool duringRead)
    {
        void EndVisit()
        {
            if (reason == "rescue") follower.PendingMentalRescue = true;
            else follower.PendingGroupDeath = "Ogre";
        }

        if (!duringRead) EndVisit();
        var loop = Follow();
        try
        {
            var term = follower.RemoteTerminal!;
            if (duringRead)
            {
                await input.ReadStarted.Task.WaitAsync(OverlayLimit);
                Assert.False(loop.IsCompleted);
                EndVisit();
            }
            await loop.WaitAsync(OverlayLimit);
            Assert.Equal(duringRead, input.ReadStarted.Task.IsCompleted);
            Assert.Equal(duringRead, input.Cancelled);
            Assert.True(input.Lines.Writer.TryWrite("town"));
            Assert.Equal("town", await term.GetInput("").WaitAsync(OverlayLimit));
            Assert.Equal(reason == "rescue", follower.PendingMentalRescue);
            Assert.Equal(reason == "death", follower.PendingGroupDeath != null);
        }
        finally { await StopOverlay(loop); }
    }

    [Theory]
    [InlineData("bag", "leave")]
    [InlineData("slot", "death")]
    [InlineData("potion", "rescue")]
    [InlineData("status", "leave")]
    public async Task OverlayExit1318_TownKeepsItsFirstCommandWhenTheVisitEnds(string prompt, string reason)
    {
        var loop = Follow();
        try
        {
            await OpenFollowerMenu(prompt);
            if (reason == "leave") actor.IsGroupFollower = false;
            if (reason == "death") follower.PendingGroupDeath = "Ogre";
            if (reason == "rescue") follower.PendingMentalRescue = true;
            await loop.WaitAsync(OverlayLimit);
            var term = follower.RemoteTerminal!;
            Assert.Null(term.CurrentInputGuard);
            Assert.True(input.Lines.Writer.TryWrite("town"));
            Assert.Equal("town", await term.GetInput("").WaitAsync(OverlayLimit));
            Assert.Equal(5, follower.Healing);
            Assert.Equal("Old Mask", follower.GetEquipment(EquipmentSlot.Face)!.Name);
        }
        finally { await StopOverlay(loop); }
    }
}
