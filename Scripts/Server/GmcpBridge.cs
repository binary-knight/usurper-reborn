using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UsurperRemake.Systems;

namespace UsurperRemake.Server;

/// <summary>
/// v0.57.21: GMCP (Generic MUD Communication Protocol) out-of-band event emitter.
///
/// GMCP is a telnet subnegotiation extension supported by Mudlet, MUSHclient, TinTin++,
/// and other modern MUD clients. The server emits structured JSON payloads inside
/// IAC SB GMCP framing; clients parse them into dedicated UI panes (status bars,
/// gauges, map widgets) instead of dumping raw text into the scroll buffer.
///
/// Wire format (per the GMCP spec):
///   IAC (0xFF) SB (0xFA) GMCP (0xC9) "Package.Message" SP "{json}" IAC (0xFF) SE (0xF0)
///
/// Two important framing rules:
///  - 0xFF bytes inside the payload MUST be doubled (0xFF 0xFF) so the SE terminator
///    is unambiguous. JsonSerializer.Serialize never emits 0xFF in valid UTF-8 JSON
///    output (no Unicode codepoint encodes to a single 0xFF byte), but the package
///    name comes from caller-controlled strings so we escape defensively anyway.
///  - The package name and JSON payload are separated by a single space (0x20).
///
/// This bridge is a no-op when:
///  - SessionContext.Current is null (single-player, BBS door, --local mode).
///  - SessionContext.Current.GmcpEnabled is false (client did not respond DO GMCP).
///  - The session's OutputStream is null or closed.
///
/// Mirrors the ElectronBridge.Emit pattern — same call sites, different transport.
/// </summary>
public static class GmcpBridge
{
    private static readonly byte[] IacSbGmcp = new byte[] { 0xFF, 0xFA, 0xC9 }; // IAC SB GMCP
    private static readonly byte[] IacSe = new byte[] { 0xFF, 0xF0 };           // IAC SE
    private static readonly byte Space = 0x20;

    private static readonly JsonSerializerOptions PayloadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // GMCP payloads are tiny (one Char.Vitals = ~80 bytes); compact serialization
        // matches conventions of every other GMCP-speaking server (Achaea, Iron Realms).
        WriteIndented = false,
        // v0.60.3: cap nesting at 8 levels so a hostile or buggy caller can't pass a
        // self-referential object graph that blows the stack inside the serializer.
        MaxDepth = 8,
        // Skip null-valued properties to keep frames compact -- the GMCP convention
        // is omit-when-empty, and clients (Mudlet/MUSHclient/TT++) treat missing
        // fields the same as null.
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    // v0.60.3: hardening constants. Frames larger than MaxPayloadBytes are dropped
    // with a warning rather than blasted at the client; per-session consecutive
    // errors are tracked on SessionContext and after MaxConsecutiveErrors successive
    // emit failures, GMCP is disabled for that session to stop spamming the log.
    private const int MaxPayloadBytes = 16384;
    private const int MaxConsecutiveErrors = 5;
    private static readonly Regex PackageNameValidator = new(
        @"^[A-Za-z][A-Za-z0-9._-]*$", RegexOptions.Compiled);

    /// <summary>
    /// True if there's an active GMCP-enabled session on the current async flow.
    /// Cheap check call sites can use to skip JSON serialization when GMCP is off.
    /// </summary>
    public static bool IsActive
    {
        get
        {
            var ctx = SessionContext.Current;
            return ctx != null && ctx.GmcpEnabled && ctx.OutputStream != null;
        }
    }

    /// <summary>
    /// v0.60.3: emit Char.Vitals if any tracked stat changed since the last emit on
    /// this session. Cheap no-op when GMCP isn't negotiated. Combat, dungeon room
    /// loops, and any other flow that doesn't re-enter BaseLocation.LocationLoop can
    /// call this directly so MUD clients see live HP/MP/SP gauges throughout the fight
    /// instead of frozen pre-combat values until the menu redraws.
    /// </summary>
    public static void EmitVitalsIfChanged(global::Character? player)
    {
        if (player == null || !IsActive) return;
        var ctx = SessionContext.Current;
        if (ctx == null) return;
        EmitVitalsIfChangedFor(ctx, player, ctx.Username, null);
    }

