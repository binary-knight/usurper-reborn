using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class CavernMemory1318Tests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private async Task<string> Visit(object target, string method, string choice, params object[] args)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { choice, "", "" }), output);
        if (target is BaseLocation)
        {
            typeof(BaseLocation).GetField("terminal", Hidden)!.SetValue(target, term);
            typeof(BaseLocation).GetField("currentPlayer", Hidden)!.SetValue(target, hero);
        }
        else args = new object[] { term, hero };
        await (Task)target.GetType().GetMethod(method, Hidden)!.Invoke(target, args)!;
        term.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
    }

    private sealed class Flashback(int index) : Random
    {
        public override int Next(int maxValue) => maxValue == 5 ? index : 0;
    }

    [Theory]
    [InlineData(23, 2, true)]
    [InlineData(10, 2, false)]
    [InlineData(23, 1, false)]
    public async Task Garden_OnlyTheRecentSoundReturnsAtWaking(int level, int index, bool expected)
    {
        hero.Level = level;
        session.Grief.BeginGrief(CompanionId.Aldric, "Aldric", DeathType.Combat);
        string? memory = session.Grief.GetPostCombatFlashback(new Flashback(index));
        Assert.Equal(Loc.Get($"grief.flashback_denial_{index}", "Aldric"), memory);
        string text = await Visit(session.Amnesia, "PlayDreamSequence", "");
        string drop = Loc.Get("grief.garden_drop");
        Assert.Equal(expected, text.Contains(drop));
        if (expected) Assert.True(text.IndexOf(drop, StringComparison.Ordinal) >
            text.IndexOf(Loc.Get("amnesia.dream_wake"), StringComparison.Ordinal));
        Assert.False(session.Grief.TakeWaterMemory());
    }

    [Theory]
    [InlineData(true, StrangerResponseType.Accepted, true)]
    [InlineData(true, StrangerResponseType.Engaged, false)]
    [InlineData(false, StrangerResponseType.Accepted, false)]
    public async Task Therapy_TheStoryMayStayWhileMentalRecovers(bool grieving, StrangerResponseType reply, bool expected)
    {
        hero.Gold = 50000;
        hero.Mental = 79;
        if (grieving) session.Grief.BeginGrief(CompanionId.Aldric, "Aldric", DeathType.Combat);
        var grief = session.Grief.CurrentStage;
        session.StrangerEncounters.RecordEncounterWithResponse(
            new StrangerEncounter { ContextualDialogueId = "ctx_mid_companion_grief", Disguise = StrangerDisguise.WoundedKnight },
            reply, 15);
        var healer = new HealerLocation();
        await Visit(healer, "TalkTherapy", "N");
        Assert.Equal(50000, hero.Gold);
        Assert.Equal(79, hero.Mental);
        string text = await Visit(healer, "TalkTherapy", "Y");
        Assert.Equal(expected, text.Contains(Loc.Get("healer.therapy_memory", "Jadu")));
        Assert.Equal(!expected, text.Contains(Loc.Get("healer.therapy_session", "Jadu")));
        Assert.True(hero.Gold < 50000);
        Assert.Equal(100, hero.Mental);
        Assert.Equal(grief, session.Grief.CurrentStage);
        hero.Mental = 90;
        Assert.Contains(Loc.Get("healer.therapy_session", "Jadu"), await Visit(healer, "TalkTherapy", "Y"));
    }

    [Theory]
    [InlineData("Cadence", "hymn.2", "M", true)]
    [InlineData("Cadence", "hymn.2", "", false)]
    [InlineData("Melodia", "hymn.2", "M", false)]
    [InlineData("Cadence", "iron.0", "M", false)]
    public async Task Cadence_OnlyAnswersForHerOwnMountainSong(string singer, string key, string choice, bool expected)
    {
        hero.Gold = 77;
        hero.SongBuffCombats = 5;
        string text = await Visit(new MusicShopLocation(), "FinishPerformance", choice, "music.song." + key, singer);
        Assert.Equal(expected, text.Contains(Loc.Get("music_shop.cadence_reply")));
        Assert.Equal(singer == "Cadence" && key == "hymn.2", text.Contains(Loc.Get("music_shop.cadence_tune").Trim()));
        Assert.Equal(77, hero.Gold);
        Assert.Equal(5, hero.SongBuffCombats);
    }

    [Fact]
    public void Phoenix_LeavesTheTravelersHandsAsTheLastWord()
    {
        Assert.Contains("burning", Loc.Get("stranger.ctx_mid_phoenix.response.2.text"));
        Assert.Contains("cuff", Loc.Get("stranger.ctx_mid_phoenix.response.2.reply.1"));
        Assert.Contains("same hands", Loc.Get("stranger.ctx_mid_phoenix.response.2.reply.2"));
    }
}
