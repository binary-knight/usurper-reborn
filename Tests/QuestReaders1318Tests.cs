using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class QuestReaders1318Tests
{
    [Fact]
    public async Task ConcurrentVisit_ASeparateLoginCannotInterruptTheVictoryOrItsSave()
    {
        using var isolated = new QuestListScope();
        var hero = new Character { Name2 = "Explorer" };
        var goal = new QuestObjective(QuestObjectiveType.ClearDungeonFloor, "Clear", 1, "23");
        var task = new Quest { Title = "Explorer contract", Occupier = hero.Name2, QuestTarget = QuestTarget.ClearFloor };
        task.Objectives.Add(goal);
        QuestSystem.AddQuestToDatabase(task);
        for (int i = 0; i < 90; i++)
            QuestSystem.AddQuestToDatabase(new Quest { Occupier = "Other" });

        // Even when no exception is thrown, a save must never see a visitor
        // with an empty list or only some of the contracts being restored.
        var joining = Enumerable.Range(1, 8).Select(i => new QuestData
            { Id = "visit-" + i, Occupier = "Visitor", Title = "Visitor contract" }).ToList();
        QuestSystem.MergePlayerQuests("Visitor", joining);
        using var start = new Barrier(2);
        Task Together(Action action) => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            for (int n = 0; n < 1000; n++) action();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await Task.WhenAll(Together(() => QuestSystem.MergePlayerQuests("Visitor", joining)), Together(() =>
        {
            QuestSystem.OnLastMonsterRoomWon(hero, 23);
            Assert.Same(task, Assert.Single(QuestSystem.GetPlayerQuests(hero.Name2)));
            Assert.Equal(joining.Count, QuestSystem.GetPlayerQuests("Visitor").Count);
            Assert.Contains(task, QuestSystem.GetAllQuests());
            Assert.Contains(task, QuestSystem.GetAllQuests(includeCompleted: true));
        }));
        Assert.Equal(1, goal.CurrentProgress);
        Assert.Equal(joining.Select(q => q.Id), QuestSystem.GetPlayerQuests("Visitor").Select(q => q.Id));
    }
}
