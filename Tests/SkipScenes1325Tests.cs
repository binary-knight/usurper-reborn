using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.25: with Skip Intimate Scenes on, Love Street's paid nights and Home's two nights with a third person show one line. What they cost and give stays.</summary>
[Collection("SharedGameSingletons")]
public class SkipScenes1325Tests : IDisposable
{
    private const string Partner = "Marn", Date = "PlayHotwifingScene", Arrangement = "PlayCuckoldingScene";
    private readonly TownRig1324 _town = new();
    private readonly Character _hero = TownRig1324.Hero();

    public SkipScenes1325Tests() => FamilySystem.Instance.DeserializeChildren(new List<ChildData>());

    public void Dispose() => _town.Dispose();

    /// <summary>Every text of the paid scenes, as it stands on the screen.</summary>
    private static List<string> PaidTexts() =>
        (from part in new[] { "scene_opening", "scene_tension", "scene_aftermath", "basic_scene", "basic_climax", "standard_scene", "highend_scene", "premium_scene" }
         from n in Enumerable.Range(1, 20)
         let key = $"love_street.{part}{n}"
         let text = Loc.Get(key, Partner)
         where text != key
         select text).ToList();

    private Task<string> PaidNight(long price) =>
        TownRig1324.Show(new LoveStreetLocation(), _hero, "ShowIntimateEncounter", new object?[] { Partner, "Human", price, 0f });

    [Theory]
    [InlineData(1000L), InlineData(20000L), InlineData(50000L), InlineData(150000L)]
    public async Task APaidNight_IsOneLine_WithTheSettingOn(long price)
    {
        PaidTexts().Count.Should().BeGreaterThan(45, "the check must know the scenes it looks for");
        _hero.SkipIntimateScenes = true;
        string shown = await PaidNight(price);
        shown.Should().Contain(Loc.Get("intimacy.skip_paid", Partner));
        PaidTexts().Where(shown.Contains).Should().BeEmpty();
    }

    [Theory]
    [InlineData(1000L), InlineData(20000L), InlineData(50000L), InlineData(150000L)]
    public async Task APaidNight_IsToldInFull_WithTheSettingOff(long price)
    {
        string shown = await PaidNight(price);
        shown.Should().NotContain(Loc.Get("intimacy.skip_paid", Partner));
        PaidTexts().Count(shown.Contains).Should().BeGreaterThanOrEqualTo(5, shown);
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public async Task APaidNight_CostsAndGivesTheSame(bool skip)
    {
        _hero.SkipIntimateScenes = skip;
        long xp = _hero.Experience, dark = _hero.Darkness;
        await PaidNight(1000);
        (_hero.Experience - xp).Should().BeInRange(5 * _hero.Level, 29 * _hero.Level);
        _hero.Darkness.Should().BeGreaterThan(dark);
        _hero.LoveStreetVisitsToday.Should().Be(1);
        RomanceTracker.Instance.EncounterHistory.Should().ContainSingle(e => e.PartnerIds.Contains("courtesan_" + Partner));
    }

    private async Task<(string Shown, int LoveGained, string Third)> HomeNight(string scene, bool skip)
    {
        _hero.SkipIntimateScenes = skip;
        var (spouse, record) = TownRig1324.Wed(_hero, "Ysolde");
        var man = TownRig1324.Townsperson("Bram");
        man.Sex = CharacterSex.Male;
        record.LoveLevel = 40;
        string shown = await TownRig1324.Show(new HomeLocation(), _hero, scene, new object?[] { spouse, record });
        RomanceTracker.Instance.CuckArrangements.Should().ContainSingle(a => a.PrimaryPartnerId == spouse.ID && a.ThirdPartyId == man.ID);
        return (shown, 40 - record.LoveLevel, man.Name);
    }

    [Theory]
    [InlineData(Date, 3, "home.hw_bond_deepened", "home.hw_the_fire", "home.reclamation"), InlineData(Arrangement, 1, "home.cuck_new_chapter", "home.cuck_first_kiss", "home.take_your_place")]
    public async Task ANightWithAThirdPerson_IsOneLine_WithTheSettingOn(string scene, int love, string end, string told, string heading)
    {
        var (shown, gained, third) = await HomeNight(scene, skip: true);
        shown.Should().Contain(Loc.Get("intimacy.skip_third_person", "Ysolde", third)).And.Contain(Loc.Get(end));
        shown.Should().NotContain(Loc.Get(told)).And.NotContain(Loc.Get(heading));
        shown.Split('\n').Count(l => l.Trim().Length > 0).Should().BeLessThan(10, shown);
        gained.Should().Be(love);
    }

    [Theory]
    [InlineData(Date, 3, "home.hw_bond_deepened", "home.hw_the_fire", "home.reclamation"), InlineData(Arrangement, 1, "home.cuck_new_chapter", "home.cuck_first_kiss", "home.take_your_place")]
    public async Task ANightWithAThirdPerson_IsToldInFull_WithTheSettingOff(string scene, int love, string end, string told, string heading)
    {
        var (shown, gained, third) = await HomeNight(scene, skip: false);
        shown.Should().NotContain(Loc.Get("intimacy.skip_third_person", "Ysolde", third));
        shown.Should().Contain(Loc.Get(told)).And.Contain(Loc.Get(heading)).And.Contain(Loc.Get(end));
        gained.Should().Be(love);
    }

    [Theory]
    [InlineData("en"), InlineData("es"), InlineData("fr"), InlineData("hu"), InlineData("it"), InlineData("zh")]
    public void BothLines_AreThere_InEachLanguage(string lang)
    {
        Loc.GetIn(lang, "intimacy.skip_paid").Should().NotBe("intimacy.skip_paid").And.Contain("{0}");
        Loc.GetIn(lang, "intimacy.skip_third_person").Should().NotBe("intimacy.skip_third_person").And.Contain("{0}").And.Contain("{1}");
        if (lang != "en") Loc.GetIn(lang, "intimacy.skip_paid").Should().NotBe(Loc.GetIn("en", "intimacy.skip_paid"));
    }
}
