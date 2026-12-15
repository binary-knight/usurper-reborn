using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class CreationStats1318Tests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"stat-roll-{Guid.NewGuid():N}.db");
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly DifficultyMode difficulty = DifficultySystem.CurrentDifficulty;
    private readonly string language = GameConfig.Language;

    public CreationStats1318Tests()
    {
        GameConfig.ScreenReaderMode = true;
    }

    public void Dispose()
    {
        GameConfig.Language = language;
        GameConfig.ScreenReaderMode = reader;
        DifficultySystem.CurrentDifficulty = difficulty;
        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("en", true)]
    [InlineData("hu", false)]
    [InlineData("hu", true)]
    public async Task ResumedRoll_AndRedraw_ShowTheSummaryStatsBeforeAcceptance(string lang, bool physical)
    {
        GameConfig.Language = lang;
        var c = new Character
        {
            Name1 = "StatRoll", Name2 = "StatRoll", AI = CharacterAI.Human, Level = 1,
            Class = physical ? CharacterClass.Barbarian : CharacterClass.Cleric,
            Race = physical ? CharacterRace.Troll : CharacterRace.Dwarf
        };
        var db = new SqlSaveBackend(path);
        var dice = new[] { 10, 10, physical ? 12 : 5, 10, 10, 10, 10, physical ? 13 : 11, physical ? 4 : 6 };
        db.SaveCreationRoll(c.Name1, JsonSerializer.Serialize(new CharacterCreationSystem.CreationRoll
            { Dice = dice, RerollsRemaining = 3 }));
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "?", "A", "" }), output);
        var creation = new CharacterCreationSystem(term) { RollStore = db };
        foreach (var screen in new[] { "RollCharacterStats", "ShowCharacterSummary" })
            await (Task)typeof(CharacterCreationSystem).GetMethod(screen, BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(creation, new object[] { c })!;

        term.StreamWriterInternal!.Flush();
        string plain = Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");
        string compact = Regex.Replace(plain, @"\s+", " ");
        void Appears(string text, int count) =>
            (compact.Split(text).Length - 1).Should().Be(count, $"expected '{text}' in {compact}");
        int hp = physical ? 66 : 48, defence = physical ? 11 : 6;
        Appears($"{Loc.Get("ui.stat_hp")} {hp} -", 2);
        Appears($"{Loc.Get("ui.stat_defense")} {defence} -", 2);
        compact.Should().Contain($"{Loc.Get("ui.stat_hp")}: {hp}/{hp}");
        compact.Should().Contain($"{Loc.Get("ui.stat_defense")}: {defence}");
        Appears(Loc.Get("character_creation.stat_modifiers"), 3);
        if (!physical)
        {
            Appears($"{Loc.Get("ui.stat_mana")} 51/51 -", 2);
            compact.Should().Contain($"{Loc.Get("ui.stat_mana")}: 51/51");
            Appears(Loc.Get("character_creation.mana_modifiers"), 3);
        }
        else compact.Should().NotContain(Loc.Get("character_creation.mana_modifiers"));
        foreach (var row in plain.Split('\n'))
            UIHelper.VisibleLength(row.TrimEnd('\r')).Should().BeLessThanOrEqualTo(79, row);
        creation.LoadRoll(c)!.RerollsRemaining.Should().Be(3);
        c.BaseMaxHP.Should().Be(physical ? 41 : 36);
        c.BaseDefence.Should().Be(physical ? 9 : 7);
        c.BaseMaxMana.Should().Be(physical ? 0 : 23);
        c.RecalculateStats();
        c.MaxHP.Should().Be(hp);
        c.Defence.Should().Be(defence);
        c.MaxMana.Should().Be(physical ? 0 : 51);
    }

    [Fact]
    public async Task FreshCustomRoll_AfterReroll_MatchesTheAcceptedCharacter()
    {
        GameConfig.Language = "en";
        var input = new[] { "C", "M", "Y", "1", "4", "Y", "8", "Y", "N", "R", "R", "A", "", "Y" };
        var output = new MemoryStream();
        var db = new SqlSaveBackend(path);
        var rolls = new List<int[]>();
        var term = new TerminalEmulator(new LineStream(input, i =>
        {
            if (input[i] is "R" or "A")
                rolls.Add(JsonSerializer.Deserialize<CharacterCreationSystem.CreationRoll>(db.LoadCreationRoll("FreshRoll")!)!.Dice);
        }), output);
        var creation = new CharacterCreationSystem(term) { RollStore = db };
        var c = await creation.CreateNewCharacter("FreshRoll");
        c.Should().NotBeNull();
        var saved = creation.LoadRoll(c!)!;
        saved.RerollsRemaining.Should().Be(3);
        rolls.Should().HaveCount(3);
        saved.Dice.Should().Equal(rolls[^1]);
        c.BaseConstitution.Should().Be(saved.Dice[7] + 3);
        c.BaseMaxHP.Should().Be(saved.Dice[8] + 26 + c.BaseConstitution / 3);
        c.BaseDefence.Should().Be(7);
        term.StreamWriterInternal!.Flush();
        string plain = Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");
        var panels = Regex.Replace(plain, @"\s+", " ").Split(Loc.Get("character_creation.rolled_attributes"));
        panels.Should().HaveCount(4);
        for (int i = 0; i < rolls.Count; i++)
        {
            var dice = rolls[i];
            int con = dice[7] + 3, intel = dice[6] + 3, wis = dice[5] + 4;
            long hp = dice[8] + 26 + con / 3 + StatEffectsSystem.GetConstitutionHPBonus(con, 1);
            long mana = 20 + intel / 4 + StatEffectsSystem.GetIntelligenceManaBonus(intel, 1)
                + StatEffectsSystem.GetWisdomManaBonus(wis);
            long defence = 7 + StatEffectsSystem.GetAgilityDefenseBonus(dice[2] + 2);
            panels[i + 1].Should().Contain($"HP {hp} -").And.Contain($"Defense {defence} -").And.Contain($"Mana {mana}/{mana} -");
            if (i == rolls.Count - 1)
                (c.MaxHP, c.MaxMana, c.Defence).Should().Be((hp, mana, defence));
        }
    }
}
