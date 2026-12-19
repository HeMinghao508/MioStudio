using System.Buffers;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;

namespace MioStudio.Media;

// FFmpeg writes a 4K BGRA frame in ~1,000 small AVIO blocks. An anonymous
// Windows pipe can force a context switch per block. Let the two processes
// run independently for up to 1 MiB, always less than one complete frame.
internal sealed class VideoPipe : IDisposable
{
    private readonly string _name = "MioStudio." + Guid.NewGuid().ToString("N");
    internal string Path => @"\\.\pipe\" + _name;
    internal NamedPipeServerStream Channel { get; }

    private VideoPipe(int capacity, bool write)
    {
        Channel = new NamedPipeServerStream(_name, write ? PipeDirection.Out : PipeDirection.In,
            1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous,
            write ? 0 : capacity, write ? capacity : 0);
    }

    internal static VideoPipe? TryCreate(int frameBytes, bool write)
    {
        if (!OperatingSystem.IsWindows() || frameBytes < 256 * 1024) return null;
        try { return new VideoPipe(Math.Min(1024 * 1024, frameBytes / 2), write); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint id);

    internal bool Connect(Process process, CancellationToken token)
    {
        // A bad input can terminate FFmpeg before it opens the output path.
        // Never block indefinitely on a missing peer. Only the exact process
        // we launched may send or receive any bytes, even under the same user.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var ready = Channel.WaitForConnectionAsync(deadline.Token);
            // Observe cancellation via ready itself so the OS has completed
            // the overlapped connect before the caller disposes its handle.
            Task[] connecting = [ready];
            while (Task.WaitAny(connecting, 100, CancellationToken.None) < 0)
                if (process.HasExited) deadline.Cancel();
            ready.GetAwaiter().GetResult();
            token.ThrowIfCancellationRequested();
            return GetNamedPipeClientProcessId(Channel.SafePipeHandle, out uint id) && id == process.Id;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        catch (IOException) { return false; }
    }

    // Synchronous Span operations on an overlapped handle can allocate a
    // frame-sized managed copy. Pin Skia's already-stable storage directly.
    // Every operation joins before returning ownership to the caller.
    internal int Read(SKBitmap frame)
    {
        using var pixels = new BitmapMemory(frame);
        var read = Channel.ReadAtLeastAsync(pixels.Memory, frame.ByteCount, false);
        return read.IsCompleted ? read.GetAwaiter().GetResult() : read.AsTask().GetAwaiter().GetResult();
    }

    internal void Write(SKBitmap frame)
    {
        using var pixels = new BitmapMemory(frame);
        var write = Channel.WriteAsync(pixels.Memory);
        if (write.IsCompleted) write.GetAwaiter().GetResult();
        else write.AsTask().GetAwaiter().GetResult();
    }

    private sealed unsafe class BitmapMemory(SKBitmap frame) : MemoryManager<byte>
    {
        public override Span<byte> GetSpan() => frame.GetPixelSpan();
        public override MemoryHandle Pin(int elementIndex = 0)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)elementIndex, (uint)frame.ByteCount);
            return new((byte*)frame.GetPixels() + elementIndex);
        }
        public override void Unpin() { }
        protected override void Dispose(bool disposing) => GC.KeepAlive(frame);
    }

    public void Dispose() => Channel.Dispose();
}
