using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.16: with server echo on (MUD clients, the web terminal), a typed emoji was echoed as two
/// replacement characters: the line read takes one UTF-16 unit at a time and flushed each half of
/// the surrogate pair on its own. Backspace also removed only half of it and erased one column.
/// </summary>
[Collection("SharedGameSingletons")]
public class EchoSurrogate1316Tests
{
    private static readonly byte[] Replacement = { 0xEF, 0xBF, 0xBD };

    private static async Task<(string line, byte[] echoed)> ReadLine(string typed)
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes(typed));
        var output = new MemoryStream();
        var t = new TerminalEmulator(input, output) { ServerEchoes = true };
        var read = typeof(TerminalEmulator).GetMethod("ReadLineInteractiveAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var task = (Task<string>)read.Invoke(t, new object[] { "" })!;
        (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10)))).Should().Be(task, "the line ends at the carriage return");
        string line = await task;
        t.StreamWriterInternal?.Flush();
        return (line, output.ToArray());
    }

    private static bool Has(byte[] hay, byte[] needle) =>
        Enumerable.Range(0, Math.Max(0, hay.Length - needle.Length + 1)).Any(i => hay.Skip(i).Take(needle.Length).SequenceEqual(needle));

    [Fact]
    public async Task AnEmoji_IsEchoedWhole_AndKeptInTheLine()
    {
        var (line, echoed) = await ReadLine("José \U0001F409\r");
        line.Should().Be("José \U0001F409");
        Has(echoed, Encoding.UTF8.GetBytes("\U0001F409")).Should().BeTrue("the dragon goes out as its own four UTF-8 bytes");
        Has(echoed, Replacement).Should().BeFalse("no half of the pair is echoed alone");
    }

    [Fact]
    public async Task Backspace_RemovesTheWholeEmoji_AndErasesItsTwoColumns()
    {
        var (line, echoed) = await ReadLine("A\U0001F409\u007f\r");
        line.Should().Be("A");
        Encoding.UTF8.GetString(echoed).Should().Contain("\b\b  \b\b", "the emoji took two columns");
        Has(echoed, Replacement).Should().BeFalse();
    }

    [Fact]
    public async Task Backspace_RemovesALetterWithItsCombiningAccent_InOnePress()
    {
        var (line, echoed) = await ReadLine("Zé\u007f\r");
        line.Should().Be("Z");
        Encoding.UTF8.GetString(echoed).Should().Contain("\b \b").And.NotContain("\b\b");
    }

    [Fact]
    public async Task PlainLetters_AndBackspace_WorkAsBefore()
    {
        var (line, echoed) = await ReadLine("abc\u007fd\r");
        line.Should().Be("abd");
        Encoding.UTF8.GetString(echoed).Should().StartWith("abc\b \bd");
    }
}
