using FluentAssertions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// A copy of the game that IsolatedGame makes reads its texts from the tables the test process holds already. With six
/// tables of its own for every copy the test run outgrows a small machine.
/// </summary>
[Collection("SharedGameSingletons")]
public class IsolatedGameTexts200Tests
{
    [Fact]
    public void ACopy_ReadsItsTextsFromTheTablesAlreadyLoaded()
    {
        var ours = RecruitPoolRuns.TextTables("");
        ours.Split(' ').Should().HaveCount(Loc.LoadedLanguages.Count).And.HaveCountGreaterThan(1, "every language is loaded");
        IsolatedGame.Run(nameof(RecruitPoolRuns.TextTables), "").Should().Be(ours, "the copy has no tables of its own");
    }
}
