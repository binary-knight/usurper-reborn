using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private void TurningParty1321(bool fullBook = true)
    {
        lead.Context!.InitializeSystems();
        actor.Context!.InitializeSystems();
        follower.Class = CharacterClass.Cleric;
        follower.Level = 26;
        follower.Mana = follower.MaxMana = 500;
        follower.Wisdom = follower.Intelligence = 70;
        follower.Spell = Enumerable.Range(1, 6).Select(n => new List<bool> { fullBook || n is 1 or 6 }).ToList();
        follower.SkillProficiencies[TrainingSystem.GetSpellSkillId(follower.Class, 6)] =
            TrainingSystem.ProficiencyLevel.Legendary;
        engine.SeedRandomForTests(18);
        result.Monsters = new List<Monster>
        {
            new() { Name = "Goblin Champion", HP = 5204, MaxHP = 5204, Level = 25, IsActive = true },
            new() { Name = "Demon", HP = 2072, MaxHP = 2072, MonsterClass = MonsterClass.Demon, Level = 25, IsActive = true },
            new() { Name = "Ghoul", HP = 1240, MaxHP = 1240, MonsterClass = MonsterClass.Undead, Level = 25, IsActive = true }
        };
    }

    private CombatAction TurnChoice1321(string key) =>
        (CombatAction)typeof(CombatEngine).GetMethod("ParseGroupCombatInput", Private)!
            .Invoke(engine, new object[] { key, follower, result.Player, result.Monsters, result })!;

    [Theory]
    [InlineData("C", 1)]
    [InlineData("C6", 1)]
    [InlineData("C6T3", 2)]
    [InlineData("C6T1", 0)]
    public async Task TurnUndead1321_AutoAndExplicit(string key, int target)
    {
        TurningParty1321();
        var action = TurnChoice1321(key);
        Assert.Equal(CombatActionType.CastSpell, action.Type);
        Assert.Equal(6, action.SpellIndex);
        Assert.Equal(target, action.TargetIndex);
        long[] hp = result.Monsters.Select(m => m.HP).ToArray();
        await TakeFollowerTurn(key);
        Assert.True(follower.Mana < 500, Plain(screen));
        for (int i = 0; i < hp.Length; i++)
            Assert.True((target == i && target != 0) ? result.Monsters[i].HP < hp[i] : result.Monsters[i].HP == hp[i], Plain(screen));
        if (target == 0)
            Assert.Contains(Loc.GetIn("hu", "combat.spell_turn_undead_unaffected", MonsterNames.DisplayIn("hu", result.Monsters[0])), Plain(screen));
    }

    [Theory]
    [InlineData(true, 5)]
    [InlineData(false, 1)]
    public async Task TurnUndead1321_BareCastHealsWhenNoEnemyCanBeTurned(bool fullBook, int spell)
    {
        TurningParty1321(fullBook);
        result.Monsters[1].HP = result.Monsters[2].HP = 0;
        result.Player.HP = 40;
        var action = TurnChoice1321("C");
        Assert.Equal(CombatActionType.CastSpell, action.Type);
        Assert.Equal(spell, action.SpellIndex);
        Assert.Same(result.Player, action.HealTargetOverride);
        Assert.Null(action.TargetIndex);
        await TakeFollowerTurn("C");
        Assert.True(result.Player.HP > 40, Plain(screen));
        Assert.True(follower.Mana < 500);
        Assert.Equal(5204, result.Monsters[0].HP);
    }

    [Theory]
    [InlineData("C6")]
    [InlineData("C6T9")]
    [InlineData("C6T2")]
    public async Task TurnUndead1321_NoTargetRetainsTheTurnAndMana(string key)
    {
        TurningParty1321();
        result.Monsters[1].HP = result.Monsters[2].HP = 0;
        Assert.Equal(CombatActionType.None, TurnChoice1321(key).Type);
        var turn = Turn();
        var ch = follower.CombatInputChannel!;
        Assert.True(follower.IsAwaitingCombatInput);
        Assert.True(ch.Writer.TryWrite(key));
        Assert.True(ch.Writer.TryWrite("D"));
        await turn.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(ch, follower.CombatInputChannel);
        Assert.False(follower.IsAwaitingCombatInput);
        Assert.False(ch.Reader.TryPeek(out _));
        Assert.Equal(500, follower.Mana);
        Assert.Equal(5204, result.Monsters[0].HP);
        Assert.Contains(Loc.GetIn("hu", "combat.follower_turn_no_target"), Plain(screen));
    }

    [Theory]
    [InlineData(true, 6)]
    [InlineData(false, 2)]
    public async Task TurnUndead1321_HintsUseLearnedSpellAndLiveTargetNumbers(bool full, int number)
    {
        TurningParty1321(full);
        var foes = result.Monsters;
        foes[1].HP = 0;
        foes[2].MonsterClass = MonsterClass.Normal;
        foes[2].Undead = 1;
        Assert.Equal(2, TurnChoice1321($"C{number}").TargetIndex);
        Assert.Same(follower, TurnChoice1321("C1T1").HealTargetOverride);
        await TakeFollowerTurn("D");
        var shown = Plain(screen);
        var turn = SpellSystem.GetSpellInfo(follower.Class, 6);
        string cost = Loc.GetIn("hu", "combat.follower_spell_cost", Loc.GetIn("hu", "spell.cleric.6.name"),
            SpellSystem.CalculateManaCost(turn, follower));
        Assert.Contains($"C{number}={cost}", shown);
        Assert.Contains(Loc.GetIn("hu", "combat.follower_aim_enemy", number, 3), shown);
        Assert.Contains(Loc.GetIn("hu", "combat.follower_aim_self", 1), shown);
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.follower_heal_target_hint"), shown);
        foreach (string line in shown.Split('\n').Where(l => l.Contains("C1=") || l.Contains("T1=") || l.Contains("T3 ")))
            Assert.True(line.Length <= 79, line);
    }
}
