using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class PagePrompt1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly string language = GameConfig.Language;

    public void Dispose()
    {
        GameConfig.ScreenReaderMode = reader;
        GameConfig.Language = language;
    }

    private static async Task<string> ReadPages(string method, int pages)
    {
        int reads = 0;
        using var output = new MemoryStream();
        var input = new LineStream(Enumerable.Repeat("", pages - 1).Append("look").Append("unexpected"), _ => reads++);
        var term = new TerminalEmulator(input, output);
        if (method == "ShowHistory") await UsurperHistorySystem.Instance.ShowHistory(term);
        else
        {
            var engine = (GameEngine)RuntimeHelpers.GetUninitializedObject(typeof(GameEngine));
            typeof(GameEngine).GetField("terminal", Private)!.SetValue(engine, term);
            await (Task)typeof(GameEngine).GetMethod(method, Private)!.Invoke(engine, null)!;
        }
        Assert.Equal(pages, reads);
        term.StreamWriterInternal?.Flush();
        string text = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
        Assert.Equal("look", await term.GetInput(""));
        Assert.Equal(pages, reads);
        return text;
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("hu", true)]
    [InlineData("en", false)]
    [InlineData("fr", false)]
    [InlineData("it", true)]
    [InlineData("es", true)]
    [InlineData("zh", true)]
    public async Task Story_OnePromptForEachOfTheFourInputs(string lang, bool screenReader)
    {
        GameConfig.ScreenReaderMode = screenReader;
        GameConfig.Language = lang;
        string text = await ReadPages("ShowStoryIntroduction", 4);
        Assert.Equal(3, text.Split(Loc.Get("engine.press_enter")).Length - 1);
        Assert.Equal(1, text.Split(Loc.Get("engine.press_enter_return")).Length - 1);
        Assert.DoesNotContain(Loc.Get("ui.press_enter"), text);
    }

    [Theory]
    [InlineData("ShowHistory", 6)]
    [InlineData("ShowCredits", 1)]
    [InlineData("ShowBBSList", 1)]
    public async Task Return_OnePromptOnTheLastPage(string method, int pages)
    {
        GameConfig.ScreenReaderMode = true;
        GameConfig.Language = "en";
        string text = await ReadPages(method, pages);
        Assert.Equal(1, text.Split(Loc.Get("engine.press_enter_return")).Length - 1);
        Assert.Equal(pages - 1, text.Split(Loc.Get("ui.press_enter")).Length - 1);
    }
}
