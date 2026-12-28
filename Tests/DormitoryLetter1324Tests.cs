using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the Dormitory's two questions, the night of the single player and the bunk of the online player, take the
/// letter their text shows for yes, in all six languages. Y goes on being taken; N and Enter alone refuse. The key G is
/// pressed at DormitoryLocation.ProcessChoice, each run in a fresh copy of the game (IsolatedGame) with a database of
/// its own.
/// </summary>
[Collection("SharedGameSingletons")]
public class DormitoryLetter1324Tests
{
    private static string Sleep(string lang, bool online, string answer) =>
        IsolatedGame.Run(nameof(RecruitPoolRuns.SleepInTheDormitory), $"{lang}|{(online ? "online" : "single")}|{answer}");

    private const string Shown = "the letter shown";

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void SinglePlayer_TheLetterShownForYes_IsTaken(string lang) => Sleep(lang, false, Shown).Should().Be("slept");

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void Online_TheLetterShownForYes_IsTaken(string lang) => Sleep(lang, true, Shown).Should().Be("slept");

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void Y_IsTakenAsBefore(string lang)
    {
        Sleep(lang, false, "Y").Should().Be("slept");
        Sleep(lang, true, "Y").Should().Be("slept");
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public void N_AndEnterAlone_Refuse(string lang)
    {
        foreach (bool online in new[] { false, true })
            foreach (var no in new[] { "N", "" })
                Sleep(lang, online, no).Should().Be("stays", $"online {online}, answer '{no}'");
    }
}

internal static partial class RecruitPoolRuns
{
    /// <summary>"language|single or online|answer": "slept" or "stays", checked against the hero's health, gold and the sleepers' list.</summary>
    public static string SleepInTheDormitory(string arg)
    {
        const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags SNP = BindingFlags.NonPublic | BindingFlags.Static;
        var a = arg.Split('|');
        bool online = a[1] == "online";
        string dir = Path.Combine(Path.GetTempPath(), $"usurper-dorm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            Pacing.Disabled = true;
            SilenceNews();
            GameConfig.Language = a[0];
            typeof(DoorMode).GetField("_onlineMode", SNP)!.SetValue(null, online);
            var db = new SqlSaveBackend(Path.Combine(dir, "game.db"));
            SaveSystem.InitializeWithBackend(db);
            var engine = new GameEngine();
            typeof(GameEngine).GetField("lastPeriodicCheck", F)!.SetValue(engine, DateTime.Now);   // no timed update in the night
            typeof(GameEngine).GetField("_fallbackInstance", SNP)!.SetValue(null, engine);

            string answer = a[2];
            if (answer == "the letter shown")
            {
                var m = Regex.Match(Loc.Get(online ? "dormitory.sleep_logout" : "dormitory.stay_night"), @"\((\p{L})\W");
                m.Success.Should().BeTrue("the question shows a letter for yes");
                answer = m.Groups[1].Value;
            }

            var hero = new Character
            {
                Name1 = "Bunk Hero", Name2 = "Bunk Hero", Class = CharacterClass.Warrior, Level = 20, HP = 40, MaxHP = 300, BaseMaxHP = 300,
                AI = CharacterAI.Human, Gold = 500, GameTimeMinutes = 22 * 60,
            };
            var dorm = new DormitoryLocation();
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(dorm, new TerminalEmulator(new LineStream(new[] { answer, "", "" }), new MemoryStream()));
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dorm, hero);

            GameLocation? to = null;
            try { ((Task<bool>)typeof(DormitoryLocation).GetMethod("ProcessChoice", F)!.Invoke(dorm, new object[] { "G" })!).GetAwaiter().GetResult(); }
            catch (LocationExitException ex) { to = ex.DestinationLocation; }

            bool sleeper = db.GetSleepingPlayers().GetAwaiter().GetResult().Count > 0;
            if (to == null)
            {
                hero.HP.Should().Be(40);
                hero.Gold.Should().Be(500);
                sleeper.Should().BeFalse();
                return "stays";
            }
            to.Should().Be(online ? GameLocation.NoWhere : GameLocation.MainStreet);
            hero.HP.Should().Be(hero.MaxHP, "the night heals");
            hero.Gold.Should().Be(online ? 500 - GameConfig.DormitorySleepCost : 500);
            sleeper.Should().Be(online);
            return "slept";
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
