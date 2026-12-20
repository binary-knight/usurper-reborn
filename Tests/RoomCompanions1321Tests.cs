using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class DungeonEventParty1318Tests
{
    private sealed class RoomRolls1321(int percent) : Random
    {
        public int Checks { get; private set; }
        public override int Next(int maxValue)
        {
            if (maxValue == 100) { Checks++; return percent; }
            Assert.Equal(1, maxValue);
            return 0;
        }

        // Count the opportunity but stay outside the actual quest scene.
        public override double NextDouble() { Checks++; return 0.95; }
    }

    private Companion Mira1321(string state)
    {
        lead.Context!.InitializeSystems();
        ReadingParty();
        Set("currentDungeonLevel", 45);
        var system = CompanionSystem.Instance;
        var mira = system.GetCompanion(CompanionId.Mira)!;
        mira.IsRecruited = true;
        mira.PersonalQuestStarted = true;
        Assert.True(system.SetActiveCompanions(new List<CompanionId> { mira.Id }));
        var actor = Assert.Single(system.GetCompanionsAsCharacters());
        Assert.True(actor.IsAlive);
        Assert.Equal(2, dungeon.teammates.Count);
        if (state != "behind") dungeon.teammates.Add(actor);
        switch (state)
        {
            case "waiting": actor.WaitingAt = new WaitMark(45, "other"); break;
            case "fallen": actor.HP = 0; break;
            case "dead": mira.IsDead = true; break;
            case "unavailable": mira.IsRecruited = false; break;
            case "retired": Assert.True(system.SetActiveCompanions(new List<CompanionId>())); break;
        }
        return mira;
    }

    [Theory]
    [InlineData("present")]
    [InlineData("behind")]
    [InlineData("waiting")]
    [InlineData("fallen")]
    [InlineData("dead")]
    [InlineData("unavailable")]
    [InlineData("retired")]
    public void Room1321_OnlyACompanionHereCanSpeak(string state)
    {
        var mira = Mira1321(state);
        Assert.Null(dungeon.IdleSpeaker(new RoomRolls1321(15)));
        var speaker = dungeon.IdleSpeaker(new RoomRolls1321(14));
        if (state == "present") Assert.Equal(mira.Id, speaker);
        else Assert.Null(speaker);
    }

    [Theory]
    [InlineData("present")]
    [InlineData("behind")]
    [InlineData("waiting")]
    [InlineData("fallen")]
    [InlineData("dead")]
    public async Task Room1321_CompanionStoryAndQuestRollOnlyWhenPresent(string state)
    {
        var mira = Mira1321(state);
        var chain = new RoomRolls1321(99);
        var quest = new RoomRolls1321(99);
        Set("dungeonRandom", quest);
        await Run("CheckCompanionChainBeats", hero, chain);
        await Run("CheckCompanionQuestEncounters", hero, new DungeonRoom());
        Assert.Equal(state == "present" ? 1 : 0, chain.Checks);
        Assert.Equal(state == "present" ? 1 : 0, quest.Checks);
        Assert.Equal(0, mira.PersonalQuestBeat);
        Assert.False(mira.PersonalQuestCompleted);
    }
}
