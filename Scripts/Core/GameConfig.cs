using System.Linq;
using UsurperRemake.Utils;
using UsurperRemake.Systems;
using System.Collections.Generic;

/// <summary>
/// Game configuration constants extracted directly from Pascal INIT.PAS
/// These values must match exactly with the original Usurper game
/// </summary>
public static partial class GameConfig
{
    // Version information
    public const string Version = "1.3.25";
    public const string VersionName = "Reckoning"; // 1.3 line: the dungeon difficulty rework and betrayal

    // v0.57.12: Alignment scale cap. Character.Chivalry and Character.Darkness setters clamp to [0, AlignmentCap]
    // as defense in depth against direct-mutation bypass sites that don't route through AlignmentSystem.ChangeAlignment.
    // Pre-v0.57.12 saves could exceed this cap (one player reached 15,000 chivalry through accumulated unchecked +=);
    // AlignmentSystem.HealOverflow retroactively applies paired-movement and clamps on load.
    public const long AlignmentCap = 1000;

    // v0.62.x "Light and Dark" Phase 2 (Dread/Renown notoriety ladders): a Dark/Evil player at
    // Terror+ Dread standing makes weaker ordinary NPCs flee on sight. The fleeing NPC must be at
    // least this many levels below the player (so quest targets and peers still interact).
    public const int DreadFleeLevelGap = 5;

    public const string DiscordInvite = "discord.gg/EZhwgDT6Ta";

    // Electron graphical client mode — emits JSON events via OSC sequences
    public static bool ElectronMode { get; set; } = false;

    // v0.65.5: true when startup painted the local terminal dark (OSC 11/10 emitted on an
    // interactive Unix terminal). The game's palette assumes a dark background; xterm and
    // macOS Terminal default to black-on-white, which rendered the game as a "white screen".
    // When set, ClearScreen also prepends SGR 40 (black background-color-erase) as a fallback
    // for terminals that ignore OSC 11. Never set on Windows, BBS door, MUD server/relay,
    // Electron, worldsim, or redirected output. See Console/Bootstrap/Program.cs.
    public static bool DarkTerminalPaint { get; set; } = false;

    // From Pascal global_maxXX constants
    public const int MaxPlayers = 400;           // global_maxplayers
    public const int MaxTeamMembers = 10;        // global_maxteammembers was 5; 1.3.18: 10 for every team, player and NPC
    public const int MaxAllows = 15;             // global_maxallows
    public const int MaxNod = 5;                 // global_maxnod
    public const int MaxMon = 17;                // global_maxmon (active monsters)
    public const int MaxMSpells = 6;             // global_maxmspells
    public const int MaxItem = 15;               // global_maxitem
    public const int MaxHittas = 450;            // global_maxhittas (dungeon objects)
    public const int MaxSpells = 25;             // global_maxspells - Expanded from 12 to 25 spells per class
    public const int MaxCombat = 14;             // global_maxcombat
    public const int MaxClasses = 17;            // global_maxclasses (11 base + 5 NG+ prestige + 1 race-locked)
    public const int MaxRaces = 10;              // global_maxraces
    public const int MaxBarrelMasters = 15;      // global_maxbarrelmasters
    public const int MaxInput = 2000000000;      // global_maxinput
    public const int MaxMailLines = 15;          // global_maxmaillines
    public const int KingGuards = 5;             // global_KingGuards
    
    // Combat constants
    public const int CriticalHitChance = 5;      // 5% base critical hit chance
    public const float BackstabMultiplier = 3f;  // From MURDER.PAS
    public const float BerserkMultiplier = 2f;   // From FIGHT.PAS
    public const int MaxPoison = 100;            // maxpoison
    public const int MaxDarknessLevel = 5;            // maxdarkness
    public const int MaxDrugs = 100;             // maxdrugs
    
    // Game limits
    public const int MaxLevel = 100;             // maxlevel
    public const int TurnsPerDay = 325;          // turns_per_day
    public const int MaxChildren = 8;            // maxchildren
    public const int MaxKingEdicts = 5;          // max_kingedicts
    public const double PowerHatMinHealFraction = 0.20;       // Magician Power Hat: heal floor as a fraction of max HP
    public const double PowerHatHealPerLevelAbove75 = 0.012;  // added to that floor for each caster level above 75 (0.50 at L100)
    public const int MaxHeals = 15;              // max healing potions
    
    // Combat constants
    public const float CriticalHitMultiplier = 2.0f;  // Critical hit damage multiplier

    // Boss fight party balance constants (v0.52.1)
    public const int BossPotionCooldownRounds = 1;          // Rounds between potion uses in boss fights (was 2)
    public const double BossEnrageDamageMultiplier = 2.0;   // Damage multiplier when boss enrages (was 2.5)
    public const double BossEnrageDefenseMultiplier = 1.3;  // Defense multiplier when boss enrages (was 1.5)
    public const int BossEnrageExtraAttacks = 2;            // Extra attacks per round when enraged (was 3)
    public const int BossCorruptionDamageBase = 10;         // Base damage per corruption stack per round (was 15)
    public const int BossCorruptionMaxStacks = 8;           // Max corruption stacks (was 10)
    public const int BossDoomDefaultRounds = 4;             // Rounds before Doom kills target (was 3)
    public const double BossTankAoEAbsorption = 0.60;       // 60% of AoE absorbed by taunting tank
    public const double BossPhaseImmunityResidual = 0.10;   // 10% damage still gets through immunity
    public const int BossChannelInterruptSpeedThreshold = 80; // Agility needed to attempt interrupt
    public const double BossChannelInterruptChance = 0.60;  // Base chance to interrupt a channel

    // Two-handed weapons hit harder per swing. Applied to basic attacks (GetWeaponConfigDamageModifier)
    // AND to physical weapon-strike abilities so a 2H Power Strike isn't weaker than a free swing
    // (player report: 2H Power Strike did less damage than auto-attack even with points specced in).
    public const double TwoHandedDamageBonus = 1.45;

    // Color constants for compatibility
    public const string HPColor = "`C";              // Bright red for HP display
    
    // Path constants
    public const string DataPath = "DATA/";          // Data directory path
    
    // Lock and timing constants
    public const int LockDelay = 50;                 // Lock delay in milliseconds

    // World Sim Catch-Up (single-player only)
    public const int CatchUpMinAbsenceMinutes = 10;  // Don't catch up if away less than this
    public const int CatchUpMaxTicks = 20160;        // Max ticks to simulate (7 days at 30s/tick)
    public const int CatchUpTicksPerDay = 2880;      // Ticks per simulated day (24h / 30s)
    public const int CatchUpProgressInterval = 200;  // Ticks between progress bar updates
    public const int CatchUpMaxEventsPerCategory = 5; // Max events to show per category in summary
    public const int CatchUpMaxDays = 7;             // Max real-time days to catch up

    // Daily reset constants
    public const int DefaultGymSessions = 3;         // Daily gym sessions
    public const int DefaultDrinksAtOrbs = 5;        // Daily drinks at orbs
    public const int DefaultIntimacyActs = 3;        // Daily intimacy acts
    public const int DefaultMaxWrestlings = 3;       // Daily wrestling matches
    public const int DefaultPickPocketAttempts = 3;  // Daily pickpocket attempts
    
    // Missing monster talks constant
    public static bool MonsterTalk = true;           // Whether monsters can speak

    // ============================================================
    // Moddable Balance Values (loaded from GameData/balance.json)
    // Default to the const values above; overridden by GameDataLoader
    // ============================================================
    public static int ModCriticalHitChance { get; set; } = CriticalHitChance;
    public static float ModCriticalHitMultiplier { get; set; } = CriticalHitMultiplier;
    public static float ModBackstabMultiplier { get; set; } = BackstabMultiplier;
    public static float ModBerserkMultiplier { get; set; } = BerserkMultiplier;
    public static int ModBossPotionCooldownRounds { get; set; } = BossPotionCooldownRounds;           // was 2
    public static double ModBossEnrageDamageMultiplier { get; set; } = BossEnrageDamageMultiplier;   // was 2.5
    public static double ModBossEnrageDefenseMultiplier { get; set; } = BossEnrageDefenseMultiplier; // was 1.5
    public static int ModBossEnrageExtraAttacks { get; set; } = BossEnrageExtraAttacks;             // was 3
    public static int ModBossCorruptionDamageBase { get; set; } = BossCorruptionDamageBase;         // was 15
    public static int ModBossCorruptionMaxStacks { get; set; } = BossCorruptionMaxStacks;           // was 10
    public static int ModBossDoomDefaultRounds { get; set; } = BossDoomDefaultRounds;               // was 3
    public static double ModBossTankAoEAbsorption { get; set; } = BossTankAoEAbsorption;
    public static double ModBossPhaseImmunityResidual { get; set; } = BossPhaseImmunityResidual;
    public static int ModBossChannelInterruptSpeedThreshold { get; set; } = BossChannelInterruptSpeedThreshold;
    public static double ModBossChannelInterruptChance { get; set; } = BossChannelInterruptChance;
    public static int ModDefaultGymSessions { get; set; } = DefaultGymSessions;
    public static int ModDefaultDrinksAtOrbs { get; set; } = DefaultDrinksAtOrbs;
    public static int ModDefaultIntimacyActs { get; set; } = DefaultIntimacyActs;
    public static int ModDefaultMaxWrestlings { get; set; } = DefaultMaxWrestlings;
    public static int ModDefaultPickPocketAttempts { get; set; } = DefaultPickPocketAttempts;

    // ============================================================
    // SysOp-Configurable Settings (BBS door mode administration)
    // These can be modified at runtime by SysOps via the admin console
    // ============================================================

    /// <summary>
    /// Message of the Day - displayed to players on login
    /// </summary>
    public static string MessageOfTheDay { get; set; } = DefaultMessageOfTheDay;

    /// <summary>
    /// v1.2.5: the default message of the day in English. It is what the sysop config and the server
    /// settings store, so it stays English; MessageOfTheDayText shows it through motd.default.
    /// </summary>
    public const string DefaultMessageOfTheDay = "Thanks for playing Usurper Reborn! Report bugs with the in-game ! command.";

    /// <summary>
    /// v1.2.5: the message of the day as shown: the reader's language when it is still the default,
    /// else the text the sysop set, as set. The stored value is never changed.
    /// </summary>
    public static string MessageOfTheDayText() =>
        MessageOfTheDay == DefaultMessageOfTheDay ? Loc.Get("motd.default") : MessageOfTheDay ?? "";

    /// <summary>
    /// When true, the [O]nline Multiplayer option is hidden from BBS door players.
    /// SysOps can set this to keep their players on the local BBS game only.
    /// </summary>
    public static bool DisableOnlinePlay { get; set; } = false;

    /// <summary>
    /// v0.60.7: number of resurrections each new online character starts with.
    /// Admin-tunable from the Online Admin Console; persisted in the
    /// `server_config` SQLite table and reloaded into this static at startup.
    /// 0 means new characters spawn with no resurrections (one death = permadeath).
    /// Existing characters keep their per-save Resurrections field unchanged.
    /// </summary>
    public static int DefaultStartingResurrections { get; set; } = 3;

    /// <summary>
    /// v0.60.7: master switch for online-mode permadeath. When true (default),
    /// online deaths consume a resurrection and trigger permadeath at zero.
    /// When false, online deaths route through the legacy single-player
    /// penalty menu (Temple, Deal with Death, Accept Fate) -- the resurrection
    /// counter is still decremented down to zero but no character is ever
    /// erased. Admin-tunable from the Online Admin Console; persisted in the
    /// `server_config` SQLite table.
    /// </summary>
    public static bool OnlinePermadeathEnabled { get; set; } = true;

    /// <summary>
    /// 1.2.7: the operator switch of opt-in telemetry on a BBS door or a self hosted server
    /// (server_config key telemetry_prompt, edited in the web admin and the SysOp console). Off by
    /// default: while it is off no player is asked and nothing is queued or sent. Set only through
    /// TelemetryConsent.ApplyOperatorSwitch, which also clears the queue and id when it goes off.
    /// </summary>
    public static bool TelemetryPromptEnabled { get; set; } = false;

    /// <summary>
    /// 1.2.8 difficulty pass: a healing potion heals at least ScaledPotionMaxHPFraction of MaxHP, of the
    /// character whose level the flat heal uses (PotionBonus.BaseHeal and AverageHeal). Default on. The
    /// setter is internal: it is not a sysop setting; tests and the balance simulator turn it off to
    /// reproduce the flat heal. Off or on, a potion draws the same random number.
    /// </summary>
    public static bool ScaledPotionsEnabled { get; internal set; } = true;

    /// <summary>
    /// 1.3.3: the held pause of UIHelper.MomentOfSilence (a companion's death scene and the other story beats
    /// that call it). Default on. The setter is internal: it is not a sysop setting; tests and the balance
    /// simulator turn it off so a fight does not wait on the clock. Off, the screen still clears and nothing
    /// else changes; no random number is drawn either way.
    /// </summary>
    public static bool MomentOfSilenceEnabled { get; internal set; } = true;

    /// <summary>
    /// 1.2.8 difficulty pass: monsters choose their special ability with MonsterTactics (no wasted pick,
    /// tier-1 signature abilities from monster level 3) and Predator and Skirmisher families weigh their
    /// targets by trait. Default on. The setter is internal: it is not a sysop setting; tests and the
    /// balance simulator turn it off. Off, every monster picks uniformly from its abilities and the fight
    /// draws exactly the random numbers it drew before 1.2.8. Old God fights (BossContext) keep their own
    /// picker either way.
    /// </summary>
    public static bool MonsterTacticsEnabled { get; internal set; } = true;

    /// <summary>
    /// 1.2.8 difficulty pass: dungeon floors 4 to 10 build regular encounters from templates
    /// (MonsterGenerator.GenerateMonsterGroup with EncounterRules.Dungeon): sizes 1, 2 and 3, one family half
    /// the time, a budgeted group of 3 and one caster in a mixed group. Default on. The setter is internal:
    /// it is not a sysop setting; tests and the balance simulator turn it off. Off, on any other floor and
    /// for every caller outside the dungeon the generator draws exactly the random numbers it drew before
    /// 1.2.8.
    /// </summary>
    public static bool EncounterTemplatesEnabled { get; internal set; } = true;

    /// <summary>
    /// 1.2.8 difficulty pass: a regular dungeon encounter (MonsterGenerator.GenerateMonsterGroup with
    /// EncounterRules.Dungeon) can promote one member to an elite after the group is built: more HP, damage
    /// and defence, one affix (two from floor 51), a higher reward, and one member fewer in a group of 3 or
    /// more. Never a champion encounter, never a boss room (it passes no rules), never floors 1 and 2.
    /// Default on. The setter is internal: it is not a sysop setting; tests and the balance simulator turn
    /// it off. Off, and for every caller that passes no rules, the generator draws exactly the random
    /// numbers it drew before and returns the same group.
    /// </summary>
    public static bool EliteMonstersEnabled { get; internal set; } = true;

    /// <summary>
    /// 1.2.8 difficulty pass: a player's physical attack on a monster rolls to hit (TrainingSystem.RollPlayerHit):
    /// basic swings (each hand on its own), Power Attack, Precise Strike, Backstab, Smite, the ranged attack,
    /// physical single-target class abilities and their off-hand follow-up, and the same for teammates and
    /// companions. Old God fights roll; PvP, spells, magical and area abilities do not. The monster's evasion
    /// check stays first; a miss deals nothing and fires no on-hit effect; the natural 20 of the hit die is
    /// the basic swing's critical hit, in place of the separate die. Default on. The setter is internal: it is
    /// not a sysop setting; tests and the balance simulator turn it off. Off, every fight draws exactly the
    /// random numbers it drew before 1.2.8, the separate critical die included.
    /// </summary>
    public static bool PlayerHitRollEnabled { get; internal set; } = true;

    /// <summary>
    /// 1.2.8 (H2): the recruit pool. The world keeps a pool of living, unteamed NPCs at levels 1 to
    /// RecruitPoolMaxLevel for low-level players to hire (WorldSimulator.ProcessRecruitPoolTopUp), pool members
    /// earn world-simulator experience at x1.0 (WorldSimulator.WorldSimXpMultiplier), a pool arrival is aged
    /// RecruitPoolMinAge to RecruitPoolMaxAge, an NPC on a player's team does not age and cannot die of old age
    /// (WorldSimulator.IsOnPlayerTeam, with RecruitOldAgeGraceDays after it leaves), an NPC of level 15 or lower
    /// founds or joins an NPC team only while its band holds more than six free NPCs
    /// (WorldSimulator.MayJoinNpcTeam), and the hire list is
    /// sorted nearest the player's level first inside a relationship band. Default on. The setter is internal:
    /// it is not a sysop setting and not in balance.json. Off, the world simulator draws exactly the random
    /// numbers it drew before 1.2.8, the saved stamp is neither read nor written, and the list is level
    /// descending.
    /// </summary>
    public static bool RecruitPoolEnabled { get; internal set; } = true;

    /// <summary>
    /// 1.2.8 (H3): the ward. An NPC on a player's team, and an NPC in a player's dungeon party for the length
    /// of that run, is warded (WardSystem.IsWarded; story companions are not). At the player's side the chance
    /// that a fall is permanent is unchanged (PermadeathChanceDungeonTeam, the same draw at the same place);
    /// the ward adds the story: a row at hiring, at joining the party and at leaving, a row when a fall is
    /// not permanent, a scene and a lasting memory when it is. Away from the player a permanent death is
    /// refused for an NPC on a player's team (WorldSimulator.RollPermadeathUnderWard). Default on. The setter
    /// is internal: it is not a sysop setting and not in balance.json. Off, every death, every draw and
    /// every line is as before 1.2.8.
    /// </summary>
    public static bool WardEnabled { get; internal set; } = true;

    /// <summary>1.2.8 (H2): the highest level of a recruit pool member (the pool is levels 1 to 15).</summary>
    public const int RecruitPoolMaxLevel = 15;
    /// <summary>1.2.8 (H2): the top level of each pool band: 1 to 5, 6 to 10 and 11 to 15.</summary>
    public static readonly int[] RecruitPoolBandTopLevels = { 5, 10, RecruitPoolMaxLevel };
    /// <summary>1.2.8 (H2): the number of pool members the world keeps in each band.</summary>
    public const int RecruitPoolPerBand = 6;
    /// <summary>1.2.8 (H2): the whole pool (three bands of six).</summary>
    public const int RecruitPoolSize = 3 * RecruitPoolPerBand;
    /// <summary>1.2.8 (H2): a pool arrival is let in only while the town (the living NPCs plus those waiting
    /// for their respawn) is below this: 190, where ordinary immigration slows (MaxNPCPopulation minus 10).
    /// The pool so never lifts the town to MaxNPCPopulation, where pregnancies, comings of age and ordinary
    /// immigration stop.</summary>
    public const int RecruitPoolTownLimit = MaxNPCPopulation - 10;
    /// <summary>1.2.8 (H2): world ticks between two pool arrivals (20 ticks is about 10 minutes at the
    /// server's 30 second tick, so an empty pool fills in about 3 hours).</summary>
    public const int RecruitPoolTicksBetweenArrivals = 20;
    /// <summary>1.2.8 (H2): a pool arrival is aged 18 to 22 (other immigrants stay 20 to 35).</summary>
    public const int RecruitPoolMinAge = 18;
    public const int RecruitPoolMaxAge = 22;
    /// <summary>1.2.8 (H2): real days an NPC cannot die of old age after it was last on a player's team.</summary>
    public const int RecruitOldAgeGraceDays = 7;

    /// <summary>1.2.8: the natural roll a player's attack needs is held in a window, as the monster's is
    /// (AtLevelAccuracyGap): never below PlayerHitMinNeeded (a natural 1 always misses), at most
    /// PlayerHitMaxNeededAtLevel against a target up to AtLevelAccuracyGap levels above the attacker (hit at
    /// least 95%), at most PlayerHitMaxNeededAbove against a higher one (hit at least 65%). 1.3.0: the
    /// at-level top is 2 (it was 3, hit at least 90%), which is PlayerHitMinNeeded: against a target up to
    /// AtLevelAccuracyGap levels above, every roll needs exactly 2 and neither Dexterity nor the target's
    /// armour class moves it.</summary>
    public const int PlayerHitMinNeeded = 2;
    public const int PlayerHitMaxNeededAtLevel = 2;
    public const int PlayerHitMaxNeededAbove = 8;

    /// <summary>1.2.8: Precise Strike needs this much less on the hit die (never below PlayerHitMinNeeded).</summary>
    public const int PreciseStrikeNeededBonus = 4;

    /// <summary>1.2.8: the chance that a regular dungeon encounter holds an elite, by the real dungeon floor:
    /// none below EliteMinFloor, then floors 3 to 10, 11 to 30 and 31 and deeper.</summary>
    public const int EliteMinFloor = 3;
    public const double EliteChanceFloors3To10 = 0.08;
    public const double EliteChanceFloors11To30 = 0.10;
    public const double EliteChanceFloors31Plus = 0.12;

    /// <summary>1.2.8: an elite carries two affixes from this dungeon floor on, one above it.</summary>
    public const int EliteSecondAffixFloor = 51;

    /// <summary>1.2.8: an elite's stats over the member it was promoted from: HP; Strength, Punch and WeapPow;
    /// Defence and ArmPow.</summary>
    public const double EliteHpMultiplier = 1.6;
    public const double EliteDamageMultiplier = 1.15;
    public const double EliteDefenceMultiplier = 1.1;

    /// <summary>1.2.8: an elite's experience and gold over the member it was promoted from.</summary>
    public const double EliteExperienceMultiplier = 1.6;
    public const double EliteGoldMultiplier = 1.5;

    /// <summary>1.2.8: the share of MaxHP a healing potion heals at least while ScaledPotionsEnabled is on.</summary>
    public const double ScaledPotionMaxHPFraction = 0.20;

    // ============================================================
    // v0.65.6 Renewable resurrections (player-experience analysis:
    // 3 lifetime lives vs a ~900-fight 20->40 grind at ~1% death
    // hazard per fight made reaching level 40 mathematically ruinous.
    // Lives now regenerate two ways: +1 at every 10th level (see
    // Character.RaiseLevel) and the Temple's Rite of Return below.)
    // ============================================================

    /// <summary>Flat base gold cost of the Temple's Rite of Return (restores one lost resurrection, online permadeath mode).</summary>
    public const long RiteOfReturnBaseCost = 10000;

    /// <summary>Per-level-squared component of the rite cost: total = base + level^2 * this. Lv 20 = 50k, Lv 30 = 100k, Lv 40 = 170k.</summary>
    public const long RiteOfReturnCostPerLevelSquared = 100;

    /// <summary>Wall-clock hours between rites (per character). 20h so a daily player can rite once per session.</summary>
    public const int RiteOfReturnCooldownHours = 20;

    /// <summary>Gold cost of the Rite of Return at a given level.</summary>
    public static long GetRiteOfReturnCost(int level) =>
        RiteOfReturnBaseCost + (long)level * level * RiteOfReturnCostPerLevelSquared;

    // v0.65.8 (R5) Fallen Legacy: an involuntary permadeath is no longer a
    // total loss. The fallen character's name is carved into the Hall of the
    // Fallen (Temple) and the next character created on the same account
    // inherits a level-scaled gold heirloom. Scales with the LEVEL of the
    // fallen character (never their wealth -- no funnel-gold-through-death
    // exploit), capped so a Lv.100 death can't mint a fortune.
    /// <summary>Heirloom gold per level of the fallen character.</summary>
    public const long FallenLegacyGoldPerLevel = 500;
    /// <summary>Cap on the heirloom grant regardless of level.</summary>
    public const long FallenLegacyMaxGold = 40000;
    /// <summary>Heirloom gold for a fallen character of the given level.</summary>
    public static long GetFallenLegacyGold(int level) =>
        Math.Min(FallenLegacyMaxGold, Math.Max(0, (long)level * FallenLegacyGoldPerLevel));

    /// <summary>
    /// Online server address for the [O]nline Play connection.
    /// SysOps running their own server can change this via SysOp Console.
    /// </summary>
    public static string OnlineServerAddress { get; set; } = "play.usurper-reborn.net";

    /// <summary>
    /// Online server port for the [O]nline Play connection.
    /// </summary>
    public static int OnlineServerPort { get; set; } = 4000;

    /// <summary>
    /// Default daily turns for new characters (default: 325 to match TurnsPerDay)
    /// </summary>
    public static int DefaultDailyTurns { get; set; } = 325;

    /// <summary>
    /// XP multiplier for all combat rewards (1.0 = normal)
    /// </summary>
    public static float XPMultiplier { get; set; } = 1.0f;

    /// <summary>
    /// Gold multiplier for all rewards (1.0 = normal)
    /// </summary>
    public static float GoldMultiplier { get; set; } = 1.0f;

    /// <summary>
    /// Monster HP multiplier for difficulty adjustment (1.0 = normal)
    /// </summary>
    public static float MonsterHPMultiplier { get; set; } = 1.0f;

    /// <summary>
    /// Monster damage multiplier for difficulty adjustment (1.0 = normal)
    /// </summary>
    public static float MonsterDamageMultiplier { get; set; } = 1.0f;

    /// <summary>
    /// Post-beta-launch baseline difficulty correction. Multiplies monster HP,
    /// attack, and defense at every spawn chokepoint (regular monsters via
    /// MonsterGenerator, Old Gods + Noctura betrayal via OldGodBossSystem, world
    /// boss via WorldBossSystem). Independent of the runtime sysop knobs above
    /// (MonsterHPMultiplier / MonsterDamageMultiplier) and the player-difficulty
    /// system; stacks on top of both.
    /// </summary>
    public const float BaseMonsterDifficultyScale = 2.25f;

    /// <summary>
    /// Default color theme for new characters (set by SysOp via SysOp Console)
    /// </summary>
    public static ColorThemeType DefaultColorTheme { get; set; } = ColorThemeType.Default;

    /// <summary>
    /// Global screen reader mode flag. Can be toggled pre-login from main menu/BBS menu.
    /// Uses AsyncLocal so each MUD session has its own value (ThreadStatic is NOT safe
    /// with async/await — continuations can resume on different threads, losing the value).
    /// On player load, synced FROM player save. On player create, synced TO new player.
    /// </summary>
    private static readonly System.Threading.AsyncLocal<bool?> _screenReaderAsync = new();
    private static bool _screenReaderGlobal = false;

    public static bool ScreenReaderMode
    {
        get => _screenReaderAsync.Value ?? _screenReaderGlobal;
        set
        {
            if (UsurperRemake.Server.SessionContext.IsActive)
                _screenReaderAsync.Value = value;
            else
                _screenReaderGlobal = value;
        }
    }

    /// <summary>
    /// Compact mode for mobile/small screen SSH sessions.
    /// In MUD mode, stored on the SessionContext reference object so changes inside
    /// awaited methods propagate back to callers (AsyncLocal value types have copy-on-write
    /// semantics that prevent this). In single-player/BBS mode, uses a simple static field.
    /// </summary>
    private static bool _compactModeGlobal = false;

    /// <summary>
    /// v1.1.15: single-player in a local console reads a menu key as a line (type the key, press Enter)
    /// when true, or acts on one keypress when false. Mirrored from Character.MenuKeysNeedEnter on load.
    /// Only the local console branch of TerminalEmulator.GetKeyInput reads it; MUD, BBS and door input
    /// always read a line, so a plain static is enough.
    /// </summary>
    public static bool MenuKeysNeedEnter { get; set; } = true;

