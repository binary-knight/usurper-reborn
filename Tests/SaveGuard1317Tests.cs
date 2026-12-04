using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

/// <summary>
/// 1.3.17: on the MUD server a save writes under the session's own save key, whatever character it is
/// handed. A character's Name1 is its save key, so a save whose Name1 is another key would write that
/// other character into this session's row. AutoSave, the team vault deposit save and SaveGame now refuse
/// such a write and leave the row as it was. Case and surrounding spaces are ignored; an empty Name1 passes.
/// </summary>
[Collection("SharedGameSingletons")]
public class SaveGuard1317Tests : IDisposable
{
    private const BindingFlags PrivInst = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags PrivStatic = BindingFlags.NonPublic | BindingFlags.Static;
    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", PrivStatic)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", PrivStatic)!;
    private static readonly FieldInfo MudField = typeof(DoorMode).GetField("_mudServerMode", PrivStatic)!;

    private readonly object? _saveBefore = SaveField.GetValue(null);
    private readonly object? _onlineBefore = OnlineField.GetValue(null);
    private readonly object? _mudBefore = MudField.GetValue(null);
    private readonly SessionContext? _ctxBefore = SessionContext.Current;
    private readonly RecordingBackend _backend = new();
    // InitializeSystems builds the session's systems, and their constructors also replace the process-wide
    // fallbacks; every fallback is put back after the test
    private readonly List<(FieldInfo Field, object? Value)> _fallbacks = typeof(SaveSystem).Assembly.GetTypes()
        .Select(t => t.GetField("_fallbackInstance", PrivStatic))
        .Where(f => f != null && !f.DeclaringType!.ContainsGenericParameters)
        .Select(f => (f!, f!.GetValue(null))).ToList();

    public SaveGuard1317Tests()
    {
        SaveSystem.InitializeWithBackend(_backend);
        OnlineField.SetValue(null, true);
        MudField.SetValue(null, true);
    }

    public void Dispose()
    {
        SessionContext.Current = _ctxBefore;
        OnlineField.SetValue(null, _onlineBefore);
        MudField.SetValue(null, _mudBefore);
        SaveField.SetValue(null, _saveBefore);
        foreach (var (field, value) in _fallbacks) field.SetValue(null, value);
    }

    private static void Session(string username, string characterKey)
    {
        var ctx = new SessionContext { Username = username, CharacterKey = characterKey };
        ctx.InitializeSystems();
        SessionContext.Current = ctx;
    }

    private sealed class RecordingBackend : ISaveBackend
    {
        public readonly List<(string Key, string? Name1, string? Name2)> Writes = new();
        private Task<bool> Record(string key, SaveGameData data)
        {
            lock (Writes) Writes.Add((key, data.Player?.Name1, data.Player?.Name2));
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

    private static Character Hero(string name1, string name2, string id) => new()
    {
        Name1 = name1, Name2 = name2, ID = id, Class = CharacterClass.Warrior, Level = 20, HP = 500, MaxHP = 500,
        AI = CharacterAI.Human,
    };

    private static TerminalEmulator Keys(string text, MemoryStream screen) =>
        new(new MemoryStream(Encoding.ASCII.GetBytes(text)), screen);

    // Proof 1: a main's save. The production rows hold a main's Name1 with the account's capitals.
    [Fact]
    public async Task A_main_saves_under_its_account()
    {
        Session("sgmain", "sgmain");
        var hero = Hero("Sgmain", "Mainhero", "sg1317_main");
        (await SaveSystem.Instance.AutoSave(hero, force: true)).Should().BeTrue();
        (await SaveSystem.Instance.SaveGame("sgmain", hero)).Should().BeTrue();
        _backend.Writes.Should().HaveCount(2).And.OnlyContain(w => w.Key == "sgmain" && w.Name2 == "Mainhero");
    }

    // Proof 2: an alt's save.
    [Fact]
    public async Task An_alt_saves_under_its_alt_key()
    {
        Session("sgalt", "sgalt__alt");
        var hero = Hero("sgalt__alt", "Althero", "sg1317_alt");
        (await SaveSystem.Instance.AutoSave(hero, force: true)).Should().BeTrue();
        (await SaveSystem.Instance.SaveGame("sgalt__alt", hero)).Should().BeTrue();
        _backend.Writes.Should().HaveCount(2).And.OnlyContain(w => w.Key == "sgalt__alt" && w.Name2 == "Althero");
    }

    // Proof 3: a renamed character's save. The display name differs from the key, and the character takes a
    // new family surname through the marriage ceremony prompt.
    [Fact]
    public async Task A_renamed_character_still_saves()
    {
        Session("sgwed", "sgwed__alt");
        var hero = Hero("sgwed__alt", "Wedhero", "sg1317_wed");
        var screen = new MemoryStream();
        await MarriageSurnameHelper.OfferAsync(Keys("2\r\nNewname\r\n", screen), hero, "Spouse");
        hero.FamilySurname.Should().Be("Newname", "the ceremony set the surname; screen: " + Encoding.UTF8.GetString(screen.ToArray()));
        hero.DisplayName.Should().Contain("Newname");

        (await SaveSystem.Instance.AutoSave(hero, force: true)).Should().BeTrue();
        (await SaveSystem.Instance.SaveGame("sgwed__alt", hero)).Should().BeTrue();
        _backend.Writes.Should().HaveCount(2).And.OnlyContain(w => w.Key == "sgwed__alt" && w.Name2 == "Wedhero");
    }

    // Proof 4: the foreign write. Another account's character handed to this session's saves is refused.
    [Fact]
    public async Task Another_characters_save_is_refused_and_writes_nothing()
    {
        Session("sglead", "sglead__alt");
        var other = Hero("sgother", "Otherhero", "sg1317_other");
        (await SaveSystem.Instance.AutoSave(other, force: true)).Should().BeFalse();
        (await SaveSystem.Instance.AutoSave(other)).Should().BeFalse();
        (await SaveSystem.Instance.SaveGame("sglead__alt", other)).Should().BeFalse();
        _backend.Writes.Should().BeEmpty("no row may be written with another character in it");
    }

    // Proof 4, end to end: the group loot path that wrote a follower into the leader's row (on this branch the
    // loot code still hands AutoSave the follower; the guard alone stops the write).
    [Fact]
    public async Task The_follower_loot_pass_never_writes_the_follower_into_the_leaders_row()
    {
        Session("sgloot", "sgloot__alt");
        var leaderScreen = new MemoryStream();
        var followerScreen = new MemoryStream();
        var leader = new Character
        {
            Name1 = "sgloot__alt", Name2 = "Lootlead", ID = "sg1317_lead", Class = CharacterClass.Jester, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Human,
        };
        var follower = new Character
        {
            Name1 = "sgfollow", Name2 = "Lootfollow", ID = "sg1317_follow", Class = CharacterClass.Paladin, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Human, RemoteTerminal = Keys(string.Concat(Enumerable.Repeat("P\r\n", 40)), followerScreen),
        };
        var ally = new Character
        {
            Name1 = "Lootally", Name2 = "Lootally", ID = "sg1317_ally", Class = CharacterClass.Warrior, Level = 40, HP = 900, MaxHP = 900,
            AI = CharacterAI.Computer, Strength = 100,
        };
        var loot = new Item { Name = "Test Plate", Type = global::ObjType.Body, Armor = 60, Value = 500, IsIdentified = true, MinLevel = 1 };
        var monster = new Monster { Name = "Test Ogre", Level = 30, HP = 0, MaxHP = 100 };

        var combat = new CombatEngine(Keys(string.Concat(Enumerable.Repeat("Y\r\n", 40)), leaderScreen));
        typeof(CombatEngine).GetField("currentPlayer", PrivInst)!.SetValue(combat, leader);
        typeof(CombatEngine).GetField("currentTeammates", PrivInst)!.SetValue(combat, new List<Character> { follower, ally });

        await (Task)typeof(CombatEngine).GetMethod("DisplayEquipmentDrop", PrivInst)!.Invoke(combat, new object[] { loot, monster, follower })!;
        await Task.Delay(200);

        ally.GetEquipment(EquipmentSlot.Body).Should().NotBeNull("the ally took the plate the follower passed on");
        _backend.Writes.Should().NotContain(w => w.Name2 == "Lootfollow", "the follower's character must never land in the leader's row");
        // without the loot fix the save is refused and nothing is written; with it, only the leader is written
        _backend.Writes.Should().NotContain(w => w.Key != "sgloot__alt" || w.Name2 != "Lootlead");
    }

    [Fact]
    public void Compare_ignores_case_and_surrounding_spaces_and_lets_an_empty_name1_pass()
    {
        Session("sgcmp", "sgcmp__alt");
        SaveSystem.RefuseForeignSave(Hero(" SGCMP__ALT ", "Cmp", "sg1317_cmp1"), "sgcmp__alt", "test").Should().BeFalse();
        SaveSystem.RefuseForeignSave(Hero("", "Cmp", "sg1317_cmp2"), "sgcmp__alt", "test").Should().BeFalse("an empty Name1 passes");
        SaveSystem.RefuseForeignSave(Hero("sgcmp", "Cmp", "sg1317_cmp3"), "sgcmp__alt", "test").Should().BeTrue("the main is not the alt");
    }

    [Fact]
    public void Off_the_mud_server_nothing_is_refused()
    {
        Session("sgoff", "sgoff");
        MudField.SetValue(null, false);
        SaveSystem.RefuseForeignSave(Hero("someone", "Else", "sg1317_off"), "sgoff", "test").Should().BeFalse();
    }
}
