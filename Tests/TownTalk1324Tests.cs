using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: a townsperson brings up what the player did to them; the ruler is named as such; dungeon advice stands in
/// one pair of quotation marks; the Stranger and the journal know a seal that is already held.
/// </summary>
[Collection("SharedGameSingletons")]
public class TownTalk1324Tests
{
    private static async Task<Talk1324.Screen> Talk(NPC npc, params string[] lines)
    {
        var street = new MainStreetLocation();
        var screen = Talk1324.At(street, Talk1324.Hero(), lines);
        await Talk1324.Call(street, typeof(BaseLocation), "InteractWithNPC", npc);
        return screen;
    }

    // ---------- memories ----------

    /// <summary>The longest plain piece of each memory line of a kind: what a screen must hold when one was spoken.</summary>
    private static List<string> Pieces(string kind) => Enumerable.Range(1, 9).Select(i => "g" + i)
        .Concat(new[] { "ag1", "no1", "cu1", "pi1", "sc1", "cy1", "ch1", "st1" }).Select(s => $"npc_dialogue.mem_{kind}_{s}")
        .Where(k => Loc.HasIn("en", k)).Select(k => Regex.Split(Loc.GetIn("en", k), @"\{\d\}|\*").OrderByDescending(p => p.Length).First().Trim()).ToList();

    private static NPC Remembering(params (MemoryType Type, string Who, float Importance)[] memories)
    {
        var npc = Talk1324.Townsman("Corin Vale");
        foreach (var (type, who, importance) in memories)
            npc.Memory!.RecordEvent(new MemoryEvent { Type = type, InvolvedCharacter = who, Importance = importance, Description = "test" });
        return npc;
    }

    private static async Task<int> TimesSpoken(NPC npc, string kind, int chats)
    {
        int spoken = 0;
        for (int i = 0; i < chats; i++)
        {
            string flat = (await Talk(npc, "1", "", "0", "", "")).Flat;
            if (Pieces(kind).Any(p => flat.Contains(p))) spoken++;
        }
        return spoken;
    }

    [Theory]
    [InlineData(MemoryType.Helped, "help")]
    [InlineData(MemoryType.Attacked, "atk")]
    [InlineData(MemoryType.Saved, "sav")]
    [InlineData(MemoryType.Betrayed, "bet")]
    public Task InAChat_APersonSometimesSpeaksOfWhatTheyRemember(MemoryType type, string kind) => Talk1324.InLanguage("en", async () =>
    {
        Pieces(kind).Should().NotBeEmpty();
        (await TimesSpoken(Remembering((type, "Talk Hero", 0.8f)), kind, 60)).Should().BeInRange(5, 45, "sometimes, not always");
    });

    [Fact]
    public Task WithoutSuchAMemory_NothingIsSpokenOfIt() => Talk1324.InLanguage("en", async () =>
    {
        (await TimesSpoken(Talk1324.Townsman("Corin Vale"), "help", 25)).Should().Be(0, "no memory at all");
        (await TimesSpoken(Remembering((MemoryType.Helped, "Somebody Else", 0.9f)), "help", 25)).Should().Be(0, "a memory of another");
        (await TimesSpoken(Remembering((MemoryType.Attacked, "Talk Hero", 0.9f)), "help", 25)).Should().Be(0, "another kind");
    });

    [Fact]
    public Task AMemoryNoLineSpeaksOf_DoesNotHideOneThatHasLines() => Talk1324.InLanguage("en", async () =>
        (await TimesSpoken(Remembering((MemoryType.SharedDrink, "Talk Hero", 1.0f), (MemoryType.Helped, "Talk Hero", 0.5f)), "help", 60))
            .Should().BeGreaterThan(4));

    // ---------- the ruler ----------

    [Fact]
    public async Task TheRuler_IsCalledKingOrQueenInTheTitleRow_AndNobodyElseIs()
    {
        var prior = CastleLocation.GetCurrentKing();
        try
        {
            foreach (var lang in Talk1324.Langs)
                foreach (var (sex, key) in new[] { (CharacterSex.Male, "castle.king"), (CharacterSex.Female, "castle.queen") })
                    await Talk1324.InLanguage(lang, async () =>
                    {
                        var ruler = Talk1324.Townsman("Wilhelmina Thornbury Ashcombe", sex);
                        CastleLocation.SetKing(new King { Name = ruler.Name2, AI = CharacterAI.Computer, Sex = sex });
                        string title = $"{ruler.Name2} ({Loc.Get(key)})";
                        var screen = await Talk(ruler, "0", "", "");
                        screen.Text.Should().Contain(Loc.Get("base.talking_to", title), lang);
                        Talk1324.RowsFit(screen.Text, lang);
                        (await Talk(Talk1324.Townsman("Corin Vale"), "0", "", "")).Text.Should().NotContain($"({Loc.Get(key)})");

                        // the Inn has a talk screen of its own
                        var inn = new InnLocation();
                        var table = Talk1324.At(inn, Talk1324.Hero(), "0", "", "");
                        await Talk1324.Call(inn, typeof(InnLocation), "InteractWithNPC", ruler);
                        table.Text.Should().Contain(title, $"at the Inn, {lang}");
                        Talk1324.RowsFit(table.Text, lang);

                        // a throne that stands empty names nobody
                        CastleLocation.SetKing(new King { Name = ruler.Name2, AI = CharacterAI.Computer, Sex = sex, IsActive = false });
                        (await Talk(ruler, "0", "", "")).Text.Should().NotContain($"({Loc.Get(key)})");
                    });
        }
        finally { CastleLocation.SetKing(prior); }
    }

