using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using UsurperRemake.BBS;
using UsurperRemake.Systems;

namespace UsurperRemake.Server;

/// <summary>
/// Represents a single player's game session inside the MUD server.
/// Creates a SessionContext with isolated per-player system instances,
/// sets it on the current async flow via AsyncLocal, then runs the
/// standard game loop (RunBBSDoorMode).
///
/// All SomeSystem.Instance calls within this async flow automatically
/// resolve to this session's instances via the SessionContext shim.
/// </summary>
public class PlayerSession : IDisposable
{
    public string Username { get; }
    public string ConnectionType { get; }

    /// <summary>
    /// The display name for the currently active character. Defaults to Username (account name).
    /// Updated when switching to alt characters so room presence, broadcasts, and "Also here"
    /// display the correct character name instead of the account name.
    /// </summary>
    public string ActiveCharacterName { get; set; }

    private readonly TcpClient _tcpClient;
    // v0.64.0 PROXY-protocol support: stream may be a NetworkStream OR a
    // PrependedStream wrapping one (when the connection started with bytes
    // that turned out NOT to be a PROXY header and needed to be re-injected
    // into the auth flow). Both expose the same Stream contract.
    private readonly Stream _stream;
    private readonly SqlSaveBackend _sqlBackend;
    private readonly MudServer _server;
    private readonly CancellationToken _serverCancellationToken;
    private CancellationTokenSource? _sessionCts;

    /// <summary>Incoming async messages (chat, room events, etc.) to display at next prompt.</summary>
    public ConcurrentQueue<string> IncomingMessages { get; } = new();

    /// <summary>The SessionContext for this player (set during RunAsync).</summary>
    public SessionContext? Context { get; private set; }

    /// <summary>Skip emergency save on disconnect (character was deleted by rebellion).</summary>
    public bool SuppressDisconnectSave { get; set; } = false;

    /// <summary>Last time the player sent any input. Used for idle timeout detection.</summary>
    public DateTime LastActivityTime { get; set; } = DateTime.UtcNow;

    /// <summary>True once we've shown the idle timeout warning for the current idle period.</summary>
    public bool IdleWarningShown { get; set; }

    /// <summary>True once the player has loaded/created a character and entered the game world.
    /// While false, broadcast messages (gossip, shouts, etc.) are suppressed.</summary>
    public bool IsInGame { get; set; }

    /// <summary>Whether this player has screen reader mode enabled. Set from player save data on load.</summary>
    public bool ScreenReaderMode { get; set; }


    /// <summary>True if this player has admin privileges. Computed from WizardLevel.</summary>
    public bool IsAdmin => WizardLevel >= WizardLevel.Archwizard;

    /// <summary>This player's wizard level (Mortal=0 through Implementor=6).</summary>
    public WizardLevel WizardLevel { get; set; } = WizardLevel.Mortal;

    /// <summary>When true, wizard takes no combat damage.</summary>
    public bool WizardGodMode { get; set; }

    /// <summary>When true, wizard is hidden from /who, room presence, and arrival/departure messages.</summary>
    public bool IsWizInvisible { get; set; }

    /// <summary>When true, player cannot execute any commands.</summary>
    public bool IsFrozen { get; set; }

    /// <summary>When true, player cannot use chat commands (/say, /shout, /tell, /emote).</summary>
    public bool IsMuted { get; set; }

    /// <summary>Wizards currently snooping this session's output.</summary>
    public List<PlayerSession> SnoopedBy { get; } = new();

    /// <summary>Sessions currently spectating this player's terminal output.</summary>
    public List<PlayerSession> Spectators { get; } = new();

    /// <summary>The session this player is currently spectating (null if not spectating).</summary>
    public PlayerSession? SpectatingSession { get; set; }

    /// <summary>True while this session is in spectator mode (no game loaded).</summary>
    public bool IsSpectating { get; set; }

    /// <summary>v1.1.1: the save key whose disconnect save is suppressed (the character that was
    /// deleted). The session is shared by a main and its alts; a bare flag suppressed the main's
    /// emergency save after an alt permadied.</summary>
    public string? SuppressDisconnectSaveKey { get; set; }