    public static bool CompactMode
    {
        get
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            return ctx != null ? ctx.CompactMode : _compactModeGlobal;
        }
        set
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx != null)
                ctx.CompactMode = value;
            else
                _compactModeGlobal = value;
        }
    }

    private static bool _autoLookGlobal = false;

    /// <summary>
    /// Online/MUD opt-in: when true, the location screen auto-redraws after every action
    /// (the single-player feel) instead of waiting for the player to type `look`. Per-session
    /// (SessionContext-backed) so concurrent MUD players can differ; single-player ignores it
    /// (it already redraws every loop).
    /// </summary>
    public static bool AutoLook
    {
        get
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            return ctx != null ? ctx.AutoLook : _autoLookGlobal;
        }
        set
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx != null)
                ctx.AutoLook = value;
            else
                _autoLookGlobal = value;
        }
    }

    /// <summary>
    /// Player language preference for localization.
    /// In MUD mode, stored on the SessionContext reference object so changes inside
    /// awaited methods propagate back to callers (AsyncLocal&lt;string?&gt; has copy-on-write
    /// semantics that prevent this — the root cause of the "language doesn't change in
    /// online mode" bug). In single-player/BBS mode, uses a simple static field.
    /// </summary>
    private static string _languageGlobal = "en";

    public static string Language
    {
        get
        {
            // v1.2.4: a Loc.RenderLanguage scope (a group follower's turn) renders in that language
            var overrideLang = UsurperRemake.Systems.Loc.RenderLanguageOverride;
            if (overrideLang != null) return overrideLang;
            var ctx = UsurperRemake.Server.SessionContext.Current;
            return ctx != null ? ctx.Language : _languageGlobal;
        }
        set
        {
            // v1.2.4: inside a render scope the setting belongs to the session, not to the reader; leave it
            if (UsurperRemake.Systems.Loc.RenderLanguageOverride != null) return;
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx != null)
                ctx.Language = value;
            else
                _languageGlobal = value;
        }
    }

    /// <summary>
    /// Disable character/monster ASCII art without going full screen-reader mode.
    /// Skips race/class portraits at character creation, NPC portraits during dialogue,
    /// monster silhouettes in combat, and Old God boss reveals. Leaves all other UI
    /// (borders, status bars, story art, splash screens, level-up / treasure /
    /// dungeon-entrance art) intact. Per-session in MUD mode, global elsewhere.
    /// </summary>
    private static bool _disableCharacterMonsterArtGlobal = false;
    public static bool DisableCharacterMonsterArt
    {
        get
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            return ctx != null ? ctx.DisableCharacterMonsterArt : _disableCharacterMonsterArtGlobal;
        }
        set
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx != null)
                ctx.DisableCharacterMonsterArt = value;
            else
                _disableCharacterMonsterArtGlobal = value;
        }
    }

    /// <summary>
    /// Date format preference — session-scoped for MUD, global for single-player.
    /// 0=MM/DD/YYYY, 1=DD/MM/YYYY, 2=YYYY-MM-DD
    /// </summary>
    private static int _dateFormatGlobal = 0;
    public static int DateFormat
    {
        get
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            return ctx != null ? ctx.DateFormat : _dateFormatGlobal;
        }
        set
        {
            var ctx = UsurperRemake.Server.SessionContext.Current;
            if (ctx != null)
                ctx.DateFormat = value;
            else
                _dateFormatGlobal = value;
        }
    }

    // A SysOp can limit travel without changing which floors exist in old saves.
    internal const int LastStoryFloor = 100;

    /// <summary>
    /// Maximum dungeon level available for travel.
    /// </summary>
    public static int MaxDungeonLevel { get; set; } = LastStoryFloor;
    
    // Item limits
    public const int MaxItems = 325;             // maxitems
    public const int MaxArmor = 17;              // maxarmor
    public const int MaxWeapons = 35;            // maxweapons
    public const int MaxInventoryItems = 50;     // Maximum items in player inventory
    
    // Location constants
    public const int MaxMonsters = 65;           // maxmonsters
    public const int MaxGuards = 15;             // maxguards
    public const int MaxLevels = 25;             // maxlevels (dungeon)
    
    // Special NPC marker
    public const string NpcMark = "*";           // global_npcmark
    
    // File paths (from Pascal constants)
    public const string DataDir = "DATA/";       // global_datadir
    public const string DocsDir = "DOCS/";       // global_docsdir
    public const string NodeDir = "NODE/";       // global_nodedir
    public const string ScoreDir = "SCORES/";    // global_scoredir
    public const string TextDir = "TEXT/";       // global_textdir
    
    // Key files
    public const string UsurperCfg = "USURPER.CFG";
    public const string TextDataFile = "USUTEXT.DAT";
    public const string UserFile = DataDir + "USERS.DAT";
    public const string NpcFile = DataDir + "NPCS.DAT";
    public const string MonsterFile = DataDir + "MONSTER.DAT";
    public const string LevelFile = DataDir + "LEVELS.DAT";
    public const string MailFile = DataDir + "MAIL.DAT";
    public const string ArmorFile = DataDir + "ARMOR.DAT";
    public const string WeaponFile = DataDir + "WEAPON.DAT";
    public const string BankSafeFile = DataDir + "BANKSAFE.DAT";
    public const string WantedFile = DataDir + "WANTED.DAT";
    public const string GuardsFile = DataDir + "GUARDS.DAT";
    public const string DateFile = DataDir + "DATE.DAT";
    public const string FameFile = DataDir + "FAME.DAT";
    public const string MarketFile = DataDir + "PLMARKET.DAT";
    public const string ChestFile = DataDir + "CHEST.DAT";
    public const string GodsFile = DataDir + "GODS.DAT";
    public const string KingFile = DataDir + "KING.DAT";
    public const string RelationFile = DataDir + "RELATION.DAT";
    public const string ChildrenFile = DataDir + "CHILDREN.DAT";
    
    // Display constants
    public const int ScreenLines = 25;           // global_screenlines
    
    // Money/currency settings
    public const string MoneyType = "gold";      // default money type
    public const string MoneyType2 = "coin";     // singular form
    public const string MoneyType3 = "coins";    // plural form
    
    // Game version info
    public const string WebAddress = "http://www.usurper.info";
    public const string LevelRaiseText = "(you are eligible for a level raise!)";
    
    // Color constants (from Pascal)
    public const byte HpColor = 12;              // global_hpcol
    public const byte TalkColor = 13;            // global_talkcol
    public const byte TeamColor = 3;             // global_teamcol
    public const byte PlayerColor = 10;          // global_plycol
    public const byte GodColor = 10;             // global_godcol
    public const byte KingColor = 10;            // global_kingcol
    public const byte KidColor = 10;             // global_kidcol
    public const byte MonsterColor = 9;          // global_moncol
    public const byte ItemColor = 11;            // global_itemcol
    public const byte BashColor = 3;             // global_bashcol
    public const byte RelationColor = 6;         // global_relationcol
    
    // Online system constants
    public const int OnlineMaxWaits = 4500;      // global_online_maxwaits
    public const int OnlineMaxWaitsBigLoop = 50000; // global_online_maxwaits_bigloop
    public const string OnLocal = "Loc";         // global_onlocal
    
    // Special character constants
    public const char ReturnKey = '\r';          // #13
    public const char EscapeKey = '\x1b';        // #27
    public const char DeleteKey = '\b';          // #8
    public const char MaxInputKey = '>';         // MaxInput_key
    
    // Deleted player names
    public const string DelName1 = "EMPTY";      // global_delname1
    public const string DelName2 = "EMPTY";      // global_delname2
    
    // ANSI control character
    public const char AnsiControlChar = '`';     // acc
    
    // Game state flags (initialized as per Pascal)
    public static bool UBeta = false;            // global_ubeta
    public static bool UTest = false;            // global_utest
    public static bool Multi = false;            // global_multi
    public static bool UShare = true;            // global_ushare
    public static bool Ansi = false;             // global_ansi
    public static bool Registered = false;       // global_registered
    public static bool MaintRunning = false;     // global_maintrunning
    public static bool CarrierDropped = false;   // global_carrierdropped
    public static bool CheckCarrier = false;     // global_checkcarrier
    
    // Color values
    public static byte CForeground = 2;          // global_cfor
    public static byte CBackground = 0;          // global_cback
    
    // Dungeon level (affects XP calculation)
    public static int DungeonLevel = 3;          // global_dungeonlevel
    
    // Fake players
    public static byte FakePlayers = 0;          // global_fakeplayers
    
    // Supreme being equipment flags
    public static bool SupremeLantern = false;   // global_s_lantern
    public static bool SupremeSword = false;     // global_s_sword
    public static bool SupremeBStaff = false;    // global_s_bstaff
    public static bool SupremeWStaff = false;    // global_s_wstaff
    
    // God activity flag
    public static bool GodActive = false;        // Global_GodActive
    
    // Special game state flags
    public static bool PlayerInSteroids = false; // global_PlayerInSteroids
    public static bool PlayerInFight = false;    // global_PlayerInFight
    public static bool Begged = false;           // global_begged
    public static bool NoBeg = true;             // global_nobeg
    public static bool Escape = true;            // global_escape
    public static bool Killed = false;          // global_killed
    public static bool IceMap = false;           // global_icemap
    public static bool MonsterInit = false;      // global_monsterinit
    public static bool OneMin = false;           // global_onemin
    public static bool TwoMin = false;           // global_twomin
    
    // Maintenance text color
    public const int MaintTxtColor = 10;         // global_mainttxt
    
    // Auto probe location
    public static Places AutoProbe = Places.NoWhere; // global_auto_probe

    // Castle and Royal Court Constants
    public const int MaxRoyalGuards = 20;
    public const int MaxMoatGuards = 100;
    public const int MinLevelKing = 20;              // Minimum level to challenge for throne
    public const long DefaultRoyalTreasury = 50000;  // Starting royal treasury
    public const float DonationTaxRate = 0.1f;       // Tax rate on donations to royal purse
    
    // Royal Tax Alignment Types (Pascal: taxalignment)
    public enum TaxAlignment
    {
        All = 0,        // Everyone must pay
        Good = 1,       // Only good characters pay
        Evil = 2,       // Only evil characters pay
        Neutral = 3     // Only neutral characters pay
    }
    
    // Royal Guard System
    public const long BaseGuardSalary = 300;         // Base daily salary for guards (was 1000, now scales with level)
    public const int GuardSalaryPerGuardLevel = 20;  // Additional salary per guard NPC level (300 + level*20)
    public const int GuardRecruitmentCost = 5000;    // Cost to recruit a guard

    // King Combat - Defender Bonus (kings fight harder when defending their throne)
    public const float KingDefenderHPBonus = 2.0f;    // +100% HP for defending king (increased from 35%)
    public const float KingDefenderDefBonus = 1.50f;   // +50% DEF for defending king (increased from 20%)
    public const int KingChallengeLevelRange = 10;     // Challenger must be within 10 levels of king (tightened from 20)

    // King Combat Buffs (Royal Authority - active while player is king)
    public const float KingCombatStrengthBonus = 1.10f;  // +10% attack damage
    public const float KingCombatDefenseBonus = 1.10f;   // +10% defense
    public const float KingCombatHPBonus = 1.05f;        // +5% max HP

    // NPC Throne Challenges (world sim challenging player kings)
    public const int NPCMinLevelToChallenge = 30;     // NPC must be this level to challenge a player king
    public const int NPCChallengeLevelRange = 15;      // NPC must be within this many levels of king
    public const int NPCChallengeWarningTicks = 2;     // Ticks of warning before NPC challenge executes
    public const int MaxNPCChallengesPerDay = 1;       // Max NPC challenges per day against player kings
    public const float NPCMinAmbitionToChallenge = 0.6f; // Min ambition personality to challenge

    // Economy Rebalance
    public const long BaseCourtMaintenance = 500;      // Base daily court maintenance (was hardcoded 1000)
    public const long DefaultTaxRateNew = 40;          // Default tax rate per citizen (was 20)
    public const long KingDailyStipend = 500;          // Base daily gold stipend for player kings
    public const int KingStipendPerLevel = 100;        // Additional stipend per king's level
    // v0.60.0 alpha audit: king bled 12k/day on net (income 8k, expenses 20k)
    // forcing tax-hike-then-unrest cycle. Multiply base tax income so the
    // baseline kingdom is solvent. Players who play smart can still create
    // surplus or run deficit; the floor just isn't 60% loss anymore.
    public const float KingTaxIncomeMultiplier = 2.5f;
    
    // Prison System (integrated with Castle)
    public const int MaxPrisonEscapeAttempts = 3;    // Daily escape attempts
    public const long PrisonBailMultiplier = 1000;   // Level * multiplier = bail cost
    
    // Royal Orphanage
    public const int MaxRoyalOrphans = 50;           // Maximum orphans in royal care
    public const long OrphanCareCost = 100;          // Daily cost per orphan
    public const int OrphanCommissionAge = 16;       // Minimum age to commission an orphan early
    public const long OrphanCommissionCost = 1000;   // Treasury cost to commission an orphan early
    
    // Court Magician
    public const long MagicSpellBaseCost = 500;      // Base cost for royal magic
    public const int MaxRoyalSpells = 10;            // Max spells available to king
    public const long DailyMagicReplenishment = 500; // Daily magic budget replenishment from treasury
    public const long MaxMagicBudget = 20000;        // Maximum magic budget cap

    // Royal Loan Enforcement
    public const int RoyalLoanChivalryLossEarly = 5;   // Chivalry loss/day, days 1-7 overdue
    public const int RoyalLoanChivalryLossMid = 10;    // Chivalry loss/day, days 8-14 overdue
    public const int RoyalLoanChivalryLossLate = 20;   // Chivalry loss/day, days 15+ overdue

    // Court Politics (interactive)
    public const int DismissLoyaltyCost = 15;       // Faction loyalty lost when dismissing a member
    public const int ArrestTrialCost = 500;         // Gold cost to arrest a plotter
    public const double DetectThreatsPlotChance = 0.5; // 1.3.10: Detect Threats uncovers an active plot on half its casts
    public const int ArrestFactionLoyaltyCost = 20; // Faction loyalty lost when arresting
    public const int PromoteLoyaltyGain = 10;       // Loyalty gained from promotion
    public const int PromoteCost = 1000;            // Gold cost to promote a member
    public const int BribeBaseCost = 500;           // Base bribe cost
    public const int BribeLoyaltyGain = 20;         // Loyalty gained from bribe (15-25 random)

    // Royal Blessing
    public const int RoyalBlessingDuration = 50;   // Combat turns (enough for several fights)

    // Royal Mercenaries (hired bodyguards for king's dungeon party)
    public const int MaxRoyalMercenaries = 4;      // Max mercenaries (full party of 5 with player)
    public const int MercenaryBaseCost = 2000;     // Base hire cost in gold
    public const int MercenaryCostPerLevel = 300;  // Additional cost per player level

    // Bank system constants
    public const int DefaultBankRobberyAttempts = 3;
    // v1.2 (design item D): the persisted robbery reserve, see BankVaultSystem
    public const long BankVaultInitial = 500_000L;
    public const long BankRobberyMaxTake = 250_000L;
    public const long BankVaultDailyRefill = 25_000L;
    public const int BankVaultRefillRatePercent = 1;
    public const long BankVaultCap = 5_000_000L;
    public const long MaxBankBalance = 2000000000L; // 2 billion gold limit
    public const int GuardSalaryPerLevel = 150;  // Increased from 50 to make guard job worthwhile at higher levels
                                                  // Level 100: 1000 + (100 * 150) = 16,000 gold/day (about 1.5 monster kills)
    
    // Bank guard requirements
    public const int MaxDarknessForGuard = 100;
    public const int MinLevelForGuard = 5;
    
    // Bank safe guard scaling
    public const long SafeGuardThreshold1 = 50000L;
    public const long SafeGuardThreshold2 = 100000L;
    public const long SafeGuardThreshold3 = 250000L;
    public const long SafeGuardThreshold4 = 500000L;
    public const long SafeGuardThreshold5 = 750000L;
    public const long SafeGuardThreshold6 = 1000000L;
    
    // Interest rates (for future implementation)
    public const float DailyInterestRate = 0.05f; // 5% daily interest
    
    // Money transfer limits
    public const long MaxMoneyTransfer = 1000000L;

    // Magic shop constants
    public const string DefaultMagicShopOwner = "Ravanella"; // Default gnome owner
    public const int DefaultIdentificationCost = 1500;

    // v0.57.16: potion cost rescaled from linear (100+10*L, 150+10*L) to quadratic
    // (100 + L²/2, 150 + L²/2). The old curve couldn't keep up with how fast gold
    // grows at endgame — Lv 100 paid 1,100g/potion while sitting on millions in
    // bank, so potions were trivially affordable and players stockpiled. The new
    // curve is slightly cheaper than the old one through Lv ~20, breaks even
    // around Lv 25, and gets steeper from there. At Lv 100 a healing potion
    // costs 5,100g, ~4.6x the old price. Designed to push endgame players toward
    // Cleric/Paladin/Sage/Bard heals instead of stockpile-and-chug.
    // Also: max carried 50 → 20. Caps stockpiling regardless of how rich you are.
    public const int HealingPotionBaseCost = 100;      // Flat cost component
    public const double HealingPotionQuadraticFactor = 0.5; // L² × this added on top
    public const int MaxHealingPotions = 20; // Daily spoilage threshold, not the carry limit

    // Mana potion constants
    public const int ManaPotionBaseCost = 150;         // Flat cost component
    public const double ManaPotionQuadraticFactor = 0.5; // L² × this added on top

    /// <summary>
    /// v0.57.16: healing potion cost = base + L² × factor. Quadratic curve targets
    /// endgame gold abundance without punishing low-level players.
    /// </summary>
    public static long GetHealingPotionCost(int level)
    {
        long sq = (long)level * level;
        return HealingPotionBaseCost + (long)(sq * HealingPotionQuadraticFactor);
    }

    /// <summary>
    /// v0.57.16: mana potion cost = base + L² × factor. Same shape as healing.
    /// </summary>
    public static long GetManaPotionCost(int level)
    {
        long sq = (long)level * level;
        return ManaPotionBaseCost + (long)(sq * ManaPotionQuadraticFactor);
    }

    /// <summary>
    /// 1.3.10 (P12): a healing or mana potion bought at a dungeon outpost or from a street merchant costs the
    /// town price for the buyer's level (above) times this, so the town curve holds away from town.
    /// </summary>
    public const double SettlementPotionPriceMultiplier = 1.25;

    public static long GetSettlementHealingPotionCost(int level) =>
        (long)(GetHealingPotionCost(level) * SettlementPotionPriceMultiplier);

    public static long GetSettlementManaPotionCost(int level) =>
        (long)(GetManaPotionCost(level) * SettlementPotionPriceMultiplier);

    // Reforging constants (endgame gold sink)
    public const int ReforgeCostMultiplier = 50;       // Cost = level * level * this
    // v0.60.0 alpha balance review: endgame gold sink. Pre-cap formula gave
    // Lv.100 reforge a flat 500k, trivial for hoarders sitting on 30M+ gold.
    // Past Lv.80 each level adds this much extra. Lv.100 reforge becomes
    // 500k + 1M = 1.5M -- meaningful at the top end without hurting mid-tier.
    public const long ReforgeEndgameSurchargePerLevel = 50_000;
    public const int ReforgeEndgameThreshold = 80;
    // v1.1.7: corruption bounds on item stats (council tally 2026-09-20). These are not balance
    // ceilings: the strongest legitimate drop is an Artifact near 1,400 power at level 100
    // (LootGenerator: 135 base x (1 + level/80) x 4.0 rarity x 1.15 variance) and the most valuable
    // authored item is 4,000,000. Anything beyond these bounds was made by a bug, and is clamped at
    // every place an item enters play: load, conversion, enchant, reforge, storage reads, sale.
    public const int MaxItemPower = 5000;            // attack, armor, weapon power, armor class, shield bonus
    public const int MaxGearRegenTenthsPercent = 100; // 1.3.5: the summed gear HP or mana regeneration a round, in tenths of a percent of the pool (10 percent)
    public const int MaxItemStatBonus = 2000;        // every other flat bonus, elemental damage, regen, crit damage
    public const int MaxItemVitalBonus = 20000;      // max HP and max mana bonuses
    public const int MaxItemPercent = 100;           // block, crit chance, resistances, steals, piercing, thorns
    public const long MaxItemValue = 20_000_000;     // five times the most valuable authored item
    public const int MaxReforgesPerDay = 3;                  // v1.1.7 (council, starting value)
    public const long ReforgeMinCost = 5_000;                // v1.1.7: level 1 paid 50 gold (starting value)
    public const double ReforgePowerBoundFactor = 1.5;       // v1.1.7: over the strongest legitimate drop at the player's level
    public const double LootTopWeaponBasePower = 135;        // LootGenerator's strongest weapon template (Blade of the Righteous)
    public const double LootArtifactPowerMult = 4.0;         // LootGenerator RarityStats[Artifact].PowerMult
    public const double ReforgeUpgradeChance = 0.20;   // 20% chance to upgrade rarity
    public const double ReforgeVariance = 0.15;        // +/-15% stat variance on reroll

    // Magic item types sold in shop
    public const int MagicItemTypeNeck = 10;  // Amulets, necklaces
    public const int MagicItemTypeFingers = 5; // Rings
    public const int MagicItemTypeWaist = 9;   // Belts, girdles
    
    // Spell system constants (automatic by class/level)
    public const int MaxSpellLevel = 25; // Expanded from 12 to support all 25 spells per class
    public const int BaseSpellManaCost = 10; // Level 1 spells cost 10 mana
    public const int ManaPerSpellLevel = 10; // Each spell level adds 10 mana cost
    
    // Magic resistance and spell effects
    public const int BaseSpellResistance = 25;
    public const int MaxSpellDuration = 10; // Combat rounds

    // Temple/Church System Constants
    public const string DefaultTempleName = "Temple of the Ancient Ones";
    public const string DefaultTemplePriest = "Kenga The Faithful";
    public const string DefaultBishopName = "Bishop Aurelius";
    public const string DefaultPriestName = "Father Benedict";
    public const int MaxGods = 20;                     // Maximum gods in pantheon
    public const long SacrificeGoldBaseReturn = 10;    // Base power points per gold sacrificed
    public const int MaxBelieversPerGod = 1000;        // Maximum believers per deity
    public const long ResurrectionBaseCost = 5000;     // Base cost for resurrection
    // v0.60.0 beta: hard cap on deaths per playthrough. Death N+1 triggers
    // permadeath (account hard-deleted, archived to deleted_characters for
    // 7-day /restore). Resets to 0 on NG+. Designed to make boss fights and
    // PvP carry real weight in beta -- alpha had several characters with
    // 7+ deaths and no consequence.
    public const int MaxPlaythroughDeaths = 5;
    
    // Alignment and Morality Constants
    // v0.57.12: MaxChivalry and MaxDarkness were 30000 (dead / contradictory — no callers referenced them).
    // Removed to avoid confusion with the authoritative AlignmentCap=1000 defined above.
    // Any new caller needing the alignment ceiling must use GameConfig.AlignmentCap.
    public const int ChivalryGoodDeedCost = 1;         // Good deeds consumed per chivalrous act
    public const int DarknessEvilDeedCost = 1;         // Evil deeds consumed per dark act
    public const int AlignmentChangeThreshold = 100;   // Points needed to shift alignment
    
    // Marriage System (Temple-based)
    public const long MarriageCost = 1000;             // Cost for marriage ceremony
    public const long DivorceCost = 2000;              // Cost for divorce/annulment
    public const int MaxMarriageAttempts = 3;          // Daily marriage attempts
    public const int MinAgeForMarriage = 18;           // Minimum age to marry
    public const int MinDaysBeforeMarriage = 7;        // Minimum days of relationship before marriage (v0.26)
    public const int BaseProposalAcceptance = 50;      // Base 50% chance NPC accepts proposal (v0.26)
    public const int MaxDailyRelationshipGain = 2;     // Max relationship steps per day per NPC (v0.26)

    // NPC Petition System (v0.30.8)
    public const int PetitionMinLocationChanges = 8;    // Min location changes between petitions
    public const int PetitionMinRealMinutes = 5;        // Min real minutes between petitions
    public const float PetitionBaseChance = 0.35f;      // 35% chance when eligible
    public const int PetitionMaxPerSession = 3;         // Max petitions per play session

    // NPC Consequence Encounter System (v0.30.8)
    public const int MinMovesBetweenConsequences = 5;       // Min location changes between consequences
    public const int MinMinutesBetweenConsequences = 3;     // Min real minutes between consequences
    public const float GrudgeConfrontationChance = 0.30f;   // 30% chance when eligible

    // v0.61.5 grudge-NPC behavior caps. Player report (Lv.? Hungarian session): a single
    // NPC (Blamo Bramblewood) attacked them 4 times in 30 minutes with no apparent learning.
    // Root cause: FindGrudgeNPC had no per-NPC cooldown, no loss-count cap, no HP gate, and
    // used FirstOrDefault so the same NPC kept getting picked. These caps give the NPC a
    // chance to "take their lesson" after a couple losses, mirroring real-world behavior.
    public const int MaxGrudgeLossesPerPlayer = 2;          // NPC gives up after losing this many times to same player
    public const int GrudgeNpcCooldownMinutes = 60;         // Min minutes between this NPC's grudge attempts on this player
    public const float GrudgeNpcMinHpPercent = 0.50f;       // NPC must be at >=50% HP to seek revenge
    public const float SpouseConfrontationChance = 0.25f;   // 25% chance when suspicious spouse found
    public const float ThroneEncounterChance = 0.08f;       // 8% base throne challenge
    public const float CityContestChance = 0.10f;           // 10% base city contest
    public const int MinSuspicionForConfrontation = 40;     // Spouse suspicion threshold

    // NPC Murder/Assassination System (v0.40.2)
    public const float MurderGoldTheftPercent = 0.50f;       // Steal 50% of NPC's gold on murder
    public const int MurderDarknessGain = 250;                // 50 -> 250 (paired with -125 chivalry).
    public const int MaxNpcDuelsPerDay = 3;                   // 1.2.8: one daily cap for NPC duels won, at the Inn and in town (Character.InnDuelsToday)
    public const int MaxMurdersPerDay = 3;                    // v0.57.6: cap non-bounty NPC murders to prevent a dark-aligned player from wiping the town in a single play session.
    public const int MaxAlignedSparesPerDay = 3;              // v0.64.1: cap the +10 paired-good alignment reward from sparing beaten PvP NPCs (mirror of the murder cap; sparing itself is never blocked).

    // v0.65.0 (1.0-prep B2): bounded monster accuracy. See
    // TrainingSystem.RollMonsterAttack for the full rationale -- player AC
    // growth outpaced monster accuracy so badly that floor-30+ monsters could
    // only hit on natural 20s, flattening the longest stretch of the game.
    public const int AtLevelAccuracyGap = 5;                  // monster within (playerLevel - gap) counts as an at-level threat
    public const int MonsterAccuracyMinNeeded = 3;            // at-level monsters never hit on better than 90% of swings
    public const int MonsterAccuracyMaxNeededAtLevel = 16;    // at-level monsters always land at least 25% of swings
    public const int MonsterAccuracyMaxNeededWeak = 19;       // under-leveled monsters keep near-natural miss rates (>= 10% floor)

    // v0.62.x "Light and Dark" Phase 3 (Dread/Renown reward-loop content).
    // DREAD: Demand Tribute is the Dark/Evil "active income" verb. Capped to prevent infinite
    // gold extraction; success scales to NPC level (NOT player gold or wealth, so it can't
    // snowball); failure burns a charge AND turns the NPC hostile.
    public const int MaxTributeDemandsPerDay = 3;
    public const int TributeGoldPerNpcLevel = 50;             // base gold per NPC level on a successful demand (+random 20..100 jitter).
    public const int TributeBaseSuccessPercent = 30;          // baseline success chance at Cutthroat tier; each tier above adds 15.
    public const int TributeSuccessPerTier = 15;
    public const int TributeDarknessGain = 5;                 // paired alignment via ChangeAlignment (also -2 chivalry).
    // DREAD: escalating bounty hunters worth killing. Replaces the throwaway-thug feel: hunter
    // is named, scaled, drops a guaranteed gold purse + a real loot roll. Gated to Dark/Evil band
    // at Marauder+ Dread. Spawn chance is checked in addition to the existing danger multiplier
    // (which already biases random encounters toward evil players via StreetEncounterSystem:89-92).
    public const int DreadBountyHunterSpawnPercent = 18;      // per-encounter roll at Marauder+; rises with tier.
    public const int DreadBountyHunterGoldPerTier = 350;      // gold purse base = tier * this + level*random.
    // RENOWN: free temple blessing once per day at Paragon+ (Chivalry >= 450). Mirror of the
    // Dread shop-discount: the temple recognizes a celebrated hero and offers one blessing free.
    public const int FreeBlessingMinRenownChivalry = 450;     // = Paragon tier threshold (kept literal here to avoid AlignmentSystem coupling at config layer).

    // v0.62.x "Light and Dark" Phase 4 (Mercenary/Sellsword job board, [[project_alignment_rework]]).
    // A freelance contract surface offering work from all 3 factions with no oath required. Closes
    // the loop on the original player feedback "live as a Merc doing whatever jobs I want." Lifetime
    // contract counter (MercContractsCompleted) drives a 5-tier rank ladder (Recruit -> Legend);
    // contract gold scales on PLAYER LEVEL (NOT player wealth) so it can't compound. Daily-capped at
    // MaxMercContractsPerDay to bound spam; per-faction-standing daily gain capped via the
    // DailyMercStandingGain dict to slow the "merc the cascade into Crown membership in three days"
    // exploit. Refresh policy mirrors RefreshBountyBoard at QuestSystem.cs:508 -- daily reset clears
    // unclaimed older than MercContractStaleDays, repopulates to the rank-tier slot count.
    public const int MaxMercContractsPerDay = 3;              // Daily cap on contracts CLAIMED. Separate from RoyQuestsToday so merc work is a parallel track to dungeon questing.
    public const int MaxDailyMercStandingGain = 30;           // Per-faction standing gain from merc contracts capped per day. Cascade still fires.
    public const int MercContractBaseGoldTier1 = 150;         // Tier-1 contract base; scaled by playerLevel * this. Sub-linear curve up to tier 5 (see GetMercContractGoldTierMultiplier).
    public const int MercContractStaleDays = 3;               // Unclaimed contracts older than this are dropped on the next daily refresh.
    public static readonly int[] MercRankContractsRequired = { 0, 1, 10, 30, 75, 150 }; // None / Recruit / Sellsword / Veteran / Ironbound / Legend
    public static readonly int[] MercRankSlotsPerFaction = { 1, 1, 1, 2, 2, 3 };          // visible contracts per faction column by rank index
    public static readonly float[] MercRankPayMultiplier = { 1.00f, 1.00f, 1.00f, 1.05f, 1.10f, 1.15f }; // payout multiplier by rank index

    // v0.62.x "Light and Dark" Phase 5 (Dark Alley depth -- rotating Black Market keyed on Dread tier).
    // The 3-item utility floor (forged papers / poison vials / smoke bombs) stays as-is; rotating
    // GEAR slots scale with Dread tier so the deeper your Dread standing, the more (and better)
    // merchandise the fences show you. Gear pool feeds from LootGenerator.GenerateDungeonLoot with
    // a minimum rarity clamped upward by tier. Per-player daily rotation seeded by
    // Character.BlackMarketStockSeed, refreshed on day-change via LastBlackMarketRefreshUtc.
    public static readonly int[] BlackMarketGearSlotsByDreadTier = { 0, 2, 3, 4, 5 }; // None / Cutthroat / Marauder / Terror / Nightmare
    public const float BlackMarketGearMarkup = 1.5f;                  // base price = item.Value * this. Premium for unsanctioned access.
    public const float BlackMarketFreelanceSurcharge = 1.10f;         // freelance evil (non-Shadows) pays this extra at Marauder+ Dread.
    public const int BlackMarketLegendarySlotCap = 1;                 // Nightmare-only; max Legendaries in rotation per refresh.
    // v1.1: rarity floor per Dread tier (indexed like BlackMarketGearSlotsByDreadTier). Deeper standing
    // stops the market rolling Common gear at all; Nightmare guarantees one Legendary per refresh
    // (BlackMarketLegendarySlotCap) and never more than that many Legendary-or-better in a rotation.
    // Rolls above the cap are replaced by forced Epics, so the Epic share at Nightmare is inflated
    // by design; a balance pass should read it as such. The cached rotation lives until the day
    // rolls, so a Dread tier change mid-day does not re-floor it.
    public static readonly EquipmentRarity[] BlackMarketRarityFloorByDreadTier =
        { EquipmentRarity.Common, EquipmentRarity.Uncommon, EquipmentRarity.Rare, EquipmentRarity.Epic, EquipmentRarity.Epic };
    // v1.1: price multiplier by rarity on top of BlackMarketGearMarkup, indexed by EquipmentRarity.
    // This is the gold sink for levels 20-40, where income outruns shop gear about six to one.
    // Measured medians at level 30 before faction and Dread discounts: Rare ~5k, Epic ~17k,
    // Legendary ~80k, Artifact ~330k (200 rolls each; see Tests/BlackMarketFloorTests).
    public static readonly float[] BlackMarketRarityMarkup = { 1.0f, 1.0f, 1.35f, 1.8f, 2.5f, 3.0f };

    // v0.62.x "Light and Dark" Phase 6 (Light activity hub -- "The Sanctum").
    // Structural yin/yang mirror of the Dark Alley as a Good/Holy player's home. Gated at the
    // door to Holy/Good/Balanced/Neutral/Dark; Evil is wards-barred (mirrors Temple). Three
    // charity verbs in the first slice (Alms / Orphanage / Hospice) each daily-capped to prevent
    // farming. Costs scale with player level (NOT player wealth -- can't compound). Each charity
    // act routes through AlignmentSystem.ChangeAlignment so paired-movement + DR curve apply.
    // Faith faction members get a 10% discount on charity costs (Sanctum's mirror of Black
    // Market's rank discount). All Chivalry climbs come from ChangeAlignment, not direct +=.
    public const int MaxAlmsPerDay = 3;                              // give to beggar pool (small / fast)
    public const int MaxOrphanageGiftsPerDay = 1;                    // big-gesture fund (large / slow)
    public const int MaxHospiceTithesPerDay = 1;                     // moderate (mid)
    public const int AlmsGoldPerLevel = 50;                          // playerLevel * this = alms cost
    public const int OrphanageGoldPerLevel = 200;                    // playerLevel * this = orphanage cost
    public const int HospiceGoldPerLevel = 150;                      // playerLevel * this = hospice cost
    public const int AlmsChivalryReward = 5;                         // pre-DR; passes through AlignmentSystem.ChangeAlignment so the DR curve scales it down at high chivalry
    public const int OrphanageChivalryReward = 10;
    public const int HospiceChivalryReward = 8;
    public const int AlmsFaithStandingReward = 3;                    // FactionStanding[TheFaith] via the cascade (cross-fires Crown/Shadows per FactionSystem.ApplyReputationCascade)
    public const int OrphanageFaithStandingReward = 5;
    public const int HospiceFaithStandingReward = 4;
    public const float SanctumFaithMemberDiscount = 0.10f;           // 10% off charity costs for Faith faction members. Mirrors Slice 5's Black Market Shadows-rank discount.

    // v0.63.0 slice 3 D5 -- Family arc NG+ starting bonuses.
    //   FamilyArcCompletionLevel: NPC level at which an adult child counts as a "completed arc"
    //   FamilyArcStartingCharismaBonus: per-arc Base CHA bonus at next character creation
    //   MaxFamilyArcStartingCharismaBonus: hard cap on the total CHA bonus
    //   AdultChildRecruitmentDiscount: multiplier on the team-recruit cost when recruiting an adult child
    //     (mirrors RecruitmentBand multipliers; deeper than Friend's 0.75 because blood ties harder than friendship)
    public const int FamilyArcCompletionLevel = 20;
    public const int FamilyArcStartingCharismaBonus = 5;
    public const int MaxFamilyArcStartingCharismaBonus = 25;
    public const float AdultChildRecruitmentDiscount = 0.5f;

    // v0.63.0 slice 5 D3: cost to sponsor an adult child into a court / faction
    // role at Castle. Player must be king AND have at least one adult child at
    // FamilyArcCompletionLevel. Track is decided by the child's alignment band:
    // virtuous (Chivalry > 200) -> Faith ordination; evil (Darkness > 200) ->
    // Shadows enforcer; otherwise -> Crown court advisor.
    public const int D3SponsorshipFameCost = 50;

    // Team Wars (v0.57.17 — anti-exploit caps)
    // Player report: at Lv.100 the wager is 20k and the win pays 40k (wager * 2 from
    // thin air). With no daily cap and no opponent cooldown, the moment a challenger
    // identified a beatable team the system became a free-money printer. These caps
    // restrict the spam without changing the gambling shape itself; the reward
    // multiplier is also reduced so net profit per win is +50% of wager instead of
    // +100%.
    public const int MaxTeamWarsPerDay = 3;                   // Daily cap on team-war challenges per challenger.
    public const int TeamWarOpponentCooldownHours = 6;        // Per-opponent cooldown — can't re-challenge the same defender team within this window.
    public const float TeamWarRewardMultiplier = 1.5f;        // Reward = wager * this on victory (was 2.0). Net profit = (multiplier - 1) * wager = +50% of wager.

    // Bank player-to-player wire transfer (v0.65.0). Sender pays the full amount from their
    // bank balance; recipient receives amount minus this fee (auto-deposited to their bank on
    // next login via pending_gold_transfers). The fee is removed from the economy (gold sink).
    public const float BankTransferFeePercent = 0.02f;        // 2% bank cut on wire transfers.

    // Inn drinking game (v0.57.17 — anti-grind cap)
    // Player report: "drinking game at the inn has no limit per day and no carry over.
    // With enough str/con mid game character can level purely at the inn pretty quickly."
    // Win pays level * 700 XP for 20g — at Lv.50 that's 35k XP per ~30 seconds, repeatable
    // forever. The cap allows the minigame to remain a daily activity without being a
    // dedicated leveling track.
    public const int MaxDrinkingGamesPerDay = 5;

    // v0.60.10 (Zen Lv.23 Cyclebreaker report): Love Street paid-encounter daily cap.
    // Combined with the doubled prices and cut darkness ranges, prevents the
    // "pay 200k -> swing alignment 100+ points -> rinse and repeat" pattern. Two visits
    // per day at the new top tier means at most 240 darkness + 120 chivalry penalty net
    // per day from paid encounters, comparable to the murder daily cap (750 + 375).
    public const int MaxLoveStreetVisitsPerDay = 2;

    // v0.60.11 hotfix: daily cap on Anchor Road Gauntlet runs. Without a cap, an endgame
    // player can grind seven champion drops per attempt indefinitely -- even with the
    // rarity rebalance and showpiece pre-roll, that's a lot of mid-tier loot per session
    // and trivializes the rest of the loot economy. One run per day matches the cadence
    // of the other daily-limited activities (Love Street, drinking games, team wars).
    public const int MaxGauntletRunsPerDay = 1;

    // v0.61.0 Druid's Shrines passive bonuses. Each shrine's attunement applies
    // its own combat passive for 24 hours after visiting; one shrine at a time.
    public const float ShrineTerravokHpRegenPerRound = 5.0f;     // Flat HP regen per round in combat (mountain endurance).
    public const float ShrineMaelkethMeleeBonus = 0.08f;         // +8% melee attack damage (war forge).
    public const float ShrineNocturaCritChanceBonus = 5.0f;      // +5% crit chance (shadow weave).
    public const float ShrineNocturaBackstabBonus = 0.10f;       // +10% damage to Backstab and stealth-crit abilities.
    public const float ShrineAurelionHolyDamageBonus = 0.05f;    // +5% damage on holy ability hits.
    public const float ShrineAurelionHolyProcBonus = 0.25f;      // +25% damage on holy weapon-enchant procs.
    public const int ShrineVeloraCharismaBonus = 5;              // +5 effective Charisma stat while attuned.
    public const float ShrineVeloraReactionBonus = 0.15f;        // +15% NPC reaction modifier multiplier.

    // Save bloat caps (v0.57.18 — single-player save reliability)
    // The v0.57.16 NPC-memory fix capped one bloat surface; player reports kept arriving
    // ("saves run out of memory after I quit", "single player file's gone"), so audit
    // turned up four MORE per-NPC unbounded fields plus a few RoyalCourt lists. Each cap
    // is applied at serialization time only, mirroring the v0.57.16 trim pattern, so
    // existing bloated saves self-heal on next save without losing in-memory state.
    public const int MaxSerializedDialogueIdsPerNpc = 50;
    public const int MaxSerializedRelationshipsPerNpc = 100;
    public const int MaxSerializedKnownCharactersPerNpc = 80;
    public const int MaxSerializedEnemiesPerNpc = 30;
    public const int MaxSerializedRoyalCourtPrisoners = 50;
    public const int MaxSerializedRoyalCourtOrphans = 100;
    public const int MaxSerializedMonarchHistory = 30;
    // Second-round v0.57.18 audit found three more unbounded surfaces: RomanceTracker
    // logs every intimate encounter (long playthroughs accumulate hundreds), Companion
    // bags can swell during dungeon runs without ever being trimmed, and StrangerEncounter
    // tracks every dialogue line + game event the player has triggered.
    public const int MaxSerializedEncounterHistory = 100;          // RomanceTracker.EncounterHistory (most recent)
    public const int MaxSerializedCompanionInventory = 30;         // per-companion bag cap on save
    public const int MaxSerializedNPCInventory = 30;
    // v1.1: share of spawned NPCs outfitted as gear-set wearers (maintainer decision: NPCs get set
    // bonuses). A set wearer picks a random set that has an affordable piece for its body slot and
    // prefers that set's pieces slot by slot, falling back to the best affordable item. Without this
    // NPCs picked every slot independently and none of 200 spawned at any level reached two pieces.
    public const float NPCSetWearerChance = 0.5f;               // v0.65.5: per-NPC-teammate bag + market-stock cap on save (was uncapped)
    public const int MaxSerializedStrangerDialogueIds = 50;        // StrangerEncounter.UsedDialogueIds (most recent)
    public const int MaxSerializedStrangerRecentEvents = 20;       // StrangerEncounter.RecentGameEvents (most recent)
    // Third-round v0.57.18 audit: per-NPC conversation states + RoyalCourt collections
    // not previously bounded. Conversation states accumulate one entry per NPC the player
    // has ever spoken to (130 NPCs × ~30 unique topics each = thousands of entries) and
    // RoyalCourt CourtMembers / Heirs / MonsterGuards have no append-side cap.
    public const int MaxSerializedConversationStates = 100;        // NPCs ranked by LastConversationDate desc
    public const int MaxSerializedTopicsDiscussedPerConvo = 30;    // per-conversation topic cap
    public const int MaxSerializedCourtMembers = 50;
    public const int MaxSerializedHeirs = 20;
    public const int MaxSerializedMonsterGuards = 30;
    public const int MaxSerializedAffairs = 50;                    // active + most recent ended affairs
    // Save-size warning threshold. Logged only — not a hard failure. Helps surface
    // future bloat surfaces before they OOM the player on next load.
    public const long SaveSizeWarningBytes = 5L * 1024 * 1024; // 5 MB
    public const float MurderGuardInterventionChance = 0.30f; // 30% chance guard joins NPC's side
    public const float MurderGrudgeChance = 1.00f;           // 100% grudge encounter after murder (guaranteed)
    public const float MurderGrudgeRageBonusHP = 0.20f;      // +20% HP for murder revenge NPC
    public const float MurderGrudgeRageBonusSTR = 0.20f;     // +20% STR for murder revenge NPC
    public const int MurderFactionStandingPenalty = 200;      // Faction standing loss for murdering a faction member
    public const float AssassinBackstabBonusDamage = 0.25f;  // 25% bonus damage for Assassin class on murder
    public const float GenericBackstabBonusDamage = 0.10f;   // 10% bonus damage for non-Assassin on murder

    // Social Emergence System (v0.42.0 - Inspired by Project Sid)
    public const float OpinionPropagationChance = 0.03f;     // 3% per tick for gossip sharing
    public const float MemeSpreaderChance = 0.05f;           // 5% per tick for cultural meme spreading
    public const float MemeGenerationChance = 0.01f;         // 1% per tick for new meme creation
    public const float PlayerReputationSpreadChance = 0.05f; // 5% per tick for player rep spreading
    public const float FactionRecruitmentChance = 0.01f;     // 1% per tick for faction recruitment
    public const int RoleAdaptationIntervalTicks = 60;       // Every 60 ticks (~30 min) check roles
    public const int OpinionShareCooldownTicks = 20;         // ~10 min between same gossip pair
    public const int MaxDailySharesPerSubject = 8;           // Prevent single topic from dominating
    public const float PlayerReputationInfluenceMultiplier = 1.5f; // Player news is more interesting
    public const float ReputationPricingDiscount = 0.05f;    // 5% discount for positive reputation
    public const float ReputationPricingMarkup = 0.10f;      // 10% markup for negative reputation
    public const float ReputationThresholdForReaction = 0.3f; // Min abs impression for reputation effects
    public const int ReputationFamousThreshold = 20;         // NPCs who heard about player for "famous" status

    // NPC Permadeath System (v0.42.0, rates halved in v0.43.2)
    public const float PermadeathChanceDungeonSolo = 0.04f;     // 4% for NPC dying alone in dungeon (was 8%)
    public const float PermadeathChanceDungeonTeam = 0.02f;     // 2% for NPC dying with team (was 5%)
    public const float PermadeathChanceNPCvsNPC = 0.02f;        // 2% for NPC-vs-NPC combat (was 4%)
    public const float PermadeathChancePlayerKill = 0.08f;      // 8% for player killing NPC (was 12%)
    public const float PermadeathChanceTeamWar = 0.02f;         // 2% for team war death (was 4%)
    public const int PermadeathPopulationFloor = 45;            // Skip permadeath if alive NPCs < this (was 40)
    public const int PermadeathRaceFloor = 3;                  // Skip permadeath if alive NPCs of same race <= this
    public const float PermadeathLevelReduction = 0.015f;       // Per NPC level: chance *= (1 - level * this) (was 0.01)
    public const int MaxNPCPopulation = 200;                    // Hard cap on total NPC count (immigration + births blocked above this)

    // New Player Onboarding (v0.47.3)
    public const int MenuTier2Level = 3;                       // Level at which town services unlock in menu
    public const int MenuTier3Level = 5;                       // Level at which full menu unlocks
    public const long FirstKillGoldBonus = 500;                // Gold bonus for first ever monster kill
    public const int DeathPenaltyTier1MaxLevel = 3;            // Levels 1-3: gentle death penalties
    public const int DeathPenaltyTier2MaxLevel = 5;            // Levels 4-5: moderate death penalties
    public const float DeathXPLossTier1 = 0.05f;               // 5% XP loss at levels 1-3
    public const float DeathGoldLossTier1 = 0.15f;             // 15% gold loss at levels 1-3
    public const float DeathXPLossTier2 = 0.10f;               // 10% XP loss at levels 4-5
    public const float DeathGoldLossTier2 = 0.30f;             // 30% gold loss at levels 4-5

    // NG+ World Modifiers (v0.52.0) — cumulative difficulty/reward scaling per cycle
    public const double NGPlusCycle2MonsterBuff = 1.20;  // +20% monster stats
    public const double NGPlusCycle2GoldBuff = 1.50;     // +50% gold
    public const double NGPlusCycle3MonsterBuff = 1.30;  // +30% monster stats
    public const double NGPlusCycle4MonsterBuff = 1.50;  // +50% monster stats
    public const double NGPlusCycle4GoldBuff = 2.00;     // +100% gold

    /// <summary>
    /// Get the cumulative monster stat multiplier for the current NG+ cycle.
    /// Cycle 2: +20%, Cycle 3: +30% (stacks), Cycle 4+: +50% (stacks with all).
    /// </summary>
    public static double GetNGPlusMonsterMultiplier(int cycle)
    {
        if (cycle < 2) return 1.0;
        double mult = 1.0;
        if (cycle >= 2) mult *= NGPlusCycle2MonsterBuff;  // +20%
        if (cycle >= 3) mult *= NGPlusCycle3MonsterBuff;  // +30%
        if (cycle >= 4) mult *= NGPlusCycle4MonsterBuff;  // +50%
        return mult;
    }

    /// <summary>
    /// Get the cumulative gold reward multiplier for the current NG+ cycle.
    /// Cycle 2: +50%, Cycle 4+: +100% (stacks).
    /// </summary>
    public static double GetNGPlusGoldMultiplier(int cycle)
    {
        if (cycle < 2) return 1.0;
        double mult = 1.0;
        if (cycle >= 2) mult *= NGPlusCycle2GoldBuff;     // +50%
        if (cycle >= 4) mult *= NGPlusCycle4GoldBuff;      // +100%
        return mult;
    }

    // God Slayer Buff (v0.49.3) — temporary power boost after Old God encounter
    public const int GodSlayerBuffDuration = 20;         // Number of combats the buff lasts
    public const float GodSlayerDamageBonus = 0.20f;     // +20% damage while active
    public const float GodSlayerDefenseBonus = 0.10f;    // +10% defense while active

    // Early-floor difficulty ramp (v0.49.3 floor-1 step -> v0.65.3 graduated). Telemetry showed
    // new-player permadeaths clustering at character level 1-3 because floor 2 snapped back to full
    // strength after the softened floor 1. Floors 1-3 now ramp instead of cliff.
    public const float Floor1MonsterStatMultiplier = 0.5f;  // floor 1: 50% stats (unchanged)
    public const float Floor2MonsterStatMultiplier = 0.65f; // floor 2: 65% (was a 100% cliff)
    public const float Floor3MonsterStatMultiplier = 0.8f;  // floor 3: 80%
    // v1.1.13: the ramp runs on through floors 4-6, so full strength arrives at floor 7.
    public const float Floor4MonsterStatMultiplier = 0.85f;
    public const float Floor5MonsterStatMultiplier = 0.9f;
    public const float Floor6MonsterStatMultiplier = 0.95f;
    public const int EarlyFloorSofteningMaxFloor = 6;

    // v1.1.13: auto-combat drinks a healing potion at or below this share of max HP (a player preference)
    public const int AutoCombatHealPercentMin = 20;
    public const int AutoCombatHealPercentMax = 70;
    public const int AutoCombatHealPercentStep = 10;
    public const int AutoCombatHealPercentDefault = 50;

    /// <summary>v1.1.13: a saved or edited threshold, kept in range and on a step of 10.</summary>
    public static int ClampAutoCombatHealPercent(int percent)
    {
        int clamped = Math.Clamp(percent, AutoCombatHealPercentMin, AutoCombatHealPercentMax);
        return (int)Math.Round(clamped / (double)AutoCombatHealPercentStep) * AutoCombatHealPercentStep;
    }

    /// <summary>v1.1.15: a saved or edited Willow Draught count, kept in [0, MaxWillowDraughts].</summary>
    public static int ClampWillowDraughts(int count) => Math.Clamp(count, 0, MaxWillowDraughts);

    /// <summary>v1.1.13: the next threshold in the preferences cycle, wrapping from the top to the bottom.</summary>
    public static int NextAutoCombatHealPercent(int percent)
    {
        int next = ClampAutoCombatHealPercent(percent) + AutoCombatHealPercentStep;
        return next > AutoCombatHealPercentMax ? AutoCombatHealPercentMin : next;
    }

    /// <summary>v1.1.13: the early-floor stat factor, by floor; index 0 is unused.</summary>
    public static readonly float[] EarlyFloorMonsterStatMultipliers =
    {
        1.0f,
        Floor1MonsterStatMultiplier, Floor2MonsterStatMultiplier, Floor3MonsterStatMultiplier,
        Floor4MonsterStatMultiplier, Floor5MonsterStatMultiplier, Floor6MonsterStatMultiplier,
    };

    /// <summary>v1.1.13: the monster stat factor for a dungeon floor; 1.0 from floor 7 on.</summary>
    public static float GetEarlyFloorMonsterStatMultiplier(int floor) =>
        floor >= 1 && floor <= EarlyFloorSofteningMaxFloor ? EarlyFloorMonsterStatMultipliers[floor] : 1.0f;

    // Barbarian innate early sustain (v0.65.3). Barbarian had the most deaths of any class (avg
    // ~lvl 13) because its only self-heal, Bloodlust (heal-on-kill), is gated at level 36 -- so the
    // class is companion-dependent and has zero sustain through the entire window where it dies. A
    // small heal-on-kill below the Bloodlust unlock gives the class its own identity early; it fades
    // out at L36 so it never stacks with the real ability. Heal = base + level, capped, clamped to
    // missing HP. Only heals on an actual kill (can't save a losing fight).
    public const int BarbarianInnateBloodlustMaxLevel = 35;     // active only below the Bloodlust ability's level
    public const int BarbarianInnateBloodlustHealBase = 4;      // flat HP per kill
    public const int BarbarianInnateBloodlustHealPerLevel = 1;  // +1 HP per character level
    public const int BarbarianInnateBloodlustHealCap = 25;      // hard per-kill cap

    // Player specializations (v0.65.4). Extends the NPC-only spec system to players: choose one of
    // your class's two specs at the Level Master from level 25. Additive stat growth on FUTURE
    // level-ups (no retro) + the spec's combat passives. Swappable for a gold respec.
    public const int SpecializationUnlockLevel = 25;            // Maelketh floor -- "you survived the first god, choose who you are"
    public const long SpecializationRespecCost = 25000;         // gold to change spec after the first (free) pick

    // Straggler Encounters (v0.49.3) — occasional easy fights for power fantasy
    public const float StragglerEncounterChance = 0.15f; // 15% chance of weaker monster
    public const int StragglerMinFloor = 6;              // Only on floor 6+
    public const int StragglerLevelReductionMin = 5;     // Min levels below current floor
    public const int StragglerLevelReductionMax = 9;     // Max levels below (exclusive upper bound for Random.Next)

    // Blood Price / Murder Weight System (v0.42.0)
    public const float MurderWeightPerDeliberateMurder = 3.0f;  // Weight from deliberate murder
    public const float MurderWeightPerDarkMagicKill = 2.5f;     // Weight from dark magic assassination
    public const float MurderWeightPerShadowContract = 1.5f;    // Weight from Shadows assassination contract
    public const float ShadowContractBloodPriceSkipChance = 0.40f; // 40% chance a contract kill carries no blood price
    public const float MurderWeightLikedNPCBonus = 1.5f;        // Extra weight if NPC was well-liked
    public const float MurderWeightDecayPerRealDay = 0.1f;      // Decay per real day of play
    public const float MurderWeightConfessionReduction = 2.5f;  // Weight removed per church confession
    public const float MurderWeightAwakeningBlock = 3.0f;       // Ocean Philosophy blocked above this
    public const float MurderWeightEndingBlock = 3.0f;          // True/Dissolution endings blocked above this
    public const int MurderWeightShopMarkupThreshold = 5;       // Shop +20% markup at this weight
    public const float MurderWeightShopMarkupPercent = 0.20f;   // 20% markup
    public const int MurderWeightTeamRefuseThreshold = 4;       // NPCs refuse team at this weight

    // Escalating blood price tiers (v0.53.0)
    public const float MurderWeightTier2Threshold = 8.0f;       // Tier 2: notorious killer
    public const float MurderWeightTier2ShopMarkup = 0.50f;     // 50% shop markup
    public const float MurderWeightTier2CombatPenalty = 0.10f;  // -10% damage (guilt weighs on you)
    public const float MurderWeightTier3Threshold = 15.0f;      // Tier 3: mass murderer
    public const float MurderWeightTier3ShopMarkup = 1.00f;     // 100% shop markup (double prices)
    public const float MurderWeightTier3CombatPenalty = 0.20f;  // -20% damage
    public const float MurderWeightTier3HealPenalty = 0.50f;    // Healers charge 50% more
    public const float MurderWeightBountyHunterThreshold = 10.0f; // Bounty hunters start appearing
    public const int MurderWeightBountyHunterChance = 15;       // 15% chance per dungeon room at tier 3+
    public const int CompanionLossPerMurder = 15;               // Companion loyalty loss per deliberate murder
    public const long BloodConfessionBaseCost = 500;            // Base gold cost for blood absolution
    public const long BloodConfessionCostPerWeight = 200;       // Extra gold per weight point
    // v0.60.0, issue #89: regular church confession used to be free and unlimited.
    // Penance gold cost scales with the player's darkness so the price tracks the
    // benefit. 50 darkness => 350g, 200 darkness => 1100g, 1000 darkness (cap) => 5100g.
    public const long ConfessionBaseCost = 100;                 // Base gold cost (penance) for church confession
    public const long ConfessionCostPerDarkness = 5;            // Extra gold per darkness point cleansed

    // v0.60.0 alignment-cheese pass: per-action caps so a single huge donation
    // cannot max out alignment. Aura report: "Donate 100k gold to an evil god,
    // probably less, and I have max darkness. Pay the king 200k, then church 50k,
    // and I have max chivalry." Castle treasury donation was already capped at 50
    // per action (CastleLocation.cs:7090); the temple gold sacrifice and church
    // donation/blessing paths missed the same cap and let goldAmount/N translate
    // 1:1 into alignment up to the 1000-point AlignmentCap. New caps make
    // alignment progression a sustained-behavior lever instead of a one-shot
    // payment, while preserving the existing ratios for small donations (cap
    // only kicks in when the raw computed value would exceed it).
    public const int MaxChivalryGainPerChurchAction = 25;       // Cap on chivalry per church donation/blessing
    public const int MaxAlignmentGainPerTempleSacrifice = 50;   // Cap on chivalry/darkness per temple gold sacrifice

    // Group Dungeon System (v0.45.0)
    public const int GroupMaxSize = 5;                          // Max players in a group (leader + 4)
    public const int GroupMinLevel = 5;                         // Minimum level to form/join a group
    public const int GroupInviteTimeoutSeconds = 60;            // Seconds before a group invite expires
    public const int GroupCombatInputTimeoutSeconds = 30;       // Seconds before auto-attack in group combat
    // Group XP penalty tiers: gap = highestLevelInGroup - thisPlayer.Level
    public static readonly (int MaxGap, float Multiplier)[] GroupXPPenaltyTiers = new[]
    {
        (5,  1.00f),   // 0-5 level gap: 100% XP
        (10, 0.75f),   // 6-10 level gap: 75% XP
        (15, 0.50f),   // 11-15 level gap: 50% XP
        (20, 0.25f),   // 16-20 level gap: 25% XP
        (30, 0.15f),   // 21-30 level gap: 15% XP
    };
    public const float GroupXPPenaltyMinimum = 0.10f;           // 31+ level gap: 10% XP (floor)

    // 1.2.5: online mail from the "System" sender older than this is deleted at startup and at the world-sim
    // daily reset; mail between players is never deleted by it
    public const int SystemMailKeepDays = 30;

    // ============================================================
    // World Boss System (v0.48.2; redone in v1.1.4, DOCS/WORLD_BOSS_PLAN.md)
    // ============================================================
    // Every value marked "starting" is a starting setting to be tuned from the world_boss_* log.
    public const int WorldBossSpawnHourEastern = 20;            // 8 PM ET daily, whether or not anyone is online (council decision 1)
    public const int WorldBossWindowHours = 3;                  // starting (council decision 2)
    public const int WorldBossActiveDays = 7;                   // the cohort whose median level picks the boss
    public const int WorldBossPickLevelSlack = 10;              // exclude bosses whose base level exceeds the median by more
    public const int WorldBossKillBudgetPlayers = 3;            // MaxHP = this x PerPlayerBudget(bossLevel)
    public const double WorldBossAbilityFactor = 1.8;           // reference fighter's ability multiplier
    public const int WorldBossRoundsPerWindow = 75;             // starting
    public const double WorldBossPerRoundCapPercent = 0.006;    // of MaxHP, on applied damage (starting)
    public const double WorldBossUnavoidableCapPercent = 0.30;  // of the player's max HP (starting)
    public const int WorldBossRallyIdleMinutes = 10;            // starting
    public const double WorldBossRallyRegenPerTick = 0.005;     // of MaxHP per 30 s tick while idle (starting)
    public const double WorldBossNightRegenFraction = 0.20;     // starting
    public const int WorldBossMaxNights = 3;                    // starting
    public const int WorldBossRetreatCooldownSeconds = 120;     // after a retreat or the 50-round rest (starting)
    public const int WorldBossFallCooldownSeconds = 300;        // after a fall (starting)
    public const int WorldBossEngagedMinutes = 2;               // a hit inside this window means engaged
    public const double WorldBossQualifyScore = 0.10;           // starting
    public const double WorldBossXPPerHourFactor = 450;         // 15 x L^1.5 per monster x ~30 fights an hour (derived)
    public const double WorldBossGoldFactor = 150;              // starting
    public const double WorldBossXPCapOfNextLevel = 0.5;        // starting
    public const double WorldBossTogetherBonusPerAlly = 0.10;   // starting
    public const double WorldBossTogetherBonusCap = 1.5;        // starting
    public const int WorldBossFameQualified = 15;
    public const int WorldBossFameMvpExtra = 10;
    public const double WorldBossWithdrawalPayFraction = 0.25;  // of the night's share (starting)
    public const int WorldBossMvpLegendaryMinHumans = 3;        // starting
    public const int WorldBossNoticeHoursBefore = 1;
    // v1.1.5 (milestone B): telegraphs, interrupts, stagger, focus (DOCS/WORLD_BOSS_PLAN.md ruling 2)
    public const int WorldBossTelegraphLandSeconds = 60;        // issue plus two ticks (starting)
    public const int WorldBossTelegraphGapSeconds = 30;         // one tick after a resolution before the next issue (starting)
    public const int WorldBossStaggerSeconds = 60;              // a broken channel opens the boss for two ticks (starting)
    public const int WorldBossInterruptsMax = 2;                // needed = min(this, engaged)
    public const double WorldBossTelegraphAnsweredPercent = 0.10;   // of the player's max HP (starting)
    public const double WorldBossTelegraphUnansweredPercent = 0.30; // of the player's max HP (starting)
    public const int WorldBossFocusWindowSeconds = 60;          // the tick re-picks focus every two ticks (starting)
    public const int WorldBossChallengeHoldSeconds = 60;        // starting
    public const double WorldBossFocusMultiplier = 1.5;         // basic attacks on the focused player (starting)
    public const double WorldBossOffFocusMultiplier = 0.5;      // basic attacks on everyone else (starting)
    public const int WorldBossRosterLines = 5;                  // names shown on "Fighting now" before "and N more"

    // Knighthood bonuses
    public const float KnightDamageBonus = 0.05f;              // +5% damage for knighted players
    public const float KnightDefenseBonus = 0.05f;             // +5% defense for knighted players
    // v0.60.11 Grand Champion (full Gauntlet clear at Lv 80+) permanent passive. Stacks
    // with the knighthood bonus -- a knighted Grand Champion gets +8% damage / +8% defense.
    public const float GrandChampionDamageBonus = 0.03f;       // +3% damage for Lv 80+ Gauntlet completers
    public const float GrandChampionDefenseBonus = 0.03f;      // +3% defense for Lv 80+ Gauntlet completers
    public const int KnightFameDecayResistance = 2;            // Fame loss reduced by this amount for knights
    public const int WorldBossMinLevel = 10;                    // Min player level to participate
    public const int WorldBossMaxRoundsPerSession = 50;         // the rest point: summary, autosave, re-entry after the cooldown
    public const float WorldBossPhase2Threshold = 0.65f;        // Phase 2 at 65% HP
    public const float WorldBossPhase3Threshold = 0.30f;        // Phase 3 at 30% HP

    // Faction System (v0.40.2)
    public const string FactionInitiatorCrown = "The Crown";
    public const string FactionInitiatorShadows = "The Shadows";
    public const string FactionInitiatorFaith = "The Faith";
    public const float BlackMarketRankDiscount = 0.05f;     // 5% price discount per rank at Black Market
    public const float DivineFavorBaseChance = 0.05f;        // 5% divine favor at rank 0
    public const float DivineFavorMaxChance = 0.25f;         // 25% divine favor at rank 8
    public const float GuardInterventionBaseChance = 0.20f;  // 20% base guard intervention for Crown
    public const float GuardInterventionPerRank = 0.05f;     // +5% guard intervention per Crown rank
    public const float PoisonCoatingDamageBonus = 0.20f;     // +20% damage from Serpent Venom / legacy coating
    public const float DeathbaneDamageBonus = 0.30f;         // +30% damage from Deathbane poison
    public const int MaxPoisonVials = 10;                    // Max poison vials in inventory
    public const int InnerSanctumCost = 500;                 // Gold cost for Inner Sanctum meditation
    public const int InformantCost = 100;                    // Gold cost for Shadows informant
    public const float CrownTaxExemptionRate = 0.20f;        // 20% gold loss reduction on death for Crown

    // Shop Item Generation (v0.49.0, updated v0.52.5)
    public const float ShopPowerMultiplier = 0.85f;      // Shop items are 15% weaker than Common dungeon loot
    public const float ShopPriceMultiplier = 300f;        // Base price = level^1.5 * 300

    // Loot Progression (v0.52.5)
    public const double LootBaseDropChance = 0.20;        // 20% base drop chance (was 12%)
    public const double LootLevelDropScale = 0.005;       // +0.5% per monster level
    public const double LootMaxDropChance = 0.50;         // 50% cap (was 45%)
    public const double LootPartyBonusPerMember = 0.05;   // +5% drop chance per party member
    public const double LootTeammateTargetChance = 0.30;  // 30% chance to generate loot for a teammate's class

    // Dark Alley Overhaul (v0.41.0)
    // Shop Caps
    public const int MaxSteroidShopPurchases = 3;                // Lifetime steroid purchases cap
    public const int MaxAlchemistINTBoosts = 3;                  // Lifetime alchemist INT boosts cap

    // Gambling Den
    public const int DarkAlleyGamblingMaxRounds = 10;            // Max gambling rounds per day
    public const int DarkAlleyGamblingMinBet = 10;               // Minimum bet
    public const float DarkAlleyGamblingMaxBetPercent = 0.10f;   // Max bet = 10% of gold on hand
    public const float DarkAlleyBaseWinRate = 0.45f;             // ~45% base win rate (house edge)

    // Pickpocket
    public const float PickpocketBaseChance = 0.40f;             // 40% base success
    public const float PickpocketDexScaling = 0.005f;            // +0.5% per DEX point
    public const float PickpocketMaxChance = 0.75f;              // 75% success cap
    public const float PickpocketAssassinBonus = 0.15f;          // Assassin class +15%
    public const float PickpocketCriticalFailThreshold = 0.10f;  // Roll < 10% = critical fail (prison)
    public const float PickpocketGoldStealMin = 0.05f;           // Steal 5-15% of NPC gold
    public const float PickpocketGoldStealMax = 0.15f;

    // Underground Arena (The Pit)
    public const int DarkAlleyPitFightsPerDay = 3;               // Max pit fights per day
    public const float PitFightGoldMultiplier = 2.0f;            // Monster fight: 2x gold reward
    public const float PitFightNPCGoldStake = 0.20f;             // NPC fight: winner takes 20% of loser's gold

    // Loan Shark
    public const int LoanSharkMaxMultiplier = 500;               // Max loan = level * 500
    public const float LoanSharkDailyInterest = 0.20f;           // 20% daily interest
    public const int LoanSharkMaxDays = 5;                       // Days before enforcers
    public const int LoanEnforcerLevelBonus = 5;                 // Enforcer is player level + 5
    public const float LoanEnforcerHPPenalty = 0.25f;            // 25% max HP damage on loss
    public const int LoanEnforcerExtensionDays = 3;              // Days added after enforcer loss

    // Safe House
    public const int DarkAlleySafeHouseCost = 50;                // Rest cost
    public const float SafeHouseHealPercent = 0.50f;             // Restores 50% HP
    public const float SafeHouseRobberyChance = 0.10f;           // 10% robbery chance
    public const int SafeHouseMinDarkness = 50;                  // Min Darkness to use

    // Fence
    public const int FenceBaseSellPercent = 70;                  // 70% value (vs 50% at normal shops)
    public const int FenceShadowsBonusPercent = 10;              // Shadows members: 80% total

    // Shady Encounters
    public const float DarkAlleyEntryEncounterChance = 0.15f;    // 15% chance on entry
    public const int DarkAlleyMuggerDemand = 50;                 // Mugger demands 50g

    // Drug System Enhancements
    public const float DrugOverdoseChance = 0.30f;               // 30% overdose when stacking
    public const float DrugOverdoseHPLoss = 0.25f;               // 25% max HP loss on overdose
    public const float DrugOverdoseAddictionMultiplier = 2.0f;   // Double addiction on overdose
    public const int RehabBaseCost = 2000;                       // Rehab base cost at Healer
    public const int RehabPerAddictionCost = 50;                 // Additional cost per addiction point

    // Offline Player Vulnerability System (v0.40.2)
    public const int DormitorySleepCost = 10;                    // 10g to sleep in dormitory
    public const float InnRoomCostPerLevel = 75f;                // Inn room = 75 * level gold
    public const float SleeperGoldTheftPercent = 0.50f;          // Steal 50% of gold on hand
    public const float SleeperAttackChancePerTick = 0.02f;       // 2% chance per world sim tick (~30s) for dormitory
    public const float InnSleeperAttackChancePerTick = 0.005f;   // 0.5% chance per tick for inn sleepers (rare)
    public const int MinNPCLevelForSleeperAttack = 5;            // NPC must be level 5+ to attack sleepers
    public const float InnDefenseBoost = 0.50f;                  // 50% ATK/DEF boost when woken at Inn
    public const int SleeperXPLossPercent = 10;                  // 10% XP loss on death while sleeping
    public const int MaxSleepGuards = 5;                         // Max guards per sleep session
    public const float GuardCostMultiplierPerExtra = 0.50f;      // Each additional guard costs +50% more
    public const int GuardRookieBaseCost = 100;                  // Rookie NPC guard base cost
    public const int GuardVeteranBaseCost = 300;                 // Veteran NPC guard base cost
    public const int GuardEliteBaseCost = 600;                   // Elite NPC guard base cost
    public const int GuardHoundBaseCost = 150;                   // Guard hound base cost
    public const int GuardTrollBaseCost = 500;                   // Guard troll base cost
    public const int GuardDrakeBaseCost = 1000;                  // Guard drake base cost

    // Economy Tuning (v0.30.9)
    public const int NpcRecruitmentCostPerLevel = 2000;       // Gold cost per NPC level to recruit (was hardcoded 500)
    public const int NpcDailyWagePerLevel = 100;              // Daily gold wage per NPC level for team members
    // v1.2.8: the per-level part of the hire price and the wage are the LOWER of the linear term above and
    // a square term (level * level * factor). The two meet at level 25, so nothing changes from level 25 up.
    public const int NpcRecruitmentCostPerLevelSquared = 80;  // Hire price: level * level * 80 (equals level * 2000 at level 25)
    public const int NpcDailyWagePerLevelSquared = 4;         // Daily wage: level * level * 4 (equals level * 100 at level 25)
    // v1.2.8: an NPC above the recruiter's level costs 5% more per level above, up to x1.5 (10 or more above).
    public const int RecruitAboveLevelPercentPerLevel = 5;    // The 5% step, in percent of the base price
    public const int RecruitAboveLevelMaxPercent = 150;       // The x1.5 cap, in percent of the base price
    public const int MaxUnpaidWageDays = 3;                   // NPC leaves team after this many days of unpaid wages

    // v0.57.11: Relationship-based recruitment price multipliers.
    // Applied on top of the level+stat base price. Bands are keyed on
    // RelationshipSystem.GetRelationshipStatus numeric thresholds (lower = better).
    // Lovers / spouses / FWB / exes are filtered out entirely via RomanceTracker
    // before this table is consulted; it only covers non-romantic social standing.
    public const double RecruitPriceFriendship  = 0.75;  // ≤ RelationFriendship (40)
    public const double RecruitPriceTrust       = 0.85;  // ≤ RelationTrust (50)
    public const double RecruitPriceRespect     = 0.95;  // ≤ RelationRespect (60)
    public const double RecruitPriceNormal      = 1.00;  // = RelationNormal (70), baseline
    public const double RecruitPriceSuspicious  = 1.15;  // ≤ RelationSuspicious (80)
    public const double RecruitPriceAnger       = 1.40;  // ≤ RelationAnger (90)
    // Enemy (100) and Hate (110) refuse to join at any price.

    // v0.57.11: Creator's Eye artifact crit chance — flat bonus (was 1.5×
    // pre-clamp multiplier). Player feedback: the old multiplier pinned every
    // build at the 50% cap the moment they got the artifact, making further
    // DEX / crit investment pointless. A flat bonus lets the artifact remain
    // strong without trivializing the rest of the crit subsystem.
    // Doubled during the Manwe fight while the Void Key is held.
    public const int CreatorsEyeCritBonus = 10;

    // Stat Training (v0.30.9)
    public const int StatTrainingBaseCostPerLevel = 500;      // Base gold cost = playerLevel * this value
    public const int MaxStatTrainingsPerStat = 5;             // Max times each stat can be trained for gold

    // Training Respec (v0.43.3)
    public const int RespecBaseGoldCost = 4000;               // Base gold cost to reset skill proficiency

    // NPC/Companion proficiency caps
    public const int NPCProficiencyCap = 5;                    // Expert — NPCs can't exceed this
    public const int CompanionProficiencyCap = 6;              // Superb — companions can reach one tier higher than NPCs
    public const double NPCGymProficiencyChance = 0.30;        // 30% chance to also train a skill proficiency at the Gym
    public const int RespecGoldPerLevel = 1000;               // Additional gold cost per player level

    // Home Overhaul (v0.44.0)
    // Living Quarters: recovery % and uses/day per level
    public static readonly float[] HomeRecoveryPercent = { 0.25f, 0.40f, 0.55f, 0.70f, 0.85f, 1.00f };

    /// <summary>
    /// How much a Home rest actually restores: a share of the MAXIMUM bar,
    /// capped by whatever is actually missing so the reported figure is the
    /// real gain rather than a theoretical one.
    ///
    /// v1.0.2 (player report). This used to multiply the SHORTFALL, which made
    /// every tier below the top asymptotic -- each rest closed a fraction of
    /// the remaining gap, so a wounded player could never reach full no matter
    /// how many rests they spent, and an identical rest healed wildly
    /// different amounts depending on how hurt they happened to be. Tier 5
    /// (100%) behaved correctly by coincidence, which hid it.
    /// </summary>
    public static long GetRestRecoveryAmount(long max, long current, float percentOfMax)
    {
        if (max <= 0 || percentOfMax <= 0f) return 0;
        long missing = max - current;
        if (missing <= 0) return 0;
        long fromMax = (long)(max * percentOfMax);
        return Math.Min(fromMax, missing);
    }
    public static readonly int[] HomeRestsPerDay = { 1, 2, 2, 3, 4, 5 };
    // Bed: fertility modifier per level (negative = penalty)
    public static readonly float[] BedFertilityModifier = { -0.50f, 0f, 0.10f, 0.20f, 0.35f, 0.50f };

    // Hard cap on living biological children per player. Pregnancy rolls in
    // IntimacySystem.CheckForPregnancy short-circuit when the player already
    // has this many non-deleted entries in FamilySystem. Children who grow up
    // to NPCs (Deleted=true after ConvertChildToNPC) and dead children stop
    // counting, so the slot reopens naturally over time. Diminishing-returns
    // on ChildBonuses already caps useful gameplay value at 5; this just stops
    // players from spamming pregnancies past that point.
    public const int MaxPlayerChildren = 5;

    // Daily cap on intimate scene encounters. Mirrors the LoveStreetVisitsToday
    // / MurdersToday / TeamWarsToday daily-counter pattern. Resets at midnight.
    // LoveStreet has its own separate 2/day counter so the two don't interact.
    // Intended as anti-spam: a player observed creating 14 newborn children in
    // about an hour by chaining bedroom encounters with their spouse to dodge
    // the pregnancy probability curve. With this cap a player can have at most
    // 3 intimate scenes per day, and combined with the 5-children cap the
    // long-running spam vector is closed.
    public const int MaxIntimateEncountersPerDay = 3;

    // v0.63.0 slice 4 (audit M10): hard cap on concurrent lovers. Unbounded
    // before this, flirt-confess loops could pad CurrentLovers indefinitely,
    // producing Home/Family display bloat and the same save-bloat surface
    // the v0.57.18 audit flagged for other unbounded romance collections.
    // Spouses don't count toward this cap; this is concurrent NON-MARRIED
    // romantic partners only.
    public const int MaxConcurrentLovers = 5;

    // Chest: capacity per level (0 = no chest)
    public static readonly int[] ChestCapacity = { 0, 10, 25, 50, 75, 100 };
    // Hearth: damage/defense bonus % and combat duration per level
    public static readonly float[] HearthDamageBonus = { 0f, 0.03f, 0.05f, 0.07f, 0.10f, 0.12f };
    public static readonly int[] HearthCombatDuration = { 0, 3, 5, 8, 12, 15 };
    // Herb Garden: herbs per day per level
    public static readonly int[] HerbsPerDay = { 0, 1, 2, 3, 4, 5 };
    // Herb types (unlocked by garden level): 1=Healing, 2=Ironbark, 3=Firebloom, 4=Swiftthistle, 5=Starbloom
    public const float HerbHealPercent = 0.25f;               // Healing Herb: heals 25% of max HP
    public const float HerbDefenseBonus = 0.15f;              // Ironbark Root: +15% defense
    public const float HerbDamageBonus = 0.15f;               // Firebloom Petal: +15% damage
    public const int HerbExtraAttackCount = 1;                // Swiftthistle: +1 extra attack/round
    public const int HerbSwiftDuration = 3;                   // Swiftthistle: lasts 3 combats
    public const int HerbBuffDuration = 5;                    // Ironbark/Firebloom/Starbloom: lasts 5 combats
    public const float HerbManaRestorePercent = 0.30f;        // Starbloom: restores 30% max mana
    public const float HerbSpellBonus = 0.20f;                // Starbloom: +20% spell damage
    public static readonly int[] HerbMaxCarry = { 0, 10, 5, 5, 3, 3 }; // Max carry per herb type (indexed by HerbType)
    // Alchemist Potion Mastery
    public const float AlchemistPotionMasteryBonus = 0.50f;  // Alchemist: +50% healing from potions and herbs

    // Healer specialization heal bonus (v0.56.0) — applies to ability + spell heals cast by NPC healers
    public const float HealerSpecHealBonus = 0.20f;   // +20% healing output for Holy/Restoration/Mystic/Minstrel/Apothecary/Spiritwalker specs

    // v0.56.1 Difficulty Tuning
    public const float OldGodDivineScalingHPPerArtifact = 0.10f;      // +10% HP per collected artifact (cap +40% after 4 artifacts)
    public const float OldGodDivineScalingDamagePerArtifact = 0.05f;   // +5% damage per collected artifact (cap +20% after 4 artifacts)
    public const float OldGodSoloDamageBonus = 0.15f;                  // Solo Old God fight: god does +15% damage
    public const float OldGodSoloPlayerDamageReduction = 0.20f;         // Solo Old God fight: player takes -20% damage

    /// <summary>
    /// 1.3.5 (B1): the step k of the party HP scale of an Old God fight (OldGodBossSystem.PartyHpScale). The
    /// god's fight HP is times 1.0 alone, 1 - 3k with 2 fighters, 1 - 2k with 3, 1 - k with 4 and 1.0 with 5
    /// or more, the living fighters counted once when the fight is built. Measured pick 0.25 (B1-REPORT).
    /// </summary>
    public const double MaelkethPartyHpScaleK = 0.25;

    /// <summary>1.3.5 (B1): the one god the party HP scale applies to; every other god is unchanged.</summary>
    public const OldGodType MaelkethPartyHpScaleGod = OldGodType.Maelketh;
    public const float BossFirstRoundsDamageCapPercent = 0.15f;        // First 3 rounds of boss fight: cap hit at 15% MaxHP
    public const int BossFirstRoundsDamageCapRounds = 3;

    // v0.65.3: dungeon examinable-feature ("[X] Examine") density was cut ~2/3 in
    // DungeonGenerator.GenerateRoomFeatures (player feedback: examining a feature on nearly every
    // room was "X, 1, X, 1" busywork). This multiplier bumps each feature's gold/xp/heal reward so
    // the rarer features feel worth the press. Applied to Discovery gold/xp and the legacy
    // FeatureInteractionSystem.CalculateScaledReward; NOT to permanent stat/potion/alignment grants.
    public const double DungeonFeatureRewardMultiplier = 2.0;

    // v0.57.15: minimum incoming damage as fraction of player MaxHP. Prevents
    // extreme ArmPow stacking from reducing every monster hit to 1 dmg even when
    // 5%-of-monster-attack floor is in place. 0.25% means a 6,686 HP tank takes
    // ~17 minimum dmg/hit instead of 2-3; a 100 HP newbie takes 1 (unchanged).
    public const double MinIncomingDamageMaxHpPercent = 0.0025;
    public const float OldGodTeammateDamageCapPercent = 0.75f;         // Old God fights: cap any single hit on a companion/NPC teammate at 75% MaxHP (prevents crits + AoE + channel damage from one-shotting party members)
    // Magician Arcane Mastery
    public const float MagicianArcaneSpellBonus = 1.15f;     // Magician: +15% spell damage (Arcane Mastery passive)
    // Cleric Divine Grace
    public const float ClericDivineGraceBonus = 0.25f;       // Cleric: +25% healing from abilities and spells
    // Tidesworn Ocean's Blessing
    public const float TideswornOceansBlessingBonus = 0.25f;  // Tidesworn: +25% healing from abilities
    public const float TideswornOceansResiliencePercent = 0.03f;       // Tidesworn: Regen 3% max HP/round (baseline)
    public const float TideswornOceansResilienceBelowHalfBonus = 0.02f;  // Tidesworn: additional 2% max HP/round when below 50% HP (5% total)
    // Wavecaller Harmonic Resonance
    public const float WavecallerHarmonicResonanceBonus = 0.25f; // Wavecaller: +25% healing from abilities
    public const float WavecallerReflectionPercent = 0.15f;      // Wavecaller: 15% damage reflection when Reflecting
    public const float WavecallerOceansVoiceCritBonus = 0.20f;   // Wavecaller: +20% crit chance from Ocean's Voice

    // Calm Waters debuff shield (Wavecaller ability)
    public const int CalmWatersShieldDuration = 5;              // Rounds the debuff shield lasts
    public const float CalmWatersResistChance = 0.50f;          // 50% chance to resist each incoming debuff
    // Cyclebreaker Passives
    public const float CyclebreakerDebuffResistChance = 0.25f;  // Cyclebreaker: 25% chance to resist incoming debuffs
    public const float CyclebreakerCycleXPBonus = 0.05f;        // Cyclebreaker: +5% XP bonus per NG+ cycle (max +25%)
    public const float CyclebreakerCycleXPBonusCap = 0.25f;     // Cyclebreaker: Maximum XP bonus from Cycle Memory
    // v0.61.6: Probability Manipulation now also grants a passive per-incoming-attack
    // evade. Player report (Lv.50 Cyclebreaker): single-target dodge only avoids ONE
    // attacker per round, so the class that's fine 1v1 gets shredded by groups before
    // it can ramp its buffs. This evade rolls against EVERY incoming attack (not just
    // the first), giving the class real group survivability that scales with its
    // probability-bending identity.
    public const int CyclebreakerPassiveEvadePercent = 18;      // Cyclebreaker: 18% chance to evade each incoming attack
    // Abysswarden Passives
    public const float AbysswardenAbyssalSiphonPercent = 0.10f;   // Abysswarden: 10% passive lifesteal on all attacks
    public const float AbysswardenPrisonWardResist = 0.10f;       // Abysswarden: Enemies deal 10% less damage
    public const float AbysswardenCorruptionHealPercent = 0.15f;  // Abysswarden: Heal 15% max HP on killing poisoned enemy
    // Voidreaver Passives (rebalanced v0.53.4)
    public const float VoidreaverReflectionPercent = 0.15f;       // Voidreaver: 15% damage reflection (reduced from 25%)
    public const float VoidreaverVoidHungerPercent = 0.05f;       // Voidreaver: Heal 5% max HP on every kill (reduced from 10%)
    public const float VoidreaverPainThresholdBonus = 0.15f;      // Voidreaver: +15% ability damage when below 50% HP (reduced from 20%)
    public const float VoidreaverSoulEaterManaPercent = 0.10f;    // Voidreaver: Restore 10% max mana on killing blow (reduced from 15%)
    // Paladin Divine Resolve passive
    public const float PaladinDivineResolveDamageBonus = 0.10f;  // Paladin: +10% damage vs undead/demons
    public const float PaladinDivineResolveStatusResist = 0.15f; // Paladin: 15% chance to resist negative status effects
    // Bard Bardic Inspiration passive
    public const int BardInspirationChance = 15;             // Bard: 15% chance per ability use to inspire a teammate
    public const int BardInspirationAttackBonus = 20;        // +20 ATK buff to inspired teammate
    public const int BardInspirationDuration = 2;            // Inspiration lasts 2 rounds
    // Assassin Lethal Precision passive
    public const float AssassinLethalPrecisionCritBonus = 0.25f;  // Assassin: +25% crit damage when wielding dagger
    public const float AssassinLethalPrecisionPoisonBonus = 0.10f; // Assassin: +10% damage vs poisoned targets
    // Mystic Shaman constants
    public const int ShamanTotemBaseDuration = 4;          // Base totem duration in rounds
    public const float ShamanEnchantBaseDamage = 0.20f;    // Base 20% bonus elemental damage from weapon enchants
    public const int ShamanEnchantDuration = 5;            // Weapon enchant lasts 5 rounds
    public const float ShamanTotemHealPercent = 0.10f;     // Healing totem: 10% MaxHP per round (solo)
    // v0.57.13: Healing Totem in a group party heals each ally at 5% MaxHP/round instead of the solo 10%.
    // Was uncapped 10% per ally, which at 4-member party meant 40% total group healing/round and trivialized
    // group PvE content. Solo Shaman keeps the full 10% rate — no nerf to lone-wolf play.
    public const float ShamanTotemHealPercentGroup = 0.05f;
    public const float ShamanSpiritLinkPercent = 0.15f;    // Spirit Link redistributes 15% HP
    // v0.57.13: was 0.03 per INT — at INT 500 that's +1500% rider, at INT 1000 it's +2920%, no cap.
    // Reduced to 1% per INT to match Sage's WIS scaling tier. Combined with the hard cap below (`ShamanEnchantPowerCap`),
    // a dedicated INT Shaman still reaches the ceiling; casual INT builds scale more smoothly up to cap.
    public const float ShamanElementalMastery = 0.01f;
    // v0.57.13: hard cap on ShamanEnchantPower (was uncapped). 250 = max 2.5× weapon-power rider per hit.
    // Parallel to Magician's spell-damage 8× hard ceiling at StatEffectsSystem.cs:190. Prevents endgame
    // INT investment from turning basic attacks into 30× weapon riders.
    public const int ShamanEnchantPowerCap = 250;
    // v0.57.13: Windfury proc chance bumped 30% → 40% to compensate for the Tier A nerfs above
    // (enchant cap + mastery rate reduction) without reverting them.
    public const int ShamanWindfuryProcChance = 40;

    /// <summary>
    /// v0.57.13: single source of truth for Shaman weapon-enchant power. Previously the formula
    /// was inlined at 8 different set sites and an equal number of display sites, making it easy
    /// to miss one when rebalancing (the v0.57.13 `actualDamage`→`weaponPower` fix only touched
    /// the read sites). Now the cap + formula live here.
    /// Formula: 20% base + (INT × mastery_rate), hard-capped at `ShamanEnchantPowerCap`.
    /// </summary>
    public static int GetShamanEnchantPower(long intelligence)
    {
        int raw = (int)(ShamanEnchantBaseDamage * 100 + intelligence * ShamanElementalMastery * 100);
        return Math.Min(ShamanEnchantPowerCap, raw);
    }
    // Jester Trickster's Luck
    public const int JesterTrickstersLuckChance = 20;        // Jester: 20% chance per attack to proc random bonus

    // Charming Performance (Jester/Bard, Lv26). v1.0.2 rebalance.
    // Was 40% to apply x 50% to skip, resolved once = a 20% chance to skip a
    // single attack, for 35 stamina and a 4-round cooldown with no damage. That
    // is strictly worse than Pratfall, which unlocks 8 levels EARLIER for half
    // the stamina and half the cooldown and also deals damage. Now the charm
    // actually lasts its stated duration, so one cast is worth roughly one
    // skipped enemy attack (0.70 x 3 rounds x 0.50).
    public const int CharmApplyChance = 70;                  // chance the charm lands at all
    public const int CharmSkipAttackChance = 50;             // per-round chance a charmed foe skips
    public const int CharmDurationRounds = 3;                // rounds the charm persists
    public const float JesterLuckBonusDamage = 0.50f;        // +50% bonus damage on lucky proc
    public const int JesterLuckStaminaRefund = 15;           // Stamina refunded on lucky proc
    // Song buffs (Music Shop performances)
    public const int SongBuffDuration = 5;                    // Song buffs last 5 combats
    public const float SongWarMarchBonus = 0.15f;             // War March: +15% attack damage
    public const float SongIronLullabyBonus = 0.15f;          // Lullaby of Iron: +15% defense
    public const float SongFortuneBonus = 0.25f;              // Fortune's Tune: +25% gold from kills
    public const float SongBattleHymnBonus = 0.10f;           // Battle Hymn: +10% attack AND +10% defense
    // Fatigue system (v0.49.1) — single-player only
    public const int FatigueFreshThreshold = 25;              // 0-24 = Fresh (Well-Rested)
    public const int FatigueTiredThreshold = 50;              // 50-74 = Tired
    public const int FatigueExhaustedThreshold = 75;          // 75-100 = Exhausted
    public const int FatigueCostCombat = 3;                   // Per combat encounter (win/flee)
    public const int FatigueCostCombatLoss = 5;               // Per combat loss/death
    public const int FatigueCostDungeonRoom = 1;              // Per dungeon room explored
    public const int FatigueCostTravel = 1;                   // Per location travel
    public const int FatigueReductionHomeRest = 20;           // Home [E] Rest & Recover
    public const int FatigueReductionInnRest = 15;            // Inn [E] Rest at table
    public const int FatigueReductionDungeonRest = 10;        // Dungeon rest spot
    public const float FatigueTiredDamagePenalty = -0.05f;    // -5% damage when Tired
    public const float FatigueTiredDefensePenalty = -0.05f;   // -5% defense when Tired
    public const float FatigueExhaustedDamagePenalty = -0.10f; // -10% damage when Exhausted
    public const float FatigueExhaustedDefensePenalty = -0.10f; // -10% defense when Exhausted
    public const float FatigueExhaustedXPPenalty = -0.10f;    // -10% XP when Exhausted
    // Mental health (v1.1.15), both modes, see MentalSystem. Max is MaxMentalStability.
    public const int MentalStableThreshold = 75;              // 75-100 = Stable
    public const int MentalStrainedThreshold = 50;            // 50-74 = Strained
    public const int MentalShakenThreshold = 25;              // 25-49 = Shaken
    public const int MentalBreakingThreshold = 1;             // 1-24 = Breaking, 0 = Broken
    public const float MentalShakenCombatPenalty = 0.05f;     // Positive magnitude: 5% damage and defence lost when Shaken
    public const float MentalBreakingCombatPenalty = 0.10f;   // Positive magnitude: 10% lost when Breaking or Broken
    public const int MentalStrainPerPoint = 1000;             // Strain is per mille: every full 1000 costs 1 Mental
    // Strain multipliers, race x class, in percent (MentalSystem.GetStrainPct multiplies the two)
    public const int MentalStrainRacePctHardy = 80;           // Troll, Orc, Gnoll, Mutant
    public const int MentalStrainRacePctSensitive = 120;      // Elf, Hobbit
    public const int MentalStrainRacePctUneasy = 110;         // HalfElf, Gnome
    public const int MentalStrainClassPctDark = 85;           // Assassin, Abysswarden, Voidreaver
    public const int MentalStrainClassPctBarbarian = 90;      // Barbarian
    public const int MentalStrainClassPctDevout = 90;         // Cleric, Paladin, Tidesworn
    public const int MentalStrainClassPctPerformer = 110;     // Bard, Jester
    public const int MentalStrainClassPctSage = 85;           // Sage
    public const int MentalStrainCompanionCutPct = 10;        // Each story companion in the party cuts strain 10%
    public const int MentalStrainCompanionCutMaxPct = 20;     // Companion cut stops at 20%
    // Loss sources (piece 4): strain is per mille per floor, the rest are flat Mental points
    public const int MentalRoomStrainPerFloor = 4;            // New dungeon room: floor x 4 per mille
    public const int MentalFightStrainPerFloor = 12;          // Monster fight end in the dungeon: floor x 12 per mille
    public const int MentalFleeLoss = 2;                      // Fled a monster fight
    public const int MentalNearDeathLoss = 4;                 // Ended a monster fight at or below MentalNearDeathHpPct of max HP
    public const int MentalNearDeathHpPct = 15;
    public const int MentalBossLoss = 3;                      // Fought a floor boss or mini-boss
    public const int MentalOldGodLoss = 8;                    // Fought an Old God (replaces the boss loss, does not stack)
    public const int MentalDeathLoss = 12;                    // Died in a monster fight
    public const int MentalMemoryRecoveryGain = 1;            // Recovering a lost memory fragment (FeatureInteractionSystem)
    public const int MentalDailyReset = 10;                   // Daily gain applied by MentalSystem.ApplyDailyReset
    // Recovery sources (piece 5a). Dungeon rests ride the one-rest-per-floor limit; the town ones are once a day
    public const int MentalDungeonCampGain = 6;               // Dungeon camp ([R] in a cleared room)
    public const int MentalSafeHavenGain = 10;                // Safe Haven rest spot
    public const int MentalInnTableGain = 5;                  // Inn table rest, once a day (shares the day with the friend variant)
    public const int MentalInnFriendGain = 8;                 // Inn table rest with an NPC friend present
    public const int MentalInnSleepGain = 15;                 // Inn sleep (single-player) or rented room (online), no daily flag
    public const int MentalHomeRestGain = 8;                  // Home rest, once a day, alongside HomeRestsToday
    public const int MentalHomeSleepGain = 20;                // Home sleep, no daily flag
    public const int MentalSpouseGain = 8;                    // Quality time with a spouse, once a day
    public const int MentalTemplePrayerGain = 10;             // Temple daily prayer, once a day
    public const int MentalConfessionGain = 5;                // Church confession, once a day
    // Recovery sources (piece 5b), each once a day through MentalSystem.TryDailyGain
    public const int MentalFriendTalkGain = 5;                // Talking with an NPC friend (MentalSystem.IsFriend)
    public const int MentalWildernessGain = 6;                // First wilderness exploration of the day
    public const int MentalLearningGain = 4;                  // Learning: a new spell, a training session or Library reading, one shared day
    // Healer (piece 5b): talk therapy restores to MaxMentalStability; its cost per missing point is TherapyCostBase + TherapyCostPerLevel x Level
    public const int MentalTherapyCostBase = 10;
    public const int MentalTherapyCostPerLevel = 2;
    public const int MentalTherapyBrokenMinPoints = 10;       // Talk therapy for a Broken character bills at least this many points, even at full Mental
    public const int MentalWillowDraughtGain = 20;            // Willow Draught, drunk in the dungeon, stops at the cap
    public const int MentalWillowPotionMultiplier = 2;        // Willow Draught price: this many healing potions
    public const int MentalRehabGain = 15;                    // Healer rehab, after the addiction is cleared
    // Grief and witnessing (piece 6): losses through MentalSystem.Change, the Acceptance gain stops at the cap
    public const int MentalCompanionGriefLoss = 10;           // A story companion died (grief begins)
    public const int MentalNpcGriefLoss = 6;                  // An NPC teammate, spouse or lover died (NPC grief begins)
    public const int MentalGriefDepressionLoss = 8;           // A grief entered the Depression stage
    public const int MentalGriefAcceptanceGain = 10;          // A grief reached Acceptance
    public const int MentalWitnessLoss = 3;                   // Witnessed a town NPC death or a world disaster, once a day (WitnessLoss)
    // Drugs (piece 6): the high may pass the addiction cap (never MaxMentalStability) until the drug wears off
    public const int MentalDrugHighGain = 8;                  // High on use
    public const int MentalDrugHighStrongGain = 15;           // High for DarkEssence and DemonBlood
    public const int MentalDrugToleranceWindowDays = 3;       // DEFAULT: a use within this many days of the last one counts toward tolerance
    public const int MentalDrugHighStepPct = 25;              // DEFAULT: each counted use after the first shrinks the high by this percent
    public const int MentalDrugHighMinPct = 25;               // DEFAULT: the high never falls below this percent
    public const int MentalDrugCrashBaseHalves = 4;           // DEFAULT: the crash is boost x (4 + CrashStepHalves x (uses - 1)) / 2, rounded half up
    public const int MentalDrugCrashStepHalves = 1;           // DEFAULT: each counted use after the first adds half the boost to the crash
    public const int MentalOverdoseLoss = 8;                  // Overdose when stacking drugs
    public const int MentalWithdrawalLossPerSeverity = 3;     // Daily withdrawal loss per severity point (Addict / 25)
    // Band effects (piece 7): chances in percent, rolled per new dungeon room or at combat start
    public const int MentalStrainedUneasyPct = 3;             // DEFAULT: Strained, an uneasy room line (flavour only)
    public const int MentalShakenHallucinationPct = 4;        // Shaken, a harmless hallucination line per new room
    public const int MentalBreakingHallucinationPct = 8;      // Breaking, a harmless hallucination line per new room
    public const int MentalShakenFearPct = 10;                // Shaken, fear at combat start: the first action is lost
    public const int MentalBreakingFearPct = 20;              // Breaking, panic at combat start: the first action is lost
    public const float MentalFatigueCombatCap = 0.15f;        // Single-player: Mental plus Fatigue never cost more than 15% damage or defence
    public const int MentalHallucinationLineCount = 5;        // Loc pool mental.hallucination_1..5
    public const int MentalUneasyLineCount = 3;               // Loc pool mental.uneasy_1..3
    public const int MentalFearLineCount = 3;                 // Loc pool mental.fear_1..3
    // Collapse at Mental 0 (piece 7, user decisions 2026-09-27)
    public const int MentalCollapseDeathFloor = 26;           // A collapse on this dungeon floor or deeper is a real death
    public const int MentalCollapseRescueMental = 20;         // Carried to the Healer: Mental set to this
    public const int MentalCollapseGoldFeePct = 5;            // Carried to the Healer: this percent of gold on hand to the rescuers
    public const int MentalBrokenPenaltyPct = 25;             // Broken affliction: damage, defence and XP gained; replaces the band penalty, exempt from the Fatigue cap
    public const int MentalSchemaCurrent = 1;                // Current Mental save schema; below this, restore resets Mental to full and stamps this
    public const int MaxWillowDraughts = 3;                   // Healer Willow Draught: carryable cap
    // Temple gods piece 1 (1.2.0 design, decided 2026-09-28): Favor with the god a character worships
    public const int GodFavorMin = 0;
    public const int GodFavorMax = 100;
    public const int GodFavorTierDevoutMin = 25;              // Follower 0-24, Devout 25-49
    public const int GodFavorTierZealotMin = 50;              // Zealot 50-74
    public const int GodFavorTierChosenMin = 75;              // Chosen 75-100
    public const int GodFavorLegacyStart = 10;                // A save from before Favor: Favor with its current god on first load
    public const int GodNeglectGraceDays = 3;                 // Days without devotion before neglect starts
    public const int GodNeglectDailyLoss = 1;                 // Favor lost at each daily reset past the grace days
    public const int GodFavorSchemaCurrent = 1;               // Below this, the load gives Favor GodFavorLegacyStart with the current god
    // Temple gods piece 3: devotion at the Temple (each source capped per day, FavorSystem.GainCapped)
    public const int GodFavorPrayerGain = 3;                  // Daily prayer
    public const int GodFavorGoldPerLevel = 100;              // Gold sacrifice: +1 Favor per (Level x this) gold
    public const int GodFavorGoldDailyCap = 5;                // Gold sacrifice: at most this much Favor a day
    public const int GodFavorItemMin = 1;                     // Item sacrifice: Favor for any item worth offering
    public const int GodFavorItemMax = 4;                     // Item sacrifice: Favor for the most valuable item
    public const int GodFavorItemDailyCap = 4;                // Item sacrifice: at most this much Favor a day
    // Temple gods piece 3: deeds and taboos of the worshipped god's domain (GodDeedSystem)
    public const int GodFavorDeedDailyCap = 4;                // Deeds: at most this much Favor a day
    public const int GodDeedMinor = 1;                        // A common fitting deed (a kill, a heal, a theft)
    public const int GodDeedMajor = 2;                        // A rarer fitting deed (a bounty, a spell learned, a marriage)
    public const int GodTabooMinor = 3;                       // Drug use, fleeing, a theft against Law
    public const int GodTabooMajor = 5;                       // Prison, confession, raising undead, a week without casting, marriage for Chaos, murder for Law
    public const int GodTabooGrave = 10;                      // Murder for Love, desecration for Earth
    public const int GodTabooNoCastDays = 7;                  // Magic: daily resets without a spell cast before the taboo
    public const int GodDeedDesecration = 3;                  // Shadow, Death and Chaos: an altar desecrated (under the daily deed cap)
    // Temple gods piece 4: each desecration lowers that god's standing by this until the next weekly reset
    public const int GodDesecrationStandingPenalty = 5;
    public const int GodStandingWeekDays = 7;                 // The weekly reset: week = day / this (online the world day, DailySystemManager.WorldDayAt)
    // Temple gods piece 6: NPC townsfolk worship a god (NpcFaithSystem), saved as the NPC's WorshippedGod
    public const int GodNpcFollowerStanding = 5;              // Each living NPC follower adds this to its god's standing
    public const int NpcFaithAlignedWeight = 3;               // Pick weight of a canon god of the NPC's own alignment
    public const int NpcFaithNeutralWeight = 1;               // Pick weight of a god that neither shares nor opposes it
    public const int NpcFaithClassWeight = 3;                 // Added for the god of the NPC's class (never to an opposed god)
    public const int NpcFaithSharedRelationSteps = 1;         // First talk of the day with an NPC of the player's god: relation steps warmer
    public const int NpcFaithOpposedRelationSteps = 1;        // First talk of the day with an NPC whose god opposes the player's: steps cooler
    public const int GodWeeklyXpBonusPct = 5;                 // The week's strongest god (WeeklyGodSystem): its followers' XP gained
    public const int GodEchoDamagePct = 10;                   // Zealot and Chosen: damage against the Old God their god echoes (OldGodEchoSystem)
    // Temple gods piece 5: Miracles (MiracleSystem). A Chosen follower has one a day, from the god's domain.
    public const int MiracleBanishBossDamagePct = 10;         // Solarius: a boss, mini-boss or Old God is not banished; it takes this percent of its max HP
    public const int MiracleBindRounds = 2;                   // Judicar: rounds a foe is bound (the monster hold rules and boss limits apply)
    public const int MiracleConfuseRounds = 3;                // Discordia: rounds each foe is confused (Mass Confusion's boss limits apply)
    public const float MiracleCritMultiplier = 2.0f;          // Valorian: the guaranteed critical hit's damage multiplier (a natural 20's best)
    public const string MiracleBeastId = "dire_wolf";         // Sylvana: the beast called (BeastData), at the follower's level
    // Temple gods piece 4: leaving a god costs all Favor with it; its wrath follows by the Favor lost
    // (GodSwitchSystem). A canon god's wrath is a DivineWrath level: 1 for Favor lost below
    // GodFavorTierDevoutMin, 2 below GodFavorTierZealotMin, 3 from there. A player-god smites at
    // once: GodSmiteMinPercent of max HP plus the rest of the smite range scaled by Favor lost / 100.
    // Temple gods piece 2: each god's boon, scaled by the follower's tier (percent of the full boon)
    public const int GodBoonFollowerStrengthPct = 33;         // Follower: 1/3 of the full boon
    public const int GodBoonDevoutStrengthPct = 67;           // Devout: 2/3
    public const int GodBoonZealotStrengthPct = 100;          // Zealot: full
    public const int GodBoonChosenStrengthPct = 100;          // Chosen: full
    public const int GodBoonSolariusUndeadDamagePct = 15;     // Solarius: damage against undead and demons
    public const int GodBoonSolariusHealPct = 15;              // Solarius: heals cast while fighting undead or demons
    public const int GodBoonValorianLowHpDamagePct = 10;      // Valorian: damage while below the HP threshold
    public const int GodBoonValorianHpThresholdPct = 50;      // Valorian: "below half HP"
    public const int GodBoonAmaraHealPct = 15;                // Amara: heals the follower casts and the party wards they raise
    public const int GodBoonJudicarDefencePct = 10;           // Judicar: damage taken from monsters reduced by this percent
    public const int GodBoonJudicarBountyPct = 20;            // Judicar: bounty rewards
    public const int GodBoonUmbrathCritPct = 10;              // Umbrath: extra critical chance (percentage points)
    public const int GodBoonUmbrathTheftPct = 10;             // Umbrath: Dark Alley pickpocket success (percentage points, cap raised the same)
    public const int GodBoonTerranMaxHpPct = 10;              // Terran: max HP, applied in RecalculateStats
    public const int GodBoonTerranYieldPct = 20;              // Terran: garden herbs a day and the settlement council share
    public const int GodBoonMortisDeathGoldCutPct = 25;       // Mortis: gold lost to the death penalty reduced by this percent
    public const int GodBoonArcanusSpellPct = 10;             // Arcanus: spell damage
    public const int GodBoonArcanusManaRegenPct = 10;         // Arcanus: mana regenerated each combat round
    public const int GodBoonSylvanaWildernessPct = 100;       // Sylvana: wilderness gold and XP (100 = doubled)
    public const int GodBoonDiscordiaPvpDamagePct = 10;       // Discordia: damage in PvP
    public const int GodBoonDiscordiaFirstActionFailPct = 15; // Discordia: chance per monster that its first action fails
    public const float GodPrayerBlessingZealotMultiplier = 2.0f; // Zealot and up: the daily prayer blessing lasts this many times as long
    public const int GodPrayerBlessingCombats = 20;           // A player-god prayer blessing lasts this many combats (about 2 hours of play)
    // Temple gods piece 2: Mental wards (Devout and up), applied inside MentalSystem
    public const int GodWardLossCutPct = 50;                  // A ward halves its losses (and Discordia's fear chance)
    public const int GodWardSylvanaStrainCutPct = 10;         // Sylvana: dungeon strain reduced by this percent
    // Temple gods piece 2: a player-god's boon, in percent of the canon boon at the same tier, from its
    // standing against the strongest canon god's
    public const int GodPlayerBoonFloorPct = 50;              // Lowest scale (no standing, or long inactive)
    public const int GodPlayerBoonCapPct = 120;               // Highest scale: a rising player-god out-blesses a canon god
    public const int GodPlayerInactiveDays = 7;               // Days without a login before the scale decays
    public const int GodPlayerInactiveDecayPctPerDay = 10;    // Scale lost per day past that, never below the floor
    /// <summary>The ten canon gods, in Temple order. Manwe (SupremeCreatorName) is never one of them.</summary>
    public static readonly string[] CanonGodNames =
        { "Solarius", "Valorian", "Amara", "Judicar", "Umbrath", "Terran", "Mortis", "Arcanus", "Sylvana", "Discordia" };
    // Session XP diminishing returns (v0.54.0) — online mode only
    // Threshold scales with level: max(100000, XP_for_next_level * 8) — allows ~8 full levels per session
    public const long SessionXPDiminishBaseThreshold = 100000;  // Minimum threshold for low-level players
    public const double SessionXPDiminishRate = 0.0005;          // 0.05% reduction per 1000 XP over threshold
    public const double SessionXPDiminishFloor = 0.25;          // Never reduce below 25% XP
    public const int SessionXPDiminishMessageInterval = 10;     // Show fatigue message every N combats

    /// <summary>
    /// Canonical XP formula. Cumulative experience required to reach <paramref name="level"/>.
    /// Late-game exponent steepens to 2.25 above level 50.
    /// </summary>
    public static long GetExperienceForLevel(int level)
    {
        if (level <= 1) return 0;
        long exp = 0;
        for (int i = 2; i <= level; i++)
        {
            double exponent = i <= 50 ? 2.0 : 2.25;
            exp += (long)(Math.Pow(i, exponent) * 50);
        }
        return exp;
    }

    /// <summary>
    /// v0.64.1: Early-game XP multiplier. Post-deploy telemetry showed
    /// the path from Lv 1 to Lv 10 took ~200 combats (engaged players hit
    /// the wall here -- a player played 345 hours and only reached Lv 14
    /// before quitting). Combat win rate is 95-100% at low levels so
    /// difficulty isn't the issue; the issue is XP rewards are tiny when
    /// fighting under-leveled monsters on low floors. This multiplier
    /// compresses the onboarding grind without touching endgame
    /// progression. Applied in HandleVictory / HandleVictoryMultiMonster
    /// at the end of the XP-modifier chain.
    ///
    /// Curve targets ~30 combats to Lv 5, ~50 to Lv 10, then tapers smoothly
    /// to 1.0 at Lv 40 (v0.65.8 mid-game flattening: the old transparent-at-21
    /// cutoff landed exactly where the ~650-fights-per-decade grind wall began;
    /// see DOCS/PLAYER_EXPERIENCE_ANALYSIS.md R4). Monotonic decreasing so
    /// leveling never makes per-fight XP jump upward.
    /// </summary>
    public static double GetEarlyGameXPMultiplier(int playerLevel)
    {
        if (playerLevel <= 0) return 1.0;
        if (playerLevel <= 5)  return 3.0;
        if (playerLevel <= 10) return 2.0;
        if (playerLevel <= 15) return 1.8;
        if (playerLevel >= 40) return 1.0;
        // 16-39: linear taper from 1.8 down to 1.0 at level 40
        return 1.0 + (40 - playerLevel) * (0.8 / 24.0);
    }

    /// <summary>
    /// Get the session XP threshold for a given player level.
    /// Scales with level so higher-level players can earn proportionally more XP per session.
    /// At level 10: 100,000. At level 50: 1,040,400. At level 89: 3,240,000. At level 100: 4,080,400.
    /// </summary>
    public static long GetSessionXPThreshold(int level)
    {
        int l = level + 1;
        double exponent = l <= 50 ? 2.0 : 2.25;
        long nextLevelXP = (long)(Math.Pow(l, exponent) * 50);
        return Math.Max(SessionXPDiminishBaseThreshold, nextLevelXP * 8);
    }
    // Study / Library
    public const float StudyXPBonus = 0.05f;                  // +5% XP from combat
    // Servants' Quarters
    public const int ServantsDailyGoldBase = 100;              // Base daily gold income
    public const int ServantsDailyGoldPerLevel = 10;           // Additional gold per player level

    // Wilderness Exploration (v0.48.5)
    public const int WildernessMaxDailyExplorations = 4;   // Trips per day
    public const int WildernessMaxDailyRevisits = 2;       // Discovery revisits per day
    public const int WildernessTimeCostMinutes = 60;       // Game-time cost per trip
    public const int WildernessFatigueCost = 5;            // Fatigue per exploration trip

    // Evil Deeds tiered system (v0.49.4)
    public const int EvilDeedSeriousMinLevel = 5;
    public const int EvilDeedSeriousMinDarkness = 100;
    public const int EvilDeedDarkMinLevel = 15;
    public const int EvilDeedDarkMinDarkness = 400;
    public const int DarkPactDuration = 10;            // combats
    public const float DarkPactDamageBonus = 0.15f;    // 15% damage boost

    // NPC Settlement — The Outskirts (v0.49.5)
    public const int SettlementMinNPCs = 5;                      // Min settlers before visible to player
    public const int SettlementMaxNPCs = 15;                     // Cap on settler count
    public const double SettlementMigrateChance = 0.02;          // 2% chance per tick for NPC to migrate
    public const double SettlementContributeRate = 0.01;         // 1% of NPC gold contributed per tick
    public const int SettlementBuffDuration = 5;                 // Settlement buffs last 5 combats
    public const float SettlementXPBonus = 0.10f;                // Tavern: +10% XP
    public const float SettlementDefenseBonus = 0.05f;           // Palisade: +5% defense
    public const float SettlementHealPercent = 0.30f;            // Shrine: 30% MaxHP heal
    public static readonly long[] SettlementBuildingCosts = { 0, 5_000, 25_000, 100_000 }; // None/Foundation/Built/Upgraded
    // NPC Building Proposals
    public const int SettlementProposalDeliberationTicks = 5;    // Ticks settlers vote before resolution
    public const int SettlementProposalCooldownTicks = 20;       // Ticks before failed proposal can re-appear
    public const int SettlementMinBuildingsForProposals = 3;     // Original buildings at Foundation+ before proposals start
    public const long SettlementEndorsementCost = 1000;          // Gold to endorse a proposal
    public const float SettlementDamageBonus = 0.10f;            // Arena: +10% damage
    public const float SettlementGoldBonus = 0.15f;              // Thieves' Den: +15% gold find
    public const float SettlementManaRestorePercent = 0.30f;     // Mystic Circle: 30% MaxMP
    public const float SettlementTrapResist = 0.50f;             // Prison: -50% trap damage
    public const float SettlementLibraryXPBonus = 0.05f;         // Library: +5% XP (stacks w/ Tavern)
    public const long SettlementGambleMaxBet = 5000;             // Gambling Hall: max bet
    // 1.3.10 (P6): the Barracks sends a settler militia fighter, the player's level minus this, into each of the next fights
    public const int SettlementMilitiaFights = 3;
    public const int SettlementMilitiaLevelsBelow = 2;
    // 1.3.10 (P6): the Smugglers' Cache takes this share off the next purchases in the town shops
    public const float SmugglersCacheDiscount = 0.10f;
    public const int SmugglersCachePurchases = 5;

    // Reinforced Door (safe home sleep in online mode)
    public const long ReinforcedDoorCost = 250_000;

    // Armor Weight Class System (v0.49.1)
    public const int LightArmorStaminaBonus = 20;           // +20 max combat stamina
    public const int MediumArmorStaminaBonus = 10;           // +10 max combat stamina
    public const int HeavyArmorStaminaBonus = 0;             // no stamina bonus
    public const int LightArmorStaminaRegen = 2;             // +2 stamina regen/round
    public const int MediumArmorStaminaRegen = 1;            // +1 stamina regen/round
    public const int HeavyArmorStaminaRegen = 0;             // no regen bonus
    public const float LightArmorDodgeBonus = 0.10f;         // +10% dodge chance
    public const float MediumArmorDodgeBonus = 0.05f;        // +5% dodge chance
    public const float HeavyArmorDodgeBonus = 0.0f;          // no dodge bonus
    public const float LightArmorFatigueMult = 0.70f;        // -30% fatigue gain
    public const float MediumArmorFatigueMult = 1.0f;        // normal fatigue
    public const float HeavyArmorFatigueMult = 1.25f;        // +25% fatigue gain

    /// <summary>
    /// Get maximum armor weight class a character class can equip.
    /// Casters = Light only, Hybrids = Light+Medium, Tanks+Prestige = All.
    /// </summary>
    public static ArmorWeightClass GetMaxArmorWeight(CharacterClass charClass)
    {
        return charClass switch
        {
            // Casters: Light only
            CharacterClass.Magician => ArmorWeightClass.Light,
            CharacterClass.Sage => ArmorWeightClass.Light,
            // Hybrids: Light + Medium
            CharacterClass.Assassin => ArmorWeightClass.Medium,
            CharacterClass.Bard => ArmorWeightClass.Medium,
            CharacterClass.Jester => ArmorWeightClass.Medium,
            CharacterClass.Alchemist => ArmorWeightClass.Medium,
            CharacterClass.Ranger => ArmorWeightClass.Medium,
            CharacterClass.MysticShaman => ArmorWeightClass.Medium,
            // Tanks & Prestige: All armor types
            _ => ArmorWeightClass.Heavy,
        };
    }

    /// <summary>
    /// Check if a race is small (cannot wear Heavy armor).
    /// </summary>
    public static bool IsSmallRace(CharacterRace race)
    {
        return race == CharacterRace.Hobbit || race == CharacterRace.Gnome;
    }

    // Single-Player Time-of-Day System (v0.48.5)
    public const int MinutesPerAction = 10;         // Game-minutes per player action (menu choice, etc.)
    public const int MinutesPerTravel = 20;         // Bonus game-minutes per location transition
    public const int MinutesPerCombatRound = 3;     // Bonus game-minutes per combat round
    public const int MinutesPerDungeonRoom = 10;    // Bonus game-minutes per dungeon room explored
    public const int DayStartHour = 6;              // 6 AM — time after resting for the night
    public const int RestAvailableHour = 20;        // 8 PM — earliest you can rest for the night
    public const int NewGameStartHour = 8;          // 8 AM — starting time for new characters

    // Immortal Ascension System (v0.45.0) — from original 1993 Usurper GodRec
    public const int GodMaxLevel = 9;
    public static readonly long[] GodExpThresholds = { 0, 5_000, 15_000, 50_000, 90_000, 150_000, 300_000, 600_000, 1_000_000 };
    public static readonly int[] GodDeedsPerDay = { 3, 4, 5, 6, 7, 8, 10, 12, 15 };
    public static readonly string[] GodTitles = { "Lesser Spirit", "Minor Spirit", "Spirit", "Major Spirit", "Minor Deity", "Deity", "Major Deity", "DemiGod", "God" };
    public const int GodBelieverExpPerLevel = 2;          // Each believer grants level * this per daily reset (1.2.4: the payout's value; the status showed 5)
    public const int GodRecruitPaganExp = 150;            // Exp for converting a pagan
    public const int GodRecruitStealExp = 50;             // Exp for stealing a rival's believer
    public const int GodBlessExp = 10;                    // Exp per blessing bestowed
    public const int GodSmiteExp = 20;                    // Exp for smiting a mortal
    public const int GodPoisonRelationshipExp = 20;       // Exp for poisoning a relationship
    public const int GodFreePrisonerExp = 10;             // Exp for freeing a prisoner
    public const int GodProclamationExp = 5;              // Exp for divine proclamation
    public const float GodRecruitPaganChance = 0.33f;     // 33% chance to recruit a pagan
    public const int GodBlessCombatDuration = 10;         // Blessing lasts 10 combats
    // 1.2.0 Temple gods piece 5b: a player-god's bless follows the follower's Favor tier
    // (ImmortalDeedSystem.BlessBonusFor) and gives the follower Favor, at most the cap a day
    public const float GodBlessBonusFollower = 0.05f;     // Follower tier: 5% damage/defense
    public const float GodBlessBonusDevout = 0.07f;       // Devout tier: 7%
    public const float GodBlessBonusZealot = 0.10f;       // Zealot and Chosen tiers: 10%
    public const float GodBlessBonusNpc = 0.10f;          // An NPC follower (no Favor): 10%, as before tiers
    public const int GodBlessFavorGain = 2;               // Favor a bless gives the follower
    public const int GodBlessFavorDailyCap = 2;           // FavorSource.ImmortalBlessing: at most this much Favor a day
    public const int GodChastiseFavorLoss = 5;            // Chastise: Favor a player-god takes from its own follower, once a day each
    public const float GodSmiteMinPercent = 0.10f;        // Smite deals 10-25% of target MaxHP
    public const float GodSmiteMaxPercent = 0.25f;
    public const float GodRecruitPlayerMultiplier = 0.75f;     // Players are harder to recruit than NPCs
    public const float GodRecruitPlayerExpMultiplier = 2.0f;   // But more rewarding
    public const float GodBlessPlayerExpMultiplier = 3.0f;     // Blessing players = 3x exp
    public const float GodSmitePlayerExpMultiplier = 2.5f;     // Smiting players = 2.5x exp
    public const int GodSmitePlayerCooldownMinutes = 30;       // Anti-grief: can't smite same player within 30min
    public const float GodPoisonRelationshipChance = 0.33f;  // 33% chance to poison relationship
    public const float GodBelieverKillXPPercent = 0.05f;  // 5% of believer's combat XP goes to their god
    // Alt Character System: immortals and level-25 mains can create a second mortal character (v1.1.14: level added)
    public const string AltCharacterSuffix = "__alt";    // Appended to account username for alt save key
    public const int AltSlotUnlockLevel = 25;            // v1.1.14: a main at this level opens the alt slot (immortality still does)
    // Divine Boon System — gods configure boons for their followers
    public const int GodBoonBudgetPerLevel = 10;         // Budget points per god level (Level 1 = 10, Level 9 = 90)
    public const int GodBoonConcentrationMax = 20;       // Max concentration bonus (at 0 believers)
    public const int GodBoonConcentrationPerBeliever = 2; // Budget points lost per believer
    public const float GodBoonPrayerMultiplier = 2.0f;   // Prayer doubles passive boon effects
    public const int GodBoonPrayerDurationMinutes = 120;  // Prayer buff lasts 2 hours
    // Sacrifice power scale (from original GodRec)
    public static readonly long[] SacrificeTiers = { 20, 2_000, 45_000, 150_000, 900_000 };
    public static readonly int[] SacrificePower = { 1, 2, 3, 4, 5, 6 };

    // Gambling Den (v0.30.9)
    public const int GamblingMaxDoubleDown = 3;               // Max double-or-nothing rounds in High-Low
    public const double HighLowPayoutMultiplier = 1.2;        // High-Low correct guess payout. v1.1.1: was 1.8; with optimal play (P(win)=2/3, P(push)=1/6) that paid 1.37x per round with no daily cap. 1.2 pays 0.97x.
    public const double BlackjackPayoutMultiplier = 2.0;      // Skull & Bones normal win payout
    public const double BlackjackBonusPayout = 2.5;           // Skull & Bones blackjack (21 in 2) payout
    public const int ArmWrestleBetPerLevel = 200;             // Arm wrestling bet = NPC level * this
    public const int MaxArmWrestlesPerDay = 3;                // Max arm wrestling matches per day

    // Enchanting Expansion (v0.30.9)
    public const int MaxEnchantments = 5;                     // Max enchantments per item (was 3)
    public const float FourthEnchantFailChance = 0.25f;       // 25% failure on 4th enchant
    public const float FifthEnchantFailChance = 0.50f;        // 50% failure on 5th enchant
    public const float FireEnchantProcChance = 0.20f;         // 20% chance for fire damage per attack
    public const float FireEnchantDamageMultiplier = 0.15f;   // Fire damage = weapon damage * 15%
    public const float FrostEnchantProcChance = 0.15f;        // 15% chance for frost slow per attack
    public const int FrostEnchantDuration = 2;                // Frost slow lasts 2 turns (v0.60.10: was paired with FrostEnchantAgiReduction which mutated Defence -- removed when slow was correctly implemented via IsSlowed)
    // 1.3.6: the shop's Phoenix Fire and Frostbite. A weapon whose enchant kinds hold "fire" or "phoenix" (Phoenix Fire)
    // procs fire at PhoenixFireProcChance for PhoenixFireDamageMultiplier of the hit; one holding "frost" or "frostbite"
    // (Frostbite) slows at FrostbiteProcChance. A loot fire or frost weapon keeps the three numbers above. The shop writes
    // ElementEnchantWeaponPower for an enchant from 1.3.6 (kind "phoenix" or "frostbite"); one from before carries
    // LegacyElementEnchantWeaponPower (kind "fire" or "frost").
    public const float PhoenixFireProcChance = 0.30f;
    public const float PhoenixFireDamageMultiplier = 0.25f;
    public const float FrostbiteProcChance = 0.25f;
    public const int ElementEnchantWeaponPower = 30;
    public const int LegacyElementEnchantWeaponPower = 20;
    public const float LightningEnchantProcChance = 0.15f;    // 15% chance to stun per attack
    public const float LightningEnchantDamageMultiplier = 0.12f; // Lightning damage = weapon damage * 12%

    // v0.60.0 lifedrinker cap. Player report showed Lifedrinker draining 14,571 HP
    // from an 11,873-damage hit (~123% lifesteal), enabled by stacking Lifedrinker
    // enchants across weapon + necklace + rings + body slots since
    // GetEquipmentLifeSteal sums every slot with no cap. Two layers:
    //   * Per-source equipment cap: total equipment LifeSteal capped at 60%.
    //   * Total per-attack cap: combined heal from ALL lifesteal sources (equipment,
    //     divine blessing, divine boon, Abysswarden passive, status effect) cannot
    //     exceed damage dealt * MaxTotalLifestealPercent / 100. 100% = "cannot heal
    //     for more than the damage you just dealt", which is the obvious physical
    //     constraint and stops the bonkers stacked-source heals.
    public const int MaxEquipmentLifeStealPercent = 60;
    public const int MaxTotalLifestealPercent = 100;

    /// <summary>The most armour piercing percent the equipped gear adds up to (one item still rolls at most 50).</summary>
    public const int MaxArmorPiercingPercent = 50;

    // v0.60.0 stun-lock audit: diminishing-returns and post-recovery immunity.
    // Players were chaining lightning-enchant procs with Magician/Sage stun spells
    // to keep bosses perma-stunned. New rules:
    //   * Stun cannot be re-applied while target is already stunned.
    //   * After a stun expires, target gains StunImmunityRoundsAfterRecovery rounds
    //     of immunity to new stuns.
    //   * Each successive stun within StunDRWindowRounds gets shorter via DR
    //     (1st = 100%, 2nd = 50%, 3rd = 25%, 4th+ = immune until the window resets).
    //   * Bosses and mini-bosses get a flat resist roll AND a hard duration cap.
    public const int StunImmunityRoundsAfterRecovery = 3;     // Rounds of immunity after a stun expires

    // v1.1.10: an Old God's power surge (War Cry, Berserker Rage, Martial Law, Absolute Order,
    // Entomb) lasts this many of the boss's rounds and a second cast while it lasts only renews it.
    // It used to add 30 percent of the boss's attack for the rest of the fight, compounding with
    // every cast, against its own comment ("a few rounds").
    public const int BossPowerSurgeRounds = 3;

    // v1.1.10: an Old God's dialogue answer can make the god hit harder (BossDamageMultiplier up to
    // 1.25 as written). Capped here until the gods are retuned against the dialogue; the softer
    // answers (down to 0.50) are not capped.
    public const double OldGodDialogueBossDamageCap = 1.10;
    // v1.1.11: an Old God kill paid the god-defeated handler's reward twice (the handler, then the dungeon
    // again). The fight's own victory pays the god's Level x 2000 XP / x 500 gold, shared by the party as any
    // victory is; the handler pays the leader this, once, so the leader's total stays what it was.
    public const int OldGodDefeatXPPerLevel = 4000;
    public const int OldGodDefeatGoldPerLevel = 1000;
    // v1.1.11: a player team is removed only after it has been seen empty this long (WorldSimService.PruneEmptyTeams)
    public const int EmptyTeamGraceMinutes = 30;
    // v1.1.11: after a join, the team is left alone this long so the joiner's save can land (every process)
    public const int EmptyTeamJoinGraceMinutes = 10;
    // v1.1.12: a team war still 'active' after this long was left by a lost session (a war takes seconds)
    public const int TeamWarStaleMinutes = 10;
    // v1.1.12: the highest level of a team headquarters facility, and the vault's size (base + per level)
    public const int MaxTeamFacilityLevel = 10;
    public const long TeamVaultBaseCapacity = 50000;
    public const long TeamVaultCapacityPerLevel = 50000;

    // v1.1.10: regular dungeon monsters on the floors before an Old God's floor grow tougher, HP and
    // damage, by this much per floor: +5% five floors out, up to +25% on the floor before the god
    // (maintainer decision: a modest ramp, a warning rather than a wall; defence is not scaled).
    public const int OldGodApproachFloors = 5;
    public const double OldGodApproachStepPerFloor = 0.05;

    /// <summary>1.3.3: deep monster HP by level, as (level, factor) waypoints joined by straight lines; 1.0 up to
    /// level 25 and never lower deeper, so from floor 25 the dungeon is built for a full team of five.</summary>
    public static readonly (int Level, double Factor)[] DeepMonsterHpRamp = { (25, 1.0), (35, 1.44), (50, 1.605), (100, 1.66) };

    /// <summary>1.3.3: deep monster Strength, punch and weapon power by level, waypoints as DeepMonsterHpRamp;
    /// it climbs further than HP so the risk of dying grows with depth. 1.3.7: after level 75 it rises faster,
    /// to 10 percent more damage than the old line by level 80 (1.97) and 2.31 at level 100.</summary>
    public static readonly (int Level, double Factor)[] DeepMonsterDamageRamp = { (25, 1.0), (35, 1.44), (50, 1.605), (75, 1.715), (80, 1.97), (100, 2.31) };
    public const int StunDRWindowRounds = 5;                  // Rounds of "no stun" before DR resets to 0
    public const int MaxStunDurationNormal = 3;               // Hard cap on stun duration vs normal monsters
    public const int MaxStunDurationBoss = 1;                 // Hard cap on stun duration vs bosses
    public const float BossStunResistChance = 0.50f;          // Bosses resist stun outright at this rate
    public const int BossSoftControlResistPercent = 25;        // v1.1.15: bosses shrug off soft control (slow, distract, mark, taunt, confusion) this often
    public const int MassConfusionBossMaxRounds = 2;          // v1.1.15: Mass Confusion holds a boss at most this long
    public const int SageSealWardPercentPerSeal = 5;          // v1.1.15: each seal collected strengthens the Sage's party wards this much
    public const int SageSealWardMaxPercent = 35;             // v1.1.15: cap on the seal bonus (seven seals)
    public const int MarkedBonusPercent = 30;                 // a marked monster takes this much more damage from every ally
    public const int SageLibraryMarkBonusPercent = 45;        // v1.1.15: Scholar's Mark or Unveil cast by a Sage with the Settlement Library buff up
    public const int PvPBlindedMissPercent = 25;              // v1.1.15: a Blinded fighter misses this share of weapon swings in a duel
    public const float PoisonEnchantProcChance = 0.20f;       // 20% chance to poison per attack
    public const float HolyEnchantProcChance = 0.25f;         // 25% chance for holy damage (bonus vs undead)
    public const float HolyEnchantDamageMultiplier = 0.20f;   // Holy damage = weapon damage * 20%
    public const float ShadowEnchantProcChance = 0.20f;       // 20% chance for shadow damage
    public const float ShadowEnchantDamageMultiplier = 0.15f; // Shadow damage = weapon damage * 15%

    // Crafting Materials (v0.30.9) - Rare dungeon drops for high-tier enchantments and training
    public const double MaterialDropChanceRegular = 0.03;      // 3% from regular monsters in floor range
    public const double MaterialDropChanceMiniBoss = 0.25;     // 25% from mini-bosses in range
    public const double MaterialDropChanceTreasure = 0.08;     // 8% from treasure chests in range
    public const int MaterialDropCountBossMin = 1;             // Boss guaranteed drop min
    public const int MaterialDropCountBossMax = 2;             // Boss guaranteed drop max

    // Divine Armor - late-game Old Gods cut every hit, lifted only by the god's own counter enchant
    public const double AurelionDivineShield = 0.25;           // 25% divine armor cut, lifted only by the god's counter
    public const double TerravokStoneSkin = 0.35;              // 35% divine armor cut, lifted only by the god's counter
    public const double ManweCreatorsWard = 0.50;              // 50% divine armor cut, lifted only by the god's counter
    public const double ManweWardOnRiders = 0.55;              // 1.3.7: the share of each enchant rider the Creator's Ward still stops on Manwe, counter held or not
    public const double ArtifactBossDamageBonus = 0.03;        // +3% player damage per artifact collected

    public class CraftingMaterialDef
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string Color { get; set; } = "white";
        public int FloorMin { get; set; }
        public int FloorMax { get; set; }
        public string? ThematicGod { get; set; }  // OldGodType name as string (e.g. "Maelketh")

        /// <summary>v1.2.5: the name in the reader's language (material.{id}.name); Name stays the English source.</summary>
        public string LocName => Loc.Get("material." + Id + ".name");

        /// <summary>v1.2.5: the description in the reader's language (material.{id}.desc).</summary>
        public string LocDescription => Loc.Get("material." + Id + ".desc");

        /// <summary>
        /// v1.2.5: the description in quotes as rows of at most 79 columns: the first row starts with indent,
        /// later rows sit under the text (indent plus one, past the opening quote).
        /// </summary>
        public List<string> QuotedDescriptionRows(string indent)
        {
            var wrapped = UsurperRemake.UI.UIHelper.WordWrap("\"" + LocDescription + "\"", UsurperRemake.UI.UIHelper.WrapWidth - indent.Length - 1);
            var rows = new List<string>();
            for (int i = 0; i < wrapped.Count; i++)
                rows.Add((i == 0 ? indent : indent + " ") + wrapped[i]);
            return rows;
        }
    }

    public static readonly CraftingMaterialDef[] CraftingMaterials = new[]
    {
        new CraftingMaterialDef { Id = "crimson_war_shard",     Name = "Crimson War Shard",     Description = "A fragment of crystallized battle fury, still warm to the touch",          Color = "bright_red",    FloorMin = 20,  FloorMax = 35,  ThematicGod = "Maelketh" },
        new CraftingMaterialDef { Id = "withered_heart_petal",  Name = "Withered Heart Petal",  Description = "A flower petal that weeps when held, preserved from love's corruption",    Color = "magenta",       FloorMin = 35,  FloorMax = 50,  ThematicGod = "Veloura" },
        new CraftingMaterialDef { Id = "iron_judgment_link",    Name = "Iron Judgment Link",    Description = "A single link from the chains that bound fallen gods",                     Color = "white",         FloorMin = 50,  FloorMax = 65,  ThematicGod = "Thorgrim" },
        new CraftingMaterialDef { Id = "shadow_silk_thread",    Name = "Shadow Silk Thread",    Description = "Thread spun from living shadow, visible only in darkness",                  Color = "dark_magenta",  FloorMin = 60,  FloorMax = 75,  ThematicGod = "Noctura" },
        new CraftingMaterialDef { Id = "fading_starlight_dust", Name = "Fading Starlight Dust", Description = "Luminescent powder from a dying god's halo",                               Color = "bright_yellow", FloorMin = 75,  FloorMax = 90,  ThematicGod = "Aurelion" },
        new CraftingMaterialDef { Id = "terravoks_heartstone",  Name = "Terravok's Heartstone", Description = "A stone that pulses like a sleeping giant's heartbeat",                    Color = "bright_green",  FloorMin = 85,  FloorMax = 100, ThematicGod = "Terravok" },
        new CraftingMaterialDef { Id = "eye_of_manwe",          Name = "Eye of Manwe",          Description = "An obsidian orb that shows reflections of things that never were",         Color = "bright_cyan",   FloorMin = 95,  FloorMax = 100, ThematicGod = "Manwe" },
        new CraftingMaterialDef { Id = "heart_of_the_ocean",    Name = "Heart of the Ocean",    Description = "An iridescent pearl that hums with the memory of every wave",              Color = "cyan",          FloorMin = 50,  FloorMax = 100, ThematicGod = null },
    };

    public static CraftingMaterialDef? GetMaterialById(string id)
    {
        return CraftingMaterials.FirstOrDefault(m => m.Id == id);
    }

    public static List<CraftingMaterialDef> GetMaterialsForFloor(int floor)
    {
        return CraftingMaterials.Where(m => floor >= m.FloorMin && floor <= m.FloorMax).ToList();
    }

    // Divine Services
    public const long BlessingCost = 500;              // Cost for divine blessing
    public const long HolyWaterCost = 200;             // Cost for holy water
    public const long ExorcismCost = 1500;             // Cost for exorcism
    public const int ResurrectionLevelPenalty = 1;     // Level loss upon resurrection
    
    // God System
    public enum GodPower
    {
        Fading = 0,      // Very weak god
        Weak = 1000,     // Weak god
        Average = 5000,  // Average god  
        Strong = 15000,  // Strong god
        Mighty = 50000,  // Mighty god
        Supreme = 100000 // Supreme god
    }
    
    // ═══════════════════════════════════════════════════════════════════
    // HEALER SYSTEM CONSTANTS
    // ═══════════════════════════════════════════════════════════════════
    
    // Healer Location
    public const string DefaultHealerName = "The Golden Bow, Healing Hut";
    public const string DefaultHealerManager = "Jadu The Fat";
    
    // Disease Healing Costs (Level-based multipliers from Pascal)
    public const int BlindnessCostMultiplier = 5000;   // Level * 5000
    public const int PlagueCostMultiplier = 6000;      // Level * 6000
    public const int SmallpoxCostMultiplier = 7000;    // Level * 7000
    public const int MeaslesCostMultiplier = 7500;     // Level * 7500
    public const int LeprosyCostMultiplier = 8500;     // Level * 8500
    
    // Cursed Item Removal
    public const int CursedItemRemovalMultiplier = 1000; // Level * 1000 per item
    
    // Disease Effects
    public const int DiseaseResistanceBase = 10;  // Base disease resistance
    public const int MaxDiseaseResistance = 90;   // Maximum disease resistance
    
    // Healing Delays (in milliseconds for animations)
    public const int HealingDelayShort = 800;
    public const int HealingDelayMedium = 1200;
    public const int HealingDelayLong = 2000;

    // Temple system constants
    public const int DefaultTempleCharity = 50;  
    public const int DefaultTempleMarriage = 300;
    public const int DefaultTempleResurrection = 400;
    public const double ResurrectionCostMultiplier = 100.0;  // Level * this amount
    public const int MarriageBaseNeed = 1000;  
    public const int MarriageCharmaNeed = 5000;  
    
    // Prison system constants
    public const string DefaultPrisonName = "The Royal Prison";
    public const string DefaultPrisonCaption = "Ronald"; // Captain of the guard
    public const int DefaultPrisonEscapeAttempts = 1; // Daily escape attempts
    public const int PrisonEscapeSuccessRate = 50; // 50% chance of success
    public const int DefaultPrisonSentence = 1; // Default days imprisoned
    public const int MaxPrisonSentence = 30; // Maximum days a king can sentence
    
    // Prison breaking constants
    public const int PrisonBreakGuardCount = 4; // Guards that respond to prison break
    public const long PrisonBreakBounty = 5000; // Bounty for catching prison breakers
    public const int PrisonBreakPenalty = 2; // Extra days for getting caught breaking in
    
    // Prison messages and responses
    public const string PrisonDemandResponse1 = "Haha!";
    public const string PrisonDemandResponse2 = "Sure! Next year maybe! Haha!";
    public const string PrisonDemandResponse3 = "SHUT UP! OR WE WILL HURT YOU BAD!";
    public const string PrisonDemandResponse4 = "GIVE IT A REST IN THERE!";
    public const string PrisonDemandResponse5 = "Ho ho ho!";
    
    // Prison animation delays
    public const int PrisonCellOpenDelay = 1000; // ms to open cell door
    public const int PrisonEscapeDelay = 2000; // ms for escape attempt
    public const int PrisonGuardResponseDelay = 1500; // ms for guard response
    
    // Offline location constants (Pascal compatibility)
    public const int OfflineLocationDormitory = 0;
    public const int OfflineLocationInnRoom1 = 1;
    public const int OfflineLocationInnRoom2 = 2;  
    public const int OfflineLocationInnRoom3 = 3;
    public const int OfflineLocationInnRoom4 = 4;
    public const int OfflineLocationBeggarWall = 10;
    public const int OfflineLocationCastle = 30;
    public const int OfflineLocationPrison = 40;
    public const int OfflineLocationHome = 50;

    // Phase 12: Relationship System Constants
    // Relationship Types (from Pascal CMS.PAS constants)
    public const int RelationMarried = 10;
    public const int RelationLove = 20;
    public const int RelationPassion = 30;
    public const int RelationFriendship = 40;
    public const int RelationTrust = 50;
    public const int RelationRespect = 60;
    public const int RelationNone = 1;       // returned by social_relation function
    public const int RelationNormal = 70;    // default relation value
    // v1.2 (design item F): relationship neglect, measured in days the player was present
    public const int NeglectStepDays = 7;
    public const int SpouseNeglectGraceDays = 7;
    public const int SpouseNeglectLovePenalty = 5;
    public const int SpouseNeglectLetterDays = 21;   // v1.2.4: the spouse writes once per neglect episode
    // v1.2 (design item G): an NPC left to die while the player could have helped
    public const int AbandonPenaltySteps = 2;
    public const int AbandonCompanionLoyaltyPenalty = 15;
    // 1.2.8: team betrayal. Each murder a companion witnesses and each companion left to die adds
    // the points once per event; a loyalty gain of the minimum or more (raw, before difficulty)
    // takes off its amount and counts as a kindness. At the warning a companion grows cold; at the
    // threshold the least loyal leaves. Forgiveness at the Temple brings them back at the rejoin loyalty.
    public const int TeamBetrayalPointsPerEvent = 15;
    public const int TeamBetrayalKindnessMinGain = 5;
    public const int TeamBetrayalWarningPoints = 50;
    public const int TeamBetrayalRejoinLoyalty = 50;
    // 1.2.8: an act of atonement in the Temple's Faith room, once a game day while a companion is
    // gone: costs Math.Max(BetrayalAtonementMinCost, BetrayalAtonementCostPerLevel * player level) gold.
    public const int BetrayalAtonementMinCost = 100;
    public const int BetrayalAtonementCostPerLevel = 100;
    // v1.2: teammate self-preservation. Below the first, a companion or NPC teammate with no
    // heal left prefers a defensive or evasive ability; below the second it braces (Defend,
    // half damage) instead of attacking.
    public const double TeammateDefensivePriorityHpPercent = 0.40;
    public const double TeammateDefendHpPercent = 0.35;
    public const double TeammateEmergencySelfHealHpPercent = 0.30; // drink your own potion before triaging others
    public const int RelationSuspicious = 80;
    public const int RelationAnger = 90;
    public const int RelationEnemy = 100;
    public const int RelationHate = 110;

    // Conway Neighbor Pressure thresholds (NPC population density behavior)
    public const int NeighborIsolationMax = 2;      // ≤ this total neighbors = isolated
    public const int NeighborStabilityMin = 2;      // ally count for stability zone
    public const int NeighborStabilityMax = 3;      // ally count for stability zone
    public const int NeighborOvercrowdingMin = 6;   // ≥ this total neighbors = overcrowded
    public const int NeighborRivalThreshold = 2;    // ≥ this rivals at location = hostile

    // Love Corner Settings
    public const string DefaultLoveCornerName = "Lover's Corner";
    public const string DefaultGossipMongerName = "Elvira the Gossip Monger";
    public const int LoveCorner = 77;            // Location ID from Pascal INIT.PAS

    // Love Street Mingle Settings
    public const int LoveStreetFlirtBoost = 2;          // Relationship steps on successful flirt
    public const int LoveStreetAllureFlirtBoost = 4;    // Relationship steps with Elixir of Allure
    public const int LoveStreetComplimentBoost = 1;     // Relationship steps on compliment
    public const int LoveStreetDrinkCost = 50;          // Gold cost to buy NPC a drink
    public const int LoveStreetDrinkBoost = 2;          // Relationship steps from buying drink
    public const int LoveStreetMaxMingleNPCs = 8;       // Max NPCs shown in Mingle

    // Love Street Gossip Costs
    public const int LoveStreetGossipCostBasic = 100;       // Who's Together / Who's Available
    public const int LoveStreetGossipCostScandals = 200;    // Juicy Scandals
    public const int LoveStreetGossipCostInvestigate = 300; // Investigate Someone

    // Love Street Potion Costs
    public const int LoveStreetCharmPotionCost = 500;
    public const int LoveStreetAllurePotionCost = 2000;
    public const int LoveStreetForgetPotionCost = 3000;
    public const int LoveStreetPassionPotionCost = 5000;
    public const int LoveStreetJealousyReduction = 30;  // Draught of Forgetting reduction
    public const int LoveStreetCharmBonus = 3;          // CHA bonus from Philter of Charm
    
    // Marriage and Relationship Costs
    public const long WeddingCostBase = 1000;
    public const long DivorceCostBase = 500;
    public const int MinimumAgeToMarry = 18;
    
    // Experience Multipliers for Romantic Actions (Pascal LOVERS.PAS)
    public const int KissExperienceMultiplier = 50;
    public const int DinnerExperienceMultiplier = 75;
    public const int HandHoldingExperienceMultiplier = 40;
    public const int IntimateExperienceMultiplier = 100;
    
    // Gift Shop Costs
    public const long RosesCost = 100;
    public const long ChocolatesCostBase = 200;
    public const long JewelryCostBase = 1000;
    public const long PoisonCostBase = 2000;
    
    // Child System Constants (from Pascal CHILDREN.PAS)
    public const int ChildLocationHome = 1;
    public const int ChildLocationOrphanage = 2;
    public const int ChildLocationKidnapped = 3;
    // A child who came of age while the NPC population was at cap. They have left
    // home for "higher learning" and wait in this state until the population frees
    // up, at which point ProcessDailyAging graduates them into a real world NPC.
    public const int ChildLocationAway = 4;
    
    public const int ChildHealthNormal = 1;
    public const int ChildHealthPoisoned = 2;
    public const int ChildHealthCursed = 3;
    public const int ChildHealthDepressed = 4;
    
    public const int ChildAgeUpDays = 30;     // Days per age increment

    // Parenting system (v0.52.12)
    public const int ParentingToddlerMaxAge = 4;         // Ages 0-4: toddler scenarios
    public const int ParentingChildMaxAge = 12;          // Ages 5-12: child scenarios
    public const int ParentingTeenMaxAge = 17;           // Ages 13-17: teen scenarios
    public const int ParentingAlignmentBonusMax = 10;    // Max bonus soul from parent alignment match
    public const int ParentingAlignmentPenaltyMax = 5;   // Max penalty from parent alignment mismatch
    
    // Wedding Ceremony Messages (Pascal authentic). English fallbacks live in
    // the array; player-facing display should use GetWeddingCeremonyMessages()
    // which routes through Loc.Get for the active session language.
    public static readonly string[] WeddingCeremonyMessages =
    {
        "The priest says a few holy words and you are married!",
        "A beautiful ceremony filled with love and joy!",
        "The gods smile upon your union!",
        "Love conquers all! You are now wed!",
        "May your marriage be blessed with happiness!",
        "A match made in heaven!",
        "Together forever, through good times and bad!",
        "Your hearts beat as one!",
        "The kingdom celebrates your union!",
        "True love has prevailed!"
    };

    /// <summary>
    /// Returns the wedding ceremony messages in the current session language.
    /// Falls back to the English `WeddingCeremonyMessages` array for any
    /// missing loc key.
    /// </summary>
    public static string[] GetWeddingCeremonyMessages()
    {
        var result = new string[WeddingCeremonyMessages.Length];
        for (int i = 0; i < WeddingCeremonyMessages.Length; i++)
        {
            string key = $"wedding.ceremony_msg_{i + 1}";
            string localized = Loc.Get(key);
            // Loc.Get returns the key unchanged when the key is missing.
            result[i] = localized == key ? WeddingCeremonyMessages[i] : localized;
        }
        return result;
    }
    
    // Relationship Maintenance Settings
    public const int RelationshipMaintenanceInterval = 24; // hours
    public const int AutoDivorceChance = 20;  // 1 in 20 chance per day
    
    // Intimacy System
    public const int DefaultIntimacyActsPerDay = 3;
    public const int MaxIntimacyActsPerDay = 5;
    
    // Phase 13: God System Constants (from Pascal INITGODS.PAS, VARGODS.PAS, TEMPLE.PAS)
    // Supreme Creator
    public const string SupremeCreatorName = "Manwe";  // global_supreme_creator from INITGODS.PAS
    
    // Temple System
    public const int TempleLocationId = 47;          // onloc_temple from CMS.PAS
    public const int HeavenLocationId = 400;         // onloc_heaven from CMS.PAS
    public const int HeavenBossLocationId = 401;     // onloc_heaven_boss from CMS.PAS
    
    // God System Configuration (legacy Pascal constants used by God.cs / GodSystem.cs)
    public const int MaxGodRecords = 50;              // Maximum gods that can exist
    public const int DefaultGodDeedsLeft = 3;         // config.gods_deedsleft - daily deeds for gods
    public const int MaxGodLevel = 9;                 // Maximum god level
    public const int MinGodAge = 2;                   // Minimum god age (random(5) + 2)
    public const int MaxGodAge = 6;                   // Maximum god age (random(5) + 2)

    // God Level Experience Thresholds (from Pascal God_Level_Raise function — used by God.cs)
    public const long GodLevel2Experience = 5000;
    public const long GodLevel3Experience = 15000;
    public const long GodLevel4Experience = 50000;
    public const long GodLevel5Experience = 70000;
    public const long GodLevel6Experience = 90000;
    public const long GodLevel7Experience = 110000;
    public const long GodLevel8Experience = 550000;
    public const long GodLevel9Experience = 1000500;

    // Sacrifice Gold Return Tiers (from Pascal Sacrifice_Gold_Return — used by God.cs)
    public const long SacrificeGoldTier1Max = 20;
    public const long SacrificeGoldTier2Max = 2000;
    public const long SacrificeGoldTier3Max = 45000;
    public const long SacrificeGoldTier4Max = 150000;
    public const long SacrificeGoldTier5Max = 900000;
    public const long SacrificeGoldTier6Max = 15000000;
    public const long SacrificeGoldTier7Max = 110000000;
    
    // Divine Intervention Settings
    public const int DivineInterventionCost = 1;            // Deeds cost per intervention
    public const int GodMaintenanceInterval = 24;           // Hours between god maintenance
    
    // Broadcast Messages (from Pascal CMS.PAS)
    public const string BroadcastGodDesecrated = "∩∩∩1";    // broadcast_GodDesecrated
    public const string BroadcastGodSacrificed = "∩∩∩2";    // broadcast_GodSacrificed
    public const string BroadcastNewGod = "*NEW GOD*";      // New god notification
    public const string BroadcastGodEnteredGame = "god_entered"; // God entered heaven
    
    // Temple Menu Options (from Pascal TEMPLE.PAS)
    public const string TempleMenuWorship = "W";       // Worship a god
    public const string TempleMenuDesecrate = "D";     // Desecrate altar
    public const string TempleMenuAltars = "A";        // View altars
    public const string TempleMenuContribute = "C";    // Contribute/sacrifice
    public const string TempleMenuStatus = "S";        // Status
    public const string TempleMenuGodRanking = "G";    // God ranking
    public const string TempleMenuHolyNews = "H";      // Holy news
    public const string TempleMenuConfess = "O";       // v0.57.0: cOnfess sins — chivalry cleansing path
    public const string TempleMenuReturn = "R";        // Return

    // v0.57.0 Temple confession — pay gold to reduce chivalry (opposite of desecrate for darkness)
    public const int ConfessionGoldPerChivalry = 100;      // Gold cost per 1 chivalry reduced
    public const int ConfessionMaxChivalryPerVisit = 100;  // Cap per visit
    
    // God World Menu Options (from Pascal GODWORLD.PAS)
    public const string GodWorldMenuImmortals = "I";       // List immortals
    public const string GodWorldMenuIntervention = "D";    // Divine intervention
    public const string GodWorldMenuVisitBoss = "V";       // Visit supreme creator
    public const string GodWorldMenuBelievers = "B";       // View believers
    public const string GodWorldMenuListMortals = "L";     // List mortals
    public const string GodWorldMenuMessage = "M";         // Send message
    public const string GodWorldMenuExamine = "E";         // Examine mortal
    public const string GodWorldMenuStatus = "S";          // God status
    public const string GodWorldMenuComment = "C";         // Comment to mortals
    public const string GodWorldMenuNews = "N";            // News
    public const string GodWorldMenuQuit = "Q";            // Quit heaven
    public const string GodWorldMenuFlock = "F";           // Flock inspection
    public const string GodWorldMenuSuicide = "*";         // God suicide
    public const string GodWorldMenuImmortalNews = "1";    // Immortal news
    
    // Divine Intervention Menu Options
    public const string DivineMortals = "M";               // Intervene with mortals
    public const string DivineChildren = "C";              // Intervene with children  
    public const string DivinePrisoners = "P";             // Intervene with prisoners
    public const string DivineHelp = "H";                  // Help menu
    public const string DivineReturn = "R";                // Return to main menu
    
    // God AI Types
    public const char GodAIHuman = 'H';                    // Human-controlled god
    public const char GodAIComputer = 'C';                 // Computer-controlled god
    
    // God Becoming Requirements
    public const int MinLevelToBecomeGod = 200;            // Must be max level to become god
    public const string GodBecomingLocation = "Rurforium"; // bossplace constant

    #region Character Creation System Constants

    // Starting values for new characters (Pascal USERHUNC.PAS)
    public const int DefaultStartingGold = 2000;  // startm variable
    public const int DefaultStartingExperience = 10;
    public const int DefaultStartingLevel = 1;
    public const int DefaultDungeonFights = 5;    // dngfights
    public const int DefaultPlayerFights = 3;     // plfights
    public const int DefaultStartingHealing = 20;  // starting potions (scales with level)
    public const int DefaultGoodDeeds = 3;        // chivnr
    public const int GoodDeedAlmsGoldPerLevel = 20;   // 1.3.10 (P13, his pick): "give gold to the poor" costs level x 20 gold
    public const int DefaultDarkDeeds = 3;        // darknr
    public const int DefaultLoyalty = 50;
    public const int DefaultMentalHealth = 100;
    public const int DefaultTournamentFights = 3; // tfights
    public const int DefaultThiefAttempts = 3;    // thiefs
    public const int DefaultBrawls = 3;
    public const int DefaultAssassinAttempts = 3; // assa

    // Character Class Starting Attributes (Pascal USERHUNC.PAS case statements)
    // Intelligence affects spell damage, mana pool, spell crit chance, XP bonus
    // Constitution affects bonus HP, poison/disease resistance
    public static readonly Dictionary<CharacterClass, CharacterAttributes> ClassStartingAttributes = new()
    {
        [CharacterClass.Alchemist] = new() { HP = 1, Strength = 2, Defence = 1, Stamina = 1, Agility = 2, Charisma = 4, Dexterity = 3, Wisdom = 5, Intelligence = 5, Constitution = 1, Mana = 0, MaxMana = 0 },
        [CharacterClass.Assassin] = new() { HP = 3, Strength = 4, Defence = 3, Stamina = 3, Agility = 4, Charisma = 2, Dexterity = 5, Wisdom = 2, Intelligence = 3, Constitution = 3, Mana = 0, MaxMana = 0 },
        [CharacterClass.Barbarian] = new() { HP = 5, Strength = 5, Defence = 4, Stamina = 5, Agility = 4, Charisma = 1, Dexterity = 2, Wisdom = 1, Intelligence = 1, Constitution = 5, Mana = 0, MaxMana = 0 },
        [CharacterClass.Bard] = new() { HP = 3, Strength = 4, Defence = 3, Stamina = 3, Agility = 3, Charisma = 4, Dexterity = 4, Wisdom = 3, Intelligence = 3, Constitution = 3, Mana = 0, MaxMana = 0 },
        [CharacterClass.Cleric] = new() { HP = 3, Strength = 3, Defence = 2, Stamina = 2, Agility = 2, Charisma = 4, Dexterity = 2, Wisdom = 4, Intelligence = 3, Constitution = 3, Mana = 20, MaxMana = 20 },
        [CharacterClass.Jester] = new() { HP = 2, Strength = 3, Defence = 2, Stamina = 2, Agility = 5, Charisma = 3, Dexterity = 5, Wisdom = 1, Intelligence = 2, Constitution = 2, Mana = 0, MaxMana = 0 },
        [CharacterClass.Magician] = new() { HP = 2, Strength = 1, Defence = 1, Stamina = 1, Agility = 2, Charisma = 5, Dexterity = 2, Wisdom = 4, Intelligence = 5, Constitution = 1, Mana = 40, MaxMana = 40 },
        [CharacterClass.Paladin] = new() { HP = 4, Strength = 4, Defence = 3, Stamina = 4, Agility = 2, Charisma = 2, Dexterity = 3, Wisdom = 3, Intelligence = 2, Constitution = 4, Mana = 0, MaxMana = 0 },
        [CharacterClass.Ranger] = new() { HP = 3, Strength = 3, Defence = 3, Stamina = 4, Agility = 3, Charisma = 2, Dexterity = 4, Wisdom = 3, Intelligence = 2, Constitution = 3, Mana = 0, MaxMana = 0 },
        [CharacterClass.Sage] = new() { HP = 2, Strength = 2, Defence = 2, Stamina = 2, Agility = 2, Charisma = 3, Dexterity = 3, Wisdom = 5, Intelligence = 5, Constitution = 2, Mana = 50, MaxMana = 50 },
        [CharacterClass.Warrior] = new() { HP = 4, Strength = 4, Defence = 4, Stamina = 4, Agility = 3, Charisma = 2, Dexterity = 2, Wisdom = 2, Intelligence = 2, Constitution = 4, Mana = 0, MaxMana = 0 },

        // NG+ Prestige Classes — strictly stronger, both spells AND abilities
        [CharacterClass.Tidesworn] = new() { HP = 6, Strength = 5, Defence = 5, Stamina = 5, Agility = 3, Charisma = 4, Dexterity = 3, Wisdom = 5, Intelligence = 3, Constitution = 5, Mana = 30, MaxMana = 30 },
        [CharacterClass.Wavecaller] = new() { HP = 4, Strength = 3, Defence = 3, Stamina = 3, Agility = 3, Charisma = 6, Dexterity = 3, Wisdom = 5, Intelligence = 5, Constitution = 3, Mana = 45, MaxMana = 45 },
        [CharacterClass.Cyclebreaker] = new() { HP = 4, Strength = 4, Defence = 4, Stamina = 4, Agility = 4, Charisma = 4, Dexterity = 4, Wisdom = 4, Intelligence = 4, Constitution = 4, Mana = 35, MaxMana = 35 },
        [CharacterClass.Abysswarden] = new() { HP = 4, Strength = 5, Defence = 3, Stamina = 4, Agility = 5, Charisma = 3, Dexterity = 6, Wisdom = 3, Intelligence = 5, Constitution = 4, Mana = 35, MaxMana = 35 },
        [CharacterClass.Voidreaver] = new() { HP = 3, Strength = 6, Defence = 2, Stamina = 4, Agility = 4, Charisma = 2, Dexterity = 5, Wisdom = 2, Intelligence = 6, Constitution = 3, Mana = 40, MaxMana = 40 },

        // Race-locked class (Troll/Orc/Gnoll only)
        [CharacterClass.MysticShaman] = new() { HP = 3, Strength = 4, Defence = 3, Stamina = 3, Agility = 3, Charisma = 2, Dexterity = 3, Wisdom = 3, Intelligence = 4, Constitution = 3, Mana = 25, MaxMana = 25 }
    };

    // Character Race Bonuses (Pascal USERHUNC.PAS race case statements)
    public static readonly Dictionary<CharacterRace, RaceAttributes> RaceAttributes = new()
    {
        [CharacterRace.Human] = new() { HPBonus = 14, StrengthBonus = 4, DefenceBonus = 4, StaminaBonus = 4, MinAge = 18, MaxAge = 22, MinHeight = 180, MaxHeight = 219, MinWeight = 75, MaxWeight = 119, SkinColor = 10, HairColors = new[] { 1, 4, 5, 8 } },
        [CharacterRace.Hobbit] = new() { HPBonus = 12, StrengthBonus = 2, DefenceBonus = 3, StaminaBonus = 3, MinAge = 20, MaxAge = 34, MinHeight = 100, MaxHeight = 136, MinWeight = 40, MaxWeight = 79, SkinColor = 10, HairColors = new[] { 1, 4, 5, 8 } },
        [CharacterRace.Elf] = new() { HPBonus = 11, StrengthBonus = 3, DefenceBonus = 2, StaminaBonus = 3, MinAge = 20, MaxAge = 34, MinHeight = 160, MaxHeight = 184, MinWeight = 60, MaxWeight = 89, SkinColor = 10, HairColors = new[] { 1, 4, 5, 8 } },
        [CharacterRace.HalfElf] = new() { HPBonus = 13, StrengthBonus = 2, DefenceBonus = 3, StaminaBonus = 4, MinAge = 18, MaxAge = 25, MinHeight = 165, MaxHeight = 189, MinWeight = 70, MaxWeight = 94, SkinColor = 10, HairColors = new[] { 1, 4, 5, 8 } },
        [CharacterRace.Dwarf] = new() { HPBonus = 17, StrengthBonus = 5, DefenceBonus = 5, StaminaBonus = 4, MinAge = 25, MaxAge = 39, MinHeight = 160, MaxHeight = 179, MinWeight = 70, MaxWeight = 89, SkinColor = 7, HairColors = new[] { 1, 4, 5, 8 } },
        [CharacterRace.Troll] = new() { HPBonus = 16, StrengthBonus = 5, DefenceBonus = 5, StaminaBonus = 4, MinAge = 18, MaxAge = 29, MinHeight = 185, MaxHeight = 219, MinWeight = 85, MaxWeight = 114, SkinColor = 5, HairColors = new[] { 5, 4, 4, 5 } },
        [CharacterRace.Orc] = new() { HPBonus = 14, StrengthBonus = 3, DefenceBonus = 4, StaminaBonus = 3, MinAge = 18, MaxAge = 24, MinHeight = 170, MaxHeight = 189, MinWeight = 70, MaxWeight = 89, SkinColor = 5, HairColors = new[] { 5, 4, 4, 5 } },
        [CharacterRace.Gnome] = new() { HPBonus = 12, StrengthBonus = 2, DefenceBonus = 3, StaminaBonus = 3, MinAge = 18, MaxAge = 29, MinHeight = 160, MaxHeight = 189, MinWeight = 60, MaxWeight = 74, SkinColor = 3, HairColors = new[] { 3, 3, 4, 9 } },
        [CharacterRace.Gnoll] = new() { HPBonus = 13, StrengthBonus = 4, DefenceBonus = 3, StaminaBonus = 3, MinAge = 18, MaxAge = 27, MinHeight = 140, MaxHeight = 154, MinWeight = 50, MaxWeight = 64, SkinColor = 4, HairColors = new[] { 3, 3, 4, 9 } },
        [CharacterRace.Mutant] = new() { HPBonus = 14, StrengthBonus = 3, DefenceBonus = 3, StaminaBonus = 3, MinAge = 18, MaxAge = 32, MinHeight = 150, MaxHeight = 199, MinWeight = 50, MaxWeight = 99, SkinColor = 0, HairColors = new int[0] }  // Random for mutants - adaptive bonus
    };

    // NPC Lifecycle Aging Rate
    // Controls how fast NPCs and their children age in the persistent world.
    // At 9.6 hours per game-year:
    //   - A child (18yr) grows up in ~7 real days
    //   - A Human (75yr) dies in ~30 real days
    //   - An Elf (200yr) dies in ~80 real days
    //   - A Gnoll (50yr) dies in ~20 real days
    public const double NpcLifecycleHoursPerYear = 9.6;

    // Race Maximum Lifespan (in game-years)
    // When an NPC reaches this age, they die permanently of old age - no respawn.
    public static readonly Dictionary<CharacterRace, int> RaceLifespan = new()
    {
        [CharacterRace.Human]   = 75,
        [CharacterRace.Hobbit]  = 90,
        [CharacterRace.Elf]     = 200,
        [CharacterRace.HalfElf] = 120,
        [CharacterRace.Dwarf]   = 150,
        [CharacterRace.Troll]   = 60,
        [CharacterRace.Orc]     = 55,
        [CharacterRace.Gnome]   = 130,
        [CharacterRace.Gnoll]   = 50,
        [CharacterRace.Mutant]  = 65,
    };

    // Race and Class Names (Pascal constants)
    public static readonly string[] RaceNames = {
        "Human", "Halfling", "Elf", "Half-Elf", "Dwarf", "Troll", "Orc", "Gnome", "Gnoll", "Mutant"
    };

    // Indexed by CharacterClass enum value (alphabetical: Alchemist=0 ... Warrior=10, then prestige, then Shaman)
    // English fallback names. Use GetLocalizedClassName() for display so the
    // session language wins. Keep this array for legacy callers (admin tools,
    // logs, debug output) where English is appropriate.
    public static readonly string[] ClassNames = {
        "Alchemist", "Assassin", "Barbarian", "Bard", "Cleric",      // 0-4
        "Jester", "Magician", "Paladin", "Ranger", "Sage", "Warrior", // 5-10
        "Tidesworn", "Wavecaller", "Cyclebreaker", "Abysswarden", "Voidreaver", // 11-15
        "Mystic Shaman"                                                // 16
    };

    // Per-class loc keys for GetLocalizedClassName below. Indexed by enum value.
    private static readonly string[] ClassLocKeys = {
        "class.alchemist", "class.assassin", "class.barbarian", "class.bard", "class.cleric",
        "class.jester", "class.magician", "class.paladin", "class.ranger", "class.sage", "class.warrior",
        "class.tidesworn", "class.wavecaller", "class.cyclebreaker", "class.abysswarden", "class.voidreaver",
        "class.mystic_shaman"
    };

    /// <summary>
    /// Returns the class name in the current session language. Falls back to
    /// the English `ClassNames` array if the loc key is missing or the index
    /// is out of range. Use this for any player-facing display of a class name
    /// instead of `ClassNames[i]` directly.
    /// </summary>
    public static string GetLocalizedClassName(int classId)
    {
        if (classId < 0 || classId >= ClassLocKeys.Length)
            return classId >= 0 && classId < ClassNames.Length ? ClassNames[classId] : "?";
        return Loc.Get(ClassLocKeys[classId]);
    }

    /// <summary>v1.2.5: the Loc key part of a class (class.{part}, creation.help.class.{part}): mystic_shaman for MysticShaman.</summary>
    public static string ClassKeyPart(CharacterClass cls) =>
        (int)cls >= 0 && (int)cls < ClassLocKeys.Length ? ClassLocKeys[(int)cls].Substring("class.".Length) : cls.ToString().ToLowerInvariant();

    /// <summary>Overload taking the enum directly.</summary>
    public static string GetLocalizedClassName(CharacterClass cls) => GetLocalizedClassName((int)cls);

    /// <summary>v1.1.12: the race name in the session language (the race.* keys); the enum name if unknown.</summary>
    /// <summary>The race as an English word outside the texts (a player's own client, the sysop's tools): the code's name, but Halfling for
    /// Hobbit, whose name stays in the code and in the saves.</summary>
    public static string RaceWord(CharacterRace race) => race == CharacterRace.Hobbit ? "Halfling" : race.ToString();

    public static string GetLocalizedRaceName(CharacterRace race) => race switch
    {
        CharacterRace.Human => Loc.Get("race.human"),
        CharacterRace.Hobbit => Loc.Get("race.hobbit"),
        CharacterRace.Elf => Loc.Get("race.elf"),
        CharacterRace.HalfElf => Loc.Get("race.half_elf"),
        CharacterRace.Dwarf => Loc.Get("race.dwarf"),
        CharacterRace.Troll => Loc.Get("race.troll"),
        CharacterRace.Orc => Loc.Get("race.orc"),
        CharacterRace.Gnome => Loc.Get("race.gnome"),
        CharacterRace.Gnoll => Loc.Get("race.gnoll"),
        CharacterRace.Mutant => Loc.Get("race.mutant"),
        _ => race.ToString(),
    };

    /// <summary>v1.2.5: the Loc key part of a race: race.{part} and creation.race_desc.{part} (HalfElf is half_elf).</summary>
    public static string RaceKeyPart(CharacterRace race) => race == CharacterRace.HalfElf ? "half_elf" : race.ToString().ToLowerInvariant();

    /// <summary>v1.2.5: "a humble Human" in the reader's language (creation.race_desc.*); RaceDescriptions stays the English source.</summary>
    public static string GetLocalizedRaceDescription(CharacterRace race) => Loc.Get("creation.race_desc." + RaceKeyPart(race));

    /// <summary>v1.2.5: why a race cannot take some classes, in the reader's language (creation.race_restriction.*).</summary>
    public static string GetLocalizedRaceRestriction(CharacterRace race) =>
        RaceRestrictionReasons.ContainsKey(race) ? Loc.Get("creation.race_restriction." + RaceKeyPart(race)) : "";

    /// <summary>v1.2.5: a prestige class description in the reader's language (creation.prestige_desc.*).</summary>
    public static string GetLocalizedPrestigeDescription(CharacterClass cls) =>
        PrestigeClassDescriptions.ContainsKey(cls) ? Loc.Get("creation.prestige_desc." + cls.ToString().ToLowerInvariant()) : "";

    /// <summary>v1.2.5: an eye, hair or skin colour in the reader's language (appearance.{eye|hair|skin}.{n}). The
    /// character stores the number; EyeColors, HairColors and SkinColors stay the English source.</summary>
    public static string GetLocalizedEyeColor(int n) => AppearanceText("eye", n, EyeColors);
    public static string GetLocalizedHairColor(int n) => AppearanceText("hair", n, HairColors);
    public static string GetLocalizedSkinColor(int n) => AppearanceText("skin", n, SkinColors);
    private static string AppearanceText(string part, int n, string[] english) =>
        n > 0 && n < english.Length ? Loc.Get($"appearance.{part}.{n}") : "";

    /// <summary>v1.1.12: Male or Female in the session language.</summary>
    public static string GetLocalizedSexName(CharacterSex sex) => sex == CharacterSex.Male ? Loc.Get("base.male") : Loc.Get("base.female");

    /// <summary>
    /// Returns the localized display name of an equipment slot (e.g. "Main Hand",
    /// "Off Hand", "Left Ring") in the current session language. Falls back to
    /// the English enum name when the loc key is missing.
    /// </summary>
    public static string GetLocalizedSlotName(EquipmentSlot slot)
    {
        return Loc.Get($"equip.slot.{slot}");
    }

    /// <summary>
    /// v0.65.1: Centralized localized yes/no test. Returns true when the player's
    /// input is an affirmative in ANY supported language: Y (English Yes), S
    /// (Spanish "Si" / Italian "Si"), O (French "Oui"), I (Hungarian "Igen").
    /// Many confirm prompts display a localized "(S/N)" / "(O/N)" / "(I/N)" but the
    /// handlers historically only matched the literal "Y", so a Spanish/Italian
    /// player typing the letter they were SHOWN (S) failed. Route every yes/no
    /// confirm through this so the displayed accept key actually works. Null-safe
    /// and idempotent on case/whitespace (accepts already-trimmed/uppercased input),
    /// so callers can pass the raw input directly. Only use where S/O/I are NOT a
    /// distinct menu option meaning something else.
    /// </summary>
    public static bool IsAffirmative(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var c = input.Trim().ToUpperInvariant();
        // Single-letter accept keys (Y=Yes, S=Si/Si, O=Oui, I=Igen) AND the full words,
        // so this is a strict superset of every existing affirmative check it replaces
        // (== "Y", StartsWith("Y"), and the hand-rolled Y/S/O/I/SI/IGEN chains) -- no
        // conversion can regress full-word "Yes"/"Si"/"Oui"/"Igen" input.
        return c == "Y" || c == "S" || c == "O" || c == "I"
            || c == "YES" || c == "SI" || c == "S\u00CC" || c == "OUI" || c == "IGEN";
    }

    /// <summary>
    /// v1.1.15: Centralized localized yes/no test, the negative half of IsAffirmative. Returns true
    /// when the player's input is a negative in ANY supported language: N (English No), N (Spanish
    /// "No" / Italian "No", same letter), N (French "Non"), N (Hungarian "Nem"). Every displayed
    /// yes/no hint in this game shows N as its negative letter regardless of language (checked the
    /// (S/N), (O/N) and (I/N) prompts), so no extra single letter is needed here, only the full
    /// words. Used together with IsAffirmative so a stray key or a typo is neither yes nor no and a
    /// caller can ask again instead of one of the two silently winning by default.
    /// </summary>
    public static bool IsNegative(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var c = input.Trim().ToUpperInvariant();
        return c == "N" || c == "NO" || c == "NON" || c == "NEM";
    }

    /// <summary>
    /// 1.2.7 (T3b): the yes this session's language offers, for a question where only that yes may
    /// count (the telemetry consent prompt). Unlike IsAffirmative, another language's yes is not a yes
    /// here. Read from the same Loc strings the prompt shows: the yes word of ui.yes and the yes side of
    /// ui.yn_prompt (the part between "(" and "/"), each split at "=", every part taken whole, without
    /// its accents, and by its first letter. That gives en Y and Yes; es S, Si and Sí; fr O, Oui and
    /// the shown Y; hu I, Igen and the shown Y; it S, Si and Sì.
    /// </summary>
    public static bool IsOfferedYes(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        var c = input.Trim().ToUpperInvariant();
        return OfferedYesWords().Contains(c);
    }

    /// <summary>1.2.7 (T3b): the upper case yes words and letters of IsOfferedYes in this session's language.</summary>
    internal static HashSet<string> OfferedYesWords() => OfferedYesWords(Loc.Get(YesKey), Loc.Get(YesNoPromptKey));

    private const string YesKey = "ui.yes";
    private const string YesNoPromptKey = "ui.yn_prompt";

    /// <summary>1.2.7 (T5): the yes words and letters from the two texts Loc.Get gave for ui.yes and
    /// ui.yn_prompt. A key missing in the session's language falls back to English; a key missing in every
    /// language comes back as the key itself, and that text is skipped, so the key's own letters (the U
    /// of "ui.yes") never become a yes. With both missing nothing is a yes.</summary>
    internal static HashSet<string> OfferedYesWords(string yesText, string promptText)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        string prompt = promptText == YesNoPromptKey ? "" : promptText;
        int open = prompt.IndexOf('(');
        int slash = open >= 0 ? prompt.IndexOf('/', open + 1) : -1;
        var sources = new List<string>();
        if (yesText != YesKey) sources.Add(yesText);
        if (slash > open) sources.Add(prompt.Substring(open + 1, slash - open - 1));
        foreach (var source in sources)
            foreach (var part in source.Split('='))
            {
                string word = part.Trim().ToUpperInvariant();
                if (word.Length == 0) continue;
                words.Add(word);
                words.Add(WithoutAccents(word));
                words.Add(word.Substring(0, 1));
            }
        return words;
    }

    /// <summary>An upper case word with its Latin-1 accented vowels made plain (SÍ and SÌ read SI). Done by
    /// hand: the game runs with invariant globalization, where string normalization does not strip accents.</summary>
    private static string WithoutAccents(string upper)
    {
        var chars = upper.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            chars[i] = chars[i] switch
            {
                >= '\u00C0' and <= '\u00C5' => 'A',
                >= '\u00C8' and <= '\u00CB' => 'E',
                >= '\u00CC' and <= '\u00CF' => 'I',
                >= '\u00D2' and <= '\u00D6' => 'O',
                >= '\u00D9' and <= '\u00DC' => 'U',
                _ => chars[i],
            };
        return new string(chars);
    }

    /// <summary>
    /// v0.65.1: Short human-readable weapon-class tag (One-Handed / Two-Handed /
    /// Shield / Buckler / Tower Shield / Off-Hand) for item displays, so players
    /// can tell a weapon's handedness and spot shields WITHOUT equipping it
    /// (player request: "impossible to find out if it's 1H or 2H without trying
    /// it on"). Shield detection is robust -- WeaponType OR shield stats OR name,
    /// mirroring the combat-side HasShieldEquipped logic -- so a buckler that an
    /// older buggy load mis-typed as a 1H weapon still reads as a shield here.
    /// Returns "" for non-weapon items (armor / accessories), so callers can
    /// invoke it unconditionally. For loot Items (no WeaponType field), the caller
    /// resolves weaponType via InferWeaponType ONLY when Type == Weapon (that
    /// inferer defaults to Sword on unknown names, so it must not run on armor).
    /// </summary>
    public static string GetWeaponClassTag(string name, WeaponType weaponType, WeaponHandedness handedness, int shieldBonus, int blockChance, bool shortForm = false)
    {
        name ??= "";

        bool isShield = weaponType == WeaponType.Shield
            || weaponType == WeaponType.Buckler
            || weaponType == WeaponType.TowerShield
            || shieldBonus > 0 || blockChance > 0
            || ShopItemGenerator.LooksLikeShieldByName(name);
        if (isShield)
        {
            return ShopItemGenerator.InferShieldType(name) switch
            {
                WeaponType.Buckler => Loc.Get("equip.class_buckler"),
                WeaponType.TowerShield => Loc.Get("equip.class_tower_shield"),
                _ => Loc.Get("equip.class_shield"),
            };
        }

        WeaponHandedness eff = handedness;
        if (eff == WeaponHandedness.None)
        {
            if (weaponType == WeaponType.None) return ""; // not a weapon
            eff = ShopItemGenerator.InferHandedness(weaponType);
        }
        return eff switch
        {
            // v1.2.5: the equipment and backpack rows use the short form ("1H", "2H"); screen reader mode the words
            WeaponHandedness.TwoHanded => Loc.Get(shortForm && !ScreenReaderMode ? "equip.class_short.two_handed" : "equip.class_two_handed"),
            WeaponHandedness.OneHanded => Loc.Get(shortForm && !ScreenReaderMode ? "equip.class_short.one_handed" : "equip.class_one_handed"),
            WeaponHandedness.OffHandOnly => Loc.Get("equip.class_off_hand"),
            _ => "",
        };
    }

    /// <summary>
    /// Returns the localized subject pronoun ("She"/"He" in English, "Elle"/"Il"
    /// in French, empty in pro-drop languages like Hungarian / Spanish / Italian
    /// where the verb conjugation carries the subject). Use for filling `{0}`
    /// arguments in narrative loc keys; pair with the `CleanFormat` helper to
    /// strip the leading whitespace that an empty substitution leaves behind.
    /// </summary>
    public static string GetLocalizedSubjectPronoun(CharacterSex sex)
    {
        string key = sex == CharacterSex.Female ? "ui.pronoun_subject_female" : "ui.pronoun_subject_male";
        return Loc.Get(key);
    }

    /// <summary>
    /// Returns the localized capitalized subject pronoun. Same semantics as
    /// `GetLocalizedSubjectPronoun` -- both helpers point at the same loc keys
    /// since the capitalized form is the natural sentence-initial form.
    /// </summary>
    public static string GetLocalizedSubjectPronounCap(CharacterSex sex) => GetLocalizedSubjectPronoun(sex);

    /// <summary>
    /// Returns the localized possessive pronoun ("her"/"his" in English, empty
    /// in languages where translators handled possession via article, noun
    /// suffix, or other grammatical means). Pair with `CleanFormat` to
    /// suppress the extra whitespace left by an empty substitution.
    /// </summary>
    public static string GetLocalizedPossessivePronoun(CharacterSex sex)
    {
        string key = sex == CharacterSex.Female ? "ui.pronoun_possessive_female" : "ui.pronoun_possessive_male";
        return Loc.Get(key);
    }

    /// <summary>
    /// Sanitizes a Loc.Get result that may contain leading whitespace or doubled
    /// spaces left by empty pronoun substitutions in pro-drop languages.
    /// Collapses runs of whitespace into a single space, strips leading
    /// whitespace, and capitalizes the first letter so sentences read naturally
    /// even when the leading `{0}` pronoun was empty.
    /// </summary>
    public static string CleanFormat(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return raw;
        // Capture any leading non-text decoration (asterisks, brackets, etc.)
        // so we can restore them after trimming. Only treat space + tab as
        // leading whitespace to clean.
        var collapsed = System.Text.RegularExpressions.Regex.Replace(raw, @"[ \t]{2,}", " ");
        var trimmed = collapsed.TrimStart(' ', '\t');
        if (trimmed.Length > 0 && char.IsLower(trimmed[0]))
            trimmed = char.ToUpper(trimmed[0]) + trimmed.Substring(1);
        return trimmed;
    }

    /// <summary>
    /// v0.65.0: safe capitalize-first-letter. Returns the input unchanged when
    /// null or empty. Guards the pro-drop-language case: GetLocalizedSubjectPronoun
    /// / GetLocalizedPossessivePronoun return "" for hu/es/it, so the manual
    /// idioms `s.Substring(0,1).ToUpper() + s.Substring(1)` and
    /// `s.ToUpperInvariant()[0] + s.Substring(1)` threw "Index and length must
    /// refer to a location within the string" on the empty pronoun (reported via
    /// the intimate-encounter flow in a Hungarian session).
    /// </summary>
    public static string CapitalizeFirst(string? s)
    {
        if (string.IsNullOrEmpty(s)) return s ?? "";
        return char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    /// <summary>
    /// Best-effort: takes a class-enum's string form ("Cleric", "MysticShaman"),
    /// parses back to enum, and returns the localized display name. Used by
    /// display sites that only have the string (e.g. SaveInfo.ClassName from
    /// the backend). Returns the input string unchanged if it doesn't parse
    /// to a known enum.
    /// </summary>
    public static string GetLocalizedClassNameFromString(string? enumName)
    {
        if (string.IsNullOrEmpty(enumName)) return "";
        if (System.Enum.TryParse<CharacterClass>(enumName, ignoreCase: true, out var cls))
            return GetLocalizedClassName(cls);
        return enumName!;
    }

    // v0.62.1 (player report Lv.15 Dwarf Barbarian): the game was emitting hardcoded
    // "A {name}" in encounter messages regardless of whether the noun started with a
    // vowel ("A Ooze", "A Imp", "A Ossuary Priest"). Old MUDs handled this with a
    // 1-line consonant/vowel switch; we now do the same plus the standard English
    // exceptions (silent-h vs aspirated-h, yu-sound consonant-initial like "user").
    //
    // English-only. Spanish / French / Italian / Hungarian have their own article
    // rules (gender-keyed un/una/un/uno, vowel-keyed a/az) so the localized
    // templates carry whatever article is correct for that language; this helper
    // returns just the noun untouched for non-English sessions and lets the template
    // do its job. See ArticulateForLanguage below for the locale-aware caller.

    private static readonly System.Collections.Generic.HashSet<char> EnglishVowels =
        new() { 'a', 'e', 'i', 'o', 'u', 'A', 'E', 'I', 'O', 'U' };

    /// <summary>
    /// Returns the English indefinite article ("a" / "an" or "A" / "An") for the
    /// given noun. Handles the standard English exceptions: silent-h words
    /// ("honest", "hour", "honor", "heir", "herb") get "an"; yu-sound initials
    /// ("user", "uniform", "universe", "European", "one") get "a"; bare consonant
    /// abbreviations starting with a vowel-sound letter ("F", "H", "L", "M", "N",
    /// "R", "S", "X") are not currently special-cased because monster / class
    /// names don't include them. Returns empty string for null / empty input.
    /// </summary>
    public static string GetIndefiniteArticle(string? noun, bool capitalize = true)
    {
        if (string.IsNullOrWhiteSpace(noun)) return "";

        // Strip leading whitespace and markup before reading the first letter.
        // Color codes like "[red]Ooze[/]" start with '[' so we want the 'O' that
        // follows. ToLowerInvariant() makes vowel/exception checks cheap.
        string trimmed = noun.TrimStart();
        // Skip past leading "[...]" markup wrapper if present.
        if (trimmed.Length > 0 && trimmed[0] == '[')
        {
            int closeIdx = trimmed.IndexOf(']');
            if (closeIdx >= 0 && closeIdx < trimmed.Length - 1)
                trimmed = trimmed.Substring(closeIdx + 1);
        }
        if (trimmed.Length == 0) return capitalize ? "A" : "a";

        string lower = trimmed.ToLowerInvariant();
        char first = lower[0];

        // Silent-h exceptions: "an honest mistake", "an hour", "an honor", "an heir",
        // "an herb" (US English). Keep the list small and exact — words that START
        // with these prefixes only.
        string[] silentH = { "honest", "hour", "honor", "honour", "heir", "herb" };
        foreach (var sh in silentH)
        {
            if (lower.StartsWith(sh)) return capitalize ? "An" : "an";
        }

        // Yu-sound exceptions: "a user", "a uniform", "a unicorn", "a universe",
        // "a European", "a one-eyed bandit", "a ouija" (rare). Vowel-initial but
        // the sound is consonant-y.
        string[] yuConsonant = { "user", "uniform", "uni", "europ", "one", "ouija", "use", "ewe" };
        foreach (var yc in yuConsonant)
        {
            if (lower.StartsWith(yc)) return capitalize ? "A" : "a";
        }

        // Default: vowel letter -> "an", consonant letter -> "a".
        if (EnglishVowels.Contains(first))
            return capitalize ? "An" : "an";
        return capitalize ? "A" : "a";
    }

    /// <summary>
    /// Locale-aware noun + article composition. In English, returns
    /// "{article} {noun}" with the correct a / an / A / An. In other languages,
    /// returns the noun unchanged so the localized template's own article
    /// (un / una / az / a / etc.) stays in charge. Use at the C# call site
    /// instead of baking "A " into the loc template.
    /// </summary>
    public static string ArticulateForLanguage(string? noun, bool capitalize = true)
    {
        if (string.IsNullOrEmpty(noun)) return "";
        if (Language == "en" || string.IsNullOrEmpty(Language))
            return $"{GetIndefiniteArticle(noun, capitalize)} {noun}";
        return noun!;
    }

    // Race Descriptions for Character Creation
    public static readonly Dictionary<CharacterRace, string> RaceDescriptions = new()
    {
        [CharacterRace.Human] = "a humble Human",
        [CharacterRace.Hobbit] = "a loyal Halfling", 
        [CharacterRace.Elf] = "a graceful Elf",
        [CharacterRace.HalfElf] = "an allround Half-Elf",
        [CharacterRace.Dwarf] = "a stubborn Dwarf",
        [CharacterRace.Troll] = "a stinking Troll",
        [CharacterRace.Orc] = "an ill-mannered Orc",
        [CharacterRace.Gnome] = "a willful Gnome",
        [CharacterRace.Gnoll] = "a puny Gnoll",
        [CharacterRace.Mutant] = "a weird Mutant"
    };

    // Physical Appearance Options (Pascal appearance system)
    public static readonly string[] EyeColors = {
        "", "Brown", "Blue", "Green", "Hazel", "Gray"  // 1-5 in Pascal
    };

    public static readonly string[] HairColors = {
        "", "Black", "Brown", "Red", "Blond", "Dark", "Light", "Auburn", "Golden", "Silver", "White"  // 1-10 in Pascal
    };

    public static readonly string[] SkinColors = {
        "", "Very Dark", "Dark", "Tanned", "Brownish", "Green", "Grayish", "Bronze", "Pale", "Fair", "Very Fair"  // 1-10 in Pascal
    };

    // Forbidden Character Names (Pascal validation)
    public static readonly string[] ForbiddenNames = {
        "SYSOP", "COMPUTER", "COMPUTER1", "COMPUTER2", "COMPUTER3", "COMPUTER4", "COMPUTER5"
    };

    // v1.2.5: the race and class help screens are Loc keys (creation.help.*), drawn by
    // CharacterCreationSystem.RaceHelpRows and ClassHelpRows.

    // Invalid Race/Class Combinations (Pascal validation + expanded restrictions)
    // Based on racial attributes and common-sense fantasy archetypes
    public static readonly Dictionary<CharacterRace, CharacterClass[]> InvalidCombinations = new()
    {
        // Humans can be anything except race-locked classes
        [CharacterRace.Human] = new[] { CharacterClass.MysticShaman },

        // Hobbits: Small folk - too small for berserker rage; no tribal shamanism
        [CharacterRace.Hobbit] = new[] { CharacterClass.Barbarian, CharacterClass.MysticShaman },

        // Elves: Graceful and magical - poor at brute force classes; no tribal shamanism
        [CharacterRace.Elf] = new[] { CharacterClass.Barbarian, CharacterClass.MysticShaman },

        // Half-Elves: Versatile like humans except race-locked classes
        [CharacterRace.HalfElf] = new[] { CharacterClass.MysticShaman },

        // Dwarves: Strong but stubborn, distrust magic - no pure casters; no tribal shamanism
        [CharacterRace.Dwarf] = new[] { CharacterClass.Magician, CharacterClass.Sage, CharacterClass.MysticShaman },

        // Trolls: Massive brutes, too stupid for magic or finesse
        [CharacterRace.Troll] = new[] {
            CharacterClass.Paladin, CharacterClass.Magician, CharacterClass.Sage,
            CharacterClass.Cleric, CharacterClass.Alchemist, CharacterClass.Bard,
            CharacterClass.Assassin, CharacterClass.Jester
        },

        // Orcs: Aggressive fighters, limited magical ability
        [CharacterRace.Orc] = new[] {
            CharacterClass.Paladin, CharacterClass.Magician, CharacterClass.Sage,
            CharacterClass.Bard
        },

        // Gnomes: Small and clever - too small for berserker rage; no tribal shamanism
        [CharacterRace.Gnome] = new[] { CharacterClass.Barbarian, CharacterClass.MysticShaman },

        // Gnolls: Pack hunters, limited intellect
        [CharacterRace.Gnoll] = new[] {
            CharacterClass.Paladin, CharacterClass.Magician, CharacterClass.Sage,
            CharacterClass.Cleric, CharacterClass.Alchemist
        },

        // Mutants: Unpredictable - can be anything except race-locked tribal classes
        [CharacterRace.Mutant] = new[] { CharacterClass.MysticShaman }
    };

    // Restriction reasons for player feedback
    public static readonly Dictionary<CharacterRace, string> RaceRestrictionReasons = new()
    {
        [CharacterRace.Human] = "Humans lack the primal connection to the spirit world needed for tribal shamanism.",
        [CharacterRace.Hobbit] = "Halflings are too small for the berserker's brutal raging combat style, and lack the primal connection for shamanism.",
        [CharacterRace.Elf] = "Elves find brute-force fighting distasteful, and their refined magic traditions are incompatible with primal shamanism.",
        [CharacterRace.HalfElf] = "Half-Elves lack the primal connection to the spirit world needed for tribal shamanism.",
        [CharacterRace.Dwarf] = "Dwarves distrust arcane magic, preferring steel to spells, and lack the primal connection for shamanism.",
        [CharacterRace.Troll] = "Trolls lack the intelligence and discipline for most classes.",
        [CharacterRace.Orc] = "Orcs lack the discipline for knightly codes, arcane study, or artistic performance.",
        [CharacterRace.Gnome] = "Gnomes are too small for the berserker's brutal raging combat style, and lack the primal connection for shamanism.",
        [CharacterRace.Gnoll] = "Gnolls lack the intellect for complex magic or holy devotion.",
        [CharacterRace.Mutant] = "Mutants' chaotic nature is incompatible with the ancestral traditions of tribal shamanism."
    };

    // NG+ Prestige Classes — set for quick lookup
    public static readonly HashSet<CharacterClass> PrestigeClasses = new()
    {
        CharacterClass.Tidesworn,
        CharacterClass.Wavecaller,
        CharacterClass.Cyclebreaker,
        CharacterClass.Abysswarden,
        CharacterClass.Voidreaver
    };

    // Prestige class descriptions for character creation
    public static readonly Dictionary<CharacterClass, string> PrestigeClassDescriptions = new()
    {
        [CharacterClass.Tidesworn] = "The Ocean's divine shield. Channel primordial waters as a holy tank and healer.",
        [CharacterClass.Wavecaller] = "Conductor of the Ocean's harmonics. Amplify allies with powerful buffs and healing.",
        [CharacterClass.Cyclebreaker] = "Reality manipulator who exploits the cycle's seams. Bend probability and time.",
        [CharacterClass.Abysswarden] = "Warden of the Old Gods' prisons. Siphon divine corruption as weapon and sustain.",
        [CharacterClass.Voidreaver] = "Consumer of the void between cycles. Sacrifice your own life force for devastating power."
    };

    /// <summary>
    /// Returns true if a CharacterClass is an NG+ prestige class.
    /// </summary>
    public static bool IsPrestigeClass(CharacterClass c) => PrestigeClasses.Contains(c);

    #endregion

    // ═══════════════════════════════════════════════════════════════
    // DAILY MAINTENANCE SYSTEM CONSTANTS (Pascal MAINT.PAS)
    // ═══════════════════════════════════════════════════════════════
    
    // Daily Player Processing (Pascal maintenance formulas)
    public const int DailyDungeonFights = 10;           // Daily dungeon fights reset
    public const int DailyPlayerFights = 3;             // Daily player fights reset
    public const int DefaultTeamFights = 2;               // Daily team fights reset
    public const int DailyThiefAttempts = 3;            // Daily thief attempts reset
    public const int DailyBrawls = 3;                   // Daily brawl attempts reset
    public const int DailyAssassinAttempts = 3;         // Daily assassin attempts reset
    public const int DefaultBardSongs = 5;                // Daily bard songs reset
    public const int AssassinThiefBonus = 2;              // Extra thief attempts for assassins
    
    // Gauntlet Challenge (v0.40.3)
    public const int GauntletMinLevel = 5;
    public const int GauntletWaveCount = 10;
    // v0.60.11: entry fee scales quadratically with level so endgame players actually
    // feel the cost. Pre-fix was linear `100 * level` -> Lv 100 = 10,000g (trivial). New
    // formula `level^2 * 10` -> Lv 5 = 250g, Lv 20 = 4,000g, Lv 50 = 25,000g, Lv 100 = 100,000g.
    public const int GauntletEntryFeeQuadraticCoefficient = 10;
    public const int GauntletGoldPerWavePerLevel = 50;       // Per-wave reward = 50 * level
    public const int GauntletXPPerWave = 25;                 // Base XP multiplier per wave
    public const int GauntletChampionGoldPerLevel = 500;     // Wave 10 bonus = 500 * level
    public const int GauntletChampionXPPerLevel = 250;       // Wave 10 XP bonus
    public const float GauntletHealBetweenWaves = 0.20f;     // 20% MaxHP heal between waves
    // v0.60.11: Gauntlet loss now has a 25% chance of being a real death (resurrection
    // consumed, normal death path). The other 75% is the legacy drag-out outcome but
    // with new penalties: 5% of current XP lost + any Fame earned this run is forfeited
    // + an extra -5 Fame on top.
    public const int GauntletDeathChancePercent = 25;
    public const float GauntletDragoutXPLossPercent = 0.05f;
    public const int GauntletDragoutFameLossPenalty = 5;
    public const float GauntletManaRestoreBetweenWaves = 0.15f; // 15% MaxMana between waves

    // PvP Arena Configuration
    public const int MaxPvPAttacksPerDay = 5;           // Maximum PvP attacks per day
    public const int MinPvPLevel = 5;                   // Minimum level to enter the arena
    public const double PvPGoldStealPercent = 0.10;     // 10% of loser's gold on hand
    public const int PvPLevelRangeLimit = 20;           // Can't attack someone more than 20 levels different
    public const long PvPMinXPReward = 25;              // Minimum XP reward for PvP win
    public const long PvPMaxXPReward = 5000;            // Maximum XP reward for PvP win
    // v0.60.0 alpha balance review: defender shield. After ANY PvP loss, the
    // defender is immune from all attackers until either (a) the daily reset,
    // or (b) the defender logs in next. Stops the spam-target pattern (alpha
    // had vazren attacked 19 times, 3.16M gold lost). Lets a victim regroup,
    // re-equip, or just have agency before being farmed again.
    // Alt accounts caught stealing gold are capped to this much per attack.
    // Stops the alt-as-gold-mule strategy (alts dealt 25 attacks for 141k
    // gold in alpha, no level penalty).
    // v1.1.7: what one PvP fight can move into the winner's purse, whoever the winner is: the ten
    // percent steal and the equipment salvage together, by the recipient's level (council, starting
    // value). 195,000 at level 39, 500,000 at level 100. The alt cap below stays layered under it.
    public const long PvPGoldPerFightCapPerLevel = 5000;
    public static long PvPGoldPerFightCap(int recipientLevel) => PvPGoldPerFightCapPerLevel * Math.Max(1, recipientLevel);
    public const long PvPAltGoldStealBase = 1000;
    public const long PvPAltGoldStealPerLevel = 100;

    // Daily Limits and Resets (Pascal daily parameter resets)
    public const int DailyResetHourEastern = 19;          // 7 PM Eastern Time — online mode daily reset
    public const int DailyDarknessReset = 6;              // Daily darkness deeds reset
    public const int DailyChivalryReset = 6;              // Daily chivalry deeds reset
    public const int MaxMentalStability = 100;            // Maximum mental stability
    
    // Healing Potion Maintenance (Pascal healing potion spoilage)
    public const float HealingSpoilageRate = 0.5f;        // 50% of overage spoils per day
    public const int MinHealingSpoilage = 2;               // Minimum spoilage threshold
    
    // BBS Idle Timeout (auto-disconnect inactive callers)
    public const int DefaultBBSIdleTimeoutMinutes = 15;   // Default idle timeout for BBS door mode
    public const int MinBBSIdleTimeoutMinutes = 1;        // Minimum configurable idle timeout
    public const int MaxBBSIdleTimeoutMinutes = 60;       // Maximum configurable idle timeout

    // Player Activity and Cleanup (Pascal inactivity system)
    public const int DefaultInactivityDays = 30;          // Days before deletion consideration
    public const int MinInactivityDays = 15;              // Minimum inactivity setting
    public const int MaxInactivityDays = 999;             // Maximum inactivity setting
    
    // Bank and Economic Maintenance (Pascal bank system)
    public const int DefaultBankInterest = 3;             // Pascal's rate, kept only in the world save; 1.3.10 (P10): nothing pays it (the bank pays BankLocation.DailyInterestRate)
    public const int MinBankInterest = 1;                 // Minimum interest rate
    public const int MaxBankInterest = 15;                // Maximum interest rate
    
    // Royal System Maintenance (Pascal king system daily resets)
    public const int DailyPrisonSentences = 4;            // King's daily prison sentences
    public const int DailyExecutions = 3;                 // King's daily executions
    public const int DefaultMaxNewQuests = 5;             // Max new royal quests per day
    public const int DefaultMarryActions = 3;             // Max royal marriage actions per day
    public const int DefaultWolfFeeding = 2;              // Max children to wolves per day
    public const int DefaultRoyalAdoptions = 3;           // Max royal adoptions per day
    
    // Mail System Constants (Pascal MAIL.PAS)
    public const int MaxMailRecords = 65500;              // Maximum mail database size
    public const int DefaultMaxMailDays = 30;             // Days before mail expires
    
    // Mail Request Types (Pascal mailrequest_ constants)
    public const byte MailRequestNothing = 0;
    public const byte MailRequestBirthday = 1;
    public const byte MailRequestChildBorn = 2;
    public const byte MailRequestChildDepressed = 3;
    public const byte MailRequestChildPoisoned = 4;
    public const byte MailRequestRoyalGuard = 5;
    public const byte MailRequestMarriage = 6;
    public const byte MailRequestNews = 7;
    public const byte MailRequestSystem = 8;
    
    // Birthday Gift Types (Pascal birthday system)
    public const int BirthdayExperienceGift = 1000;       // Experience gift amount
    public const int BirthdayLoveGift = 5;                // Love gift: a lasting Charisma grant (1.2.0: was 500, lost at the next fight)
    public const int BirthdayChildGift = 1;               // Adoption gift
    
    // Blood Moon Event (v0.52.0)
    public const int BloodMoonCycleDays = 30;              // Every 30 in-game days
    public const double BloodMoonMonsterBuff = 1.5;        // Monsters 50% stronger
    public const double BloodMoonXPMultiplier = 2.0;       // 2x XP
    public const double BloodMoonGoldMultiplier = 3.0;     // 3x gold

    // Random Event Chances (Pascal random event system)
    public const float DailyEventChance = 0.15f;          // 15% chance for daily random event
    public const float WeeklyEventChance = 1.0f;          // 100% chance for weekly events
    public const float MonthlyEventChance = 1.0f;         // 100% chance for monthly events
    public const float FlavorTextChance = 0.7f;           // 70% chance for daily flavor text
    
    // Maintenance Configuration Indices (Pascal cfg file indices)
    public const int CFG_DUNGEON_FIGHTS = 6;              // Config index for dungeon fights
    public const int CFG_PLAYER_FIGHTS = 40;              // Config index for player fights  
    public const int CFG_BANK_INTEREST = 41;              // Config index for bank interest
    public const int CFG_INACTIVITY_DAYS = 7;             // Config index for inactivity days
    public const int CFG_TEAM_FIGHTS = 13;                // Config index for team fights
    public const int CFG_TOWN_POT = 89;                   // Config index for town pot value
    public const int CFG_RESURRECTION = 68;               // Config index for resurrection
    public const int CFG_MAX_TIME = 87;                   // Config index for max time
    
    // System Maintenance Flags (Pascal maintenance control)
    public const string MaintenanceFlagFile = "MAINT.FLG"; // Maintenance lock file
    public const string MaintenanceDateFile = "DATE.DAT";            // Date tracking file
    public const int MaintenanceLockDelay = 50;           // Delay between lock attempts
    public const int MaxMaintenanceLockTries = 150;       // Maximum lock attempts

    // ═══════════════════════════════════════════════════════════════
    // SAVE SYSTEM CONSTANTS
    // ═══════════════════════════════════════════════════════════════
    
    // Save file versioning
    public const int SaveVersion = 1;                     // Current save format version
    public const int MinSaveVersion = 1;                  // Minimum compatible save version
    
    // Auto-save settings
    public const int DefaultAutoSaveIntervalMinutes = 5;  // Default auto-save interval
    public const bool DefaultAutoSaveEnabled = true;      // Auto-save enabled by default
    
    // Save file limits
    public const int MaxSaveFiles = 100;                  // Maximum save files to keep
    public const int MaxBackupFiles = 5;                  // Maximum backup files per save
    public const long MaxSaveFileSize = 50 * 1024 * 1024; // 50MB max save file size
    
    // Daily cycle system defaults (enum defined in SaveDataStructures.cs)
    public const int DefaultDailyCycleModeInt = 5; // Endless = 5 (no turn limits)
    public const int SessionBasedTurns = TurnsPerDay;      // Full turns for session-based
    public const int AcceleratedTurnsDivisor = 6;         // Divide turns for accelerated modes
    public const int EndlessModeMinTurns = 50;             // Minimum turns before boost in endless mode
    public const int EndlessModeBoostAmount = 25;         // Turn boost amount in endless mode

    // ═══════════════════════════════════════════════════════════════
    // QUEST SYSTEM CONSTANTS (Pascal PLYQUEST.PAS & RQUESTS.PAS)
    // ═══════════════════════════════════════════════════════════════
    
    // Quest Database Limits (Pascal quest file handling)
    public const int MaxQuestsAllowed = 65000;             // Maximum quests in database
    public const int MaxQuestMonsters = 10;                // Maximum monsters per quest (global_maxmon)
    public const int MaxActiveQuests = 5;                  // Maximum active quests per player
    public const int MaxCompletedQuests = 3;               // Maximum quest completions per day
    public const int MaxQuestsPerDay = 3;                  // Maximum quests claimable per day
    public const int MaxAvailableQuestsShown = 10;          // Maximum quests shown in Quest Hall (deduplicated)
    
    // Quest Creation Limits (Pascal royal quest limits)
    public const int QuestMaxNewQuests = 5;              // Daily new quest limit for kings
    public const int MinQuestLevel = 1;                    // Minimum level for quest participation
    public const int MaxQuestLevel = 9999;                 // Maximum level for quest participation
    public const int DefaultQuestDays = 7;                 // Default days to complete quest
    public const int MinQuestDays = 1;                     // Minimum days to complete
    public const int MaxQuestDays = 30;                    // Maximum days to complete
    
    // Quest Difficulty Levels (Pascal difficulty system)
    public const byte QuestDifficultyEasy = 1;             // Easy quest difficulty
    public const byte QuestDifficultyMedium = 2;           // Medium quest difficulty  
    public const byte QuestDifficultyHard = 3;             // Hard quest difficulty
    public const byte QuestDifficultyExtreme = 4;          // Extreme quest difficulty
    
    // Quest Reward Levels (Pascal reward system)
    public const byte QuestRewardNone = 0;                 // No reward
    public const byte QuestRewardLow = 1;                  // Low reward level
    public const byte QuestRewardMedium = 2;               // Medium reward level
    public const byte QuestRewardHigh = 3;                 // High reward level
    
    // Quest Experience Rewards (rebalanced v0.41.4 — quests supplement grinding, not replace it)
    public const int QuestExpLowMultiplier = 40;           // level * 40 (low exp)
    public const int QuestExpMediumMultiplier = 200;       // level * 200 (medium exp)
    public const int QuestExpHighMultiplier = 400;         // level * 400 (high exp)

    // Quest Gold Rewards (rebalanced v0.41.4 — proportional reduction)
    public const int QuestGoldLowMultiplier = 500;         // level * 500 (low gold)
    public const int QuestGoldMediumMultiplier = 2000;     // level * 2000 (medium gold)
    public const int QuestGoldHighMultiplier = 4500;       // level * 4500 (high gold)
    
    // Quest Potion Rewards (Pascal healing potion rewards)
    public const int QuestPotionsLow = 50;                 // Low potion reward
    public const int QuestPotionsMedium = 100;             // Medium potion reward
    public const int QuestPotionsHigh = 200;               // High potion reward
    
    // Quest Darkness/Chivalry Rewards (Pascal alignment rewards)
    public const int QuestDarknessLow = 25;                // Low darkness reward
    public const int QuestDarknessMedium = 75;             // Medium darkness reward
    public const int QuestDarknessHigh = 110;              // High darkness reward
    public const int QuestChivalryLow = 25;                // Low chivalry reward
    public const int QuestChivalryMedium = 75;             // Medium chivalry reward
    public const int QuestChivalryHigh = 110;              // High chivalry reward
    
    // Quest Mail Types (Pascal mail integration)
    public const byte MailRequestQuestOffer = 9;           // Quest offer mail type
    public const byte MailRequestQuestComplete = 10;       // Quest completion mail type
    public const byte MailRequestQuestFailed = 11;         // Quest failure mail type
    
    // Quest Master Configuration (Pascal quest hall settings)
    public const string DefaultQuestMaster = "Pingon";     // Default quest master name
    public const string QuestHallLocation = "Quest Hall";  // Quest hall location name
    public const bool AllowKingToInitQuests = true;        // Allow kings to create quests
    public const bool ForceQuests = false;                 // Allow forcing quests on players
    
    // Quest Monster Generation (Pascal monster quest setup)
    public const int MinQuestMonsters = 1;                 // Minimum monsters in quest
    public const int MaxQuestMonstersPerType = 20;         // Maximum of single monster type
    public const int QuestMonsterLevelVariance = 3;        // Monster level variance for quests
    
    // Quest Failure Penalties (Pascal quest failure system)
    public const int QuestFailureDarknessLoss = 50;        // Darkness lost on quest failure
    public const int QuestFailureChivalryLoss = 50;        // Chivalry lost on quest failure
    public const int QuestFailureGoldLoss = 1000;          // Gold lost on quest failure
    public const int QuestFailureExpLoss = 500;            // Experience lost on quest failure

    // News System Constants (Phase 17)
    // From Pascal global_nwfile and GENNEWS.PAS
    public const string NewsAsciiFile = ScoreDir + "NEWS.ASC";         // global_nwfileasc
    public const string NewsAnsiFile = ScoreDir + "NEWS.ANS";          // global_nwfileans
    public const string YesterdayNewsAsciiFile = ScoreDir + "YNEWS.ASC"; // global_ynwfileasc
    public const string YesterdayNewsAnsiFile = ScoreDir + "YNEWS.ANS";  // global_ynwfileans
    
    // Specialized News Files (GENNEWS.PAS categories)
    public const string MonarchNewsAsciiFile = ScoreDir + "MONARCHS.ASC"; // global_MonarchsASCI
    public const string MonarchNewsAnsiFile = ScoreDir + "MONARCHS.ANS";  // global_MonarchsANSI
    public const string GodsNewsAsciiFile = ScoreDir + "GODS.ASC";        // global_GodsASCI
    public const string GodsNewsAnsiFile = ScoreDir + "GODS.ANS";         // global_GodsANSI
    public const string MarriageNewsAsciiFile = ScoreDir + "MARRHIST.ASC"; // global_MarrHistASCI
    public const string MarriageNewsAnsiFile = ScoreDir + "MARRHIST.ANS";  // global_MarrHistANSI
    public const string BirthNewsAsciiFile = ScoreDir + "BIRTHIST.ASC";   // global_ChildBirthHistASCI
    public const string BirthNewsAnsiFile = ScoreDir + "BIRTHIST.ANS";    // global_ChildBirthHistANSI
    
    // News System Settings
    public const int MaxNewsLines = 1000;          // Maximum lines per news file before rotation
    public const int MaxNewsAge = 7;               // Days to keep news before archiving
    public const int MaxDailyNewsEntries = 500;    // Maximum news entries per day
    public const int NewsLineLength = 120;         // Maximum characters per news line
    public const string NewsTimeFormat = "HH:mm";  // Time format for news entries

    /// <summary>
    /// Format a date according to the player's date format preference.
    /// 0=MM/DD/YYYY (US), 1=DD/MM/YYYY (EU), 2=YYYY-MM-DD (ISO)
    /// </summary>
    public static string FormatDate(DateTime dt, int preference, bool includeTime = false)
    {
        string datePart = preference switch
        {
            1 => dt.ToString("dd/MM/yyyy"),
            2 => dt.ToString("yyyy-MM-dd"),
            _ => dt.ToString("MM/dd/yyyy")
        };
        return includeTime ? $"{datePart} {dt:HH:mm}" : datePart;
    }

    /// <summary>
    /// Format a short date (no year) according to the player's date format preference.
    /// </summary>
    public static string FormatShortDate(DateTime dt, int preference)
    {
        return preference switch
        {
            1 => dt.ToString("dd/MM"),
            2 => dt.ToString("MM-dd"),
            _ => dt.ToString("MM/dd")
        };
    }

    /// <summary>
    /// Get the news date format string for the player's preference.
    /// </summary>
    public static string GetNewsDateFormat(int preference)
    {
        return preference switch
        {
            1 => "dd/MM/yyyy HH:mm",
            2 => "yyyy-MM-dd HH:mm",
            _ => "MM/dd/yyyy HH:mm"
        };
    }
    
    // News Categories (Pascal newsy types)
    public enum NewsCategory
    {
        General = 0,        // General daily news (newsy function)
        Royal = 1,          // King/Queen announcements (generic_news royal)
        Marriage = 2,       // Marriage/divorce news (generic_news marriage)
        Birth = 3,          // Child birth announcements (generic_news birth)
        Holy = 4,           // God-related events (generic_news holy)
        System = 5          // System maintenance and events
    }
    
    // News Location Settings
    public const string DefaultNewsLocation = "Usurper Daily News";
    public const string NewsLocationGreeting = "Welcome to the Daily News!";
    public const string NewsLocationMenu = "Read";
    
    // News Menu Options
    public const string NewsMenuDaily = "D";           // Daily news
    public const string NewsMenuRoyal = "R";           // Royal announcements
    public const string NewsMenuMarriage = "M";        // Marriage/relationship news
    public const string NewsMenuBirth = "B";           // Birth announcements
    public const string NewsMenuHoly = "H";            // Holy/god news
    public const string NewsMenuYesterday = "Y";       // Yesterday's news
    public const string NewsMenuReturn = "Q";          // Return to main street
    
    // News File Headers
    public const string NewsHeaderDaily = "=== USURPER DAILY NEWS ===";
    public const string NewsHeaderRoyal = "=== ROYAL PROCLAMATIONS ===";
    public const string NewsHeaderMarriage = "=== MARRIAGE & RELATIONSHIP NEWS ===";
    public const string NewsHeaderBirth = "=== BIRTH ANNOUNCEMENTS ===";
    public const string NewsHeaderHoly = "=== HOLY NEWS & GOD EVENTS ===";
    public const string NewsHeaderYesterday = "=== YESTERDAY'S NEWS ===";
    
    // News Entry Prefixes (Pascal style)
    public const string NewsPrefixTime = "[{0}] ";     // Time prefix for entries
    public const string NewsPrefixDeath = "+ ";        // Death announcement
    public const string NewsPrefixBirth = "* ";        // Birth announcement
    public const string NewsPrefixMarriage = "<3 ";    // Marriage announcement
    public const string NewsPrefixDivorce = "X ";      // Divorce announcement
    public const string NewsPrefixRoyal = "# ";        // Royal announcement
    public const string NewsPrefixHoly = "! ";         // Holy event
    public const string NewsPrefixCombat = "x ";       // Combat event
    public const string NewsPrefixQuest = "> ";        // Quest event
    public const string NewsPrefixTeam = "^ ";         // Team/gang event
    public const string NewsPrefixPrison = "@ ";       // Prison event
    
    // Daily Maintenance News Settings
    public const bool RotateNewsDaily = true;          // Rotate news files during maintenance
    public const bool ArchiveOldNews = true;           // Keep archived news files
    public const string NewsArchivePrefix = "ARCH_";   // Prefix for archived news files
    
    // News Color Codes (Pascal ANSI color integration)
    public const string NewsColorDefault = "`2";       // Green text (config.textcol1)
    public const string NewsColorHighlight = "`5";     // Magenta text (config.textcol2)
    public const string NewsColorTime = "`3";          // Yellow text for timestamps
    public const string NewsColorPlayer = "`A";        // Bright green for player names
    public const string NewsColorRoyal = "`E";         // Bright yellow for royal
    public const string NewsColorHoly = "`9";          // Bright blue for holy
    public const string NewsColorDeath = "`4";         // Red for death
    public const string NewsColorBirth = "`6";         // Cyan for birth
    
    // Additional missing color constants for game systems
    public const string DeathColor = "`4";             // Red for death messages
    public const string TextColor = "`2";              // Default green text
    public const string ExperienceColor = "`B";        // Bright cyan for experience
    public const string CombatColor = "`C";            // Bright red for combat
    public const string HealColor = "`A";              // Bright green for healing
    public const string TauntColor = "`D";             // Bright magenta for taunts

    // v0.60.2: AoE class-ability taunts (Thundering Roar, Shield Wall Formation, Divine Mandate, Rage Challenge,
    // Undertow Stance, Abyssal Anchor) roll this percent chance per round to force the taunted monster onto
    // the tank. 75% means a tank with 100% taunt uptime still leaks ~25% of attacks to the rest of the party
    // each round, preserving threat without "invincible wall of flesh" gameplay. Basic [T] action and
    // Eternal Vigil cooldown stay at 100% (hard taunt).
    public const int SoftTauntStickChance = 75;

    // v0.60.5: per-IP registration rate limit. Stops "ban -> reregister -> repeat"
    // ban evasion. Banned players who try to make a 4th account from the same IP
    // within 24h get refused. Generous default — most legit households / shared
    // dorms / coffee shops won't see 3+ new players in a day.
    public const int MaxRegistrationsPerIpPer24h = 3;

    // 1.3.4: the shortest NEW password, one rule for registration (the MUD menu, the relay menu, Online Play and
    // RegisterPlayer), the in-game password change and the admin console reset. A login never checks the length,
    // so a shorter password set before 1.3.4 still works.
    public const int MinPasswordLength = 8;

    // 1.3.4: password reset and email requests the game writes for one address in one hour (mail_requests rows)
    public const int MailRequestsPerIpPerHour = 5;
    public const string GoldColor = "`E";              // Bright yellow for gold
    public const string LocationColor = "`9";          // Bright blue for locations
    public const string EmptyColor = "`8";             // Gray for empty slots
    public const string EnemyColor = "`4";             // Red for enemies
    public const string WinnerColor = "`A";            // Bright green for winners
    public const string DamageColor = "`C";            // Bright red for damage
    public const string StatusColor = "`3";            // Yellow for status
    public const string SessionColor = "`B";           // Bright cyan for sessions
    public const string ControllerColor = "`5";        // Magenta for controllers
    public const string CardColor = "`6";              // Cyan for cards
    public const string FightColor = "`C";             // Bright red for fights

    // Location constants
    public const int NewsLocationId = 50;              // Location ID for news reading
    public const string NewsLocationName = "News Stand"; // Display name for location

    // Additional missing constants for system compatibility
    public const bool ClassicMode = false;       // Classic mode toggle
    public const int NPCBelievers = 50;          // NPC believers system

    // Terminal display constants
    public static readonly string DefaultColor = "white";
    public static readonly string HighlightColor = "yellow"; 
    public static readonly string ErrorColor = "red";
    public static readonly string SuccessColor = "green";
    public static readonly string WarningColor = "orange";
    public static readonly string InfoColor = "cyan";
    public static readonly string DescColor = "gray";  // Description text color
    
    // Player interaction constants
    public static readonly int MaxChatLength = 255;
    public static readonly int MaxNameLength = 30;
}

