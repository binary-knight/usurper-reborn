using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UsurperConsole;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// A hero who dies for good in Nightmare mode, or loses the executioner's coin toss, loses every save in single player: the main save,
/// the autosaves, the backup, a copy made by hand and the emergency saves. Heroes whose names begin the same keep their own, and so does
/// a hero whose name the save editor gave to the dead one as an inner name. A won toss deletes nothing, and online stays as it was.
/// On a door as before too: there the hero's name can be another player's account, so only the one main save goes.
/// The death is the fight's own, the toss the castle's own, over real files in a folder of its own (IsolatedGame).
/// </summary>
[Collection("SharedGameSingletons")]
public class DeadSaves200Tests
{
    private static void Same(string want, string word)
    {
        string got = IsolatedGame.Run(nameof(RecruitPoolRuns.DeadHeroSaves), word);
        Assert.True(want == got, got);
    }

    [Fact] public void ANightmareDeathDeletesEverySaveOfTheHeroAndNoOther() => Same("the hero: none; the others: 5 of 5", "fight");
    [Fact] public void TheInnerNameOfTheHeroIsNotTheNameOfTheSaves() => Same("the hero: none; the others: 7 of 7", "fight, two names");
    [Fact] public void OnADoorTheDeathDeletesAsBefore() => Same("the hero: main, autosave, backup, copy; the others: 5 of 5; the account's: 0 of 1", "fight, door");
    [Fact] public void OnADoorTheCoinDeletesAsBefore() =>
        Same("heads: the hero: autosave, backup, copy; the others: 5 of 5; the account's: 1 of 1 | tails: the hero: main, autosave, backup, copy, emergency; the others: 5 of 5; the account's: 1 of 1", "coin, door");
    [Fact] public void OnlineOnlyTheMainSaveGoesAsBefore() => Same("the hero: autosave, backup, copy; the others: 5 of 5", "fight, online");
    [Fact] public void ANewHeroOfTheSameNameFindsOnlyTheirOwnSave() => Same("the hero: main; the others: 5 of 5; in the hero's list: 1, level 1", "fight, again");
    [Fact] public void TheCoinDeletesEverySaveOnHeadsAndNoneOnTails() =>
        Same("heads: the hero: none; the others: 5 of 5 | tails: the hero: main, autosave, backup, copy, emergency; the others: 5 of 5", "coin");
}

