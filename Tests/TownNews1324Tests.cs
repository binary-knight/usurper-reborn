using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: shared pieces of the talk, news and inn tests: a location with a hero and a script, and the language.</summary>
internal static class Talk1324
{
    internal const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    internal static readonly string[] Langs = { "en", "es", "fr", "hu", "it", "zh" };

    internal sealed class Screen
    {
        public MemoryStream Output = new();
        public TerminalEmulator Term = null!;
        public string Text
        {
            get
            {
                Term.StreamWriterInternal?.Flush();
                return Regex.Replace(Encoding.UTF8.GetString(Output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
            }
        }
        /// <summary>The text on one line, so a wrapped sentence can be looked for.</summary>
        public string Flat => Flatten(Text);
    }

    internal static string Flatten(string text) => Regex.Replace(text, @"\s+", " ");

    internal static Screen At(BaseLocation place, Character hero, params string[] lines)
    {
        var s = new Screen();
        // a line typed by the player ends the row of its prompt
        s.Term = new TerminalEmulator(new LineStream(lines, _ => { s.Term.StreamWriterInternal?.Flush(); s.Output.WriteByte((byte)'\n'); }), s.Output);
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(place, s.Term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(place, hero);
        return s;
    }

    internal static async Task Call(object target, Type declaring, string method, params object[] args)
    {
        try { if (declaring.GetMethod(method, F | BindingFlags.Public)!.Invoke(target, args) is Task t) await t; }
        catch (LocationExitException) { }
    }

    internal static Player Hero(int level = 12) => new()
    {
        Name1 = "talk_hero", Name2 = "Talk Hero", AI = CharacterAI.Human, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
        Level = level, HP = 500, MaxHP = 500, BaseMaxHP = 500, Mental = 80, MentalHintShown = true, Gold = 1000,
    };

    internal static NPC Townsman(string name, CharacterSex sex = CharacterSex.Male) => new()
    {
        ID = "npc_talk_" + name.Replace(' ', '_'), Name1 = name, Name2 = name, Sex = sex, Race = CharacterRace.Human,
        Class = CharacterClass.Warrior, Level = 10, HP = 100, MaxHP = 100, CurrentLocation = "Main Street", Memory = new MemorySystem(),
    };

    internal static async Task InLanguage(string lang, Func<Task> body)
    {
        var (prev, sr, compact, art) = (GameConfig.Language, GameConfig.ScreenReaderMode, GameConfig.CompactMode, GameConfig.DisableCharacterMonsterArt);
        bool pacing = Pacing.Disabled;
        try
        {
            GameConfig.Language = lang; GameConfig.ScreenReaderMode = false; GameConfig.CompactMode = false;
            GameConfig.DisableCharacterMonsterArt = true; Pacing.Disabled = true;
            await body();
        }
        finally
        {
            GameConfig.Language = prev; GameConfig.ScreenReaderMode = sr; GameConfig.CompactMode = compact;
            GameConfig.DisableCharacterMonsterArt = art; Pacing.Disabled = pacing;
        }
    }

    /// <summary>Runs the body with exactly this news of today and this news file, both put back afterwards.</summary>
    internal static async Task WithNews(IEnumerable<string> today, IEnumerable<string> file, Func<Task> body)
    {
        var news = NewsSystem.Instance;
        var cache = (List<string>)typeof(NewsSystem).GetField("_todaysNews", F)!.GetValue(news)!;
        var path = typeof(NewsSystem).GetField("_newsFilePath", F)!;
        var (savedPath, saved) = ((string)path.GetValue(news)!, cache.ToList());
        string own = Path.Combine(Path.GetTempPath(), $"news-1324-{Guid.NewGuid():N}.txt");
        File.WriteAllLines(own, file);
        try
        {
            cache.Clear(); cache.AddRange(today);
            path.SetValue(news, own);
            await body();
        }
        finally { cache.Clear(); cache.AddRange(saved); path.SetValue(news, savedPath); }
    }

    /// <summary>Every row in 79 columns; the frame of a full box, 80 wide on every talk screen, is not looked at.</summary>
    internal static void RowsFit(string text, string what)
    {
        foreach (var row in text.Split('\n').Where(r => r.Length == 0 || !"\u2554\u2551\u255a".Contains(r[0])))
            TextWidth.Width(row.TrimEnd()).Should().BeLessThanOrEqualTo(79, $"{what}: \"{row}\"");
    }
}

/// <summary>
/// 1.3.24: the town news is on the street menu from level 1; the Inn's gossip tells of killings and of the throne,
/// keeps names as they are written and still tells of weddings.
/// </summary>
[Collection("SharedGameSingletons")]
public class TownNews1324Tests
{
    private const string Killer = "Wilhelmina Thornbury", Victim = "Xavier Stormwind";

    // ---------- the menu ----------

    [Theory]
    [InlineData("visual")] [InlineData("screenreader")] [InlineData("bbs")]
    public async Task Level1_TheClassicStreetShowsTheNews_InEveryLanguage_AndNotTheWorldEvents(string mode)
    {
        foreach (var lang in Talk1324.Langs)
            await Talk1324.InLanguage(lang, () =>
            {
                string menu = ClassicMainStreetLayout1114Tests.RenderClassic(1, false, mode);
                menu.Should().Contain(mode == "screenreader" ? "  N - " : "[N]", lang);
                menu.Should().NotContain(mode == "screenreader" ? "  $ - " : "[$]", "World Events still open at level 3");
                Talk1324.RowsFit(string.Join("\n", menu.Split('\n').Where(r => r.Contains(Loc.Get("menu.action.news")))), $"the news row, {lang} {mode}");
                return Task.CompletedTask;
            });
    }

    [Fact]
    public void Level1_TheDistrictStreetShowsTheNews_AndLevel3NamesOnlyWhatIsNew()
    {
        var one = new MainStreetLocation.StreetView(1, false, false);
        MainStreetLocation.PlacesIn(MainStreetLocation.StreetGroup.NoticeBoard, one).Select(e => e.Key).Should().Equal("N");
        MainStreetLocation.MainStreetLines(one, 0).Select(l => l.Key).Should().Contain("N");

        foreach (bool districts in new[] { true, false })
        {
            var hero = new Character { Name1 = "Rise", Name2 = "Rise", Level = 1, DistrictsMainStreet = districts };
            MainStreetLocation.TakeTierUnlockAnnouncement(hero);
            hero.Level = GameConfig.MenuTier2Level;
            string told = string.Join("\n", MainStreetLocation.TakeTierUnlockAnnouncement(hero));
            told.Should().Contain(Loc.Get("menu.action.world_events")).And.NotContain(Loc.Get("menu.action.news"), "it was open before");
        }
    }

    // ---------- what counts as gossip ----------

    /// <summary>The news a writer of that language leaves, by the text it is written from.</summary>
    private static (string Key, string Line)[] KillingsAndThrone(string lang) => new (string Key, object[] Args)[]
    {
        ("news.death", new object[] { Victim, Killer, "Main Street" }),
        ("street_encounter.news.murdered", new object[] { Killer, Victim }),
        ("worldsim.news_permadeath", new object[] { Victim, Killer }),
        ("street_encounter.news.throne_seized", new object[] { Killer, Victim }),
        ("castle.news_throne_seized", new object[] { Killer, Loc.GetIn(lang, "castle.queen") }),
        ("castle.news_throne_claimed", new object[] { Killer, Loc.GetIn(lang, "castle.queen") }),
        ("castle.news_crowned_king", new object[] { Victim }),
        ("castle.news_crowned_queen", new object[] { Killer }),
        ("castle.news_heir_ascended_king", new object[] { Victim }),
        ("castle.news_heir_ascended_queen", new object[] { Killer }),
        ("challenge.news_king_defeated", new object[] { Killer, Loc.GetIn(lang, "castle.king"), Victim }),
        ("challenge.news_empty_throne", new object[] { Killer, Loc.GetIn(lang, "castle.queen"), Killer }),
    }.Select(t => (t.Key, "[12:00] \u2020 " + Loc.GetIn(lang, t.Key, t.Args))).ToArray();

    [Fact]
    public async Task EachKillingAndThroneText_IsGossip_ToAReaderOfItsLanguage()
    {
        foreach (var lang in Talk1324.Langs)
            foreach (var (key, line) in KillingsAndThrone(lang))
                await Talk1324.InLanguage(lang, () => Talk1324.WithNews(new[] { line }, Array.Empty<string>(), () =>
                {
                    NewsSystem.Instance.GetRecentGossip().Should().Equal(new[] { line }, $"{key} in {lang}");
                    return Task.CompletedTask;
                }));
    }

    [Fact]
    public async Task OrdinaryFightsAndDecrees_AreStillNoGossip()
    {
        foreach (var lang in Talk1324.Langs)
        {
            var dull = new[]
            {
                Loc.GetIn(lang, "worldsim.news_monster_slain", Killer, "Wolf", 3, 20), Loc.GetIn(lang, "team.news_defeated", Killer, Victim),
                Loc.GetIn(lang, "street_encounter.news.throne_guards", Killer, Victim), Loc.GetIn(lang, "castle.news_guards_defeated", Killer),
            };
            await Talk1324.InLanguage(lang, () => Talk1324.WithNews(dull, Array.Empty<string>(), () =>
            {
                NewsSystem.Instance.GetRecentGossip().Should().BeEmpty(lang);
                return Task.CompletedTask;
            }));
        }
    }

    // ---------- the Inn's screen ----------

    private static async Task<string> InnGossip()
    {
        var inn = new InnLocation();
        var screen = Talk1324.At(inn, Talk1324.Hero(), "", "");
        await Talk1324.Call(inn, typeof(InnLocation), "ListenToRumors");
        return screen.Text;
    }

    [Fact]
    public async Task AWedding_IsStillTold_AmongManyKillings()
    {
        foreach (var lang in Talk1324.Langs)
        {
            string wedding = Loc.GetIn(lang, "news.marriage", "Brenna Ashfall", "Corin Vale", Loc.GetIn(lang, "news.place_church"));
            var today = new List<string> { "[10:00] \u2665 " + wedding };
            today.AddRange(Enumerable.Range(1, 9).Select(i => $"[11:0{i}] \u2020 " + Loc.GetIn(lang, "news.death", $"Victim{i}", Killer, "Main Street")));
            await Talk1324.InLanguage(lang, () => Talk1324.WithNews(today, Array.Empty<string>(), async () =>
            {
                string text = await InnGossip();
                text.Should().ContainEquivalentOf("Brenna Ashfall", lang);
                Regex.Matches(text, "ictim[1-9]").Select(m => "V" + m.Value).Should().BeEquivalentTo(new[] { "Victim8", "Victim9" }, $"the two newest deaths, {lang}");
            }));
        }
    }

    [Fact]
    public async Task ANaturalDeath_CountsAsADeathToo()
    {
        var today = Enumerable.Range(1, 5).Select(i => "[11:00] " + Loc.GetIn("en", "worldsim.news_natural_death", $"Elder{i}", 90)).ToList();
        await Talk1324.InLanguage("en", () => Talk1324.WithNews(today, Array.Empty<string>(), async () =>
            Regex.Matches(await InnGossip(), "lder[1-9]").Count.Should().Be(2)));
    }

    [Fact]
    public async Task TodaysGossip_ComesBeforeOlderGossipFromTheFile()
    {
        string Parting(string who) => "[09:00] " + Loc.GetIn("en", "news.divorce", who, "Corin Vale");
        await Talk1324.InLanguage("en", () => Talk1324.WithNews(new[] { Parting("Today1"), Parting("Today2") },
            Enumerable.Range(1, 9).Select(i => Parting($"Older{i}")).Append(Parting("Today1")), () =>
            {
                NewsSystem.Instance.GetRecentGossip().Should().Equal(Parting("Older8"), Parting("Older9"), Parting("Today1"), Parting("Today2"));
                return Task.CompletedTask;
            }));
    }

    [Fact]
    public async Task Names_KeepTheirCapital_AndEveryRowFits()
    {
        foreach (var lang in Talk1324.Langs)
        {
            var today = new[]
            {
                "[12:00] \u2620 " + Loc.GetIn(lang, "street_encounter.news.murdered", Killer, Victim),
                "[12:01] \u2665 " + Loc.GetIn(lang, "news.divorce", "Brenna Ashfall of the Northern Reach", "Corin Vale of the Southern Isles"),
                "[12:02] " + Loc.GetIn(lang, "castle.news_heir_ascended_king", Victim),
            };
            await Talk1324.InLanguage(lang, () => Talk1324.WithNews(today, Array.Empty<string>(), async () =>
            {
                for (int i = 0; i < 12; i++)   // the words before each line are drawn by lot, and their length differs
                {
                    string text = await InnGossip();
                    string flat = Talk1324.Flatten(text);
                    if (lang != "zh") foreach (var line in today) flat.Should().Contain(line.Substring(line.IndexOf(line.First(char.IsLetter))) + "\"", lang);
                    else flat.Should().Contain(Killer).And.Contain("Brenna");
                    Talk1324.RowsFit(text, lang);
                }
            }));
        }
    }
}
