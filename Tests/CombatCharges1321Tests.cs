using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class CombatCharges1321Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Economy1310Tests.SharedState shared = new();
    private readonly Character? prior = GameEngine.Instance.CurrentPlayer;
    private readonly bool pacing = Pacing.Disabled;

    public CombatCharges1321Tests() => Pacing.Disabled = true;

    public void Dispose()
    {
        GameEngine.Instance.CurrentPlayer = prior!;
        Pacing.Disabled = pacing;
        shared.Restore();
    }

    private static Character Hero() => new()
    {
        Name1 = "Guard", Name2 = "Guard", Class = CharacterClass.Paladin, Level = 35,
        Race = CharacterRace.Human, AI = CharacterAI.Human, SmiteChargesRemaining = 2,
        HP = 500, BaseMaxHP = 500, MaxHP = 500, CombatSpeed = CombatSpeed.Instant,
        FoodBuffCombats = 2, SongBuffCombats = 2, GodSlayerCombats = 2,
        GodSlayerDamageBonus = .25f, GodSlayerDefenseBonus = .15f
    };

    internal static Character Reconnect(Character player, bool legacy = false)
    {
        var save = (PlayerData)typeof(SaveSystem).GetMethod("SerializePlayer", Private)!
            .Invoke(SaveSystem.Instance, new object[] { player })!;
        var data = JsonSerializer.SerializeToNode(save)!.AsObject();
        if (legacy)
        {
            data.Remove(nameof(PlayerData.SmiteChargesRemaining));
            data[nameof(PlayerData.Statistics)]?.AsObject().Remove(nameof(PlayerStatistics.DungeonFloorsCountedByClear));
        }
        // Login copies the saved display preferences into GameConfig. A test loading
        // another language must leave the next test's screen and session alone.
        var preferences = (GameConfig.Language, GameConfig.DateFormat, GameConfig.ScreenReaderMode,
            GameConfig.CompactMode, GameConfig.MenuKeysNeedEnter, GameConfig.AutoLook,
            GameConfig.DisableCharacterMonsterArt, ColorTheme.Current);
        bool existingTeam = WorldSimulator.IsPlayerTeam(player.Team);
        try
        {
            return (Character)typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", Private)!
                .Invoke(GameEngine.Instance, new object[] { data.Deserialize<PlayerData>()! })!;
        }
        finally
        {
            (GameConfig.Language, GameConfig.DateFormat, GameConfig.ScreenReaderMode,
                GameConfig.CompactMode, GameConfig.MenuKeysNeedEnter, GameConfig.AutoLook,
                GameConfig.DisableCharacterMonsterArt, ColorTheme.Current) = preferences;
            if (!existingTeam && !string.IsNullOrEmpty(player.Team))
                WorldSimulator.UnregisterPlayerTeam(player.Team);
        }
    }

    [Theory]
    [InlineData(147, 24)]
    [InlineData(3, 21)]
    [InlineData(72, 15)]
    [InlineData(41, 0)]
    public void FloorCredit1321_ReconstructsOldVisitCountsOnce(int visits, int completed)
    {
        var hero = Hero();
        hero.Statistics.TotalDungeonFloorsCovered = visits;
        hero.Statistics.DeepestDungeonLevel = 38;
        hero.DungeonFloorStates[38] = new DungeonFloorState { FloorLevel = 38, BossDefeated = true };
        if (completed >= 15) hero.ClearedSpecialFloors.Add(15);
        if (completed >= 21) hero.DungeonFloorStates[21] = new DungeonFloorState { FloorLevel = 21, EverCleared = true };
        if (completed >= 24) hero.DungeonFloorStates[24] = new DungeonFloorState { FloorLevel = 24, CompletionBonusAwarded = true };

        var loaded = Reconnect(hero);
        Assert.Equal(38, loaded.Statistics.DeepestDungeonLevel);
        Assert.Equal(completed, loaded.Statistics.TotalDungeonFloorsCovered);
        // A follower's own map has no evidence of later clears in a group.
        loaded.Statistics.TotalDungeonFloorsCovered = 31;
        Assert.Equal(31, Reconnect(loaded).Statistics.TotalDungeonFloorsCovered);
    }

    [Fact]
    public void FloorCredit1321_SavedClearSurvivesALowerTravelLimit()
    {
        var hero = Hero();
        hero.Statistics.TotalDungeonFloorsCovered = 147;
        hero.Statistics.DeepestDungeonLevel = 38;
        hero.DungeonFloorStates[21] = new DungeonFloorState { FloorLevel = 21, EverCleared = true };
        hero.DungeonFloorStates[101] = new DungeonFloorState { FloorLevel = 101, EverCleared = true };

        int previous = GameConfig.MaxDungeonLevel;
        try
        {
            GameConfig.MaxDungeonLevel = 20;
            var loaded = Reconnect(hero, legacy: true);
            Assert.Equal(21, loaded.Statistics.TotalDungeonFloorsCovered);
            Assert.Equal(20, GameConfig.MaxDungeonLevel);
        }
        finally { GameConfig.MaxDungeonLevel = previous; }
    }

    [Fact]
    public void Reconnect1321_AnotherCharactersSettingsStayOffTheNextScreen()
    {
        var before = (GameConfig.Language, GameConfig.DateFormat, GameConfig.ScreenReaderMode,
            GameConfig.CompactMode, GameConfig.MenuKeysNeedEnter, GameConfig.AutoLook,
            GameConfig.DisableCharacterMonsterArt, ColorTheme.Current);
        var hero = Hero();
        hero.Team = "Reconnect1321";
        hero.Language = GameConfig.Language == "hu" ? "en" : "hu";
        hero.ScreenReaderMode = !GameConfig.ScreenReaderMode;
        hero.MenuKeysNeedEnter = !GameConfig.MenuKeysNeedEnter;
        bool registered = WorldSimulator.IsPlayerTeam(hero.Team);

        var loaded = Reconnect(hero);

        Assert.Equal(hero.Language, loaded.Language);
        Assert.Equal(hero.ScreenReaderMode, loaded.ScreenReaderMode);
        Assert.Equal(before, (GameConfig.Language, GameConfig.DateFormat, GameConfig.ScreenReaderMode,
            GameConfig.CompactMode, GameConfig.MenuKeysNeedEnter, GameConfig.AutoLook,
            GameConfig.DisableCharacterMonsterArt, ColorTheme.Current));
        Assert.Equal(registered, WorldSimulator.IsPlayerTeam(hero.Team));
    }

    [Fact]
    public async Task SmiteSurvivesLoginAndOnlyTheDailyResetReplenishesIt()
    {
        var paladin = Hero();
        paladin.LastDailyResetBoundary = DateTime.UtcNow;
        paladin.RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream());
        var loaded = Reconnect(paladin);
        Assert.Equal(2, loaded.SmiteChargesRemaining);
        Assert.Equal(paladin.LastDailyResetBoundary, loaded.LastDailyResetBoundary);
        Assert.True(CombatEngine.CanSmite(loaded));
        GameEngine.Instance.CurrentPlayer = loaded;
        await (Task)typeof(DailySystemManager).GetMethod("RunBasicDailyReset", Private)!
            .Invoke(DailySystemManager.Instance, null)!;
        Assert.Equal(4, loaded.SmiteChargesRemaining);
        loaded.SmiteChargesRemaining--;
        Assert.Equal(3, Reconnect(loaded).SmiteChargesRemaining);
        loaded.SmiteChargesRemaining = 0;
        Assert.False(CombatEngine.CanSmite(Reconnect(loaded)));
        Assert.Equal(0, Reconnect(paladin, legacy: true).SmiteChargesRemaining);
        paladin.Class = CharacterClass.Warrior;
        Assert.Equal(0, Reconnect(paladin).SmiteChargesRemaining);
    }

    [Theory]
    [InlineData("finish")]
    [InlineData("death")]
    [InlineData("disconnect")]
    public void GodSlayerEndsOnceEvenIfTheLeaderCleansUpLater(string path)
    {
        var follower = Hero();
        follower.RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream());
        var fight = new CombatEngine.FollowerFight(follower);
        fight.Begin();
        Assert.Equal(2, follower.GodSlayerCombats);
        if (path == "death") GroupFollowerDeath.Mark(follower, "Ogre");
        if (path == "disconnect")
        {
            follower.FinishFollowerFight();
            follower.RemoteTerminal = null;
        }
        fight.Finish();
        Assert.Equal((1, 1, 1), (follower.GodSlayerCombats, follower.FoodBuffCombats, follower.SongBuffCombats));
        var loaded = Reconnect(follower);
        Assert.Equal(1, loaded.GodSlayerCombats);
        Assert.True(loaded.HasGodSlayerBuff);
        Assert.Equal(.25f, loaded.GodSlayerDamageBonus);
        Assert.Equal(.15f, loaded.GodSlayerDefenseBonus);
        Assert.Equal(2, loaded.SmiteChargesRemaining);
    }

    [Theory]
    [InlineData("A", CombatOutcome.Victory)]
    [InlineData("R", CombatOutcome.PlayerEscaped)]
    public async Task GodSlayerLastChargeCoversLeaderAndFollowerButSkipsWaitingPlayers(string input, CombatOutcome expected)
    {
        var leader = Hero();
        leader.Name2 = leader.Name1 = "Leader";
        leader.SmokeBombs = 1;
        leader.Strength = 500;
        var follower = Hero();
        var waiting = Hero();
        waiting.Name2 = waiting.Name1 = "Reserve";
        follower.RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream());
        waiting.RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream());
        waiting.WaitingAt = new WaitMark(6, "camp");
        leader.GodSlayerCombats = follower.GodSlayerCombats = waiting.GodSlayerCombats = 1;
        bool active = false;
        var term = new TerminalEmulator(new LineStream(new[] { input }.Concat(Enumerable.Repeat("T", 20)),
            _ => active |= follower.HasGodSlayerBuff && leader.HasGodSlayerBuff), new MemoryStream());
        var engine = new CombatEngine(term);
        engine.SeedRandomForTests(121);
        var enemy = new Monster { Name = "Rat", HP = 1, MaxHP = 1, Level = 1, Strength = 1 };
        var result = await engine.PlayerVsMonster(leader, enemy, new() { follower, waiting }, offerMonkEncounter: false);
        Assert.Equal(expected, result.Outcome);
        Assert.True(active);
        foreach (var actor in new[] { leader, follower })
        {
            Assert.False(actor.HasGodSlayerBuff);
            Assert.Equal((0, 0f, 0f), (actor.GodSlayerCombats, actor.GodSlayerDamageBonus, actor.GodSlayerDefenseBonus));
            Assert.Equal(1, actor.SongBuffCombats);
        }
        Assert.True(waiting.HasGodSlayerBuff);
    }
}
