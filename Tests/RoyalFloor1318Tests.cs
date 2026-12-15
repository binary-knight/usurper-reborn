using System.Reflection;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class RoyalFloor1318Tests : IDisposable
{
    private readonly FieldInfo database = typeof(QuestSystem).GetField("questDatabase",
        BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? previous;
    private readonly Character hero = Town1310Tests.Hero(18);

    public RoyalFloor1318Tests()
    {
        previous = database.GetValue(null);
        database.SetValue(null, new List<Quest>());
        hero.Name2 = "RoyalHero";
    }

    public void Dispose() => database.SetValue(null, previous);

    [Theory]
    [InlineData(18, 2, 23)]
    [InlineData(18, 4, 28)]
    [InlineData(98, 4, 100)]
    public void NewCommission_RequiresOneClearOfTheNamedFloor(int level, int difficulty, int floor)
    {
        hero.Level = level;
        var quest = QuestSystem.CreateRoyalAudienceQuest(hero, "Queen", difficulty, 1, 1, CastleLocation.RoyalQuestTypes[2]);
        var target = quest.Objectives.Single();
        target.GetDisplayDescription().Should().Be(Loc.Get("quest.objective.clear_monsters", floor));
        target.TargetId.Should().Be(floor.ToString());
        target.RequiredProgress.Should().Be(1);
        QuestSystem.OnDungeonFloorCleared(hero, floor - 1);
        target.CurrentProgress.Should().Be(0);
        QuestSystem.OnDungeonFloorCleared(hero, floor);
        quest.AreAllObjectivesComplete().Should().BeTrue();
    }

    private Quest Restore(string path, int progress, bool royal = true)
    {
        var save = new QuestData
        {
            Id = "royal-test", Occupier = hero.Name2, QuestTarget = (int)QuestTarget.ClearFloor,
            TitleKey = royal ? QuestSystem.RoyalCommissionTitleKey : "",
            Comment = royal ? CastleLocation.RoyalQuestTypes[2] : "Board", Status = QuestStatus.Active,
            StartTime = DateTime.Now, DaysToComplete = 7,
            Objectives = new()
            {
                new QuestObjectiveData
                {
                    Id = "objective-test", ObjectiveType = (int)QuestObjectiveType.ClearDungeonFloor,
                    TargetId = "", TargetName = "Floor 23", RequiredProgress = 23, CurrentProgress = progress,
                    BonusReward = 107, TargetFloor = royal ? 0 : 27,
                    Description = royal ? CastleLocation.RoyalQuestTypes[2] : "Count"
                }
            }
        };
        var all = new List<QuestData> { save };
        switch (path)
        {
            case "single": QuestSystem.RestoreFromSaveData(all); break;
            case "online": QuestSystem.MergePlayerQuests(hero.Name2, all); break;
            case "world": QuestSystem.MergeWorldQuests(all); break;
        }
        return QuestSystem.GetPlayerQuests(hero.Name2).Single();
    }

    [Theory]
    [InlineData("single")]
    [InlineData("world")]
    [InlineData("online")]
    public void UntouchedOldCommission_FixesTheTargetWhenLoading(string path)
    {
        var target = Restore(path, 0).Objectives.Single();
        target.Id.Should().Be("objective-test");
        target.BonusReward.Should().Be(107);
        target.TargetId.Should().Be("23");
        target.RequiredProgress.Should().Be(1);
        QuestSystem.OnDungeonFloorCleared(hero, 22);
        target.CurrentProgress.Should().Be(0);
        QuestSystem.OnDungeonFloorCleared(hero, 23);
        target.IsComplete.Should().BeTrue();
    }

    [Theory]
    [InlineData(3)]
    [InlineData(22)]
    [InlineData(23)]
    public void ExistingTally_KeepsAllProgressAndExplainsTheOriginalTerms(int progress)
    {
        var target = Restore("online", progress).Objectives.Single();
        target.CurrentProgress.Should().Be(progress);
        target.RequiredProgress.Should().Be(23);
        target.GetDisplayDescription().Should().Be(Loc.Get("quest.objective.counted_clears", 23));
        QuestSystem.OnDungeonFloorCleared(hero, 10);
        target.CurrentProgress.Should().Be(Math.Min(23, progress + 1));
    }

    [Theory]
    [InlineData("online")]
    [InlineData("single")]
    [InlineData("world")]
    public void OtherJobs_KeepTheirOwnObjectives(string path)
    {
        var target = Restore(path, 0, false).Objectives.Single();
        target.TargetFloor.Should().Be(27);
        target.BonusReward.Should().Be(107);
        target.RequiredProgress.Should().Be(23);
        target.DescriptionKey.Should().BeEmpty();
        target.TargetId.Should().BeEmpty();
    }
}