/// <summary>
/// Character class starting attributes structure
/// Based on Pascal USERHUNC.PAS class case statements
/// </summary>
public class CharacterAttributes
{
    public int HP { get; set; }
    public int Strength { get; set; }
    public int Defence { get; set; }
    public int Stamina { get; set; }
    public int Agility { get; set; }
    public int Charisma { get; set; }
    public int Dexterity { get; set; }
    public int Wisdom { get; set; }
    public int Intelligence { get; set; }
    public int Constitution { get; set; }
    public int Mana { get; set; }
    public int MaxMana { get; set; }
}

/// <summary>
/// Character race bonuses and physical appearance data
/// Based on Pascal USERHUNC.PAS race case statements
/// </summary>
public class RaceAttributes
{
    public int HPBonus { get; set; }
    public int StrengthBonus { get; set; }
    public int DefenceBonus { get; set; }
    public int StaminaBonus { get; set; }
    public int MinAge { get; set; }
    public int MaxAge { get; set; }
    public int MinHeight { get; set; }
    public int MaxHeight { get; set; }
    public int MinWeight { get; set; }
    public int MaxWeight { get; set; }
    public int SkinColor { get; set; }  // Fixed skin color for most races, 0 for random (mutants)
    public int[] HairColors { get; set; } = Array.Empty<int>(); // Possible hair colors for race
}

