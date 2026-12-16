using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class CA140Carries
{
    private sealed class RoadRandom(int choice) : Random
    {
        public override int Next(int maxValue) => maxValue == 4 ? choice : 0;
    }

    private static async Task<string> RoadScreen(Func<TerminalEmulator, Task> visit, params string[] lines)
    {
        var language = GameConfig.Language;
        var pacing = Pacing.Disabled;
        using var output = new MemoryStream();
        try
        {
            GameConfig.Language = "en";
            Pacing.Disabled = true;
            var terminal = new TerminalEmulator(new LineStream(lines.Concat(Enumerable.Repeat("", 10))), output);
            await visit(terminal);
            terminal.StreamWriterInternal!.Flush();
            return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
        }
        finally
        {
            GameConfig.Language = language;
            Pacing.Disabled = pacing;
        }
    }

    [Fact]
    public async Task Road1318_ReadInStoryOrderAndReplayOnlyKnownPages()
    {
        FreshProcess();
        var ocean = OceanPhilosophySystem.Instance;
        ocean.CollectFragment(WaveFragment.TheSevenDrops);
        ocean.CollectFragment(WaveFragment.FirstSeparation);
        ocean.CollectFragment(WaveFragment.Origin);
        var before = (ocean.CollectedFragments.Count, ocean.AwakeningLevel, ocean.PendingAnnouncementStage);
        var text = await RoadScreen(AwakeningScreens.ShowJournal, "3", "2", "");
        string title = Loc.GetIn("en", "ocean.fragment.FirstSeparation.title");
        Assert.Equal(3, text.Split("[2] " + title).Length);
        Assert.Equal(3, text.Split("[3] ...").Length);
        Assert.DoesNotContain(Loc.GetIn("en", "ocean.fragment.TheForgetting.title"), text);
        Assert.DoesNotContain(Loc.GetIn("en", "ocean.fragment.TheForgetting.text").Substring(0, 20), text);
        Assert.Contains("[1] The Origin", text);
        Assert.True(text.IndexOf("[1]") < text.IndexOf("[2]") && text.IndexOf("[2]") < text.IndexOf("[5]"));
        Assert.Equal(before, (ocean.CollectedFragments.Count, ocean.AwakeningLevel, ocean.PendingAnnouncementStage));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Road1318_FirstNamesSurviveReconnectionAndLegacyMomentsRemainAnonymous(bool online)
    {
        using var writer = HistoryLogin(online);
        var ocean = OceanPhilosophySystem.Instance;
        ocean.ExperienceMoment(AwakeningMoment.SacrificedForAnother, CompanionId.Mira);
        ocean.ExperienceMoment(AwakeningMoment.SacrificedForAnother, CompanionId.Lyris);
        ocean.ExperienceMoment(AwakeningMoment.FirstCompanionDeath, CompanionId.Lyris);
        ocean.ExperienceMoment(AwakeningMoment.FirstCompanionDeath, CompanionId.Mira);
        var data = SaveOf(SaveSystem.Instance.SerializeStorySystemsPublic());
        ISaveBackend backend = online ? new SqlSaveBackend(DbPath) : FileBackend();
        Assert.True(await backend.WriteGameData(PlayerName, data));
        using var reader = HistoryLogin(online);
        var loaded = await backend.ReadGameData(PlayerName);
        SaveSystem.Instance.RestoreStorySystems(loaded!.StorySystems);
        ocean = OceanPhilosophySystem.Instance;
        Assert.Equal(CompanionId.Mira, ocean.FirstRecruit);
        Assert.Equal(CompanionId.Lyris, ocean.FirstLoss);
        var screen = await RoadScreen(AwakeningScreens.ShowJournal, "");
        Assert.Contains("Mira joined you", screen);
        Assert.Contains("You lost Lyris", screen);
        Assert.True(screen.IndexOf("Mira joined you") < screen.IndexOf("You lost Lyris"));
        var snapshot = ocean.Serialize();
        ocean.Reset();
        Assert.Null(ocean.FirstRecruit);
        Assert.Null(ocean.FirstLoss);
        ocean.Deserialize(snapshot);
        Assert.Equal(CompanionId.Mira, ocean.FirstRecruit);
        Assert.Equal(CompanionId.Lyris, ocean.FirstLoss);
        ocean.Reset();
        ocean.RestoreFromSave(snapshot.CollectedFragments, snapshot.ExperiencedMoments, null, 0);
        ocean.ExperienceMoment(AwakeningMoment.FirstCompanionDeath, CompanionId.Aldric);
        Assert.Null(ocean.FirstLoss);
        Assert.Null(ocean.FirstRecruit);
        screen = await RoadScreen(AwakeningScreens.ShowJournal, "");
        Assert.DoesNotContain("Mira", screen);
        Assert.DoesNotContain("Lyris", screen);
    }

    [Fact]
    public async Task Road1318_AnEarlierNpcLossStaysBeforeTheRecruitWithoutBorrowingAName()
    {
        FreshProcess();
        var ocean = OceanPhilosophySystem.Instance;
        var moments = new[] { AwakeningMoment.FirstCompanionDeath, AwakeningMoment.SacrificedForAnother };
        ocean.RestoreFromSave(Array.Empty<WaveFragment>(), moments, null, 0, CompanionId.Aldric);
        var snapshot = ocean.Serialize();
        snapshot.ExperiencedMoments.Add(AwakeningMoment.FirstCompanionDeath);
        ocean.Reset();
        ocean.Deserialize(snapshot);
        Assert.Equal(moments, ocean.ExperiencedMoments);
        Assert.Null(ocean.FirstLoss);
        var screen = await RoadScreen(AwakeningScreens.ShowJournal, "");
        Assert.Contains("You lost a companion.", screen);
        Assert.Contains("Aldric joined you", screen);
        Assert.True(screen.IndexOf("You lost a companion.") < screen.IndexOf("Aldric joined you"));
    }

    [Theory]
    [InlineData("E", true)]
    [InlineData("L", false)]
    public async Task Road1318_OnlyEscortReturnsByLanternAfterCourt(string answer, bool escort)
    {
        FreshProcess();
        var random = typeof(RareEncounters).GetField("random", SNP)!;
        var old = random.GetValue(null);
        try
        {
            random.SetValue(null, new RoadRandom(2));
            var hero = new Character { Chivalry = 950 };
            var method = typeof(RareEncounters).GetMethod("DamselInDistressEncounter", SNP)!;
            var text = await RoadScreen(t => (Task)method.Invoke(null, new object[] { t, hero, 19 })!, answer);
            Assert.Equal(escort, text.Contains("puts her lantern in your hand"));
            Assert.Equal(escort ? 19000L : 0L, hero.Gold);
            Assert.Equal(escort ? 9500L : 0L, hero.Experience);
            if (escort)
            {
                Assert.Contains(Loc.GetIn("en", "encounter.reward_chivalry", hero.Chivalry - 950), text);
                Assert.True(text.IndexOf("royal court") < text.IndexOf("lantern"));
            }
        }
        finally { random.SetValue(null, old); }
    }

    [Theory]
    [InlineData(1, "2", 0, true, 20)]
    [InlineData(1, "3", 0, false, 20)]
    [InlineData(1, "1", 100, false, 20)]
    [InlineData(3, "1", 0, true, 70)]
    [InlineData(3, "2", 300, false, 20)]
    public async Task Road1318_PortersAndRingEndHere(int scene, string action, long gold, bool gain, long hp)
    {
        FreshProcess();
        var system = new FeatureInteractionSystem();
        typeof(FeatureInteractionSystem).GetField("random", INP)!.SetValue(system, new RoadRandom(scene));
        var hero = new Character { HP = 20, MaxHP = 100 };
        var feature = new RoomFeature("Pool", "Records", FeatureInteraction.Examine);
        var outcome = new FeatureOutcome();
        var method = typeof(FeatureInteractionSystem).GetMethod("HandleMoralChoice", INP)!;
        var text = await RoadScreen(t => (Task)method.Invoke(system, new object?[] { feature, hero, 9, t, outcome, null })!, action);
        Assert.Equal(gold, hero.Gold);
        Assert.Equal(gain, hero.Experience > 0);
        Assert.Equal(gain, hero.Chivalry > 0);
        Assert.Equal(hp, hero.HP);
        Assert.Equal(scene == 1 && action == "2", text.Contains("He whistles for help."));
        Assert.Equal(scene == 3 && action == "1", text.Contains(Loc.GetIn("en", "dungeon.moral.fallen_spirit.opt1_result").Split('\n')[0]));
        if (scene == 1) Assert.Contains("[2] Draw a map for the Temple porters", text);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Road1318_MapAndJournalAreReadableAndSolvable(string language)
    {
        var old = GameConfig.Language;
        var singleton = typeof(RiddleDatabase).GetField("_instance", SNP)!;
        var prior = singleton.GetValue(null);
        try
        {
            GameConfig.Language = language;
            var db = RiddleDatabase.Instance;
            var riddles = (List<Riddle>)typeof(RiddleDatabase).GetField("riddles", INP)!.GetValue(db)!;
            var map = riddles.Single(r => r.Id == 1);
            if (language == "en")
            {
                Assert.Equal("I have cities, but no one lives there.", map.Text[0]);
                Assert.Equal("I have roads, but no carts roll there.", map.Text[3]);
                Assert.Equal(map.Text, map.LocText());
            }
            var check = typeof(RiddleDatabase).GetMethod("CheckAnswer", INP)!;
            foreach (var answer in new[] { "map", "a map", map.LocAnswer() })
                Assert.True((bool)check.Invoke(db, new object[] { map, answer })!);
            Assert.False((bool)check.Invoke(db, new object[] { map, "horse" })!);
            foreach (string key in new[] { "ocean.journal_joined", "ocean.journal_lost", "ocean.journal_read_again",
                "encounter.damsel.princess_return", "dungeon.moral.stolen_gold.opt2_desc", "dungeon.moral.stolen_gold.opt2_result" })
            {
                string value = Loc.Get(key, "Mira");
                Assert.NotEqual(key, value);
                if (key.EndsWith("opt2_desc")) value = "[2] " + value;
                foreach (var line in key.EndsWith("princess_return") ? UIHelper.WordWrap(value) : value.Split('\n').ToList())
                    Assert.True(line.Length <= 79, line);
            }
        }
        finally
        {
            GameConfig.Language = old;
            singleton.SetValue(null, prior);
        }
    }
}
