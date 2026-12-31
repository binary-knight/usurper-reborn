using System;
using UsurperRemake.UI;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using UsurperRemake.Systems;

namespace UsurperRemake.Server;

/// <summary>
/// Classic MUD wizard command system. Processes all wizard slash commands
/// based on the invoking wizard's level. Each command has a minimum tier
/// requirement, and each tier inherits all powers of lower tiers.
///
/// Called from MudChatSystem.TryProcessCommand() before normal chat routing,
/// only when ctx.WizardLevel > WizardLevel.Mortal.
/// </summary>
public static class WizardCommandSystem
{
    /// <summary>
    /// Try to process a wizard command. Returns true if handled.
    /// </summary>
    public static async Task<bool> TryProcessCommand(
        string input, string username, WizardLevel wizLevel, TerminalEmulator terminal)
    {
        if (!input.StartsWith("/")) return false;

        var spaceIndex = input.IndexOf(' ');
        var command = spaceIndex > 0 ? input.Substring(1, spaceIndex - 1).ToLowerInvariant() : input.Substring(1).ToLowerInvariant();
        var args = spaceIndex > 0 ? input.Substring(spaceIndex + 1).Trim() : "";

        // Route to handler based on command name
        switch (command)
        {
            // ── Builder+ (Level 1) ──────────────────────────────────
            case "wizhelp":
                return HandleWizHelp(wizLevel, terminal);
            case "wiznet":
            case "wiz":
                return HandleWizChat(username, wizLevel, args, terminal);
            case "wizwho":
                return HandleWizWho(terminal);
            case "stat":
                return await HandleStat(wizLevel, args, terminal);
            case "where":
                return HandleWhere(wizLevel, terminal);

            // ── Immortal+ (Level 2) ─────────────────────────────────
            case "invis":
                if (wizLevel < WizardLevel.Immortal) return NotEnoughPower(terminal);
                return HandleInvis(username, terminal);
            case "visible":
                if (wizLevel < WizardLevel.Immortal) return NotEnoughPower(terminal);
                return HandleVisible(username, terminal);
            case "godmode":
                if (wizLevel < WizardLevel.Immortal) return NotEnoughPower(terminal);
                return HandleGodmode(username, terminal);
            case "heal":
                if (wizLevel < WizardLevel.Immortal) return NotEnoughPower(terminal);
                return HandleHeal(username, args, terminal);
            case "restore":
                // v0.60.0 beta: /restore now does archive-restore by username
                // (rescue death-capped players). The old HP/Mana heal behavior
                // moved entirely to /heal which was already there.
                if (wizLevel < WizardLevel.Immortal) return NotEnoughPower(terminal);
                return HandleRestoreArchive(username, args, terminal);
            case "echo":
                if (wizLevel < WizardLevel.Immortal) return NotEnoughPower(terminal);
                return HandleEcho(username, args, terminal);
            case "goto":
                if (wizLevel < WizardLevel.Immortal) return NotEnoughPower(terminal);
                return await HandleGoto(username, args, terminal);

            // ── Wizard+ (Level 3) ───────────────────────────────────
            case "summon":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleSummon(username, args, terminal);
            case "transfer":
            case "trans":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleTransfer(username, args, terminal);
            case "snoop":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return HandleSnoop(username, args, terminal);
            case "force":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return HandleForce(username, args, terminal);
            case "set":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleSet(username, args, terminal);
            case "slay":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return HandleSlay(username, args, terminal);
            case "freeze":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleFreeze(username, args, terminal);
            case "thaw":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleThaw(username, args, terminal);
            case "pardon":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandlePardon(username, args, terminal);
            case "anoint":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleAnoint(username, terminal);
            case "mute":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleMute(username, args, terminal);
            case "unmute":
                if (wizLevel < WizardLevel.Wizard) return NotEnoughPower(terminal);
                return await HandleUnmute(username, args, terminal);
            // ── Archwizard+ (Level 4) ───────────────────────────────
            case "ban":
                if (wizLevel < WizardLevel.Archwizard) return NotEnoughPower(terminal);
                return await HandleBan(username, args, terminal);
            case "unban":
                if (wizLevel < WizardLevel.Archwizard) return NotEnoughPower(terminal);
                return await HandleUnban(username, args, terminal);
            case "kick":
                if (wizLevel < WizardLevel.Archwizard) return NotEnoughPower(terminal);
                return await HandleKick(username, args, terminal);
            case "broadcast":
            case "bc":
                if (wizLevel < WizardLevel.Archwizard) return NotEnoughPower(terminal);
                return HandleBroadcast(username, args, terminal);
            case "promote":
                if (wizLevel < WizardLevel.Archwizard) return NotEnoughPower(terminal);
                return await HandlePromote(username, wizLevel, args, terminal);
            case "demote":
                if (wizLevel < WizardLevel.Archwizard) return NotEnoughPower(terminal);
                return await HandleDemote(username, wizLevel, args, terminal);

            // ── God+ (Level 5) ──────────────────────────────────────
            case "shutdown":
                if (wizLevel < WizardLevel.God) return NotEnoughPower(terminal);
                return await HandleShutdown(username, args, terminal);
            case "reboot":
                if (wizLevel < WizardLevel.God) return NotEnoughPower(terminal);
                return await HandleShutdown(username, args, terminal); // Alias
            case "admin":
                if (wizLevel < WizardLevel.God) return NotEnoughPower(terminal);
                return await HandleAdmin(username, terminal);
            case "wizlog":
                if (wizLevel < WizardLevel.God) return NotEnoughPower(terminal);
                return await HandleWizLog(terminal);
            case "rage":
                if (wizLevel < WizardLevel.God) return NotEnoughPower(terminal);
                return HandleRageEvent(args, terminal);
            case "wipe":
                if (wizLevel < WizardLevel.God) return NotEnoughPower(terminal);
                return await HandleWipeWithCinematic(username, args, terminal);

            default:
                return false; // Not a wizard command
        }
    }

    /// <summary>
    /// v0.60.0 beta-launch: dramatic-wipe slash command. Broadcasts the Rage
    /// cinematic to every connected player, lets them see their own death,
    /// then detach-spawns the nuke script which stops services and wipes the
    /// DB. The sysop's own session dies with everyone else's. Pairs with the
    /// admin-dashboard nuke button -- this is the in-game alternative when
    /// the sysop wants to be "in the moment" with the players.
    /// </summary>
    private static async Task<bool> HandleWipeWithCinematic(string sysopUsername, string args, TerminalEmulator terminal)
    {
        var arg = args?.Trim() ?? "";
        if (arg != "WIPE THE WORLD")
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("");
            terminal.WriteLine("  /wipe runs the beta-launch nuke and broadcasts the Rage cinematic");
            terminal.WriteLine("  to ALL connected players. Your own session dies with everyone else's.");
            terminal.WriteLine("  There is no undo.");
            terminal.WriteLine("");
            terminal.SetColor("yellow");
            terminal.WriteLine("  To proceed, type:");
            terminal.SetColor("white");
            terminal.WriteLine("    /wipe WIPE THE WORLD");
            terminal.WriteLine("");
            return true;
        }

        var server = UsurperRemake.Server.MudServer.Instance;
        if (server == null)
        {
            terminal.SetColor("red");
            terminal.WriteLine("  /wipe unavailable: MUD server instance not found.");
            return true;
        }

        DebugLogger.Instance.LogWarning("WIPE",
            $"Sysop '{sysopUsername}' triggered /wipe with cinematic. Nuke imminent.");

        // ── The Cinematic ──────────────────────────────────────────────
        // Broadcast line-by-line with pacing so every connected player has
        // time to read each beat. Mirrors the per-player Rage event
        // cinematic but in plural-mortal voice (RAGE addressing the world).
        string[] act1 =
        {
            "",
            "",
            "  [1;31mThe world holds its breath.[0m",
        };
        foreach (var line in act1) { server.BroadcastToAll(line); }
        await Task.Delay(3000);

        string[] act2 =
        {
            "",
            "  [31mA presence forms in the void.[0m",
            "  [31mVast.[0m",
            "  [31mAncient.[0m",
            "  [1;31mFurious.[0m",
            "",
        };
        foreach (var line in act2) { server.BroadcastToAll(line); await Task.Delay(900); }
        await Task.Delay(1500);

        string[] act3 =
        {
            "  [1;31mThe god RAGE strides into the realm,[0m",
            "  [1;31mhis eyes burning with the heat of a thousand reborn worlds.[0m",
            "  [31mHe has been silent for centuries, watching.[0m",
            "",
            "  [1;31mTonight, the watching ends.[0m",
            "",
        };
        foreach (var line in act3) { server.BroadcastToAll(line); await Task.Delay(1200); }
        await Task.Delay(2500);

        string[] act4 =
        {
            "  [1;33mHe looks upon you. All of you.[0m",
            "  [33mHe sees every choice. Every grudge. Every shortcut.[0m",
            "  [33mEvery cheese. Every petty victory and every act of cowardice.[0m",
            "",
            "  [31mHe is not impressed.[0m",
            "",
        };
        foreach (var line in act4) { server.BroadcastToAll(line); await Task.Delay(1500); }
        await Task.Delay(2500);

        string[] act5 =
        {
            "  [1;31m\"Mortals,\" Rage rumbles, and the sky cracks open.[0m",
            "  [1;31m\"You have lived as you saw fit.\"[0m",
            "",
            "  [1;31m\"Now you will die as I see fit.\"[0m",
            "",
        };
        foreach (var line in act5) { server.BroadcastToAll(line); await Task.Delay(1500); }
        await Task.Delay(2500);

        string[] act6 =
        {
            "  [37mYou raise your weapons.[0m",
            "  [31mHe laughs.[0m",
            "  [31mThe laugh sounds like the end of an age.[0m",
            "",
        };
        foreach (var line in act6) { server.BroadcastToAll(line); await Task.Delay(1500); }
        await Task.Delay(2000);

        string[] act7 =
        {
            "  [1;31mA blow falls.[0m",
            "  [1;31mJust one.[0m",
            "",
        };
        foreach (var line in act7) { server.BroadcastToAll(line); await Task.Delay(1800); }
        await Task.Delay(2500);