    /// <summary>
    /// 1.3.9: Char.Vitals for each grouped player in <paramref name="teammates"/>, sent to that
    /// player's own session. Group combat and shared rests run on the leader's session, so the
    /// leader-side emits above never reached a follower's client. NPC companions, mercenaries and
    /// echoes have no session of their own and are skipped, so solo and leader-only play send
    /// nothing more than before.
    /// </summary>
    public static void EmitVitalsToGroup(System.Collections.Generic.IEnumerable<global::Character>? teammates)
        => EmitVitalsToGroup(teammates, FollowerContext);

    /// <summary>1.3.9: Char.Vitals for one grouped player, sent to that player's own session.</summary>
    public static void EmitVitalsToFollower(global::Character? teammate)
        => EmitVitalsToFollower(teammate, FollowerContext);

    private static SessionContext? FollowerContext(string username) => GroupSystem.GetSession(username)?.Context;

    internal static void EmitVitalsToGroup(System.Collections.Generic.IEnumerable<global::Character>? teammates, Func<string, SessionContext?> resolve)
    {
        if (teammates == null) return;
        foreach (var t in teammates) EmitVitalsToFollower(t, resolve);
    }

    internal static void EmitVitalsToFollower(global::Character? teammate, Func<string, SessionContext?> resolve)
    {
        if (teammate == null) return;
        // Read once: group cleanup clears both when the follower leaves or drops.
        var terminal = teammate.RemoteTerminal;
        var name = teammate.GroupPlayerUsername;
        if (terminal == null || string.IsNullOrEmpty(name)) return;
        SessionContext? ctx;
        try { ctx = resolve(name); }
        catch { return; }
        // A follower who disconnected has no session, no stream or GMCP off: nothing is sent.
        if (ctx == null || !ctx.GmcpEnabled || ctx.OutputStream == null) return;
        // A new login under the same name has its own terminal; this character's terminal is not its.
        if (!ReferenceEquals(ctx.Terminal, terminal)) return;
        EmitVitalsIfChangedFor(ctx, teammate, name, terminal);
    }

    // The change check runs on the receiving session's own LastGmcp* fields. For a follower the leader's
    // thread and, after the group, the follower's own loop both send on that session, so the check, the
    // baseline update and the write all happen under the session's GmcpVitalsLock and cannot reorder.
    // Lock order: GmcpVitalsLock, then the terminal's writer lock (a follower only), then the stream lock.
    // When terminal is given, the frame is written under that terminal's writer lock so it never lands
    // inside text the follower's terminal is writing.
    private static void EmitVitalsIfChangedFor(SessionContext ctx, global::Character player, string label, TerminalEmulator? terminal)
    {
        lock (ctx.GmcpVitalsLock)
            EmitVitalsIfChangedLocked(ctx, player, label, terminal);
    }

    private static void EmitVitalsIfChangedLocked(SessionContext ctx, global::Character player, string label, TerminalEmulator? terminal)
    {
        long hp = player.HP, maxHp = player.MaxHP;
        long mana = player.Mana, maxMana = player.MaxMana;
        long sta = player.Stamina;
        long combatSp = player.CurrentCombatStamina, maxCombatSp = player.MaxCombatStamina;
        int mental = player.Mental; // v1.1.15: Mental runs in both modes, so it belongs on Vitals too
        if (hp == ctx.LastGmcpHp && maxHp == ctx.LastGmcpMaxHp
            && mana == ctx.LastGmcpMana && maxMana == ctx.LastGmcpMaxMana
            && sta == ctx.LastGmcpStamina && mental == ctx.LastGmcpMental
            && combatSp == ctx.LastGmcpCombatStamina && maxCombatSp == ctx.LastGmcpMaxCombatStamina)
            return;

        ctx.LastGmcpHp = hp; ctx.LastGmcpMaxHp = maxHp;
        ctx.LastGmcpMana = mana; ctx.LastGmcpMaxMana = maxMana;
        ctx.LastGmcpStamina = sta;
        ctx.LastGmcpCombatStamina = combatSp; ctx.LastGmcpMaxCombatStamina = maxCombatSp;
        ctx.LastGmcpMental = mental;

        // sp is the Stamina stat; combatSp and maxCombatSp (1.3.9) are the fight stamina the game shows.
        var payload = new { hp, maxHp, mp = mana, maxMp = maxMana, sp = sta, mental, maxMental = GameConfig.MaxMentalStability, combatSp, maxCombatSp };
        if (terminal != null) terminal.RunUnderWriterLock(() => TryWriteFrame(ctx, "Char.Vitals", payload, label));
        else TryWriteFrame(ctx, "Char.Vitals", payload, label);
    }

