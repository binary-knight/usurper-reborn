using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake;
using UsurperRemake.Locations;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class LevelStats1318Tests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static Character Cleric() => new()
    {
        Name1 = "LevelStats", Name2 = "LevelStats", AI = CharacterAI.Human,
        Level = 22, Experience = GameConfig.GetExperienceForLevel(23),
        Race = CharacterRace.Dwarf, Class = CharacterClass.Cleric,
        BaseConstitution = 58, BaseIntelligence = 69, BaseWisdom = 79, BaseAgility = 20,
        BaseStrength = 20, BaseDexterity = 20, BaseCharisma = 20, BaseStamina = 20, BaseDefence = 20,
        BaseMaxHP = 388, BaseMaxMana = 565, HP = 1, Mana = 0, TrainingPoints = 0
    };

    private static (long, long, long, long, long, long, long) Stats(Character c) =>
        (c.MaxHP, c.MaxMana, c.Constitution, c.Intelligence, c.Wisdom, c.Defence, c.MaxCombatStamina);

    private static Character RoundTrip(Character c)
    {
        var saved = (PlayerData)typeof(SaveSystem).GetMethod("SerializePlayer", Private)!
            .Invoke(SaveSystem.Instance, new object[] { c })!;
        var data = JsonSerializer.Deserialize<PlayerData>(JsonSerializer.Serialize(saved))!;
        return (Character)typeof(GameEngine).GetMethod("RestorePlayerFromSaveData", Private)!
            .Invoke(GameEngine.Instance, new object[] { data })!;
    }

    [Theory]
    [InlineData(false, 641, 1316)]
    [InlineData(true, 1328, 0)]
    public void AutoLevel_RefillsAtTheNewLevel_AndSurvivesLoadAndFightStart(bool physical, long hp, long mana)
    {
        var c = Cleric();
        if (physical)
        {
            c.Level = 25;
            c.Experience = GameConfig.GetExperienceForLevel(26);
            c.Class = CharacterClass.Barbarian;
            c.Race = CharacterRace.Troll;
            c.BaseConstitution = 161;
            c.BaseMaxHP = 560;
            c.BaseMaxMana = 0;
        }
        c.RecalculateStats();
        LevelMasterLocation.CheckAutoLevelUp(c).Should().Be(1);
        (c.HP, c.MaxHP, c.Mana, c.MaxMana).Should().Be((hp, hp, mana, mana));
        c.BaseMaxHP.Should().Be(physical ? 577 : 399);
        c.BaseMaxMana.Should().Be(physical ? 3 : 580, "neutral alignment adds 3 to the base only for a noncaster");

        var loaded = RoundTrip(c);
        Stats(loaded).Should().Be(Stats(c));
        (loaded.HP, loaded.Mana).Should().Be((hp, mana));
        c.HP -= 5;
        c.Mana = 0;
        LevelMasterLocation.CheckAutoLevelUp(c).Should().Be(0);
        c.RecalculateStats();
        Stats(c).Should().Be(Stats(loaded));
        (c.HP, c.Mana).Should().Be((hp - 5, 0L), "ordinary recalculation never heals");
    }

    [Theory]
    [InlineData("1", 23, 6)]
    [InlineData("A", 24, 13)]
    [InlineData("auto", 24, 13)]
    public async Task ManualAndAuto_BankedLevels_TrainOncePerLevelAndRefillOnce(string choice, int level, int points)
    {
        var c = Cleric();
        c.BaseIntelligence = 38;
        c.BaseWisdom = 34; // 72 combined, then 79 and 86, crossing the second training threshold
        c.Experience = GameConfig.GetExperienceForLevel(24);
        c.RecalculateStats();
        var seen = new List<int>();
        c.OnLevelUp += hero =>
        {
            seen.Add(hero.Level);
            hero.MaxHP.Should().Be(hero.BaseMaxHP + StatEffectsSystem.GetConstitutionHPBonus(hero.Constitution, hero.Level));
            hero.MaxMana.Should().Be(hero.BaseMaxMana + StatEffectsSystem.GetIntelligenceManaBonus(hero.Intelligence, hero.Level)
                + StatEffectsSystem.GetWisdomManaBonus(hero.Wisdom));
        };

        if (choice == "auto")
            LevelMasterLocation.CheckAutoLevelUp(c).Should().Be(2);
        else
            await RaiseAtMaster(c, choice);

        c.Level.Should().Be(level);
        seen.Should().Equal(level == 23 ? new[] { 23 } : new[] { 23, 24 });
        c.TrainingPoints.Should().Be(points);
        var before = Stats(c);
        c.RecalculateStats();
        Stats(c).Should().Be(before);
        (c.HP, c.Mana).Should().Be((c.MaxHP, c.MaxMana));
    }

    private static async Task RaiseAtMaster(Character c, string choice)
    {
        var master = new LevelMasterLocation();
        var term = new TerminalEmulator(new LineStream(new[] { choice, "" }), new MemoryStream());
        typeof(BaseLocation).GetField("terminal", Private)!.SetValue(master, term);
        typeof(BaseLocation).GetField("currentPlayer", Private)!.SetValue(master, c);
        var neutral = typeof(LevelMasterLocation).GetField("NeutralMaster", BindingFlags.NonPublic | BindingFlags.Static)!;
        typeof(LevelMasterLocation).GetField("currentMaster", Private)!.SetValue(master, neutral.GetValue(null));
        var backend = typeof(SaveSystem).GetField("backend", Private)!;
        var original = SaveSystem.Instance.Backend;
        bool reader = GameConfig.ScreenReaderMode;
        try
        {
            GameConfig.ScreenReaderMode = true;
            backend.SetValue(SaveSystem.Instance, DispatchProxy.Create<ISaveBackend, MagicHaggle124Tests.NullBackend>());
            await (Task)typeof(LevelMasterLocation).GetMethod("AttemptLevelRaise", Private)!.Invoke(master, null)!;
        }
        finally
        {
            backend.SetValue(SaveSystem.Instance, original);
            GameConfig.ScreenReaderMode = reader;
        }
    }

    private static SessionContext Account(int cycle, bool unlocked)
    {
        var meta = new MetaProgressionSystem(Guid.NewGuid().ToString("N"));
        if (unlocked) meta.UnlockedBonuses.Add("OCEANS_BLESSING");
        return new SessionContext { MetaProgression = meta, Story = new StoryProgressionSystem { CurrentCycle = cycle } };
    }

    [Theory]
    [InlineData(2, true, false, 9)]
    [InlineData(1, true, true, 8)]
    [InlineData(2, false, true, 8)]
    public void GroupedLevel_UsesTheFollowersOwnCycleUnlockAwakeningAndGrief(
        int cycle, bool unlocked, bool leaderUnlocked, int points)
    {
        var old = SessionContext.Current;
        using var owner = Account(cycle, unlocked);
        using var leader = Account(2, leaderUnlocked);
        var c = Cleric();
        c.BaseWisdom = 65;
        c.GriefWisdom = 5;
        AwakeningBonus.Stamp(c, 4);
        try
        {
            SessionContext.Current = owner;
            c.RecalculateStats();
            c.RemoteTerminal = new TerminalEmulator(new MemoryStream(), new MemoryStream());
            c.StampMetaStatMultiplier();
            SessionContext.Current = leader;
            LevelMasterLocation.CheckAutoLevelUp(c).Should().Be(1);
            c.TrainingPoints.Should().Be(points);
            c.BaseWisdom.Should().Be(69);
            c.Wisdom.Should().Be(points == 9 ? 89 : 77, "grief and awakening precede the owner's multiplier");
            var grouped = Stats(c);
            SessionContext.Current = owner;
            c.RemoteTerminal = null;
            c.RecalculateStats();
            Stats(c).Should().Be(grouped);
            (c.HP, c.Mana).Should().Be((c.MaxHP, c.MaxMana));
        }
        finally { SessionContext.Current = old; }
    }
}
