using System.Reflection;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData("Ghoul", MonsterClass.Undead, 0, true)]
    [InlineData("Demon Overlord", MonsterClass.Demon, 0, true)]
    [InlineData("Guard", MonsterClass.Humanoid, 0, false)]
    [InlineData("Skeleton", MonsterClass.Normal, 1, true)]
    public async Task SmiteHit1321_OnlyEligibleNamedTargetsGetBonus(string name, MonsterClass kind, int flag, bool eligible)
    {
        lead.Context!.InitializeSystems();
        result.Player.Class = CharacterClass.Paladin;
        var enemy = result.Monsters[0];
        enemy.MonsterClass = kind;
        enemy.Name = name;
        enemy.Undead = flag;
        enemy.MaxHP = enemy.HP = 20000;
        var hit = new ClassAbilityResult
        {
            AbilityUsed = ClassAbilitySystem.GetAbility("divine_smite"),
            Damage = 300, SpecialEffect = "holy", Success = true
        };
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream([""]), output);
        var attack = new CombatEngine(terminal);
        attack.SeedRandomForTests(18);
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(attack, result.Player);
        terminal.StartCapture();
        var rec = Loc.BeginRecording();
        try
        {
            await (Task)typeof(CombatEngine).GetMethod("ApplyAbilityEffectsMultiMonster", Private)!
                .Invoke(attack, new object[] { result.Player, enemy, result.Monsters, hit, result })!;
        }
        finally { Loc.EndRecording(rec); }
        var captured = terminal.StopCapture()!;
        terminal.StreamWriterInternal!.Flush();
        string self = Plain(output);
        Assert.DoesNotContain("burns the undead", self);
        Assert.Equal(eligible, self.Contains(Loc.Get("combat.ability_holy_hit", MonsterNames.Display(enemy), 300)));
        foreach (string lang in new[] { "en", "hu", "fr" })
        {
            string seen = UIHelper.StripAnsi(CombatEngine.CapturedInLanguage(rec, captured, lang, "Paladin"));
            Assert.Equal(eligible, seen.Contains(Loc.GetIn(lang, "combat.ability_holy_hit", MonsterNames.DisplayIn(lang, enemy), 300)));
        }
        Assert.True(enemy.HP < 20000);
        Assert.Equal(eligible, self.Contains("Holy fire burns"));
    }

    [Theory]
    [InlineData("en", false)]
    [InlineData("en", true)]
    [InlineData("hu", true)]
    public async Task Roar1321_OnBothMenus(string lang, bool equipped)
    {
        using var language = Loc.RenderLanguage(lang);
        var actor = result.Player;
        actor.Class = CharacterClass.Barbarian;
        actor.Level = 24;
        actor.Quickbar = Enumerable.Repeat<string?>(null, 9).ToList();
        if (equipped) actor.Quickbar[0] = "intimidate";
        var roar = ClassAbilitySystem.GetAbility("intimidate")!;
        Assert.Equal(3, roar.Duration);
        Assert.Equal(Loc.GetIn("en", "ability.intimidate.desc"), roar.Description);
        Assert.Contains("champions and bosses, 35% for at most 1 round", roar.Description);
        Assert.Contains("70%", roar.Description);
        Assert.Contains("Hold immunity", roar.Description);

        foreach (bool battle in new[] { true, false })
        {
            using var output = new MemoryStream();
            var terminal = new TerminalEmulator(new LineStream([battle ? "" : "X"]), output);
            if (battle)
                await (Task)typeof(CombatEngine).GetMethod("ShowAbilityMenuAndExecute", Private)!
                    .Invoke(new CombatEngine(terminal), new object[] { actor, result.Monsters, result })!;
            else await ClassAbilitySystem.ShowAbilityLearningMenu(actor, terminal);
            terminal.StreamWriterInternal!.Flush();
            var rows = Plain(output).Split('\n');
            string joined = string.Join(" ", rows.Select(r => r.Trim()));
            Assert.Contains(roar.DisplayDescription, joined);
            foreach (string row in rows.Where(r => r.Contains("35%") || r.Contains("70%")))
                Assert.True(row.Length <= 79, row);
        }
    }
}
