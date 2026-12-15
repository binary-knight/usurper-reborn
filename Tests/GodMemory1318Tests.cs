using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class GodMemory1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly SessionContext? prior = SessionContext.Current;
    private readonly bool pacing = Pacing.Disabled;
    private readonly StoryProgressionSystem story = new();
    private readonly Character reader = new() { Name1 = "Bard", Name2 = "Bard", Level = 22, HP = 500, MaxHP = 500 };
    private readonly SessionContext session;
    private readonly MemoryStream output = new();
    private readonly TerminalEmulator terminal;

    public GodMemory1318Tests()
    {
        Pacing.Disabled = true;
        terminal = new TerminalEmulator(new LineStream(new[] { "Q", "", "" }), output);
        session = new SessionContext { Username = "bard", Player = reader, Story = story, Terminal = terminal, Language = "en" };
        SessionContext.Current = session;
        GameConfig.ScreenReaderMode = true;
    }

    public void Dispose()
    {
        session.Dispose();
        SessionContext.Current = prior;
        Pacing.Disabled = pacing;
    }

    private string Shown()
    {
        terminal.StreamWriterInternal?.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void Record_AFailedFightAppearsOnceAndTheOriginalGodStatesStayHidden(string lang)
    {
        GameConfig.Language = lang;
        BaseLocation.WriteOldGodSummary(terminal, story);
        Assert.Contains(Loc.Get("base.gods_none"), Shown());
        output.SetLength(0);
        var war = story.OldGodStates[OldGodType.Maelketh];
        war.HasBeenEncountered = true;
        BaseLocation.WriteOldGodSummary(terminal, story);
        Assert.Contains(Loc.Get("base.gods_unresolved", 1), Shown());
        Assert.DoesNotContain(Loc.Get("base.gods_none"), Shown());
        Assert.False(story.IsGodResolved(OldGodType.Maelketh));
        output.SetLength(0);
        war.Status = GodStatus.Defeated;
        BaseLocation.WriteOldGodSummary(terminal, story);
        Assert.Contains(Loc.Get("base.gods_defeated", 1), Shown());
        Assert.DoesNotContain(Loc.Get("base.gods_unresolved", 1), Shown());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void Mixed_ConsumedCountsAsDefeatedAndARescueIsNotCountedTwice(string lang)
    {
        GameConfig.Language = lang;
        foreach (var god in story.OldGodStates.Values) god.HasBeenEncountered = true;
        story.OldGodStates[OldGodType.Veloura].Status = GodStatus.Saved;
        story.OldGodStates[OldGodType.Noctura].Status = GodStatus.Allied;
        story.OldGodStates[OldGodType.Aurelion].Status = GodStatus.Awakened;
        story.OldGodStates[OldGodType.Terravok].Status = GodStatus.Consumed;
        story.OldGodStates[OldGodType.Maelketh].Status = GodStatus.Defeated;
        BaseLocation.WriteOldGodSummary(terminal, story);
        string text = Shown();
        foreach (var (key, n) in new[] { ("defeated", 2), ("allied", 1), ("saved", 1), ("awaiting", 1), ("unresolved", 2) })
            Assert.Contains(Loc.Get("base.gods_" + key, n), text);
        Assert.All(text.Split('\n'), row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
    }

    [Theory]
    [InlineData("en", GodStatus.Corrupted, false)]
    [InlineData("hu", GodStatus.Hostile, false)]
    [InlineData("fr", GodStatus.Awakened, false)]
    [InlineData("it", GodStatus.Consumed, false)]
    [InlineData("es", GodStatus.Allied, true)]
    [InlineData("zh", GodStatus.Saved, true)]
    [InlineData("en", GodStatus.Defeated, true)]
    public async Task Song_TheShopNamesOnlyAMetGodAndKeepsTheFirstListenForAResolution(string lang, GodStatus status, bool open)
    {
        GameConfig.Language = lang;
        var subject = story.OldGodStates[OldGodType.Maelketh];
        subject.HasBeenEncountered = true;
        subject.Status = status;
        var shop = new MusicShopLocation();
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(shop, terminal);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(shop, reader);
        await (Task)typeof(MusicShopLocation).GetMethod("ShowLoreSongs", Private)!.Invoke(shop, null)!;
        string view = Shown();
        Assert.Contains(Loc.Get("music_shop.lore_unlock"), view);
        Assert.Equal(6, view.Split(Loc.Get("music_shop.lore_locked")).Length - 1);
        Assert.Equal(open, view.Contains(Loc.Get("music.lore.maelketh.title")));
        Assert.Equal(!open, view.Contains(Loc.Get("music_shop.lore_none")));
        if (!open)
        {
            string key = status == GodStatus.Consumed ? "music_shop.lore_silent" : "music_shop.lore_unfinished";
            Assert.Contains(Loc.Get(key, OldGodsData.GetGodBossData(OldGodType.Maelketh).LocName()), view);
        }
        Assert.Empty(reader.HeardLoreSongs);
        Assert.Equal(status, subject.Status);
        Assert.DoesNotContain("haven't encountered", view);
        if (lang == "en")
            Assert.Contains("Defeat, save or ally", view);
        if (lang is "en" or "hu")
            Assert.All(view.Split('\n').Where(s => s.Contains("[") || s.Contains(Loc.Get("music_shop.lore_unlock"))),
                row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
    }
}
