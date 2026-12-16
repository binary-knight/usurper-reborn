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
        DungeonLocation.RecordRoomVictory(hero, floor, level, bossLast ? guard : boss, 2);
        single.IsComplete.Should().BeFalse();
        DungeonLocation.RecordRoomVictory(hero, floor, level, bossLast ? boss : guard, 1);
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
        DungeonLocation.RecordRoomVictory(hero, floor, level, guard, 1);
        single.IsComplete.Should().BeFalse();
    }
}
