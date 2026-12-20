using System.Reflection;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BuffCountdown1321_StatusShowsTheActualDuration(int left)
    {
        using var lang = Loc.RenderLanguage("en");
        lead.Context!.InitializeSystems();
        var who = result.Player;
        who.SongBuffType = 4;
        who.SongBuffValue = 0.1f;
        who.HerbBuffType = 2;
        who.FoodBuffType = 3;
        who.WellRestedBonus = 0.11f;
        who.SongBuffCombats = who.HerbBuffCombats = who.FoodBuffCombats = who.WellRestedCombats = left;
        string shown = await TempleScreen1321(new string('\n', 25), true);
        string count = left == 1 ? "(1 combat)" : "(2 combats)";
        foreach (string name in new[] { Loc.Get("music_shop.song_hymn"), Loc.Get("base.buff_food_iron_rations"), "Well-Rested" })
            Assert.Contains(shown.Split('\n'), row => row.Contains(name) && row.Contains(count));
        Assert.DoesNotContain("1 combats", shown);
        Assert.Equal(left, who.SongBuffCombats);
        Assert.Equal(left, who.FoodBuffCombats);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Days1321_LoginMilestoneDoesNotChangeTheDailyGift(int day)
    {
        using var lang = Loc.RenderLanguage("en");
        var game = new GameEngine();
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(["", ""]), output);
        typeof(GameEngine).GetField("terminal", Private)!.SetValue(game, terminal);
        var login = typeof(GameEngine).GetMethod("ProcessLoginStreak", Private)!;
        var who = result.Player;
        who.LoginStreak = day - 1;
        who.LastLoginDate = day == 1 ? "" : DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");
        long gold = who.Gold;
        await (Task)login.Invoke(game, new object[] { who })!;
        await (Task)login.Invoke(game, new object[] { who })!;
        string shown = Town1310Tests.Plain(terminal, output);
        Assert.Equal(day, who.LoginStreak);
        Assert.Equal(500, who.Gold - gold);
        Assert.Contains(day == 1 ? Loc.Get("engine.next_milestone", 3, 2) :
            Loc.Get("engine.next_milestone_tomorrow", 3), shown);
        Assert.DoesNotContain("1 days away", shown);
    }
}
