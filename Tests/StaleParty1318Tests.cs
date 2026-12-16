using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.18: the saved dungeon party brings back an NPC only while it is on the player's team, or as the player's
/// spouse or lover. One sacked, or trimmed by the world sim from a team over the cap, stays out, gets one line and
/// leaves the saved list. All in memory.
/// </summary>
[Collection("SharedGameSingletons")]
public class StaleParty1318Tests
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private const string Crew = "Stale Party Crew";

    private static NPC Npc(string id, string team) => new()
    {
        ID = id, Name1 = "Stale " + id, Name2 = "Stale " + id, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
        Level = 20, HP = 500, MaxHP = 500, BaseMaxHP = 500, Team = team, CurrentLocation = "Main Street",
    };

    private sealed record Restored(List<Character> Party, List<string> SavedAfter, string Shown);

    private static async Task<Restored> Entry(Character hero, params NPC[] saved)
    {
        var prevLang = GameConfig.Language;
        var engine = GameEngine.Instance;
        var savedParty = engine.DungeonPartyNPCIds.ToList();
        NPCSpawnSystem.Instance.ActiveNPCs.AddRange(saved);
        try
        {
            GameConfig.Language = "en";
            engine.SetDungeonPartyNPCs(saved.Select(n => n.ID));
            var output = new MemoryStream();
            var term = new TerminalEmulator(new MemoryStream(), output);
            var dungeon = new DungeonLocation();
            typeof(BaseLocation).GetField("terminal", F)!.SetValue(dungeon, term);
            typeof(BaseLocation).GetField("currentPlayer", F)!.SetValue(dungeon, hero);
            await (Task)typeof(DungeonLocation).GetMethod("RestoreNPCTeammates", F)!.Invoke(dungeon, new object[] { term })!;
            term.StreamWriterInternal?.Flush();
            var party = ((List<Character>)typeof(DungeonLocation).GetField("teammates", F | BindingFlags.Public)!.GetValue(dungeon)!).ToList();
            string shown = Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "");
            return new Restored(party, engine.DungeonPartyNPCIds.ToList(), shown);
        }
        finally
        {
            GameConfig.Language = prevLang;
            engine.SetDungeonPartyNPCs(savedParty);
            foreach (var n in saved) NPCSpawnSystem.Instance.ActiveNPCs.Remove(n);
        }
    }

    private static Character Hero() => new() { Name1 = "Stale Hero", Name2 = "Stale Hero", Team = Crew, Level = 20, HP = 300, MaxHP = 300 };

    [Fact]
    public async Task ASackedMember_DoesNotComeBack_GetsALine_AndLeavesTheSavedList()
    {
        var mate = Npc("stale1318_mate", Crew);
        var sacked = Npc("stale1318_sacked", "");
        var r = await Entry(Hero(), mate, sacked);
        r.Party.Should().Contain(mate, "a member still on the team comes back");
        r.Party.Should().NotContain(sacked);
        r.SavedAfter.Should().NotContain(sacked.ID).And.Contain(mate.ID);
        r.Shown.Should().Contain(Loc.GetIn("en", "dungeon.teammate_left_team", sacked.DisplayName));
    }

    [Fact]
    public async Task AMemberOnAnotherTeam_DoesNotComeBack()
    {
        var moved = Npc("stale1318_moved", "Some Other Crew");
        var r = await Entry(Hero(), moved);
        r.Party.Should().NotContain(moved);
    }

    [Fact]
    public async Task AMemberTrimmedByTheWorldSim_DoesNotComeBack()
    {
        var team = Enumerable.Range(1, 12).Select(i => Npc($"stale1318_trim{i}", Crew)).ToList();
        var leavers = WorldSimulator.TrimOverCapTeams(team, _ => 1, new Random(9)).Single().Leavers;
        leavers.Should().HaveCount(3, "twelve NPCs and the player are thirteen slots of ten");
        var stayer = team.First(n => n.Team == Crew);
        var r = await Entry(Hero(), leavers[0], stayer);
        r.Party.Should().Contain(stayer).And.NotContain(leavers[0]);
    }

    [Fact]
    public async Task ALoverOffTheTeam_StillComesBack()
    {
        var lover = Npc("stale1318_lover", "");
        var lovers = RomanceTracker.Instance.CurrentLovers;
        var entry = new Lover { NPCId = lover.ID, NPCName = lover.Name2, LoveLevel = 50 };
        lovers.Add(entry);
        try
        {
            var r = await Entry(Hero(), lover);
            r.Party.Should().Contain(lover);
            r.SavedAfter.Should().Contain(lover.ID);
        }
        finally { lovers.Remove(entry); }
    }

    [Fact]
    public async Task ALoverRecordedByNameOnly_StillComesBack()
    {
        // the party's add path finds a partner by ID, then by name (NPCSpawnSystem.ResolvePartnerNpc); so does the rejoin
        var lover = Npc("stale1318_named", "");
        var lovers = RomanceTracker.Instance.CurrentLovers;
        var entry = new Lover { NPCId = "stale1318_old_id", NPCName = lover.Name2, LoveLevel = 50 };
        lovers.Add(entry);
        try
        {
            var r = await Entry(Hero(), lover);
            r.Party.Should().Contain(lover);
            r.Shown.Should().NotContain(Loc.GetIn("en", "dungeon.teammate_left_team", lover.DisplayName));
        }
        finally { lovers.Remove(entry); }
    }

    [Fact]
    public async Task APlayerWithNoTeam_GetsNoTeamlessNpcBack()
    {
        var stray = Npc("stale1318_stray", "");
        var hero = Hero();
        hero.Team = "";
        var r = await Entry(hero, stray);
        r.Party.Should().NotContain(stray, "an empty team is no team");
    }
}
