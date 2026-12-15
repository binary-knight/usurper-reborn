using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class Narrative1318Tests
{
    private NarrativeDreamData PickDream(string id)
    {
        // Make this the only unseen dream, retaining all normal requirements and rewards.
        var system = DreamSystem.Instance;
        system.ExperiencedDreams.Clear();
        system.ExperiencedDreams.UnionWith(DreamSystem.Dreams.Select(d => d.Id).Where(x => x != id));
        player.Level = 25;
        player.Chivalry = 800;
        companions.GetCompanion(CompanionId.Mira)!.IsRecruited = true;
        companions.GetCompanion(CompanionId.Vex)!.IsRecruited = true;
        var dream = system.GetDreamForRest(player, 24);
        Assert.Equal(id, dream!.Id);
        return dream;
    }

    private async Task<string> RenderDream(NarrativeDreamData dream)
    {
        var screen = await Visit(_ => new InnLocation(), "ShowRestDream", Array.Empty<string>(), dream);
        if (GameConfig.Language is "en" or "hu") Fits(screen);
        Assert.Contains(dream.Id, DreamSystem.Instance.ExperiencedDreams);
        Assert.Contains($"=== {dream.LocTitle()} ===", screen);
        foreach (string line in dream.LocContentLines())
            Assert.Contains(line.Replace(" ", ""), Flat(screen).Replace(" ", ""));
        return Flat(screen);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task TheBladeBeforeKnowsWhoHasBeenThere(string lang)
    {
        GameConfig.Language = lang;
        const string id = "dream_maelketh_before";
        var state = StoryProgressionSystem.Instance.OldGodStates[OldGodType.Maelketh];
        string first = Loc.Get("dream.dream_maelketh_before.content.3");
        string returning = Loc.Get("dream.memory_maelketh");
        Assert.True(Loc.HasIn(lang, "dream.memory_maelketh"));
        var unseen = PickDream(id);
        Assert.Equal(first, unseen.LocContentLines().Last());
        Assert.Empty(unseen.LocHintText());
        await RenderDream(unseen);
        state.HasBeenEncountered = true;
        var later = PickDream(id);
        Assert.Equal(returning, later.LocContentLines().Last());
        Assert.Equal(first, unseen.LocContentLines().Last());
        Assert.DoesNotContain(first, await RenderDream(later));
        state.HasBeenEncountered = false;
        state.Status = GodStatus.Saved;
        Assert.Equal(returning, PickDream(id).LocContentLines().Last());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task TheRoadAndTheBandageUseOnlyObservedEvents(string lang)
    {
        GameConfig.Language = lang;
        var story = StoryProgressionSystem.Instance;
        foreach (var (id, flag, key) in new[]
        {
            ("dream_old_road", "mural_traced_wheel", "dream.memory_wheel"),
            ("dream_with_mira", "cav_fish_bite", "dream.memory_bite")
        })
        {
            var before = PickDream(id);
            string memory = Loc.Get(key);
            Assert.DoesNotContain(memory, before.LocContentLines());
            if (id == "dream_old_road")
                Assert.Contains("(" + before.LocHintText() + ")", await RenderDream(before));
            else Assert.Empty(before.LocHintText());
            story.SetStoryFlag(flag, true);
            var after = PickDream(id);
            Assert.Empty(after.LocHintText());
            Assert.Contains(memory, await RenderDream(after));
            if (id == "dream_with_mira")
            {
                Assert.Equal(memory, after.LocContentLines()[1]);
                Assert.Equal(before.LocContentLines(), after.LocContentLines().Where(l => l != memory));
                string conversation = Flat(await Visit(_ => new InnLocation(), "TalkToRecruitedCompanion",
                    new[] { "D", "" }, companions.GetCompanion(CompanionId.Mira)!));
                Assert.Contains(Loc.Get("inn.memory_mira_question"), conversation);
            }
            else Assert.Equal(memory, after.LocContentLines().Last());
            story.SetStoryFlag(flag, false);
            Assert.Equal(before.LocContentLines(), PickDream(id).LocContentLines());
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task TheLightDoesNotNameTheChoiceAndVexGetsTheLastWord(string lang)
    {
        GameConfig.Language = lang;
        var light = PickDream("dream_high_chivalry");
        Assert.Empty(light.LocHintText());
        Assert.Equal(1, light.AwakeningGain);
        if (lang == "en")
            Assert.Equal("'You chose well,' it says.", light.LocContentLines()[2]);
        await RenderDream(light);
        var vex = PickDream("dream_with_vex");
        Assert.Empty(vex.LocHintText());
        Assert.Equal(Loc.Get("dream.dream_with_vex.content.3"), vex.LocContentLines().Last());
        await RenderDream(vex);
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("hu", true)]
    public async Task VexRemembersTheRoofOnlyThroughThePlayersQuestion(string lang, bool completed)
    {
        GameConfig.Language = lang;
        var vex = companions.GetCompanion(CompanionId.Vex)!;
        vex.IsRecruited = true;
        vex.PersonalQuestStarted = vex.PersonalQuestCompleted = completed;
        int loyalty = vex.LoyaltyLevel;
        async Task<string> Answer(string choice)
        {
            var screen = await Visit(_ => new InnLocation(), "TalkToRecruitedCompanion", new[] { "S", choice, "" }, vex);
            Fits(screen);
            Assert.Equal(completed, vex.PersonalQuestStarted);
            Assert.Equal(completed, vex.PersonalQuestCompleted);
            Assert.Equal(loyalty, vex.LoyaltyLevel);
            return Flat(screen);
        }
        string unseen = await Answer("2");
        Assert.Contains(Loc.Get("inn.memory_vex_roof"), unseen);
        Assert.DoesNotContain(Loc.Get("inn.memory_vex_edge"), unseen);
        Assert.DoesNotContain(Loc.Get("inn.memory_vex_already"), unseen);
        Assert.Contains(Loc.Get("inn.memory_vex_ladder"), await Answer("0"));
        DreamSystem.Instance.ExperienceDream("dream_with_vex");
        string remembered = await Answer("2");
        Assert.Contains(Loc.Get("inn.memory_vex_edge"), remembered);
        Assert.Contains(Loc.Get("inn.memory_vex_already"), remembered);
        Assert.Contains(Loc.Get("inn.memory_vex_seat"), await Answer("1"));
    }
}
