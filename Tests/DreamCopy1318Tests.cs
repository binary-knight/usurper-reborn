using System.Reflection;
using System.Text.RegularExpressions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class DreamCopy1318Tests
{
    // The candle gives away its light. "Its" is only a contraction in the other passages.
    private static readonly Regex Dropped = new(
        @"\b(doesnt|dont|hes|cant|youre|theres|youve|thats|couldnt|shouldve|isnt|im|ive|wont|youll|theyre|shes|didnt|Ill|its (more|almost|been|you|not))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static void Check(string key, string? fallback = null)
    {
        Assert.True(Loc.HasIn("en", key), key);
        string localized = Loc.GetIn("en", key);
        Assert.False(Dropped.IsMatch(localized), $"{key} {localized}");
        if (fallback != null) Assert.False(Dropped.IsMatch(fallback), $"{key} {fallback}");
    }

    [Fact]
    public void DreamsKeepTheSpokenQuotesAndContractionsInBothSources()
    {
        foreach (var dream in DreamSystem.GetBuiltInDreams())
        {
            for (int i = 0; i < dream.Content.Length; i++)
                if (!string.IsNullOrWhiteSpace(dream.Content[i])) // Paragraph breaks have no keys.
                    Check($"dream.{dream.Id}.content.{i}", dream.Content[i]);
            if (!string.IsNullOrEmpty(dream.PhilosophicalHint))
                Check($"dream.{dream.Id}.hint", dream.PhilosophicalHint);
        }
        const string spoken = "'I can't even remember why I started,' he says.";
        Assert.Equal(spoken, Loc.GetIn("en", "dream.dream_maelketh_before.content.2"));
        Assert.Equal(spoken, DreamSystem.GetBuiltInDreams().Single(d => d.Id == "dream_maelketh_before").Content[2]);
    }

    [Fact]
    public void StrangerCoversContextualScriptedAndFallbackReplies()
    {
        var pool = (List<ContextualStrangerDialogue>)typeof(StrangerEncounterSystem)
            .GetField("ContextualDialoguePool", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        foreach (var scene in pool)
            foreach (var key in scene.Dialogue.Concat(scene.Responses.SelectMany(r => r.StrangerReply)))
                Check(key);
        foreach (string key in new[] { "0", "1", "2" })
            Check($"stranger.fallback.option.{key}.reply");
        foreach (var scene in StrangerEncounterSystem.ScriptedEncounters.Values)
        {
            void Lines(string field, string[] lines)
            {
                for (int i = 0; i < lines.Length; i++)
                    if (!string.IsNullOrWhiteSpace(lines[i]))
                        Check($"stranger.scripted.{scene.Type}.{field}.{i + 1}", lines[i]);
            }
            Lines("dialogue", scene.Dialogue);
            Lines("closing", scene.ClosingNarration);
            foreach (var option in scene.Responses)
                Lines($"response.{option.Key}.reply", option.StrangerReply);
        }
        Assert.Equal("\"No, it doesn't. That's kind of the whole point, isn't it?\"",
            Loc.GetIn("en", "stranger.ctx_mid_wave.response.1.reply.1"));
        Assert.Contains("all its light", Loc.GetIn("en", "stranger.ctx_early_candle.dialogue.3"));
    }
}
