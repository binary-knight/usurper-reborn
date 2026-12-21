using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using Xunit;
using static UsurperReborn.Tests.PackCap1322Rig;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.22: before the Healer asks how much HP to restore, a player whose gold does not cover the full heal is told how
/// much it does cover (the taxed figure the refusal uses, at most the HP missing). Not shown while Blessed Rain makes
/// healing free, nor when the gold covers it all.
/// </summary>
[Collection("SharedGameSingletons")]
public sealed class PackCap1322HealerTests : IDisposable
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly King? _kingBefore = CastleLocation.GetCurrentKing();
    private readonly FactionSaveData _factionsBefore = FactionSystem.Instance.Serialize();
    private readonly List<WorldEventSystem.WorldEvent> _eventsBefore = WorldEventSystem.Instance.GetActiveEvents();

    public PackCap1322HealerTests()
    {
        Events().Clear();
        FactionSystem.Instance.Reset();
        var king = King.CreateNewKing("Pc Ruler", CharacterAI.Human, CharacterSex.Male);
        king.KingTaxPercent = 5;
        king.CityTaxPercent = 2;
        CastleLocation.SetKing(king);
    }

    public void Dispose()
    {
        CastleLocation.SetKing(_kingBefore!);
        FactionSystem.Instance.Reset();
        FactionSystem.Instance.Deserialize(_factionsBefore);
        Events().Clear();
        Events().AddRange(_eventsBefore);
        typeof(WorldEventSystem).GetMethod("RecalculateGlobalModifiers", F)!.Invoke(WorldEventSystem.Instance, null);
    }

    private static List<WorldEventSystem.WorldEvent> Events() =>
        (List<WorldEventSystem.WorldEvent>)typeof(WorldEventSystem).GetField("_activeEvents", F)!.GetValue(WorldEventSystem.Instance)!;

    private static Character Wounded(long gold) => new()
    {
        Name1 = "pc", Name2 = "Pc Hero", Class = CharacterClass.Warrior, Race = CharacterRace.Human, Level = 20,
        HP = 500, MaxHP = 1000, BaseMaxHP = 1000, Mental = 50, Gold = gold, AI = CharacterAI.Human,
    };

    /// <summary>Opens the HP prompt and answers 0, so only the line before the prompt can name an amount.</summary>
    private static async Task<string> Prompt(long gold)
    {
        var hero = Wounded(gold);
        var healer = new HealerLocation();
        var s = At(healer, hero, "0");
        await WithSaves((_, _) => Call(healer, "HealHP"));
        hero.Gold.Should().Be(gold);
        return s.Text;
    }

    private static long FullHealTaxed() => CityControlSystem.CalculateHealingTaxedPrice(500 * 2).total;

    private static readonly Regex Afford = new(Regex.Escape(Loc.Get("healer.can_afford_up_to", 987654)).Replace("987654", @"(\d+)"));

    // Tax 5% + 2% on 500 HP at 2 gold: the full heal is 1,000 + 50 + 20 = 1,070. 100 gold pays for 47 HP
    // (94 + 4 + 1 = 99; 48 HP would be 101) and 1,069 gold for 499 HP (998 + 49 + 19 = 1,066).
    [Fact]
    public async Task PackCap1322_Healer_ShortOfGold_ShowsWhatTheGoldCovers()
    {
        FullHealTaxed().Should().Be(1070);
        string text = await Prompt(100);
        var m = Afford.Match(text);
        m.Success.Should().BeTrue("the amount the gold covers is shown before the prompt");
        long.Parse(m.Groups[1].Value).Should().Be(47);
        text.IndexOf(m.Value).Should().BeLessThan(text.IndexOf(Loc.Get("healer.hp_prompt").Trim()));
    }

    [Fact]
    public async Task PackCap1322_Healer_JustShortOfTheFullHeal_ShowsAtMostTheHpMissing()
    {
        FullHealTaxed().Should().Be(1070);
        var m = Afford.Match(await Prompt(1069));
        m.Success.Should().BeTrue();
        long.Parse(m.Groups[1].Value).Should().Be(499);
    }

    /// <summary>Opens the HP prompt with the given answer and returns the screen; the gold and HP are left as the heal left them.</summary>
    private static async Task<(string text, Character hero)> Heal(long gold, long hp)
    {
        var hero = Wounded(gold);
        var healer = new HealerLocation();
        var s = At(healer, hero, $"{hp}");
        await WithSaves((_, _) => Call(healer, "HealHP"));
        return (s.Text, hero);
    }

    private static void Faith(int rank)
    {
        FactionSystem.Instance.Reset();
        var data = FactionSystem.Instance.Serialize();
        data.PlayerFaction = (int)Faction.TheFaith;
        data.FactionRank = rank;
        FactionSystem.Instance.Deserialize(data);
    }

    /// <summary>
    /// The number shown is exact with tax, as a member's always was and now everyone's is: a heal of exactly that many
    /// HP is paid, one more is refused with nothing taken, and the refusal names the same number.
    /// </summary>
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(-1, 3)]
    [InlineData(-1, 100)]
    [InlineData(-1, 517)]
    [InlineData(-1, 905)]
    [InlineData(-1, 1069)]
    [InlineData(0, 100)]
    [InlineData(0, 517)]
    [InlineData(0, 905)]
    [InlineData(8, 0)]
    [InlineData(8, 100)]
    [InlineData(8, 517)]
    [InlineData(8, 690)]
    public async Task PackCap1322_Healer_ShownNumberIsExact(int faithRank, long gold)
    {
        if (faithRank >= 0) Faith(faithRank);
        var m = Afford.Match(await Prompt(gold));
        m.Success.Should().BeTrue();
        long shown = long.Parse(m.Groups[1].Value);
        shown.Should().BeLessThan(500, "the gold in these cases does not cover the full heal");

        if (shown > 0)
        {
            var (_, paid) = await Heal(gold, shown);
            paid.HP.Should().Be(500 + shown, "a heal of exactly the shown number is paid");
            paid.Gold.Should().BeLessThanOrEqualTo(gold).And.BeGreaterThanOrEqualTo(0);
        }

        var (text, refused) = await Heal(gold, shown + 1);
        refused.HP.Should().Be(500, "one HP more than shown is refused");
        refused.Gold.Should().Be(gold);
        text.Should().Contain(Loc.Get("healer.cant_afford_healing").Trim());
        Afford.Matches(text).Select(x => long.Parse(x.Groups[1].Value)).Should().OnlyContain(n => n == shown,
            "the line before the prompt and the refusal name the same number");
    }

    [Fact]
    public async Task PackCap1322_Healer_GoldCoversTheFullHeal_NoLine()
    {
        Afford.IsMatch(await Prompt(FullHealTaxed())).Should().BeFalse();
    }

    [Fact]
    public async Task PackCap1322_Healer_BlessedRain_NoLine()
    {
        Events().Add(new WorldEventSystem.WorldEvent { Type = WorldEventSystem.EventType.BlessedRain, Title = "Blessed Rain", Description = "", DaysRemaining = 2 });
        typeof(WorldEventSystem).GetMethod("RecalculateGlobalModifiers", F)!.Invoke(WorldEventSystem.Instance, null);
        Afford.IsMatch(await Prompt(0)).Should().BeFalse();
    }
}
