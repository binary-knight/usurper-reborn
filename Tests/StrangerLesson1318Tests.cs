using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class Narrative1318Tests
{
    private async Task<string> StrangerOnFloor61(string lang, string answer, bool reader)
    {
        using var quests = new QuestListScope();
        GameConfig.Language = lang;
        player.Level = 60;
        player.ScreenReaderMode = reader;
        StoryProgressionSystem.Instance.SetStoryFlag("dungeon_floor_61_visited", true);
        object[] args = { player, null! };
        string text = await Visit(term =>
        {
            args[1] = term;
            var place = new DungeonLocation();
            typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(place, 61);
            return place;
        }, "CheckFloorStoryEvents", new[] { answer, "" }, args);
        Fits(text);
        return Flat(text).Replace(" ", "");
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("hu", true)]
    [InlineData("es", false)]
    [InlineData("fr", true)]
    [InlineData("it", false)]
    [InlineData("zh", true)]
    public async Task LastLesson_LocalizesTheWholeSceneAndWaitsForAnIntroduction(string lang, bool reader)
    {
        var stranger = StrangerEncounterSystem.Instance;
        stranger.Deserialize(new StrangerEncounterData { EncountersHad = 3, Receptivity = 4 });
        var text = await StrangerOnFloor61(lang, "1", reader);
        string Line(string key) => Loc.Get(key).Replace(" ", "");
        const string k = "stranger.scripted.PreFloor70.";
        foreach (string suffix in new[] { "title", "intro.1", "dialogue.2", "response.2.text", "response.1.reply.1", "closing.2" })
            Assert.Contains(Line(k + suffix), text);
        Assert.Contains(Line("stranger.disguise.ShadowInMirror.desc"), text);
        Assert.Contains((reader ? "1." : "[1]") + Line("stranger.lesson_unintroduced"), text);
        Assert.DoesNotContain(Line(k + "response.1.text"), text);
        Assert.Equal(4, stranger.EncountersHad);
        Assert.Equal(19, stranger.Receptivity);
        Assert.Equal(StrangerResponseType.Accepted, stranger.ResponseHistory[4]);
        Assert.Contains(ScriptedEncounterType.PreFloor70, stranger.CompletedScriptedEncounters);
        Assert.DoesNotContain(ScriptedEncounterType.PreFloor70, stranger.PendingScriptedEncounters);
        Assert.False(stranger.PlayerKnowsTruth);
        Assert.Empty(await StrangerOnFloor61(lang, "", reader));
        Assert.Equal(4, stranger.EncountersHad);
    }

    [Fact]
    public async Task LastLesson_AKnownNameDoesNotNeedTheOldResponseLog()
    {
        var stranger = StrangerEncounterSystem.Instance;
        stranger.Deserialize(new StrangerEncounterData { EncountersHad = 5, PlayerKnowsTruth = true });
        var text = await StrangerOnFloor61("en", "3", false);
        Assert.Contains(Loc.Get("stranger.scripted.PreFloor70.response.1.text").Replace(" ", ""), text);
        Assert.DoesNotContain(Loc.Get("stranger.lesson_unintroduced").Replace(" ", ""), text);
        Assert.Equal(StrangerResponseType.Challenged, stranger.ResponseHistory[6]);
    }

    [Theory]
    [InlineData("hu", "4", false)]
    [InlineData("en", "2", true)]
    public async Task Revelation_TheNameWasSpokenEvenWhenThePlayerObjected(string lang, string reply, bool accepted)
    {
        var stranger = StrangerEncounterSystem.Instance;
        stranger.Deserialize(new StrangerEncounterData { EncountersHad = 5, Receptivity = 2 });
        stranger.QueueScriptedEncounter(ScriptedEncounterType.TheRevelation);
        string opening = await StrangerOnFloor61(lang, reply, false);
        string Line(string key) => Loc.Get(key).Replace(" ", "");
        Assert.Contains(Line("stranger.scripted.TheRevelation.dialogue.3"), opening);
        Assert.Contains(Line($"stranger.scripted.TheRevelation.response.{reply}.reply.2"), opening);
        Assert.Equal(accepted, stranger.PlayerKnowsTruth);
        Assert.Contains(ScriptedEncounterType.TheRevelation, stranger.CompletedScriptedEncounters);
        stranger.Deserialize(stranger.Serialize());
        var lesson = await StrangerOnFloor61(lang, "2", true);
        Assert.Contains(Line("stranger.scripted.PreFloor70.response.1.text"), lesson);
        Assert.DoesNotContain(Line("stranger.lesson_unintroduced"), lesson);
        Assert.Equal(StrangerResponseType.Reflective, stranger.ResponseHistory[7]);
        Assert.Equal(accepted, stranger.PlayerKnowsTruth);
    }

    [Fact]
    public async Task StrangerChoice_LongResponsesFitWithTheirKeysAndStillSelectTheReply()
    {
        GameConfig.Language = "hu";
        player.ScreenReaderMode = false;
        var scene = StrangerEncounterSystem.ScriptedEncounters[ScriptedEncounterType.AfterFirstOldGod];
        string screen = await Visit(_ => new DungeonLocation(), "DisplayScriptedStrangerEncounter",
            new[] { "3", "" }, scene);
        Fits(screen);
        string key = "stranger.scripted.AfterFirstOldGod.response.3.";
        Assert.Contains("[3] " + Loc.Get(key + "text"), Flat(screen));
        Assert.Contains(Loc.Get(key + "reply.1"), Flat(screen));
    }
}
