using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class StoryTrackers1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Pip = "Pip_OrphanThief";
    private readonly SessionContext? previousSession = SessionContext.Current;
    private readonly string language = GameConfig.Language;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly List<(FieldInfo Field, object? Value)> previousSystems = new();
    private readonly Character hero = new() { Level = 12, Gold = 100 };

    public StoryTrackers1318Tests()
    {
        SessionContext.Current = null;
        GameConfig.Language = "en";
        GameConfig.ScreenReaderMode = false;
        foreach (var type in new[] { typeof(StoryProgressionSystem), typeof(TownNPCStorySystem),
                     typeof(FactionSystem), typeof(SevenSealsSystem) })
        {
            var field = type.GetField("_fallbackInstance", BindingFlags.Static | BindingFlags.NonPublic)!;
            previousSystems.Add((field, field.GetValue(null)));
            field.SetValue(null, Activator.CreateInstance(type));
        }
    }

    public void Dispose()
    {
        foreach (var (field, value) in previousSystems)
            field.SetValue(null, value);
        GameConfig.ScreenReaderMode = reader;
        GameConfig.Language = language;
        SessionContext.Current = previousSession;
    }

    private async Task<string> Render(BaseLocation location, string method, params object[] args)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 10)), output);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(location, hero);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(location, term);
        if (location.GetType().GetMethod(method, Private)!.Invoke(location, args) is Task task)
            await task;
        term.StreamWriterInternal?.Flush();
        return PlainText(output);
    }

    private static string PlainText(MemoryStream output) =>
        Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");

    private static GameEngine StartSession(TownNPCStorySystem town)
    {
        var engine = (GameEngine)RuntimeHelpers.GetUninitializedObject(typeof(GameEngine));
        engine.SessionCurrentDay = 100;
        SessionContext.Current = new SessionContext { Engine = engine, TownNPCStories = town };
        return engine;
    }

    [Fact]
    public void PipStartsWithTheTheftEvenOnAnOldWorld()
    {
        var town = TownNPCStorySystem.Instance;
        var engine = StartSession(town);
        hero.Level = 50;
        var state = town.NPCStates[Pip];
        state.LastRandomCheckDay = engine.SessionCurrentDay;
        state.RandomCheckPassedToday = false;
        Assert.Null(town.GetAvailableNPCEncounter("MainStreet", hero));
        state.RandomCheckPassedToday = true;
        hero.Gold = 99;
        Assert.Null(town.GetNextStage(Pip, hero));
        hero.Gold = 100;
        Assert.Equal(0, town.GetNextStage(Pip, hero)?.StageId);
        town.CompleteStage(Pip, 0);
        Assert.Equal(1, town.GetNextStage(Pip, hero)?.StageId);
    }

    [Theory]
    [InlineData("guards")]
    [InlineData("forgive")]
    [InlineData(null)]
    public void PipRequiresAnExplicitMentorship(string? choice)
    {
        var town = TownNPCStorySystem.Instance;
        var engine = StartSession(town);
        hero.Level = 50;
        town.CompleteStage(Pip, 0);
        town.CompleteStage(Pip, 1, choice);
        engine.SessionCurrentDay += 30;
        Assert.Null(town.GetNextStage(Pip, hero));
        Assert.Null(town.GetNextNotification(hero));
    }

    [Fact]
    public void PipWaitsTwentyDaysFromTheChoiceAndRequiresTheStudentVisit()
    {
        var town = TownNPCStorySystem.Instance;
        var engine = StartSession(town);
        hero.Level = 50;
        town.CompleteStage(Pip, 0);
        town.CompleteStage(Pip, 1, "mentor");
        Assert.Equal(100, town.NPCStates[Pip].StageCompletedOnDay[1]);
        engine.SessionCurrentDay = 110;
        Assert.Equal(2, town.GetNextStage(Pip, hero)?.StageId);
        town.CompleteStage(Pip, 2);
        engine.SessionCurrentDay = 119;
        Assert.Null(town.GetNextStage(Pip, hero));
        engine.SessionCurrentDay = 120;
        Assert.Equal(3, town.GetNextStage(Pip, hero)?.StageId);
        town.NPCStates[Pip].StageCompletedOnDay.Clear();
        Assert.Null(town.GetNextStage(Pip, hero));
    }

    [Theory]
    [InlineData(430, 100)]
    [InlineData(null, 100)]
    [InlineData(91, 91)]
    [InlineData(80, 80)]
    public void PipDay1318_OldMentorStampRunsOnceFromTheCharacterDay(int? savedDay, int expected)
    {
        var town = TownNPCStorySystem.Instance;
        var engine = StartSession(town);
        var pip = new NPCStateSaveData
        {
            NPCId = Pip, CurrentStage = 2, CompletedStages = new() { 0, 1 },
            ChoicesMade = new() { [1] = "mentor" },
            StageCompletedOnDay = new() { [0] = 34 }
        };
        if (savedDay.HasValue) pip.StageCompletedOnDay[1] = savedDay.Value;
        town.Deserialize(new TownNPCStorySaveData { NPCStates = new() { pip } });
        var state = town.NPCStates[Pip];
        Assert.Equal(expected, state.StageCompletedOnDay[1]);
        Assert.Equal(34, state.StageCompletedOnDay[0]);
        Assert.Equal(2, town.GetNextStage(Pip, hero)?.StageId);

        // Reload before the student visit. The choice day cannot drift with logins.
        var json = JsonSerializer.Serialize(town.Serialize());
        town = new TownNPCStorySystem();
        SessionContext.Current!.TownNPCStories = town;
        engine.SessionCurrentDay = Math.Min(104, expected + 20);
        town.Deserialize(JsonSerializer.Deserialize<TownNPCStorySaveData>(json));
        Assert.Equal(expected, town.NPCStates[Pip].StageCompletedOnDay[1]);
        town.CompleteStage(Pip, 2);
        if (engine.SessionCurrentDay < expected + 20)
        {
            engine.SessionCurrentDay = expected + 19;
            Assert.Null(town.GetNextStage(Pip, hero));
            Assert.Null(town.GetNextNotification(hero));
        }
        engine.SessionCurrentDay = expected + 20;
        Assert.Equal(3, town.GetNextStage(Pip, hero)?.StageId);
        Assert.NotNull(town.GetNextNotification(hero));
    }

    [Theory]
    [InlineData("mentor", true)]
    [InlineData("forgive", false)]
    [InlineData("guards", false)]
    [InlineData(null, false)]
    public void PipDay1318_NoDayMapIsRepairedOnlyForTheMentor(string? choice, bool repair)
    {
        var town = TownNPCStorySystem.Instance;
        var engine = StartSession(town);
        var pip = new NPCStateSaveData
        {
            NPCId = Pip, CurrentStage = 3, CompletedStages = new() { 0, 1, 2 },
            StageCompletedOnDay = null!
        };
        if (choice != null) pip.ChoicesMade[1] = choice;
        var other = new NPCStateSaveData
        {
            NPCId = "Marcus_WoundedSoldier", ChoicesMade = new() { [1] = "mentor" },
            StageCompletedOnDay = new() { [1] = 400 }
        };
        town.Deserialize(new TownNPCStorySaveData { NPCStates = new() { pip, other } });
        Assert.Equal(400, town.NPCStates[other.NPCId].StageCompletedOnDay[1]);
        Assert.Equal(repair, town.NPCStates[Pip].StageCompletedOnDay.ContainsKey(1));
        engine.SessionCurrentDay += 20;
        Assert.Equal(repair, town.GetNextStage(Pip, hero)?.StageId == 3);
    }

    [Fact]
    public async Task MiraelWelcomesNewAndReturningFaithMembers()
    {
        var factions = FactionSystem.Instance;
        factions.AddStanding(Faction.TheFaith, 100);
        factions.JoinFaction(Faction.TheFaith, hero);
        Assert.Equal(Faction.TheFaith, factions.PlayerFaction);
        var saved = factions.Serialize();
        for (int visit = 0; visit < 2; visit++)
        {
            var text = await Render(new TempleLocation(), "ShowFaithRecruitment");
            Assert.Contains(Loc.Get("temple.mirael_welcome"), text);
            Assert.DoesNotContain(Loc.Get("temple.renounce_seek_again"), text);
            Assert.DoesNotContain(Loc.Get("temple.mirael_oath"), text);
            factions.Reset();
            factions.Deserialize(saved);
        }
    }

    [Theory]
    [InlineData(Faction.TheCrown)]
    [InlineData(Faction.TheShadows)]
    [InlineData(null)]
    public async Task MiraelWarnsOnlyRivals(Faction? faction)
    {
        var factions = FactionSystem.Instance;
        var saved = factions.Serialize();
        saved.PlayerFaction = faction.HasValue ? (int)faction.Value : -1;
        factions.Deserialize(saved);
        var text = await Render(new TempleLocation(), "ShowFaithRecruitment");
        Assert.Equal(faction.HasValue, text.Contains(Loc.Get("temple.no_divided_loyalties")));
        Assert.Equal(!faction.HasValue, text.Contains(Loc.Get("temple.faith_benefits")));
    }

    [Theory]
    [InlineData(GodStatus.Unknown, false)]
    [InlineData(GodStatus.Imprisoned, false)]
    [InlineData(GodStatus.Hostile, false)]
    [InlineData(GodStatus.Awakened, false)]
    [InlineData(GodStatus.Saved, true)]
    [InlineData(GodStatus.Defeated, true)]
    [InlineData(GodStatus.Allied, true)]
    [InlineData(GodStatus.Consumed, true)]
    public async Task ProphecyWaitsForManwesConclusion(GodStatus status, bool answered)
    {
        var story = StoryProgressionSystem.Instance;
        if (status != GodStatus.Unknown)
            story.UpdateGodState(OldGodType.Manwe, status);
        var text = await Render(new TempleLocation(), "DisplayOldGodsProphecies");
        Assert.Equal(answered, text.Contains(Loc.Get("temple.prophecy_manwe_resolved")));
        Assert.Equal(!answered, text.Contains(Loc.Get("temple.prophecy.weary_creator")));
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("hu", false)]
    public async Task Named_ProgressKeepsTheObjectiveSeparateFromMeetingsAndFates(string lang, bool screenReader)
    {
        GameConfig.Language = lang;
        GameConfig.ScreenReaderMode = screenReader;
        var story = StoryProgressionSystem.Instance;
        var war = story.OldGodStates[OldGodType.Maelketh];
        string hint = Loc.Get("main_street.god_named");
        string met = Loc.Get("main_street.god_encountered");
        var street = new MainStreetLocation();
        hero.Level = 23;
        Assert.Equal("journal.next_seal", JournalSystem.NextStoryStep(hero)!.LocKey);
        Assert.DoesNotContain(hint, await Render(street, "ShowStoryProgress"));
        hero.ClearedSpecialFloors.Add(15);
        hero.Level = 14;
        Assert.DoesNotContain(hint, await Render(street, "ShowStoryProgress"));
        hero.Level = 23;
        var step = JournalSystem.NextStoryStep(hero)!;
        Assert.Equal("journal.next_god", step.LocKey);
        Assert.Contains("Maelketh", step.Text(hero));
        var progress = await Render(street, "ShowStoryProgress");
        string row = Assert.Single(progress.Split('\n'), r => r.Contains($"[{hint}]"));
        Assert.Contains("Maelketh", row);
        Assert.Contains(Loc.Get("main_street.god_floor", 25), row);
        Assert.DoesNotContain("Veloura", progress);
        Assert.False(war.HasBeenEncountered);
        Assert.False(story.IsGodResolved(OldGodType.Maelketh));
        war.HasBeenEncountered = true;
        progress = await Render(street, "ShowStoryProgress");
        Assert.DoesNotContain(hint, progress);
        Assert.Contains("Maelketh", Assert.Single(progress.Split('\n'), r => r.Contains($"[{met}]")));
        war.Status = GodStatus.Defeated;
        progress = await Render(street, "ShowStoryProgress");
        Assert.Contains("Maelketh", Assert.Single(progress.Split('\n'), r => r.Contains(Loc.Get("main_street.god_defeated"))));
        Assert.DoesNotContain(hint, progress);
    }

    [Fact]
    public async Task Named_TheTempleObjectiveUsesTheTempleAndKeepsTheFinalGodSecret()
    {
        hero.Level = 80;
        var story = StoryProgressionSystem.Instance;
        foreach (int floor in new[] { 15, 30, 45, 60, 80 }) hero.ClearedSpecialFloors.Add(floor);
        foreach (var god in new[] { OldGodType.Maelketh, OldGodType.Veloura, OldGodType.Thorgrim, OldGodType.Noctura })
            story.OldGodStates[god].Status = GodStatus.Saved;
        var step = JournalSystem.NextStoryStep(hero)!;
        Assert.Equal("journal.next_god_temple", step.LocKey);
        var text = await Render(new MainStreetLocation(), "ShowStoryProgress");
        var row = Assert.Single(text.Split('\n'), r => r.Contains(Loc.Get("main_street.god_named")));
        Assert.Contains("Aurelion", row);
        Assert.Contains(Loc.Get("temple.room.deep"), row);
        Assert.DoesNotContain("Manwe", text);
        Assert.False(story.OldGodStates[OldGodType.Aurelion].HasBeenEncountered);
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("en", false)]
    [InlineData("es", false)]
    [InlineData("fr", false)]
    [InlineData("hu", true)]
    [InlineData("hu", false)]
    [InlineData("it", true)]
    [InlineData("zh", true)]
    public async Task Journal_TheObjectiveAndTickerUseTheReadersLanguageAndFit(string lang, bool screenReader)
    {
        GameConfig.Language = lang;
        GameConfig.ScreenReaderMode = screenReader;
        hero.Level = 80;
        hero.HP = hero.MaxHP = 100;
        foreach (int floor in new[] { 15, 30, 45, 60, 80 }) hero.ClearedSpecialFloors.Add(floor);
        foreach (var god in new[] { OldGodType.Maelketh, OldGodType.Veloura, OldGodType.Thorgrim, OldGodType.Noctura })
            StoryProgressionSystem.Instance.OldGodStates[god].Status = GodStatus.Saved;

        string name = Loc.Get("oldgod.aurelion.name");
        string objective = Loc.Get("journal.next_god_temple", name);
        var step = JournalSystem.GetNextStep(hero);
        Assert.Equal(objective, step.Text(hero));
        string journal = await Render(new MainStreetLocation(), "ShowJournal");
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(Array.Empty<string>()), output);
        step.WriteTicker(terminal, hero);
        terminal.StreamWriterInternal?.Flush();
        string ticker = PlainText(output);

        static string Joined(string text) => Regex.Replace(text, @"\s+", " ").Trim();
        Assert.Contains(Joined(objective), Joined(journal));
        Assert.Contains(Joined(Loc.Get("journal.line_next_god_temple", name)), Joined(journal));
        Assert.Contains(Joined(Loc.Get("journal.ticker", objective)), Joined(ticker));
        foreach (string line in (journal + "\n" + ticker).Replace("\r", "").Split('\n'))
            Assert.InRange(UIHelper.VisibleLength(line), 0, 79);
    }

    [Theory]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task SealLanguage_ChangingLanguageKeepsTheSealsAndTranslatesTheirNamesAndLore(string language)
    {
        var seals = SevenSealsSystem.Instance;
        var war = seals.GetSeal(SealType.FirstWar)!;
        var story = StoryProgressionSystem.Instance;
        story.CollectedSeals.Add(SealType.Creation);
        Assert.Equal(Loc.GetIn("en", "seals.first_war.name"), war.Name);
        GameConfig.Language = language;
        Assert.Same(war, seals.GetSeal(SealType.FirstWar));
        var progress = await Render(new MainStreetLocation(), "ShowStoryProgress");
        var journal = await Render(new DungeonLocation(), "ShowStoryJournal");
        var keys = new[] { "creation", "first_war", "corruption", "imprisonment", "prophecy", "regret", "truth" };
        var all = seals.GetAllSeals().ToArray();
        Assert.Equal(keys.Length, all.Length);
        for (int i = 0; i < keys.Length; ++i)
        {
            string local(string field) => Loc.GetIn(language, $"seals.{keys[i]}.{field}");
            Assert.Equal(local("name"), all[i].Name);
            Assert.Contains(local("name"), progress);
            Assert.Contains(local("name"), journal);
            Assert.Equal(local("title"), all[i].Title);
            Assert.Equal(local("location"), all[i].Location);
            Assert.Equal(local("hint"), all[i].LocationHint);
            Assert.Equal(local("lore.0"), all[i].LoreText[0]);
        }
        Assert.Equal(SealType.Creation, Assert.Single(story.CollectedSeals));
        GameConfig.Language = "en";
        Assert.Equal(Loc.GetIn("en", "seals.first_war.name"), war.Name);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task ProgressAndJournalUseTheDiscoveredSealNames(string lang)
    {
        GameConfig.Language = lang;
        typeof(SevenSealsSystem).GetField("_fallbackInstance", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, new SevenSealsSystem());
        var seals = SevenSealsSystem.Instance;
        var story = StoryProgressionSystem.Instance;
        story.CollectedSeals.Add(SealType.Creation);
        var progress = await Render(new MainStreetLocation(), "ShowStoryProgress");
        var journal = await Render(new DungeonLocation(), "ShowStoryJournal");
        foreach (var seal in seals.GetAllSeals())
        {
            var held = seal.Type == SealType.Creation;
            var hint = Loc.Get(held ? "main_street.story_seal_found" : "main_street.story_seal_hidden");
            var row = Loc.Get("main_street.seal_display", held ? "+" : " ", seal.Name, hint);
            Assert.Contains(row, progress);
            Assert.True(row.Length <= 79, row);
            Assert.Contains(seal.Name, journal);
            var notice = Loc.Get("dungeon.seal_on_floor", seal.Name);
            Assert.Contains(seal.Name, notice);
            Assert.True(notice.Length <= 79, notice);
        }
        Assert.Contains(Loc.Get("dungeon.step_seal_dungeon", seals.GetSeal(SealType.FirstWar)!.Name), journal);
    }

    [Theory]
    [InlineData(15, SealType.FirstWar, "dungeon.story_battlefield_6")]
    [InlineData(30, SealType.Corruption, "dungeon.story_shrine_7")]
    [InlineData(45, SealType.Imprisonment, "dungeon.story_prison_7")]
    [InlineData(60, SealType.Prophecy, "dungeon.story_oracle_8")]
    [InlineData(80, SealType.Regret, "dungeon.story_mourning_8")]
    public async Task FloorNoticeAndFirstVisitIdentifyTheSameSeal(int level, SealType seal, string key)
    {
        var story = StoryProgressionSystem.Instance;
        story.UpdateGodState(OldGodType.Terravok, GodStatus.Saved);
        story.UpdateGodState(OldGodType.Maelketh, GodStatus.Defeated);
        var dungeon = new DungeonLocation();
        var floor = new DungeonFloor { Level = level };
        typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(dungeon, floor.Level);
        typeof(DungeonLocation).GetField("currentFloor", Private)!.SetValue(dungeon, floor);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 10)), output);
        await (Task)typeof(DungeonLocation).GetMethod("CheckFloorStoryEvents", Private)!
            .Invoke(dungeon, new object[] { hero, term })!;
        term.StreamWriterInternal?.Flush();
        Assert.Equal(seal, floor.SealType);
        var text = Encoding.UTF8.GetString(output.ToArray());
        string name = SevenSealsSystem.Instance.GetSeal(seal)!.Name;
        Assert.Contains(Loc.Get("dungeon.seal_on_floor", name), text);
        Assert.Contains(Loc.Get(key, name), text);
        Assert.Contains(name, Loc.Get(key, name));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("zh")]
    [InlineData("hu")]
    [InlineData("fr")]
    public async Task MaelkethKeepsHisWarTitleInTheJournal(string language)
    {
        GameConfig.Language = language;
        var story = StoryProgressionSystem.Instance;
        story.UpdateGodState(OldGodType.Maelketh, GodStatus.Corrupted);
        string text = await Render(new DungeonLocation(), "ShowOldGodStatus", story);
        string name = Loc.Get("dungeon.god_name_maelketh");
        Assert.Contains(Loc.Get("main_street.god_maelketh_title"), name, StringComparison.OrdinalIgnoreCase);
        string line = Assert.Single(text.Split('\n').Where(row => row.Contains(name)));
        Assert.Contains(Loc.Get("dungeon.god_status_corrupted"), line);
        if (language == "en" || language == "hu") Assert.True(line.Length <= 79);
    }

    [Fact]
    public async Task AurelionsJournalSiteIsTheDeepTemple()
    {
        var story = StoryProgressionSystem.Instance;
        story.UpdateGodState(OldGodType.Aurelion, GodStatus.Hostile);
        story.UpdateGodState(OldGodType.Maelketh, GodStatus.Defeated);
        var text = await Render(new DungeonLocation(), "ShowOldGodStatus", story);
        var line = Assert.Single(text.Split('\n').Where(row => row.Contains(Loc.Get("dungeon.god_name_aurelion"))));
        Assert.Contains(Loc.Get("temple.room.deep"), line);
        Assert.DoesNotContain("85", line);
        Assert.Contains(Loc.Get("dungeon.floor", 25), text);
    }

    [Fact]
    public void ArtifactMemoryPointsToTheDeepTempleForTheSunforgedBlade()
    {
        var story = StoryProgressionSystem.Instance;
        story.SetStoryFlag("knows_artifact_locations", true);
        var blade = ArtifactSystem.Instance.GetAllArtifacts().Single(a => a.Type == ArtifactType.SunforgedBlade);
        var row = Assert.Single(DungeonLocation.ArtifactLocationRows(story).Where(r => r.Contains(blade.LocName())));
        Assert.Contains(Loc.Get("temple.room.deep"), row);
        Assert.DoesNotContain("85", row);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TownStoriesReadSavedStagesAndAlternateEndings(bool screenReader)
    {
        hero.ScreenReaderMode = GameConfig.ScreenReaderMode = screenReader;
        var town = TownNPCStorySystem.Instance;
        var dungeon = new DungeonLocation();
        var fresh = await Render(dungeon, "ShowTownStoriesProgress");
        Assert.Contains(Loc.Get("dungeon.no_story_progress"), fresh);

        town.CompleteStage(Pip, 0);
        var started = await Render(dungeon, "ShowTownStoriesProgress");
        var partialKey = screenReader ? "dungeon.story_in_progress_sr" : "dungeon.story_in_progress";
        Assert.Contains(Loc.Get(partialKey, Loc.Get("npc_story.pip.name"), 1, 5), started);
        Assert.DoesNotContain(Loc.Get("dungeon.no_story_progress"), started);

        town.CompleteStage(Pip, 1, "forgive");
        const string marcus = "Marcus_WoundedSoldier";
        town.CompleteStage(marcus, 0);
        town.CompleteStage(marcus, 1);
        town.CompleteStage(marcus, 2, "kill");
        town.CompleteStage(marcus, -1);
        for (int stage = 0; stage <= 3; stage++)
            town.CompleteStage("Ezra_DyingProphet", stage);
        town.CompleteStage("Elena_GrievingMother", 0);
        var saved = town.Serialize();
        town.Reset();
        town.Deserialize(saved);
        var loaded = await Render(dungeon, "ShowTownStoriesProgress");
        var completeKey = screenReader ? "dungeon.story_complete_sr" : "dungeon.story_complete";
        var failedKey = screenReader ? "dungeon.story_failed_sr" : "dungeon.story_failed";
        Assert.Contains(Loc.Get(completeKey, Loc.Get("npc_story.pip.name")), loaded);
        Assert.Contains(Loc.Get(completeKey, Loc.Get("npc_story.ezra.name")), loaded);
        Assert.Contains(Loc.Get(failedKey, Loc.Get("npc_story.marcus.name")), loaded);
        Assert.Contains(Loc.Get(partialKey, Loc.Get("npc_story.elena.name"), 1, 4), loaded);
        Assert.DoesNotContain("Not started", loaded);
    }

    [Fact]
    public async Task JournalRecognizesFirstSealSaveAndBothFinalChapters()
    {
        var story = StoryProgressionSystem.Instance;
        story.RestoreProgress((int)StoryChapter.TheFirstSeal, 0, null);
        story.CollectedSeals.Add(SealType.Creation);
        var dungeon = new DungeonLocation();
        var journal = await Render(dungeon, "ShowStoryJournal");
        Assert.Contains(Loc.Get("dungeon.chapter_first_seal"), journal);
        var method = typeof(DungeonLocation).GetMethod("GetChapterName", Private)!;
        foreach (var lang in new[] { "en", "es", "fr", "hu", "it", "zh" })
        {
            GameConfig.Language = lang;
            foreach (var chapter in Enum.GetValues<StoryChapter>())
            {
                var name = (string)method.Invoke(dungeon, new object[] { chapter })!;
                Assert.NotEqual(Loc.Get("dungeon.chapter_unknown"), name);
                Assert.DoesNotContain("dungeon.chapter_", name);
                if (chapter is StoryChapter.TheFinalConfrontation or StoryChapter.FinalConfrontation)
                    Assert.Equal(Loc.Get("dungeon.chapter_final"), name);
            }
        }
    }
}
