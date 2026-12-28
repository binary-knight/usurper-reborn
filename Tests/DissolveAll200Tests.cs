using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UsurperConsole;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the Dissolution ending deletes every save of the hero: the autosaves, the backup, a copy made by hand and the emergency
/// saves too, one of which stood in the menu as soon as the main save was gone. Heroes whose names begin the same keep their own.
/// The save editor can give a hero an inner name of its own; that can be the name of another hero, whose save stays.
/// The ending is played at the login, in a fresh copy of the game (IsolatedGame) with real files in a folder of its own.
/// </summary>
[Collection("SharedGameSingletons")]
public class DissolveAll200Tests
{
    // the whole line stands in the message: Assert.Equal would cut it off
    private static void Same(string want, string word)
    {
        string got = IsolatedGame.Run(nameof(RecruitPoolRuns.DissolveWithEverySave), word);
        Assert.True(want == got, got);
    }

    [Fact]
    public void TheWordDeletesEverySaveOfTheHeroAndNoOther() =>
        Same("the hero: none; the others: 5 of 5; in the menu: Wave Hero_2, Wave Heroine", "DISSOLVE");

    [Fact]
    public void WithoutTheWordEverySaveStays() =>
        Same("the hero: main, autosave, backup, copy, emergency, emergency; the others: 5 of 5; in the menu: Wave Hero, Wave Hero_2, Wave Heroine", "no");

    [Fact]
    public void AHeroWithTwoNames_GoesByTheNameOfTheSaves() =>
        Same("the hero: none; the others: 6 of 6; in the menu: Wave Captain, Wave Hero_2, Wave Heroine", "DISSOLVE two names");
}

internal static partial class RecruitPoolRuns
{
    public static string DissolveWithEverySave(string word)
    {
        var w = new Dissolution1324(word.Split(' ')[0]);
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            const string hero = Dissolution1324.Name, other = "Wave Heroine", inner = "Wave Captain";
            string main = Path.Combine(w.Dir, hero + ".json"), plain = File.ReadAllText(main);
            bool two = word.EndsWith("two names");
            if (two) { w.Hero.Name1 = inner; Assert.True(SaveSystem.Instance.SaveGame(hero, w.Hero).GetAwaiter().GetResult()); }
            string save = File.ReadAllText(main);
            Program.EmergencySave(w.Hero, TimeSpan.FromSeconds(30));   // the game writes this one itself and names it
            string written = Path.GetFileName(Assert.Single(Directory.GetFiles(w.Dir, "emergency_*.json")));
            (string Kind, string File)[] his =
            {
                ("main", hero + ".json"), ("autosave", hero + "_autosave_2099-01-01_10-00-00.json"), ("backup", hero + "_backup.json"), ("copy", hero + " old.json"),
                ("emergency", written), ("emergency", $"emergency_{hero}_2026-01-02_10-00-00.json"),
            };
            string[] hers = { other + ".json", other + "_autosave_2026-01-01_10-00-00.json", other + "_backup.json", $"emergency_{other}_2026-01-01_10-00-00.json", $"emergency_{hero}_2_2026-01-01_10-00-00.json" };
            if (two) hers = hers.Append(inner + ".json").ToArray();
            foreach (var (_, file) in his) File.WriteAllText(Path.Combine(w.Dir, file), save);
            foreach (var file in hers) File.WriteAllText(Path.Combine(w.Dir, file), plain.Replace($"\"{hero}\"", $"\"{(file.StartsWith(inner) ? inner : other)}\""));

            var load = typeof(GameEngine).GetMethod("LoadSaveByFileName", BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((Task)load.Invoke(w.Engine, new object[] { hero + ".json" })!).GetAwaiter().GetResult();
            w.Facts();   // the question was reached and answered

            bool There(string file) => File.Exists(Path.Combine(w.Dir, file));
            string left = string.Join(", ", his.Where(f => There(f.File)).Select(f => f.Kind));
            string menu = string.Join(", ", SaveSystem.Instance.GetAllSaves().Select(s => s.PlayerName).Distinct().OrderBy(n => n, StringComparer.Ordinal).Where(n => n.StartsWith("Wave")));
            return $"the hero: {(left == "" ? "none" : left)}; the others: {hers.Count(There)} of {hers.Length}; in the menu: {menu}";
        }
        finally { w.Done(); }
    }
}
