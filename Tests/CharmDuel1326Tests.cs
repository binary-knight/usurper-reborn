using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;

namespace UsurperReborn.Tests;

/// <summary>1.3.26: Charming Performance charms an opponent in a duel, as its description says and as in a fight with monsters.</summary>
[Collection("SharedGameSingletons")]
public class CharmDuel1326Tests
{
    /// <summary>One performance at a living opponent.</summary>
    private static (int Rounds, long Lost, long Stamina, string Text) Perform(CharacterClass cls, int seed)
    {
        var hero = G.Hero(5_000, level: 30, cls: cls, name: "Player");
        hero.AI = CharacterAI.Human;
        hero.CurrentCombatStamina = 500;
        var foe = G.Hero(5_000, level: 30, name: "Opponent");
        foe.AI = CharacterAI.Computer;
        _ = new GriefSystem();
        var output = new MemoryStream();
        var terminal = new TerminalEmulator(new MemoryStream(), output);
        var engine = new CombatEngine(terminal);
        engine.SeedRandomForTests(seed);
        typeof(CombatEngine).GetField("currentPlayer", MagicResist136Rig.F)!.SetValue(engine, hero);
        var result = new CombatResult { Player = hero, Teammates = new List<Character>(), CombatLog = new List<string>(), CurrentRound = 2 };
        long life = foe.HP, stamina = hero.CurrentCombatStamina;
        ((Task)typeof(CombatEngine).GetMethod("ExecutePvPAbility", MagicResist136Rig.F)!
            .Invoke(engine, new object[] { hero, foe, new CombatAction { Type = CombatActionType.UseAbility, AbilityId = "charm" }, result })!).GetAwaiter().GetResult();
        terminal.StreamWriterInternal?.Flush();
        return (foe.ActiveStatuses.TryGetValue(StatusEffect.Charmed, out int rounds) ? rounds : 0, life - foe.HP,
            stamina - hero.CurrentCombatStamina, MagicResist136Rig.Plain(Encoding.UTF8.GetString(output.ToArray())));
    }

    [Theory]
    [InlineData(CharacterClass.Bard)]
    [InlineData(CharacterClass.Jester)]
    public void APerformance_CharmsSevenInTen_AndSaysWhich(CharacterClass cls)
    {
        using var language = Loc.RenderLanguage("en");
        var all = Enumerable.Range(0, 400).Select(seed => Perform(cls, seed)).ToList();
        Assert.All(all, p => Assert.True(p.Stamina > 0, "the performance was given"));
        Assert.All(all, p => Assert.Equal(0, p.Lost));
        Assert.All(all, p => Assert.Contains(p.Rounds, new[] { 0, GameConfig.CharmDurationRounds }));
        Assert.All(all, p => Assert.Contains(Loc.Get(p.Rounds > 0 ? "combat.ability_charmed" : "combat.resists_charm", "Opponent").Trim(), p.Text));
        Assert.InRange(all.Count(p => p.Rounds > 0), 240, 320);   // 70 in 100 of 400 is 280
    }
}
