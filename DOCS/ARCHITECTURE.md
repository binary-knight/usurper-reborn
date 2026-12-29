<!-- doc: checked 1.3.24; sources: Scripts, Console/Bootstrap, web, scripts-server, Localization, launchers, electron-client, tools/wiki-build, tools/ci, .github/workflows/ci-cd.yml, .github/workflows/steam.yml, usurper-reloaded.csproj, runtimeconfig.template.json, wezterm.lua -->
# Usurper Reborn -- Architecture Document

> A comprehensive technical reference for the Usurper Reborn codebase, checked against v1.3.24. Section
> version tags below (e.g. "v0.60.7") mark when a subsystem was introduced or last substantially
> revised, not the document date.

**Runtime**: .NET 8.0 LTS | **Language**: C# 12 | **License**: GPL v2

**Repository scale**: 305 C# source files under `Scripts/` (164 in `Scripts/Systems`, 36 in `Scripts/Locations`), 4 more in `Console/` and the repository root, and 430 test files under `Tests/` (not part of the game build), plus the Node web proxy, the wiki build tools, the Electron client and 5-language localization payloads.

This doc is updated per major release. If a section disagrees with the code, the code is the truth and this doc has rotted. Open an issue or PR.

---

## Table of Contents

1. [Entry Points & Execution Modes](#1-entry-points--execution-modes)
2. [Core Game Engine](#2-core-game-engine)
3. [Character Hierarchy](#3-character-hierarchy)
4. [Classes & Specializations](#4-classes--specializations)
5. [Equipment & Inventory](#5-equipment--inventory)
6. [Location System](#6-location-system)
7. [Dungeon System](#7-dungeon-system)
8. [Combat Engine](#8-combat-engine)
9. [Spell & Ability Systems](#9-spell--ability-systems)
10. [Monster System](#10-monster-system)
11. [NPC AI & Behavior](#11-npc-ai--behavior)
12. [World Simulator](#12-world-simulator)
13. [NPC Lifecycle](#13-npc-lifecycle)
14. [Save System & Serialization](#14-save-system--serialization)
15. [MUD Server Architecture](#15-mud-server-architecture)
16. [Online Multiplayer Schema](#16-online-multiplayer-schema)
17. [Server Settings Registry (Admin Tunables)](#17-server-settings-registry)
18. [Permadeath & Resurrection](#18-permadeath--resurrection)
19. [Bot Detection](#19-bot-detection)
20. [GMCP Integration](#20-gmcp-integration)
21. [Group Cooperative Dungeons & Spectator Mode](#21-group--spectator)
22. [Guild System](#22-guild-system)
23. [World Boss Raid System](#23-world-boss-raid-system)
24. [Discord Bridge](#24-discord-bridge)
25. [Story & Narrative Systems](#25-story--narrative-systems)
26. [Quest System](#26-quest-system)
27. [Companion System](#27-companion-system)
28. [Relationship & Family Systems](#28-relationship--family-systems)
29. [Achievement & Statistics](#29-achievement--statistics)
30. [Localization](#30-localization)
31. [Terminal & UI Layer](#31-terminal--ui-layer)
32. [BBS Door Mode](#32-bbs-door-mode)
33. [Steam Integration](#33-steam-integration)
34. [WezTerm Desktop Launcher](#34-wezterm-desktop-launcher)
35. [Electron Graphical Client (Beta)](#35-electron-graphical-client)
36. [Website & Web Proxy](#36-website--web-proxy)
37. [Web Admin Dashboard](#37-web-admin-dashboard)
38. [Server Infrastructure](#38-server-infrastructure)
39. [CI/CD Pipeline](#39-cicd-pipeline)
40. [Configuration & Constants](#40-configuration--constants)
41. [Enums Reference](#41-enums-reference)
42. [File Structure](#42-file-structure)
43. [Key Design Patterns](#43-key-design-patterns)

---

## 1. Entry Points & Execution Modes

**File**: `Console/Bootstrap/Program.cs`

Six distinct execution modes selected by command-line flags:

### Console Mode (default, no flags)
Standard local play. Initializes Steam integration if available, runs `GameEngine.RunConsoleAsync()` -> splash -> version check -> main menu -> save select -> game loop.

### BBS Door Mode (`--door`, `--door32`, `--doorsys`, `--node`)
Runs as a BBS door. Parses DOOR32.SYS / DOOR.SYS drop files, sets up `BBSTerminalAdapter` for socket / stdio I/O, runs `GameEngine.RunBBSDoorMode()` (auto-loads player by BBS username, skips menus). The "BBS door" name is a misnomer at this point: this entry point is also what every MUD session enters through.

### Online / `--online`
Single-instance file-backed multi-user mode (intended for self-hosted BBS sysops). Uses `SqlSaveBackend` against a local SQLite file. Each `--online` BBS gets its own self-contained world.

### MUD Server (`--mud-server --mud-port <port>`)
The canonical multiplayer deployment. One process serves N concurrent player sessions over TCP / SSH-forwarded socket. Backed by SQLite. Hosts `MudServer`, `BotDetectionSystem`, `DiscordBridge`, settings apply-queue poller, idle watchdog, all from the same process.

### MUD Relay (`--mud-relay --mud-port <port>`)
Lightweight client process that connects to a MUD server. The SSH gateway (`sshd-usurper`) launches this with `ForceCommand` so SSH players speak text to the relay, the relay speaks AUTH protocol to the MUD server. Web terminal also reaches the MUD via the relay. When the relay's input ends it shuts its send side (a TCP half close) and goes on writing what the server still sends until the server closes, for at most `RelayClient.StdinEndDrain` (1 second), so the game's last lines are not dropped (1.3.8). On a raw Linux terminal the relay polls for input (`TerminalRawMode.ReadInput`, 1.3.18), so an idle read ends when the server closes the session instead of waiting for another key.

### World Simulator (`--worldsim`)
Headless 24/7 NPC simulation (deprecated since v0.60.0; the MUD server has integrated world sim). Kept for legacy single-server deployments.

### Command-Line Flags (selection)
```
--door <path>              Auto-detect drop file type
--door32 / --doorsys       Explicit drop-file type
--node <dir>               Search directory for drop files
--local                    Local testing (no BBS), routes through RunDoorModeAsync
--stdio                    stdio mode (Synchronet / SSH-piped BBS)
--utf8                     stdio door output in UTF-8 instead of CP437
--online                   --online single-instance multiplayer
--mud-server               Run as multiplayer game server
--mud-relay                Run as relay client (used by sshd-usurper)
--mud-port <N>             Port for server / relay
--admin <username>         Mark this account as admin in the MUD process
--allow-trusted-auth       Accept the password-free AUTH form from local relays (off by default)
--auto-provision           Auto-create accounts for trusted BBS auth (needs --allow-trusted-auth)
--user <username>          Pre-set username (skip auth)
--db <path>                SQLite database path
--worldsim                 Headless simulator (deprecated)
--editor                   Standalone game / save editor (single-player only)
--screen-reader            Force accessible mode (NVDA / JAWS / Narrator)
--electron                 Emit OSC events for the Electron graphical client
--export-wiki <dir>        Write the wiki data export and exit
--verbose                  Verbose debug output (-v as the first argument prints the version)
```

The `--screen-reader` flag has automatic siblings: on Windows, `Console/Bootstrap/Program.cs` calls `AccessibilityDetection.IsScreenReaderActive()` (via `SystemParametersInfo(SPI_GETSCREENREADER, ...)`) and enables the mode if a screen reader is running. Auto-detect is skipped in any door mode and inside WezTerm to avoid host-flag false positives (v0.60.7).

---

## 2. Core Game Engine

**File**: `Scripts/Core/GameEngine.cs`
**Pattern**: Thread-safe singleton via `Lazy<GameEngine>`

### Key Properties
```csharp
public static GameEngine Instance { get; }
public Character? CurrentPlayer { get; set; }
public TerminalEmulator Terminal { get; }
private LocationManager locationManager;
private DailySystemManager dailyManager;
private CombatEngine combatEngine;
private WorldSimulator worldSimulator;
public List<string> DungeonPartyNPCIds { get; }
```

### Game Flow
- **Console**: `RunMainGameLoop()` -> splash -> version check -> `MainMenu()` -> load/create -> game loop
- **BBS / MUD / Online**: `RunBBSDoorMode()` -> auto-load by username -> game loop

### Initialization
- `InitializeGame()` -> reads config, initializes LocationManager, items, monsters, NPCs, levels, guards
- `CreateNewGame(playerName)` -> character creation -> starts game
- `LoadSaveByFileName(filename)` -> loads saved character -> starts game; on failure, shows recovery menu (backup file, 3 most recent autosaves, emergency dumps)
- `ShowLoadFailureWithRecovery()` -> file-size + error-string detection; offers `[R] Auto-repair` for bloated saves (>10 MB)

### Save File Repair (v0.57.19+)
**File**: `Scripts/Systems/SaveFileRepair.cs`

In-place repair for bloated saves (e.g. 71 MB). Reads via `JsonDocument.Parse(byte[])` (~2-3x file size in RAM, vs `JsonSerializer.Deserialize<T>` which materializes 10x+). Walks the tree via `Utf8JsonWriter`, applies hard-coded path-to-cap map for 19 known-bloated arrays and 1 dictionary (NPC memories, recent dialogue, relationships, enemies, market inventory, royal court collections, romance encounter history, etc.). Atomic `<file>.repair.tmp` -> `File.Move(overwrite: true)`.

### Periodic Updates
`PeriodicUpdate()` runs every 30 seconds during gameplay: daily reset check, world sim tick, NPC maintenance.

---

## 3. Character Hierarchy

```
Character (base)
├── Player    (the player character)
├── NPC       (town NPCs, romance, enemies)
└── Monster   (dungeon creatures, standalone -- does NOT extend Character)
```

### Character (base)
**File**: `Scripts/Core/Character.cs` (~4000 lines)

Stats follow Pascal `UserRec` layout for source-game compatibility. Modern fields layered on top:

- **Identity**: `Name1` (account / login), `Name2` (display name), `Race`, `Class`, `Specialization`, `Level`, `Age`, `Sex`, `Orientation`
- **Resources**: `HP`, `MaxHP`, `Mana`, `MaxMana`, `Stamina` (combat resource), `MaxCombatStamina`, `Gold`, `BankGold`, `Experience`
- **Attributes**: `Strength`, `Defence`, `Dexterity`, `Wisdom`, `Intelligence`, `Constitution`, `Charisma`, `Agility` (8 core, all `long`)
- **Combat**: `WeapPow`, `ArmPow`, `Punch`, `Absorb`
- **Equipment**: dual system (legacy slot fields + modern `Dictionary<EquipmentSlot, int> EquippedItems`)
- **Spells & Abilities**: `List<List<bool>> Spell` (2D: index x known/mastered), `HashSet<string> LearnedAbilities`, `List<int> Skill`
- **Status Effects**: most live in the `ActiveStatuses` dictionary keyed by the `StatusEffect` enum (41 values), plus flags such as `IsArrestCombat`, `HasStatusImmunity` and `IsBerserk`
- **Online Death**: `Resurrections`, `MaxResurrections`, `ResurrectionsUsed`, `TempleResurrectionsUsed`, `IsArrestCombat`, `PlaythroughDeaths`
- **Alignment**: `Chivalry`, `Darkness` (clamped to `[0, 1000]` via setter, paired-movement helper in `AlignmentSystem.ChangeAlignment`)
- **Daily counters**: `MurdersToday`, `TeamWarsToday`, `DrinkingGamesToday`, `WildernessRevisitsToday`, `DesecrationsToday`, ...
- **Knighthood / Fame**: `IsKnighted`, `Fame`, `WeeklyRank`, `PreviousWeeklyRank`, `RivalName`, `RivalLevel`
- **Login streaks**: `LoginStreak`, `LongestLoginStreak`, `LastLoginDate`
- **Blood Moon**: `BloodMoonDay`, `IsBloodMoon`
- **Settlement buffs**: `SettlementGoldClaimedToday`, `HQArmoryLevel`, `HQBarracksLevel`, `HQTrainingLevel`, `HQInfirmaryLevel` (transient; cached from DB on login). `SmugglersCachePurchases` (1.3.10) is saved: the discounted purchases left from the Smugglers' Cache service (`GameConfig.SmugglersCachePurchases`)
- **Dying messages** (1.3.10): `DyingMessages`, a list of `DyingMessageSaveData` (recipient, elder, gold) for the messages the player promised to deliver; talking to the recipient delivers one and pays the elder's savings (`NPCPetitionSystem.DeliverDyingMessages`). An old save has none
- **NG+**: `CycleExpMultiplier`, NG+ cycle level
- **Preferences**: `CombatSpeed`, `AutoHeal`, `SkipIntimateScenes`, `ScreenReaderMode`, `CompactMode`, `Language`, `DisableCharacterMonsterArt`, `MutedChannels`. A new character starts on `CombatSpeed.Fast` (1.3.10, `CharacterCreationSystem`); a loaded save keeps its own, and a save with no `CombatSpeed` field reads Normal

`RecalculateStats()` is the canonical re-derivation entry point: resets derived fields to `Base*`, layers race / class growth, applies equipment, applies child bonuses, applies specialization bonuses, and clamps. Called on every character mutation.

### Player
**File**: `Scripts/Core/Player.cs`

Adds player-specific fields: `RealName`, `TotalLogins`, `TotalPlayTime`, `PvPWins`, `PvPLosses`, `DungeonLevel`, `IsOnline`, `UnlockedAbilities`. `Statistics`, `Achievements` and `LastLogin` are on `Character`.

### NPC
**File**: `Scripts/Core/NPC.cs`

Adds AI / social state:
- **AI**: `NPCBrain Brain`, `PersonalityProfile Personality`, `MemorySystem Memory`, `EmotionalState EmotionalState`, `GoalSystem Goals`
- **Social**: `Archetype`, `StoryRole`, `NPCFaction`, `GangId`, `KnownCharacters`, `Enemies`, `GangMembers`
- **Death**: `IsDead` (permanent flag, distinct from `IsAlive` which is `HP > 0`)
- **Lifecycle**: `BirthDate`, `IsAgedDeath`, `PregnancyDueDate`, `PregnancyFatherName` (for affair attribution)
- **Marriage**: `IsMarried`, `Married`, `SpouseName`, `MarriedTimes`
- **Commerce**: `MarketInventory` (auction listings)
- **Specialization**: `Specialization` (enum), drives AI ability priorities and per-spec stat bonuses

### Monster
**File**: `Scripts/Core/Monster.cs`

Standalone class (not extending Character). Combat-relevant fields only: `Level`, `HP`, `Strength`, `Defence`, `Punch`, `WeapPow`, status flags (`PoisonRounds`, `IsBurning`, `StunRounds`, `IsFrozen`, `IsSleeping`, `IsFeared`, `IsConfused`, `IsSlowed`, `IsMarked`, `IsCorroded`, `WeakenRounds`, `IsChanneling`, `IsPhysicalImmune`, `IsMagicalImmune`, `PhaseImmunityRounds`, `IsEnraged`), boss-specific (`TauntedBy`, `TauntRoundsLeft`, `TauntStickChance`).

---

## 4. Classes & Specializations

### 17 Total Classes (12 base + 5 prestige)

Defined in `CharacterClass` enum. Per-class starting stats and per-level growth in `GameConfig.cs` and `LevelMasterLocation.cs`. The Voidreaver's Constitution gain alternates by level, 2 on an even level and 1 on an odd one (`LevelMasterLocation.VoidreaverConstitutionGain`, 1.3.7). A player Voidreaver saved before then gets the Constitution its levels would have gained once on load, and an NPC Voidreaver is raised once to the floor of 10 plus that total (`ApplyVoidreaverConstitutionTopUp`), guarded by the saved marker `VoidreaverConstitutionApplied` in the player and NPC save data; the admin console level edit (`OnlineAdminConsole.ApplyClassStatIncreasesToSaveData`) gives the same class and specialization gains as a level up.

**Base classes (12)**: Alchemist, Assassin, Barbarian, Bard, Cleric, Jester, Magician, Paladin, Ranger, Sage, Warrior, Mystic Shaman.

**Prestige classes (5; unlocked by endings: Savior opens Tidesworn and Wavecaller, Defiant opens Cyclebreaker, Usurper opens Abysswarden and Voidreaver, True or Secret opens all five; every unlock also needs NG+ cycle 2 or a recorded account ending, `CharacterCreationSystem.cs`). The table's ending column is older:**
| Class | Ending Required | Theme |
|---|---|---|
| Tidesworn | (any) | Defensive warrior-cleric hybrid |
| Wavecaller | (any) | Ocean-themed CHA-scaling spellcaster |
| Cyclebreaker | NG+ Cycle 2+ | Time-bending hybrid |
| Abysswarden | (Usurper) | Dark prison-themed lifesteal |
| Voidreaver | (Defiant) | Pain-based glass cannon |

Mystic Shaman is race-locked (Troll / Orc / Gnoll only) and is a melee-caster hybrid with totems and elemental weapon enchantments.

### Specialization System
**File**: `Scripts/Data/SpecializationData.cs`, `Scripts/Systems/CompanionSystem.cs`

25 specializations (2 per base class, 3 for Paladin). Chosen at the Level Master from level 25, free swap. Each specialization carries:
- `SpecRole` enum (Tank / DPS / Healer / Utility / Debuff)
- Stat bonus deltas applied additively in `RecalculateStats()`
- AI ability priorities (75% weight to preferred-type abilities for NPC teammates)

`IsHealerSpec()`, `IsTankSpec()` helpers used by combat code for spec-specific bonuses (e.g. healer specs get +20% on `Type == Heal` abilities, Protection Warrior gets +20% damage with shield equipped, Guardian Paladin gets +15% damage and heal with shield).

### Character Creation
**File**: `Scripts/Systems/CharacterCreationSystem.cs`

ANSI portrait + stats card on selection screens (10 races and all 17 classes have portraits; screen reader mode and the art off setting use the text card). Stat-roll loop with 5-reroll cap. Romantic orientation selection (Straight / Gay / Bisexual / Asexual). NG+ starting bonuses applied via `MetaProgressionSystem.GetStartingLevelBonus()` (Veteran = level 5, Master = level 10).

---

## 5. Equipment & Inventory

### Legacy Item System (Pascal-compatible)
**File**: `Scripts/Core/Items.cs`

`ObjType` enum: Head=1, Body=2, ... Potion=17. Properties: `Name`, `Value`, stat bonuses, `Cursed`, `OnlyOne`, `Cure`, `Shop`, `Dungeon`, `MinLevel`, `MaxLevel`, `ClassRestrictions`, plus `LootEffects` for procedural drops (LifeSteal, ManaSteal, 6 elemental enchants, ArmorPiercing, Thorns, HPRegen, ManaRegen, MagicResist, PoisonDamage, BossSlayer, TitanResolve, etc.).

### Modern Equipment System
**File**: `Scripts/Core/Items.cs` (the `Equipment` class), `Scripts/Core/EquipmentEnums.cs`, `Scripts/Data/EquipmentData.cs`

- **15 slots**: Head, Body, Arms, Hands, Legs, Feet, Waist, Neck, Neck2, Face, Cloak, LFinger, RFinger, MainHand, OffHand
- **Rarity**: Common, Uncommon, Rare, Epic, Legendary, Artifact
- **Weapon types**: Sword, Axe, Mace, Dagger, Rapier, Hammer, Flail, Scimitar, Greatsword, Greataxe, Polearm, Staff, Maul, Bow, Instrument, Shield, Buckler, TowerShield
- **Armor weight class**: Light / Medium / Heavy (gates classes; affects dodge / stamina / fatigue)
- **Handedness**: OneHanded / TwoHanded / OffHandOnly

Both systems coexist. Legacy uses int IDs in slot fields; modern uses `EquippedItems` dict keyed by `EquipmentSlot`. `EquipItem(item, slot)` validates class restrictions, weight class, level requirement, handedness, and shield-vs-2H conflicts.

### Loot Generation
**File**: `Scripts/Systems/LootGenerator.cs`, `Scripts/Systems/ShopItemGenerator.cs`

- Per-slot drop pools so monsters drop head / arms / hands / legs / feet / waist / face / cloak / body, not just weapons + body
- Class-weighted thematic enchantments (caster weapons trend INT/WIS, Bard instruments CHA/DEX, etc.)
- Shop inventory is fully procedural (`ShopItemGenerator`) with pricing scaled to economy multipliers
- Drop-time `EnforceMinLevelFromPower()` so a Lv.100-power weapon doesn't appear with a misleading "Requires Level 80" tag

### Inventory System
**File**: `Scripts/Systems/InventorySystem.cs`

Per-slot equip with slot validation (the `Chain Shirt in MainHand` exploit was fixed in v0.60.2). Ring multi-slot carve-out (LFinger/RFinger fungible). Comparison overlay vs current equipment. Companion / NPC / spouse / team-NPC bag inspection ("Party Inventory Viewer", v0.57.2). Take-back from companion bags persists via `CompanionSystem.SyncCompanionEquipment(target)` in MUD mode.

---

## 6. Location System

**File**: `Scripts/Locations/BaseLocation.cs` (~11900 lines), `Scripts/Systems/LocationManager.cs` (singleton router)

### BaseLocation Lifecycle
Every location:
- `EnterLocation(player, terminal)` -> setup + presence + `LocationLoop()`
- `LocationLoop()` -> display -> input -> process -> auto-save -> turn increment -> world-sim every 5 turns -> GMCP `Char.Vitals` if dirty
- `DisplayLocation()` -> render
- `ProcessChoice(string choice)` -> handle menu
- `TryProcessGlobalCommand(input)` -> universal commands (run before per-location dispatch)
- `GetMudPromptName()` -> contextual MUD prompt fragment (e.g. "Inn", "Dungeon Fl.5")

### Global Slash Commands
| Command | Aliases | Function |
|---|---|---|
| `/stats` | `/s` | Character statistics |
| `/inventory` | `/i`, `*` | Inventory screen |
| `/quests` | `/q` | Active quests |
| `/health` | `/hp`, `%` | HP/MP/SP with active buffs |
| `/gear` | `/eq` | Detailed equipment + per-team-member breakdown |
| `/time` | `/t` | Game-time and turn count |
| `/gold` | `/g` | Gold + bank |
| `/materials` | `/m`, `/mat` | Crafting materials |
| `/herb` | (n/a) | Use herb from quick-buf |
| `/prefs` | `/p`, `~` | Preferences (the SAFE per-player menu) |
| `/help` | `/?`, `/commands`, `/` | Help |
| `/founders`/`/statues`/`/hall` | | Founder hall hub |
| `/town`/`/townhall` | | Team Town Hall (turf controllers) |
| `/restore` | | (admin-only) Restore deleted character |
| `look` | | Reprint location banner (MUD mode; `l` is not an alias) |

Global slash channels (MUD): `/say`, `/tell`, `/gossip`, `/shout`, `/gc` (guild), `/who`, `/news`, `/group`, `/leave`, `/disband`, `/accept`, `/deny`, `/spectate`, `/spectators`, `/nospec`, `/settings`, `/compact`, `/bug`. Channels auto-mute by typing the slash command with no message body.

### All Locations (~30 total)
**Hub**: MainStreet
**Commerce**: WeaponShop, ArmorShop, MagicShop, MusicShop (v0.49.0), Bank, Marketplace
**Social**: Inn, DarkAlley, LoveStreet, LoveCorner, TeamCorner
**Religious**: Church, Temple, Pantheon (immortals only), Sanctum
**Services**: Healer, LevelMaster
**Combat**: Dungeon, Arena (PvP), Wilderness (v0.49.4)
**Housing**: Home (with 5-tier upgrade system), Dormitory
**Governance**: Castle, Prison, PrisonWalk, AnchorRoad
**Quests**: QuestHall
**Settlement** (v0.49.5): Settlement / Outskirts (NPC-built shops, votes, services)
**Admin**: SysOpConsole

### Travel
`LocationManager` maintains a navigation graph (per-location exit list). Transitions go through `GameEngine.NavigateToLocation(GameLocation)` which validates the edge in `navigationTable`. `LocationExitException` is the bypass for special teleports (royal-guard defense alert, immortal-locked-to-Pantheon, prison sentencing). Caught at the top of `LocationManager.EnterLocation`.

---

## 7. Dungeon System

**File**: `Scripts/Locations/DungeonLocation.cs` (~20,200 lines, the second largest file after CombatEngine.cs)

### Structure
- 100 procedurally generated floors with **deterministic seeding**: `new Random(level * 31337 + 42)` ensures reproducible layouts across visits
- Floor themes (8): Catacombs, Sewers, Caverns, AncientRuins, DemonLair, FrozenDepths, VolcanicPit, AbyssalVoid
- Room types: Corridor, Chamber, Hall, Alcove, Shrine, Crypt, PuzzleRoom, RiddleGate, SecretVault, LoreLibrary, BossAntechamber, MeditationChamber, TrapGauntlet, ArenaRoom, MerchantDen, MemoryFragment, Settlement
- Floor state persisted in `player.DungeonFloorStates` dictionary (per-floor: monsters, cleared, last visited / cleared, boss defeated, and since 1.3.18 each room's used features as language-independent keys in `ExaminedFeatures`, cleared when the floor respawns)

### Access & Progression
```csharp
int reachAllowance = GetFloorReachAllowance(playerLevel); // +3 at Lv.1-5, +5 at Lv.6-15, +8 at Lv.16-30, +10 at Lv.31+
int maxAccessible = Math.Min(maxDungeonLevel, playerLevel + reachAllowance);
```

Any floor from 1 up to that limit can be chosen.

`maxDungeonLevel` is a property reading `GameConfig.MaxDungeonLevel` live so admin / SysOp changes take effect on next floor change (v0.60.7).

### Hourly Floor Respawn
Floors with `LastVisitedAt > 1 hour ago` repopulate non-boss monster rooms on next entry, with thematic message. Boss rooms / special floors honor `IsPermanentlyClear` / `BossDefeated`.

### Special Floors

**Seal Floors (7)**: 0 (town), 15, 30, 45, 60, 80, 99 -- Ancient Seals of Truth.

**Old God Floors (7)**: 25, 40, 55, 70, 85, 95, 100 -- boss encounters with phase mechanics.

| Floor | God | Domain | Artifact |
|---|---|---|---|
| 25 | Maelketh | War & Conquest | Creator's Eye |
| 40 | Veloura | Love & Passion | Soulweaver's Loom |
| 55 | Thorgrim | Law & Order | Scales of Law |
| 70 | Noctura | Shadow & Secrets | Shadow Crown |
| 85 | Aurelion | Light & Truth | Sunforged Blade |
| 95 | Terravok | Earth & Endurance | Worldstone |
| 100 | Manwe | Creation & Balance | Void Key |

### Old God Boss Mechanics
**File**: `Scripts/Systems/OldGodBossSystem.cs`, `Scripts/Data/OldGodsData.cs`

Both Veloura and Thorgrim enrage on round 35. With the earlier gods' artifacts their initial HP is 247,500 and 540,000 respectively, before dialogue effects. Terravok sends World Breaker every other round. His channel still starts every fourth round, so the first blast after enrage warns on round 26 and the next adds damage on round 28.

Aurelion is a solo trial in the Deep Temple. Floor 85 points there. Aurelion has 36,000 base HP, 380 Strength and two attacks per round. With the first four artifacts, the opening fight has 113,400 HP before dialogue effects. The Temple passes no allies, and combat ignores any incoming roster for this fight. The Barracks militia and Sylvana’s beast stay out without spending their uses. Other settlement buffs tick normally. Solo heroes take the normal area hit without shielding anyone. Each channel marks the solo player with three rounds of Doom. Auto-combat returns control while marked. Defend clears the mark and interrupts a channel in progress. The spell resolves before the last chance to clear Doom. Doom and corruption belong to one fight for every participant. Each online follower clears both under their own visit lock, so an old fight cannot clear a mark from a new visit.

Per-boss `BossContext` carries: 3 phase HP thresholds, per-phase ability lists, AoE % MaxHP cap (with first-3-rounds 15% per-hit damage cap), channel/interrupt mechanics, status immunities (physical / magical), corruption stacks, doom countdown, divine armor, enrage timer with extra-attack count, potion cooldown, phase-transition dialogue. Any single hit on a companion or NPC teammate is capped at `OldGodTeammateDamageCapPercent` (75%) of MaxHP. Solo Old God fights apply +15% boss damage, then the -20% comes off the damage the player takes from that hit, so a hit lands at 0.92 times its base (`OldGodSoloDamageBonus` and `OldGodSoloPlayerDamageReduction` in `GameConfig`, applied one after the other to each hit on the player in `CombatEngine`), which keeps the 1v1 tension while staying winnable. NG+ "Divine Scaling" buffs remaining gods +10% HP / +5% damage per artifact already collected (cap +40% / +20%).

Divine armor (1.3.5): Aurelion, Terravok and Manwe cut every hit the player deals them, spells and class abilities included, by 25%, 35% and 50% (`AurelionDivineShield`, `TerravokStoneSkin`, `ManweCreatorsWard`). Only the god's own counter enchant on the main or off hand removes the cut: Sunbane, Stonebane and Godbane, Magic Shop tiers 15 to 17 (`MagicShopLocation.CounterTiers`), weapon only, one per weapon. Other enchants and artifact weapons no longer lower it. A held counter also takes two of that god's abilities out of its turns (`OldGodBossSystem.CounterBlockedAbilities`). On Manwe the Creator's Ward also stops `ManweWardOnRiders` (55%) of each enchant item rider after a hit, counter held or not (1.3.7, `OldGodBossSystem.ManweRiderShare`: 0.45 on Manwe, 1.0 on every other foe and his summons): the weapon proc chances in `CheckElementalEnchantProcs`, the Lifedrinker and Siphon amounts, Boss Slayer's 10% (`ApplyBossSlayer` and both swing paths) and equipment Thorns on the player and on a companion. Class passives and abilities, boons, pets, artifacts and the PvP step are not touched. Maelketh's fight HP scales with the living fighters counted when the fight is built (`OldGodBossSystem.PartyHpScale`, step `MaelkethPartyHpScaleK = 0.10`). He has 70% HP with 2, 80% with 3, 90% with 4, and full HP alone or with 5 or more.

### Floor Locking
Special floors lock the player until cleared:
- Old God floors require defeating / saving the Old God (not just any monster); `BossDefeated` flag tracks the actual boss
- Seal floors require collecting the seal; collection adds floor to `player.ClearedSpecialFloors` AND `StoryProgressionSystem.CollectedSeals`
- 1.3.17: entering an already explored room on a floor whose seal is not collected tries for the seal again under the first-entry rules (`DungeonLocation.SealRetryOnExploredRoom`), so a fully explored seal floor can still give its seal

### Teammate System
Companions, spouses, lovers, and team NPCs join the dungeon party; live grouped players also join via the Group System. Team combat grants +15% XP/gold bonus. Party state is canonical in `GameEngine.DungeonPartyNPCIds` and `GameEngine.DungeonPartyPlayerNames`; `SyncNPCTeammatesToGameEngine()` rebuilds both from the live `teammates` collection. A saved NPC rejoins only while on the player's team, or as a spouse or lover (`MayRejoinSavedParty`, 1.3.18). Removed echoes do not respawn on dungeon re-entry (v0.57.6). An ally told to wait in a cleared room (1.3.8) keeps its party slot but is in no fight: `Character.WaitingAt` (a `WaitMark` of floor and room, runtime only, never saved) is cleared when the player walks back, calls it back, changes floor or leaves the dungeon, and `CombatEngine.PlayerVsMonsters` drops waiting allies from the fight's list. When a monster finishes an ally, every other ally in the fight records a `SawDeath` memory on its live world twin (`CombatEngine.RecordFinishWitnesses`, `CombatEngine.Cascade.cs`); an NPC ally that saw the player fail to rescue it also records a `SawCombat` memory naming the player (impression -0.1), and a companion loses loyalty. No stance pulls an ally back from a fight.

### Floor 5 Dungeon Guardian
Mini-boss encounter on first floor-5 entry. Tied to the v0.52.0 onboarding hook arc.

### Settlements
NPC-built community in the Outskirts, a town location beyond the city gates. 7 building types (Palisade, Tavern, Market Stall, Shrine, Workshop, Watchtower, Council Hall) x 3 tiers each. NPCs propose builds, vote, contribute gold; players can endorse / oppose. Buffs: Tavern XP, Workshop +20% ATK / 5 combats, Watchtower full floor reveal, Council Hall daily gold for the controlling team, etc.

---

## 8. Combat Engine

**File**: `Scripts/Systems/CombatEngine.cs` (~35,000 lines, the largest single system)

### Combat Modes
- `PlayerVsMonsters()` -- single & multi-monster
- `PlayerVsPlayer()` -- arena, duels, the player's own gang war bouts (basic-attack-only AI for the defender, scaled by class)
- Gang wars (1.3.18) -- `GangWar.cs` pairs the two sides in battle rounds, up to `GameConfig.MaxTeamMembers` a side, and fights the bouts between other fighters itself; `GangWarAbsent.cs` decides which offline players fight, as copies of their saves, and writes back the losses of those who fall. `GangWar.Settle` (1.3.19) puts the result on the live roster under `RosterLock`, because a login can rebuild the roster during a war, and `AnchorRoadLocation` stores it at once
- NPC duels (1.3.18) -- `CombatEngine.DuelResult` makes a beaten NPC yield or be knocked out instead of dying
- Group dungeon combat -- each grouped player runs their own action loop, monsters attack the whole party; surviving players fight on after the leader falls, and `CombatEngine.Followers.cs` (1.3.18) opens and closes each follower's part in one fight
- Group loot -- dice-roll system with per-item Pass/Equip/Take prompts to followers

### Combat Flow
```
1. Initialize (reset transient buffs, stamina, init session, show intro)
2. Loop while player alive AND monsters alive:
   a. Display combat status (mode-aware: visual / compact / SR / Electron)
   b. Get player action (interactive or quickbar)
   c. Process player action (with ability cooldown, stamina, mana checks)
   d. Each surviving monster: select target -> roll attack -> apply damage
   e. Each NPC teammate (not one told to wait): process status -> CanAct -> AI ability/spell/attack
   f. Decrement durations (status effects, taunt rounds, buff timers)
   g. Check end conditions (HP / monster count / fled flag / arrest combat)
3. Stand Downed allies up, then determine outcome and route rewards / death
```

### Dungeon difficulty and party cover

`DungeonLocation.PrepareRoom` passes the actual floor, player and current roster to `DungeonBalance.PrepareRoom`. The callers are `FightRoomMonsters`, `MonsterEncounter`, `TryFightPlacedTarget`, `RunChainBeat`, both combat paths in `StrangersEncounter` and `HarassedWomanEncounter`. `Monster.RoomFloor` prevents duplicate scaling. `SettlementMilitia.CanJoin` lets the room count a Barracks fighter before `JoinFight` adds one to the combat snapshot. Waiting allies, downed allies and pets do not count.

The generator owns levels, early multipliers, the Old God approach and deep ramps. Room factors change only HP, Strength, Punch and Weapon Power. For two to four fighters the reduction ends at floor 30. For a solo hero, HP relief peaks at floor 6 and ends by 11. Regular monsters then have a higher HP floor to keep an undivided XP award from making solo leveling faster. Ordinary bosses skip the generator's approach boost and their packs have a separate curve. The solo attack adjustment meets full party pressure on 44.

From floor 70 a boss pack gets one tenth of the extra room pressure. After that adjustment, `ApplyRoomFactors` multiplies the floor boss HP by 1.5 even at neutral pressure. `WarnFloorBoss` identifies and announces that specific monster before combat. When `BossFirstRoundsDamageCapRounds` ends, the existing enemy action loop gives it two actions per round, or three from floor 85. The first-action status and finish checks still run only once per round. No other monster inherits the extra turns.

`CombatEngine.GuardFloorFor` enables cover in prepared dungeon encounters from floor 20 and in party fights against Old Gods after Maelketh. Only the Maelketh boss context bypasses this rule on floor 25. His party HP step remains 0.25. The party hint first appears on floor 20. Story fights, including Noctura's betrayal, stay outside the rule. `UpdateRoundGuard` selects one armored fighter after the party acts. Defend qualifies any class. A frontline fighter qualifies at 70% HP or above. A heal before the enemy turn can restore cover. The highest Armor Power wins. A held, absent or fallen guard cannot protect the party.

`ShareLinkedHit` applies cover before Empathic Link. On a basic attack against the player, `CheckCompanionSacrifice` sees only the final, lethal remainder. An armor fraction is Armor Power divided by the rounded-up floor target, capped at 1. Write G for the guard and V for the victim. The blocked fraction changes linearly from `G * (0.50 + 0.40 * V)` on floor 25 to `G^3 * (0.85 + 0.15 * V)` on floor 35. Only damage above a share of the victim's maximum HP qualifies. That share is 15% through floor 25, falls to 7% by floor 35, stays there through floor 50 and rises to 13% by floor 80. An active enrage cuts protection by one third until dispelled.

The separate Old God area attack chooses the active taunter first, then the eligible tank with the most HP regardless of party slot. A present human follower also rules out the solo Old God modifiers.

For the six guardians after Maelketh, `GuardianStatusShare` scales only the maximum HP part of the Poisoned and burn ticks to 60%. `TryTeammateBossDispel` lets a Cleric ally cast Dispel Evil on active enrage or temporary phase immunity after the priority cleanse and interrupt checks. Spell toggles, mana costs, silence and the casting roll apply. Human followers choose their own turns.

For these six fights, `ProcessBossAoE` uses the scheduled blasts after the enrage round. The first warns the party, then `DungeonBalance.BlastDamage` adds 15% of each fighter's maximum HP per subsequent wave after tank absorption. The bonus stops when the hit reaches 60% of maximum HP and never reduces the base hit. The usual teammate, flee and Barracks rules follow. Dispel removes the enrage buffs and restores direct cover. The wave count follows the round clock.

### Combat Actions
Attack, Defend (+50% defense), Heal (potion), CastSpell, UseAbility, Backstab, Retreat (flee), PowerAttack (1.75x dmg, 15 STA, off-hand follow-up, enchant procs), PreciseStrike, Rage (Barbarian), Smite, Disarm, Taunt (single-target hard), Hide, RangedAttack, AidAlly (heal-or-mana-potion), BegForMercy, Status, UseHerb (J).

### Damage Formula (basic attack)
```
attackPower = Strength + StrengthBonus + Level + WeapPow + Random(WeapPow/2 + 1) + Random(1, max(21, Level/2))
            (Bard, Jester and Wavecaller use Charisma in place of Strength)
modifiers   x Raging 1.5, x TwoHanded 1.45 (post-v0.48), x DualWield off-hand 0.5
            +Knight 5%, +Shaman elemental rider, +Bard performance, +Specialization, +Settlement
defense     = monster.Defence + Random(Defence/8) + ArmPow + Random(ArmPow) -- 75-100% variance
damage      = max(MinIncomingDamage(target, rawAttack), attackPower - defense)
MinIncomingDamage = max(1, rawAttack/20, MaxHP * 0.25%)  // tank-floor scaling
```

### Hit Determination (D20)
`monsterAC = 10 + Level/2 + Defence/10 + situational`. Attack roll via `TrainingSystem.RollAttack()`. Natural 20 = crit, Natural 1 = miss. Crit chance cap is DEX-scaled (`50 + min(25, DEX/30)`, max 75% at 750 DEX) plus +10 from Creator's Eye (was a 1.5x multiplier; flat now to avoid pinning everyone at the cap).

### Anti-Exploit Caps
| Mechanic | Cap | Reason |
|---|---|---|
| Backstab success | 75% (multi-monster path min(95, 50 + DEX/2)) | Prevent guaranteed exploit |
| Backstab multiplier | 3x (`BackstabMultiplier`) | From MURDER.PAS |
| Mercy escape | 75% | Prevent guaranteed escape |
| Crit chance | DEX-scaled 50-75% | Diminishing returns |
| Flee chance | 75% | Risk/reward |
| Boss HP multiplier | 2.8x (regular boss), 2.2x champion (post-v0.56) | Scaling |
| Bank robbery | Real combat, scaled guard difficulty, full party | Anti-grind |
| Daily murder cap | 3/day | Keeps the town from being wiped in a session |
| Daily team wars | 3/day, 6h cooldown per opponent, 1.5x reward | Anti-grind |
| Daily drinking games | 5/day | Anti-grind |

### Status Effects on Player Path
`ProcessStatusEffects()` ticks at the start of every player turn. `CanAct()` short-circuits stunned / frozen / paralyzed / asleep with the matching message. Same logic mirrored on NPC teammates after the v0.57.4 fix (was previously enemy-only). Since 1.3.6 the temporary attack and defense bonuses from different abilities do not add: each slot holds its highest live bonus and the next returns when it ends (`Character.AddSlotBonus`, `Character.TickSlotBonuses`).

### Victory Rewards
Base XP / Gold from monster -> world event modifiers (Blood Moon 2x XP / 3x gold) -> difficulty modifiers -> NG+ cycle multipliers (`CycleExpMultiplier`) -> spec multipliers -> party split (auto-redistribution on teammate death; equal-or-percentage configurable by player). Companions get 50%, NPC teammates split a configurable allotment.

### PvP
Attacker vs AI-controlled defender (loaded from save at full HP). Same engine. Death handled in-arena: 10% gold stolen, 10% XP loss, 25% gold penalty, resurrect at Inn. Gold theft is bidirectional and atomic via `json_set()` SQL with `MAX(0, ...)`.

### Boss Rewards
+50 Fame for Old God defeat, +15 Fame for a qualifying World Boss share, +10 more for the MVP. Floor boss XP/gold +40% in v0.56.1.

### Monster Targeting Intelligence
Per-class threat weight (Paladin=180, Barbarian=170, Warrior=160 ... Magician=60, Sage=65) plus modifiers for armor, HP %, defending stance, and taunt state. Taunt force-targets at `TauntStickChance` (75% by default for AoE class taunts, 100% for hard `[T]` and Eternal Vigil).

---

## 9. Spell & Ability Systems

### Spells
**File**: `Scripts/Systems/SpellSystem.cs`

3 base caster classes with **25 spells each** (75 total) plus **5 prestige classes with 5 spells each** (25 total) = **100 spells**:

- **Cleric (Divine)**: Cure Light -> Cure Wounds -> Holy Smite -> Restoration -> Aurelion's Radiance -> God's Finger
- **Magician (Arcane)**: Magic Missile -> Fireball -> Lightning Bolt -> Disintegrate -> Meteor Swarm -> Wish
- **Sage (Mind/Shadow)**: Mind Spike -> Steal Life -> Energy Drain -> Shadow Step -> Temporal Paradox -> Death Kiss
- **Tidesworn**: Alethia's Ward, Purifying Surge, Ocean's Rebuke, Covenant of the Deep, Deluge of Sanctity
- **Wavecaller**: CHA-scaling spells: Harmonic Resonance, Tidecall Barrier, Siren's Lament, Alethia's Grace, Symphony of the Depths
- **Cyclebreaker**: Time-bending utility
- **Abysswarden**: Lifesteal / DoT
- **Voidreaver**: Glass-cannon nukes (Unmaking, Void Bolt)

**Mana cost**: `baseCost = 10 + (spellLevel * 5)`, reduced by Wisdom (max 50%). Healing spells never fizzle; offensive spells preserve the original fizzle gradient. Prestige spell scaling soft-capped at 4.0x INT (was hard 4.0x cap; v0.50.5 reworked to soft 8.0x ceiling).

### Class Abilities (179 across 17 classes)
**File**: `Scripts/Systems/ClassAbilitySystem.cs`

~10 abilities per class spread levels 1-100, costing Combat Stamina. Each carries `RequiredWeaponTypes`, `RequiresShield`, cooldown, mana / stamina cost, target type, and tier-scaled stamina cost (L50+ +25%, L75+ +40%).

**Notable kits:**
- **Warrior**: Power Strike -> Shield Wall -> Battle Cry -> Shield Bash (L16) -> Shield Wall Formation (level 40 AoE taunt) -> Iron Fortress -> Champion's Strike
- **Paladin**: Lay on Hands -> Divine Smite -> Aura of Protection -> Holy Shield Slam (L28) -> Divine Mandate (L40 AoE thorn taunt) -> Avatar of Light
- **Barbarian**: Berserker Rage -> Reckless Attack -> Intimidating Roar -> Bloodlust -> Rage Challenge (L40 AoE taunt + regen) -> Avatar of Destruction
- **Assassin**: Backstab -> Poison Blade -> Biaxin (L35 poison + corrosion) -> Assassinate -> Blade Dance -> Death Blossom (passive: Lethal Precision)
- **Tidesworn**: Undertow Stance -> Breakwater -> Abyssal Anchor (AoE taunt) -> Eternal Vigil (invuln-with-forced-aggro)
- **Mystic Shaman**: 4 enchantments (fire/frost/earth/storm) + 5 totems (healing/earthbind/searing/windfury/spirit link) + Lightning Bolt + Chain Lightning + Ancestral Guidance

Universal abilities (all 17 classes, spellcasters included): Second Wind, Focus, Rally, Desperate Strike, Iron Will.

### Class Passives (selection)
- Bard Bardic Inspiration: 15% proc +20 ATK to teammate
- Mystic Shaman Elemental Mastery: INT-scaling enchant rider (capped at `ShamanEnchantPowerCap = 250`)
- Paladin Divine Resolve: +10% vs undead/demons, 15% status resist
- Wavecaller Ocean's Voice: sequential +20% backup crit roll

---

## 10. Monster System

**Files**: `Scripts/Core/Monster.cs`, `Scripts/Data/MonsterFamilies.cs`, `Scripts/Systems/MonsterGenerator.cs`

### Monster Families (15 x 5 tiers = 75 unique types)
Goblinoid, Undead, Orcish, Draconic, Demonic, Giant, Beast, Elemental, Aberration, Insectoid. Tiers low-to-high per family.

### Stat Generation
```
HP        = (50*eff + eff^1.2 * 15) x bossMultiplier x GameConfig.MonsterHPMultiplier   (eff = level, slope MonsterLevelSlopePast50 past 50)
Strength  = (2*level + level^1.05 * 1.5) x multiplier
Defence   = (level + level^1.02 * 0.5) x multiplier
```

`GameConfig.MonsterHPMultiplier` is admin-tunable via the web Server Settings panel; effective at next monster spawn.

### Group Encounters
10% chance single mini-boss, 70% same-family thematic encounter, 30% mixed families (on any floor). Group size: 1-2 up to floor 10, 1-3 below floor 25, then a mean rising to 4.

### Champion / Mini-Boss / Boss Tiers
| Tier | HP mult | Damage | Defense | Loot guarantee |
|---|---|---|---|---|
| Solo Champion | 2.2x | +30% | +20% | 2 items (was 1) |
| Group Champion | 1.5x | -- | -- | 1 item |
| Mini-Boss | 2.2x | +30% | +20% | Boosted (same multipliers as a champion) |
| Floor Boss | 2.8x | x1.25 | x1.2 | 4.2x XP/gold; first-3-rounds 15% MaxHP per-hit damage cap |
| Old God | per-boss in `OldGodsData.cs` | per-boss | per-boss | 1-of-7 artifact + boss-themed loot |

### Boss Damage Multiplier
`DifficultySystem.ApplyMonsterDamageMultiplier(baseDmg)` is applied to monster basic-attack damage. Old God named abilities apply it too; generic DirectDamage abilities still bypass it.

---

## 11. NPC AI & Behavior

### NPCBrain
**File**: `Scripts/AI/NPCBrain.cs`

Goal-based AI with 15-min decision cooldown:
1. Process enhanced behaviors
2. Update emotions from recent memory
3. Decay old memories
4. Re-evaluate goals
5. Get priority goal -> generate actions -> score -> select best

NPCs flagged `IsAIDriven` skip this path in the world sim and use the Brain v2 utility scorer (`BrainV2ProcessActivities`, `Scripts/AI/BrainV2Scorer.cs`).

### Memory System
**File**: `Scripts/AI/MemorySystem.cs`

- Max **30 memories** per NPC (was 100; v0.57.16 reduced for save-size sanity), importance-weighted trim
- Decay after 7 days
- Memory types and impression deltas: Attacked (-0.8), Betrayed (-0.9), Helped (+0.4), Saved (+0.8), etc.
- Character impressions are floats in `[-1.0, +1.0]`
- Save-time defensive trim independent of in-memory cap

### Personality System
**File**: `Scripts/AI/PersonalityProfile.cs`

13 core personality traits (0.0-1.0): Aggression, Greed, Courage, Loyalty, Vengefulness, Impulsiveness, Sociability, Ambition, Trustworthiness, Caution, Intelligence, Mysticism, Patience.

10 romance traits: Romanticism, Sensuality, Jealousy, Commitment, Adventurousness, Exhibitionism, Voyeurism, Flirtatiousness, Passion, Tenderness; plus gender, orientation and relationship preference fields.

NPC orientation rates: 85% straight, 8% gay or lesbian (by gender), 6% bisexual, 1% pansexual, with a floor of 2 gay males, 2 lesbians and 2 bisexuals. Orientation persists per-NPC in saves.

### Enhanced Behaviors
**File**: `Scripts/AI/EnhancedNPCBehaviors.cs`

Per simulation tick:
1. Inventory swap if 20% better
2. Class-based shopping AI
3. Gang management (recruit, dissolve small)
4. Relationship dynamics (0.2% marriage attempt per tick at level 5 and up)
5. Gang warfare automation

Conway-style neighbor pressure (isolation and overcrowding change location selection) is in `WorldSimulator` activity selection, not in this file.

### Emotional State
**File**: `Scripts/AI/EmotionalState.cs`

12 emotion types (Anger, Fear, Joy, Sadness, Confidence, Greed, Gratitude, Loneliness, Envy, Pride, Hope, Peace). Personality-derived baselines + transient world-event modulation (+/-15%) + antagonistic suppression (high anger dampens happiness and peace, applied in `OnlineStateManager`). Serialized for the web admin / dashboard.

---

## 12. World Simulator

**Files**: `Scripts/Systems/WorldSimulator.cs` (in-game, single-player + MUD), `Scripts/Systems/WorldSimService.cs` (the host the MUD server and `--worldsim` run it in)

A BBS door hosts the same service in its own process when no other process holds the world sim lock, and cancels it on Quit. The periodic save writes the world state and then runs the maintenance (news, combat and orphan prunes, team and guild upkeep, world edit cleanup); the shutdown save writes the world state only, so a door that exits a few seconds after Quit is not cut off in a long prune (1.3.13).

### Tick (every 30 seconds)

The order below is the older one. In 1.3.4 immigration and the recruit pool top-up run right after aging, before pregnancies; the tick ends with the settlement tick; catch-up mode runs the volatile systems every 60th tick (`WorldSimulator.cs`).
```
1. ProcessNPCRespawns
2. FamilySystem.ProcessDailyAging          -- age children, convert to NPCs at 18
3. ProcessNPCAging                         -- age NPCs, check natural death
4. ProcessNPCPregnancies                   -- check births, start new pregnancies
5. ProcessNPCDivorces                      -- personality-driven divorce chance
6. For each alive NPC:
   - Brain.DecideNextAction
   - ExecuteNPCAction
   - ProcessNPCActivities
   - ProcessNPCRelationships
7. Track dead NPCs for respawn
8. ProcessWorldEvents (Blood Moon, World Boss spawn check, etc.)
9. UpdateSocialDynamics
10. CulturalMemeSystem tick
11. ProcessNPCImmigration (if race extinction floor reached)
```

### Race Extinction Floor
Any race with fewer than 5 living NPCs gets immigrants from a name pool to keep the population diverse; `PermadeathRaceFloor = 3` instead blocks permadeath for a race that small. `IsAgedDeath` is a hard NO-respawn flag. Every arrival (the extinction top up, the diversity arrival and the recruit pool) takes the sex the living town has fewer of, a tie by a coin (`WorldSimulator.FewerSex`).

### World State Authority
The world sim is the authoritative source for shared state (NPCs, royal court, economy, settlement, marriages, children, world events) in MUD mode. Player saves write player-specific data only; world state is loaded from `world_state` SQLite rows on every login and pushed back on mutating actions. Concurrent online edits are protected by row-level versioning and `OnlineStateManager.SaveAllSharedState()`. Online the court in a player's save is not applied to the shared king (1.3.19), and `WorldSimService.RepairRulerMark` puts a ruler stored with the wrong player or NPC mark right at the server start, only when exactly one of the two has the name.

---

## 13. NPC Lifecycle

### Aging
- `NpcLifecycleHoursPerYear = 9.6` (one in-game year per ~9.6 real hours)
- Age computed from `BirthDate`: `(DateTime.Now - BirthDate).TotalHours / 9.6`
- Race lifespans: Human 75 (~30 d), Elf 200 (~80 d), Orc 55 (~22 d), Gnoll 50 (~20 d), etc.

### Pregnancies
- Chance per tick scales with population, from about 0.67% under 40 NPCs down to 0.025% above 160, for females aged 18 to 45, married or not
- Gestation ~7 real hours
- Max 4 children per couple
- Same-sex couples: no natural pregnancy
- Affair pregnancy father is `NPC.PregnancyFatherName` (serialized; replaced an unserialized `_pregnancyFathers` dict that lost data on reloads, v0.52.11)

### Children
Born via `FamilySystem.CreateNPCChild()`. Auto-convert to full NPCs at age 18 via `ConvertChildToNPC()`. Names come from the shared immigrant pools (80 male, 80 female) with Roman numeral suffixes for duplicates. Per-player children get full save plumbing; renaming or birthing immediately persists `world_state.children` to avoid race-condition wipes from concurrent logins.

### Natural Death, Divorce, Polyamory
- Natural death: `IsAgedDeath = true` -> permanent, never respawned; widowed spouse gets bereavement memory
- Corpse pruning: every 120 ticks `WorldSimulator.PrunePermanentlyDeadNPCs` removes NPCs aged out or permadead more than 7 days ago (or with no death date) from the roster through `NPCSpawnSystem.RemoveNPC` (in MUD mode `ActiveNPCs` is a snapshot copy)
- Divorce: 0.3% base per tick in single player, 0.02% online, modulated by personality and alignment compatibility
- Affairs: flirtatious married NPCs (>0.6) have 15% chance of conceiving with non-spouse
- Polyamory: NPCs with `RelationshipPreference.Polyamorous` / `OpenRelationship` can seek partners while married

### Permadeath Cleanup (v0.60.5+)
On NPC permadeath: marriage cleared, faction membership purged, gang affiliation dropped, pregnancy cleared, relationship cache pruned. The same purge runs for player permadeath via `SqlSaveBackend.PurgePlayerWorldState(username)` -- 13 tables in one transaction (guild_members, online_players, sleeping_players, creation_rolls, messages, trade_offers, bounties, auction_listings, world_boss_damage, pvp_log, pending_inheritance, pending_gold_transfers, world_boss_rewards; wizard_flags is kept) plus in-memory hooks for `GodSystem.SetPlayerGod` and `RelationshipSystem.ResetPlayerRelationships`.

---

## 14. Save System & Serialization

**Files**: `Scripts/Systems/SaveSystem.cs`, `Scripts/Systems/SaveDataStructures.cs`, `Scripts/Systems/SaveFileRepair.cs`

### Architecture
Pluggable: the `ISaveBackend` interface, with two implementations:
- `FileSaveBackend` implements `ISaveBackend`: per-player JSON files in `saves/` (single-player and BBS sysop deployments)
- `SqlSaveBackend` implements `IOnlineSaveBackend`, which extends `ISaveBackend`: SQLite (online / MUD multiplayer)

Selected at startup via `SaveSystem.InitializeWithBackend()`.

Foreign save guard (1.3.17): on the MUD server `AutoSave`, `SaveWithTeamVaultDeposit` and `SaveGame` refuse a save whose character `Name1` differs from the key it would be written under (compared ignoring case and surrounding spaces; an empty `Name1` passes), log `SAVE_FOREIGN` and leave the row as it was (`SaveSystem.RefuseForeignSave`). Code that writes player rows directly, outside these three saves, is not covered. Off the MUD server nothing changes.

Online player editor (1.3.18): `SqlSaveBackend.ReadSaveSnapshot` keeps the stored row an admin edit started from, and `TrySavePlayerEdit` writes only if that row is unchanged, so an edit never replaces a newer save. `SaveSystem.CompanionStateFromSave` is the one conversion of saved companions, used by login and by an online edit.

### Save Data
```csharp
SaveGameData {
  int Version;
  DateTime SaveTime, LastDailyReset;
  int CurrentDay;
  DailyCycleMode DailyCycleMode;
  PlayerData Player;            // 200+ fields
  List<NPCData> NPCs;            // Full state including AI brain
  WorldStateData WorldState;     // Economy, ruler, events, shops
  StorySystemsData StorySystems; // All narrative systems
  DailySettings Settings;        // Reset config
}
```

Since 1.3.8 a single player load (both load paths) first calls `GameEngine.ResetStoryForSinglePlayerLoad()`: the story, narrative systems, companions, dungeon party, faction, archetype, amnesia memories and the previous character's god entry start clean before any restore step. An online session keeps its own systems and is left alone. A new character also starts with no recovered amnesia memories.

Since 1.3.10 the Fountain of Vitality is a 10 percent multiplier on max HP, so both load paths call `Character.MigratedBonusMaxHP`, which drops an old save's flat `BonusMaxHP` snapshot when the character has the fountain. The alive bonus, the town pot and the item durability counters are removed: they are no longer written, and a save that holds them loads with the values ignored (`SaveDataStructures.WorldStateData.TownPotValue` stays only so old saves and the editor read it).

### PlayerData (selection of major fields)
Identity, stats, attributes, equipment (legacy + modern), inventory, status, daily counters, home upgrades, dungeon progression, preferences, statistics, achievements, login streak, weekly rank/rival, online death state (Resurrections, ResurrectionsUsed, MaxResurrections, TempleResurrectionsUsed, IsArrestCombat), Knighthood/Fame, Blood Moon state, NG+ cycle, child support data, herb pouch, settlement buffs, dying messages, language/compact mode, mute channels, romantic orientation.

### NPCData
Identity, stats, class/race, lifecycle (Age, BirthDate, IsAgedDeath, PregnancyDueDate, PregnancyFatherName), marriage, faction, gang, full AI state (13 core personality + 10 romance traits, memories, goals, emotions), inventory, equipment, specialization.

### Bloat Caps (v0.57.16+, v0.57.18+)
Serialization-time caps prevent save inflation on long sessions:
- Memories: 30 per NPC (`MaxMemoriesToSerialize` in `SaveSystem`, top by Importance desc)
- `MaxSerializedDialogueIdsPerNpc = 50`
- `MaxSerializedRelationshipsPerNpc = 100` (by `|strength|` desc; the `world_state` writer keeps 20, `OnlineStateManager.MaxSharedRelationshipsPerNpc`). Since 1.3.8 every NPC load sets each saved opinion back after the memories are replayed (`SaveSystem.RestoreNPCRelationships`), so an NPC holds the opinion it had when saved
- `MaxSerializedKnownCharactersPerNpc = 80`
- `MaxSerializedEnemiesPerNpc = 30`
- Royal court collections (Prisoners 50, Orphans 100, Monarchs 30, Court 50, Heirs 20, Monster Guards 30)
- Romance encounter history 100
- Companion inventory 30
- Stranger encounter dialogue IDs 50, recent events 20
- Affairs 50
- Conversation states 100, topics-discussed per convo 30

### Atomic Writes (v0.57.18)
`FileSaveBackend.WriteGameData` uses `<file>.tmp` -> flush -> `File.Move(overwrite: true)`. Reader sees old or new, never half-written. Single-writer semaphore (`_writeLock`) across save / delete / backup. `MemoryStream` pre-serialize catches OOM before touching the primary file.

### Emergency Saves
Ctrl+C / disconnect path writes `emergency_<charname>_<timestamp>.json` (3 most recent retained per character). Listed in the single-player save menu, and offered by the recovery menu when the primary save fails to load.

### Format
JSON via `System.Text.Json` with `JsonNamingPolicy.CamelCase`, `IncludeFields = true`, `MaxDepth = 256`. `TolerantEnumConverterFactory` accepts case-insensitive enum strings in moddable game data (`GameDataLoader`); the SQL backend adds `TolerantDictionaryConverter` and writes compact JSON.

### 7-Day Deleted Characters Archive
**Table**: `deleted_characters` (SQLite)

On any `DeleteGameData()`, the player_data JSON is archived for 7 days; the `players` row is kept (password and ban intact) with `player_data` cleared to `{}`. `/restore` command (admin-only since v0.60.6) can reverse a deletion within the window. Permadeath uses `bypassArchive: false` so archived rows go through the same flow.

---

## 15. MUD Server Architecture

**Folder**: `Scripts/Server/` (entirely new since v0.29; authored across the v0.30-v0.60 arc)

### MudServer
**File**: `Scripts/Server/MudServer.cs`

Single-process multi-user game server. Listens on a configurable TCP port. Each accepted connection becomes a `PlayerSession` task running in parallel. Maintains:

- `ActiveSessions` dictionary keyed by lowercase username (the login account, for an alt too). 1.3.17: a loaded character marks its session as in the game through `GameEngine.ActiveSessionKey()`, the session's login name, not the save key, so an alt session can be invited to a group and gets broadcasts and notices
- `IdleTimeout` (reads `DoorMode.IdleTimeoutMinutes` live since v0.60.7)
- `IdleWatchdogAsync` -- 30s loop, kicks idle players, sends 2-min warning before disconnect
- `BotDetectionSnapshotLoopAsync` -- 30s, dumps `BotDetectionSystem` snapshot to SQLite
- `AdminCommandPollerAsync` -- 3s, drains web admin command queue
- `DiscordBridgePollerAsync` -- 250ms, drains inbound Discord -> in-game
- `ServerSettingsApplyLoopAsync` -- 1s, drains `server_config_apply_queue` (v0.60.7)
- `ActiveBroadcast` -- volatile string for sysop's persistent banner
- `BroadcastToAll(message, excludeUsername, channelKey, historyChannel)`: per-channel mute respected
- Static delegate hooks: `KickActiveSessionHook` (called by `BanPlayer`), `PermadeathPurgeHook` (called by `PurgePlayerWorldState` for in-memory cleanup)

### PlayerSession
**File**: `Scripts/Server/PlayerSession.cs`

Per-connection state: `Username`, `ConnectionType` (Web / SSH / BBS / Steam / MUD / Local), `WizardLevel`, `ScreenReaderMode`, `IsMuted`, `IsGroupFollower`, `GroupLeaderSession`, `Spectators`, `SpectatingSession`, `SuppressDisconnectSave`, `IdleWarningShown`, `ClientVersion` (muted channels live in the player's save). Wraps the `TerminalEmulator` and tracks idle time. On disconnect: emergency save (unless suppressed by permadeath), presence cleanup, group cleanup, spectator cleanup, GMCP shutdown.

### SessionContext
**File**: `Scripts/Server/SessionContext.cs`

Per-session AsyncLocal context: `Username`, `CharacterKey`, `ConnectionType`, `ClientVersion`, `RemoteIP`, `WizardLevel`, `IsIntentionalExit`, `Language`, `CompactMode`, `AutoLook`, `DisableCharacterMonsterArt`, `GmcpEnabled`, plus the per-session system instances. AsyncLocal lets session-scoped state propagate through async calls without explicit threading.

### Authentication Protocol

Two paths:

1. **Trusted AUTH (off by default as of 1.3.11)**: 3-part `AUTH:user:type` form with no password. Refused unless the server is started with `--allow-trusted-auth`. With the flag it is accepted only from a loopback raw TCP peer (`IPAddress.IsLoopback(rawTcpPeer)`; no header changes the raw peer) that sent no PROXY v2 header and no `X-Client:` line on that connection. It is for a relay started with a named user (`--mud-relay --user <name>`) and a local BBS gateway; the SSH gateway relay without `--user` prompts for a password and sends the password form. Every refusal gets `ERR:Authentication required. Trusted auth is only available from local relays.` and a logged rejection with its reason.

2. **Password AUTH (4-part)**: `AUTH:user:password:type` or `AUTH:user:password:REGISTER:type`. Routed through `SqlSaveBackend.AuthenticatePlayer` / `RegisterPlayer` with PBKDF2-SHA256 (100k iterations, 16-byte salt, constant-time comparison).

3. **Remember-me token (1.2.8)**: `AUTH:TOKEN1` logs in with a login token the client saved (`LoginTokenProtocol`, `login_tokens` table). Failed logins are throttled per IP, and an `X-IP` header is honoured only from loopback.

4. **Interactive auth**: raw telnet without an AUTH header times out the 500ms probe and falls into a register / login menu over TCP. Used by direct-MUD-client connections (Mudlet, MUSHclient, TinTin++).

The accept-time IP-ban check runs before any auth path; banned single IPs and CIDR rows immediately get a polite `Connection refused` and a closed socket.

### Telnet Negotiation
On interactive connect, server sends `IAC WILL ECHO` + `IAC WILL SGA` + `IAC WILL GMCP` (0xFF 0xFB 0x01 0x03 0xC9) in a single 9-byte packet. `ProbeTtypeAsync` reads back any `IAC SB TTYPE ...` and `IAC DO/DONT GMCP` for ~250ms in the same window. Detects: screen-reader / plain-text clients, CP437 BBS terminals, GMCP-capable clients.

### MudChatSystem
**File**: `Scripts/Server/MudChatSystem.cs`

Per-channel slash commands with rate limits, mute support, name resolution (greedy longest-prefix matching for multi-word display names like "Lumina Starbloom"), and broadcast routing. Commands: `say`, `tell`, `shout`, `emote`, `gossip`, `who`, `history`, `title`, `group`, the guild commands (`guild`, `gc` and the `g*` set), and the spectate commands `accept`, `deny`, `spectators`, `nospec`.

### Group System
**File**: `Scripts/Server/GroupSystem.cs`

Cooperative dungeon parties. Detailed in [Section 21](#21-group--spectator).

### Wizard Commands
**File**: `Scripts/Server/WizardCommandSystem.cs`

Tiered admin commands: `/restore`, `/freeze`, `/mute`, `/ban`, `/pardon`, `/broadcast`, `/rage` (memorial event toggle), etc. Audit-logged to `wizard_log`.

---

## 16. Online Multiplayer Schema

**File**: `Scripts/Systems/SqlSaveBackend.cs`

All tables auto-created via `CREATE TABLE IF NOT EXISTS` on backend init. Schema migrations via `ALTER TABLE ADD COLUMN` (idempotent).

### Core Tables

```sql
-- Player accounts and saves
CREATE TABLE players (
  username TEXT PRIMARY KEY,             -- Lowercase
  display_name TEXT,
  password_hash TEXT,                    -- PBKDF2-SHA256, 100k
  player_data TEXT,                      -- Full SaveGameData JSON
  created_at TEXT, last_login TEXT, last_logout TEXT,
  total_playtime_minutes INTEGER,
  is_banned INTEGER, ban_reason TEXT,
  last_login_ip TEXT,                    -- v0.60.5
  created_ip TEXT,                       -- v0.60.5 (for reg rate-limit)
  wizard_level, screen_reader, language, -- later migrations
  email TEXT, email_verified_at TEXT,    -- 1.3.4 account mail (unique index on a set email)
  email_prompted_at TEXT                 -- 1.3.4
);

-- Shared world state (NPCs, royal court, economy, settlement, etc.)
CREATE TABLE world_state (
  key TEXT PRIMARY KEY, value TEXT,
  version INTEGER, updated_at TEXT, updated_by TEXT
);

-- Active sessions (120s heartbeat window)
CREATE TABLE online_players (
  username TEXT PRIMARY KEY, display_name TEXT, location TEXT,
  node_id TEXT, connection_type TEXT,    -- Web, SSH, BBS, Steam, MUD, Local
  connected_at TEXT, last_heartbeat TEXT,
  ip_address TEXT                        -- v0.60.5
);

-- Per-player sleeping state (Inn / Home / Castle)
CREATE TABLE sleeping_players (
  username TEXT PRIMARY KEY,
  sleep_location TEXT DEFAULT 'dormitory',
  sleeping_since TEXT,
  is_dead INTEGER,
  guards TEXT, inn_defense_boost INTEGER, attack_log TEXT
);
```

### Communication

```sql
CREATE TABLE messages (id, from_player, to_player, message_type, message, is_read, created_at);
CREATE TABLE news (id, message, category, player_name, created_at);
CREATE TABLE pvp_log (id, attacker, defender, attacker_level, defender_level, winner, gold_stolen, xp_gained, attacker_hp_remaining, rounds, created_at);
CREATE TABLE discord_gossip (id, direction, author, message, created_at, processed);
```

### Trading & Economy

```sql
CREATE TABLE trade_offers (id, from_player, to_player, items_json, gold, status, message, created_at, resolved_at);
CREATE TABLE auction_listings (id, seller, item_name, item_json, price, listed_at, expires_at, buyer, status, gold_collected);  -- fixed price, no bidding
CREATE TABLE bounties (id, target_player, placed_by, amount, placed_at, claimed_by, claimed_at, status);
```

An `item_json` value in the auction listings and the guild bank is written and read through `ItemJson.WriteStore` and `ItemJson.ReadStore` (`Scripts/Core/ItemJson.cs`, 1.3.5): PascalCase names with `IncludeFields = true`, so an item's loot effects are kept. The inheritance queue uses `ItemJson.Inheritance` (camelCase with `IncludeFields`).

### World Bosses & Permadeath Memorial

```sql
CREATE TABLE world_bosses (id, boss_name, boss_level, max_hp, current_hp, boss_data_json, started_at, expires_at, status);
CREATE TABLE world_boss_damage (id, boss_id, player_name, damage_dealt, ...);
CREATE TABLE world_boss_rewards (...); CREATE TABLE world_boss_events (...);
CREATE TABLE fallen_legacy (...);      -- permadeath memorial and heirloom
CREATE TABLE rage_victims (...);
```

### Wizard Tools

```sql
CREATE TABLE wizard_log (id, wizard_name, action, target, details, created_at);
CREATE TABLE wizard_flags (username PRIMARY KEY, is_frozen, is_muted, ...);
```

### Bans (v0.60.5)

```sql
CREATE TABLE banned_ips (
  ip_address TEXT PRIMARY KEY,           -- Single IP or CIDR
  reason TEXT, banned_at TEXT, banned_by TEXT,
  associated_username TEXT               -- Indexed; lifts on /unban
);
```

`IsIpBanned` does fast exact-match first, then scans CIDR rows (filtered by `LIKE '%/%'`). `CidrContains(cidr, ip)` does bit-mask comparison; supports IPv4 and IPv6.

Per-IP registration rate limit: `MaxRegistrationsPerIpPer24h = 3`, enforced in `RegisterPlayer`. Loopback IPs skipped.

### Permadeath Archive (v0.60.0)

```sql
CREATE TABLE deleted_characters (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  username TEXT, display_name TEXT,
  player_data TEXT,                      -- Archived JSON
  deleted_at TEXT, expires_at TEXT       -- 7-day retention
);
```

Indexed on `LOWER(username)` and `expires_at`. Opportunistic purge of expired rows on each delete.

### Server Settings (v0.60.7)

```sql
CREATE TABLE server_config (
  key TEXT PRIMARY KEY, value TEXT,
  updated_at TEXT, updated_by TEXT
);

CREATE TABLE server_config_schema (
  id INTEGER PRIMARY KEY,
  schema_json TEXT,                      -- Full ServerSettingsRegistry JSON
  published_at TEXT
);

CREATE TABLE server_config_apply_queue (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  key TEXT, value TEXT, requested_at TEXT
);
```

Detailed in [Section 17](#17-server-settings-registry).

### Bot Detection (v0.60.4)

```sql
CREATE TABLE bot_detection_snapshot (
  id INTEGER PRIMARY KEY,
  snapshot_at TEXT, snapshot_json TEXT
);
```

Single-row, UPSERTed every 30s.

### Guilds (v0.52.0)

```sql
CREATE TABLE guilds (name PRIMARY KEY, display_name, motto, leader_username, bank_gold, created_at);
CREATE TABLE guild_members (username PRIMARY KEY, guild_name, rank, joined_at);
CREATE TABLE guild_bank_items (id, guild_name, item_name, ...);
```

### Accounts and Telemetry
- `login_tokens` (1.2.8): remember-me login tokens.
- `mail_requests`, `account_tokens`, `account_security_log` (1.3.4): password self-reset by email (`SqlSaveBackend.AccountMail.cs`); see `DOCS/MULTIPLAYER_ARCHITECTURE.md`, Account Mail.
- `telemetry_consent` (1.2.7, `SqlSaveBackend.Telemetry.cs`): opt-in telemetry.

The backend creates many more tables than this section lists (teams, sieges, combat events, admin commands, pending purges, inheritance and others); `SqlSaveBackend.cs` is the full list. The web proxy creates its own tables too (`balance_config`, `admin_config`, `remote_combat_events`, `mail_limits`, `account_token_stamps`).

### Atomic Operations
- Gold theft via `json_set()` + `MAX(0, ...)` (no full save load required)
- Trade resolution: compare-and-set `UPDATE trade_offers SET status WHERE id AND status = 'pending'` with returned row count to determine winner of accept-vs-cancel races (v0.57.6 dup fix)
- World boss kill credit: `UPDATE world_bosses SET status = 'defeated' WHERE id AND status = 'active'` -- exactly one caller wins, becomes the killing-blow attributor (v0.57.6)

---

## 17. Server Settings Registry (Admin Tunables)

**File**: `Scripts/Systems/ServerSettingsRegistry.cs` (v0.60.7)

Schema-driven framework for admin-tunable runtime settings. Each setting is a `ServerSettingDescriptor`:

```csharp
public class ServerSettingDescriptor {
  string Key, Label, Category;
  SettingType Type;                      // Bool, Int, Float, String
  string DefaultValue;
  double? MinValue, MaxValue;
  int? MaxLength;
  string Description, ChangeImpact;
  Func<string> CurrentValue;             // Read from GameConfig
  Action<string> Apply;                  // Write to GameConfig
  Func<string, (bool ok, string? error)>? CustomValidator;
}
```

The registry's `All` list is the single source of truth. The same descriptor drives:
- Web UI form rendering (Bool -> select, Int/Float -> number input with HTML5 min/max, String -> text)
- Schema publish to `server_config_schema` (read by `web/ssh-proxy.js` GET endpoint)
- Server-side validation in `ServerSettingsRegistry.Validate(key, value)`
- Live apply via `ApplyConfigValue(key, value)` (drained from `server_config_apply_queue` every 1s by `MudServer.ServerSettingsApplyLoopAsync`)

### Settings (10 tunables)

**Death**:
- `default_starting_resurrections` (int 0-99, default 3)
- `online_permadeath_enabled` (bool, default true)

**Difficulty**:
- `xp_multiplier` (float 0.1-10.0)
- `gold_multiplier` (float 0.1-10.0)
- `monster_hp_multiplier` (float 0.1-10.0)
- `monster_damage_multiplier` (float 0.1-10.0; basic-attack-only by descriptor)

**Access**:
- `disable_online_play` (bool)
- `idle_timeout_minutes` (int 1-60)

**Communication**:
- `motd` (string max 500)

**Privacy** (1.2.7):
- `telemetry_prompt` (bool, default false): ask players once whether to share combat data

`max_dungeon_level` was deliberately excluded from the registry (capping below 100 breaks the Old God boss floors and ending sequence). It remains tunable via SysOpConfig file for BBS sysops.

### Apply Pipeline
```
Web admin POST /api/admin/server-settings/:key { value }
  -> Schema-side validation (web/ssh-proxy.js, mirrors C# Validate)
  -> UPSERT server_config (persists)
  -> INSERT server_config_apply_queue (live-apply request)
Game (every 1s):
  DrainServerConfigApplyQueue()
  -> for each row: ApplyServerConfigToGameConfig -> registry.ApplyConfigValue
  -> DELETE row
```

### Persistence on Startup
`SqlSaveBackend.LoadServerConfigIntoGameConfig()` runs in the backend constructor (after `InitializeDatabase`, before `PublishServerSettingsSchema`). Reads every `server_config` row, applies via the registry. Admin choices are in effect by the time the first session connects.

### BBS / SysOpConfig Bypass (v0.60.7)
`SysOpConfigSystem.LoadConfig()` and `SaveConfig()` early-return in MUD/online mode. The file-based config is BBS-only; MUD uses `server_config` as the single source of truth. Without this, the file load would overwrite registry-applied values on every session init (e.g. blanking the MOTD an admin had set via the web UI).

Online (1.3.20), `SysOpConfigSystem.SaveSetting` writes a console setting that has a server setting key (message of the day, the four multipliers, idle timeout, online play) to `server_config`, so every door node, later launch and the game server's in-game admin console after a restart see it; theme and server address stay per session, and `--idle-timeout` on the command line beats the saved value. `GameEngine.ConsoleAccessFor` (1.3.20) decides which console `%` opens on the character screen: the admin console at wizard level God or above on the game server, the SysOp Console at the drop file's security level in a BBS door, and the admin console for names given with `--admin` in a Simple online process.

---

## 18. Permadeath & Resurrection

**File**: `Scripts/Systems/PermadeathHelper.cs`

Online characters start with `Resurrections = GameConfig.DefaultStartingResurrections` (admin-tunable, default 3). Each death decrements the counter and full-heals to 50% MaxHP. At 0, the next death is permadeath: the character file is deleted, archived in `deleted_characters` for 7 days, broadcast server-wide in red, and entered in the news feed.

### Three Death Entry Points
- `CombatEngine.HandlePlayerDeath` -- combat
- `LocationManager.HandlePlayerDeath` -- non-combat location event
- `GameEngine.HandleDeath` -- system-initiated

All three short-circuit on `SessionContext.IsIntentionalExit == true` (set by the first handler that processes the death) to prevent double-fire.

### Online vs Single-Player Behavior

- **Online + permadeath enabled (default)**: combat death decrements `Resurrections`. At 0 -> permadeath. Single auto-revive flow, no Temple/Deal/Accept menu.
- **Online + permadeath disabled** (admin toggle): combat death routes through the legacy `PresentResurrectionChoices` menu (Divine Intervention / Temple / Deal with Death / Accept Fate). Resurrection counter no longer consulted; no character is ever erased.
- **Single-player**: always uses the legacy menu.

### Arrest Combat
Royal Guards "subdue" murderers non-lethally. `Character.IsArrestCombat = true` flags the fight; `HandlePlayerDeath` short-circuits at HP=1 with `Outcome = PlayerEscaped`, no resurrection consumed, no permadeath check, no broadcast. Player is hauled to prison via `LocationExitException(GameLocation.Prison)`.

### World-State Purge on Permadeath
`SqlSaveBackend.PurgePlayerWorldState(username)` runs inside `PermadeathHelper.PurgeDeletedCharacterAsync`, which every online delete path calls BEFORE `DeleteGameData` so joined queries still resolve the username. Single-transaction purge of 13 tables (guild_members, online_players, sleeping_players, creation_rolls, messages, trade_offers, bounties, auction_listings, world_boss_damage, the pvp_log rows the character won, pending_inheritance, pending_gold_transfers, undelivered world_boss_rewards); wizard_flags stay with the account. In-memory hooks (via `PermadeathPurgeHook`) clear `GodSystem.playerGods[username]` (decrementing the god's believer count) and `RelationshipSystem` per-player NPC opinion cache. `wizard_log`, `news` and the other `pvp_log` rows are preserved as historical record.

### Suppress-Disconnect-Save
Permadeath sets `SessionContext.IsIntentionalExit = true` and `PlayerSession.SuppressDisconnectSave = true` before deleting the row. Prevents the emergency-save-on-disconnect path from re-INSERTing the freshly-deleted character. Plus an in-memory blacklist (`SqlSaveBackend.MarkUsernameErased`) checked at the top of every `WriteGameData` call as belt-and-suspenders.

---

## 19. Bot Detection

**File**: `Scripts/Server/BotDetectionSystem.cs` (v0.60.0+)

Per-player combat-input cadence tracking. Rolling 30-sample window of inter-input intervals; tracks mean, stddev, consecutive-fast streaks, total flag count.

### Flag Thresholds (constants in `BotDetectionSystem`)
- Mean interval below `SuspectMeanMs` (60ms)
- Stddev below `SuspectStdDevMs` (20ms) (low variance = bot)
- `SuspectConsecutiveCount` (20) or more consecutive inputs faster than `FastThresholdMs` (40ms)

A session is flagged "BOT_SUSPECT" (logged) only when all three conditions hold at once, at most once per 60 seconds (`FlagCooldownSeconds`). No automated action is taken.

### Snapshot to DB (v0.60.4)
`BotDetectionSnapshotLoopAsync` in `MudServer` runs every 30s, writes the full `Snapshot()` (thresholds + per-session metrics) as JSON to a single `bot_detection_snapshot` row. The web admin polls `GET /api/admin/bot-stats` and renders a sortable table with per-cell flag-state highlighting.

### Read-Only by Design
The system is instrumentation-only. No automated kicks, throttles, or rate limits. The intent is to give the sysop visibility before tuning thresholds against real data. v0.57.21 prototyped a "press X to continue" anti-bot prompt and reverted same-day after community pushback; the lesson is to keep anti-automation server-side rather than as visible prompt friction.

---

## 20. GMCP Integration

**File**: `Scripts/Server/GmcpBridge.cs` (v0.60.0)

Generic MUD Communication Protocol support for Mudlet, MUSHclient, TinTin++, and other MUD clients with structured-data panes.

### Wire Format
Standard GMCP framing per spec: `IAC SB GMCP "Package.Name" SP "{json}" IAC SE` with 0xFF byte doubling inside SB. JSON payloads use `JsonNamingPolicy.CamelCase` for Achaea-compatible client scripts.

### Negotiation
Bundled into the existing TTYPE probe at session connect. Initial telnet packet extends from 6 bytes to 9 to add `IAC WILL GMCP` (0xFF 0xFB 0xC9). `ProbeTtypeAsync` reads back `IAC DO GMCP` or `IAC DONT GMCP` in the same 250ms window. `gmcpEnabled` flag flows through to `SessionContext.GmcpEnabled`.

### Packages Shipped
| Package | Trigger | Payload |
|---|---|---|
| `Char.Vitals` | Top of `BaseLocation.LocationLoop` (delta-tracked, only when changed) | `{ hp, maxHp, mp, maxMp, sp, mental, maxMental, combatSp, maxCombatSp }` (v1.1.15: mental and maxMental added, both modes; 1.3.9: combatSp and maxCombatSp are the fight stamina, while sp stays the Stamina stat) |
| `Char.Status` | Every location change | `{ name, class, level, race, gold, bank, xp, location }` |
| `Room.Info` | Every location change, every dungeon room move and every dungeon room view, each draw of a Main Street district screen (1.3.10), and Main Street again when the player leaves a district with R | `{ num, name, area, exits }` (exits filled for town locations, districts and dungeon rooms). A district's `num` is a text id (`district:MerchantRow`), not a location number; its exits are the town locations it lists and Main Street |
| `Comm.Channel.Text` | All chat broadcasts | `{ channel, talker, text }` |
| `Char.Death` | At top of `HandlePlayerDeath` | `{ killer, resurrectionsLeft }` |
| `Client.Menu` | Web client sessions only (2.0). Sent when a screen draws its menu, never per keystroke: Main Street (both layouts, `MainStreetWebMenu.cs`), the dungeon room view (`EmitRoomMenu`), the combat owner's dungeon fight prompt and the PvP prompt (`CombatEngine.WebMenu.cs`) | `{ screen, oneKey, round?, groups: [{ label, items: [{ key, label, enabled }] }], hint?: { text, label } }`; screen is `main_street`, `main_street_classic`, `dungeon_room`, `combat` or `combat_pvp`. Built from the list the screen's key handler reads (`MainStreetLines`, `RoomActions`, the handler's cases); `enabled` is false where the handler takes the key but refuses it. The dungeon room sends each action's printed key (`DrawKey`, 1.3.10): `*` Inventory and `%` Status, the global keys, while the room still takes `I` and `=` typed. On the combat screens (1.3.10) the list is exactly the keys the text menu drew this round: an action that cannot be taken (Aid Ally with no ally in need, Rescue, a Miracle not offered, Save, Rage, Backstab, Smite, Coat Blade, the herb pouch, and Power Attack, Precise Strike, Fight to Death and Beg for Mercy in PvP) is left out, and a key left out still does what it did when typed. `oneKey` (1.3.9) is true when the page may send a menu key on one press: the character has one key menus on (`WebMenuKeysNeedEnter` false, the default) and is not in screen reader mode (`WebClientMenu.OneKey`). `round` (1.3.9) is the fight's current round on a combat screen and is left out elsewhere. `hint` only when the text menu printed that line. Labels in the session's language |
| `Client.Waiting` | Web client sessions only (1.3.9). At the start of each stream input read (`ReadLineInteractiveAsync`, `GetMaskedInput`), and with `poll` true when a poll that throws away the key it catches starts listening (the auto-combat stop key, the opening story skip) (`GmcpBridge.EmitWebWaiting`, `EmitWebPollWaiting`) | Empty for a read, `{ poll: true }` for a poll. Tells the page the game is reading input now, in any language. Goes to the session that owns the terminal being read (a grouped follower's terminal read on the leader's session reaches the follower), written under that terminal's writer lock; straight to the owner's stream, so a spectator never gets it |
| `Room.Detail` | Web client sessions only (2.0). Each dungeon room view (`EmitRoomDetail`) | `{ name, level, theme, themeId, header, danger: { rating, max }, status, boss, exits: [{ key, description, state, stateLabel }], features }`: what the room text shows. `theme` is the translated short name; `themeId` (phase 3a) is the `DungeonTheme` name, the same in every language, for the scene art. Exit state is `cleared`, `fully_cleared` (only where the text says it), `explored` or `unknown`; no target room, no trap |
| `Client.Enemies` | Web client sessions only (2.0 phase 3a). Beside `Char.Combat.Start`, and beside `Char.Combat.Enemies` when the names or families changed since the last one of the fight (`GmcpBridge.EmitWebEnemies`) | `{ enemies: [{ name, family }] }`: the same members in the same order as the enemy list, `family` the monster family for the sprite (`Monster.ArtFamilyName`: `FamilyName`, or a floor boss's theme family since 1.3.11; empty when none) |
| `Client.Footer` | Web client sessions only (2.0 phase 3a). When the status line draws and a value changed since the last one (`BaseLocation.EmitWebFooter`) | `{ potions, maxPotions, lives, maxLives, livesKind, xpPercent }`: potions as the potion line prints them (`Healing` of `MaxPotions`); the lives or revives counter (`livesKind` `lives` or `revives`) and the XP percent only where the line prints them (`StatusLineLives`, `StatusLineXpPercent`, the rules the line itself uses) |
| `Client.Sheet` | Web client sessions only (2.0 phase 3a). As the Character Status sheet draws (`BaseLocation.EmitWebSheet`), once per sheet | `{ title, name, classId, basic, level, combat, equipment, totals }`: the sections the G2 layout shows, labels from the text's own Loc strings without padding and colon, values as the text prints them, each equipment slot with its item name and stats or its empty word. Only for the character the session plays (its engine's `CurrentPlayer`) |
| `Client.Map` | Web client sessions only (2.0 phase 3a). With each dungeon room draw, beside `Room.Detail` (`EmitWebMapForRoom`), and as the map screen (M) draws (`DungeonLocation.EmitWebMap`); neither for the screen reader | `{ level, theme, themeId, explored, total, cleared, room, location, bossDefeated, rooms: [{ x, y, kind }], links: [{ x1, y1, x2, y2 }] }`: rooms at their `BuildRoomPositionMap` places with the symbol the text prints (`here`, `boss`, `stairs`, `cleared`, `monsters`, `safe`, and `unknown` for a "?") and the corridors it draws. Explored rooms and the current one are always listed. An unexplored room is `unknown` with nothing else about it, and is listed only when exits that are not hidden and unrevealed lead to it from the entrance or a room the player has seen. A corridor through a hidden, unrevealed exit is never listed, though the text map draws it. `room` is the current room's id, as `Room.Info` sends it |

In group play (1.3.9), `EmitVitalsToGroup` and `EmitVitalsToFollower` send each grouped player's `Char.Vitals` to that player's own session, beside every leader vitals send in combat, when a follower's turn opens and at the shared rests. The change check uses that session's own baseline and runs, with the write, under that session's `GmcpVitalsLock`; the frame is written under the follower terminal's writer lock (`TerminalEmulator.RunUnderWriterLock`) before the stream lock, and only when the session still owns that terminal. The combat-end send to the group does not depend on the leader having GMCP. `Char.Combat.Party` and `Char.Combat.Enemies` still go to the leader only.

The web client capability (`SessionContext.WebClient`, 2.0) is true only for a session whose `ConnectionType` is `Web` and that has `GmcpEnabled`. It is a display preference only: `X-Client` is not limited to loopback, so any client can claim it, and no game rule reads it. `GmcpBridge.EmitWebClient` writes to the current session only; `EmitTo` refuses every web client package (`GmcpBridge.WebClientPackages`: `Client.Menu`, `Room.Detail`, `Client.Enemies`, `Client.Footer`, `Client.Sheet`, `Client.Map`, `Client.Waiting`).

Strict opt-in: SSH-relayed, BBS and Electron sessions and any other websocket client skip GMCP entirely via early-return on `!ctx.GmcpEnabled`. The play page (`/play/`) gets GMCP because the web proxy answers the offer for it (Section 36). Synchronous per-stream lock prevents interleaved frames.

### Shipped Since
The server now also emits `Char.StatusVars`, `Char.Items.List`, `Char.Skills.List` and the combat packages `Char.Combat.Party`, `Char.Combat.Enemies`, `Char.Combat.Start`, `Char.Combat.End` and `Char.Combat.Killed` (`GmcpBridge.cs`, `CombatEngine.cs`). Each enemy in `Char.Combat.Enemies` carries `isBoss`, true for a boss or a champion as before, and since 1.3.10 `rank`, exactly one of `boss` (`IsBoss`), `champion` (`IsMiniBoss` and not a boss) or `normal`; a change of rank is sent like a change of HP (`GmcpBridge.EnemyRank`). Each spell in `Char.Skills.List` carries the mana a cast costs that player (`SpellSystem.CalculateManaCost`) and the level at which the spell opens for the class (`SpellSystem.GetLevelRequired`), since 1.3.5. Each ability in `Char.Skills.List` carries the stamina cost charged, tier increase included (`ClassAbilitySystem.GetEffectiveStaminaCost`, 1.3.6). `Core.Supports.Set` is recorded per session but changes nothing yet.

---

## 21. Group Cooperative Dungeons & Spectator Mode

### Group System
**File**: `Scripts/Server/GroupSystem.cs`

Cooperative dungeon parties for MUD mode. Form via `/group <player>`. Player accepts via `/accept`; declines via `/deny`. Group max size `GroupMaxSize = 5` (leader + 4), min level `GroupMinLevel = 5`, invite timeout `GroupInviteTimeoutSeconds = 60`, combat input timeout `GroupCombatInputTimeoutSeconds = 30`.

### Combat Architecture
Each player runs their own action loop with the full action set (spells with target selection, tactical actions, individual retreat, quickbar abilities). Round-by-round status broadcast to all members. Leader death doesn't end combat -- surviving players fight on. Monster special abilities target every party member. `BroadcastGroupCombatEvent`, `BroadcastGroupedPlayerLocalized`, `MonsterAttacksCompanion` all carry the dungeon-only filter so followers in town don't get spammed with combat lines.

### Loot
Dice-roll system. Each item rolls each player; higher roll wins. Per-item Pass / Equip / Take prompts to followers. Cascade through party if leader passes. Equipment comparison overlay on each prompt.

### XP / Gold Distribution
`DistributeGroupRewards`: gold is split evenly across alive party members; each grouped player's XP is worked out from their own level against the monster's. Followers get same multipliers as leader (Blood Moon, NG+ cycle, settlement buffs, knight bonus, etc.). NPC teammates get catch-up XP (+10% per level behind, no cap). Per-slot percentage (auto-redistributed on teammate death).

### Spectator Mode
**Files**: `Scripts/Core/GameEngine.cs` (RunSpectatorModeUI, RunSpectatorLoop), `Scripts/UI/TerminalEmulator.cs` (`AddSpectatorStream`, `RemoveSpectatorStream`, `ForwardToSpectators`)

Live read-only viewport into another player's session. Pre-login menu offers `[S] Spectate a Player`. Target player accepts via `/accept`, denies via `/deny`. Once active: target's full terminal output streams to the spectator's session via `_spectatorStreams`. Multiple spectators per target supported. Target can `/spectators` (list), `/nospec` (disable). Spectators are exempt from the idle watchdog and excluded from global broadcasts. Web admin "snoop" feature uses the same plumbing (admin-side via SSE, target sees nothing).

---

## 22. Guild System

**File**: `Scripts/Systems/GuildSystem.cs` (v0.52.0)

Player-formed guilds with persistent membership and shared bank.

### Schema
```sql
guilds (id, name, leader_username, bank_gold, motd, created_at)
guild_members (username, guild_name, rank, joined_at)
```

### Slash Commands (12)
`/guild`, `/gcreate`, `/ginvite`, `/gleave`, `/gkick`, `/ginfo`, `/gc` (guild chat), `/gbank`, `/gwithdraw`, `/gdeposit`, `/grank`, `/gtransfer`. Invites are held in `GuildSystem`'s `pendingInvites` map; they expire on timeout. Membership cache (`guildDisplayNameCache`) for `/who` rendering.

### Mechanics
- Guild XP bonus: +2% per member (cap +10%), applied in 4 XP paths in `CombatEngine`, the group path included
- Item bank deposit / withdrawal with SQLite transaction (single-writer race fix v0.52.10)
- Guild leader transfer with broadcast (`gtransfer`)
- Public guild board on Main Street showing ranked guilds by member count, bank, online status

---

## 23. World Boss Raid System

**File**: `Scripts/Systems/WorldBossSystem.cs`, `Scripts/Data/WorldBossData.cs` (v0.48.2)

Server-wide raid bosses. Since v1.1.4 a boss spawns daily at 8 PM Eastern (`WorldBossSpawnHourEastern`) whether or not anyone is online, for a 3-hour nightly window over up to 3 nights, with 120s and 300s re-entry cooldowns after a retreat or a fall (`GameConfig.cs`, the WorldBoss constants). The reward tiers and anti-solo notes below predate that rework.

### 8 Bosses
Each with 3 phases, escalating abilities, themed loot. Spawned with `boss_data_json` snapshot for full data preservation across restarts.

### Combat
Each player runs their own combat loop against a **shared HP pool** atomically tracked via `SqlSaveBackend.RecordWorldBossDamage`. Returns `(remainingHp, wasKillingBlow)` -- exactly one player wins the kill credit via the conditional UPDATE described in Section 16. World-boss-exclusive loot affixes: `BossSlayer` (+10% damage vs bosses) and `TitanResolve` (+5% max HP). Both work in regular combat too.

### Reward Tiers
By contribution share: MVP 3.0x, Top 3 2.5x, Top 25% 2.0x, Top 50% 1.5x, Any 1.0x. Plus +25 Fame for kill credit, +15 Fame for any contribution. Achievements: World Slayer, Boss Hunter, Legend Killer, MVP.

### Anti-Solo
Presence aura (5-8% MaxHP/round) plus boss attacks make solo attempts lethal in 4-5 rounds. 60s death cooldown prevents corpse-running.

---

## 24. Discord Bridge

**Files**: `Scripts/Systems/DiscordBridge.cs`, `web/ssh-proxy.js` (Discord bot side), shared SQLite `discord_gossip` table.

### Bidirectional Mirror
`/gossip` channel mirrors to a designated Discord channel (`#in-game-gossip`) and back. The C# game writes outbound rows to `discord_gossip` on `/gos`. The Node bot (running inside `usurper-web`) polls the outbound rows every 250ms, claims them in a single transaction and posts them to Discord; the game drains the inbound rows every 250ms and broadcasts them in-game. Re-entrant `_discordPollInFlight` guard prevents overlap (the v0.57.13 hotfix that stopped duplicate posts).

### Configuration
`DISCORD_BOT_TOKEN` + `DISCORD_GOSSIP_CHANNEL_ID` env vars on `usurper-web` systemd service. Optional `DISCORD_STATS_CHANNEL_ID` for the auto-updating live `#server-status` embed (60s timer, edits in place, posts on bot ready, self-heals on missing message).

### Anti-Abuse
Inbound rate limit 1 msg / 3s per Discord user, 200-char truncate, `@everyone` / `@here` / role mentions neutered with zero-width space, control chars stripped. `allowedMentions: { parse: [] }` on outbound. Discord users appear in-game as `Name (Discord)`.

### Login / Logout Announcements
`DiscordBridge.QueueSystemEvent(message)` writes to `discord_gossip` with sentinel author `__SYSTEM__`. Node poll detects and renders as italic `*Name has entered the world.*` rather than the standard `**Name** *(in-game)*: msg` format. Wired into `OnlineStateManager.StartOnlineTracking` (after `RegisterOnline`) and `Shutdown`. Alt-character switching does not fire events.

### Discord Commands
`!who` / `!online` -- current online list (bypasses gossip relay path, no rate limit).
`!help` -- command list.

---

## 25. Story & Narrative Systems

### Story Progression
**File**: `Scripts/Systems/StoryProgressionSystem.cs`

13 chapters (`FinalConfrontation` is kept as an alias of `TheFinalConfrontation`): Awakening -> FirstBlood -> TheStranger -> TheFirstSeal -> FactionChoice -> RisingPower -> TheWhispers -> FirstGod -> GodWar -> TheChoice -> Ascension -> FinalConfrontation -> Epilogue.

22+ story flags (bitmask) plus named flags via `StoryProgressionSystem.SetStoryFlag(flag, bool)`. Per-Old-God states: Unknown -> Imprisoned/Dormant/Dying/Corrupted/Neutral -> Awakened/Hostile/Allied -> Saved/Defeated/Consumed.

### Endings
**File**: `Scripts/Systems/EndingsSystem.cs`

5 endings:
1. **Usurper** (Dark) -- alignment < -300 OR destroyed 5+ gods -> consume all, become sole god
2. **Savior** (Light) -- alignment > 300 OR saved 3+ gods -> restore pantheon, join as equal
3. **Defiant** (Independent) -- balanced alignment, kill all gods, stay mortal
4. **True Ending** -- all 7 seals + Awakening 7 + companion grief + spared 2+ gods + balanced alignment -> become "The Bridge"
5. **Dissolution** (Secret) -- Cycle 3+ + completed 2+ endings + max awakening + truth revealed + all wave fragments -> dissolve into Ocean, save deleted

NG+ ending records persist in `MetaProgressionSystem.UnlockedEndings` (account-scope) AND `StoryProgressionSystem.CompletedEndings` (character-scope). Prestige class unlocks check the union (so a re-rolled character keeps prestige access from a previous immortal).

### Ocean Philosophy
**File**: `Scripts/Systems/OceanPhilosophySystem.cs`

8 awakening levels (0-7), 10 wave fragments, 13+ awakening moments. Triggered by companion grief, dream sequences, Old God boss outcomes, location-specific lore, Old God lore songs at Music Shop. Core theme woven through dialogue: "You are not a wave fighting the ocean. You ARE the ocean, dreaming of being a wave."

### Seven Seals
**File**: `Scripts/Systems/SevenSealsSystem.cs`

Floors 0 (town), 15, 30, 45, 60, 80, 99. Each reveals a fragment of the truth about Manwe and the broken pantheon. All 7 + max awakening unlocks the True Ending.

### Other Narrative Systems
- **DreamSystem** (~30+ dreams) -- triggered at Inn rest, scale with awakening level, narrative arcs (Amnesia, Companion Grief, Old God prophecy, etc.)
- **StrangerEncounterSystem** -- 9 Noctura disguises, escalating encounters
- **TownNPCStorySystem** -- 6 NPCs with 4-5 story stages each (Marcus, Elena, Bartholomew, Greta, Pip, Ezra)
- **CycleDialogueSystem** -- NG+ aware (Cycle 1: normal, Cycle 2: deja vu, Cycle 5+: full acknowledgment)
- **CulturalMemeSystem** -- world-meme propagation across NPC populations
- **AmnesiaSystem** -- reveals the player's forgotten past as a fragment of Manwe
- **GriefSystem** -- companion / NPC death consequences (combat penalties, dream triggers, awakening)
- **BetrayalSystem** -- NPC betrayal mechanics (loyalty, revenge, faction)
- **MoralParadoxSystem** -- complex moral choices with alignment implications
- **DivineBlessingSystem** -- prayer / lifesteal / combat buff via worshipped god
- **GodSystem** -- player-godhood and elder-god worship registry
- **ArtifactSystem** -- 7 Old God artifacts with stat bonuses and divine-armor scaling
- **MetaProgressionSystem** -- account-scope ending unlocks, NG+ starting bonuses, account achievements

---

## 26. Quest System

**File**: `Scripts/Systems/QuestSystem.cs`

### Quest Types
Combat (KillMonsters, KillSpecificMonster, KillBoss), Dungeon (ReachDungeonFloor, ClearDungeonFloor, ExploreRooms), Equipment (BuyWeapon, BuyArmor, BuyAccessory, BuyShield), Social (TalkToNPC, DeliverItem, Assassinate, Seduce, DefeatNPC), Collection (CollectGold, CollectItems, CollectPotions). Removed in v0.53.7: FindArtifact (impossible), RescueNPC (broken).

### Quest Difficulty (1-4)
Adjusts target monster level: `playerLevel + (difficulty - 2) * 3`, capped to `playerLevel +/- 10`. Floor objectives capped to player's accessible range AND `GameConfig.MaxDungeonLevel`.

### Quest Sources
- **Quest Hall** -- general quests + bounties
- **King's Bounties** -- monarch posts contracts on criminals / enemies
- **Royal Audience** -- per-king custom quests at Castle
- **Open Contract Bounties** -- kill any NPC with a bounty for instant payout (no claiming required)

### Daily Quest Limit (`MaxQuestsPerDay = 3`)
Tracked at claim time via `RoyQuestsToday`. Reset at daily reset.

### Placed targets (1.3.10)
The royal artifact quest (a Relic Thief), Crown criminal bounties and bounty board champion quests name a target. When the quest is taken (`QuestSystem.PlaceTargets`) the target is placed on a dungeon floor of `player.Level + difficulty * 3`, at most the deepest floor the player can reach (`ReachableFloor`; a champion also stays within its tier's levels), and the objective names that floor. The target waits in one room of the floor and killing it completes the objective. The floor is saved as `QuestObjective.TargetFloor` (0, and for every save before 1.3.10, for none).

### Quest Aging
Online, the world reset ages every claimed quest once a day (`WorldSimService`); a player's own daily reset does not (`QuestSystem.WorldResetAgesQuests`, 1.3.10). Single player and a BBS door session in its own process age quests at the player's daily reset.

Online, the quests the world reset failed are kept as `world_state` key `quest_ended` (quest id and the time it failed, kept 30 days; `QuestSystem.EndedByWorldKey`, `WorldSimService`), so a server restart does not give one back from a player's save (1.3.11). No schema change.

### Quest Completion
Gold rewards reduced 7-10x in v0.52.5 (was overtuned). Failure penalties enabled. Abandoned quests serialize with `QuestStatus.Abandoned`.

---

## 27. Companion System

**File**: `Scripts/Systems/CompanionSystem.cs`

### 5 Companions

| Companion | Recruit Lvl | Role / Class | Can Die | Personal Quest |
|---|---|---|---|---|
| **Aldric** | 10 (Inn) | Tank / Warrior | Yes (moral trigger) | Confront demon from past (floors 55-65) |
| **Mira** | 20 (Temple Ruins) | Healer / Cleric | Yes (inevitable narrative) | Accept meaning of mercy (floors 40-50) |
| **Lyris** | 15 (floor 15 Forgotten Shrine) | Damage / Ranger | Yes | Recover the Deepwood mother-tree seed (floors 80-90) |
| **Vex** | 25 (Prison) | DPS / Assassin | Yes (disease, ~30 days) | Complete before-I-die list (floor 70+ OR daysWithVex >= 10) |
| **Melodia** | 20 (Music Shop, v0.49.0) | Support / Hybrid Bard | Yes | The Lost Opus (floors 50-60) |

### Death Consequences
- **Mira**: narratively inevitable; teaches letting go
- **Vex**: wasting disease with timer
- **Aldric**: triggered by player's moral choice (sacrifice mechanic)
- **Lyris / Melodia**: combat death possible

Companion death triggers `GriefSystem`, which applies combat modifiers (damage / defense / resist) and contributes to Ocean Philosophy awakening. Grief is "live" only if the deceased is still dead -- if revived (via admin console), grief auto-clears (v0.57.9).

### Equipment Sync
`CompanionSystem.SyncCompanionEquipment(wrapper)` is called after every successful equip/unequip on a companion-Character wrapper. Without it, edits to the wrapper don't flow back to the real `Companion` because the wrapper is rebuilt on every `GetCompanionsAsCharacters()` call. Originally affected 9 surfaces (Inn / Home / Team Corner equip and unequip and take-all), all wired in v0.57.7. Combat-loot equip uses the same sync (v0.53.13).

### Companion AI
Per-companion preferred-weapon-types whitelist gates auto-pickup so Aldric won't auto-equip a bow (v0.57.7). Uses `Equipment.CanEquip()` for full validation including class restrictions. Comparison prompt asks the player before equipping the auto-pickup target.

### Specialization
Companions can be assigned a specialization at Team Corner. Drives ability priorities (75% weight), spec-role bonuses, AI behavior. Free swap.

---

## 28. Relationship & Family Systems

### Relationships
**File**: `Scripts/Systems/RelationshipSystem.cs`

Bidirectional tracking. Levels (lower is closer): Hate (110) -> Normal (70) -> Friendship (40) -> Married (10). Daily cap: 2 steps per NPC per day (bypassed for milestone events: confession, marriage). Minimum 7 days acquaintance before NPC accepts marriage proposal. NPC proposal acceptance based on personality (20-95%).

### Romance Tracker
**File**: `Scripts/Systems/RomanceTracker.cs`

Per-player relationship registry: Spouses, Lovers, FWBs, Exes, Crushes. Multi-spouse polyamory supported. `GetRelationType` consulted by mingle / flirt filters and dialogue gating. ExSpouses tracked separately so dead/divorced spouses aren't shown as eligible romance candidates.

### Marriage Sync
On marriage / divorce / death, four data stores must agree:
1. `RelationshipSystem` (bidirectional values)
2. `RomanceTracker` (per-player Spouses list)
3. `NPCMarriageRegistry` (NPC-NPC marriages)
4. `Character.IsMarried` / `SpouseName` flags

The v0.53.7 / v0.53.10 audit found 17 sync bugs across 5 passes. All four stores are now updated atomically through `RelationshipSystem.ProcessDivorce()`, `RelationshipSystem.PerformMarriage()`, etc.

### Family
**File**: `Scripts/Systems/FamilySystem.cs`

Children provide stat bonuses: +50 HP, +5 STR, +3 CHA, +100 daily gold per child, +2% XP per child (each child past five counts half). Royal children +5 CHA and +500 gold. Children inherit traits from both parents. Aging via `NpcLifecycleHoursPerYear`. At 18, children become adult NPCs (`ConvertChildToNPC()`). Custody handled at divorce.

### CK-Style Parenting
24 age-appropriate moral dilemma scenarios at Home with Soul alignment effects. Each child has `LastParentingDay` (deprecated) / `LastParentingTime` (current, wall-clock since v0.57.6) cooldown. Birth alignment inheritance from parents.

### Factions
**File**: `Scripts/Systems/FactionSystem.cs`

Three factions: **The Crown** (Castle, requires Chivalry > 500, 10% shop discount), **The Shadows** (Dark Alley, requires Darkness > 200, 20% better fence prices), **The Faith** (Temple, 25% healing discount). NPCs can join and rotate based on alignment shifts.

### Castle Politics
**File**: `Scripts/Locations/CastleLocation.cs`, `Scripts/Core/King.cs`

Full political system: guard loyalty, treasury management, court factions (Loyalists, Reformists, Militarists, Merchants, Faithful), intrigue plots (assassination, coup, scandal, sabotage), political marriage, succession / heir system. NPC kings and player kings both have full systems. Knighthood (+5% damage / defense, "Sir" / "Dame" prefix) granted via Castle.

---

## 29. Achievement & Statistics

### Achievements
**File**: `Scripts/Systems/AchievementSystem.cs`

50+ achievements across 7 categories: Combat, Exploration, Economy, Social, Progression, Challenge, Secret.

5 tiers: Bronze, Silver, Gold, Platinum, Diamond. Tier-scaled Fame rewards. The table loads once, under a lock, and is marked loaded only after the load completes.

Notable: `first_steps`, `monster_slayer_1000`, `boss_killer`, `level_100`, `married`, `ruler`, `pvp_veteran`, `nightmare_master`, `completionist`, `first_blood`, `guardian_slayer`, `dedicated_adventurer`, `devoted_champion`, `legendary_devotion`, `world_boss_first`, `world_boss_5_unique`, `world_boss_25_total`, `world_boss_mvp`. Steam achievements wired through `OSC` markers in online mode.

### Statistics
**File**: `Scripts/Systems/StatisticsSystem.cs`

Per-player tracker via `PlayerStatistics` methods:
```
RecordMonsterKill, RecordDamageDealt, RecordDamageTaken,
RecordPurchase, RecordGoldSpent, RecordSale, RecordGoldChange,
RecordLevelUp, RecordDungeonLevel,
RecordPotionUsed, RecordHealthRestored, RecordResurrection, RecordDiseaseCured,
RecordWorldBossKill(bossType, damageDealt, isMVP)
```

Session summary on logout shows duration, combat stats, progress, economy, exploration. Incremental playtime accumulation (no inflation on save).

---

## 30. Localization

**Files**: `Scripts/Systems/LocalizationSystem.cs` (`Loc.Get` API), `Localization/{en,es,fr,hu,it,zh}.json`

### 6 Languages
English (~31,000 keys, source of truth), Spanish, French, Hungarian, Italian, and since 1.3.17 Simplified Chinese (`zh`), a partial language: a key it does not carry falls back to English, and `LocalizationIntegrityTests` (`PartialLangs`) checks the keys it carries for placeholders, empty values and banned punctuation. Each language file loaded lazily on first `Loc.Get` call (auto-detected from `Localization/` directory).

### API
```csharp
Loc.Get("key", arg0, arg1, ...)         // Format args via {0}, {1}
Loc.Initialize()                         // Eager-load all languages at startup
```

Fallback chain: current language -> English -> raw key. Format args must match between languages. New en.json keys must get matching keys in all 5 files. Translation batch limit ~700 keys per agent (32K output token limit on Claude).

### Per-Session Language
`GameConfig.Language` reads the current `SessionContext.Language` (a static field offline) so concurrent MUD players each see their own language. Language preference persists per-character in `PlayerData.Language`, restored on login.

### Compact Mode
Per-session via `SessionContext.CompactMode`. Toggled by `[Z]` key, `/compact` slash command, or in preferences. Uses tighter BBS-style menus. Independent of language and screen-reader mode.

### Screen Reader Mode
Strips box-drawing, decorative Unicode, color-bracketed menus. All locations have plain-text paths. Auto-detected on Windows console launches (skipped in WezTerm or door modes due to false-positive risk, v0.60.5).

### Translation Quality
Hungarian (v0.52.13), Italian (v0.52.13), French (v0.52.13) fully translated from English placeholders with multiple audit passes. v0.60.0 French audit found ~10 genuine gaps (most "untranslated" keys turned out to be intentional cognates like "Combat", "Faction", "Confession"). UTF-8 defense in depth: `Console.OutputEncoding = UTF8` set explicitly at startup since v0.60.0 (protects against systemd-on-Linux services running without UTF-8 locale where `Console.Out` defaults to ASCII).

---

## 31. Terminal & UI Layer

### TerminalEmulator
**File**: `Scripts/UI/TerminalEmulator.cs` (~3000 lines)

Output modes (auto-detected):
1. **MUD Mode** -- ANSI to network stream; supports per-spectator forwarding; `_prevInputWasCR` flag fixes Mudlet's `\r\n` double-Enter
2. **BBS Socket Mode** -- routes through `BBSTerminalAdapter` -> `SocketTerminal` (CP437 for SyncTERM / NetRunner)
3. **BBS Native Winsock Mode** (v0.54.7) -- raw `send()`/`recv()` P/Invoke on inherited handle, bypasses .NET socket finalizers (fixes EleBBS / Mystic relaunch bug)
4. **stdio Mode** -- ANSI codes via Console for SSH, Synchronet stdio
5. **Console Fallback** -- `Console.ForegroundColor`
6. **Plain Text Mode** -- screen-reader-friendly; strips box drawing, Unicode, and color tags

**Color system**: 30+ named colors (black, white, red, green, yellow, blue, cyan, magenta + bright_* and dark_* variants). Inline markup: `[bright_red]text[/]`. BBS-compatible ANSI palette uses bold+color pairs instead of 90-97 extended range (v0.47.2).

**Input**: `GetInput`, `ReadLineAsync`, `PressAnyKey`, `GetMaskedInput` (passwords, including BBS support). Custom backspace handling for SSH / pipe-redirected stdin.

**Spectator forwarding**: `_spectatorStreams` set; output methods call `ForwardToSpectators(text)`. Markup is rendered to a string before duplication.

**ServerEchoes flag**: controls whether the server owns the input line in ReadLineInteractiveAsync (echoes keystrokes, and erases-and-redraws the line when a message lands mid-typing). v1.0.6: true for direct raw TCP MUD clients (Mudlet, TinTin++, VIP Mud), the web terminal (`X-Client:Web`; xterm.js streams keystrokes and never echoes locally), and the SSH relay when it has put its PTY in raw mode (AUTH type `SSH;echo=1`, see `TerminalRawMode`). False for the desktop/Steam, BBS door, and Electron clients, which keep their own line editor; for those the server never erases the line and delivers messages on a fresh line followed by the redrawn prompt. The prompt redrawn is the tracked output line (`OutputLineTracker`), not GetInput's prompt argument. Reproduction harness: `Tests/Harness/input-stomping/`. 1.3.16: the line read takes one UTF-16 unit at a time, so the first half of a surrogate pair (an emoji) waits for its second half and the two are echoed together; backspace removes the last whole text element (an emoji, or a letter with its combining accent) and erases its width in columns.

### UIHelper
**File**: `Scripts/UI/UIHelper.cs`

Static utilities for 80-char box drawing. Widths are measured in terminal columns, not characters (`TextWidth`, 1.3.15): a Chinese, Japanese or Korean character or an emoji takes two columns and a combining mark none, so boxes, centred titles and table cells (`UIHelper.Cell`) line up in every script:
```
╔══════════════════════════════════════════════════════════════════════════════╗
║  Content with padding                                                        ║
╠══════════════════════════════════════════════════════════════════════════════╣
║  [K] Menu Option                                                             ║
╚══════════════════════════════════════════════════════════════════════════════╝
```

Methods: `DrawBoxTop/Bottom/Line/Separator`, `DrawMenuOption`, `DrawStatBar`, `DrawBoxLabelValue`, `FormatNumber`, `FormatGold`, `WriteBoxHeader`, `WriteSectionHeader`. Compact-mode and SR-mode have their own simpler layouts.

1.3.17: the combat screen measures its action menu, names, HP and status cells with `TextWidth` as well, and every row of the combat status box ends with a right border (`EndRow` in `CombatEngine`, padding to column 59).

### ANSI Art
**File**: `Scripts/UI/ANSIArt.cs`, `Scripts/UI/RacePortraits.cs`

Race / class portraits at character creation (10 races: Orc, Dwarf, Elf, Half-Elf, Troll, Gnoll, Gnome, Human, Halfling, Mutant; all 17 classes). Four class portraits are hand drawn (Magician, Assassin, Warrior, Paladin, in `RacePortraits.cs`); the other 13 (1.3.10) are 18 rows of 38 half block cells in `ClassPortraitArt.cs`, generated by `tools/class-portraits/class_portraits.py` from the class sprites, in 256 colours, or in 16 colours in a BBS session (a door, or connection type BBS on the online server). Plus monster silhouettes, Old God boss reveal art, splash screen, Death art, Treasure / Boss Victory / Level Up event art. SR mode short-circuits at `DisplayArt` / `DisplayArtAnimated` to plain text.

### AccessibilityDetection
**File**: `Scripts/UI/AccessibilityDetection.cs`

Win32 wrapper for `SystemParametersInfo(SPI_GETSCREENREADER, ...)`. Returns true on Windows when NVDA / JAWS / Narrator is active. macOS / Linux always return false (no equivalent system flag).

---

## 32. BBS Door Mode

**Files**: `Scripts/BBS/DoorMode.cs`, `Scripts/BBS/SocketTerminal.cs`, `Scripts/BBS/BBSTerminalAdapter.cs`, `Scripts/BBS/DropFileParser.cs`

### Modes
1. **Native Winsock** (v0.54.7) -- raw `send`/`recv` P/Invoke on inherited socket handle. Bypasses .NET Socket / NetworkStream wrappers. Fixed long-standing relaunch bugs on EleBBS / Mystic. `WSAStartup(2.2)` + `WSAEWOULDBLOCK` retry pattern. `DrainNativeInputBuffer` with `MSG_PEEK` flushes telnet line-mode `\r\n`. `NativeExitProcess` skipped for stdio-mode (NFU, Synchronet) since the child owns no socket.
2. **Socket I/O (legacy)** -- direct TCP socket from DOOR32.SYS handle. For unencrypted telnet (EleBBS, Mystic telnet).
3. **stdio Mode** (`--stdio`) -- stdin/stdout with ANSI. Required for SSH, Synchronet stdio, GameSrv, ENiGMA, WWIV.
4. **Serial**: a COM port in DOOR.SYS is recorded as `ConnectionType.Serial`, but no FOSSIL or serial I/O mode is implemented.

### Auto-Detection
DOOR32.SYS BBS-name auto-detection: Synchronet, GameSrv, ENiGMA, WWIV -> auto-enable stdio mode. `Console.IsInputRedirected` / `IsOutputRedirected` catches SSH / pipe-based transports. CP437 encoding auto-set for Synchronet stdio (`Console.OutputEncoding = CodePagesEncodingProvider.Instance.GetEncoding(437)`) to avoid garbled box-drawing.

### Drop File Parsing
`BBSSessionInfo`: `CommType`, `SocketHandle`, `UserName`, `SecurityLevel`, `TimeLeftMinutes`, `BBSName`, `Emulation`, `ScreenWidth`, `ScreenHeight`.

### Save Isolation
BBS saves stored in `saves/{BBSName}/` to prevent cross-BBS conflicts. Single-player saves in `saves/` (no namespace).

### Critical SSH Pitfall
BBS passes raw TCP socket handle for BOTH telnet and SSH. Writing to the raw socket on SSH bypasses encryption -> "Bad packet length" errors. Mitigation: `Console.IsInputRedirected` detection auto-routes SSH BBSes to stdio mode.

### `--auto-provision`
Trusted BBS sysops can pass `--auto-provision` so BBS-authenticated users get their game-server account auto-created on first connect. Only valid in the trusted-AUTH path, so it needs `--allow-trusted-auth` as well (1.3.11).

---

## 33. Steam Integration

**File**: `Scripts/Systems/SteamIntegration.cs`

Steamworks.NET wrapper for Steam achievements and lifecycle. Initialized in `Console/Bootstrap/Program.cs` BEFORE the door-mode branch so Steam is active for both standard console mode and the WezTerm-bundled `--local` Steam launch path. `steam_appid.txt` shipped in builds; auto-detected on first launch.

### Achievement Sync
In-game achievements that should sync to Steam are tagged via `OSC` markers in online mode. The Steam build path picks them up and calls `SteamUserStats.SetAchievement()`. Tier-Gold-and-above achievements broadcast server-wide AND to Steam.

### `steam_appid.txt` Pitfall
Stray `steam_appid.txt` in BBS game directories used to trigger the "Steam handles updates" message on auto-update (false positive). Fixed in v0.49.7: `VersionChecker` now skips Steam-build detection in BBS door mode regardless of the file's presence.

---

## 34. WezTerm Desktop Launcher

**Files**: `wezterm.lua`, `launchers/Play.bat`, `launchers/play.sh`, `launchers/Play-Accessible.bat`, `launchers/play-accessible.sh`

### Bundled Terminal
Standalone and Steam builds ship with WezTerm AppImage / .exe + 8 font files in 5 families (Cascadia Code, Fira Code, Hack, Iosevka, Kelmscott Mono), with JetBrains Mono as the configured default name. Double-click `Play.bat` / `play.sh` launches the game in a branded terminal window with custom title bar, dark navy / gold theme, integrated buttons and a tab bar shown even with one tab.

### Font Selection
In-game `[7] Terminal Font` preference writes `font-choice.txt`; WezTerm reads and auto-reloads. Font scaling 0.85x-1.4x persists in localStorage (Electron client) or via the same prefs file.

### Window Size
The window opens at 80x50 the first time. After that it opens at the size the player last left it at: `wezterm.lua` saves `<cols> <rows>` to `window-size.txt` beside it on `window-resized` (not in full screen, only a size from 80x24 to 400x200 that changed) and reads it before setting `initial_cols` and `initial_rows`. A missing, unreadable or out of range file keeps 80x50, and every read and write is under `pcall`, so a folder that cannot be written simply does not remember. The file is read with `io.open`, never watched, so a resize does not reload the config, and releases do not ship it, so an update keeps the player's size.

### Linux Launcher Fallback
`play.sh` rewritten in v0.52.6 with FUSE-fallback chain: WezTerm AppImage -> WezTerm with `APPIMAGE_EXTRACT_AND_RUN=1` -> system terminal emulators (gnome-terminal, konsole, alacritty, kitty, xterm) -> direct execution. Same chain in `play-accessible.sh` plus `--screen-reader` flag.

### Steam Integration
Steam launches via `Play.bat`. Title screen shows "Press any key" then enters the splash. Pre-character-load preferences (font, language, etc.) loaded from per-player credentials file. Saved characters' explicit `ScreenReaderMode` wins on character load.

---

## 35. Electron Graphical Client (Beta)

**Folder**: `electron-client/`

Optional Electron-based graphical client with Darkest Dungeon-inspired combat UI. Spawns the standard game binary as a child process with `--electron`, parses ANSI + OSC sequences via `src/ansi-parser.js`, and renders structured events into HTML overlays.

### Structured Events
`Scripts/UI/ElectronBridge.cs` emits `OSC]1337;usurper:{json}BEL` sequences (invisible in regular terminals). JS parser extracts the JSON payload and routes to `GameUI.handleGameEvent()`.

### Rendered Surfaces
- **Combat**: DD-style battlefield with party left, monsters right, ability bar at bottom, combat log
- **Dungeon Map**: canvas grid with corridor lines
- **Inventory**: paperdoll + backpack; equip flow uses command-protocol pattern (multi-step C# <-> JS)
- **Character Status**: portrait + stats + attribute grid
- **Party Management**: member cards with portraits and HP bars
- **Potions Menu**: HP bars + action buttons
- **Dungeon Room**: info panel with features, exits, all action buttons
- **Settings overlay** (`/settings`, `/set` slash commands)
- **Audio**: Web Audio receiver with sfx / music / ui channel mixer; lazy `.ogg` loading; emits at level-up, death, achievement unlock, boss phase transitions

### HD Sprites
`electron-client/generate-sprites.js` calls PixelLab API (192px transparent backgrounds). Fallback chain: HD -> east-facing -> default -> placeholder. 17 classes + 15 monsters in `assets/classes-hd/` and `assets/monsters-hd/`. The terminal class portraits for 13 classes are converted from those class sprites.

### Localization
`electron-client/src/i18n.js` with `window.i18n.t(key, ...args)` API. Embedded English baseline (~75 keys). Translations dropped into `electron-client/lang/{es,fr,hu,it,zh}.json`.

### Status
Beta. Text mode is the supported way to play; Electron is optional. Phase 9.5 polish landed in v0.60.0.

---

## 36. Website & Web Proxy

### Landing Page
**File**: `web/index.html`

Dark-themed responsive page with:
- Play buttons that open the play page (`/play/`) in a new tab
- Live stats dashboard (`/api/stats`, 2 minute server cache)
- SSE live feed (`/api/feed`) for NPC activity and player news
- PvP leaderboard, Hall of Fame, event color coding
- Game lore: story, Old Gods, classes, races, companions, endings, BBS history, Founder Hall

### Play Page
**File**: `web/play/index.html`, served at `/play/` (the folder index; no nginx rule needed)

- A full page terminal: xterm.js 5.5.0, always 80 columns, with the font the largest size from 20px down to 12px that fits 80 columns and 25 rows. With a mouse, a phone width keeps the 80 columns at 12px and slides them sideways.
- Touch screens (`(hover: none) and (pointer: coarse)`: phones and tablets) get `body.touch`:
  - The font fits all 80 columns to the width, in 0.25px steps down to 4px ("whole screen", the default). The Aa button in the top bar switches to the 12px floor that slides sideways; the choice is kept as `playFit` in localStorage.
  - A tap pad sits under the terminal, or beside it when the stage is wider than 1.3 times its height. It shows the options of the current screen as buttons: `[K] Label`, `[E]nter`, `[O] Auto-Combat` and the like, read from the xterm buffer from the cursor up to the row where the player last pressed Enter (an xterm marker), the row where the game last cleared the screen (another marker), the previous game prompt, or the top of the screen; blank rows under the cursor's prompt belong to it. One key per action: a key or a label already offered is left out (the Inn's `[S] Status`, then the quick `[%] Status`). Three or more rows set as two text columns are read down the left column, then the right. A label over 40 characters ends at a word with an ellipsis. On a screen whose last line asks for Enter (`ui.press_enter` or `ui.press_any_key` in any language), a key printed inside a box is not an option.
  - A tap sends the key and Enter, since the game reads lines. A yes or no question offers the two letters its `(x/y)` prompt shows, so (S/N) and (O/N) work. A question ending in a colon offers the keyboard; a screen with nothing to pick lights Enter.
  - Fixed keys: Enter, Back (0x7f), Keys (every key, one character per tap) and Type (focuses the terminal to raise the phone keyboard; the pad steps aside until it closes).
  - A compass shows the `Room.Info` exits that are compass directions when the screen also offers that key. The dungeon sends `Room.Info` when the player moves to a room and each time it draws a room, so it shows in a level's first room, after a teleport or a load, and after a fight. A grouped follower's screen is redrawn without an Enter, so a follower's compass can still show the room before.
  - The terminal is not focused on connect or on a tap, so the phone keyboard opens only from Type.
- Opens `/ws?gmcp=1`, so the proxy splits the stream (below). Binary frames go to the terminal; text frames are GMCP as `{"gmcp": "Package.Name", "data": ...}`.
- A status line under the terminal: HP and MP bars and the fight stamina (`Char.Vitals` hp, mp, combatSp and their maximums), level and gold (`Char.Status`) and the location name (`Room.Info`). `Char.Vitals.sp` is the Stamina stat, so it is not drawn.
- A drawer with Combat and Chat. Combat lists enemies and party (`Char.Combat.Start`, `.Enemies`, `.Party`), marks a killed enemy dead (`Char.Combat.Killed`, since the game sends no enemy update after the last blow), shows the result (`Char.Combat.End`, `Char.Death`) and logs the fight's round text read from the terminal (the Chronicle fight log below; in Classic too). Chat keeps the last 200 `Comm.Channel.Text` lines; the player's own lines are not sent by the game, and `/history` shows the last 50 messages (`ChatHistoryStore.Capacity`), own lines included.
- At 1200px and wider the drawer sits beside the terminal and opens on its own when a fight starts. Narrower, it lies over the terminal, so a fight marks the Combat button instead.
- GMCP values are kept only as strings or finite numbers and drawn with `textContent`; the page script has no HTML sinks (`web/test/play-page.test.js`; the pad in `web/test/play-pad.test.js`). UI strings are the `play.*` keys in `web/lang/*.json`.
- A View panel in the drawer, opened by a View button beside Combat and Chat (the View button shows from the first page load, so the view can be picked before login; Combat and Chat from the first GMCP frame): Classic (everything above, the default for every viewer), Chronicle, and Chronicle with high contrast. The top bar is unchanged. The choice is kept per browser as `playView` in localStorage; an unknown or unreadable value is Classic. In Chronicle the book's running head also has a Classic button.
- Chronicle (2.0 phase 2, `web/play/chronicle.css`, art in `web/play/art/`): a two page book (one page at 600px and under). The terminal still gets every byte and the keyboard: it sits out of sight in the page (1px, transparent, never `display: none` or `aria-hidden`) at 80 columns and 50 rows, and the book is drawn from its buffer.
  - Text page, the default for every screen: the screen as the game prints it, in JetBrains Mono with the game colours, with the plate on the left page and key caps from the same screen scan the pad uses. A Text page button forces it on every screen. A new screen opens at its own first line, and stays there while its text arrives until the reader scrolls; the rows above it are the last screen's (the game streams without clearing) and are set quieter, and a short screen still opens at the top of the window. On a desktop the type is sized to the screen's longest row (up to 80 columns, 10px to 15px), so a table row never wraps, and the window ends at a whole line. A box the game draws in line characters is drawn as a box: its rule rows are its edges (with their title), its side bars its left and right edges in the frame's colour, a row the game leaves open on the right still gets its right edge, and a centred title is centred; a bar not at the row's start (a box among art, a map corridor) stays as printed. Beside the keys the text keeps at least 16em; when both do not fit, the right page scrolls. A row drawn in block characters (at least 8, at least half of what it prints) is set solid: line height 1, the letters touching, one line scaled to 80 columns.
  - Wraps: a row xterm marks `isWrapped` (the game's line ran past column 80 with no line end) is joined to the row above, which keeps its trailing spaces; a row after a real line end is never joined, so table, menu, box and short lines stay as printed.
  - Fight from `Char.Combat.Start` to `Char.Combat.End`: party and enemy cards (`Char.Combat.Party`, `.Enemies`, `.Killed`), the room heading from `Room.Detail`, and the round text as a log: each draw's rows from the last Enter to the prompt, read from the whole terminal buffer in both views, without blank rows, rows in a double line box (the combat status and the action menu), menu lines whose keys are all on the dock, a tip box's edges and title and a heading set between rules (`═══ COMBAT ═══`), the prompt row (with what the player has typed, and its earlier copies in the draw) and rows drawn only in block characters; oldest at the top, newest at the foot and largest, whole lines only, the last 400 lines kept for the drawer. Text on the line shows under the log as the terminal shows it. A draw read in pieces is stored once, rows read before a draw began are never stored under it, and the draw in which `Char.Combat.End` came still counts. The round marker, the drawer's round counter and the phone header follow `round` in the newest combat `Client.Menu`; a fight with no such frame (a grouped follower) follows `Char.Combat.Enemies` `round`, which the game sends at the end of a round when an enemy changed. Once `Client.Enemies` names the foes (phase 3a), each living foe stands in the plate as its sprite (`web/play/art/monsters`, 2x for one or two foes, 1x for more; 1x and 0.5x on narrower screens) or, with no fitting sprite, as its name; a list that does not match the fight's own names nothing. The sprite is the family's, except for the monsters the page names in each language (`monster.name.*`): the Kobold is drawn as a goblin, the Wraith and the Lich as the wraith, the werewolves as the wolf beast and the Spider Queen and Broodmother as the spider queen, while the Zombie, Ghoul, Pixie, Sprite and Treant show their names, as do the Beast (wolves), Insectoid and Aberration families. An enemy card shows a Boss or Champion chip from the enemy's `rank` when the frame carries it (none for `normal`), and from `isBoss` when it does not. A party card at a quarter of its HP or less (above 0) is marked Low HP in words, with a red edge and a thicker rule; the Classic HP meter says Low HP too. `Char.Death` ends the fight page: the death screen is the text page, and no round marker or drawer round shows. The Combat button's dot goes when the fight ends.
  - Dungeon room while a `Room.Detail` came in the current draw: name, level, theme, danger, the `features` as "You notice", and the rest of the screen in mono, never cut (when the text, the map and the keys do not fit, the right page scrolls); under the prose the map and the exit compass side by side (D3). The compass is from `exits` only. The map is the last `Client.Map`, shown only while it is the map of this floor drawn from this very room (`Room.Info` `num` equals its `room`); the game sends one with each room draw, so after a move the old map stays out until the new one comes. Rooms not yet seen are drawn with a dashed edge and a "?". A grouped follower's room view is pushed as text from the leader's session, which sends no web client package to the follower, so like the compass a follower's map can show the room before until the follower's own screen draws a room.
  - Character Status (G2, phase 3a) while a `Client.Sheet` came in the current draw, which is the sheet's first page: the class portrait with the equipment slots around it on the left page, the sheet's sections on the right, the game's Enter key in the dock. The next pages are the text page.
  - Main Street while a `Client.Menu` `main_street` or `main_street_classic` came in the current draw. The keys the screen prints that the menu does not have (inventory, help, talk and the other quick keys) join the dock as More keys; the street text leaves out the status line (the footer has it), a heading set between rules whose lines went to the dock, and the quick key lines.
  - A draw starts at each Enter sent and at each screen clear, and ends at the game prompt or after a quiet spell (300ms after output, 1.5s after an Enter with none). A room or street layout whose frame did not come in the draw gives way to the text page; a `Client.Menu` counts for the dock only in the draw it came in. Menu lines (a line that opens with a key, or with a short name and a colon before its keys) whose keys are all on the dock are left out of the text, and a sentence that names a key stays; in a room whose keys came from `Client.Menu`, so are a heading line (ending in a colon) whose lines all went to the dock and the line that opens with the `Room.Detail` header.
  - Key caps send the key and Enter, as the pad does; `enabled: false` is shown dashed with `aria-disabled` and sends nothing. Keys typed while the book has focus go to the game as the terminal sends them. A `Client.Menu` key shows as the key the screen prints for the same label (the room's `[*] Inventory` and `[%] Status`, where the frame says `I` and `=`; the game takes both), and that key also fires one key. The shop's `[#]` cap reads No. and sends nothing: it gives the terminal the keyboard for the item's number. A cap that is not a letter is set in the mono face (figures on the line); labels are in the book face, never broken inside a word, at most two lines with an ellipsis and the whole label as the title. A line under the keys says how they reach the game: one press on a one key menu, else the key and then Enter. The Enter key shows only while the game reads a line (`Client.Waiting` in the current draw; a server that never sends one is taken at its prompt's shape) and the connection is open.
  - One key menus, in both views: when the current `Client.Menu` has `oneKey` true and the line is empty, one key press that is one of that menu's keys, in any case and enabled or not, sends the character and Enter. It never fires with text on the line, for `/` (slash commands and chat), with no current `Client.Menu` (a menu stops being current at the next Enter or screen clear), during an IME composition, for a held key's repeats, for a paste, or when `oneKey` is false or absent. Only a real key stroke arms it, so a phone's on screen keyboard, which reports no key, types as before. Auto-Combat and Speed are the single keys `O` and `X` (1.3.9), and their key caps send those; with one key on, a typed word whose first letter is a menu key sends that letter: `AUTO` attacks, and `SPD` shows status on the PvP prompt (on the dungeon fight `S` is not a menu key, so `SPD` types as before); with one key off, typed `AUTO` and `SPD` still work. After a one key send, a typed key (a held key's repeats too) is dropped, not sent and not on the line, until the next `Client.Waiting` (the game starts reading input) or 20 seconds; Enter, key caps, pad buttons and a paste are never dropped, and a connection that has sent no `Client.Waiting` has no wait. After a `Client.Waiting` with `poll` true (the game polls for a key it throws away, as the auto-combat stop key does) every key typed until the next `Client.Waiting` is taken as consumed: none goes on the typed line, so one key stays on.
  - A taller terminal (Classic to Chronicle sets 50 rows) pulls rows of earlier screens back into view; the current screen starts no higher than the row where the game last cleared the screen, so those rows are never read as part of it.
  - Art only from language neutral values: the scene from `Room.Info` `num` (the `GameLocation` id), or on a dungeon floor (`area` `Dungeon Floor n`) the floor theme's scene from `Room.Detail` `themeId` (the plain dungeon scene without one; the localized `theme` is not read for art), the portrait from `Client.Sheet` `classId` (the character sheet only), the foe sprite from `Client.Enemies` `family` and the monster's shown name. A place with no scene of its own takes the nearest one (the Armor Shop the weapon shop's, the bars and the dormitory the inn's, the castle's rooms the castle's, the Alchemist the healer's, the Ice Caves the frozen depths, the Pantheon and the Sanctum the temple's, the Settlement the wilderness), else a plain plate with the place's name (a Main Street district, whose `num` is a text id, gets this plate); before the game names a place (login, the account menu, character creation) the plate is the town under the game's name. The art is copied byte for byte from `electron-client/assets`.
  - The footer: HP, Potions, Gold, Stamina, Level, XP and Lives (or Revives) in one order on every screen, two rows on a desktop and three narrower. Each value comes from the newest frame that carries it: `Char.Vitals` (HP, stamina), `Char.Status` (level, gold, XP) and `Client.Footer` (potions, lives, the XP percent, and `hp`/`maxHp`, `level`, `gold`, `xp` when it has them). The percent follows the last field, as the status line prints it, and a field the line leaves out (null in `Client.Footer`) stays out. Until the first `Client.Footer`, the fields the other frames carry. High contrast follows the view choice or `prefers-contrast: more`; touch screens keep the pad under the book, with only its fixed row on a layout screen. At 600px and under the keys follow the text on every layout (nothing is pinned over it), and a fight's log keeps whole lines in 40vh under the cards. A right page under 590px wide sets its keys three across with a smaller label (a fight's four across down to 480px), and a label wraps only between words.

### Web Proxy
**File**: `web/ssh-proxy.js` (Node.js, port 3000)

- **Bind address**: the HTTP and WebSocket server listens on `127.0.0.1:3000` unless `WEB_BIND_HOST` is set (1.3.11; Docker sets `0.0.0.0`). At startup it logs one `Environment:` line that names which of six settings are set, names only
- **HTTP**: serves `/api/stats`, `/api/feed` (SSE), and `/api/admin/*` family
- **WebSocket bridge**: browser -> TCP to the MUD server on 127.0.0.1:4001 (`MUD_MODE` on by default); `MUD_MODE=0` falls back to SSH on 127.0.0.1:4000
- **GMCP split for the play page** (`web/gmcp-split.js`): only a MUD mode websocket opened as `/ws?gmcp=1`. When the game sends `IAC WILL GMCP`, the proxy answers `IAC DO GMCP` once, inside the server's 250ms probe window. Each `IAC SB GMCP ... IAC SE` frame goes to the page as one JSON text frame; terminal bytes go as binary with all other telnet negotiation removed. State carries across TCP chunks, `IAC IAC` becomes one 0xFF, a payload over 20 KB is dropped whole (the game's own cap is 16 KB with framing), and a malformed subnegotiation, or one still open after 64 KB or 5 seconds, closes the session; the terminal text before it is sent first. Every other connection, the Electron client included, keeps the plain byte pipe.
- **Stats API**: 2 minute server-side cache (`CACHE_TTL`) + 15s browser cache
- **SSE feed**: 5s poll of `news` table with high-water marks; auto-reconnect after 5s
- **Discord bot**: discord.js v14 bidirectional gossip relay (Section 24)
- **Live `#server-status` embed**: 60s timer, edits in place
- **Dependencies**: ws, ssh2, better-sqlite3, discord.js, bcryptjs, @anthropic-ai/sdk

### Stats API Response
```json
{
  "online": [...],            // Current players: name, level, className, location, connectedAt, connectionType (no IP)
  "onlineCount": N,
  "stats": { totalPlayers, totalKills, avgLevel, ... },
  "highlights": { topPlayer, king, popularClass },
  "leaderboard": [...],       // Top 25 by level/XP, with rank, isOnline
  "news": [...]
}
```

### NPC Analytics Dashboard ("The Observatory")
**File**: `web/dashboard.html`

Public page at `/dashboard`, in the site theme, with four tabs (Now, Town, Power, People) and a full-width NPC profile. Every value is drawn with textContent; no chart library.
- Now: headline numbers (NPCs alive, players online, treasury, ruler, god of the week, world boss), hourly trend sparklines when `/api/dash/history` answers, the Chronicle (`/api/dash/events` plus the SSE `news` event of `/api/dash/feed`) with kind chips and watched names, players online from `/api/stats`
- Town: living NPCs by place as a ranked list and a tile map shaded in five steps; unknown places grouped as Elsewhere
- Power: the crown, factions, teams, movers, deaths by depth, the market
- People: directory with filters, wealthiest, highest level, feuds and friendships, seeking a partner, fallen heroes, leaderboard and PvP from `/api/stats`
- Watched NPCs and teams are kept in the viewer's localStorage
- Endpoints under `/api/dash/`: people, profile, ties, realm, movers, depths, market, fallen (`web/dash-observatory.js`), history, events, events/hourly, feed (SSE, `news` only)
- Hourly history: the MUD's world sim writes one `world_snapshots` row per UTC hour (NPCs alive, dead and married, children, treasury, players online, and the births, NPC deaths and marriages since the previous row), kept 90 days; `/api/dash/history?hours=24|168|720` reads it

**Known limit of the history counts.** Only the MUD server process counts events, because it owns the world. On the official server, online play reaches it three ways: the web client direct, the SSH relay into the MUD, and telnet through haproxy to port 4001. BBS doors and standalone play keep their own databases there. A process other than the MUD that shares the database adds no counts. Deaths are recorded deaths and can be slightly off on rare revival or concurrent paths.

---

## 37. Web Admin Dashboard

**File**: `web/admin.html`

Sysop-only dashboard at `/admin`. Bearer-token auth (admin balance token). Sections:

### Overview
System uptime, web proxy uptime, memory usage, online players, total players, WS connections, SSE clients.

### Bot Detection (v0.60.4)
Sortable table from `/api/admin/bot-stats`. Per-player metrics: mean interval, stddev, consecutive-fast count, total flags. Suspect sessions float to top in red, flagged-but-not-suspect in amber. Per-cell threshold-meeting highlight.

### Banned IPs (v0.60.5)
Table of `banned_ips` rows: IP / CIDR, reason, associated account, banned-at, banned-by, Lift button. "+ Ban IP" modal accepting single IPs or CIDR. Player panel surfaces `connected from` (online) or `last login from` (offline) IP info.

### Server Settings (v0.60.7)
Schema-driven form rendered from `/api/admin/server-settings`. Per-row Save buttons. Bool -> select, Int/Float -> number with min/max, String -> text with maxlength. Refreshes on the 30s dashboard cycle.

### Player Management
List / search / filter players. Edit any field via dot-path JSON editor, raw JSON edit, ban / unban / kick / reset password / delete.

### Live Snoop
Open SSE stream of any player's terminal output. 20s keepalive ping (v0.60.5 fixed dead-screen-after-60s issue).

### Other Sections
Database (table sizes, integrity), SSL cert info, recent logins, game news, services (systemd status), wizard log audit trail.

---

## 38. Server Infrastructure

### Architecture
```
Browser -> https://game.example.com (nginx, SSL via Let's Encrypt)
  ├── Static (web/index.html, dashboard.html, admin.html)
  ├── /api/* -> Node (port 3000) -> SQLite
  └── /ws  -> Node MUD proxy (port 3000, MUD_MODE=1)
             -> TCP 127.0.0.1:4001 (MudServer direct, bypasses haproxy so the
                X-IP forwarded header is honored end-to-end for real-IP visibility)

Direct SSH / Raw TCP / Telnet / BBS Online Play
  -> play.example.com:4000 (haproxy multiplexer; replaced sslh in v0.64.0
     because the packaged sslh lacked PROXY-protocol support)
     ├── "SSH-..." version-line sniff -> 127.0.0.1:4022 (sshd-usurper)
     │      -> ForceCommand --mud-relay --mud-port 4001 -> 127.0.0.1:4001 (MudServer)
     └── default (raw TCP / telnet / MUD client) -> 127.0.0.1:4001 (MudServer)
            WITH a PROXY v2 header prepended so MudServer records the real client IP
            for ban enforcement (MudServer.TryReadProxyProtocolV2Async parses it;
            the header's address is used only when the raw peer is loopback)

usurper-mud (port 4001) -> game server (multi-user, SQLite-backed, integrated world sim)
```

### Nginx
**File**: `scripts-server/nginx-usurper.conf`

Static files from `/opt/usurper/web/`. `/api/*` -> `127.0.0.1:3000`. `/ws` -> WebSocket with 24-hour timeout. SSL via Let's Encrypt certbot (auto-renewing). The SSE feeds (`/api/feed`, `/api/dash/feed`) have their own location with buffering off and a 24-hour read timeout; the `/api/` block rate-limits and proxies. The server block includes three snippets from `/etc/nginx/snippets/`: the CSP header (`nginx-csp.conf`), `Cache-Control: no-cache` for pages, styles, scripts and JSON files (`nginx-cache.conf`, with its map `nginx-cache-map.conf` installed in `/etc/nginx/conf.d/`), and a 404 for private files in the web folder (`nginx-private.conf`: names starting with a dot except `.well-known`, `.bak` copies, the package manifests, `node_modules` and the server scripts); `staticFilePath` in `web/ssh-proxy.js` refuses the same set (`PRIVATE_FILES`) when node serves the folder. The HTTPS redirect exemption for `/api/releases/latest` (Win7 TLS fallback path; v0.49.7) is added by `scripts-server/fix-nginx-http-releases.py`, not by the conf in the repo.

### Systemd Services
- **haproxy** -- port-4000 multiplexer; SSH-version-line sniff routes "SSH-..." to sshd-usurper:4022, everything else to MudServer:4001 with a PROXY v2 header prepended (replaced sslh in v0.64.0)
- **usurper-web.service** -- Node web proxy (port 3000)
- **usurper-mud.service** -- game server (port 4001) with integrated world sim, GC heap hard limit 768 MB in `runtimeconfig.template.json` and `MemoryMax=512M` in the unit
- **sshd-usurper.service** -- SSH daemon on port 4022, ForceCommand to `--mud-relay`
- (`usurper-world.service` is kept in `scripts-server/` marked deprecated; the world sim folded into usurper-mud in v0.60.0)

Discord bot env vars: `DISCORD_BOT_TOKEN`, `DISCORD_GOSSIP_CHANNEL_ID`, optional `DISCORD_STATS_CHANNEL_ID`. They come from the web unit's optional environment file or a root-owned drop-in, never committed.

### Deployment
- **Standard recipe**: the `deploy-server` CI job, after a 130 second shutdown countdown: stop sshd-usurper and usurper-mud, extract, start usurper-mud and sshd-usurper, and redeploy the web files in the same window
- **`/opt/usurper/version.txt`**: written on every deploy, surfaced by admin dashboard

### Server Paths
| Path | Content |
|---|---|
| `/opt/usurper/UsurperReborn` | Game binary |
| `/opt/usurper/version.txt` | Current deployed version |
| `/opt/usurper/web/` | Website (index.html, admin.html, ssh-proxy.js, dashboard.html, language packs) |
| `/var/usurper/usurper_online.db` | SQLite database |
| `/var/usurper/sysop_config.json` | BBS-mode SysOpConfig (bypassed in MUD mode since v0.60.7) |
| `logs/debug.log` beside the binary | Debug log (auto-rotates at 5MB; 3 archives kept) |
| `/var/usurper/backups/` | Daily SQLite backups (14-day retention, 4 AM cron) |
| `/etc/nginx/sites-available/usurper` | Nginx site config |

### Deployment Scripts
- `setup-server.sh`: bootstrap for the older single-sshd layout (port 4000, ForceCommand `--online --stdio`); it does not install the mud or web units
- `update-server.sh` -- deploy new binary with backup + restart
- `backup.sh` -- daily SQLite backup
- `healthcheck.sh` -- system health (DB, players, disk)

---

## 39. CI/CD Pipeline

### Pull requests and pushes

`.github/workflows/ci-cd.yml` runs on pull requests, pushes to `main` and `develop`, published releases and manual dispatches. A newer revision cancels only the earlier run of the same pull request.

- `prepare-tests` builds `Tests/Tests.csproj` in Release once. It discovers the cases and checks release text and spelling before uploading the assembly. Three `test-group` runners each check out the sources, download that assembly and run a disjoint VSTest filter. Each runner has its own game singletons.
- Each VSTest process gets a private temporary directory on `/dev/shm` if at least 1 GiB is free and the directory is writable. Otherwise it uses the default temporary storage. SQLite tests still exercise real database files and locks.
- The required `Test` job compares test IDs and the count of every discovered display name across all four result files. Missing, failed, skipped or duplicate cases fail the check. If a group fails, inspect its job log and rerun the failed jobs. An expired assembly requires a fresh run.
- `web-test` gates the six platform builds. They can run alongside .NET. The smoke jobs run the Windows, Linux and both macOS executables. The wiki job builds and validates the site in parallel.

For local work, `dotnet test Tests/Tests.csproj -c Release` still runs the entire suite. To rebalance CI, use the recorded case durations in Actions and move whole classes between the selections in `tools/ci/test_groups.py`. New classes run in the remainder unless they match a selection. Keep `SharedGameSingletons` serialized within each process. Run `python3 -m unittest discover -s tools/ci` for the workflow helper tests.

### Releases and deployment

On publication the plan looks for a successful CI push to `main` in this repository at the exact release commit. It can wait up to 12 minutes for an ongoing push. Only a first-attempt success with a successful `Test` job and a single unexpired Linux x64 build with a digest qualifies. If there is no match, the full test suite and all six builds run. Manual deployments always take that full path.

For a match, CI downloads the Linux artifact by run ID and artifact ID, checks its digest and version, and reuses the main test result. Failed verification blocks publication. Release tags must match `GameConfig.Version`. The other five platforms still build for the release, so the macOS bundles carry the release version. CI runs fresh smoke, web and strict wiki checks. The desktop job bundles WezTerm for Windows x64, Linux x64 and macOS Intel.

The server job requires all checks and production approval on a release or an explicit manual deploy. It takes the Linux x64 build and checked wiki from the current run. The production concurrency lock prevents overlapping deployments. Check the **Deploy to Server** job for completion.

### Steam publishing

`.github/workflows/steam.yml` starts separately on publication. It builds the four Steam targets and prepares depots in parallel with the main workflow. Upload requires the successful **Release checks** job for the same repository, release ID, tag and commit, including tests, web, wiki, platform builds, smoke tests and desktop bundles. It can proceed independently of server approval.

If the checks have failed or are still unavailable after 25 minutes, the upload stays blocked. Once CI passes, rerun the failed jobs in **Publish to Steam** for that release. An upload retry uses the package from that workflow run and cannot restart a server deployment.

### Build Command
```bash
dotnet publish usurper-reloaded.csproj -c Release -r <rid> -o build/ -p:PublishSingleFile=true -p:SelfContained=true -p:InvariantGlobalization=true
```

Self-contained is mandatory; without it the binary won't run on machines without .NET 8 runtime installed.

### IL Trimming (Disabled)
`PublishTrimmed` is intentionally false. Trimming removes runtime-reflected methods (`Path.GetExtension`, `DbConnection.OpenAsync`) that the BBS deploy path relies on. v0.51.0 disabled it permanently.

### Project Configuration
**File**: `usurper-reloaded.csproj`

- Target: .NET 8.0
- NuGet: SSH.NET, System.IO.Ports, Microsoft.Data.Sqlite, System.Text.Encoding.CodePages, Spectre.Console
- Steam: Steamworks.NET + native libraries (steam_api64.dll, libsteam_api.so)
- Configurations: Debug, Release, Steam, SteamRelease

---

## 40. Configuration & Constants

**File**: `Scripts/Core/GameConfig.cs` (~3900 lines)

### Version
```csharp
Version = "1.3.24"
VersionName = "Reckoning"
```

### Core Constants
```
MaxLevel = 100               (was 200, reduced in v0.53.7)
TurnsPerDay = 325
MaxTeamMembers = 10
MaxDungeonLevel = 100
DailyDungeonFights = 10
DailyPlayerFights = 3
MaxPvPAttacksPerDay = 5
MinPvPLevel = 5
PvPGoldStealPercent = 0.10
PvPLevelRangeLimit = 20
NpcLifecycleHoursPerYear = 9.6
AlignmentCap = 1000          (v0.57.12)
MaxRegistrationsPerIpPer24h = 3   (v0.60.5)
SoftTauntStickChance = 75    (v0.60.3)
PermadeathRaceFloor = 3
WorldBossSpawnHourEastern = 20, WorldBossRetreatCooldownSeconds = 120, WorldBossFallCooldownSeconds = 300
DefaultStartingResurrections = 3   (admin-tunable, v0.60.7)
OnlinePermadeathEnabled = true     (admin-tunable, v0.60.7)
```

### Admin-Tunable (via Server Settings Registry, v0.60.7)
`DefaultStartingResurrections`, `OnlinePermadeathEnabled`, `XPMultiplier`, `GoldMultiplier`, `MonsterHPMultiplier`, `MonsterDamageMultiplier`, `DisableOnlinePlay`, `IdleTimeoutMinutes`, `MessageOfTheDay`, and the telemetry prompt switch (`telemetry_prompt`). (`MaxDungeonLevel` deliberately NOT exposed -- breaks story.)

### Class Starting Attributes
12 base classes + 5 prestige with HP, STR, DEF, STA, AGI, CHA, DEX, WIS, INT, CON, Mana base values and per-level growth.

### Race Attributes
10 races with HP/STR/DEF/STA bonuses, min/max age, height, weight, appearance.

### Race Lifespans
Human 75, Hobbit 90, Elf 200, HalfElf 120, Dwarf 150, Troll 60, Orc 55, Gnome 130, Gnoll 50, Mutant 65.

---

## 41. Enums Reference

### Character Enums
```csharp
CharacterClass {
  Alchemist=0, Assassin, Barbarian, Bard, Cleric,
  Jester, Magician, Paladin, Ranger, Sage, Warrior,
  Tidesworn, Wavecaller, Cyclebreaker, Abysswarden, Voidreaver,
  MysticShaman = 16
}
CharacterRace { Human, Hobbit, Elf, HalfElf, Dwarf, Troll, Orc, Gnome, Gnoll, Mutant }
CharacterAI { Computer='C', Human='H', Civilian='N' }
CharacterSex { Male=1, Female=2 }
SexualOrientation { Straight, Gay, Lesbian, Bisexual, Pansexual, Asexual, Demisexual }
ClassSpecialization { None, ... 25 specs ... }
SpecRole { Tank, DPS, Healer, Utility, Debuff }
```

### Item & Equipment
```csharp
ObjType { Head=1, Body, Arms, Hands, Fingers, Legs, Feet, Waist, Neck, Face, Shield,
          Food, Drink, Weapon, Abody/Cloak, Magic, Potion=17 }
EquipmentSlot { Head=1, Body, Arms, Hands, Legs, Feet, Waist, Neck, Neck2, Face,
                Cloak, LFinger, RFinger, MainHand=14, OffHand=15 }
EquipmentRarity { Common, Uncommon, Rare, Epic, Legendary, Artifact }
WeaponHandedness { OneHanded=1, TwoHanded=2, OffHandOnly=3 }
WeaponType { None=0, Sword=1, Axe, Mace, Dagger, Rapier, Hammer, Flail, Scimitar=8,
             Greatsword=10, Greataxe, Polearm, Staff, Maul=14, Bow=15, Instrument=17,
             Shield=20, Buckler, TowerShield=22 }
ArmorWeightClass { Light, Medium, Heavy }
```

### Locations
```csharp
GameLocation {
  MainStreet=1, TheInn=2, DarkAlley=3, Church=4, WeaponShop=5, Master=6, MagicShop=7,
  Dungeons=8, ArmorShop=18, Bank=19, ReportRoom=20, Healer=21, AuctionHouse=22,
  AnchorRoad=27, Dormitory=26, TeamCorner=41, Temple=47, Castle=70, QuestHall=75,
  LoveCorner=77, Prison=90, PrisonWalk=94, LoveStreet=200, Home=201, Heaven=400,
  SysOpConsole=500, Arena=501, Pantheon=502, MusicShop=503, Wilderness=504,
  Settlement=505, Sanctum=506, ...
}
```

### Combat
```csharp
CombatActionType { Attack, Defend, Heal, CastSpell, UseAbility, Backstab, Retreat,
                   PowerAttack, Rage, Smite, Disarm, Taunt, Hide, RangedAttack,
                   HealAlly, BegForMercy, UseHerb, Status, Miracle, Rescue, ... }
CombatOutcome { Victory, PlayerDied, PlayerEscaped, Stalemate, Interrupted, OpponentSpared }
CombatSpeed { Normal=0, Fast=1, Instant=2 }
DifficultyMode { Easy, Normal, Hard, Nightmare }
StatusEffect { Stunned, Frozen, Confused, Sleeping, Feared, Slow, Cursed,
               Diseased, Burning, Bleeding, Poisoned, Paralyzed, Lifesteal, ... }
```

### Story
```csharp
StoryChapter { Awakening, FirstBlood, TheStranger, TheFirstSeal, FactionChoice,
               RisingPower, TheWhispers, FirstGod, GodWar, TheChoice, Ascension,
               TheFinalConfrontation, FinalConfrontation, Epilogue }
EndingType { Usurper, Savior, Defiant, TrueEnding, Secret }
OldGodType { Maelketh, Veloura, Thorgrim, Noctura, Aurelion, Terravok, Manwe }
GodStatus { Unknown, Imprisoned, Dormant, Dying, Corrupted, Neutral, Awakened,
            Hostile, Allied, Saved, Defeated, Consumed }
ArtifactType { CreatorsEye, SoulweaversLoom, ScalesOfLaw, ShadowCrown,
               SunforgedBlade, Worldstone, VoidKey }
SealType { Creation, FirstWar, Corruption, Imprisonment, Prophecy, Regret, Truth }
```

### Daily / Time
```csharp
DailyCycleMode { SessionBased, RealTime24Hour, Accelerated4Hour,
                 Accelerated8Hour, Accelerated12Hour, Endless }
ConnectionType { Local, Serial, Telnet }   // drop file; session connection types are strings
SettingType { Bool, Int, Float, String }    // ServerSettingsRegistry
RecruitmentBand { Hidden, Family, Friend, Neutral, Rival, Refused }   // Team recruitment
```

---

## 42. File Structure

```
Console/Bootstrap/
  Program.cs                       Entry point, mode selection, accessibility detect

Scripts/
├── Core/
│   ├── GameEngine.cs               Singleton, main game loop, init, save load
│   ├── GameConfig.cs               Constants, class/race attrs, version, admin tunables
│   ├── Character.cs                Base class (~4000 lines) + all enums
│   ├── Player.cs                   Player-specific state
│   ├── NPC.cs                      NPC with AI brain, lifecycle
│   ├── Monster.cs                  Combat entity (standalone)
│   ├── Items.cs                    Legacy Pascal Item class + modern Equipment class
│   ├── King.cs                     Monarch / treasury / guards
│   └── Quest.cs                    Quest data model
│
├── Server/                         MUD multiplayer server
│   ├── MudServer.cs                TCP listener, sessions, watchdogs, pollers
│   ├── PlayerSession.cs            Per-connection state
│   ├── SessionContext.cs           AsyncLocal session context
│   ├── MudChatSystem.cs            Slash-command channels
│   ├── GroupSystem.cs              Cooperative dungeon parties
│   ├── BotDetectionSystem.cs       Combat-input cadence tracking
│   ├── GmcpBridge.cs               GMCP wire-format and emit
│   ├── WebClientMenu.cs            2.0 Client.Menu payload, web client sessions only
│   ├── RelayClient.cs              --mud-relay implementation
│   ├── RoomRegistry.cs             Per-location presence
│   ├── WizNet.cs                   Wizard / admin tooling
│   ├── WizardCommandSystem.cs      Wizard commands (/restore, /freeze, /broadcast)
│   └── WizardLevel.cs              Tier definitions
│
├── Systems/                        164 files (a selection below)
│   ├── LocationManager.cs          Location routing & navigation graph
│   ├── SaveSystem.cs               Pluggable backend dispatcher
│   ├── SaveDataStructures.cs       All serialization data classes
│   ├── SaveFileRepair.cs           Bloated-save in-place repair
│   ├── FileSaveBackend.cs          Local JSON saves
│   ├── SqlSaveBackend.cs           SQLite for online / MUD (~10000 lines, plus partial files such as SqlSaveBackend.AccountMail.cs)
│   ├── ISaveBackend.cs             Base save backend interface
│   ├── IOnlineSaveBackend.cs       Online extension of ISaveBackend
│   ├── AccountMail.cs              1.3.4 mail switch, site and address rules (password self-reset)
│   ├── TelemetryStore.cs           1.2.7 opt-in telemetry (with TelemetryUploader.cs)
│   ├── WikiDataExporter.cs         --export-wiki data for the player wiki
│   ├── ServerSettingsRegistry.cs   v0.60.7 admin-tunable framework
│   ├── PermadeathHelper.cs         Online death + permadeath
│   ├── CombatEngine.cs             Turn-based combat (~35000 lines, plus CombatEngine.Cascade.cs, .Followers.cs, .PartySurvival.cs and .WebMenu.cs)
│   ├── DailySystemManager.cs       Daily resets, time-of-day, maintenance
│   ├── WorldSimulator.cs           Background NPC simulation
│   ├── WorldSimService.cs          World sim host (MUD server and --worldsim)
│   ├── SpellSystem.cs              Spell casting mechanics
│   ├── SpellLearningSystem.cs      Spell learning / training
│   ├── ClassAbilitySystem.cs       Class abilities (stamina-based)
│   ├── MonsterGenerator.cs         Level-scaled monster creation
│   ├── QuestSystem.cs              Quest generation & tracking
│   ├── AchievementSystem.cs        50+ achievements
│   ├── StatisticsSystem.cs         Player stats tracking
│   ├── RelationshipSystem.cs       NPC relationships, daily caps
│   ├── RomanceTracker.cs           Per-player romance registry
│   ├── FamilySystem.cs             Children, aging, parenting
│   ├── IntimacySystem.cs           Romance encounter system
│   ├── CompanionSystem.cs          5 recruitable companions
│   ├── FactionSystem.cs            3 factions
│   ├── StoryProgressionSystem.cs   Main narrative tracking
│   ├── EndingsSystem.cs            5 game endings
│   ├── OceanPhilosophySystem.cs    Spiritual awakening
│   ├── SevenSealsSystem.cs         Collectible lore fragments
│   ├── GriefSystem.cs              Companion death consequences
│   ├── BetrayalSystem.cs           NPC betrayal mechanics
│   ├── MoralParadoxSystem.cs       Complex moral choices
│   ├── DreamSystem.cs              Dreams at Inn / Home
│   ├── StrangerEncounterSystem.cs  Noctura disguises
│   ├── TownNPCStorySystem.cs       6 NPCs with story arcs
│   ├── CycleDialogueSystem.cs      NG+ aware dialogue
│   ├── CityControlSystem.cs        Economic / tax control
│   ├── NewsSystem.cs               Event feed (file + SQLite)
│   ├── DebugLogger.cs              File-based debug logging
│   ├── OnlineStateManager.cs       Player presence tracking
│   ├── OnlineChatSystem.cs         Cross-location messaging
│   ├── OnlineAuthScreen.cs         Login/register UI
│   ├── OnlinePlaySystem.cs         Online Play menu (server picker)
│   ├── OnlineAdminConsole.cs       In-game admin console
│   ├── NPCSpawnSystem.cs           NPC management singleton
│   ├── CharacterCreationSystem.cs  New character flow
│   ├── WorldInitializerSystem.cs   World init at first start
│   ├── WorldBossSystem.cs          World boss raids
│   ├── WorldEventSystem.cs         Blood Moon, NG+ modifiers
│   ├── GuildSystem.cs              Player guilds
│   ├── AlignmentSystem.cs          Chivalry/Darkness paired movement
│   ├── FounderStatueSystem.cs      Alpha-era memorial statues
│   ├── DiscordBridge.cs            C# side of Discord bridge
│   ├── DialogueSystem.cs           NPC dialogue trees
│   ├── VisualNovelDialogueSystem.cs  Visual-novel style romance
│   ├── OpeningStorySystem.cs       Pre-game intro
│   ├── OpeningSequence.cs          Title sequence
│   ├── HintSystem.cs               Onboarding hints
│   ├── DifficultySystem.cs         Difficulty multipliers
│   ├── TrainingSystem.cs           Skill / proficiency training
│   ├── ChallengeSystem.cs          Throne challenge
│   ├── PuzzleSystem.cs             Lever / riddle / memory rooms
│   ├── SettlementSystem.cs         Outskirts NPC settlement
│   ├── DivineBlessingSystem.cs     Prayer / lifesteal
│   ├── GodSystem.cs                Pantheon registry
│   ├── ArtifactSystem.cs           7 artifacts
│   ├── AmnesiaSystem.cs            Memory recovery story
│   ├── MetaProgressionSystem.cs    Account-scope progression
│   ├── BugReportSystem.cs          ! key reports to Discord
│   ├── StreetEncounterSystem.cs    Random Main Street encounters
│   ├── NPCPetitionSystem.cs        Royal audience flows
│   ├── FeatureInteractionSystem.cs DC-roll feature checks
│   ├── StatEffectsSystem.cs        Stat -> effect mappings (crit chance, etc.)
│   ├── PrisonActivitySystem.cs     Prison day-tasks
│   ├── MarketplaceSystem.cs        Auction / trade
│   ├── CulturalMemeSystem.cs       NPC meme propagation
│   ├── SocialInfluenceSystem.cs    Charisma / reputation effects
│   ├── TeamBalanceSystem.cs        Team composition heuristics
│   ├── MaintenanceSystem.cs        Daily admin maintenance tasks
│   ├── UsurperHistorySystem.cs     In-game history reader
│   ├── RageEventSystem.cs          Alpha-era memorial event (dormant)
│   └── LocalizationSystem.cs       Loc.Get + JSON loaders
│
├── Locations/                      36 location files
│   ├── BaseLocation.cs             Abstract base (~11900 lines)
│   ├── MainStreetLocation.cs       Central hub (~2500 lines, plus MainStreetClassic.cs and MainStreetDistricts.cs)
│   ├── DungeonLocation.cs          100-floor dungeon (~19600 lines)
│   ├── CastleLocation.cs           Politics, throne, court
│   ├── InnLocation.cs              Rest, companions
│   ├── HomeLocation.cs             5-tier home upgrades, family
│   ├── ArenaLocation.cs            PvP combat
│   ├── TempleLocation.cs           Gods, worship, Confession
│   ├── ChurchLocation.cs           Marriage, baptism
│   ├── HealerLocation.cs           Healing services
│   ├── BankLocation.cs             Bank + robbery
│   ├── WeaponShopLocation.cs       Procedural weapons
│   ├── ArmorShopLocation.cs        Procedural armor
│   ├── MagicShopLocation.cs        Spells, accessories, enchants
│   ├── MusicShopLocation.cs        Instruments, Melodia, lore songs
│   ├── MarketplaceLocation.cs      Auction house
│   ├── DarkAlleyLocation.cs        Crime, fence, drugs
│   ├── LoveStreetLocation.cs       Romance hub
│   ├── LoveCornerLocation.cs       Marriage office
│   ├── TeamCornerLocation.cs       Team / guild recruitment
│   ├── QuestHallLocation.cs        Quest board
│   ├── NewsLocation.cs             News feed reader
│   ├── LevelMasterLocation.cs      Level up + spec selection
│   ├── PrisonLocation.cs           Prison interior
│   ├── PrisonWalkLocation.cs       Prison walk yard
│   ├── AnchorRoadLocation.cs       Gang turf wars
│   ├── DormitoryLocation.cs        Cheap sleep
│   ├── PantheonLocation.cs         Immortal-only
│   ├── GodWorldLocation.cs         God realm
│   ├── WildernessLocation.cs       4-region wilderness exploration
│   ├── SettlementLocation.cs       Outskirts NPC settlement
│   ├── SanctumLocation.cs          Sanctum, Tournament of Honor
│   ├── SysOpLocation.cs            BBS-mode sysop console
│   └── CharacterCreationLocation.cs
│
├── Data/
│   ├── MonsterFamilies.cs          10 families x 5 tiers
│   ├── EquipmentData.cs            Equipment definitions + shop queries
│   ├── OldGodsData.cs              7 Old God boss data
│   ├── WorldBossData.cs            8 world boss definitions
│   ├── FounderStatueData.cs        11 alpha-era founder records
│   └── SpecializationData.cs       24 specializations
│
├── AI/
│   ├── NPCBrain.cs                 Goal-based NPC AI
│   ├── MemorySystem.cs             Memory (30 max, 7-day decay)
│   ├── EmotionalState.cs           12-emotion model (antagonistic suppression is in OnlineStateManager)
│   ├── PersonalityProfile.cs       13 core + 10 romance traits
│   ├── GoalSystem.cs               Goal generation / scoring
│   ├── EnhancedNPCBehaviors.cs     Shopping, gangs, relationships
│   ├── EnhancedNPCBehaviorSystem.cs (entry point)
│   └── (related)
│
├── BBS/
│   ├── DoorMode.cs                 Command-line parsing, mode detection
│   ├── DropFileParser.cs           DOOR32.SYS / DOOR.SYS parsing
│   ├── SocketTerminal.cs           TCP socket I/O
│   └── BBSTerminalAdapter.cs       Terminal adapter (ANSI / WWIV / Console)
│
├── Editor/                         12 files
│   └── PlayerSaveEditor.cs         Standalone game / save editor (--editor)
│
├── UI/
│   ├── TerminalEmulator.cs         Console / BBS / Electron abstraction (~3000 lines)
│   ├── UIHelper.cs                 80-char box drawing
│   ├── TextWidth.cs                Display width in terminal columns (wide scripts, emoji)
│   ├── ANSIArt.cs                  Race / class portraits, monster art
│   ├── RacePortraits.cs            ANSI portrait registry
│   ├── ClassPortraitArt.cs         13 class portraits converted from the sprites (generated)
│   ├── ElectronBridge.cs           OSC event emit for Electron client
│   └── AccessibilityDetection.cs   SPI_GETSCREENREADER wrapper
│
└── Utils/
    └── (helpers)

web/
├── index.html                      Landing page + stats
├── dashboard.html                  The Observatory (public town dashboard)
├── admin.html                      Admin console (bots, bans, settings, players)
├── steam.html                      Steam landing page
├── play/index.html                 Full page terminal at /play/ with GMCP panels and the Chronicle view
├── play/chronicle.css              The Chronicle view's stylesheet
├── play/art/                       Scene and class art for the Chronicle view (copied from electron-client/assets)
├── ssh-proxy.js                    HTTP + WS + SSE + Discord + admin API + account mail + telemetry
├── gmcp-split.js                   Telnet and GMCP splitter for /ws?gmcp=1
├── wiki-bot.js                     Discord wiki Ask and Suggest
├── account/                        Forgotten password, reset and address pages (1.3.4)
├── package.json                    ws, ssh2, better-sqlite3, discord.js
└── lang/{en,es,fr,hu,it,zh}.json  Website localization

electron-client/                    Optional graphical client (beta)
├── main.js                         Electron main process
├── src/
│   ├── ansi-parser.js              ANSI + OSC event parsing
│   ├── game-ui.js                  All graphical rendering
│   ├── audio.js                    Web Audio receiver
│   └── i18n.js                     JS-side localization
├── styles/gui.css                  All graphical styling
├── lang/{es,fr,hu,it,zh}.json      Translation drops
├── assets/classes-hd/              17 HD class sprites
└── assets/monsters-hd/             15 HD monster sprites

Localization/
├── en.json                         English (~31000 keys, source of truth)
├── es.json                         Spanish
├── fr.json                         French
├── hu.json                         Hungarian
├── it.json                         Italian
└── zh.json                         Simplified Chinese (partial, falls back to English)

scripts-server/
├── nginx-usurper.conf              Nginx site config
├── usurper-web.service             Web proxy systemd
├── usurper-mud.service             MUD server systemd
├── usurper-world.service           Separate world simulator systemd
├── setup-server.sh                 Server bootstrap
├── update-server.sh                Binary deployment
├── backup.sh                       Daily DB backup
└── healthcheck.sh                  System monitoring

Tests/
└── Tests.csproj                    Unit tests

DOCS/
├── ARCHITECTURE.md                 (this file)
├── BBS_DOOR_SETUP.md               Sysop setup
├── DOCKER.md                       Docker self-hosting
├── MODDING.md                      JSON modding guide
├── SERVER_DEPLOYMENT.md            Server ops
└── release-notes/                  Per-version changelogs (RELEASE_NOTES_*.md) and steam/ (BBCode copies)

tools/
├── wiki-build/                     Wiki build (English, and Simplified Chinese at /wiki/zh/ since 1.3.17), drift check, documentation check
└── promptfoo/                      Council brief evals (not in the gate)

launchers/
├── Play.bat / play.sh              WezTerm launcher
└── Play-Accessible.bat / play-accessible.sh   Screen-reader launcher

GameData/                           (optional, beside the executable; not in the repository)
└── (optional JSON mod overrides per DOCS/MODDING.md)
```

---

## 43. Key Design Patterns

1. **Lazy singletons**: GameEngine uses `Lazy<T>`. SaveSystem, NPCSpawnSystem, FamilySystem, NewsSystem and GodSystem use a lazy static `Instance`. LocationManager and RomanceTracker resolve per session through `SessionContext` with a process-wide fallback. DiscordBridge is a static class.

2. **Pluggable Backend**: `ISaveBackend` is implemented by `FileSaveBackend` (local); `IOnlineSaveBackend` extends it and is implemented by `SqlSaveBackend` (online). Selected at startup; same base API.

3. **Location Loop** -- `BaseLocation` provides display/input/dispatch loop; subclasses implement `DisplayLocation` and `ProcessChoice`; global commands run before per-location dispatch.

4. **Schema-Driven Tunables** -- `ServerSettingsRegistry` descriptors drive form rendering, validation, persistence, and live apply from one source of truth.

5. **Deterministic Generation** -- dungeon floors use seeded `Random(level * 31337 + 42)` for consistent layouts.

6. **Dual Equipment** -- legacy Pascal item IDs coexist with modern Equipment objects.

7. **Atomic SQL** -- gold theft via `json_set()` + `MAX(0, ...)` (no full save load); trade resolution via compare-and-set with row-count winner; world boss kill via conditional UPDATE.

8. **Static Delegate Hooks** -- `KickActiveSessionHook`, `PermadeathPurgeHook` -- defined in `SqlSaveBackend`, wired by `MudServer` at startup. Decouples backend from MUD-server-only operations.

9. **Heartbeat Presence** -- 120-second window for "online" detection.

10. **NPC Death Duality** -- `IsDead` (permanent) vs `IsAlive` (computed `HP > 0`). Always check the right one for the scenario.

11. **World State Authority** -- world sim is canonical for shared state in MUD mode; player saves carry only player-specific data; concurrent edits via row-level versioning.

12. **AsyncLocal Session Context** -- `SessionContext.Current` propagates per-session state through async calls without explicit threading.

13. **Apply-Queue Bridge** -- web process can write to SQLite but cannot reach the running game's in-memory statics. `server_config_apply_queue` rows queued by web -> drained by game every 1s -> applied via registry. Same pattern (in spirit) for Discord bridge polling and admin command queue.

14. **Defense in Depth on Permadeath** -- 4 layers prevent re-INSERT of erased characters: in-memory blacklist (`MarkUsernameErased` checked at WriteGameData), session `SuppressDisconnectSave`, world-state purge before account delete, 7-day archive.

15. **Opt-In, Loopback-Only Trusted AUTH** -- the no-password trusted-AUTH path is off unless the server is started with `--allow-trusted-auth`, and then gated by the raw TCP peer (loopback only) with no PROXY v2 header and no `X-Client:` line on the connection. Forwarded addresses (`X-IP`, the PROXY v2 source) are believed only from a loopback peer, are used for ban tracking, and never grant trust.

16. **Markdown-Style Sentinel for System Events** -- Discord bridge uses `__SYSTEM__` author sentinel rather than schema change to differentiate login/logout from chat.

17. **Per-Channel Mute Filter** -- `BroadcastToAll(msg, excludeUsername, channelKey)` skips sessions whose `MutedChannels` contains the key. Null channelKey always delivers.

18. **Antagonistic Emotions** -- NPC emotional baselines from personality, suppressed by antagonistic emotions (anger dampens happiness, fear dampens confidence) rather than tracked as independent values.

19. **Order-Sensitive Init** -- `SqlSaveBackend` constructor: `InitializeDatabase` -> `LoadServerConfigIntoGameConfig` -> `PublishServerSettingsSchema`. Schema must exist before reads; load before publish so the published schema reflects the DB-applied values; load before any session connects.

20. **Greedy Longest-Prefix Name Resolution** -- multi-word display names like "Lumina Starbloom" resolved by trying the full input as a name, then dropping the trailing word, repeat. Prevents the v0.57.5 "first word eaten" bug in `/tell`.

21. **Per-Item Save Buttons** -- web admin Server Settings panel saves each setting individually rather than bulk-saving the whole form. One typo doesn't trash everything.

22. **Schema Re-Publish on Restart** -- `server_config_schema` is rewritten on every game startup so the schema in the DB always matches the binary's registry. Prevents the web admin from rendering stale form fields after a binary upgrade that adds / removes settings.