    /// <summary>
    /// Emit Char.Status if gold, bank balance, XP, or level changed since the last
    /// emit on this session. Called on every location-loop iteration and at combat
    /// end so MUD clients always see up-to-date wealth and progression without
    /// waiting for the next location transition. Cheap no-op when GMCP isn't
    /// negotiated.
    /// </summary>
    public static void EmitStatusIfChanged(global::Character? player)
    {
        if (player == null || !IsActive) return;
        var ctx = SessionContext.Current;
        if (ctx == null) return;

        long gold = player.Gold;
        long bank = player.BankGold;
        long xp   = player.Experience;
        int  level = player.Level;

        if (gold == ctx.LastGmcpGold && bank == ctx.LastGmcpBankGold
            && xp == ctx.LastGmcpXp && level == ctx.LastGmcpLevel)
            return;

        ctx.LastGmcpGold    = gold;
        ctx.LastGmcpBankGold = bank;
        ctx.LastGmcpXp      = xp;
        ctx.LastGmcpLevel   = level;

        Emit("Char.Status", new
        {
            name     = player.Name2 ?? player.Name1,
            @class   = player.Class.ToString(),
            level,
            race     = GameConfig.RaceWord(player.Race),
            gold,
            bank,
            xp,
            location = player.CurrentLocation
        });
    }

    /// <summary>
    /// v0.60.3: emit Char.Items.List with the full backpack contents and equipped
    /// items. Called at character login and on combat end (post-loot pickup).
    /// MUD client scripts can wire this to inventory panes / equipment displays
    /// without text-pattern parsing the [I]nventory output. Cheap no-op when GMCP
    /// isn't negotiated.
    /// </summary>
    public static void EmitItemsList(global::Character? player)
    {
        if (player == null || !IsActive) return;

        // Backpack
        var inv = new System.Collections.Generic.List<object>();
        if (player.Inventory != null)
        {
            for (int i = 0; i < player.Inventory.Count; i++)
            {
                var it = player.Inventory[i];
                if (it == null) continue;
                inv.Add(new
                {
                    idx = i,
                    name = it.Name ?? "?",
                    type = it.Type.ToString(),
                    minLevel = it.MinLevel
                });
            }
        }

        // Equipped slots — emit slot name + item name only (not the full item blob).
        // Clients that need item details can reference the inventory by name.
        var equipped = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (player.EquippedItems != null)
        {
            foreach (var (slot, id) in player.EquippedItems)
            {
                if (id <= 0) continue;
                var eq = player.GetEquipment(slot);
                if (eq != null && !string.IsNullOrEmpty(eq.Name))
                    equipped[slot.ToString().ToLowerInvariant()] = eq.Name;
            }
        }

        Emit("Char.Items.List", new
        {
            inventory = inv,
            equipped,
            count = inv.Count,
            max = GameConfig.MaxInventoryItems
        });
    }

    /// <summary>
    /// v0.60.3: emit Char.Skills.List with the player's learned class abilities
    /// and current cooldown state. Called at character login and after each
    /// combat round (cooldowns tick down per round). Spells emitted as a separate
    /// 'spells' array so MUD client scripts can render the two skill types
    /// independently if they want. Each spell entry carries the mana a cast charges
    /// (SpellSystem.CalculateManaCost for this player) and the level at which the spell
    /// opens (SpellSystem.GetLevelRequired), not the SpellInfo table values.
    /// Cheap no-op when GMCP isn't negotiated.
    /// </summary>
    public static void EmitSkillsList(global::Character? player)
    {
        if (player == null || !IsActive) return;

        var abilities = new System.Collections.Generic.List<object>();
        foreach (var ability in ClassAbilitySystem.GetAvailableAbilities(player))
        {
            if (ability == null) continue;
            abilities.Add(new
            {
                id = ability.Id,
                name = ability.Name,
                type = ability.Type.ToString(),
                cooldown = ability.Cooldown,
                staminaCost = ClassAbilitySystem.GetEffectiveStaminaCost(ability),
                manaCost = ability.ManaCost,
                requiresLevel = ability.LevelRequired
            });
        }

        var spells = new System.Collections.Generic.List<object>();
        foreach (var spell in SpellSystem.GetAvailableSpells(player))
        {
            if (spell == null) continue;
            spells.Add(new
            {
                name = spell.DisplayName,
                manaCost = SpellSystem.CalculateManaCost(spell, player),
                requiresLevel = SpellSystem.GetLevelRequired(player.Class, spell.Level)
            });
        }

        Emit("Char.Skills.List", new
        {
            abilities,
            spells,
            mana = player.Mana,
            maxMana = player.MaxMana,
            stamina = player.Stamina
        });
    }

