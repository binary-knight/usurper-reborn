using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class NPCTalk1318Tests : IDisposable
{
    private readonly bool reader = GameConfig.ScreenReaderMode;
    public NPCTalk1318Tests() => GameConfig.ScreenReaderMode = false;
    public void Dispose() => GameConfig.ScreenReaderMode = reader;

    private static readonly string[] Languages = { "en", "es", "fr", "hu", "it", "zh" };

    [Theory]
    [InlineData("dialogue.enhance.mood_anger_3", "dialogue.vn.topic.life_goals_open", "dialogue.enhance.trait_trust_1")]
    [InlineData("dialogue.enhance.mood_anger_1", "dialogue.vn.story.casual_4", null)]
    public void EnhancedReply_QuotesSpeechIncludingAnyPersonalityAside(string moodKey, string replyKey, string? asideKey)
    {
        foreach (string lang in Languages)
        {
            var mood = Loc.GetIn(lang, moodKey);
            var speech = Loc.GetIn(lang, replyKey);
            if (asideKey != null) speech += " " + Loc.GetIn(lang, asideKey);
            string line = $"{mood} {speech}";

            Assert.Equal($"{mood} \"{speech}\"", NPCDialogueGenerator.FormatSpeech(line, false));
            Assert.Equal($"{mood.Trim('*')}\n\"{speech}\"", NPCDialogueGenerator.FormatSpeech(line, true));
        }
    }

    [Fact]
    public void Actions_KeepTheirOrderEvenBetweenSpokenParts()
    {
        var gesture = Loc.GetIn("en", "dialogue.vn.winks_prefix");
        var mood = Loc.GetIn("en", "dialogue.enhance.mood_joy_1");
        var goodbye = Loc.GetIn("en", "dialogue.vn.farewell.fwb");
        Assert.Equal($"{gesture}{mood} \"{goodbye}\"",
            NPCDialogueGenerator.FormatSpeech($"{gesture}{mood} {goodbye}", false));
        Assert.Equal("\"Drinking at the inn counts, right?\" *laughs*",
            NPCDialogueGenerator.FormatSpeech(Loc.GetIn("en", "dialogue.vn.topic.hobbies_3"), false));
        Assert.Equal("*nods*", NPCDialogueGenerator.FormatSpeech("*nods*", false));
        Assert.Equal("\"Oh, it's YOU.\" *spits on the ground* \"What do you want now?\"",
            string.Join(" ", NPCDialogueGenerator.QuotedRows(Loc.GetIn("en", "npc_dialogue.ag_s3")).Select(s => s.Trim())));
        Assert.Equal("「哟，是你啊。」 *往地上啐了一口* 「这回又想干嘛？」",
            NPCDialogueGenerator.FormatSpeech(Loc.GetIn("zh", "npc_dialogue.ag_s3"), false));
    }

    [Fact]
    public void FamilyReply_PreservesNarrationAndLocalQuotesWithExtraSpeech()
    {
        foreach (string lang in Languages)
        {
            var reply = Loc.GetIn(lang, "dialogue.vn.topic.family_child_remember_when_virtuous_1");
            var aside = Loc.GetIn(lang, "dialogue.enhance.trait_trust_1");
            Assert.Equal($"{reply} \"{aside}\"",
                NPCDialogueGenerator.FormatSpeech($"{reply} {aside}", false, reply));
        }
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("hu", false)]
    [InlineData("en", true)]
    [InlineData("hu", true)]
    public void WrappedReply_TerminalAndOverlayAgree(string lang, bool screenReader)
    {
        GameConfig.ScreenReaderMode = screenReader;
        string mood = Loc.GetIn(lang, "dialogue.enhance.mood_anger_3");
        string speech = Loc.GetIn(lang, "dialogue.vn.topic.life_goals_open") + " "
            + Loc.GetIn(lang, "dialogue.enhance.trait_trust_1");
        string expected = screenReader ? $"{mood.Trim('*')}\n\"{speech}\"" : $"{mood} \"{speech}\"";

        // Exercise the topic and personal reply writer without replacing the singleton.
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(VisualNovelDialogueSystem);
        var vn = RuntimeHelpers.GetUninitializedObject(type);
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(Stream.Null, output);
        type.GetField("terminal", flags)!.SetValue(vn, terminal);
        type.GetMethod("WriteReply", flags)!.Invoke(vn, new object?[] { $"{mood} {speech}", null });
        terminal.StreamWriterInternal!.Flush();
        Assert.Equal(expected, type.GetField("_pendingNPCNarration", flags)!.GetValue(vn));
        var text = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
        var rows = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.All(rows, row => Assert.InRange(UIHelper.VisibleLength(row), 1, 79));
        Assert.Equal(expected.Replace('\n', ' '), string.Join(" ", rows.Select(row => row.Trim())));
    }
}
