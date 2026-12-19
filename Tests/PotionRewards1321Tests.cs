using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class PotionRewards1321Tests
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    [Theory]
    [InlineData(30, 20, 29)]
    [InlineData(30, 48, 1)]
    [InlineData(30, 49, 0)]
    [InlineData(30, 50, 0)]
    [InlineData(36, 54, 1)]
    [InlineData(38, 56, 1)]
    [InlineData(1, 19, 1)]
    [InlineData(1, 20, 0)]
    [InlineData(60, 1, 50)]
    public void QuestUsesTheShopCapacity(int level, long before, long gain)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        var hero = new Character { Level = level, Healing = before };
        var quest = new Quest { RewardType = QuestRewardType.Potions, Reward = 1 };
        typeof(QuestSystem).GetMethod("ApplyQuestReward", PrivateStatic)!
            .Invoke(null, new object[] { hero, quest, 50L, term });
        Assert.Equal(before + gain, hero.Healing);
        term.StreamWriterInternal!.Flush();
        var expected = gain == 50 ? Loc.Get("quest.reward_potions", gain)
            : Loc.Get("quest.reward_potions_capped", gain, level + 19);
        Assert.Contains(expected.Trim(), Encoding.UTF8.GetString(output.ToArray()));
    }

    [Theory]
    [InlineData(54, 3)]
    [InlineData(56, 1)]
    [InlineData(57, 0)]
    [InlineData(58, 0)]
    public async Task OutpostReportsOnlyWhatFits(long before, long gain)
    {
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "" }), output);
        var hero = new Character { Level = 38, Healing = before };
        await (Task)typeof(RareEncounters).GetMethod("DwarvenOutpostEncounter", PrivateStatic)!
            .Invoke(null, new object[] { term, hero, 31 })!;
        Assert.Equal(before + gain, hero.Healing);
        term.StreamWriterInternal!.Flush();
        var expected = gain == 0 ? Loc.Get("dungeon.merchant_full_potions")
            : Loc.Get("encounter.dwarven.reward_2", gain);
        Assert.Contains(expected, Encoding.UTF8.GetString(output.ToArray()));
    }
}
