using System;
using System.Diagnostics;
using System.IO;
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

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"usurper-doorconsole-{Guid.NewGuid():N}");
    private readonly object? _saveBefore = SaveField.GetValue(null);
    private readonly object? _doorBefore = DoorField.GetValue(null);
    private readonly object? _onlineBefore = OnlineField.GetValue(null);
    private readonly int _levelBefore = DoorMode.SysOpSecurityLevel;
    private readonly int _idleBefore = DoorMode.IdleTimeoutMinutes;
    private readonly string _motdBefore = GameConfig.MessageOfTheDay;
    private SqlSaveBackend? _db;

    public DoorConsole1320Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SaveField.SetValue(null, _saveBefore);
        DoorField.SetValue(null, _doorBefore);
        OnlineField.SetValue(null, _onlineBefore);
        DoorMode.SysOpSecurityLevel = _levelBefore;
        DoorMode.IdleTimeoutMinutes = _idleBefore;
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
    public void A_Present_HelpText_GivesSocketForSynchronet_PercentFForMystic_AndNoIdleTimeout()
    {
        string help = HelpText();
        help.Should().Contain("For Synchronet BBS (Socket I/O mode):");
        help.Should().Contain("I/O Method: Socket");
        help.Should().Contain("For Mystic BBS (auto-detected):\n  Command: UsurperReborn --door32 %f".Replace("\n", Environment.NewLine));
        help.Should().NotContain("--idle-timeout");
    }

    // ---------- C: console settings in a door ----------

    [Fact]
    public async Task C_Present_DoorConsole_MotdIsNotSavedForOtherNodes()
    {
        Door("Sysopone", 100);
        var (term, _) = Term("Welcome callers", "");
        await new OnlineAdminConsole(term, Db).SetMOTD();
        GameConfig.MessageOfTheDay.Should().Be("Welcome callers", "the running session takes it");
        Db.GetServerConfig("motd").Should().BeNull("nothing reaches the shared database");
    }

    [Fact]
    public async Task C_Present_DoorConsole_IdleTimeoutIsNotSavedForOtherNodes()
    {
        Door("Sysopone", 100);
        var (term, output) = Term("30", "");
        var console = new SysOpConsoleManager(term);
        await (Task)typeof(SysOpConsoleManager).GetMethod("SetIdleTimeout", INP)!.Invoke(console, null)!;
        DoorMode.IdleTimeoutMinutes.Should().Be(30);
        Plain(term, output).Should().Contain("(saved)");
        Db.GetServerConfig("idle_timeout_minutes").Should().BeNull("nothing reaches the shared database");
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
    private (int code, string output, string install, string marks) RunUpdateScript()
    {
        string bin = Path.Combine(_dir, "bin"), install = Path.Combine(_dir, "install"), marks = Path.Combine(_dir, "marks");
        Directory.CreateDirectory(bin); Directory.CreateDirectory(install); Directory.CreateDirectory(marks);
        File.WriteAllText(Path.Combine(install, "version.txt"), "1.0.0\n");
        File.WriteAllText(Path.Combine(install, "UsurperReborn"), "old");
        string json = "{\\\"tag_name\\\": \\\"v9.9.9\\\", \\\"name\\\": \\\"Test\\\", \\\"assets\\\": [{\\\"browser_download_url\\\": \\\"https://example.invalid/UsurperReborn-v9.9.9-Linux-x64.zip\\\"}]}";
        // Stubs: no network, no sudo, no services. systemctl knows no units and fails to start one, as on a BBS host.
        Stub(bin, "curl", $"echo curl \"$@\" >> '{marks}/curl.log'\nout=''\nwhile [ $# -gt 0 ]; do [ \"$1\" = -o ] && out=\"$2\"; shift; done\nif [ -n \"$out\" ]; then echo zip > \"$out\"; else echo \"{json}\"; fi");
        Stub(bin, "unzip", $"echo unzip \"$@\" >> '{marks}/unzip.log'");
        Stub(bin, "sudo", "\"$@\"");
        Stub(bin, "systemctl", $"echo systemctl \"$@\" >> '{marks}/systemctl.log'\ncase \"$1\" in\n  list-unit-files) exit 0 ;;\n  start) echo \"Failed to start $2.service: Unit $2.service not found.\" >&2; exit 5 ;;\n  *) exit 0 ;;\nesac");
        Stub(bin, "sleep", "exit 0");

        var psi = new ProcessStartInfo("/bin/bash") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(Path.Combine(Root(), "scripts-server", "updatecheck.sh"));
        psi.Environment["PATH"] = bin + ":/usr/bin:/bin";
        psi.Environment["USURPER_DIR"] = install;
        psi.Environment["USURPER_BACKUP_DIR"] = Path.Combine(_dir, "backups");
        psi.Environment["https_proxy"] = "http://127.0.0.1:9";   // second guard: a real curl could not reach anything
        psi.Environment["http_proxy"] = "http://127.0.0.1:9";
        using var p = Process.Start(psi)!;
        string stdout = p.StandardOutput.ReadToEnd(), stderr = p.StandardError.ReadToEnd();
        p.WaitForExit(60000).Should().BeTrue();
        File.Exists(Path.Combine(marks, "curl.log")).Should().BeTrue("guard: the stub curl answered");
        return (p.ExitCode, stdout + stderr, install, marks);
    }

    [Fact]
    public void D_Present_UpdateScript_InstallsThenFailsOnAHostWithoutTheServices()
    {
        if (!OperatingSystem.IsLinux()) return;
        var (code, output, install, marks) = RunUpdateScript();
        File.ReadAllText(Path.Combine(install, "version.txt")).Trim().Should().Be("9.9.9", "the files were updated");
        File.ReadAllText(Path.Combine(marks, "unzip.log")).Should().Contain(install);
        code.Should().Be(5, output);
        output.Should().NotContain("Update complete");
    }
}
