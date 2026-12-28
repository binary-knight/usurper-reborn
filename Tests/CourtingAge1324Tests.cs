using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: only a person of 18 or more, and no relative, may be courted. The age is the one of the birth date
/// and the world's own clock. The Age field is not asked: an orphan the king releases at 16 carries 18 there
/// until the next tick of the world.
/// </summary>
[Collection("SharedGameSingletons")]
public partial class CourtingAge1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo SimField = typeof(WorldSimulator).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly FieldInfo TalkField = typeof(VisualNovelDialogueSystem).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly King? _kingBefore = CastleLocation.GetCurrentKing();
    private readonly object? _simBefore = SimField.GetValue(null);
    private readonly List<NPC> _rosterBefore = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly bool _pacingBefore = Pacing.Disabled;
    private readonly List<IntimateEncounter> _encountersBefore = RomanceTracker.Instance.EncounterHistory.ToList();
    private readonly List<Child> _childrenBefore = FamilySystem.Instance.AllChildren.ToList();
    private readonly List<string> _namesBefore = NPCNameRegistry.Export();
    private readonly List<string> _newsBefore = TodaysNews.ToList();
    private readonly HashSet<object> _relationsBefore = KeysOf("_instanceRelationships"), _gainsBefore = KeysOf("_instanceDailyGains");
    private readonly List<Lover> _loversBefore = RomanceTracker.Instance.CurrentLovers.ToList();
    private readonly ArchetypeTrackerData _archetypeBefore = ArchetypeTracker.Instance.Serialize();
    private readonly object? _talkBefore = TalkField.GetValue(null);   // the field and not Instance, which would make one
    private readonly WorldSimulator _sim = new();
    private readonly Character _hero = new()
    {
        Name1 = "tester", Name2 = "Corvane", Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 30, Age = 30,
        HP = 5000, MaxHP = 5000, BaseMaxHP = 5000, Mental = 100, Charisma = 50, AI = CharacterAI.Human, Gold = 1_000_000,
        Sex = CharacterSex.Male, Orientation = SexualOrientation.Bisexual,
    };

    private static List<string> TodaysNews => (List<string>)typeof(NewsSystem).GetField("_todaysNews", F)!.GetValue(NewsSystem.Instance)!;
    private static System.Collections.IDictionary Table(string field) =>
        (System.Collections.IDictionary)typeof(RelationshipSystem).GetField(field, F)!.GetValue(RelationshipSystem.Instance)!;
    private static HashSet<object> KeysOf(string field) => Table(field).Keys.Cast<object>().ToHashSet();
    private static void KeepOnly(string field, HashSet<object> before)
    {
        foreach (var key in KeysOf(field).Where(k => !before.Contains(k))) Table(field).Remove(key);
    }
    private static void PutBack<T>(List<T> list, List<T> before) { list.Clear(); list.AddRange(before); }

    public CourtingAge1324Tests()
    {
        Pacing.Disabled = true;
        SimField.SetValue(null, _sim);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
    }

    public void Dispose()
    {
        CastleLocation.SetKing(_kingBefore!);
        SimField.SetValue(null, _simBefore);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        NPCSpawnSystem.Instance.ActiveNPCs.AddRange(_rosterBefore);
        Pacing.Disabled = _pacingBefore;
        // what the king's screen, the relations and the private scene wrote into the systems every test shares
        PutBack(RomanceTracker.Instance.EncounterHistory, _encountersBefore);
        PutBack(RomanceTracker.Instance.CurrentLovers, _loversBefore);
        ArchetypeTracker.Instance.Deserialize(_archetypeBefore);
        TalkField.SetValue(null, _talkBefore);
        PutBack(FamilySystem.Instance.AllChildren, _childrenBefore);
        PutBack(TodaysNews, _newsBefore);
        KeepOnly("_instanceRelationships", _relationsBefore);
        KeepOnly("_instanceDailyGains", _gainsBefore);
        NPCNameRegistry.Reset();
        NPCNameRegistry.ReserveAll(_namesBefore);
    }

    private static DateTime BornYearsAgo(double years) => DateTime.Now.AddHours(-years * GameConfig.NpcLifecycleHoursPerYear);

    private T At<T>(T place, params string[] answers) where T : BaseLocation
    {
        var term = new TerminalEmulator(new LineStream(answers.Concat(Enumerable.Repeat("", 12))), new MemoryStream());
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(place, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(place, _hero);
        return place;
    }

    /// <summary>The king's own way: the orphanage screen, Commission, the first orphan, as a citizen.</summary>
    private async Task<NPC> ReleasedByTheKing(double years)
    {
        var king = King.CreateNewKing(_hero.Name2, CharacterAI.Human, CharacterSex.Male);
        king.Treasury = 1_000_000;
        king.Orphans.Add(new RoyalOrphan
        {
            Name = "Wrenna", Sex = CharacterSex.Female, IsRealOrphan = true, Race = CharacterRace.Human, Happiness = 100, Soul = 300,
            BirthDate = BornYearsAgo(years), BackgroundStory = "Both parents lost.",
        });
        CastleLocation.SetKing(king);
        var castle = At(new CastleLocation(), "C", "1", "N", "", "R");
        typeof(CastleLocation).GetField("playerIsKing", F)!.SetValue(castle, true);
        await (Task)typeof(CastleLocation).GetMethod("RoyalOrphanage", F)!.Invoke(castle, null)!;
        king.Orphans.Should().BeEmpty("the king released the orphan");
        var npc = NPCSpawnSystem.Instance.ActiveNPCs.Should().ContainSingle(n => n.Name2 == "Wrenna").Subject;
        MakeFond(npc);
        return npc;
    }

    /// <summary>Put by hand: a liking for anybody and a friendly relation, so that nothing but the rule keeps them off a list.</summary>
    private void MakeFond(NPC npc)
    {
        npc.EnsureSystemsInitialized();
        npc.Brain!.Personality!.Orientation = SexualOrientation.Bisexual;
        for (int i = 0; i < 12 && RelationshipSystem.GetRelationshipStatus(_hero, npc) > 40; i++)
            RelationshipSystem.UpdateRelationship(_hero, npc, 1, 1, false, true);
        RelationshipSystem.GetRelationshipStatus(_hero, npc).Should().BeLessOrEqualTo(40);
    }

    private NPC Townsperson(string name, double years)
    {
        var npc = new NPC
        {
            ID = "npc_" + name.ToLowerInvariant() + "_" + Guid.NewGuid().ToString("N")[..8], Name1 = name, Name2 = name, Sex = CharacterSex.Female,
            Age = (int)years, BirthDate = BornYearsAgo(years), Race = CharacterRace.Human, Class = CharacterClass.Cleric, Level = 12,
            HP = 200, MaxHP = 200, BaseMaxHP = 200, CurrentLocation = "Main Street", AI = CharacterAI.Computer,
        };
        NPCSpawnSystem.Instance.ActiveNPCs.Add(npc);
        MakeFond(npc);
        return npc;
    }

    private void Tick() => typeof(WorldSimulator).GetMethod("ProcessNPCAging", F)!.Invoke(_sim, null);

    /// <summary>The lists of Love Street that name this person now.</summary>
    private string ListsWith(NPC npc)
    {
        var street = At(new LoveStreetLocation());
        var found = new List<string>();
        string home = npc.CurrentLocation;
        if (street.PeopleToMingle().all.Contains(npc)) found.Add("mingle");
        npc.CurrentLocation = "Love Street";
        if (street.PeopleToMingle().here.Contains(npc)) found.Add("mingle here");
        npc.CurrentLocation = home;
        if (street.PeopleToDate().Any(p => p.id == npc.ID)) found.Add("date");
        if (street.PeopleForGifts().Contains(npc)) found.Add("gifts");
        if (street.SinglesInTown().Contains(npc)) found.Add("singles");
        return string.Join(", ", found);
    }

    private const string EveryList = "mingle, mingle here, date, gifts, singles";

    [Fact]
    public async Task AnOrphanReleasedAt16_IsOnNoList_BeforeTheTickAndAfterIt()
    {
        var npc = await ReleasedByTheKing(16.5);
        npc.Age.Should().Be(18, "the release writes 18 into the field");
        string before = ListsWith(npc);
        Tick();
        npc.Age.Should().Be(16, "the world counts from the birth date");
        string after = ListsWith(npc);
        $"before the tick: {before}; after it: {after}".Should().Be("before the tick: ; after it: ");
    }

    [Fact]
    public async Task TheSameOrphan_IsOnEveryList_OnceTheyAre18()
    {
        var npc = await ReleasedByTheKing(16.5);
        npc.BirthDate = npc.BirthDate.AddHours(-2 * GameConfig.NpcLifecycleHoursPerYear);   // two years of the world go by
        Tick();
        npc.Age.Should().Be(18);
        ListsWith(npc).Should().Be(EveryList);
    }

    [Fact]
    public void AGrownPerson_IsOnEveryList() => ListsWith(Townsperson("Maelis", 25.5)).Should().Be(EveryList);

    [Fact]
    public void AGrownChildOfThePlayer_IsOnNoList()
    {
        var child = Townsperson("Ysolde", 20.5);
        child.FatherName = child.OriginalFatherName = _hero.Name2;
        FamilySystem.Instance.IsAdultChildOf(child, _hero).Should().BeTrue();
        ListsWith(child).Should().BeEmpty();
    }

    /// <summary>
    /// The tests of this class put back what they wrote: the same state before one and after it, for the orphan's release,
    /// the short scene and the tie at Home, and for every door that writes, opened for a grown stranger. The lists that only
    /// read (love spells, church, royal marriage) are not walked here, and the file of the news is not looked at.
    /// </summary>
    [Fact]
    public async Task ThisClass_LeavesNothingBehind()
    {
        static string State() => $"roster {NPCSpawnSystem.Instance.ActiveNPCs.Count}, scenes {RomanceTracker.Instance.EncounterHistory.Count}, "
            + $"lovers {RomanceTracker.Instance.CurrentLovers.Count}, jealousy {RomanceTracker.Instance.JealousyLevels.Count}, "
            + $"children {FamilySystem.Instance.AllChildren.Count}, news {TodaysNews.Count}, relations {KeysOf("_instanceRelationships").Count}, "
            + $"gains {KeysOf("_instanceDailyGains").Count}, names {NPCNameRegistry.Count}, "
            + $"archetype {System.Text.Json.JsonSerializer.Serialize(ArchetypeTracker.Instance.Serialize())}, "
            + $"talk {(TalkField.GetValue(null) is { } talk ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(talk) : 0)}, "
            + $"king {CastleLocation.GetCurrentKing()?.Name}";
        string before = State();
        var one = new CourtingAge1324Tests();
        var npc = await one.ReleasedByTheKing(16.5);
        await IntimacySystem.Instance.ApplyIntimacyBenefitsOnly(one._hero, npc,
            new TerminalEmulator(new LineStream(Enumerable.Repeat("", 40)), new MemoryStream()));
        RomanceTracker.Instance.AddLover(npc.ID, 50, false).Should().BeTrue();
        State().Should().NotBe(before, "the test writes into the shared systems");
        one.Dispose();
        State().Should().Be(before);
        foreach (var (door, open) in GrownDoors)
        {
            one = new CourtingAge1324Tests();
            await open(one);
            State().Should().NotBe(before, "the door '{0}' writes into the shared systems", door);
            one.Dispose();
            State().Should().Be(before, "the door '{0}' is put back", door);
        }
    }

    [Fact]
    public async Task ThePrivateScene_DoesNotOpenForAnOrphanReleasedAt16()
    {
        var npc = await ReleasedByTheKing(16.5);
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 40)), new MemoryStream());
        await IntimacySystem.Instance.ApplyIntimacyBenefitsOnly(_hero, npc, term);
        _hero.IntimateEncountersToday.Should().Be(0);
        RomanceTracker.Instance.EncounterHistory.Should().NotContain(e => e.PartnerIds.Contains(npc.ID));
    }
}
