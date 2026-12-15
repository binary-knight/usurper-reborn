using System.Reflection;
using System.Text;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class DungeonRecovery1318Tests
{
    [Theory]
    [InlineData(false, 231, 178, 53)]
    [InlineData(true, 789, 654, 135)]
    public void RestReportsOnlyWhatWasRestored(bool sanctuary, long maximum, long hp, long expected)
    {
        var player = new Character { MaxHP = maximum, HP = hp, MaxMana = 612, Mana = 612, Level = 12 };
        player.CurrentCombatStamina = player.MaxCombatStamina - 6;
        var gain = DungeonRecovery.Rest(player, sanctuary);
        Assert.Equal((expected, 0L, 6L), gain);
        Assert.Equal(maximum, player.HP);
        Assert.Equal(612, player.Mana);
        Assert.Equal(player.MaxCombatStamina, player.CurrentCombatStamina);
        Assert.Equal((0L, 0L, 0L), DungeonRecovery.Rest(player, sanctuary));
    }

    [Theory]
    [InlineData(true, 1f, 77, 51)]
    [InlineData(false, 1f, 57, 38)]
    [InlineData(false, 0.75f, 42, 28)]
    [InlineData(false, 0.5f, 28, 19)]
    public void RestPreservesFractionsAndOrderOfRounding(bool sanctuary, float efficiency, long hp, long mana)
    {
        var player = new Character { HP = 10, MaxHP = 231, Mana = 1, MaxMana = 155, CurrentCombatStamina = 0 };
        long stamina = sanctuary ? player.MaxCombatStamina / 3 : (long)(player.MaxCombatStamina / 4 * efficiency);
        Assert.Equal((hp, mana, stamina), DungeonRecovery.Rest(player, sanctuary, efficiency));
        Assert.Equal((10 + hp, 1 + mana, stamina), (player.HP, player.Mana, player.CurrentCombatStamina));
    }

    [Theory]
    [InlineData(403, 0)]
    [InlineData(381, 22)]
    [InlineData(1, 134)]
    public async Task TavernDrinkShowsTheGainAndKeepsThePrice(long current, long gain)
    {
        var player = new Character { Gold = 75, HP = current, MaxHP = 403 };
        using var screen = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "D", "L", "" }), screen);
        var visit = typeof(RareEncounters).GetMethod("HiddenTavernEncounter", BindingFlags.NonPublic | BindingFlags.Static)!;
        await (Task)visit.Invoke(null, new object[] { term, player, 10 })!;
        term.StreamWriterInternal?.Flush();
        Assert.Equal(25, player.Gold);
        Assert.Equal(current + gain, player.HP);
        Assert.Contains(Loc.Get("encounter.tavern.ale_heal", gain), Encoding.UTF8.GetString(screen.ToArray()));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    public void RecoveryRowsFit(string lang)
    {
        foreach (var key in new[] { "dungeon.make_camp", "dungeon.recover_hp", "dungeon.recover_mana",
            "dungeon.recover_stamina", "dungeon.sanctuary_hp", "dungeon.sanctuary_mana", "dungeon.sanctuary_stamina",
            "encounter.tavern.ale_heal" })
        {
            Assert.True(Loc.HasIn(lang, key), key);
            Assert.InRange(Loc.GetIn(lang, key, 123456).Length + 2, 1, 79);
        }
    }
}
