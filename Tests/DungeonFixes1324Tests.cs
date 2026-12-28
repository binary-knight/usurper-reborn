using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Data;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24, small dungeon faults: a feature is told as opened only when it was, a chest opened with Investigate is a
/// treasure cache for the Captain's errand, the chamber of a settled Old God counts as cleared, the page after a
/// resurrection shows the count that is left and no bare number, and leaving an XP share prompt is no error.
/// Each test calls the screen's own method; the prompt loop around it is not walked. Saves go to a temporary database.
/// </summary>
[Collection("SharedGameSingletons")]
public class DungeonFixes1324Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo LmField = typeof(LocationManager).GetField("_fallbackInstance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;
    private static readonly FieldInfo BossField = typeof(OldGodBossSystem).GetField("instance", SNP)!;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"usurper-df-{Guid.NewGuid():N}");
    private readonly object? _saveBefore = SaveField.GetValue(null);
    private readonly object? _lmBefore = LmField.GetValue(null);
    private readonly object? _doorBefore = DoorField.GetValue(null);
    private readonly object? _onlineBefore = OnlineField.GetValue(null);
    private readonly object? _bossBefore = BossField.GetValue(null);
    private readonly bool _pacing = Pacing.Disabled, _sr = GameConfig.ScreenReaderMode, _compact = GameConfig.CompactMode;
    private readonly bool _permadeath = GameConfig.OnlinePermadeathEnabled;
    private readonly DifficultyMode _difficulty = DifficultySystem.CurrentDifficulty;
    private readonly string _lang = GameConfig.Language;
    private readonly SessionContext? _ctx = SessionContext.Current;
    private readonly LocationManager _lm;
    private readonly MemoryStream _out = new();
    private SessionContext? _session;

    public DungeonFixes1324Tests()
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
    }

    public void Dispose()
    {
        _session?.Dispose();
        SessionContext.Current = _ctx;
        Pacing.Disabled = _pacing;
        GameConfig.Language = _lang;
        GameConfig.ScreenReaderMode = _sr;
        GameConfig.CompactMode = _compact;
        GameConfig.OnlinePermadeathEnabled = _permadeath;
        DifficultySystem.CurrentDifficulty = _difficulty;
        SaveField.SetValue(null, _saveBefore);
        LmField.SetValue(null, _lmBefore);
        DoorField.SetValue(null, _doorBefore);
        OnlineField.SetValue(null, _onlineBefore);
        BossField.SetValue(null, _bossBefore);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class Dice : Random
    {
        public readonly Queue<int> Numbers = new();
        public Dice() : base(5) { }
        public override double NextDouble() => 0.9;
        public override int Next(int max) => Numbers.Count > 0 ? Numbers.Dequeue() : base.Next(max);
    }

    private TerminalEmulator Term(params string[] lines)
    {
        _out.SetLength(0);
        return new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 60))), _out);
    }

    private string Shown() => Regex.Replace(Encoding.UTF8.GetString(_out.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");

    private static async Task<object?> Call(object target, string method, params object?[] args)
    {
        var m = target.GetType().GetMethod(method, F) ?? throw new MissingMethodException(target.GetType().Name, method);
        try
        {
            var result = m.Invoke(target, args);
            if (result is Task t) await t;
            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    private static Character Hero(int level = 30) => new()
    {
        Name1 = "Fixtester", Name2 = "Fixtester", ID = "df1324", AI = CharacterAI.Human, Class = CharacterClass.Warrior,
        Race = CharacterRace.Human, Level = level, HP = 9000, MaxHP = 9000, BaseMaxHP = 9000, Strength = 900, BaseStrength = 900,
        Defence = 300, BaseDefence = 300, Dexterity = 200, BaseDexterity = 200, Agility = 200, BaseAgility = 200,
        Constitution = 200, BaseConstitution = 200, Stamina = 300, BaseStamina = 300, Mental = 100, AutoHeal = false,
        CombatSpeed = CombatSpeed.Instant, Healing = 0,
    };

    private DungeonLocation Dungeon(Character hero, DungeonFloor floor, Dice? dice = null)
    {
        var d = (DungeonLocation)_lm.GetLocation(GameLocation.Dungeons)!;
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(d, hero);
        void Set(string field, object value) => typeof(DungeonLocation).GetField(field, F)!.SetValue(d, value);
        Set("currentDungeonLevel", floor.Level);
        Set("currentFloor", floor);
        Set("inRoomMode", true);
        Set("dungeonRandom", dice ?? new Dice());
        d.teammates.Clear();
        return d;
    }

    private static void On(DungeonLocation d, TerminalEmulator term) => typeof(BaseLocation).GetField("terminal", F)!.SetValue(d, term);

    private SessionContext Session(Character? hero = null)
    {
        _session = new SessionContext { Username = "fixtester", Language = "en", Player = hero };
        _session.InitializeSystems();
        SessionContext.Current = _session;
        return _session;
    }

    // ---------------------------------------------------------------- a feature is opened when it is

    /// <summary>The two features that can fail or be left alone; which one a feature turns into is the game's chance and not walked.</summary>
    private async Task<string> AtTheGate(string challenge, long strength, params string[] answers)
    {
        var hero = Hero();
        hero.Strength = strength;
        var gate = new RoomFeature("rusted gate", "A corroded iron gate blocks a passage.", FeatureInteraction.Open);
        await Call(FeatureInteractionSystem.Instance, challenge, gate, hero, 100, Term(answers), new FeatureOutcome());
        return Shown();
    }

    [Fact]
    public async Task AGateThatHolds_IsNotToldAsOpened()
    {
        string text = await AtTheGate("HandleSkillChallenge", 0);   // needs 33 on a die of 20
        text.Should().Contain(Loc.Get("feature.failed"));
        text.Should().NotContain("You open the rusted gate");
        text.Should().Contain("rusted gate").And.Contain("A corroded iron gate blocks a passage.");
    }

    [Fact]
    public async Task AGateThatGives_IsToldAsOpened()
    {
        string text = await AtTheGate("HandleSkillChallenge", 900);
        text.Should().Contain(Loc.Get("feature.success"));
        text.IndexOf("You open the rusted gate", StringComparison.Ordinal).Should().BeGreaterThan(text.IndexOf(Loc.Get("feature.success"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task AGateLeftAlone_IsNotToldAsOpened()
    {
        string text = await AtTheGate("HandleRiskReward", 900, "N");
        text.Should().Contain(Loc.Get("feature.leave_undisturbed"));
        text.Should().NotContain("You open the rusted gate").And.Contain("A corroded iron gate blocks a passage.");
    }

    // ---------------------------------------------------------------- the Captain's treasure cache

    private async Task<(Character Hero, string Text)> Investigate(int chest, params string[] flags)
    {
        var hero = Hero(5);
        foreach (string f in flags) hero.HintsShown.Add(f);
        var room = new DungeonRoom { Id = "vault", Name = "Vault", Description = "Dust.", IsExplored = true, IsCleared = true, HasEvent = true, EventType = DungeonEventType.TreasureChest };
        var floor = new DungeonFloor { Level = 2, Theme = DungeonTheme.Catacombs, CurrentRoomId = "vault", EntranceRoomId = "vault" };
        floor.Rooms.Add(room);
        var dice = new Dice();
        dice.Numbers.Enqueue(chest);   // 0 to 6 treasure, 7 and 8 a trap, 9 a mimic
        var d = Dungeon(hero, floor, dice);
        On(d, Term("O"));
        await Call(d, "ProcessRoomChoice", "V");
        return (hero, Shown());
    }

    [Fact]
    public async Task AChestOpenedWithInvestigate_IsTheCaptainsTreasureCache()
    {
        var (hero, text) = await Investigate(0, "aldric_quest_active", "quest_scout_enter_dungeon", "quest_scout_kill_monster");
        text.Should().Contain(Loc.Get("dungeon.chest_opens_treasure"));
        hero.HintsShown.Should().Contain("quest_scout_find_treasure");
        text.Should().Contain(Loc.Get("aldric_quest.treasure_updated")).And.Contain(Loc.Get("aldric_quest.all_complete"));
    }

    [Theory]
    [InlineData(7, "aldric_quest_active")]   // a trap is no cache
    [InlineData(0, "")]                      // no errand taken
    public async Task ATrappedChest_OrNoErrand_CountsNothing(int chest, string flag)
    {
        var (hero, text) = await Investigate(chest, flag);
        hero.HintsShown.Should().NotContain("quest_scout_find_treasure");
        text.Should().NotContain(Loc.Get("aldric_quest.treasure_updated"));
    }

    // ---------------------------------------------------------------- the chamber of a settled god

    private static DungeonRoom BossRoom(DungeonFloor floor) => floor.Rooms.Single(r => r.IsBossRoom);

    private DungeonFloor Load(DungeonLocation d, Character hero, int level)
    {
        object result = typeof(DungeonLocation).GetMethod("GenerateOrRestoreFloor", F)!.Invoke(d, new object[] { hero, level })!;
        return (DungeonFloor)result.GetType().GetField("Floor")!.GetValue(result)!;
    }

    [Theory]
    [InlineData(GodStatus.Defeated, BossOutcome.Defeated)]
    [InlineData(GodStatus.Saved, BossOutcome.Saved)]
    [InlineData(GodStatus.Allied, BossOutcome.Allied)]
    public async Task ASettledGodsRoom_IsClearedAtOnce_AndStaysSo(GodStatus status, BossOutcome outcome)
    {
        var hero = Hero(45);
        Session(hero);
        var floor = DungeonGenerator.GenerateFloor(40);
        floor.CurrentRoomId = BossRoom(floor).Id;
        BossRoom(floor).IsExplored = true;
        var d = Dungeon(hero, floor);
        StoryProgressionSystem.Instance.OldGodStates[OldGodType.Veloura].Status = status;
        var term = Term();
        On(d, term);
        var leaving = () => Call(d, "HandleGodEncounterResult", new BossEncounterResult { Success = true, Outcome = outcome, God = OldGodType.Veloura }, hero, term);
        (await leaving.Should().ThrowAsync<LocationExitException>()).Which.DestinationLocation.Should().Be(GameLocation.MainStreet);
        BossRoom(floor).IsCleared.Should().BeTrue("the god is gone and the chamber is empty");
        floor.BossDefeated.Should().BeTrue();
        await Call(d, "CopyFloorState", hero);
        BossRoom(Load(d, hero, 40)).IsCleared.Should().BeTrue();
    }

    [Fact]
    public async Task KillingAnOldGod_ClearsHisRoom()
    {
        var hero = Hero(60);
        hero.HP = hero.MaxHP = hero.BaseMaxHP = 50_000_000;
        hero.Strength = hero.BaseStrength = 5_000_000;
        hero.Healing = hero.MaxPotions; hero.ManaPotions = hero.MaxManaPotions;   // so no monk comes to sell potions after the fight
        Session(hero);
        BossField.SetValue(null, new OldGodBossSystem());
        var floor = DungeonGenerator.GenerateFloor(25);
        floor.CurrentRoomId = BossRoom(floor).Id;
        var d = Dungeon(hero, floor);
        On(d, Term(new[] { "Y", "", "1", "" }.Concat(Enumerable.Repeat(new[] { "A", "", "P" }, 200).SelectMany(x => x)).ToArray()));
        var fight = () => Call(d, "ProcessRoomChoice", "F");
        await fight.Should().ThrowAsync<LocationExitException>();
        StoryProgressionSystem.Instance.OldGodStates[OldGodType.Maelketh].Status.Should().Be(GodStatus.Defeated);
        BossRoom(floor).IsCleared.Should().BeTrue();
    }

    [Theory]
    [InlineData(OldGodType.Veloura, 40, GodStatus.Saved, true)]     // settled before this rule: the save says uncleared
    [InlineData(OldGodType.Aurelion, 85, GodStatus.Defeated, true)] // settled in the Temple, his floor was not there to be told
    [InlineData(OldGodType.Veloura, 40, GodStatus.Awakened, false)] // spared: can be met again
    [InlineData(OldGodType.Veloura, 40, GodStatus.Imprisoned, false)]
    [InlineData(OldGodType.Manwe, 100, GodStatus.Defeated, false)]  // his ending has its own way
    public void AFloorLoadedAfterTheGodIsSettled_HasAnEmptyChamber(OldGodType god, int level, GodStatus status, bool cleared)
    {
        var hero = Hero(90);
        Session(hero);
        StoryProgressionSystem.Instance.OldGodStates[god].Status = status;
        var d = Dungeon(hero, DungeonGenerator.GenerateFloor(3));
        BossRoom(Load(d, hero, level)).IsCleared.Should().Be(cleared, "a floor entered for the first time");
        var state = new DungeonFloorState { FloorLevel = level, LastVisitedAt = DateTime.Now };
        foreach (var r in DungeonGenerator.GenerateFloor(level).Rooms) state.RoomStates[r.Id] = new DungeonRoomState { RoomId = r.Id, IsExplored = true };
        hero.DungeonFloorStates[level] = state;
        BossRoom(Load(d, hero, level)).IsCleared.Should().Be(cleared, "a floor kept in the save");
    }

    // ---------------------------------------------------------------- after a resurrection

    [Theory]
    [InlineData("1", "Revives: 1/3")]    // the gods: one of the two revives is spent
    [InlineData("2", null)]              // the temple: paid in gold, no revive spent
    public async Task ThePageAfterAResurrection_ShowsTheCount_AndNoBareNumber(string choice, string? count)
    {
        var hero = Hero(5);
        hero.HP = 0; hero.Resurrections = 2; hero.Gold = 2000; hero.Location = (int)GameLocation.Dungeons;
        Session(hero);
        GameConfig.OnlinePermadeathEnabled = false;
        DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
        var result = new CombatResult { Player = hero, Outcome = CombatOutcome.PlayerDied, Monster = new Monster { Name = "Rival", Level = 8, HP = 80, MaxHP = 80 } };
        var term = Term("", choice);
        term.ServerEchoes = true;   // as online: the typed line stands behind the question
        await Call(new CombatEngine(term), "HandlePlayerDeath", result);
        string text = Shown();
        text.Should().Contain($"{Loc.Get("death.your_choice")} {choice}\n");
        text.Should().Contain(Loc.Get("death.resurrected"));
        text.Split('\n').Select(r => r.Trim()).Should().NotContain(choice, "the typed key stands behind the question already");
        if (count != null) text.Should().Contain(count);
        else text.Should().NotContain("Revives:");
    }

    /// <summary>
    /// A BBS door reads one key and does not show it, so there the game's own number is the only sign and stays. The
    /// door's line is a file full of "1" and Enter here: what is written stands in it, and so does the key that was read.
    /// </summary>
    [Fact]
    public async Task ADoorThatReadsKeysSilently_StillShowsTheNumber()
    {
        string file = Path.Combine(_dir, "door.raw");
        File.WriteAllText(file, string.Concat(Enumerable.Repeat("1\r", 60_000)), Encoding.ASCII);
        var instance = typeof(BBSTerminalAdapter).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!;
        var old = BBSTerminalAdapter.Instance;
        var info = new BBSSessionInfo { CommType = ConnectionType.Telnet, Emulation = TerminalEmulation.ANSI };
        var hero = Hero(5);
        hero.HP = 0; hero.Resurrections = 2;
        Session(hero);
        try
        {
            using (var line = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 1))
            {
                var socket = new SocketTerminal(info);
                typeof(SocketTerminal).GetField("_rawHandleStream", F)!.SetValue(socket, line);
                typeof(SocketTerminal).GetField("_usingRawHandle", F)!.SetValue(socket, true);
                _ = new BBSTerminalAdapter(socket);
                DoorField.SetValue(null, info);
                await Call(new CombatEngine(new TerminalEmulator()), "PresentResurrectionChoices", new CombatResult { Player = hero, Outcome = CombatOutcome.PlayerDied });
            }
        }
        finally { instance.SetValue(null, old); DoorField.SetValue(null, null); }
        hero.Resurrections.Should().Be(1, "the key was read");
        string shown = Regex.Replace(File.ReadAllText(file), "\u001b\\[[0-9;?]*[A-Za-z]", "");
        shown.Should().MatchRegex(Regex.Escape(Loc.Get("death.your_choice")) + " \r?11\r\n", "the key read and the number written");
    }

    // ---------------------------------------------------------------- the XP split

    [Theory]
    [InlineData("")]
    [InlineData("B")]
    [InlineData("b")]
    public async Task LeavingTheShareQuestion_IsNoError(string back)
    {
        var (hero, text) = await Shares(back);
        text.Should().NotContain(Loc.Get("dungeon.invalid_percentage"));
        hero.TeamXPPercent.Should().Equal(75, 25, 0, 0, 0);
    }

    [Theory]
    [InlineData("many")]
    [InlineData("-5")]
    public async Task ANumberThatIsNone_IsStillAnError(string typed)
    {
        var (hero, text) = await Shares(typed);
        text.Should().Contain(Loc.Get("dungeon.invalid_percentage"));
        hero.TeamXPPercent.Should().Equal(75, 25, 0, 0, 0);
    }

    [Fact]
    public async Task AShareThatFits_IsStillSet()
    {
        var (hero, _) = await Shares("60");
        hero.TeamXPPercent.Should().Equal(60, 25, 0, 0, 0);
    }

    private async Task<(Character, string)> Shares(string typed)
    {
        var hero = Hero();
        hero.TeamXPIsExplicit = true;
        hero.TeamXPPercent = new[] { 75, 25, 0, 0, 0 };
        var d = Dungeon(hero, DungeonGenerator.GenerateFloor(3));
        d.teammates.Add(new NPC { ID = "df_ally", Name1 = "Ally", Name2 = "Ally", HP = 10, MaxHP = 10, Level = 5 });
        On(d, Term("0", typed, "B"));
        await Call(d, "ShowXPDistributionMenu");
        return (hero, Shown());
    }
}