    /// <summary>
    /// Build and emit a Char.Combat.Party frame for the given party list. Does not check
    /// for changes; callers should use EmitCombatPartyIfChanged for per-round calls.
    /// </summary>
    private static void EmitCombatPartyInternal(System.Collections.Generic.List<global::Character> party)
    {
        var members = party.Select(m => new
        {
            name     = m.DisplayName,
            // ClassName routes through GameConfig.ClassNames[] so MUD clients get
            // the player-facing display string ("Mystic Shaman") instead of the raw
            // enum name ("MysticShaman"). v0.53.0 audit moved 15+ sites off
            // .ToString() onto .ClassName for exactly this reason.
            @class   = m.ClassName,
            level    = m.Level,
            hp       = m.HP,
            maxHp    = m.MaxHP,
            mp       = m.Mana,
            maxMp    = m.MaxMana,
            isAlive  = m.IsAlive,
            downed   = m.IsDowned,   // 1.3.3 party survival: at 0 HP but not dead (isAlive stays false)
            isPlayer = m.IsGroupedPlayer,
            isCompanion = m.IsCompanion,
            statuses = m.ActiveStatuses.Keys
                         .Select(s => s.ToString().ToLower())
                         .ToList()
        }).ToList();

        // Package name aligned with the rest of the combat event family
        // (Char.Combat.Start / Char.Combat.End / Char.Combat.Killed). Mudlet
        // scripts that subscribe to "Char.Combat.*" pick this up automatically.
        Emit("Char.Combat.Party", new { members, count = members.Count });
    }

    /// <summary>
    /// Emit Char.Combat.Party if any tracked party member stat changed since the last
    /// emit on this session. Called at the end of each combat round (alongside
    /// EmitVitalsIfChanged) so MUD clients see live party HP/MP/status throughout
    /// the fight. Also used at Combat.Start to seed the initial party state.
    /// Cheap no-op when GMCP isn't negotiated or the party list is empty.
    /// </summary>
    public static void EmitCombatPartyIfChanged(System.Collections.Generic.List<global::Character>? party)
    {
        if (!IsActive) return;
        var ctx = SessionContext.Current;
        if (ctx == null) return;

        // v0.61.2: do NOT early-return on null / empty party. Player report:
        // "when no team left gmcp should send an empty team block to update
        // the client." If the party transitions from "had members" to empty
        // (companions died, team disbanded, dungeon group left), the client
        // needs an explicit empty frame to clear its party display. The
        // snapshot mechanism below correctly handles the transition: previous
        // snapshot has content, new snapshot is "", they differ, one emit
        // fires, then subsequent empty calls compare ""=="" and no-op.
        var safeParty = party ?? new System.Collections.Generic.List<global::Character>();

        // Build a compact snapshot string for change detection.
        // Format: "name|hp|maxHp|mana|maxMana|alive|status1,status2,...;" per member.
        // Status keys are sorted for stable comparison so a HashSet reorder doesn't
        // spuriously fire an emit. Status changes (poison/stun/freeze applied
        // mid-round without HP movement) MUST trigger a re-emit -- clients render
        // status icons off this frame.
        var sb = new System.Text.StringBuilder();
        foreach (var m in safeParty)
        {
            sb.Append($"{m.DisplayName}|{m.HP}|{m.MaxHP}|{m.Mana}|{m.MaxMana}|{m.IsAlive}|{m.IsDowned}|");
            foreach (var s in m.ActiveStatuses.Keys.Select(k => k.ToString()).OrderBy(k => k, System.StringComparer.Ordinal))
                sb.Append(s).Append(',');
            sb.Append(';');
        }
        var snapshot = sb.ToString();

        if (snapshot == ctx.LastGmcpPartySnapshot) return;
        ctx.LastGmcpPartySnapshot = snapshot;

        EmitCombatPartyInternal(safeParty);
    }

    /// <summary>
    /// Build and emit a Char.Combat.Enemies frame for the given monster list.
    /// Does not check for changes; callers should use EmitCombatEnemiesIfChanged
    /// for the per-round path.
    /// </summary>
    private static void EmitCombatEnemiesInternal(System.Collections.Generic.List<global::Monster> monsters, int currentRound)
    {
        var enemies = monsters.Select(m => new
        {
            name   = m.Name,
            level  = m.Level,
            hp     = m.HP,
            maxHp  = m.MaxHP,
            isBoss = m.IsBoss || m.IsMiniBoss,
            rank   = EnemyRank(m),   // 1.3.10: "boss", "champion" or "normal"; isBoss stays as it was for old pages and MUD clients
            alive  = m.IsAlive
        }).ToList();

        Emit("Char.Combat.Enemies", new { enemies, round = currentRound });
    }

