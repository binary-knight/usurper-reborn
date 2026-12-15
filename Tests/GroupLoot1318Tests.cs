using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private Task<bool> Offer(Item item) => (Task<bool>)Combat("OfferLootToOtherPlayers",
        item, result.Player, new List<Character> { follower }, result.Monsters[0]);

    private static Item Plate(int level = 1) => new()
    {
        Name = "Scout Plate", Type = global::ObjType.Body, MinLevel = level, Armor = 8, Value = 200, IsIdentified = true
    };

    [Theory]
    [InlineData("P", 1, false)]
    [InlineData("l", 1, false)]
    [InlineData("t", 1, true)]
    [InlineData("E", 1, true)]
    [InlineData("E", 99, false)]
    [InlineData("?", 1, false)]
    public async Task PassedLoot_TheDungeonReadDeliversTheChoiceAndNeverDrinksAPotion(string reply, int required, bool claimed)
    {
        lead.Context!.Alignment = new AlignmentSystem();
        lead.Context.MetaProgression = new MetaProgressionSystem("test-loot-1318");
        lead.Context.Story = new StoryProgressionSystem();
        follower.BaseMaxHP = follower.MaxHP;
        follower.Race = CharacterRace.Human;
        follower.Strength = 60;
        follower.Healing = 5;
        var loop = Follow();
        var item = Plate(required);
        follower.CombatInputChannel!.Writer.TryWrite("T");
        var offer = Offer(item);
        Assert.True(follower.IsAwaitingCombatInput);
        Assert.EndsWith(Loc.GetIn("hu", "ui.your_choice"), Plain(screen));
        input.Lines.Writer.TryWrite(reply);
        Assert.Equal(claimed, await offer.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(follower.IsAwaitingCombatInput);
        Assert.False(follower.CombatInputChannel.Reader.TryRead(out _));
        Assert.Equal(5, follower.Healing);
        Assert.Equal(310, follower.HP);
        string view = Plain(screen);
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.timed_out_pass"), view);
        Assert.Equal(reply == "?" || required == 99, view.Contains(Loc.GetIn("hu", "combat.invalid_choice_pass")));
        if (!claimed)
        {
            Assert.Contains(Loc.GetIn("hu", "combat.pass_on_item"), view);
            Assert.Empty(follower.Inventory);
            Assert.Null(follower.GetEquipment(EquipmentSlot.Body));
        }
        else if (reply == "E")
            Assert.Equal(item.Name, follower.GetEquipment(EquipmentSlot.Body)?.Name);
        else
            Assert.Same(item, Assert.Single(follower.Inventory));
        input.Lines.Writer.TryWrite("Q");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LootMenu_AReplyDuringRenderingReachesTheOriginalOfferOrTheRollWinner(bool winner)
    {
        var loop = Follow();
        var item = Plate();
        bool submitted = false;
        screen.OnWrite = text =>
        {
            if (!text.Contains(Loc.GetIn("hu", "combat.loot_take_option"))) return;
            screen.OnWrite = null;
            submitted = follower.IsAwaitingCombatInput && input.Lines.Writer.TryWrite(winner ? "P" : "T");
        };
        var offer = winner ? Combat("PromptLootWinner", item, result.Monsters[0], follower, follower.RemoteTerminal!)
            : Combat("DisplayEquipmentDrop", item, result.Monsters[0], follower);
        Assert.True(submitted);
        await offer.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(follower.IsAwaitingCombatInput);
        if (winner)
        {
            Assert.Empty(follower.Inventory);
            Assert.Contains(Loc.GetIn("hu", "combat.loot_you_pass"), Plain(screen));
        }
        else Assert.Same(item, Assert.Single(follower.Inventory));
        input.Lines.Writer.TryWrite("Q");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task LeaveDuringOffer_EndsTheOfferAndPreservesTheNextTownCommand()
    {
        var loop = Follow();
        var offer = Offer(Plate());
        input.Lines.Writer.TryWrite("Q");
        await loop.WaitAsync(TimeSpan.FromSeconds(3));
        var dungeon = new DungeonLocation();
        typeof(DungeonLocation).GetMethod("CleanupGroupFollower", Private)!.Invoke(dungeon,
            new object[] { follower, follower.RemoteTerminal!, actor, lead, dungeon });
        Assert.False(await offer.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(follower.IsAwaitingCombatInput);
        Assert.Null(follower.CombatInputChannel);
        Assert.Empty(follower.Inventory);
        input.Lines.Writer.TryWrite("town");
        Assert.Equal("town", await actor.Context!.Terminal.GetInput("").WaitAsync(TimeSpan.FromSeconds(3)));
    }
}
