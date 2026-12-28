using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.24: a newcomer to town has all nine attributes from the first minute, the ones a load of the game would give.
/// Made by the call the world simulator makes for every arrival; the simulator's choice of when is not walked.
/// </summary>
[Collection("SharedGameSingletons")]
public class NewcomerStats1324Tests : IDisposable
{
    private readonly TownRig1324 _town = new();
    private readonly System.Collections.Generic.List<string> _names = NPCNameRegistry.Export();

    public void Dispose()
    {
        _town.Dispose();
        NPCNameRegistry.Reset();
        NPCNameRegistry.ReserveAll(_names);
    }

    private static long[] Live(NPC n) => new[] { n.Strength, n.Defence, n.Agility, n.Dexterity, n.Stamina, n.Constitution, n.Intelligence, n.Wisdom, n.Charisma };
    private static long[] Base(NPC n) => new[] { n.BaseStrength, n.BaseDefence, n.BaseAgility, n.BaseDexterity, n.BaseStamina, n.BaseConstitution, n.BaseIntelligence, n.BaseWisdom, n.BaseCharisma };

    private static NPC[] Arrivals(bool online, bool pool)
    {
        TeamCornerRig.SetOnline(online);
        try
        {
            return Enumerable.Range(0, 60).Select(i => NPCSpawnSystem.Instance.GenerateImmigrantNPC(
                (CharacterRace)(i % 10), i % 2 == 0 ? CharacterSex.Male : CharacterSex.Female, 1 + i, forRecruitPool: pool)!).ToArray();
        }
        finally { TeamCornerRig.SetOnline(false); }
    }

    [Theory] [InlineData(false, false)] [InlineData(true, false)] [InlineData(true, true)]
    public void ANewcomer_HasAllNineAttributes_AndKeepsThemWhenTheyAreWorkedOut(bool online, bool pool)
    {
        foreach (var npc in Arrivals(online, pool))
        {
            Live(npc).Should().OnlyContain(v => v > 0, "{0} of level {1} on arrival", npc.Class, npc.Level);
            Base(npc).Should().Equal(Live(npc), "the base holds what the newcomer shows");
            npc.RecalculateStats();   // the first piece of gear, the first level, the start of a fight
            Live(npc).Should().OnlyContain(v => v > 0, "{0} of level {1} worked out anew", npc.Class, npc.Level);
        }
    }

    [Fact]
    public void ALoad_FindsNothingToMend_AndTheNewcomerIsWhatTheMendingWouldHaveMade()
    {
        var engine = RuntimeHelpers.GetUninitializedObject(typeof(GameEngine));
        var mend = typeof(GameEngine).GetMethod("ValidateAndFixNPCBaseStats", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var npc in Arrivals(online: true, pool: false))
        {
            var before = Base(npc);
            mend.Invoke(engine, new object[] { npc });
            Base(npc).Should().Equal(before);
            npc.BaseDexterity = npc.BaseStamina = npc.BaseConstitution = npc.BaseIntelligence = npc.BaseWisdom = npc.BaseCharisma = 0;
            mend.Invoke(engine, new object[] { npc });
            Base(npc).Should().Equal(before, "{0} of level {1}", npc.Class, npc.Level);
        }
    }
}
