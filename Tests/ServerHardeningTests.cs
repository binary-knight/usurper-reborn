using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using UsurperRemake.Server;
using UsurperRemake.Systems;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>
/// The limits on connections that have not logged in (LoginGate), the time limits at the login screen, and the
/// turns password hashing takes. Sessions in the game are never counted or cut off by any of them.
/// </summary>
[Collection("SharedGameSingletons")]
public class ServerHardeningTests : IDisposable
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"usurper-hardening-{Guid.NewGuid():N}.db");
    private SqlSaveBackend? _db;
    private SqlSaveBackend Db => _db ??= new SqlSaveBackend(_path);
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> _clients = new();
    private readonly CancellationTokenSource _server = new(TimeSpan.FromSeconds(60));

    public ServerHardeningTests() => _listener.Start();

    public void Dispose()
    {
        LoginGate.MaxWaiting = LoginGate.DefaultMaxWaiting;
        LoginGate.MaxWaitingPerAddress = LoginGate.DefaultMaxWaitingPerAddress;
        LoginGate.IdleLimit = LoginGate.DefaultIdleLimit;
        LoginGate.LoginLimit = LoginGate.DefaultLoginLimit;
        _server.Cancel();
        foreach (var c in _clients) c.Dispose();
        _listener.Stop();
        _server.Dispose();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    private static MudServer NewServer(string? peer)
    {
        var server = (MudServer)RuntimeHelpers.GetUninitializedObject(typeof(MudServer));
        typeof(MudServer).GetField("<ActiveSessions>k__BackingField", NP)!
            .SetValue(server, new ConcurrentDictionary<string, PlayerSession>());
        server.StopAfterLoginReply = true;
        server.PeerAddressForTests = peer;
        return server;
    }

    /// <summary>One connection handled as the server handles it; peer null is this host (a relay).</summary>
    private async Task<(NetworkStream Stream, Task Handler)> Connect(string? peer = null, string? send = null)
    {
        var tcp = new TcpClient();
        _clients.Add(tcp);
        var accept = _listener.AcceptTcpClientAsync();
        await tcp.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)_listener.LocalEndpoint).Port);
        var accepted = await accept;
        if (send != null) await tcp.GetStream().WriteAsync(Encoding.UTF8.GetBytes(send));
        var handler = (Task)typeof(MudServer).GetMethod("HandleConnectionAsync", NP)!
            .Invoke(NewServer(peer), new object[] { accepted, Db, _server.Token })!;
        return (tcp.GetStream(), handler);
    }

    private static async Task<string> ReadToEnd(NetworkStream s)
    {
        var all = new StringBuilder();
        var buffer = new byte[4096];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            int n;
            while ((n = await s.ReadAsync(buffer, cts.Token)) > 0) all.Append(Encoding.UTF8.GetString(buffer, 0, n));
        }
        catch (IOException) { }
        return all.ToString();
    }

    private static async Task Until(Func<bool> done, string what)
    {
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!done() && DateTime.UtcNow < end) await Task.Delay(20);
        done().Should().BeTrue(what);
    }

    private static string Busy => Loc.GetIn(GameConfig.Language, "auth.err_busy");

    [Fact]
    public async Task OneAddress_CannotTakeEverySlot_AndGivesThemBackWhenItLeaves()
    {
        LoginGate.MaxWaitingPerAddress = 2;
        const string ip = "198.51.100.201";
        var first = await Connect(ip);
        var second = await Connect(ip);
        LoginGate.WaitingFrom(ip).Should().Be(2);

        var third = await Connect(ip);
        (await ReadToEnd(third.Stream)).Should().Be($"ERR:{Busy}\r\n");
        var neighbour = await Connect("198.51.100.202");
        neighbour.Handler.IsCompleted.Should().BeFalse("another address still gets in");

        first.Stream.Close();
        await first.Handler.WaitAsync(TimeSpan.FromSeconds(15));
        LoginGate.WaitingFrom(ip).Should().Be(1);
        second.Handler.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task RelayedPlayers_AreCountedByTheirOwnAddress_NotTheRelays()
    {
        LoginGate.MaxWaitingPerAddress = 1;
        var open = new List<(NetworkStream Stream, Task Handler)>();
        for (int i = 1; i <= 4; i++) open.Add(await Connect(null, $"X-IP:198.51.100.{210 + i}\n"));
        for (int i = 1; i <= 4; i++)
        {
            int n = i;
            await Until(() => LoginGate.WaitingFrom($"198.51.100.{210 + n}") == 1, "each player has a slot");
        }
        LoginGate.WaitingFrom("127.0.0.1").Should().Be(0);
        open.Should().OnlyContain(c => !c.Handler.IsCompleted);

        var again = await Connect(null, "X-IP:198.51.100.211\n");
        (await ReadToEnd(again.Stream)).Should().Contain(Busy);
    }

    [Fact]
    public async Task AllSlotsTaken_RefusesTheNextConnection_AndOpensAgain()
    {
        LoginGate.MaxWaiting = LoginGate.Waiting + 1;
        var first = await Connect("198.51.100.221");
        var refused = await Connect("198.51.100.222");
        (await ReadToEnd(refused.Stream)).Should().Be($"ERR:{Busy}\r\n");
        first.Stream.Close();
        await first.Handler.WaitAsync(TimeSpan.FromSeconds(15));
        var next = await Connect("198.51.100.222");
        next.Handler.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task IdleLogin_IsClosedWithAMessage_AndItsSlotIsFree()
    {
        LoginGate.IdleLimit = TimeSpan.FromSeconds(2);
        const string ip = "198.51.100.231";
        var c = await Connect(ip);
        (await ReadToEnd(c.Stream)).Should().Contain(Loc.GetIn(GameConfig.Language, "auth.login_idle"));
        await c.Handler.WaitAsync(TimeSpan.FromSeconds(15));
        LoginGate.WaitingFrom(ip).Should().Be(0);
    }

    [Fact]
    public async Task ALoginThatKeepsTyping_IsClosedAtTheWholeLoginLimit()
    {
        LoginGate.IdleLimit = TimeSpan.FromSeconds(2);
        LoginGate.LoginLimit = TimeSpan.FromSeconds(6);
        var c = await Connect("198.51.100.246");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (!c.Handler.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(12))
            {
                await c.Stream.WriteAsync(new[] { (byte)'x' });
                await Task.Delay(500);
            }
        }
        catch (IOException) { /* the server closed the connection */ }
        (await Task.WhenAny(c.Handler, Task.Delay(TimeSpan.FromSeconds(1)))).Should().BeSameAs(c.Handler, "typing on does not keep a login open past its limit");
        clock.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(5), "it is the whole limit that ends it, not the idle one");
        LoginGate.WaitingFrom("198.51.100.246").Should().Be(0);
    }

    [Fact]
    public async Task SlowTypist_IsNotIdle_ButTheWholeLoginHasALimit()
    {
        LoginGate.IdleLimit = TimeSpan.FromSeconds(2);
        LoginGate.LoginLimit = TimeSpan.FromSeconds(6);
        var c = await Connect("198.51.100.241");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(4.5))
        {
            await c.Stream.WriteAsync(new[] { (byte)'x' });
            await Task.Delay(500);
        }
        c.Handler.IsCompleted.Should().BeFalse("a key every half second is not idle");
        await c.Handler.WaitAsync(TimeSpan.FromSeconds(15));
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(12));
    }

    [Fact]
    public async Task ClientThatStopsReading_StillEndsAtTheLimit()
    {
        LoginGate.LoginLimit = TimeSpan.FromSeconds(4);
        // the language key redraws the menu each time, until the unread output blocks the server's write
        var c = await Connect("198.51.100.242");
        var flood = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("G\n", 20000)));
        _ = c.Stream.WriteAsync(flood).AsTask().ContinueWith(t => _ = t.Exception);
        await c.Handler.WaitAsync(TimeSpan.FromSeconds(15));
        LoginGate.WaitingFrom("198.51.100.242").Should().Be(0);
    }

    [Fact]
    public async Task Hashing_LeavesOneCoreFree_AndAWaitingLoginGetsItsTurn()
    {
        (await Db.RegisterPlayer("turnwaiter", "long-enough-1")).success.Should().BeTrue();
        var turns = SqlSaveBackend.HashTurnsForTests;
        int taken = 0;
        while (turns.Wait(0)) taken++;
        Task<(bool success, string displayName, string message, bool screenReader, string language, SqlSaveBackend.LoginFailure reason)> login;
        try
        {
            taken.Should().Be(Math.Max(1, Environment.ProcessorCount - 1), "one core stays free for play");
            login = Db.AuthenticatePlayer("turnwaiter", "long-enough-1");
            await Task.Delay(300);
            login.IsCompleted.Should().BeFalse("no turn is free");
        }
        finally { if (taken > 0) turns.Release(taken); }
        (await login.WaitAsync(TimeSpan.FromSeconds(15))).success.Should().BeTrue();
        (await Db.AuthenticatePlayer("turnwaiter", "wrong-pass-1")).success.Should().BeFalse();
        turns.CurrentCount.Should().Be(taken, "every turn is given back");
    }

    [Theory]
    [InlineData("172.18.0.3", true)]     // the web container in Docker
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.7", true)]
    [InlineData("::1", true)]
    [InlineData("fd00::12", true)]
    [InlineData("172.32.0.3", false)]
    [InlineData("198.51.100.199", false)]
    [InlineData("2001:db8::1", false)]
    public void LocalAddresses_AreLimitedByTheTotalOnly(string ip, bool local)
    {
        LoginGate.MaxWaitingPerAddress = 1;
        using var first = LoginGate.TryEnter();
        using var second = LoginGate.TryEnter();
        LoginGate.TrySetAddress(first!, ip).Should().BeTrue();
        LoginGate.TrySetAddress(second!, ip).Should().Be(local);
    }
}
