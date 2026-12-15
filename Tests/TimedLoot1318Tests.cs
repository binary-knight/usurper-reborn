using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private Task StartTimedOffer(string route, Item item)
    {
        result.Teammates.RemoveAt(1);
        follower.Race = CharacterRace.Human;
        follower.Strength = 60;
        return route switch
        {
            "own" => Combat("DisplayEquipmentDrop", item, result.Monsters[0], follower),
            "passed" => Offer(item),
            _ => Combat("PromptLootWinner", item, result.Monsters[0], follower, follower.RemoteTerminal!)
        };
    }

    [Theory]
    [InlineData("own")]
    [InlineData("passed")]
    [InlineData("winner")]
    public async Task TimedLoot_ClassAndIncomingCurseAreShownToTheActualRecipient(string route)
    {
        var item = new Item { Type = global::ObjType.Weapon, Name = "Great Axe", Attack = 5, IsCursed = true };
        var offer = StartTimedOffer(route, item);
        string view = Regex.Replace(Plain(screen), @"\s+", " ");
        Assert.True(follower.CombatInputChannel!.Writer.TryWrite("E"));
        await offer.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains(Loc.GetIn("hu", "item.class_only_weapon", Loc.GetIn("hu", "class.barbarian")), view);
        Assert.Contains(Loc.GetIn("hu", route == "own" ? "combat.loot_group_cursed" : "combat.loot_cursed_warning").Trim(), view);
        Assert.DoesNotContain(Loc.GetIn("hu", route == "passed" ? "combat.equip_immediately" : "combat.loot_equip_option"), view);
        Assert.Null(follower.GetEquipment(EquipmentSlot.MainHand));
        if (route == "winner") Assert.Same(item, Assert.Single(follower.Inventory));
        else Assert.Empty(follower.Inventory);
    }

    [Theory]
    [InlineData("own")]
    [InlineData("passed")]
    [InlineData("winner")]
    public async Task TimedLoot_LateBoundSlotTakesTheDropOnceAndWrapsTheReason(string route)
    {
        var item = Plate();
        var offer = StartTimedOffer(route, item);
        var coat = new Equipment { Name = "Bound Coat", IsCursed = true, Slot = EquipmentSlot.Body };
        follower.EquippedItems[EquipmentSlot.Body] = EquipmentDatabase.RegisterDynamic(coat);
        Assert.True(follower.CombatInputChannel!.Writer.TryWrite("E"));
        await offer.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(coat, follower.GetEquipment(EquipmentSlot.Body));
        Assert.Same(item, Assert.Single(follower.Inventory));
        string reason = Loc.GetIn("hu", "inventory.cannot_remove_cursed");
        string view = Plain(screen);
        Assert.Contains(reason, Regex.Replace(view, @"\s+", " "));
        Assert.DoesNotContain(Loc.GetIn("en", "inventory.cannot_remove_cursed"), view);
        Assert.DoesNotContain("!.", view);
        Assert.Contains(Loc.GetIn("hu", "ui.your_choice").TrimEnd() + "\n", Regex.Replace(view, @" +\n", "\n"));
        Assert.All(view.Split('\n'), row => Assert.True(row.Length <= 79, row));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimedLoot_WinnerDoesNotClaimOnFullPackOrClosedChannel(bool closed)
    {
        var item = Plate();
        if (!closed)
            while (!follower.IsInventoryFull) follower.Inventory.Add(new Item { Name = "Filler" });
        var offer = StartTimedOffer("winner", item);
        Assert.True(follower.IsAwaitingCombatInput);
        if (closed) follower.CombatInputChannel!.Writer.TryComplete();
        else Assert.True(follower.CombatInputChannel!.Writer.TryWrite("T"));
        await offer.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(item, follower.Inventory);
        Assert.DoesNotContain(Loc.Get("combat.loot_teammate_takes", follower.DisplayName, ItemNames.Display(item)).Trim(), Plain(leaderScreen));
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.loot_timed_out_taken"), Plain(screen));
    }

    [Fact]
    public void TimedLoot_EquipInKeepsAnAlignmentRefusalInTheReadersLanguage()
    {
        var equipment = new Equipment { Slot = EquipmentSlot.Head, Name = "Holy Crown", RequiresGood = true };
        follower.Chivalry = 0;
        follower.Darkness = 10;
        Assert.False(CombatEngine.EquipIn("hu", follower, equipment, out string reason));
        Assert.Equal(Loc.GetIn("hu", "ui.requires_good"), reason);
        Assert.Equal(0, equipment.Id);
        Assert.Null(follower.GetEquipment(EquipmentSlot.Head));
        Assert.Equal("en", GameConfig.Language);
    }
}
