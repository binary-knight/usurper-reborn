using System;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData("own", "T", true, false)]
    [InlineData("own", "T", false, true)]
    [InlineData("passed", "T", true, false)]
    [InlineData("passed", "T", false, true)]
    [InlineData("winner", "T", true, false)]
    [InlineData("own", "E", true, false)]
    [InlineData("passed", "E", true, false)]
    [InlineData("winner", "E", true, false)]
    [InlineData("own", "E", true, true)]
    [InlineData("passed", "E", true, true)]
    [InlineData("winner", "E", true, true)]
    [InlineData("own", "E", false, false)]
    [InlineData("passed", "E", false, false)]
    [InlineData("winner", "E", false, false)]
    public async Task TimedCapacity_OnlyEmptySlotsCanTakeNewGearAtTheLimit(string route, string reply, bool replacing, bool fillsWhileReading)
    {
        lead.Context!.MetaProgression = new MetaProgressionSystem("test-loot-1318");
        lead.Context.Story = new StoryProgressionSystem();
        result.Teammates.RemoveAt(1);
        follower.BaseMaxHP = follower.MaxHP;
        follower.Race = CharacterRace.Human;
        follower.Strength = 60;
        var previous = new Equipment { Name = "Old Coat", Slot = EquipmentSlot.Body };
        if (replacing)
            follower.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(previous);
        int limit = GameConfig.MaxInventoryItems;
        while (follower.Inventory.Count < limit - (fillsWhileReading ? 1 : 0))
            follower.Inventory.Add(new Item { Name = "Filler", Type = global::ObjType.Food });

        var item = Plate();
        Task offer = route switch
        {
            "own" => Combat("DisplayEquipmentDrop", item, result.Monsters[0], follower),
            "passed" => Offer(item),
            _ => Combat("PromptLootWinner", item, result.Monsters[0], follower, follower.RemoteTerminal!)
        };
        Assert.True(follower.IsAwaitingCombatInput);
        string view = Plain(screen);
        if (fillsWhileReading) follower.Inventory.Add(new Item { Name = "Filler", Type = global::ObjType.Food });
        Assert.True(follower.CombatInputChannel!.Writer.TryWrite(reply));
        await offer.WaitAsync(TimeSpan.FromSeconds(3));
        bool equipped = !replacing && reply == "E";
        if (route == "passed") Assert.Equal(equipped, await (Task<bool>)offer);
        Assert.Equal(limit, follower.Inventory.Count);
        Assert.All(follower.Inventory, i => Assert.Equal("Filler", i.Name));
        Assert.Empty(result.Player.Inventory);
        if (equipped) Assert.Equal(item.Name, follower.GetEquipment(EquipmentSlot.Body)?.Name);
        else if (replacing) Assert.Same(previous, follower.GetEquipment(EquipmentSlot.Body));
        else Assert.Null(follower.GetEquipment(EquipmentSlot.Body));
        Assert.Equal(!fillsWhileReading, view.Contains(Loc.GetIn("hu", "combat.loot_take_inventory_full", limit, limit).Trim()));
        Assert.Equal(!replacing || fillsWhileReading,
            view.Contains(Loc.GetIn("hu", route == "passed" ? "combat.equip_immediately" : "combat.loot_equip_option")));
        Assert.False(follower.IsAwaitingCombatInput);
    }
}