/// <summary>
/// Game locations for auto-probe system (from Pascal)
/// </summary>
public enum Places
{
    NoWhere,
    MainStreet,
    Slottet,        // Castle
    Inn,
    Dormy,          // Dormitory
    Prison,
    UmanCave,
    AtHome,
    WeaponShop = 15,
    MagicShop = 16,
    
    // Placeholder locations for future implementation
    ArmorShop = 20,
}

/// <summary>
/// Pascal location constants - exact match with CMS.PAS onloc_ constants
/// </summary>
public enum GameLocation
{
    NoWhere = 0,
    MainStreet = 1,      // onloc_mainstreet
    TheInn = 2,          // onloc_theinn  
    DarkAlley = 3,       // onloc_darkalley (outside the shady shops)
    Church = 4,          // onloc_church
    WeaponShop = 5,      // onloc_weaponshop
    Master = 6,          // onloc_master (level master)
    MagicShop = 7,       // onloc_magicshop
    Dungeons = 8,        // onloc_dungeons
    DeathMaze = 9,       // onloc_deathmaze
    MadMage = 17,        // onloc_madmage (groggo's shop)
    ArmorShop = 18,      // onloc_armorshop
    Bank = 19,           // onloc_bank
    ReportRoom = 20,     // onloc_reportroom
    Healer = 21,         // onloc_healer
    AuctionHouse = 22,   // onloc_auctionhouse (was Marketplace)
    FoodStore = 23,      // onloc_foodstore
    PlayerMarket = 24,   // onloc_plymarket
    Recruit = 25,        // onloc_recruit (hall of recruitment)
    Dormitory = 26,      // onloc_dormitory
    AnchorRoad = 27,     // onloc_anchorroad
    Orbs = 28,           // onloc_orbs (orbs bar)
    BobsBeer = 31,       // onloc_bobsbeer (Bob's Beer Hut)
    Alchemist = 32,      // onloc_alchemist
    Steroids = 33,       // onloc_steroids (Lizard's Training Center)
    Drugs = 34,          // onloc_drugs
    Darkness = 35,       // onloc_darkness
    Whores = 36,         // onloc_whores
    Gigolos = 38,        // onloc_gigolos
    OutsideInn = 39,     // onloc_outsideinn
    TeamCorner = 41,     // onloc_teamcorner
    Gym = 42,           // UNUSED - Gym removed (doesn't fit single-player endless format)
    LoveCorner = 77,    // love corner location same as constant above
    Temple = 47,         // onloc_temple (altar of the gods)
    BountyRoom = 44,     // onloc_bountyroom
    QuestHall = 75,      // onloc_questhall
    
