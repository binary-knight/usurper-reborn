using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24, single player: a hero who rules is still the ruler after a load, with the court of that save, whoever reigns
/// in memory at that moment; and a townsperson arrested for a plot sits in a cell from the arrest on. Each case runs in a
/// fresh copy of the game (IsolatedGame): the game's own save, its own load, then the castle's own first step.
/// </summary>
[Collection("SharedGameSingletons")]
public class Throne1324Tests
{
    private const string Kept = "crown True, ruler Wave Hero, gold 123456, tax 37, city 4, days 11, orphans Probeling, prisoners 2 of 9, cells 7";

    [Theory]
    [InlineData("nobody")]              // the game was started anew
    [InlineData("another hero")]        // another save was played before
    [InlineData("a townsperson")]       // and one with a townsperson on the throne
    public void ARulingHero_StillRulesAfterALoad(string inMemory) =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.LoadARulingHero), inMemory).Should().Be(Kept + " | " + Kept);

    [Fact]
    public void AnOlderSaveOfTheReign_BringsBackItsOwnCourt()
    {
        string own = Kept.Replace("prisoners 2 of 9, cells 7", "prisoners none, cells none");
        IsolatedGame.Run(nameof(RecruitPoolRuns.LoadARulingHero), "the same hero, later").Should().Be(own + " | " + own);
    }

    [Fact]
    public void ATownspersonWhoRules_StaysTheRuler()
    {
        string town = Kept.Replace("crown True, ruler Wave Hero", "crown False, ruler a townsperson");
        IsolatedGame.Run(nameof(RecruitPoolRuns.LoadARulingHero), "another hero|town").Should().Be(town + " | " + town);
    }

    /// <summary>The save names the hero as ruler, but the hero wears no crown any more: no throne is given back.</summary>
    [Fact]
    public void AHeroWithoutTheCrown_IsNotPutOnTheThrone() =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.LoadARulingHero), "nobody|crownless").Should().StartWith("crown False, no ruler | crown False, ruler a townsperson");

    /// <summary>The hero of the save wears a crown, but its court belongs to another ruler: the hero is not put on that throne.</summary>
    [Fact]
    public void AHeroWhoseCourtNamesAnother_IsNotPutOnTheThrone() =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.LoadARulingHero), "nobody|another's court").Should().StartWith("crown False, no ruler | crown False, ruler a townsperson");

    [Fact]
    public void AnArrestedPlotter_SitsFromTheArrestOn_AndAfterALoad() =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.ArrestAPlotter), "rich").Should()
            .Be("arrested; record 0 of 14; days 14 in Prison, door shut; the others free | after a load: days 14 in Prison, door shut; the others free");

    [Fact]
    public void ATrialTheCrownCannotPay_JailsNobody() =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.ArrestAPlotter), "poor").Should().StartWith("not arrested; no record; days 0 in town, door shut; the others free");
}

internal static partial class RecruitPoolRuns
{
    private const BindingFlags ThroneF = BindingFlags.NonPublic | BindingFlags.Instance;

    private static Dissolution1324 RulersWorld()
    {
        var w = new Dissolution1324("no");
        int asked = 0;
        w.Answer = _ => ++asked > 60 ? null : "";      // Enter to everything, then the connection ends
        w.StartSinglePlayer(resolved: false).GetAwaiter().GetResult();
        NPCSpawnSystem.Instance.InitializeClassicNPCs().GetAwaiter().GetResult();
        foreach (var state in TownNPCStorySystem.Instance.NPCStates.Values) state.CurrentStage = 99;
        w.Hero = RevivedWounds1324Tests.Wounded();
        w.Hero.Name1 = w.Hero.Name2 = Dissolution1324.Name;
        w.Hero.AI = CharacterAI.Human;
        w.Hero.HP = w.Hero.MaxHP;
        w.Engine.CurrentPlayer = w.Hero;
        return w;
    }

    private static NPC[] Town() => NPCSpawnSystem.Instance.ActiveNPCs.Where(n => n.IsAlive && n.Age >= 25).OrderBy(n => n.Name2, StringComparer.Ordinal).ToArray();

    private static void SaveAndLoad(Dissolution1324 w, Action between)
    {
        Assert.True(SaveSystem.Instance.SaveGame(Dissolution1324.Name, w.Hero).GetAwaiter().GetResult());
        between();
        ((Task)typeof(GameEngine).GetMethod("LoadSaveByFileName", ThroneF)!.Invoke(w.Engine, new object[] { Dissolution1324.Name + ".json" })!).GetAwaiter().GetResult();
        w.Hero = w.Engine.CurrentPlayer!;
    }

    private static CastleLocation CastleOf(Dissolution1324 w, params string[] answers)
    {
        var castle = new CastleLocation();
        typeof(BaseLocation).GetField("terminal", ThroneF)!.SetValue(castle, new TerminalEmulator(new LineStream(answers), new MemoryStream()));
        typeof(BaseLocation).GetField("currentPlayer", ThroneF)!.SetValue(castle, w.Hero);
        return castle;
    }

