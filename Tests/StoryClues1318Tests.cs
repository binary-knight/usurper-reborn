using System;
using System.IO;
using System.Reflection;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class StoryClues1318Tests
{
    [Theory]
    [InlineData("en", "Temple", "stones")]
    [InlineData("es", "Templo", "piedras")]
    [InlineData("fr", "Temple", "pierres")]
    [InlineData("hu", "templom", "köveket")]
    [InlineData("it", "Tempio", "pietre")]
    [InlineData("zh", "神殿", "古石")]
    public void Key_TheStrangerPointsToTheAncientStonesWithoutPromisingAnUnlock(string lang, string temple, string stones)
    {
        string key = DialogueSystem.NodeTextKey("mysterious_stranger_intro", "stranger_gift");
        string speech = Loc.GetIn(lang, key);
        Assert.Contains("{PlayerName}", speech);
        string clue = Assert.Single(speech.Split('\n'), line => line.Contains(temple));
        Assert.Contains(stones, clue);
        Assert.True(UIHelper.VisibleLength(clue) <= 79);
        if (lang == "en") Assert.DoesNotContain("deepest dungeon", speech);
    }

    private sealed class Miss : Random
    {
        public override int Next(int maxValue) => maxValue - 1;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Chest_AnUnsuccessfulSearchDoesNotCertifySafetyOrRevealAMiss(string lang)
    {
        using var language = Loc.RenderLanguage(lang);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var dungeon = new DungeonLocation();
        var term = new TerminalEmulator(Stream.Null, Stream.Null);
        typeof(BaseLocation).GetField("terminal", flags)!.SetValue(dungeon, term);
        typeof(DungeonLocation).GetField("dungeonRandom", flags)!.SetValue(dungeon, new Miss());
        var search = typeof(DungeonLocation).GetMethod("SearchChestForTraps", flags)!;
        string Inspect(int roll)
        {
            term.StartCapture();
            var result = (int)search.Invoke(dungeon, new object[] { new Character(), roll })!;
            Assert.Equal(roll, result);
            return UIHelper.StripAnsi(term.StopCapture()!);
        }
        string clean = Inspect(2);
        Assert.Equal(clean, Inspect(7));
        Assert.Equal(clean, Inspect(9));
        Assert.Contains(Loc.GetIn(lang, "dungeon.chest_search_nothing"), clean);
        Assert.DoesNotContain(Loc.GetIn(lang, "dungeon.chest_search_disarmed"), clean);
        if (lang == "en") Assert.Contains("You spot nothing suspicious.", clean);
    }
}
