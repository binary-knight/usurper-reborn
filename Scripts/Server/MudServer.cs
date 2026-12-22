using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UsurperRemake.BBS;
using UsurperRemake.Systems;

namespace UsurperRemake.Server;

/// <summary>
/// TCP game server for MUD mode. Listens on a configurable port (default 4000),
/// accepts connections, authenticates via a simple text protocol, and spawns
/// a PlayerSession per connection (each running as an isolated async Task
/// with its own SessionContext).
///
/// Protocol:
///   Client sends: AUTH:username:connectionType\n
///   Server responds: OK\n  (or ERR:reason\n)
///   After AUTH, all I/O is the standard game terminal stream.
/// </summary>
public class MudServer
{
    private readonly int _port;
    private readonly string _databasePath;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    /// <summary>
    /// Idle timeout: disconnect players with no input for this long.
    /// v0.60.7: reads `DoorMode.IdleTimeoutMinutes` live so admin changes
    /// from the web Server Settings panel take effect on the next watchdog
    /// tick (every 30s) without restart. The pre-fix `static readonly` was
    /// baked in at process start and ignored runtime changes -- the admin
    /// could change the setting in the dashboard but the actual disconnect
    /// kept firing at the original 15-minute boundary.
    /// </summary>
    public static TimeSpan IdleTimeout =>
        TimeSpan.FromMinutes(UsurperRemake.BBS.DoorMode.IdleTimeoutMinutes);

    /// <summary>How long before idle timeout to show a warning.</summary>
    public static readonly TimeSpan IdleWarningBefore = TimeSpan.FromMinutes(2);

    /// <summary>Persistent broadcast banner shown to all players on every screen refresh.
    /// Set by /broadcast wizard command or sysop console. Null = no active broadcast.</summary>
    public static volatile string? ActiveBroadcast;

    /// <summary>Usernames to bootstrap as God-level wizards on startup (from --admin flag).</summary>
    public HashSet<string> BootstrapAdminUsers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>All currently active player sessions, keyed by lowercase username.</summary>
    public ConcurrentDictionary<string, PlayerSession> ActiveSessions { get; } = new();

    /// <summary>v1.2.4: how long a reconnect waits for the kicked session's cleanup (emergency save,
    /// sleeper registration) before the new session is registered. Replaces the fixed 500 ms.</summary>
    internal static readonly TimeSpan DefaultStaleCleanupTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Test override for DefaultStaleCleanupTimeout (null uses the default).</summary>
    internal TimeSpan? StaleCleanupTimeoutOverride;

    private TimeSpan StaleCleanupTimeout => StaleCleanupTimeoutOverride ?? DefaultStaleCleanupTimeout;

    /// <summary>v1.2.4: remove the entry for <paramref name="key"/> only while it still holds
    /// <paramref name="session"/>. A by-key removal from an old connection deleted the entry of the
    /// session that had replaced it on a reconnect.</summary>
    internal bool RemoveOwnSession(string key, PlayerSession? session)
    {
        if (session == null) return false;
        return ActiveSessions.TryRemove(new KeyValuePair<string, PlayerSession>(key, session));
    }

    /// <summary>v1.2.4: the connection handler's final cleanup for <paramref name="username"/>.</summary>
    internal void EndConnection(string username, PlayerSession? ownSession)
    {
        var usernameKey = username.ToLowerInvariant();
        // v1.2.4: only this connection's own entry; a reconnect may already hold the key.
        RemoveOwnSession(usernameKey, ownSession);
        // v1.2.4: the chat history's retention window starts once no session holds the key.
        if (ownSession != null && !ActiveSessions.ContainsKey(usernameKey))
            ChatHistoryStore.Instance.ChatSessionEnded(usernameKey);
        // v0.60.0 bot-detection Tier 1: drop the player's input-timing ring
        // buffer so reconnects start fresh (otherwise a fast player who
        // reconnects inherits a stale fast-streak count).
        BotDetectionSystem.ClearSession(usernameKey);
        Console.Error.WriteLine($"[MUD] Session ended for '{username}'. Active sessions: {ActiveSessions.Count}");
    }

    /// <summary>v1.2.4: kick a stale session on a reconnect. Disconnects it and removes its own
    /// entry; the caller waits for its cleanup with WaitForStaleCleanupAsync before registering
    /// the new session.</summary>
    internal async Task KickStaleSessionAsync(string key, PlayerSession stale, string why)
    {
        Console.Error.WriteLine($"[MUD] Kicking stale session for '{key}' ({why})");
        await stale.DisconnectAsync(lang => Loc.GetIn(lang, "mud.disconnect_other_session"));
        RemoveOwnSession(key, stale);
    }

    /// <summary>v1.2.4: wait (bounded) for a kicked session's cleanup to finish, so its emergency
    /// save lands before the new session loads the character.</summary>
    internal async Task WaitForStaleCleanupAsync(PlayerSession? stale)
    {
        if (stale == null) return;
        if (!await stale.WaitForCleanupAsync(StaleCleanupTimeout))
            Console.Error.WriteLine($"[MUD] Stale session cleanup for '{stale.Username}' still running after {StaleCleanupTimeout.TotalSeconds:0}s; continuing");
    }

    /// <summary>v1.2.4: register a new session under <paramref name="key"/>. If another session
    /// holds the key, kick it, wait for its cleanup, and retry once.</summary>
    internal async Task<bool> RegisterSessionAsync(string key, PlayerSession session)
    {
        if (!ActiveSessions.TryAdd(key, session))
        {
            if (ActiveSessions.TryGetValue(key, out var staleSession) && !ReferenceEquals(staleSession, session))
            {
                await KickStaleSessionAsync(key, staleSession, "race condition");
                await WaitForStaleCleanupAsync(staleSession);
            }
            if (!ActiveSessions.TryAdd(key, session)) return false;
        }
        // v1.2.4: a reconnect within the retention window keeps the chat history.
        ChatHistoryStore.Instance.ChatSessionStarted(key);
        return true;
    }

    // v0.65.0 (1.0-prep SR): per-IP failed-login throttle. The per-CONNECTION
    // 5-attempt cap reset on every reconnect, so password guessing ran at
    // TCP-reconnect speed. This tracks failures per effectiveIp (X-IP honored,
    // same identity the ban system uses): after FailedLoginThreshold failures
    // the IP is locked out with exponential backoff (60s doubling, capped at
    // 15 min). Successful login clears the record; entries decay after an
    // hour idle. In-memory only -- a restart clears it, which is acceptable
    // (the attacker also loses their session churn).
    private static readonly ConcurrentDictionary<string, (int Fails, DateTime LastFail, DateTime LockUntil)> _failedLogins = new();
    private const int FailedLoginThreshold = 10;
    private const int FailedLoginBaseLockSeconds = 60;
    private const int FailedLoginMaxLockSeconds = 900;

    private static bool IsLoginThrottled(string? ip, out int waitSeconds)
    {
        waitSeconds = 0;
        if (string.IsNullOrWhiteSpace(ip) || ip == "127.0.0.1" || ip == "::1") return false;
        if (!_failedLogins.TryGetValue(ip, out var rec)) return false;
        // Decay: an hour of quiet forgives the record entirely.
        if (DateTime.UtcNow - rec.LastFail > TimeSpan.FromHours(1))
        {
            _failedLogins.TryRemove(ip, out _);
            return false;
        }
        if (DateTime.UtcNow < rec.LockUntil)
        {
            waitSeconds = (int)Math.Ceiling((rec.LockUntil - DateTime.UtcNow).TotalSeconds);
            return true;
        }
        return false;
    }