    /// <summary>arg: who reigns in memory when the save is loaded, then "|town" (a townsperson rules in the save) "|crownless" or "|another's court".</summary>
    public static string LoadARulingHero(string arg)
    {
        var w = RulersWorld();
        try
        {
            string inMemory = arg.Split('|')[0], kind = arg.Contains('|') ? arg.Split('|')[1] : "";
            var town = Town();
            if (kind == "town") CastleLocation.SetCurrentKing(town[0]);
            else CastleLocation.SetKing(King.CreateNewKing(kind == "another's court" ? "Other Hero" : w.Hero.DisplayName, CharacterAI.Human, w.Hero.Sex));
            w.Hero.King = kind is "" or "another's court";
            var king = CastleLocation.GetCurrentKing();
            king.Treasury = 123456; king.TaxRate = 37; king.CityTaxPercent = 4; king.TotalReign = 11;
            king.Orphans.Clear();
            king.Orphans.Add(new RoyalOrphan { Name = "Probeling", Age = 7, Sex = CharacterSex.Female, ArrivalDate = DateTime.Now, BackgroundStory = "a test", Happiness = 50 });
            if (inMemory != "the same hero, later")
            {
                king.Prisoners[town[5].Name2] = new PrisonRecord { CharacterName = town[5].Name2, Crime = "test", Sentence = 9, DaysServed = 2 };
                NPCSpawnSystem.Instance.ImprisonNPC(town[5], 7);
            }
            SaveAndLoad(w, () =>
            {
                if (inMemory == "nobody") { CastleLocation.SetKing(null!); return; }
                if (inMemory == "a townsperson") CastleLocation.SetCurrentKing(town[1]);
                else CastleLocation.SetKing(King.CreateNewKing(inMemory == "another hero" ? "Other Hero" : w.Hero.DisplayName, CharacterAI.Human, CharacterSex.Male));
                var now = CastleLocation.GetCurrentKing();
                now.Treasury = 5; now.TaxRate = 1;
                now.Prisoners["Somebody Later"] = new PrisonRecord { CharacterName = "Somebody Later", Crime = "test", Sentence = 3 };
            });
            string loaded = Reign(w.Hero);
            typeof(CastleLocation).GetMethod("SetupLocation", ThroneF)!.Invoke(CastleOf(w), null);
            return loaded + " | " + Reign(w.Hero);
        }
        finally { w.Done(); }
    }

    private static string Reign(Character hero)
    {
        var king = CastleLocation.GetCurrentKing();
        if (king == null) return $"crown {hero.King}, no ruler";
        string List(System.Collections.Generic.IEnumerable<string> all) => string.Join("+", all) is { Length: > 0 } some ? some : "none";
        string name = NPCSpawnSystem.Instance.ActiveNPCs.Any(n => n.Name == king.Name) ? "a townsperson" : king.Name;
        return $"crown {hero.King}, ruler {name}, gold {king.Treasury}, tax {king.TaxRate}, city {king.CityTaxPercent}, days {king.TotalReign}, "
            + $"orphans {List(king.Orphans.Select(o => o.Name))}, prisoners {List(king.Prisoners.Values.Select(p => $"{p.DaysServed} of {p.Sentence}"))}, "
            + $"cells {List(NPCSpawnSystem.Instance.GetPrisoners().Select(n => n.DaysInPrison.ToString()))}";
    }

    /// <summary>The ruler's own arrest of a discovered plot at the court menu; then a save and a load.</summary>
    public static string ArrestAPlotter(string purse)
    {
        var w = RulersWorld();
        try
        {
            CastleLocation.SetKing(King.CreateNewKing(w.Hero.DisplayName, CharacterAI.Human, w.Hero.Sex));
            w.Hero.King = true;
            var king = CastleLocation.GetCurrentKing();
            king.Treasury = purse == "rich" ? 1_000_000 : GameConfig.ArrestTrialCost - 1;
            string plotter = Town()[3].Name2;
            king.ActivePlots.Add(new CourtIntrigue { PlotType = "Coup", Conspirators = new() { plotter, "Lord Invented" }, Target = king.Name, Progress = 50, IsDiscovered = true });
            var castle = CastleOf(w, "1", "", "");
            castle.GetType().GetField("currentKing", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null).Should().BeSameAs(king);
            ((Task)typeof(CastleLocation).GetMethod("CourtAction_Arrest", ThroneF)!.Invoke(castle, null)!).GetAwaiter().GetResult();
            var after = CastleLocation.GetCurrentKing();
            string Cell()
            {
                var npc = NPCSpawnSystem.Instance.ActiveNPCs.Single(n => n.Name2 == plotter);
                bool others = NPCSpawnSystem.Instance.GetPrisoners().Any(n => n.Name2 != plotter);
                return $"days {npc.DaysInPrison} in {(npc.CurrentLocation == "Prison" ? "Prison" : "town")}, door {(npc.CellDoorOpen ? "open" : "shut")}; the others {(others ? "jailed" : "free")}";
            }
            string said = (after.ActivePlots.Count == 0 ? "arrested; " : "not arrested; ")
                + (after.Prisoners.TryGetValue(plotter, out var r) ? $"record {r.DaysServed} of {r.Sentence}; " : "no record; ") + Cell();
            SaveAndLoad(w, () => { });
            return said + " | after a load: " + Cell();
        }
        finally { w.Done(); }
    }
}
