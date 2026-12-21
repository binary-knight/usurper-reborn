using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22 pack cap, taking things into the pack: the home chest, the guild bank (/gwithdraw), taking one worn piece
/// from a character (Home, Inn, Team Corner, Dungeon) and take-all (Home, Inn, Team Corner). One piece is refused on a
/// full pack and stays where it was; take-all takes what fits and says how many stay.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322StorageTests
{
    // ---------- home chest ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    [InlineData(60)]
    public async Task PackCap1322_HomeChest_Withdraw(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        var home = new HomeLocation();
        string key = $"PackCap-{Guid.NewGuid():N}";
        typeof(HomeLocation).GetField("playerKey", PI)!.SetValue(home, key);
        var gem = new Item { Name = "Chest Gem", Type = ObjType.Neck, Value = 5 };
        HomeLocation.PlayerChests[key] = new List<Item> { gem };
        try
        {
            var s = At(home, hero, "1");
            await WithSaves((_, _) => Call(home, "WithdrawItem"));
            if (pack == 49)
            {
                hero.Inventory.Count.Should().Be(50);
                HomeLocation.PlayerChests[key].Should().BeEmpty();
            }
            else
            {
                hero.Inventory.Count.Should().Be(pack);
                HomeLocation.PlayerChests[key].Should().ContainSingle().Which.Should().BeSameAs(gem, "the gem stays in the chest");
                s.Flat.Should().Contain(NoRoom(pack, 1));
                if (pack > Cap) s.Flat.Should().Contain(OverCap(pack));
            }
        }
        finally { HomeLocation.PlayerChests.Remove(key); }
    }

    // ---------- take one worn piece ----------

    public static IEnumerable<object[]> OneCases() =>
        from place in new[] { "Home", "Inn", "TeamCorner", "Dungeon" }
        from pack in new[] { 49, 50 }
        select new object[] { place, pack };

    private static (BaseLocation loc, string method) OnePlace(string place) => place switch
    {
        "Home" => (new HomeLocation(), "UnequipItemFromCharacter"),
        "Inn" => (new InnLocation(), "CompanionUnequipItemFromCharacter"),
        "TeamCorner" => (new TeamCornerLocation(), "UnequipItemFromCharacter"),
        _ => (new DungeonLocation(), "DungeonUnequipItemFromMember"),
    };

    [Theory]
    [MemberData(nameof(OneCases))]
    public async Task PackCap1322_TakeOne(string place, int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        var npc = Wearer($"pc_one_{place}_{pack}", "Holder", EquipmentSlot.Head);
        var (loc, method) = OnePlace(place);
        var s = At(loc, hero, "1");
        await WithSaves((_, _) => Call(loc, method, npc));
        hero.Inventory.Count.Should().Be(50);
        if (pack == 49) npc.GetEquipment(EquipmentSlot.Head).Should().BeNull();
        else
        {
            npc.GetEquipment(EquipmentSlot.Head)!.Name.Should().Be("Kept Head", "the piece stays on the character");
            s.Flat.Should().Contain(NoRoom(50, 1));
        }
    }

    // ---------- take all ----------

    public static IEnumerable<object[]> AllCases() =>
        from place in new[] { "Home", "Inn", "TeamCorner" }
        from pack in new[] { 47, 48 }
        select new object[] { place, pack };

    private static (BaseLocation loc, string method) AllPlace(string place) => place switch
    {
        "Home" => (new HomeLocation(), "TakeAllEquipment"),
        "Inn" => (new InnLocation(), "CompanionTakeAllEquipment"),
        _ => (new TeamCornerLocation(), "TakeAllEquipment"),
    };

    [Theory]
    [MemberData(nameof(AllCases))]
    public async Task PackCap1322_TakeAll_TakesWhatFits(string place, int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        var npc = Wearer($"pc_all_{place}_{pack}", "Holder", EquipmentSlot.Head, EquipmentSlot.Body, EquipmentSlot.Legs);
        var (loc, method) = AllPlace(place);
        var s = At(loc, hero, "Y");
        await WithSaves((_, _) => Call(loc, method, npc));
        hero.Inventory.Count.Should().Be(50);
        if (pack == 47) Worn(npc).Should().Be(0);
        else
        {
            Worn(npc).Should().Be(1, "the piece that did not fit stays on the character");
            s.Flat.Should().Contain(TakeSome(2, 1));
        }
    }

    // ---------- guild bank ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_GuildWithdraw(int pack)
    {
        const BindingFlags SNP = BindingFlags.Static | BindingFlags.NonPublic;
        const BindingFlags NP = BindingFlags.Instance | BindingFlags.NonPublic;
        string path = Path.Combine(Path.GetTempPath(), $"usurper-packcap-guild-{Guid.NewGuid():N}.db");
        var oldGuild = GuildSystem.Instance;
        var oldServer = MudServer.Instance;
        try
        {
            var guilds = new GuildSystem(path);
            guilds.CreateGuild("packer", "packhall", "Pack Hall").Should().BeNull();
            var bankItem = new Item { Name = "Guild Gem", Type = ObjType.Neck, Value = 5 };
            guilds.DepositItem("packer", bankItem.Name, ItemJson.WriteStore(bankItem)).Should().BeNull();
            int itemId = guilds.GetBankItems("packhall").Single().Id;

            var hero = Hero();
            Fill(hero, pack);
            var server = (MudServer)RuntimeHelpers.GetUninitializedObject(typeof(MudServer));
            typeof(MudServer).GetField("<ActiveSessions>k__BackingField", NP)!.SetValue(server, new ConcurrentDictionary<string, PlayerSession>());
            var session = (PlayerSession)RuntimeHelpers.GetUninitializedObject(typeof(PlayerSession));
            var ctx = (SessionContext)RuntimeHelpers.GetUninitializedObject(typeof(SessionContext));
            var engine = (GameEngine)RuntimeHelpers.GetUninitializedObject(typeof(GameEngine));
            engine.CurrentPlayer = hero;
            ctx.Engine = engine;
            typeof(PlayerSession).GetField("<Context>k__BackingField", NP)!.SetValue(session, ctx);
            server.ActiveSessions["packer"] = session;
            typeof(MudServer).GetField("_instance", SNP)!.SetValue(null, server);

            var s = new Screen();
            await WithSaves(async (_, _) =>
            {
                await CallFor<bool>(null, typeof(MudChatSystem), "HandleGuildWithdrawItem", SNP, "packer", itemId.ToString(), s.Term);
            });
            hero.Inventory.Count.Should().Be(50);
            if (pack == 49) guilds.GetBankItems("packhall").Should().BeEmpty();
            else
            {
                guilds.GetBankItems("packhall").Should().ContainSingle("the item stays in the guild bank");
                s.Flat.Should().Contain(NoRoom(50, 1));
            }
        }
        finally
        {
            typeof(MudServer).GetField("_instance", SNP)!.SetValue(null, oldServer);
            typeof(GuildSystem).GetProperty("Instance")!.SetValue(null, oldGuild);
            SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch { }
        }
    }
}