    // ---------- dungeon advice ----------

    [Fact]
    public async Task DungeonAdvice_StandsInOnePairOfQuotationMarks_InEveryLanguage()
    {
        foreach (var lang in Talk1324.Langs)
            foreach (var (level, keys) in new[] { (40, new[] { "not_ready", "get_stronger" }), (15, new[] { "upper_ok", "watch_floor" }), (5, new[] { "you_experienced", "good_luck" }) })
                await Talk1324.InLanguage(lang, async () =>
                {
                    var npc = Talk1324.Townsman("Corin Vale");
                    npc.Level = level;
                    var screen = await Talk(npc, "3", "", "0", "", "");
                    Talk1324.RowsFit(screen.Text, lang);
                    screen.Text.Should().NotContain("\\", $"no stray backslash, {lang}");
                    foreach (var key in keys)
                    {
                        string said = Talk1324.Flatten(Loc.Get("base.dungeon_" + key, key == "get_stronger" ? 12 : Math.Min(level, 10))).Trim();
                        Regex.IsMatch(said, "^[\"\u300c][^\"\u300c\u300d]+[\"\u300d]$").Should().BeTrue($"{lang} {key} holds its own marks: {said}");
                        screen.Text.Split('\n').Should().Contain(r => r.StartsWith("  " + said.Substring(0, 10)), $"{lang} {key} begins with one mark");
                        screen.Flat.Should().Contain(said).And.NotContain(said + "\"", $"{lang} {key} ends with one mark");
                    }
                });
    }

    // ---------- the Stranger's gift ----------

    [Fact]
    public async Task TheStranger_SendsNobodyToTheFirstSealTheyHold()
    {
        var story = StoryProgressionSystem.Instance;
        try
        {
            foreach (var lang in Talk1324.Langs)
                foreach (bool held in new[] { false, true })
                    await Talk1324.InLanguage(lang, async () =>
                    {
                        story.FullReset();
                        if (held) story.CollectSeal(SealType.Creation);
                        var rows = Loc.Get("dialogue.mysterious_stranger_intro.stranger_gift.text").Split('\n');
                        var screen = Talk1324.At(new MainStreetLocation(), Talk1324.Hero(5), "1", "1", "", "", "");
                        await DialogueSystem.Instance.StartDialogue(Talk1324.Hero(5), "mysterious_stranger_intro", screen.Term);
                        string flat = screen.Flat;
                        rows.Length.Should().Be(10);
                        foreach (int kept in new[] { 0, 1, 3, 9 }) flat.Should().Contain(rows[kept].Trim(), $"{lang} row {kept}");
                        flat.Should().Contain(rows[7].Split('{')[0].Trim(), lang);
                        rows[4].Should().MatchRegex("Seal|Sello|Sceau|Pecs\u00e9t|Sigillo|\u5c01\u5370", "the row that names the seal");
                        foreach (int seal in new[] { 4, 5 })
                            if (held) flat.Should().NotContain(rows[seal].Trim(), $"{lang}: the seal is in hand");
                            else flat.Should().Contain(rows[seal].Trim(), $"{lang}: still to be found");
                    });
        }
        finally { story.FullReset(); }
    }

    // ---------- the journal's chapter ----------

    [Fact]
    public async Task TheJournal_LeavesTheFirstSealBehind_OnceASecondSealIsHeld()
    {
        var story = StoryProgressionSystem.Instance;
        var faction = typeof(FactionSystem).GetProperty("PlayerFaction")!;
        var prior = faction.GetValue(FactionSystem.Instance);
        async Task<string> Chapter()
        {
            var dungeon = new DungeonLocation();
            var screen = Talk1324.At(dungeon, Talk1324.Hero(), "", "", "");
            await Talk1324.Call(dungeon, typeof(DungeonLocation), "ShowStoryJournal");
            return screen.Text.Split('\n').Single(r => r.Contains(Loc.Get("dungeon.current_chapter").Trim()));
        }
        try
        {
            await Talk1324.InLanguage("en", async () =>
            {
                story.FullReset();
                faction.SetValue(FactionSystem.Instance, null);
                (await Chapter()).Should().Contain(Loc.Get("dungeon.chapter_awakening"));
                story.AdvanceChapter(StoryChapter.TheFirstSeal);
                (await Chapter()).Should().Contain(Loc.Get("dungeon.chapter_first_seal"), "no seal yet");

                story.CollectSeal(SealType.Creation);
                (await Chapter()).Should().Contain(Loc.Get("dungeon.chapter_first_seal"), "the first seal is this chapter's own");
                story.CollectSeal(SealType.FirstWar);
                (await Chapter()).Should().Contain(Loc.Get("dungeon.chapter_faction"));
                faction.SetValue(FactionSystem.Instance, Faction.TheFaith);
                (await Chapter()).Should().Contain(Loc.Get("dungeon.chapter_rising"));
                story.CurrentChapter.Should().Be(StoryChapter.TheFirstSeal, "the stored chapter decides betrayals and does not move");

                story.AdvanceChapter(StoryChapter.TheWhispers);
                (await Chapter()).Should().Contain(Loc.Get("dungeon.chapter_whispers"), "a later chapter is shown as it is");
            });
        }
        finally { faction.SetValue(FactionSystem.Instance, prior); story.FullReset(); }
    }
}
