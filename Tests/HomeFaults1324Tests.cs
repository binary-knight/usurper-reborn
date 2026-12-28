using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24, Home: time with a child on the next game day, a deposit without a chest, the days a marriage has lasted, the
/// words for a night in your own bed, the strong bond that opens a marriage, and one line of news for one divorce.
/// Everything goes through the keys of the Home menu, except where a test says otherwise.
/// </summary>
[Collection("SharedGameSingletons")]
public class HomeFaults1324Tests : IDisposable
{
    private readonly TownRig1324 _town = new();
    private readonly Character _hero = TownRig1324.Hero();

    public void Dispose() => _town.Dispose();

    private Task<string> Home(string key, params string[] answers) => TownRig1324.Key(new HomeLocation(), _hero, key, answers);

    // ---------- time with a child ----------

    private Child OneChild(int lastDay, double hoursAgo)
    {
        FamilySystem.Instance.DeserializeChildren(new List<ChildData>
        {
            new ChildData
            {
                Name = "Perrin", Father = _hero.Name, FatherID = _hero.ID, Mother = "Nobody Here", MotherID = "m-1324e", Named = true,
                Sex = (int)CharacterSex.Male, Age = 8, BirthDate = DateTime.Now.AddHours(-8.2 * GameConfig.NpcLifecycleHoursPerYear),
                Location = GameConfig.ChildLocationHome, FatherAccess = true, MotherAccess = true,
                LastParentingDay = lastDay, LastParentingTime = DateTime.UtcNow.AddHours(-hoursAgo),
            },
        });
        return FamilySystem.Instance.AllChildren.Single();
    }

    /// <summary>Whether [C], [S] and the first choice of the scene were let through: the visit is stamped anew.</summary>
    private async Task<bool> TimeIsSpent(int lastDay, double hoursAgo, bool online = false)
    {
        _town.Today = 50;
        var child = OneChild(lastDay, hoursAgo);
        var before = child.LastParentingTime;
        TeamCornerRig.SetOnline(online);
        string shown;
        try { shown = await Home("C", "S", "1"); }
        finally { TeamCornerRig.SetOnline(false); }
        bool spent = child.LastParentingTime != before;
        shown.Contains(Loc.Get("home.parenting_cooldown", child.Name)).Should().Be(!spent, shown);
        return spent;
    }

    [Fact]
    public async Task SinglePlayer_TheNextGameDay_IsOpenForTheChildAgain() =>
        (await TimeIsSpent(lastDay: 49, hoursAgo: 0.5)).Should().BeTrue("the hero slept into a new day");

    [Fact]
    public async Task SinglePlayer_ACounterThatStartedAnew_IsOpenToo() =>
        (await TimeIsSpent(lastDay: 400, hoursAgo: 0.5)).Should().BeTrue("another day than the one of the last visit, though a lower one");

    [Fact]
    public async Task SinglePlayer_TheSameGameDay_IsShut() =>
        (await TimeIsSpent(lastDay: 50, hoursAgo: 0.5)).Should().BeFalse();

    [Fact]
    public async Task SinglePlayer_TheSameGameDay_TwentyRealHoursLater_IsOpenAsBefore() =>
        (await TimeIsSpent(lastDay: 50, hoursAgo: 21)).Should().BeTrue();

    [Theory] [InlineData(0.5, false)] [InlineData(21, true)]
    public async Task Online_OnlyTheTwentyHoursCount(double hoursAgo, bool open) =>
        (await TimeIsSpent(lastDay: 49, hoursAgo: hoursAgo, online: true)).Should().Be(open);

    // ---------- the chest ----------

