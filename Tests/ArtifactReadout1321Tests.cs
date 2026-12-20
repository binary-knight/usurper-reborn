using System.Text.RegularExpressions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("hu")]
    [InlineData("it")]
    [InlineData("zh")]
    public async Task Eye1321_CollectionAndSheetUseTheActualGrantsAndCriticalPoints(string lang)
    {
        lead.Context!.InitializeSystems();
        using var scope = Loc.RenderLanguage(lang);
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new LineStream(new[] { "" }), output);
        var hero = result.Player;
        var initial = (hero.BaseWisdom, hero.BaseDexterity, hero.BaseIntelligence);
        var system = ArtifactSystem.Instance;
        Assert.True(await system.CollectArtifact(hero, ArtifactType.CreatorsEye, terminal));
        terminal.StreamWriterInternal!.Flush();
        string description = Loc.Get("artifact.creators_eye.ability", GameConfig.CreatorsEyeCritBonus);
        Assert.Contains(GameConfig.CreatorsEyeCritBonus.ToString(), description);
        Assert.DoesNotContain("50%", description);
        string acquired = Regex.Replace(Plain(output), @"\s+", " ");
        Assert.Contains(description, acquired);
        Assert.Contains($"+35 {ArtifactData.StatLabel("Wisdom")}", acquired);
        Assert.Contains($"+25 {ArtifactData.StatLabel("Dexterity")}", acquired);
        Assert.DoesNotContain($"+20 {ArtifactData.StatLabel("Intelligence")}", acquired);
        string sheet = Regex.Replace(await TempleScreen1321(new string('\n', 30), true), @"\s+", " ");
        Assert.Contains(Loc.Get("artifact.creators_eye.name") + ": " + description, sheet);
        Assert.False(await system.CollectArtifact(hero, ArtifactType.CreatorsEye, terminal));
        Assert.Equal((initial.BaseWisdom + 35, initial.BaseDexterity + 25, initial.BaseIntelligence),
            (hero.BaseWisdom, hero.BaseDexterity, hero.BaseIntelligence));
    }

    [Theory]
    [InlineData(1.0f, 35, 25)]
    [InlineData(0.5f, 17, 12)]
    [InlineData(1.5f, 52, 37)]
    public void Eye1321_GrantListScalesBeforeConversionAndCombinesLikeStats(float mult, int wis, int dex)
    {
        var system = ArtifactSystem.Instance;
        var eye = system.GetArtifact(ArtifactType.CreatorsEye)!;
        var actual = ArtifactSystem.DisplayGrants(eye, mult).ToDictionary(x => x.Stat, x => x.Amount);
        Assert.Equal(new Dictionary<string, long> { ["Wisdom"] = wis, ["Dexterity"] = dex }, actual);
        var blade = system.GetArtifact(ArtifactType.SunforgedBlade)!;
        var rewards = ArtifactSystem.DisplayGrants(blade, mult).ToDictionary(x => x.Stat, x => x.Amount);
        Assert.Equal((int)(100 * mult), rewards["Chivalry"]);
        Assert.Equal((int)(50 * mult), rewards["WeapPow"]);
    }

    [Fact]
    public void Eye1321_TheSameReadoutAfterReloadCannotGrantAnotherCopy()
    {
        lead.Context!.InitializeSystems();
        var state = new Economy1310Tests.SharedState();
        var current = GameEngine.Instance.CurrentPlayer;
        try
        {
            var who = StatRewards1115Tests.Fresh("Test");
            var eye = ArtifactType.CreatorsEye;
            var ids = new[] { (int)eye };
            who.ArtifactStatsApplied = false;
            var old = (who.BaseWisdom, who.BaseDexterity, who.BaseIntelligence);
            Assert.True(ArtifactSystem.RestoreMissingArtifactStats(who, ids, 1f));
            var loaded = CombatCharges1321Tests.Reconnect(who);
            Assert.True(loaded.ArtifactStatsApplied);
            Assert.Equal(2, ArtifactSystem.DisplayGrants(ArtifactSystem.Instance.GetArtifact(eye)!, 1f).Count());
            Assert.False(ArtifactSystem.RestoreMissingArtifactStats(loaded, ids, 1f));
            Assert.Equal((old.BaseWisdom + 35, old.BaseDexterity + 25, old.BaseIntelligence),
                (loaded.BaseWisdom, loaded.BaseDexterity, loaded.BaseIntelligence));
        }
        finally
        {
            GameEngine.Instance.CurrentPlayer = current!;
            state.Restore();
        }
    }

    [Theory]
    [InlineData(0, false, false, 10)]
    [InlineData(39, false, false, 5)]
    [InlineData(0, true, false, 10)]
    [InlineData(0, false, true, 10)]
    [InlineData(0, true, true, 20)]
    public void Eye1321_CritIsCappedAndOnlyDoublesWithBothConditions(int equipment, bool key, bool manwe, int gain)
    {
        lead.Context!.InitializeSystems();
        var story = StoryProgressionSystem.Instance;
        bool saved = CombatEngine.IsManweBattle;
        try
        {
            CombatEngine.IsManweBattle = manwe;
            if (key) story.CollectedArtifacts.Add(ArtifactType.VoidKey);
            int baseline = StatEffectsSystem.GetCriticalHitChance(10, equipment);
            story.CollectedArtifacts.Add(ArtifactType.CreatorsEye);
            Assert.Equal(baseline + gain, StatEffectsSystem.GetCriticalHitChance(10, equipment));
            result.Player.ApplyStatus(StatusEffect.Blinded, 2);
            Assert.True(result.Player.HasStatus(StatusEffect.Blinded));
            string shown = ArtifactSystem.Instance.GetArtifact(ArtifactType.CreatorsEye)!.SpecialAbility;
            Assert.DoesNotContain("Immune", shown);
            Assert.Contains($"up to {GameConfig.CreatorsEyeCritBonus} percentage points", shown);
            Assert.Contains("doubles against Manwe", shown);
        }
        finally { CombatEngine.IsManweBattle = saved; }
    }
}
