using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class RoyalFloor1318Tests : IDisposable
{
    private readonly QuestListScope list = new();
    private readonly Character hero = Town1310Tests.Hero(18);

    private static readonly FieldInfo StoryField = typeof(StoryProgressionSystem).GetField("_fallbackInstance",
        BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? previous = StoryField.GetValue(null);
    private readonly StoryProgressionSystem story = new();

    public RoyalFloor1318Tests()
    {
        hero.Name2 = "RoyalHero";
        StoryField.SetValue(null, story);
    }

    public void Dispose()
    {
        StoryField.SetValue(null, previous);
        list.Dispose();
    }

    private Quest NewRoyal(int level)
    {
        hero.Level = level;
        int difficulty = Math.Min(4, 1 + level / 15);
        return QuestSystem.CreateRoyalAudienceQuest(hero, "Queen", difficulty, 1, 1, CastleLocation.RoyalQuestTypes[2]);
    }

    private void ResolveGods()
    {
        foreach (var god in story.OldGodStates.Values) god.Status = GodStatus.Defeated;
    }

    private void CheckFloor(Quest quest, int floor)
    {
        var objective = Assert.Single(quest.Objectives);
        Assert.Equal(1, objective.RequiredProgress);
        Assert.Equal(floor.ToString(), objective.TargetId);
        Assert.Equal($"Floor {floor}", objective.TargetName);
        string title = Loc.Get("quest.royal_commission", Loc.Get("quest.title.clear_floor", floor));
        string instructions = Loc.Get("quest.objective.clear_monsters", floor);
        Assert.Equal(title, quest.GetDisplayTitle());
        Assert.Equal(instructions, objective.GetDisplayDescription());
        var journal = JournalSystem.BuildInProgressLines(hero);
        Assert.Contains(journal, line => line.Text.Contains(title));
        Assert.Contains(journal, line => line.Text.Contains(instructions));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryLevel_OffersAnAccessibleFloorWithoutAGodOrSeal(bool resolved)
    {
        if (resolved) ResolveGods();
        int[] excluded = { 15, 25, 30, 40, 45, 55, 60, 70, 80, 85, 95, 99, 100 };
        for (int level = 1; level <= 100; level++)
        {
            using var scope = new QuestListScope();
            var quest = NewRoyal(level);
            int difficulty = Math.Min(4, 1 + level / 15);
            int expected = Math.Min(Math.Min(level + 10, resolved ? 100 : 25), level - 5 + 5 * difficulty);
            while (excluded.Contains(expected)) expected--;
            CheckFloor(quest, expected);
            Assert.InRange(expected, 1, QuestSystem.ReachableFloor(hero));
        }
    }

    [Fact]
    public void PermanentFlagsAndSeals_AreSkippedEvenWhenAdjacentToTheGod()
    {
        ResolveGods();
        hero.DungeonFloorStates[98] = new DungeonFloorState { FloorLevel = 98, IsPermanentlyClear = true };
        hero.ClearedSpecialFloors.Add(97);
        hero.DungeonFloorStates[96] = new DungeonFloorState { FloorLevel = 96, EverCleared = true };
        CheckFloor(NewRoyal(100), 96);
    }

    [Theory]
    [InlineData(false, 50)]
    [InlineData(true, 49)]
    public void ASecretBossFloor_IsEligibleUntilPermanentlyCleared(bool cleared, int expected)
    {
        ResolveGods();
        if (cleared) hero.ClearedSpecialFloors.Add(50);
        CheckFloor(NewRoyal(40), expected);
    }

    [Fact]
    public void LegacyTravelUnlock_StopsBelowTheNextUnresolvedGod()
    {
        hero.ClearedSpecialFloors.Add(25);
        CheckFloor(NewRoyal(75), 39);
    }

    [Theory]
    [InlineData(18, 2, 23)]
    [InlineData(18, 4, 24)]
    [InlineData(98, 4, 24)]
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

    [Fact]
    public void NoEligibleFloor_DoesNotRegisterAnImpossibleOffer()
    {
        hero.Level = 1;
        hero.DungeonFloorStates[1] = new DungeonFloorState { IsPermanentlyClear = true };
        var offer = QuestSystem.BuildRoyalAudienceOffer(hero, "Queen", 1, CastleLocation.RoyalQuestTypes[2]);
        Assert.Equal("2", Assert.Single(offer!.Objectives).TargetId);
        for (int floor = 2; floor <= 11; floor++)
            hero.DungeonFloorStates[floor] = new DungeonFloorState { IsPermanentlyClear = true };
        Assert.Null(QuestSystem.BuildRoyalAudienceOffer(hero, "Queen", 1, CastleLocation.RoyalQuestTypes[2]));
        Assert.Empty(QuestSystem.GetPlayerQuests(hero.Name2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedCommission_OnlyAnInvalidTargetChangesAndOnlyForItsOwner(bool blocked)
    {
        hero.Level = 35;
        var quest = Restore("online", 0, requested: 45);
        var stranger = Town1310Tests.Hero(1);
        QuestSystem.ResolveRoyalClearFloors(stranger);
        Assert.Empty(quest.Objectives.Single().TargetId);
        QuestSystem.ResolveRoyalClearFloors(hero);
        CheckFloor(quest, 24);

        var serialize = typeof(SaveSystem).GetMethod("SerializeQuestList", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var saved = (List<QuestData>)serialize.Invoke(SaveSystem.Instance, new object[] { new List<Quest> { quest } })!;
        Assert.Equal(quest.GetDisplayTitle(), saved.Single().Title);
        Assert.Equal("24", saved.Single().Objectives.Single().TargetId);
        var data = JsonSerializer.Deserialize<List<QuestData>>(JsonSerializer.Serialize(saved))!;
        QuestSystem.MergePlayerQuests(hero.Name2, data);
        ResolveGods();
        if (blocked) hero.DungeonFloorStates[24] = new DungeonFloorState { IsPermanentlyClear = true };
        QuestSystem.ResolveRoyalClearFloors(hero);
        var reloaded = Assert.Single(QuestSystem.GetPlayerQuests(hero.Name2));
        var before = GameConfig.Language;
        try
        {
            foreach (var lang in new[] { "en", "es", "fr", "hu", "it", "zh" })
            {
                GameConfig.Language = lang;
                CheckFloor(reloaded, blocked ? 23 : 24);
                if (lang is "en" or "hu")
                    Assert.All(JournalSystem.BuildInProgressLines(hero), row => Assert.True(row.Text.Length <= 79, row.Text));
            }
        }
        finally { GameConfig.Language = before; }
    }

    private Quest Restore(string path, int progress, bool royal = true, int requested = 23)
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
                    TargetId = "", TargetName = $"Floor {requested}", RequiredProgress = requested, CurrentProgress = progress,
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
        var quest = Restore(path, 0);
        Assert.Empty(quest.Objectives.Single().TargetId);
        QuestSystem.ResolveRoyalClearFloors(hero);
        var target = quest.Objectives.Single();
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
    [InlineData(25, false, 24)]
    [InlineData(45, false, 24)]
    [InlineData(45, true, 44)]
    [InlineData(65, true, 44)]
    public void LegacyTarget_UsesTheLoadedStoryAndKeepsOneNamedFloor(int requested, bool resolved, int expected)
    {
        hero.Level = 35;
        var quest = Restore("online", 0, requested: requested);
        Assert.Empty(quest.Objectives.Single().TargetId);
        if (resolved) ResolveGods();
        QuestSystem.ResolveRoyalClearFloors(hero);
        CheckFloor(quest, expected);
        Assert.Equal("objective-test", quest.Objectives.Single().Id);
        Assert.Equal(107, quest.Objectives.Single().BonusReward);
        QuestSystem.OnDungeonFloorCleared(hero, expected - 1);
        Assert.False(quest.AreAllObjectivesComplete());
        QuestSystem.OnDungeonFloorCleared(hero, expected);
        Assert.True(quest.AreAllObjectivesComplete());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(22)]
    [InlineData(23)]
    public void ExistingTally_KeepsAllProgressAndExplainsTheOriginalTerms(int progress)
    {
        var quest = Restore("online", progress);
        QuestSystem.ResolveRoyalClearFloors(hero);
        var target = quest.Objectives.Single();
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
        var quest = Restore(path, 0, false);
        QuestSystem.ResolveRoyalClearFloors(hero);
        var target = quest.Objectives.Single();
        target.TargetFloor.Should().Be(27);
        target.BonusReward.Should().Be(107);
        target.RequiredProgress.Should().Be(23);
        target.DescriptionKey.Should().BeEmpty();
        target.TargetId.Should().BeEmpty();
    }
}