    /// <summary>
    /// 1.3.10: the enemy's rank on Char.Combat.Enemies: "boss" for a boss, "champion" for a champion or elite
    /// (IsMiniBoss and not a boss), otherwise "normal". The web enemy chip reads it, so a champion no longer reads Boss.
    /// </summary>
    internal static string EnemyRank(global::Monster m) => m.IsBoss ? "boss" : m.IsMiniBoss ? "champion" : "normal";

    /// <summary>
    /// Emit Char.Combat.Enemies if any tracked enemy stat (hp / maxHp / alive)
    /// changed since the last emit on this session. Called at the end of each
    /// combat round so MUD clients see live enemy HP gauges throughout the
    /// fight. Cheap no-op when GMCP isn't negotiated or the monster list is
    /// empty.
    ///
    /// Round number is passed through to the payload but is not part of the
    /// change-detection snapshot -- including it would force an emit every
    /// round and defeat the whole point. Level and isBoss are stable across a
    /// fight so they are not in the snapshot; 1.3.10: the rank is, so a change
    /// of rank is sent.
    /// </summary>
    public static void EmitCombatEnemiesIfChanged(System.Collections.Generic.List<global::Monster>? monsters, int currentRound)
    {
        if (monsters == null || monsters.Count == 0 || !IsActive) return;
        var ctx = SessionContext.Current;
        if (ctx == null) return;

        var sb = new System.Text.StringBuilder();
        foreach (var m in monsters)
            sb.Append($"{m.Name}|{m.HP}|{m.MaxHP}|{m.IsAlive}|{EnemyRank(m)};");
        var snapshot = sb.ToString();

        if (snapshot == ctx.LastGmcpEnemiesSnapshot) return;
        ctx.LastGmcpEnemiesSnapshot = snapshot;

        EmitCombatEnemiesInternal(monsters, currentRound);
        EmitWebEnemies(monsters, fightStart: false);   // 2.0 phase 3a: the families beside it, for the web client
    }

    /// <summary>
    /// Emit a GMCP frame to the current session's output stream.
    /// Package format follows the GMCP convention: "Module.Submodule" (e.g. "Char.Vitals",
    /// "Room.Info", "Comm.Channel.Text"). Payload is JSON-serialized with camelCase property
    /// names. Silently no-ops when GMCP is not active for the current session.
    /// </summary>
    public static void Emit(string package, object? payload)
    {
        var ctx = SessionContext.Current;
        if (ctx == null || !ctx.GmcpEnabled) return;
        TryWriteFrame(ctx, package, payload, ctx.Username);
    }

    /// <summary>
    /// 2.0: true when the current session is the web client (SessionContext.WebClient). Display only:
    /// a caller may skip building a web client payload on it, and nothing else.
    /// </summary>
    public static bool IsWebClientActive
    {
        get
        {
            var ctx = SessionContext.Current;
            return ctx != null && ctx.WebClient && ctx.OutputStream != null;
        }
    }

    /// <summary>2.0: the packages only EmitWebClient sends, to the current session (phase 1: Client.Menu, Room.Detail;
    /// phase 3a: Client.Enemies, Client.Footer, Client.Sheet, Client.Map; 1.3.9: Client.Waiting, sent by EmitWebWaiting).</summary>
    internal static readonly string[] WebClientPackages =
        { "Client.Menu", "Room.Detail", "Client.Enemies", "Client.Footer", "Client.Sheet", "Client.Map", "Client.Waiting" };

    /// <summary>2.0: true for a package only EmitWebClient sends.</summary>
    internal static bool IsWebClientPackage(string? package) => package != null && Array.IndexOf(WebClientPackages, package) >= 0;

    /// <summary>
    /// 2.0 phase 3a: true when <paramref name="c"/> is the character this session plays (its engine's current player).
    /// Client.Sheet and Client.Footer describe that character only, never another player's.
    /// </summary>
    internal static bool IsSessionsOwnCharacter(global::Character? c)
    {
        var own = SessionContext.Current?.Engine?.CurrentPlayer;
        return c != null && own != null && ReferenceEquals(own, c);
    }

