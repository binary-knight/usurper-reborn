using System;
using System.Linq;
using FluentAssertions;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the language is one static field for the whole test process, and some tests switch it for a moment. A class
/// that looks for English words in what the game writes must not run beside them, so it carries the collection they all
/// share. The classes here are the ones that fail when the process starts in another language; that they once ran
/// beside such a test cannot be shown by a run, only that the collection now stands on them.
/// </summary>
public class EnglishReaders1324Tests
{
    [Theory]
    [InlineData(typeof(AlignmentSystemTests))]
    [InlineData(typeof(DeathSpell136Tests))]
    [InlineData(typeof(MonsterTests))]
    [InlineData(typeof(MonsterGeneratorTests))]
    public void AClassThatReadsEnglishText_RunsInTheSharedCollection(Type tests) =>
        tests.GetCustomAttributesData().Where(a => a.AttributeType == typeof(CollectionAttribute))
            .Select(a => a.ConstructorArguments[0].Value).Should().Equal("SharedGameSingletons");
}
