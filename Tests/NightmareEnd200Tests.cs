using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperConsole;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;
using Xunit.Abstractions;

namespace UsurperReborn.Tests;

/// <summary>
/// What follows a death in Nightmare mode, in single player: the dead hero is not raised, by the place or by an Old God, no save
/// is written after "erased", and the next hero of the same run, loaded or made, can play. The death is the fight's own
/// (CombatEngine.HandlePlayerDeath). A death in another mode goes on as before, and online the session decides.
/// </summary>
[Collection("SharedGameSingletons")]
public class NightmareEnd200Tests : IDisposable
{
    private const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static, INP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static FieldInfo Of(Type t, string name) => t.GetField(name, SNP) ?? throw new MissingFieldException(t.Name, name);
    private static readonly FieldInfo[] Fields = { Of(typeof(SaveSystem), "instance"), Of(typeof(DoorMode), "_sessionInfo"), Of(typeof(DoorMode), "_onlineMode"), Of(typeof(GameEngine), "_fallbackInstance"), Of(typeof(GameEngine), "_staticIsIntentionalExit"), Of(typeof(BaseLocation), "_lastCompanionDeathCheckDay") };

    private readonly ITestOutputHelper _say;
    private readonly object?[] _old = Fields.Select(f => f.GetValue(null)).ToArray();
    private readonly SessionContext? _session = SessionContext.Current;
    private readonly bool _pacing = Pacing.Disabled;
    private readonly string _language = GameConfig.Language;
    private readonly DifficultyMode _difficulty = DifficultySystem.CurrentDifficulty;
    private readonly GameEngine _engine = GameEngine.Instance;
    private readonly bool _goneBefore;
    private readonly Store _store = new();
    private readonly MemoryStream _out = new();
    private readonly TerminalEmulator _term;
    private readonly LocationManager _places;
    private readonly Dictionary<GameLocation, BaseLocation> _all;

