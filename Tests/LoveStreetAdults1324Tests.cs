using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.24: every paid worker of Love Street reads as an adult, in each of the six languages.</summary>
public class LoveStreetAdults1324Tests
{
    private static readonly string[] Women = { "elly", "lusha", "irma", "elynthia", "melissa", "seraphina", "sonya", "arabella", "loretta" };
    private static readonly string[] Men = { "signori", "tod", "mbuto", "merson", "brian", "rasputin", "manhio", "jake", "banco" };

    private static readonly Dictionary<string, (string Adult, string Young)> Words = new()
    {
        ["en"] = ("adults", @"\b(young|youth\w*|girls?|boys?|maidens?|teen\w*|child\w*|lass|lad)\b"),
        ["es"] = ("adult", @"\b(joven\w*|jóvenes|chic[ao]s?|muchach\w*|doncellas?|niñ\w*|adolescent\w*)\b"),
        ["fr"] = ("adultes", @"\b(jeunes?|filles?|fillettes?|garçons?|demoiselles?|enfants?|adolescent\w*)\b"),
        ["hu"] = ("felnőtt", @"fiatal|l[eé]?ány|fiú|gyerek|kamasz|\btini"),
        ["it"] = ("adult", @"\b(giovan\w*|ragazz\w*|fanciull\w*|bambin\w*|adolescent\w*)\b"),
        ["zh"] = ("成年", "年轻|姑娘|少女|少年|女孩|男孩|孩子|未成年"),
    };

    public static IEnumerable<object[]> Languages() => Words.Keys.Select(l => new object[] { l });

    private static string L(string lang, string key)
    {
        string text = Loc.GetIn(lang, key);
        text.Should().NotBeNullOrWhiteSpace($"{lang} {key}").And.NotBe(key, $"{lang} {key} must have a text");
        return text;
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void BothHouses_SayAtTheDoor_ThatTheWorkersAreAdults(string lang)
    {
        foreach (string key in new[] { "love_street.beauty_desc3", "love_street.hall_desc3" })
            L(lang, key).Should().Contain(Words[lang].Adult, $"{lang} {key}").And.NotContain("未成年", $"{lang} {key}");
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void NoWorkersLine_HoldsAWordOfYouth(string lang)
    {
        var keys = Women.Select(w => $"courtesan.{w}").Concat(Men.Select(m => $"gigolo.{m}"))
            .SelectMany(w => new[] { $"love_street.{w}.desc", $"love_street.{w}.intro" }).ToArray();
        keys.Length.Should().Be(36);
        keys.Where(k => Regex.IsMatch(L(lang, k), Words[lang].Young, RegexOptions.IgnoreCase))
            .Should().BeEmpty($"a paid worker must not read as young in {lang}");
    }
}
