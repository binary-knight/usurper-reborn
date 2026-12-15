using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class WeaponFamily1318Tests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static T ThroughJson<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    private static Character Reload(Equipment weapon)
    {
        var hero = TeamCornerRig.Hero();
        hero.AutoEquipDisabled = true;
        hero.InitializeBaseStats();
        hero.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(weapon);
        var saved = (PlayerData)typeof(SaveSystem).GetMethod("SerializePlayer", Private)!
            .Invoke(SaveSystem.Instance, new object[] { hero })!;
        return (Character)typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", Private)!
            .Invoke(GameEngine.Instance, new object[] { ThroughJson(saved) })!;
    }

    [Theory]
    [InlineData("Keen Assassin's Blade", "Assassin's Blade", WeaponType.Dagger)]
    [InlineData("Dueling Blade of Precision", "Dueling Blade", WeaponType.Rapier)]
    [InlineData("Rövid íj", "Short Bow", WeaponType.Bow)]
    public void EquippedDrop_RetainsItsTypeAndHandsAfterLoad(string name, string family, WeaponType type)
    {
        var drop = CombatEngine.ConvertLootItemToEquipment(new Item
            { Name = name, Family = family, Type = ObjType.Weapon, Attack = 12 });
        drop.WeaponType.Should().Be(type);
        var restored = Reload(drop).GetEquipment(EquipmentSlot.MainHand)!;
        restored.Family.Should().Be(family);
        restored.WeaponType.Should().Be(type);
        restored.Handedness.Should().Be(ShopItemGenerator.InferHandedness(type));
    }

    [Theory]
    [InlineData("Ragnarok", WeaponType.Greatsword, WeaponHandedness.TwoHanded)]
    [InlineData("Phantom Edge", WeaponType.Rapier, WeaponHandedness.OneHanded)]
    public void UniqueWeapon_KeepsItsCatalogType(string name, WeaponType type, WeaponHandedness hands)
    {
        var weapon = EquipmentDatabase.GetByName(name)!.Clone();
        var restored = Reload(weapon).GetEquipment(EquipmentSlot.MainHand)!;
        restored.WeaponType.Should().Be(type);
        restored.Handedness.Should().Be(hands);
    }

    [Theory]
    [InlineData("Rövid íj", "Short Bow", WeaponType.Sword, WeaponType.Bow)]
    [InlineData("Keen Assassin's Blade", "Assassin's Blade", WeaponType.None, WeaponType.Dagger)]
    [InlineData("Blazing Quarterstaff", "", WeaponType.Sword, WeaponType.Staff)]
    [InlineData("Keen Short Bow", "", WeaponType.None, WeaponType.Bow)]
    public void LegacyType_UsesFamilyThenName(string name, string family, WeaponType saved, WeaponType expected)
    {
        var weapon = new Equipment { Name = name, Family = family, Slot = EquipmentSlot.MainHand,
            WeaponType = saved, Handedness = WeaponHandedness.OneHanded };
        var restored = Reload(weapon).GetEquipment(EquipmentSlot.MainHand)!;
        restored.WeaponType.Should().Be(expected);
        restored.Handedness.Should().Be(ShopItemGenerator.InferHandedness(expected));
    }

    [Fact]
    public async Task SharedNpcLoad_RepairsTheFamilyAndPreservesTheShield()
    {
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        var previous = roster.ToList();
        var romance = RomanceTracker.Instance.ToSaveData();
        try
        {
            var npc = TeamCornerRig.Npc("family1318", "Scout", "");
            npc.EnsureSystemsInitialized();
            npc.EquippedItems[EquipmentSlot.MainHand] = EquipmentDatabase.RegisterDynamic(new Equipment
            {
                Name = "Dueling Blade of Precision", Family = "Dueling Blade", Slot = EquipmentSlot.MainHand,
                WeaponType = WeaponType.Sword, Handedness = WeaponHandedness.OneHanded
            });
            npc.EquippedItems[EquipmentSlot.OffHand] = EquipmentDatabase.RegisterDynamic(new Equipment
            {
                Name = "Iron Buckler", Family = "Iron Buckler", Slot = EquipmentSlot.OffHand,
                WeaponType = WeaponType.Buckler, Handedness = WeaponHandedness.OffHandOnly, ShieldBonus = 12
            });
            roster.Clear();
            roster.Add(npc);
            NPCSpawnSystem.Instance.InvalidateSnapshot();
            var saved = ThroughJson(OnlineStateManager.SerializeCurrentNPCs());
            await GameEngine.Instance.RestoreNPCs(saved);
            var restored = roster.Single(n => n.ID == npc.ID);
            restored.GetEquipment(EquipmentSlot.MainHand)!.WeaponType.Should().Be(WeaponType.Rapier);
            restored.GetEquipment(EquipmentSlot.OffHand)!.WeaponType.Should().Be(WeaponType.Buckler);
            restored.HasShieldEquipped.Should().BeTrue();
        }
        finally
        {
            roster.Clear();
            roster.AddRange(previous);
            NPCSpawnSystem.Instance.InvalidateSnapshot();
            OnlineStateManager.NoteRosterRestored(null);
            RomanceTracker.Instance.LoadFromSaveData(romance);
        }
    }
}
