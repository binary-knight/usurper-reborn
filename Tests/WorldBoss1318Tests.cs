using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using UsurperRemake;
using UsurperRemake.Data;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public partial class WorldBoss1318Tests : IDisposable
{
    private readonly WorldBossSystem _system = new() { SaveHook = _ => Task.FromResult(true) };
    private readonly WorldBossDefinition _def = WorldBossDatabase.GetBossById("shadowlord_malachar")!;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"wb1318-{Guid.NewGuid():N}.db");
    private SqlSaveBackend? _db;
    private SqlSaveBackend Db => _db ??= new SqlSaveBackend(_path);
    private readonly string _language = GameConfig.Language;

    public WorldBoss1318Tests() => GameConfig.Language = "en";

    public void Dispose()
    {
        GameConfig.Language = _language;
        if (_db == null) return;
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    private object? Invoke(string method, params object[] args) =>
        typeof(WorldBossSystem).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_system, args);

    private static Character Hero() => new()
    {
        Name1 = "hero", Name2 = "Hero", Class = CharacterClass.Cleric, Level = 35, HP = 255, MaxHP = 256,
        Mana = 500, MaxMana = 500, Strength = 150, Wisdom = 120, Constitution = 100, CurrentCombatStamina = 500,
        Spell = new() { new() { true, false } }, Healing = 3,
    };

    private async Task<WorldBossInfo> Spawn()
    {
        var data = new WorldBossRuntimeData { DefinitionId = _def.Id, ScaledStrength = 50, ScaledDefence = 90, CurrentPhase = 1 };
        int id = await Db.SpawnScheduledWorldBoss(_def.Name, 35, WorldBossMath.MaxHP(35, 90), 3,
            JsonSerializer.Serialize(data), _def.Id, DateTime.UtcNow, 35, 2);
        return (await Db.GetWorldBossById(id))!;
    }

    private static string Text(MemoryStream output) =>
        Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r", "");

    private async Task<string> Fight(Character hero, WorldBossInfo boss, Stream input)
    {
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(input, output);
        await (Task)Invoke("RunWorldBossCombat", hero, terminal, Db, boss)!;
        Assert.Null(terminal.CurrentInputGuard);
        return Text(output);
    }

    [Fact]
    public void Focus_DistinguishesUnsetSelfAndAnotherFighter()
    {
        var boss = new WorldBossInfo();
        var roster = new List<(string, string)> { ("hero", "Hero"), ("ally", "Ally") };
        Assert.Equal("The boss has no current target.", WorldBossSystem.FocusLine(boss, roster, false));
        Assert.Equal(Loc.Get("world_boss.focus_you"), WorldBossSystem.FocusLine(boss, roster, true));
        boss.FocusPlayer = "ally";
        Assert.Equal(Loc.Get("world_boss.focus_other", "Ally"), WorldBossSystem.FocusLine(boss, roster, false));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    public void Board_UsesLivePhaseAndSeparatesBasicAttacksFromTheTelegraphCycle(int phase, int attacks)
    {
        var boss = new WorldBossInfo { Phase = phase, BossLevel = 35, CurrentHP = 100, MaxHP = 100, ExpiresAt = DateTime.UtcNow.AddHours(1) };
        var data = new WorldBossRuntimeData { CurrentPhase = 1, AttacksPerRound = 3 };
        foreach (string language in new[] { "en", "hu" })
        {
            GameConfig.Language = language;
            using var output = new MemoryStream();
            var terminal = new TerminalEmulator(new MemoryStream(), output);
            Invoke("DrawBossStatusScreen", terminal, boss, data, _def);
            var text = Text(output);
            Assert.Contains(Loc.Get("world_boss.phase_label", phase, 3), text);
            Assert.Contains($"{Loc.Get("world_boss.attacks_per_round")}: {attacks}", text);
            Assert.Contains(Loc.Get("world_boss.telegraphs", "").Trim(), text);
            foreach (var ability in WorldBossSystem.TelegraphCycle(_def, 3))
                Assert.Equal(WorldBossSystem.TelegraphCycle(_def, phase).Contains(ability), text.Replace("\n", " ").Contains(_def.LocAbilityName(ability)));
            foreach (var row in text.Split('\n').Where(r => !r.StartsWith("╔") && !r.StartsWith("║") && !r.StartsWith("╚")))
                Assert.True(row.Length <= 79, row);
        }
    }

    [Theory]
    [InlineData(1, "1 hero fighting")]
    [InlineData(2, "2 heroes fighting")]
    [InlineData(0, "0 heroes fighting")]
    public void Town_ShowsTheRightFighterCount(int count, string expected)
    {
        _system.Snapshot = new() { Active = true, BossName = "Dread Serpent Nidhogg", HpPercent = 100, Engaged = count, ExpiresUtc = DateTime.UtcNow.AddHours(3) };
        Assert.Contains(expected, _system.TownLine());
        Assert.True(_system.TownLine()!.Length <= 77);
        GameConfig.Language = "hu";
        Assert.True(_system.TownLine()!.Length <= 77);
    }

    [Fact]
    public void AnExpiredWindowHasNoLiveTownBanner()
    {
        _system.Snapshot = new() { Active = true, BossName = _def.Name, ExpiresUtc = DateTime.UtcNow.AddSeconds(-1) };
        Assert.Null(_system.TownLine());
        Assert.Null(_system.ActiveBossName);
    }

    [Theory]
    [InlineData("C", 255)]
    [InlineData("C", 256)]
    [InlineData("C", 255, 8)]
    [InlineData("C", 256, 8)]
    [InlineData("L", 255)]
    [InlineData("L", 256)]
    public async Task Casts_ReportOnlyHealthRestored(string action, int hp, int spell = 1)
    {
        var hero = Hero();
        hero.HP = hp;
        // Exercise both Cure Light and Cure Critical, which have different effect text.
        if (spell > 1)
        {
            hero.Spell.Clear();
            for (int i = 1; i <= spell; i++)
                hero.Spell.Add(new() { i == spell, false });
        }
        using var output = new MemoryStream();
        var terminal = new TerminalEmulator(new MemoryStream("1\n"u8.ToArray()), output);
        await (Task<long>)Invoke("ProcessPlayerAction", action, hero, terminal, _def, new WorldBossRuntimeData(), new Random(17), new WorldBossCombatState())!;
        var text = Text(output);
        Assert.Contains(Loc.Get("world_boss.healed_for", 256 - hp, 256, 256), text);
        Assert.DoesNotContain("regains", text);
        Assert.Equal(256, hero.HP);
    }

    // Return exactly one line per read so another session can finish the encounter at a chosen prompt.
    private sealed class Input(int changeAt, Func<Task> change, params string[] lines) : MemoryStream
    {
        private int _index;
        public bool Cancelled { get; private set; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            int i = _index++;
            if (i == changeAt) await change();
            if (i >= lines.Length) return 0;
            if (lines[i] == "wait")
            {
                try { await Task.Delay(TimeSpan.FromSeconds(3), token); }
                finally { Cancelled = token.IsCancellationRequested; }
            }
            return Encoding.UTF8.GetBytes(lines[i] + "\n", buffer.Span);
        }
    }

    [Theory]
    [InlineData("A", 0)]
    [InlineData("P", 0)]
    [InlineData("F", 0)]
    [InlineData("L", 1)]
    [InlineData("C", 1)]
    [InlineData("I", 1)]
    public async Task DefeatDuringInput_DiscardsEvenNestedChoicesBeforeTakingAction(string action, int index)
    {
        var boss = await Spawn();
        var hero = Hero();
        var input = new Input(index, () => Db.RecordWorldBossDamage(boss.Id, "ally", boss.MaxHP, 35), action, "1", "", "");
        string text = await Fight(hero, boss, input);
        Assert.Contains(Loc.Get("world_boss.already_defeated", _def.Name), text);
        Assert.DoesNotContain("You strike", text);
        Assert.DoesNotContain("POWER ATTACK!", text);
        Assert.DoesNotContain(Loc.Get("world_boss.power_attack_miss"), text);
        Assert.DoesNotContain(Loc.Get("world_boss.you_challenge", _def.Name), text);
        Assert.Equal(255, hero.HP);
        Assert.Equal(3, hero.Healing);
        Assert.Equal(500, hero.Mana);
        Assert.Equal(0, Db.GetWorldBossCooldownSeconds(boss.Id, "hero"));
        Assert.Equal(boss.MaxHP, (await Db.GetWorldBossDamageLeaderboard(boss.Id)).Sum(e => e.DamageDealt));
    }

    [Fact]
    public async Task Defeat_InterruptsAnIdleReadAndLeavesTheNextPromptUsable()
    {
        var boss = await Spawn();
        var input = new Input(0, async () =>
        {
            await Db.RecordWorldBossDamage(boss.Id, "ally", boss.MaxHP, 35);
            await _system.SettleKill(Db, (await Db.GetWorldBossById(boss.Id))!);
        }, "wait", "");
        try
        {
            string text = await Fight(Hero(), boss, input);
            Assert.Contains(Loc.Get("world_boss.already_defeated", _def.Name), text);
            Assert.Contains(Loc.Get("world_boss.rounds_fought", 0), text);
            Assert.True(input.Cancelled);
        }
        finally { WorldEventSystem.Instance.ClearAllEvents(); }
    }

    [Fact]
    public async Task WithdrawnEncounter_DoesNotCelebrateOrAttackAReplacement()
    {
        var boss = await Spawn();
        await Db.WithdrawWorldBoss(boss.Id);
        var replacement = await Spawn();
        string text = await Fight(Hero(), boss, new MemoryStream("\n"u8.ToArray()));
        Assert.Contains(Loc.Get("world_boss.window_closed", _def.Name), text);
        Assert.DoesNotContain(Loc.Get("world_boss.realm_celebrates"), text);
        Assert.Empty(await Db.GetWorldBossDamageLeaderboard(replacement.Id));
    }

    // In-memory session directory only. No listener or network connection.
    private sealed class Sessions : IDisposable
    {
        private readonly MudServer? previous = MudServer.Instance;
        private readonly MudServer directory = new(0, ":memory:");

        public PlayerSession Login(string account, string key, Character? current)
        {
            var session = new PlayerSession(account, "Web", null!, Stream.Null, null!, directory, default) { IsInGame = true };
            var context = new SessionContext
            {
                Username = account, CharacterKey = key, Language = "hu", Engine = new GameEngine { CurrentPlayer = current }
            };
            typeof(PlayerSession).GetProperty("Context")!.SetValue(session, context);
            directory.ActiveSessions[account.ToLowerInvariant()] = session;
            return session;
        }

        public void Dispose() =>
            typeof(MudServer).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, previous);
    }

    [Theory]
    [InlineData("Hero", "hero", "hero", true)]
    [InlineData("Hero__alt", "hero__alt", "hero__alt", true)]
    [InlineData("Hero", "hero", "hero__alt", false)]
    [InlineData("Hero__alt", "hero__alt", "hero", false)]
    [InlineData("Hero", null, "hero", false)]
    [InlineData("Hero", "hero__alt", "hero", false)]
    [InlineData("Hero__alt", "hero", "hero", false)]
    [InlineData("Hero", "", "hero", true)]
    [InlineData("Hero", "hero", "hero", false, false)]
    public async Task Notices_ReachOnlyTheLoadedFighter(string selected, string? loaded, string row, bool expected, bool inGame = true)
    {
        using var sessions = new Sessions();
        var hero = Hero();
        hero.Name1 = loaded ?? "";
        var session = sessions.Login("Hero", selected, loaded == null ? null : hero);
        session.IsInGame = inGame;
        var boss = await Spawn();
        await Db.RecordWorldBossDamage(boss.Id, row, boss.MaxHP / 3, 35, "Hero");
        await Db.RecordWorldBossDamage(boss.Id, "offline", boss.MaxHP / 3, 35, "Hero");
        await _system.PayWithdrawal(Db, boss);
        if (expected)
            Assert.Contains(Loc.GetIn("hu", "world_boss.rewards_waiting"), Assert.Single(session.IncomingMessages));
        else Assert.Empty(session.IncomingMessages);
        Assert.Single(Db.GetUndeliveredWorldBossRewards(row));
        Assert.Single(Db.GetUndeliveredWorldBossRewards("offline"));
        session.IncomingMessages.Clear();

        WorldBossSystem.TellFighters(Db, boss.Id, row, _ => "excluded");
        Assert.Empty(session.IncomingMessages);
        WorldBossSystem.TellFighters(Db, boss.Id, null, lang => lang);
        if (expected) Assert.Equal("  hu", Assert.Single(session.IncomingMessages));
        else Assert.Empty(session.IncomingMessages);
    }

    [Theory]
    [InlineData("hero")]
    [InlineData("hero__alt")]
    public async Task Kill_BroadcastExcludesTheKillersAccountAndNotifiesTheOtherScorer(string key)
    {
        using var sessions = new Sessions();
        var hero = Hero();
        hero.Name1 = key;
        var killer = sessions.Login("hero", key, hero);
        var ally = sessions.Login("ally", "ally__alt", new Character { Name1 = "ally__alt", Name2 = "Hero" });
        var boss = await Spawn();
        await Db.RecordWorldBossDamage(boss.Id, "ally__alt", boss.MaxHP - 5355, 35);
        await Db.RecordWorldBossDamage(boss.Id, key, 5354, 35);
        try
        {
            await Fight(hero, boss, new MemoryStream("A\n\n"u8.ToArray()));
            Assert.Empty(killer.IncomingMessages);
            Assert.Collection(ally.IncomingMessages,
                line => Assert.Contains(Loc.GetIn("hu", "world_boss.defeat_broadcast", _def.Name, hero.DisplayName), line),
                line => Assert.Contains(Loc.GetIn("hu", "world_boss.rewards_waiting"), line));
            Assert.Empty(Db.GetUndeliveredWorldBossRewards(key));
            Assert.Single(Db.GetUndeliveredWorldBossRewards("ally__alt"));
        }
        finally { WorldEventSystem.Instance.ClearAllEvents(); }
    }

    [Fact]
    public async Task TheImmediateRecipientIsExcludedWhileTheRewardIsStillPending()
    {
        var boss = await Spawn();
        await Db.InsertWorldBossReward(new WorldBossReward { BossId = boss.Id, Night = boss.Nights, PlayerName = "hero", BossName = boss.BossName });
        Assert.True(_system.ShouldNotifyReward(Db, boss, "kill", "hero"));
        Invoke("ClearDefeatedBoss", boss.Id, "hero");
        Invoke("ClearDefeatedBoss", boss.Id, null!);
        Assert.False(_system.ShouldNotifyReward(Db, boss, "kill", "hero"));
        Assert.Single(Db.GetUndeliveredWorldBossRewards("hero"));
    }

    [Fact]
    public async Task Kill_ClearsEvenAStaleTickAndNotifiesOnlyOtherUnpaidScorers()
    {
        var boss = await Spawn();
        var schedule = new WorldBossSchedule { SpawnedBossId = boss.Id };
        Invoke("RefreshSnapshot", Db, boss, schedule);
        Assert.NotNull(_system.TownLine());
        await Db.RecordWorldBossDamage(boss.Id, "ally", boss.MaxHP - 5355, 35);
        await Db.RecordWorldBossDamage(boss.Id, "hero", 5354, 35);
        var hero = Hero();
        try
        {
            string text = await Fight(hero, boss, new MemoryStream("A\n\n"u8.ToArray()));
            Assert.Contains("Reward score: 37%", text);
            Assert.Null(_system.TownLine());
            Assert.Null(_system.ActiveBossName);
            Invoke("RefreshSnapshot", Db, boss, schedule);
            Assert.False(_system.Snapshot.Active);
            Assert.Empty(Db.GetUndeliveredWorldBossRewards("hero"));
            Assert.Single(hero.Inventory);
            var gold = hero.Gold;
            await _system.DeliverWorldBossRewards(hero, Db, new TerminalEmulator(new MemoryStream(), new MemoryStream()));
            Assert.Equal(gold, hero.Gold);
            Assert.Single(hero.Inventory);
            Assert.True(_system.ShouldNotifyReward(Db, boss, "kill", "ally"));
            Assert.False(_system.ShouldNotifyReward(Db, boss, "kill", "hero"));
            Assert.False(_system.ShouldNotifyReward(Db, boss, "withdraw", "ally"));
            var row = Assert.Single(Db.GetUndeliveredWorldBossRewards("ally"));
            await Db.MarkWorldBossRewardDelivered(row.Id);
            Assert.False(_system.ShouldNotifyReward(Db, boss, "kill", "ally"));
        }
        finally { WorldEventSystem.Instance.ClearAllEvents(); }
    }
}
