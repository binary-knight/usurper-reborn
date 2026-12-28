using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: an achievement's card stands beside the event that gave it, and the first quest gives its
/// achievement to the hero who did it.</summary>
[Collection("SharedGameSingletons")]
public class Achievements1324Tests
{
    public Achievements1324Tests() => AchievementSystem.Initialize();

    /// <summary>A place's own loop up to its first prompt.</summary>
    private sealed class FirstPrompt : BaseLocation
    {
        public FirstPrompt(Character hero, TerminalEmulator term) : base(GameLocation.NoWhere, "", "")
        {
            currentPlayer = hero;
            terminal = term;
        }

        public Task Run() => LocationLoop();
        protected override bool ShouldCheckForEncounters() => false;
        protected override Task CheckNarrativeEncounters() => Task.CompletedTask;
        protected override void DisplayLocation() { }
        protected override void ShowImmersionText() { }
        protected override Task<string> GetUserChoice() => throw new IOException("first prompt");
    }

    private static Character Hero(string name = "Tester", int level = 1) => new Player
    {
        Name1 = name, Name2 = name, Class = CharacterClass.Warrior, Race = CharacterRace.Human, AI = CharacterAI.Human,
        Level = level, HP = 100, MaxHP = 100, BaseMaxHP = 100, BaseStrength = 10, BaseConstitution = 10, BaseDefence = 10,
        AutoLevelUp = true, Mental = 100,
    };

    private static async Task<string> UntilThePrompt(Character hero, string lang)
    {
        var saved = GameEngine.Instance.CurrentPlayer;
        bool pacing = Pacing.Disabled;
        using var language = Loc.RenderLanguage(lang);
        try
        {
            Pacing.Disabled = true;
            GameEngine.Instance.CurrentPlayer = (Player)hero;
            using var output = new MemoryStream();
            var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 40)), output);
            try { await new FirstPrompt(hero, term).Run(); }
            catch (IOException ex) when (ex.Message == "first prompt") { }
            term.StreamWriterInternal!.Flush();
            return FightA1324.Flat(System.Text.Encoding.UTF8.GetString(output.ToArray()));
        }
        finally { GameEngine.Instance.CurrentPlayer = saved; Pacing.Disabled = pacing; }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task ALevelsAchievement_IsShownBeforeTheNextPrompt(string lang)
    {
        var hero = Hero();
        hero.Experience = LevelMasterLocation.GetExperienceForLevel(5);
        string text = await UntilThePrompt(hero, lang);
        hero.Level.Should().BeGreaterOrEqualTo(5);
        hero.Achievements.IsUnlocked("level_5").Should().BeTrue();
        text.Should().Contain(FightA1324.Flat(Loc.GetIn(lang, "achievement.level_5.name")));
        hero.Achievements.PendingNotifications.Should().BeEmpty();
    }

    /// <summary>Without a new achievement the loop writes nothing more than before.</summary>
    [Fact]
    public async Task WithNoAchievement_NoCardIsShown()
    {
        string text = await UntilThePrompt(Hero(level: 3), "en");
        text.Should().NotContain(FightA1324.Flat(Loc.GetIn("en", "achievement.unlocked_header")));
    }

    // ---------------------------------------------------------------- quests

    private static void DoTheWolfQuest(Character hero)
    {
        QuestSystem.ClearAllQuests();
        QuestSystem.InitializeStarterQuests();
        var quest = QuestSystem.GetQuestById("STARTER_WOLF_PACK");
        // the Quest Hall hands a stand-in with the hero's name to the claim when the hero is no Player
        var claimer = hero as Player ?? new Player { Name2 = hero.Name2, Level = hero.Level };
        QuestSystem.ClaimQuest(claimer, quest).Should().Be(QuestClaimResult.CanClaim);
        for (int i = 0; i < 5; i++) QuestSystem.OnMonsterKilled(hero, "Wolf");
        for (int i = 0; i < 2; i++) QuestSystem.OnMonsterKilled(hero, "Dire Wolf");
        using var output = new MemoryStream();
        QuestSystem.CompleteQuest(hero, "STARTER_WOLF_PACK", new TerminalEmulator(new MemoryStream(), output))
            .Should().Be(QuestCompletionResult.Success);
    }

    private static void WithStatisticsOf(Character? loaded, Action body)
    {
        var saved = StatisticsManager.Current;
        try
        {
            StatisticsManager.Current = loaded?.Statistics!;
            body();
        }
        finally { StatisticsManager.Current = saved; QuestSystem.ClearAllQuests(); }
    }

    /// <summary>A hero just made is a plain Character until the next load.</summary>
    [Fact]
    public void TheFirstQuestOfANewHero_GivesQuestStarter()
    {
        var hero = new Character { Name1 = "Newborn", Name2 = "Newborn", Level = 5, HP = 100, MaxHP = 100 };
        WithStatisticsOf(null, () => DoTheWolfQuest(hero));
        hero.Statistics.QuestsCompleted.Should().Be(1);
        hero.Achievements.IsUnlocked("quest_starter").Should().BeTrue();
    }

    /// <summary>The count goes to the hero who did the quest, not to the one loaded last.</summary>
    [Fact]
    public void AQuest_IsCountedForItsOwnHero()
    {
        var hero = Hero("First", 5);
        var loadedLast = Hero("Second", 5);
        WithStatisticsOf(loadedLast, () => DoTheWolfQuest(hero));
        hero.Statistics.QuestsCompleted.Should().Be(1);
        loadedLast.Statistics.QuestsCompleted.Should().Be(0);
        loadedLast.Achievements.IsUnlocked("quest_starter").Should().BeFalse();
    }

    [Fact]
    public void ALoadedHero_GetsItAsBefore_AndNoQuestGivesNothing()
    {
        var hero = Hero(level: 5);
        hero.Achievements.IsUnlocked("quest_starter").Should().BeFalse();
        WithStatisticsOf(hero, () => DoTheWolfQuest(hero));
        hero.Achievements.IsUnlocked("quest_starter").Should().BeTrue();
        hero.Statistics.QuestsCompleted.Should().Be(1);
    }
}
