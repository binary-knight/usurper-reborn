using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UsurperConsole;
using UsurperRemake.Systems;
using Xunit;
using Xunit.Abstractions;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the emergency save the game writes when it is closed without its menu stands in the save menu, under its hero alone,
/// loads like any save, and does not bring back a hero who is gone for good.
/// </summary>
[Collection("SharedGameSingletons")]
public class EmergencyMenu200Tests
{
    private readonly ITestOutputHelper _out;
    public EmergencyMenu200Tests(ITestOutputHelper o) => _out = o;

    /// <summary>What the player reads after closing the game without its menu: the hero's row, and the list behind it.</summary>
    [Fact]
    public void TheScreens_ShowTheMark_AndTheMainSaveBehindIt()
    {
        string got = IsolatedGame.Run(nameof(RecruitPoolRuns.EmergencyScreens), "");
        _out.WriteLine(got);
        var rows = got.Split('\n');
        Assert.Contains("Wave Hero [EMERGENCY SAVE]", rows.Single(r => r.Contains("Wave Hero") && r.Contains("Level 100") && !r.Contains("turns")));
        var slots = rows.Where(r => r.Contains("turns")).ToList();
        Assert.Equal(2, slots.Count);
        Assert.Contains("[1] Emergency", slots[0]);
        Assert.Contains("[2] ", slots[1]);
        Assert.DoesNotContain("Emergency", slots[1]);
        Assert.Contains("the first slot is emergency_Wave Hero_", got);
    }

    private static void Same(string want, string word)
    {
        string got = IsolatedGame.Run(nameof(RecruitPoolRuns.EmergencyMenu), word);
        Assert.True(want == got, got);
    }

    [Fact] public void BesideAMainSave_TheNewerEmergencySaveComesFirst() => Same("emergency, main; newest: emergency; the hero's own list: main", "main");
    [Fact] public void WithoutAMainSave_ItIsStillThere() => Same("emergency; newest: emergency; the hero's own list: none", "alone");
    [Fact] public void AnUnreadableOne_IsARecoverySlot() => Same("emergency, recovered; newest: emergency, recovered; the hero's own list: none", "broken");
    [Fact] public void AHeroWhoseNameBeginsAlike_HasNone() => Same("none; newest: none; the hero's own list: none", "other");
    [Fact] public void AfterTheLoad_TheGameSavesUnderTheHeroesName() => Same("Wave Hero; saved: True; new files under the hero's name: 1; the emergency file as it was: True", "load");
    [Fact] public void AHeroGoneForGood_LeavesNoneBehind() => Same("none; newest: none; the hero's own list: none", "gone");
    [Fact] public void DeletedFromTheMenu_NoneIsLeft() => Same("none; newest: none; the hero's own list: none", "deleted");

    /// <summary>A main save with 100 gold, an emergency save with 777: the first slot loads the emergency save, and the next save writes the main one.</summary>
    [Fact] public void BesideAMainSave_TheEmergencySaveLoads_AndTheNextSaveIsTheMainOne()
        => Assert.Equal("the first slot holds 777; after a save the main save holds 777, the emergency save 777; the list: Manual Save 100, Emergency 100, Backup 100",
            IsolatedGame.Run(nameof(RecruitPoolRuns.EmergencyBeside), ""));

    /// <summary>NOT mended, only shown: a new hero under the name of an old one finds the old hero's autosave and backup in his list, as without the mend, and now the emergency save too.</summary>
    [Fact] public void ANewHeroUnderAnOldName_FindsTheOldOnesSaves()
        => Assert.Equal("the hero's own list: Manual Save 1, Autosave 100, Backup 100; the menu: Manual Save 1, Emergency 100, Autosave 100, Backup 100",
            IsolatedGame.Run(nameof(RecruitPoolRuns.EmergencyOldName), ""));

    /// <summary>The two places that end a single player hero for good take the emergency saves along: read from the source.</summary>
    [Theory]
    [InlineData("Scripts/Systems/CombatEngine.cs", "SaveSystem.Instance.DeleteEmergencySavesOf(result.Player);")]
    [InlineData("Scripts/Locations/CastleLocation.cs", "SaveSystem.Instance.DeleteEmergencySavesOf(currentPlayer);")]
    public void ThePlacesThatEndAHero_TakeThemAlong(string file, string call)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, file))) dir = dir.Parent;
        Assert.NotNull(dir);
        Assert.Contains(call, File.ReadAllText(Path.Combine(dir!.FullName, file)));
    }
}

