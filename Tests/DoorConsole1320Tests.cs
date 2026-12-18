using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake.BBS;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// 1.3.20: the SysOp Console in a BBS door and the door's own tooling. Synthetic names only; no network (the
/// console's update check is skipped in online mode, and the update script test puts stub tools first on PATH).
/// </summary>
[Collection("SharedGameSingletons")]
public class DoorConsole1320Tests : IDisposable
{
    private const BindingFlags SNP = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags INP = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo SaveField = typeof(SaveSystem).GetField("instance", SNP)!;
    private static readonly FieldInfo DoorField = typeof(DoorMode).GetField("_sessionInfo", SNP)!;
    private static readonly FieldInfo OnlineField = typeof(DoorMode).GetField("_onlineMode", SNP)!;
    private static readonly FieldInfo StdioField = typeof(DoorMode).GetField("_forceStdio", SNP)!;
    private static readonly FieldInfo UserField = typeof(DoorMode).GetField("_onlineUsername", SNP)!;
    private static readonly System.Collections.Generic.List<string> AdminList =
        (System.Collections.Generic.List<string>)typeof(DoorMode).GetField("_mudAdminUsers", SNP)!.GetValue(null)!;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"usurper-doorconsole-{Guid.NewGuid():N}");
    private readonly object? _saveBefore = SaveField.GetValue(null);
    private readonly object? _doorBefore = DoorField.GetValue(null);
    private readonly object? _onlineBefore = OnlineField.GetValue(null);
    private readonly object? _stdioBefore = StdioField.GetValue(null);
    private readonly object? _userBefore = UserField.GetValue(null);
    private readonly string[] _adminsBefore = AdminList.ToArray();
    private readonly int _levelBefore = DoorMode.SysOpSecurityLevel;
    private readonly int _idleBefore = DoorMode.IdleTimeoutMinutes;
    private readonly bool _idleFlagBefore = DoorMode.IdleTimeoutFromFlag;
    private readonly bool _offlineBefore = GameConfig.DisableOnlinePlay;
    private readonly string _motdBefore = GameConfig.MessageOfTheDay;
    private SqlSaveBackend? _db;

    public DoorConsole1320Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SaveField.SetValue(null, _saveBefore);
        DoorField.SetValue(null, _doorBefore);
        OnlineField.SetValue(null, _onlineBefore);
        StdioField.SetValue(null, _stdioBefore);
        UserField.SetValue(null, _userBefore);
        AdminList.Clear();
        AdminList.AddRange(_adminsBefore);
        DoorMode.SysOpSecurityLevel = _levelBefore;
        DoorMode.IdleTimeoutMinutes = _idleBefore;
        DoorMode.IdleTimeoutFromFlag = _idleFlagBefore;
        GameConfig.DisableOnlinePlay = _offlineBefore;
        GameConfig.MessageOfTheDay = _motdBefore;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ---------- helpers ----------

    private SqlSaveBackend Db => _db ??= new SqlSaveBackend(Path.Combine(_dir, "game.db"));

    private static (TerminalEmulator term, MemoryStream output) Term(params string[] lines)
    {
        var output = new MemoryStream();
        return (new TerminalEmulator(new LineStream(lines), output), output);
    }

    private static string Plain(TerminalEmulator term, MemoryStream output)
    {
        term.StreamWriterInternal?.Flush();
        return Regex.Replace(Encoding.UTF8.GetString(output.ToArray()), "\u001b\\[[0-9;?]*[A-Za-z]", "").Replace("\r\n", "\n");
    }

    /// <summary>An online BBS door session for a caller with this alias and security level.</summary>
    private void Door(string alias, int securityLevel)
    {
        DoorField.SetValue(null, new BBSSessionInfo
        {
            SourceType = DropFileType.Door32Sys, UserName = alias, UserAlias = alias, SecurityLevel = securityLevel, BBSName = "Test BBS",
        });
        OnlineField.SetValue(null, true);
        DoorMode.SysOpSecurityLevel = 100;
        _ = Db;
        SaveSystem.InitializeWithBackend(Db);
        DoorMode.IsInDoorMode.Should().BeTrue();
        DoorMode.IsOnlineMode.Should().BeTrue("guard: the console's update check is skipped only in online mode");
    }

    private static async Task<string> RunConsole(params string[] lines)
    {
        var (term, output) = Term(lines);
        var run = new SysOpConsoleManager(term).Run();
        (await Task.WhenAny(run, Task.Delay(15000))).Should().BeSameAs(run, "the console must end on Q");
        await run;
        return Plain(term, output);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "usurper-reloaded.csproj"))) dir = dir.Parent;
        dir.Should().NotBeNull("the repository root holds usurper-reloaded.csproj");
        return dir!.FullName;
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative));

    private static string MethodBody(string src, string signature)
    {
        int start = src.IndexOf(signature, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, signature);
        int brace = src.IndexOf('{', start), depth = 0, i = brace;
        for (; i < src.Length; i++)
        {
            if (src[i] == '{') depth++;
            else if (src[i] == '}' && --depth == 0) break;
        }
        return src.Substring(start, i - start + 1);
    }

    // ---------- B4: the console's own gate ----------

    [Fact]
    public async Task B4_ConsoleGate_TurnsAwayAnOrdinaryLevelZeroDoorCaller()
    {
        Door("Callerone", 0);
        DoorMode.IsSysOp.Should().BeFalse();
        string screen = await RunConsole("", "Q");
        screen.Should().Contain("ACCESS DENIED");
        screen.Should().NotContain("SysOp Console (Online)");
    }

    [Theory]
    [InlineData("rage")]
    [InlineData("FastFinge")]
    public async Task B4_ConsoleGate_TurnsAwayTheOldFixedNamesAtLevelZero(string alias)
    {
        Door(alias, 0);
        string screen = await RunConsole("", "Q");
        screen.Should().Contain("ACCESS DENIED");
    }

    [Fact]
    public async Task B4_Negative_ConsoleGate_LetsASysOpIn()
    {
        Door("Sysopone", 100);
        DoorMode.IsSysOp.Should().BeTrue();
        string screen = await RunConsole("Q");
        screen.Should().Contain("SysOp Console (Online)");
        screen.Should().NotContain("ACCESS DENIED");
    }

    // ---------- B1, B2: who reaches a console from % on the character screen ----------

    private static readonly string[] NoAdmins = Array.Empty<string>();
    private static GameEngine.ConsoleAccess Access(bool session = false, UsurperRemake.Server.WizardLevel level = UsurperRemake.Server.WizardLevel.Mortal,
        bool door = false, bool sysop = false, bool online = true, string? name = null, string[]? admins = null) =>
        GameEngine.ConsoleAccessFor(session, level, door, sysop, online, name, admins ?? NoAdmins);

    [Theory]
    [InlineData("rage")]
    [InlineData("fastfinge")]
    [InlineData("Callerone")]
    public void B1_Door_LevelZeroCaller_GetsNoConsole_WhateverTheName(string alias) =>
        Access(door: true, sysop: false, name: alias).Should().Be(GameEngine.ConsoleAccess.None);

    [Fact]
    public void B1_Door_LevelZeroCaller_GetsNoConsole_EvenWhenNamedWithAdmin() =>
        Access(door: true, sysop: false, name: "Callerone", admins: new[] { "Callerone" }).Should().Be(GameEngine.ConsoleAccess.None);

    [Fact]
    public void B1_Negative_Door_OrdinaryAliasAtSysOpLevel_GetsTheSysOpConsole() =>
        Access(door: true, sysop: true, name: "Sysopone").Should().Be(GameEngine.ConsoleAccess.SysOpConsole);

    [Theory]
    [InlineData("rage")]
    [InlineData("fastfinge")]
    public void B2_Simple_OldFixedNameWithoutAdminFlag_GetsNothing(string account) =>
        Access(name: account).Should().Be(GameEngine.ConsoleAccess.None);

    [Theory]
    [InlineData("rage", "rage")]
    [InlineData("Rage", " rage ")]
    public void B2_Negative_Simple_NameGivenWithAdmin_GetsTheAdminConsole(string account, string flag) =>
        Access(name: account, admins: new[] { flag }).Should().Be(GameEngine.ConsoleAccess.AdminConsole);

    [Fact]
    public void B2_Simple_OtherAccount_GetsNothing_WhileAnAdminIsNamed() =>
        Access(name: "Callerone", admins: new[] { "Ownerone" }).Should().Be(GameEngine.ConsoleAccess.None);

    [Fact]
    public void B2_Offline_NameGivenWithAdmin_GetsNothing() =>
        Access(online: false, name: "Ownerone", admins: new[] { "Ownerone" }).Should().Be(GameEngine.ConsoleAccess.None);

    [Fact]
    public void B2_Mud_SessionAtGod_GetsTheAdminConsole() =>
        Access(session: true, level: UsurperRemake.Server.WizardLevel.God, name: "Ownerone").Should().Be(GameEngine.ConsoleAccess.AdminConsole);

    [Fact]
    public void B2_Mud_MortalNamedFastfinge_GetsNothing_EvenWhenNamedWithAdmin() =>
        Access(session: true, level: UsurperRemake.Server.WizardLevel.Mortal, name: "fastfinge", admins: new[] { "fastfinge" })
            .Should().Be(GameEngine.ConsoleAccess.None);

    [Theory]
    [InlineData("--online", "--stdio", "--admin", "Ownerone")]
    [InlineData("--admin", "Ownerone", "--online", "--stdio")]
    public void B2_Simple_AdminFlag_IsCollectedInAnOnlineLaunch(params string[] args)
    {
        AdminList.Clear();
        DoorMode.ParseCommandLineArgs(args).Should().BeTrue("an --online launch makes a local session");
        DoorMode.IsOnlineMode.Should().BeTrue();
        DoorMode.IsInDoorMode.Should().BeFalse();
        DoorMode.MudAdminUsers.Should().Equal("Ownerone");
        Access(name: "ownerone", admins: DoorMode.MudAdminUsers.ToArray()).Should().Be(GameEngine.ConsoleAccess.AdminConsole);
    }

    [Fact]
    public void B2_Negative_Simple_NoAdminFlag_CollectsNoAdmins()
    {
        AdminList.Clear();
        DoorMode.ParseCommandLineArgs(new[] { "--online", "--stdio" }).Should().BeTrue();
        DoorMode.MudAdminUsers.Should().BeEmpty();
    }

    [Fact]
    public void B1_B2_CharacterScreen_UsesTheOneRule_AndHoldsNoFixedNames()
    {
        string src = Source("Scripts/Core/GameEngine.cs");
        src.Should().NotContain("\"rage\"");
        src.Should().NotContain("\"fastfinge\"");
        string body = MethodBody(src, "private async Task RunBBSDoorMode()");
        body.Should().Contain("var consoleAccess = CurrentConsoleAccess();");
        body.Should().Contain("bool isSysOp = consoleAccess == ConsoleAccess.SysOpConsole;");
        body.Should().Contain("bool isOnlineAdmin = consoleAccess == ConsoleAccess.AdminConsole;");
        int pct = body.IndexOf("case \"%\":", StringComparison.Ordinal);
        string arm = body.Substring(pct, body.IndexOf("break;", pct) - pct);
        arm.Should().Contain("if (isSysOp)");
        arm.Should().Contain("else if (isOnlineAdmin)");
    }

    // ---------- B3: the Implementor name on a game server ----------

    [Fact]
    public void B3_Present_ImplementorNameDefaultsToRage_AndRegistrationRefusesIt()
    {
        string? before = Environment.GetEnvironmentVariable("USURPER_IMPLEMENTOR");
        try
        {
            Environment.SetEnvironmentVariable("USURPER_IMPLEMENTOR", null);
            UsurperRemake.Server.WizardConstants.ImplementorUsername.Should().Be("rage");
            SqlSaveBackend.IsReservedUsername("rage").Should().BeTrue();
            SqlSaveBackend.IsReservedUsername(" Rage ").Should().BeTrue();
            SqlSaveBackend.IsReservedUsername("fastfinge").Should().BeFalse();

            Environment.SetEnvironmentVariable("USURPER_IMPLEMENTOR", "Ownerone");
            UsurperRemake.Server.WizardConstants.ImplementorUsername.Should().Be("ownerone");
            SqlSaveBackend.IsReservedUsername("ownerone").Should().BeTrue();
            SqlSaveBackend.IsReservedUsername("rage").Should().BeFalse("with the variable set, rage is an ordinary name");
        }
        finally { Environment.SetEnvironmentVariable("USURPER_IMPLEMENTOR", before); }
    }

    // ---------- A: the door help text ----------

    private static string HelpText()
    {
        var before = Console.Out;
        var sw = new StringWriter();
        try
        {
            Console.SetOut(sw);
            typeof(DoorMode).GetMethod("PrintDoorHelp", SNP)!.Invoke(null, null);
        }
        finally { Console.SetOut(before); }
        return sw.ToString();
    }

    [Fact]
    public void A_HelpText_GivesStandardIoForSynchronet_TheTempPathForMystic_AndTheNewFlags()
    {
        string help = HelpText();
        help.Should().Contain("For Synchronet BBS (auto-detected, Standard I/O):");
        help.Should().NotContain("I/O Method: Socket");
        help.Should().NotContain("Socket I/O mode");
        help.Should().Contain(@"UsurperReborn --door32 c:\mystic\temp%3\door32.sys");
        help.Should().Contain("--idle-timeout <min>");
        help.Should().Contain("--admin <name>       Admin console for this account in --online mode");
        help.Should().Contain("Security level that opens the SysOp Console (default: 100)");
        help.Should().NotContain("Enable detailed debug output");
        help.Should().Contain("--verbose            Socket setup lines on stderr (keeps console visible)");
    }

    // ---------- C: console settings in a door ----------

    private static Task Invoke(object target, string method, params object[] args) =>
        (Task)target.GetType().GetMethod(method, INP)!.Invoke(target, args.Length == 0 ? null : args)!;

    [Fact]
    public async Task C_DoorConsole_MotdIsSavedForEveryNode()
    {
        Door("Sysopone", 100);
        var (term, _) = Term("Welcome callers", "");
        await new OnlineAdminConsole(term, Db).SetMOTD();
        GameConfig.MessageOfTheDay.Should().Be("Welcome callers");
        Db.GetServerConfig("motd").Should().Be("Welcome callers");
    }

    [Fact]
    public async Task C_DoorConsole_IdleTimeoutIsSavedForEveryNode()
    {
        Door("Sysopone", 100);
        DoorMode.IdleTimeoutFromFlag = false;
        var (term, output) = Term("30", "");
        await Invoke(new SysOpConsoleManager(term), "SetIdleTimeout");
        DoorMode.IdleTimeoutMinutes.Should().Be(30);
        Plain(term, output).Should().Contain("(saved)");
        Db.GetServerConfig("idle_timeout_minutes").Should().Be("30");
    }

    [Fact]
    public async Task C_DoorConsole_OnlinePlaySwitchIsSavedForEveryNode()
    {
        Door("Sysopone", 100);
        GameConfig.DisableOnlinePlay = false;
        var (term, _) = Term("");
        await Invoke(new SysOpConsoleManager(term), "ToggleOnlinePlay");
        GameConfig.DisableOnlinePlay.Should().BeTrue();
        Db.GetServerConfig("disable_online_play").Should().Be("true");
    }

    [Fact]
    public void C_Negative_ASettingWithoutAServerKey_StaysPerSession()
    {
        Door("Sysopone", 100);
        SysOpConfigSystem.Instance.SaveSetting("default_color_theme");
        Db.GetServerConfig("default_color_theme").Should().BeNull();
    }

    [Fact]
    public void C_IdleFlag_BeatsTheSavedRow()
    {
        DoorMode.IdleTimeoutFromFlag = true;
        DoorMode.IdleTimeoutMinutes = 20;
        ServerSettingsRegistry.ApplyConfigValue("idle_timeout_minutes", "45");
        DoorMode.IdleTimeoutMinutes.Should().Be(20);
    }

    [Fact]
    public void C_Negative_WithoutTheIdleFlag_TheSavedRowApplies()
    {
        DoorMode.IdleTimeoutFromFlag = false;
        DoorMode.IdleTimeoutMinutes = 20;
        ServerSettingsRegistry.ApplyConfigValue("idle_timeout_minutes", "45");
        DoorMode.IdleTimeoutMinutes.Should().Be(45);
    }

    [Fact]
    public void C_IdleFlag_IsMarkedWhenGiven()
    {
        DoorMode.IdleTimeoutFromFlag = false;
        DoorMode.ParseCommandLineArgs(new[] { "--idle-timeout", "20" });
        DoorMode.IdleTimeoutFromFlag.Should().BeTrue();
        DoorMode.IdleTimeoutMinutes.Should().Be(20);
    }

    [Fact]
    public async Task C_IdleFlag_ConsoleShowsTheValueInForce_AndChangesNothing()
    {
        Door("Sysopone", 100);
        DoorMode.IdleTimeoutFromFlag = true;
        DoorMode.IdleTimeoutMinutes = 20;
        var (term, output) = Term("", "30", "");
        await Invoke(new SysOpConsoleManager(term), "SetIdleTimeout");
        string screen = Plain(term, output);
        screen.Should().Contain("Current idle timeout: 20 minutes");
        screen.Should().Contain("Set by --idle-timeout on the command line.");
        DoorMode.IdleTimeoutMinutes.Should().Be(20);
        Db.GetServerConfig("idle_timeout_minutes").Should().BeNull();
    }

    [Fact]
    public async Task C_Negative_DoorConsole_TelemetrySwitchIsSaved()
    {
        Door("Sysopone", 100);
        bool before = GameConfig.TelemetryPromptEnabled;
        try
        {
            var (term, _) = Term("");
            var console = new SysOpConsoleManager(term);
            await (Task)typeof(SysOpConsoleManager).GetMethod("ToggleTelemetryPrompt", INP)!.Invoke(console, new object[] { Db })!;
            Db.GetServerConfig(ServerSettingsRegistry.TelemetryPromptKey).Should().NotBeNull();
        }
        finally { GameConfig.TelemetryPromptEnabled = before; }
    }

    // ---------- D: the Linux update script on a host without the server's services ----------

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void Stub(string dir, string name, string body)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, "#!/bin/bash\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private (int code, string stdout, string stderr, string install, string marks) RunUpdateScript(bool unitsExist)
    {
        string bin = Path.Combine(_dir, "bin"), install = Path.Combine(_dir, "install"), marks = Path.Combine(_dir, "marks");
        Directory.CreateDirectory(bin); Directory.CreateDirectory(install); Directory.CreateDirectory(marks);
        File.WriteAllText(Path.Combine(install, "version.txt"), "1.0.0\n");
        File.WriteAllText(Path.Combine(install, "UsurperReborn"), "old");
        string json = "{\\\"tag_name\\\": \\\"v9.9.9\\\", \\\"name\\\": \\\"Test\\\", \\\"assets\\\": [{\\\"browser_download_url\\\": \\\"https://example.invalid/UsurperReborn-v9.9.9-Linux-x64.zip\\\"}]}";
        // Stubs: no network, no sudo, no services. With unitsExist false systemctl knows no units, as on a BBS host.
        Stub(bin, "curl", $"echo curl \"$@\" >> '{marks}/curl.log'\nout=''\nwhile [ $# -gt 0 ]; do [ \"$1\" = -o ] && out=\"$2\"; shift; done\nif [ -n \"$out\" ]; then echo zip > \"$out\"; else echo \"{json}\"; fi");
        Stub(bin, "unzip", $"echo unzip \"$@\" >> '{marks}/unzip.log'");
        Stub(bin, "sudo", "\"$@\"");
        string listing = unitsExist ? "echo \"$2 enabled enabled\"; exit 0" : "exit 0";
        string start = unitsExist ? "exit 0" : "echo \"Failed to start $2.service: Unit $2.service not found.\" >&2; exit 5";
        Stub(bin, "systemctl", $"echo systemctl \"$@\" >> '{marks}/systemctl.log'\ncase \"$1\" in\n  list-unit-files) {listing} ;;\n  start) {start} ;;\n  *) exit 0 ;;\nesac");
        Stub(bin, "sleep", "exit 0");

        var psi = new ProcessStartInfo("/bin/bash") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(Root(), "scripts-server", "updatecheck.sh"));
        psi.Environment["PATH"] = bin + ":/usr/bin:/bin";
        psi.Environment["USURPER_DIR"] = install;
        psi.Environment["USURPER_BACKUP_DIR"] = Path.Combine(_dir, "backups");
        psi.Environment["https_proxy"] = "http://127.0.0.1:9";   // second guard: a real curl could not reach anything
        psi.Environment["http_proxy"] = "http://127.0.0.1:9";
        using var p = Process.Start(psi)!;
        var errTask = p.StandardError.ReadToEndAsync();
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = errTask.Result;
        p.WaitForExit(60000).Should().BeTrue();
        File.Exists(Path.Combine(marks, "curl.log")).Should().BeTrue("guard: the stub curl answered");
        return (p.ExitCode, stdout, stderr, install, marks);
    }

    [Fact]
    public void D_UpdateScript_OnAHostWithoutTheServices_InstallsSkipsThemByName_AndSucceeds()
    {
        if (!OperatingSystem.IsLinux()) return;
        var (code, stdout, stderr, install, marks) = RunUpdateScript(unitsExist: false);
        code.Should().Be(0, stdout + stderr);
        File.ReadAllText(Path.Combine(install, "version.txt")).Trim().Should().Be("9.9.9");
        File.ReadAllText(Path.Combine(marks, "unzip.log")).Should().Contain(install);
        stdout.Should().Contain("Update complete");
        stderr.Should().Contain("No usurper-mud service on this host; skipped start");
        stderr.Should().Contain("No sshd-usurper service on this host; skipped stop");
        File.ReadAllText(Path.Combine(marks, "systemctl.log")).Should().NotContain("systemctl start").And.NotContain("systemctl stop");
    }

    [Fact]
    public void D_Negative_UpdateScript_StillStopsAndStartsServicesThatExist()
    {
        if (!OperatingSystem.IsLinux()) return;
        var (code, stdout, stderr, _, marks) = RunUpdateScript(unitsExist: true);
        code.Should().Be(0, stdout + stderr);
        stderr.Should().NotContain("skipped");
        string calls = File.ReadAllText(Path.Combine(marks, "systemctl.log"));
        foreach (var call in new[] { "stop sshd-usurper", "stop usurper-mud", "start usurper-mud", "start sshd-usurper" })
            calls.Should().Contain("systemctl " + call);
    }
}