    /// <summary>v1.0.6: the relay put its terminal in raw mode and asked the server to echo (AUTH type ";echo=1").</summary>
    public bool WantsServerEcho { get; }

    /// <summary>Pending spectate request awaiting this player's /accept or /deny.</summary>
    public SpectateRequest? PendingSpectateRequest { get; set; }

    /// <summary>Pending group invite awaiting this player's /accept or /deny.</summary>
    public GroupInvite? PendingGroupInvite { get; set; }

    /// <summary>True while this session is in the GroupFollowerLoop (passively following the leader).</summary>
    public bool IsGroupFollower { get; set; }

    /// <summary>The session of the group leader this player is following (null if not following).</summary>
    public PlayerSession? GroupLeaderSession { get; set; }

    /// <summary>Commands injected by a wizard via /force. Processed before normal input.</summary>
    public ConcurrentQueue<string> ForcedCommands { get; } = new();

    /// <summary>
    /// Game version the client declared in the AUTH 5th field (v0.65.13+),
    /// or null for older clients / relays that don't send one. Used to
    /// pick the portrait render tier for the game's own [O] Online client.
    /// </summary>
    public string? ClientVersion { get; set; }

    public PlayerSession(
        string username,
        string connectionType,
        TcpClient tcpClient,
        Stream stream,
        SqlSaveBackend sqlBackend,
        MudServer server,
        CancellationToken cancellationToken,
        bool isPlainText = false,
        bool isCp437 = false,
        bool gmcpEnabled = false,
        string? forwardedIP = null,
        bool wantsServerEcho = false)
    {
        Username = username;
        WantsServerEcho = wantsServerEcho;
        ActiveCharacterName = username;
        ConnectionType = connectionType;
        _tcpClient = tcpClient;
        _stream = stream;
        _sqlBackend = sqlBackend;
        _server = server;
        _serverCancellationToken = cancellationToken;
        _isPlainText = isPlainText;
        _isCp437 = isCp437;
        _gmcpEnabled = gmcpEnabled;
        _forwardedIP = forwardedIP;
    }

    private readonly bool _isPlainText;
    private readonly bool _isCp437;
    private readonly bool _gmcpEnabled;
    private readonly string? _forwardedIP;

    // v1.2.4: completes when RunAsync's cleanup (emergency save, sleeper registration) is done,
    // so a reconnect can wait for it instead of a fixed delay.
    private readonly TaskCompletionSource _cleanupDone = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>v1.2.4: wait up to <paramref name="timeout"/> for this session's disconnect
    /// cleanup. Returns false on timeout.</summary>
    internal async Task<bool> WaitForCleanupAsync(TimeSpan timeout)
    {
        var done = _cleanupDone.Task;
        return await Task.WhenAny(done, Task.Delay(timeout)) == done;
    }

    /// <summary>v1.2.4: mark this session's disconnect cleanup as finished.</summary>
    internal void MarkCleanupComplete() => _cleanupDone.TrySetResult();

    /// <summary>v1.2.4: true when ActiveSessions holds a different (newer) session for this
    /// account, i.e. a reconnect replaced this one.</summary>
    internal bool IsSuperseded()
    {
        var sessions = _server?.ActiveSessions;
        if (sessions == null) return false;
        return sessions.TryGetValue(Username.ToLowerInvariant(), out var current)
            && current != null && !ReferenceEquals(current, this);
    }

