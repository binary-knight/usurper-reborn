---
title: Accounts and character slots
path: /wiki/en/getting-started/accounts/
checked: 1.3.26
sources: Scripts/Core/GameEngine.cs, Scripts/Core/GameConfig.cs, Scripts/Systems/SqlSaveBackend.cs, Scripts/Server/MudServer.cs, Scripts/Server/RelayClient.cs, Scripts/Systems/OnlinePlaySystem.cs, Scripts/Systems/CharacterCreationSystem.cs, Scripts/Systems/EndingsSystem.cs, Scripts/Locations/PantheonLocation.cs, Scripts/Locations/ArenaLocation.cs, Scripts/BBS/DoorMode.cs, Scripts/Systems/SysOpConfigSystem.cs, Scripts/Systems/ServerSettingsRegistry.cs, Scripts/Systems/TelemetryPrompt.cs, Scripts/Systems/SysOpConsoleManager.cs, README.md, web/index.html
history: 1.3.26 | none
history: 1.3.25 | none
history: 1.3.24 | A character's save list shows its emergency saves too.
history: 1.3.23 | none
history: 1.3.22 | none
history: 1.3.21 | none
history: 1.3.20 | A BBS door's SysOp console saves the message of the day, the four multipliers, the idle timeout and online play for all its nodes.
history: 1.3.19 | none
history: 1.3.18 | A BBS operator can start a Standard I/O door with --utf8, and an admin's character edit is refused when the character has a newer save.
history: 1.3.17 | Group invites to an alt character no longer say it is offline, and an alt gets broadcasts and notices.
history: 1.3.16 | none
history: 1.3.15 | none
history: 1.3.14 | none
history: 1.3.13 | none
history: 1.3.12 | none
history: 1.3.11 | The game server requires a password on connections forwarded through a proxy and accepts a forwarded client address only from a local connection, and password-free relay logins are off unless the server is started with --allow-trusted-auth.
history: 1.3.10 | Starting over, which deletes your main character, is listed apart in red at the foot of the local menu and names the character.
history: 1.3.9 | The browser, MUD client and SSH login screens show a purple border and title, a green menu and a red Quit, and the SSH gateway no longer shows its relay startup lines.
history: 1.3.8 | Loading a single-player character now starts clean, with no story, companions, party, faction or memories left from the character played before it, and the SSH relay keeps the game's last lines when its input ends first.
history: 1.3.7 | none
history: 1.3.6 | none
history: 1.3.5 | none
history: 1.3.4 | New passwords need at least 8 characters, and on a server that sends mail an account can keep a confirmed email address and reset a forgotten password with a link sent to it.
history: 1.3.3 | none
history: 1.3.2 | A save that carries its base stats keeps them when it loads, and a save with nothing equipped loads with nothing equipped.
history: 1.3.1 | none
history: 1.3.0 | Online Play in the standalone game saves a login token in place of your password when you choose to stay logged in, asks before the login is sent, and checks the server's identity key over SSH.
history: 1.2.7 | The game can ask once whether to share combat data: single-player and Steam at start, BBS and server players after login when the operator allows it, and Preferences has a Share combat data line to change the answer.
history: 1.2.6 | An unknown username and a wrong password get the same login message, a banned account sees its ban only after the right password, a refused registration counts toward the login throttle, and new character names cannot contain < > & or a double quote.
history: 1.2.5 | The SSH login screen gains G to change its language, and the default message of the day and the idle warning show in your language.
---
How you sign in, how many characters you can keep, and what you can set before you enter the game. Single-player, online and BBS play each handle this differently. For where to connect, see [ways to play](/wiki/en/getting-started/connections/).

## Online accounts

An online account is a username and a password kept by the game server. The browser, MUD client and SSH paths end at the same login screen, with four choices: L to log in, R to register, G to change the language of the login screen, and Q to quit.

