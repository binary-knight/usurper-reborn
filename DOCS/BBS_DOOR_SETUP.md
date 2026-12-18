<!-- doc: checked 1.3.19; sources: Scripts/BBS, Console/Bootstrap/Program.cs, Scripts/Core/GameEngine.cs, Scripts/Systems/SysOpConsoleManager.cs, Scripts/Systems/SysOpConfigSystem.cs, Scripts/Systems/OnlineAdminConsole.cs, Scripts/Systems/DebugLogger.cs, Scripts/UI/TerminalEmulator.cs, Scripts/Systems/ServerSettingsRegistry.cs, Scripts/Systems/AccountMail.cs, Scripts/Server/MudServer.cs, scripts-server/updatecheck.sh, scripts-server/updatecheck.ps1 -->
# Usurper Reborn - BBS Door Setup Guide

This guide explains how to configure Usurper Reborn to run as a door game on BBS software like Synchronet, Mystic, EleBBS, WWIV, GameSrv, ENiGMA, or other systems that support DOOR32.SYS drop files.

## Overview

Usurper Reborn supports running as a traditional BBS door game, allowing users to play through telnet/SSH connections managed by BBS software. The game reads user information from standard drop files and communicates via inherited socket handles or standard I/O (stdin/stdout).

> **Note:** This is a native .NET 8.0 application. It does **not** support FOSSIL drivers or DOS-based serial communication. Use socket mode or standard I/O mode instead.

## Quick Start - It Just Works!

The game automatically detects your BBS software and configures itself. Just point it to your DOOR32.SYS:

```
UsurperReborn --door32 <path-to-door32.sys>
```

**Drop file path parameters vary by BBS software:**

| BBS Software | Path Parameter | Example Command |
|--------------|----------------|-----------------|
| Synchronet | `%f` | `UsurperReborn --door32 %f` |
| EleBBS | `*N\door32.sys` | `UsurperReborn --door32 *N\door32.sys` |
| Mystic | temp dir + node | `UsurperReborn --door32 c:\mystic\temp%3\door32.sys` |
| WWIV | `%T` or temp path | `UsurperReborn --door32 %T\door32.sys` |
| GameSrv | configured path | `UsurperReborn --door32 door32.sys` |
| ENiGMA | `{dropFilePath}` | configured via menu.hjson |

## BBS Compatibility

| BBS Software | I/O Mode | Auto-Detected? | Status |
|--------------|----------|----------------|--------|
| **Synchronet** | Standard I/O | Yes (by name) | Fully tested |
| **EleBBS** | Socket | (default) | Fully tested |
| **Mystic BBS (telnet)** | Socket | (default) | Fully tested |
| **Mystic BBS (SSH)** | Standard I/O | Yes (redirected I/O) | Fully tested |
| **WWIV** | Standard I/O | Yes (by name) | Should work |
| **GameSrv** | Standard I/O | Yes (by name) | Should work |
| **ENiGMA½** | Standard I/O | Yes (by name) | Should work |

> **Auto-Detection:** The game uses two methods to auto-detect the correct I/O mode:
> 1. **BBS name** (from DOOR32.SYS line 4): Synchronet, GameSrv, ENiGMA, and WWIV are detected by name
> 2. **Redirected I/O**: If the BBS redirects stdin/stdout (e.g., for SSH or TLS connections), the game automatically uses Standard I/O mode
>
> No special flags needed! The same door configuration works for both telnet and SSH users.

> **Windows Note:** The console window is automatically hidden when running in socket mode. Use `--verbose` to keep it visible for debugging.

## Command Line Options

```
UsurperReborn --door <path>      # Auto-detect drop file type
UsurperReborn --door32 <path>    # Explicitly load DOOR32.SYS
UsurperReborn --doorsys <path>   # Explicitly load DOOR.SYS
UsurperReborn --node <directory> # Search directory for drop files
UsurperReborn --local            # Local testing mode (no BBS)
UsurperReborn --stdio            # Force Standard I/O mode
UsurperReborn --utf8             # Send UTF-8 instead of CP437 in Standard I/O mode
UsurperReborn --screen-reader    # Plain-text accessible mode (no box-drawing/color menus)
UsurperReborn --verbose          # Socket setup lines on stderr, console kept visible
UsurperReborn --sysop-level <n>  # Minimum security level for the SysOp Console (default 100)
UsurperReborn --idle-timeout <m> # Idle disconnect in minutes, 1 to 60 (default 15)
UsurperReborn --help, -h         # Show help
```

