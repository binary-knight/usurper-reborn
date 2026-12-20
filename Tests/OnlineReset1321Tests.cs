using System.Reflection;
using System.Text;
using UsurperRemake;
using UsurperRemake.BBS;
using UsurperRemake.Locations;
using UsurperRemake.Systems;
using UsurperRemake.UI;
using UsurperRemake.Utils;
using Xunit;

namespace UsurperReborn.Tests;

[Collection("SharedGameSingletons")]
public sealed class OnlineReset1321Tests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo Online = typeof(DoorMode).GetField("_onlineMode", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly FieldInfo DoorSession = typeof(DoorMode).GetField("_sessionInfo", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly FieldInfo Mail = typeof(MailSystem).GetField("mailDatabase", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly FieldInfo Maintenance = typeof(DailySystemManager).GetField("maintenanceSystem", Private)!;
    private readonly Economy1310Tests.SharedState shared = new();
    private readonly Character? prior = GameEngine.Instance.CurrentPlayer;
    private readonly object? online = Online.GetValue(null);
    private readonly object? doorSession = DoorSession.GetValue(null);
    private readonly object? mail = Mail.GetValue(null);
    private readonly DailySystemManager daily = DailySystemManager.Instance;
    private readonly MaintenanceSystem world = new(new TerminalUI());
    private readonly object? previousMaintenance;
    private readonly bool pacing = Pacing.Disabled;
    private readonly List<NPC> hires = new();

    public OnlineReset1321Tests()
    {
        previousMaintenance = Maintenance.GetValue(daily);
        Maintenance.SetValue(daily, world);
        typeof(DailySystemManager).GetField("autoSaveEnabled", Private)!.SetValue(daily, false);
        typeof(MaintenanceSystem).GetField("lastMaintenanceDate", Private)!.SetValue(world, DateTime.MinValue);
        Mail.SetValue(null, Activator.CreateInstance(Mail.FieldType));
        Online.SetValue(null, true);
        Pacing.Disabled = true;
    }

    public void Dispose()
    {
        foreach (var npc in hires) NPCSpawnSystem.Instance.ActiveNPCs.Remove(npc);
        Pacing.Disabled = pacing;
        Online.SetValue(null, online);
        DoorSession.SetValue(null, doorSession);
        Mail.SetValue(null, mail);
        GameEngine.Instance.CurrentPlayer = prior!;
        Maintenance.SetValue(daily, previousMaintenance);
        shared.Restore();
    }

    private static Character Player(string name, long potions) => new()
    {
        Name1 = name, Name2 = name, AI = CharacterAI.Human, Race = CharacterRace.Human,
        Class = CharacterClass.Warrior, Level = 38, HP = 500, MaxHP = 500, BaseMaxHP = 500,
        Healing = potions, ManaPotions = 44, ChivNr = 0, DarkNr = 3, BankGold = 10000,
        LastDailyResetBoundary = DailySystemManager.GetCurrentResetBoundary().AddHours(-1)
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryCharacterHasOneResetIndependentOfWorldOrder(bool reverse)
    {
        var characters = new[] { Player("First", 44), Player("Second", 54), Player("Third", 50) };
        DateTime? firstPass = null;
        foreach (var hero in reverse ? characters.Reverse() : characters)
        {
            GameEngine.Instance.CurrentPlayer = hero;
            Assert.True(daily.ShouldPerformDailyReset());
            await daily.CheckDailyReset();
            Assert.NotEqual(DateTime.MinValue, world.LastMaintenanceDate);
            firstPass ??= world.LastMaintenanceDate;
            Assert.Equal(firstPass.Value, world.LastMaintenanceDate);
            Assert.Equal((6, 6, 44L, 10010L), (hero.ChivNr, hero.DarkNr, hero.ManaPotions, hero.BankGold));
            hero.ChivNr--;
            var loaded = CombatCharges1321Tests.Reconnect(hero);
            GameEngine.Instance.CurrentPlayer = loaded;
            Assert.False(daily.ShouldPerformDailyReset());
            await daily.CheckDailyReset();
            Assert.Equal((5, 6, hero.Healing, 10010L), (loaded.ChivNr, loaded.DarkNr, loaded.Healing, loaded.BankGold));
        }
        Assert.Equal(new long[] { 32, 37, 35 }, characters.Select(c => c.Healing));
        Assert.False(await world.CheckAndRunMaintenance());
    }

    [Fact]
    public async Task LateLoginDoesNotNeedAnotherWorldPass()
    {
        Maintenance.SetValue(daily, null);
        foreach (var (before, after) in new[] { (20, 20), (21, 21), (22, 21), (23, 22) })
        {
            var player = Player("Late", before);
            player.LastDailyResetBoundary = player.LastDailyResetBoundary.AddDays(-3);
            GameEngine.Instance.CurrentPlayer = player;
            await daily.CheckDailyReset();
            await daily.CheckDailyReset();
            Assert.Equal(after, player.Healing);
            Assert.Equal(44, player.ManaPotions);
            Assert.Equal((6, 6), (player.ChivNr, player.DarkNr));
        }
    }

    private static void EnterDoor()
    {
        Online.SetValue(null, false);
        DoorSession.SetValue(null, new BBSSessionInfo
        {
            SourceType = DropFileType.Door32Sys, UserName = "Door", UserAlias = "Door", BBSName = "Test BBS"
        });
        Assert.True(DoorMode.IsInDoorMode);
        Assert.False(DoorMode.IsOnlineMode);
    }

    private static DailySystemManager DoorDay(Character player, DateTime lastReset, MaintenanceSystem? maintenance)
    {
        GameEngine.Instance.CurrentPlayer = player;
        var day = new DailySystemManager();
        Maintenance.SetValue(day, maintenance);
        day.LoadFromSaveData(new SaveGameData
        {
            CurrentDay = 7, LastDailyReset = lastReset, DailyCycleMode = DailyCycleMode.RealTime24Hour,
            Settings = { AutoSaveEnabled = false }
        });
        return day;
    }

    [Fact]
    public async Task DoorReset1321_EachCharacterResetsOnceAcrossOneWorldPass()
    {
        EnterDoor();
        DateTime? firstPass = null;
        foreach (var (name, before, after) in new[] { ("First", 44, 32), ("Second", 54, 37) })
        {
            var hero = Player(name, before);
            var day = DoorDay(hero, DateTime.Today.AddDays(-1), world);
            Assert.True(day.ShouldPerformDailyReset());
            await day.CheckDailyReset();
            Assert.NotEqual(DateTime.MinValue, world.LastMaintenanceDate);
            firstPass ??= world.LastMaintenanceDate;
            Assert.Equal(firstPass.Value, world.LastMaintenanceDate);
            Assert.Equal((6, 6, (long)after, 44L), (hero.ChivNr, hero.DarkNr, hero.Healing, hero.ManaPotions));

            hero.ChivNr--;
            var reloaded = DoorDay(hero, day.LastResetTime, world);
            Assert.False(reloaded.ShouldPerformDailyReset());
            await reloaded.CheckDailyReset();
            Assert.Equal((5, 6, (long)after), (hero.ChivNr, hero.DarkNr, hero.Healing));
        }
    }

    [Fact]
    public async Task DoorReset1321_LatePlayerNeedsNoSharedMaintenance()
    {
        EnterDoor();
        var hero = Player("Late", 23);
        var day = DoorDay(hero, DateTime.Today.AddDays(-3), null);
        await day.CheckDailyReset();
        Assert.Equal((6, 6, 22L, 44L), (hero.ChivNr, hero.DarkNr, hero.Healing, hero.ManaPotions));
    }

    [Fact]
    public async Task DoorReset1321_SharedPassAloneLeavesDeedsAndPotionsAlone()
    {
        EnterDoor();
        var hero = Player("Current", 44);
        var day = DoorDay(hero, DateTime.Now, world);
        Assert.False(day.ShouldPerformDailyReset());
        Assert.True(await world.CheckAndRunMaintenance());
        Assert.Equal((0, 3, 44L, 44L), (hero.ChivNr, hero.DarkNr, hero.Healing, hero.ManaPotions));
    }

    [Fact]
    public async Task WorldPassCannotRepeatOnlinePlayerWorkAndOfflineKeepsBothEffects()
    {
        var player = Player("Local", 44);
        GameEngine.Instance.CurrentPlayer = player;
        await world.RunDailyMaintenance();
        Assert.Equal((0, 3, 44L), (player.ChivNr, player.DarkNr, player.Healing));
        Online.SetValue(null, false);
        await (Task)typeof(MaintenanceSystem).GetMethod("ProcessPlayerDailyMaintenance", Private)!
            .Invoke(world, new object[] { player, new MaintenanceConfig(), true })!;
        Assert.Equal((6, 6, 32L), (player.ChivNr, player.DarkNr, player.Healing));
    }

    // Drop the connection at the first prompt, before any subsequent command or save.
    private sealed class ReceiptMenu : BaseLocation
    {
        public ReceiptMenu(Character payer, TerminalEmulator term) : base(GameLocation.NoWhere, "", "")
        {
            currentPlayer = payer;
            terminal = term;
        }

        public Task Run() => LocationLoop();
        protected override bool ShouldCheckForEncounters() => false;
        protected override Task CheckNarrativeEncounters() => Task.CompletedTask;
        protected override void DisplayLocation() { }
        protected override void ShowImmersionText() { }
        protected override Task<string> GetUserChoice() => throw new IOException("first prompt");
    }

    [Fact]
    public Task WageSave1321_FirstPromptDisconnectLeavesNoReceiptInTheSave() =>
        TeamCornerRig.Online(async (db, _) =>
        {
            var payer = Player("WagePayer", 20);
            GameEngine.Instance.CurrentPlayer = payer;
            payer.Gold = 3300;
            payer.PendingWageReceipts = [new TeamWageReceipt(1, 2700, 2700, payer.Gold)];
            string key = DoorMode.GetPlayerName();
            // The normal menu autosave is still throttled after this login save.
            Assert.True(await SaveSystem.Instance.AutoSave(payer, force: true));
            Assert.Single((await db.ReadGameData(key))!.Player.PendingWageReceipts!);
            using var output = new MemoryStream();
            var term = new TerminalEmulator(new LineStream(Array.Empty<string>()), output);
            var menu = new ReceiptMenu(payer, term);
            var drop = await Assert.ThrowsAsync<IOException>(menu.Run);
            Assert.Equal("first prompt", drop.Message);
            Assert.Contains(Loc.Get("maint.wage_receipt", 1, "2,700", "2,700", "3,300"), Town1310Tests.Plain(term, output));
            var saved = (await db.ReadGameData(key))!.Player;
            Assert.Null(saved.PendingWageReceipts);
            Assert.Equal(3300, saved.Gold);

            // A redraw without a receipt must not force another save.
            payer.Gold++;
            await Assert.ThrowsAsync<IOException>(menu.Run);
            Assert.Equal(3300, (await db.ReadGameData(key))!.Player.Gold);
        });

    [Fact]
    public async Task Wages1321_ReconnectBeforeMenuPreservesReceiptsWithoutRepeatingCharges()
    {
        var payer = Player("Payer", 20);
        payer.Team = "WageTest";
        payer.Gold = 6000;
        var hire = new NPC { Team = payer.Team, Name2 = "Hire27", Level = 27, HP = 100, MaxHP = 100 };
        hires.Add(hire);
        NPCSpawnSystem.Instance.ActiveNPCs.Add(hire);
        GameEngine.Instance.CurrentPlayer = payer;
        await daily.CheckDailyReset();

        // The session ended before the next prompt. Read in the language now selected.
        var loaded = CombatCharges1321Tests.Reconnect(payer);
        GameEngine.Instance.CurrentPlayer = loaded;
        loaded.Language = "hu";
        await daily.CheckDailyReset();
        Assert.Equal((3300L, 10010L), (loaded.Gold, loaded.BankGold));
        Assert.Equal(new TeamWageReceipt(1, 2700, 2700, 3300), Assert.Single(loaded.PendingWageReceipts!));

        // Crossing another boundary before opening a menu preserves both amounts in order.
        loaded.LastDailyResetBoundary = DailySystemManager.GetCurrentResetBoundary().AddHours(-1);
        await daily.CheckDailyReset();
        Assert.Equal(600, loaded.Gold);
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(Array.Empty<string>()), output);
        BaseLocation.ShowWageReceipt(loaded, term);
        BaseLocation.ShowWageReceipt(loaded, term);
        string first = Loc.GetIn("hu", "maint.wage_receipt", 1, "2,700", "2,700", "3,300");
        string second = Loc.GetIn("hu", "maint.wage_receipt", 1, "2,700", "2,700", "600");
        string[] lines = Town1310Tests.Plain(term, output).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(new[] { first, second }, lines);
        Assert.Null(CombatCharges1321Tests.Reconnect(loaded).PendingWageReceipts);
    }

    [Theory]
    [InlineData(5300, 5300, "en")]
    [InlineData(5299, 5299, "hu")]
    [InlineData(0, 0, "en")]
    [InlineData(9999, 5300, "hu")]
    public async Task WagesAreReportedOnceAtTheNextMenu(long gold, long paid, string lang)
    {
        var payer = Player("Payer", 20);
        payer.Team = "WageTest";
        payer.Gold = gold;
        payer.Language = lang;
        foreach (int level in new[] { 26, 27 })
        {
            var hire = new NPC { Team = payer.Team, Name2 = $"Hire{level}", Level = level, HP = 100, MaxHP = 100 };
            hires.Add(hire);
            NPCSpawnSystem.Instance.ActiveNPCs.Add(hire);
        }
        GameEngine.Instance.CurrentPlayer = payer;
        using var output = new MemoryStream();
        var term = new TerminalEmulator(new LineStream(new[] { "B" }), output);
        await daily.CheckDailyReset();
        Assert.Equal(gold - paid, payer.Gold);
        Assert.Equal(10010, payer.BankGold);
        Assert.Equal("B", await term.GetInput(""));
        var expected = Loc.GetIn(lang, "maint.wage_receipt", 2, "5,300", paid.ToString("N0"), payer.Gold.ToString("N0"));
        Assert.InRange(TextWidth.Width(expected), 1, 79);
        BaseLocation.ShowWageReceipt(Player("Other", 20), term);
        Assert.Equal(new TeamWageReceipt(2, 5300, paid, gold - paid), Assert.Single(payer.PendingWageReceipts!));
        BaseLocation.ShowWageReceipt(payer, term);
        await daily.CheckDailyReset();
        BaseLocation.ShowWageReceipt(payer, term);
        term.StreamWriterInternal!.Flush();
        Assert.Equal(2, Encoding.UTF8.GetString(output.ToArray()).Split(expected).Length);
        Assert.Null(payer.PendingWageReceipts);
        var reloaded = CombatCharges1321Tests.Reconnect(payer);
        GameEngine.Instance.CurrentPlayer = reloaded;
        await daily.CheckDailyReset();
        Assert.Null(reloaded.PendingWageReceipts);
        Assert.Equal((gold - paid, 10010L), (reloaded.Gold, reloaded.BankGold));
        foreach (var h in hires) h.HP = 0;
        await MaintenanceSystem.ProcessTeamWages(payer);
        Assert.Null(payer.PendingWageReceipts);
    }
}
