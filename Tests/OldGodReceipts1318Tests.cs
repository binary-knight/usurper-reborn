using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class OldGodReceipts1318Tests : IDisposable
{
    private readonly SessionContext? saved = SessionContext.Current;

    public OldGodReceipts1318Tests()
    {
        // The Creator's Eye on an unrelated save would change the base crit chance.
        SessionContext.Current = new SessionContext { Username = "test-god-receipt" };
        SessionContext.Current.InitializeSystems();
    }

    public void Dispose() => SessionContext.Current = saved;

    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static string Text(MemoryStream output) => UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray()));

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Summons_OneAfterTheOpeningPair(string language)
    {
        using var lang = Loc.RenderLanguage(language);
        var output = new MemoryStream();
        var engine = new CombatEngine(new TerminalEmulator(Stream.Null, output));
        List<Monster> Wave(int count) => (List<Monster>)typeof(CombatEngine)
            .GetMethod("CreateSpectralSoldiers", Hidden)!.Invoke(engine, new object[] { count, 25 })!;
        Assert.Equal(2, Wave(2).Count);
        Assert.Contains(Loc.Get("combat.spectral_soldiers", 2), Text(output));
        output.SetLength(0);
        Assert.Single(Wave(1));
        Assert.Contains(Loc.Get("combat.spectral_soldier"), Text(output));
        Assert.DoesNotContain(Loc.Get("combat.spectral_soldiers", 1), Text(output));
        if (language == "en") Assert.Contains("A Spectral Soldier materializes from the shadows!", Text(output));
    }

    [Theory]
    [InlineData(OldGodType.Maelketh, "silence", 0, false)]
    [InlineData(OldGodType.Maelketh, "teaching", 0, false)]
    [InlineData(OldGodType.Maelketh, "fury", 10, false)]
    [InlineData(OldGodType.Maelketh, "fury", 10, true)]
    [InlineData(OldGodType.Manwe, "fury", 10, false)]
    [InlineData(OldGodType.Manwe, "destroyed", 15, false)]
    [InlineData(OldGodType.Manwe, "compassion", 0, false)]
    public void Fury_BonusMatchesTheRollSubjectToTheCap(OldGodType god, string answer, int points, bool nearCap)
    {
        using var lang = Loc.RenderLanguage("en");
        var system = new OldGodBossSystem();
        var story = new StoryProgressionSystem();
        story.SetStoryFlag("maelketh_combat_start", answer != "silence");
        story.SetStoryFlag("maelketh_teaching", answer == "teaching");
        story.SetStoryFlag("manwe_compassion", answer == "compassion");
        if (answer == "destroyed")
            foreach (var state in story.OldGodStates.Values.Take(5)) state.Status = GodStatus.Defeated;
        var output = new MemoryStream();
        var terminal = new TerminalEmulator(Stream.Null, output);
        typeof(OldGodBossSystem).GetMethod($"Apply{god}Modifiers", Hidden)!.Invoke(system, new object[] { story, terminal });
        var modifiers = typeof(OldGodBossSystem).GetField("activeCombatModifiers", Hidden)!.GetValue(system)!;
        var dialogue = (BossDialogue)modifiers.GetType().GetMethod("ToDialogue")!.Invoke(modifiers, null)!;
        var player = new Character { Name1 = "Bearer", Class = CharacterClass.Paladin,
            AI = CharacterAI.Human, HP = 1558, MaxHP = 1558, Level = 29, Dexterity = 37 };
        if (nearCap) player.CachedBoonEffects = new ActiveBoonEffects { CritPercent = .4f };
        int before = StatEffectsSystem.CritChance(player);
        Assert.Equal(nearCap ? 48 : 8, before);
        var fight = OldGodBossSystem.BuildBossFight(god, 0, dialogue, player, 3);
        fight.Context.ApplyPlayerModifiers!.Invoke(player);
        Assert.Equal(points, player.TempCritChanceBonus);
        Assert.Equal(Math.Min(51, before + points), StatEffectsSystem.CritChance(player));
        string text = Text(output);
        Assert.DoesNotContain("+15% crit", text);
        Assert.DoesNotContain("+20% crit", text);
        Assert.Equal(points == 0 ? 0 : 1, text.Split("percentage points").Length - 1);
        if (points > 0) Assert.Contains($"{points} percentage points, up to the cap", text);
    }
}
