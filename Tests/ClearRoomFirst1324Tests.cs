using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using UsurperReborn.Tests.Localization;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: a dungeon room with living monsters is cleared first. Open there: the fight, the door the party came in by,
/// potions, herbs, gear, party, map, guide and status. Shut: the event, the features, the other doors and leaving the
/// dungeon. A fight that ends with the monsters still there puts the party back in the last room. A room without a safe
/// way back (a portal, stairs, a load, the entrance, monsters in the last room) leaves the way out of the dungeon open.
/// The keys go through the room's own handler (ProcessRoomChoice) and the fights are real; the prompt loop around the
/// handler (BaseLocation) is not walked. Saves go to a temporary database.
/// </summary>
[Collection("SharedGameSingletons")]
public class ClearRoomFirst1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;
    private const int Level = 4;
    private static readonly string[] Languages = { "en", "es", "fr", "hu", "it", "zh" };

    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo LmField = typeof(LocationManager).GetField("_fallbackInstance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;
    private static readonly FieldInfo DbField = typeof(QuestSystem).GetField("questDatabase", SNP)!;
    private static readonly FieldInfo RareField = typeof(RareEncounters).GetField("random", SNP)!;
    private static readonly FieldInfo BossField = typeof(OldGodBossSystem).GetField("instance", SNP)!;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"usurper-crf-{Guid.NewGuid():N}");
    private readonly object? _saveBefore = SaveField.GetValue(null);
    private readonly object? _lmBefore = LmField.GetValue(null);
    private readonly object? _doorBefore = DoorField.GetValue(null);
    private readonly object? _onlineBefore = OnlineField.GetValue(null);
    private readonly object? _bossBefore = BossField.GetValue(null);
    private readonly object? _rareBefore = RareField.GetValue(null);
    private readonly bool _pacing = Pacing.Disabled, _sr = GameConfig.ScreenReaderMode, _compact = GameConfig.CompactMode;
    private readonly string _lang = GameConfig.Language;
    private readonly SessionContext? _ctx = SessionContext.Current;
    private readonly LocationManager _lm;
    private readonly List<Quest> _quests = new();

    public ClearRoomFirst1324Tests()
    {
        Directory.CreateDirectory(_dir);
        Pacing.Disabled = true;
        SessionContext.Current = null;
        GameConfig.Language = "en";
        GameConfig.ScreenReaderMode = false;
        GameConfig.CompactMode = false;
        DoorField.SetValue(null, null);
        OnlineField.SetValue(null, false);
        SaveSystem.InitializeWithBackend(new SqlSaveBackend(Path.Combine(_dir, "game.db")));
        _lm = new LocationManager(new TerminalEmulator(new MemoryStream(), new MemoryStream()));
        LmField.SetValue(null, _lm);
        RareField.SetValue(null, new Dice());   // its chance is 0.9 and an encounter needs 0.05: none at the entrance or in a new room
    }

    public void Dispose()
    {
        SessionContext.Current = _ctx;
        foreach (var q in _quests) ((List<Quest>)DbField.GetValue(null)!).Remove(q);
        Pacing.Disabled = _pacing;
        GameConfig.Language = _lang;
        GameConfig.ScreenReaderMode = _sr;
        GameConfig.CompactMode = _compact;
        SaveField.SetValue(null, _saveBefore);
        LmField.SetValue(null, _lmBefore);
        DoorField.SetValue(null, _doorBefore);
        OnlineField.SetValue(null, _onlineBefore);
        BossField.SetValue(null, _bossBefore);
        RareField.SetValue(null, _rareBefore);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ---------------------------------------------------------------- the dungeon under test

    /// <summary>Chances come out as told (0.9: no ambush, 0.1: an ambush); whole numbers are drawn as told, else by a seed.</summary>
    private sealed class Dice : Random
    {
        public double Chance = 0.9;
        public readonly Queue<int> Numbers = new();
        public Dice() : base(5) { }
        public override double NextDouble() => Chance;
        public override int Next(int max) => Numbers.Count > 0 ? Numbers.Dequeue() : base.Next(max);
    }

    private sealed class Rig
    {
        public DungeonLocation D = null!;
        public DungeonFloor Floor = null!;
        public Character Hero = null!;
        public Dice Dice = new();
        public MemoryStream Out = new();
        public DungeonFloor Now => (DungeonFloor)typeof(DungeonLocation).GetField("currentFloor", F)!.GetValue(D)!;
        public DungeonRoom Room(string id) => Now.GetRoom(id)!;
        public string At => Now.CurrentRoomId;
        public bool InRoom => (bool)typeof(DungeonLocation).GetField("inRoomMode", F)!.GetValue(D)!;
        public string Text => Regex.Replace(Encoding.UTF8.GetString(Out.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
        public void Type(params string[] lines)
        {
            var term = new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 60))), Out);
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(D, term);
        }
        public async Task<string> Press(string key, params string[] then)
        {
            Type(then);
            Out.SetLength(0);
            await Call(D, "ProcessRoomChoice", key);
            return Text;
        }
    }

    private static async Task Call(object target, string method, params object?[] args)
    {
        var m = target.GetType().GetMethod(method, F) ?? throw new MissingMethodException(target.GetType().Name, method);
        try { await (Task)m.Invoke(target, args)!; }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    private static Character Fighter() => new()
    {
        Name1 = "Roomtester", Name2 = "Roomtester", ID = "crf1324", AI = CharacterAI.Human,
        Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 30,
        HP = 9000, MaxHP = 9000, BaseMaxHP = 9000, Strength = 900, BaseStrength = 900, Defence = 300, BaseDefence = 300,
        Dexterity = 200, BaseDexterity = 200, Agility = 200, BaseAgility = 200, Constitution = 200, BaseConstitution = 200,
        Intelligence = 20, BaseIntelligence = 20, Wisdom = 20, BaseWisdom = 20, Stamina = 300, BaseStamina = 300,
        Mental = 100, AutoHeal = false, CombatSpeed = CombatSpeed.Instant, SmokeBombs = 1,
    };

    private static DungeonRoom Quiet(string id) => new()
    {
        Id = id, Name = "Room " + id, Description = "A cold stone room.", AtmosphereText = "Water drips.",
        DangerRating = 1, IsExplored = true, IsCleared = true,
    };

    /// <summary>
    /// Four rooms: gate (the entrance, quiet), north of it den (monsters, a shrine, a feature), and beyond the den hall
    /// (north) and cell (east), both quiet. The party stands in the gate.
    /// </summary>
    private Rig NewRig(int level = Level)
    {
        var gate = Quiet("gate"); var den = Quiet("den"); var hall = Quiet("hall"); var cell = Quiet("cell");
        den.HasMonsters = true; den.IsCleared = false;
        den.HasEvent = true; den.EventType = DungeonEventType.Shrine;
        den.Features.Add(new RoomFeature("a cracked altar", "Old stone.", FeatureInteraction.Examine));
        gate.Exits[Direction.North] = new RoomExit("den", "an arch");
        den.Exits[Direction.South] = new RoomExit("gate", "an arch");
        den.Exits[Direction.North] = new RoomExit("hall", "a stair");
        den.Exits[Direction.East] = new RoomExit("cell", "a grate");
        hall.Exits[Direction.South] = new RoomExit("den", "a stair");
        cell.Exits[Direction.West] = new RoomExit("den", "a grate");
        var floor = new DungeonFloor { Level = level, Theme = DungeonTheme.Catacombs, CurrentRoomId = "gate", EntranceRoomId = "gate", DangerLevel = 2 };
        floor.Rooms.AddRange(new[] { gate, den, hall, cell });
        var rig = new Rig { D = (DungeonLocation)_lm.GetLocation(GameLocation.Dungeons)!, Floor = floor, Hero = Fighter() };
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(rig.D, rig.Hero);
        Set(rig.D, "currentDungeonLevel", level);
        Set(rig.D, "currentFloor", floor);
        Set(rig.D, "inRoomMode", true);
        Set(rig.D, "dungeonRandom", rig.Dice);
        rig.D.teammates.Clear();
        rig.Type();
        return rig;
    }

    private static void Set(DungeonLocation d, string field, object value) => typeof(DungeonLocation).GetField(field, F)!.SetValue(d, value);

    private async Task<Rig> InTheDen()
    {
        var rig = NewRig();
        await rig.Press("N");
        rig.At.Should().Be("den", "the door leads into the monsters' room");
        return rig;
    }

    private static Dictionary<string, bool> Enabled(Rig rig) => rig.D.RoomActions(rig.Room(rig.At)).ToDictionary(a => a.Key, a => a.Enabled);

    private static string Back(string key = "S") => Loc.Get("dungeon.guarded_back", key);

    // ---------------------------------------------------------------- 1. shut and open with living monsters

    [Theory]
    [InlineData("V")]
    [InlineData("X")]
    [InlineData("N")]
    [InlineData("E")]
    [InlineData("Q")]
    public async Task WithMonstersInTheRoom_TheKeyIsRefused_AndTheRuleIsSaid(string key)
    {
        var rig = await InTheDen();
        string text = await rig.Press(key);
        rig.At.Should().Be("den");
        rig.InRoom.Should().BeTrue();
        rig.Room("den").EventCompleted.Should().BeFalse();
        rig.Room("den").Features.Single().IsInteracted.Should().BeFalse();
        text.Trim().Should().Be("Monsters guard this room. Fight them, or go back (S).");
    }

    [Fact]
    public async Task WithMonstersInTheRoom_TheDoorThePartyCameInByIsOpen()
    {
        var rig = await InTheDen();
        await rig.Press("S");
        rig.At.Should().Be("gate");
        rig.Room("den").IsCleared.Should().BeFalse();
    }

    [Fact]
    public async Task TheOpenDoor_IsTheOneUsed_NotAFixedOne()
    {
        var rig = NewRig();
        rig.Floor.CurrentRoomId = "cell";
        await rig.Press("W");
        rig.At.Should().Be("den");
        (await rig.Press("S")).Should().Contain(Back("E"));
        rig.At.Should().Be("den");
        await rig.Press("E");
        rig.At.Should().Be("cell");
    }

    [Fact]
    public async Task WithMonstersInTheRoom_FightPotionsGearPartyMapGuideAndStatusStayOpen()
    {
        var rig = await InTheDen();
        rig.D.teammates.Add(new NPC { ID = "crf_ally", Name1 = "Ally", Name2 = "Ally", HP = 10, MaxHP = 10, Level = 5 });
        rig.Hero.HerbHealing = 1;
        rig.Hero.WillowDraughts = 1; rig.Hero.Mental = 50;
        var open = Enabled(rig);
        foreach (string key in new[] { "F", "M", "G", "I", "P", "J", "U", "Y", "=" }) open[key].Should().BeTrue(key);
        foreach (string key in new[] { "T", "V", "X", "D", "R", "Q" }) open[key].Should().BeFalse(key);
        foreach (string key in new[] { "M", "G", "I", "P", "J", "U", "Y", "=" })
            (await rig.Press(key)).Should().NotContain("You cannot").And.NotContain(Loc.Get("dungeon.invalid_choice"), key);
        rig.Hero.WillowDraughts.Should().Be(0, "the draught was drunk among the monsters");
    }

    [Fact]
    public async Task OnceTheRoomIsWon_EverythingOpens_AndThePartyStays()
    {
        var rig = await InTheDen();
        rig.Hero.Healing = rig.Hero.MaxPotions; rig.Hero.ManaPotions = rig.Hero.MaxManaPotions;   // so no monk comes to sell potions after the fight
        await rig.Press("F", Enumerable.Repeat(new[] { "A", "", "P" }, 60).SelectMany(x => x).ToArray());
        rig.Room("den").IsCleared.Should().BeTrue(rig.Text);
        rig.At.Should().Be("den", "a won fight moves nobody");
        var open = Enabled(rig);
        open["V"].Should().BeTrue(); open["X"].Should().BeTrue(); open["Q"].Should().BeTrue(); open["F"].Should().BeFalse();
        await rig.Press("N");
        rig.At.Should().Be("hall");
        await rig.Press("Q");
        rig.InRoom.Should().BeFalse();
    }

    // ---------------------------------------------------------------- 2. running

    [Fact]
    public async Task RunningFromTheFight_PutsThePartyBackInTheLastRoom()
    {
        var rig = await InTheDen();
        string text = await rig.Press("F", "R");
        rig.Hero.SmokeBombs.Should().Be(0, "the hero ran under a smoke bomb: " + text);
        rig.At.Should().Be("gate");
        text.Should().Contain(Loc.Get("dungeon.you_return_room", "Room gate"));
        rig.Room("den").IsCleared.Should().BeFalse();
        await rig.Press("Q");
        rig.InRoom.Should().BeFalse("the last room is quiet, so the dungeon can be left");
    }

    [Fact]
    public async Task RunningFromAnAmbush_PutsThePartyBackInTheLastRoom()
    {
        var rig = NewRig();
        rig.Dice.Chance = 0.1;
        string text = await rig.Press("N", "R");
        text.Should().Contain(Loc.Get("dungeon.ambush"));
        rig.Hero.SmokeBombs.Should().Be(0);
        rig.At.Should().Be("gate");
        rig.Room("den").IsCleared.Should().BeFalse();
    }

    [Fact]
    public async Task RunningFromAQuestsNamedTarget_PutsThePartyBackInTheLastRoom()
    {
        var rig = NewRig();
        rig.Floor.Rooms.RemoveAll(r => r.Id is "hall" or "cell");
        rig.Room("den").HasMonsters = false; rig.Room("den").IsCleared = true;
        var q = (Quest)typeof(QuestSystem).GetMethod("CreateGenericBounty", SNP)!.Invoke(null, new object[] { "Queen Crf" })!;
        q.Occupier = rig.Hero.Name2;
        var o = q.Objectives.Single();
        o.TargetFloor = Level;
        o.DescriptionKey = QuestSystem.PlacedObjectiveKey;
        o.DescriptionArgs = new List<string> { o.DescriptionArgs[0], Level.ToString() };
        QuestSystem.AddQuestToDatabase(q);
        _quests.Add(q);
        QuestSystem.PlacedTargetRoomId(rig.Floor, q).Should().Be("den");
        string text = await rig.Press("N", "R");
        text.Should().Contain(Loc.Get("quest.placed.appears", QuestSystem.PlacedTargetName(o)));
        rig.Hero.SmokeBombs.Should().Be(0);
        rig.At.Should().Be("gate");
        o.IsComplete.Should().BeFalse();
    }

    [Fact]
    public async Task AFightThatIsNotEntered_MovesNobody()
    {
        var rig = await InTheDen();
        rig.Hero.Mental = 0;
        await rig.Press("F", "R");
        rig.Hero.SmokeBombs.Should().Be(1, "no fight was entered, so nobody ran");
        rig.At.Should().Be("den");
    }

    [Fact]
    public async Task RunningOnTheGuidesRoute_EndsTheRoute()
    {
        var rig = NewRig();
        rig.Room("hall").IsExplored = false; rig.Room("hall").IsCleared = false;
        rig.Dice.Chance = 0.1;
        await rig.Press("G", "U", "R");
        rig.Hero.SmokeBombs.Should().Be(0);
        rig.At.Should().Be("gate", "the route to the hall stops where the party ran back to");
        rig.Room("hall").IsExplored.Should().BeFalse();
    }

    private async Task<Rig> BeforeMaelketh(params string[] answers)
    {
        var rig = NewRig(25);
        rig.Hero.HP = rig.Hero.MaxHP = rig.Hero.BaseMaxHP = 50_000_000;
        rig.Room("den").IsBossRoom = true;
        BossField.SetValue(null, new OldGodBossSystem());
        StoryProgressionSystem.Instance.OldGodStates[OldGodType.Maelketh].Status.Should().NotBe(GodStatus.Defeated);
        await rig.Press("N");
        rig.At.Should().Be("den");
        await rig.Press("F", answers);
        return rig;
    }

    [Fact]
    public async Task RunningFromAnOldGod_PutsThePartyBackInTheLastRoom()
    {
        using var session = GodSession();
        var rig = await BeforeMaelketh(new[] { "Y", "", "1", "" }.Concat(Enumerable.Repeat("R", 400)).ToArray());
        rig.Text.Should().Contain(Loc.Get("combat.you_flee"));
        rig.At.Should().Be("gate");
        rig.Room("den").IsCleared.Should().BeFalse();
    }

    [Fact]
    public async Task TurningDownAnOldGod_MovesNobody_AndTheDoorBackIsOpen()
    {
        using var session = GodSession();
        var rig = await BeforeMaelketh("N");
        rig.Text.Should().Contain(Loc.Get("dungeon.boss_room_unconquered"));
        rig.At.Should().Be("den");
        await rig.Press("S");
        rig.At.Should().Be("gate");
    }

    private static SessionContext GodSession()
    {
        var s = new SessionContext { Username = "crf", Language = "en" };
        s.InitializeSystems();
        SessionContext.Current = s;
        return s;
    }

    // ---------------------------------------------------------------- 3. never shut in

    private static async Task LeavingIsOpen_TheDoorsAreNot(Rig rig, string door, string because)
    {
        string at = rig.At;
        string text = await rig.Press(door);
        rig.At.Should().Be(at, "the doors stay shut: " + because);
        text.Trim().Should().Be("Monsters guard this room. Fight them, or leave the dungeon.");
        Enabled(rig)["Q"].Should().BeTrue(because);
        await rig.Press("Q");
        rig.InRoom.Should().BeFalse(because);
    }

    [Fact]
    public async Task AfterAPortal_TheDungeonCanBeLeft()
    {
        var rig = NewRig();
        rig.Dice.Numbers.Enqueue(3);   // the mystery event's portal
        rig.Dice.Numbers.Enqueue(1);   // to the second room, the den
        rig.Type();
        await Call(rig.D, "MysteryEventEncounter");
        rig.At.Should().Be("den", rig.Text);
        await LeavingIsOpen_TheDoorsAreNot(rig, "S", "a portal leaves no way back");
    }

    [Fact]
    public async Task APortalIntoTheRoomLastEnteredByItsDoor_ForgetsThatDoor()
    {
        var rig = await InTheDen();
        rig.Dice.Numbers.Enqueue(3);
        rig.Dice.Numbers.Enqueue(1);
        rig.Type();
        await Call(rig.D, "MysteryEventEncounter");
        await LeavingIsOpen_TheDoorsAreNot(rig, "S", "a portal leaves no way back");
    }

    [Fact]
    public async Task WithoutAWayBack_RunningLeavesThePartyThere_AndTheDungeonCanBeLeft()
    {
        var rig = NewRig();
        rig.Floor.CurrentRoomId = "den";
        await rig.Press("F", "R");
        rig.Hero.SmokeBombs.Should().Be(0);
        rig.At.Should().Be("den");
        await LeavingIsOpen_TheDoorsAreNot(rig, "N", "no way back is known");
    }

    [Fact]
    public async Task AnEntranceWithMonsters_CanBeLeft()
    {
        var rig = NewRig();
        rig.Room("gate").HasMonsters = true; rig.Room("gate").IsCleared = false;
        Set(rig.D, "inRoomMode", false);
        rig.Type();
        await Call(rig.D, "ProcessOverviewChoice", "E");
        rig.InRoom.Should().BeTrue();
        await LeavingIsOpen_TheDoorsAreNot(rig, "N", "the entrance has no way back");
    }

    [Fact]
    public async Task AnOldSaveInsideAMonsterRoom_CanBeLeft()
    {
        // The stairs lead to a floor kept in the save, whose last room holds monsters. A save from before this rule
        // is the same: nothing in it says which door the party used, and nothing new is written.
        var rig = NewRig();
        rig.Room("gate").HasStairsDown = true;
        var below = DungeonGenerator.GenerateFloor(Level + 1);
        var den = below.Rooms.First(r => r.HasMonsters && !r.IsBossRoom && r.Id != below.EntranceRoomId);
        var state = new DungeonFloorState { FloorLevel = Level + 1, LastVisitedAt = DateTime.Now, CurrentRoomId = den.Id };
        foreach (var r in below.Rooms) state.RoomStates[r.Id] = new DungeonRoomState { RoomId = r.Id, IsExplored = true };
        string json = JsonSerializer.Serialize(state);
        rig.Hero.DungeonFloorStates[Level + 1] = JsonSerializer.Deserialize<DungeonFloorState>(json)!;
        await rig.Press("D");
        rig.At.Should().Be(den.Id, rig.Text);
        rig.InRoom.Should().BeTrue();
        await LeavingIsOpen_TheDoorsAreNot(rig, den.Exits.Keys.First().ToString().Substring(0, 1), "a loaded room has no way back");
    }

    [Fact]
    public async Task WhenTheLastRoomHoldsMonstersAgain_BothWaysAreOpen()
    {
        var rig = await InTheDen();
        rig.Room("gate").HasMonsters = true; rig.Room("gate").IsCleared = false;
        Enabled(rig)["Q"].Should().BeTrue("the way back is not safe");
        await rig.Press("S");
        rig.At.Should().Be("gate");
        Enabled(rig)["Q"].Should().BeTrue("two monster rooms behind each other never hold the party");
        await rig.Press("Q");
        rig.InRoom.Should().BeFalse();
    }

    [Fact]
    public async Task ADoorThatLeadsOneWay_LeavesTheDungeonOpen()
    {
        var rig = NewRig();
        rig.Room("den").Exits.Remove(Direction.South);
        await rig.Press("N");
        rig.At.Should().Be("den");
        await LeavingIsOpen_TheDoorsAreNot(rig, "E", "no door leads back");
    }

    [Fact]
    public async Task TheRoomWhoseGodWaitsInTheTemple_ShutsNothing()
    {
        using var session = GodSession();
        var rig = NewRig(85);
        rig.Room("den").IsBossRoom = true;
        await rig.Press("N");
        rig.At.Should().Be("den");
        Enabled(rig)["Q"].Should().BeTrue();
        Enabled(rig)["X"].Should().BeTrue();
        await rig.Press("N");
        rig.At.Should().Be("hall", "no fight can be had there, so the rooms behind it stay in reach");
    }

    [Fact]
    public async Task ALanguageChangeInTheRoom_KeepsTheDoorBackOpen()
    {
        var rig = NewRig();
        var floor = DungeonGenerator.GenerateFloor(Level);
        var den = floor.Rooms.First(r => r.HasMonsters && !r.IsBossRoom && r.Exits.Values.Any(e =>
            floor.GetRoom(e.TargetRoomId) is { } t && t.Exits.Values.Any(b => b.TargetRoomId == r.Id)));
        var way = den.Exits.First(e => floor.GetRoom(e.Value.TargetRoomId)!.Exits.Values.Any(b => b.TargetRoomId == den.Id));
        var from = floor.GetRoom(way.Value.TargetRoomId)!;
        foreach (var r in floor.Rooms) { r.IsExplored = true; r.IsCleared = r != den; r.HasTrap = false; r.EventCompleted = true; }
        floor.CurrentRoomId = from.Id;
        Set(rig.D, "currentFloor", floor);
        Set(rig.D, "floorActiveForSave", true);
        await rig.Press(from.Exits.First(e => e.Value.TargetRoomId == den.Id).Key.ToString().Substring(0, 1));
        rig.At.Should().Be(den.Id);
        rig.D.InvalidateFloorCache();
        Enabled(rig)["Q"].Should().BeFalse("the way back is still known");
        await rig.Press(way.Key.ToString().Substring(0, 1));
        rig.At.Should().Be(from.Id);
    }

    // ---------------------------------------------------------------- 4. the guide

    [Fact]
    public async Task TheGuide_LeadsOutOnlyByTheDoorBack()
    {
        var rig = await InTheDen();
        rig.Room("hall").IsExplored = false;
        string text = await rig.Press("G", "U");
        text.Should().Contain(Back());
        text.Should().NotContain("Room hall", "the way there is guarded");
        rig.At.Should().Be("den");

        var yard = Quiet("yard");
        yard.IsExplored = false;
        yard.Exits[Direction.East] = new RoomExit("gate", "a yard");
        rig.Room("gate").Exits[Direction.West] = new RoomExit("yard", "a yard");
        rig.Floor.Rooms.Add(yard);
        (await rig.Press("G", "U")).Should().Contain("Room yard");
        rig.At.Should().Be("yard", "the route goes back through the gate");
    }

    // ---------------------------------------------------------------- 5. what the screens show

    private static string Draw(Rig rig)
    {
        rig.Type();
        rig.Out.SetLength(0);
        typeof(DungeonLocation).GetMethod("DisplayLocation", F)!.Invoke(rig.D, null);
        return Encoding.UTF8.GetString(rig.Out.ToArray()).Replace("\r", "");
    }

    [Theory]
    [InlineData("visual")]
    [InlineData("reader")]
    [InlineData("compact")]
    [InlineData("follower")]
    public async Task EveryScreen_SaysTheRule_InEveryLanguage_WithinTheRow(string screen)
    {
        var rig = await InTheDen();
        rig.Hero.ScreenReaderMode = screen == "reader";
        GameConfig.CompactMode = screen == "compact";
        foreach (string lang in Languages)
        {
            GameConfig.Language = lang;
            string Shown()
            {
                string raw = screen == "follower"
                    ? (string)typeof(DungeonLocation).GetMethod("BuildRoomAnsi", F)!.Invoke(rig.D, new object[] { rig.Room("den"), "leader", lang })!
                    : Draw(rig);
                return Regex.Replace(raw, "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
            }
            string rule = Loc.GetIn(lang, "dungeon.guarded_back", "S"), leave = Loc.GetIn(lang, "dungeon.guarded_leave"), tag = Loc.GetIn(lang, "dungeon.guarded_tag");
            rule.Should().NotStartWith("dungeon.").And.Contain("(S").And.NotContain("\u2014").And.NotContain("\u2013");
            string text = Shown();
            text.Should().Contain(rule, "{0} {1}", screen, lang).And.NotContain(leave);
            foreach (string row in text.Split('\n').Where(r => r.Contains(rule) || r.Contains(tag)))
                TextWidth.Width(row).Should().BeLessThanOrEqualTo(79, "{0} {1}: {2}", screen, lang, row);
            if (screen == "reader")
            {
                foreach (string row in new[] { "V. " + Loc.Get("dungeon.investigate"), "X. " + Loc.Get("dungeon.examine"), "Q. " + Loc.Get("dungeon.leave_dungeon") })
                    text.Should().Contain($"{row} ({tag})", lang);
                text.Split('\n').Single(r => r.StartsWith("N. a stair")).Should().EndWith($"({tag})");
                text.Split('\n').Single(r => r.StartsWith("S. an arch")).Should().NotContain(tag);
            }

            rig.Room("den").IsCleared = true;
            Shown().Should().NotContain(rule, "a cleared room has no guards").And.NotContain(leave);
            rig.Room("den").IsCleared = false;
            rig.Room("gate").HasMonsters = true; rig.Room("gate").IsCleared = false;
            Shown().Should().Contain(rule, "the door back is open even then");
            rig.Room("gate").HasMonsters = false; rig.Room("gate").IsCleared = true;
        }
        Languages.Select(l => Loc.GetIn(l, "dungeon.guarded_back", "S")).Distinct().Should().HaveCount(6, "each language has its own words");
        Languages.Select(l => Loc.GetIn(l, "dungeon.guarded_leave")).Distinct().Should().HaveCount(6);
        Languages.Select(l => Loc.GetIn(l, "dungeon.guarded_tag")).Distinct().Should().HaveCount(6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShutKeys_AreDrawnGray_AndTheDoorBackIsNot(bool compact)
    {
        var rig = await InTheDen();
        GameConfig.CompactMode = compact;
        string gray = Key(Draw(rig), "V");
        Key(Draw(rig), "X").Should().Be(gray);
        Key(Draw(rig), "N").Should().Be(gray);
        Key(Draw(rig), "Q").Should().Be(gray);
        Key(Draw(rig), "S").Should().NotBe(gray);
        Key(Draw(rig), "F").Should().NotBe(gray);
        rig.Room("den").IsCleared = true;
        foreach (string key in new[] { "V", "X", "N", "Q" }) Key(Draw(rig), key).Should().NotBe(gray, key);

        // The colour code right before the key's letter between its brackets.
        static string Key(string raw, string key) =>
            Regex.Match(raw, "\\[(?:\u001b\\[[0-9;]*m)*?(\u001b\\[[0-9;]*m)" + key + "(?:\u001b\\[[0-9;]*m)+\\]").Groups[1].Value is { Length: > 0 } c
                ? c : throw new InvalidOperationException("no key " + key + " in " + raw.Replace("\u001b", "^"));
    }

    [Fact]
    public async Task TheWebMenu_TellsWhichDoorsAndActionsAreShut()
    {
        var rig = await InTheDen();
        Dictionary<string, bool> Menu()
        {
            var sink = new MemoryStream();
            SessionContext.Current = new SessionContext { Username = "crf", CharacterKey = "crf", OutputStream = sink, ConnectionType = "Web", GmcpEnabled = true, Player = rig.Hero };
            typeof(DungeonLocation).GetMethod("EmitRoomMenu", F)!.Invoke(rig.D, new object[] { rig.Room("den") });
            return WebMenu200Tests.Frames(sink.ToArray()).Single(f => f.Package == "Client.Menu").Json.GetProperty("groups").EnumerateArray()
                .SelectMany(g => g.GetProperty("items").EnumerateArray()).ToDictionary(i => i.GetProperty("key").GetString()!, i => i.GetProperty("enabled").GetBoolean());
        }
        var shut = Menu();
        foreach (string key in new[] { "N", "E", "V", "X", "Q" }) shut[key].Should().BeFalse(key);
        foreach (string key in new[] { "S", "F", "M", "G", "*", "P", "%" }) shut[key].Should().BeTrue(key);
        rig.Room("den").IsCleared = true;
        var open = Menu();
        foreach (string key in new[] { "N", "E", "S", "V", "X", "Q" }) open[key].Should().BeTrue(key);
    }
}