    /// <summary>
    /// 2.0 phase 3a: Client.Enemies, {enemies:[{name, family}]}, the same members in the same order as Char.Combat.Start
    /// and Char.Combat.Enemies, with each foe's monster family for its picture (Monster.ArtFamilyName: FamilyName, or a floor boss's theme family; empty when it has none) so the web
    /// client can pick its art. Sent at the fight's start, and beside Char.Combat.Enemies when the names or families
    /// changed since the last Client.Enemies of the fight. Web client only.
    /// </summary>
    public static void EmitWebEnemies(System.Collections.Generic.List<global::Monster>? monsters, bool fightStart)
    {
        if (monsters == null || !IsWebClientActive) return;
        var ctx = SessionContext.Current!;
        var sb = new StringBuilder();
        foreach (var m in monsters) sb.Append(m.Name).Append('|').Append(m.ArtFamilyName).Append(';');
        string snapshot = sb.ToString();
        if (!fightStart && snapshot == ctx.LastWebEnemiesSnapshot) return;
        ctx.LastWebEnemiesSnapshot = snapshot;
        EmitWebClient("Client.Enemies", new { enemies = monsters.Select(m => new { name = m.Name, family = m.ArtFamilyName }).ToList() });
    }

    /// <summary>
    /// 2.0 phase 3a: Client.Footer, the status line's values the other packages do not carry: potions (as the potion
    /// line prints them, Healing out of MaxPotions), the lives or revives counter and the XP percent. A null field is
    /// one the status line leaves out on this session, and is left out of the frame. Sent when the status line draws,
    /// and (1.3.9) before each prompt, when a value changed since the last Client.Footer on this session. Web client only.
    /// </summary>
    public static void EmitWebFooterIfChanged(long potions, long maxPotions, int? lives, int? maxLives, string? livesKind, int? xpPercent)
    {
        if (!IsWebClientActive) return;
        var ctx = SessionContext.Current!;
        string snapshot = $"{potions}|{maxPotions}|{lives}|{maxLives}|{livesKind}|{xpPercent}";
        if (snapshot == ctx.LastWebFooterSnapshot) return;
        ctx.LastWebFooterSnapshot = snapshot;
        EmitWebClient("Client.Footer", new { potions, maxPotions, lives, maxLives, livesKind, xpPercent });
    }

    /// <summary>
    /// 1.3.9: before each prompt on a web client session, Char.Vitals, Char.Status and Client.Footer for the character
    /// that session plays, each only when one of its values changed since it was last sent. The web page's footer
    /// reads these three, and many screens (dungeon rooms, traps, the map, victory and loot) change HP, potions, gold,
    /// XP or level without drawing the status line or passing the location loop, so their values went stale.
    /// <paramref name="reading"/> is the terminal asking for input: a grouped follower's terminal read on the leader's
    /// session is not that session's own and sends nothing. Web client sessions only: no other session gets a byte
    /// more, and no terminal text is written.
    /// </summary>
    public static void EmitWebRefreshIfChanged(TerminalEmulator? reading)
    {
        if (!IsWebClientActive) return;
        var ctx = SessionContext.Current!;
        if (reading != null && ctx.Terminal != null && !ReferenceEquals(ctx.Terminal, reading)) return;
        var player = ctx.Engine?.CurrentPlayer;
        if (player == null) return;
        EmitVitalsIfChanged(player);
        EmitStatusIfChanged(player);
        BaseLocation.EmitWebFooterFor(player);
    }

    /// <summary>
    /// 2.0: emit a web client package (WebClientPackages) to the CURRENT session only, and only when
    /// that session is the web client. There is no form of this that takes another session: these packages
    /// describe the screen the current session drew, so EmitTo refuses them.
    /// </summary>
    public static void EmitWebClient(string package, object? payload)
    {
        var ctx = SessionContext.Current;
        if (ctx == null || !ctx.WebClient) return;
        TryWriteFrame(ctx, package, payload, ctx.Username);
    }

    /// <summary>
    /// 1.3.9: Client.Waiting, an empty frame that tells the web page the game is reading input now, in any language.
    /// Sent once at the start of each stream read to the session that owns <paramref name="reading"/>: a grouped
    /// follower's terminal read on the leader's session reaches the follower, written under that terminal's writer
    /// lock as EmitVitalsToFollower does. Web client sessions only; the frame goes straight to the owner's stream, so
    /// a spectator (mirrored from the terminal's text) never gets it.
    /// </summary>
    public static void EmitWebWaiting(TerminalEmulator reading) => EmitWebWaiting(reading, OwnerOfTerminal);   // the result only matters to a poll

