using FluentAssertions;
using UsurperRemake.BBS;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// A stdio BBS door writes CP437 unless the sysop passes --utf8, which lets a UTF-8 terminal show Chinese
/// and the accented letters CP437 lacks.
/// </summary>
public class DoorUtf8OutputTests
{
    [Fact]
    public void Default_IsCp437()
    {
        var enc = DoorMode.StdioEncoding(false);
        enc.CodePage.Should().Be(437);
        enc.GetBytes("╔é").Should().Equal(new byte[] { 0xC9, 0x82 });
        enc.GetString(enc.GetBytes("中")).Should().Be("?");
    }

    [Theory]
    [InlineData("中文")]
    [InlineData("képernyő")]
    [InlineData("╔═╗")]
    public void Utf8_KeepsTheText_WithoutAByteOrderMark(string text)
    {
        var enc = DoorMode.StdioEncoding(true);
        enc.GetString(enc.GetBytes(text)).Should().Be(text);
        enc.GetPreamble().Should().BeEmpty();
    }
}
