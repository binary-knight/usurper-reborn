using System.Linq;
using UsurperRemake;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    private void MeetGod()
    {
        lead.Context!.Story = new StoryProgressionSystem();
        lead.Context.Story.UpdateGodState(OldGodType.Maelketh, GodStatus.Defeated);
        void Join(PlayerSession session, Character player)
        {
            session.GroupLeaderSession = lead;
            session.Context!.Engine = new GameEngine { CurrentPlayer = player };
            session.Context.Story = new StoryProgressionSystem();
        }
        Join(actor, follower);
        Join(observer, result.Teammates[1]);
        result.Monsters[0].OldGod = OldGodType.Maelketh;
        result.Monsters[0].Name = "Maelketh";
        result.Monsters[0].IsBoss = true;
    }

    [Fact]
    public void Witness_TwoFightersRememberTheGodWithoutCopyingTheLeadersOutcome()
    {
        MeetGod();
        var story = actor.Context!.Story;
        story.CollectedSeals.Add(SealType.Creation);
        var previous = story.OldGodStates[OldGodType.Maelketh].Status;
        var second = observer.Context!.Story;
        second.UpdateGodState(OldGodType.Maelketh, GodStatus.Allied);
        engine.BroadcastGroupIntroduction(result, result.Monsters);
        engine.BroadcastGroupIntroduction(result, result.Monsters);
        Assert.Contains(actor.IncomingMessages, text => text.Contains("Maelketh"));
        Assert.True(story.OldGodStates[OldGodType.Maelketh].HasBeenEncountered);
        Assert.Equal(previous, story.OldGodStates[OldGodType.Maelketh].Status);
        Assert.False(story.IsGodResolved(OldGodType.Maelketh));
        Assert.Single(story.OldGodStates.Values.Where(god => god.HasBeenEncountered));
        Assert.Empty(story.EventLog);
        Assert.Empty(story.CollectedArtifacts);
        Assert.Equal(SealType.Creation, Assert.Single(story.CollectedSeals));
        Assert.Equal(GodStatus.Allied, second.OldGodStates[OldGodType.Maelketh].Status);
        Assert.Single(second.EventLog);
        Assert.Equal(GodStatus.Defeated, lead.Context!.Story.OldGodStates[OldGodType.Maelketh].Status);
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("away")]
    [InlineData("dead")]
    [InlineData("other-leader")]
    [InlineData("different-character")]
    [InlineData("not-in-party")]
    public void Witness_OnlyAFighterInThisEncounterLearnsTheName(string reason)
    {
        MeetGod();
        switch (reason)
        {
            case "ordinary": result.Monsters[0].OldGod = null; break;
            case "away": actor.IsGroupFollower = false; break;
            case "dead": follower.HP = 0; break;
            case "other-leader": actor.GroupLeaderSession = observer; break;
            case "different-character": actor.Context!.Engine!.CurrentPlayer = TeamCornerRig.Hero(); break;
            case "not-in-party": result.Teammates.Remove(follower); break;
        }
        engine.BroadcastGroupIntroduction(result, result.Monsters);
        Assert.False(actor.Context!.Story.OldGodStates[OldGodType.Maelketh].HasBeenEncountered);
        Assert.Equal(reason != "ordinary", observer.Context!.Story.OldGodStates[OldGodType.Maelketh].HasBeenEncountered);
    }
}
