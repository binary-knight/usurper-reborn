using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class CA140Carries
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CompanionSlot1318_OnlyGearFromThisSaveSurvivesRegistration(bool online, bool warmRegistry)
    {
        using var quests = new QuestListScope();
        bool priorMode = DoorMode.IsOnlineMode;
        var engine = typeof(GameEngine).GetField("_fallbackInstance", SNP)!;
        _old.Add((engine, engine.GetValue(null)));
        EquipmentDatabase.Initialize();
        var catalog = typeof(EquipmentDatabase).GetField("_allEquipment", SNP)!;
        var nextId = typeof(EquipmentDatabase).GetField("_nextDynamicId", SNP)!;
        _old.Add((catalog, catalog.GetValue(null)));
        _old.Add((nextId, nextId.GetValue(null)));
        catalog.SetValue(null, new Dictionary<int, Equipment>((Dictionary<int, Equipment>)catalog.GetValue(null)!));
        try
        {
            TeamCornerRig.SetOnline(online);
            EquipmentDatabase.ClearDynamicEquipment();
            using var writer = HistoryLogin(online);
            var member = RecoveryMember();
            var cap = EquipmentDatabase.GetByName("Cloth Cap")!;
            int cord = EquipmentDatabase.RegisterDynamic(new Equipment { Name = "Woven Cord", Slot = EquipmentSlot.Neck });
            int belt = EquipmentDatabase.RegisterDynamic(new Equipment { Name = "Lost Belt", Slot = EquipmentSlot.Waist });
            member.EquippedItems[EquipmentSlot.Head] = cap.Id;
            member.EquippedItems[EquipmentSlot.Neck] = cord;
            member.EquippedItems[EquipmentSlot.Waist] = belt;

            var data = SaveOf(SaveSystem.Instance.SerializeStorySystemsPublic());
            var hero = RecoveryLeader();
            hero.Name1 = hero.Name2 = PlayerName;
            hero.AutoEquipDisabled = true;
            hero.InitializeBaseStats();
            data.Player = (PlayerData)typeof(SaveSystem).GetMethod("SerializePlayer", INP)!
                .Invoke(SaveSystem.Instance, new object[] { hero })!;
            // A robbery removed only the definition. A running server may still
            // have an entry for that number, even one belonging to someone else.
            Assert.Equal(1, data.Player.DynamicEquipment.RemoveAll(item => item.Id == belt));
            Assert.Contains(data.Player.DynamicEquipment, item => item.Id == cord);
            ISaveBackend backend = online ? new SqlSaveBackend(DbPath) : FileBackend();
            Assert.True(await backend.WriteGameData(PlayerName, data));
            if (!warmRegistry) EquipmentDatabase.ClearDynamicEquipment();
            using var reader = HistoryLogin(online);
            var loaded = (await backend.ReadGameData(PlayerName))!;
            var saved = loaded.StorySystems.Companions.Single(c => c.Id == (int)member.Id);
            Assert.Equal(belt, saved.EquippedItemsSave[(int)EquipmentSlot.Waist]);
            var game = new GameEngine();
            GameEngine.SetInstance(game);
            game.CurrentPlayer = (Character)typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", INP)!
                .Invoke(game, new object[] { loaded.Player })!;
            SaveSystem.Instance.RestoreStorySystems(loaded.StorySystems);

            var ally = Rebuilt();
            Assert.Same(cap, ally.GetEquipment(EquipmentSlot.Head));
            Assert.Equal("Woven Cord", ally.GetEquipment(EquipmentSlot.Neck)?.Name);
            Assert.Equal(warmRegistry, cord != ally.EquippedItems[EquipmentSlot.Neck]);
            Assert.DoesNotContain(EquipmentSlot.Waist, ally.EquippedItems.Keys);
            Assert.DoesNotContain(EquipmentSlot.Waist, CompanionSystem.Instance.GetCompanion(member.Id)!.EquippedItems.Keys);
            var replacement = Equipment.CreateArmor(0, "New Belt", EquipmentSlot.Waist, ArmorType.Cloth, 5, 10);
            EquipmentDatabase.RegisterDynamic(replacement);
            Assert.True(ally.CanEquipWithRoom(replacement, null, GameConfig.MaxInventoryItems, out _));
            Assert.True(ally.EquipAndRecalculate(replacement, null, out _));
            CompanionSystem.Instance.SyncCompanionState(ally);
            Assert.Same(replacement, Rebuilt().GetEquipment(EquipmentSlot.Waist));
            Assert.Empty(ally.Inventory);
        }
        finally { TeamCornerRig.SetOnline(priorMode); }
    }

    [Fact]
    public void CompanionSlot1318_LiveUnresolvedGearStillBlocksTheSwap()
    {
        FreshProcess();
        var member = RecoveryMember();
        member.EquippedItems[EquipmentSlot.Waist] = int.MaxValue;
        var ally = Rebuilt();
        var belt = Equipment.CreateArmor(0, "New Belt", EquipmentSlot.Waist, ArmorType.Cloth, 5, 10);
        Assert.False(ally.CanEquipWithRoom(belt, null, 0, out var message));
        Assert.Equal(Loc.Get("item.unknown_id", int.MaxValue), message);
        Assert.Equal(int.MaxValue, Rebuilt().EquippedItems[EquipmentSlot.Waist]);
    }
}
