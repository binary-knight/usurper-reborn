using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Channels;
using System.Threading.Tasks;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public class BossPotion1318Tests : IDisposable
{
    private readonly bool pacing = Pacing.Disabled;
    private readonly int wait = GameConfig.ModBossPotionCooldownRounds;
    private readonly string language = GameConfig.Language;
    private readonly Action<string?, Func<string, string>>? sink = CombatEngine.GroupBroadcastSink;

    public BossPotion1318Tests()
    {
        Pacing.Disabled = true;
        GameConfig.Language = "en";
    }

    public void Dispose()
    {
        Pacing.Disabled = pacing;
        GameConfig.ModBossPotionCooldownRounds = wait;
        GameConfig.Language = language;
        CombatEngine.GroupBroadcastSink = sink;
    }

    private static Character Hero(string name) => new()
    {
        Name1 = name, Name2 = name, Class = CharacterClass.Warrior, Race = CharacterRace.Human,
        AI = CharacterAI.Human, HP = 200, MaxHP = 400, BaseMaxHP = 400, Level = 20, Mental = 100,
        CombatSpeed = CombatSpeed.Instant, Healing = 12, PotionCooldownRounds = 9
    };

    private static BossCombatContext Boss() => new()
    {
        BossData = OldGodsData.GetGodBossData(OldGodType.Maelketh),
        GodType = OldGodType.Maelketh, AttacksPerRound = 0
    };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Clock_OneDrinkAffectsOnlyItsOwnerAndEndsWithTheFight(int cooldown)
    {
        GameConfig.ModBossPotionCooldownRounds = cooldown;
        var owner = Hero("Captain");
        var member = Hero("Scout");
        var waiting = Hero("Guard");
        waiting.WaitingAt = new WaitMark(6, "camp");
        member.RemoteTerminal = waiting.RemoteTerminal = new TerminalEmulator(Stream.Null, Stream.Null);
        member.CombatInputChannel = Channel.CreateBounded<string>(1);
        var counters = new List<(int owner, int member)>();
        int moves = 0;
        CombatEngine.GroupBroadcastSink = (_, build) =>
        {
            if (!build("en").Contains(Loc.Get("combat.group_leader_turn", member.DisplayName))) return;
            member.CombatInputChannel!.Writer.TryWrite(++moves == 1 ? "I" : "D");
        };
        var input = new LineStream(Enumerable.Repeat("D", 12), i =>
        {
            counters.Add((owner.PotionCooldownRounds, member.PotionCooldownRounds));
            if (i == cooldown + 1)
            {
                // Exercise the same cleanup as a disconnect during a new cooldown.
                owner.PotionCooldownRounds = member.PotionCooldownRounds = 2;
                throw new IOException("scripted end of encounter");
            }
        });
        var engine = new CombatEngine(new TerminalEmulator(input, Stream.Null)) { BossContext = Boss() };
        engine.SeedRandomForTests(1318);
        var enemy = new Monster { Name = "Watcher", IsBoss = true, Level = 20, HP = 4000, MaxHP = 4000, IsActive = true };
        var error = await Record.ExceptionAsync(() => engine.PlayerVsMonsters(owner, new List<Monster> { enemy },
            new List<Character> { member, waiting }, offerMonkEncounter: false).WaitAsync(TimeSpan.FromSeconds(6)));
        Assert.NotNull(error);
        Assert.IsNotType<TimeoutException>(error);
        Assert.True(member.Healing < 12);
        Assert.Equal(12, owner.Healing);
        Assert.Equal(cooldown + 2, counters.Count);
        Assert.Equal((0, 0), counters.First());
        for (int i = 0; i <= cooldown; ++i)
            Assert.Equal((0, cooldown - i), counters[i + 1]);
        Assert.Equal(0, owner.PotionCooldownRounds);
        Assert.Equal(0, member.PotionCooldownRounds);
        Assert.Equal(9, waiting.PotionCooldownRounds);
    }

    [Theory]
    [InlineData("en", "BBS")]
    [InlineData("en", "ScreenReader")]
    [InlineData("en", "Standard")]
    [InlineData("hu", "BBS")]
    [InlineData("hu", "ScreenReader")]
    [InlineData("hu", "Standard")]
    public void Menu_ShowTheWaitBeforeSelectingItem(string lang, string menu)
    {
        GameConfig.Language = lang;
        var hero = Hero("Scout");
        hero.PotionCooldownRounds = 10;
        var output = new MemoryStream();
        var term = new TerminalEmulator(Stream.Null, output);
        var engine = new CombatEngine(term) { BossContext = Boss() };
        var label = Loc.Get("combat.potion_cooldown", 10);
        typeof(CombatEngine).GetMethod("ShowDungeonCombatMenu" + menu, BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(engine, new object[] { hero, false, false, new List<(string, string, bool)>(), true, GodDomain.None });
        term.StreamWriterInternal?.Flush();
        string row = Assert.Single(UIHelper.StripAnsi(Encoding.UTF8.GetString(output.ToArray())).Split('\n'), l => l.Contains(label));
        Assert.Contains("I", row);
        Assert.True(UIHelper.VisibleLength(row.TrimEnd()) <= 79, row);
    }

    [Fact]
    public void Automatic_DoNotSpendACombatTurnRequestingAnUnavailablePotion()
    {
        var hero = Hero("Scout");
        hero.AutoCombatHealPercent = 50;
        hero.PotionCooldownRounds = 1;
        Assert.False(CombatEngine.ShouldAutoCombatHeal(hero));
        hero.PotionCooldownRounds = 0;
        Assert.True(CombatEngine.ShouldAutoCombatHeal(hero));
    }

    [Fact]
    public void Web_OnlyAnActiveWaitInThisBossFightDisablesAPotion()
    {
        var hero = Hero("Scout");
        var engine = new CombatEngine(new TerminalEmulator(Stream.Null, Stream.Null)) { BossContext = Boss() };
        var item = () => engine.MultiMonsterMenuGroups(hero, GodDomain.None, false, false)
            .SelectMany(g => g.Items).Single(i => i.Key == "I");
        Assert.False(item().Enabled);
        Assert.Equal(Loc.Get("combat.potion_cooldown", 9), item().Label);
        hero.PotionCooldownRounds = 0;
        Assert.True(item().Enabled);
        hero.PotionCooldownRounds = 2;
        engine.BossContext = null;
        Assert.True(item().Enabled);
    }
}
