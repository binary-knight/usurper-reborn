using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.25, Home: the third person of a night is of age and no relative of the player or of the spouse.</summary>
[Collection("SharedGameSingletons")]
public class HomeThirdPerson1325Tests : IDisposable
{
    private const string Date = "PlayHotwifingScene", Arrangement = "PlayCuckoldingScene";
    private readonly TownRig1324 _town = new();
    private readonly Character _hero = TownRig1324.Hero();
    private readonly NPC _spouse;
    private readonly Spouse _record;

    public HomeThirdPerson1325Tests()
    {
        FamilySystem.Instance.DeserializeChildren(new List<ChildData>());
        (_spouse, _record) = TownRig1324.Wed(_hero, "Ysolde");
    }

    public void Dispose() => _town.Dispose();

    private static NPC Man(string name, int level, double age = 25.5)
    {
        var npc = TownRig1324.Townsperson(name, level: level);
        npc.Sex = CharacterSex.Male;
        npc.Age = Math.Max(18, (int)age);   // the field can say 18 for a younger person until the next tick
        npc.BirthDate = DateTime.Now.AddHours(-age * GameConfig.NpcLifecycleHoursPerYear);
        return npc;
    }

    /// <summary>The third person the scene wrote down, or nobody.</summary>
    private async Task<(string Id, string Shown)> Chosen(string scene)
    {
        string shown = await TownRig1324.Show(new HomeLocation(), _hero, scene, new object?[] { _spouse, _record });
        return (RomanceTracker.Instance.CuckArrangements.SingleOrDefault()?.ThirdPartyId ?? "", shown);
    }

    private async Task Nobody(string scene)
    {
        int love = _record.LoveLevel;
        var (id, shown) = await Chosen(scene);
        id.Should().BeEmpty(shown);
        shown.Should().Contain(Loc.Get("home.alt_no_one_tonight"));
        _record.LoveLevel.Should().Be(love);
    }

    [Theory]
    [InlineData(Date), InlineData(Arrangement)]
    public async Task AGrownStranger_IsChosen(string scene)
    {
        var man = Man("Bram", 5);
        (await Chosen(scene)).Id.Should().Be(man.ID);
    }

    [Theory]
    [InlineData(Date), InlineData(Arrangement)]
    public async Task SomebodyUnderEighteen_IsNotChosen(string scene)
    {
        Man("Wren", 90, age: 16.5);
        await Nobody(scene);
    }

    [Theory]
    [InlineData(Date), InlineData(Arrangement)]
    public async Task AGrownChildOfThePlayer_IsNotChosen(string scene)
    {
        var son = Man("Edric", 90);
        son.FatherID = _hero.ID;
        son.FatherName = _hero.Name;
        FamilySystem.Instance.AreBloodRelated(_hero, son).Should().BeTrue();
        FamilySystem.Instance.AreBloodRelated(_spouse, son).Should().BeFalse("only the player's side is tried here");
        await Nobody(scene);
    }

    [Theory]
    [InlineData(Date), InlineData(Arrangement)]
    public async Task ARelativeOfTheSpouse_IsNotChosen(string scene)
    {
        var brother = Man("Osric", 90);
        foreach (var n in new[] { _spouse, brother }) { n.MotherName = "Hild"; n.FatherName = "Orm"; }
        FamilySystem.Instance.AreBloodRelated(_spouse, brother).Should().BeTrue();
        FamilySystem.Instance.AreBloodRelated(_hero, brother).Should().BeFalse("only the spouse's side is tried here");
        await Nobody(scene);
    }

    [Theory]
    [InlineData(Date), InlineData(Arrangement)]
    public async Task TheRule_ComesBeforeTheFiveHighest(string scene)
    {
        for (int i = 0; i < 5; i++) Man("Young" + i, 90, age: 16.5);
        var man = Man("Bram", 5);
        (await Chosen(scene)).Id.Should().Be(man.ID, "five who may not be chosen take no place from one who may");
    }
}
