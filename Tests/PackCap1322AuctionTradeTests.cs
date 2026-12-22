using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22 pack cap, online auction collect and cancel, and trade packages: a collect or cancel is refused per item when
/// the pack is full and the listing keeps its status; a package whose items do not fit is not accepted or cancelled and
/// stays pending.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322AuctionTradeTests
{
    private static async Task<int> Listing(SqlSaveBackend db, string path, string name, string status)
    {
        var item = new Item { Name = name, Type = ObjType.Neck, Value = 10 };
        int id = await db.CreateAuctionListing("packer", name, ItemJson.WriteStore(item), 10);
        if (status != "active")
        {
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"UPDATE auction_listings SET status = '{status}' WHERE id = {id};";
            cmd.ExecuteNonQuery();
        }
        return id;
    }

    private static async Task<string> Status(SqlSaveBackend db, int id) => (await db.GetAuctionListing(id))!.Status;

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Auction_CollectOneExpired(int pack)
    {
        await WithSaves(async (db, path) =>
        {
            var hero = Hero();
            Fill(hero, pack);
            int id = await Listing(db, path, "Expired Charm", "expired");
            var loc = new MarketplaceLocation();
            var s = At(loc, hero, "1", "");
            await Call(loc, "ShowMyAuctions", db);
            hero.Inventory.Count.Should().Be(50);
            if (pack == 49) (await Status(db, id)).Should().Be("collected");
            else
            {
                (await Status(db, id)).Should().Be("expired", "the listing keeps its status");
                s.Flat.Should().Contain(NoRoom(50, 1));
            }
        });
    }

    [Fact]
    public async Task PackCap1322_Auction_CollectAllExpired_From49_TakesOne_TheOtherStays()
    {
        await WithSaves(async (db, path) =>
        {
            var hero = Hero();
            Fill(hero, 49);
            int a = await Listing(db, path, "First Charm", "expired");
            int b = await Listing(db, path, "Second Charm", "expired");
            var loc = new MarketplaceLocation();
            var s = At(loc, hero, "E", "");
            await Call(loc, "ShowMyAuctions", db);
            hero.Inventory.Count.Should().Be(50);
            new[] { await Status(db, a), await Status(db, b) }.Count(x => x == "expired").Should().Be(1, "one stays to collect later");
            s.Flat.Should().Contain(TakeSome(1, 1));
        });
    }

    /// <summary>Collect all with three expired listings: from 49 one comes back and two stay; at 50 or 60 none comes back.</summary>
    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    [InlineData(60)]
    public async Task PackCap1322_Auction_CollectAllExpired_TakesWhatFits(int pack)
    {
        await WithSaves(async (db, path) =>
        {
            var hero = Hero();
            Fill(hero, pack);
            var ids = new List<int>();
            foreach (var name in new[] { "First Charm", "Second Charm", "Third Charm" })
                ids.Add(await Listing(db, path, name, "expired"));
            var loc = new MarketplaceLocation();
            var s = At(loc, hero, "E", "");
            await Call(loc, "ShowMyAuctions", db);
            var statuses = new List<string>();
            foreach (var id in ids) statuses.Add(await Status(db, id));
            if (pack == 49)
            {
                hero.Inventory.Count.Should().Be(50);
                Added(hero).Should().ContainSingle();
                statuses.Count(x => x == "expired").Should().Be(2, "two stay to collect later");
                s.Flat.Should().Contain(TakeSome(1, 2));
            }
            else
            {
                hero.Inventory.Count.Should().Be(pack, "nothing is added");
                Added(hero).Should().BeEmpty();
                statuses.Should().OnlyContain(x => x == "expired", "every listing keeps its status");
                s.Flat.Should().Contain(TakeSome(0, 3));
            }
        });
    }

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Auction_CancelActive(int pack)
    {
        await WithSaves(async (db, path) =>
        {
            var hero = Hero();
            Fill(hero, pack);
            int id = await Listing(db, path, "Listed Charm", "active");
            var loc = new MarketplaceLocation();
            var s = At(loc, hero, "1", "");
            await Call(loc, "ShowMyAuctions", db);
            hero.Inventory.Count.Should().Be(50);
            if (pack == 49) (await Status(db, id)).Should().Be("cancelled");
            else
            {
                (await Status(db, id)).Should().Be("active", "the listing stays up");
                s.Flat.Should().Contain(NoRoom(50, 1));
            }
        });
    }

    // ---------- trade packages ----------

    private static string Items(params string[] names) => JsonSerializer.Serialize(
        names.Select(n => InventoryItemData.FromItem(new Item { Name = n, Type = ObjType.Weapon, Value = 10 })).ToArray(),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    [Theory]
    [InlineData(48)]
    [InlineData(49)]
    public async Task PackCap1322_Trade_AcceptTwoItems(int pack)
    {
        await WithSaves(async (db, _) =>
        {
            var hero = Hero();
            Fill(hero, pack);
            long gold = hero.Gold;
            long id = await db.CreateTradeOffer("sender_key", "packer", Items("Gift Blade", "Gift Axe"), 100, "");
            var offer = (await db.GetTradeOffer(id))!;
            var loc = new MarketplaceLocation();
            var s = At(loc, hero, "");
            await Call(loc, "AcceptTradeOffer", db, offer);
            var after = (await db.GetTradeOffer(id))!;
            if (pack == 48)
            {
                after.Status.Should().Be("accepted");
                hero.Inventory.Count.Should().Be(50);
                hero.Gold.Should().Be(gold + 100);
            }
            else
            {
                after.Status.Should().Be("pending", "the package waits");
                hero.Inventory.Count.Should().Be(49);
                hero.Gold.Should().Be(gold, "the package's gold stays in it too");
                s.Flat.Should().Contain(NoRoom(49, 2));
            }
        });
    }

    [Theory]
    [InlineData(48)]
    [InlineData(49)]
    public async Task PackCap1322_Trade_CancelTwoItems(int pack)
    {
        await WithSaves(async (db, _) =>
        {
            var hero = Hero();
            Fill(hero, pack);
            long gold = hero.Gold;
            long id = await db.CreateTradeOffer("packer", "taker_key", Items("Sent Blade", "Sent Axe"), 100, "");
            var offer = (await db.GetTradeOffer(id))!;
            var loc = new MarketplaceLocation();
            var s = At(loc, hero, "");
            await Call(loc, "CancelTradeOffer", db, offer);
            var after = (await db.GetTradeOffer(id))!;
            if (pack == 48)
            {
                after.Status.Should().Be("cancelled");
                hero.Inventory.Count.Should().Be(50);
            }
            else
            {
                after.Status.Should().Be("pending", "the package stays out");
                hero.Inventory.Count.Should().Be(49);
                hero.Gold.Should().Be(gold);
                s.Flat.Should().Contain(NoRoom(49, 2));
            }
        });
    }
}