    public NightmareEnd200Tests(ITestOutputHelper say)
    {
        _say = say;
        SessionContext.Current = null;
        Pacing.Disabled = true;
        GameConfig.Language = "en";
        Fields[1].SetValue(null, null); Fields[2].SetValue(null, false); Fields[5].SetValue(null, int.MaxValue);
        SaveSystem.InitializeWithBackend(_store);
        _goneBefore = _engine.IsPermadeath;
        _engine.IsPermadeath = false;
        _term = new TerminalEmulator(new MemoryStream(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("y\n", 200)))), _out);   // yes, whatever is asked
        _places = new LocationManager(_term);
        _all = (Dictionary<GameLocation, BaseLocation>)typeof(LocationManager).GetField("locations", INP)!.GetValue(_places)!;
    }

    public void Dispose()
    {
        _engine.IsPermadeath = _goneBefore;
        DifficultySystem.CurrentDifficulty = _difficulty;
        for (int i = 0; i < Fields.Length; i++) Fields[i].SetValue(null, _old[i]);
        Pacing.Disabled = _pacing;
        GameConfig.Language = _language;
        SessionContext.Current = _session;
    }

    private static Character Hero(string name, int resurrections = 0) => new()
    {
        Name1 = name, Name2 = name, Class = CharacterClass.Warrior, Level = 20, HP = 300, MaxHP = 300, Resurrections = resurrections, AI = CharacterAI.Human,
    };

    private async Task<Character> Dies(int resurrections)
    {
        DifficultySystem.CurrentDifficulty = DifficultyMode.Nightmare;
        var hero = Hero("Night Hero", resurrections);
        _all[GameLocation.MainStreet] = new Fight(_term);
        _all[GameLocation.TheInn] = new Stay(hero, _term);
        await _places.EnterLocation(GameLocation.MainStreet, hero);
        _say.WriteLine($"resurrections {resurrections}: alive {hero.IsAlive}, health {hero.HP}, written after the death: {string.Join(", ", _store.Written)}");
        return hero;
    }

    private async Task<int> Stays(Character hero)
    {
        var place = new Stay(hero, _term);
        await place.Run();
        return place.Turns;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task TheDeadHeroIsNotRaised(int resurrections) => Assert.False((await Dies(resurrections)).IsAlive);

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task NoSaveIsWrittenAfterTheDeath(int resurrections)
    {
        await Dies(resurrections);
        Assert.Empty(_store.Written);
    }

    [Fact]
    public async Task AHeroWithNoDeathBeforeStaysInAPlace() => Assert.Equal(3, await Stays(Hero("Next Hero")));

    [Fact]
    public async Task ADeathInAnotherModeStillOffersTheResurrection()
    {
        DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
        var hero = Hero("Day Hero", 3);
        _all[GameLocation.MainStreet] = new Fall(_term);
        _all[GameLocation.TheInn] = new Stay(hero, _term);
        await _places.EnterLocation(GameLocation.MainStreet, hero);
        Assert.Equal((300L, 2), (hero.HP, (int)hero.Resurrections));
        Assert.NotEmpty(_store.Written);
    }

    private async Task<long> AfterAnOldGod(bool nightmare)
    {
        DifficultySystem.CurrentDifficulty = nightmare ? DifficultyMode.Nightmare : DifficultyMode.Normal;
        var hero = Hero("God Hero", 3);
        if (nightmare) await new Fight(_term).EnterLocation(hero, _term); else hero.HP = 0;
        await (Task)typeof(OldGodBossSystem).GetMethod("HandlePlayerDefeated", INP)!.Invoke(new OldGodBossSystem(), new object[] { hero, UsurperRemake.Data.OldGodsData.GetGodBossData(OldGodType.Thorgrim), _term })!;
        return hero.HP;
    }

    [Fact]
    public async Task AnOldGodDoesNotSendTheDeadHeroBack() => Assert.Equal(0, await AfterAnOldGod(nightmare: true));

    [Fact]
    public async Task InAnotherModeAnOldGodStillSendsTheHeroBack() => Assert.Equal(75, await AfterAnOldGod(nightmare: false));

    [Fact]
    public void OnlineTheMarkOfTheEngineDecidesNothing()
    {
        var gone = typeof(GameEngine).GetProperty("HeroGoneForGood", SNP);
        Assert.NotNull(gone);
        _engine.IsPermadeath = true;
        Assert.True((bool)gone!.GetValue(null)!);
        Fields[2].SetValue(null, true);
        Assert.False((bool)gone.GetValue(null)!);
    }

    [Theory]
    [InlineData("loaded, no death before", "in town yes")]
    [InlineData("loaded", "in town yes")]
    [InlineData("made", "asked for the hero yes; the mark stands no")]
    public void TheNextHeroCanPlay(string word, string want)
    {
        string got = IsolatedGame.Run(nameof(RecruitPoolRuns.NextAfterNightmare), word);
        Assert.True(want == got, got);
    }

    /// <summary>The place where the hero falls: the fight's own death, then the way out that a place takes with a dead hero.</summary>
    private sealed class Fight : BaseLocation
    {
        private readonly TerminalEmulator _t;
        public Fight(TerminalEmulator t) : base(GameLocation.MainStreet, "The Fight", "") => _t = t;
        public override async Task EnterLocation(Character player, TerminalEmulator term)
        {
            player.HP = 0;
            var result = new CombatResult { Player = player, Outcome = CombatOutcome.PlayerDied, Monster = new Monster { Name = "Rat", Level = 1, HP = 5, MaxHP = 5 } };
            await (Task)typeof(CombatEngine).GetMethod("HandlePlayerDeath", INP)!.Invoke(new CombatEngine(_t), new object[] { result })!;
            Assert.True(result.IsPermadeath);
        }
    }

    /// <summary>The place where the hero falls in another mode: dead, and nothing more.</summary>
    private sealed class Fall : BaseLocation
    {
        public Fall(TerminalEmulator t) : base(GameLocation.MainStreet, "The Fall", "") { }
        public override Task EnterLocation(Character player, TerminalEmulator term) { player.HP = 0; return Task.CompletedTask; }
    }

    /// <summary>A place without encounters that runs the real loop and lets the hero go after three turns.</summary>
    private sealed class Stay : BaseLocation
    {
        public int Turns;
        public Stay(Character hero, TerminalEmulator term) : base(GameLocation.TheInn, "The Stay", "") { currentPlayer = hero; terminal = term; }
        public override Task EnterLocation(Character player, TerminalEmulator term) { currentPlayer = player; terminal = term; return LocationLoop(); }
        protected override bool ShouldCheckForEncounters() => false;
        protected override Task CheckNarrativeEncounters() => Task.CompletedTask;
        protected override void ShowImmersionText() { }
        protected override void DisplayLocation() { }
        protected override Task<string> GetUserChoice() { Turns++; return Task.FromResult(""); }
        protected override Task<bool> ProcessChoice(string choice) => Task.FromResult(Turns >= 3);
        public Task Run() => LocationLoop();
    }

    /// <summary>A store that notes what it is asked to write; it writes nothing.</summary>
    private sealed class Store : ISaveBackend
    {
        public readonly List<string> Written = new();
        public Task<bool> WriteGameData(string playerName, SaveGameData data) { Written.Add(playerName); return Task.FromResult(true); }
        public Task<SaveGameData?> ReadGameData(string playerName) => Task.FromResult<SaveGameData?>(null);
        public Task<SaveGameData?> ReadGameDataByFileName(string fileName) => Task.FromResult<SaveGameData?>(null);
        public bool GameDataExists(string playerName) => false;
        public bool DeleteGameData(string playerName) => false;
        public List<SaveInfo> GetAllSaves() => new();
        public List<SaveInfo> GetPlayerSaves(string playerName) => new();
        public SaveInfo? GetMostRecentSave(string playerName) => null;
        public List<string> GetAllPlayerNames() => new();
        public bool IsDisplayNameTaken(string displayName, string excludeUsername) => false;
        public Task<bool> WriteAutoSave(string playerName, SaveGameData data) { Written.Add("autosave of " + playerName); return Task.FromResult(true); }
        public void CreateBackup(string playerName) { }
        public string GetSaveDirectory() => Path.GetTempPath();
    }
}