        string[] act8 =
        {
            "  [1;30mYou are unmade.[0m",
            "",
            "",
            "  [37mWhen the sun rises on the new world,[0m",
            "  [37mno one will remember your names.[0m",
            "",
            "",
            "  [1;30m[3mThe world ends.[0m",
            "",
        };
        foreach (var line in act8) { server.BroadcastToAll(line); await Task.Delay(1500); }
        await Task.Delay(4000);

        // Final silence.
        server.BroadcastToAll("  [1;30m...[0m");
        await Task.Delay(3000);

        // ── The Nuke ───────────────────────────────────────────────────
        // Detach-spawn so the script outlives this process. The nuke script
        // will systemctl-stop usurper-mud and sshd-usurper, severing every
        // connected player (including this sysop session). The bash &
        // backgrounding + nohup-style I/O redirect prevents systemd from
        // reaping the script when it kills the parent.
        try
        {
            DebugLogger.Instance.LogWarning("WIPE", "Spawning nuke-server.sh detached.");
            DebugLogger.Instance.Flush();

            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "/bin/bash",
                Arguments = "-c \"nohup sudo /opt/usurper/scripts/nuke-server.sh > /var/log/usurper-nuke/cli-$(date -u +%Y%m%d_%H%M%S).log 2>&1 &\"",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogError("WIPE", $"Failed to spawn nuke script: {ex.Message}");
            terminal.SetColor("red");
            terminal.WriteLine("  Cinematic ran, but nuke script failed to spawn:");
            terminal.WriteLine($"  {ex.Message}");
        }

