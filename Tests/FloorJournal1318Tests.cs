using FluentAssertions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class FloorJournal1318Tests : IDisposable
{
    private readonly QuestListScope list = new();
    private readonly Character hero = Town1310Tests.Hero(24);
    private readonly Quest quest = new()
    {
        Title = "Expedition", Initiator = "Board", QuestTarget = QuestTarget.ClearFloor,
        Occupier = "JournalHero", Date = DateTime.Now, DaysToComplete = 30
    };
    private readonly DungeonRoom boss = new() { Id = "boss", HasMonsters = true, IsBossRoom = true };
    private readonly DungeonRoom guard = new() { Id = "guard", HasMonsters = true };
    private readonly DungeonFloor floor = new();
    private readonly DungeonLocation dungeon = new();

    public FloorJournal1318Tests()
    {
        hero.Name2 = quest.Occupier;
        floor.Rooms.AddRange(new[] { boss, guard, new DungeonRoom { Id = "empty" } });
        QuestSystem.AddQuestToDatabase(quest);
    }

    public void Dispose() => list.Dispose();

    private QuestObjective Objective(int level, int count = 1)
    {
        var objective = new QuestObjective(QuestObjectiveType.ClearDungeonFloor, "Clear", count, level.ToString());
        quest.Objectives.Add(objective);
        return objective;
    }

    [Fact]
    public void FloorsExplored1321_RoomVictoriesAndDepthUpdatesDoNotCount()
    {
        var stats = hero.Statistics;
        stats.TotalDungeonFloorsCovered = 3;
        void Clear(int level)
        {
            boss.IsCleared = guard.IsCleared = false;
            dungeon.RecordRoomVictory(hero, floor, level, guard, 1);
            Assert.Equal(3, stats.TotalDungeonFloorsCovered);
            dungeon.RecordRoomVictory(hero, floor, level, boss, 1);
            Assert.Equal(3, stats.TotalDungeonFloorsCovered);
        }

        Clear(16);
        stats.RecordDungeonLevel(21);
        Clear(21);
        Clear(21);
        Clear(18);
        stats.RecordDungeonLevel(26);
        Assert.Equal(26, stats.DeepestDungeonLevel);
        Assert.Equal(3, stats.TotalDungeonFloorsCovered);
    }

    [Theory]
    [InlineData("en", "Floors Explored:")]
    [InlineData("es", "Pisos Explorados:")]
    [InlineData("fr", "Étages explorés :")]
    [InlineData("hu", "Felfedezett szintek:")]
    [InlineData("it", "Piani Esplorati:")]
    [InlineData("zh", "探索层数：")]
    public void FloorsExplored1321_StatisticsLabel(string lang, string label) =>
        Assert.Equal(label, Loc.GetIn(lang, "main_street.stat_floors_explored"));

    [Theory]
    [InlineData(16, false)]
    [InlineData(23, true)]
    public void LastRequiredFight_ChecksTheRightFloorOnceWithoutPayingABonus(int level, bool bossLast)
    {
        var state = new DungeonFloorState { FloorLevel = level };
        hero.DungeonFloorStates[level] = state;
        var single = Objective(level);
        var next = Objective(level + 1);
        var counted = Objective(level, 5);
        long gold = hero.Gold, xp = hero.Experience;
        dungeon.RecordRoomVictory(hero, floor, level, bossLast ? guard : boss, 2);
        single.IsComplete.Should().BeFalse();
        dungeon.RecordRoomVictory(hero, floor, level, bossLast ? boss : guard, 1);
        single.IsComplete.Should().BeTrue();
        next.IsComplete.Should().BeFalse();
        counted.CurrentProgress.Should().Be(0);
        floor.MonstersKilled.Should().Be(3);
        floor.BossDefeated.Should().BeTrue();
        state.BossDefeated.Should().BeTrue();
        state.CompletionBonusAwarded.Should().BeFalse();
        state.EverCleared.Should().BeFalse();
        hero.Gold.Should().Be(gold);
        hero.Experience.Should().Be(xp);

        QuestSystem.OnDungeonFloorCleared(hero, level);
        single.CurrentProgress.Should().Be(1);
        counted.CurrentProgress.Should().Be(1);
        next.IsComplete.Should().BeFalse();
    }

    [Theory]
    [InlineData(15)]
    [InlineData(25)]
    [InlineData(40)]
    [InlineData(50)]
    [InlineData(99)]
    public void SpecialFloor_DoesNotGrantEarlyCredit(int level)
    {
        var single = Objective(level);
        boss.IsCleared = true;
        dungeon.RecordRoomVictory(hero, floor, level, guard, 1);
        single.IsComplete.Should().BeFalse();
    }
}
