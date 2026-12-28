using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: the word the bank asks for before a robbery is the word that starts it, in every language.</summary>
[Collection("SharedGameSingletons")]
public class BankRob1324Tests : IDisposable
{
    private readonly string _langBefore = GameConfig.Language;
    private readonly bool _pacingBefore = Pacing.Disabled;

    public BankRob1324Tests() => Pacing.Disabled = true;

    public void Dispose()
    {
        GameConfig.Language = _langBefore;
        Pacing.Disabled = _pacingBefore;
    }

    private sealed class RobberyBegan : Exception { }

    /// <summary>Stops the script at the robbery's own banner, which stands before the first change to the hero and the vault.</summary>
    private sealed class UntilTheBanner : MemoryStream
    {
        private bool _done;
        public string Text => Encoding.UTF8.GetString(ToArray());
        public override void Write(byte[] buffer, int offset, int count) { base.Write(buffer, offset, count); Check(); }
        public override void Write(ReadOnlySpan<byte> buffer) { base.Write(buffer); Check(); }
        private void Check()
        {
            if (_done || !Text.Contains(Loc.Get("bank.robbery_banner_mid"))) return;
            _done = true;
            throw new RobberyBegan();
        }
    }

    private static async Task<(bool began, string text)> Answer(string word)
    {
        var hero = Hero();
        hero.BankRobberyAttempts = 3;
        var bank = new BankLocation();
        At(bank, hero);
        var output = new UntilTheBanner();
        var term = new TerminalEmulator(new LineStream(new[] { "R", word }.Concat(Enumerable.Repeat("", 20))), output);
        typeof(BaseLocation).GetField("terminal", PI)!.SetValue(bank, term);
        bool began = false;
        try { await Call(bank, "AttemptRobbery"); }
        catch (RobberyBegan) { began = true; }
        hero.BankRobberyAttempts.Should().Be(3, "the test stops before the robbery itself");
        return (began, output.Text);
    }

    [Theory]
    [InlineData("en")] [InlineData("es")] [InlineData("fr")] [InlineData("hu")] [InlineData("it")] [InlineData("zh")]
    public async Task TheWordTheBankAsksFor_StartsTheRobbery_AndAnotherDoesNot(string lang)
    {
        GameConfig.Language = lang;
        var (began, text) = await Answer("no");
        began.Should().BeFalse();
        text.Should().Contain(Loc.Get("bank.rob_cold_feet"));
        string word = Regex.Match(text, @"'(\p{Lu}+)'").Groups[1].Value;
        word.Should().NotBeEmpty("the prompt names the word");
        (await Answer(word)).began.Should().BeTrue($"the bank asked for {word}");
        (await Answer(word.ToLowerInvariant())).began.Should().BeTrue("small letters do as well");
    }
}