        return true;
    }

    /// <summary>
    /// v0.60.0 beta-launch event sysop kill switch. Status / on / off.
    /// Date window is hardcoded to 2026-05-01 UTC; this command toggles the
    /// in-process kill switch within the window. Outside the window the event
    /// is dormant regardless.
    /// </summary>
    private static bool HandleRageEvent(string args, TerminalEmulator terminal)
    {
        var sub = args.Trim().ToLowerInvariant();
        terminal.WriteLine("");
        switch (sub)
        {
            case "off":
            case "disable":
                UsurperRemake.Systems.RageEventSystem.DisableViaSysop();
                terminal.SetColor("yellow");
                terminal.WriteLine("  Rage event DISABLED via kill switch.");
                terminal.WriteLine("");
                terminal.WriteLine(UsurperRemake.Systems.RageEventSystem.GetStatus());
                return true;
            case "on":
            case "enable":
                UsurperRemake.Systems.RageEventSystem.EnableViaSysop();
                terminal.SetColor("yellow");
                terminal.WriteLine("  Rage event RE-ENABLED. Will fire if inside the date window.");
                terminal.WriteLine("");
                terminal.WriteLine(UsurperRemake.Systems.RageEventSystem.GetStatus());
                return true;
            case "":
            case "status":
                terminal.SetColor("cyan");
                terminal.WriteLine(UsurperRemake.Systems.RageEventSystem.GetStatus());
                terminal.WriteLine("");
                terminal.SetColor("gray");
                terminal.WriteLine("  /rage off    -- disable kill switch (dormant even in window)");
                terminal.WriteLine("  /rage on     -- re-enable kill switch");
                terminal.WriteLine("  /rage status -- show this");
                return true;
            default:
                terminal.SetColor("red");
                terminal.WriteLine($"  Unknown rage subcommand: '{sub}'. Try /rage status.");
                return true;
        }
    }

    private static bool NotEnoughPower(TerminalEmulator terminal)
    {
        terminal.SetColor("bright_red");
        terminal.WriteLine("  You do not have sufficient wizard powers for that command.");
        return true;
    }

    private static SqlSaveBackend? GetSqlBackend()
    {
        return SaveSystem.Instance?.Backend as SqlSaveBackend;
    }

    private static PlayerSession? FindSession(string targetName)
    {
        var server = MudServer.Instance;
        if (server == null) return null;
        server.ActiveSessions.TryGetValue(targetName.ToLowerInvariant(), out var session);
        return session;
    }

    /// <summary>
    /// v0.60.0 beta: greedy longest-prefix username resolver. Account names
    /// can contain spaces (e.g. "xian maximillion"), and the older
    /// first-word-then-rest parsing in /kick, /ban, /freeze, etc. broke for
    /// any multi-word name. This walks live sessions trying the full string,
    /// then progressively shorter prefixes. First match wins; the remainder
    /// is returned as `rest` for handlers that take target + extra args
    /// (ban-reason, promote-level, force-command). Handlers that only need
    /// the target call ResolveTargetOnly. Same pattern as v0.57.21 /tell.
    /// </summary>
    private static (string targetName, string rest) ResolveTargetAndRest(string args, string defaultRest = "")
    {
        if (string.IsNullOrWhiteSpace(args)) return ("", defaultRest);
        args = args.Trim();
        var server = MudServer.Instance;
        if (server == null) return (args, defaultRest);

        var tokens = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int take = tokens.Length; take >= 1; take--)
        {
            var candidate = string.Join(' ', tokens, 0, take);
            if (server.ActiveSessions.ContainsKey(candidate.ToLowerInvariant()))
            {
                var rest = tokens.Length > take
                    ? string.Join(' ', tokens, take, tokens.Length - take)
                    : defaultRest;
                return (candidate, string.IsNullOrWhiteSpace(rest) ? defaultRest : rest);
            }
        }

        // No live session matched any prefix; fall back to first-word so
        // the "not found" error message reads naturally.
        return (tokens[0], tokens.Length > 1 ? string.Join(' ', tokens, 1, tokens.Length - 1) : defaultRest);
    }

    /// <summary>
    /// Single-target resolver. Uses the same greedy-longest-prefix matching
    /// against live sessions. If args fully matches an online username
    /// (including multi-word like "xian maximillion"), returns it as-is.
    /// Otherwise returns the trimmed input so the "not found" message
    /// reflects what was typed. For commands that take ONLY a target name
    /// (heal, slay, freeze, thaw, mute, unmute, snoop, summon, transfer).
    /// </summary>
    private static string ResolveTargetOnly(string args)
    {
        if (string.IsNullOrWhiteSpace(args)) return "";
        args = args.Trim();
        var server = MudServer.Instance;
        if (server != null && server.ActiveSessions.ContainsKey(args.ToLowerInvariant()))
            return args;
        return args; // first-word fallback handled by caller via FindSession
    }

    /// <summary>
    /// Backwards-compat alias for ResolveTargetAndRest with kick-default reason.
    /// </summary>
    private static (string targetName, string reason) ResolveKickTargetAndReason(string args)
        => ResolveTargetAndRest(args, "Kicked by wizard");

    // ═══════════════════════════════════════════════════════════════════
    // Builder+ Commands (Level 1)
    // ═══════════════════════════════════════════════════════════════════

    private static bool HandleWizHelp(WizardLevel level, TerminalEmulator terminal)
    {
        bool sr = GameConfig.ScreenReaderMode;

        if (sr)
        {
            terminal.SetColor("bright_white");
            terminal.WriteLine(Loc.Get("wizard.commands_title"));
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗");
            terminal.Write("║");
            terminal.SetColor("bright_white");
            { const string t = "Wizard Commands"; int l = (78 - TextWidth.Width(t)) / 2, r = 78 - TextWidth.Width(t) - l; terminal.Write(new string(' ', l) + t + new string(' ', r)); }
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("║");
            terminal.WriteLine("╠══════════════════════════════════════════════════════════════════════════════╣");
        }

        terminal.SetColor("cyan");
        terminal.WriteLine(sr ? "  Builder Commands:" : "║  Builder Commands:                                                         ║");
        terminal.SetColor("white");
        terminal.WriteLine(sr ? "  /wizhelp              - Show this help" : "║  /wizhelp              - Show this help                                    ║");
        terminal.WriteLine(sr ? "  /wiznet <msg> /wiz    - Wizard chat channel" : "║  /wiznet <msg> /wiz    - Wizard chat channel                               ║");
        terminal.WriteLine(sr ? "  /wizwho               - Show online wizards" : "║  /wizwho               - Show online wizards                               ║");
        terminal.WriteLine(sr ? "  /stat <player>        - Inspect a player's stats" : "║  /stat <player>        - Inspect a player's stats                          ║");
        terminal.WriteLine(sr ? "  /where                - Show all player locations" : "║  /where                - Show all player locations                         ║");

        if (level >= WizardLevel.Immortal)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(sr ? "  Immortal Commands:" : "║  Immortal Commands:                                                        ║");
            terminal.SetColor("white");
            terminal.WriteLine(sr ? "  /invis / /visible     - Toggle invisibility" : "║  /invis / /visible     - Toggle invisibility                               ║");
            terminal.WriteLine(sr ? "  /goto <loc|player>    - Teleport to location or player" : "║  /goto <loc|player>    - Teleport to location or player                    ║");
            terminal.WriteLine(sr ? "  /godmode              - Toggle invulnerability" : "║  /godmode              - Toggle invulnerability                             ║");
            terminal.WriteLine(sr ? "  /heal [player]        - Heal self or player" : "║  /heal [player]        - Heal self or player                               ║");
            terminal.WriteLine(sr ? "  /restore <player>     - Restore deleted character from 7-day archive" : "║  /restore <player>     - Restore deleted character from 7-day archive       ║");
            terminal.WriteLine(sr ? "  /echo <message>       - Send room message as narrator" : "║  /echo <message>       - Send room message as narrator                     ║");
        }

        if (level >= WizardLevel.Wizard)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(sr ? "  Wizard Commands:" : "║  Wizard Commands:                                                          ║");
            terminal.SetColor("white");
            terminal.WriteLine(sr ? "  /summon <player>      - Pull player to your location" : "║  /summon <player>      - Pull player to your location                      ║");
            terminal.WriteLine(sr ? "  /transfer <p> <loc>   - Send player to a location" : "║  /transfer <p> <loc>   - Send player to a location                         ║");
            terminal.WriteLine(sr ? "  /snoop <player>       - Watch a player's screen" : "║  /snoop <player>       - Watch a player's screen                           ║");
            terminal.WriteLine(sr ? "  /force <player> <cmd> - Force player to execute command" : "║  /force <player> <cmd> - Force player to execute command                   ║");
            terminal.WriteLine(sr ? "  /set <p> <field> <v>  - Modify player stats" : "║  /set <p> <field> <v>  - Modify player stats                               ║");
            terminal.WriteLine(sr ? "  /slay <player>        - Instantly kill a player" : "║  /slay <player>        - Instantly kill a player                            ║");
            terminal.WriteLine(sr ? "  /freeze / /thaw <p>   - Freeze/unfreeze a player" : "║  /freeze / /thaw <p>   - Freeze/unfreeze a player                          ║");
            terminal.WriteLine(sr ? "  /mute / /unmute <p>   - Mute/unmute a player" : "║  /mute / /unmute <p>   - Mute/unmute a player                              ║");
            terminal.WriteLine(sr ? "  /pardon <player>      - Release a player from prison instantly" : "║  /pardon <player>      - Release a player from prison instantly             ║");
            terminal.WriteLine(sr ? "  /anoint               - Refill all online players' resurrections" : "║  /anoint               - Refill all online players' resurrections           ║");
        }

        if (level >= WizardLevel.Archwizard)
        {
            terminal.SetColor("bright_magenta");
            terminal.WriteLine(sr ? "  Archwizard Commands:" : "║  Archwizard Commands:                                                      ║");
            terminal.SetColor("white");
            terminal.WriteLine(sr ? "  /ban <player> [rsn]   - Ban a player" : "║  /ban <player> [rsn]   - Ban a player                                      ║");
            terminal.WriteLine(sr ? "  /unban <player>       - Unban a player" : "║  /unban <player>       - Unban a player                                    ║");
            terminal.WriteLine(sr ? "  /kick <player> [rsn]  - Disconnect a player" : "║  /kick <player> [rsn]  - Disconnect a player                               ║");
            terminal.WriteLine(sr ? "  /broadcast <msg>      - Global system message" : "║  /broadcast <msg>      - Global system message                             ║");
            terminal.WriteLine(sr ? "  /promote <p> <level>  - Promote player to wizard level" : "║  /promote <p> <level>  - Promote player to wizard level                    ║");
            terminal.WriteLine(sr ? "  /demote <player>      - Demote player one wizard level" : "║  /demote <player>      - Demote player one wizard level                    ║");
        }

        if (level >= WizardLevel.God)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine(sr ? "  God Commands:" : "║  God Commands:                                                             ║");
            terminal.SetColor("white");
            terminal.WriteLine(sr ? "  /shutdown <sec> [rsn] - Initiate server shutdown" : "║  /shutdown <sec> [rsn] - Initiate server shutdown                          ║");
            terminal.WriteLine(sr ? "  /reboot <sec> [rsn]   - Alias for shutdown" : "║  /reboot <sec> [rsn]   - Alias for shutdown                                ║");
            terminal.WriteLine(sr ? "  /admin                - Open full admin console" : "║  /admin                - Open full admin console                            ║");
            terminal.WriteLine(sr ? "  /wizlog               - View wizard audit log" : "║  /wizlog               - View wizard audit log                             ║");
            terminal.WriteLine(sr ? "  /rage [on|off|status] - Beta-launch Rage event kill switch" : "║  /rage [on|off|status] - Beta-launch Rage event kill switch                ║");
            terminal.WriteLine(sr ? "  /wipe WIPE THE WORLD  - Cinematic + nuke (DESTROYS EVERYTHING)" : "║  /wipe WIPE THE WORLD  - Cinematic + nuke (DESTROYS EVERYTHING)            ║");
        }

        if (!sr)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
        }
        return true;
    }

    private static bool HandleWizChat(string username, WizardLevel level, string message, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /wiznet <message>  or  /wiz <message>");
            return true;
        }

        WizNet.Broadcast(username, level, message);
        return true;
    }

    private static bool HandleWizWho(TerminalEmulator terminal)
    {
        var server = MudServer.Instance;
        if (server == null) return true;

        bool sr = GameConfig.ScreenReaderMode;
        if (sr)
        {
            terminal.SetColor("bright_white");
            terminal.WriteLine(Loc.Get("wizard.online_title"));
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗");
            terminal.Write("║");
            terminal.SetColor("bright_white");
            { const string t = "Wizards Online"; int l = (78 - TextWidth.Width(t)) / 2, r = 78 - TextWidth.Width(t) - l; terminal.Write(new string(' ', l) + t + new string(' ', r)); }
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("║");
            terminal.WriteLine("╠══════════════════════════════════════════════════════════════════════════════╣");
        }

        var wizards = server.ActiveSessions.Values
            .Where(s => s.WizardLevel >= WizardLevel.Builder)
            .OrderByDescending(s => s.WizardLevel)
            .ToList();

        if (wizards.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(sr ? "  No wizards online." : "║  No wizards online.                                                        ║");
        }
        else
        {
            foreach (var wiz in wizards)
            {
                var title = WizardConstants.GetTitle(wiz.WizardLevel);
                var invis = wiz.IsWizInvisible ? " [INVIS]" : "";
                var loc = RoomRegistry.Instance?.GetPlayerLocation(wiz.Username);
                var locName = loc.HasValue ? BaseLocation.GetLocationName(loc.Value) : "Unknown";
                terminal.SetColor(WizardConstants.GetColor(wiz.WizardLevel));
                var line = $"  [{title}] {wiz.Username}{invis} - {locName}";
                terminal.WriteLine(sr ? line : $"║{TextWidth.PadRight(line, 78)}║");
            }
        }

        if (sr)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {wizards.Count} wizard(s) online");
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"╠══════════════════════════════════════════════════════════════════════════════╣");
            terminal.SetColor("gray");
            terminal.WriteLine($"║  {wizards.Count} wizard(s) online                                                        ║");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
        }
        return true;
    }

    private static async Task<bool> HandleStat(WizardLevel wizLevel, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /stat <player>");
            return true;
        }

        var targetName = args.Trim();

        // Try online first
        var session = FindSession(targetName);
        Character? player = session?.Context?.Engine?.CurrentPlayer;
        UsurperRemake.Systems.PlayerData? offlineData = null;

        if (player == null)
        {
            // Try loading from DB
            var backend = GetSqlBackend();
            if (backend != null)
            {
                var saveData = await backend.ReadGameData(targetName);
                if (saveData != null)
                    offlineData = saveData.Player;
            }
        }

        if (player == null && offlineData == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found.");
            return true;
        }

        var isOnline = session != null;
        var wizLevelTarget = session?.WizardLevel ?? WizardLevel.Mortal;

        // Extract display values from either online Character or offline PlayerData
        var name = player?.Name2 ?? player?.Name1 ?? offlineData?.Name2 ?? offlineData?.Name1 ?? targetName;
        var level = player?.Level ?? offlineData?.Level ?? 0;
        var cls = player?.Class.ToString() ?? offlineData?.Class.ToString() ?? "Unknown";
        var race = (player?.Race ?? offlineData?.Race) is { } r ? GameConfig.RaceWord(r) : "Unknown";
        var hp = player?.HP ?? offlineData?.HP ?? 0;
        var maxHp = player?.MaxHP ?? offlineData?.MaxHP ?? 0;
        var mana = player?.Mana ?? offlineData?.Mana ?? 0;
        var maxMana = player?.MaxMana ?? offlineData?.MaxMana ?? 0;
        var xp = player?.Experience ?? offlineData?.Experience ?? 0;
        var gold = player?.Gold ?? offlineData?.Gold ?? 0;
        var bankGold = player?.BankGold ?? offlineData?.BankGold ?? 0;
        var str = player?.Strength ?? offlineData?.Strength ?? 0;
        var def = player?.Defence ?? offlineData?.Defence ?? 0;
        var sta = player?.Stamina ?? offlineData?.Stamina ?? 0;
        var agi = player?.Agility ?? offlineData?.Agility ?? 0;
        var cha = player?.Charisma ?? offlineData?.Charisma ?? 0;
        var dex = player?.Dexterity ?? offlineData?.Dexterity ?? 0;
        var wis = player?.Wisdom ?? offlineData?.Wisdom ?? 0;
        var intel = player?.Intelligence ?? offlineData?.Intelligence ?? 0;
        var con = player?.Constitution ?? offlineData?.Constitution ?? 0;

        bool sr = GameConfig.ScreenReaderMode;
        if (sr)
        {
            terminal.SetColor("bright_white");
            terminal.WriteLine($"Player Stats: {name}");
            terminal.SetColor("white");
            terminal.WriteLine($"  Status: {(isOnline ? "ONLINE" : "Offline")}");
            if (wizLevelTarget > WizardLevel.Mortal)
                terminal.WriteLine($"  Wizard Level: {WizardConstants.GetTitle(wizLevelTarget)}");
            terminal.WriteLine($"  Level: {level}  Class: {cls}  Race: {race}");
            terminal.WriteLine($"  HP: {hp}/{maxHp}  Mana: {mana}/{maxMana}");
            terminal.WriteLine($"  XP: {xp}");
            terminal.WriteLine($"  Gold: {gold}  Bank: {bankGold}");
            terminal.WriteLine("  Attributes:");
            terminal.WriteLine($"  STR: {str}  DEF: {def}  STA: {sta}  AGI: {agi}");
            terminal.WriteLine($"  CHA: {cha}  DEX: {dex}  WIS: {wis}  INT: {intel}");
            terminal.WriteLine($"  CON: {con}");

            if (session != null)
            {
                var loc = RoomRegistry.Instance?.GetPlayerLocation(session.Username);
                var locName = loc.HasValue ? BaseLocation.GetLocationName(loc.Value) : "Unknown";
                terminal.WriteLine("  Session Info:");
                terminal.WriteLine($"  Location: {locName}");
                terminal.WriteLine($"  Connection: {session.ConnectionType}");
                terminal.WriteLine($"  Frozen: {(session.IsFrozen ? "YES" : "No")}  Muted: {(session.IsMuted ? "YES" : "No")}  GodMode: {(session.WizardGodMode ? "YES" : "No")}");
            }
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗");
            terminal.Write("║");
            terminal.SetColor("bright_white");
            terminal.Write($"  Player Stats: {name,-62}");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("║");
            terminal.WriteLine("╠══════════════════════════════════════════════════════════════════════════════╣");
            terminal.SetColor("white");
            terminal.WriteLine($"║  Status: {(isOnline ? "\u001b[1;32mONLINE\u001b[0;37m" : "\u001b[90mOffline\u001b[0;37m"),-69}║");
            if (wizLevelTarget > WizardLevel.Mortal)
                terminal.WriteLine($"║  Wizard Level: {WizardConstants.GetTitle(wizLevelTarget),-62}║");
            terminal.WriteLine($"║  Level: {level,-13} Class: {cls,-13} Race: {race,-16}║");
            terminal.WriteLine($"║  HP: {hp}/{maxHp,-13} Mana: {mana}/{maxMana,-36}║");
            terminal.WriteLine($"║  XP: {xp,-72}║");
            terminal.WriteLine($"║  Gold: {gold,-15} Bank: {bankGold,-50}║");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("║  ── Attributes ─────────────────────────────────────────────────────────── ║");
            terminal.SetColor("white");
            terminal.WriteLine($"║  STR: {str,-8} DEF: {def,-8} STA: {sta,-8} AGI: {agi,-15}║");
            terminal.WriteLine($"║  CHA: {cha,-8} DEX: {dex,-8} WIS: {wis,-8} INT: {intel,-15}║");
            terminal.WriteLine($"║  CON: {con,-69}║");

            if (session != null)
            {
                var loc = RoomRegistry.Instance?.GetPlayerLocation(session.Username);
                var locName = loc.HasValue ? BaseLocation.GetLocationName(loc.Value) : "Unknown";
                terminal.SetColor("bright_cyan");
                terminal.WriteLine("║  ── Session Info ───────────────────────────────────────────────────────── ║");
                terminal.SetColor("white");
                terminal.WriteLine($"║  Location: {locName,-66}║");
                terminal.WriteLine($"║  Connection: {session.ConnectionType,-64}║");
                terminal.WriteLine($"║  Frozen: {(session.IsFrozen ? "YES" : "No"),-10} Muted: {(session.IsMuted ? "YES" : "No"),-10} GodMode: {(session.WizardGodMode ? "YES" : "No"),-18}║");
            }

            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
        }
        return true;
    }

    private static bool HandleWhere(WizardLevel wizLevel, TerminalEmulator terminal)
    {
        var server = MudServer.Instance;
        if (server == null) return true;

        bool sr = GameConfig.ScreenReaderMode;
        if (sr)
        {
            terminal.SetColor("bright_white");
            terminal.WriteLine(Loc.Get("wizard.locations_title"));
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗");
            terminal.Write("║");
            terminal.SetColor("bright_white");
            { const string t = "Player Locations"; int l = (78 - TextWidth.Width(t)) / 2, r = 78 - TextWidth.Width(t) - l; terminal.Write(new string(' ', l) + t + new string(' ', r)); }
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("║");
            terminal.WriteLine("╠══════════════════════════════════════════════════════════════════════════════╣");
        }

        var sessions = server.ActiveSessions.Values.OrderBy(s => s.Username).ToList();
        foreach (var session in sessions)
        {
            var loc = RoomRegistry.Instance?.GetPlayerLocation(session.Username);
            var locName = loc.HasValue ? BaseLocation.GetLocationName(loc.Value) : "Unknown";
            var wizTag = session.WizardLevel > WizardLevel.Mortal
                ? $" [{WizardConstants.GetTitle(session.WizardLevel)}]" : "";
            var invisTag = session.IsWizInvisible ? " [INVIS]" : "";

            terminal.SetColor(session.WizardLevel > WizardLevel.Mortal
                ? WizardConstants.GetColor(session.WizardLevel) : "white");
            var line = $"  {session.Username}{wizTag}{invisTag} - {locName} [{session.ConnectionType}]";
            terminal.WriteLine(sr ? line : $"║{TextWidth.PadRight(line, 78)}║");
        }

        if (sr)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {sessions.Count} player(s) online");
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"╠══════════════════════════════════════════════════════════════════════════════╣");
            terminal.SetColor("gray");
            terminal.WriteLine($"║  {sessions.Count} player(s) online                                                       ║");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
        }
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════
    // Immortal+ Commands (Level 2)
    // ═══════════════════════════════════════════════════════════════════

    private static bool HandleInvis(string username, TerminalEmulator terminal)
    {
        var session = FindSession(username);
        if (session == null) return true;

        session.IsWizInvisible = true;
        if (session.Context != null)
            session.Context.WizardInvisible = true;

        terminal.SetColor("bright_cyan");
        terminal.WriteLine("  You slowly vanish from sight...");
        LogAction(username, "invis", null, "Went invisible");
        WizNet.ActionNotify(username, "went invisible");
        return true;
    }

    private static bool HandleVisible(string username, TerminalEmulator terminal)
    {
        var session = FindSession(username);
        if (session == null) return true;

        session.IsWizInvisible = false;
        if (session.Context != null)
            session.Context.WizardInvisible = false;

        terminal.SetColor("bright_cyan");
        terminal.WriteLine("  You slowly fade back into visibility.");
        LogAction(username, "visible", null, "Became visible");
        WizNet.ActionNotify(username, "became visible");
        return true;
    }

    private static bool HandleGodmode(string username, TerminalEmulator terminal)
    {
        var session = FindSession(username);
        if (session == null) return true;

        session.WizardGodMode = !session.WizardGodMode;
        if (session.Context != null)
            session.Context.WizardGodMode = session.WizardGodMode;

        terminal.SetColor("bright_yellow");
        terminal.WriteLine(session.WizardGodMode
            ? "  You feel an aura of divine protection surround you. GODMODE ON."
            : "  The divine protection fades. GODMODE OFF.");
        LogAction(username, "godmode", null, session.WizardGodMode ? "ON" : "OFF");
        return true;
    }

    private static bool HandleHeal(string username, string args, TerminalEmulator terminal)
    {
        var targetName = string.IsNullOrWhiteSpace(args) ? username : args.Trim();
        var session = FindSession(targetName);
        var player = session?.Context?.Engine?.CurrentPlayer;
        if (player == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
            return true;
        }

        player.HP = player.MaxHP;
        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {targetName} has been healed to full HP ({player.MaxHP}).");

        if (!targetName.Equals(username, StringComparison.OrdinalIgnoreCase))
        {
            session.EnqueueMessage($"\u001b[1;32m  A divine warmth fills your body. You feel fully healed.\u001b[0m");
            LogAction(username, "heal", targetName, $"Healed to {player.MaxHP} HP");
        }
        return true;
    }

    // v0.60.0 beta: HandleRestore (HP/Mana heal) deleted -- /restore now does
    // archive-restore by username. See HandleRestoreArchive below. The HP-heal
    // duplicate of /heal is gone.
    private static bool HandleRestore_DEAD(string username, string args, TerminalEmulator terminal)
    {
        var targetName = string.IsNullOrWhiteSpace(args) ? username : args.Trim();
        var session = FindSession(targetName);
        var player = session?.Context?.Engine?.CurrentPlayer;
        if (player == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
            return true;
        }

        player.HP = player.MaxHP;
        player.Mana = player.MaxMana;
        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {targetName} has been fully restored (HP: {player.MaxHP}, Mana: {player.MaxMana}).");

        if (!targetName.Equals(username, StringComparison.OrdinalIgnoreCase))
        {
            session.EnqueueMessage($"\u001b[1;32m  Divine energy floods through you. You feel completely restored.\u001b[0m");
            LogAction(username, "restore_heal_legacy", targetName, $"HP: {player.MaxHP}, Mana: {player.MaxMana}");
        }
        return true;
    }

    /// <summary>
    /// v0.60.0 beta: sysop archive-restore. Different from player-side
    /// /restore in MudChatSystem (caller-self only). Takes an explicit
    /// username and restores any archived character within the 7-day
    /// grace window. Used to rescue players who got death-capped in error.
    /// </summary>
    private static bool HandleRestoreArchive(string username, string args, TerminalEmulator terminal)
    {
        var targetName = args?.Trim();
        if (string.IsNullOrWhiteSpace(targetName))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /restore <username>");
            terminal.WriteLine("  Restores a deleted character from the 7-day archive.");
            terminal.WriteLine("  For HP/Mana heal of an online player, use /heal instead.");
            return true;
        }

        var sql = GetSqlBackend();
        if (sql == null)
        {
            terminal.SetColor("red");
            terminal.WriteLine("  /restore unavailable: SQL backend not active.");
            return true;
        }

        var info = sql.GetMostRecentDeletedCharacter(targetName);
        if (info == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  No archived character for '{targetName}' (or 7-day window expired).");
            return true;
        }

        terminal.SetColor("yellow");
        terminal.WriteLine($"  Found archived character:");
        terminal.SetColor("white");
        terminal.WriteLine($"    Display name: {info.DisplayName}");
        terminal.WriteLine($"    Deleted at:   {info.DeletedAt} UTC");
        terminal.WriteLine($"    Expires at:   {info.ExpiresAt} UTC");
        terminal.WriteLine("");

        if (sql.RestoreFromDeleted(targetName, out string failureReason))
        {
            terminal.SetColor("bright_green");
            terminal.WriteLine($"  '{info.DisplayName}' has been restored.");
            terminal.SetColor("gray");
            terminal.WriteLine("  The player must log out and log back in to resume play.");

            var notifySession = FindSession(targetName);
            if (notifySession != null)
            {
                notifySession.EnqueueMessage("[1;32m  A sysop has restored your previous character. Log out and log back in.[0m");
            }
            LogAction(username, "restore_archive", targetName, $"Restored '{info.DisplayName}'");
            return true;
        }

        terminal.SetColor("red");
        switch (failureReason)
        {
            case "active_character_exists":
                terminal.WriteLine($"  '{targetName}' has an active character on file.");
                terminal.WriteLine("  They must delete their current character (via [N] at the slot menu)");
                terminal.WriteLine("  before /restore can put the archived one back.");
                break;
            case "no_archived_character":
                terminal.WriteLine("  Archive entry vanished between probe and restore. Try again.");
                break;
            case "no_player_row":
                terminal.WriteLine($"  Player row for '{targetName}' not found.");
                terminal.WriteLine("  Account was hard-deleted (rage event). Direct SQL needed.");
                break;
            default:
                terminal.WriteLine($"  Restore failed: {failureReason}");
                break;
        }
        return true;
    }

    private static bool HandleEcho(string username, string message, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /echo <message>");
            return true;
        }

        var loc = RoomRegistry.Instance?.GetPlayerLocation(username);
        if (!loc.HasValue)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  You have no location.");
            return true;
        }

        // Echo to the entire room including sender
        RoomRegistry.Instance!.BroadcastToRoom(loc.Value,
            $"\u001b[1;37m  {message}\u001b[0m");
        terminal.SetColor("bright_white");
        terminal.WriteLine($"  {message}");

        return true;
    }

    private static async Task<bool> HandleGoto(string username, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /goto <location|player>");
            terminal.WriteLine("  Locations: inn, dungeon, castle, mainstreet, arena, home, etc.");
            return true;
        }

        var target = args.Trim();

        // First try as a player name
        var targetSession = FindSession(target);
        if (targetSession != null)
        {
            var targetLoc = RoomRegistry.Instance?.GetPlayerLocation(targetSession.Username);
            if (targetLoc.HasValue)
            {
                var ctx = SessionContext.Current;
                if (ctx?.LocationManager != null && ctx.Player != null)
                {
                    await ctx.LocationManager.NavigateTo(targetLoc.Value, ctx.Player);
                    terminal.SetColor("bright_cyan");
                    terminal.WriteLine($"  You vanish and reappear at {targetSession.Username}'s location.");
                    LogAction(username, "goto", targetSession.Username, $"To {BaseLocation.GetLocationName(targetLoc.Value)}");
                }
                return true;
            }
        }

        // Try as a location name
        GameLocation? location = ResolveLocation(target);
        if (location.HasValue)
        {
            var ctx = SessionContext.Current;
            if (ctx?.LocationManager != null && ctx.Player != null)
            {
                await ctx.LocationManager.NavigateTo(location.Value, ctx.Player);
                terminal.SetColor("bright_cyan");
                terminal.WriteLine($"  You vanish and reappear at {BaseLocation.GetLocationName(location.Value)}.");
                LogAction(username, "goto", null, $"To {BaseLocation.GetLocationName(location.Value)}");
            }
            return true;
        }

        terminal.SetColor("gray");
        terminal.WriteLine($"  Could not find player or location '{target}'.");
        return true;
    }

    /// <summary>Resolve a location name/alias to a GameLocation enum value.</summary>
    private static GameLocation? ResolveLocation(string name)
    {
        // Try exact enum parse first
        if (Enum.TryParse<GameLocation>(name, ignoreCase: true, out var loc))
            return loc;

        // Common aliases
        var lower = name.ToLowerInvariant();
        return lower switch
        {
            "inn" or "tavern" => GameLocation.TheInn,
            "street" or "main" or "mainstreet" or "town" => GameLocation.MainStreet,
            "dungeon" or "dungeons" => GameLocation.Dungeons,
            "castle" or "throne" => GameLocation.Castle,
            "arena" or "pvp" => GameLocation.Arena,
            "home" or "house" => GameLocation.Home,
            "healer" or "hospital" => GameLocation.Healer,
            "weapons" or "weaponshop" or "weapon" => GameLocation.WeaponShop,
            "armor" or "armorshop" => GameLocation.ArmorShop,
            "magic" or "magicshop" => GameLocation.MagicShop,
            "temple" or "church" => GameLocation.Temple,
            "bank" or "treasury" => GameLocation.Bank,
            "prison" or "jail" => GameLocation.Prison,
            "alley" or "darkalley" => GameLocation.DarkAlley,
            "market" or "marketplace" or "auction" or "auctionhouse" => GameLocation.AuctionHouse,
            "team" or "teamcorner" => GameLocation.TeamCorner,
            "quest" or "questhall" => GameLocation.QuestHall,
            "bounty" or "bountyroom" => GameLocation.BountyRoom,
            _ => null
        };
    }

    // ═══════════════════════════════════════════════════════════════════
    // Wizard+ Commands (Level 3)
    // ═══════════════════════════════════════════════════════════════════

    private static async Task<bool> HandleSummon(string username, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /summon <player>");
            return true;
        }

        var targetName = args.Trim();
        var targetSession = FindSession(targetName);
        if (targetSession == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
            return true;
        }

        // Can't summon higher-level wizards
        if (targetSession.WizardLevel >= FindSession(username)?.WizardLevel)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine($"  You cannot summon a wizard of equal or higher rank.");
            return true;
        }

        var myLoc = RoomRegistry.Instance?.GetPlayerLocation(username);
        if (!myLoc.HasValue)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  You have no location.");
            return true;
        }

        // Teleport the target to our location
        if (targetSession.Context?.LocationManager != null && targetSession.Context.Engine?.CurrentPlayer != null)
            await targetSession.Context.LocationManager.NavigateTo(myLoc.Value, targetSession.Context.Engine.CurrentPlayer);
        targetSession.EnqueueMessage($"\u001b[1;35m  A powerful force pulls you through the void...\u001b[0m");

        terminal.SetColor("bright_magenta");
        terminal.WriteLine($"  You summon {targetSession.Username} to your location.");
        LogAction(username, "summon", targetSession.Username, $"To {BaseLocation.GetLocationName(myLoc.Value)}");
        WizNet.ActionNotify(username, $"summoned {targetSession.Username}");
        return true;
    }

    private static async Task<bool> HandleTransfer(string username, string args, TerminalEmulator terminal)
    {
        // Parse: /transfer <player> <location>
        var parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /transfer <player> <location>");
            return true;
        }

        var targetName = parts[0];
        var locName = parts[1];

        var targetSession = FindSession(targetName);
        if (targetSession == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
            return true;
        }

        var location = ResolveLocation(locName);
        if (!location.HasValue)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Unknown location '{locName}'.");
            return true;
        }

        if (targetSession.Context?.LocationManager != null && targetSession.Context.Engine?.CurrentPlayer != null)
            await targetSession.Context.LocationManager.NavigateTo(location.Value, targetSession.Context.Engine.CurrentPlayer);
        targetSession.EnqueueMessage($"\u001b[1;35m  You are whisked away by a divine force...\u001b[0m");

        terminal.SetColor("bright_magenta");
        terminal.WriteLine($"  Transferred {targetSession.Username} to {BaseLocation.GetLocationName(location.Value)}.");
        LogAction(username, "transfer", targetSession.Username, $"To {BaseLocation.GetLocationName(location.Value)}");
        WizNet.ActionNotify(username, $"transferred {targetSession.Username} to {BaseLocation.GetLocationName(location.Value)}");
        return true;
    }

    private static bool HandleSnoop(string username, string args, TerminalEmulator terminal)
    {
        var mySession = FindSession(username);
        if (mySession == null) return true;

        if (string.IsNullOrWhiteSpace(args) || args.Trim().Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            // Turn off all snooping — remove from both SnoopedBy and spectator streams
            foreach (var session in MudServer.Instance?.ActiveSessions.Values ?? Enumerable.Empty<PlayerSession>())
            {
                if (session.SnoopedBy.Remove(mySession))
                    session.Context?.Terminal?.RemoveSpectatorStream(terminal);
            }
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("  Snoop disabled.");
            return true;
        }

        var targetName = args.Trim();
        var targetSession = FindSession(targetName);
        if (targetSession == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
            return true;
        }

        // v1.1.1: same rank rule as /force; a fresh Wizard could read an Implementor's screen
        if (!targetSession.SnoopedBy.Contains(mySession) && targetSession.WizardLevel >= FindSession(username)?.WizardLevel)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine($"  You cannot snoop a wizard of equal or higher rank.");
            return true;
        }

        // Toggle snoop on this target
        if (targetSession.SnoopedBy.Contains(mySession))
        {
            targetSession.SnoopedBy.Remove(mySession);
            targetSession.Context?.Terminal?.RemoveSpectatorStream(terminal);
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"  Stopped snooping {targetSession.Username}.");
        }
        else
        {
            targetSession.SnoopedBy.Add(mySession);
            // Wire into spectator output forwarding so we actually see their screen
            targetSession.Context?.Terminal?.AddSpectatorStream(terminal);
            terminal.SetColor("bright_cyan");
            terminal.WriteLine($"  Now snooping {targetSession.Username}.");
            terminal.SetColor("gray");
            terminal.WriteLine($"  (Their output will appear inline with yours. /snoop off to stop.)");
            LogAction(username, "snoop", targetSession.Username, "Started snooping");
            WizNet.ActionNotify(username, $"started snooping {targetSession.Username}");
        }
        return true;
    }

    private static bool HandleForce(string username, string args, TerminalEmulator terminal)
    {
        // v0.60.0 beta: greedy multi-word resolver. /force <player> <command>
        var (targetName, command) = ResolveTargetAndRest(args, "");
        if (string.IsNullOrWhiteSpace(targetName) || string.IsNullOrWhiteSpace(command))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /force <player> <command>");
            return true;
        }

        // v0.60.0 beta: blacklist privileged slash-commands so /force can't
        // be used to escalate (force a higher-tier wizard to /promote me, or
        // make a victim run /wipe, /shutdown, /restore on themselves). Check
        // the FIRST token of the forced command, lowercase.
        var firstWord = command.TrimStart('/').Split(' ', 2)[0].ToLowerInvariant();
        var forbidden = new[] {
            "force", "wipe", "promote", "demote", "admin", "shutdown",
            "reboot", "restore", "ban", "unban", "rage", "set"
        };
        if (System.Array.IndexOf(forbidden, firstWord) >= 0)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine($"  /force cannot inject privileged command '/{firstWord}'.");
            terminal.SetColor("gray");
            terminal.WriteLine("  Forbidden: " + string.Join(", ", forbidden));
            LogAction(username, "force_blocked", targetName, command);
            return true;
        }

        var targetSession = FindSession(targetName);
        if (targetSession == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
            return true;
        }

        // Can't force higher-level wizards
        if (targetSession.WizardLevel >= FindSession(username)?.WizardLevel)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine($"  You cannot force a wizard of equal or higher rank.");
            return true;
        }

        targetSession.ForcedCommands.Enqueue(command);
        targetSession.EnqueueMessage($"\u001b[1;35m  A divine force compels you...\u001b[0m");

        terminal.SetColor("bright_magenta");
        terminal.WriteLine($"  Forced {targetSession.Username} to: {command}");
        LogAction(username, "force", targetSession.Username, command);
        WizNet.ActionNotify(username, $"forced {targetSession.Username} to '{command}'");
        return true;
    }

    /// <summary>
    /// 1.2.1: /set on an offline player's saved data. A stat is written to the Base field as well,
    /// because the load rebuilds the stats from Base when it is above 0. Returns false for an unknown
    /// field. <paramref name="oldValue"/> is the stat the player saw.
    /// </summary>
    internal static bool ApplyOfflineSet(UsurperRemake.Systems.PlayerData pd, string field, long value, out string oldValue)
    {
        switch (field)
        {
            case "level": oldValue = pd.Level.ToString(); pd.Level = (int)value; break;
            case "gold": oldValue = pd.Gold.ToString(); pd.Gold = value; break;
            case "hp": oldValue = pd.HP.ToString(); pd.HP = (int)value; break;
            case "mana": oldValue = pd.Mana.ToString(); pd.Mana = (int)value; break;
            case "xp" or "exp" or "experience": oldValue = pd.Experience.ToString(); pd.Experience = value; break;
            case "str" or "strength": oldValue = pd.Strength.ToString(); pd.BaseStrength = (int)value; pd.Strength = (int)value; break;
            case "def" or "defence" or "defense": oldValue = pd.Defence.ToString(); pd.BaseDefence = (int)value; pd.Defence = (int)value; break;
            case "sta" or "stamina": oldValue = pd.Stamina.ToString(); pd.BaseStamina = (int)value; pd.Stamina = (int)value; break;
            case "agi" or "agility": oldValue = pd.Agility.ToString(); pd.BaseAgility = (int)value; pd.Agility = (int)value; break;
            case "cha" or "charisma": oldValue = pd.Charisma.ToString(); pd.BaseCharisma = (int)value; pd.Charisma = (int)value; break;
            case "dex" or "dexterity": oldValue = pd.Dexterity.ToString(); pd.BaseDexterity = (int)value; pd.Dexterity = (int)value; break;
            case "wis" or "wisdom": oldValue = pd.Wisdom.ToString(); pd.BaseWisdom = (int)value; pd.Wisdom = (int)value; break;
            case "int" or "intelligence": oldValue = pd.Intelligence.ToString(); pd.BaseIntelligence = (int)value; pd.Intelligence = (int)value; break;
            case "con" or "constitution": oldValue = pd.Constitution.ToString(); pd.BaseConstitution = (int)value; pd.Constitution = (int)value; break;
            default: oldValue = ""; return false;
        }
        return true;
    }

    private static async Task<bool> HandleSet(string username, string args, TerminalEmulator terminal)
    {
        // v0.60.0 beta: greedy multi-word resolver. /set <player> <field> <value>
        // The remainder ("<field> <value>") is split as a normal 2-part list.
        var (targetName, rest) = ResolveTargetAndRest(args, "");
        var fvParts = (rest ?? "").Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (string.IsNullOrWhiteSpace(targetName) || fvParts.Length < 2)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /set <player> <field> <value>");
            terminal.WriteLine("  Fields: level, gold, hp, mana, xp, str, def, sta, agi, cha, dex, wis, int, con");
            return true;
        }

        var field = fvParts[0].ToLowerInvariant();
        if (!long.TryParse(fvParts[1], out long value))
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Invalid value: '{fvParts[1]}'. Must be a number.");
            return true;
        }

        // Find player (online or offline)
        var session = FindSession(targetName);
        Character? player = session?.Context?.Engine?.CurrentPlayer;
        bool isOnline = player != null;
        UsurperRemake.Systems.SaveGameData? offlineSaveData = null;

        if (!isOnline)
        {
            // Load from DB for offline modification
            var backend = GetSqlBackend();
            if (backend != null)
                offlineSaveData = await backend.ReadGameData(targetName);
        }

        if (player == null && offlineSaveData == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found.");
            return true;
        }

        string? oldValue = null;
        if (isOnline && player != null)
        {
            // v0.60.0 beta: stat fields write to BaseXxx as well as the
            // runtime field. RecalculateStats() runs at every load and
            // resets runtime fields from Base*, so /set without writing
            // Base would silently revert on next reload. Also call
            // RecalculateStats at the end so the display reflects the
            // change immediately.
            switch (field)
            {
                case "level": oldValue = player.Level.ToString(); player.Level = (int)value; break;
                case "gold": oldValue = player.Gold.ToString(); player.Gold = value; break;
                case "hp": oldValue = player.HP.ToString(); player.HP = (int)value; break;
                case "mana": oldValue = player.Mana.ToString(); player.Mana = (int)value; break;
                case "xp" or "exp" or "experience": oldValue = player.Experience.ToString(); player.Experience = value; break;
                case "str" or "strength": oldValue = player.Strength.ToString(); player.BaseStrength = (int)value; player.Strength = (int)value; break;
                case "def" or "defence" or "defense": oldValue = player.Defence.ToString(); player.BaseDefence = (int)value; player.Defence = (int)value; break;
                case "sta" or "stamina": oldValue = player.Stamina.ToString(); player.BaseStamina = (int)value; player.Stamina = (int)value; break;
                case "agi" or "agility": oldValue = player.Agility.ToString(); player.BaseAgility = (int)value; player.Agility = (int)value; break;
                case "cha" or "charisma": oldValue = player.Charisma.ToString(); player.BaseCharisma = (int)value; player.Charisma = (int)value; break;
                case "dex" or "dexterity": oldValue = player.Dexterity.ToString(); player.BaseDexterity = (int)value; player.Dexterity = (int)value; break;
                case "wis" or "wisdom": oldValue = player.Wisdom.ToString(); player.BaseWisdom = (int)value; player.Wisdom = (int)value; break;
                case "int" or "intelligence": oldValue = player.Intelligence.ToString(); player.BaseIntelligence = (int)value; player.Intelligence = (int)value; break;
                case "con" or "constitution": oldValue = player.Constitution.ToString(); player.BaseConstitution = (int)value; player.Constitution = (int)value; break;
                case "maxhp": oldValue = player.MaxHP.ToString(); player.BaseMaxHP = (int)value; player.MaxHP = (int)value; break;
                case "maxmana": oldValue = player.MaxMana.ToString(); player.BaseMaxMana = (int)value; player.MaxMana = (int)value; break;
                default:
                    terminal.SetColor("gray");
                    terminal.WriteLine($"  Unknown field: '{field}'");
                    terminal.WriteLine("  Fields: level, gold, hp, mana, maxhp, maxmana, xp, str, def, sta, agi, cha, dex, wis, int, con");
                    return true;
            }
            // Recompute derived fields so the change is visible and persists.
            try { player.RecalculateStats(); } catch { /* best effort */ }
        }
        else if (offlineSaveData != null)
        {
            // Modify offline PlayerData and save back to DB
            var pd = offlineSaveData.Player;
            if (!ApplyOfflineSet(pd, field, value, out oldValue))
            {
                terminal.SetColor("gray");
                terminal.WriteLine($"  Unknown field: '{field}'");
                terminal.WriteLine("  Fields: level, gold, hp, mana, xp, str, def, sta, agi, cha, dex, wis, int, con");
                return true;
            }

            var backend = GetSqlBackend();
            if (backend != null)
                await backend.WriteGameData(targetName, offlineSaveData);
        }

        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  Set {targetName}'s {field} to {value} (was {oldValue}).{(isOnline ? "" : " [Offline - saved to DB]")}");

        if (isOnline && session != null)
            session.EnqueueMessage($"\u001b[1;33m  Your {field} has been set to {value} by a divine power.\u001b[0m");

        LogAction(username, "set", targetName, $"{field}: {oldValue} -> {value}");
        WizNet.ActionNotify(username, $"set {targetName}'s {field} to {value}");
        return true;
    }

    private static bool HandleSlay(string username, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /slay <player>");
            return true;
        }

        var targetName = args.Trim();
        var session = FindSession(targetName);
        var player = session?.Context?.Engine?.CurrentPlayer;
        if (player == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
            return true;
        }

        // Can't slay higher-level wizards
        if (session!.WizardLevel >= FindSession(username)?.WizardLevel)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine($"  You cannot slay a wizard of equal or higher rank.");
            return true;
        }
        player.HP = 0;

        var slainName = !string.IsNullOrEmpty(player.Name2) ? player.Name2
            : !string.IsNullOrEmpty(player.Name1) ? player.Name1
            : session.Username;

        session.EnqueueMessage($"\u001b[1;31m  The hand of a god reaches down and smites you!\u001b[0m");
        terminal.SetColor("bright_red");
        terminal.WriteLine($"  You raise your hand and smite {slainName}. They fall lifeless.");

        var loc = RoomRegistry.Instance?.GetPlayerLocation(session.Username);
        if (loc.HasValue)
        {
            RoomRegistry.Instance!.BroadcastToRoom(loc.Value,
                $"\u001b[1;31m  A bolt of divine lightning strikes {slainName}! They fall lifeless.\u001b[0m",
                excludeUsername: session.Username);
        }

        LogAction(username, "slay", session.Username, "Slain by wizard");
        WizNet.ActionNotify(username, $"slayed {session.Username}");
        return true;
    }

    private static async Task<bool> HandleFreeze(string username, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /freeze <player>");
            return true;
        }

        var targetName = args.Trim();
        var backend = GetSqlBackend();
        if (backend == null) return true;

        await backend.SetFrozen(targetName, true, username);

        // Update online session if present
        var session = FindSession(targetName);
        if (session != null)
        {
            session.IsFrozen = true;
            session.EnqueueMessage($"\u001b[1;36m  You have been frozen solid by a divine power! You cannot move or act.\u001b[0m");
        }

        terminal.SetColor("bright_cyan");
        terminal.WriteLine($"  {targetName} has been frozen.{(session == null ? " [Offline - saved to DB]" : "")}");
        LogAction(username, "freeze", targetName, null);
        WizNet.ActionNotify(username, $"froze {targetName}");
        return true;
    }

    private static async Task<bool> HandleThaw(string username, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /thaw <player>");
            return true;
        }

        var targetName = args.Trim();
        var backend = GetSqlBackend();
        if (backend == null) return true;

        await backend.SetFrozen(targetName, false);

        var session = FindSession(targetName);
        if (session != null)
        {
            session.IsFrozen = false;
            session.EnqueueMessage($"\u001b[1;32m  The ice around you shatters! You can move again.\u001b[0m");
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {targetName} has been thawed.");
        LogAction(username, "thaw", targetName, null);
        WizNet.ActionNotify(username, $"thawed {targetName}");
        return true;
    }

    /// <summary>
    /// v0.60.0 beta: /pardon <player> -- immediately release a player or NPC
    /// from prison. Sets DaysInPrison=0 on the live Character if online and
    /// on the player_data via SqlSaveBackend.ImprisonPlayer(username, 0)
    /// regardless of online status. Also clears the same field on any NPC
    /// matching the name (useful when the king imprisoned someone the sysop
    /// wants to free). The pardoned player gets a divine notification on
    /// their next location loop and is released from the Prison location
    /// the next time they try to interact with it (PrisonLocation already
    /// checks DaysInPrison<=0 at every entry).
    /// </summary>
    /// <summary>
    /// /anoint -- restore every online player's resurrection counter to the configured
    /// maximum. Broadcasts a short cinematic naming the calling wizard, then walks the
    /// active-session list and writes Resurrections = MaxResurrections directly on the
    /// in-memory Character object for each player (DB writes would race with the player's
    /// next autosave; mutating live state means the autosave persists the new value). Also
    /// zeroes ResurrectionsUsed and TempleResurrectionsUsed so the temple's per-life cap
    /// resets too. Per-recipient personal line goes out via EnqueueMessage like /heal.
    /// </summary>
    private static async Task<bool> HandleAnoint(string callerUsername, TerminalEmulator terminal)
    {
        var server = UsurperRemake.Server.MudServer.Instance;
        if (server == null)
        {
            terminal.SetColor("red");
            terminal.WriteLine("  /anoint unavailable: MUD server instance not found.");
            return true;
        }

        // Pretty-up the caller's name for the narration. Display name capitalizes the
        // first letter; fall back to raw username if the live session lookup misses.
        string callerName = callerUsername;
        if (server.ActiveSessions.TryGetValue(callerUsername.ToLowerInvariant(), out var callerSession))
        {
            var cp = callerSession.Context?.Engine?.CurrentPlayer;
            if (!string.IsNullOrEmpty(cp?.DisplayName))
                callerName = cp.DisplayName;
        }
        if (callerName.Length > 0)
            callerName = char.ToUpper(callerName[0]) + callerName.Substring(1);

        DebugLogger.Instance.LogInfo("ANOINT",
            $"Wizard '{callerUsername}' invoked /anoint -- refilling resurrections for all online players.");

        // ── Act 1: a hush settles ───────────────────────────────────────
        string[] act1 =
        {
            "",
            "  [1;37m*  *  *[0m",
            "  [37mA hush spreads through the realm.[0m",
            "  [37mEvery torch in every tavern dims, then steadies.[0m",
            "",
        };
        foreach (var line in act1) { server.BroadcastToAll(line); }
        await Task.Delay(2500);

        // ── Act 2: the wizard walks the threshold ───────────────────────
        string[] act2 =
        {
            $"  [1;33m{callerName} walks the threshold between worlds,[0m",
            "  [33mhands outstretched, gathering threads of unspent dawn.[0m",
            "  [33mGrace, freely given, is the rarest currency a mortal will ever spend.[0m",
            "",
        };
        foreach (var line in act2) { server.BroadcastToAll(line); await Task.Delay(1200); }
        await Task.Delay(1500);

        // ── Act 3: refill state + per-recipient flavor ──────────────────
        int blessed = 0;
        var sessions = server.ActiveSessions.Values.ToList();
        foreach (var session in sessions)
        {
            var player = session.Context?.Engine?.CurrentPlayer;
            if (player == null) continue;

            int max = Math.Max(1, player.MaxResurrections);
            player.Resurrections = max;
            player.ResurrectionsUsed = 0;
            player.TempleResurrectionsUsed = 0;
            blessed++;

            // Per-recipient personal note. Sent privately so it lands amid their
            // own scroll buffer right after the broadcast lines above.
            try
            {
                session.EnqueueMessage("[1;37m  A warmth that is not heat settles into your chest.[0m");
                session.EnqueueMessage($"[1;33m  Your second chances have been restored ({max} of {max}).[0m");
                session.EnqueueMessage("[33m  Your debts to death are forgiven. Spend the next ones wisely.[0m");
            }
            catch { /* recipient may have just disconnected */ }
        }

        await Task.Delay(1500);

        // ── Act 4: closing line to the realm ────────────────────────────
        string[] act4 =
        {
            "",
            "  [37mThe light fades, but does not leave.[0m",
            "  [1;37m*  *  *[0m",
            "",
        };
        foreach (var line in act4) { server.BroadcastToAll(line); }

        // ── Caller summary ──────────────────────────────────────────────
        terminal.SetColor("bright_green");
        terminal.WriteLine($"  /anoint complete: {blessed} player(s) had their resurrection counters restored.");
        terminal.SetColor("dark_gray");
        terminal.WriteLine("  Persistence is automatic -- each player's next autosave writes the new counter.");

        LogAction(callerUsername, "anoint", "all", $"Refilled resurrections for {blessed} online players");

        return true;
    }

    private static async Task<bool> HandlePardon(string username, string args, TerminalEmulator terminal)
    {
        var targetName = args?.Trim();
        if (string.IsNullOrWhiteSpace(targetName))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /pardon <player>");
            terminal.WriteLine("  Releases a player or NPC from prison instantly.");
            return true;
        }

        bool didSomething = false;

        // ── Online player ──────────────────────────────────────────────
        var session = FindSession(targetName);
        var player = session?.Context?.Engine?.CurrentPlayer;
        if (player != null && player.DaysInPrison > 0)
        {
            player.DaysInPrison = 0;
            didSomething = true;
            session?.EnqueueMessage("[1;33m  By divine decree, your sentence is commuted. The cell door swings open.[0m");
        }

        // ── DB row (online or offline) ─────────────────────────────────
        var sql = GetSqlBackend();
        if (sql != null)
        {
            try
            {
                await sql.ImprisonPlayer(targetName, 0);
                didSomething = true;
            }
            catch (Exception ex)
            {
                DebugLogger.Instance.LogError("WIZARD", $"/pardon DB write failed for '{targetName}': {ex.Message}");
            }
        }

        // ── NPC entry (kings imprison NPCs too) ────────────────────────
        var npcSpawn = UsurperRemake.Systems.NPCSpawnSystem.Instance;
        if (npcSpawn != null)
        {
            foreach (var npc in npcSpawn.ActiveNPCs)
            {
                bool nameMatch =
                    string.Equals(npc.Name1, targetName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(npc.Name2, targetName, StringComparison.OrdinalIgnoreCase);
                if (nameMatch && npc.DaysInPrison > 0)
                {
                    npc.DaysInPrison = 0;
                    await CastleLocation.StrikePrisonerAsync(npc.Name2);
                    didSomething = true;
                }
            }
        }

        if (!didSomething)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  '{targetName}' is not in prison (or no record found).");
            return true;
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {targetName} has been pardoned. Sentence cleared.");
        LogAction(username, "pardon", targetName, null);
        WizNet.ActionNotify(username, $"pardoned {targetName}");
        return true;
    }

    private static async Task<bool> HandleMute(string username, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /mute <player>");
            return true;
        }

        var targetName = args.Trim();
        var backend = GetSqlBackend();
        if (backend == null) return true;

        await backend.SetMuted(targetName, true, username);

        var session = FindSession(targetName);
        if (session != null)
        {
            session.IsMuted = true;
            session.EnqueueMessage($"\u001b[1;31m  You have been silenced by the gods. You cannot speak.\u001b[0m");
        }

        terminal.SetColor("bright_red");
        terminal.WriteLine($"  {targetName} has been muted.{(session == null ? " [Offline - saved to DB]" : "")}");
        LogAction(username, "mute", targetName, null);
        WizNet.ActionNotify(username, $"muted {targetName}");
        return true;
    }

    private static async Task<bool> HandleUnmute(string username, string args, TerminalEmulator terminal)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /unmute <player>");
            return true;
        }

        var targetName = args.Trim();
        var backend = GetSqlBackend();
        if (backend == null) return true;

        await backend.SetMuted(targetName, false);

        var session = FindSession(targetName);
        if (session != null)
        {
            session.IsMuted = false;
            session.EnqueueMessage($"\u001b[1;32m  Your voice has been restored. You can speak again.\u001b[0m");
        }

        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {targetName} has been unmuted.");
        LogAction(username, "unmute", targetName, null);
        WizNet.ActionNotify(username, $"unmuted {targetName}");
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════
    // Archwizard+ Commands (Level 4)
    // ═══════════════════════════════════════════════════════════════════

    private static async Task<bool> HandleBan(string username, string args, TerminalEmulator terminal)
    {
        // v0.60.0 beta: greedy multi-word resolver replaces first-word parser.
        var (targetName, reason) = ResolveTargetAndRest(args, "Banned by wizard");

        if (string.IsNullOrWhiteSpace(targetName))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /ban <player> [reason]");
            return true;
        }

        var backend = GetSqlBackend();
        if (backend == null) return true;

        await backend.BanPlayer(targetName, reason);

        // Kick if online
        var session = FindSession(targetName);
        if (session != null)
        {
            await MudServer.Instance!.KickPlayer(targetName, $"Banned: {reason}");
        }

        terminal.SetColor("bright_red");
        terminal.WriteLine($"  {targetName} has been BANNED: {reason}");
        LogAction(username, "ban", targetName, reason);
        WizNet.ActionNotify(username, $"BANNED {targetName}: {reason}");
        return true;
    }

    private static async Task<bool> HandleUnban(string username, string args, TerminalEmulator terminal)
    {
        var targetName = args.Trim();
        if (string.IsNullOrWhiteSpace(targetName))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /unban <player>");
            return true;
        }

        var backend = GetSqlBackend();
        if (backend == null) return true;

        await backend.UnbanPlayer(targetName);

        terminal.SetColor("bright_green");
        terminal.WriteLine($"  {targetName} has been unbanned.");
        LogAction(username, "unban", targetName, null);
        WizNet.ActionNotify(username, $"unbanned {targetName}");
        return true;
    }

    private static async Task<bool> HandleKick(string username, string args, TerminalEmulator terminal)
    {
        // v0.60.0 beta: greedy longest-prefix matching for multi-word account
        // names. Earlier the parser took the first space-delimited token as
        // the target which broke on accounts like "xian maximillion". Now we
        // try progressively shorter prefixes against the live session list,
        // longest first. The remainder becomes the reason. Same shape as the
        // v0.57.21 /tell fix.
        var (targetName, reason) = ResolveKickTargetAndReason(args);

        if (string.IsNullOrWhiteSpace(targetName))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /kick <player> [reason]");
            return true;
        }

        var server = MudServer.Instance;
        if (server != null && await server.KickPlayer(targetName, reason))
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  Kicked {targetName}: {reason}");
            LogAction(username, "kick", targetName, reason);
            WizNet.ActionNotify(username, $"kicked {targetName}: {reason}");
        }
        else
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Player '{targetName}' not found online.");
        }
        return true;
    }

    private static bool HandleBroadcast(string username, string message, TerminalEmulator terminal)
    {
        var server = MudServer.Instance;
        if (server == null) return true;

        if (string.IsNullOrWhiteSpace(message))
        {
            // Clear the persistent broadcast
            if (MudServer.ActiveBroadcast == null)
            {
                terminal.SetColor("gray");
                terminal.WriteLine("  No active broadcast to clear.");
                return true;
            }
            MudServer.ActiveBroadcast = null;
            server.BroadcastToAll($"\u001b[1;31m  *** SYSTEM MESSAGE: Broadcast cleared ***\u001b[0m");
            terminal.SetColor("bright_green");
            terminal.WriteLine("  Broadcast cleared.");
            LogAction(username, "broadcast", null, "Cleared");
        }
        else
        {
            MudServer.ActiveBroadcast = message;
            server.BroadcastToAll($"\u001b[1;31m  *** SYSTEM MESSAGE: {message} ***\u001b[0m");
            terminal.SetColor("bright_green");
            terminal.WriteLine("  Broadcast set.");
            LogAction(username, "broadcast", null, message);
        }
        return true;
    }

    private static async Task<bool> HandlePromote(string username, WizardLevel myLevel, string args, TerminalEmulator terminal)
    {
        // v0.60.0 beta: greedy multi-word resolver. /promote <player> <level>
        var (targetName, levelStr) = ResolveTargetAndRest(args, "");
        if (string.IsNullOrWhiteSpace(targetName) || string.IsNullOrWhiteSpace(levelStr))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /promote <player> <level>");
            terminal.WriteLine("  Levels: builder, immortal, wizard, archwizard, god");
            return true;
        }

        if (!Enum.TryParse<WizardLevel>(levelStr, ignoreCase: true, out var targetLevel))
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  Unknown wizard level: '{levelStr}'");
            terminal.WriteLine("  Levels: builder, immortal, wizard, archwizard, god");
            return true;
        }

        // Can't promote to your own level or above
        if (targetLevel >= myLevel)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("  You can only promote to a level below your own.");
            return true;
        }

        // Can't promote to Implementor
        if (targetLevel >= WizardLevel.Implementor)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("  No one can be promoted to Implementor. That title is eternal.");
            return true;
        }

        var backend = GetSqlBackend();
        if (backend == null) return true;

        // Check target exists
        var currentLevel = await backend.GetWizardLevel(targetName);

        await backend.SetWizardLevel(targetName, targetLevel);

        // Update online session
        var session = FindSession(targetName);
        if (session != null)
        {
            session.WizardLevel = targetLevel;
            if (session.Context != null)
                session.Context.WizardLevel = targetLevel;
            session.EnqueueMessage($"\u001b[1;33m  You have been promoted to {WizardConstants.GetTitle(targetLevel)} by {username}!\u001b[0m");
        }

        terminal.SetColor("bright_yellow");
        terminal.WriteLine($"  {targetName} promoted from {WizardConstants.GetTitle(currentLevel)} to {WizardConstants.GetTitle(targetLevel)}.");
        LogAction(username, "promote", targetName, $"{WizardConstants.GetTitle(currentLevel)} -> {WizardConstants.GetTitle(targetLevel)}");
        WizNet.ActionNotify(username, $"promoted {targetName} to {WizardConstants.GetTitle(targetLevel)}");
        return true;
    }

    private static async Task<bool> HandleDemote(string username, WizardLevel myLevel, string args, TerminalEmulator terminal)
    {
        var targetName = args.Trim();
        if (string.IsNullOrWhiteSpace(targetName))
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /demote <player>");
            return true;
        }

        var backend = GetSqlBackend();
        if (backend == null) return true;

        var currentLevel = await backend.GetWizardLevel(targetName);

        // Can't demote Implementor
        if (currentLevel >= WizardLevel.Implementor)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("  The Implementor cannot be demoted. That power is eternal.");
            return true;
        }

        // Can't demote someone at or above your level
        if (currentLevel >= myLevel)
        {
            terminal.SetColor("bright_red");
            terminal.WriteLine("  You cannot demote a wizard of equal or higher rank.");
            return true;
        }

        if (currentLevel <= WizardLevel.Mortal)
        {
            terminal.SetColor("gray");
            terminal.WriteLine($"  {targetName} is already a mortal.");
            return true;
        }

        var newLevel = (WizardLevel)((int)currentLevel - 1);
        await backend.SetWizardLevel(targetName, newLevel);

        var session = FindSession(targetName);
        if (session != null)
        {
            session.WizardLevel = newLevel;
            if (session.Context != null)
                session.Context.WizardLevel = newLevel;
            session.EnqueueMessage($"\u001b[1;31m  You have been demoted to {WizardConstants.GetTitle(newLevel)} by {username}.\u001b[0m");
        }

        terminal.SetColor("bright_red");
        terminal.WriteLine($"  {targetName} demoted from {WizardConstants.GetTitle(currentLevel)} to {WizardConstants.GetTitle(newLevel)}.");
        LogAction(username, "demote", targetName, $"{WizardConstants.GetTitle(currentLevel)} -> {WizardConstants.GetTitle(newLevel)}");
        WizNet.ActionNotify(username, $"demoted {targetName} to {WizardConstants.GetTitle(newLevel)}");
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════
    // God+ Commands (Level 5)
    // ═══════════════════════════════════════════════════════════════════

    private static async Task<bool> HandleShutdown(string username, string args, TerminalEmulator terminal)
    {
        var spaceIndex = args.IndexOf(' ');
        var secondsStr = spaceIndex > 0 ? args.Substring(0, spaceIndex).Trim() : args.Trim();
        var reason = spaceIndex > 0 ? args.Substring(spaceIndex + 1).Trim() : null;

        if (!int.TryParse(secondsStr, out int seconds) || seconds < 1 || seconds > 3600)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Usage: /shutdown <seconds> [reason]  (1-3600 seconds)");
            return true;
        }

        var server = MudServer.Instance;
        if (server != null)
        {
            terminal.SetColor("bright_yellow");
            terminal.WriteLine($"  Initiating server shutdown in {seconds} seconds...");
            LogAction(username, "shutdown", null, $"{seconds}s: {reason ?? "No reason"}");
            WizNet.ActionNotify(username, $"initiated server shutdown in {seconds} seconds");
            _ = server.InitiateShutdown(seconds, reason);
        }
        return true;
    }

    private static async Task<bool> HandleAdmin(string username, TerminalEmulator terminal)
    {
        // Launch the OnlineAdminConsole inline
        var backend = GetSqlBackend();
        if (backend == null)
        {
            terminal.SetColor("gray");
            terminal.WriteLine("  Admin console not available (no SQL backend).");
            return true;
        }

        var adminConsole = new OnlineAdminConsole(terminal, backend);
        await adminConsole.Run();
        LogAction(username, "admin", null, "Opened admin console");
        return true;
    }

    private static async Task<bool> HandleWizLog(TerminalEmulator terminal)
    {
        var backend = GetSqlBackend();
        if (backend == null) return true;

        var entries = await backend.GetRecentWizardLog(30);

        bool sr = GameConfig.ScreenReaderMode;
        if (sr)
        {
            terminal.SetColor("bright_white");
            terminal.WriteLine(Loc.Get("wizard.audit_title"));
        }
        else
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╔══════════════════════════════════════════════════════════════════════════════╗");
            terminal.SetColor("bright_white");
            terminal.WriteLine("║                         Wizard Audit Log                                   ║");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╠══════════════════════════════════════════════════════════════════════════════╣");
        }

        if (entries.Count == 0)
        {
            terminal.SetColor("gray");
            terminal.WriteLine(sr ? "  No wizard actions logged yet." : "║  No wizard actions logged yet.                                             ║");
        }
        else
        {
            foreach (var entry in entries)
            {
                var target = entry.Target != null ? $" -> {entry.Target}" : "";
                var details = entry.Details != null ? $" ({entry.Details})" : "";
                terminal.SetColor("white");
                var line = $"  {entry.CreatedAt} {entry.WizardName}: {entry.Action}{target}{details}";
                if (!sr && line.Length > 78) line = line.Substring(0, 75) + "...";
                terminal.WriteLine(sr ? line : $"║{TextWidth.PadRight(line, 78)}║");
            }
        }

        if (!sr)
        {
            terminal.SetColor("bright_cyan");
            terminal.WriteLine("╚══════════════════════════════════════════════════════════════════════════════╝");
        }
        return true;
    }

    // ═══════════════════════════════════════════════════════════════════
    // Audit Logging Helper
    // ═══════════════════════════════════════════════════════════════════

    private static void LogAction(string wizardName, string action, string? target, string? details)
    {
        var backend = GetSqlBackend();
        backend?.LogWizardAction(wizardName, action, target, details);
    }
}
