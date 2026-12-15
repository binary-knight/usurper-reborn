using Xunit;

namespace UsurperReborn.Tests;

public partial class GroupCombat1318Tests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LootOrder_QuitDoesNotSkipTheNextPlayer(bool quitDuringOffer)
    {
        TrackVisit();
        var leader = result.Player;
        var last = result.Teammates[1];
        var roster = new[] { leader, follower, last };
        Assert.Same(leader, engine.NextLootRecipient(roster));
        if (quitDuringOffer) Assert.Same(follower, engine.NextLootRecipient(roster));

        LeaveDungeon();
        Assert.Same(last, engine.NextLootRecipient(roster));
        Assert.Same(leader, engine.NextLootRecipient(roster));
        Assert.Same(last, engine.NextLootRecipient(roster));
    }
}
