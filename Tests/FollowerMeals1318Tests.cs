using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class FollowerMeals1318Tests : IDisposable
{
    private readonly bool priorPacing = Pacing.Disabled;
    public FollowerMeals1318Tests() => Pacing.Disabled = true;
    public void Dispose() => Pacing.Disabled = priorPacing;

    private static Character Fed(string name, bool follower = true)
    {
        var c = new Character
        {
            Name1 = name, Name2 = name, Class = CharacterClass.Warrior, AI = CharacterAI.Human,
            Race = CharacterRace.Human, Level = 14, BaseMaxHP = 500, HP = 500, MaxHP = 500,
            BaseStrength = 80, BaseDefence = 40, BaseDexterity = 30, BaseAgility = 25, BaseConstitution = 30,
            CombatSpeed = CombatSpeed.Instant, Gold = 80, Stamina = 100, WellRestedCombats = 1, WellRestedBonus = 0.15f,
            FoodBuffType = 3, FoodBuffValue = 0.15f, FoodBuffCombats = 5,
            SongBuffType = 4, SongBuffValue = 0.10f, SongBuffValue2 = 0.10f, SongBuffCombats = 5
        };
        c.RecalculateStats();
        c.HP = c.MaxHP;
        if (follower) c.RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream());
        return c;
    }

    private static List<Monster> Encounter() => new()
    {
        new Monster { Name = "Sewer Rat", Level = 1, HP = 1, MaxHP = 1, Strength = 1, Experience = 5, Gold = 3 }
    };

    private static CombatEngine Engine(Action<int> onRead)
    {
        var term = new TerminalEmulator(new LineStream(Enumerable.Repeat("R", 12), onRead), new MemoryStream());
        var engine = new CombatEngine(term);
        engine.SeedRandomForTests(121);
        return engine;
    }

    private static void CheckEnded(Character c, long before)
    {
        c.FoodBuffCombats.Should().Be(4);
        c.SongBuffCombats.Should().Be(4);
        c.WellRestedCombats.Should().Be(0);
        c.IronRationsFightOpen.Should().BeFalse();
        c.MaxHP.Should().Be(before);
        c.HP.Should().BeLessThanOrEqualTo(before);
    }

    [Fact]
    public async Task Retreat_ParticipantsBenefitOnceAndWaitingOrFallenAlliesAreSkipped()
    {
        var owner = Fed("Leader", false);
        owner.SmokeBombs = 1;
        var member = Fed("Follower");
        long before = member.MaxHP;
        var waiting = Fed("Waiting");
        waiting.WaitingAt = new WaitMark(6, "camp");
        var fallen = Fed("Fallen");
        fallen.HP = 0;
        var standby = Fed("Helper", false);
        var roster = new List<Character> { member, waiting, fallen, standby };
        long during = 0;
        var engine = Engine(i =>
        {
            if (i == 0) during = member.MaxHP;
        });
        var result = await engine.PlayerVsMonsters(owner, Encounter(), roster, offerMonkEncounter: false);
        result.Outcome.Should().Be(CombatOutcome.PlayerEscaped);
        during.Should().Be(before + (long)(before * member.FoodBuffValue));
        CheckEnded(member, before);
        owner.FoodBuffCombats.Should().Be(4);
        owner.SongBuffCombats.Should().Be(4);
        foreach (var skipped in new[] { waiting, fallen, standby })
        {
            skipped.WellRestedCombats.Should().Be(1);
            skipped.FoodBuffCombats.Should().Be(5);
            skipped.SongBuffCombats.Should().Be(5);
            skipped.IronRationsFightOpen.Should().BeFalse();
        }
        fallen.HP.Should().Be(0);
    }

    [Fact]
    public async Task Song_TheLastFightGetsTheBonusAndClearsBothValues()
    {
        var owner = Fed("Leader", false);
        owner.SmokeBombs = 1;
        var member = Fed("Follower");
        member.SongBuffCombats = 1;
        bool active = false;
        var engine = Engine(_ => active = member.HasActiveSongBuff);
        await engine.PlayerVsMonsters(owner, Encounter(), new List<Character> { member }, offerMonkEncounter: false);
        active.Should().BeTrue();
        member.SongBuffCombats.Should().Be(0);
        member.SongBuffType.Should().Be(0);
        member.SongBuffValue.Should().Be(0);
        member.SongBuffValue2.Should().Be(0);
    }

    [Fact]
    public async Task Disconnect_ClosesRationsEvenIfTheRemoteTerminalWasCleared()
    {
        var owner = Fed("Leader", false);
        var member = Fed("Follower");
        var roster = new List<Character> { member };
        long before = member.MaxHP;
        bool active = false;
        var engine = Engine(i =>
        {
            active = member.IronRationsFightOpen;
            member.RemoteTerminal = null;
            roster.Clear();
            throw new IOException("scripted disconnect");
        });
        var error = await Record.ExceptionAsync(() => engine.PlayerVsMonsters(owner, Encounter(), roster, offerMonkEncounter: false));
        error.Should().NotBeNull();
        active.Should().BeTrue();
        CheckEnded(member, before);
    }
}