    /// <summary>
    /// v1.2.4: the disconnect save and the dormitory sleeper registration. Both are skipped when
    /// a newer session for this account is active: its character is newer than this session's,
    /// and the player is online, not asleep. <paramref name="emergencySave"/> is null when there
    /// is nothing to save. v1.2.4: <paramref name="hadCharacter"/> is false when the session never
    /// loaded or created a character (a hang-up at login or during creation); there is no one to
    /// put to sleep, so neither runs.
    /// </summary>
    internal async Task PersistOnDisconnectAsync(Func<Task>? emergencySave, string dormKey, bool hadCharacter)
    {
        if (!hadCharacter)
        {
            Console.Error.WriteLine($"[MUD] [{Username}] Dormitory sleeper skipped (no character was loaded)");
            return;
        }
        try
        {
            if (emergencySave != null)
            {
                if (IsSuperseded())
                {
                    Console.Error.WriteLine($"[MUD] [{Username}] Emergency save skipped (a newer session is active)");
                }
                else
                {
                    Console.Error.WriteLine($"[MUD] [{Username}] Performing emergency save (key: {dormKey})...");
                    await emergencySave();
                    Console.Error.WriteLine($"[MUD] [{Username}] Emergency save completed");
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MUD] [{Username}] Emergency save failed: {ex.Message}");
        }
        // Register as dormitory sleeper if not already sleeping
        // This catches disconnects, crashes, and players who just close the terminal
        try
        {
            if (IsSuperseded())
            {
                Console.Error.WriteLine($"[MUD] [{Username}] Dormitory sleeper skipped (a newer session is active)");
                return;
            }
            var sleepInfo = await _sqlBackend.GetSleepingPlayerInfo(dormKey);
            if (sleepInfo == null)
            {
                // Player wasn't registered as sleeping: force dormitory
                await _sqlBackend.RegisterSleepingPlayer(dormKey, "dormitory", "[]", 0);
                Console.Error.WriteLine($"[MUD] [{Username}] Registered as dormitory sleeper (key: {dormKey}, unclean disconnect)");
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MUD] [{Username}] Failed to register dormitory sleep: {ex.Message}");
        }
    }

    /// <summary>
    /// RunAsync's disconnect persistence: build the emergency save for the loaded character (unless
    /// suppressed) and run PersistOnDisconnectAsync. v1.2.4: a seam so tests drive the
    /// "never had a character" guard; <paramref name="engine"/> is the session's engine.
    /// </summary>
    internal async Task FinishDisconnectPersistAsync(GameEngine? engine)
    {
        // Emergency save on disconnect: save to main player key so it persists
        // Skip if character was deleted (e.g., rebellion execution)
        Func<Task>? emergencySave = null;
        bool hadCharacter = false;
        var currentKey = (Context?.CharacterKey ?? Username).ToLowerInvariant();
        try
        {
            var player = engine?.CurrentPlayer;
            hadCharacter = player != null;
            bool suppress = SuppressDisconnectSave && (SuppressDisconnectSaveKey == null || SuppressDisconnectSaveKey == currentKey);
            if (player != null && !suppress)
            {
                var saveKey = currentKey;
                emergencySave = () => SaveSystem.Instance.SaveGame(saveKey, player);
            }
            else if (suppress)
            {
                Console.Error.WriteLine($"[MUD] [{Username}] Disconnect save suppressed (character deleted)");
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MUD] [{Username}] Emergency save failed: {ex.Message}");
        }
        // v1.2.4: save and sleeper registration, both skipped if a reconnect replaced us.
        await PersistOnDisconnectAsync(emergencySave, currentKey, hadCharacter);
    }

    /// <summary>
    /// Run the game loop for this player session. Blocks until the player
    /// disconnects, quits, or the server shuts down.
    /// </summary>
    public async Task RunAsync()
    {
        _sessionCts = CancellationTokenSource.CreateLinkedTokenSource(_serverCancellationToken);

        // Create the per-session context
        using var ctx = new SessionContext
        {
            InputStream = _stream,
            OutputStream = _stream,
            Username = Username,
            CharacterKey = Username,  // Default to account name; updated if playing alt character
            ConnectionType = ConnectionType,
            ClientVersion = ClientVersion,
            RemoteIP = _forwardedIP ?? (_tcpClient.Client.RemoteEndPoint as System.Net.IPEndPoint)?.Address.ToString() ?? "",
            CancellationToken = _sessionCts.Token
        };
        Context = ctx;

        // Set AsyncLocal so all Instance properties resolve to this session
        SessionContext.Current = ctx;

        // Load account-level preferences from DB and apply via AsyncLocal (per-session).
        // This avoids the global fallback which bleeds between concurrent sessions.
        try
        {
            var (sr, lang) = _sqlBackend.GetAccountPreferences(Username);
            if (sr) GameConfig.ScreenReaderMode = true;
            if (!string.IsNullOrEmpty(lang) && lang != "en") GameConfig.Language = lang;
        }
        catch { }

        try
        {
            // Create per-session terminal backed by the TCP stream
            ctx.Terminal = new TerminalEmulator(_stream, _stream);

            // Screen-reader / plain text mode (e.g. VIP Mud) — strips ANSI art
            if (_isPlainText)
                ctx.Terminal.IsPlainText = true;

            // CP437 encoding for BBS terminals (SyncTerm, NetRunner, etc.)
            if (_isCp437)
                ctx.Terminal.UseCp437 = true;

            // v0.57.21: GMCP out-of-band protocol negotiated at connection time.
            // GmcpBridge.Emit consults SessionContext.Current.GmcpEnabled before sending
            // any IAC SB GMCP frames so non-GMCP clients (web terminal, SSH, BBS) never
            // see the framing bytes.
            ctx.GmcpEnabled = _gmcpEnabled;

            // ServerEchoes: the server owns the input line (echoes keystrokes, and can
            // erase-and-redraw the line when a message lands mid-typing) for:
            //  - direct raw-TCP MUD clients (Mudlet etc.), which answered IAC WILL ECHO;
            //  - the web terminal (v1.0.6): xterm.js streams keystrokes and never echoes
            //    locally, so web players were typing blind in game until now;
            //  - the SSH relay when it has put its PTY in raw mode (v1.0.6, ";echo=1").
            // Desktop/Steam, BBS door, and Electron clients keep their own line editor
            // and local echo; the server must not echo for them or text doubles.
            ctx.Terminal.ServerEchoes = ConnectionType == "MUD" || ConnectionType == "Web" || WantsServerEcho;

            // Enable real-time message delivery: terminal polls this during GetInput()
            ctx.Terminal.MessageSource = () =>
                IncomingMessages.TryDequeue(out var msg) ? msg : null;

            // Initialize all per-session story/mechanics systems
            ctx.InitializeSystems();

            // Configure DoorMode flags for this session's online behavior
            // The game checks DoorMode.IsOnlineMode in many places
            DoorMode.SetOnlineUsername(Username);

            // Initialize the shared save backend (already done at server level,
            // but ensure the save system knows about it for this session)
            SaveSystem.InitializeWithBackend(_sqlBackend);

            // Initialize OnlineStateManager for this session
            OnlineStateManager.Initialize(_sqlBackend, Username);

            // Load wizard level from database
            ctx.WizardLevel = await _sqlBackend.GetWizardLevel(Username);
            this.WizardLevel = ctx.WizardLevel;

            // Auto-promote Rage to Implementor on every login
            if (Username.Equals(WizardConstants.IMPLEMENTOR_USERNAME, StringComparison.OrdinalIgnoreCase))
            {
                if (ctx.WizardLevel < WizardLevel.Implementor)
                {
                    await _sqlBackend.SetWizardLevel(Username, WizardLevel.Implementor);
                    ctx.WizardLevel = WizardLevel.Implementor;
                    this.WizardLevel = WizardLevel.Implementor;
                    Console.Error.WriteLine($"[MUD] [{Username}] Auto-promoted to Implementor");
                }
            }

            // Load freeze/mute flags
            (this.IsFrozen, this.IsMuted) = await _sqlBackend.GetWizardFlags(Username);

            if (ctx.WizardLevel > WizardLevel.Mortal)
                Console.Error.WriteLine($"[MUD] [{Username}] Wizard level: {WizardConstants.GetTitle(ctx.WizardLevel)}");

            // Initialize chat system
            OnlineChatSystem.Initialize(OnlineStateManager.Instance!);

            // Defer online presence tracking and login broadcast to after character load
            // (GameEngine.LoadSaveByFileName handles this so players don't appear online at the menu)
            OnlineStateManager.Instance!.DeferredConnectionType = ConnectionType;

            // Create a per-session GameEngine that uses the session's terminal
            var engine = new GameEngine();
            ctx.Engine = engine;

            // Create per-session LocationManager
            var locManager = new LocationManager(ctx.Terminal);
            ctx.LocationManager = locManager;

            Console.Error.WriteLine($"[MUD] [{Username}] Session systems initialized, entering game loop");

            // Run the standard BBS door mode game loop
            // This is the same path SSH players use today, but now backed by
            // the TCP stream instead of Console stdin/stdout
            await GameEngine.RunConsoleAsync();
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine($"[MUD] [{Username}] Session cancelled");
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"[MUD] [{Username}] Connection lost: {ex.Message}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MUD] [{Username}] Session error: {ex}");
        }
        finally
        {
            // v1.2.4: emergency save and sleeper registration (see FinishDisconnectPersistAsync).
            await FinishDisconnectPersistAsync(ctx.Engine);

            // Notify WizNet of logout
            try
            {
                if (WizardLevel >= WizardLevel.Builder)
                    WizNet.SystemNotify($"{WizardConstants.GetTitle(WizardLevel)} {Username} has disconnected.");
            }
            catch { }

            // Clean up snoop references — remove spectator streams too
            try
            {
                foreach (var snooper in SnoopedBy.ToArray())
                {
                    snooper.EnqueueMessage($"\u001b[90m  [Snoop] {Username} has disconnected.\u001b[0m");
                    // Remove snooper's terminal from our spectator list
                    if (snooper.Context?.Terminal != null)
                        Context?.Terminal?.RemoveSpectatorStream(snooper.Context.Terminal);
                }
                SnoopedBy.Clear();

                // v1.1.1: and drop this session from anyone it was snooping; the target kept a
                // closed stream in its spectator list for the rest of its session.
                var myTerminal = Context?.Terminal;
                foreach (var other in MudServer.Instance?.ActiveSessions.Values.ToArray() ?? Array.Empty<PlayerSession>())
                {
                    if (other == this) continue;
                    if (other.SnoopedBy.Remove(this) && myTerminal != null)
                        other.Context?.Terminal?.RemoveSpectatorStream(myTerminal);
                }
            }
            catch { }

            // Clean up group references
            try
            {
                var group = GroupSystem.Instance?.GetGroupFor(Username);
                if (group != null)
                {
                    if (group.IsLeader(Username))
                        GroupSystem.Instance?.DisbandGroup(Username, "leader disconnected");
                    else
                        GroupSystem.Instance?.RemoveMember(Username, "disconnected");
                }
                IsGroupFollower = false;
                GroupLeaderSession = null;
                PendingGroupInvite = null;
            }
            catch { }

            // Clean up spectator references
            try { EndSpectatingOnDisconnect(ctx.Terminal); }
            catch { }

            // Global logout announcement (suppress for invisible wizards)
            try
            {
                if (!IsWizInvisible) AnnounceLeftRealm();
            }
            catch { }

            // Remove from room registry
            try
            {
                RoomRegistry.Instance?.PlayerDisconnected(this);
            }
            catch { }

            // Clean up online tracking (use session-local references, not static singleton)
            try
            {
                var sessionChat = ctx.OnlineChat;
                var sessionOsm = ctx.OnlineState;

                sessionChat?.Shutdown();

                if (sessionOsm != null)
                {
                    await sessionOsm.Shutdown();
                }
                else
                {
                    // Fallback: update playtime directly if OnlineStateManager was unavailable
                    try
                    {
                        await _sqlBackend.UpdatePlayerSession(Username, isLogin: false);
                    }
                    catch (Exception ptEx)
                    {
                        Console.Error.WriteLine($"[MUD] [{Username}] Fallback playtime update failed: {ptEx.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[MUD] [{Username}] Cleanup error: {ex.Message}");
            }

            // Clear the AsyncLocal so this context doesn't leak
            SessionContext.Current = null;
            Context = null;

            Console.Error.WriteLine($"[MUD] [{Username}] Session fully cleaned up");
            MarkCleanupComplete();
        }
    }

    /// <summary>
    /// v1.2.5 (moved out of the session's cleanup): tell anyone watching this session that it ended, and
    /// the player this session watched that it stopped, each in their own language.
    /// </summary>
    internal void EndSpectatingOnDisconnect(TerminalEmulator? ownTerminal)
    {
        // Notify anyone spectating us that we disconnected
        foreach (var spectator in Spectators.ToArray())
        {
            MudServer.EnqueueNotice(spectator, "1;33",
                lang => UsurperRemake.Systems.Loc.GetIn(lang, "engine.spectator_disconnected").Trim(), "* ");
            spectator.SpectatingSession = null;
            spectator.IsSpectating = false;
        }
        ownTerminal?.ClearSpectatorStreams();
        Spectators.Clear();

        // If we were spectating someone, remove ourselves
        if (SpectatingSession != null)
        {
            SpectatingSession.Spectators.Remove(this);
            SpectatingSession.Context?.Terminal?.RemoveSpectatorStream(this);
            MudServer.EnqueueNotice(SpectatingSession, "1;33",
                lang => UsurperRemake.Systems.Loc.GetIn(lang, "mud.stopped_watching", Username), "* ");
            SpectatingSession = null;
            IsSpectating = false;
        }
    }

    /// <summary>v1.2.5: "X has left the realm." to every other player, in each one's language.</summary>
    internal void AnnounceLeftRealm()
    {
        string leaving = Context?.Engine?.CurrentPlayer?.DisplayName ?? Username;
        _server.BroadcastLocalized(
            lang => $"\u001b[1;33m  {UsurperRemake.Systems.Loc.GetIn(lang, "mud.left_realm", leaving)}\u001b[0m",
            excludeUsername: Username);
    }

    /// <summary>Enqueue a message to be displayed at the player's next input prompt.</summary>
    public void EnqueueMessage(string message)
    {
        IncomingMessages.Enqueue(message);
    }

    /// <summary>Gracefully disconnect this session with a message.</summary>
    public Task DisconnectAsync(string reason) => DisconnectAsync(_ => reason);

    /// <summary>
    /// v1.2.5: disconnect with the reason built in this player's language (Context.Language). The callers
    /// run on server tasks (the idle watchdog, the admin poller), outside the session's own flow.
    /// </summary>
    public async Task DisconnectAsync(Func<string, string> reasonIn)
    {
        // A client that stopped reading blocks the write below for good; closing the connection ends it.
        _ = Task.Delay(4000).ContinueWith(_ => CloseConnection());
        try
        {
            if (_tcpClient.Connected && Context?.Terminal != null)
            {
                WriteDisconnectLines(Context.Terminal, Context.Language ?? "en", reasonIn);
                await Task.Delay(2000); // Give time for message to reach client
            }
        }
        catch { }

        _sessionCts?.Cancel();
        CloseConnection();
    }

    /// <summary>Close the TCP connection, so a session waiting for input or blocked on output ends and saves.</summary>
    internal void CloseConnection()
    {
        try { _stream.Close(); } catch { }
        try { _tcpClient.Close(); } catch { }
    }

    /// <summary>v1.2.5: the disconnect reason and the auto-save line, in `lang`.</summary>
    internal static void WriteDisconnectLines(TerminalEmulator terminal, string lang, Func<string, string> reasonIn)
    {
        terminal.WriteLine("");
        terminal.SetColor("bright_red");
        terminal.WriteLine($"  *** {reasonIn(lang)} ***");
        terminal.SetColor("yellow");
        terminal.WriteLine($"  {UsurperRemake.Systems.Loc.GetIn(lang, "mud.auto_saved")}");
        terminal.SetColor("white");
    }

    public void Dispose()
    {
        _sessionCts?.Dispose();
        try { _tcpClient.Close(); } catch { }
    }
}

/// <summary>
/// A pending spectate request from one player to another.
/// The requester waits on Response.Task; the target resolves it via /accept or /deny.
/// </summary>
public class SpectateRequest
{
    public PlayerSession Requester { get; init; } = null!;
    public TaskCompletionSource<bool> Response { get; } = new();
    public DateTime RequestedAt { get; } = DateTime.UtcNow;
    /// <summary>Auto-expire after 60 seconds.</summary>
    public bool IsExpired => (DateTime.UtcNow - RequestedAt).TotalSeconds > 60;
}
