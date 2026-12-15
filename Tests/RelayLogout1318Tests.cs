using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Win32.SafeHandles;
using UsurperRemake.Server;
using Xunit;

namespace UsurperReborn.Tests;

public class RelayLogout1318Tests
{
    [DllImport("libc")]
    private static extern int pipe([Out] int[] descriptors);

    // Exercise the actual synchronous Linux file descriptor path, with an
    // independently held writer in place of a person at the keyboard.
    [Fact]
    public async Task ServerLogout_StopsAnIdleReadWithoutAnotherKeystroke()
    {
        if (!TerminalRawMode.IsSupported) return;
        var pair = new int[2];
        pipe(pair).Should().Be(0);
        using var input = new FileStream(new SafeFileHandle((IntPtr)pair[0], true), FileAccess.Read, 1, false);
        using var keys = new FileStream(new SafeFileHandle((IntPtr)pair[1], true), FileAccess.Write, 1, false);
        using var session = new CancellationTokenSource();
        var buffer = new byte[32];
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Task.Run(() =>
        {
            TerminalRawMode.ReadInput(input, buffer, session.Token).Should().Be(1);
            buffer[0].Should().Be((byte)'Y');
            received.SetResult();
            return TerminalRawMode.ReadInput(input, buffer, session.Token);
        });

        try
        {
            keys.WriteByte((byte)'Y');
            await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(150);
            reader.IsCompleted.Should().BeFalse("the terminal is idle and still open");
            session.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            // Even a regression to an uninterruptible read must release the test reader.
            keys.Dispose();
            try { await reader; } catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public void RawInput_PreservesBufferedKeysAndReportsEofOnHangup()
    {
        if (!TerminalRawMode.IsSupported) return;
        var pair = new int[2];
        pipe(pair).Should().Be(0);
        using var input = new FileStream(new SafeFileHandle((IntPtr)pair[0], true), FileAccess.Read, 1, false);
        using (var keys = new FileStream(new SafeFileHandle((IntPtr)pair[1], true), FileAccess.Write, 1, false))
            keys.WriteByte((byte)'Q');
        var buffer = new byte[32];
        TerminalRawMode.ReadInput(input, buffer, CancellationToken.None).Should().Be(1);
        buffer[0].Should().Be((byte)'Q');
        TerminalRawMode.ReadInput(input, buffer, CancellationToken.None).Should().Be(0);
    }
}
