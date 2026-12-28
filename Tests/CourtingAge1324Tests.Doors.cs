using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the other doors to courting. Each holds for somebody of 16, before the tick and after it, and each has a
/// grown case beside it or in it, so that a door shut for everybody does not pass.
/// </summary>
public partial class CourtingAge1324Tests
{
    private const BindingFlags S = BindingFlags.NonPublic | BindingFlags.Static;

    /// <summary>A released orphan of 16 as the field shows them: 18 before the tick, 16 after it.</summary>
    private async Task<NPC> SixteenYearOld(bool ticked)
    {
        var npc = await ReleasedByTheKing(16.5);
        if (ticked) Tick();
        npc.Age.Should().Be(ticked ? 16 : 18);
        return npc;
    }

    private async Task<string> Shown(BaseLocation place, string method, object?[] args, params string[] answers)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(answers.Concat(Enumerable.Repeat("", 12))), output);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(place, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(place, _hero);
        await (Task)place.GetType().GetMethod(method, F)!.Invoke(place, args)!;
        term.StreamWriterInternal?.Flush();
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private string TalkOptions(NPC npc, RomanceRelationType type)
    {
        var talk = new VisualNovelDialogueSystem();
        typeof(VisualNovelDialogueSystem).GetField("player", F)!.SetValue(talk, _hero);
        var options = (List<ConversationOption>)typeof(VisualNovelDialogueSystem).GetMethod("BuildConversationOptions", F)!
            .Invoke(talk, new object[] { npc, 20, type })!;
        var romantic = new[] { ConversationType.Flirt, ConversationType.Confess, ConversationType.Intimate, ConversationType.Proposition, ConversationType.Propose };
        return string.Join(", ", options.Select(o => o.Type).Where(romantic.Contains));
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheTalkWindow_OffersNoCourting(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        $"stranger: {TalkOptions(npc, RomanceRelationType.None)}; lover: {TalkOptions(npc, RomanceRelationType.Lover)}"
            .Should().Be("stranger: ; lover: ");
    }

    [Fact]
    public void TheTalkWindow_OffersItToAGrownStranger()
    {
        var npc = Townsperson("Maelis", 25.5);
        TalkOptions(npc, RomanceRelationType.None).Should().Contain("Flirt");
        TalkOptions(npc, RomanceRelationType.Lover).Should().Contain("Intimate").And.Contain("Proposition").And.Contain("Propose");
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheLoveSpells_DoNotNameThem(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        var grown = Townsperson("Maelis", 25.5);
        _hero.Mana = _hero.MaxMana = 5000; _hero.Level = 100; _hero.Gold = 100_000_000;
        string text = await Shown(new MagicShopLocation(), "CastLoveSpell", new object[] { _hero }, "1", "0");   // the picker asks again on an empty answer, so it is left by 0
        text.Should().Contain(grown.Name2, "a grown stranger stands on the list").And.NotContain(npc.Name2);
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheChurch_DoesNotNameThem(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        var grown = Townsperson("Maelis", 25.5);
        foreach (var n in new[] { npc, grown })   // put by hand: both sides in love
        {
            var both = RelationshipSystem.GetOrCreateRelationship(_hero, n);
            both.Relation1 = both.Relation2 = GameConfig.RelationLove;
        }
        var church = At(new ChurchLocation());
        var names = ((List<NPC>)typeof(ChurchLocation).GetMethod("GetEligibleMarriageCandidates", F)!.Invoke(church, null)!).Select(n => n.Name2);
        names.Should().Equal(grown.Name2);
    }

    /// <summary>Asked without love between them, so that no wedding happens: the answer tells which test came first.</summary>
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task AWedding_IsRefusedForTheirAge(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        _hero.IntimacyActs = 1;
        RelationshipSystem.PerformMarriage(_hero, npc, out string answer).Should().BeFalse();
        answer.Should().Be(Loc.Get("relationship.marry_age", GameConfig.MinimumAgeToMarry));
    }

    /// <summary>The same question about a grown stranger gets past the age and is refused for want of love.</summary>
    [Fact]
    public void AWedding_IsNotRefusedForTheAgeOfAGrownStranger()
    {
        _hero.IntimacyActs = 1;
        RelationshipSystem.PerformMarriage(_hero, Townsperson("Maelis", 25.5), out string answer).Should().BeFalse();
        answer.Should().Be(Loc.Get("relationship.marry_not_in_love"));
    }

    /// <summary>The list asks for level 10, and a released orphan begins at 1: the level is put by hand.</summary>
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheRoyalMarriage_DoesNotNameThem(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        npc.Level = 12;
        var grown = Townsperson("Maelis", 25.5);
        string text = await Shown(new CastleLocation(), "ArrangeRoyalMarriage", Array.Empty<object>(), "0");
        text.Should().Contain(grown.Name2).And.NotContain(npc.Name2);
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Home_DoesNotNameThemAsAPartner(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        var grown = Townsperson("Maelis", 25.5);
        RomanceTracker.Instance.AddLover(npc.ID, 50, false).Should().BeTrue();   // a tie that stood before the rule
        RomanceTracker.Instance.AddLover(grown.ID, 50, false).Should().BeTrue();
        string text = await Shown(new HomeLocation(), "SpendTimeWithSpouse", Array.Empty<object>(), "0");
        text.Should().Contain(grown.Name2);
        string dates = string.Join(", ", At(new LoveStreetLocation()).PeopleToDate().Select(p => p.name));
        $"home names them: {text.Contains(npc.Name2)}; dates: {dates}".Should().Be($"home names them: False; dates: {grown.Name}");
    }

    private static TerminalEmulator Quiet() => new(new LineStream(Enumerable.Repeat("", 40)), new MemoryStream());

    /// <summary>How many scenes the hero had today, and the kinds on record that name this person.</summary>
    private string Scenes(NPC npc) => $"today: {_hero.IntimateEncountersToday}; recorded: "
        + string.Join(", ", RomanceTracker.Instance.EncounterHistory.Where(e => e.PartnerIds.Contains(npc.ID)).Select(e => e.Type));

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheLongPrivateScene_DoesNotOpen(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        _hero.SkipIntimateScenes = true;   // the player's own setting: the scene is told in one page
        await IntimacySystem.Instance.StartIntimateScene(_hero, npc, Quiet());
        Scenes(npc).Should().Be("today: 0; recorded: ");
    }

    /// <summary>The group on its own, with a grown person first in it.</summary>
    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheGroup_DoesNotOpenWithThemInIt(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        _hero.SkipIntimateScenes = true;
        await IntimacySystem.Instance.StartGroupScene(_hero, new List<NPC> { Townsperson("Maelis", 25.5), npc }, Quiet());
        Scenes(npc).Should().Be("today: 0; recorded: ");
    }

    [Fact]
    public async Task TheLongPrivateScene_OpensForAGrownStranger()
    {
        var npc = Townsperson("Maelis", 25.5);
        _hero.SkipIntimateScenes = true;
        await IntimacySystem.Instance.StartIntimateScene(_hero, npc, Quiet());
        Scenes(npc).Should().Be("today: 1; recorded: Solo");
    }

    [Fact]
    public async Task TheGroup_OpensForGrownStrangers()
    {
        var npc = Townsperson("Maelis", 25.5);
        _hero.SkipIntimateScenes = true;
        await IntimacySystem.Instance.StartGroupScene(_hero, new List<NPC> { Townsperson("Ysolde", 25.5), npc }, Quiet());
        Scenes(npc).Should().Be("today: 1; recorded: Group");
    }

    [Fact]
    public async Task TheShortPrivateScene_OpensForAGrownStranger()
    {
        var npc = Townsperson("Maelis", 25.5);
        await IntimacySystem.Instance.ApplyIntimacyBenefitsOnly(_hero, npc, Quiet());
        Scenes(npc).Should().Be("today: 1; recorded: Solo");
    }

    /// <summary>What the townspeople's own match and affair say about this person, asked by a grown man.</summary>
    private string AskedByASuitor(NPC npc)
    {
        var suitor = Townsperson("Tavish", 25.5);
        suitor.Sex = CharacterSex.Male;
        suitor.Brain!.Personality!.Gender = GenderIdentity.Male;
        npc.Brain!.Personality!.Gender = GenderIdentity.Female;
        bool wed = (bool)typeof(EnhancedNPCBehaviors).GetMethod("IsCompatibleForMarriage", S)!.Invoke(null, new object[] { suitor, npc })!;
        var affair = (NPC?)typeof(WorldSimulator).GetMethod("FindAffairPartner", F)!.Invoke(_sim, new object[] { suitor });
        return $"wed: {wed}; affair: {affair?.Name2}";
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Townspeople_AreNotMatchedWithThem(bool ticked) =>
        AskedByASuitor(await SixteenYearOld(ticked)).Should().Be("wed: False; affair: ");

    [Fact]
    public void Townspeople_AreMatchedWithAGrownStranger() =>
        AskedByASuitor(Townsperson("Maelis", 25.5)).Should().Be("wed: True; affair: Maelis");

    /// <summary>Who comes to the hero for help with a liking for this person; the liking is put by hand.</summary>
    private string AsksTheMatchmaker(NPC npc)
    {
        var suitor = Townsperson("Tavish", 25.5);
        foreach (var name in new[] { _hero.Name2, npc.Name2 }) suitor.Memory!.CharacterImpressions[name] = 0.9f;
        suitor.Brain!.Memory!.CharacterImpressions[npc.Name2] = 0.9f;
        var found = ((NPCPetitionSystem.PetitionType, NPC)?)typeof(NPCPetitionSystem).GetMethod("TryMatchmakerRequest", F)!
            .Invoke(new NPCPetitionSystem(), new object[] { _hero, GameLocation.MainStreet, new List<NPC> { suitor } });
        return found == null ? "nobody" : $"{found.Value.Item2.Name2} about {npc.Name2}";
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheMatchmaker_BringsNobodyToThem(bool ticked) =>
        AsksTheMatchmaker(await SixteenYearOld(ticked)).Should().Be("nobody");

    [Fact]
    public void TheMatchmaker_IsAskedAboutAGrownStranger() =>
        AsksTheMatchmaker(Townsperson("Maelis", 25.5)).Should().Be("Tavish about Maelis");

    // ---------- the townsperson's own visit ----------

    /// <summary>The roll that looks for company in Love Street, and the first of the people found there.</summary>
    private sealed class LooksForCompany : Random
    {
        public override double NextDouble() => 0.9;
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    private void Visit(NPC npc)
    {
        typeof(WorldSimulator).GetField("random", F)!.SetValue(_sim, new LooksForCompany());
        typeof(WorldSimulator).GetMethod("NPCVisitLoveStreet", F)!.Invoke(_sim, new object[] { npc });
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheyDoNotGoToLoveStreetThemselves(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        Visit(npc);
        npc.CurrentLocation.Should().NotBe("Love Street");
    }

    [Fact]
    public void AGrownTownsperson_GoesToLoveStreet()
    {
        var npc = Townsperson("Maelis", 25.5);
        Visit(npc);
        npc.CurrentLocation.Should().Be("Love Street");
    }

    /// <summary>A grown visitor meets the one person who stands there already (put there by hand): what they think of them before and after.</summary>
    private string MetByAVisitor(NPC npc)
    {
        npc.CurrentLocation = "Love Street";
        var visitor = Townsperson("Tavish", 25.5);
        int before = RelationshipSystem.GetRelationshipStatus(visitor, npc);
        Visit(visitor);
        return RelationshipSystem.GetRelationshipStatus(visitor, npc) == before ? "nothing" : "closer";
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task AVisitor_DoesNotMeetThemThere(bool ticked) => MetByAVisitor(await SixteenYearOld(ticked)).Should().Be("nothing");

    [Fact]
    public void AVisitor_MeetsAGrownStrangerThere() => MetByAVisitor(Townsperson("Maelis", 25.5)).Should().Be("closer");

    // ---------- the gossip's Investigate ----------

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Investigate_DoesNotNameThem(bool ticked)
    {
        var npc = await SixteenYearOld(ticked);
        var grown = Townsperson("Maelis", 25.5);
        string text = await Shown(new LoveStreetLocation(), "GossipInvestigate", Array.Empty<object>(), "0");
        text.Should().Contain(grown.Name2).And.NotContain(npc.Name2);
    }

    // ---------- the wider kin: a grandchild ----------

    /// <summary>A grown grandchild of the hero, through a grown child who lives in the town.</summary>
    private NPC Grandchild()
    {
        var child = Townsperson("Ysolde", 45.5);
        child.FatherName = child.OriginalFatherName = _hero.Name2;
        var npc = Townsperson("Maelis", 25.5);
        npc.MotherName = npc.OriginalMotherName = child.Name2;
        FamilySystem.Instance.IsAdultChildOf(npc, _hero).Should().BeFalse();
        return npc;
    }

    [Fact]
    public void AGrownGrandchild_IsOnNoList_AndTheTalkWindowOffersNoCourting()
    {
        var npc = Grandchild();
        $"lists: {ListsWith(npc)}; stranger: {TalkOptions(npc, RomanceRelationType.None)}; lover: {TalkOptions(npc, RomanceRelationType.Lover)}"
            .Should().Be("lists: ; stranger: ; lover: ");
    }

    // ---------- people without a birth date ----------

    /// <summary>
    /// Somebody of a fresh town, built by the game's own builder: it writes an age of 18 to 49 and no birth date. Story
    /// characters come from there too. A save and a load give both a birth date.
    /// </summary>
    private NPC OfAFreshTown(bool story)
    {
        var template = UsurperRemake.Data.ClassicNPCs.GetClassicNPCs().First(t => string.IsNullOrEmpty(t.StoryRole) != story);
        var npc = (NPC)typeof(NPCSpawnSystem).GetMethod("CreateNPCFromTemplate", F)!.Invoke(NPCSpawnSystem.Instance, new object[] { template })!;
        npc.IsStoryNPC.Should().Be(story);
        npc.BirthDate.Should().Be(DateTime.MinValue);
        npc.Age.Should().BeInRange(18, 49);
        NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
        MakeFond(npc);
        return npc;
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public void SomebodyOfAFreshTown_IsOnEveryList_AndTheTalkWindowOffersCourting(bool story)
    {
        var npc = OfAFreshTown(story);
        ListsWith(npc).Should().Be(EveryList);
        TalkOptions(npc, RomanceRelationType.Lover).Should().Contain("Flirt").And.Contain("Intimate").And.Contain("Propose");
    }

    /// <summary>Put by hand: no builder of the game gives anybody of the town such an age without a birth date.</summary>
    [Theory] [InlineData(16)] [InlineData(0)]
    public void WithoutABirthDate_TheAgeWrittenDownCounts(int age)
    {
        var npc = OfAFreshTown(true);
        npc.Age = age;
        ListsWith(npc).Should().BeEmpty();
    }

    /// <summary>Every door of this class that writes, once with a grown stranger, for ThisClass_LeavesNothingBehind.</summary>
    private static readonly (string door, Func<CourtingAge1324Tests, Task> open)[] GrownDoors =
    {
        ("talk window", t => { t.TheTalkWindow_OffersItToAGrownStranger(); return Task.CompletedTask; }),
        ("wedding", t => { t.AWedding_IsNotRefusedForTheAgeOfAGrownStranger(); return Task.CompletedTask; }),
        ("long scene", t => t.TheLongPrivateScene_OpensForAGrownStranger()),
        ("group", t => t.TheGroup_OpensForGrownStrangers()),
        ("short scene", t => t.TheShortPrivateScene_OpensForAGrownStranger()),
        ("townspeople", t => { t.Townspeople_AreMatchedWithAGrownStranger(); return Task.CompletedTask; }),
        ("matchmaker", t => { t.TheMatchmaker_IsAskedAboutAGrownStranger(); return Task.CompletedTask; }),
        ("visit", t => { t.AVisitor_MeetsAGrownStrangerThere(); return Task.CompletedTask; }),
        ("fresh town", t => { t.OfAFreshTown(false); return Task.CompletedTask; }),
        ("petition", t => t.ThePetition_OffersItWithAGrownStranger()),
    };
}
