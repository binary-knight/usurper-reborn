using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

/// <summary>
/// 1.3.17: a seal floor gave its seal only when a room was entered for the first time, so a floor whose
/// rooms were all explored could never give it: a seal missing from the story while the floor's explored
/// rooms were kept, or a floor left before the seal turned up. Re-entering an explored room now tries
/// again under the same rules (a sure find once 75 percent of the floor is explored).
/// </summary>
[Collection("SharedGameSingletons")]
public class SealRefind1317Tests
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;

    private static DungeonRoom Room(string id) => new()
    {
        Id = id, Name = "Room " + id, Description = "A room.", DangerRating = 1, IsExplored = true, IsCleared = true,
    };

    private static (DungeonLocation dungeon, DungeonFloor floor) ExploredSealFloor()
    {
        var a = Room("r1"); a.Exits[Direction.North] = new RoomExit("r2", "a door");
        var b = Room("r2"); b.Exits[Direction.South] = new RoomExit("r1", "a door");
        var floor = new DungeonFloor { Level = 15, Theme = DungeonTheme.Catacombs, CurrentRoomId = "r1", EntranceRoomId = "r1" };
        floor.Rooms.Add(a); floor.Rooms.Add(b);
        floor.HasUncollectedSeal = true;
        floor.SealType = SealType.FirstWar;
        var hero = new Character
        {
            Name1 = "sealtest", Name2 = "Sealtest", ID = "sr1317_hero", Class = CharacterClass.Warrior, Level = 30, HP = 900, MaxHP = 900,
            AI = CharacterAI.Human,
        };
        var d = new DungeonLocation();
        // key presses for the discovery screens ("press any key")
        var keys = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(string.Concat(System.Linq.Enumerable.Repeat("\r\n", 50))));
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(d, new TerminalEmulator(keys, new MemoryStream()));
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(d, hero);
        typeof(DungeonLocation).GetField("currentDungeonLevel", F)!.SetValue(d, 15);
        typeof(DungeonLocation).GetField("currentFloor", F)!.SetValue(d, floor);
        typeof(DungeonLocation).GetField("inRoomMode", F)!.SetValue(d, true);
        return (d, floor);
    }

    private static Task Move(DungeonLocation d, string roomId) =>
        (Task)typeof(DungeonLocation).GetMethod("MoveToRoom", F)!.Invoke(d, new object[] { roomId })!;

    [Fact]
    public async Task Reentering_an_explored_room_on_a_seal_floor_finds_the_missing_seal()
    {
        StoryProgressionSystem.Instance.FullReset();
        try
        {
            var (d, floor) = ExploredSealFloor();
            await Move(d, "r2");
            floor.SealCollected.Should().BeTrue("every room is explored, so the seal is a sure find on re-entry");
            StoryProgressionSystem.Instance.CollectedSeals.Should().Contain(SealType.FirstWar);
        }
        finally { StoryProgressionSystem.Instance.FullReset(); }
    }

    [Fact]
    public void Retry_needs_an_uncollected_seal_on_the_floor()
    {
        var floor = new DungeonFloor { HasUncollectedSeal = true, SealType = SealType.FirstWar };
        DungeonLocation.SealRetryOnExploredRoom(floor).Should().BeTrue();
        floor.SealCollected = true;
        DungeonLocation.SealRetryOnExploredRoom(floor).Should().BeFalse("the seal on this floor was already found");
        DungeonLocation.SealRetryOnExploredRoom(new DungeonFloor()).Should().BeFalse("no seal on this floor");
        DungeonLocation.SealRetryOnExploredRoom(null).Should().BeFalse();
    }
}
