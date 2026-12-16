using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData("pack", 30)]
    [InlineData("own", 30)]
    [InlineData("passed", 30)]
    [InlineData("winner", 30)]
    [InlineData("pack", 10)]
    [InlineData("passed", 10)]
    [InlineData("winner", 0)]
    public async Task RingSwap_OnlyTheCompletedOutfitCanLowerHealthOrMana(string route, int bonus)
    {
        lead.Context!.MetaProgression = new MetaProgressionSystem("test-ring-1318");
        lead.Context.Story = new StoryProgressionSystem();
        result.Teammates.RemoveAt(1);
        follower.Class = CharacterClass.Magician;
        follower.BaseConstitution = follower.BaseIntelligence = follower.BaseWisdom = 10;
        follower.BaseMaxHP = 400;
        follower.BaseMaxMana = 100;
        follower.Race = CharacterRace.Human;
        follower.BaseStrength = 60;
        var old = new Equipment { Name = "First Ring", Slot = EquipmentSlot.LFinger, MaxHPBonus = 30, MaxManaBonus = 30 };
        var other = new Equipment { Name = "Other Ring", Slot = EquipmentSlot.LFinger, StrengthBonus = 65 };
        follower.EquippedItems[EquipmentSlot.LFinger] = EquipmentDatabase.RegisterDynamic(old);
        follower.EquippedItems[EquipmentSlot.RFinger] = EquipmentDatabase.RegisterDynamic(other);
        follower.RecalculateStats();
        Assert.True(follower.MaxHP > 30 && follower.MaxMana > 30);
        long hp = follower.HP = follower.MaxHP - 2;
        long mana = follower.Mana = follower.MaxMana - 3;
        var item = new Item { Name = "New Ring", Type = global::ObjType.Fingers, IsIdentified = true, HP = bonus, Mana = bonus };

        if (route == "pack")
        {
            follower.Inventory.Add(item);
            Assert.True(InventorySystem.TryEquipFromPack(follower, item,
                InventorySystem.PreviewEquipment(item), EquipmentSlot.LFinger, out string message), message);
        }
        else
        {
            Task offer = route switch
            {
                "own" => Combat("DisplayEquipmentDrop", item, result.Monsters[0], follower),
                "passed" => Offer(item),
                _ => Combat("PromptLootWinner", item, result.Monsters[0], follower, follower.RemoteTerminal!)
            };
            Assert.True(follower.IsAwaitingCombatInput);
            Assert.True(follower.CombatInputChannel!.Writer.TryWrite("E"));
            await offer.WaitAsync(TimeSpan.FromSeconds(3));
        }

        Assert.Equal(item.Name, follower.GetEquipment(EquipmentSlot.LFinger)?.Name);
        Assert.Same(other, follower.GetEquipment(EquipmentSlot.RFinger));
        Assert.Equal(old.Name, Assert.Single(follower.Inventory).Name);
        Assert.Empty(result.Player.Inventory);
        Assert.Equal((Math.Min(hp, follower.MaxHP), Math.Min(mana, follower.MaxMana)),
            (follower.HP, follower.Mana));
        var equipped = (follower.MaxHP, follower.MaxMana, follower.HP, follower.Mana);
        follower.RecalculateStats();
        Assert.Equal(equipped, (follower.MaxHP, follower.MaxMana, follower.HP, follower.Mana));
    }
}
