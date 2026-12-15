using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.Locations;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class TownGuidance1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string oldLanguage = GameConfig.Language;
    private readonly bool oldReader = GameConfig.ScreenReaderMode;
    private readonly bool oldPacing = Pacing.Disabled;
    private readonly MemoryStream output = new();
    private readonly Character player = new()
    {
        Name1 = "reader", Name2 = "Reader", AI = CharacterAI.Human, Level = 14,
        Class = CharacterClass.Cleric, Race = CharacterRace.Dwarf, ScreenReaderMode = true,
        Mental = 100, Loyalty = 52, HP = 123, MaxHP = 234, Gold = 55, BankGold = 6543
    };
    private readonly TerminalEmulator terminal;

    public TownGuidance1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
        GameConfig.ScreenReaderMode = true;
        terminal = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 20)), output);
    }

    public void Dispose()
    {
        GameConfig.Language = oldLanguage;
        GameConfig.ScreenReaderMode = oldReader;
        Pacing.Disabled = oldPacing;
    }

    private string Text()
    {
        terminal.StreamWriterInternal!.Flush();
        string text = Encoding.UTF8.GetString(output.ToArray());
        return Regex.Replace(text, "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");
    }

    private void Bind(BaseLocation location)
    {
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(location, terminal);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(location, player);
    }

    [Theory]
    [InlineData("en", "simulated")]
    [InlineData("es", "simuladas")]
    [InlineData("fr", "simulés")]
    [InlineData("hu", "szimulált")]
    [InlineData("it", "simulati")]
    [InlineData("zh", "模拟数据")]
    public async Task ChurchFigures_IdentifyOnlyTheMonthlyTotalsAsSimulated(string lang, string label)
    {
        GameConfig.Language = lang;
        player.BlessingsReceived = 13;
        var church = new ChurchLocation();
        Bind(church);
        await (Task)typeof(ChurchLocation).GetMethod("DisplayChurchRecords", Private)!.Invoke(church, null)!;
        var rows = Text().Split('\n').Select(line => line.Trim()).ToList();
        var history = rows.IndexOf(Loc.Get("church.records_history").Trim());
        var personal = rows.IndexOf(Loc.Get("church.records_blessings", 13).Trim());
        var monthly = rows.Single(line => line.Contains(label));
        monthly.Length.Should().BeLessThanOrEqualTo(79);
        history.Should().BeGreaterThanOrEqualTo(0);
        personal.Should().BeGreaterThan(history).And.BeLessThan(rows.IndexOf(monthly));
        rows[rows.IndexOf(monthly) + 1].Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("en", "DisplayLocation", 247, "alignment.neutral")]
    [InlineData("en", "DisplayLocationSR", 252, "alignment.neutral")]
    [InlineData("en", "DisplayLocationBBS", 399, "alignment.neutral")]
    [InlineData("en", "DisplayChurchRecords", 400, "alignment.good")]
    [InlineData("hu", "DisplayLocation", 399, "alignment.neutral")]
    [InlineData("hu", "DisplayLocationSR", 400, "alignment.good")]
    [InlineData("hu", "DisplayLocationBBS", 247, "alignment.neutral")]
    [InlineData("hu", "DisplayChurchRecords", 252, "alignment.neutral")]
    public async Task Church_ShowsTheBishopsViewAndTheCharacterSheetThresholds(string lang, string method, int points, string expected)
    {
        GameConfig.Language = lang;
        GameConfig.ScreenReaderMode = player.ScreenReaderMode = method == "DisplayLocationSR";
        player.Chivalry = points;
        player.Darkness = 0;
        var church = new ChurchLocation();
        Bind(church);
        if (typeof(ChurchLocation).GetMethod(method, Private)!.Invoke(church, null) is Task records)
            await records;
        var rows = Text().Split('\n');
        string bishop = lang == "en" ? "Bishop's view" : "A püspök szerint";
        var view = rows.Single(row => row.Contains(bishop));
        view.Should().Contain(Loc.Get("church.align_saintly"));
        view.Length.Should().BeLessThanOrEqualTo(79);
        rows.Select(row => row.Trim()).Should().Contain($"{Loc.Get("ui.alignment")}: {Loc.Get(expected)}");
        player.Chivalry.Should().Be(points);
        player.Darkness.Should().Be(0);
    }

    [Theory]
    [InlineData("en", "Good deeds left today: 0", "Evil deeds left today: 3")]
    [InlineData("hu", "Ma még ennyi jótettet tehetsz: 0", "Ma még ennyi gonosztettet tehetsz: 3")]
    public async Task Temple_ShowsTheActionsStillAvailable(string lang, string good, string evil)
    {
        GameConfig.Language = lang;
        player.Chivalry = 250;
        player.Darkness = 1;
        player.ChivNr = 0;
        player.DarkNr = 3;
        var temple = new TempleLocation();
        Bind(temple);
        await (Task)typeof(TempleLocation).GetMethod("DisplayPlayerStatus", Private)!.Invoke(temple, null)!;
        Text().Should().Contain(good).And.Contain(evil);
    }

    [Theory]
    [InlineData("T", "home.no_trophy_room")]
    [InlineData("D", "home.no_chest")]
    [InlineData("W", "home.no_chest")]
    [InlineData("L", "home.no_chest")]
    [InlineData("A", "home.no_herb_garden")]
    public async Task Home_RefersToTheRealRenovationsKey(string choice, string key)
    {
        var home = new HomeLocation();
        Bind(home);
        foreach (var language in new[] { "en", "hu", "es", "fr", "it", "zh" })
        {
            GameConfig.Language = language;
            var label = Loc.Get("home.upgrades");
            var row = Loc.Get(key, label);
            row.Should().Contain("U").And.Contain(label);
            if (language == "en" || language == "hu") row.Length.Should().BeLessThanOrEqualTo(79);
            await (Task)typeof(HomeLocation).GetMethod("ProcessChoice", Private)!.Invoke(home, new[] { choice })!;
            Regex.Replace(Text(), @"\s+", " ").Should().Contain(row);
        }
    }

    [Theory]
    [InlineData("en", "Other features: wooden crate.")]
    [InlineData("hu", "További felszerelés: faláda.")]
    public void Extras_RenderOneChestAndWrapTheCompleteList(string language, string expected)
    {
        GameConfig.Language = language;
        var home = new HomeLocation();
        Bind(home);
        string key = Guid.NewGuid().ToString("N");
        typeof(HomeLocation).GetField("playerKey", Private)!.SetValue(home, key);
        HomeLocation.PlayerChests.Add(key, new());
        try
        {
            player.ChestLevel = 1;
            var render = typeof(HomeLocation).GetMethod("DisplayLocation", Private)!;
            render.Invoke(home, null);
            Text().Should().Contain(expected);
            output.SetLength(0);
            player.ChestLevel = 5;
            player.GardenLevel = 5;
            player.HasStudy = player.HasServants = true;
            render.Invoke(home, null);
            string list = Text();
            string label = expected.Split(':')[0];
            list.Should().Contain(label);
            string block = list.Substring(list.IndexOf(label, StringComparison.Ordinal)).Split("\n\n")[0];
            string joined = Regex.Replace(block, @"\s+", " ");
            joined.Should().Contain(Loc.Get("home.extra_study")).And.Contain(Loc.Get("home.extra_servants"));
            foreach (string row in block.Split('\n')) row.Length.Should().BeLessThanOrEqualTo(79);
        }
        finally
        {
            HomeLocation.PlayerChests.Remove(key);
        }
    }

    [Theory]
    [InlineData(1, 0, "home.rest_straw")]
    [InlineData(0, 1, "home.rest_cot")]
    [InlineData(4, 2, "home.rest_wooden")]
    [InlineData(0, 5, "home.rest_comfort")]
    public async Task Rest_DescribesTheBedAndKeepsTheQuartersRecovery(int quarters, int bed, string message)
    {
        player.HomeLevel = quarters;
        player.BedLevel = bed;
        player.HP = 1;
        player.MaxHP = 1000;
        var home = new HomeLocation();
        Bind(home);
        var rest = typeof(HomeLocation).GetMethod("DoRest", Private)!;
        await (Task)rest.Invoke(home, null)!;
        Text().Should().Contain(Loc.Get(message));
        player.HomeRestsToday.Should().Be(1);
        player.HP.Should().Be(1 + GameConfig.GetRestRecoveryAmount(1000, 1, GameConfig.HomeRecoveryPercent[quarters]));

        player.HomeRestsToday = GameConfig.HomeRestsPerDay[quarters];
        await (Task)rest.Invoke(home, null)!;
        Text().Should().Contain(Loc.Get(bed == 0 ? "home.rest_straw_uncomfort" : "home.rest_maxed"));
    }

    [Theory]
    [InlineData("en", "rank points: 100")]
    [InlineData("hu", "rangpont: 100")]
    public async Task Faction_RankPointsAndStandingAreSeparate(string lang, string points)
    {
        GameConfig.Language = lang;
        var field = typeof(FactionSystem).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = field.GetValue(null);
        try
        {
            var faction = new FactionSystem();
            var data = faction.Serialize();
            data.PlayerFaction = (int)Faction.TheFaith;
            data.FactionRank = 1;
            data.FactionReputation = 100;
            data.FactionStanding[(int)Faction.TheFaith] = 303;
            faction.Deserialize(data);
            var inn = new InnLocation();
            Bind(inn);
            await (Task)typeof(BaseLocation).GetMethod("ShowStatus", Private)!.Invoke(inn, null)!;
            var rows = Text().Split('\n');
            var label = Loc.Get("faction.name_faith");
            rows.Single(row => row.Contains(points)).Should().Contain(label).And.Contain(faction.GetCurrentRankTitle());
            rows.Should().Contain(row => row.Contains(label) && row.Contains("303"));
        }
        finally
        {
            field.SetValue(null, previous);
        }
    }
}
