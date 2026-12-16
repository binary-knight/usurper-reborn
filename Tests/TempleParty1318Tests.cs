using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class TempleParty1318Tests
{
    private readonly Character hero = TeamCornerRig.Hero(team: "Pilgrims");

    private static Character Companion(CompanionId id) => new()
    {
        Name1 = id.ToString(), Name2 = id.ToString(), IsCompanion = true, CompanionId = id,
        HP = 20, MaxHP = 120, Mana = 13, MaxMana = 100
    };

    private static NPC Ally(string id) => TeamCornerRig.Npc(id, id, "Pilgrims");

    [Fact]
    public async Task TempleRoster_CompanionsFirstThenEligibleSavedAlliesUpToFour()
    {
        var first = Companion(CompanionId.Mira);
        var second = Companion(CompanionId.Aldric);
        var absent = Companion(CompanionId.Lyris);
        absent.WaitingAt = new WaitMark(85, "hall");
        var dead = Ally("fallen");
        dead.HP = 0;
        var former = Ally("former");
        former.Team = "";
        var jailed = Ally("jailed");
        jailed.DaysInPrison = 1;
        var a = Ally("west");
        var b = Ally("east");
        var c = Ally("south");
        var saved = new[] { "fallen", "jailed", "lost", "former", "east", "east", "west", "south" };
        var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "Y" }), output);
        var party = await TempleLocation.ChooseAurelionParty(hero, term,
            () => (new[] { absent, first, Companion(CompanionId.Mira), second }, saved, new List<NPC> { c, a, former, dead, jailed, b }));
        Assert.Equal(new Character[] { first, second, b, a }, party);
        Assert.Equal((20L, 13L), (first.HP, (long)first.Mana));
        Assert.Equal("Main Street", b.CurrentLocation);
        term.StreamWriterInternal?.Flush();
        var text = Encoding.UTF8.GetString(output.ToArray());
        Assert.Contains(Loc.Get("temple.bring_allies").Trim(), text);
        Assert.Contains(b.DisplayName, text);
        Assert.DoesNotContain(jailed.DisplayName, text);
    }

    [Fact]
    public async Task TempleChoice_DeclineOrNoEligibleAlliesKeepsTheSoloRoute()
    {
        var friend = Companion(CompanionId.Mira);
        var term = new TerminalEmulator(new LineStream(new[] { "N" }), new MemoryStream());
        var solo = await TempleLocation.ChooseAurelionParty(hero, term, () => (new[] { friend }, null, null));
        Assert.NotNull(solo);
        Assert.Empty(solo);
        var silent = new MemoryStream();
        var alone = new TerminalEmulator(Stream.Null, silent);
        friend.Lifecycle = AllyLifecycle.Downed;
        var none = await TempleLocation.ChooseAurelionParty(hero, alone, () => (new[] { friend }, null, null));
        Assert.NotNull(none);
        Assert.Empty(none);
        Assert.Empty(silent.ToArray());
    }

    [Fact]
    public async Task TempleChoice_NoAnswerOrChangedRosterCancelsBeforeCombat()
    {
        var npc = Ally("guest");
        var roster = new List<NPC> { npc };
        var ids = new[] { npc.ID };
        var empty = new TerminalEmulator(new LineStream(Enumerable.Repeat("?", 12)), new MemoryStream());
        Assert.Null(await TempleLocation.ChooseAurelionParty(hero, empty, () => (Array.Empty<Character>(), ids, roster)));

        var input = new LineStream(new[] { "Y" }, _ => npc.DaysInPrison = 1);
        var term = new TerminalEmulator(input, new MemoryStream());
        var other = Companion(CompanionId.Mira);
        Assert.Null(await TempleLocation.ChooseAurelionParty(hero, term, () => (new[] { other }, ids, roster)));
        Assert.Single(roster);
        Assert.Equal("guest", ids[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TempleSnapshot_ReplacingEitherListInvalidatesTheOffer(bool replaceWorld)
    {
        var npc = Ally("guest");
        var roster = new List<NPC> { npc };
        var ids = new[] { npc.ID };
        var input = new LineStream(new[] { "Y" }, _ =>
        {
            if (replaceWorld) roster = new List<NPC> { Ally("guest") };
            else ids = Array.Empty<string>();
        });
        var term = new TerminalEmulator(input, new MemoryStream());
        var confirmed = await TempleLocation.ChooseAurelionParty(hero, term,
            () => (Array.Empty<Character>(), ids, roster));
        Assert.Null(confirmed);
    }

    [Fact]
    public async Task TempleSnapshot_TheSameCompanionJoinsWithCurrentHealthAndMana()
    {
        var mira = Companion(CompanionId.Mira);
        var current = Companion(CompanionId.Mira);
        current.HP = 14;
        current.Mana = 9;
        var input = new LineStream(new[] { "Y" }, _ => mira = current);
        var term = new TerminalEmulator(input, new MemoryStream());
        var party = await TempleLocation.ChooseAurelionParty(hero, term, () => (new[] { mira }, null, null));
        Assert.Same(current, Assert.Single(party!));
    }
}
