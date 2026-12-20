using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(1515, 1060, 164, 1224, 454, 340)]
    [InlineData(1524, 1066, 165, 1231, 456, 342)]
    [InlineData(1524, 1066, 0, 1066, 456, 342)]
    public async Task PoolXP1321_ActualSharesBeforePersonalModifiers(long pool, long initial,
        long extra, long paid, long first, long second)
    {
        using var language = Loc.RenderLanguage("en");
        var hero = result.Player;
        foreach (var who in result.Teammates.Append(hero))
        {
            who.Level = 40;
            who.Experience = 0;
            who.AutoLevelUp = false;
            who.AwakeningStage = 0;
        }
        hero.TeamXPIsExplicit = true;
        hero.TeamXPPercent = [70, 15, 15, 0, 0];
        hero.Team = hero.HQLevelsTeam = "Crew";
        hero.HQTrainingLevel = extra == 0 ? 0 : 2;
        if (extra != 0) hero.AwakeningStage = 3;
        var a = TeamCornerRig.Npc("guide_a", "Guide", "", 30);
        var b = TeamCornerRig.Npc("guide_b", "Guard", "", 35);
        a.Experience = b.Experience = 0;
        result.Teammates.AddRange([a, b]);

        var slots = CombatEngine.ResolveTeamXPShares(hero, result.Teammates);
        Assert.Equal(new[] { 70, 15, 15, 0, 0 }, slots);
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(Stream.Null, output);
        typeof(CombatEngine).GetMethod("DistributeTeamSlotXP", Private)!
            .Invoke(engine, new object[] { hero, result.Teammates, pool, terminal, slots });
        Assert.Equal(first, a.Experience);
        Assert.Equal(second, b.Experience);
        Assert.Equal(0, follower.Experience);
        var tally = new CombatEngine.XPModifierTally();
        Assert.Equal(initial, pool * slots[0] / 100);
        Assert.Equal(paid, TeamHQBonus.ApplyXP(hero, initial));
        tally.NoteTeamHQ(hero, initial, paid);
        CombatEngine.ShowXPModifiersAndShare(terminal, tally, slots[0], pool, true);
        terminal.StreamWriterInternal!.Flush();
        string shown = Plain(output);
        Assert.Contains(Loc.Get("combat.xp_pool_share", pool, 70, initial), shown);
        if (extra == 0) Assert.DoesNotContain("Personal bonus", shown);
        else
        {
            Assert.Contains($"+{extra} XP", shown);
            Assert.Contains(Loc.Get("combat.xp_mod.team_hq"), shown);
            Assert.Contains(Loc.Get("combat.xp_mod.awakening"), shown);
        }

        var monster = result.Monsters[0];
        monster.Level = 40;
        monster.Experience = 1537;
        result.DefeatedMonsters.Add(monster);
        long xp = WorldEventSystem.Instance.GetAdjustedXP(monster.Experience);
        xp = (long)(xp * (DifficultySystem.GetExperienceMultiplier(DifficultySystem.CurrentDifficulty) * GameConfig.XPMultiplier));
        await Combat("DistributeGroupRewards", result, xp, 0L);
        Assert.Equal((long)(xp * 1.15), follower.Experience);
        Assert.DoesNotContain(Loc.GetIn("hu", "combat.xp_pool_share", pool, 70, initial), string.Join(" ", actor.IncomingMessages));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void SoloXP1321_PersonalOnly(int training)
    {
        using var lang = Loc.RenderLanguage("en");
        var hero = result.Player;
        hero.Team = hero.HQLevelsTeam = "Crew";
        hero.AwakeningStage = 0;
        hero.HQTrainingLevel = training;
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(Stream.Null, output);
        var tally = new CombatEngine.XPModifierTally();
        tally.NoteTeamHQ(hero, 1515, TeamHQBonus.ApplyXP(hero, 1515));
        CombatEngine.ShowXPModifiersAndShare(terminal, tally, 100, 1515, false);
        terminal.StreamWriterInternal!.Flush();
        string shown = Plain(output);
        Assert.DoesNotContain("Party XP", shown);
        if (training == 0) Assert.Empty(shown.Trim());
        else Assert.Contains("+152 XP", shown);
    }
}