- **Browser and MUD clients.** The Play buttons in the [website's Play section](/#connect) open the play page at /play/, a browser terminal, in a new tab. A MUD client such as Mudlet, MUSHclient or TinTin++ connects to the game port directly and gets the same login screen, with GMCP data when the client asks for it. A client that reports a screen reader terminal type gets the plain text version of the screen. On a server that sends mail, this screen adds F (Forgot password) after a failed login; see [forgotten passwords](#forgotten-passwords).
- **SSH.** The SSH gateway uses one shared gateway login, published with the connection instructions. It is not your account. After it, a login screen with the same L, R, G and Q choices asks for your own username and password. Its G changes the language of these login screens only; it is not saved to an account registered there.
- **The standalone game.** O (Online Multiplayer) on the main menu offers the official server or a server address and port you type in. Its own login menu has L, R and Q, and uses the language the game is already set to. When the server can keep you logged in, the game asks "Stay logged in on this computer?" after you type your username and password and before the login is sent: Y, N, or D to stop asking. See [staying logged in](#staying-logged-in).

Registration rules:

- The username is 2 to 20 characters: letters, numbers, spaces, hyphens and underscores. It must not already exist, in any capitalization.
- The password is at least 8 characters and cannot contain a colon. You type it twice. A password set before 1.3.4 that is shorter still logs in; the 8 character rule applies to every new password.
- On a server that sends mail, registering on the browser and MUD client screen then asks for an email address. It is optional: Enter skips it, and without an address a forgotten password can only be reset by the server's operator.
- The server limits how many accounts one network address can create and slows repeated failed logins. A refused registration (a taken name or a rejected password) counts as a failed login, and an address that is being slowed cannot register until the wait is over.

A login with an unknown username and a login with a wrong password get the same message: "Player doesn't exist or wrong password." Some login screens add a row saying that R registers a new account. A banned account sees its ban notice only after the right password.

The language you chose on the login screen is saved to a new account. Online, your screen reader setting and language belong to the account and come back at your next login. Only one connection per account plays at a time: logging in again replaces the older session.

P on the character screen changes your password. It asks for the current one first. A new password ends every saved login of the account.

## Forgotten passwords

An account can keep an email address. The game tells you that the server uses it only for password resets and notices about the account, and that it is never sold or shared, except with the mail service that delivers these messages. All of this needs a server that sends mail; on a server without mail set up there is no F choice, no reset address after a failed login, no email question and no E key.

- **F on the login screen.** After a failed login, the browser and MUD client login screen offers F (Forgot password). It asks for the account name and always gives the same answer, whether or not the account exists: if the account has a confirmed email address, a reset link is on its way, and the link works for 30 minutes. Nothing changes until the link is used. One network address can ask at most five times an hour, and one account or address gets at most three mails an hour; past that the answer is the same and nothing is sent. The SSH login screen and the standalone game's login menu have no F; instead, after a failed login there, the message ends with the website's reset address: https://usurper-reborn.net/account/forgot on the official server, or the forgot page at the site address another server's operator has set.
- **The website.** The page https://usurper-reborn.net/account/forgot asks for the account name or the email address on the account, and gives the same answer as F for every name or address. It works for every account, whichever way you play online. On a server that does not send mail, the website's reset pages say so and send nothing.
- **The reset link.** The link opens a page that asks for the new password twice: at least 8 characters, no colon. Saving it ends every saved login of the account and closes the account's open sessions on the game server (browser, MUD client, SSH and the standalone game's Online Play), and a notice that the password changed goes to the address. A game played as a BBS door runs on that BBS, not on the game server, and is not closed. A link works once; a newer request ends the older link, and so does any password change.
- **The address.** A new address is used only after you open the confirmation link sent to it within 24 hours and press Confirm address. The link stops working if the address on the account is changed or removed after you asked. An address already on another account is not moved: the answer is the same, and a notice goes to that address instead. The address is kept with your account, never in your character's save.
- **The one-time question.** An account with no address that was never asked (one made before 1.3.4, or registered over SSH or in the standalone game) is asked once after login, after the combat data question and before the character screen. Enter skips it. Once skipped or answered, it is not asked again.
- **E on the character screen.** E (Email address) shows the address masked, such as `a***@d***.net`, never in full. It adds or changes the address, or removes it, and each asks for your current password first. A new address takes over when its link is opened; until then the old one stays, and then the old one gets a notice of the change. Removing an address sends a notice to it.

## Staying logged in

This applies to O (Online Multiplayer) in the standalone game.

- A yes saves a login token from the server, not your password. The token is kept in your own user folder and is used only for the server and port it came from.
- A token expires after 90 days. It ends at once when the password is changed or reset, or when the account is banned or deleted.
- A password saved by a version before 1.3.0 is used once for its own server and then erased from the disk.
- A server older than 1.3.0 cannot keep you logged in; the game asks for the password there.

Over SSH the game also checks the server's identity key. The official server's key fingerprints ship with the game, and any other key is refused there. For another server the key is remembered on the first connection; if it changes later the connection is refused, and the message names the file and the line to delete if the server's owner confirms the new key.

## Character slots online

Each online account has one main character. Your account name is the main character's save key; during creation you may choose a different display name, or press Enter to use the account name. A new name cannot contain < > & or a double quote; apostrophes are allowed. Names made before 1.2.6 are kept as they are.

An account can also hold one alt character, a second mortal character with its own name, class and progress. The character screen offers M (Create Alt Character) when all of these are true:

- your main character has reached level 25, is an immortal, or has earned the alt slot by ascending earlier;
- the account has no alt yet.

The slot stays open after your god renounces immortality and after New Game Plus. There is only ever one alt; ascending does not add more slots. A main character that is still below level 25 sees the message "You need a character at level 25 or higher, or an immortal, to create an alt character." when pressing M.

What an alt cannot do:

- An alt cannot ascend to godhood. It is refused right after answering Y, before it gives anything up. See [immortals and player-gods](/wiki/en/gods/player-gods/).
- Your main and your alt never meet in the Arena.
- Arena gold won by an alt is capped at 1,000 plus 100 per level of the alt.

An immortal main character keeps slot 1 and is marked [IMMORTAL] on the character screen. Slot 2 is the alt.

## The character screen online

After you log in, the character screen lists your characters with level, class and the time last played, then these keys:

- **1**: Play your main character
- **2**: Play your alt character
- **M**: Create Alt Character, when the slot is open
- **D**: Delete Alt Character
- **N**: Create your main character; with one, start over (shown apart, in red, at the foot of the screen under START OVER)
- **I, H, B, C**: The story so far, Usurper history, the BBS and server list, credits
- **A**: Screen reader mode on or off
- **Z**: Compact mode on or off
- **S**: Spectate a player
- **G**: Language
- **P**: Change password
- **E**: Email address
- **Q**: Quit

Keys appear only when they apply: 2 and D need an alt, M needs an open slot, S and P need a connection to a game server, and E needs a game server that sends mail. Pressing Enter alone plays your main character, or your alt if you only have an alt, or starts creation if you have neither.

N on an account that has a main character warns you, then asks you to type DELETE in capitals. Anything else cancels. The old main character is removed along with its world ties (claimed quests, the King's bounty on it, guild membership, children and queued deliveries), and creation starts at once. An alt is not affected. D asks for DELETE the same way and removes only the alt.

You cannot undo a delete yourself. The server keeps a deleted character's save for 7 days, and within that time only a server admin can restore it. A restore brings back the save, not the world ties removed at deletion.

Screen reader, compact mode and language chosen here apply to the session. A new character takes them on. An existing character loads its own saved screen reader and compact settings, while a language picked on this screen in the same session replaces the character's saved language.

## Single-player

A local game has no account and no login. The main menu offers:

- **S**: Single-player, to choose or create a character
- **O**: Online Multiplayer
- **G**: Game editor
- **I, H, B, C**: The story so far, Usurper history, the BBS and server list, credits
- **A**: Screen reader mode on or off
- **Z**: Compact mode on or off
- **L**: Language
- **Q**: Quit

There is no fixed number of characters. S lists every character saved on this computer, and N creates another under any name not already used (capitalization does not matter) that does not contain < > & or a double quote. With no saves at all, S goes straight to creation. Choosing a character lists its autosaves, manual saves and emergency saves, up to 10, and loads the one you pick. A save the game cannot read is marked and opens a recovery menu instead.

D on a character's save list deletes all of that character's save files after you type DELETE. The game keeps no copy to restore.

Local saves and online characters are separate. Alt characters exist only online. Screen reader mode chosen on the local menu is remembered for the next launch. On Windows, when the game finds a running screen reader at startup it turns screen reader mode on by itself, except inside the WezTerm terminal; the `--screen-reader` launch option always turns it on.

## BBS doors

Through a BBS, the BBS has already signed you in: your BBS username is the account, and there is no game password. A BBS door uses the same character screen as the online game, in a shorter layout that fits 24 line terminals, with the same main and alt rules. The short layout does not list the language key; G still changes the language. O, if the sysop allows it, connects to another server, where you log in with that server's own account.

## The combat data question

From 1.2.7 the game can ask once whether to share combat data to help balance the game. The question itself lists what is sent.

- **Single-player and Steam.** The question comes at start, before the main menu, once per copy of the game. The answer covers every character on that copy.
- **BBS doors and self-hosted servers.** The question comes only when the operator has turned it on; it is off by default. Each player is then asked once after login, after the message of the day and before the character screen. The answer belongs to that account. Deleting a character removes its answer, so the same name is asked again.
- **The official server** keeps the question off.

Only a yes or a no answers: Y or N, or the yes letter of your language that the question shows. Enter alone and any other key ask again. If no answer comes, because the tries ran out or the connection dropped, nothing is stored and the question comes back at the next start or login. A game started with no one at the keyboard is never asked.

To change the answer later, open Preferences with `~` and press U, the Share combat data line, which shows On or Off:

- Off: U asks the question again, and only a yes turns it on.
- On, single-player and Steam: U offers Turn off, or New random id.
- On, BBS door or server: U turns it off at once.

On a BBS door or server the line appears only while the operator allows the question.

## Server and sysop settings

This section is for people who run their own game: a BBS sysop, a private server operator or a single-player owner. No setting, file or flag changes the number of characters per account or the alt slot rules. Those are fixed in the game.

Command line flags:

- `--local`: Local session with no BBS
- `--door`, `--door32`, `--doorsys`, `--node`: Run as a BBS door from a drop file; turns on online mode
- `--online`: Online mode with the shared database (default off)
- `--user <name>`: Account name for the session, for an SSH ForceCommand setup (default in-game login)
- `--db <path>`: Database file (default `usurper_online.db` next to the program)
- `--mud-server`: Run the multiplayer game server
- `--mud-port <port>`: Game server port (default 4000)
- `--mud-relay`: Relay used as the SSH gateway command
- `--admin <name>`: Gives a username full admin rights on the game server, and the admin console in an `--online` process; repeatable (default none)
- `--allow-trusted-auth`: Accepts password-less logins from a gateway on the local machine (default off)
- `--auto-provision`: Creates accounts for password-less logins from the local machine; needs `--allow-trusted-auth` (default off)
- `--sysop-level <n>`: BBS security level that opens the SysOp console (default 100)
- `--idle-timeout <min>`: Idle disconnect, 1 to 60 minutes (default 15)
- `--utf8`: Sends UTF-8 instead of CP437 in Standard I/O door mode, only for a BBS whose terminal reads UTF-8 (default off)
- `--screen-reader`: Start in screen reader mode (default off)
- `--worldsim`, `--no-worldsim`, `--sim-interval`, `--npc-xp`, `--save-interval`: Background world simulation
- `--editor`: Open the game editor

The built-in help, `--help`, lists the door and online flags. Password-less logins are refused unless the server is started with `--allow-trusted-auth`, and then accepted only from the same machine.

A multiplayer server keeps its settings in the game database and the admin dashboard edits them. The settings and defaults:

- Starting resurrections for new characters: default 3, 0 to 99
- Online permadeath: default on
- XP, gold, monster HP and monster damage multipliers: default 1.0, 0.1 to 10.0
- Disable online play: default off
- Idle timeout in minutes: default 15, 1 to 60
- Message of the day: the default greeting, up to 500 characters
- Combat data sharing, the question above (telemetry_prompt, under Privacy): default off

A BBS door keeps these settings in its own database, shared by all its nodes. Its SysOp console changes the message of the day, the four multipliers, the idle timeout and online play there, and turns combat data sharing on or off with E. `--idle-timeout` on the door command beats the saved idle timeout.

A local game that is not in online mode reads `sysop_config.json` from its save folder. Its fields and defaults: message of the day, daily turns 325 (1 to 9999), the four multipliers at 1.0 (0.1 to 10.0), maximum dungeon level 100 (1 to 100), SysOp security level 100 (1 to 255), idle timeout 15, default color theme, disable online play off, screen reader off, and the online server address and port that O offers first. Online and BBS door games skip this file and use the database settings.
