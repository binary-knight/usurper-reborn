using System.Reflection;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

// Use the real three-session group fixture, with the follower's own quest list.
public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData("DescendStairs", 21)]
    [InlineData("ChangeDungeonLevel", 24)]
    [InlineData("DescendDeeper", 21)]
    [InlineData("MysteriousPortalEncounter", 25)]
    [InlineData("IncreaseDifficulty", 25)]
    public async Task Travel1321_EachTravelerGetsOneArrivalWithoutSharingStory(string path, int end)
    {
        var shared = new Economy1310Tests.SharedState();
        try
        {
            var captain = result.Player;
            var late = result.Teammates[1];
            var dungeon = new DungeonLocation();
            lead.Context!.Player = captain;
            lead.Context.InitializeSystems();
            actor.Context!.InitializeSystems();
            observer.Context!.InitializeSystems();
            typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(dungeon, captain);
            typeof(DungeonLocation).GetField("dungeonRandom", Private)!.SetValue(dungeon, path == "MysteriousPortalEncounter" ? new PortalDown() : new Random(1321));
            typeof(DungeonLocation).GetField("currentDungeonLevel", Private)!.SetValue(dungeon, 20);
            typeof(DungeonLocation).GetField("currentFloor", Private)!.SetValue(dungeon, new DungeonFloor { Level = 20 });
            group.CurrentFloor = 20;
            var main = TravelObjective(captain, QuestTarget.SurviveDungeon);
            QuestSystem.OnDungeonFloorReached(captain, 20);
            var survive = TravelObjective(follower, QuestTarget.SurviveDungeon);
            var reach = TravelObjective(follower, QuestTarget.ReachFloor);
            var after = TravelObjective(late, QuestTarget.SurviveDungeon);
            follower.LastDungeonFloor = 9;
            survive.TargetId = "9";
            survive.CurrentProgress = 2;
            follower.Statistics.DeepestDungeonLevel = 19;
            TravelJoin(dungeon, follower, actor);
            Assert.Equal((2, "20", 20), (survive.CurrentProgress, survive.TargetId, reach.CurrentProgress));
            Assert.Equal(20, follower.Statistics.DeepestDungeonLevel);
            Assert.Equal(0, late.Statistics.DeepestDungeonLevel);

            await TravelMove(dungeon, path, path == "MysteriousPortalEncounter" ? "E" : "24");
            Assert.Equal(end, group.CurrentFloor);
            Assert.Equal(end - 20, main.CurrentProgress);
            Assert.Equal(end - 20 + 2, survive.CurrentProgress);
            Assert.Equal(end, reach.CurrentProgress);
            Assert.Equal(end, follower.Statistics.DeepestDungeonLevel);
            Assert.Equal(2, follower.Statistics.TotalDungeonFloorsCovered);
            Assert.Equal(9, follower.LastDungeonFloor);
            Assert.Empty(follower.ClearedSpecialFloors);
            Assert.False(actor.Context.Story.IsGodResolved(OldGodType.Maelketh));
            Assert.Equal(0, after.CurrentProgress);

            TravelJoin(dungeon, late, observer);
            Assert.Equal(end.ToString(), after.TargetId);
            Assert.Equal(0, after.CurrentProgress);
            if (end == 25)
            {
                await TravelMove(dungeon, "DescendStairs", "");
                Assert.Equal(25, group.CurrentFloor);
                Assert.Equal(2, follower.Statistics.TotalDungeonFloorsCovered);
            }
            await TravelMove(dungeon, "ChangeDungeonLevel", "-1");
            Assert.Equal(0, after.CurrentProgress);
            Assert.Equal(end, late.Statistics.DeepestDungeonLevel);
            Assert.Equal(end - 1, group.CurrentFloor);
            // A session may drop before cleanup can remove its character from the roster.
            actor.IsGroupFollower = false;
            await TravelMove(dungeon, "ChangeDungeonLevel", "+1");
            Assert.Equal(1, after.CurrentProgress);
            Assert.Equal(end - 20 + 2, survive.CurrentProgress);
            Assert.Equal(3, follower.Statistics.TotalDungeonFloorsCovered);
            Assert.Equal(end - 20 + 1, main.CurrentProgress);
        }
        finally { shared.Restore(); }
    }

    private sealed class PortalDown : Random
    {
        public override int Next(int maxValue) => maxValue == 100 ? 0 : base.Next(maxValue);
        public override int Next(int minValue, int maxValue) => minValue == 5 && maxValue == 11 ? 5 : base.Next(minValue, maxValue);
    }

    private static QuestObjective TravelObjective(Character player, QuestTarget target)
    {
        var q = QuestSystem.CreateDungeonQuest(target, 2, null, 30);
        q.Occupier = player.Name2;
        var objective = q.Objectives.Single(o => o.ObjectiveType == QuestObjectiveType.ReachDungeonFloor);
        objective.RequiredProgress = target == QuestTarget.ReachFloor ? 25 : 14;
        return objective;
    }

    private void TravelJoin(DungeonLocation dungeon, Character hero, PlayerSession session)
    {
        SessionContext.Current = session.Context;
        try { Assert.True(dungeon.TryJoinParty(hero, session.Context!.Terminal, session, lead)); }
        finally { SessionContext.Current = lead.Context; }
    }

    private static async Task TravelMove(DungeonLocation dungeon, string path, string answer)
    {
        var term = new TerminalEmulator(new LineStream(new[] { answer }.Concat(Enumerable.Repeat("", 20))), Stream.Null);
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(dungeon, term);
        await (Task)typeof(DungeonLocation).GetMethod(path, Private)!.Invoke(dungeon, null)!;
    }
}
