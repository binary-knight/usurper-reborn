using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

/// <summary>
/// 1.3.17: in a group, a drop offered to a follower runs on the leader's session. When the follower
/// passed and the leader's ally took the item, the code saved "player", which there is the follower,
/// with AutoSave, and AutoSave writes under the session's own save key. The follower's character was
/// written into the leader's save row. The fix saves the leader there; the follower's own session keeps
/// saving the follower.
/// </summary>
[Collection("SharedGameSingletons")]
public class FollowerLootSave1317Tests : IDisposable
{
    private const BindingFlags PrivInst = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags PrivStatic = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", PrivStatic)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", PrivStatic)!;

    private readonly object? _saveBefore = SaveField.GetValue(null);
    private readonly object? _onlineBefore = OnlineField.GetValue(null);
    private readonly SessionContext? _ctxBefore = SessionContext.Current;
    private readonly RecordingBackend _backend = new();
    // InitializeSystems builds the session's systems, and their constructors also replace the process-wide
    // fallbacks; every fallback is put back after the test
    private readonly List<(FieldInfo Field, object? Value)> _fallbacks = typeof(SaveSystem).Assembly.GetTypes()
        .Select(t => t.GetField("_fallbackInstance", PrivStatic))
        .Where(f => f != null && !f.DeclaringType!.ContainsGenericParameters)
        .Select(f => (f!, f!.GetValue(null))).ToList();

    public FollowerLootSave1317Tests()
    {
        SaveSystem.InitializeWithBackend(_backend);
        OnlineField.SetValue(null, true);
        // the leader plays an alt: the session's save key is the alt key
        var ctx = new SessionContext { Username = "lead", CharacterKey = "lead__alt" };
        ctx.InitializeSystems();
        SessionContext.Current = ctx;
    }

    public void Dispose()
    {
        SessionContext.Current = _ctxBefore;
        OnlineField.SetValue(null, _onlineBefore);
        SaveField.SetValue(null, _saveBefore);
        foreach (var (field, value) in _fallbacks) field.SetValue(null, value);
    }

    private sealed class RecordingBackend : ISaveBackend
    {
        public readonly TaskCompletionSource Saved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<(string Key, string? Name1, string? Name2)> Writes = new();
        private Task<bool> Record(string key, SaveGameData data)
        {
            lock (Writes) Writes.Add((key, data.Player?.Name1, data.Player?.Name2));
            Saved.TrySetResult();
            return Task.FromResult(true);
        }
        public Task<bool> WriteGameData(string playerName, SaveGameData data) => Record(playerName, data);
        public Task<bool> WriteAutoSave(string playerName, SaveGameData data) => Record(playerName, data);
        public Task<SaveGameData?> ReadGameData(string playerName) => Task.FromResult<SaveGameData?>(null);
        public Task<SaveGameData?> ReadGameDataByFileName(string fileName) => Task.FromResult<SaveGameData?>(null);
        public bool GameDataExists(string playerName) => false;
        public bool DeleteGameData(string playerName) => false;
        public List<SaveInfo> GetAllSaves() => new();
        public List<SaveInfo> GetPlayerSaves(string playerName) => new();
        public SaveInfo? GetMostRecentSave(string playerName) => null;
        public List<string> GetAllPlayerNames() => new();
        public bool IsDisplayNameTaken(string displayName, string excludeUsername) => false;
        public void CreateBackup(string playerName) { }
        public string GetSaveDirectory() => Path.GetTempPath();
    }

    // The leader drains the channel before opening the offer. Send the pass only
    // once the prompt is being written, just as the follower loop would.
    private sealed class FollowerScreen(Character follower) : MemoryStream
    {
        public bool Answered { get; private set; }
        public override void Write(byte[] buffer, int offset, int count)
        {
            base.Write(buffer, offset, count);
            if (!Answered && follower.IsAwaitingCombatInput)
                Answered = follower.CombatInputChannel!.Writer.TryWrite("P");
        }
    }

    private static TerminalEmulator Keys(string key, MemoryStream screen) =>
        new(new MemoryStream(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(key + "\r\n", 40)))), screen);

    private static string Text(MemoryStream screen) =>
        System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(screen.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");

    [Fact]
    public async Task A_follower_passing_to_the_leaders_ally_never_writes_the_follower_into_the_leaders_row()
    {
        var leaderScreen = new MemoryStream();
        var leader = new Character
        {
            Name1 = "lead__alt", Name2 = "Leadalt", ID = "fl1317_lead", Class = CharacterClass.Jester, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Human,
        };
        var follower = new Character
        {
            Name1 = "follow", Name2 = "Followchar", ID = "fl1317_follow", Class = CharacterClass.Paladin, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Human,
            CombatInputChannel = Channel.CreateBounded<string>(1),
        };
        var followerScreen = new FollowerScreen(follower);
        follower.RemoteTerminal = new TerminalEmulator(Stream.Null, followerScreen);
        var ally = new Character
        {
            Name1 = "Allyguard", Name2 = "Allyguard", ID = "fl1317_ally", Class = CharacterClass.Warrior, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Computer, Strength = 100,
        };
        var loot = new Item
        {
            Name = "Test Plate", Type = global::ObjType.Body, Armor = 60, Value = 500, IsIdentified = true, MinLevel = 1,
        };
        var monster = new Monster { Name = "Test Ogre", Level = 30, HP = 0, MaxHP = 100 };

        var combat = new CombatEngine(Keys("Y", leaderScreen));   // the leader approves the ally's upgrade
        typeof(CombatEngine).GetField("currentPlayer", PrivInst)!.SetValue(combat, leader);
        typeof(CombatEngine).GetField("currentTeammates", PrivInst)!.SetValue(combat, new List<Character> { follower, ally });

        await (Task)typeof(CombatEngine).GetMethod("DisplayEquipmentDrop", PrivInst)!.Invoke(combat, new object[] { loot, monster, follower })!;
        followerScreen.Answered.Should().BeTrue("the follower actively passed the offer");
        await _backend.Saved.Task.WaitAsync(TimeSpan.FromSeconds(5));

        ally.GetEquipment(EquipmentSlot.Body).Should().NotBeNull("the ally took the plate the follower passed on; leader saw: " + Text(leaderScreen) + " | follower saw: " + Text(followerScreen));
        _backend.Writes.Should().NotBeEmpty("taking the item is saved");
        _backend.Writes.Should().NotContain(w => w.Name2 == "Followchar",
            "the follower's character must never be written from the leader's session");
        _backend.Writes.Should().OnlyContain(w => w.Key == "lead__alt" && w.Name2 == "Leadalt");
    }

    [Fact]
    public async Task Passing_with_an_ally_selected_saves_the_player_not_the_ally()
    {
        var leaderScreen = new MemoryStream();
        var leader = new Character
        {
            Name1 = "lead__alt", Name2 = "Leadalt", ID = "fl1317_lead2", Class = CharacterClass.Jester, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Human,
        };
        var ally = new Character
        {
            Name1 = "Allyguard", Name2 = "Allyguard", ID = "fl1317_ally2", Class = CharacterClass.Warrior, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Computer, Strength = 100,
        };
        var loot = new Item
        {
            Name = "Test Plate", Type = global::ObjType.Body, Armor = 60, Value = 500, IsIdentified = true, MinLevel = 1,
        };
        var monster = new Monster { Name = "Test Ogre", Level = 30, HP = 0, MaxHP = 100 };
        // the leader selects the ally with > and passes; then approves the ally's upgrade
        var keys = new MemoryStream(Encoding.ASCII.GetBytes(">\r\nP\r\n" + string.Concat(Enumerable.Repeat("Y\r\n", 40))));
        var combat = new CombatEngine(new TerminalEmulator(keys, leaderScreen));
        typeof(CombatEngine).GetField("currentPlayer", PrivInst)!.SetValue(combat, leader);
        typeof(CombatEngine).GetField("currentTeammates", PrivInst)!.SetValue(combat, new List<Character> { ally });

        await (Task)typeof(CombatEngine).GetMethod("DisplayEquipmentDrop", PrivInst)!.Invoke(combat, new object[] { loot, monster, leader })!;
        await _backend.Saved.Task.WaitAsync(TimeSpan.FromSeconds(5));

        ally.GetEquipment(EquipmentSlot.Body).Should().NotBeNull("the ally took the plate the player passed on; leader saw: " + Text(leaderScreen));
        _backend.Writes.Should().NotBeEmpty();
        _backend.Writes.Should().NotContain(w => w.Name2 == "Allyguard", "an ally's character is never written as the player");
        _backend.Writes.Should().OnlyContain(w => w.Key == "lead__alt" && w.Name2 == "Leadalt");
    }
}