### I/O Mode Flags

| Flag | Description |
|------|-------------|
| `--stdio` | Forces Standard I/O mode. Usually not needed - game auto-detects. |
| `--utf8` | In Standard I/O mode, sends and reads UTF-8 instead of CP437. Only for a BBS whose terminal reads UTF-8. See below. |
| `--screen-reader` | Forces plain-text accessible mode: strips box-drawing, decorative Unicode, and color-bracketed menus. On Windows console launches the game also auto-detects a running screen reader (NVDA/JAWS/Narrator); auto-detect is skipped in door modes, so BBS/door sysops offering an accessible entry should pass this flag explicitly. |
| `--verbose` | Writes socket setup lines to stderr and keeps the console window visible on Windows. `-v` does the same after another argument, but as the first argument it prints the version and exits. |

### CP437 Encoding

When BBS stdio mode is auto-detected, the game sets its console output encoding to CP437 so the
box-drawing characters render correctly in SyncTERM / NetRunner and other CP437 terminals. Web
terminal, SSH, and local modes are unaffected. No configuration needed.

CP437 has no Chinese, and it lacks some accented letters (the Hungarian double acute, most accented
capitals). If your callers connect with a terminal that reads UTF-8, add `--utf8` to the door command
and every language shows as written. On a CP437 terminal the flag garbles box-drawing and accents.

### Online-Mode Flags (for sysops running or bridging to an online server)

| Flag | Description |
|------|-------------|
| `--allow-trusted-auth` | Accept the password-free `AUTH:user:type` form from a gateway on the same machine. Off by default (1.3.11): a local BBS gateway or a relay started with `--user` that logs players in without a password needs this flag on the game server. It is accepted only from a loopback connection that sent no PROXY header and no `X-Client:` line. |
| `--auto-provision` | On a trusted (loopback) auth connection, auto-create the account for the given username instead of requiring a separate register step. Used by the local SSH relay / BBS gateway. Needs `--allow-trusted-auth`. |
| `--online --stdio` | Run the game in per-process online mode over stdin/stdout (the "Simple" self-hosted server model; see `DOCS/SERVER_DEPLOYMENT.md`). |
| `--admin <name>` | Gives this account the admin console (`%` on the character screen) in an `--online` process, and admin rights on the MUD server. Repeat for more than one. In an `--online` process, no account is an admin without it. |

Note on the standalone world simulator: a separate `--worldsim` process (`usurper-worldsim.service`)
keeps NPCs active while no one is online. The MUD Server model does not need it: the world sim runs
inside the single `usurper-mud` process. Use the standalone worldsim with the Simple per-process
model, or with BBS doors when the world should keep going while nobody is playing (see
"Optional: 24/7 World Simulator" below).

---

## Synchronet BBS

Synchronet uses `%f` command line specifier for the full drop file path.

### Step 1: Copy Game Files

```
/sbbs/xtrn/usurper/
├── UsurperReborn.exe (or UsurperReborn on Linux)
├── *.dll files
├── Localization/      (language files, required)
└── usurper_online.db  (created on first run)
```

### Step 2: Configure in SCFG

Navigate to: `External Programs` → `Online Programs (Doors)` → `Add`

| Setting | Value |
|---------|-------|
| Name | Usurper Reborn |
| Internal Code | USURPER |
| Start-up Directory | ../xtrn/usurper |
| Command Line | `UsurperReborn --door32 %f` |
| Native Executable | **Yes** |
| Use Shell or New Context | Yes |
| BBS Drop File Type | DOOR32.SYS |
| **I/O Method** | **Standard** or **Standard, WWIV Color** |

> **Important:** I/O Method must be set to Standard, not Socket. The game auto-detects Synchronet.

> **Echo:** Synchronet handles character echo via telnet WILL ECHO negotiation. Players using SyncTERM should ensure local echo is **off** (the default) to avoid seeing double characters.

