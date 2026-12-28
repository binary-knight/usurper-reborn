using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: townspeople who marry each other stand in the marriage registry alone, and five scenes looked for the husband
/// or wife in the relation records alone. Three of them ask the registry too now: the troubled marriage, the dying wish and
/// the scrying. The couple here is wed by the world's own pass (ProcessNPCRelationships). With recordToo a relation record of
/// the same marriage is laid beside the registry by hand: the scene then ran before 1.3.24 as well, which shows that nothing
/// but the lookup kept it shut.
///
/// Two sleep on for a couple of the world, on purpose. The jealous husband or wife in the street: a fight does not end the
/// visits (no fight lowers the suspicion, so the same person could come again and again), and Deny and Admit cool the player's
/// first affair, whichever it is, and not the one at hand. The memory of an affair: it takes 0.9 from the betrayed partner's
/// opinion of the player, and where the player once beat them or murdered before their eyes that opens a grudge fight.
///
/// The petitions start at CheckForPetition, which every place calls on entry; the entry itself is not walked. Called directly:
/// the scrying (the shop's menu is not walked) and ProcessAffairAttempt (the talk is not walked). Every roll is pinned. Single
/// player, a town of two to four, so the roster is too small to prove anybody gone.
///
/// The troubled marriage is walked to each of its seven ends. The scene decides by one roll of its own dice, 0 to 99, which
/// must fall below a chance of at most 75: the lowest roll is always the good end, the highest always the bad one.
/// </summary>
[Collection("SharedGameSingletons")]
public class NpcMarriages1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags S = BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly FieldInfo WorldDice = typeof(EnhancedNPCBehaviors).GetField("random", S)!;
    private static readonly FieldInfo WeddingDice = typeof(RelationshipSystem).GetField("_random", S)!;
    private static readonly FieldInfo StreetMoves = typeof(StreetEncounterSystem).GetField("_consequenceLocationChanges", S)!;
    private static readonly FieldInfo StreetLast = typeof(StreetEncounterSystem).GetField("_lastConsequenceTime", S)!;
    private static readonly FieldInfo KingField = typeof(CastleLocation).GetField("currentKing", S)!;

    /// <summary>Every draw is decided here: whole numbers by the rule given, fractions from the list and then 0.</summary>
    private sealed class Pinned : Random
    {
        private readonly bool _highest;
        private readonly Queue<double> _fractions;
        public Pinned(bool highest, params double[] fractions) { _highest = highest; _fractions = new Queue<double>(fractions); }
        public override int Next() => 0;
        public override int Next(int maxValue) => Next(0, maxValue);
        public override int Next(int minValue, int maxValue) => _highest ? Math.Max(minValue, maxValue - 1) : minValue;
        public override long NextInt64() => 0;
        public override long NextInt64(long maxValue) => 0;
        public override long NextInt64(long minValue, long maxValue) => minValue;
        public override double NextDouble() => _fractions.Count > 0 ? _fractions.Dequeue() : 0;
        public override float NextSingle() => (float)NextDouble();
        protected override double Sample() => NextDouble();
    }

    private readonly object? _worldDiceBefore = WorldDice.GetValue(null), _weddingDiceBefore = WeddingDice.GetValue(null);
    private readonly object? _movesBefore = StreetMoves.GetValue(null), _lastBefore = StreetLast.GetValue(null);
    private readonly object? _kingBefore = KingField.GetValue(null);
    private readonly DateTime _worldEncounterBefore = NPCPetitionSystem.LastWorldEncounterTime;
    private readonly bool _pacingBefore = Pacing.Disabled;
    private readonly List<NPC> _rosterBefore = NPCSpawnSystem.Instance.ActiveNPCs.ToList();
    private readonly List<NPCMarriageData> _marriagesBefore = NPCMarriageRegistry.Instance.GetAllMarriages();
    private readonly List<AffairState> _affairsBefore = NPCMarriageRegistry.Instance.GetAllAffairs();
    private readonly List<Spouse> _spousesBefore = RomanceTracker.Instance.Spouses.ToList();
    private readonly ArchetypeTrackerData _archetypeBefore = ArchetypeTracker.Instance.Serialize();
    private readonly List<string> _newsBefore = TodaysNews.ToList();
    private readonly HashSet<object> _relationsBefore = KeysOf("_instanceRelationships"), _gainsBefore = KeysOf("_instanceDailyGains");
    private readonly (long Births, long Deaths, long Marriages) _countsBefore = WorldSnapshotCounters.TakeAndReset();

    private readonly Character _hero = new()
    {
        ID = "h1324_hero", Name1 = "h1324", Name2 = "Hseducer", Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 30,
        Age = 30, HP = 5000, MaxHP = 5000, BaseMaxHP = 5000, Mental = 100, Charisma = 50, AI = CharacterAI.Human, Gold = 1_000_000,
        Sex = CharacterSex.Male, Orientation = SexualOrientation.Bisexual, IntimacyActs = 1,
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

    public NpcMarriages1324Tests()
    {
        Pacing.Disabled = true;
        KingField.SetValue(null, null);
        NPCSpawnSystem.Instance.ActiveNPCs.Clear();
        NPCMarriageRegistry.Instance.Reset();
        RomanceTracker.Instance.Spouses.Clear();
        WeddingDice.SetValue(null, new Pinned(false));
    }

    public void Dispose()
    {
        WorldDice.SetValue(null, _worldDiceBefore);
        WeddingDice.SetValue(null, _weddingDiceBefore);
        StreetMoves.SetValue(null, _movesBefore);
        StreetLast.SetValue(null, _lastBefore);
        KingField.SetValue(null, _kingBefore);
        NPCPetitionSystem.LastWorldEncounterTime = _worldEncounterBefore;
        Pacing.Disabled = _pacingBefore;
        PutBack(NPCSpawnSystem.Instance.ActiveNPCs, _rosterBefore);
        NPCMarriageRegistry.Instance.RestoreMarriages(_marriagesBefore);
        NPCMarriageRegistry.Instance.RestoreAffairs(_affairsBefore);
        PutBack(RomanceTracker.Instance.Spouses, _spousesBefore);
        ArchetypeTracker.Instance.Deserialize(_archetypeBefore);
        PutBack(TodaysNews, _newsBefore);
        KeepOnly("_instanceRelationships", _relationsBefore);
        KeepOnly("_instanceDailyGains", _gainsBefore);
        WorldSnapshotCounters.TakeAndReset();
        WorldSnapshotCounters.GiveBack(_countsBefore.Births, _countsBefore.Deaths, _countsBefore.Marriages);
    }

    // ---------- the town ----------

    private static NPC Townsperson(string name, CharacterSex sex, int years = 30, int? place = null)
    {
        var npc = new NPC
        {
            ID = "h1324_" + Guid.NewGuid().ToString("N")[..10], Name1 = name, Name2 = name, Sex = sex, Age = years,
            BirthDate = DateTime.Now.AddHours(-(years + 0.5) * GameConfig.NpcLifecycleHoursPerYear),
            Race = CharacterRace.Human, Class = CharacterClass.Cleric, Level = 28, HP = 900, MaxHP = 900, BaseMaxHP = 900,
            CurrentLocation = "Main Street", AI = CharacterAI.Computer,
            Personality = new PersonalityProfile
            {
                Orientation = SexualOrientation.Bisexual, RelationshipPref = RelationshipPreference.Monogamous,
                Gender = sex == CharacterSex.Female ? GenderIdentity.Female : GenderIdentity.Male, Commitment = 0.5f, Romanticism = 0.5f,
            },
        };
        npc.EnsureSystemsInitialized();
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        roster.Insert(place ?? roster.Count, npc);
        return npc;
    }

    /// <summary>Two townspeople, wed by the pass of the world over its people.</summary>
    private static (NPC wife, NPC husband) Couple(bool recordToo, int wifesAge = 30)
    {
        var wife = Townsperson("Townwife", CharacterSex.Female, wifesAge);
        var husband = Townsperson("Townman", CharacterSex.Male);
        // the wedding's roll succeeds; the two after it (a new friend, a new enemy) do not
        WorldDice.SetValue(null, new Pinned(false, 0, 0.999, 0.999));
        EnhancedNPCBehaviors.ProcessNPCRelationships(wife, NPCSpawnSystem.Instance.ActiveNPCs);
        (wife.IsMarried && husband.IsMarried).Should().BeTrue("the world wed them");
        wife.SpouseName.Should().Be(husband.Name2);
        NPCMarriageRegistry.Instance.GetSpouseId(wife.ID).Should().Be(husband.ID);
        NPCMarriageRegistry.Instance.GetSpouseId(husband.ID).Should().Be(wife.ID);
        RelationshipSystem.AreMarried(wife, husband).Should().BeFalse("the world writes no relation record");
        if (recordToo) Record(wife, husband);
        return (wife, husband);
    }

    /// <summary>The relation record of a marriage, laid down by hand.</summary>
    private static void Record(Character one, Character other)
    {
        var tie = RelationshipSystem.GetOrCreateRelationship(one, other);
        tie.Relation1 = tie.Relation2 = GameConfig.RelationMarried;
    }

    private static void Remembers(NPC who, MemoryType what, string whom) =>
        who.Memory!.RecordEvent(new MemoryEvent { Type = what, InvolvedCharacter = whom, Description = "test", Importance = 0.5f });

    /// <summary>The hero courts a married person twice, clumsily: 24 and 24 of suspicion, and 40 is the line.</summary>
    private void CourtClumsily(NPC married)
    {
        WorldDice.SetValue(null, new Pinned(true, 0.9, 0.1, 0.9, 0.1));
        for (int i = 0; i < 2; i++)
            EnhancedNPCBehaviors.ProcessAffairAttempt(married, _hero, 0.3f).SpouseNoticed.Should().BeTrue();
        NPCMarriageRegistry.Instance.GetAffair(married.ID, _hero.ID)!.SpouseSuspicion.Should().Be(48);
    }

    // ---------- the scenes ----------

    private static (TerminalEmulator term, Func<string> text) Screen(params string[] answers)
    {
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(answers.Concat(Enumerable.Repeat("", 12))), output);
        return (term, () =>
        {
            term.StreamWriterInternal?.Flush();
            return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Trim('\uFEFF');
        });
    }

    /// <summary>As many moves through the town as a reckoning needs. The hero owns up (A), so no fight begins.</summary>
    private async Task<(bool came, string text)> WalkTheStreets()
    {
        StreetMoves.SetValue(null, 0);
        StreetLast.SetValue(null, DateTime.MinValue);
        NPCPetitionSystem.LastWorldEncounterTime = DateTime.MinValue;
        var street = new StreetEncounterSystem();
        typeof(StreetEncounterSystem).GetField("_random", F)!.SetValue(street, new Pinned(false));
        var (term, text) = Screen("A");
        bool came = false;
        for (int i = 0; i < GameConfig.MinMovesBetweenConsequences; i++)
            came |= (await street.CheckForConsequenceEncounter(_hero, GameLocation.MainStreet, term)).EncounterOccurred;
        return (came, text());
    }

    /// <summary>As many moves as a petition needs, with one answer to whoever comes.</summary>
    private async Task<string> WaitForAPetition(string answer, bool highest = false)
    {
        NPCPetitionSystem.LastWorldEncounterTime = DateTime.MinValue;
        var petitions = new NPCPetitionSystem();
        typeof(NPCPetitionSystem).GetField("_random", F)!.SetValue(petitions, new Pinned(highest));
        var (term, text) = Screen(answer);
        for (int i = 0; i < GameConfig.PetitionMinLocationChanges; i++)
            await petitions.CheckForPetition(_hero, GameLocation.MainStreet, term);
        return text();
    }

    /// <summary>The scrying at the magic shop, on the person given or the first of the list, which has the order of the town.</summary>
    private async Task<string> Scry(NPC? who = null)
    {
        var shop = new MagicShopLocation();
        var (term, text) = Screen(who == null ? "1" : (NPCSpawnSystem.Instance.ActiveNPCs.IndexOf(who) + 1).ToString());
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(shop, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(shop, _hero);
        await (Task)typeof(MagicShopLocation).GetMethod("ScryNPC", F)!.Invoke(shop, new object[] { _hero })!;
        string shown = text();
        shown.Should().Contain(Loc.Get("magic_shop.scry_alive"), "the reading began");
        return shown;
    }

    private static string MarriedTo(string name) => $"{Loc.Get("magic_shop.scry_married_to")} {name}";

    // ---------- the five scenes ----------

    private const string PartnerSleeps = "the betrayed partner of a couple of the world sleeps until the owner has decided";

    [Fact]
    public void Affair_TheHusbandOfACoupleOfTheWorld_RemembersNothing()
    {
        var (wife, husband) = Couple(recordToo: false);
        CourtClumsily(wife);
        husband.Memory!.HasMemoryOfEvent(MemoryType.Betrayed, _hero.Name2).Should().BeFalse(PartnerSleeps);
        husband.Memory!.GetCharacterImpression(_hero.Name2).Should().Be(0);
    }

    /// <summary>The twin, as it was before 1.3.24: where a relation record names the couple, he remembers.</summary>
    [Fact]
    public void Affair_TheHusbandOfARecordedCouple_RemembersAsBefore()
    {
        var (wife, husband) = Couple(recordToo: true);
        CourtClumsily(wife);
        husband.Memory!.HasMemoryOfEvent(MemoryType.Betrayed, _hero.Name2).Should().BeTrue();
    }

    /// <summary>
    /// The street scene sleeps for a couple of the world (see the class). The dice would let him come, by this scene and by
    /// the grudge rolled before it.
    /// </summary>
    [Fact]
    public async Task Street_TheHusbandOfACoupleOfTheWorld_DoesNotCome()
    {
        var (wife, _) = Couple(recordToo: false);
        CourtClumsily(wife);
        var (came, text) = await WalkTheStreets();
        came.Should().BeFalse("the jealous spouse in the street sleeps for a couple of the world until a fight can end the visits");
        text.Should().BeEmpty();
        _hero.HP.Should().Be(5000);
        NPCMarriageRegistry.Instance.GetAffair(wife.ID, _hero.ID)!.SpouseSuspicion.Should().Be(48);
    }

    /// <summary>The twin, as it was before 1.3.24: where a relation record names the couple, he comes.</summary>
    [Fact]
    public async Task Street_TheHusbandOfARecordedCouple_ComesAsBefore()
    {
        var (wife, _) = Couple(recordToo: true);
        CourtClumsily(wife);
        var (came, text) = await WalkTheStreets();
        came.Should().BeTrue();
        text.Should().Contain(Loc.Get("street_encounter.spouse.know_doing", wife.Name2))
            .And.Contain(Loc.Get("street_encounter.spouse.stay_away", wife.Name2).Trim());
        _hero.HP.Should().Be(4990, "the punch");
        NPCMarriageRegistry.Instance.GetAffair(wife.ID, _hero.ID)!.SpouseSuspicion.Should().Be(18, "owning up takes 30 of the 48");
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Petition_TheTroubledMarriageIsTold_AndCounselled(bool recordToo)
    {
        var (wife, husband) = Couple(recordToo);
        TroubledCouple(wife, husband);
        string text = await WaitForAPetition("C");
        text.Should().Contain(Loc.Get("petition.betrayal.approaches", wife.Name2))
            .And.Contain(Loc.Get("petition.betrayal.trouble_cold", husband.Name2))
            .And.Contain(Loc.Get("petition.counsel.success_talk", husband.Name2));
        RelationshipSystem.AreMarried(wife, husband).Should().Be(recordToo, "good counsel writes no marriage record");
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task DyingWish_TheElderAsksForHerHusband(bool recordToo)
    {
        var (wife, husband) = Couple(recordToo, wifesAge: 72);
        Remembers(wife, MemoryType.Helped, _hero.Name2);
        string text = await WaitForAPetition("P", highest: true);   // the highest roll is the wish for protection
        text.Should().Contain(Loc.Get("petition.dying.approaches", wife.Name2, 72), "the elder came");
        text.Should().Contain(Loc.Get("petition.dying.protect_watch_over", husband.Name2))
            .And.NotContain(Loc.Get("petition.dying.protect_watch_over", Loc.Get("petition.dying.protect_friends")));
        husband.Memory!.HasMemoryOfEvent(MemoryType.Helped, _hero.Name2).Should().BeTrue();
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task Scrying_NamesTheHusband(bool recordToo)
    {
        var (_, husband) = Couple(recordToo);
        (await Scry()).Should().Contain(MarriedTo(husband.Name2));
    }

    [Fact]
    public void Affair_ANamesakeOfTheHusbandIsNotTheHusband()
    {
        var (wife, husband) = Couple(recordToo: false);
        var namesake = Townsperson(husband.Name2, CharacterSex.Male, place: 0);
        CourtClumsily(wife);
        namesake.Memory!.HasMemoryOfEvent(MemoryType.Betrayed, _hero.Name2).Should().BeFalse("they only share the name");
        husband.Memory!.HasMemoryOfEvent(MemoryType.Betrayed, _hero.Name2).Should().BeFalse(PartnerSleeps);
    }

    /// <summary>The promise is remembered by the elder's own husband, found by his id, and not by the first of his name in town.</summary>
    [Fact]
    public async Task DyingWish_ANamesakeOfTheHusbandIsNotTheHusband()
    {
        var (wife, husband) = Couple(recordToo: false, wifesAge: 72);
        var namesake = Townsperson(husband.Name2, CharacterSex.Male, place: 0);
        Remembers(wife, MemoryType.Helped, _hero.Name2);
        string text = await WaitForAPetition("P", highest: true);
        text.Should().Contain(Loc.Get("petition.dying.approaches", wife.Name2, 72), "the elder came");
        namesake.Memory!.HasMemoryOfEvent(MemoryType.Helped, _hero.Name2).Should().BeFalse("they only share the name");
        husband.Memory!.HasMemoryOfEvent(MemoryType.Helped, _hero.Name2).Should().BeTrue("the promise was about him");
    }

    // ---------- the ends of the troubled marriage ----------

    /// <summary>A couple of the world, the petition from the first move to the last key, and the hero with 100 of light and of dark.</summary>
    private async Task<(NPC wife, NPC husband, string text)> TheTroubledMarriage(string answer, bool highest)
    {
        var (wife, husband) = Couple(recordToo: false);
        TroubledCouple(wife, husband);
        _hero.Chivalry = _hero.Darkness = 100;
        string text = await WaitForAPetition(answer, highest);
        text.Should().Contain(Loc.Get("petition.betrayal.approaches", wife.Name2), "she came")
            .And.Contain(Loc.Get("ui.press_enter"), "the scene ran to its last key")
            .And.NotContain("petition.", "every line has its text").And.NotContain("{0}");
        NPCMarriageRegistry.Instance.GetSpouseId(wife.ID).Should().Be(husband.ID, "no end of the scene ends the marriage");
        NPCMarriageRegistry.Instance.GetSpouseId(husband.ID).Should().Be(wife.ID, "no end of the scene ends the marriage");
        return (wife, husband, text);
    }

    private static void Told(string text, params string[] lines) =>
        text.Split('\n').Select(line => line.Trim()).Should().ContainInOrder(lines);

    /// <summary>What the scene left in this person about the hero, and the opinion of the hero after it (hers was 0.4 before, his 0).</summary>
    private string Keeps(NPC who) =>
        string.Join("+", who.Memory!.AllMemories.Where(m => m.InvolvedCharacter == _hero.Name2 && m.Description != "test")
            .Select(m => m.Type.ToString()).DefaultIfEmpty("nothing"))
        + FormattableString.Invariant($" {who.Memory!.GetCharacterImpression(_hero.Name2):0.0}");

    /// <summary>Four feelings: hers for him, his for her, hers for the hero, the hero's for her. 70 is none, 20 is love.</summary>
    private string Feelings(NPC wife, NPC husband) => string.Join(" ",
        RelationshipSystem.GetRelationshipLevel(wife, husband), RelationshipSystem.GetRelationshipLevel(husband, wife),
        RelationshipSystem.GetRelationshipLevel(wife, _hero), RelationshipSystem.GetRelationshipLevel(_hero, wife));

    private string TheHero => $"light {_hero.Chivalry}, dark {_hero.Darkness}, gold {_hero.Gold}, health {_hero.HP}";

    private string NewsOfTheHero =>
        string.Join("; ", TodaysNews.Where(n => n.Contains(_hero.Name2)).Select(n => n[(n.IndexOf("] ") + 2)..]));

    /// <summary>No enemy: both think better of the hero.</summary>
    [Fact]
    public async Task Petition_ConfrontInPeace_MendsTheMarriage()
    {
        var (wife, husband, text) = await TheTroubledMarriage("F", highest: false);
        Told(text, Loc.Get("petition.confront.find_confront", husband.Name2), Loc.Get("petition.confront.changed_accusation", wife.Name2),
            Loc.Get("petition.confront.peaceful_taken_aback", husband.Name2), Loc.Get("petition.confront.peaceful_right"));
        text.Should().NotContain(Loc.Get("petition.confront.hostile_shoves", husband.Name2));
        Keeps(wife).Should().Be("Saved 1.0", "her marriage was saved");
        Keeps(husband).Should().Be("Helped 0.4", "he was talked into sense");
        Feelings(wife, husband).Should().Be("20 20 70 70", "the two love each other again");
        RelationshipSystem.AreMarried(wife, husband).Should().BeFalse("the scene writes no marriage record");
        TheHero.Should().Be("light 105, dark 98, gold 1000000, health 5000", "a marriage saved is a good deed");
        NewsOfTheHero.Should().Be(Loc.Get("petition.news_saved_marriage", _hero.Name2, wife.Name2, husband.Name2));
    }

    /// <summary>The husband thinks less of the hero; alone that is too little for threats or a grudge (-0.5).</summary>
    [Fact]
    public async Task Petition_ConfrontInAnger_TurnsTheHusbandAgainstTheHero()
    {
        var (wife, husband, text) = await TheTroubledMarriage("F", highest: true);
        Told(text, Loc.Get("petition.confront.find_confront", husband.Name2), Loc.Get("petition.confront.changed_accusation", wife.Name2),
            Loc.Get("petition.confront.hostile_narrow", husband.Name2), Loc.Get("petition.confront.hostile_shoves", husband.Name2));
        text.Should().NotContain(Loc.Get("petition.confront.peaceful_right"));
        Keeps(husband).Should().Be("Threatened -0.4", "he was the one confronted");
        Keeps(wife).Should().Be("Defended 1.0", "the hero stood up for her");
        Feelings(wife, husband).Should().Be("70 70 70 70", "a quarrel mends nothing");
        TheHero.Should().Be("light 100, dark 100, gold 1000000, health 5000", "a shove costs nothing");
        NewsOfTheHero.Should().Be(Loc.Get("petition.news_confronted_spouse", _hero.Name2, husband.Name2, wife.Name2));
    }

    /// <summary>The husband becomes an enemy.</summary>
    [Fact]
    public async Task Petition_ExploitThatWorks_MakesAnEnemyOfTheHusband()
    {
        var (wife, husband, text) = await TheTroubledMarriage("E", highest: false);
        Told(text, Loc.Get("petition.exploit.opportunity", wife.Name2), Loc.Get("petition.exploit.forget", husband.Name2),
            Loc.Get("petition.exploit.someone_like_me"), Loc.Get("petition.exploit.success_eyes_widen", wife.Name2),
            Loc.Get("petition.exploit.success_maybe_right"));
        text.Should().NotContain(Loc.Get("petition.exploit.fail_that_what"));
        Keeps(husband).Should().Be("Betrayed -0.9", "his wife was seduced");
        Keeps(wife).Should().Be("SocialInteraction 0.7", "she fell for the hero");
        Feelings(wife, husband).Should().Be("70 70 20 20", "she and the hero are in love");
        TheHero.Should().Be("light 93, dark 115, gold 1000000, health 5000", "a seduction is a dark deed");
        NewsOfTheHero.Should().Be(Loc.Get("petition.news_scandal", _hero.Name2, wife.Name2));
    }

    /// <summary>The wife may become an enemy: 0.9 off whatever she thought. The husband hears nothing of it, and neither does the town.</summary>
    [Fact]
    public async Task Petition_ExploitThatFails_LosesTheWifesTrust()
    {
        var (wife, husband, text) = await TheTroubledMarriage("E", highest: true);
        Told(text, Loc.Get("petition.exploit.opportunity", wife.Name2), Loc.Get("petition.exploit.forget", husband.Name2),
            Loc.Get("petition.exploit.someone_like_me"), Loc.Get("petition.exploit.fail_recoils", wife.Name2),
            Loc.Get("petition.exploit.fail_that_what"), Loc.Get("petition.exploit.fail_storms_off", wife.Name2));
        text.Should().NotContain(Loc.Get("petition.exploit.success_maybe_right"));
        Keeps(wife).Should().Be("Betrayed -0.5", "her trust was abused");
        Keeps(husband).Should().Be("nothing 0.0", "nobody told him");
        Feelings(wife, husband).Should().Be("70 70 70 70", "nobody fell in love");
        TheHero.Should().Be("light 98, dark 105, gold 1000000, health 5000", "the attempt is a dark deed too");
        NewsOfTheHero.Should().BeEmpty();
    }

    /// <summary>
    /// No enemy. Held as it stands: the refusal is kept as SocialInteraction, and every memory of that kind raises the opinion
    /// by 0.3, though the scene means it to weigh against the hero (its EmotionalImpact is below 0).
    /// </summary>
    [Fact]
    public async Task Petition_Refused_IsRememberedByTheWifeAlone()
    {
        var (wife, husband, text) = await TheTroubledMarriage("R", highest: false);
        Told(text, Loc.Get("petition.betrayal.refuse_line"), Loc.Get("petition.betrayal.refuse_walks_away", wife.Name2));
        Keeps(wife).Should().Be("SocialInteraction 0.7", "she remembers who refused her. KNOWN FAULT, pinned as it stands: a refusal raises her opinion");
        wife.Memory!.AllMemories.Last().EmotionalImpact.Should().BeNegative("a refusal hurts");
        Keeps(husband).Should().Be("nothing 0.0", "nobody spoke with him");
        Feelings(wife, husband).Should().Be("70 70 70 70", "a refusal mends nothing");
        TheHero.Should().Be("light 100, dark 100, gold 1000000, health 5000", "a refusal is no deed");
        NewsOfTheHero.Should().BeEmpty();
    }

    /// <summary>No enemy. Held as it stands, as with the refusal: poor advice raises her opinion by 0.3.</summary>
    [Fact]
    public async Task Petition_CounselThatFails_ChangesNothingBetweenTheTwo()
    {
        var (wife, husband, text) = await TheTroubledMarriage("C", highest: true);
        Told(text, Loc.Get("petition.counsel.fail_flat", wife.Name2), Loc.Get("petition.counsel.fail_not_helpful"));
        text.Should().NotContain(Loc.Get("petition.counsel.success_talk", husband.Name2));
        Keeps(wife).Should().Be("SocialInteraction 0.7", "she remembers the poor advice. KNOWN FAULT, pinned as it stands: poor advice raises her opinion");
        wife.Memory!.AllMemories.Last().EmotionalImpact.Should().BeNegative("poor advice hurts");
        Keeps(husband).Should().Be("nothing 0.0", "nobody spoke with him");
        Feelings(wife, husband).Should().Be("70 70 70 70", "poor advice mends nothing");
        TheHero.Should().Be("light 100, dark 100, gold 1000000, health 5000", "poor advice is no deed");
        NewsOfTheHero.Should().BeEmpty();
    }

    // ---------- who stays away ----------

    /// <summary>The wife trusts the hero, and the husband has turned against her.</summary>
    private void TroubledCouple(NPC wife, NPC husband)
    {
        Remembers(wife, MemoryType.Helped, _hero.Name2);
        Remembers(husband, MemoryType.Insulted, wife.Name2);
        Remembers(husband, MemoryType.Insulted, wife.Name2);
    }

    /// <summary>Nobody comes while the street scene sleeps; for the day it wakes, these two may not come even then.</summary>
    [Theory] [InlineData("jailed")] [InlineData("dead")]
    public async Task Street_AHusbandWhoCannotCome_DoesNot(string why)
    {
        var (wife, husband) = Couple(recordToo: false);
        CourtClumsily(wife);
        if (why == "dead") husband.IsDead = true; else husband.DaysInPrison = 3;
        var (came, text) = await WalkTheStreets();
        (came, text).Should().Be((false, ""));
    }

    [Theory] [InlineData("the wife jailed")] [InlineData("the husband jailed")] [InlineData("the husband dead")]
    public async Task Petition_ACoupleThatCannotBeHelped_DoesNotAsk(string why)
    {
        var (wife, husband) = Couple(recordToo: false);
        TroubledCouple(wife, husband);
        if (why == "the wife jailed") wife.DaysInPrison = 3;
        else if (why == "the husband jailed") husband.DaysInPrison = 3;
        else husband.IsDead = true;
        (await WaitForAPetition("C")).Should().BeEmpty();
    }

    /// <summary>A petition that cannot be played is no petition: the time between two scenes is not counted from it.</summary>
    [Fact]
    public async Task Petition_ACoupleThatCannotBeHelped_TakesNobodysTurn()
    {
        var (wife, husband) = Couple(recordToo: false);
        TroubledCouple(wife, husband);
        husband.IsDead = true;
        await WaitForAPetition("C");
        NPCPetitionSystem.LastWorldEncounterTime.Should().Be(DateTime.MinValue);
    }

    // ---------- the hero's own marriage, and other players' ----------

    /// <summary>PerformMarriage called directly, all its conditions met. The church offers no married person; a proposal in a talk does.</summary>
    private void TheHeroWeds(NPC npc)
    {
        var tie = RelationshipSystem.GetOrCreateRelationship(_hero, npc);
        tie.Relation1 = tie.Relation2 = GameConfig.RelationLove;
        tie.CreatedOnGameDay = -1000;
        RelationshipSystem.PerformMarriage(_hero, npc, out string message).Should().BeTrue(message);
    }

    [Fact]
    public void Wedding_WithSomebodyMarriedInTown_IsPossibleAsBefore()
    {
        var (wife, _) = Couple(recordToo: false);
        TheHeroWeds(wife);
        RelationshipSystem.GetSpouseName(_hero).Should().Be(wife.Name2);
        NPCMarriageRegistry.Instance.GetSpouseId(wife.ID).Should().Be(_hero.ID);
    }

    /// <summary>After such a wedding the town's register still leads from the first husband to the hero's wife.</summary>
    [Fact]
    public async Task Street_TheHerosOwnWife_DoesNotComeForHerFirstHusband()
    {
        var (wife, husband) = Couple(recordToo: false);
        TheHeroWeds(wife);
        NPCMarriageRegistry.Instance.GetSpouseId(husband.ID).Should().Be(wife.ID, "that side of the old pair is left over");
        CourtClumsily(husband);
        (await WalkTheStreets()).Should().Be((false, ""));
        (await Scry(husband)).Should().NotContain(Loc.Get("magic_shop.scry_married_to"), "she is the hero's wife now, not his");
    }

    /// <summary>A wedding in a talk writes the register and no relation record until the next login.</summary>
    [Fact]
    public void GetSpouseName_OfAPlayer_StillReadsTheRelationsAlone()
    {
        var wife = Townsperson("Townwife", CharacterSex.Female);
        NPCMarriageRegistry.Instance.RegisterMarriage(_hero.ID, wife.ID, _hero.Name2, wife.Name2);
        RelationshipSystem.GetSpouseName(_hero).Should().BeEmpty();
        Record(_hero, wife);
        RelationshipSystem.GetSpouseName(_hero).Should().Be(wife.Name2);
    }

    [Fact]
    public async Task SpouseOfAnotherPlayer_NobodyComes_AndTheScryingNamesNobody()
    {
        var wife = Townsperson("Townwife", CharacterSex.Female);
        NPCMarriageRegistry.Instance.RegisterMarriage("h1324_other_player", wife.ID, "Hother", wife.Name2);
        CourtClumsily(wife);
        (await WalkTheStreets()).Should().Be((false, ""));
        (await Scry()).Should().NotContain(Loc.Get("magic_shop.scry_married_to"));
    }

    /// <summary>Where a relation record names the husband or wife, its answer is the one of before.</summary>
    [Fact]
    public async Task Scrying_ARelationRecordIsAskedFirst()
    {
        var (wife, husband) = Couple(recordToo: false);
        var recorded = Townsperson("Townheir", CharacterSex.Male);
        Record(wife, recorded);
        (await Scry()).Should().Contain(MarriedTo(recorded.Name2)).And.NotContain(MarriedTo(husband.Name2));
    }
}