internal static partial class RecruitPoolRuns
{
    /// <summary>The save menu itself: the hero is picked by his number, his list is read and left again; nothing is loaded.</summary>
    public static string EmergencyScreens(string _)
    {
        var w = new Dissolution1324("no");
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            Program.EmergencySave(w.Hero, TimeSpan.FromSeconds(30));
            int asked = 0;
            w.Answer = tail => ++asked == 1 ? "1" : "B";
            long from = w.Out.Length;
            var menu = typeof(GameEngine).GetMethod("EnterGame", BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((Task)menu.Invoke(w.Engine, null)!).GetAwaiter().GetResult();
            string text = System.Text.Encoding.UTF8.GetString(w.Out.ToArray()[(int)from..]).Replace("\r", "");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\x1b\[[0-9;?]*[A-Za-z]", "");
            return text + $"\nasked {asked} times; the first slot is {SaveSystem.Instance.GetMenuSaves(Dissolution1324.Name)[0].FileName}";
        }
        finally { w.Done(); }
    }

    private static string Slots(System.Collections.Generic.IEnumerable<SaveInfo> l) => string.Join(", ", l.Select(s => $"{s.SaveType} {s.Level}"));

    public static string EmergencyBeside(string _)
    {
        var w = new Dissolution1324("no");
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            const string hero = Dissolution1324.Name;
            long Gold(string file) => SaveSystem.Instance.LoadSaveByFileName(file).GetAwaiter().GetResult()!.Player.Gold;
            w.Hero.Gold = 100;
            SaveSystem.Instance.SaveGame(hero, w.Hero).GetAwaiter().GetResult();
            w.Hero.Gold = 777;
            Program.EmergencySave(w.Hero, TimeSpan.FromSeconds(30));
            if (Gold(hero + ".json") != 100) return "the main save does not hold 100";
            string first = SaveSystem.Instance.GetMenuSaves(hero)[0].FileName;
            var load = typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var back = (Character)load.Invoke(w.Engine, new object[] { SaveSystem.Instance.LoadSaveByFileName(first).GetAwaiter().GetResult()!.Player })!;
            long held = back.Gold;
            SaveSystem.Instance.SaveGame(back.Name2, back).GetAwaiter().GetResult();
            return $"the first slot holds {held}; after a save the main save holds {Gold(hero + ".json")}, the emergency save {Gold(first)}; the list: {Slots(SaveSystem.Instance.GetMenuSaves(hero))}";
        }
        finally { w.Done(); }
    }

    public static string EmergencyOldName(string _)
    {
        var w = new Dissolution1324("no");
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            const string hero = Dissolution1324.Name;
            SaveSystem.Instance.AutoSave(w.Hero).GetAwaiter().GetResult();
            Program.EmergencySave(w.Hero, TimeSpan.FromSeconds(30));
            var young = new Character { Name1 = hero, Name2 = hero, Class = CharacterClass.Cleric, Level = 1, HP = 20, MaxHP = 20, BaseMaxHP = 20, AI = CharacterAI.Human };
            w.Engine.CurrentPlayer = young;
            SaveSystem.Instance.SaveGame(hero, young).GetAwaiter().GetResult();
            return $"the hero's own list: {Slots(SaveSystem.Instance.GetPlayerSaves(hero))}; the menu: {Slots(SaveSystem.Instance.GetMenuSaves(hero))}";
        }
        finally { w.Done(); }
    }

    public static string EmergencyMenu(string word)
    {
        var w = new Dissolution1324("no");
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            const string hero = Dissolution1324.Name;
            string main = Path.Combine(w.Dir, hero + ".json");
            Program.EmergencySave(w.Hero, TimeSpan.FromSeconds(30));
            string written = Assert.Single(Directory.GetFiles(w.Dir, "emergency_*.json"));
            if (word != "main" && word != "deleted" && word != "gone") File.Delete(main);
            if (word == "broken") File.WriteAllText(written, "{ not a save");
            if (word == "load")
            {
                var load = typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var data = SaveSystem.Instance.LoadSaveByFileName(SaveSystem.Instance.GetMenuSaves(hero).First().FileName).GetAwaiter().GetResult();
                var back = (Character)load.Invoke(w.Engine, new object[] { data!.Player })!;
                byte[] before = File.ReadAllBytes(written);
                bool saved = SaveSystem.Instance.AutoSave(back).GetAwaiter().GetResult();
                var after = SaveSystem.Instance.GetPlayerSaves(hero);
                return $"{SaveSystem.AutoSaveKey(back)}; saved: {saved}; new files under the hero's name: {after.Count(s => s.FileName.StartsWith(hero, StringComparison.Ordinal))}; the emergency file as it was: {before.SequenceEqual(File.ReadAllBytes(written))}";
            }
            if (word == "gone") { SaveSystem.Instance.DeleteSave(hero); SaveSystem.Instance.DeleteEmergencySavesOf(w.Hero); }
            if (word == "deleted") SaveSystem.Instance.DeleteSaves(hero, SaveSystem.Instance.GetMenuSaves(hero));
            string who = word == "other" ? hero[..^2] : hero;
            static string Kind(SaveInfo s) => (s.IsEmergency ? "emergency" : "main") + (s.IsRecovered ? ", recovered" : "");
            var menu = SaveSystem.Instance.GetMenuSaves(who);
            var own = SaveSystem.Instance.GetPlayerSaves(who);
            string All(System.Collections.Generic.List<SaveInfo> l) => l.Count == 0 ? "none" : string.Join(", ", l.Select(Kind));
            return $"{All(menu)}; newest: {(menu.Count == 0 ? "none" : Kind(menu[0]))}; the hero's own list: {All(own)}";
        }
        finally { w.Done(); }
    }
}