**Reference:** [Synchronet Door Setup Guide](https://wiki.synchro.net/howto:door:index)

---

## EleBBS

EleBBS co-created the DOOR32.SYS standard and works with socket mode. Use `*N` to represent the node directory.

### Step 1: Copy Game Files

```
C:\ELE\DOORS\USURPER\
├── UsurperReborn.exe
├── *.dll files
├── Localization/      (language files, required)
└── usurper_online.db  (created on first run)
```

### Step 2: Configure Door

```
Door Path    : C:\ELE\DOORS\USURPER\
Door Command : UsurperReborn --door32 *N\door32.sys
Drop File    : Door32.sys
```

The console window hides automatically in socket mode.

### Troubleshooting EleBBS

If the door doesn't connect:
1. Use `--verbose` to see socket setup lines on stderr, and read `logs/debug.log` in the game directory
2. Check line 2 of DOOR32.SYS has a non-zero socket handle
3. Try `--stdio` flag if socket mode fails

**Reference:** [DOOR32.SYS Specification](https://github.com/NuSkooler/ansi-bbs/blob/master/docs/dropfile_formats/door32_sys.txt)

---

## Mystic BBS

Mystic creates drop files in each node's temp directory (e.g., `c:\mystic\temp1\` for node 1). The same door configuration works for both telnet and SSH users - the game auto-detects SSH connections and switches to Standard I/O mode automatically.

**Important Mystic variables:**
- `%3` = Node number (NOT drop file path)
- `%0` = Socket handle
- Drop files are in: `<mystic>\temp<node>\door32.sys`

### Step 1: Copy Game Files

```
/mystic/doors/usurper/
├── UsurperReborn.exe (or UsurperReborn on Linux)
├── *.dll files
├── Localization/      (language files, required)
└── usurper_online.db  (created on first run)
```

### Step 2: Configure Door (D3 command)

In your menu configuration, use the D3 command which creates DOOR32.SYS:

```
Menu Command : D3
Data         : CD<c:\mystic\doors\usurper>UsurperReborn --door32 c:\mystic\temp%3\door32.sys
```

The `CD<path>` helper changes to the door directory before execution.

### SSH Support

No additional configuration needed. When a user connects via SSH, Mystic redirects stdin/stdout through the SSH encryption layer. The game detects this and automatically switches to Standard I/O mode, so all game output is properly encrypted.

**Reference:** [Mystic BBS Wiki - Menu Commands](https://wiki.mysticbbs.com/doku.php?id=menu_commands)

---

## WWIV BBS

WWIV uses `%N` for node number. Drop files are located in temp directories.

**WWIV 5.5+ drop file path:** `\wwiv\e\%N\temp\`
**WWIV 5.3 and earlier:** `\wwiv\temp%N\`

### Step 1: Copy Game Files

```
c:\wwiv\doors\usurper\
├── UsurperReborn.exe
├── *.dll files
├── Localization/      (language files, required)
└── usurper_online.db  (created on first run)
```

### Step 2: Configure Chain

Add a new chain in WWIV:

```
A) Description  : Usurper Reborn
B) Filename     : c:\wwiv\doors\usurper\UsurperReborn --door32 c:\wwiv\e\%N\temp\door32.sys
...
K) Exec Mode    : STDIO
```

> **Important:** Set Exec Mode to STDIO. The game auto-detects WWIV.

**Reference:** [WWIV BBS Doors Documentation](https://docs.wwivbbs.org/en/latest/chains/doors/)

---

## GameSrv

GameSrv is Rick Parrish's C# door game server. It generates DOOR32.SYS automatically.

### Configuration

Edit your door configuration in GameSrv:

```ini
[Usurper]
Name=Usurper Reborn
Command=UsurperReborn
Parameters=--door32 door32.sys
Native=True
```

The game auto-detects GameSrv and uses Standard I/O mode.

**Reference:** [GameSrv on GitHub](https://github.com/rickparrish/GameSrv)

---

## ENiGMA½ BBS

ENiGMA uses the `abracadabra` module for doors with variables like `{dropFilePath}` and `{node}`.

> **Note:** ENiGMA does not support direct DOOR32.SYS socket descriptor sharing due to Node.js limitations, but Standard I/O works.

### Configuration (menu.hjson)

```hjson
usurperReborn: {
    desc: Usurper Reborn
    module: abracadabra
    config: {
        name: Usurper Reborn
        dropFileType: DOOR32
        cmd: /path/to/usurper/UsurperReborn
        args: [
            "--door32", "{dropFilePath}"
        ]
        io: stdio
    }
}
```

The game auto-detects ENiGMA and uses Standard I/O mode.

**Reference:** [ENiGMA½ Local Doors Documentation](https://nuskooler.github.io/enigma-bbs/modding/local-doors.html)

---

## DOOR32.SYS Format Reference

```
2                           Line 1:  Comm type (0=local, 1=serial, 2=telnet)
1234                        Line 2:  Socket handle
38400                       Line 3:  Baud rate
Synchronet BBS v3.19        Line 4:  BBS software name (used for auto-detection)
42                          Line 5:  User record number
John Smith                  Line 6:  User's real name
CyberKnight                 Line 7:  User's alias/handle
100                         Line 8:  Security level
60                          Line 9:  Time remaining (minutes)
1                           Line 10: Emulation (0=ASCII, 1=ANSI, 2=Avatar, 3=RIP)
1                           Line 11: Node number
```

---

## Testing Locally

### Create a test DOOR32.SYS:
```
0
0
0
Test BBS
1
Test User
TestPlayer
100
999
1
1
```

### Run:
```bash
UsurperReborn --door32 door32.sys
```

Or use local mode (no drop file):
```bash
UsurperReborn --local
```

---

## Character Echo Configuration

**Important:** In Standard I/O mode (Synchronet, WWIV, GameSrv, ENiGMA, Mystic over SSH) Usurper Reborn does **not** echo typed characters back to the user. Your BBS software must handle character echo. In socket mode (EleBBS, Mystic over telnet) the game echoes typed characters itself.

Most BBS software handles this automatically via telnet's WILL ECHO negotiation (characters typed by the user are echoed back by the BBS before they reach the door). If players report seeing no characters when they type, or seeing double characters, check these settings:

| BBS Software | Echo Setting | Notes |
|--------------|-------------|-------|
| **Synchronet** | Automatic (telnet WILL ECHO) | No configuration needed. SyncTERM users should ensure local echo is **off** in their terminal (it's off by default). |
| **EleBBS** | Automatic (telnet WILL ECHO) | No configuration needed. |
| **Mystic** | Automatic | No configuration needed for telnet or SSH. |
| **WWIV** | Automatic (STDIO mode) | WWIV handles echo in STDIO mode. |
| **GameSrv** | Automatic (STDIO mode) | GameSrv handles echo in STDIO mode. |
| **ENiGMA½** | Automatic (STDIO mode) | ENiGMA handles echo in STDIO mode. |

### If Players See No Characters When Typing

The BBS is not echoing input. Check:
1. Telnet WILL ECHO is enabled in your BBS telnet server settings
2. The terminal client's local echo is turned **on** as a workaround
3. Try a different terminal client (SyncTERM, NetRunner, mTelnet)

### If Players See Double Characters (e.g., "dd" when pressing "d")

Both the BBS and the terminal client are echoing. Fix:
1. Turn **off** local echo in the terminal client (SyncTERM: File → Properties → uncheck "Local Echo")
2. Or check your BBS telnet settings: most should have WILL ECHO enabled by default

---

## Troubleshooting

### Logs and Verbose Mode

Every door launch writes to `logs/debug.log` in the game directory:
- The drop file it loaded, the user, the connection type and socket handle
- The BBS it detected and the I/O mode it chose
- Errors (these also go to stderr)

Add `--verbose` for the socket setup steps as well, written to stderr as `[SOCKET]` lines:

```bash
UsurperReborn --door32 door32.sys --verbose
```

### Common Issues

#### Drop file not read (the game starts in local console mode)
- `logs/debug.log` shows `Error loading DOOR32.SYS` (or `Error loading DOOR.SYS`; with `--door` or `--node`, `Could not parse drop file`)
- When the drop file cannot be read, the game does not start the door: it starts its local console mode instead
- Verify the drop file exists at the specified path
- Check file permissions
- On Linux, check case sensitivity (`door32.sys` vs `DOOR32.SYS`)

#### "Socket I/O failed"
- The game prints `Socket I/O failed. Try using --stdio flag for Standard I/O mode.` on stderr, then falls back to Standard I/O by itself
- If the fallback shows nothing, set the BBS to pass stdin/stdout (Standard I/O) and add `--stdio`
- Verify your BBS is passing socket handles correctly
- Check the socket handle (line 2) is non-zero for telnet connections

#### No output / garbled text
- Ensure terminal emulation is ANSI
- Set "Native Executable" to Yes
- Try `--stdio` flag

#### Output shows on server console but not remotely
- **Synchronet/WWIV/GameSrv/ENiGMA:** Should auto-detect. If not, add `--stdio`
- **EleBBS:** Socket mode should work. Use `--verbose` to debug.
- **Mystic (telnet):** Socket mode should work automatically.
- **Mystic (SSH):** Auto-detects redirected I/O and switches to Standard I/O mode.
- Verify BBS I/O Method matches expected mode

#### "Bad packet length" error on SSH
- This means raw data is being written to the SSH socket, bypassing encryption
- The game should auto-detect SSH via redirected I/O. If not, add `--stdio`
- Do NOT use socket mode with SSH connections

---

## Platform Notes

### Windows
- Use `UsurperReborn.exe`
- Self-contained builds don't require .NET runtime
- Console auto-hides in socket mode
- Both x64 and x86 builds available

### Linux
- Use `./UsurperReborn`
- Set executable permission: `chmod +x UsurperReborn`
- Drop file names may be lowercase: given a directory, the game tries `door32.sys`, `DOOR32.SYS`, `door.sys` and `DOOR.SYS`

### macOS
- Use `./UsurperReborn`
- Apple Silicon (ARM64) supported: `-r osx-arm64`

---

## SysOp Administration Console

SysOps with security level 100 or higher can access an in-game administration console to manage the game on their BBS. Only the security level from the drop file counts: a caller's name never opens it.

### Accessing the Console

When you connect to the door as a SysOp (security level 100+), the character selection screen shows an extra choice, `[%] SysOp Console`, below your character slots.

Press `%` to open the SysOp Console, or pick a character to continue to the normal game.

> **Note:** The SysOp Console is accessible BEFORE any player saves are loaded. This allows SysOps to manage the game, reset data, delete players, and apply updates without any game state interference.

### Available Functions

A door runs in online mode, so the console is the online one:

| Category | Keys and functions |
|----------|--------------------|
| **Players** | `1` List/Edit, `2` Ban, `3` Unban, `4` Delete, `P` Pardon |
| **Settings** | `5` Difficulty, `6` MOTD, `I` Idle timeout, `T` Theme, `E` Telemetry question on or off, `O` Online play on or off, `S` Online server address |
| **Monitoring** | `7` Online players, `8` Stats, `K` Kick, `D` Debug log, `N` NPCs |
| **World** | `V` News, `C` Clear news, `B` Broadcast, `R` Recovery |
| **Updates** | `U` Check for and install an update (marked with a star when one is available) |
| **Reset** | `W` Wipe: deletes all characters, world state, news and messages; accounts stay. Asks for confirmation and cannot be undone |

### Security Level Threshold

The default SysOp security level is 100, which is standard for most BBS software. The game reads the security level from:
- **DOOR32.SYS**: Line 8
- **DOOR.SYS**: Line 16

**Configuring the threshold:**

Different BBS software uses different security levels for SysOps. You can configure the threshold via command line:

```bash
UsurperReborn --door %f --sysop-level 90
```

A door runs in online mode, which does not read `sysop_config.json`, so put `--sysop-level` in the door command for every launch.

### Configuration Persistence

A door runs in online mode, where `sysop_config.json` is neither read nor written. The MOTD, the four difficulty multipliers, the idle timeout, online play and the telemetry question (`E`) are saved in the shared SQLite database when you change them, so every node and every later launch uses them. Theme and online server address changes apply to your own door session only.

`--idle-timeout` on the door command beats the saved idle timeout: while it is there, the console shows the value in force and does not offer a change. `--sysop-level` is never saved; put it in the door command for every launch.

---

## BBS Online Mode (Shared World)

**BBS door mode automatically enables online/multiplayer mode.** All callers share the same NPCs, economy, king, chat, PvP arena, and news feed. No extra flags needed.

### How It Works

BBS doors use a shared SQLite database instead of file-based saves. All callers read/write to the same database, so changes one player makes (killing an NPC, becoming king, posting chat) are immediately visible to others.

The **world simulator** runs automatically inside player sessions (no separate process needed). When the first player connects, their session starts the world sim. When they disconnect, the next player's session takes over. NPCs level up, form relationships, get married, have children, and age while players are connected. When nobody's online, the world pauses (just like the original 1993 Usurper).

### Quick Setup

**Just use your normal door command**: online mode is automatic:

| BBS Software | Door Command |
|--------------|-------------|
| Synchronet | `UsurperReborn --door32 %f` |
| EleBBS | `UsurperReborn --door32 *N\door32.sys` |
| Mystic | `UsurperReborn --door32 /mystic/temp%3/door32.sys` |
| WWIV | `UsurperReborn --door32 %T\door32.sys` |
| GameSrv | `UsurperReborn --door32 door32.sys` |
| ENiGMA | `"--door32", "{dropFilePath}"` |

> **Note:** Existing commands with `--online` still work: the flag is accepted for backwards compatibility.

The database (`usurper_online.db`) is created automatically in the game directory. The world simulator starts automatically in the first player's session. **No background processes, no database setup, no services to configure.**

> **Custom database path:** Use `--db <path>` if you want the database somewhere other than the game directory.

### What Players Get in Online Mode

All multiplayer features activate automatically:

| Feature | Description |
|---------|-------------|
| **Shared NPCs** | All NPCs are shared: relationships, marriages and deaths persist across all players |
| **Shared Economy** | King, treasury, taxes, shops affect everyone |
| **Chat** | `/say` (broadcast), `/tell <name>` (private), `/who` (online players), `/news` (world events) |
| **PvP Arena** | Challenge other players to combat (level 5+, max 5 fights/day) |
| **News Feed** | Real-time events: level ups, boss kills, marriages, deaths, births |
| **While You Were Gone** | Login summary of what happened since last session |
| **Dormitory Sleep** | Players who disconnect are registered as sleeping (protects their state) |
| **Living World** | NPCs age, marry, have children, die of old age: the world evolves while players are online |

### Authentication

**No extra passwords needed.** BBS Online mode trusts your BBS's authentication. The player name from DOOR32.SYS/DOOR.SYS becomes their online identity automatically. Players do NOT see an in-game login screen; they go straight to their character.

### Password reset by email (optional)

This does not apply to a door. The BBS logs the player in, so the game asks for no password in a door, and it shows no forgot password choice, no email question, no Email menu and no change password choice there, whatever the mail setting.

Password reset by email belongs to a self hosted game server (the MUD server with its web service). It is off by default; with mail off, players see no forgot choice, no email question and no Email menu, and the website reset pages say that the server does not send mail. To turn it on, set `RESEND_API_KEY` (a Resend API key), `MAIL_FROM` (an address on a domain verified with Resend) and `SITE_URL` (the public address of your website, `http(s)://host[:port]`, default `https://usurper-reborn.net`) in the web service environment and restart the web service; the game follows within 15 seconds. With mail on, the address stays optional for players, and one who gives none is told that only the operator can reset a forgotten password. An operator can always reset a password from the `/admin` page. See `DOCS/SERVER_DEPLOYMENT.md` and `DOCS/DOCKER.md`.