    private static string Flat(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public async Task InventoryThenDeposit_WithoutAChest_SaysThereIsNone_AsTheMenuKeyDoes()
    {
        _hero.ChestLevel = 0;
        _hero.Inventory.Add(new Item { Name = "Old Rock", Type = ObjType.Body, Value = 1 });
        string none = Flat(Loc.Get("home.no_chest", Loc.Get("home.upgrades")));
        Flat(await Home("D")).Should().Contain(none, "the menu's own key");
        var home = new HomeLocation();
        string key = $"e1324-{Guid.NewGuid():N}";
        typeof(HomeLocation).GetField("playerKey", TownRig1324.F)!.SetValue(home, key);   // as entering the house does
        HomeLocation.PlayerChests[key] = new List<Item>();
        try
        {
            string shown = Flat(await TownRig1324.Key(home, _hero, "I", "D", "1"));
            shown.Should().Contain(none).And.NotContain("0/0");
            _hero.Inventory.Should().ContainSingle();
        }
        finally { HomeLocation.PlayerChests.Remove(key); }
    }

    [Fact]
    public async Task InventoryThenDeposit_WithAChest_PutsTheThingAway()
    {
        _hero.ChestLevel = 1;
        var rock = new Item { Name = "Old Rock", Type = ObjType.Body, Value = 1 };
        _hero.Inventory.Add(rock);
        var home = new HomeLocation();
        string key = $"e1324-{Guid.NewGuid():N}";
        typeof(HomeLocation).GetField("playerKey", TownRig1324.F)!.SetValue(home, key);
        HomeLocation.PlayerChests[key] = new List<Item>();
        try
        {
            await TownRig1324.Key(home, _hero, "I", "D", "1");
            HomeLocation.PlayerChests[key].Should().ContainSingle().Which.Name.Should().Be("Old Rock");
            _hero.Inventory.Should().BeEmpty();
        }
        finally { HomeLocation.PlayerChests.Remove(key); }
    }

    // ---------- how long a marriage has lasted ----------

    [Theory]
    [InlineData(false, 9)]   // single player: the game's own days
    [InlineData(true, 3)]    // online: real days, the day counter there is the one of whoever logged in last
    public async Task TheFamilyList_AndTheTalk_SayTheSameNumberOfDays(bool online, int days)
    {
        _town.Today = 50;
        var (npc, record) = TownRig1324.Wed(_hero, "Maelis");
        record.MarriedGameDay = 41;
        record.MarriedDate = DateTime.Now.AddDays(-3).AddHours(-1);
        TeamCornerRig.SetOnline(online);
        string family, talk;
        try
        {
            family = await Home("F");
            talk = await Home("P", "1", "6", "0");
        }
        finally { TeamCornerRig.SetOnline(false); }
        family.Should().Contain(Loc.Get("home.family_married_days", days, "s").Trim());
        talk.Should().Contain(Loc.Get("home.discuss_duration_msg", days).Trim());
    }

    [Fact]
    public async Task AnOldRecordWithoutAGameDay_StillCountsRealDays()
    {
        _town.Today = 50;
        var (_, record) = TownRig1324.Wed(_hero, "Maelis");
        record.MarriedGameDay = 0;
        record.MarriedDate = DateTime.Now.AddDays(-3).AddHours(-1);
        (await Home("F")).Should().Contain(Loc.Get("home.family_married_days", 3, "s").Trim());
        (await Home("P", "1", "6", "0")).Should().Contain(Loc.Get("home.discuss_duration_msg", 3).Trim());
    }

    // ---------- the bed ----------

    [Theory]
    [InlineData(5, 0, "home.sleep_straw")]
    [InlineData(0, 1, "home.sleep_cot")]
    [InlineData(0, 2, "home.sleep_wooden")]
    [InlineData(1, 5, "home.sleep_comfort")]
    public async Task ANightAtHome_IsToldByTheBed_NotByTheWalls(int walls, int bed, string key)
    {
        _hero.HomeLevel = walls;
        _hero.BedLevel = bed;
        _hero.GameTimeMinutes = 22 * 60;
        // the engine's own upkeep, at most twice a minute, has just run: it is not part of what is told here
        var upkeep = typeof(GameEngine).GetField("lastPeriodicCheck", TownRig1324.F)!;
        var before = upkeep.GetValue(GameEngine.Instance);
        upkeep.SetValue(GameEngine.Instance, DateTime.Now.AddHours(1));
        string shown;
        try { shown = await Home("Z"); }
        finally { upkeep.SetValue(GameEngine.Instance, before); }
        var all = new[] { "home.sleep_straw", "home.sleep_cot", "home.sleep_wooden", "home.sleep_comfort" };
        all.Where(k => shown.Contains(Loc.Get(k).Trim())).Should().Equal(key);
    }

    // ---------- opening the marriage ----------

    private async Task<bool> Opens(int loveLevel, float adventurous, float jealousy)
    {
        var (npc, record) = TownRig1324.Wed(_hero, "Maelis");
        npc.Brain!.Personality.Adventurousness = adventurous;
        npc.Brain.Personality.Jealousy = jealousy;
        record.LoveLevel = loveLevel;
        string shown = await Home("P", "1", "6", "2");
        shown.Should().Contain(Loc.Get("home.poly_broach", "Maelis").Trim(), "the question was put");
        return record.AcceptsPolyamory;
    }

    // The scale: 20 on the wedding day, down to 1 with every kindness, up to 100 with every hurt.
    [Theory]
    [InlineData(5, true)] [InlineData(15, true)]
    [InlineData(16, false)] [InlineData(60, false)]
    public async Task AStrongBond_OpensTheMarriage_AWeakOneDoesNot(int loveLevel, bool opens) =>
        (await Opens(loveLevel, adventurous: 0.3f, jealousy: 0.45f)).Should().Be(opens);

    [Fact]
    public async Task AnAdventurousSpouse_OpensIt_WhateverTheBond() =>
        (await Opens(80, adventurous: 0.8f, jealousy: 0.2f)).Should().BeTrue();

    [Fact]
    public async Task AJealousSpouse_RefusesIt_HoweverStrongTheBond() =>
        (await Opens(1, adventurous: 0.3f, jealousy: 0.9f)).Should().BeFalse();

    // ---------- the news of a divorce ----------

    private int DivorceNews(NPC npc) => TownRig1324.News.Count(line =>
        line.Contains(Loc.Get("news.divorce", _hero.Name, npc.Name)) || line.Contains(Loc.Get("news.divorce", npc.Name, _hero.Name)));

    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task ADivorceAskedForAtHome_IsOneLineOfNews(bool inBothBooks)
    {
        var (npc, _) = TownRig1324.Wed(_hero, "Maelis");
        if (!inBothBooks) RelationshipSystem.GetOrCreateRelationship(_hero, npc).Relation1 = GameConfig.RelationLove;   // only the romance book knows the marriage
        await Home("P", "1", "6", "3", "Y");
        RomanceTracker.Instance.Spouses.Should().BeEmpty();
        DivorceNews(npc).Should().Be(1);
    }

    // The spouse walks out after a talk that went wrong, by a chance. The test calls that answer itself with the chance made certain.
    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task ADivorceTheSpouseAsksFor_IsOneLineOfNews(bool inBothBooks)
    {
        var (npc, record) = TownRig1324.Wed(_hero, "Maelis");
        if (!inBothBooks) RelationshipSystem.GetOrCreateRelationship(_hero, npc).Relation1 = GameConfig.RelationLove;
        record.LoveLevel = 90;
        await TownRig1324.Show(new HomeLocation(), _hero, "HandleSensitiveTopicRejection", new object?[] { npc, record, 1, 50f, "it" }, "A");
        RomanceTracker.Instance.Spouses.Should().BeEmpty();
        DivorceNews(npc).Should().Be(1);
    }
}
