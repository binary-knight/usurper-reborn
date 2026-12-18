using UsurperRemake.UI;
using UsurperRemake.Utils;
using UsurperRemake.Systems;
using UsurperRemake.BBS;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace UsurperRemake.Systems
{
    /// <summary>
    /// Standalone SysOp Administration Console - runs from main menu before any save is loaded.
    /// This allows SysOps to manage the game, check for updates, and reset data without
    /// affecting any player state.
    /// </summary>
    public class SysOpConsoleManager
    {
        private readonly TerminalEmulator terminal;
        private Task? _updateCheckTask;
        private bool _updateCheckComplete = false;
        private bool _updateAvailable = false;
        private string _latestVersion = "";
        private bool _isOnlineMode;
        private OnlineAdminConsole? _onlineAdmin;

        public SysOpConsoleManager(TerminalEmulator term)
        {
            terminal = term;
        }

        private OnlineAdminConsole? GetOnlineAdmin()
        {
            if (_onlineAdmin != null) return _onlineAdmin;
            var sqlBackend = SaveSystem.Instance.Backend as SqlSaveBackend;
            if (sqlBackend == null) return null;
            _onlineAdmin = new OnlineAdminConsole(terminal, sqlBackend);
            return _onlineAdmin;
        }

        public async Task Run()
        {
            // 1.3.20: a BBS door's SysOp Console is for the BBS's sysops only (drop file security level, --sysop-level)
            if (!DoorMode.IsInDoorMode || !DoorMode.IsSysOp)
            {
                terminal.SetColor("red");
                terminal.WriteLine("ACCESS DENIED: SysOp privileges required.");
                await terminal.PressAnyKey();
                return;
            }

            _isOnlineMode = DoorMode.IsOnlineMode;

            // Start background update check
            StartBackgroundUpdateCheck();

            bool done = false;
            while (!done)
            {
                if (_isOnlineMode)
                {
                    DisplayOnlineConsole();

                    terminal.SetColor("gray");
                    terminal.Write(Loc.Get("ui.choice"));
                    var choice = await terminal.GetInputAsync("");
                    done = await ProcessOnlineChoice(choice);
                }
                else
                {
                    DisplayConsole();

                    terminal.SetColor("gray");
                    terminal.Write(Loc.Get("ui.choice"));
                    var choice = await terminal.GetInputAsync("");
                    done = await ProcessLocalChoice(choice);
                }
            }
        }

        private async Task<bool> ProcessLocalChoice(string choice)
        {
            switch (choice.ToUpper())
            {
                case "1":
                    await ViewAllPlayers();
                    break;
                case "2":
                    await DeletePlayer();
                    break;
                case "3":
                    await ResetGame();
                    break;
                case "4":
                    await ViewEditConfig();
                    break;
                case "5":
                    await SetMOTD();
                    break;
                case "6":
                    await ViewGameStatistics();
                    break;
                case "7":
                    await ViewDebugLog();
                    break;
                case "8":
                    await ViewActiveNPCs();
                    break;
                case "9":
                    await CheckForUpdates();
                    break;
                case "P":
                    await PardonPlayer();
                    break;
                case "I":
                    await SetIdleTimeout();
                    break;
                case "T":
                    await SetDefaultColorTheme();
                    break;
                case "O":
                    await ToggleOnlinePlay();
                    break;
                case "S":
                    await SetOnlineServer();
                    break;
                case "R":
                    await ShowRecoveryMenu();
                    break;
                case "Q":
                    return true;
            }
            return false;
        }

        private async Task<bool> ProcessOnlineChoice(string choice)
        {
            var admin = GetOnlineAdmin();
            if (admin == null)
            {
                terminal.SetColor("red");
                terminal.WriteLine("Error: SQL backend not available for online mode.");
                await terminal.PressAnyKey();
                return false;
            }

            var sqlBackend = SaveSystem.Instance.Backend as SqlSaveBackend;
            if (sqlBackend == null) return false;

            switch (choice.ToUpper())
            {
                case "1":
                    await ListAndEditPlayers(admin);
                    break;
                case "2":
                    await BanPlayerOnline(sqlBackend);
                    break;
                case "3":
                    await UnbanPlayerOnline(sqlBackend);
                    break;
                case "4":
                    await DeletePlayerOnline(sqlBackend);
                    break;
                case "P":
                    await PardonPlayerOnline(sqlBackend);
                    break;
                case "5":
                    await admin.EditDifficultySettings();
                    break;
                case "6":
                    await admin.SetMOTD();
                    break;
                case "7":
                    await admin.ViewOnlinePlayers();
                    break;
                case "8":
                    await ViewGameStatistics();
                    break;
                case "D":
                    await ViewDebugLog();
                    break;
                case "N":
                    await ViewActiveNPCs();
                    break;
                case "K":
                    await KickOnlinePlayer(sqlBackend);
                    break;
                case "V":
                    await ViewRecentNews(sqlBackend);
                    break;
                case "C":
                    await admin.ClearNews();
                    break;
                case "B":
                    await admin.BroadcastMessage();
                    break;
                case "U":
                    await CheckForUpdates();
                    break;
                case "W":
                    await admin.FullGameReset();
                    break;
                case "E":
                    await ToggleTelemetryPrompt(sqlBackend);
                    break;
                case "I":
                    await SetIdleTimeout();
                    break;
                case "T":
                    await SetDefaultColorTheme();
                    break;
                case "O":
                    await ToggleOnlinePlay();
                    break;
                case "S":
                    await SetOnlineServer();
                    break;
                case "R":
                    await ShowRecoveryMenu();
                    break;
                case "Q":
                    return true;
            }
            return false;
        }

        private void StartBackgroundUpdateCheck()
        {
            if (_updateCheckTask != null || VersionChecker.Instance.IsSteamBuild)
                return;

            _updateCheckComplete = false;
            _updateAvailable = false;
            _latestVersion = "";

            _updateCheckTask = Task.Run(async () =>
            {
                try
                {
                    await VersionChecker.Instance.CheckForUpdatesAsync();
                    if (!VersionChecker.Instance.CheckFailed)
                    {
                        _updateAvailable = VersionChecker.Instance.NewVersionAvailable;
                        _latestVersion = VersionChecker.Instance.LatestVersion;
                    }
                }
                catch
                {
                    // Silently ignore errors
                }
                finally
                {
                    _updateCheckComplete = true;
                }
            });
        }

        private void DisplayConsole()
        {
            terminal.ClearScreen();
            ShowSysOpHeader("SysOp Console");
            terminal.SetColor("yellow");
            if (DoorMode.SessionInfo != null)
                terminal.WriteLine($" {DoorMode.SessionInfo.UserName} (Lv {DoorMode.SessionInfo.SecurityLevel})  BBS: {DoorMode.SessionInfo.BBSName}");
            if (_updateCheckComplete && _updateAvailable)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(GameConfig.ScreenReaderMode
                    ? $" UPDATE: v{_latestVersion} available (current: {GameConfig.Version})"
                    : $" ★ UPDATE: v{_latestVersion} available (current: {GameConfig.Version})");
            }
            terminal.WriteLine("");

            terminal.SetColor("bright_cyan");
            terminal.WriteLine(" Players:");
            SysOpMenuRow(("1", "ViewAll"), ("2", "Delete"), ("3", "Reset"), ("P", "Pardon"));
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(" Settings:");
            SysOpMenuRow(("4", "Difficulty"), ("5", "MOTD"), ("I", $"Idle:{DoorMode.IdleTimeoutMinutes}m"), ("T", "Theme"));
            terminal.Write(" ");
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor("bright_yellow"); terminal.Write("O");
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor(GameConfig.DisableOnlinePlay ? "red" : "bright_green");
            terminal.Write(GameConfig.DisableOnlinePlay ? "Online:OFF " : "Online:ON ");
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor("bright_yellow"); terminal.Write("S");
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("white"); terminal.WriteLine($"Server:{GameConfig.OnlineServerAddress}:{GameConfig.OnlineServerPort}");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(" Monitoring:");
            SysOpMenuRow(("6", "Stats"), ("7", "DebugLog"), ("8", "NPCs"));
            if (_updateCheckComplete && _updateAvailable)
            {
                terminal.SetColor("bright_green");
                terminal.Write(" ");
                terminal.SetColor("darkgray"); terminal.Write("[");
                terminal.SetColor("bright_green"); terminal.Write("9");
                terminal.SetColor("darkgray"); terminal.Write("]");
                terminal.SetColor("bright_green"); terminal.Write("Updates★ ");
            }
            else
            {
                SysOpMenuRow(("9", "Updates"));
            }
            SysOpMenuRow(("R", "Recovery"));
            terminal.SetColor("white");
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor("bright_yellow"); terminal.Write("Q");
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("white"); terminal.WriteLine("Quit");
            terminal.WriteLine("");
        }

        private void DisplayOnlineConsole()
        {
            terminal.ClearScreen();
            ShowSysOpHeader("SysOp Console (Online)");
            terminal.SetColor("yellow");
            if (DoorMode.SessionInfo != null)
                terminal.WriteLine($" {DoorMode.SessionInfo.UserName} (Lv {DoorMode.SessionInfo.SecurityLevel})  BBS: {DoorMode.SessionInfo.BBSName}");
            if (_updateCheckComplete && _updateAvailable)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(GameConfig.ScreenReaderMode
                    ? $" UPDATE: v{_latestVersion} available (current: {GameConfig.Version})"
                    : $" ★ UPDATE: v{_latestVersion} available (current: {GameConfig.Version})");
            }
            terminal.WriteLine("");

            terminal.SetColor("bright_cyan");
            terminal.WriteLine(" Players:");
            SysOpMenuRow(("1", "List/Edit"), ("2", "Ban"), ("3", "Unban"), ("4", "Delete"), ("P", "Pardon"));
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(" Settings:");
            SysOpMenuRow(("5", "Difficulty"), ("6", "MOTD"), ("I", $"Idle:{DoorMode.IdleTimeoutMinutes}m"), ("T", "Theme"),
                ("E", GameConfig.TelemetryPromptEnabled ? "Telemetry:ON" : "Telemetry:OFF")); // 1.2.7
            terminal.Write(" ");
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor("bright_yellow"); terminal.Write("O");
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor(GameConfig.DisableOnlinePlay ? "red" : "bright_green");
            terminal.Write(GameConfig.DisableOnlinePlay ? "Online:OFF " : "Online:ON ");
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor("bright_yellow"); terminal.Write("S");
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("white"); terminal.WriteLine($"Server:{GameConfig.OnlineServerAddress}:{GameConfig.OnlineServerPort}");
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(" Monitoring:");
            SysOpMenuRow(("7", "Online"), ("8", "Stats"), ("K", "Kick"), ("D", "DebugLog"), ("N", "NPCs"));
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(" World:");
            SysOpMenuRow(("V", "News"), ("C", "ClearNews"), ("B", "Broadcast"), ("R", "Recovery"));
            if (_updateCheckComplete && _updateAvailable)
            {
                terminal.Write(" ");
                terminal.SetColor("darkgray"); terminal.Write("[");
                terminal.SetColor("bright_green"); terminal.Write("U");
                terminal.SetColor("darkgray"); terminal.Write("]");
                terminal.SetColor("bright_green"); terminal.Write("Updates★ ");
            }
            else
            {
                terminal.Write(" ");
                terminal.SetColor("darkgray"); terminal.Write("[");
                terminal.SetColor("bright_yellow"); terminal.Write("U");
                terminal.SetColor("darkgray"); terminal.Write("]");
                terminal.SetColor("white"); terminal.Write("Updates ");
            }
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor("red"); terminal.Write("W");
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("red"); terminal.Write("Wipe ");
            terminal.SetColor("darkgray"); terminal.Write("[");
            terminal.SetColor("bright_yellow"); terminal.Write("Q");
            terminal.SetColor("darkgray"); terminal.Write("]");
            terminal.SetColor("white"); terminal.WriteLine("Quit");
            terminal.WriteLine("");
        }

        private void ShowSysOpHeader(string title)
        {
            if (GameConfig.ScreenReaderMode)
            {
                terminal.SetColor("bright_white");
                terminal.WriteLine(title);
            }
            else
            {
                terminal.SetColor("bright_red");
                int padLen = Math.Max(0, (76 - TextWidth.Width(title)) / 2);
                string padL = new string('═', padLen);
                string padR = new string('═', 76 - TextWidth.Width(title) - padLen);
                terminal.Write("╔" + padL + " ");
                terminal.SetColor("bright_white");
                terminal.Write(title);
                terminal.SetColor("bright_red");
                terminal.WriteLine(" " + padR + "╗");
            }
        }

        private void SysOpMenuRow(params (string key, string label)[] items)
        {
            terminal.Write(" ");
            if (GameConfig.ScreenReaderMode)
            {
                foreach (var (key, label) in items)
                {
                    terminal.SetColor("white");
                    terminal.Write($"{key}.{label} ");
                }
            }
            else
            {
                foreach (var (key, label) in items)
                {
                    terminal.SetColor("darkgray"); terminal.Write("[");
                    terminal.SetColor("bright_yellow"); terminal.Write(key);
                    terminal.SetColor("darkgray"); terminal.Write("]");
                    terminal.SetColor("white"); terminal.Write(label + " ");
                }
            }
            terminal.WriteLine("");
        }

        #region Player Management

        private static readonly string[] ClassNames = {
            "Alchemist", "Assassin", "Barbarian", "Bard", "Cleric",
            "Jester", "Magician", "Paladin", "Ranger", "Sage", "Warrior",
            "Tidesworn", "Wavecaller", "Cyclebreaker", "Abysswarden", "Voidreaver",
            "Mystic Shaman"
        };

        private async Task ListAndEditPlayers(OnlineAdminConsole admin)
        {
            var sqlBackend = SaveSystem.Instance.Backend as SqlSaveBackend;
            if (sqlBackend == null) return;

            var players = await sqlBackend.GetAllPlayersDetailed();

            if (players.Count == 0)
            {
                terminal.ClearScreen();
                terminal.SetColor("yellow");
                terminal.WriteLine("No players found.");
                await terminal.PressAnyKey();
                return;
            }

            int pageSize = 15;
            int page = 0;
            int totalPages = (players.Count + pageSize - 1) / pageSize;

            while (true)
            {
                terminal.ClearScreen();
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(GameConfig.ScreenReaderMode
                    ? $" Players ({page + 1}/{totalPages}, {players.Count} total)"
                    : $" ═══ Players ({page + 1}/{totalPages}, {players.Count} total) ═══");
                terminal.SetColor("yellow");
                terminal.WriteLine($" {"#",-4}{"Name",-16}{"Lvl",4} {"Class",-11}{"Gold",10} {"Status",-8}");
                if (!GameConfig.ScreenReaderMode)
                {
                    terminal.SetColor("dark_gray");
                    terminal.WriteLine(" " + new string('─', 55));
                }

                var pageItems = players.Skip(page * pageSize).Take(pageSize).ToList();
                for (int i = 0; i < pageItems.Count; i++)
                {
                    var p = pageItems[i];
                    int num = page * pageSize + i + 1;
                    string status = p.IsBanned ? "BANNED" : p.IsOnline ? "ONLINE" : "Off";
                    string cls = p.ClassId >= 0 && p.ClassId < ClassNames.Length ? ClassNames[p.ClassId] : "Unknown";
                    string color = p.IsBanned ? "red" : p.IsOnline ? "bright_green" : "gray";

                    terminal.SetColor(color);
                    terminal.WriteLine($" {num,-4}{p.DisplayName,-16}{p.Level,4} {cls,-11}{p.Gold,10:N0} {status,-8}");
                }

                terminal.WriteLine("");
                terminal.SetColor("white");
                string nav = "#=Edit  ";
                if (totalPages > 1)
                {
                    if (page > 0) nav += "[P]rev  ";
                    if (page < totalPages - 1) nav += "[N]ext  ";
                }
                nav += "[Q]uit";
                terminal.WriteLine($" {nav}");

                terminal.SetColor("gray");
                var choice = await terminal.GetInputAsync(" Choice: ");
                switch (choice.ToUpper())
                {
                    case "N":
                        if (page < totalPages - 1) page++;
                        break;
                    case "P":
                        if (page > 0) page--;
                        break;
                    case "Q":
                    case "":
                        return;
                    default:
                        // Try to parse as a player number
                        if (int.TryParse(choice, out int playerNum) && playerNum >= 1 && playerNum <= players.Count)
                        {
                            var selected = players[playerNum - 1];
                            await admin.EditPlayer(selected.Username);
                            // Refresh list after edit
                            players = await sqlBackend.GetAllPlayersDetailed();
                            totalPages = (players.Count + pageSize - 1) / pageSize;
                            if (page >= totalPages) page = Math.Max(0, totalPages - 1);
                        }
                        break;
                }
            }
        }

        private async Task BanPlayerOnline(SqlSaveBackend sqlBackend)
        {
            var players = (await sqlBackend.GetAllPlayersDetailed())
                .Where(p => !p.IsBanned)
                .OrderBy(p => p.DisplayName)
                .ToList();

            if (players.Count == 0)
            {
                terminal.ClearScreen();
                terminal.SetColor("green");
                terminal.WriteLine("No players available to ban.");
                await terminal.PressAnyKey();
                return;
            }

            terminal.ClearScreen();
            terminal.SetColor("bright_red");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? " Ban Player" : " ═══ Ban Player ═══");
            terminal.SetColor("yellow");
            terminal.WriteLine($" {"#",-4}{"Name",-16}{"Lvl",4} {"Class",-11}{"Status",-8}");
            if (!GameConfig.ScreenReaderMode)
            {
                terminal.SetColor("dark_gray");
                terminal.WriteLine(" " + new string('─', 45));
            }

            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                string cls = p.ClassId >= 0 && p.ClassId < ClassNames.Length ? ClassNames[p.ClassId] : "Unknown";
                terminal.SetColor(p.IsOnline ? "bright_green" : "gray");
                terminal.WriteLine($" {i + 1,-4}{p.DisplayName,-16}{p.Level,4} {cls,-11}{(p.IsOnline ? "ONLINE" : "Off"),-8}");
            }

            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(" Enter # to ban, [Q]uit");
            terminal.SetColor("gray");
            var input = await terminal.GetInputAsync(" Choice: ");

            if (string.IsNullOrWhiteSpace(input) || input.ToUpper() == "Q") return;
            if (!int.TryParse(input, out int sel) || sel < 1 || sel > players.Count) return;

            var target = players[sel - 1];
            if (string.Equals(target.Username, DoorMode.OnlineUsername, StringComparison.OrdinalIgnoreCase))
            {
                terminal.SetColor("red");
                terminal.WriteLine(" You cannot ban yourself!");
                await terminal.PressAnyKey();
                return;
            }

            terminal.SetColor("white");
            var reason = await terminal.GetInputAsync(" Ban reason: ");
            if (string.IsNullOrWhiteSpace(reason)) reason = "No reason given";

            terminal.SetColor("bright_red");
            if (!await terminal.AskYesNoAsync(Loc.Get("sysop.ban_confirm", target.DisplayName))) return;

            await sqlBackend.BanPlayer(target.Username, reason);
            terminal.SetColor("green");
            terminal.WriteLine($" {target.DisplayName} has been banned.");
            DebugLogger.Instance.LogInfo("SYSOP", $"Banned '{target.DisplayName}': {reason}");
            await terminal.PressAnyKey();
        }

        private async Task UnbanPlayerOnline(SqlSaveBackend sqlBackend)
        {
            var banned = await sqlBackend.GetBannedPlayers();

            terminal.ClearScreen();
            terminal.SetColor("bright_cyan");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? " Unban Player" : " ═══ Unban Player ═══");

            if (banned.Count == 0)
            {
                terminal.SetColor("green");
                terminal.WriteLine(" No banned players.");
                await terminal.PressAnyKey();
                return;
            }

            if (!GameConfig.ScreenReaderMode)
            {
                terminal.SetColor("dark_gray");
                terminal.WriteLine(" " + new string('─', 50));
            }
            for (int i = 0; i < banned.Count; i++)
            {
                var (username, displayName, banReason) = banned[i];
                terminal.SetColor("red");
                terminal.Write($" {i + 1,-4}{displayName,-16}");
                terminal.SetColor("gray");
                terminal.WriteLine($" {banReason ?? "No reason"}");
            }

            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(" Enter # to unban, [Q]uit");
            terminal.SetColor("gray");
            var input = await terminal.GetInputAsync(" Choice: ");

            if (string.IsNullOrWhiteSpace(input) || input.ToUpper() == "Q") return;
            if (!int.TryParse(input, out int sel) || sel < 1 || sel > banned.Count) return;

            var target = banned[sel - 1];
            terminal.SetColor("yellow");
            if (!await terminal.AskYesNoAsync(Loc.Get("sysop.unban_confirm", target.displayName))) return;

            await sqlBackend.UnbanPlayer(target.username);
            terminal.SetColor("green");
            terminal.WriteLine($" {target.displayName} has been unbanned.");
            DebugLogger.Instance.LogInfo("SYSOP", $"Unbanned '{target.displayName}'");
            await terminal.PressAnyKey();
        }

        private async Task DeletePlayerOnline(SqlSaveBackend sqlBackend)
        {
            var players = (await sqlBackend.GetAllPlayersDetailed())
                .OrderBy(p => p.DisplayName)
                .ToList();

            if (players.Count == 0)
            {
                terminal.ClearScreen();
                terminal.SetColor("yellow");
                terminal.WriteLine("No players found.");
                await terminal.PressAnyKey();
                return;
            }

            terminal.ClearScreen();
            terminal.SetColor("bright_red");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? " Delete Player" : " ═══ Delete Player ═══");
            terminal.SetColor("yellow");
            terminal.WriteLine($" {"#",-4}{"Name",-16}{"Lvl",4} {"Class",-11}{"Status",-8}");
            if (!GameConfig.ScreenReaderMode)
            {
                terminal.SetColor("dark_gray");
                terminal.WriteLine(" " + new string('─', 45));
            }

            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                string cls = p.ClassId >= 0 && p.ClassId < ClassNames.Length ? ClassNames[p.ClassId] : "Unknown";
                string color = p.IsBanned ? "red" : p.IsOnline ? "bright_green" : "gray";
                string status = p.IsBanned ? "BANNED" : p.IsOnline ? "ONLINE" : "Off";
                terminal.SetColor(color);
                terminal.WriteLine($" {i + 1,-4}{p.DisplayName,-16}{p.Level,4} {cls,-11}{status,-8}");
            }

            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(" Enter # to delete, [Q]uit");
            terminal.SetColor("gray");
            var input = await terminal.GetInputAsync(" Choice: ");

            if (string.IsNullOrWhiteSpace(input) || input.ToUpper() == "Q") return;
            if (!int.TryParse(input, out int sel) || sel < 1 || sel > players.Count) return;

            var target = players[sel - 1];
            if (string.Equals(target.Username, DoorMode.OnlineUsername, StringComparison.OrdinalIgnoreCase))
            {
                terminal.SetColor("red");
                terminal.WriteLine(" You cannot delete your own account!");
                await terminal.PressAnyKey();
                return;
            }

            terminal.SetColor("bright_red");
            terminal.WriteLine($" Player: {target.DisplayName} (Lv {target.Level}, {target.Gold:N0} gold)");
            var confirm1 = await terminal.GetInputAsync(" Type DELETE to confirm: ");
            if (confirm1 != "DELETE") { terminal.SetColor("gray"); terminal.WriteLine(" Cancelled."); await terminal.PressAnyKey(); return; }

            var confirm2 = await terminal.GetInputAsync(" Type YES for final confirmation: ");
            if (confirm2 != "YES") { terminal.SetColor("gray"); terminal.WriteLine(" Cancelled."); await terminal.PressAnyKey(); return; }

            // v1.1.11: the same purge as permadeath, once the delete has succeeded (a failed delete must not
            // leave a living character purged, review). The character's Name2 is read from the save first.
            // v1.1.12: read from the row itself, so a banned character's Name2 is found too
            string? deletedName2 = sqlBackend.GetStoredName2(target.Username);
            string? deletedId = sqlBackend.GetStoredCharacterId(target.Username);   // v1.1.13: read before the save is emptied
            if (!sqlBackend.DeleteGameData(target.Username))
            {
                terminal.SetColor("red");
                terminal.WriteLine($" Deleting {target.DisplayName} failed; nothing was changed.");
                await terminal.PressAnyKey();
                return;
            }
            await PermadeathHelper.PurgeDeletedCharacterAsync(sqlBackend, target.Username,
                deletedName2 ?? target.DisplayName, shownName: target.DisplayName, characterId: deletedId);
            terminal.SetColor("green");
            terminal.WriteLine($" {target.DisplayName} has been permanently deleted.");
            DebugLogger.Instance.LogWarning("SYSOP", $"Deleted player '{target.DisplayName}'");
            await terminal.PressAnyKey();
        }

        private async Task PardonPlayerOnline(SqlSaveBackend sqlBackend)
        {
            var allPlayers = await sqlBackend.GetAllPlayersDetailed();
            var imprisoned = new List<(AdminPlayerInfo info, int daysInPrison, long darkness)>();

            foreach (var p in allPlayers)
            {
                var saveData = await sqlBackend.ReadGameData(p.Username);
                if (saveData?.Player == null) continue;
                int daysLeft = PrisonSentence.DaysLeft(saveData.Player, DateTime.UtcNow, p.Username, p.DisplayName);   // 1.3.18
                if (daysLeft > 0 || saveData.Player.Darkness > 100)
                {
                    imprisoned.Add((p, daysLeft, saveData.Player.Darkness));
                }
            }

            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? " Pardon Player" : " ═══ Pardon Player ═══");

            if (imprisoned.Count == 0)
            {
                terminal.SetColor("green");
                terminal.WriteLine(" No players in prison or wanted.");
                await terminal.PressAnyKey();
                return;
            }

            terminal.SetColor("yellow");
            terminal.WriteLine($" {"#",-4}{"Name",-16}{"Lvl",4}  {"Prison",-10}{"Darkness",-10}");
            if (!GameConfig.ScreenReaderMode)
            {
                terminal.SetColor("dark_gray");
                terminal.WriteLine(" " + new string('─', 48));
            }

            for (int i = 0; i < imprisoned.Count; i++)
            {
                var (info, days, dark) = imprisoned[i];
                terminal.SetColor(days > 0 ? "red" : "yellow");
                string prison = days > 0 ? $"{days} day(s)" : "-";
                string darkness = dark > 100 ? $"{dark} WANTED" : $"{dark}";
                terminal.WriteLine($" {i + 1,-4}{info.DisplayName,-16}{info.Level,4}  {prison,-10}{darkness,-10}");
            }

            terminal.WriteLine("");
            terminal.SetColor("white");
            terminal.WriteLine(" Enter # to pardon, [Q]uit");
            terminal.SetColor("gray");
            var input = await terminal.GetInputAsync(" Choice: ");

            if (string.IsNullOrWhiteSpace(input) || input.ToUpper() == "Q") return;
            if (!int.TryParse(input, out int sel) || sel < 1 || sel > imprisoned.Count) return;

            var target = imprisoned[sel - 1];
            terminal.SetColor("white");
            terminal.WriteLine($" {target.info.DisplayName}: Prison={target.daysInPrison}d, Darkness={target.darkness}");
            terminal.WriteLine("  [1] Release from prison");
            terminal.WriteLine("  [2] Clear Darkness");
            terminal.WriteLine("  [3] Full pardon (both)");
            terminal.WriteLine("  [Q] Cancel");
            var action = await terminal.GetInputAsync(" Choice: ");

            var saveData2 = await sqlBackend.ReadGameData(target.info.Username);
            if (saveData2?.Player == null) return;

            bool modified = false;
            switch (action)
            {
                case "1":
                    saveData2.Player.DaysInPrison = 0;
                    modified = true;
                    terminal.SetColor("green");
                    terminal.WriteLine(" Prison sentence cleared.");
                    break;
                case "2":
                    saveData2.Player.Darkness = 0;
                    modified = true;
                    terminal.SetColor("green");
                    terminal.WriteLine(" Darkness cleared.");
                    break;
                case "3":
                    saveData2.Player.DaysInPrison = 0;
                    saveData2.Player.Darkness = 0;
                    modified = true;
                    terminal.SetColor("green");
                    terminal.WriteLine(" Full pardon -- prison and Darkness cleared.");
                    break;
                default:
                    return;
            }

            if (modified)
            {
                await sqlBackend.WriteGameData(target.info.Username, saveData2);
                DebugLogger.Instance.LogWarning("SYSOP", $"Pardoned '{target.info.DisplayName}' (Prison={saveData2.Player.DaysInPrison}, Darkness={saveData2.Player.Darkness})");
            }

            await terminal.PressAnyKey();
        }

        private async Task ViewAllPlayers()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "ALL PLAYERS" : "═══ ALL PLAYERS ═══");
            terminal.WriteLine("");

            try
            {
                var saveDir = SaveSystem.Instance.GetSaveDirectory();
                if (!Directory.Exists(saveDir))
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine("No save directory found.");
                    await terminal.PressAnyKey();
                    return;
                }

                var saveFiles = Directory.GetFiles(saveDir, "*.json")
                    .Where(f => !Path.GetFileName(f).Contains("state") &&
                               !Path.GetFileName(f).Equals("sysop_config.json", StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                if (saveFiles.Length == 0)
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine("No player saves found.");
                    await terminal.PressAnyKey();
                    return;
                }

                terminal.SetColor("white");
                terminal.WriteLine($"Found {saveFiles.Length} save file(s):");
                terminal.WriteLine("");

                int index = 1;
                foreach (var file in saveFiles)
                {
                    var fileName = Path.GetFileNameWithoutExtension(file);
                    var fileInfo = new FileInfo(file);
                    var lastPlayed = fileInfo.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
                    var fileSize = fileInfo.Length / 1024;

                    terminal.SetColor("cyan");
                    terminal.Write($"  [{index}] ");
                    terminal.SetColor("white");
                    terminal.Write($"{fileName}");
                    terminal.SetColor("gray");
                    terminal.WriteLine($" - Last played: {lastPlayed}, Size: {fileSize}KB");
                    index++;
                }

                terminal.WriteLine("");
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Error reading saves: {ex.Message}");
            }

            terminal.SetColor("gray");
            await terminal.PressAnyKey();
        }

        private async Task DeletePlayer()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_red");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "DELETE PLAYER" : "═══ DELETE PLAYER ═══");
            terminal.WriteLine("");

            terminal.SetColor("yellow");
            terminal.WriteLine("WARNING: This will permanently delete a player's save file!");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.Write("Enter player name to delete (or blank to cancel): ");
            var playerName = await terminal.GetInputAsync("");

            if (string.IsNullOrWhiteSpace(playerName))
                return;

            var saveDir = SaveSystem.Instance.GetSaveDirectory();
            var savePath = Path.Combine(saveDir, $"{playerName}.json");

            if (!File.Exists(savePath))
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Player '{playerName}' not found.");
                await terminal.PressAnyKey();
                return;
            }

            terminal.SetColor("bright_red");
            terminal.Write($"Are you SURE you want to delete '{playerName}'? Type YES to confirm: ");
            var confirm = await terminal.GetInputAsync("");

            if (confirm.ToUpper() == "YES")
            {
                try
                {
                    int filesDeleted = 0;
                    File.Delete(savePath);
                    filesDeleted++;
                    terminal.SetColor("gray");
                    terminal.WriteLine($"  Deleted: {playerName}.json");

                    var associatedPatterns = new[] { $"{playerName}_*.json", $"{playerName}.*.json" };
                    foreach (var pattern in associatedPatterns)
                    {
                        var associatedFiles = Directory.GetFiles(saveDir, pattern);
                        foreach (var file in associatedFiles)
                        {
                            File.Delete(file);
                            filesDeleted++;
                            terminal.WriteLine($"  Deleted: {Path.GetFileName(file)}");
                        }
                    }

                    terminal.SetColor("green");
                    terminal.WriteLine("");
                    terminal.WriteLine($"Player '{playerName}' deleted ({filesDeleted} file(s) removed).");
                    DebugLogger.Instance.LogWarning("SYSOP", $"SysOp deleted player: {playerName} ({filesDeleted} files)");
                }
                catch (Exception ex)
                {
                    terminal.SetColor("red");
                    terminal.WriteLine($"Error deleting player: {ex.Message}");
                }
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine("Deletion cancelled.");
            }

            await terminal.PressAnyKey();
        }

        private async Task PardonPlayer()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "PARDON PLAYER" : "═══ PARDON PLAYER ═══");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.WriteLine("This releases a player from prison and/or reduces their Darkness.");
            terminal.WriteLine("");

            terminal.Write("Enter player name to pardon (or blank to cancel): ");
            var playerName = await terminal.GetInputAsync("");

            if (string.IsNullOrWhiteSpace(playerName))
                return;

            try
            {
                var saveBackend = SaveSystem.Instance.Backend;
                var saveData = await saveBackend.ReadGameData(playerName);

                if (saveData == null)
                {
                    terminal.SetColor("red");
                    terminal.WriteLine($"Player '{playerName}' not found.");
                    await terminal.PressAnyKey();
                    return;
                }

                // Show current status
                terminal.SetColor("white");
                terminal.WriteLine($"  Player: {saveData.Player.Name2 ?? playerName}");
                terminal.WriteLine($"  Level:  {saveData.Player.Level}");
                // 1.3.18: online the days run down while the player is away
                int prisonDays = saveBackend is SqlSaveBackend
                    ? PrisonSentence.DaysLeft(saveData.Player, DateTime.UtcNow, playerName)
                    : saveData.Player.DaysInPrison;
                terminal.SetColor(prisonDays > 0 ? "red" : "green");
                terminal.WriteLine($"  Prison: {prisonDays} day(s)");
                terminal.SetColor(saveData.Player.Darkness > 100 ? "red" : "green");
                terminal.WriteLine($"  Darkness: {saveData.Player.Darkness}{(saveData.Player.Darkness > 100 ? " (WANTED)" : "")}");
                terminal.WriteLine("");

                // Offer options
                terminal.SetColor("white");
                terminal.WriteLine("  [1] Release from prison (set days to 0)");
                terminal.WriteLine("  [2] Clear Darkness (set to 0)");
                terminal.WriteLine("  [3] Full pardon (release + clear Darkness)");
                terminal.WriteLine("  [Q] Cancel");
                terminal.Write(Loc.Get("ui.choice"));
                var choice = await terminal.GetInputAsync("");

                bool modified = false;
                switch (choice.ToUpper())
                {
                    case "1":
                        saveData.Player.DaysInPrison = 0;
                        modified = true;
                        terminal.SetColor("green");
                        terminal.WriteLine("Prison sentence cleared.");
                        break;
                    case "2":
                        saveData.Player.Darkness = 0;
                        modified = true;
                        terminal.SetColor("green");
                        terminal.WriteLine("Darkness cleared.");
                        break;
                    case "3":
                        saveData.Player.DaysInPrison = 0;
                        saveData.Player.Darkness = 0;
                        modified = true;
                        terminal.SetColor("green");
                        terminal.WriteLine("Full pardon granted -- prison and Darkness cleared.");
                        break;
                    default:
                        terminal.SetColor("gray");
                        terminal.WriteLine(Loc.Get("ui.cancelled"));
                        await terminal.PressAnyKey();
                        return;
                }

                if (modified)
                {
                    await saveBackend.WriteGameData(playerName, saveData);

                    DebugLogger.Instance.LogWarning("SYSOP", $"SysOp pardoned player: {playerName} (Prison={saveData.Player.DaysInPrison}, Darkness={saveData.Player.Darkness})");
                    terminal.SetColor("bright_green");
                    terminal.WriteLine($"Player '{playerName}' has been pardoned and save updated.");
                }
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Error pardoning player: {ex.Message}");
            }

            await terminal.PressAnyKey();
        }

        #endregion

        #region Game Reset

        private async Task ResetGame()
        {
            terminal.ClearScreen();
            UIHelper.WriteBoxHeader(terminal, "!!! DANGER: GAME RESET !!!", "bright_red");
            terminal.WriteLine("");

            terminal.SetColor("yellow");
            terminal.WriteLine("This will PERMANENTLY DELETE:");
            terminal.WriteLine("  - ALL player saves");
            terminal.WriteLine("  - ALL game state data");
            terminal.WriteLine("  - The game will start fresh as if newly installed");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.WriteLine("This action CANNOT be undone!");
            terminal.WriteLine("");

            terminal.SetColor("bright_red");
            terminal.Write("Type 'RESET GAME' to confirm: ");
            var confirm = await terminal.GetInputAsync("");

            if (confirm == "RESET GAME")
            {
                terminal.SetColor("yellow");
                terminal.Write("Final confirmation - Type 'YES' to proceed: ");
                var finalConfirm = await terminal.GetInputAsync("");

                if (finalConfirm.ToUpper() == "YES")
                {
                    await PerformGameReset();
                }
                else
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine("Game reset cancelled.");
                }
            }
            else
            {
                terminal.SetColor("gray");
                terminal.WriteLine("Game reset cancelled.");
            }

            await terminal.PressAnyKey();
        }

        private async Task PerformGameReset()
        {
            terminal.SetColor("yellow");
            terminal.WriteLine("");
            terminal.WriteLine("Resetting game...");

            try
            {
                var saveDir = SaveSystem.Instance.GetSaveDirectory();

                if (Directory.Exists(saveDir))
                {
                    var files = Directory.GetFiles(saveDir, "*.json");
                    foreach (var file in files)
                    {
                        var fileName = Path.GetFileName(file);
                        if (fileName.Equals("sysop_config.json", StringComparison.OrdinalIgnoreCase))
                        {
                            terminal.SetColor("cyan");
                            terminal.WriteLine($"  Preserved: {fileName} (SysOp settings)");
                            continue;
                        }
                        File.Delete(file);
                        terminal.SetColor("gray");
                        terminal.WriteLine($"  Deleted: {fileName}");
                    }
                }

                terminal.SetColor("yellow");
                terminal.WriteLine("");
                terminal.WriteLine("Resetting game systems...");

                RomanceTracker.Instance.Reset();
                terminal.SetColor("gray");
                terminal.WriteLine("  Reset: Romance system");

                FamilySystem.Instance.Reset();
                terminal.WriteLine("  Reset: Family system");

                NPCSpawnSystem.Instance.ResetNPCs();
                terminal.WriteLine("  Reset: NPC spawn system");

                WorldSimulator.Instance?.ClearRespawnQueue();
                terminal.WriteLine("  Reset: World simulator queues");

                NPCMarriageRegistry.Instance.Reset();
                terminal.WriteLine("  Reset: NPC marriage registry");

                CompanionSystem.Instance.ResetAllCompanions();
                terminal.WriteLine("  Reset: Companion system");

                StoryProgressionSystem.Instance.FullReset();
                terminal.WriteLine("  Reset: Story progression");

                OceanPhilosophySystem.Instance.Reset();
                terminal.WriteLine("  Reset: Ocean philosophy");

                TownNPCStorySystem.Instance.Reset();
                terminal.WriteLine("  Reset: Town NPC stories");

                WorldInitializerSystem.Instance.ResetWorld();
                terminal.WriteLine("  Reset: World state");

                FactionSystem.Instance.Reset();
                terminal.WriteLine("  Reset: Faction system");

                ArchetypeTracker.Instance.Reset();
                terminal.WriteLine("  Reset: Archetype tracker");

                StrangerEncounterSystem.Instance.Reset();
                terminal.WriteLine("  Reset: Stranger encounters");

                DreamSystem.Instance.Reset();
                terminal.WriteLine("  Reset: Dream system");

                GriefSystem.Instance.Reset();
                terminal.WriteLine("  Reset: Grief system");

                GameEngine.Instance?.ClearDungeonParty();
                terminal.WriteLine("  Reset: Dungeon party");

                DebugLogger.Instance.LogWarning("SYSOP", "Full game reset performed by SysOp");

                terminal.SetColor("bright_green");
                terminal.WriteLine("");
                terminal.WriteLine("Game has been fully reset!");
                terminal.WriteLine("All players will need to create new characters.");
                terminal.WriteLine("SysOp configuration has been preserved.");
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Error during reset: {ex.Message}");
                DebugLogger.Instance.LogError("SYSOP", $"Game reset failed: {ex.Message}");
            }

            await Task.CompletedTask;
        }

        #endregion

        #region Game Settings

        private async Task ViewEditConfig()
        {
            while (true)
            {
                terminal.ClearScreen();
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(GameConfig.ScreenReaderMode ? "GAME DIFFICULTY SETTINGS" : "═══ GAME DIFFICULTY SETTINGS ═══");
                terminal.WriteLine("");

                terminal.SetColor("white");
                terminal.WriteLine("Current Settings:");
                terminal.WriteLine($"  XP Multiplier: {GameConfig.XPMultiplier:F1}x");
                terminal.WriteLine($"  Gold Multiplier: {GameConfig.GoldMultiplier:F1}x");
                terminal.WriteLine($"  Monster HP Multiplier: {GameConfig.MonsterHPMultiplier:F1}x");
                terminal.WriteLine($"  Monster Damage Multiplier: {GameConfig.MonsterDamageMultiplier:F1}x");
                terminal.WriteLine("");

                terminal.SetColor("gray");
                terminal.WriteLine("  (Values > 1.0 make the game easier/more rewarding)");
                terminal.WriteLine("  (Values < 1.0 make the game harder/less rewarding)");
                terminal.WriteLine("");

                terminal.SetColor("cyan");
                terminal.WriteLine("Edit Options:");
                terminal.SetColor("white");
                terminal.WriteLine("  [1] Set XP Multiplier");
                terminal.WriteLine("  [2] Set Gold Multiplier");
                terminal.WriteLine("  [3] Set Monster HP Multiplier");
                terminal.WriteLine("  [4] Set Monster Damage Multiplier");
                terminal.WriteLine("  [Q] Return to SysOp Menu");
                terminal.WriteLine("");

                terminal.SetColor("gray");
                terminal.Write(Loc.Get("ui.choice"));
                var choice = await terminal.GetInputAsync("");

                switch (choice.ToUpper())
                {
                    case "1":
                        terminal.Write("New XP multiplier (0.1-10.0): ");
                        var xpInput = await terminal.GetInputAsync("");
                        if (float.TryParse(xpInput, out float xp) && xp >= 0.1f && xp <= 10.0f)
                        {
                            GameConfig.XPMultiplier = xp;
                            SysOpConfigSystem.Instance.SaveConfig();
                            terminal.SetColor("green");
                            terminal.WriteLine($"XP multiplier set to {xp:F1}x (saved)");
                            DebugLogger.Instance.LogInfo("SYSOP", $"XP multiplier changed to {xp:F1}");
                        }
                        else
                        {
                            terminal.SetColor("red");
                            terminal.WriteLine($"Invalid input '{xpInput}'. Please enter a number between 0.1 and 10.0.");
                        }
                        await terminal.PressAnyKey();
                        break;

                    case "2":
                        terminal.Write("New gold multiplier (0.1-10.0): ");
                        var goldInput = await terminal.GetInputAsync("");
                        if (float.TryParse(goldInput, out float gold) && gold >= 0.1f && gold <= 10.0f)
                        {
                            GameConfig.GoldMultiplier = gold;
                            SysOpConfigSystem.Instance.SaveConfig();
                            terminal.SetColor("green");
                            terminal.WriteLine($"Gold multiplier set to {gold:F1}x (saved)");
                            DebugLogger.Instance.LogInfo("SYSOP", $"Gold multiplier changed to {gold:F1}");
                        }
                        else
                        {
                            terminal.SetColor("red");
                            terminal.WriteLine($"Invalid input '{goldInput}'. Please enter a number between 0.1 and 10.0.");
                        }
                        await terminal.PressAnyKey();
                        break;

                    case "3":
                        terminal.Write("New monster HP multiplier (0.1-10.0): ");
                        var hpInput = await terminal.GetInputAsync("");
                        if (float.TryParse(hpInput, out float hp) && hp >= 0.1f && hp <= 10.0f)
                        {
                            GameConfig.MonsterHPMultiplier = hp;
                            SysOpConfigSystem.Instance.SaveConfig();
                            terminal.SetColor("green");
                            terminal.WriteLine($"Monster HP multiplier set to {hp:F1}x (saved)");
                            DebugLogger.Instance.LogInfo("SYSOP", $"Monster HP multiplier changed to {hp:F1}");
                        }
                        else
                        {
                            terminal.SetColor("red");
                            terminal.WriteLine($"Invalid input '{hpInput}'. Please enter a number between 0.1 and 10.0.");
                        }
                        await terminal.PressAnyKey();
                        break;

                    case "4":
                        terminal.Write("New monster damage multiplier (0.1-10.0): ");
                        var dmgInput = await terminal.GetInputAsync("");
                        if (float.TryParse(dmgInput, out float dmg) && dmg >= 0.1f && dmg <= 10.0f)
                        {
                            GameConfig.MonsterDamageMultiplier = dmg;
                            SysOpConfigSystem.Instance.SaveConfig();
                            terminal.SetColor("green");
                            terminal.WriteLine($"Monster damage multiplier set to {dmg:F1}x (saved)");
                            DebugLogger.Instance.LogInfo("SYSOP", $"Monster damage multiplier changed to {dmg:F1}");
                        }
                        else
                        {
                            terminal.SetColor("red");
                            terminal.WriteLine($"Invalid input '{dmgInput}'. Please enter a number between 0.1 and 10.0.");
                        }
                        await terminal.PressAnyKey();
                        break;

                    case "Q":
                        return;
                }
            }
        }

        private async Task SetIdleTimeout()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "IDLE TIMEOUT SETTINGS" : "═══ IDLE TIMEOUT SETTINGS ═══");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.WriteLine($"Current idle timeout: {DoorMode.IdleTimeoutMinutes} minutes");
            terminal.WriteLine("");

            // 1.3.20: the command line's --idle-timeout beats a saved setting, so the console does not offer a change
            if (DoorMode.IdleTimeoutFromFlag)
            {
                terminal.SetColor("gray");
                terminal.WriteLine("Set by --idle-timeout on the command line. Change that to change it.");
                await terminal.PressAnyKey();
                return;
            }

            terminal.SetColor("gray");
            terminal.WriteLine("Players with no input for this many minutes will be");
            terminal.WriteLine("auto-saved and disconnected. Applies to BBS door and online modes.");
            terminal.WriteLine($"Valid range: {GameConfig.MinBBSIdleTimeoutMinutes}-{GameConfig.MaxBBSIdleTimeoutMinutes} minutes.");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.Write($"New idle timeout ({GameConfig.MinBBSIdleTimeoutMinutes}-{GameConfig.MaxBBSIdleTimeoutMinutes} minutes, or Q to cancel): ");
            var input = await terminal.GetInputAsync("");

            if (input.Trim().ToUpper() == "Q") return;

            if (int.TryParse(input, out int timeout) && timeout >= GameConfig.MinBBSIdleTimeoutMinutes && timeout <= GameConfig.MaxBBSIdleTimeoutMinutes)
            {
                DoorMode.IdleTimeoutMinutes = timeout;
                SysOpConfigSystem.Instance.SaveSetting("idle_timeout_minutes");
                terminal.SetColor("green");
                terminal.WriteLine($"Idle timeout set to {timeout} minutes (saved).");
                DebugLogger.Instance.LogInfo("SYSOP", $"Idle timeout changed to {timeout} minutes");
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Invalid input. Please enter a number between {GameConfig.MinBBSIdleTimeoutMinutes} and {GameConfig.MaxBBSIdleTimeoutMinutes}.");
            }
            await terminal.PressAnyKey();
        }

        private async Task SetDefaultColorTheme()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "DEFAULT COLOR THEME" : "═══ DEFAULT COLOR THEME ═══");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.WriteLine($"Current default: {ColorTheme.GetThemeName(GameConfig.DefaultColorTheme)}");
            terminal.SetColor("gray");
            terminal.WriteLine("New players will start with this theme.");
            terminal.WriteLine("Players can change their own theme in preferences.");
            terminal.WriteLine("");

            // List all themes
            var themes = new[] { ColorThemeType.Default, ColorThemeType.ClassicDark, ColorThemeType.AmberRetro, ColorThemeType.GreenPhosphor, ColorThemeType.HighContrast };
            for (int i = 0; i < themes.Length; i++)
            {
                var marker = themes[i] == GameConfig.DefaultColorTheme
                    ? (GameConfig.ScreenReaderMode ? " (current)" : " ◄") : "";
                terminal.SetColor("white");
                terminal.Write($"  [{i + 1}] ");
                terminal.SetColor("cyan");
                terminal.Write($"{ColorTheme.GetThemeName(themes[i]),-20}");
                terminal.SetColor("gray");
                terminal.WriteLine($"{ColorTheme.GetThemeDescription(themes[i])}{marker}");
            }
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.Write("Choose theme (1-5, or Q to cancel): ");
            var input = await terminal.GetInputAsync("");

            if (input.Trim().ToUpper() == "Q") return;

            if (int.TryParse(input, out int choice) && choice >= 1 && choice <= 5)
            {
                GameConfig.DefaultColorTheme = themes[choice - 1];
                SysOpConfigSystem.Instance.SaveConfig();
                terminal.SetColor("green");
                terminal.WriteLine($"Default theme set to: {ColorTheme.GetThemeName(GameConfig.DefaultColorTheme)} (saved).");
                DebugLogger.Instance.LogInfo("SYSOP", $"Default color theme changed to {GameConfig.DefaultColorTheme}");
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine("Invalid choice.");
            }
            await terminal.PressAnyKey();
        }

        private async Task ToggleOnlinePlay()
        {
            GameConfig.DisableOnlinePlay = !GameConfig.DisableOnlinePlay;
            SysOpConfigSystem.Instance.SaveSetting("disable_online_play");
            terminal.WriteLine("");
            if (GameConfig.DisableOnlinePlay)
            {
                terminal.SetColor("red");
                terminal.WriteLine(" Online Multiplayer DISABLED -- players cannot connect to the online server.");
            }
            else
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(" Online Multiplayer ENABLED -- players can connect to the online server.");
            }
            DebugLogger.Instance.LogInfo("SYSOP", $"Online multiplayer {(GameConfig.DisableOnlinePlay ? "disabled" : "enabled")}");
            await terminal.PressAnyKey();
        }

        /// <summary>1.2.7: the telemetry operator switch (server_config telemetry_prompt), the same setting the
        /// web admin edits. Saved and applied through the registry, so turning it off clears the queue and id.</summary>
        private async Task ToggleTelemetryPrompt(SqlSaveBackend sqlBackend)
        {
            bool on = !GameConfig.TelemetryPromptEnabled;
            sqlBackend.SetServerConfig(ServerSettingsRegistry.TelemetryPromptKey, on ? "true" : "false", DoorMode.SessionInfo?.UserName ?? "sysop");
            terminal.WriteLine("");
            if (GameConfig.TelemetryPromptEnabled)
            {
                terminal.SetColor("bright_green");
                terminal.WriteLine(" Combat data sharing ON. Each player is asked once whether to send combat data");
                terminal.WriteLine(" to usurper-reborn.net; only the fights of players who say yes are sent.");
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine(" Combat data sharing OFF. Nobody is asked and nothing is sent; rows not yet");
                terminal.WriteLine(" sent and this BBS's id are deleted.");
            }
            DebugLogger.Instance.LogInfo("SYSOP", $"Telemetry prompt {(GameConfig.TelemetryPromptEnabled ? "enabled" : "disabled")}");
            await terminal.PressAnyKey();
        }

        private async Task SetOnlineServer()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "ONLINE SERVER SETTINGS" : "═══ ONLINE SERVER SETTINGS ═══");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.WriteLine($"Current server: {GameConfig.OnlineServerAddress}:{GameConfig.OnlineServerPort}");
            terminal.WriteLine("");

            terminal.SetColor("gray");
            terminal.WriteLine("Set the server address and port for the [O]nline Play connection.");
            terminal.WriteLine("Players on your BBS will connect to this server when they choose Online Play.");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.Write($"Server address (blank to keep '{GameConfig.OnlineServerAddress}'): ");
            var addrInput = await terminal.GetInputAsync("");

            if (!string.IsNullOrWhiteSpace(addrInput))
            {
                GameConfig.OnlineServerAddress = addrInput.Trim();
            }

            terminal.Write($"Server port (1-65535, blank to keep {GameConfig.OnlineServerPort}): ");
            var portInput = await terminal.GetInputAsync("");

            if (!string.IsNullOrWhiteSpace(portInput))
            {
                if (int.TryParse(portInput, out int port) && port >= 1 && port <= 65535)
                {
                    GameConfig.OnlineServerPort = port;
                }
                else
                {
                    terminal.SetColor("red");
                    terminal.WriteLine("Invalid port. Please enter a number between 1 and 65535.");
                    await terminal.PressAnyKey();
                    return;
                }
            }

            SysOpConfigSystem.Instance.SaveConfig();
            terminal.SetColor("green");
            terminal.WriteLine($"Online server set to {GameConfig.OnlineServerAddress}:{GameConfig.OnlineServerPort} (saved).");
            DebugLogger.Instance.LogInfo("SYSOP", $"Online server changed to {GameConfig.OnlineServerAddress}:{GameConfig.OnlineServerPort}");
            await terminal.PressAnyKey();
        }

        private async Task SetMOTD()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "MESSAGE OF THE DAY" : "═══ MESSAGE OF THE DAY ═══");
            terminal.WriteLine("");

            var currentMOTD = GameConfig.MessageOfTheDay;

            terminal.SetColor("white");
            terminal.WriteLine("Current MOTD:");
            terminal.SetColor("cyan");
            terminal.WriteLine(string.IsNullOrEmpty(currentMOTD) ? "  (No MOTD set)" : $"  {currentMOTD}");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.WriteLine("Enter new MOTD (or blank to clear):");
            var newMOTD = await terminal.GetInputAsync("");

            GameConfig.MessageOfTheDay = newMOTD;
            SysOpConfigSystem.Instance.SaveConfig();

            terminal.SetColor("green");
            if (string.IsNullOrEmpty(newMOTD))
            {
                terminal.WriteLine("MOTD has been cleared (saved).");
            }
            else
            {
                terminal.WriteLine("MOTD has been updated (saved).");
            }

            DebugLogger.Instance.LogInfo("SYSOP", $"MOTD changed to: {newMOTD}");
            await terminal.PressAnyKey();
        }

        #endregion

        #region Monitoring

        private async Task ViewRecentNews(SqlSaveBackend sqlBackend)
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "RECENT NEWS" : "═══ RECENT NEWS ═══");
            terminal.WriteLine("");

            try
            {
                var news = await sqlBackend.GetRecentNews(50);
                if (news.Count == 0)
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine("  No news entries.");
                }
                else
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine($"  Showing {news.Count} most recent entries");
                    terminal.WriteLine("");

                    int page = 0;
                    int perPage = 15;
                    int totalPages = (news.Count + perPage - 1) / perPage;

                    while (true)
                    {
                        if (page > 0)
                        {
                            terminal.ClearScreen();
                            terminal.SetColor("bright_yellow");
                            terminal.WriteLine(GameConfig.ScreenReaderMode ? "RECENT NEWS" : "═══ RECENT NEWS ═══");
                            terminal.WriteLine("");
                        }

                        int start = page * perPage;
                        int end = Math.Min(start + perPage, news.Count);

                        for (int i = start; i < end; i++)
                        {
                            var entry = news[i];
                            string timeAgo = FormatTimeAgo(entry.CreatedAt);
                            string cat = !string.IsNullOrEmpty(entry.Category) ? $"[{entry.Category}]" : "";
                            terminal.SetColor("dark_gray");
                            terminal.Write($"  {timeAgo} ");
                            terminal.SetColor("cyan");
                            terminal.Write(cat);
                            terminal.SetColor("white");
                            terminal.WriteLine($" {entry.Message}");
                        }

                        terminal.WriteLine("");
                        terminal.SetColor("gray");
                        if (totalPages > 1)
                        {
                            terminal.WriteLine($"  Page {page + 1}/{totalPages}");
                            string prompt = page < totalPages - 1 ? "[N]ext  [Q]uit: " : "[P]rev  [Q]uit: ";
                            if (page > 0 && page < totalPages - 1)
                                prompt = "[N]ext  [P]rev  [Q]uit: ";
                            var nav = await terminal.GetInputAsync(prompt);
                            if (nav.Equals("N", StringComparison.OrdinalIgnoreCase) && page < totalPages - 1)
                            {
                                page++;
                                continue;
                            }
                            else if (nav.Equals("P", StringComparison.OrdinalIgnoreCase) && page > 0)
                            {
                                page--;
                                continue;
                            }
                        }
                        else
                        {
                            await terminal.PressAnyKey();
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Error: {ex.Message}");
                await terminal.PressAnyKey();
            }
        }

        private static string FormatTimeAgo(DateTime dt)
        {
            var span = DateTime.UtcNow - dt.ToUniversalTime();
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays}d ago";
            return dt.ToString("MM/dd");
        }

        private async Task KickOnlinePlayer(SqlSaveBackend sqlBackend)
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "KICK ONLINE PLAYER" : "═══ KICK ONLINE PLAYER ═══");
            terminal.WriteLine("");

            try
            {
                var onlinePlayers = await sqlBackend.GetOnlinePlayers();
                if (onlinePlayers.Count == 0)
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine("  No players currently online.");
                    terminal.WriteLine("");
                    await terminal.PressAnyKey();
                    return;
                }

                // Filter out self
                var myName = UsurperRemake.BBS.DoorMode.OnlineUsername ?? "";
                var kickable = onlinePlayers.Where(p =>
                    !p.Username.Equals(myName, StringComparison.OrdinalIgnoreCase)).ToList();

                if (kickable.Count == 0)
                {
                    terminal.SetColor("gray");
                    terminal.WriteLine("  No other players online to kick.");
                    terminal.WriteLine("");
                    await terminal.PressAnyKey();
                    return;
                }

                terminal.SetColor("white");
                for (int i = 0; i < kickable.Count; i++)
                {
                    var p = kickable[i];
                    string connTime = (DateTime.UtcNow - p.ConnectedAt.ToUniversalTime()).TotalMinutes < 60
                        ? $"{(int)(DateTime.UtcNow - p.ConnectedAt.ToUniversalTime()).TotalMinutes}m"
                        : $"{(int)(DateTime.UtcNow - p.ConnectedAt.ToUniversalTime()).TotalHours}h";
                    terminal.WriteLine($"  [{i + 1}] {p.DisplayName,-20} {p.Location,-15} {p.ConnectionType,-5} {connTime}");
                }

                terminal.WriteLine("");
                terminal.SetColor("gray");
                var input = await terminal.GetInputAsync("Player # to kick (Q to cancel): ");
                if (input.Equals("Q", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(input))
                    return;

                if (int.TryParse(input, out int idx) && idx >= 1 && idx <= kickable.Count)
                {
                    var target = kickable[idx - 1];
                    terminal.SetColor("bright_yellow");
                    terminal.WriteLine($"  Kick {target.DisplayName}?");
                    if (await terminal.AskYesNoAsync($"  {Loc.Get("ui.yn_prompt")}"))
                    {
                        await sqlBackend.UnregisterOnline(target.Username);
                        terminal.SetColor("bright_green");
                        terminal.WriteLine($"  {target.DisplayName} has been kicked.");
                        DebugLogger.Instance.LogInfo("SYSOP", $"Kicked player: {target.DisplayName}");
                    }
                    else
                    {
                        terminal.SetColor("gray");
                        terminal.WriteLine("  Cancelled.");
                    }
                }

                terminal.WriteLine("");
                await terminal.PressAnyKey();
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Error: {ex.Message}");
                await terminal.PressAnyKey();
            }
        }

        private async Task ViewGameStatistics()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "GAME STATISTICS" : "═══ GAME STATISTICS ═══");

            try
            {
                if (_isOnlineMode)
                {
                    var sqlBackend = SaveSystem.Instance.Backend as SqlSaveBackend;
                    if (sqlBackend != null)
                    {
                        await ViewOnlineStatistics(sqlBackend);
                    }
                    else
                    {
                        terminal.SetColor("red");
                        terminal.WriteLine("  SQL backend not available.");
                    }
                }
                else
                {
                    await ViewLocalStatistics();
                }
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Error: {ex.Message}");
            }

            terminal.SetColor("gray");
            await terminal.PressAnyKey();
        }

        private async Task ViewOnlineStatistics(SqlSaveBackend sqlBackend)
        {
            var s = await sqlBackend.GetGameStatistics();
            string className(int id) => id >= 0 && id < GameConfig.MaxClasses ? ((CharacterClass)id).ToString() : "?";

            // Players section
            terminal.SetColor("cyan");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "Players" : "── Players ──");
            terminal.SetColor("white");
            terminal.WriteLine($"  Total: {s.TotalPlayers}    Active: {s.ActivePlayers}    Online: {s.OnlinePlayers}    Banned: {s.BannedPlayers}");
            terminal.WriteLine($"  Avg Level: {s.AverageLevel:F1}    Highest: {s.TopPlayerName} (Lv {s.TopPlayerLevel} {className(s.TopPlayerClassId)})");
            string popClass = s.MostPopularClassId >= 0 ? $"{className(s.MostPopularClassId)} ({s.MostPopularClassCount})" : "N/A";
            string newest = !string.IsNullOrEmpty(s.NewestPlayerName) ? s.NewestPlayerName : "N/A";
            terminal.WriteLine($"  Popular Class: {popClass}    Newest: {newest}");

            // Economy section
            terminal.SetColor("cyan");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "Economy" : "── Economy ──");
            terminal.SetColor("white");
            terminal.WriteLine($"  Gold in Circulation: {s.TotalGoldOnHand:N0}    Bank: {s.TotalBankGold:N0}");
            terminal.WriteLine($"  Total Earned: {s.TotalGoldEarned:N0}    Spent: {s.TotalGoldSpent:N0}");
            terminal.WriteLine($"  Items Bought: {s.TotalItemsBought:N0}    Sold: {s.TotalItemsSold:N0}");
            terminal.WriteLine($"  Bounties: {s.ActiveBounties}    Auctions: {s.ActiveAuctions}");

            // Combat section
            terminal.SetColor("cyan");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "Combat" : "── Combat ──");
            terminal.SetColor("white");
            terminal.WriteLine($"  Monsters Killed: {s.TotalMonstersKilled:N0}    Bosses: {s.TotalBossesKilled:N0}");
            terminal.WriteLine($"  PvP Fights: {s.TotalPvPFights}    PvP Kills: {s.TotalPvPKills}    PvE Deaths: {s.TotalPvEDeaths}");
            terminal.WriteLine($"  Total Damage Dealt: {s.TotalDamageDealt:N0}    Deepest Floor: {s.DeepestDungeon}");

            // World section
            terminal.SetColor("cyan");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "World" : "── World ──");
            terminal.SetColor("white");
            terminal.WriteLine($"  Active Teams: {s.ActiveTeams}    News: {s.NewsEntries}    Messages: {s.TotalMessages}");
            long hours = s.TotalPlaytimeMinutes / 60;
            string dbSize = s.DatabaseSizeBytes > 0 ? $"{s.DatabaseSizeBytes / 1024.0 / 1024.0:F1} MB" : "N/A";
            terminal.WriteLine($"  Total Playtime: {hours:N0}h    Database: {dbSize}");
            terminal.WriteLine("");
        }

        private async Task ViewLocalStatistics()
        {
            int playerCount = 0;
            var saveDir = SaveSystem.Instance.GetSaveDirectory();
            if (Directory.Exists(saveDir))
            {
                var saveFiles = Directory.GetFiles(saveDir, "*.json")
                    .Where(f => !Path.GetFileName(f).Contains("state") &&
                                !Path.GetFileName(f).Equals("sysop_config.json", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                playerCount = saveFiles.Count;
            }

            terminal.SetColor("white");
            terminal.WriteLine($"  Total Players: {playerCount}");
            terminal.WriteLine("");

            terminal.SetColor("cyan");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "NPCs" : "── NPCs ──");
            terminal.SetColor("white");
            var activeNPCs = NPCSpawnSystem.Instance.ActiveNPCs;
            terminal.WriteLine($"  Active: {activeNPCs.Count}    Dead: {activeNPCs.Count(n => n.IsDead)}    Married: {activeNPCs.Count(n => n.IsMarried)}");
            terminal.WriteLine("");

            terminal.SetColor("cyan");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "Story" : "── Story ──");
            terminal.SetColor("white");
            var story = StoryProgressionSystem.Instance;
            terminal.WriteLine($"  Seals: {story.CollectedSeals.Count}/7    Chapter: {story.CurrentChapter}");
            var ocean = OceanPhilosophySystem.Instance;
            terminal.WriteLine($"  Awakening: {ocean.AwakeningLevel}/7    Wave Fragments: {ocean.CollectedFragments.Count}/10");
            terminal.WriteLine("");
        }

        private async Task ViewDebugLog()
        {
            try
            {
                var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "debug.log");

                if (!File.Exists(logPath))
                {
                    terminal.ClearScreen();
                    terminal.SetColor("gray");
                    terminal.WriteLine("No debug log found.");
                    await terminal.PressAnyKey();
                    return;
                }

                var allLines = File.ReadAllLines(logPath);
                if (allLines.Length == 0)
                {
                    terminal.ClearScreen();
                    terminal.SetColor("gray");
                    terminal.WriteLine("Debug log is empty.");
                    await terminal.PressAnyKey();
                    return;
                }

                var lines = allLines.Reverse().ToList();
                int page = 0;
                int pageSize = 20;
                int totalPages = (lines.Count + pageSize - 1) / pageSize;

                while (true)
                {
                    terminal.ClearScreen();
                    terminal.SetColor("bright_yellow");
                    terminal.WriteLine(GameConfig.ScreenReaderMode
                        ? $"DEBUG LOG (Page {page + 1}/{totalPages}, {lines.Count} total lines)"
                        : $"═══ DEBUG LOG (Page {page + 1}/{totalPages}, {lines.Count} total lines) ═══");
                    terminal.WriteLine("");

                    var pageLines = lines.Skip(page * pageSize).Take(pageSize);

                    foreach (var line in pageLines)
                    {
                        if (line.Contains("[ERROR]"))
                            terminal.SetColor("red");
                        else if (line.Contains("[WARNING]"))
                            terminal.SetColor("yellow");
                        else if (line.Contains("[DEBUG]"))
                            terminal.SetColor("gray");
                        else
                            terminal.SetColor("white");

                        var displayLine = line.Length > 78 ? line.Substring(0, 75) + "..." : line;
                        terminal.WriteLine(displayLine);
                    }

                    terminal.WriteLine("");
                    terminal.SetColor("cyan");
                    terminal.WriteLine("[N]ewer entries, [O]lder entries, [Q]uit");
                    terminal.SetColor("gray");
                    var choice = await terminal.GetInputAsync("");

                    switch (choice.ToUpper())
                    {
                        case "N":
                            if (page > 0) page--;
                            break;
                        case "O":
                            if (page < totalPages - 1) page++;
                            break;
                        case "Q":
                            return;
                    }
                }
            }
            catch (Exception ex)
            {
                terminal.ClearScreen();
                terminal.SetColor("red");
                terminal.WriteLine($"Error reading log: {ex.Message}");
                await terminal.PressAnyKey();
            }
        }

        private async Task ViewActiveNPCs()
        {
            var npcs = NPCSpawnSystem.Instance.ActiveNPCs.OrderBy(n => n.Name).ToList();

            if (npcs.Count == 0)
            {
                terminal.ClearScreen();
                terminal.SetColor("gray");
                terminal.WriteLine("No active NPCs found.");
                await terminal.PressAnyKey();
                return;
            }

            int page = 0;
            int pageSize = 15;
            int totalPages = (npcs.Count + pageSize - 1) / pageSize;

            while (true)
            {
                terminal.ClearScreen();
                terminal.SetColor("bright_yellow");
                terminal.WriteLine(GameConfig.ScreenReaderMode
                    ? $"ACTIVE NPCs (Page {page + 1}/{totalPages})"
                    : $"═══ ACTIVE NPCs (Page {page + 1}/{totalPages}) ═══");
                terminal.WriteLine("");

                var pageNPCs = npcs.Skip(page * pageSize).Take(pageSize);

                foreach (var npc in pageNPCs)
                {
                    string status = npc.IsDead ? "[DEAD]" : $"HP:{npc.HP}/{npc.MaxHP}";
                    string married = npc.IsMarried ? " [MARRIED]" : "";

                    if (npc.IsDead)
                        terminal.SetColor("red");
                    else if (npc.HP < npc.MaxHP / 2)
                        terminal.SetColor("yellow");
                    else
                        terminal.SetColor("green");

                    terminal.WriteLine($"  {npc.Name} Lv{npc.Level} - {status}{married}");
                }

                terminal.WriteLine("");
                terminal.SetColor("gray");
                terminal.WriteLine("[N]ext page, [P]rev page, [Q]uit");
                var choice = await terminal.GetInputAsync("");

                if (choice.ToUpper() == "N" && page < totalPages - 1)
                    page++;
                else if (choice.ToUpper() == "P" && page > 0)
                    page--;
                else if (choice.ToUpper() == "Q")
                    break;
            }
        }

        #endregion

        #region System Maintenance

        private async Task CheckForUpdates()
        {
            terminal.ClearScreen();
            terminal.SetColor("bright_yellow");
            terminal.WriteLine(GameConfig.ScreenReaderMode ? "CHECK FOR UPDATES" : "═══ CHECK FOR UPDATES ═══");
            terminal.WriteLine("");

            terminal.SetColor("white");
            terminal.WriteLine($"Current Version: {GameConfig.Version}");
            terminal.WriteLine("");

            if (VersionChecker.Instance.IsSteamBuild)
            {
                terminal.SetColor("cyan");
                terminal.WriteLine("This is a Steam build. Updates are handled automatically by Steam.");
                terminal.WriteLine("Please check Steam for available updates.");
                terminal.WriteLine("");
                await terminal.PressAnyKey();
                return;
            }

            terminal.SetColor("gray");
            terminal.WriteLine("Checking GitHub for updates...");
            terminal.WriteLine("");

            try
            {
                var checker = VersionChecker.Instance;
                await checker.CheckForUpdatesAsync(forceCheck: true);

                if (checker.CheckFailed)
                {
                    terminal.SetColor("red");
                    terminal.WriteLine("Failed to check for updates.");
                    terminal.WriteLine("");
                    terminal.SetColor("yellow");
                    if (!string.IsNullOrEmpty(checker.CheckFailedReason))
                        terminal.WriteLine($"  Error: {checker.CheckFailedReason}");
                    terminal.SetColor("gray");
                    terminal.WriteLine("  This may be a TLS/SSL issue on older 32-bit Windows systems,");
                    terminal.WriteLine("  a firewall block, or a temporary GitHub outage.");
                    terminal.WriteLine("");
                    terminal.SetColor("white");
                    terminal.WriteLine("  You can download the latest version manually from:");
                    terminal.SetColor("cyan");
                    terminal.WriteLine("  https://github.com/binary-knight/usurper-reborn/releases/latest");
                    terminal.WriteLine("");
                    await terminal.PressAnyKey();
                    return;
                }

                if (!checker.NewVersionAvailable)
                {
                    terminal.SetColor("bright_green");
                    terminal.WriteLine("You are running the latest version!");
                    terminal.WriteLine("");
                    terminal.SetColor("gray");
                    terminal.WriteLine($"Current: {checker.CurrentVersion}");
                    terminal.WriteLine($"Latest:  {checker.LatestVersion}");
                    terminal.WriteLine("");
                    await terminal.PressAnyKey();
                    return;
                }

                // Update local state
                _updateAvailable = true;
                _latestVersion = checker.LatestVersion;
                _updateCheckComplete = true;

                UIHelper.WriteBoxHeader(terminal, "NEW VERSION AVAILABLE", "bright_yellow");
                terminal.WriteLine("");

                terminal.SetColor("white");
                terminal.WriteLine($"  Current version: {checker.CurrentVersion}");
                terminal.SetColor("bright_green");
                terminal.WriteLine($"  Latest version:  {checker.LatestVersion}");
                terminal.WriteLine("");

                if (!string.IsNullOrEmpty(checker.ReleaseNotes))
                {
                    terminal.SetColor("cyan");
                    terminal.WriteLine("Release Notes:");
                    terminal.SetColor("gray");
                    var notes = checker.ReleaseNotes.Length > 300
                        ? checker.ReleaseNotes.Substring(0, 300) + "..."
                        : checker.ReleaseNotes;
                    notes = notes.Replace("#", "").Replace("*", "").Replace("\r", "");
                    var lines = notes.Split('\n');
                    foreach (var line in lines.Take(8))
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                            terminal.WriteLine($"  {line.Trim()}");
                    }
                    terminal.WriteLine("");
                }

                if (checker.CanAutoUpdate())
                {
                    terminal.SetColor("cyan");
                    terminal.WriteLine("Auto-update is available for your platform!");
                    terminal.WriteLine("");

                    terminal.SetColor("white");
                    terminal.WriteLine("Options:");
                    terminal.WriteLine("  [1] Download and install automatically");
                    terminal.WriteLine("  [2] Open download page in browser");
                    terminal.WriteLine("  [3] Skip for now");
                    terminal.WriteLine("");

                    terminal.SetColor("gray");
                    terminal.Write(Loc.Get("ui.choice"));
                    var choice = await terminal.GetInputAsync("");

                    switch (choice)
                    {
                        case "1":
                            await PerformAutoUpdate(checker);
                            break;
                        case "2":
                            checker.OpenDownloadPage();
                            terminal.SetColor("green");
                            terminal.WriteLine("");
                            terminal.WriteLine("Opening download page in browser...");
                            await terminal.PressAnyKey();
                            break;
                        default:
                            terminal.SetColor("gray");
                            terminal.WriteLine("Update skipped.");
                            await terminal.PressAnyKey();
                            break;
                    }
                }
                else
                {
                    terminal.SetColor("white");
                    terminal.WriteLine($"Download: {checker.ReleaseUrl}");
                    terminal.WriteLine("");

                    terminal.SetColor("cyan");
                    terminal.Write("Open download page in browser? (Y/N): ");

                    if (await terminal.AskYesNoAsync(""))
                    {
                        checker.OpenDownloadPage();
                        terminal.SetColor("green");
                        terminal.WriteLine("");
                        terminal.WriteLine("Opening download page in browser...");
                    }
                    await terminal.PressAnyKey();
                }
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Error checking for updates: {ex.Message}");
                DebugLogger.Instance.LogError("SYSOP", $"Update check failed: {ex.Message}");
                await terminal.PressAnyKey();
            }
        }

        private async Task PerformAutoUpdate(VersionChecker checker)
        {
            terminal.WriteLine("");
            terminal.SetColor("yellow");
            terminal.WriteLine("Downloading update...");
            terminal.WriteLine("");

            terminal.SetColor("white");
            var lastProgress = 0;

            var success = await checker.DownloadAndInstallUpdateAsync(progress =>
            {
                if (progress >= lastProgress + 10 || progress == 100)
                {
                    int filled = progress / 5;
                    int empty = 20 - filled;
                    string bar = GameConfig.ScreenReaderMode
                        ? new string('#', filled) + new string('-', empty)
                        : new string('█', filled) + new string('░', empty);
                    terminal.Write($"\r  [{bar}] {progress}%   ");
                    lastProgress = progress;
                }
            });

            terminal.WriteLine("");
            terminal.WriteLine("");

            if (success)
            {
                UIHelper.WriteBoxHeader(terminal, "UPDATE DOWNLOADED SUCCESSFULLY", "bright_green");
                terminal.WriteLine("");
                terminal.SetColor("white");
                terminal.WriteLine("The game will now close and update automatically.");
                terminal.WriteLine("All players will be disconnected briefly during the update.");
                terminal.WriteLine("");

                DebugLogger.Instance.LogWarning("SYSOP", $"SysOp initiated auto-update to version {checker.LatestVersion}");

                terminal.SetColor("yellow");
                await terminal.PressAnyKey("Press Enter to close the game and apply the update...");

                Environment.Exit(0);
            }
            else
            {
                terminal.SetColor("red");
                terminal.WriteLine($"Download failed: {checker.DownloadError}");
                terminal.WriteLine("");

                terminal.SetColor("gray");
                terminal.Write("Would you like to open the download page instead? (Y/N): ");

                if (await terminal.AskYesNoAsync(""))
                {
                    checker.OpenDownloadPage();
                    terminal.SetColor("green");
                    terminal.WriteLine("");
                    terminal.WriteLine("Opening download page in browser...");
                }

                await terminal.PressAnyKey();
            }
        }

        #endregion

        #region Recovery

        private async Task ShowRecoveryMenu()
        {
            bool done = false;
            while (!done)
            {
                terminal.ClearScreen();
                ShowSysOpHeader("Recovery");
                terminal.WriteLine("");

                // Find database backups
                var dbPath = BBS.DoorMode.OnlineDatabasePath;
                var dbDir = Path.GetDirectoryName(dbPath) ?? ".";
                var dbName = Path.GetFileNameWithoutExtension(dbPath);
                var dbExt = Path.GetExtension(dbPath);
                bool dbExists = File.Exists(dbPath);

                terminal.SetColor("bright_cyan");
                terminal.WriteLine(" Database:");
                if (dbExists)
                {
                    var dbInfo = new FileInfo(dbPath);
                    terminal.SetColor("white");
                    terminal.WriteLine($"   Active: {dbPath}");
                    terminal.SetColor("gray");
                    terminal.WriteLine($"   Size: {dbInfo.Length / 1024:N0} KB  Modified: {dbInfo.LastWriteTime:yyyy-MM-dd HH:mm:ss}");
                }
                else
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine($"   No database found at: {dbPath}");
                }
                terminal.WriteLine("");

                // List available backups
                var backups = new List<(int num, string path, FileInfo info)>();
                for (int i = 1; i <= 10; i++)
                {
                    var bkPath = Path.Combine(dbDir, $"{dbName}_backup_{i}{dbExt}");
                    if (File.Exists(bkPath))
                        backups.Add((i, bkPath, new FileInfo(bkPath)));
                }

                terminal.SetColor("bright_cyan");
                terminal.WriteLine(" Available Backups:");
                if (backups.Count == 0)
                {
                    terminal.SetColor("yellow");
                    terminal.WriteLine("   No backups found. Backups are created automatically before updates.");
                }
                else
                {
                    foreach (var bk in backups)
                    {
                        terminal.SetColor("white");
                        terminal.Write($"   [{bk.num}] backup_{bk.num}");
                        terminal.SetColor("gray");
                        terminal.WriteLine($"  {bk.info.Length / 1024:N0} KB  {bk.info.LastWriteTime:yyyy-MM-dd HH:mm:ss}");
                    }
                }
                terminal.WriteLine("");

                // Create backup now option
                terminal.SetColor("bright_cyan");
                terminal.WriteLine(" Actions:");
                SysOpMenuRow(("B", "Backup Now"));
                if (backups.Count > 0)
                    SysOpMenuRow(("R", "Restore Backup"));
                terminal.SetColor("darkgray"); terminal.Write("[");
                terminal.SetColor("bright_yellow"); terminal.Write("Q");
                terminal.SetColor("darkgray"); terminal.Write("]");
                terminal.SetColor("white"); terminal.WriteLine("Back");
                terminal.WriteLine("");

                terminal.SetColor("gray");
                terminal.Write(Loc.Get("ui.choice"));
                var choice = (await terminal.GetInputAsync("")).Trim().ToUpper();

                switch (choice)
                {
                    case "B":
                        await CreateManualBackup(dbPath, dbDir, dbName, dbExt);
                        break;
                    case "R":
                        if (backups.Count > 0)
                            await RestoreBackup(dbPath, dbDir, dbName, dbExt, backups);
                        break;
                    case "Q":
                        done = true;
                        break;
                }
            }
        }

        private async Task CreateManualBackup(string dbPath, string dbDir, string dbName, string dbExt)
        {
            if (!File.Exists(dbPath))
            {
                terminal.SetColor("red");
                terminal.WriteLine("  No database to backup.");
                await terminal.PressAnyKey();
                return;
            }

            try
            {
                // Use the same rotation logic as the auto-updater
                VersionChecker.Instance.CreateDatabaseBackup();

                terminal.SetColor("bright_green");
                terminal.WriteLine("");
                terminal.WriteLine("  Database backed up successfully!");
                terminal.SetColor("gray");
                terminal.WriteLine($"  Saved to: {dbName}_backup_1{dbExt}");
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"  Backup failed: {ex.Message}");
            }
            await terminal.PressAnyKey();
        }

        private async Task RestoreBackup(string dbPath, string dbDir, string dbName, string dbExt,
            List<(int num, string path, FileInfo info)> backups)
        {
            terminal.SetColor("yellow");
            terminal.WriteLine("");
            terminal.Write("  Enter backup number to restore (1-" + backups.Max(b => b.num) + "): ");
            var input = (await terminal.GetInputAsync("")).Trim();

            if (!int.TryParse(input, out int backupNum))
                return;

            var selected = backups.FirstOrDefault(b => b.num == backupNum);
            if (selected.path == null)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"  Backup #{backupNum} not found.");
                await terminal.PressAnyKey();
                return;
            }

            // Confirm
            terminal.SetColor("red");
            terminal.WriteLine("");
            terminal.WriteLine("  *** WARNING ***");
            terminal.SetColor("yellow");
            terminal.WriteLine($"  This will replace the active database with backup_{backupNum}.");
            terminal.WriteLine($"  Backup date: {selected.info.LastWriteTime:yyyy-MM-dd HH:mm:ss}");
            terminal.WriteLine($"  The current database will be saved as backup_0 first.");
            terminal.WriteLine("");
            terminal.SetColor("red");
            terminal.Write("  Type YES to confirm: ");
            var confirm = (await terminal.GetInputAsync("")).Trim();

            if (confirm != "YES")
            {
                terminal.SetColor("gray");
                terminal.WriteLine("  Restore cancelled.");
                await terminal.PressAnyKey();
                return;
            }

            try
            {
                // Save current DB as backup_0 (safety net)
                var safetyPath = Path.Combine(dbDir, $"{dbName}_backup_0{dbExt}");
                if (File.Exists(dbPath))
                    File.Copy(dbPath, safetyPath, overwrite: true);

                // Copy the selected backup over the active database
                File.Copy(selected.path, dbPath, overwrite: true);

                terminal.SetColor("bright_green");
                terminal.WriteLine("");
                terminal.WriteLine($"  Database restored from backup_{backupNum}!");
                terminal.SetColor("yellow");
                terminal.WriteLine("  The game server must be restarted for changes to take effect.");
                terminal.SetColor("gray");
                terminal.WriteLine($"  Previous database saved as: {dbName}_backup_0{dbExt}");

                DebugLogger.Instance.LogInfo("RECOVERY", $"Database restored from backup_{backupNum} by sysop");
            }
            catch (Exception ex)
            {
                terminal.SetColor("red");
                terminal.WriteLine($"  Restore failed: {ex.Message}");
                DebugLogger.Instance.LogWarning("RECOVERY", $"Database restore failed: {ex.Message}");
            }
            await terminal.PressAnyKey();
        }

        #endregion
    }
}
