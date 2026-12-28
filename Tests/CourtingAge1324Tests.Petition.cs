using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: two more places that ask who may be courted: the petition of an unhappy husband or wife, whose third answer is a
/// seduction, and three lines of the crystal ball: on flirting, on the romantic side of a person's nature, and on whom they
/// are drawn to (that one asks the age alone, so it stays for a grown relative). Both screens are opened directly. The way there is not walked: how a
/// petitioner is found (TryTroubledMarriage) and the ball's own list of people.
/// </summary>
public partial class CourtingAge1324Tests
{
    /// <summary>Every roll at its lowest: the hero's word always works.</summary>
    private sealed class AlwaysWorks : Random
    {
        public override int Next(int maxValue) => 0;
    }

    /// <summary>The hero's own grown child, who lives in the town.</summary>
    private NPC GrownChild()
    {
        var child = Townsperson("Ysolde", 20.5);
        child.FatherName = child.OriginalFatherName = _hero.Name2;
        FamilySystem.Instance.IsAdultChildOf(child, _hero).Should().BeTrue();
        return child;
    }

    /// <summary>The petition's screen with one answer. The marriage is put by hand.</summary>
    private async Task<string> Petition(NPC petitioner, string answer)
    {
        var spouse = Townsperson("Tavish", 30.5);
        var tie = RelationshipSystem.GetOrCreateRelationship(petitioner, spouse);
        tie.Relation1 = tie.Relation2 = GameConfig.RelationMarried;
        RelationshipSystem.GetSpouseName(petitioner).Should().Be(spouse.Name2);
        var petitions = new NPCPetitionSystem();
        typeof(NPCPetitionSystem).GetField("_random", F)!.SetValue(petitions, new AlwaysWorks());
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { answer }.Concat(Enumerable.Repeat("", 12))), output);
        await (Task)typeof(NPCPetitionSystem).GetMethod("ExecuteTroubledMarriage", F)!.Invoke(petitions, new object[] { petitioner, _hero, term })!;
        term.StreamWriterInternal?.Flush();
        string text = Encoding.UTF8.GetString(output.ToArray());
        text.Should().Contain(Loc.Get("petition.betrayal.option_counsel"), "the screen opened");
        return $"offered: {text.Contains(Loc.Get("petition.betrayal.option_exploit"))}; "
            + $"seduction: {text.Contains(Loc.Get("petition.exploit.opportunity", petitioner.Name2))}; "
            + $"counsel: {text.Contains(Loc.Get("petition.counsel.success_thinks", petitioner.Name2))}; "
            + $"refused: {text.Contains(Loc.Get("petition.betrayal.refuse_line"))}";
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task ThePetition_OffersNoSeductionOfThem(bool ticked) =>
        (await Petition(await SixteenYearOld(ticked), "E")).Should().Be("offered: False; seduction: False; counsel: False; refused: True");

    [Fact]
    public async Task ThePetition_OffersNoSeductionOfTheHerosOwnChild() =>
        (await Petition(GrownChild(), "E")).Should().Be("offered: False; seduction: False; counsel: False; refused: True");

    [Fact]
    public async Task ThePetition_OffersItWithAGrownStranger() =>
        (await Petition(Townsperson("Maelis", 25.5), "E")).Should().Be("offered: True; seduction: True; counsel: False; refused: False");

    [Fact]
    public async Task ThePetition_StillLetsTheHeroCounselThem() =>
        (await Petition(await SixteenYearOld(false), "C")).Should().Contain("counsel: True; refused: False");

    /// <summary>
    /// Which of its three lines the crystal ball says of this person. It speaks of flirting to a Player alone, so the hero is
    /// one here. The person's nature is put by hand: sensual above all, or the ball might find nothing to say of it.
    /// </summary>
    private async Task<string> TheBallOn(NPC npc)
    {
        var nature = npc.Brain!.Personality!;
        nature.Romanticism = nature.Passion = nature.Flirtatiousness = nature.Commitment = nature.Tenderness = nature.Jealousy = 0.5f;
        nature.Sensuality = 0.9f;
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("", 12)), output);
        var place = new LevelMasterLocation();
        typeof(BaseLocation).GetField("terminal", F)!.SetValue(place, term);
        typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(place, new Player
        {
            Name1 = _hero.Name1, Name2 = _hero.Name2, Sex = _hero.Sex, Orientation = _hero.Orientation, Age = _hero.Age, Level = _hero.Level,
            HP = 5000, MaxHP = 5000, BaseMaxHP = 5000, AI = CharacterAI.Human,
        });
        await (Task)typeof(LevelMasterLocation).GetMethod("DisplayScryingResult", F)!.Invoke(place, new object[] { npc })!;
        term.StreamWriterInternal?.Flush();
        string text = Encoding.UTF8.GetString(output.ToArray());
        text.Should().Contain(Loc.Get("level_master.crystal_nature_header"), "the reading came to the person's nature");
        text.Should().Contain(Loc.Get("level_master.crystal_connection_header"), "the reading came to the part on the hero");
        text.Should().Contain(Loc.Get("level_master.crystal_fade"), "the reading came to its end");
        bool Says(string key, params object[] args) => text.Contains(Loc.Get("level_master.crystal_" + key, args).Trim());
        bool flirting = new[] { "open", "warm", "guarded", "closed", "no_attraction" }.Any(k => Says("flirt_" + k));
        return $"flirting: {flirting}; romantic nature: {Says("trait_sensual")}; drawn to: {Says("orientation", Loc.Get("base.orientation_bisexual"))}";
    }

    [Theory] [InlineData(false)] [InlineData(true)]
    public async Task TheCrystalBall_SaysNoneOfItOfThem(bool ticked) =>
        (await TheBallOn(await SixteenYearOld(ticked))).Should().Be("flirting: False; romantic nature: False; drawn to: False");

    [Fact]
    public async Task TheCrystalBall_OfTheHerosOwnChild_SaysOnlyWhomTheyAreDrawnTo() =>
        (await TheBallOn(GrownChild())).Should().Be("flirting: False; romantic nature: False; drawn to: True");

    [Fact]
    public async Task TheCrystalBall_SaysAllOfItOfAGrownStranger() =>
        (await TheBallOn(Townsperson("Maelis", 25.5))).Should().Be("flirting: True; romantic nature: True; drawn to: True");
}
