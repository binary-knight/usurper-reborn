using System.IO;
using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class RoundRecovery1318Tests
{
    private static string EndRound(Character hero)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new MemoryStream(), output);
        typeof(CombatEngine).GetMethod("ProcessEndOfRoundAbilityEffects", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(new CombatEngine(terminal), new object[] { hero });
        terminal.StreamWriterInternal?.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
    }

    [Theory]
    [InlineData(99, 1)]
    [InlineData(10, 7)]
    public void Mana_ReportsTheGainAndNewBalance(int start, int gain)
    {
        var hero = G.Hero(cls: CharacterClass.Cleric);
        hero.Wisdom = 50;
        hero.Mana = start;
        hero.MaxMana = 100;
        string text = EndRound(hero);
        Assert.Equal(start + gain, hero.Mana);
        Assert.Contains(Loc.Get("combat.recover_mana", gain, hero.Mana, hero.MaxMana), text);
    }

    [Theory]
    [InlineData(1008, 2)]
    [InlineData(505, 30)]
    [InlineData(504, 50)]
    public void OceansResilience_ReportsTheGainAndNewBalance(int start, int gain)
    {
        var hero = G.Hero(1010, cls: CharacterClass.Tidesworn);
        hero.HP = start;
        string text = EndRound(hero);
        Assert.Equal(start + gain, hero.HP);
        Assert.Contains(Loc.Get("combat.oceans_resilience_regen", gain, hero.HP, hero.MaxHP), text);
    }
}
