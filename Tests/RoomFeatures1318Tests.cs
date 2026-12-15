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
}