    // Castle locations
    Castle = 70,         // onloc_castle (royal castle)
    RoyalMail = 71,      // onloc_royalmail
    CourtMage = 72,      // onloc_courtmage
    WarChamber = 73,     // onloc_warchamber
    QuestMaster = 74,    // onloc_questmaster
    RoyalOrphanage = 77, // onloc_royorphanag
    GuardOffice = 80,    // onloc_guardoffice
    OutsideCastle = 81,  // onloc_outcastle
    
    // Prison locations
    Prison = 90,         // onloc_prison
    Prisoner = 91,       // onloc_prisoner (in cell)
    PrisonerOpen = 92,   // onloc_prisonerop (cell door open)
    PrisonerExecution = 93, // onloc_prisonerex
    PrisonWalk = 94,     // onloc_prisonwalk (outside prison)
    PrisonBreak = 95,    // onloc_prisonbreak
    ChestLoot = 96,      // onloc_chestloot
    
    // Relationship locations
    LoveStreet = 200,    // onloc_lovestreet
    Home = 201,          // onloc_home
    Nursery = 202,       // onloc_nursery
    Kidnapper = 203,     // onloc_kidnapper
    GiftShop = 204,      // onloc_giftshop
    
    // Special locations
    IceCaves = 300,      // onloc_icecaves
    Heaven = 400,        // onloc_heaven
    HeavenBoss = 401,    // onloc_heaven_boss

