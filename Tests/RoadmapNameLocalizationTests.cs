using System.Linq;
using FluentAssertions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public class RoadmapNameLocalizationTests
{
    [Fact]
    public void AbilityUnlocksUseTheLocalizedAbilityName()
    {
        var previous = GameConfig.Language;
        GameConfig.Language = "zh";
        try
        {
            var hero = new Character { Class = CharacterClass.Warrior, Level = 1 };
            var localized = ClassAbilitySystem.GetClassAbilities(CharacterClass.Warrior)
                .Where(a => Loc.Has($"ability.{a.Id}.name"))
                .Select(a => a.DisplayName)
                .ToHashSet();
            var unlockNames = ProgressionRoadmap.GetAllUnlocks(hero)
                .Where(u => !u.IsSpell)
                .Select(u => u.Name);
            unlockNames.Should().OnlyContain(name => localized.Contains(name));
        }
        finally
        {
            GameConfig.Language = previous;
        }
    }
}
