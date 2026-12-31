using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperConsole;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// Noctura's betrayal after Manwe, in single player: a hero who dies there in Nightmare mode is gone for good, so no ending of the story
/// follows. In another mode the lost fight is Noctura's escape, and the ending follows as before.
/// The whole way of the last room on floor 100 is walked (DungeonLocation.TryOldGodBossEncounter) with both fights; Manwe is given one
/// point of health so that the first is won, and the hero one from the betrayal on so that the second is lost (IsolatedGame).
/// </summary>
[Collection("SharedGameSingletons")]
public class BetrayalEnd200Tests
{
    private static void Same(string want, string word)
    {
        string got = IsolatedGame.Run(nameof(RecruitPoolRuns.LosesToNocturaAfterManwe), word);
        Assert.True(got.StartsWith(want + ";", StringComparison.Ordinal), got);
    }

    [Fact] public void ANightmareDeathInTheBetrayalHasNoEnding() => Same("betrayed yes; erased yes; main save gone; an ending no; told alive no", "nightmare");
    [Fact] public void InAnotherModeTheLostBetrayalLeadsToTheEnding() => Same("betrayed yes; erased no; main save there; an ending yes; told alive yes", "normal");
}

internal static partial class RecruitPoolRuns
{
    public static string LosesToNocturaAfterManwe(string word)
    {
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        var w = new Dissolution1324("no") { Ending = EndingType.Defiant };   // the helper lays down an alliance with Manwe; it is taken back below
        try
        {
            w.StartSinglePlayer(resolved: false).GetAwaiter().GetResult();
            var story = StoryProgressionSystem.Instance;
            story.SetStoryFlag("manwe_ally", false);
            story.SetStoryFlag("noctura_ally", true);
            OldGodBossSystem.FightSeamForTests = (god, _) => { god.HP = god.MaxHP = 1; god.Defence = 0; god.ArmPow = 0; };   // Manwe's fight alone goes through it
            DifficultySystem.CurrentDifficulty = word == "nightmare" ? DifficultyMode.Nightmare : DifficultyMode.Normal;
            w.Hero.Resurrections = 3;

            string betrayal = OldGodsData.GetNocturaBetrayal().LocIntro().First(l => l.Length > 20), erased = Loc.Get("death.save_erased"), alive = Loc.Get("oldgod.noctura_betrayal.loss.9");
            string Screen() => System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(w.Out.ToArray()), @"\x1b\[[0-9;?]*[A-Za-z]", "");
            bool betrayed = false, ending = false; long atTheEnding = -1; string lastAsked = ""; int again = 0; var turned = new System.Collections.Generic.List<string>();
            EndingsSystem.Instance.OnEndingTriggered += _ => { ending = true; atTheEnding = w.Hero.HP; };
            w.Answer = tail =>
            {
                if (ending) return null;                       // the ending has begun: no more answers
                if (!betrayed) betrayed = Screen().Contains(betrayal);
                if (betrayed && w.Hero.HP > 0) { w.Hero.BaseMaxHP = w.Hero.MaxHP = 2; w.Hero.HP = 1; w.Hero.Defence = 0; w.Hero.ArmPow = 0; }
                if (tail.EndsWith(">", StringComparison.Ordinal) && tail.Contains("Do you wish to face")) return "Y";
                if (tail.EndsWith(Loc.Get("combat.choose_action").Trim(), StringComparison.Ordinal)) return "A";
                if (tail.EndsWith("continue...", StringComparison.Ordinal)) return "";
                // any other question: Manwe's loot is left, the monk who comes by chance is sent away, else the first choice; one that
                // is asked again gets another answer
                string asked = tail[Math.Max(0, tail.Length - 60)..];
                again = asked == lastAsked ? again + 1 : 0;
                lastAsked = asked;
                if (again > 0)
                {
                    string turn = new[] { "N", "P", "1", "0", "Y", "" }[(again - 1) % 6];
                    if (turned.Count < 40) turned.Add($"[{asked.Replace('\r', ' ').Replace('\n', ' ').Trim()}] {(turn == "" ? "Enter" : turn)}");
                    return turn;
                }
                if (tail[Math.Max(0, tail.Length - 120)..].Contains("(P)ass")) return "P";
                if (tail.EndsWith(Loc.Get("ui.your_choice").Trim(), StringComparison.Ordinal)) return "1";
                return tail.EndsWith(Loc.Get("ui.choice").Trim(), StringComparison.Ordinal) ? "N" : "";
            };

            var dungeon = new DungeonLocation();
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, w.Term);
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dungeon, w.Hero);
            typeof(DungeonLocation).GetField("currentDungeonLevel", F)!.SetValue(dungeon, 100);
            typeof(DungeonLocation).GetField("currentFloor", F)!.SetValue(dungeon, new DungeonFloor { Level = 100 });
            string end = "none";
            try { ((Task)typeof(DungeonLocation).GetMethod("TryOldGodBossEncounter", F)!.Invoke(dungeon, new object[] { w.Hero, new DungeonRoom() })!).GetAwaiter().GetResult(); }
            catch (Exception ex) { end = ex.GetType().Name + " " + ex.Message; }

            string Say(bool b) => b ? "yes" : "no";
            string all = Screen();
            return $"betrayed {Say(betrayed)}; erased {Say(all.Contains(erased))}; main save {(File.Exists(Path.Combine(w.Dir, Dissolution1324.Name + ".json")) ? "there" : "gone")}; "
                + $"an ending {Say(ending)}; told alive {Say(all.Contains(alive))}; health at the ending {atTheEnding}; left by {end}; asked again: {(turned.Count == 0 ? "none" : string.Join(" | ", turned))}; last words: {all[^Math.Min(300, all.Length)..].Replace('\r', ' ').Replace('\n', ' ')}";
        }
        finally { w.Done(); }
    }
}