    /// <summary>
    /// 1.3.9: Client.Waiting {"poll": true}, for a poll that throws away the key it catches (the auto-combat stop key,
    /// the story skip), so the page knows that key is not typed on a line. Same owner and lock rule as a read.
    /// </summary>
    /// <returns>True when the frame was sent (a web client session owns the terminal).</returns>
    public static bool EmitWebPollWaiting(TerminalEmulator polling) => EmitWebWaiting(polling, OwnerOfTerminal, poll: true);

    private static SessionContext? OwnerOfTerminal(TerminalEmulator reading)
    {
        var sessions = MudServer.Instance?.ActiveSessions;
        if (sessions == null) return null;
        foreach (var kv in sessions)
        {
            var ctx = kv.Value.Context;
            if (ctx != null && ReferenceEquals(ctx.Terminal, reading)) return ctx;
        }
        return null;
    }

    internal static bool EmitWebWaiting(TerminalEmulator reading, Func<TerminalEmulator, SessionContext?> resolve, bool poll = false)
    {
        var ctx = SessionContext.Current;
        if (ctx == null || (ctx.Terminal != null && !ReferenceEquals(ctx.Terminal, reading)))
        {
            try { ctx = resolve(reading); }
            catch { return false; }
            // A new login under the same name has its own terminal; this terminal is not its.
            if (ctx == null || !ReferenceEquals(ctx.Terminal, reading)) return false;
        }
        if (!ctx.WebClient) return false;
        var owner = ctx;
        object? payload = poll ? new { poll = true } : null;   // a line read sends the empty frame
        reading.RunUnderWriterLock(() => TryWriteFrame(owner, "Client.Waiting", payload, owner.Username));
        return true;
    }

    /// <summary>
    /// Emit a GMCP frame to a specific session's output stream regardless of which
    /// session is "current." Used by chat fan-out paths where the sender's
    /// SessionContext is current but the GMCP frame needs to reach the recipient.
    /// Silently no-ops when the target session has GmcpEnabled=false.
    /// </summary>
    public static void EmitTo(PlayerSession? session, string package, object? payload)
    {
        if (session?.Context == null || !session.Context.GmcpEnabled) return;
        // 2.0: the web client packages describe the screen the current session drew; they never go to another session
        if (IsWebClientPackage(package)) return;
        TryWriteFrame(session.Context, package, payload, session.Username);
    }

    /// <summary>
    /// v0.60.3: centralized frame-write path used by Emit and EmitTo. Validates the
    /// package name, builds the frame, enforces the payload size cap, writes under
    /// the per-stream lock, and updates the per-session consecutive-error counter.
    /// After MaxConsecutiveErrors successive failures the session's GmcpEnabled flag
    /// is flipped off so we stop hammering a broken connection. Successful writes
    /// reset the counter to zero.
    /// </summary>
    private static void TryWriteFrame(SessionContext ctx, string package, object? payload, string label)
    {
        var stream = ctx.OutputStream;
        if (stream == null || !stream.CanWrite) return;

        // Validate package name format. Bad input here is a programmer error -- log
        // once and refuse to emit so we don't put garbage on the wire.
        if (string.IsNullOrEmpty(package) || !PackageNameValidator.IsMatch(package))
        {
            DebugLogger.Instance.LogWarning("GMCP",
                $"Refusing to emit invalid package name '{package}' for session '{label}'");
            RecordEmitError(ctx);
            return;
        }

        byte[] frame;
        try
        {
            frame = BuildFrame(package, payload);
        }
        catch (Exception ex)
        {
            // JSON serialization can throw on circular graphs, MaxDepth violations,
            // or types JsonSerializer doesn't handle. Don't propagate -- the GMCP
            // emit is fire-and-forget, callers don't expect exceptions.
            DebugLogger.Instance.LogWarning("GMCP",
                $"BuildFrame '{package}' for '{label}' failed: {ex.GetType().Name}: {ex.Message}");
            RecordEmitError(ctx);
            return;
        }

        if (frame.Length > MaxPayloadBytes)
        {
            DebugLogger.Instance.LogWarning("GMCP",
                $"Dropping oversized frame: package='{package}', size={frame.Length}b > cap={MaxPayloadBytes}b, session='{label}'");
            RecordEmitError(ctx);
            return;
        }

        try
        {
            // Synchronous Write — GMCP frames are small and writing async would
            // interleave with other output unpredictably. Per-stream lock prevents
            // concurrent writes from different emit sites within the same session.
            lock (stream)
            {
                stream.Write(frame, 0, frame.Length);
                stream.Flush();
            }
            // Successful emit -- reset the consecutive-error counter.
            if (ctx.GmcpConsecutiveErrors != 0) ctx.GmcpConsecutiveErrors = 0;
        }
        catch (IOException)
        {
            // Connection dropped mid-emit — main read/write loop will clean up.
            // Don't count toward error threshold (this is normal disconnect).
        }
        catch (ObjectDisposedException)
        {
            // Stream closed while we held the reference. Same handling as IOException.
        }
        catch (Exception ex)
        {
            DebugLogger.Instance.LogWarning("GMCP",
                $"Emit '{package}' for '{label}' failed: {ex.GetType().Name}: {ex.Message}");
            RecordEmitError(ctx);
        }
    }