### How the Auto World Simulator Works

The world simulator uses database-level leader election to ensure only one session runs it at a time:

1. When a player connects, their session checks for a worldsim lock in the database
2. If no lock exists (or the lock is stale, heartbeat > 90 seconds old), this session becomes the worldsim host
3. The worldsim runs as a background thread in the host session, sharing NPCs and game state directly
4. The host updates a heartbeat in the database every tick so other sessions know it's active
5. When the host disconnects, the lock is released and the next session to connect takes over
6. When nobody is playing, the world pauses until someone connects

This means the first player to connect gets slightly more responsive NPC behavior (real-time updates from the worldsim), while other concurrent sessions get periodic updates from the database.

### Optional: 24/7 World Simulator

If you want the world to continue evolving even when nobody is playing, you can run a standalone world simulator process. This is **entirely optional**: the auto worldsim handles everything for most setups.

When a standalone worldsim is running, player sessions detect its active heartbeat and skip the auto worldsim.

**Add `--no-worldsim` to your door command to disable auto worldsim when running standalone:**

```
UsurperReborn --no-worldsim --door32 %f
```

#### Linux (systemd)

Create `/etc/systemd/system/usurper-worldsim.service`:

```ini
[Unit]
Description=Usurper Reborn World Simulator
After=network.target

[Service]
Type=simple
User=nobody
WorkingDirectory=/path/to/usurper
ExecStart=/path/to/usurper/UsurperReborn --worldsim --sim-interval 30 --npc-xp 1.0
Restart=always
RestartSec=10

[Install]
WantedBy=multi-user.target
```

