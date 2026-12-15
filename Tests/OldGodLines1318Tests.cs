using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class OldGodLines1318Tests : IDisposable
{
    private readonly string priorLanguage = GameConfig.Language;
    private readonly bool reader = GameConfig.ScreenReaderMode;
    private readonly bool pacing = Pacing.Disabled;
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    public OldGodLines1318Tests()
    {
        GameConfig.Language = "en";
        GameConfig.ScreenReaderMode = true;
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        GameConfig.Language = priorLanguage;
        GameConfig.ScreenReaderMode = reader;
    }

    private static Monster God(OldGodBossData data) => (Monster)typeof(OldGodBossSystem).GetMethod("CreateBossMonster", Private)!
        .Invoke(OldGodBossSystem.Instance, new object[] { data })!;

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Narrator_AllEightOpeningsDescribeTheRoomWithoutQuotingTheGod(string lang)
    {
        var bosses = Enum.GetValues<OldGodType>().Select(g => OldGodsData.GetGodBossData(g)).Append(OldGodsData.GetNocturaBetrayal());
        foreach (var data in bosses)
        {
            var foe = God(data);
            Assert.Equal(data.LocIntro().First(), string.Join(" ", CombatEngine.MonsterSaysRows(foe, foe.Phrase, "")));
            string intro = UIHelper.StripAnsi(CombatEngine.GroupCombatIntro(lang, new List<Monster> { foe }, null));
            using var language = Loc.RenderLanguage(lang);
            var rows = CombatEngine.MonsterSaysRows(foe, data.LocIntro().First(), "  ");
            Assert.All(rows, row =>
            {
                Assert.Contains(row, intro);
                Assert.True(UIHelper.VisibleLength(row) <= 79, row);
            });
            Assert.DoesNotContain(Loc.Get("combat.monster_says", MonsterNames.TheName(foe), data.LocIntro().First()), intro);
            if (lang == "en") Assert.DoesNotContain(" says:", intro);
        }
        var orator = new Monster { Name = "Ogre", CanSpeak = true };
        Assert.Equal(Loc.Get("combat.monster_says", "The Ogre", "Stop!"), Assert.Single(CombatEngine.MonsterSaysRows(orator, "Stop!", "")));
    }

    [Fact]
    public void Proper_TheGodKeepsHisTitleInAttackSubjects()
    {
        var foe = God(OldGodsData.GetGodBossData(OldGodType.Maelketh));
        Assert.Equal("Maelketh, The Broken Blade", MonsterNames.TheName(foe));
        Assert.Equal("The Ogre", MonsterNames.TheName(new Monster { Name = "Ogre" }));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public async Task Preview_TheFirstHpNumberPrecedesPartyAndDialogueAdjustments(string lang)
    {
        GameConfig.Language = lang;
        var data = OldGodsData.GetGodBossData(OldGodType.Maelketh);
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        var hero = new Character { Name1 = "Pilgrim", Name2 = "Pilgrim", Level = 25, HP = 900, MaxHP = 900 };
        await (Task)typeof(OldGodBossSystem).GetMethod("PlayBossIntroduction", Private)!
            .Invoke(OldGodBossSystem.Instance, new object[] { data, hero, term })!;
        term.StreamWriterInternal?.Flush();
        string shown = UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
        string label = Loc.Get("old_god.initial_hp", OldGodBossSystem.FightHP(data).ToString("N0"));
        Assert.Contains(label, shown);
        Assert.True(UIHelper.VisibleLength(label) <= 77);
        if (lang == "en") Assert.Contains("before party and dialogue", label);
    }

    [Theory]
    [InlineData("en", "shadow goddess", "grief")]
    [InlineData("fr", "déesse des ombres", "chagrin")]
    [InlineData("it", "dea delle ombre", "dolore")]
    [InlineData("es", "diosa de las sombras", "dolor")]
    [InlineData("zh", "阴影女神", "悲恸")]
    [InlineData("hu", "árnyak istennője", "gyász")]
    public void Sundering_TheSameAccountOfTheSiblingsAcrossLanguages(string lang, string shadow, string grief)
    {
        var rows = Enumerable.Range(6, 3).Select(i => Loc.GetIn(lang, $"engine.story_sundering_{i}"));
        string paragraph = string.Join(" ", rows.Select(r => r.Trim()));
        Assert.Contains(shadow, paragraph);
        Assert.Contains(grief, paragraph);
        Assert.DoesNotContain("The The ", paragraph);
        Assert.All(rows, row => Assert.True(UIHelper.VisibleLength(row) <= 79, row));
    }
}
