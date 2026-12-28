using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using UsurperRemake.Server;
using Xunit;

namespace UsurperReborn.Tests;

/// <summary>1.3.23: when the server stops, a player whose connection takes no more text is still disconnected.</summary>
[Collection("SharedGameSingletons")]
public class StopWithAStalledClient1323Tests
{
    /// <summary>A connection whose other side stopped reading: a write waits until the stream is closed.</summary>
    private sealed class StalledStream : Stream
    {
        private readonly ManualResetEventSlim _closed = new();
        public bool WriteWasReached;
        public bool IsClosed => _closed.IsSet;
        public override void Write(byte[] buffer, int offset, int count) { WriteWasReached = true; _closed.Wait(); throw new IOException("closed"); }
        public override int Read(byte[] buffer, int offset, int count) { _closed.Wait(); return 0; }
        public override void Flush() { }
        protected override void Dispose(bool disposing) { _closed.Set(); base.Dispose(disposing); }
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    [Fact]
    public async Task AStalledClient_IsDisconnectedWithinTheServersLimit()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        var accept = listener.AcceptTcpClientAsync();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using var accepted = await accept;
        var stream = new StalledStream();
        try
        {
            var session = new PlayerSession("stalled", "Test", accepted, stream, null!, null!, CancellationToken.None);
            var context = (SessionContext)RuntimeHelpers.GetUninitializedObject(typeof(SessionContext));
            context.Terminal = new TerminalEmulator(stream, stream);
            typeof(PlayerSession).GetProperty(nameof(PlayerSession.Context), BindingFlags.Public | BindingFlags.Instance)!
                .SetValue(session, context);

            var clock = Stopwatch.StartNew();
            var disconnect = Task.Run(() => session.DisconnectAsync(_ => "stop"));
            var first = await Task.WhenAny(disconnect, Task.Delay(TimeSpan.FromSeconds(12)));

            stream.WriteWasReached.Should().BeTrue("the goodbye is written to the stalled connection");
            first.Should().BeSameAs(disconnect, "a connection that takes no text is closed and does not hold up the stop");
            stream.IsClosed.Should().BeTrue();
            clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        }
        finally
        {
            stream.Dispose();
            listener.Stop();
        }
    }
}
