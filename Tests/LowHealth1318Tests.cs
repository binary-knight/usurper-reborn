using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class LowHealth1318Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string priorLanguage = GameConfig.Language;
    private readonly bool priorReader = GameConfig.ScreenReaderMode;

    public void Dispose()
    {
        GameConfig.ScreenReaderMode = priorReader;
        GameConfig.Language = priorLanguage;
    }

    [Theory]
    [InlineData(-1, 8000, "0")]
    [InlineData(0, 8000, "0")]
    [InlineData(10, 8000, "<1")]
    [InlineData(79, 8000, "<1")]
    [InlineData(80, 8000, "1")]
    [InlineData(255, 1000, "25")]
    [InlineData(7999, 8000, "99")]
    [InlineData(9000, 8000, "100")]
    [InlineData(long.MaxValue / 3, long.MaxValue, "33")]
    public void Percent_ZeroOnlyAtZeroHp(long hp, long max, string expected)
        => Assert.Equal(expected, CombatEngine.DisplayHpPercent(hp, max));

    [Theory]
    [InlineData("en", "less than 1")]
    [InlineData("hu", "kevesebb mint 1")]
    [InlineData("es", "menos del 1")]
    [InlineData("it", "meno di 1")]
    [InlineData("fr", "moins de 1")]
    [InlineData("zh", "不到1")]
    public void Reader_TheLivingBossPlayerAndAllyAllRetainTheirFinalFraction(string lang, string spoken)
    {
        GameConfig.Language = lang;
        GameConfig.ScreenReaderMode = true;
        var owner = G.Hero(hp: 8000);
        var mate = G.Hero(hp: 8000);
        mate.Name1 = mate.Name2 = "Scout";
        mate.Healing = 37;
        var enemy = G.Dummy();
        enemy.Name = "The First Wave";
        enemy.IsBoss = true;
        enemy.MaxHP = 8000;
        enemy.HP = owner.HP = mate.HP = 10;
        var rig = G.NewRig(owner, new Random(0), new List<Character> { mate }, enemy);
        typeof(CombatEngine).GetMethod("DisplayCombatStatusScreenReader", Private)!
            .Invoke(rig.Engine, new object[] { rig.Monsters, owner, 4 });
        string lines = UIHelper.StripAnsi(rig.Shown());
        Assert.Contains($"[{Loc.Get("monster.tag_boss")}]", lines);
        Assert.DoesNotContain("[[", lines);
        Assert.Contains(Loc.Get("combat.sr_monster_hp", 10, 8000, spoken, Loc.Get("combat.status_near_death")), lines);
        Assert.Contains(Loc.Get("combat.sr_hp", 10, 8000, spoken, Loc.Get("combat.status_critical")), lines);
        Assert.Contains(Loc.Get("combat.sr_teammate_hp", 10, 8000, spoken, Loc.Get("combat.status_critical")), lines);
        if (lang == "en" || lang == "hu")
            Assert.All(lines.Split('\n').Where(l => l.Contains(spoken)), line => Assert.True(UIHelper.VisibleLength(line.TrimEnd()) <= 79, line));
        Assert.Equal(10, enemy.HP);
    }

    [Fact]
    public void Group_LivingBossAndHealerNeverReadZeroPercent()
    {
        GameConfig.Language = "en";
        var owner = G.Hero(hp: 8000);
        var member = G.Hero(hp: 8000);
        var enemy = G.Dummy();
        enemy.Name = "The First Wave";
        enemy.MaxHP = 8000;
        enemy.HP = owner.HP = member.HP = 10;
        var enemies = new List<Monster> { enemy };
        string view = CombatEngine.RoundStatusText("en", 4, enemies, owner, null);
        Assert.Contains("The First Wave: <1%", UIHelper.StripAnsi(view));
        var output = new MemoryStream();
        var term = new TerminalEmulator(Stream.Null, output);
        var engine = new CombatEngine(term);
        typeof(CombatEngine).GetMethod("RenderFollowerPartyLine", Private)!
            .Invoke(engine, new object?[] { term, member, owner, null });
        term.StreamWriterInternal?.Flush();
        Assert.Equal(2, Encoding.UTF8.GetString(output.ToArray()).Split("10/8000 (<1%)").Length - 1);
    }
}
