using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;

namespace UsurperRemake.Server;

/// <summary>
/// Limits on connections that have not logged in yet. Each one holds a socket, so without a limit a
/// stranger with no account could use up the server's file handles, after which nobody can connect
/// and saves fail. Sessions in the game are never counted: a slot is given back when the session starts.
/// Static, like the failed login throttle in MudServer.
/// </summary>
internal static class LoginGate
{
    /// <summary>Waiting logins from all addresses. Well under the 4096 file handles in usurper-mud.service.</summary>
    internal const int DefaultMaxWaiting = 500;
    /// <summary>Waiting logins from one address. Generous, because a school or a mobile network can be one address.</summary>
    internal const int DefaultMaxWaitingPerAddress = 40;
    /// <summary>How long a login prompt waits for the next key.</summary>
    internal static readonly TimeSpan DefaultIdleLimit = TimeSpan.FromMinutes(10);
    /// <summary>How long a whole login may take, a registration with its email step included.</summary>
    internal static readonly TimeSpan DefaultLoginLimit = TimeSpan.FromMinutes(30);

    // Changed by tests only.
    internal static int MaxWaiting = DefaultMaxWaiting;
    internal static int MaxWaitingPerAddress = DefaultMaxWaitingPerAddress;
    internal static TimeSpan IdleLimit = DefaultIdleLimit;
    internal static TimeSpan LoginLimit = DefaultLoginLimit;

    private static readonly object _lock = new();
    private static readonly Dictionary<string, int> _byAddress = new();
    private static int _waiting;
    private static long _refused;
    private static DateTime _nextRefusalLog;

    internal static int Waiting { get { lock (_lock) return _waiting; } }
    internal static int WaitingFrom(string ip) { lock (_lock) return _byAddress.GetValueOrDefault(ip); }

    /// <summary>One waiting login. Dispose gives the slot back; a second Dispose does nothing.</summary>
    internal sealed class Slot : IDisposable
    {
        internal string? Address;
        internal bool Released;
        public void Dispose() => Release(this);
    }

    /// <summary>A slot for a connection just accepted, or null when all are taken. The address is counted by <see cref="TrySetAddress"/>.</summary>
    internal static Slot? TryEnter()
    {
        lock (_lock)
        {
            if (_waiting >= MaxWaiting) return null;
            _waiting++;
            return new Slot();
        }
    }

    /// <summary>
    /// Count the slot against its address; false when that address already has its share. A loopback or
    /// private address is a relay, the web container or a local network that stands for many players, never a
    /// stranger on the internet, so only the total limits it.
    /// </summary>
    internal static bool TrySetAddress(Slot slot, string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || IsLocal(ip)) return true;
        lock (_lock)
        {
            if (slot.Released || slot.Address != null) return true;
            int now = _byAddress.GetValueOrDefault(ip);
            if (now >= MaxWaitingPerAddress) return false;
            _byAddress[ip] = now + 1;
            slot.Address = ip;
            return true;
        }
    }

    private static bool IsLocal(string ip)
    {
        if (!IPAddress.TryParse(ip, out var addr)) return false;
        if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
        if (IPAddress.IsLoopback(addr)) return true;
        var b = addr.GetAddressBytes();
        if (b.Length == 16) return (b[0] & 0xFE) == 0xFC; // fc00::/7
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }

    private static void Release(Slot slot)
    {
        lock (_lock)
        {
            if (slot.Released) return;
            slot.Released = true;
            _waiting--;
            if (slot.Address == null) return;
            int left = _byAddress[slot.Address] - 1;
            if (left > 0) _byAddress[slot.Address] = left;
            else _byAddress.Remove(slot.Address);
        }
    }

    /// <summary>Log a refusal, at most one line every ten seconds, so a flood cannot fill the disk.</summary>
    internal static void LogRefusal(string? ip)
    {
        long refused;
        lock (_lock)
        {
            _refused++;
            if (DateTime.UtcNow < _nextRefusalLog) return;
            _nextRefusalLog = DateTime.UtcNow.AddSeconds(10);
            refused = _refused;
            _refused = 0;
        }
        Console.Error.WriteLine($"[MUD] SECURITY: too many waiting logins, refused {refused} (last from {ip ?? "unknown"}, {Waiting} waiting)");
    }
}
