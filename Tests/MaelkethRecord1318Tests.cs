using System;
using System.IO;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(false, false, "2", true)]
    [InlineData(false, true, "2", true)]
    [InlineData(true, false, "2", true)]
    [InlineData(true, true, "2", true)]
    [InlineData(true, true, "1", true)]
    [InlineData(true, true, "3", true)]
    [InlineData(true, true, "4", true)]
    [InlineData(true, true, "4", false)]
    [InlineData(true, true, "0", true)]
    public async Task MaelkethRecord_OnlyTheReaderWhoDreamedCanAsk(bool record, bool dream, string choice, bool followers)
    {
        lead.Context!.InitializeSystems();
        actor.IsGroupFollower = observer.IsGroupFollower = followers;
        var story = lead.Context.Story;
        if (record) story.SetStoryFlag("maelketh_read_record", true);
        if (dream) lead.Context.Dreams.ExperienceDream("dream_maelketh_before");
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { choice, "1" }), output);
        var answer = await DialogueSystem.Instance.StartDialogue(result.Player, "maelketh_encounter", terminal);
        terminal.StreamWriterInternal!.Flush();
        string seen = Plain(output);
        const string tree = "dialogue.maelketh_encounter.";
        Assert.Equal(record && dream, seen.Contains(Loc.Get(tree + "maelketh_intro.choice_4")));
        Assert.Equal(choice == "4", seen.Contains(Loc.Get(tree + "maelketh_names.choice_1")));
        bool peace = choice is "2" or "4";
        string rejection = Loc.Get(tree + "maelketh_peace.text").Split('\n')[0];
        Assert.Equal(peace, seen.Contains(rejection));
        Assert.Equal(choice != "0", answer.Completed);
        Assert.Equal(choice != "0", story.HasStoryFlag("maelketh_combat_start"));
        Assert.Equal(choice == "3", story.HasStoryFlag("maelketh_teaching"));
        const string key = "old_god.maelketh_glance";
        bool shared = record && peace && followers;
        int glance = seen.IndexOf(Loc.Get(key), StringComparison.Ordinal);
        Assert.Equal(shared, glance >= 0);
        if (shared) Assert.True(glance < seen.IndexOf(rejection, StringComparison.Ordinal));
        foreach (var other in new[] { actor, observer })
        {
            string lang = other.Context!.Language;
            string text = string.Join("\n", other.IncomingMessages);
            Assert.Equal(shared, text.Contains(Loc.GetIn(lang, key)));
            Assert.DoesNotContain(Loc.GetIn(lang, tree + "maelketh_names.choice_1"), text);
        }
    }
}
