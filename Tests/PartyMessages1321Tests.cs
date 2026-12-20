using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private async Task<(string self, Func<string, string> seen)> AbilityViews1321(string id, Character who, params string[] keys)
    {
        lead.Context!.InitializeSystems();
        var hero = result.Player;
        who.Level = 48;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(keys), output);
        var fight = new CombatEngine(term);
        fight.SeedRandomForTests(18);
        typeof(CombatEngine).GetField("currentPlayer", Private)!.SetValue(fight, hero);
        typeof(CombatEngine).GetField("currentTeammates", Private)!.SetValue(fight, result.Teammates);
        term.StartCapture();
        var rec = Loc.BeginRecording();
        try
        {
            var action = new CombatAction { Type = CombatActionType.UseAbility, AbilityId = id };
            await (Task)typeof(CombatEngine).GetMethod("ExecuteUseAbilityMultiMonster", Private)!
                .Invoke(fight, new object[] { who, result.Monsters, action, result })!;
        }
        finally { Loc.EndRecording(rec); }
        string captured = term.StopCapture()!;
        return (Plain(output), lang => UIHelper.StripAnsi(CombatEngine.CapturedInLanguage(rec, captured, lang, hero.DisplayName)));
    }

    [Theory]
    [InlineData("lay_on_hands", CharacterClass.Paladin)]
    [InlineData("healing_elixir", CharacterClass.Alchemist)]
    public async Task HealPicker1321_PrivateAbilityNameAndTargetWithPublicResult(string id, CharacterClass role)
    {
        result.Player.Class = role;
        follower.HP = 20;
        var ability = ClassAbilitySystem.GetAbility(id)!;
        // A spectator's Enter cannot select the leader's target.
        Assert.True(result.Teammates[1].CombatInputChannel!.Writer.TryWrite(""));
        var (self, seen) = await AbilityViews1321(id, result.Player, "1");
        long gained = follower.HP - 20;
        Assert.True(gained > 0, self);
        Assert.Equal(310, result.Player.HP);
        Assert.Contains(Loc.Get("combat.heal_ability_target", ability.DisplayName), self);
        Assert.Contains(Loc.Get("combat.heal_target_prompt"), self);
        Assert.True(result.Teammates[1].CombatInputChannel!.Reader.TryRead(out var enter));
        Assert.Equal("", enter);
        foreach (string lang in new[] { "en", "hu", "fr" })
        {
            string view = seen(lang);
            Assert.DoesNotContain(Loc.GetIn(lang, "combat.heal_target_prompt").Trim(), view);
            Assert.DoesNotContain(Loc.GetIn(lang, "combat.yourself"), view);
            Assert.DoesNotContain("[0]", view);
            Assert.Contains(Loc.GetIn(lang, "combat.heals_target_hp", "captain", "scout", gained), view);
            Assert.Contains(ability.Cooldown.ToString(), view);
        }
    }

    [Fact]
    public async Task HealPicker1321_ExceptionRestoresTheCaptureAndTranslation()
    {
        var term = lead.Context!.Terminal;
        term.StartCapture();
        var rec = Loc.BeginRecording();
        try
        {
            term.WriteLine(Loc.Get("combat.your_status"));
            await Assert.ThrowsAsync<IOException>(() => term.PrivateChoice(() =>
            {
                term.Write(Loc.Get("combat.heal_target_prompt"));
                throw new IOException();
            }));
            term.WriteLine(Loc.Get("combat.your_status"));
        }
        finally { Loc.EndRecording(rec); }
        string seen = rec.Render(term.StopCapture()!, "hu");
        Assert.DoesNotContain("ENTER", seen);
        Assert.Equal(2, seen.Split(Loc.GetIn("hu", "combat.your_status")).Length - 1);
    }

    [Theory]
    [InlineData(0, 40)]
    [InlineData(7, 47)]
    [InlineData(70, 50)]
    public async Task PartyRally1321_LeaderActualAmountAndNamedObserver(int missing, int restored)
    {
        var hero = result.Player;
        hero.Level = 48;
        hero.CurrentCombatStamina = hero.MaxCombatStamina - missing;
        var (self, seen) = await AbilityViews1321("rally", hero);
        Assert.Equal(hero.MaxCombatStamina - missing - 40 + restored, hero.CurrentCombatStamina);
        Assert.Contains(Loc.Get("combat.rally_self", restored), self);
        foreach (string lang in new[] { "en", "es", "fr", "hu", "it", "zh" })
            Assert.Contains(Loc.GetIn(lang, "combat.ability_rally_stamina", "captain", restored).Trim(), seen(lang));
    }

    [Theory]
    [InlineData("rally", CharacterClass.Warrior)]
    [InlineData("flametongue", CharacterClass.MysticShaman)]
    public async Task AbilityRows1321_OnlyActorGetsResourceRowsAndTheirLineBreaks(string id, CharacterClass role)
    {
        var hero = result.Player;
        hero.Class = role;
        hero.Mana = hero.MaxMana = 533;
        hero.CurrentCombatStamina = 100;
        var (self, seen) = await AbilityViews1321(id, hero);
        bool mana = role == CharacterClass.MysticShaman;
        int staminaCost = ClassAbilitySystem.GetEffectiveStaminaCost(ClassAbilitySystem.GetAbility(id)!);
        string balance = mana ? $"{hero.Mana}/{hero.MaxMana}" : $"{100 - staminaCost}/{hero.MaxCombatStamina}";
        Assert.Contains(balance, self);
        foreach (string lang in new[] { "en", "es", "fr", "hu", "it", "zh" })
        {
            string view = seen(lang).Replace("\r", "");
            Assert.Contains(hero.DisplayName, view);
            // Ignore the final newline, but keep empty rows even when they held only ANSI codes.
            var rows = view.Split('\n');
            Assert.All(rows.Take(rows.Length - 1), row => Assert.False(string.IsNullOrWhiteSpace(row), view));
            Assert.DoesNotContain(balance, view);
        }
    }

    [Fact]
    public async Task PartyRally1321_FollowerOwnRecoveryAndTwoObservers()
    {
        lead.Context!.InitializeSystems();
        actor.Context!.InitializeSystems();
        follower.Level = 35;
        follower.Quickbar[0] = "rally";
        follower.CurrentCombatStamina = follower.MaxCombatStamina - 7;
        long leaderBefore = result.Player.CurrentCombatStamina;
        await TakeFollowerTurn("1");
        Assert.Equal(follower.MaxCombatStamina, follower.CurrentCombatStamina);
        Assert.Equal(leaderBefore, result.Player.CurrentCombatStamina);
        Assert.Contains(Loc.GetIn("hu", "combat.rally_self", 47), Plain(screen));
        Assert.Contains(Loc.GetIn("en", "combat.ability_rally_stamina", "scout", 47).Trim(),
            Plain(leaderScreen) + string.Join("\n", lead.IncomingMessages));
        Assert.Contains(Loc.GetIn("fr", "combat.ability_rally_stamina", "scout", 47).Trim(),
            string.Join("\n", observer.IncomingMessages));
    }

    [Fact]
    public async Task PartyRally1321_NpcKeepsItsNameAndCannotOverfill()
    {
        var npc = new NPC { Name1 = "Ally", Name2 = "Ally", Level = 48, HP = 100, MaxHP = 500, Class = CharacterClass.Warrior };
        result.Teammates.Add(npc);
        npc.CurrentCombatStamina = npc.MaxCombatStamina - 1;
        var (self, seen) = await AbilityViews1321("rally", npc);
        Assert.Equal(npc.MaxCombatStamina, npc.CurrentCombatStamina);
        Assert.Contains(Loc.Get("combat.ability_rally_stamina_npc", npc.DisplayName, 41).Trim(), self);
        Assert.Contains(Loc.GetIn("hu", "combat.ability_rally_stamina_npc", npc.DisplayName, 41).Trim(), seen("hu"));
    }
}