```bash
sudo systemctl daemon-reload
sudo systemctl enable usurper-worldsim
sudo systemctl start usurper-worldsim
```

#### Windows

Run in a separate console window, or use [NSSM](https://nssm.cc/) as a Windows service:

```cmd
nssm install UsurperWorldSim "C:\BBS\Doors\Usurper\UsurperReborn.exe" "--worldsim --sim-interval 30 --npc-xp 1.0"
nssm set UsurperWorldSim AppDirectory "C:\BBS\Doors\Usurper"
nssm start UsurperWorldSim
```

#### World Simulator Options

| Flag | Default | Description |
|------|---------|-------------|
| `--sim-interval <sec>` | 60 | How often the world ticks (seconds), at least 10. Lower = more active world. |
| `--npc-xp <mult>` | 5.0 | NPC XP gain multiplier, 0.01 to 10.0. |
| `--save-interval <min>` | 5 | How often world state is saved to database. |

### Database Location

By default, the database is created as `usurper_online.db` in the same directory as the executable. This happens automatically on first run: no manual setup needed.

If you use `--db <path>` to put the database elsewhere, use the **same path** on both the door command and any standalone world simulator. Ensure the directory exists and the game process has write permissions.

For multi-node BBSes, all nodes use the same database file; SQLite handles concurrent access via WAL mode.

### Migrating from Single-Player to Online

Existing single-player BBS saves (JSON files in `Saves/`) are **not** automatically migrated. When a player first connects in online mode, they'll create a new character. If you need to preserve player progress, contact the community for migration assistance.

### Troubleshooting BBS Online Mode

#### Players can't see each other's changes
- Verify all nodes use the exact same `--db` path (or both use the default)
- Check `logs/debug.log` in the game directory: the session hosting the world sim logs `Acquired worldsim lock`, the others `Another session is hosting the world simulator`

#### "Previous session disconnected."
- The previous session didn't disconnect cleanly. The new login clears it and continues; nothing to do.

#### World seems dead (no NPC activity)
- Check `logs/debug.log`: one session should show `Acquired worldsim lock`
- If using standalone `--worldsim`, check it's running: `systemctl status usurper-worldsim`

#### Database locked errors
- SQLite WAL mode handles multiple readers, but only one writer at a time
- If using standalone `--worldsim`, ensure only one instance is running per database

---

## Multi-Node Support

Each node automatically gets its own:
- Drop file (handled by BBS)
- A player record in the shared database, keyed by the username from the drop file

---

## Save File Location

Every door launch (`--door`, `--door32`, `--doorsys`, `--node`) runs in online mode, so all player data is stored in the shared SQLite database: `usurper_online.db` next to the executable, or the path given with `--db`.

---

## Support

- **Discord**: https://discord.gg/EZhwgDT6Ta
- **GitHub Issues**: https://github.com/binary-knight/usurper-reborn/issues

## Automatic Updates

Usurper Reborn includes update check scripts that can be run manually or via cron/Task Scheduler to keep the game up to date automatically. The scripts check GitHub Releases for new versions, back up the current installation, and extract the update.

### Linux (cron)

Copy `updatecheck.sh` to your install directory and make it executable:

```bash
cp scripts-server/updatecheck.sh /opt/usurper/
chmod +x /opt/usurper/updatecheck.sh
```

Run manually:

```bash
# Check and update if available
/opt/usurper/updatecheck.sh

# Check only (don't install)
/opt/usurper/updatecheck.sh --check-only

# Force re-download
/opt/usurper/updatecheck.sh --force
```

Set up a daily cron job (checks at 3am):

```bash
sudo crontab -e
# Add this line:
0 3 * * * /opt/usurper/updatecheck.sh >> /var/log/usurper-update.log 2>&1
```

Environment variables for custom installations:

| Variable | Default | Description |
|----------|---------|-------------|
| `USURPER_DIR` | `/opt/usurper` | Game install directory |
| `USURPER_BACKUP_DIR` | `/opt/usurper/backups` | Backup storage directory |
| `USURPER_SERVICE` | `usurper-mud` | Systemd service to restart |
| `USURPER_SSH_SERVICE` | `sshd-usurper` | SSH service to restart |

The script automatically:
- Detects the current version from `version.txt`
- Downloads the Linux-x64 release asset from GitHub
- Creates a timestamped `.tar.gz` backup of the install in the `backups/` folder, leaving out backups, logs, saves and database files (keeps last 5)
- Stops `usurper-mud` and `sshd-usurper` services
- Extracts the update and restarts services

### Windows (Task Scheduler)

Copy `updatecheck.ps1` to your game directory. Run manually from PowerShell:

```powershell
# Check and update if available
.\updatecheck.ps1

# Check only
.\updatecheck.ps1 -CheckOnly

# Custom install directory
.\updatecheck.ps1 -InstallDir "C:\sbbs\xtrn\usurper"

# Force update
.\updatecheck.ps1 -Force
```

Set up Task Scheduler for daily checks:

1. Open **Task Scheduler** and create a new task
2. **Trigger**: Daily at 3:00 AM
3. **Action**: Start a program
   - Program: `powershell.exe`
   - Arguments: `-ExecutionPolicy Bypass -File "C:\path\to\updatecheck.ps1"`
4. **Settings**: Run whether user is logged on or not

The script automatically:
- Detects platform (x64 or x86)
- Downloads the correct release asset from GitHub
- Creates a backup zip of the current binary
- Stops any running UsurperReborn process
- Extracts the update and writes `version.txt`

### Exit Codes

Both scripts use the same exit codes:

| Code | Meaning |
|------|---------|
| 0 | Updated successfully (with `--check-only` or `-CheckOnly`: an update is available) |
| 1 | Already up to date |
| 2 | Error (check log output) |

### Important Notes

- The scripts require internet access to reach GitHub (or the fallback proxy at `usurper-reborn.net`)
- Backups never include save files or databases (the Windows backup holds only the game binary and DLL)
- On Linux, the script needs `sudo` access to restart systemd services
- The Linux script stops and starts `USURPER_SERVICE` and `USURPER_SSH_SERVICE` (default `usurper-mud` and `sshd-usurper`) only when the host has them. On a BBS host without those services it names each skipped one on stderr, installs the update and exits 0
- On Windows, the script kills any running `UsurperReborn.exe` process before updating
- The `version.txt` file in the install directory is used to track the current version

## References

- [DOOR32.SYS Specification](https://github.com/NuSkooler/ansi-bbs/blob/master/docs/dropfile_formats/door32_sys.txt)
- [Synchronet Door Setup Guide](https://wiki.synchro.net/howto:door:index)
- [Mystic BBS Wiki](https://wiki.mysticbbs.com/doku.php?id=menu_commands)
- [WWIV BBS Documentation](https://docs.wwivbbs.org/en/latest/chains/doors/)
- [GameSrv on GitHub](https://github.com/rickparrish/GameSrv)
- [ENiGMA½ Documentation](https://nuskooler.github.io/enigma-bbs/modding/local-doors.html)

---

*Usurper Reborn is a faithful recreation of the classic 1993 BBS door game by Jakob Dangarden.*