internal static partial class RecruitPoolRuns
{
    /// <summary>A Nightmare death over real files, then the next hero of the run by the game's own load or start.</summary>
    public static string NextAfterNightmare(string word)
    {
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        const string next = "Quiet Other";
        var w = new Dissolution1324("no");
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            GameEngine.ResetStoryForSinglePlayerLoad();      // the next hero has no ending waiting
            var young = new Character { Name1 = next, Name2 = next, Class = CharacterClass.Warrior, Level = 5, HP = 200, MaxHP = 200, BaseMaxHP = 200, AI = CharacterAI.Human };
            w.Engine.CurrentPlayer = young;
            Assert.True(SaveSystem.Instance.SaveGame(next, young).GetAwaiter().GetResult());
            w.Engine.CurrentPlayer = w.Hero;
            w.Answer = _ => "";
            if (!word.EndsWith("no death before", StringComparison.Ordinal))
            {
                DifficultySystem.CurrentDifficulty = DifficultyMode.Nightmare;
                w.Hero.HP = 0;
                var result = new CombatResult { Player = w.Hero, Outcome = CombatOutcome.PlayerDied, Monster = new Monster { Name = "Rat", Level = 1, HP = 5, MaxHP = 5 } };
                ((Task)typeof(CombatEngine).GetMethod("HandlePlayerDeath", F)!.Invoke(new CombatEngine(w.Term), new object[] { result })!).GetAwaiter().GetResult();
                Assert.True(w.Engine.IsPermadeath);
            }
            bool asked = false;
            int answers = 0;
            string choice = Loc.Get("ui.your_choice").Trim();
            w.Answer = tail =>
            {
                asked |= word == "made" || tail.EndsWith(choice, StringComparison.Ordinal);
                return asked || ++answers > 60 ? null : "";      // the first question that counts ends the input
            };
            string method = word == "made" ? "CreateNewGame" : "LoadSaveByFileName", arg = word == "made" ? "New Hero" : next + ".json";
            try { ((Task)typeof(GameEngine).GetMethod(method, F)!.Invoke(w.Engine, new object[] { arg })!).GetAwaiter().GetResult(); }
            catch (IOException) { /* the end of the answers */ }
            return word == "made" ? $"asked for the hero {(asked ? "yes" : "no")}; the mark stands {(w.Engine.IsPermadeath ? "yes" : "no")}" : $"in town {(asked ? "yes" : "no")}";
        }
        finally { w.Done(); }
    }
}
