using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22 pack cap, things handed to the player: the Gauntlet champion drop is skipped on a full pack with the line the
/// Sanctum already uses; the Dormitory robbery of a sleeper takes the gold but leaves the item on a full pack, and the
/// sleeper's save keeps it; sacking a team member and taking the gear is refused when the gear does not fit.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322RewardTests
{
    // ---------- Gauntlet champion drop ----------

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_GauntletChampionDrop(int pack)
    {
        var hero = Hero();
        Fill(hero, pack);
        var road = new AnchorRoadLocation();
        var s = At(road, hero);
        await WithSaves((_, _) => Call(road, "GenerateAndAwardChampionDrop", UsurperRemake.Data.GauntletChampionData.Champions[0], 30L, true));
        hero.Inventory.Count.Should().Be(50);
        if (pack == 50)
        {
            var dropLine = Loc.Get("tournament.drop_inventory_full", "\u0001").Split('\u0001')[0];
            s.Flat.Should().Contain(Squash(dropLine));
        }
    }

    // ---------- Dormitory: robbing a sleeper ----------

    private static SaveGameData Sleeper() => new()
    {
        Version = GameConfig.SaveVersion,
        Player = new PlayerData
        {
            Name1 = "Sleeper", Name2 = "Sleeper", Level = 1, HP = 1, MaxHP = 1, BaseMaxHP = 1, Gold = 1000,
            Strength = 1, BaseStrength = 1, Defence = 0, BaseDefence = 0,
            DynamicEquipment = new List<DynamicEquipmentData>
            {
                new() { Id = 1_900_000_321, Name = "Sleeper Blade", Slot = (int)EquipmentSlot.MainHand, WeaponPower = 5 },
            },
        },
    };

    [Theory]
    [InlineData(49)]
    [InlineData(50)]
    public async Task PackCap1322_Dormitory_RobASleeper(int pack)
    {
        await WithSaves(async (db, _) =>
        {
            (await db.WriteGameData("sleeper", Sleeper())).Should().BeTrue();
            await db.RegisterSleepingPlayer("sleeper", "dormitory", "[]", 0);
            var hero = Hero();
            hero.CombatSpeed = CombatSpeed.Instant;
            Fill(hero, pack);
            var dorm = new DormitoryLocation();
            var s = At(dorm, hero, Enumerable.Repeat("A", 30).ToArray());
            await Call(dorm, "AttackSleepingPlayer", db, "sleeper");
            hero.Inventory.Count.Should().Be(50);
            var after = (await db.ReadGameData("sleeper"))!.Player!;
            after.Gold.Should().Be(500, "the gold theft happens either way");
            s.Flat.Should().Contain(Squash(Loc.Get("dormitory.steal_gold", 500)));
            if (pack == 49)
            {
                Added(hero).Should().ContainSingle().Which.Should().Be("Sleeper Blade");
                after.DynamicEquipment.Should().BeEmpty();
            }
            else
            {
                after.DynamicEquipment.Select(d => d.Name).Should().Equal("Sleeper Blade");
                s.Flat.Should().Contain(Squash(Loc.Get("dormitory.steal_pack_full")));
            }
        });
    }

    /// <summary>
    /// A sleeper with XP and a full attacker pack: the item stays with the victim, the XP loss is applied, and the XP
    /// rewrite (which reads the save again) keeps the gold the theft left.
    /// </summary>
    [Fact]
    public async Task PackCap1322_Dormitory_FullPack_SleeperWithXp()
    {
        await WithSaves(async (db, _) =>
        {
            var save = Sleeper();
            save.Player!.Experience = 10_000;
            (await db.WriteGameData("sleeper", save)).Should().BeTrue();
            await db.RegisterSleepingPlayer("sleeper", "dormitory", "[]", 0);
            var hero = Hero();
            hero.CombatSpeed = CombatSpeed.Instant;
            Fill(hero, 50);
            var dorm = new DormitoryLocation();
            At(dorm, hero, Enumerable.Repeat("A", 30).ToArray());
            await Call(dorm, "AttackSleepingPlayer", db, "sleeper");
            long theft = (long)(1000 * GameConfig.SleeperGoldTheftPercent);
            long xpLoss = (long)(10_000 * GameConfig.SleeperXPLossPercent / 100.0);
            xpLoss.Should().BeGreaterThan(0);
            hero.Inventory.Count.Should().Be(50);
            var after = (await db.ReadGameData("sleeper"))!.Player!;
            after.DynamicEquipment.Select(d => d.Name).Should().Equal("Sleeper Blade");
            after.Experience.Should().Be(10_000 - xpLoss);
            after.Gold.Should().Be(1000 - theft, "the XP rewrite does not bring the stolen gold back");
        });
    }

    // ---------- Team Corner: sack a member and take the gear ----------

    [Theory]
    [InlineData(47, "y")]
    [InlineData(48, "y")]
    [InlineData(50, "n")]
    public async Task PackCap1322_Sack_TakingTheGear(int pack, string takeGear)
    {
        var npc = Wearer($"pc_sack_{pack}_{takeGear}", "Sack Holder", EquipmentSlot.Head, EquipmentSlot.Body, EquipmentSlot.Legs);
        npc.Team = "Pack Crew";
        npc.TeamPW = "pw";
        npc.CurrentLocation = "Main Street";
        NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
        try
        {
            var hero = Hero();
            hero.Team = "Pack Crew";
            hero.TeamPW = "pw";
            Fill(hero, pack);
            var tc = new TeamCornerLocation();
            var s = At(tc, hero, "sack holder", "y", takeGear, "");
            await WithSaves((_, _) => Call(tc, "SackMember"));
            if (pack == 47)
            {
                npc.Team.Should().BeEmpty();
                hero.Inventory.Count.Should().Be(50);
                Worn(npc).Should().Be(0);
            }
            else if (takeGear == "n")
            {
                npc.Team.Should().BeEmpty("answering N sacks the member as before");
                hero.Inventory.Count.Should().Be(50);
                Worn(npc).Should().Be(3, "the member leaves with the gear");
            }
            else
            {
                npc.Team.Should().Be("Pack Crew", "the sack is refused");
                Worn(npc).Should().Be(3, "the gear stays on the member");
                hero.Inventory.Count.Should().Be(48);
                s.Flat.Should().Contain(NoRoom(48, 3));
            }
        }
        finally { NPCSpawnSystem.Instance.ActiveNPCs.RemoveAll(n => n.ID == npc.ID); }
    }
}
