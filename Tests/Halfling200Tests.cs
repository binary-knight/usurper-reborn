using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// The Hobbit race has a new name in the six languages, Halfling in English. The code's name, the text keys and the number in the saves
/// stay. The messages to the Electron client and the bug report still carry the code's name and are not looked at here.
/// </summary>
[Collection("SharedGameSingletons")]
public class Halfling200Tests
{
    private static readonly string[] Languages = { "en", "es", "fr", "hu", "it", "zh" };

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "usurper-reloaded.csproj"))) d = d.Parent;
        return d!.FullName;
    }

    [Fact]
    public void NoTextInAnyLanguageSaysHobbit()
    {
        foreach (var lang in Languages)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "Localization", lang + ".json")));
            doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String
                    && Regex.IsMatch(p.Value.GetString()!, "hobbit|霍比特", RegexOptions.IgnoreCase))
                .Select(p => $"{lang}: {p.Name}").Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData("en", "Halfling")]
    [InlineData("es", "Mediano")]
    [InlineData("fr", "Halfelin")]
    [InlineData("hu", "Félszerzet")]
    [InlineData("it", "Halfling")]
    [InlineData("zh", "半身人")]
    public void ASaveWithRaceNumberOneLoadsAndReadsHalfling(string lang, string word)
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var player = JsonSerializer.Deserialize<PlayerData>("{\"race\":1}", options)!;
        player.Race.Should().Be(CharacterRace.Hobbit);
        JsonSerializer.Serialize(new PlayerData { Race = CharacterRace.Hobbit }, options).Should().Contain("\"race\":1,");

        var before = GameConfig.Language;
        try { GameConfig.Language = lang; GameConfig.GetLocalizedRaceName(player.Race).Should().Be(word); }
        finally { GameConfig.Language = before; }
    }

    [Fact]
    public void TheEnglishWordIsTheCodesNameForEveryOtherRace()
    {
        foreach (var race in Enum.GetValues<CharacterRace>())
            GameConfig.RaceWord(race).Should().Be(race == CharacterRace.Hobbit ? "Halfling" : race.ToString());
        GameConfig.RaceNames[(int)CharacterRace.Hobbit].Should().Be("Halfling");
    }

    /// <summary>A pin on the source: outside comments no line under Scripts puts a race into a sentence by its code's name, hands it so to the
    /// news or sends it so as "race", and no text there says Hobbit; two log lines and the text keys are let through.</summary>
    [Fact]
    public void NoLineOfTheCodeShowsTheCodesNameOfTheRace()
    {
        string scripts = Path.Combine(Root(), "Scripts");
        var shown = Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories).SelectMany(f => File.ReadLines(f)
            .Where(row => !row.TrimStart().StartsWith("//"))
            .Where(row => Regex.IsMatch(row, @"\{\w+\.Race(,-?\d+)?\}") || Regex.IsMatch(row, "\"[^\"]*\\b(Hobbits?|hobbits?)\\b[^\"]*\"")
                || Regex.IsMatch(row, @"\brace\s*=\s*player\.Race\.ToString\(\)") || Regex.IsMatch(row, @"News\(.*\.Race\.ToString\(\)"))
            .Select(row => Path.GetFileName(f) + ": " + row.Trim())).ToList();

        // two lines of the log for the maker, in the code's own words; the text keys themselves
        shown.RemoveAll(row => row.StartsWith("NPCSpawnSystem.cs: $\"Reassigned ") || row.StartsWith("WorldSimulator.cs: $\"{npc.Name2} died of old age"));
        shown.RemoveAll(row => Regex.IsMatch(row, "\"(race|creation|character_creation|opening_story|magic_shop|intimacy|dialogue)\\.[a-z_.]*hobbit\""));
        shown.Should().BeEmpty();
    }
}