    /// <summary>
    /// Increment the per-session consecutive-error counter. After MaxConsecutiveErrors
    /// failures in a row, GmcpEnabled is flipped off so we stop spamming the log on a
    /// session that's clearly not handling our frames. The session can re-enable GMCP
    /// only by negotiating it again (which would require reconnect in current design).
    /// </summary>
    private static void RecordEmitError(SessionContext ctx)
    {
        ctx.GmcpConsecutiveErrors++;
        if (ctx.GmcpConsecutiveErrors >= MaxConsecutiveErrors && ctx.GmcpEnabled)
        {
            ctx.GmcpEnabled = false;
            DebugLogger.Instance.LogWarning("GMCP",
                $"Disabling GMCP for session '{ctx.Username}' after {ctx.GmcpConsecutiveErrors} consecutive emit failures.");
        }
    }

    /// <summary>
    /// Build a complete GMCP frame as raw bytes. Exposed internal for unit testing —
    /// callers should use Emit() in production code.
    /// </summary>
    internal static byte[] BuildFrame(string package, object? payload)
    {
        // UTF-8 encode package name with 0xFF doubling.
        byte[] pkgBytes = EscapeIacBytes(Encoding.UTF8.GetBytes(package ?? ""));

        // Serialize payload as JSON. Null payload is permitted — some GMCP messages
        // are pure event signals with no body (e.g. Comm.Channel.Start).
        byte[] jsonBytes = payload == null
            ? Array.Empty<byte>()
            : EscapeIacBytes(JsonSerializer.SerializeToUtf8Bytes(payload, PayloadOptions));

        int total = IacSbGmcp.Length + pkgBytes.Length + (jsonBytes.Length > 0 ? 1 + jsonBytes.Length : 0) + IacSe.Length;
        var frame = new byte[total];
        int offset = 0;

        Buffer.BlockCopy(IacSbGmcp, 0, frame, offset, IacSbGmcp.Length);
        offset += IacSbGmcp.Length;
        Buffer.BlockCopy(pkgBytes, 0, frame, offset, pkgBytes.Length);
        offset += pkgBytes.Length;

        if (jsonBytes.Length > 0)
        {
            frame[offset++] = Space;
            Buffer.BlockCopy(jsonBytes, 0, frame, offset, jsonBytes.Length);
            offset += jsonBytes.Length;
        }

        Buffer.BlockCopy(IacSe, 0, frame, offset, IacSe.Length);
        return frame;
    }

    /// <summary>
    /// Per-RFC, 0xFF bytes inside an SB block must be doubled (sent as 0xFF 0xFF) so
    /// the IAC SE terminator (0xFF 0xF0) is unambiguous. Returns the input unchanged
    /// when no escaping is needed (the common case for all-ASCII package names and
    /// JSON payloads).
    /// </summary>
    internal static byte[] EscapeIacBytes(byte[] input)
    {
        if (input == null || input.Length == 0) return Array.Empty<byte>();

        // Fast path: scan for any 0xFF. If none, return original (zero allocations).
        bool needsEscape = false;
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] == 0xFF) { needsEscape = true; break; }
        }
        if (!needsEscape) return input;

        // Slow path: rebuild with doubled 0xFF.
        using var ms = new MemoryStream(input.Length + 8);
        for (int i = 0; i < input.Length; i++)
        {
            ms.WriteByte(input[i]);
            if (input[i] == 0xFF) ms.WriteByte(0xFF);
        }
        return ms.ToArray();
    }
}
