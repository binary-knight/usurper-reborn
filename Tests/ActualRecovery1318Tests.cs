using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class ActualRecovery1318Tests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo CompanionField = typeof(CompanionSystem).GetField("_fallbackInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
    private readonly object? previous = CompanionField.GetValue(null);
    private readonly CompanionSystem companions = new();
    private readonly string language = GameConfig.Language;
    private readonly bool pacing = Pacing.Disabled;
    private readonly Character player = TeamCornerRig.Hero(team: "Travelers");
    private readonly MemoryStream output = new();
    private readonly TerminalEmulator terminal;

    public ActualRecovery1318Tests()
    {
        GameConfig.Language = "en";
        Pacing.Disabled = true;
        terminal = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 20)), output);
    }

    public void Dispose()
    {
        GameConfig.Language = language;
        Pacing.Disabled = pacing;
        CompanionField.SetValue(null, previous);
    }

    private string Transcript()
    {
        terminal.StreamWriterInternal!.Flush();
        return UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Replace("\r", "");
    }

    [Theory]
    [InlineData(549, 50, 549)]
    [InlineData(548, 50, 549)]
    [InlineData(427, 50, 477)]
    [InlineData(540, 20, 549)]
    [InlineData(20, -50, 1)]
    [InlineData(1, -50, 1)]
    public async Task Moral_ReportsOnlyTheChangeAfterTheHealthLimits(int before, int amount, int after)
    {
        player.HP = before;
        player.MaxHP = 549;
        var outcome = new FeatureOutcome();
        var option = new MoralOption
        {
            ResultText = Loc.Get("dungeon.moral.fallen_spirit.opt1_result"),
            HealthChange = amount,
            IsLight = true
        };
        await (Task)typeof(FeatureInteractionSystem).GetMethod("ApplyMoralChoice", F)!.Invoke(
            new FeatureInteractionSystem(), new object[] { player, option, terminal, outcome, 14 })!;
        player.HP.Should().Be(after);
        outcome.Success.Should().BeTrue();
        var text = Transcript();
        text.Should().Contain(option.ResultText);
        if (after == before)
        {
            text.Should().NotContain(" HP");
            if (amount > 0) text.Should().Contain(Loc.Get("settlement.already_full_hp"));
        }
        else text.Should().Contain(Loc.Get(after > before ? "feature.reward_hp_plus" : "feature.reward_hp_minus", after - before));
    }

    private Companion Active(CompanionId id)
    {
        var companion = companions.GetCompanion(id)!;
        companion.IsRecruited = true;
        companions.ActivateCompanion(id).Should().BeTrue();
        return companion;
    }

    [Fact]
    public void Companion_FullOrFallenMembersDoNotCountAsHealed()
    {
        var aldric = Active(CompanionId.Aldric);
        var mira = Active(CompanionId.Mira);
        aldric.IsDead = true;
        companions.RestoreAllPartyHP(player, terminal).Should().Be(0);
        Transcript().Should().BeEmpty();
        int maximum = companions.GetCompanionMaxHP(mira);
        companions.DamageCompanion(mira.Id, 12, out _).Should().BeFalse();
        companions.RestoreAllPartyHP(player, terminal).Should().Be(1);
        companions.GetCompanionHP(mira.Id).Should().Be(maximum);
        aldric.IsDead.Should().BeTrue();
        Transcript().Should().Contain(Loc.Get("companion.party_rested", 1, 0));
        companions.RestoreAllPartyHP(player, terminal).Should().Be(0);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("hu")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("zh")]
    public void Rest_CountsOnlyChangesIncludingManaAndSeparatesTeammates(string lang)
    {
        GameConfig.Language = lang;
        Active(CompanionId.Aldric).IsDead = true;
        var roster = NPCSpawnSystem.Instance.ActiveNPCs;
        var saved = roster.ToList();
        try
        {
            var hurt = TeamCornerRig.Npc("hurt", "Sage", player.Team);
            var tired = TeamCornerRig.Npc("tired", "Scholar", player.Team);
            var stranger = TeamCornerRig.Npc("other", "Rival", "Rovers");
            var fallen = TeamCornerRig.Npc("dead", "Fallen", player.Team, dead: true);
            var well = TeamCornerRig.Npc("well", "Warrior", player.Team);
            fallen.HP = 0;
            hurt.HP = stranger.HP = 90;
            tired.Mana = 45;
            tired.MaxMana = 50;
            roster.Clear();
            roster.AddRange(new[] { hurt, tired, stranger, fallen, well });
            companions.RestoreAllPartyHP(player, terminal).Should().Be(2);
            hurt.HP.Should().Be(100);
            tired.Mana.Should().Be(50);
            stranger.HP.Should().Be(90);
            fallen.HP.Should().Be(0);
            var receipt = Loc.Get("companion.party_rested", 0, 2);
            var line = Transcript().Trim();
            line.Should().Be(receipt.Trim());
            if (lang == "en") line.Should().Contain("Story companions: 0").And.Contain("NPC teammates: 2");
            if (lang is "en" or "hu") UIHelper.VisibleLength(receipt).Should().BeLessThanOrEqualTo(79);
            companions.RestoreAllPartyHP(player, terminal).Should().Be(0);
            Transcript().Trim().Should().Be(line);
        }
        finally
        {
            roster.Clear();
            roster.AddRange(saved);
        }
    }
}