    private static void RecordFailedLogin(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || ip == "127.0.0.1" || ip == "::1") return;
        _failedLogins.AddOrUpdate(ip,
            _ => (1, DateTime.UtcNow, DateTime.MinValue),
            (_, rec) =>
            {
                int fails = rec.Fails + 1;
                DateTime lockUntil = rec.LockUntil;
                if (fails >= FailedLoginThreshold)
                {
                    int lockSecs = Math.Min(FailedLoginMaxLockSeconds,
                        FailedLoginBaseLockSeconds * (1 << Math.Min(10, fails - FailedLoginThreshold)));
                    lockUntil = DateTime.UtcNow.AddSeconds(lockSecs);
                    Console.Error.WriteLine($"[MUD] SECURITY: login throttle engaged for {ip} ({fails} failures, locked {lockSecs}s)");
                }
                return (fails, DateTime.UtcNow, lockUntil);
            });
    }

    /// <summary>
    /// v1.2.6: the operator log line for a failed login: the account name and the real reason
    /// (players see one generic message). Never the password.
    /// </summary>
    internal static string AuthFailedLogLine(string username, SqlSaveBackend.LoginFailure reason) =>
        $"[MUD] Auth failed for '{username}': {reason}";

    private static void ClearFailedLogins(string? ip)
    {
        if (!string.IsNullOrWhiteSpace(ip)) _failedLogins.TryRemove(ip, out _);
    }

    /// <summary>Singleton for easy access from game code (e.g. chat broadcasts).</summary>
    private static MudServer? _instance;
    public static MudServer? Instance => _instance;

    /// <summary>Pending server shutdown countdown (null = not shutting down).</summary>
    public int? ShutdownCountdownSeconds { get; set; }

    /// <summary>Shared SQL backend for admin command queue access.</summary>
    private SqlSaveBackend? _sqlBackend;

    /// <summary>v1.1.13: the in-process world sim, so queued purges wait for its roster.</summary>
    private WorldSimService? _worldSimService;

    public MudServer(int port, string databasePath)
    {
        _port = port;
        _databasePath = databasePath;
        _instance = this;
    }

    /// <summary>
    /// Start the MUD server. Blocks until cancellation.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Initialize the shared SQLite backend
        var sqlBackend = new SqlSaveBackend(_databasePath);
        _sqlBackend = sqlBackend;
        SaveSystem.InitializeWithBackend(sqlBackend);
        Console.Error.WriteLine($"[MUD] SQLite backend initialized: {_databasePath}");
        TelemetryConsent.UseServerSwitch();      // 1.2.7: the operator switch (server_config telemetry_prompt, loaded above), before the start upload
        TelemetryUploader.StartInBackground();   // 1.2.7: one upload of queued telemetry rows at server start, in the background

        // v0.60.5: wire SqlSaveBackend's kick hook so BanPlayer can drop the
        // target's TCP session immediately. Lookup is by lowercased username
        // (matches ActiveSessions key convention).
        SqlSaveBackend.KickActiveSessionHook = (username, reason) =>
        {
            try
            {
                var key = username?.ToLowerInvariant() ?? "";
                if (string.IsNullOrEmpty(key)) return;
                if (ActiveSessions.TryGetValue(key, out var s) && s != null)
                {
                    Console.Error.WriteLine($"[MUD] Banning kick: '{username}' ({reason})");
                    _ = s.DisconnectAsync(reason);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[MUD] KickActiveSessionHook error for '{username}': {ex.Message}");
            }
        };

        // v0.60.5: wire the in-memory permadeath cleanup hook. Player report
        // (Rage): "lost all 4 lives, made a new char, came back in my guild
        // still, actually still worshiping the same god." DB tables are handled
        // by PurgePlayerWorldState; this hook clears the per-process state that
        // doesn't live in SQLite -- god worship dict, relationship cache, etc.
        SqlSaveBackend.PermadeathPurgeHook = (username, displayName) =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(username)) return;
                // v0.65.0: GodSystem.SetPlayerGod and RelationshipSystem are keyed
                // by the character DISPLAY NAME (Name2) at every gameplay call site
                // (TempleLocation etc.), not the account username. Pre-fix this hook
                // passed the username, so when the two differed the worship +
                // relationship state was never actually cleared and re-bound to a
                // same-name recreation (the reported eldruin/Eldruin cross-link).
                // Clear by display name when available; also clear by username as a
                // belt-and-suspenders for any legacy data keyed by account.
                string primaryKey = !string.IsNullOrWhiteSpace(displayName) ? displayName! : username;

                // God worship: clears the player's entry AND decrements the
                // god's believer count atomically.
                try
                {
                    // v1.1.11: in any letter case; the worship dictionary is case-sensitive.
                    GodSystemSingleton.Instance.ClearPlayerGodAnyCase(primaryKey);
                    if (!string.Equals(primaryKey, username, StringComparison.OrdinalIgnoreCase))
                        GodSystemSingleton.Instance.SetPlayerGod(username, "");
                }
                catch (Exception gex) { Console.Error.WriteLine($"[MUD] PurgeHook god clear failed for '{primaryKey}': {gex.Message}"); }

                // Relationship cache: drop all per-player relationship entries.
                try
                {
                    RelationshipSystem.Instance?.ResetPlayerRelationships(primaryKey);
                    if (!string.Equals(primaryKey, username, StringComparison.OrdinalIgnoreCase))
                        RelationshipSystem.Instance?.ResetPlayerRelationships(username);
                }
                catch (Exception rex) { Console.Error.WriteLine($"[MUD] PurgeHook relationships clear failed for '{primaryKey}': {rex.Message}"); }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[MUD] PermadeathPurgeHook error for '{username}': {ex.Message}");
            }
        };

        // Bootstrap --admin users as God-level wizards in the database
        foreach (var adminUser in BootstrapAdminUsers)
        {
            var currentLevel = await sqlBackend.GetWizardLevel(adminUser);
            if (currentLevel < WizardLevel.God)
            {
                await sqlBackend.SetWizardLevel(adminUser, WizardLevel.God);
                Console.Error.WriteLine($"[MUD] Bootstrapped '{adminUser}' to God wizard level");
            }
        }

        // Initialize the room registry for player presence tracking
        var roomRegistry = new RoomRegistry();
        Console.Error.WriteLine("[MUD] Room registry initialized");

        // Initialize the group system for cooperative dungeon play
        var groupSystem = new GroupSystem();
        Console.Error.WriteLine("[MUD] Group system initialized");

        // Initialize the guild system for persistent guilds
        var guildSystem = new UsurperRemake.Systems.GuildSystem(_databasePath);
        Console.Error.WriteLine("[MUD] Guild system initialized");

        // Start the world simulator as an in-process background task
        // This replaces the separate usurper-world.service process
        // v1.1.13: the MUD takes the world sim lock, so door processes on this database start no world sim of
        // their own and know the owner. The MUD owns the shared records either way.
        // v1.1.14: a lock another process still holds is taken over here, once; the heartbeat after that only
        // keeps a lock the MUD holds (a compare-and-swap), so a door's world sim that lost it stops claiming it.
        string worldSimOwnerId = $"mud_{Environment.ProcessId}_{DateTime.UtcNow.Ticks}";
        if (!sqlBackend.TryAcquireWorldSimLock(worldSimOwnerId))
        {
            sqlBackend.TakeOverWorldSimLock(worldSimOwnerId);
            Console.Error.WriteLine("[MUD] The world sim lock was held by another process; the MUD takes it over");
        }
        var worldSimService = new WorldSimService(
            sqlBackend,
            simIntervalSeconds: UsurperRemake.BBS.DoorMode.SimIntervalSeconds,
            npcXpMultiplier: UsurperRemake.BBS.DoorMode.NpcXpMultiplier,
            saveIntervalMinutes: UsurperRemake.BBS.DoorMode.SaveIntervalMinutes,
            heartbeatOwnerId: worldSimOwnerId,
            writeWorldSnapshots: true   // O2: the hourly world_snapshots row, from the process that owns the world
        );
        _worldSimService = worldSimService;
        var worldSimTask = Task.Run(() => worldSimService.RunAsync(_cts.Token));
        Console.Error.WriteLine("[MUD] World simulator started as background task");

        // Start idle timeout watchdog (checks every 60 seconds for idle players)
        var idleWatchdogTask = Task.Run(() => IdleWatchdogAsync(_cts.Token));
        Console.Error.WriteLine($"[MUD] Idle timeout watchdog started ({IdleTimeout.TotalMinutes} min)");

        // v0.60.4: bot detection snapshot writer — every 30s, capture the
        // BotDetectionSystem ring buffers and UPSERT them to a single SQLite row
        // for the admin dashboard to read. No-op when no players are tracked.
        var botSnapshotTask = Task.Run(() => BotDetectionSnapshotLoopAsync(_cts.Token));
        Console.Error.WriteLine("[MUD] Bot detection snapshot writer started (30s interval)");

        // Start admin command queue poller (checks every 3 seconds for web dashboard commands)
        var adminPollerTask = Task.Run(() => AdminCommandPollerAsync(_cts.Token));
        Console.Error.WriteLine("[MUD] Admin command queue poller started (3s interval)");

        // v0.57.13: Discord bridge — ensure schema exists, then start the inbound poller.
        // The game side has no Discord secrets; the Node bot (ssh-proxy.js) handles the
        // actual Discord API connection. We communicate via the shared SQLite `discord_gossip` table.
        UsurperRemake.Systems.DiscordBridge.Initialize(_databasePath);
        var discordBridgeTask = Task.Run(() => DiscordBridgePollerAsync(_cts.Token));
        Console.Error.WriteLine("[MUD] Discord bridge poller started (250ms interval)");

        // v0.60.8: server settings apply-queue poller. The web admin UI writes
        // setting-change requests to server_config_apply_queue; this loop drains
        // them every 1s and applies them to the live GameConfig statics so
        // admin changes take effect without restart.
        var settingsApplyTask = Task.Run(() => ServerSettingsApplyLoopAsync(_cts.Token));
        Console.Error.WriteLine("[MUD] Server settings apply-queue poller started (1s interval)");

        // Start listening
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Start();
        Console.Error.WriteLine($"[MUD] Game server listening on 0.0.0.0:{_port}");

        var nextAcceptErrorLog = DateTime.MinValue;
        try
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_cts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex) when (!_cts.Token.IsCancellationRequested)
                {
                    // A failed accept (no file handles left, a client gone before it was accepted) is that one
                    // connection's problem. It used to end this loop, and with it the server for everybody.
                    // The wait keeps a lasting failure from using a whole core.
                    if (DateTime.UtcNow >= nextAcceptErrorLog)
                    {
                        nextAcceptErrorLog = DateTime.UtcNow.AddSeconds(10);
                        Console.Error.WriteLine($"[MUD] Could not accept a connection, still listening: {ex.Message}");
                    }
                    try { await Task.Delay(AcceptRetryDelay, _cts.Token); } catch (OperationCanceledException) { break; }
                    continue;
                }

                // Refused here, before any work is queued for it, when too many logins are waiting
                var loginSlot = AdmitConnection(client);
                if (loginSlot == null) continue;

                // Handle each connection in a tracked task so we can wait for
                // emergency saves to complete on shutdown
                var sessionTask = Task.Run(async () =>
                {
                    try
                    {
                        await HandleAdmittedConnectionAsync(client, sqlBackend, _cts.Token, loginSlot);
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine($"[MUD] Connection handler crashed: {ex.Message}");
                        DebugLogger.Instance.LogError("MUD", $"Connection handler crashed: {ex}");
                    }
                });
                lock (_sessionTasks)
                {
                    _sessionTasks.Add(sessionTask);
                    // Opportunistic cleanup of completed tasks to prevent unbounded growth
                    _sessionTasks.RemoveAll(t => t.IsCompleted);
                }
            }
        }
        finally
        {
            _listener.Stop();
            Console.Error.WriteLine("[MUD] Server stopped.");

            // Gracefully disconnect all sessions (closes streams, unblocks ReadLines)
            // Each on its own task with a common limit: the goodbye lines block on a client that stopped reading,
            // and one such client used to hold up everyone after it, whose saves then never ran.
            var online = ActiveSessions.Values.ToArray();
            var disconnects = Task.WhenAll(online.Select(s => Task.Run(() => s.DisconnectAsync(lang => Loc.GetIn(lang, "mud.shutdown_default_reason")))));
            await Task.WhenAny(disconnects, Task.Delay(TimeSpan.FromSeconds(5)));
            foreach (var session in online) session.CloseConnection();

            // CRITICAL: Wait for all session task finally blocks to complete (emergency saves).
            // Without this, the process may exit before SaveGame() finishes writing companion
            // and player data, causing equipment and progress loss on server restart/deploy.
            Task[] pendingSessions;
            lock (_sessionTasks)
            {
                pendingSessions = _sessionTasks.Where(t => !t.IsCompleted).ToArray();
            }
            if (pendingSessions.Length > 0)
            {
                Console.Error.WriteLine($"[MUD] Waiting for {pendingSessions.Length} session emergency saves to complete...");
                try
                {
                    await Task.WhenAll(pendingSessions).WaitAsync(TimeSpan.FromSeconds(30));
                    Console.Error.WriteLine("[MUD] All session emergency saves completed.");
                }
                catch (TimeoutException)
                {
                    Console.Error.WriteLine("[MUD] WARNING: Some session emergency saves timed out after 30s.");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[MUD] Session task wait error: {ex.Message}");
                }
            }

            // Wait for world simulator to finish its final save
            Console.Error.WriteLine("[MUD] Waiting for world simulator to shut down...");
            try { await worldSimTask; } catch (OperationCanceledException) { }
            Console.Error.WriteLine("[MUD] World simulator shut down.");
        }
    }

    private readonly List<Task> _sessionTasks = new();

    private static readonly TimeSpan AcceptRetryDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The waiting login slot for a connection just accepted, or null when it was refused and closed. The
    /// address of a loopback peer (a relay or the web proxy) is counted later, once its header names the player's.
    /// </summary>
    private LoginGate.Slot? AdmitConnection(TcpClient client)
    {
        string? peer = PeerAddressForTests;
        try { peer ??= (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString(); } catch { /* already closed */ }
        var slot = LoginGate.TryEnter();
        if (slot != null && LoginGate.TrySetAddress(slot, peer)) return slot;

        slot?.Dispose();
        LoginGate.LogRefusal(peer);
        try
        {
            // The send buffer of a new connection is empty, so this does not wait. "ERR:" is what the game clients show.
            client.Client.Send(System.Text.Encoding.UTF8.GetBytes(LoginTokenProtocol.ErrLine(Loc.GetIn(GameConfig.Language, "auth.err_busy")) + "\r\n"));
        }
        catch { /* the client is gone */ }
        client.Close();
        return null;
    }

    /// <summary>1.2.8, tests only: end each connection right after its login reply lines, before a session starts. Never set by the server.</summary>
    internal bool StopAfterLoginReply;

    /// <summary>1.3.11, tests only: the peer address a test connection is treated as having. Never set by the server.</summary>
    internal string? PeerAddressForTests;

    /// <summary>
    /// Handle a single incoming TCP connection.
    /// Supports two modes:
    ///   1. Protocol mode: first line is AUTH:... header (used by game client and relay)
    ///   2. Interactive mode: no AUTH header → show login/register menu over TCP (used by web terminal, raw telnet)
    /// </summary>
    private async Task HandleConnectionAsync(TcpClient client, SqlSaveBackend sqlBackend, CancellationToken ct)
    {
        var slot = AdmitConnection(client);
        if (slot != null) await HandleAdmittedConnectionAsync(client, sqlBackend, ct, slot);
    }

    /// <summary>One connection that holds a waiting login slot, until its session starts or it ends.</summary>
    private async Task HandleAdmittedConnectionAsync(TcpClient client, SqlSaveBackend sqlBackend, CancellationToken serverToken, LoginGate.Slot slot)
    {
        // Everything before the session runs on this token. At the limit the socket closes too, which also
        // ends a write to a client that stopped reading. The session gets the server's own token.
        using var loginCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
        loginCts.CancelAfter(LoginGate.LoginLimit);
        using var closeAtLimit = loginCts.Token.Register(() => { try { client.Close(); } catch { } });
        var ct = loginCts.Token;
        string? username = null;
        string? clientVersion = null; // from the optional AUTH 5th field (v0.65.13)
        PlayerSession? ownSession = null;     // v1.2.4: this connection's session once registered
        PlayerSession? kickedSession = null;  // v1.2.4: the stale session a reconnect kicked
        NetworkStream? loginStream = null;    // kept: after a cancelled read, client.GetStream() throws
        try
        {
            client.NoDelay = true;
            var rawStream = client.GetStream();
            loginStream = rawStream;

            // v0.64.0 PROXY protocol v2: check for a PROXY header at the
            // very start of the connection. sslh (when configured with
            // `proxyprotocol: 2` on a protocol stanza) prepends a 16-byte
            // header containing the original client IP before forwarding
            // raw user data. We need that IP for ban enforcement -- without
            // it, sslh's loopback forward makes every connection look like
            // 127.0.0.1 and bans would lock out the relay itself.
            //
            // If a PROXY header is present, parse it and use the source IP
            // as forwardedIP (same role as the X-IP header that relay paths
            // already use). If no PROXY header, the 12 read-ahead bytes are
            // real user data and get re-injected via PrependedStream so the
            // subsequent ReadLineAsync sees them as the start of the first
            // line (preserves backward compat with existing relays + raw
            // clients connecting without PROXY).
            //
            // 1.3.11: the raw TCP peer is read first. A header's address is believed
            // only from a loopback peer; from any other peer the header is consumed,
            // so the stream stays in sync, and its address is ignored. Only a process
            // on this host can present a loopback peer.
            string? rawPeerIp = PeerAddressForTests;
            if (rawPeerIp == null)
            {
                try { rawPeerIp = (client.Client.RemoteEndPoint as System.Net.IPEndPoint)?.Address.ToString(); }
                catch { /* socket may have closed */ }
            }
            bool isLoopbackPeer = false;
            if (!string.IsNullOrEmpty(rawPeerIp))
            {
                try
                {
                    var addr = System.Net.IPAddress.Parse(rawPeerIp);
                    isLoopbackPeer = System.Net.IPAddress.IsLoopback(addr);
                }
                catch { /* malformed; not loopback */ }
            }

            string? forwardedIP = null;
            bool proxyHeaderSeen = false; // 1.3.11: a header signature was read on this connection
            Stream stream;
            {
                var (proxySrcIp, leftover, signatureMatched) = await TryReadProxyProtocolV2Async(rawStream, ct);
                proxyHeaderSeen = signatureMatched;
                if (proxySrcIp != null && isLoopbackPeer)
                {
                    forwardedIP = proxySrcIp;
                    Console.Error.WriteLine($"[MUD] PROXY v2 client IP: {forwardedIP}");
                    stream = rawStream; // header consumed; raw stream now at user data
                }
                else if (proxySrcIp != null)
                {
                    Console.Error.WriteLine($"[MUD] SECURITY: ignored PROXY v2 address '{proxySrcIp}' from non-loopback peer {rawPeerIp ?? "unknown"}");
                    stream = rawStream; // header consumed; its address is not used
                }
                else if (leftover != null && leftover.Length > 0)
                {
                    stream = new PrependedStream(rawStream, leftover);
                }
                else
                {
                    stream = rawStream;
                }
            }

            // Try to read the AUTH header line (timeout after 500ms)
            // If we get an AUTH: header, use protocol mode.
            // If we get anything else or timeout, switch to interactive mode.
            string? authLine = null;
            bool isInteractive = false;
            byte[]? firstBytes = null;

            try
            {
                using var authCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                authCts.CancelAfter(TimeSpan.FromMilliseconds(500));
                authLine = await ReadLineAsync(stream, authCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Timeout — no AUTH header received, switch to interactive mode
                isInteractive = true;
            }

            // Check for X-IP forwarded client IP from relay/proxy.
            // v0.64.0: skip this if PROXY v2 already supplied the source IP.
            // Letting X-IP override a PROXY-supplied IP would defeat the whole
            // point of the PROXY parsing.
            string? proxyClientType = null;
            bool clientTypeLineSeen = false; // 1.3.11: an X-Client line came on this connection
            if (forwardedIP == null && authLine != null && authLine.StartsWith("X-IP:"))
            {
                string claimedIp = authLine.Substring(5).Trim();
                if (isLoopbackPeer)
                {
                    forwardedIP = claimedIp;
                    Console.Error.WriteLine($"[MUD] Forwarded client IP: {forwardedIP}");
                }
                else
                {
                    // v0.65.8 (audit T2 security): X-IP drives ban + login-throttle
                    // attribution. Honoring it from a non-loopback peer lets an
                    // external client spoof another address (evade its own ban, or
                    // pin failed-login lockouts on a victim IP). Consume the header
                    // line so the protocol stays in sync, but keep the raw peer as
                    // the effective identity.
                    Console.Error.WriteLine($"[MUD] SECURITY: ignored X-IP '{claimedIp}' from non-loopback peer {rawPeerIp ?? "unknown"}");
                }
                // Read the next line for AUTH header or X-Client
                authLine = null;
                try
                {
                    using var authCts2 = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    authCts2.CancelAfter(TimeSpan.FromMilliseconds(500));
                    authLine = await ReadLineAsync(stream, authCts2.Token);
                    // Check for X-Client type header (Web, Electron, etc.)
                    if (authLine != null && authLine.StartsWith("X-Client:"))
                    {
                        proxyClientType = authLine.Substring(9).Trim();
                        clientTypeLineSeen = true;
                        Console.Error.WriteLine($"[MUD] Client type: {proxyClientType}");
                        // Read one more line for potential AUTH header
                        authLine = null;
                        try
                        {
                            using var authCts3 = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            authCts3.CancelAfter(TimeSpan.FromMilliseconds(500));
                            authLine = await ReadLineAsync(stream, authCts3.Token);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            isInteractive = true;
                        }
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    isInteractive = true;
                }
            }

            if (authLine != null && !authLine.StartsWith("AUTH:"))
            {
                // Got a line but it's not AUTH — treat as interactive
                isInteractive = true;
                firstBytes = System.Text.Encoding.UTF8.GetBytes(authLine);
            }

            // (rawPeerIp / isLoopbackPeer captured above, before the X-IP parse --
            // v0.65.8 moved the capture up so the X-IP header itself is trust-gated.)

            // v0.60.5: IP-ban check at the earliest practical point. Effective IP
            // is the X-IP forwarded header value if a relay set one (web/SSH gateway),
            // otherwise the raw TCP peer address. Banned IPs get a polite message and
            // a closed socket — no auth attempt, no register attempt, no session.
            string? effectiveIp = forwardedIP;
            if (string.IsNullOrEmpty(effectiveIp))
                effectiveIp = rawPeerIp;
            if (!string.IsNullOrEmpty(effectiveIp) && sqlBackend.IsIpBanned(effectiveIp))
            {
                var ipReason = sqlBackend.GetIpBanReason(effectiveIp);
                try
                {
                    await WriteLineAsync(stream, "");
                    await WriteLineAsync(stream, "  Connection refused: this address is banned from the server.");
                    if (!string.IsNullOrEmpty(ipReason))
                        await WriteLineAsync(stream, $"  Reason: {ipReason}");
                    await WriteLineAsync(stream, "");
                }
                catch { /* socket may already be dead */ }
                Console.Error.WriteLine($"[MUD] Refused banned IP {effectiveIp} (reason: {ipReason ?? "none"})");
                client.Close();
                return;
            }

            // A relayed player's own address is known only now
            if (!LoginGate.TrySetAddress(slot, effectiveIp))
            {
                LoginGate.LogRefusal(effectiveIp);
                await WriteLineAsync(stream, LoginTokenProtocol.ErrLine(Loc.GetIn(GameConfig.Language, "auth.err_busy")));
                client.Close();
                return;
            }

            string connectionType;
            bool isPlainText = false;
            bool isCp437 = false;
            bool gmcpEnabled = false;
            bool wantsServerEcho = false;

            if (isInteractive)
            {
                // Telnet negotiation: tell MUD clients the server will handle echo,
                // suppressing their local echo. Without this, Mudlet (and other MUD
                // clients) echo keystrokes locally AND the server echoes them back via
                // ReadLineInteractiveAsync, causing every character to appear twice.
                //   IAC WILL ECHO  (0xFF 0xFB 0x01) — server will echo, disable client echo
                //   IAC WILL SGA   (0xFF 0xFB 0x03) — suppress go-ahead (character mode)
                //   IAC WILL GMCP  (0xFF 0xFB 0xC9) — v0.57.21: offer GMCP out-of-band events
                await stream.WriteAsync(new byte[] { 0xFF, 0xFB, 0x01, 0xFF, 0xFB, 0x03, 0xFF, 0xFB, 0xC9 }, 0, 9, ct);
                await stream.FlushAsync(ct);

                // Probe terminal type to detect screen-reader and CP437 BBS clients,
                // and capture any GMCP DO/DONT response that arrives in the same window.
                var probeResult = await ProbeTtypeAsync(stream, ct);
                isPlainText = probeResult.isPlainText;
                isCp437 = probeResult.isCp437;
                gmcpEnabled = probeResult.gmcpEnabled;
                if (gmcpEnabled)
                    Console.Error.WriteLine($"[MUD] GMCP enabled for {client.Client.RemoteEndPoint}");
                if (isPlainText)
                    Console.Error.WriteLine($"[MUD] Screen-reader client detected from {client.Client.RemoteEndPoint} — plain text mode");
                if (isCp437)
                    Console.Error.WriteLine($"[MUD] CP437 BBS terminal detected ({probeResult.ttype}) from {client.Client.RemoteEndPoint}");

                // Interactive mode: present login/register menu directly over TCP
                Console.Error.WriteLine($"[MUD] Interactive connection from {client.Client.RemoteEndPoint}");
                var result = await InteractiveAuthAsync(stream, sqlBackend, ct, isPlainText, isCp437, effectiveIp, echoInput: !probeResult.clientRefusedEcho);
                if (result == null)
                {
                    client.Close();
                    return;
                }
                username = result.Value.username;
                connectionType = proxyClientType ?? result.Value.connectionType;
            }
            else if (authLine == LoginTokenProtocol.CapsLine)
            {
                // 1.2.8: the capability probe. One reply line and close: no session, no throttle record, no log.
                await WriteLineAsync(stream, LoginTokenProtocol.CapsReply);
                client.Close();
                return;
            }
            else if (LoginTokenProtocol.IsTokenLoginLine(authLine))
            {
                // 1.2.8: a remember-me token login (AUTH:TOKEN1, no ':' after AUTH:). The line is never logged.
                var tokenLogin = await TokenLoginAsync(authLine!, stream, sqlBackend, effectiveIp, client);
                if (tokenLogin == null)
                {
                    client.Close();
                    return;
                }
                (username, connectionType, clientVersion, wantsServerEcho) = tokenLogin.Value;
                var tokenUserKey = username.ToLowerInvariant();
                username = tokenUserKey;

                // Kick existing session if duplicate (reconnect takes priority), as for a password login
                if (ActiveSessions.TryGetValue(tokenUserKey, out var existingTokenSession))
                {
                    await KickStaleSessionAsync(tokenUserKey, existingTokenSession, "reconnect");
                    kickedSession = existingTokenSession;
                }

                await WriteLineAsync(stream, LoginTokenProtocol.OkLine);
            }
            else
            {
                // Protocol mode: parse AUTH header
                var parts = authLine!.Split(':', 5);
                if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[1]))
                {
                    await WriteLineAsync(stream, "ERR:Invalid auth format. Expected AUTH:username:connectionType");
                    client.Close();
                    return;
                }

                string? password = null;
                bool isRegistration = false;

                if (parts.Length == 5 && parts[3].Trim().Equals("REGISTER", StringComparison.OrdinalIgnoreCase))
                {
                    username = parts[1].Trim();
                    password = parts[2];
                    connectionType = parts[4].Trim();
                    isRegistration = true;
                }
                else if (parts.Length >= 4)
                {
                    username = parts[1].Trim();
                    password = parts[2];
                    connectionType = parts[3].Trim();
                    // v0.65.13: optional 5th field is the client's game version
                    // (AUTH:user:pass:type:version). Pre-0.65.13 clients omit it.
                    // It was introduced to pick a portrait color tier; that system
                    // is gone, but the field is kept because both ends already
                    // parse it correctly and it is useful for diagnostics.
                    // Do not remove it casually: a mismatch between this parser
                    // and RelayClient's is what caused the v1.0.1 login outage.
                    if (parts.Length == 5 && !string.IsNullOrWhiteSpace(parts[4]))
                        clientVersion = parts[4].Trim();
                }
                else
                {
                    username = parts[1].Trim();
                    connectionType = parts[2].Trim();
                }

                connectionType = ParseConnectionTypeParams(connectionType, out wantsServerEcho, out bool wantsToken);
                string? tokenReply = null; // 1.2.8: the line after OK when the login asked for a token

                var usernameKey = username.ToLowerInvariant();
                Console.Error.WriteLine($"[MUD] Connection from {client.Client.RemoteEndPoint}: user={username}, type={connectionType}, auth={( password != null ? (isRegistration ? "register" : "password") : "trusted" )}");

                // SECURITY: trusted auth (the 3-part AUTH:user:type form, no password).
                // 1.3.11: refused unless the server was started with --allow-trusted-auth,
                // and then accepted only from a loopback peer (the raw TCP peer, which no
                // header can change) that sent no PROXY header and no X-Client line on
                // this connection. Every refusal gets the same reply.
                string? trustedAuthRefusal = TrustedAuthRefusal(UsurperRemake.BBS.DoorMode.AllowTrustedAuth, isLoopbackPeer, proxyHeaderSeen, clientTypeLineSeen);
                if (password == null && trustedAuthRefusal != null)
                {
                    Console.Error.WriteLine($"[MUD] SECURITY: rejected trusted-auth ({trustedAuthRefusal}) from peer {rawPeerIp ?? "unknown"} (claimed user='{username}', type='{connectionType}')");
                    await WriteLineAsync(stream, "ERR:Authentication required. Trusted auth is only available from local relays.");
                    client.Close();
                    return;
                }

                // v0.65.0: per-IP brute-force throttle (see _failedLogins). v1.2.6: checked
                // before registration too, since registration attempts count in it.
                if (password != null && IsLoginThrottled(effectiveIp, out int throttleWait))
                {
                    Console.Error.WriteLine($"[MUD] SECURITY: throttled AUTH attempt from {effectiveIp} ({throttleWait}s remaining)");
                    await WriteLineAsync(stream, $"ERR:Too many failed logins. Try again in {throttleWait} seconds.");
                    client.Close();
                    return;
                }

                // Handle registration
                if (isRegistration && password != null)
                {
                    var (regSuccess, regMessage) = await sqlBackend.RegisterPlayer(username, password, effectiveIp);
                    if (!regSuccess)
                    {
                        RecordFailedLogin(effectiveIp); // v1.2.6: a refused registration (a taken name too) counts
                        Console.Error.WriteLine($"[MUD] Registration failed for '{username}': {regMessage}");
                        await WriteLineAsync(stream, $"ERR:{regMessage}");
                        client.Close();
                        return;
                    }
                    Console.Error.WriteLine($"[MUD] New player registered: '{username}'");
                }

                // If password was provided, verify it against the database
                if (password != null)
                {
                    var (success, displayName, message, screenReader, language, reason) = await sqlBackend.AuthenticatePlayer(username, password, effectiveIp);
                    if (!success)
                    {
                        RecordFailedLogin(effectiveIp);
                        Console.Error.WriteLine(AuthFailedLogLine(username, reason));
                        // 1.3.4: while this server sends mail, a wrong password or unknown name also gets the
                        // website reset address, on the same line (relay and desktop clients show the text after ERR:)
                        if (SqlSaveBackend.IsGenericLoginFailure(reason) && UsurperRemake.Systems.MailSwitch.IsOn(sqlBackend))
                            message = WithForgotPointer(message, null, UsurperRemake.Systems.MailSite.Read(sqlBackend));
                        await WriteLineAsync(stream, $"ERR:{message}");
                        client.Close();
                        return;
                    }
                    ClearFailedLogins(effectiveIp);
                    // 1.2.8: a remembered login asked for with ";token=1": the row is made before OK.
                    if (wantsToken)
                    {
                        var issued = sqlBackend.IssueLoginToken(username, connectionType);
                        tokenReply = issued is { } t
                            ? $"{LoginTokenProtocol.TokenReplyPrefix}{t.Token}:{t.ExpiresUnix}"
                            : LoginTokenProtocol.TokenReplyNone;
                    }
                    // Account-level preferences (screenReader, language) are loaded by PlayerSession
                    // directly from DB after SessionContext is created (per-session AsyncLocal).
                    // Do NOT replace username with displayName — displayName is a cosmetic
                    // value from save data that can be corrupted (e.g., by alt character bugs).
                    // The session identity must always be the login key (account name).
                }

                // Auto-provision: create account if it doesn't exist (trusted auth only)
                if (password == null && UsurperRemake.BBS.DoorMode.AutoProvision)
                {
                    if (!sqlBackend.PlayerExists(username))
                    {
                        var (provSuccess, provMessage) = await sqlBackend.AutoProvisionPlayer(username);
                        if (!provSuccess)
                        {
                            Console.Error.WriteLine($"[MUD] Auto-provision failed for '{username}': {provMessage}");
                            await WriteLineAsync(stream, $"ERR:{provMessage}");
                            client.Close();
                            return;
                        }
                        Console.Error.WriteLine($"[MUD] Auto-provisioned new account: '{username}'");
                    }
                }

                // Normalize to lowercase for consistent key usage
                username = usernameKey;

                // Kick existing session if duplicate (reconnect takes priority)
                if (ActiveSessions.TryGetValue(usernameKey, out var existingSession))
                {
                    await KickStaleSessionAsync(usernameKey, existingSession, "reconnect");
                    kickedSession = existingSession;
                }

                // Send OK to signal auth success. v1.2.4: sent before waiting for the kicked
                // session's cleanup; clients give up on the OK after 5 seconds.
                await WriteLineAsync(stream, "OK");
                if (tokenReply != null)
                    await WriteLineAsync(stream, tokenReply); // 1.2.8: exactly one line after OK, never logged
            }

            // 1.2.8 tests: the login replies are checked without starting a game session
            if (StopAfterLoginReply) return;

            // v1.2.4: let the kicked session's emergency save finish before this one loads.
            await WaitForStaleCleanupAsync(kickedSession);

            // The login is over: its limits must not reach the session
            closeAtLimit.Dispose();
            ct.ThrowIfCancellationRequested();
            slot.Dispose();

            // Create and start the player session
            var sessionUsernameKey = username.ToLowerInvariant();

            // Create and start the player session
            {
                var session = new PlayerSession(
                    username: username,
                    connectionType: connectionType,
                    tcpClient: client,
                    stream: stream,
                    sqlBackend: sqlBackend,
                    server: this,
                    cancellationToken: serverToken,
                    isPlainText: isPlainText,
                    isCp437: isCp437,
                    gmcpEnabled: gmcpEnabled,
                    forwardedIP: forwardedIP,
                    wantsServerEcho: wantsServerEcho
                );
                session.ClientVersion = clientVersion;

                // If TryAdd fails (race condition), kick stale session and retry
                if (!await RegisterSessionAsync(sessionUsernameKey, session))
                {
                    string startLang = sqlBackend.GetAccountPreferences(username).language;
                    await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {Loc.GetIn(startLang, "auth.err_session_start")}\u001b[0m\r\n", isCp437);
                    client.Close();
                    return;
                }
                ownSession = session;

                Console.Error.WriteLine($"[MUD] Session started for '{username}' ({connectionType}). Active sessions: {ActiveSessions.Count}");
                await session.RunAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown, or a login that ran into one of its limits
            if (!serverToken.IsCancellationRequested && username == null)
            {
                Console.Error.WriteLine("[MUD] Closed a login that was left waiting");
                try { await WriteLineAsync(loginStream!, $"\r\n  {Loc.GetIn(GameConfig.Language, "auth.login_idle")}"); } catch { /* already closed */ }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MUD] Connection error for '{username ?? "unknown"}': {ex.Message}");
        }
        finally
        {
            slot.Dispose();

            // Clean up session
            if (username != null)
                EndConnection(username, ownSession);

            try { client.Close(); } catch { }
        }
    }

    /// <summary>
    /// Interactive authentication over TCP. Shows a login/register menu and
    /// collects credentials directly from the terminal. Used by web terminal
    /// and raw telnet connections that don't send an AUTH header.
    /// </summary>
    private async Task<(string username, string connectionType)?> InteractiveAuthAsync(
        Stream stream, SqlSaveBackend sqlBackend, CancellationToken ct, bool isPlainText = false, bool isCp437 = false, string? effectiveIp = null, bool echoInput = true)
    {
        const int MAX_ATTEMPTS = 5;

        // v0.65.12 (loc audit Tier A-1): the login gate was 100% hardcoded
        // English -- a fully-translated game sat behind an English door. All
        // strings now render via Loc.GetIn(authLang), and [G] cycles through
        // the installed languages BEFORE login. On successful REGISTRATION the
        // chosen language is persisted to the account so the first session
        // starts localized; existing accounts keep their saved preference
        // (applied in PlayerSession as before).
        string authLang = "en";
        var langCodes = UsurperRemake.Systems.Loc.AvailableLanguages?.Select(l => l.Code).ToList()
            ?? new List<string> { "en" };
        if (langCodes.Count == 0) langCodes.Add("en");
        string L(string key, params object[] args) => UsurperRemake.Systems.Loc.GetIn(authLang, key, args);
        bool loginFailed = false; // 1.3.4: the forgot password choice appears after a failed login

        for (int attempt = 0; attempt < MAX_ATTEMPTS; attempt++)
        {
            if (ct.IsCancellationRequested) return null;

            // 1.3.4: read at each menu; with mail off there is no reset choice
            bool offerForgot = loginFailed && UsurperRemake.Systems.MailSwitch.IsOn(sqlBackend);

            string langName = authLang;
            foreach (var ll in UsurperRemake.Systems.Loc.AvailableLanguages)
            {
                if (ll.Code == authLang) { langName = ll.Name; break; }
            }

            // Show auth menu
            if (isPlainText)
            {
                await WriteAnsiAsync(stream, $"\r\n=== {L("auth.title")} ===\r\n", isCp437);
                await WriteAnsiAsync(stream, $"[L] {L("auth.login")}\r\n", isCp437);
                await WriteAnsiAsync(stream, $"[R] {L("auth.register")}\r\n", isCp437);
                if (offerForgot)
                    await WriteAnsiAsync(stream, $"[F] {L("auth.forgot")}\r\n", isCp437);
                await WriteAnsiAsync(stream, $"[G] {L("auth.language")} ({langName})\r\n", isCp437);
                await WriteAnsiAsync(stream, $"[Q] {L("auth.quit")}\r\n", isCp437);
                await WriteAnsiAsync(stream, $"{L("auth.choice")} ", isCp437);
            }
            else
            {
                // v1.2.5: the box is 79 columns wide (it was 80); AuthBoxRows, shared with the SSH relay.
                await WriteAnsiAsync(stream, "\u001b[2J\u001b[H", isCp437); // Clear screen
                var entries = new List<(string, string, string)> { (AuthMenuColor, "L", L("auth.login")), (AuthMenuColor, "R", L("auth.register")) };
                if (offerForgot) entries.Add((AuthMenuColor, "F", L("auth.forgot")));
                entries.Add((AuthMenuColor, "G", $"{L("auth.language")} ({langName})"));
                entries.Add((AuthQuitColor, "Q", L("auth.quit")));
                foreach (var row in AuthBoxRows(L("auth.title"), entries))
                    await WriteAnsiAsync(stream, row + "\r\n", isCp437);
                await WriteAnsiAsync(stream, "\u001b[0m", isCp437);
                await WriteAnsiAsync(stream, $"\r\n  {L("auth.choice")} ", isCp437);
            }

            // v1.0.4 (issue #115): echo what the player types at the login gate. The server
            // sends IAC WILL ECHO on connect, so compliant clients stop local echo, and in-game
            // input on these same direct connections is already echoed by the server
            // (PlayerSession sets Terminal.ServerEchoes for ConnectionType "MUD"). The login
            // menu was the one place that stayed silent, so players typed blind until they
            // were in the game. Passwords echo as '*'. A client that answered IAC DONT ECHO
            // keeps its local echo and is left alone (echoInput false).
            var choice = (await ReadLineAsync(stream, ct, echo: echoInput))?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(choice)) continue;
            if (choice == "Q") return null;
            if (choice == "G")
            {
                // Cycle to the next installed language; doesn't consume an attempt.
                int idx = langCodes.IndexOf(authLang);
                authLang = langCodes[(idx + 1) % langCodes.Count];
                attempt--;
                continue;
            }

            if (choice == "F" && offerForgot)
            {
                // 1.3.4 (1.3): one reset request row whatever the name, then one fixed reply. The name is not
                // logged (a player may type an address there).
                if (isPlainText)
                    await WriteAnsiAsync(stream, $"{L("auth.forgot_name")} ", isCp437);
                else
                    await WriteAnsiAsync(stream, $"\r\n\u001b[1;33m  {L("auth.forgot_name")} \u001b[0m", isCp437);
                var forgotName = (await ReadLineAsync(stream, ct, echo: echoInput))?.Trim();
                if (string.IsNullOrEmpty(forgotName)) continue;
                bool written = sqlBackend.RequestPasswordReset(forgotName, effectiveIp, authLang);
                Console.Error.WriteLine($"[MUD] Password reset request from {effectiveIp ?? "unknown"} ({(written ? "queued" : "not queued")})");
                foreach (var row in ForgotReplyRows(authLang))
                    await WriteAnsiAsync(stream, isPlainText ? $"{row}\r\n" : $"\r\n\u001b[1;32m  {row}\u001b[0m", isCp437);
                await WriteAnsiAsync(stream, "\r\n\r\n", isCp437);
                continue;
            }

            string? username = null;
            string? password = null;
            bool isRegistration = false;

            if (choice == "L")
            {
                if (isPlainText)
                {
                    await WriteAnsiAsync(stream, $"{L("auth.username")} ", isCp437);
                    username = (await ReadLineAsync(stream, ct, echo: echoInput))?.Trim();
                    if (string.IsNullOrEmpty(username)) continue;
                    await WriteAnsiAsync(stream, $"{L("auth.password")} ", isCp437);
                    password = (await ReadLineAsync(stream, ct, echo: echoInput, maskChar: '*'))?.Trim();
                    if (string.IsNullOrEmpty(password)) continue;
                }
                else
                {
                    await WriteAnsiAsync(stream, $"\r\n\u001b[1;37m  {L("auth.username")} \u001b[0m", isCp437);
                    username = (await ReadLineAsync(stream, ct, echo: echoInput))?.Trim();
                    if (string.IsNullOrEmpty(username)) continue;
                    await WriteAnsiAsync(stream, $"\u001b[1;37m  {L("auth.password")} \u001b[0m", isCp437);
                    password = (await ReadLineAsync(stream, ct, echo: echoInput, maskChar: '*'))?.Trim();
                    if (string.IsNullOrEmpty(password)) continue;
                }
            }
            else if (choice == "R")
            {
                if (isPlainText)
                {
                    await WriteAnsiAsync(stream, $"{L("auth.reg_username")} ", isCp437);
                    username = (await ReadLineAsync(stream, ct, echo: echoInput))?.Trim();
                    if (string.IsNullOrEmpty(username)) continue;
                    if (username.Length < 2 || username.Length > 20)
                    {
                        await WriteAnsiAsync(stream, $"{L("auth.err_username_len")}\r\n\r\n", isCp437);
                        continue;
                    }
                    await WriteAnsiAsync(stream, $"{L("auth.reg_password")} ", isCp437);
                    password = (await ReadLineAsync(stream, ct, echo: echoInput, maskChar: '*'))?.Trim();
                    if (string.IsNullOrEmpty(password)) continue;
                    if (password.Length < GameConfig.MinPasswordLength)
                    {
                        await WriteAnsiAsync(stream, $"{L("auth.err_password_len")}\r\n\r\n", isCp437);
                        continue;
                    }
                    await WriteAnsiAsync(stream, $"{L("auth.reg_confirm")} ", isCp437);
                    var confirm = (await ReadLineAsync(stream, ct, echo: echoInput, maskChar: '*'))?.Trim();
                    if (password != confirm)
                    {
                        await WriteAnsiAsync(stream, $"{L("auth.err_password_match")}\r\n\r\n", isCp437);
                        continue;
                    }
                }
                else
                {
                    await WriteAnsiAsync(stream, $"\r\n\u001b[1;32m  {L("auth.reg_username")} \u001b[0m", isCp437);
                    username = (await ReadLineAsync(stream, ct, echo: echoInput))?.Trim();
                    if (string.IsNullOrEmpty(username)) continue;
                    if (username.Length < 2 || username.Length > 20)
                    {
                        await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {L("auth.err_username_len")}\u001b[0m\r\n\r\n", isCp437);
                        continue;
                    }
                    await WriteAnsiAsync(stream, $"\u001b[1;32m  {L("auth.reg_password")} \u001b[0m", isCp437);
                    password = (await ReadLineAsync(stream, ct, echo: echoInput, maskChar: '*'))?.Trim();
                    if (string.IsNullOrEmpty(password)) continue;
                    if (password.Length < GameConfig.MinPasswordLength)
                    {
                        await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {L("auth.err_password_len")}\u001b[0m\r\n\r\n", isCp437);
                        continue;
                    }
                    await WriteAnsiAsync(stream, $"\u001b[1;32m  {L("auth.reg_confirm")} \u001b[0m", isCp437);
                    var confirm = (await ReadLineAsync(stream, ct, echo: echoInput, maskChar: '*'))?.Trim();
                    if (password != confirm)
                    {
                        await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {L("auth.err_password_match")}\u001b[0m\r\n\r\n", isCp437);
                        continue;
                    }
                }
                isRegistration = true;
            }
            else
            {
                continue;
            }

            // v0.65.0: per-IP brute-force throttle (see _failedLogins). The
            // per-connection 5-attempt loop alone reset on reconnect. v1.2.6:
            // checked before registration too, since registration attempts count in it.
            if (IsLoginThrottled(effectiveIp, out int interactiveWait))
            {
                Console.Error.WriteLine($"[MUD] SECURITY: throttled interactive login from {effectiveIp} ({interactiveWait}s remaining)");
                string throttleMsg = L("auth.err_throttled", interactiveWait);
                if (isPlainText)
                    await WriteAnsiAsync(stream, $"{L("auth.err_prefix", throttleMsg)}\r\n\r\n", isCp437);
                else
                    await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {throttleMsg}\u001b[0m\r\n\r\n", isCp437);
                break; // end the attempt loop; connection closes below
            }

            // Process registration
            if (isRegistration)
            {
                var (regSuccess, regMessage) = await sqlBackend.RegisterPlayer(username!, password!, effectiveIp, authLang);
                if (!regSuccess)
                {
                    RecordFailedLogin(effectiveIp); // v1.2.6: a refused registration (a taken name too) counts
                    Console.Error.WriteLine($"[MUD] Registration failed for '{username}': {regMessage}");
                    if (isPlainText)
                        await WriteAnsiAsync(stream, $"{L("auth.err_prefix", regMessage)}\r\n\r\n", isCp437);
                    else
                        await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {regMessage}\u001b[0m\r\n\r\n", isCp437);
                    continue;
                }
                Console.Error.WriteLine($"[MUD] New player registered: '{username}'");
                // Persist the gate-chosen language so the first session (and
                // first character) starts localized. English is the column
                // default, so only non-en needs a write.
                if (authLang != "en") sqlBackend.SetAccountLanguage(username!, authLang);
                // 1.3.4 (1.4): the optional email step, only where this server sends mail
                if (UsurperRemake.Systems.MailSwitch.IsOn(sqlBackend))
                    await RegistrationEmailStepAsync(stream, sqlBackend, ct, username!, effectiveIp, authLang, isPlainText, isCp437, echoInput);
            }

            // Authenticate
            var (success, displayName, message, screenReader, language, reason) = await sqlBackend.AuthenticatePlayer(username!, password!, effectiveIp, authLang);
            if (!success)
            {
                loginFailed = true;
                RecordFailedLogin(effectiveIp);
                Console.Error.WriteLine(AuthFailedLogLine(username!, reason));
                // v1.2.6: the generic message, then the register hint on its own row ([R] is on this menu)
                var failRows = SqlSaveBackend.LoginFailureRows(authLang, message, reason);
                if (isPlainText)
                {
                    await WriteAnsiAsync(stream, $"{L("auth.err_prefix", failRows[0])}\r\n", isCp437);
                    foreach (var row in failRows.Skip(1))
                        await WriteAnsiAsync(stream, $"{row}\r\n", isCp437);
                    await WriteAnsiAsync(stream, "\r\n", isCp437);
                }
                else
                {
                    await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {failRows[0]}\u001b[0m\r\n", isCp437);
                    foreach (var row in failRows.Skip(1))
                        await WriteAnsiAsync(stream, $"\u001b[1;33m  {row}\u001b[0m\r\n", isCp437);
                    await WriteAnsiAsync(stream, "\r\n", isCp437);
                }
                continue;
            }

            // Apply account-level preferences before game starts
            // Account-level preferences applied in PlayerSession after SessionContext is created
            // (see trusted auth path comment for explanation)

            // Do NOT replace username with displayName — displayName is cosmetic.
            // The session identity must always be the login key (account name).

            ClearFailedLogins(effectiveIp); // v0.65.0: successful login forgives the IP

            // Kick existing session if duplicate (reconnect takes priority)
            var interactiveKey = username!.ToLowerInvariant();
            if (ActiveSessions.TryGetValue(interactiveKey, out var existingInteractive))
            {
                await KickStaleSessionAsync(interactiveKey, existingInteractive, "reconnect");
                await WaitForStaleCleanupAsync(existingInteractive);
                if (isPlainText)
                    await WriteAnsiAsync(stream, $"{L("auth.prev_session")}\r\n", isCp437);
                else
                    await WriteAnsiAsync(stream, $"\r\n\u001b[1;33m  {L("auth.prev_session")}\u001b[0m\r\n", isCp437);
            }

            if (isPlainText)
                await WriteAnsiAsync(stream, $"{L("auth.welcome", username!)}\r\n\r\n", isCp437);
            else
                await WriteAnsiAsync(stream, $"\r\n\u001b[1;32m  {L("auth.welcome", username!)}\u001b[0m\r\n\r\n", isCp437);
            Console.Error.WriteLine($"[MUD] Interactive auth succeeded for '{username}'");
            return (username!, "MUD");
        }

        if (isPlainText)
            await WriteAnsiAsync(stream, $"{L("auth.too_many")}\r\n", isCp437);
        else
            await WriteAnsiAsync(stream, $"\r\n\u001b[1;31m  {L("auth.too_many")}\u001b[0m\r\n", isCp437);
        return null;
    }

    /// <summary>1.3.4: a failed AUTH line login's message with the website reset address after it, in the language
    /// the message itself uses (the AUTH line gives no language: the server's, as AuthenticatePlayer's text). The
    /// address is on <paramref name="site"/> (world_state mail_site, checked again here), or the default site.</summary>
    internal static string WithForgotPointer(string message, string? lang = null, string? site = null) =>
        $"{message} {UsurperRemake.Systems.Loc.GetIn(string.IsNullOrEmpty(lang) ? GameConfig.Language : lang, "auth.forgot_pointer", UsurperRemake.Systems.MailSite.ForgotUrl(UsurperRemake.Systems.MailSite.Resolve(site)))}";

    /// <summary>1.3.4: the one reply to a forgot password request, the same for every name.</summary>
    internal static List<string> ForgotReplyRows(string lang) => new()
    {
        UsurperRemake.Systems.Loc.GetIn(lang, "auth.forgot_sent"),
        UsurperRemake.Systems.Loc.GetIn(lang, "auth.forgot_sent2"),
    };

    /// <summary>
    /// 1.3.4 (1.4): after a registration at this menu, one optional address. Blank skips; a typo asks again (three
    /// tries); an address goes into a verify request, never into the players row. Either way the account is not
    /// asked again at its first login. A dropped connection marks nothing, so the first login asks. Before the
    /// question: that a forgotten password without an address needs the operator, and what the address is used for;
    /// with no address added, that the operator will have to reset a forgotten password.
    /// </summary>
    private static async Task RegistrationEmailStepAsync(Stream stream, SqlSaveBackend sqlBackend, CancellationToken ct, string username,
        string? effectiveIp, string authLang, bool isPlainText, bool isCp437, bool echoInput)
    {
        string L(string key) => UsurperRemake.Systems.Loc.GetIn(authLang, key);
        async Task Rows(string key, string ansi)
        {
            foreach (var row in L(key).Split('\n'))
                await WriteAnsiAsync(stream, isPlainText ? $"{row}\r\n" : $"\u001b[{ansi}m  {row}\u001b[0m\r\n", isCp437);
        }
        await Rows("auth.reg_email_note", "0;37");
        await Rows("email.about", "0;37");
        bool added = false;
        for (int i = 0; i < 3; i++)
        {
            if (isPlainText)
                await WriteAnsiAsync(stream, $"{L("auth.reg_email")} ", isCp437);
            else
                await WriteAnsiAsync(stream, $"\u001b[1;32m  {L("auth.reg_email")} \u001b[0m", isCp437);
            var typed = await ReadLineAsync(stream, ct, echo: echoInput);
            if (typed == null) return;
            typed = typed.Trim();
            if (typed.Length == 0) break;
            if (UsurperRemake.Systems.AccountEmail.Normalize(typed) == null)
            {
                await WriteAnsiAsync(stream, isPlainText ? $"{L("auth.err_email_invalid")}\r\n" : $"\u001b[1;31m  {L("auth.err_email_invalid")}\u001b[0m\r\n", isCp437);
                continue;
            }
            sqlBackend.RequestEmailVerify(username, typed, effectiveIp, authLang);
            await WriteAnsiAsync(stream, isPlainText ? $"{L("auth.reg_email_sent")}\r\n" : $"\u001b[1;32m  {L("auth.reg_email_sent")}\u001b[0m\r\n", isCp437);
            added = true;
            break;
        }
        if (!added) await Rows("auth.reg_email_skipped", "1;33");
        sqlBackend.MarkEmailPrompted(username);
    }

    /// <summary>Cached CP437 encoding instance (initialized once on first use).</summary>
    private static System.Text.Encoding? _cp437Encoding;

    /// <summary>Write ANSI text to a network stream, optionally encoding as CP437.</summary>
    private static async Task WriteAnsiAsync(Stream stream, string text, bool cp437 = false)
    {
        byte[] bytes;
        if (cp437)
        {
            if (_cp437Encoding == null)
            {
                System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
                _cp437Encoding = System.Text.Encoding.GetEncoding(437,
                    new System.Text.EncoderReplacementFallback("?"),
                    new System.Text.DecoderReplacementFallback("?"));
            }
            // v0.65.12 (loc audit): Hungarian double-acute vowels are not in
            // CP437; transliterate to umlaut forms instead of '?'.
            text = text.Replace('ő', 'ö').Replace('ű', 'ü').Replace('Ő', 'Ö').Replace('Ű', 'Ü');
            bytes = _cp437Encoding.GetBytes(text);
        }
        else
        {
            bytes = System.Text.Encoding.UTF8.GetBytes(text);
        }
        await stream.WriteAsync(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// Probe the client's terminal type via telnet TTYPE negotiation.
    /// Sends IAC DO TTYPE + IAC SB TTYPE SEND, waits up to 250ms for a response.
    /// Returns (isPlainText, isCp437, ttypeString, gmcpEnabled).
    /// isPlainText=true for screen readers (VIP Mud). isCp437=true for BBS terminals (SyncTerm, etc.).
    /// gmcpEnabled=true if the client responded IAC DO GMCP to our IAC WILL GMCP offer.
    /// Called only for interactive (non-AUTH) connections after the 500ms AUTH timeout.
    /// </summary>
    private static async Task<(bool isPlainText, bool isCp437, string? ttype, bool gmcpEnabled, bool clientRefusedEcho)> ProbeTtypeAsync(Stream stream, CancellationToken ct)
    {
        bool gmcpEnabled = false;
        bool clientRefusedEcho = false;
        try
        {
            using var ttypeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ttypeCts.CancelAfter(TimeSpan.FromMilliseconds(250));

            // IAC DO TTYPE — ask client to advertise its terminal type
            await stream.WriteAsync(new byte[] { 0xFF, 0xFD, 0x18 }, 0, 3, ct);
            // IAC SB TTYPE SEND IAC SE — request the actual type string
            await stream.WriteAsync(new byte[] { 0xFF, 0xFA, 0x18, 0x01, 0xFF, 0xF0 }, 0, 6, ct);
            await stream.FlushAsync(ct);

            var buf = new byte[1];
            var ttype = new System.Text.StringBuilder();
            bool gotTtype = false;

            // v1.0.6: the probe window closing throws OperationCanceledException out of
            // ReadAsync. That used to escape to the outer catch and skip the result block
            // below, so a terminal type that had already arrived was discarded:
            // CP437 terminals (SyncTerm, NetRunner) got UTF-8 box glyphs and screen
            // readers never got plain-text mode. (GMCP and DONT ECHO were unaffected;
            // they live outside the try and ride the fallback return.) The window
            // closing is the normal end of the probe; the two SB drain loops read on
            // the same token so a client that never sends IAC SE cannot park the probe.
            try
            {
            while (!ttypeCts.Token.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(buf, 0, 1, ttypeCts.Token);
                if (read == 0) break;

                if (buf[0] != 0xFF) continue; // skip non-IAC bytes during probe

                // IAC — read command
                if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break;
                byte cmd = buf[0];

                if (cmd == 0xFB || cmd == 0xFC || cmd == 0xFD || cmd == 0xFE) // WILL/WONT/DO/DONT
                {
                    if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break; // consume option
                    // v0.57.21: detect IAC DO GMCP (0xFD + 0xC9) as "client supports GMCP".
                    // IAC DONT GMCP (0xFE + 0xC9) explicitly leaves it disabled.
                    if (buf[0] == 0xC9 && cmd == 0xFD)
                        gmcpEnabled = true;
                    // v1.0.4 (issue #115): IAC DONT ECHO (0xFE + 0x01) is a client that keeps
                    // its own local echo; the login gate must not echo on top of it. Silence
                    // still means "echo" so a slow reply cannot turn the login blind again.
                    if (buf[0] == 0x01 && cmd == 0xFE)
                        clientRefusedEcho = true;
                }
                else if (cmd == 0xFA) // SB — subnegotiation (TTYPE IS "..." IAC SE)
                {
                    if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break;
                    if (buf[0] == 0x18) // TTYPE option
                    {
                        if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break;
                        // buf[0] should be 0x00 (IS) — consume and read the type string
                        while (!ttypeCts.Token.IsCancellationRequested)
                        {
                            if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break;
                            if (buf[0] == 0xFF) // IAC inside SB
                            {
                                if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break;
                                if (buf[0] == 0xF0) break; // SE — end of subneg
                            }
                            else
                            {
                                ttype.Append((char)buf[0]);
                            }
                        }
                        gotTtype = true;
                        // Don't break — keep draining so GMCP DO/DONT also has a chance to arrive.
                    }
                    else
                    {
                        // Different option in SB — drain until IAC SE
                        while (!ttypeCts.Token.IsCancellationRequested)
                        {
                            if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break;
                            if (buf[0] == 0xFF)
                            {
                                if (await stream.ReadAsync(buf, 0, 1, ttypeCts.Token) == 0) break;
                                if (buf[0] == 0xF0) break;
                            }
                        }
                    }
                }
            }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Probe window closed; evaluate whatever arrived before it did.
            }

            if (gotTtype && ttype.Length > 0)
            {
                var ttypeStr = ttype.ToString().ToUpperInvariant();
                Console.Error.WriteLine($"[MUD] TTYPE detected: {ttypeStr}");
                // VIP Mud identifies as "VIPMUD" or starts with "VIP"
                bool isPlain = ttypeStr.StartsWith("VIP") || ttypeStr == "DUMB" || ttypeStr == "UNKNOWN";
                // BBS terminals that expect CP437 encoding instead of UTF-8
                bool isCp437 = ttypeStr.Contains("SYNCTERM") || ttypeStr.Contains("NETRUNNER")
                    || ttypeStr.Contains("MTELNET") || ttypeStr.Contains("FTELNET")
                    || ttypeStr.Contains("CTERM") || ttypeStr.Contains("ANSI-BBS");
                return (isPlain, isCp437, ttypeStr, gmcpEnabled, clientRefusedEcho);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MUD] TTYPE probe error: {ex.Message}");
        }

        return (false, false, null, gmcpEnabled, clientRefusedEcho);
    }

    /// <summary>Read a single line from a network stream (up to \n, strips \r).
    /// Strips telnet IAC negotiation sequences sent by MUD clients:
    ///   0xFF (IAC) + cmd + [option]  — WILL/WONT/DO/DONT (0xFB-0xFE) + 1 option byte
    ///   0xFF (IAC) + 0xFA (SB) + data + 0xFF + 0xF0 (SE)  — subnegotiation block
    /// </summary>
    /// <param name="echo">If true, echo each typed character back to the stream (for MUD clients
    /// that disabled local echo after receiving IAC WILL ECHO).</param>
    /// <param name="maskChar">If set and echo is true, echo this character instead of the real one (for passwords).</param>
    /// <remarks>Used only before a session starts. Each byte restarts <see cref="LoginGate.IdleLimit"/>; when it
    /// runs out this throws OperationCanceledException.</remarks>
    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken loginToken,
        bool echo = false, char? maskChar = null)
    {
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(loginToken);
        var ct = idleCts.Token;
        var buffer = new byte[1];
        // v1.1.1: bytes are collected and decoded as UTF-8 at the end of the line. Each byte
        // used to be cast to a char, so a name like José was stored and echoed as mojibake
        // while output went out as UTF-8.
        var line = new List<byte>();

        while (!ct.IsCancellationRequested)
        {
            idleCts.CancelAfter(LoginGate.IdleLimit);
            int read = await stream.ReadAsync(buffer, 0, 1, ct);
            if (read == 0) return null; // Connection closed

            byte b = buffer[0];

            // Telnet IAC (0xFF) — consume the command and optional option byte
            if (b == 0xFF)
            {
                if (await stream.ReadAsync(buffer, 0, 1, ct) == 0) return null;
                byte cmd = buffer[0];
                if (cmd >= 0xFB && cmd <= 0xFE) // WILL / WONT / DO / DONT
                {
                    await stream.ReadAsync(buffer, 0, 1, ct); // consume option byte
                }
                else if (cmd == 0xFA) // SB — subnegotiation, read until IAC SE
                {
                    while (!ct.IsCancellationRequested)
                    {
                        if (await stream.ReadAsync(buffer, 0, 1, ct) == 0) return null;
                        if (buffer[0] == 0xFF) // nested IAC
                        {
                            if (await stream.ReadAsync(buffer, 0, 1, ct) == 0) return null;
                            if (buffer[0] == 0xF0) break; // SE — end of subnegotiation
                        }
                    }
                }
                continue; // skip the entire IAC sequence
            }

            char c = b < 0x80 ? (char)b : '\u0080'; // non-ASCII bytes are data, never control

            // Handle line endings: \r, \n, or \r\n
            // MUD clients (Mudlet, MUSHclient) typically send \r\n as a single packet.
            // After reading \r, we consume a trailing \n if immediately available so it
            // doesn't leak into the NEXT ReadLineAsync call as an empty-string return.
            if (c == '\n')
            {
                if (echo) await stream.WriteAsync(new byte[] { (byte)'\r', (byte)'\n' }, 0, 2, ct);
                return System.Text.Encoding.UTF8.GetString(line.ToArray());
            }
            if (c == '\r')
            {
                if (echo) await stream.WriteAsync(new byte[] { (byte)'\r', (byte)'\n' }, 0, 2, ct);
                // Drain trailing \n if it's already in the buffer (sent as \r\n packet).
                // v0.64.0: DataAvailable is NetworkStream-specific; pattern-match
                // so we work with both NetworkStream and PrependedStream wrapper.
                bool hasMore = stream switch
                {
                    System.Net.Sockets.NetworkStream ns => ns.DataAvailable,
                    PrependedStream ps => ps.HasReadableData,
                    _ => false,
                };
                if (hasMore)
                {
                    int peek = await stream.ReadAsync(buffer, 0, 1, ct);
                    // If it wasn't \n, we lost a byte — but \r without \n is extremely rare
                }
                return System.Text.Encoding.UTF8.GetString(line.ToArray());
            }

            // Handle backspace (BS 0x08 or DEL 0x7F)
            if (c == '\b' || c == 0x7F)
            {
                if (line.Count > 0)
                {
                    // drop one whole UTF-8 character: continuation bytes, then the lead byte
                    while (line.Count > 0 && (line[^1] & 0xC0) == 0x80) line.RemoveAt(line.Count - 1);
                    if (line.Count > 0) line.RemoveAt(line.Count - 1);
                    if (echo)
                        await stream.WriteAsync(new byte[] { (byte)'\b', (byte)' ', (byte)'\b' }, 0, 3, ct);
                }
                continue;
            }

            // Skip non-printable control characters
            if (c < ' ') continue;

            if (line.Count >= 1024) continue; // v1.1.1: clip a pasted flood; returning null here dropped the connection
            line.Add(b);

            // Echo the character (or mask for passwords)
            if (echo)
            {
                // mask once per character (lead byte or ASCII), never per continuation byte
                if (maskChar == null)
                    await stream.WriteAsync(new byte[] { b }, 0, 1, ct);
                else if ((b & 0xC0) != 0x80)
                    await stream.WriteAsync(new byte[] { (byte)maskChar.Value }, 0, 1, ct);
            }

            // v1.1.1: length is clipped at the append above instead of closing the connection // Safety limit
        }

        return null;
    }

    /// <summary>
    /// 1.3.11: why the password-free AUTH form is refused on a connection, or null when it is accepted. It is
    /// accepted only when the server was started with --allow-trusted-auth, the raw peer is loopback, and no
    /// PROXY header and no X-Client line came on the connection.
    /// </summary>
    internal static string? TrustedAuthRefusal(bool allowed, bool loopbackPeer, bool proxyHeaderSeen, bool clientTypeLineSeen)
    {
        if (!allowed) return "not enabled";
        if (!loopbackPeer) return "non-loopback peer";
        if (proxyHeaderSeen) return "PROXY header";
        if (clientTypeLineSeen) return "X-Client line";
        return null;
    }

    // v0.64.0 PROXY protocol v2 signature: the first 12 bytes of every
    // PROXY v2 header. Standard, public spec, used by HAProxy, sslh, nginx,
    // etc. https://www.haproxy.org/download/2.8/doc/proxy-protocol.txt
    private static readonly byte[] ProxyV2Signature = new byte[]
    {
        0x0D, 0x0A, 0x0D, 0x0A, 0x00, 0x0D, 0x0A, 0x51, 0x55, 0x49, 0x54, 0x0A
    };

    /// <summary>
    /// v0.64.0: Try to parse a PROXY protocol v2 header at the start of
    /// the connection. Reads up to 12 bytes; if they match the PROXY v2
    /// signature, consumes the rest of the header and returns the parsed
    /// source IP. If they don't match, those 12 bytes were real user data
    /// and are returned via `leftover` so the caller can prepend them back
    /// into the stream (via PrependedStream).
    ///
    /// Used by sslh in PROXY-protocol mode to forward the original client
    /// IP through to the game server when sslh would otherwise hide it
    /// (transparent mode caused routing problems; PROXY protocol is the
    /// in-band alternative).
    ///
    /// Returns (sourceIp, null) on successful PROXY parse, or
    /// (null, leftover) when bytes were read but not a PROXY header.
    /// Returns (null, null) on read error / EOF before 12 bytes.
    /// 1.3.11: signatureMatched is true whenever the 12 signature bytes were
    /// read, whatever follows them (a LOCAL command, another version or family,
    /// a truncated or slow header), so the caller knows a header came.
    /// </summary>
    private static async Task<(string? sourceIp, byte[]? leftover, bool signatureMatched)> TryReadProxyProtocolV2Async(
        Stream stream, CancellationToken ct)
    {
        var buf = new byte[12];
        int got = 0;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMilliseconds(200));
            while (got < 12)
            {
                int n = await stream.ReadAsync(buf, got, 12 - got, cts.Token);
                if (n <= 0)
                {
                    // EOF before 12 bytes -- whatever we did read isn't a PROXY
                    // header. Return as leftover so caller can use them.
                    return (null, got > 0 ? buf[..got] : null, false);
                }
                got += n;
            }
        }
        catch (OperationCanceledException)
        {
            // 200ms read timeout -- common for interactive clients that don't
            // send a PROXY header. Return what we got (possibly nothing) as
            // leftover; subsequent reads on the wrapped stream pick up where
            // we left off when the user finally types something.
            return (null, got > 0 ? buf[..got] : null, false);
        }
        catch
        {
            // Other I/O error -- propagate up by returning empty so caller
            // can handle the bad-connection case via the existing path.
            return (null, null, false);
        }

        // Check signature
        for (int i = 0; i < 12; i++)
        {
            if (buf[i] != ProxyV2Signature[i])
            {
                // Not a PROXY header. The 12 bytes are real client data.
                return (null, buf, false);
            }
        }

        // Signature matched. Read the next 4 bytes: ver+cmd, family+proto, length (2 bytes).
        var hdr = new byte[4];
        int hdrGot = 0;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMilliseconds(500));
            while (hdrGot < 4)
            {
                int n = await stream.ReadAsync(hdr, hdrGot, 4 - hdrGot, cts.Token);
                if (n <= 0) return (null, null, true); // truncated PROXY header
                hdrGot += n;
            }
        }
        catch
        {
            return (null, null, true);
        }

        byte verCmd = hdr[0];        // bits 7-4 = version (2), bits 3-0 = command (0=LOCAL, 1=PROXY)
        byte famProto = hdr[1];      // bits 7-4 = family (1=AF_INET, 2=AF_INET6), bits 3-0 = transport
        int payloadLen = (hdr[2] << 8) | hdr[3];

        // Read the payload (variable length per family).
        var payload = new byte[payloadLen];
        int payGot = 0;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMilliseconds(500));
            while (payGot < payloadLen)
            {
                int n = await stream.ReadAsync(payload, payGot, payloadLen - payGot, cts.Token);
                if (n <= 0) return (null, null, true); // truncated
                payGot += n;
            }
        }
        catch
        {
            return (null, null, true);
        }

        // PROXY command (verCmd lower nibble = 1). LOCAL command (0) means
        // "no real client" (health checks) -- treat as no source IP.
        if ((verCmd & 0x0F) != 0x01) return (null, null, true);
        // Version check (upper nibble must be 2).
        if ((verCmd & 0xF0) != 0x20) return (null, null, true);

        // Parse source IP from payload based on address family.
        try
        {
            if (famProto == 0x11 && payloadLen >= 12) // TCP over IPv4
            {
                var srcBytes = new byte[4];
                Array.Copy(payload, 0, srcBytes, 0, 4);
                return (new System.Net.IPAddress(srcBytes).ToString(), null, true);
            }
            if (famProto == 0x21 && payloadLen >= 36) // TCP over IPv6
            {
                var srcBytes = new byte[16];
                Array.Copy(payload, 0, srcBytes, 0, 16);
                return (new System.Net.IPAddress(srcBytes).ToString(), null, true);
            }
        }
        catch
        {
            // Bad address bytes -- treat as no source IP.
        }

        // Unsupported family (AF_UNIX, AF_UNSPEC) or malformed payload --
        // header was consumed, caller can continue but without a real IP.
        return (null, null, true);
    }

    /// <summary>
    /// 1.2.8: the AUTH:TOKEN1 branch. A malformed line counts as a failed login. A well formed one is
    /// throttled as a password is, then checked by <see cref="SqlSaveBackend.AuthenticateByToken"/>. A refusal
    /// writes ERR with the generic text (or the ban text) and logs the account and the reason; neither the
    /// line nor the token is ever logged or echoed. Returns the account key, connection type, client version
    /// and echo request, or null after the refusal was written.
    /// </summary>
    private async Task<(string username, string connectionType, string? clientVersion, bool wantsServerEcho)?> TokenLoginAsync(
        string authLine, Stream stream, SqlSaveBackend sqlBackend, string? effectiveIp, TcpClient client)
    {
        if (!LoginTokenProtocol.TryParseTokenLogin(authLine, out var selector, out var verifier, out var rawType, out var version))
        {
            RecordFailedLogin(effectiveIp);
            Console.Error.WriteLine(AuthFailedLogLine("?", SqlSaveBackend.LoginFailure.TokenMalformed));
            await WriteLineAsync(stream, LoginTokenProtocol.TokenRefusedLine(Loc.GetIn(GameConfig.Language, "auth.err_bad_login")));
            return null;
        }

        if (IsLoginThrottled(effectiveIp, out int throttleWait))
        {
            Console.Error.WriteLine($"[MUD] SECURITY: throttled AUTH attempt from {effectiveIp} ({throttleWait}s remaining)");
            await WriteLineAsync(stream, LoginTokenProtocol.ErrLine(Loc.GetIn(GameConfig.Language, "auth.err_throttled", throttleWait)));
            return null;
        }

        var (success, account, message, reason) = sqlBackend.AuthenticateByToken(selector, verifier, effectiveIp);
        if (!success)
        {
            RecordFailedLogin(effectiveIp);
            Console.Error.WriteLine(AuthFailedLogLine(account, reason));
            // 1.2.8 (C3c): a token that is no good carries the refused mark; a ban keeps the plain ERR
            await WriteLineAsync(stream, TokenIsNoGood(reason)
                ? LoginTokenProtocol.TokenRefusedLine(message)
                : LoginTokenProtocol.ErrLine(message));
            return null;
        }
        ClearFailedLogins(effectiveIp);

        string connectionType = ParseConnectionTypeParams(rawType, out bool wantsServerEcho);
        Console.Error.WriteLine($"[MUD] Connection from {client.Client.RemoteEndPoint}: user={account}, type={connectionType}, auth=token");
        return (account, connectionType, version, wantsServerEcho);
    }

    /// <summary>1.2.8: the token refusals after which the client should forget its token (not a ban or a database error).</summary>
    internal static bool TokenIsNoGood(SqlSaveBackend.LoginFailure reason) =>
        reason is SqlSaveBackend.LoginFailure.TokenMalformed or SqlSaveBackend.LoginFailure.TokenUnknown
            or SqlSaveBackend.LoginFailure.TokenMismatch or SqlSaveBackend.LoginFailure.TokenExpired
            or SqlSaveBackend.LoginFailure.TokenStale;

    /// <summary>Write a line to a stream with \r\n terminator.</summary>
    private static async Task WriteLineAsync(Stream stream, string message)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(message + "\r\n");
        await stream.WriteAsync(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// Broadcast a message to all active sessions.
    /// v0.57.14: optional channelKey enables per-channel mutes — if a recipient has
    /// the channel in their MutedChannels set, they don't receive this broadcast.
    /// channelKey = null means "always deliver" (system messages, server events).
    /// </summary>
    public void BroadcastToAll(string message, string? excludeUsername = null, string? channelKey = null, string? historyChannel = null)
    {
        foreach (var kvp in ActiveSessions)
        {
            if (excludeUsername != null && kvp.Key == excludeUsername.ToLowerInvariant())
                continue;

            // Don't send broadcasts to players still in login/character creation
            if (!kvp.Value.IsInGame)
                continue;

            // Don't send broadcasts to spectators (they see the target's output)
            if (kvp.Value.IsSpectating)
                continue;

            // Don't send broadcasts to group followers (they see the leader's output)
            if (kvp.Value.IsGroupFollower)
                continue;

            // v0.57.14: per-channel mute filter
            if (channelKey != null)
            {
                var recipientPlayer = kvp.Value.Context?.Engine?.CurrentPlayer;
                if (recipientPlayer?.MutedChannels?.Contains(channelKey) == true)
                    continue;
            }

            kvp.Value.EnqueueMessage(message);
            // v1.2.4: chat lines go to the recipient's /history as delivered.
            if (historyChannel != null)
                MudChatSystem.RecordDelivered(kvp.Value, historyChannel, message);
        }
    }

    /// <summary>
    /// Broadcast a message that is rendered per-recipient in each session's own language.
    /// `buildMessage` receives the recipient's language code and returns the rendered string
    /// (typically built with Loc.GetIn(lang, ...)). Same delivery filters as BroadcastToAll.
    /// Used for real-time announcements built outside any session context (e.g. world boss spawn
    /// fired from the world-sim tick) so each player sees the announcement in their language.
    /// </summary>
    /// v1.2.5: channelKey and historyChannel as in BroadcastToAll (per-channel mutes, /history).
    public void BroadcastLocalized(Func<string, string> buildMessage, string? excludeUsername = null, string? channelKey = null, string? historyChannel = null)
    {
        foreach (var kvp in ActiveSessions)
        {
            if (excludeUsername != null && kvp.Key == excludeUsername.ToLowerInvariant())
                continue;
            if (!kvp.Value.IsInGame) continue;
            if (kvp.Value.IsSpectating) continue;
            if (kvp.Value.IsGroupFollower) continue;

            if (channelKey != null
                && kvp.Value.Context?.Engine?.CurrentPlayer?.MutedChannels?.Contains(channelKey) == true)
                continue;

            string lang = kvp.Value.Context?.Language ?? "en";
            string rendered = buildMessage(lang);
            kvp.Value.EnqueueMessage(rendered);
            if (historyChannel != null)
                MudChatSystem.RecordDelivered(kvp.Value, historyChannel, rendered);
        }
    }

    /// <summary>v1.2.5: the language a session reads (its Context.Language), English when it has none.</summary>
    internal static string LangOf(PlayerSession? session) => session?.Context?.Language ?? "en";

    /// <summary>
    /// v1.2.5: the rows of a notice to one player: two columns in, after an optional bullet ("* "),
    /// word wrapped at 79 columns with later rows under the text. A notice that fits is one row, as it is.
    /// </summary>
    internal static List<string> NoticeRows(string text, string bullet = "")
    {
        string lead = "  " + bullet;
        if (!text.Contains('\n') && lead.Length + UsurperRemake.UI.UIHelper.VisibleLength(text) <= UsurperRemake.UI.UIHelper.WrapWidth)
            return new List<string> { lead + text };
        var rows = new List<string>();
        var lines = UsurperRemake.UI.UIHelper.WordWrap(text, UsurperRemake.UI.UIHelper.WrapWidth - lead.Length);
        for (int i = 0; i < lines.Count; i++)
            rows.Add((i == 0 ? lead : new string(' ', lead.Length)) + lines[i]);
        return rows;
    }

    /// <summary>
    /// v1.2.5: a notice for one session in that session's language (buildText gets its language code),
    /// enqueued one message per row (NoticeRows), each row in the ANSI colour `ansi` ("1;33").
    /// </summary>
    internal static void EnqueueNotice(PlayerSession session, string ansi, Func<string, string> buildText, string bullet = "")
    {
        foreach (var row in NoticeRows(buildText(LangOf(session)), bullet))
            session.EnqueueMessage($"\u001b[{ansi}m{row}\u001b[0m");
    }

    /// <summary>v1.2.5: the idle warning in a language, as rows of at most 79 columns.</summary>
    internal static List<string> IdleWarningRows(string lang, int minutesLeft) =>
        NoticeRows($"*** {Loc.GetIn(lang, minutesLeft == 1 ? "mud.idle_warning_one" : "mud.idle_warning_many", minutesLeft)} ***");

    /// <summary>1.3.9: the login box colours (his pick): the border and title bright purple, the menu
    /// bright green, and the whole Quit entry red.</summary>
    internal const string AuthBoxColor = "1;35";
    internal const string AuthMenuColor = "1;32";
    internal const string AuthQuitColor = "1;31";

    /// <summary>
    /// v1.2.5: the login box of the direct connection gate and the SSH relay: 79 columns wide (77 inside),
    /// a centred title, a blank row, one row per menu entry and a blank row. 1.3.9: every border segment
    /// and the title are drawn in AuthBoxColor, each with its own colour code so no row inherits the
    /// colour of the one before; an entry's hotkey and label are both drawn in the entry's colour.
    /// The caller resets the colour after.
    /// </summary>
    internal static List<string> AuthBoxRows(string title, IEnumerable<(string Color, string Hotkey, string Label)> entries)
    {
        const int inner = 77;
        title = UsurperRemake.UI.TextWidth.Truncate(title, inner);
        int tpad = inner - UsurperRemake.UI.TextWidth.Width(title);
        int tleft = tpad / 2;
        string box = $"\u001b[{AuthBoxColor}m";
        var rows = new List<string>
        {
            box + "\u2554" + new string('\u2550', inner) + "\u2557",
            box + "\u2551" + new string(' ', tleft) + title + new string(' ', tpad - tleft) + "\u2551",
            box + "\u2560" + new string('\u2550', inner) + "\u2563",
            box + "\u2551" + new string(' ', inner) + "\u2551",
        };
        foreach (var (color, hotkey, label) in entries)
        {
            string text = label;
            int room = inner - $"  [{hotkey}] ".Length;
            if (text.Length > room) text = text.Substring(0, room);
            int pad = room - text.Length;
            rows.Add($"{box}\u2551  \u001b[{color}m[{hotkey}] {text}{new string(' ', pad)}{box}\u2551");
        }
        rows.Add(box + "\u2551" + new string(' ', inner) + "\u2551");
        rows.Add(box + "\u255a" + new string('\u2550', inner) + "\u255d");
        return rows;
    }

    /// <summary>Send a message to a specific player by username.</summary>
    /// <summary>
    /// v1.0.6: the AUTH connection type may carry ";key=value" parameters after the
    /// type name, e.g. "SSH;echo=1" from a relay that has put its PTY in raw mode and
    /// wants the server to echo. Parameters ride inside the existing field so an older
    /// server just stores the odd type string and keeps working; only "echo" is known.
    /// </summary>
    internal static string ParseConnectionTypeParams(string? connectionType, out bool wantsServerEcho) =>
        ParseConnectionTypeParams(connectionType, out wantsServerEcho, out _);

    /// <summary>1.2.8: also ";token=1", a password or REGISTER login asking for a remember-me token.</summary>
    internal static string ParseConnectionTypeParams(string? connectionType, out bool wantsServerEcho, out bool wantsToken)
    {
        wantsServerEcho = false;
        wantsToken = false;
        if (string.IsNullOrEmpty(connectionType)) return "";
        int semi = connectionType.IndexOf(';');
        if (semi < 0) return connectionType.Trim();
        var parts = connectionType.Split(';');
        for (int i = 1; i < parts.Length; i++)
        {
            var kv = parts[i].Split('=', 2);
            if (kv.Length == 2 && kv[0].Trim().Equals("echo", StringComparison.OrdinalIgnoreCase) && kv[1].Trim() == "1")
                wantsServerEcho = true;
            if (kv.Length == 2 && kv[0].Trim().Equals(LoginTokenProtocol.RequestParam, StringComparison.OrdinalIgnoreCase) && kv[1].Trim() == "1")
                wantsToken = true;
        }
        return parts[0].Trim();
    }

    public bool SendToPlayer(string username, string message)
    {
        if (ActiveSessions.TryGetValue(username.ToLowerInvariant(), out var session))
        {
            session.EnqueueMessage(message);
            return true;
        }
        return false;
    }

    /// <summary>
    /// v1.2.5: send a message to a specific player by username, rendered in that session's language.
    /// `buildMessage` receives the language code, as in BroadcastLocalized. False when the player is not online.
    /// </summary>
    public bool SendToPlayerLocalized(string username, Func<string, string> buildMessage)
    {
        if (ActiveSessions.TryGetValue(username.ToLowerInvariant(), out var session))
        {
            session.EnqueueMessage(buildMessage(session.Context?.Language ?? "en"));
            return true;
        }
        return false;
    }

    /// <summary>Get all currently online player usernames.</summary>
    public IReadOnlyList<string> GetOnlinePlayerNames()
    {
        return ActiveSessions.Keys.ToList().AsReadOnly();
    }

    /// <summary>
    /// Periodically check for idle players and disconnect them.
    /// Players with no input for IdleTimeout are auto-saved and disconnected.
    /// </summary>
    /// <summary>
    /// v0.60.4: periodic snapshot writer for the BotDetectionSystem. Every 30s
    /// dumps the current ring buffer state to a single SQLite row that the admin
    /// dashboard polls. Cheap when no sessions are in the dictionary (early return).
    /// </summary>
    /// <summary>
    /// v0.60.8: pull setting changes the web admin UI queued and apply them
    /// to the live GameConfig statics. Polls every 1 second. Most ticks are
    /// no-ops (queue empty); when a change is queued it usually applies on
    /// the very next tick so the admin sees near-instant feedback.
    /// </summary>
    private async Task ServerSettingsApplyLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
                try { _sqlBackend.DrainServerConfigApplyQueue(); }
                catch (Exception ex)
                {
                    DebugLogger.Instance.LogWarning("SERVER_CONFIG",
                        $"settings apply loop tick failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) { /* shutdown — expected */ }
    }

    private async Task BotDetectionSnapshotLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                try { BotDetectionSystem.WriteSnapshotToDb(_sqlBackend); }
                catch (Exception ex)
                {
                    DebugLogger.Instance.LogWarning("BOT_SNAPSHOT",
                        $"snapshot loop tick failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) { /* shutdown — expected */ }
    }

    private async Task IdleWatchdogAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);

                var now = DateTime.UtcNow;
                foreach (var kvp in ActiveSessions)
                {
                    var session = kvp.Value;

                    // Spectators and group followers don't produce input — exempt from idle timeout
                    if (session.IsSpectating || session.IsGroupFollower)
                        continue;

                    var idleTime = now - session.LastActivityTime;

                    // Reset warning flag when player becomes active again
                    if (idleTime < IdleTimeout - IdleWarningBefore)
                    {
                        session.IdleWarningShown = false;
                        continue;
                    }

                    // Show warning before disconnect
                    if (idleTime >= IdleTimeout - IdleWarningBefore && !session.IdleWarningShown)
                    {
                        session.IdleWarningShown = true;
                        var minutesLeft = (int)Math.Ceiling((IdleTimeout - idleTime).TotalMinutes);
                        try
                        {
                            // v0.60.0, issue #90 (fastfinge): emit ASCII BEL before the
                            // warning text so the user gets an audible alert when the
                            // terminal window is minimized. Universal across every MUD
                            // client we ship to: xterm/WezTerm play the system beep,
                            // Mudlet/TinTin++ pass it through, VIP Mud and NVDA-paired
                            // screen-reader clients speak/chirp on BEL, web terminal
                            // (xterm.js) plays the bell sound when audible-bell is on,
                            // BBS terminals (SyncTERM/NetRunner) honor BEL natively.
                            // Two BELs because some terminals coalesce a single bell
                            // into one short tick that's easy to miss; two is reliably
                            // noticeable without being obnoxious.
                            session.Context?.Terminal?.WriteRawAnsi("\x07\x07");
                            session.Context?.Terminal?.WriteLine("");
                            session.Context?.Terminal?.SetColor("bright_yellow");
                            foreach (var row in IdleWarningRows(LangOf(session), minutesLeft))
                                session.Context?.Terminal?.WriteLine(row);
                            session.Context?.Terminal?.SetColor("white");

                            // Electron client: emit a structured sound event so the
                            // graphical client can play a dedicated chirp through its
                            // audio mixer regardless of terminal-bell handling. The
                            // sound asset isn't shipped yet (Phase 9.5 audio
                            // scaffolding) but emitting now is harmless: the JS side
                            // gracefully ignores unknown soundIds.
                            if (global::GameConfig.ElectronMode)
                            {
                                global::ElectronBridge.EmitSound("sfx.idle_warning", channel: "ui");
                            }
                        }
                        catch { }
                        Console.Error.WriteLine($"[MUD] [{session.Username}] Idle warning sent ({idleTime.TotalMinutes:F0} min idle)");
                    }

                    // Disconnect after full timeout
                    if (idleTime >= IdleTimeout)
                    {
                        Console.Error.WriteLine($"[MUD] [{session.Username}] Idle timeout ({idleTime.TotalMinutes:F0} min) — disconnecting");
                        int idleMinutes = (int)idleTime.TotalMinutes;
                        await session.DisconnectAsync(lang => Loc.GetIn(lang, "mud.disconnect_idle", idleMinutes));
                        session.LastActivityTime = DateTime.UtcNow; // v1.1.1: removal happens in the session's own finally; without this the next tick disconnected it again and stalled the watchdog
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Initiate a graceful server shutdown with a countdown.
    /// Broadcasts warnings at intervals, then cancels the server token.
    /// </summary>
    public Task InitiateShutdown(int seconds, string? reason = null) =>
        InitiateShutdownLocalized(seconds, reason == null ? null : _ => reason);

    /// <summary>
    /// v1.2.5: the countdown in each player's language. `reasonIn` builds the reason for a language
    /// (a reason an admin typed is shown as typed); null is "Server shutting down" in each language.
    /// </summary>
    internal async Task InitiateShutdownLocalized(int seconds, Func<string, string>? reasonIn)
    {
        if (ShutdownCountdownSeconds.HasValue)
            return; // Already shutting down

        ShutdownCountdownSeconds = seconds;
        Func<string, string> reasonFor = reasonIn ?? (lang => Loc.GetIn(lang, "mud.shutdown_default_reason"));

        // Broadcast warnings at decreasing intervals
        int remaining = seconds;
        int[] warnAt = { 300, 120, 60, 30, 10, 5, 3, 2, 1 };

        BroadcastLocalized(lang => $"\u001b[1;31m  *** {Loc.GetIn(lang, "mud.shutdown_in_reason", seconds, reasonFor(lang))} ***\u001b[0m");

        while (remaining > 0 && !(_cts?.IsCancellationRequested ?? true))
        {
            await Task.Delay(1000);
            remaining--;
            ShutdownCountdownSeconds = remaining;

            if (Array.IndexOf(warnAt, remaining) >= 0)
            {
                int left = remaining;
                BroadcastLocalized(lang => $"\u001b[1;33m  *** {Loc.GetIn(lang, "mud.shutdown_in", left)} ***\u001b[0m");
            }
        }

        if (!(_cts?.IsCancellationRequested ?? true))
        {
            BroadcastLocalized(lang => $"\u001b[1;31m  *** {Loc.GetIn(lang, "mud.shutdown_now")} ***\u001b[0m");
            await Task.Delay(500);
            _cts?.Cancel();
        }
    }

    /// <summary>
    /// Kick a specific player by username with a reason message.
    /// </summary>
    public Task<bool> KickPlayer(string username, string reason) => KickPlayerLocalized(username, _ => reason);

    /// <summary>v1.2.5: kick with the reason built in the player's language ("Kicked: reason").</summary>
    internal async Task<bool> KickPlayerLocalized(string username, Func<string, string> reasonIn)
    {
        if (ActiveSessions.TryGetValue(username.ToLowerInvariant(), out var session))
        {
            Console.Error.WriteLine($"[MUD] Kicking player '{username}': {reasonIn("en")}");
            await session.DisconnectAsync(lang => Loc.GetIn(lang, "mud.kicked", reasonIn(lang)));
            return true;
        }
        return false;
    }

    /// <summary>
    /// Polls admin_commands table every 3 seconds for commands from the web dashboard.
    /// </summary>
    private async Task AdminCommandPollerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
            catch (OperationCanceledException) { break; }

            if (_sqlBackend == null) continue;

            try
            {
                _sqlBackend.TouchMudHeartbeat();   // v1.1.13: the web delete waits for this poller only while it beats
                // v1.1.13: queued web-delete purges, once the world sim has loaded the roster they clear
                // v1.1.14: first, commands a stopped game server left 'executing' (a delete may queue its purge)
                if (_worldSimService?.InitializationComplete.Task.IsCompletedSuccessfully == true)
                {
                    await RecoverStuckAdminCommandsAsync(_sqlBackend, id => AdminCommandsRunningHere.ContainsKey(id), RunClaimedAdminCommand);
                    await DrainPendingPurgesAsync(_sqlBackend);
                }

                var commands = _sqlBackend.GetPendingAdminCommands();
                foreach (var cmd in commands)
                {
                    await ExecuteAdminCommand(cmd);
                }

                // Periodic cleanup
                PeriodicCleanup(_sqlBackend);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[MUD] Admin command poller error: {ex.Message}");
            }
        }
    }

    /// <summary>The admin poller's periodic cleanup. 1.2.8: expired remembered logins too.</summary>
    internal static void PeriodicCleanup(SqlSaveBackend db)
    {
        db.PruneSnoopBuffer();
        db.ExpireStaleAdminCommands();
        db.PruneExpiredLoginTokens();
    }

    /// <summary>
    /// v0.57.13: poll the Discord bridge inbound queue every 2 seconds. Any messages the Node
    /// bot has written from the #in-game-gossip channel get re-broadcast through the same
    /// global gossip channel everyone else sees. Authors arrive tagged like "Rage (Discord)".
    /// </summary>
    private async Task DiscordBridgePollerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // v0.57.13: 2s → 250ms for near-real-time gossip bridge
                await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
            }
            catch (OperationCanceledException) { break; }

            try
            {
                var messages = UsurperRemake.Systems.DiscordBridge.DrainInbound();
                foreach (var msg in messages)
                {
                    // Match the format used by HandleGossip so Discord-originated lines look
                    // identical to in-game /gos in everyone's scroll (author already has the
                    // "(Discord)" suffix applied by the Node bot).
                    // v0.60.0: pass channelKey: "gossip" so per-channel mutes apply
                    // to Discord-originated gossips too. Pre-fix the Discord inbound
                    // path bypassed the mute filter entirely, players who had typed
                    // `/gos` to mute the gossip channel still saw Discord posts.
                    // Also fan out via GMCP so chat-capture clients (Mudlet/MUSHclient
                    // split panes) see Discord posts on the same Comm.Channel.Text
                    // stream as in-game gossip, with the same mute-respecting logic.
                    var author = msg.Author;
                    var text = msg.Message;
                    RoomRegistry.Instance?.BroadcastGlobalLocalized(
                        lang => $"\u001b[92m  {Loc.GetIn(lang, "chat.gossip_line", author, text)}\u001b[0m",
                        excludeUsername: null,
                        channelKey: "gossip");
                    UsurperRemake.Server.MudChatSystem.FanoutChannelText("gossip", msg.Author, msg.Message);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[MUD] Discord bridge poller error: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// v1.1.13: the web delete, in the admin consoles' order: the character's Name2 is read from the row,
    /// the row deleted (archived for /restore), and the world purge run only once the delete succeeded.
    /// </summary>
    internal static async Task<(bool Deleted, string Result)> DeletePlayerAsync(SqlSaveBackend db, string username)
    {
        string? name2 = db.GetStoredName2(username);
        string? displayName = db.GetStoredDisplayName(username);
        string? characterId = db.GetStoredCharacterId(username);   // v1.1.13: read before the save is emptied
        if (!db.DeleteGameData(username))
            return (false, $"Deleting '{username}' failed; nothing was changed");
        await PermadeathHelper.PurgeDeletedCharacterAsync(db, username, name2 ?? displayName ?? username,
            shownName: displayName, characterId: characterId);
        return (true, $"Deleted {username}");
    }

    /// <summary>
    /// v1.1.13: run the world purges a web delete queued while the MUD was down (its rows are already
    /// gone). Called once the world is loaded, so the live roster the purge clears is the stored one.
    /// </summary>
    internal static async Task<int> DrainPendingPurgesAsync(SqlSaveBackend db)
    {
        int ran = 0;
        foreach (var p in db.GetPendingPurges())
        {
            try
            {
                string name = !string.IsNullOrWhiteSpace(p.Name2) ? p.Name2! : (!string.IsNullOrWhiteSpace(p.DisplayName) ? p.DisplayName! : p.Username);
                // v1.1.13: every name, the ID, the delete time and the untimed finding the web delete recorded
                await PermadeathHelper.PurgeDeletedCharacterAsync(db, p.Username, name, deferred: true,
                    shownName: p.DisplayName, characterId: p.PlayerId, deletedAt: p.DeletedAt, untimedAtDelete: p.Untimed);
                ran++;
            }
            catch (Exception ex) { Console.Error.WriteLine($"[MUD] Queued purge for '{p.Username}' failed: {ex.Message}"); }
            db.RemovePendingPurge(p.Id);
        }
        return ran;
    }

    /// <summary>
    /// Execute a single admin command from the web dashboard.
    /// </summary>
    private async Task ExecuteAdminCommand(AdminCommand cmd)
    {
        if (_sqlBackend == null) return;
        // v1.1.13: claimed first; a command the web server withdrew (or another poll claimed) is not run
        if (!_sqlBackend.TryClaimAdminCommand(cmd.Id)) return;
        AdminCommandsRunningHere[cmd.Id] = 0;   // v1.1.14: never taken for a stuck one while it runs
        try { await RunClaimedAdminCommand(cmd); }
        finally { AdminCommandsRunningHere.TryRemove(cmd.Id, out _); }
    }

    // v1.1.14: the admin commands this process claimed and is running (static: one game server per process)
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> AdminCommandsRunningHere = new();

    /// <summary>v1.1.14: an admin command 'executing' longer than this, and not running here, was left by a stopped game server.</summary>
    internal const int StuckAdminCommandSeconds = 60;

    /// <summary>
    /// v1.1.14: recover the admin commands a game server claimed and then stopped (a crash or a restart) before
    /// it marked them, so the web server and the admin page see a final status. Each is taken over first
    /// (TryClaimStuckAdminCommand), so it is recovered once. A delete_player whose account still holds its save
    /// did not empty it and is run now by rerunDelete, which marks it; one whose delete landed (the save emptied,
    /// its archive row at or after the command) is marked executed and its world purge queued in pending_purges,
    /// with the archived Name2, ID and delete time, for the drain that follows (a deferred purge leaves a
    /// character made again since alone); one with neither has its purge queued from the command's own record of
    /// the character (v1.1.14: the args the web delete writes) and is marked executed, or, with no such record,
    /// is marked failed with StuckDeleteUnrecoverable, which the admin page shows. Any other command is marked failed, not run again
    /// (a kick, a broadcast or a shutdown is not safe to repeat late). Returns the commands recovered.
    /// </summary>
    internal static async Task<int> RecoverStuckAdminCommandsAsync(SqlSaveBackend db, Func<int, bool> runningHere,
        Func<AdminCommand, Task> rerunDelete, int olderThanSeconds = StuckAdminCommandSeconds)
    {
        int recovered = 0;
        foreach (var cmd in db.GetStuckAdminCommands(olderThanSeconds))
        {
            if (runningHere(cmd.Id) || !db.TryClaimStuckAdminCommand(cmd.Id, olderThanSeconds)) continue;
            recovered++;
            try
            {
                string? user = cmd.TargetUsername;
                if (cmd.Command != "delete_player" || string.IsNullOrWhiteSpace(user))
                {
                    db.MarkAdminCommandFailed(cmd.Id, "Interrupted by a game server restart; not run again");
                    continue;
                }
                // the save first: DeleteGameData archives, then empties the save, in two statements, so a stop
                // between them leaves an archive row beside a save the delete never emptied
                var archived = db.GetArchivedDeleteForCommand(user!, cmd.Id);
                if (db.HasCharacterSave(user!))
                    await rerunDelete(cmd);
                else if (archived is { } a)
                {
                    db.QueuePendingPurge(user!, a.Name2, a.DisplayName, a.DeletedAt, a.PlayerId, "mud-recovery");
                    db.MarkAdminCommandExecuted(cmd.Id, $"Deleted {user} (world purge queued again after a game server restart)");
                }
                // v1.1.14: no archive (expired after 7 days, or never written): the command's own record of the
                // character, written by the web delete when it queued the command, names the purge instead
                else if (DeletePurgeArgs(cmd.Args) is { } p && !string.IsNullOrWhiteSpace(cmd.CreatedAt))
                {
                    db.QueuePendingPurge(user!, p.Name2, p.DisplayName, cmd.CreatedAt!, p.PlayerId, "mud-recovery");
                    db.MarkAdminCommandExecuted(cmd.Id, $"Deleted {user} (world purge queued after a game server restart, from the delete request's record)");
                }
                else
                    db.MarkAdminCommandFailed(cmd.Id, StuckDeleteUnrecoverable);
                Console.Error.WriteLine($"[MUD] Recovered admin command {cmd.Id} ({cmd.Command} {user}) left executing by a stopped game server");
            }
            catch (Exception ex)
            {
                db.MarkAdminCommandFailed(cmd.Id, $"Recovery after a game server restart failed: {ex.Message}");
            }
        }
        return recovered;
    }

    /// <summary>v1.1.14: the admin page's result for a stuck delete whose world purge cannot be queued.</summary>
    internal const string StuckDeleteUnrecoverable =
        "Interrupted by a game server restart after the character's save was emptied. No delete archive (kept 7 days) " +
        "and no record of the character's name were found, so the world purge (NPC grudges, marriages, the throne) " +
        "was not queued. Delete the account again from this panel to run the purge by its display name.";

    /// <summary>
    /// v1.1.14: the character a delete_player command names in its args (the web delete writes name2, display_name
    /// and player_id when it queues the command). Null without a Name2: then the save held no character when the
    /// delete was asked for, and nothing names the purge.
    /// </summary>
    internal static (string Name2, string? DisplayName, string? PlayerId)? DeletePurgeArgs(string? args)
    {
        if (string.IsNullOrWhiteSpace(args)) return null;
        try
        {
            using var doc = JsonDocument.Parse(args);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string? name2 = Text("name2");
            if (string.IsNullOrWhiteSpace(name2)) return null;
            return (name2!, Text("display_name"), Text("player_id"));
        }
        catch (JsonException) { return null; }
    }

    private async Task RunClaimedAdminCommand(AdminCommand cmd)
    {
        if (_sqlBackend == null) return;

        string? reason = null;
        string? message = null;
        try
        {
            // Parse args JSON if present
            if (!string.IsNullOrEmpty(cmd.Args))
            {
                using var doc = JsonDocument.Parse(cmd.Args);
                var root = doc.RootElement;
                if (root.TryGetProperty("reason", out var reasonEl))
                    reason = reasonEl.GetString();
                if (root.TryGetProperty("message", out var messageEl))
                    message = messageEl.GetString();
            }
        }
        catch { /* Args parsing is best-effort */ }

        var target = cmd.TargetUsername?.ToLowerInvariant();
        ActiveSessions.TryGetValue(target ?? "", out var session);

        try
        {
            switch (cmd.Command)
            {
                case "kick":
                    if (target == null)
                    {
                        _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target specified");
                        return;
                    }
                    if (await KickPlayerLocalized(target, reason != null ? _ => reason : lang => Loc.GetIn(lang, "mud.kick_by_admin")))
                        _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Kicked {target}");
                    else
                        _sqlBackend.MarkAdminCommandFailed(cmd.Id, $"Player '{target}' is not online");
                    break;

                case "freeze":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    await _sqlBackend.SetFrozen(target, true, "admin-web");
                    if (session != null)
                    {
                        session.IsFrozen = true;
                        EnqueueNotice(session, "1;36", lang => $"*** {Loc.GetIn(lang, "mud.gods_frozen")} ***");
                    }
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Frozen {target}" + (session != null ? " (live)" : " (DB only, offline)"));
                    break;

                case "thaw":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    await _sqlBackend.SetFrozen(target, false);
                    if (session != null)
                    {
                        session.IsFrozen = false;
                        EnqueueNotice(session, "1;32", lang => $"*** {Loc.GetIn(lang, "mud.gods_thawed")} ***");
                    }
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Thawed {target}");
                    break;

                case "mute":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    await _sqlBackend.SetMuted(target, true, "admin-web");
                    if (session != null)
                    {
                        session.IsMuted = true;
                        EnqueueNotice(session, "1;33", lang => $"*** {Loc.GetIn(lang, "mud.gods_silenced")} ***");
                    }
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Muted {target}");
                    break;

                case "unmute":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    await _sqlBackend.SetMuted(target, false);
                    if (session != null)
                    {
                        session.IsMuted = false;
                        EnqueueNotice(session, "1;32", lang => $"*** {Loc.GetIn(lang, "mud.gods_voice_restored")} ***");
                    }
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Unmuted {target}");
                    break;

                case "slay":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    if (session != null)
                    {
                        EnqueueNotice(session, "1;31", lang => $"*** {Loc.GetIn(lang, "mud.gods_struck_down")} ***");
                        // The player will die on their next action when HP is checked
                        // We send a force-kill message — the session's game engine will handle death
                    }
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Slay command sent to {target}" + (session == null ? " (offline -- edit HP via player editor)" : ""));
                    break;

                case "message":
                    if (target == null || string.IsNullOrEmpty(message))
                    {
                        _sqlBackend.MarkAdminCommandFailed(cmd.Id, "Missing target or message");
                        return;
                    }
                    await _sqlBackend.SendMessageToKey("Admin", target, "system", message);
                    if (session != null)
                        session.EnqueueMessage($"\u001b[1;33m  {Loc.GetIn(LangOf(session), "mud.admin_message", message)}\u001b[0m");
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Message sent to {target}");
                    break;

                case "broadcast":
                    ActiveBroadcast = string.IsNullOrEmpty(message) ? null : message;
                    if (!string.IsNullOrEmpty(message))
                        BroadcastToAll($"\u001b[1;33m  *** {message} ***\u001b[0m");
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, string.IsNullOrEmpty(message) ? "Broadcast cleared" : $"Broadcast set: {message}");
                    break;

                case "shutdown":
                    int shutdownSeconds = 120; // Default 2 minutes
                    if (!string.IsNullOrEmpty(cmd.Args))
                    {
                        try
                        {
                            using var sdDoc = JsonDocument.Parse(cmd.Args);
                            if (sdDoc.RootElement.TryGetProperty("seconds", out var secEl))
                                shutdownSeconds = secEl.GetInt32();
                        }
                        catch { }
                    }
                    _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Shutdown initiated ({shutdownSeconds}s): {reason ?? "Server update"}");
                    _ = InitiateShutdownLocalized(shutdownSeconds, reason != null ? _ => reason : lang => Loc.GetIn(lang, "mud.shutdown_server_update"));
                    break;

                case "snoop_start":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    if (session?.Context?.Terminal != null)
                    {
                        var snoopTarget = target;
                        session.Context.Terminal.SetDbSnoopCallback(line =>
                            _sqlBackend.WriteSnoopLine(snoopTarget, line));
                        _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Snoop started on {target}");
                    }
                    else
                    {
                        _sqlBackend.MarkAdminCommandFailed(cmd.Id, $"Player '{target}' is not online or has no terminal");
                    }
                    break;

                case "guild_succession":
                    // v1.1.14: queued by the web unban: a guild left with no leader passes to the unbanned member
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    {
                        var guilds = UsurperRemake.Systems.GuildSystem.Instance ?? new UsurperRemake.Systems.GuildSystem(_sqlBackend.DatabasePath, register: false);
                        string? leader = guilds.FillLeaderlessGuildOf(target);
                        _sqlBackend.MarkAdminCommandExecuted(cmd.Id, leader != null ? $"Guild leadership passed to {leader}" : "No guild needed a leader");
                    }
                    break;

                case "delete_player":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    if (session != null)
                    {
                        // v1.1.13: as permadeath does, so the disconnect save cannot write the row back
                        SqlSaveBackend.MarkUsernameErased(target);
                        session.SuppressDisconnectSave = true;
                        session.SuppressDisconnectSaveKey = target;
                        await KickPlayerLocalized(target, lang => Loc.GetIn(lang, "mud.kick_account_deleted"));
                    }
                    var (deleted, deleteResult) = await DeletePlayerAsync(_sqlBackend, target);
                    if (deleted) _sqlBackend.MarkAdminCommandExecuted(cmd.Id, deleteResult);
                    else
                    {
                        if (session != null) SqlSaveBackend.ClearErasedMark(target);
                        _sqlBackend.MarkAdminCommandFailed(cmd.Id, deleteResult);
                    }
                    break;

                case "snoop_stop":
                    if (target == null) { _sqlBackend.MarkAdminCommandFailed(cmd.Id, "No target"); return; }
                    if (session?.Context?.Terminal != null)
                    {
                        session.Context.Terminal.SetDbSnoopCallback(null);
                        _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Snoop stopped on {target}");
                    }
                    else
                    {
                        _sqlBackend.MarkAdminCommandExecuted(cmd.Id, $"Snoop stop for {target} (already offline)");
                    }
                    break;

                default:
                    _sqlBackend.MarkAdminCommandFailed(cmd.Id, $"Unknown command: {cmd.Command}");
                    break;
            }

            // Log all admin commands to the wizard audit log
            _sqlBackend.LogWizardAction("admin-web", cmd.Command, target, cmd.Args);
        }
        catch (Exception ex)
        {
            _sqlBackend.MarkAdminCommandFailed(cmd.Id, $"Error: {ex.Message}");
            Console.Error.WriteLine($"[MUD] Admin command '{cmd.Command}' failed for '{target}': {ex.Message}");
        }
    }
}
