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

/// <summary>1.3.26: Turn Undead takes no life from the living in a duel, as its description says and as in a fight with monsters.</summary>
[Collection("SharedGameSingletons")]
public class TurnUndeadDuel1326Tests
{
    private const int TurnUndead = 6, HolySmite = 9;

    /// <summary>The Cleric takes a number of turns against one living opponent, by the player's road or by the computer's.</summary>
    private static (long Lost, long ManaSpent, string Text, List<string> Log) Duel(bool computer, int turns, params int[] known)
    {
        var cleric = G.Hero(500_000, level: 60, cls: CharacterClass.Cleric, name: "Cleric");
        cleric.Spell = Enumerable.Range(1, 30).Select(i => new List<bool> { known.Contains(i), false }).ToList();
        cleric.Mana = cleric.MaxMana = 1_000_000;
        cleric.Healing = 0;
        cleric.AI = computer ? CharacterAI.Computer : CharacterAI.Human;
        var foe = G.Hero(50_000_000, level: 60, name: "Opponent");
        foe.AI = computer ? CharacterAI.Human : CharacterAI.Computer;

        _ = new GriefSystem();
        var output = new MemoryStream();
        var terminal = new TerminalEmulator(new MemoryStream(), output);
        var engine = new CombatEngine(terminal);
        engine.SeedRandomForTests(1);
        typeof(CombatEngine).GetField("currentPlayer", MagicResist136Rig.F)!.SetValue(engine, computer ? foe : cleric);
        var result = new CombatResult { Player = computer ? foe : cleric, Teammates = new List<Character>(), CombatLog = new List<string>(), CurrentRound = 2 };
        long life = foe.HP, mana = cleric.Mana;
        for (int i = 0; i < turns; i++)
        {
            object[] args = computer
                ? new object[] { cleric, foe, result }
                : new object[] { cleric, foe, new CombatAction { Type = CombatActionType.CastSpell, SpellIndex = known[0] }, result };
            ((Task)typeof(CombatEngine).GetMethod(computer ? "ProcessComputerPlayerAction" : "ExecutePvPSpell", MagicResist136Rig.F)!
                .Invoke(engine, args)!).GetAwaiter().GetResult();
        }
        terminal.StreamWriterInternal?.Flush();
        return (life - foe.HP, mana - cleric.Mana, MagicResist136Rig.Plain(Encoding.UTF8.GetString(output.ToArray())), result.CombatLog);
    }

    [Fact]
    public void ThePlayersTurnUndead_TakesNoLifeAndSaysWhy()
    {
        using var language = Loc.RenderLanguage("en");
        var duel = Duel(false, 30, TurnUndead);
        Assert.Equal(0, duel.Lost);
        Assert.Contains(Loc.Get("combat.spell_turn_undead_unaffected", "Opponent"), duel.Text);
        Assert.DoesNotContain("magical damage", duel.Text);
        Assert.True(duel.ManaSpent > 0, "the cast still costs its mana, as against a living monster");
    }

    [Fact]
    public void ThePlayersHolySmite_StillHurts()
    {
        using var language = Loc.RenderLanguage("en");
        var duel = Duel(false, 30, HolySmite);
        Assert.True(duel.Lost > 0);
        Assert.Contains("magical damage", duel.Text);
        Assert.DoesNotContain(Loc.Get("combat.spell_turn_undead_unaffected", "Opponent"), duel.Text);
    }

    [Fact]
    public void AComputerCleric_DoesNotCastTurnUndeadAtTheLiving()
    {
        using var language = Loc.RenderLanguage("en");
        var alone = Duel(true, 60, TurnUndead);
        Assert.NotEmpty(alone.Log);
        Assert.DoesNotContain(alone.Log, line => line.Contains("Turn Undead"));
        Assert.Equal(0, alone.ManaSpent);
        var both = Duel(true, 60, TurnUndead, HolySmite);
        Assert.Contains(both.Log, line => line.Contains("casts Holy Smite"));
        Assert.DoesNotContain(both.Log, line => line.Contains("Turn Undead"));
    }
}
