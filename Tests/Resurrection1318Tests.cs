using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.MentalRecovery1115Tests;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class Resurrection1318Tests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static async Task<(CombatResult fight, string text)> Death(GameLocation location, bool street, string answer)
    {
        var player = new Character
        {
            Name1 = "Tester", Name2 = "Tester", AI = CharacterAI.Human, Level = 5,
            HP = 0, MaxHP = 206, BaseMaxHP = 206, Gold = 2709, BankGold = 7000,
            Resurrections = 1, Mental = 80, Location = (int)location, LastDungeonFloor = 3,
        };
        player.Statistics.DeepestDungeonLevel = 5;
        var result = new CombatResult
        {
            Player = player, Outcome = CombatOutcome.PlayerDied,
            Monster = new Monster { Name = "Rival", IsProperName = true, Level = 8, HP = 80, MaxHP = 80 },
        };
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "", answer, "", "" }), output);
        var engine = new CombatEngine(term) { IsStreetEncounter = street };
        var saved = SessionContext.Current;
        var difficulty = DifficultySystem.CurrentDifficulty;
        bool permadeath = GameConfig.OnlinePermadeathEnabled;
        try
        {
            using var session = new SessionContext { Engine = new GameEngine(), Player = player, Username = "tester", OutputStream = output };
            SessionContext.Current = session;
            session.InitializeSystems();
            GameConfig.Language = "en";
            GameConfig.ScreenReaderMode = true;
            GameConfig.OnlinePermadeathEnabled = false;
            DifficultySystem.CurrentDifficulty = DifficultyMode.Normal;
            await (Task)typeof(CombatEngine).GetMethod("HandlePlayerDeath", Instance)!.Invoke(engine, new object[] { result })!;
            term.StreamWriterInternal?.Flush();
            return (result, Text(output));
        }
        finally
        {
            DifficultySystem.CurrentDifficulty = difficulty;
            GameConfig.OnlinePermadeathEnabled = permadeath;
            SessionContext.Current = saved;
        }
    }

    private static void Finish(CombatResult fight, bool street)
    {
        if (street)
        {
            var encounter = new EncounterResult { EncounterOccurred = true };
            encounter.RecordCombat(fight);
            encounter.ReturnToTempleIfNeeded();
        }
        else new WildernessLocation().ApplyCombatResult(fight, WildernessData.Regions[0]);
    }

    [Theory]
    [InlineData(GameLocation.ArmorShop, true)]
    [InlineData(GameLocation.Wilderness, false)]
    public async Task PaidReturn_SavesTheTempleAndExitsBeforeTheNextMenu(GameLocation location, bool street)
    {
        var (fight, _) = await Death(location, street, "2");
        fight.Outcome.Should().Be(CombatOutcome.PlayerEscaped);
        fight.ShouldReturnToTemple.Should().BeTrue();
        var player = fight.Player;
        var data = (PlayerData)typeof(SaveSystem).GetMethod("SerializePlayer", Instance)!.Invoke(SaveSystem.Instance, new object[] { player })!;
        data.CurrentLocation.Should().Be(((int)GameLocation.Temple).ToString());
        Assert.Throws<LocationExitException>(() => Finish(fight, street)).DestinationLocation.Should().Be(GameLocation.Temple);
        player.HP.Should().Be(154);
        player.Gold.Should().Be(1355);
        player.BankGold.Should().Be(7000);
        player.TempleResurrectionsUsed.Should().Be(1);
        player.LastDungeonFloor.Should().Be(3);
    }

    [Theory]
    [InlineData(GameLocation.ArmorShop, true)]
    [InlineData(GameLocation.Wilderness, false)]
    public async Task EscapeAndDivineIntervention_KeepTheDestination(GameLocation location, bool street)
    {
        Finish(new CombatResult { Outcome = CombatOutcome.PlayerEscaped }, street);
        var (fight, _) = await Death(location, street, "1");
        Finish(fight, street);
        fight.ShouldReturnToTemple.Should().BeFalse();
        fight.Player.Location.Should().Be((int)location);
        fight.Player.Resurrections.Should().Be(0);
        fight.Player.Gold.Should().Be(2709);
    }

    [Theory]
    [InlineData(GameLocation.ArmorShop, true, "fell in the streets to Rival.")]
    [InlineData(GameLocation.Wilderness, false, "fell to Rival (Wilderness).")]
    [InlineData(GameLocation.Dungeons, false, "fell on Floor 3 to Rival.")]
    [InlineData(GameLocation.NoWhere, false, "fell to Rival.")]
    public async Task DeathStory_UsesTheFightSiteAndKeepsTheExplorationRecord(GameLocation location, bool street, string expected)
    {
        new WildernessLocation().LocationId.Should().Be(GameLocation.Wilderness);
        var (_, text) = await Death(location, street, "2");
        text.Should().Contain(expected).And.Contain("They explored 5 floors").And.NotContain("fell on Floor 8");
    }

    [Theory]
    [InlineData(GameLocation.Dungeons, false, false)]
    [InlineData(GameLocation.TheInn, false, false)]
    [InlineData(GameLocation.MainStreet, false, false)]
    [InlineData(GameLocation.TheInn, true, true)]
    [InlineData(GameLocation.MainStreet, true, true)]
    [InlineData(GameLocation.Wilderness, false, true)]
    public async Task Arrival_SavesTheDestinationAndOnlyAnnouncesItHereWhenNeeded(GameLocation site, bool street, bool announce)
    {
        var (fight, text) = await Death(site, street, "2");
        text.Should().Contain(Loc.GetIn("en", "death.resurrected_hp", "154"));
        text.Contains(Loc.GetIn("en", "death.awaken_temple")).Should().Be(announce);
        fight.Player.Location.Should().Be((int)GameLocation.Temple);
        fight.Player.LastDungeonFloor.Should().Be(3);
        fight.Player.TempleResurrectionsUsed.Should().Be(1);
    }

    [Fact]
    public async Task Guardian_RevivalExitsTheFloorEvenThoughThePlayerHasPositiveHP()
    {
        var (fight, text) = await Death(GameLocation.Dungeons, false, "2");
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        var dungeon = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", Instance)!.SetValue(dungeon, term);
        typeof(BaseLocation).GetField("currentPlayer", Instance)!.SetValue(dungeon, fight.Player);
        var exit = await Assert.ThrowsAsync<LocationExitException>(() => dungeon.FinishFloor5Guardian(fight.Player, term, fight));
        exit.DestinationLocation.Should().Be(GameLocation.Temple);
        term.StreamWriterInternal?.Flush();
        Text(output).Should().Contain(Loc.Get("dungeon.awaken_temple"));
        text.Should().NotContain(Loc.GetIn("en", "death.awaken_temple"));
        fight.Player.HP.Should().Be(154);
        fight.Player.HintsShown.Should().NotContain("floor5_guardian_defeated");
        await dungeon.FinishFloor5Guardian(fight.Player, term, new CombatResult { Outcome = CombatOutcome.PlayerEscaped });
        fight.Player.HintsShown.Should().NotContain("floor5_guardian_defeated");
    }

    [Theory]
    [InlineData("1", false)]
    [InlineData("2", true)]
    public async Task GodReturn_KeepTheChoiceThroughTheBossResultAndDungeonExit(string answer, bool paid)
    {
        var (fight, deathText) = await Death(GameLocation.Dungeons, false, answer);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        var dungeon = new DungeonLocation();
        typeof(BaseLocation).GetField("terminal", Instance)!.SetValue(dungeon, term);
        typeof(BaseLocation).GetField("currentPlayer", Instance)!.SetValue(dungeon, fight.Player);
        var fallen = new Character { HP = 0, RemoteTerminal = term, GroupPlayerUsername = "ally" };
        var survivor = new Character { HP = 100, RemoteTerminal = term, GroupPlayerUsername = "survivor" };
        dungeon.teammates.AddRange(new[] { fallen, survivor });
        var boss = UsurperRemake.Data.OldGodsData.GetGodBossData(OldGodType.Maelketh);
        var result = await (Task<BossEncounterResult>)typeof(OldGodBossSystem).GetMethod("ConvertToBossResult", Instance)!
            .Invoke(OldGodBossSystem.Instance, new object[] { fight, boss, false, term })!;
        result.God.Should().Be(OldGodType.Maelketh);
        result.Success.Should().BeFalse();
        result.ShouldReturnToTemple.Should().Be(paid);
        result.Outcome.Should().Be(paid ? BossOutcome.PlayerDefeated : BossOutcome.Fled);
        Task Finish() => (Task)typeof(DungeonLocation).GetMethod("HandleGodEncounterResult", Instance)!
            .Invoke(dungeon, new object[] { result, fight.Player, term })!;
        if (paid)
        {
            var exit = await Assert.ThrowsAsync<LocationExitException>(Finish);
            exit.DestinationLocation.Should().Be(GameLocation.Temple);
            fight.Player.HP.Should().Be(154);
            fight.Player.Gold.Should().Be(1355);
            fight.Player.TempleResurrectionsUsed.Should().Be(1);
            fight.Player.Resurrections.Should().Be(1);
            // Aurelion can also be fought from the Temple itself.
            await dungeon.ResolveOldGodAtTemple(result, fight.Player, term);
        }
        else
        {
            await Finish();
            fight.Player.Location.Should().Be((int)GameLocation.Dungeons);
            fight.Player.Resurrections.Should().Be(0);
            fight.Player.Gold.Should().Be(2709);
        }
        dungeon.teammates.Should().Equal(survivor);
        deathText.Should().NotContain(Loc.GetIn("en", "death.awaken_temple"));
        term.StreamWriterInternal?.Flush();
        Text(output).Split(Loc.Get("dungeon.awaken_temple")).Length.Should().Be(paid ? 2 : 1);
    }

    [Fact]
    public void EncounterCallers_PassTheFlagBeforeContinuingOrSaving()
    {
        string street = Src("Systems", "StreetEncounterSystem.cs");
        foreach (var method in new[] { "FightNPC", "ProcessMuggingEncounter", "MurderNPC" })
        {
            var body = MentalBands1115Tests.Method(street, method);
            body.Should().Contain("IsStreetEncounter = true").And.Contain("result.RecordCombat(combatResult)");
        }
        static void InOrder(string source, params string[] calls)
        {
            int index = 0;
            foreach (string call in calls)
            {
                int found = source.IndexOf(call, index, StringComparison.Ordinal);
                found.Should().BeGreaterThanOrEqualTo(index, "{0} must be reached in order", call);
                index = found + call.Length;
            }
        }

        InOrder(Body(Src("Locations", "BaseLocation.cs"), "LocationLoop"),
            ".CheckForConsequenceEncounter(", ".CheckForEncounter(", "encounterResult.ReturnToTempleIfNeeded();", "CheckOpeningSequenceTriggers(");
        InOrder(Body(Src("Locations", "WildernessLocation.cs"), "CombatEncounter"),
            "PlayerVsMonster(", "ApplyCombatResult(result, region);", "PressAnyKey(");
        InOrder(Body(Src("Systems", "CombatEngine.cs"), "HandlePlayerDeath"),
            "SaveCurrentGame();", "PresentResurrectionChoices(result);", "result.Player.Location = (int)GameLocation.Temple;", "SaveCurrentGame();");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Challenge_ShowsNameLevelAndClass(string language)
    {
        var before = GameConfig.Language;
        var npcs = NPCSpawnSystem.Instance.ActiveNPCs;
        var saved = npcs.ToList();
        try
        {
            GameConfig.Language = language;
            npcs.Clear();
            var rival = new NPC { ID = "challenge_test", Name1 = "Rival", Name2 = "Rival", Level = 12, Class = CharacterClass.Paladin, HP = 80, MaxHP = 80 };
            npcs.Add(rival);
            var hero = Hero();
            hero.Level = 12;
            var output = new MemoryStream();
            var terminal = new TerminalEmulator(new LineStream(new[] { "D" }), output);
            await (Task)typeof(StreetEncounterSystem).GetMethod("ProcessChallengeEncounter", Instance)!
                .Invoke(StreetEncounterSystem.Instance, new object[] { hero, GameLocation.MainStreet, new EncounterResult(), terminal })!;
            terminal.StreamWriterInternal?.Flush();
            var details = Loc.Get("street.challenge_info", rival.Name, 12, GameConfig.GetLocalizedClassName(rival.Class));
            Text(output).Should().Contain(details).And.NotContain("Rival the 12");
            details.Length.Should().BeLessOrEqualTo(79);
        }
        finally
        {
            npcs.Clear();
            npcs.AddRange(saved);
            GameConfig.Language = before;
        }
    }
}
