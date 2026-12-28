using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using UsurperRemake.Utils;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: the Inn's night is told in the order it happens; the wait for the evening ends in the evening; the street
/// goes by the same clock; Seth Able wakes on a new day; the bartender has more than one thing to say; the bandits
/// Aldric fights off do come in.
/// </summary>
[Collection("SharedGameSingletons")]
public class InnNight1324Tests
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo Online = ClassicMainStreetLayout1114Tests.OnlineFlag;
    private static readonly FieldInfo DayField = typeof(DailySystemManager).GetField("currentDay", F)!;

    private static FieldInfo Day(string name) => typeof(DailySystemManager).GetField(name, F)!;

    /// <summary>Everything the day's clock and the shared engine hold is put back after the body.</summary>
    private static async Task WithDay(Func<Task> body)
    {
        var dsm = DailySystemManager.Instance;
        var engine = GameEngine.Instance;
        var fields = new[] { "currentDay", "lastResetTime", "lastAutoSave", "autoSaveEnabled", "terminal", "_lastDisplayedPeriod" }.Select(Day).ToArray();
        var saved = fields.Select(f => f.GetValue(dsm)).ToArray();
        var (player, session, online, story) = (engine.CurrentPlayer, engine.SessionCurrentDay, Online.GetValue(null), StoryProgressionSystem.Instance.CurrentGameDay);
        var periodic = typeof(GameEngine).GetField("lastPeriodicCheck", F)!;
        var check = periodic.GetValue(engine);
        var shared = typeof(TerminalEmulator).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
        var term = shared.GetValue(null);
        try
        {
            Day("autoSaveEnabled").SetValue(dsm, false);
            periodic.SetValue(engine, DateTime.Now.AddHours(1));   // the world's own upkeep is no part of these tests
            await body();
        }
        finally
        {
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(dsm, saved[i]);
            engine.CurrentPlayer = player; engine.SessionCurrentDay = session; Online.SetValue(null, online);
            StoryProgressionSystem.Instance.CurrentGameDay = story;
            periodic.SetValue(engine, check); shared.SetValue(null, term);
        }
    }

    /// <summary>A screen that also receives what the daily reset writes, as in a single player game.</summary>
    private static Talk1324.Screen SharedScreen(BaseLocation place, Character hero, params string[] lines)
    {
        var screen = Talk1324.At(place, hero, lines);
        typeof(TerminalEmulator).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, screen.Term);
        Day("terminal").SetValue(DailySystemManager.Instance, (TerminalUI)screen.Term);
        return screen;
    }

    // ---------- the night at the Inn ----------

    [Theory]
    [InlineData(0f)]
    [InlineData(4f)]
    public async Task TheNight_IsToldAsleepThenDreamThenNewDayThenAwake_AndNamesTheDayOnce(float murder)
    {
        foreach (var lang in Talk1324.Langs)
            await Talk1324.InLanguage(lang, () => WithDay(async () =>
            {
                Online.SetValue(null, false);
                DreamSystem.Instance.ExperiencedDreams.Clear();   // so that this night has a dream to tell
                DayField.SetValue(DailySystemManager.Instance, 7341);
                var hero = Talk1324.Hero(12);
                hero.GameTimeMinutes = 22 * 60; hero.HP = 100; hero.MurderWeight = murder;
                GameEngine.Instance.CurrentPlayer = hero;
                var inn = new InnLocation();
                var screen = SharedScreen(inn, hero, "", "", "", "", "", "");
                await Talk1324.Call(inn, typeof(InnLocation), "SleepAtInn");
                string text = screen.Text;

                int At(string key)
                {
                    int i = text.IndexOf(Loc.Get(key), StringComparison.Ordinal);
                    i.Should().BeGreaterThan(0, $"{key} is shown, {lang}: {text}");
                    return i;
                }
                Regex.Matches(text, "7342").Count.Should().Be(1, $"the new day is named once, {lang}: {text}");
                int day = text.IndexOf("7342", StringComparison.Ordinal);
                int awake = murder > 0 ? text.IndexOf("75%", StringComparison.Ordinal) : At("inn.sleep_refreshed");
                At("inn.sleep_settle_in").Should().BeLessThan(At("inn.sleep_drift_off"), lang);
                At("inn.sleep_drift_off").Should().BeLessThan(At("inn.sleep_dreams_unfold"), lang);
                At("inn.sleep_dreams_unfold").Should().BeLessThan(day, lang);
                day.Should().BeLessThan(awake, $"waking comes last, {lang}");
                if (murder > 0) At("inn.sleep_dark_memories").Should().BeInRange(At("inn.sleep_drift_off"), day, lang);
                hero.GameTimeMinutes.Should().Be(GameConfig.DayStartHour * 60);
                hero.HP.Should().Be(murder > 0 ? 400 : 500, "the night heals as it did");
            }));
    }

    // ---------- the wait for the evening ----------

    [Fact]
    public async Task TheWait_EndsInTheEvening_SaysSoOnce_AndTheNightIsStillAnnounced()
    {
        foreach (var lang in Talk1324.Langs)
            await Talk1324.InLanguage(lang, () => WithDay(async () =>
            {
                Online.SetValue(null, false);
                var dsm = DailySystemManager.Instance;
                var hero = Talk1324.Hero();
                hero.GameTimeMinutes = 9 * 60;
                dsm.CheckTimeTransition(hero);
                var inn = new InnLocation();
                var screen = SharedScreen(inn, hero, "");
                await dsm.WaitUntilEvening(hero, screen.Term);

                hero.GameTimeMinutes.Should().Be(GameConfig.RestAvailableHour * 60);
                DailySystemManager.CanRestForNight(hero).Should().BeTrue();
                screen.Text.Should().Contain(Loc.Get("daily.already_late_enough")).And.NotContain(Loc.Get("daily.night_fallen_rest"), lang);
                dsm.CheckTimeTransition(hero).Should().BeNull($"the evening the wait ended in is not announced again, {lang}");
                hero.GameTimeMinutes = 21 * 60;
                dsm.CheckTimeTransition(hero).Should().Be(Loc.Get("daily.surface_night"), lang);
            }));
    }

    [Fact]
    public Task TheStreet_NamesTheTimeOfDayTheClockShows_AtEveryHour() => Talk1324.InLanguage("en", () => WithDay(() =>
    {
        Online.SetValue(null, false);
        var street = new MainStreetLocation();
        var hero = Talk1324.Hero();
        Talk1324.At(street, hero);
        for (int hour = 0; hour < 24; hour++)
        {
            hero.GameTimeMinutes = hour * 60;
            string expected = DailySystemManager.GetTimeOfDay(hero) switch
            {
                DailySystemManager.GameTimePeriod.Dawn or DailySystemManager.GameTimePeriod.Morning => "main_street.time_morning",
                DailySystemManager.GameTimePeriod.Afternoon => "main_street.time_afternoon",
                DailySystemManager.GameTimePeriod.Evening => "main_street.time_evening",
                _ => "main_street.time_night",
            };
            typeof(MainStreetLocation).GetMethod("GetTimeOfDay", F)!.Invoke(street, null).Should().Be(Loc.Get(expected), $"at {hour}:00");
        }
        return Task.CompletedTask;
    }));

    // ---------- Seth Able ----------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Seth_StaysOutTheDayHeIsBeaten_AndIsBackTheNextDay(bool online) => Talk1324.InLanguage("en", () => WithDay(async () =>
    {
        Online.SetValue(null, online);
        void SetDay(int day)
        {
            // online the shared clock is another session's: only the session's own day counts
            DayField.SetValue(DailySystemManager.Instance, online ? 900 : day);
            GameEngine.Instance.SessionCurrentDay = online ? day : 900;
        }
        var hero = Talk1324.Hero(18);
        hero.HP = hero.MaxHP = hero.BaseMaxHP = 50000; hero.Strength = hero.BaseStrength = 5000; hero.WeapPow = 5000; hero.MKills = 1;
        hero.Dexterity = hero.BaseDexterity = 200; hero.Agility = hero.BaseAgility = 200; hero.Stamina = hero.BaseStamina = 200;
        hero.CombatSpeed = CombatSpeed.Instant;
        var inn = new InnLocation();

        async Task<string> Challenge(params string[] lines)
        {
            var screen = Talk1324.At(inn, hero, lines);
            try { await (Task)typeof(InnLocation).GetMethod("ChallengeSethAble", F)!.Invoke(inn, null)!; }
            catch (IOException) { }
            return screen.Text;
        }
        string Room()
        {
            var screen = Talk1324.At(inn, hero);
            typeof(InnLocation).GetMethod("DisplayLocation", F)!.Invoke(inn, null);
            return screen.Text;
        }

        SetDay(5);
        Room().Should().Contain(Loc.Get("inn.desc_seth_hunched"));
        await Challenge(new[] { "Y" }.Concat(Enumerable.Repeat("A", 10)).Concat(Enumerable.Repeat("N", 30)).ToArray());
        hero.SethDefeatsTotal.Should().Be(1, "the scripted hero wins");
        (await Challenge("N")).Should().Contain(Loc.Get("inn.seth_passed_out"), "the rest of the day he is out");
        Room().Should().NotContain(Loc.Get("inn.desc_seth_hunched"), "nor is he seen on his stool");

        SetDay(6);
        Room().Should().Contain(Loc.Get("inn.desc_seth_hunched"), "a new day");
        (await Challenge("N")).Should().Contain(Loc.Get("inn.seth_coward")).And.NotContain(Loc.Get("inn.seth_passed_out"));
        SetDay(7);
        (await Challenge("N")).Should().Contain(Loc.Get("inn.seth_coward"), "and every day after");
    }));

    // ---------- the bartender ----------

    private static async Task<List<string>> AskBartender(Character hero, int times, string lang)
    {
        var inn = new InnLocation();
        var told = new List<string>();
        for (int i = 0; i < times; i++)
        {
            var screen = Talk1324.At(inn, hero, "", "");
            await Talk1324.Call(inn, typeof(InnLocation), "BartenderRumors");
            told.Add(screen.Text);
        }
        return told;
    }

    /// <summary>The first words of a sentence, enough to know it by when a long row wraps.</summary>
    private static string Key(string fact) => Talk1324.Flatten(fact).Substring(0, 24);

    [Fact]
    public async Task TheBartender_SpeaksOfTheGodFirst_ThenOfEverythingElseThatIsSo()
    {
        var spawn = NPCSpawnSystem.Instance.ActiveNPCs;
        var dead = Talk1324.Townsman("Xavier Stormwind");
        dead.IsDead = true;
        var others = spawn.ToList();
        try
        {
            spawn.Clear(); spawn.Add(dead);
            CompanionSystem.Instance.ResetAllCompanions();
            CompanionSystem.Instance.GetCompanion(CompanionId.Mira)!.IsRecruited = true;
            foreach (var lang in Talk1324.Langs)
                await Talk1324.InLanguage(lang, async () =>
                {
                    StoryProgressionSystem.Instance.FullReset();
                    var hero = Talk1324.Hero(30);
                    hero.IsMarried = true; hero.SpouseName = "Brenna Ashfall";
                    var facts = new[] { Loc.Get("inn.bartender_rumor_floor25"), Loc.Get("inn.bartender_rumor_companion_mira"),
                                        Loc.Get("inn.bartender_rumor_married", "Brenna Ashfall"), Loc.Get("inn.bartender_rumor_death", "Xavier Stormwind") };
                    var told = await AskBartender(hero, 6, lang);
                    for (int i = 0; i < facts.Length; i++) Talk1324.Flatten(told[i]).Should().Contain(Key(facts[i]), $"{lang}, ask {i + 1}");
                    foreach (var fact in facts) Talk1324.Flatten(told[4]).Should().NotContain(Key(fact), "then a piece of tavern wisdom");
                    Talk1324.Flatten(told[5]).Should().Contain(Key(facts[0]), "and round again");
                    foreach (var screen in told) Talk1324.RowsFit(screen, lang);

                    // nothing to say but the god and the wisdom
                    CompanionSystem.Instance.GetCompanion(CompanionId.Mira)!.IsRecruited = false;
                    dead.IsDead = false;
                    var plain = (await AskBartender(Talk1324.Hero(30), 4, lang)).Select(Talk1324.Flatten).ToList();
                    plain.Count(t => t.Contains(Key(facts[0]))).Should().Be(2, "every other time");
                    foreach (var fact in facts.Skip(1)) plain.Should().OnlyContain(t => !t.Contains(Key(fact)), "what is not so is not said");
                    CompanionSystem.Instance.GetCompanion(CompanionId.Mira)!.IsRecruited = true;
                    dead.IsDead = true;
                });
        }
        finally
        {
            spawn.Clear(); spawn.AddRange(others);
            CompanionSystem.Instance.ResetAllCompanions();
            StoryProgressionSystem.Instance.FullReset();
        }
    }

    // ---------- the bandits ----------

    private sealed class NoStreetEncounter : Random
    {
        public override double NextDouble() => 0.999;
        public override int Next(int maxValue) => Math.Max(0, maxValue - 1);
        public override int Next(int min, int max) => Math.Max(min, max - 1);
    }

    /// <summary>Real entries into one Inn through BaseLocation.LocationLoop, each until its answers run out.</summary>
    private static async Task<List<string>> Enter(InnLocation inn, Func<Character> hero, int times)
    {
        var seen = new List<string>();
        for (int i = 0; i < times; i++)
        {
            var screen = Talk1324.At(inn, hero(), "");
            var loop = (Task)typeof(BaseLocation).GetMethod("LocationLoop", F)!.Invoke(inn, null)!;
            (await Task.WhenAny(loop, Task.Delay(30000))).Should().BeSameAs(loop, "the entry ends when the answers run out");
            try { await loop; } catch (Exception e) when (e is ConnectionClosedException or IOException or LocationExitException) { }
            seen.Add(screen.Text);
        }
        return seen;
    }

    private static async Task Quiet(Func<Task> body)
    {
        var random = typeof(StreetEncounterSystem).GetField("_random", F)!;
        var story = StoryProgressionSystem.Instance;
        try
        {
            random.SetValue(StreetEncounterSystem.Instance, new NoStreetEncounter());
            CompanionSystem.Instance.ResetAllCompanions();
            story.FullReset();
            story.SetStoryFlag("met_mysterious_stranger", true);
            await body();
        }
        finally { random.SetValue(StreetEncounterSystem.Instance, Random.Shared); CompanionSystem.Instance.ResetAllCompanions(); story.FullReset(); }
    }

    [Fact]
    public Task TheBandits_ComeInOnceASession_InEveryLanguage() => WithDay(() => Quiet(async () =>
    {
        Online.SetValue(null, false);
        foreach (var lang in Talk1324.Langs)
            await Talk1324.InLanguage(lang, async () =>
            {
                var seen = await Enter(new InnLocation(), () => Talk1324.Hero(12), 80);   // one entry in five
                var scenes = seen.Where(t => t.Contains(Loc.Get("inn.bandit.sitting_at_bar"))).ToList();
                scenes.Count.Should().Be(1, $"once in a session, {lang}");
                Talk1324.RowsFit(scenes[0].Substring(0, scenes[0].IndexOf(Loc.Get("inn.header"), StringComparison.Ordinal) is var end and > 0 ? end : scenes[0].Length), lang);
                Talk1324.Flatten(scenes[0]).Should().Contain(Talk1324.Flatten(Loc.Get("inn.bandit.patrons_scatter")), lang);
            });
    }));

    [Fact]
    public Task TheBandits_StayAway_BelowHisLevel_OrOnceAldricIsAtThePlayersSide() => WithDay(() => Quiet(() => Talk1324.InLanguage("en", async () =>
    {
        Online.SetValue(null, false);
        int level = CompanionSystem.Instance.GetCompanion(CompanionId.Aldric)!.RecruitLevel;
        (await Enter(new InnLocation(), () => Talk1324.Hero(level - 1), 60)).Should().OnlyContain(t => !t.Contains(Loc.Get("inn.bandit.sitting_at_bar")));
        CompanionSystem.Instance.GetCompanion(CompanionId.Aldric)!.IsRecruited = true;
        (await Enter(new InnLocation(), () => Talk1324.Hero(level + 5), 60)).Should().OnlyContain(t => !t.Contains(Loc.Get("inn.bandit.sitting_at_bar")));
    })));
}