internal static partial class RecruitPoolRuns
{
    public static string DeadHeroSaves(string word)
    {
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance, S = BindingFlags.NonPublic | BindingFlags.Static;
        const string hero = Dissolution1324.Name, other = "Wave Heroine", inner = "Wave Captain", account = "Door Account";
        var w = new Dissolution1324("no");
        try
        {
            w.StartSinglePlayer(resolved: true).GetAwaiter().GetResult();
            string main = Path.Combine(w.Dir, hero + ".json"), plain = File.ReadAllText(main);
            bool two = word.EndsWith("two names"), door = word.EndsWith("door");
            if (two) w.Hero.Name1 = inner;
            if (door) w.Hero.Name1 = account;
            if (two || door) Assert.True(SaveSystem.Instance.SaveGame(hero, w.Hero).GetAwaiter().GetResult());
            string save = File.ReadAllText(main);
            Program.EmergencySave(w.Hero, TimeSpan.FromSeconds(30));
            string written = Path.GetFileName(Assert.Single(Directory.GetFiles(w.Dir, "emergency_*.json")));
            (string Kind, string File)[] his =
            {
                ("main", hero + ".json"), ("autosave", hero + "_autosave_2099-01-01_10-00-00.json"), ("backup", hero + "_backup.json"),
                ("copy", hero + " old.json"), ("emergency", written),
            };
            string[] hers = { other + ".json", other + "_autosave_2026-01-01_10-00-00.json", other + "_backup.json", $"emergency_{other}_2026-01-01_10-00-00.json", hero + "_2.json" };
            if (two) hers = hers.Concat(new[] { inner + ".json", inner + "_autosave_2026-01-01_10-00-00.json" }).ToArray();
            string[] accounts = door ? new[] { account + ".json" } : Array.Empty<string>();
            // a door keeps its saves in a folder of its own, so the door is there before the files are laid
            if (door) typeof(DoorMode).GetField("_sessionInfo", S)!.SetValue(null, new BBSSessionInfo { SourceType = DropFileType.Door32Sys });
            string dir = (string)typeof(FileSaveBackend).GetProperty("SaveDirectory", F)!.GetValue(SaveSystem.Instance.Backend)!;
            Assert.Equal(door, dir != w.Dir);
            string At(string file) => Path.Combine(dir, file);
            void Lay()
            {
                foreach (var (_, file) in his) File.WriteAllText(At(file), save);
                foreach (var file in accounts) File.WriteAllText(At(file), save);
                foreach (var file in hers) File.WriteAllText(At(file), plain.Replace($"\"{hero}\"", $"\"{(file.StartsWith(inner) ? inner : file.StartsWith(hero + "_2") ? hero + "_2" : other)}\""));
            }
            string Left()
            {
                string left = string.Join(", ", his.Where(f => File.Exists(At(f.File))).Select(f => f.Kind));
                return $"the hero: {(left == "" ? "none" : left)}; the others: {hers.Count(f => File.Exists(At(f)))} of {hers.Length}"
                    + (door ? $"; the account's: {accounts.Count(f => File.Exists(At(f)))} of 1" : "");
            }
            w.Answer = _ => "";
            Lay();
            if (word.StartsWith("coin"))
            {
                string? heads = null, tails = null;
                for (int toss = 0; toss < 60 && (heads == null || tails == null); toss++)
                {
                    Lay();
                    w.Engine.CurrentPlayer = w.Hero;
                    w.Hero.King = true;
                    CastleLocation.SetKing(King.CreateNewKing(w.Hero.DisplayName, CharacterAI.Human, CharacterSex.Male));
                    var castle = new CastleLocation();
                    typeof(BaseLocation).GetField("terminal", F)!.SetValue(castle, w.Term);
                    typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(castle, w.Hero);
                    bool lost = false;
                    try { ((Task)typeof(CastleLocation).GetMethod("TriggerRebellion", F)!.Invoke(castle, null)!).GetAwaiter().GetResult(); }
                    catch (LocationExitException) { /* the walk of shame leads out of the castle */ }
                    catch (Exception ex) when (ex.Message == "CHARACTER_DELETED_REBELLION") { lost = true; }
                    if (lost) heads ??= Left(); else tails ??= Left();
                }
                return $"heads: {heads ?? "never"} | tails: {tails ?? "never"}";
            }
            if (word.EndsWith("online")) typeof(DoorMode).GetField("_onlineMode", S)!.SetValue(null, true);
            DifficultySystem.CurrentDifficulty = DifficultyMode.Nightmare;
            w.Hero.Resurrections = 3;
            w.Hero.HP = 0;
            var result = new CombatResult { Player = w.Hero, Outcome = CombatOutcome.PlayerDied, Monster = new Monster { Name = "Rat", Level = 1, HP = 5, MaxHP = 5 } };
            ((Task)typeof(CombatEngine).GetMethod("HandlePlayerDeath", F)!.Invoke(new CombatEngine(w.Term), new object[] { result })!).GetAwaiter().GetResult();
            Assert.True(result.IsPermadeath);
            if (!word.EndsWith("again")) return Left();
            var young = new Character { Name1 = hero, Name2 = hero, Class = CharacterClass.Cleric, Level = 1, HP = 20, MaxHP = 20, BaseMaxHP = 20, AI = CharacterAI.Human };
            w.Engine.CurrentPlayer = young;
            Assert.True(SaveSystem.Instance.SaveGame(hero, young).GetAwaiter().GetResult());
            var list = SaveSystem.Instance.GetMenuSaves(hero);
            return $"{Left()}; in the hero's list: {list.Count}, level {string.Join(" and ", list.Select(s => s.Level).Distinct())}";
        }
        finally { w.Done(); }
    }
}
