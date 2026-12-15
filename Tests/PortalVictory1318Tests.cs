using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class PortalVictory1318Tests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private sealed class HostilePortal : Random
    {
        public override int Next(int maxValue) => maxValue - 1;
    }

    [Theory]
    [InlineData("en", 0, 360)]
    [InlineData("hu", 2, 396)]
    public async Task Guardian_TheCrystalPaysOnceOnVictoryWithThePlayersTraining(string lang, int training, long xp)
    {
        var hero = new Character
        {
            Name1 = "Portal", Name2 = "Portal Scout", AI = CharacterAI.Human, Level = 18,
            Race = CharacterRace.Human, Class = CharacterClass.Warrior, Mental = 90,
            BaseStrength = 2000, BaseDefence = 500, BaseMaxHP = 5000, HP = 5000, MaxHP = 5000,
            BaseDexterity = 500, BaseAgility = 300, BaseStamina = 300, CombatSpeed = CombatSpeed.Instant,
            Team = "Scouts", HQLevelsTeam = "Scouts", HQTrainingLevel = training,
            Location = (int)GameLocation.Dungeons, LastDungeonFloor = 4, MKills = 1, Experience = 0, Gold = 0
        };
        var previous = SessionContext.Current;
        bool pacing = Pacing.Disabled;
        using var output = new MemoryStream();
        var input = new[] { "E" }.Concat(Enumerable.Repeat("A", 20))
            .Concat(Enumerable.Range(0, 40).Select(n => n % 2 == 0 ? "P" : "N"));
        var term = new TerminalEmulator(new LineStream(input), output);
        try
        {
            using var session = new SessionContext { Engine = new GameEngine(), Terminal = term,
                Username = hero.Name1, Player = hero, OutputStream = output };
            SessionContext.Current = session;
            session.InitializeSystems();
            session.Engine.CurrentPlayer = hero;
            GameConfig.Language = lang;
            GameConfig.ScreenReaderMode = true;
            Pacing.Disabled = true;
            AchievementSystem.Initialize();
            foreach (var entry in AchievementSystem.GetAllAchievements()) hero.Achievements.Unlock(entry.Id);
            hero.RecalculateStats();
            var room = new DungeonLocation();
            typeof(BaseLocation).GetField("terminal", Private)!.SetValue(room, term);
            typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(room, hero);
            typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(room, 4);
            typeof(DungeonLocation).GetField("dungeonRandom", Private)!.SetValue(room, new HostilePortal());
            await (Task)typeof(DungeonLocation).GetMethod("MysteriousPortalEncounter", Private)!.Invoke(room, null)!;
            term.StreamWriterInternal!.Flush();
            var text = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
            var receipt = Loc.Get("dungeon.portal_guardian_crystal", 288, xp);
            Assert.Contains(Loc.Get("dungeon.portal_hostile_dimension"), text);
            Assert.Equal(1, hero.Statistics.TotalCombatsWon);
            Assert.True(text.Split(receipt).Length == 2, text);
            // The kill statistics hold base rewards. The combat receipt shows
            // the actual credited amounts after event, difficulty and HQ modifiers.
            var rows = text.Replace("\r", "").Split('\n').Select(s => s.Trim()).ToArray();
            Assert.True(hero.Experience >= xp && hero.Gold >= 288, text);
            Assert.Contains(Loc.Get("combat.gold_label", (hero.Gold - 288).ToString("N0")), rows);
            Assert.Contains(Loc.Get("combat.xp_label", (hero.Experience - xp).ToString()), rows);
            Assert.All(new[] { "en", "hu" }, l =>
                Assert.True(UIHelper.VisibleLength(Loc.GetIn(l, "dungeon.portal_guardian_crystal", 36000, 67500)) <= 79));
        }
        finally
        {
            Pacing.Disabled = pacing;
            SessionContext.Current = previous;
        }
    }
}
