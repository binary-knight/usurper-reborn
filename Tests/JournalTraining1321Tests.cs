using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using Rank = TrainingSystem.ProficiencyLevel;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class JournalTraining1321Tests : IDisposable
{
    private readonly string oldLanguage = GameConfig.Language;
    public JournalTraining1321Tests() => GameConfig.Language = "en";
    public void Dispose() => GameConfig.Language = oldLanguage;

    [Theory]
    [InlineData(0, Rank.Poor, false)]
    [InlineData(1, Rank.Poor, true)]
    [InlineData(1, Rank.Average, false)]
    [InlineData(2, Rank.Average, true)]
    [InlineData(2, Rank.Skilled, false)]
    [InlineData(3, Rank.Skilled, true)]
    [InlineData(999, Rank.Legendary, false)]
    public void Training1321_UseAnAffordableStepFromTheRealMenu(int points, Rank cheapest, bool canTrain)
    {
        using var quests = new QuestListScope();
        var hero = new Character
        {
            Name2 = "Student", Class = CharacterClass.Warrior, Level = 37, AutoLevelUp = true,
            HP = 1200, MaxHP = 1200, TrainingPoints = points
        };
        var skills = TrainingSystem.GetTrainableSkills(hero);
        Assert.True(skills.Count > 1);
        foreach (var (id, _) in skills) TrainingSystem.SetSkillProficiency(hero, id, Rank.Legendary);
        TrainingSystem.SetSkillProficiency(hero, skills.Last().skillId, cheapest);
        TrainingSystem.SetSkillProficiency(hero, "outside_menu", Rank.Poor);

        var suggestion = JournalSystem.GetNextStep(hero);
        Assert.Equal(canTrain, suggestion.LocKey.StartsWith("journal.next_training", StringComparison.Ordinal));
        var claims = JournalSystem.BuildClaimLines(hero).Select(l => l.Text).ToArray();
        if (points == 0)
            Assert.DoesNotContain(claims, t => t.Contains("training point"));
        else
        {
            string claim = Assert.Single(claims, t => t.Contains("training point"));
            Assert.Equal(canTrain, claim.Contains("[V]"));
            Assert.Contains($"{points} unspent training point", claim);
            Assert.Equal(points > 1, claim.Contains("training points"));
        }
        Assert.Equal(points, hero.TrainingPoints);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Training1321_OnePointCanFundAStepInEitherStreetLayout(bool districts)
    {
        using var quests = new QuestListScope();
        var hero = new Character
        {
            Name2 = "Student", Level = 30, TrainingPoints = 1, HP = 200, MaxHP = 200,
            Class = CharacterClass.Warrior, DistrictsMainStreet = districts
        };
        TrainingSystem.SetSkillProficiency(hero, "basic_attack", Rank.Poor);
        string tip = JournalSystem.GetNextStep(hero).Text(hero);
        string entry = Assert.Single(JournalSystem.BuildClaimLines(hero), l => l.Text.Contains("training point")).Text;
        foreach (var line in new[] { tip, entry })
        {
            Assert.Contains("1 unspent training point", line);
            Assert.DoesNotContain("1 unspent training points", line);
            Assert.Contains("[V]", line);
            Assert.Equal(districts, line.Contains("[G]"));
        }
    }
}
