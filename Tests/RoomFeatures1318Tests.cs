using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class RoomFeatures1318Tests : IDisposable
{
    private const int Level = 23;
    private const string Pool = "cav_underground_pool";
    private const string Cluster = "dg.feat.cav.1";
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string language = GameConfig.Language;
    private readonly Character hero = Town1310Tests.Hero(24);
    private readonly DungeonLocation dungeon = new();
    private DungeonFloorState State => hero.DungeonFloorStates[Level];
    private static DungeonRoom Cavern(DungeonFloor floor) => floor.Rooms.First(r =>
        r.Features.Any(f => f.DiscoveryId == Pool) && r.Features.Any(f => f.ThemeKey == Cluster));

    public RoomFeatures1318Tests()
    {
        GameConfig.Language = "en";
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dungeon, hero);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, new TerminalEmulator(Stream.Null, Stream.Null));
    }

    public void Dispose() => GameConfig.Language = language;

    private object Call(string method, params object[] arguments) =>
        typeof(DungeonLocation).GetMethod(method, F)!.Invoke(dungeon, arguments)!;

    private DungeonFloor Visit(int level = Level, bool respawn = false)
    {
        typeof(DungeonLocation).GetField("currentDungeonLevel", F)!.SetValue(dungeon, level);
        object result = Call("GenerateOrRestoreFloor", hero, level);
        ((bool)result.GetType().GetField("DidRespawn")!.GetValue(result)!).Should().Be(respawn);
        var floor = (DungeonFloor)result.GetType().GetField("Floor")!.GetValue(result)!;
        typeof(DungeonLocation).GetField("currentFloor", F)!.SetValue(dungeon, floor);
        return floor;
    }

    private List<RoomFeature> Menu(DungeonRoom room) => (List<RoomFeature>)Call("ExaminableFeatures", room);

    private void RoundTrip()
    {
        var snapshot = (Dictionary<int, DungeonFloorStateData>)typeof(SaveSystem)
            .GetMethod("SerializeDungeonFloorStates", F)!.Invoke(SaveSystem.Instance, new object[] { hero })!;
        var restored = JsonSerializer.Deserialize<Dictionary<int, DungeonFloorStateData>>(
            JsonSerializer.Serialize(snapshot))!;
        hero.DungeonFloorStates = (Dictionary<int, DungeonFloorState>)typeof(GameEngine)
            .GetMethod("RestoreDungeonFloorStates", F)!.Invoke(GameEngine.Instance, new object[] { restored })!;
    }

    [Fact]
    public void FloorsExplored1321_SavingAClearedFloorLeavesTheCountAlone()
    {
        using var quests = new QuestListScope();
        var floor = Visit();
        hero.Statistics.TotalDungeonFloorsCovered = 3;
        foreach (var room in floor.Rooms) room.IsCleared = true;
        Call("SaveFloorState", hero);
        Assert.True(State.EverCleared);
        Assert.Equal(3, hero.Statistics.TotalDungeonFloorsCovered);
    }

    [Fact]
    public void Revisit_OnlyTheExaminedRoomLosesItsFeatures()
    {
        var floor = Visit();
        var room = Cavern(floor);
        floor.CurrentRoomId = room.Id;
        room.IsExplored = room.IsCleared = room.TreasureLooted = true;
        var other = floor.Rooms.First(r => r != room && r.Features.Any(f => f.ThemeKey == Cluster));
        Menu(room).Should().HaveCount(2);
        foreach (var feature in Menu(room)) feature.IsInteracted = true;
        Menu(room).Should().BeEmpty();
        Call("SaveFloorState", hero);
        Visit(24);
        Call("SaveFloorState", hero);
        var back = Visit();
        var restored = Cavern(back);
        Menu(restored).Should().BeEmpty();
        restored.Id.Should().Be(room.Id);
        restored.IsCleared.Should().BeTrue();
        restored.TreasureLooted.Should().BeTrue();
        Menu(back.Rooms.Single(r => r.Id == other.Id)).Should().Contain(f => f.ThemeKey == Cluster);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveAndLanguageChange_KeepTheCorrectSingleEntrySpent(bool crystal)
    {
        var floor = Visit();
        var room = Cavern(floor);
        floor.CurrentRoomId = room.Id;
        string spent = crystal ? Cluster : "discovery." + Pool;
        room.Features.Single(f => f.FeatureKey == spent).IsInteracted = true;
        Call("CopyFloorState", hero);
        State.RoomStates[room.Id].ExaminedFeatures.Should().Equal(spent);

        RoundTrip();
        State.RoomStates[room.Id].ExaminedFeatures.Should().Equal(spent);
        GameConfig.Language = "hu";
        var translated = Cavern(Visit());
        translated.Features.Single(f => f.ThemeKey == Cluster).Name.Should().Be(Loc.GetIn("hu", Cluster + ".n"));
        Menu(translated).Should().ContainSingle().Which.FeatureKey.Should().NotBe(spent);

        GameConfig.Language = "zh";
        SetLive(true);
        dungeon.InvalidateFloorCache();
        var fresh = (DungeonFloor)typeof(DungeonLocation).GetField("currentFloor", F)!.GetValue(dungeon)!;
        Menu(Cavern(fresh)).Should().ContainSingle().Which.FeatureKey.Should().NotBe(spent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Respawn_RefreshesOnlyRepeatableFeaturesAndOnlyIfTheFloorResets(bool permanent)
    {
        var room = Cavern(Visit());
        foreach (var feature in Menu(room)) feature.IsInteracted = true;
        Call("CopyFloorState", hero);
        State.IsPermanentlyClear = permanent;
        State.LastVisitedAt = DateTime.Now.AddHours(-DungeonFloorState.RESPAWN_HOURS).AddMinutes(-1);
        var back = Cavern(Visit(respawn: !permanent));
        Menu(back).Should().HaveCount(permanent ? 0 : 2);
        Menu(Cavern(Visit())).Should().HaveCount(permanent ? 0 : 2);
        var once = new RoomFeature("Unique", "", FeatureInteraction.Examine) { DiscoveryId = "void_unwritten_name" };
        back.Features.Add(once);
        Menu(back).Should().Contain(once);
        hero.DiscoveredFeatureIds.Add(once.DiscoveryId);
        Menu(back).Should().NotContain(once);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("zh")]
    public void Followers_OnlySeeWhatTheLeaderCanStillExamine(string lang)
    {
        var room = Cavern(Visit());
        var once = new RoomFeature("Unique", "", FeatureInteraction.Examine) { DiscoveryId = "void_unwritten_name" };
        room.Features.Add(once);
        string Hint() => (string)Call("BuildRoomAnsi", room, "leader", lang);
        string discovery = Loc.GetIn(lang, "discovery.void_unwritten_name.name");
        string notice = Loc.GetIn(lang, "dungeon.you_notice");
        Hint().Should().Contain(notice).And.Contain(discovery);
        hero.DiscoveredFeatureIds.Add(once.DiscoveryId);
        Hint().Should().NotContain(discovery).And.Contain(Loc.GetIn(lang, Cluster + ".n"));
        once.IsInteracted.Should().BeFalse();
        foreach (var feature in Menu(room)) feature.IsInteracted = true;
        Hint().Should().NotContain(notice);
    }

    [Fact]
    public void OldSave_AbsentAndUnknownKeysLeaveBothEntriesAvailable()
    {
        var room = Cavern(Visit());
        Call("CopyFloorState", hero);
        RoundTrip();
        Menu(Cavern(Visit())).Should().HaveCount(2);
        State.RoomStates[room.Id].ExaminedFeatures = new() { "obsolete" };
        Menu(Cavern(Visit())).Should().HaveCount(2);
    }

    [Fact]
    public void LocalizedFeature_TheFollowerSeesTheirOwnLanguage()
    {
        var feature = Cavern(Visit()).Features.Single(f => f.ThemeKey == Cluster);
        string text = DungeonLocation.FeatureExamineBroadcast("hu", "Guide", feature, false, 0, false);
        text.Should().Contain(Loc.GetIn("hu", Cluster + ".n")).And.NotContain(feature.Name);
    }

    [Fact]
    public void GeneratedKeys_AreUniqueWithinEachRoomAcrossEveryFloor()
    {
        for (int level = 1; level <= 100; level++)
        foreach (var room in DungeonGenerator.GenerateFloor(level).Rooms)
        {
            var keys = room.Features.Select(f => f.FeatureKey).ToArray();
            keys.Should().NotContain("").And.OnlyHaveUniqueItems();
            foreach (var feature in room.Features.Where(f => f.ThemeKey != ""))
            {
                feature.Name.Should().Be(Loc.Get(feature.ThemeKey + ".n"));
                feature.Description.Should().Be(Loc.Get(feature.ThemeKey + ".d"));
            }
        }
    }

    private void SetLive(bool active) =>
        typeof(DungeonLocation).GetField("floorActiveForSave", F)!.SetValue(dungeon, active);

    private DungeonFloor? Cached =>
        (DungeonFloor?)typeof(DungeonLocation).GetField("currentFloor", F)!.GetValue(dungeon);

    private DungeonFloor FinishFloor(int level = Level)
    {
        hero.Name2 = "ReloadGuide";
        var floor = Visit(level);
        floor.CurrentRoomId = floor.StairsDownRoomId;
        foreach (var room in floor.Rooms)
        {
            room.IsExplored = room.EventCompleted = room.TreasureLooted = true;
            room.IsCleared = !room.IsBossRoom;
        }
        dungeon.RecordRoomVictory(hero, floor, level, floor.GetRoom(floor.BossRoomId), 1);
        if (level == Level) Cavern(floor).Features.First().IsInteracted = true;
        Call("CopyFloorState", hero);
        hero.DungeonFloorStates[level].RestedOnThisFloor = true;
        return floor;
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(65, false)]
    [InlineData(120, true)]
    public void PreferencesInTown_PreserveCountdownAndPendingReset(int minutesAway, bool scroll)
    {
        var floor = FinishFloor();
        SetLive(false);
        // Magic Shop backdates the visit and clears room flags before saving.
        if (scroll)
            foreach (var state in State.RoomStates.Values) state.IsCleared = false;
        var leftAt = DateTime.Now.AddMinutes(-minutesAway);
        State.LastVisitedAt = leftAt;
        var remaining = State.TimeUntilRespawn();
        GameConfig.Language = "hu";
        dungeon.InvalidateFloorCache();
        State.LastVisitedAt.Should().Be(leftAt);
        State.TimeUntilRespawn().TotalSeconds.Should().BeLessThanOrEqualTo(remaining.TotalSeconds);
        Cached.Should().BeNull();
        if (scroll) State.RoomStates.Values.Should().OnlyContain(r => !r.IsCleared);
        RoundTrip();
        bool reset = minutesAway >= DungeonFloorState.RESPAWN_HOURS * 60;
        var back = Visit(respawn: reset);
        back.CurrentRoomId.Should().Be(floor.CurrentRoomId);
        back.BossDefeated.Should().Be(!reset);
        Menu(Cavern(back)).Should().HaveCount(reset ? 2 : 1);
    }

    [Fact]
    public void LivePreferences_PreserveUnflushedChangesWithoutAnExtraDeparture()
    {
        var field = typeof(QuestSystem).GetField("questDatabase", BindingFlags.Static | BindingFlags.NonPublic)!;
        var old = field.GetValue(null);
        field.SetValue(null, new List<Quest>());
        try
        {
            var floor = FinishFloor();
            var quest = new Quest { Occupier = hero.Name2, Title = "Counted", Date = DateTime.Now, DaysToComplete = 5 };
            var count = new QuestObjective(QuestObjectiveType.ClearDungeonFloor, "Clear", 5, Level.ToString());
            quest.Objectives.Add(count);
            QuestSystem.AddQuestToDatabase(quest);
            SetLive(true);
            Cavern(floor).Features.Last().IsInteracted = true;
            GameConfig.Language = "hu";
            dungeon.InvalidateFloorCache();
            var fresh = Cached!;
            fresh.Should().NotBeSameAs(floor);
            fresh.CurrentRoomId.Should().Be(floor.CurrentRoomId);
            Menu(Cavern(fresh)).Should().BeEmpty();
            count.CurrentProgress.Should().Be(0);
            State.EverCleared.Should().BeFalse();
            Call("SaveFloorState", hero);
            count.CurrentProgress.Should().Be(1);
        }
        finally { field.SetValue(null, old); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reconnect_TheGuideRemembersTheDefeatedBoss(bool permanent)
    {
        int level = permanent ? 15 : Level;
        var floor = FinishFloor(level);
        if (permanent)
        {
            hero.ClearedSpecialFloors.Add(level);
            Call("SaveFloorState", hero);
            hero.DungeonFloorStates[level].IsPermanentlyClear.Should().BeTrue();
            hero.DungeonFloorStates[level].LastVisitedAt = DateTime.Now.AddHours(-3);
        }
        RoundTrip();
        var back = Visit(level);
        back.GetRoom(floor.BossRoomId).IsCleared.Should().BeTrue();
        back.BossDefeated.Should().BeTrue();
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, term);
        await (Task)Call("ShowDungeonNavigator");
        term.StreamWriterInternal!.Flush();
        string guide = System.Text.Encoding.UTF8.GetString(output.ToArray());
        guide.Should().Contain(Loc.Get("dungeon.boss_defeated")).And.Contain(Loc.Get("dungeon.floor_cleared"));
        hero.DungeonFloorStates[level].CompletionBonusAwarded.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void PartialOldSave_RequiresBothTheBossAndItsRoom(bool boss, bool cleared)
    {
        var floor = FinishFloor();
        State.BossDefeated = boss;
        State.RoomStates[floor.BossRoomId].IsCleared = cleared;
        RoundTrip();
        var restored = Visit();
        restored.BossDefeated.Should().BeFalse();
        restored.GetRoom(floor.BossRoomId).IsCleared.Should().BeFalse();
    }

    [Fact]
    public void DisconnectAtResetPrompt_DoesNotRestoreClearedMonstersOnNextEntry()
    {
        var floor = FinishFloor();
        State.LastVisitedAt = DateTime.Now.AddHours(-2);
        State.CompletionBonusAwarded = true;
        Visit(respawn: true);
        // Entry has not enabled the live-floor flush yet.
        SetLive(false);
        Call("FlushFloorForSave", hero);
        RoundTrip();
        var back = Visit();
        State.BossDefeated.Should().BeFalse();
        State.RestedOnThisFloor.Should().BeFalse();
        State.CompletionBonusAwarded.Should().BeTrue();
        back.GetRoom(floor.BossRoomId).IsCleared.Should().BeFalse();
        back.Rooms.Where(r => r.HasMonsters).Should().OnlyContain(r => !r.IsCleared);
        back.Rooms.Where(r => !r.HasMonsters).Should().OnlyContain(r => r.IsCleared);
        back.Rooms.Should().OnlyContain(r => r.TreasureLooted);
        Menu(Cavern(back)).Should().HaveCount(2);
    }

    [Fact]
    public async Task ConcurrentGeneration_PreservesTheSerialRoomAndFeatureLayout()
    {
        static string Snapshot(int level)
        {
            var floor = DungeonGenerator.GenerateFloor(level);
            floor.EnteredAt = DateTime.MinValue;
            return JsonSerializer.Serialize(floor);
        }
        int[] levels = { 2, 23, 45, 99 };
        var expected = levels.ToDictionary(l => l, Snapshot);
        using var ready = new Barrier(levels.Length);
        var workers = levels.Select(level => Task.Factory.StartNew(() =>
        {
            ready.SignalAndWait();
            for (int i = 0; i < 16; i++)
                Assert.Equal(expected[level], Snapshot(level));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        await Task.WhenAll(workers);
    }
}
