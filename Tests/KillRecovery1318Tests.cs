using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;
using G = UsurperReborn.Tests.HitRoll128Golden;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class KillRecovery1318Tests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly MemoryStream output = new();
    private readonly TerminalEmulator terminal;

    public KillRecovery1318Tests() => terminal = new TerminalEmulator(new MemoryStream(), output);

    private string Screen()
    {
        terminal.StreamWriterInternal?.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));
    }

    private void Feed(Character hero, CombatEngine.NpcDuelResult duel = CombatEngine.NpcDuelResult.None)
    {
        var engine = new CombatEngine(terminal) { DuelResult = duel };
        var foes = new List<Monster> { new() { Name = "Rat", HP = 0, Poisoned = true } };
        typeof(CombatEngine).GetMethod("FeedVoidHunger", Private)!
            .Invoke(engine, new object[] { hero, foes, new HashSet<Monster>() });
    }

    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    public void VoidHunger_ShowsOnlyTheHpGained(int missing)
    {
        var hero = G.Hero(1000, cls: CharacterClass.Voidreaver);
        hero.HP -= missing;
        hero.Mana = 0;
        hero.MaxMana = 200;
        Feed(hero);
        Assert.Equal(hero.MaxHP, hero.HP);
        Assert.Contains(Loc.Get("combat.void_hunger", missing), Screen());
        Assert.Equal(20, hero.Mana);
        Assert.Contains(Loc.Get("combat.soul_eater", 20), Screen());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    public void CorruptionHarvest_ShowsOnlyTheHpGained(int missing)
    {
        var hero = G.Hero(1000, cls: CharacterClass.Abysswarden);
        hero.HP -= missing;
        Feed(hero);
        Assert.Equal(hero.MaxHP, hero.HP);
        Assert.Contains(Loc.Get("combat.corruption_harvest", missing), Screen());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(0, false)]
    [InlineData(2, true)]
    [InlineData(0, true)]
    public void SoulEater_ShowsOnlyTheManaGained(int missing, bool duel)
    {
        var hero = G.Hero(1000, cls: CharacterClass.Voidreaver);
        hero.MaxMana = 200;
        hero.Mana = hero.MaxMana - missing;
        Feed(hero, duel ? CombatEngine.NpcDuelResult.Yield : CombatEngine.NpcDuelResult.None);
        Assert.Equal(hero.MaxMana, hero.Mana);
        string receipt = Loc.Get("combat.soul_eater", missing);
        if (duel)
        {
            Assert.DoesNotContain(receipt, Screen());
            receipt = Loc.Get("combat.recover_mana", missing, hero.Mana, hero.MaxMana);
        }
        Assert.Contains(receipt, Screen());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bloodlust_AreaKillReportsTheCappedHeal(bool duel)
    {
        var hero = G.Hero(1000, level: 50, cls: CharacterClass.Barbarian);
        hero.HasBloodlust = true;
        hero.HP -= 3;
        var engine = new CombatEngine(terminal)
        {
            DuelResult = duel ? CombatEngine.NpcDuelResult.Knockout : CombatEngine.NpcDuelResult.None
        };
        var fight = new CombatResult { Player = hero, Monsters = new() { G.Foe("Rat", 1, 1) } };
        await (Task)typeof(CombatEngine).GetMethod("ApplyAoEDamage", Private)!
            .Invoke(engine, new object?[] { fight.Monsters, 100L, fight, null, false, hero, null })!;
        Assert.Single(fight.DefeatedMonsters);
        Assert.Equal(hero.MaxHP, hero.HP);
        string text = Screen();
        Assert.DoesNotContain(Loc.Get("combat.bloodlust_heal"), text);
        Assert.Contains(duel ? Loc.Get("combat.heals_hitpoints", hero.DisplayName, 3)
            : Loc.Get("combat.bloodlust_trigger", 3), text);
        if (duel) Assert.DoesNotContain(Loc.Get("combat.bloodlust_trigger", 3), text);
    }
}