    // BBS SysOp locations
    SysOpConsole = 500,  // SysOp administration console (BBS mode only)

    // PvP Arena (online mode only)
    Arena = 501,         // PvP combat arena

    // Immortal Pantheon (god ascension system)
    Pantheon = 502,      // The Divine Realm (immortals only)

    // Music Shop (instruments & bard services)
    MusicShop = 503,     // Music Shop

    // Wilderness (exploration beyond the city gates)
    Wilderness = 504,    // Wilderness exploration

    // NPC Settlement (autonomous town-building)
    Settlement = 505,    // The Outskirts — NPC-built settlement

    // v0.62.x Phase 6 (Light activity hub). Structural yin/yang mirror of DarkAlley as a
    // Good/Holy player's home. Evil players are wards-barred (mirrors Temple gating).
    Sanctum = 506,       // The Sanctum -- charity, Hall of Heroes (Tournament of Honor + Crown commissions in slice 6b)

    Closed = 30000       // onloc_closed (for fake players)
}

/// <summary>
/// Combat speed settings - controls text delay during combat
/// </summary>
public enum CombatSpeed
{
    Normal = 0,   // Full delays (default, best for reading)
    Fast = 1,     // 50% delays
    Instant = 2   // No delays (0ms)
}

// Per-slot XP percentage distribution constants
public static class TeamXPConfig
{
    public const int MaxTeamSlots = 5; // Player (0) + 4 teammate slots (1-4)
    public static readonly int[] DefaultTeamXPPercent = { 100, 0, 0, 0, 0 };

    // Catch-up XP bonus for underleveled teammates
    // When an NPC/companion is below the player's level, they get bonus XP to close the gap
    public const double CatchUpBonusPerLevel = 0.10;  // +10% per level behind (e.g. 10 levels behind = +100% = 2x XP)
    public const double CatchUpMaxMultiplier = double.MaxValue;   // Uncapped — underleveled NPCs scale freely
}
