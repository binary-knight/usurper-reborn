using System;
using System.Collections.Generic;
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

    [Fact]
    public async Task PackCap1322_Healer_ShortOfGold_ShowsWhatTheGoldCovers()
    {
        long full = FullHealTaxed();
        long perHp = Math.Max(2, full / 500);
        string text = await Prompt(100);
        var m = Afford.Match(text);
        m.Success.Should().BeTrue("the amount the gold covers is shown before the prompt");
        long.Parse(m.Groups[1].Value).Should().Be(100 / perHp);
        text.IndexOf(m.Value).Should().BeLessThan(text.IndexOf(Loc.Get("healer.hp_prompt").Trim()));
    }

    [Fact]
    public async Task PackCap1322_Healer_JustShortOfTheFullHeal_ShowsAtMostTheHpMissing()
    {
        long full = FullHealTaxed();
        long perHp = Math.Max(2, full / 500);
        long gold = full - 1;
        (gold / perHp).Should().BeGreaterThan(500, "the per-HP rate rounds down, so this gold would read as more than is missing");
        var m = Afford.Match(await Prompt(gold));
        m.Success.Should().BeTrue();
        long.Parse(m.Groups[1].Value).Should().Be(500);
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
