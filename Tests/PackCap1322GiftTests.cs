using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22 pack cap: the Renown gift (AlignmentSystem.TryGrantRenownGift) is skipped on a full pack with a short line;
/// the Good merchant's gold and the Holy heal still land.
/// </summary>
[Collection("SharedGameSingletons")]
public class PackCap1322GiftTests
{
    private static async Task<(Character hero, long goldBefore, long hpBefore, string text)> Event(int pack, long chivalry, long darkness)
    {
        var c = StatRewards1115Tests.Fresh("PackCapGift");
        c.Chivalry = chivalry;
        c.Darkness = darkness;
        c.Level = 30;
        c.HP = c.MaxHP / 2;
        Fill(c, pack);
        long gold = c.Gold, hp = c.HP;
        var alignment = new AlignmentSystem();
        typeof(AlignmentSystem).GetField("_random", PI)!.SetValue(alignment, new ScriptRandom(0, 0));
        var s = new Screen();
        bool pacing = Pacing.Disabled;
        Pacing.Disabled = true;
        try { (await alignment.CheckAlignmentEvent(c, s.Term)).Should().BeTrue(); }
        finally { Pacing.Disabled = pacing; }
        return (c, gold, hp, s.Flat);
    }

    [Fact]
    public async Task PackCap1322_Gift_Holy_From49_GetsTheGift()
    {
        var (c, _, hp, _) = await Event(49, 900, 0);
        c.Inventory.Count.Should().Be(50);
        c.HP.Should().BeGreaterThan(hp);
    }

    [Fact]
    public async Task PackCap1322_Gift_Holy_At50_KeepsTheHeal_NoItem_AndSaysSo()
    {
        var (c, _, hp, text) = await Event(50, 900, 0);
        c.Inventory.Count.Should().Be(50, "the gift is skipped on a full pack");
        c.HP.Should().BeGreaterThan(hp, "the Holy heal still lands");
        text.Should().Contain(Loc.Get("alignment.event_renown_gift_full"));
    }

    [Fact]
    public async Task PackCap1322_Gift_Good_From49_GetsTheGift_AndKeepsTheGold()
    {
        var (c, gold, _, text) = await Event(49, 700, 200);
        c.Inventory.Count.Should().Be(50, "the gift fills the last space");
        Added(c).Should().ContainSingle();
        c.Gold.Should().BeGreaterThan(gold, "the merchant's gold lands as well");
        text.Should().NotContain(Loc.Get("alignment.event_renown_gift_full"));
    }

    [Fact]
    public async Task PackCap1322_Gift_Good_At50_KeepsTheGold_NoItem_AndSaysSo()
    {
        var (c, gold, _, text) = await Event(50, 700, 200);
        c.Inventory.Count.Should().Be(50, "the gift is skipped on a full pack");
        c.Gold.Should().BeGreaterThan(gold, "the merchant's gold still lands");
        text.Should().Contain(Loc.Get("alignment.event_renown_gift_full"));
    }
}
