using System.Diagnostics;
using LocalGaming.Core.Video;
using LocalGaming.Core.Video.H264;
using LocalGaming.Server.Hosting;
using Microsoft.Extensions.Options;

namespace LocalGaming.Server.Capture.Ffmpeg;

/// <summary>
/// Captures and encodes the desktop with an FFmpeg child process and reads H.264 from its stdout.
/// Temporary on purpose: it can be replaced by native capture + encoder behind the same interface.
/// </summary>
public sealed class FfmpegVideoSource(IOptions<FfmpegOptions> options, ILogger<FfmpegVideoSource> logger)
    : IEncodedVideoSource
{
    public VideoCodec Codec => VideoCodec.H264;

    public async Task RunAsync(Action<EncodedVideoFrame> onFrame, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var startInfo = new ProcessStartInfo(settings.ExecutablePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in FfmpegArguments.Build(settings))
        {
            startInfo.ArgumentList.Add(arg);
        }

        logger.LogInformation(
            "Starting capture: {Encoder}, {Fps} fps, {Bitrate} kbps, monitor {Monitor}",
            settings.Encoder, settings.Framerate, settings.BitrateKbps, settings.MonitorIndex);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start FFmpeg.");

        // If this server dies, Windows kills FFmpeg with it instead of leaving it capturing in the background.
        ChildProcessJob.Attach(process);

        // A game can keep every core busy: a frame delayed by the scheduler is a stutter on every screen.
        TryRaisePriority(process);

        // stderr must always be drained: a full pipe makes FFmpeg block and the stream freezes.
        var stderrTask = DrainStandardErrorAsync(process);

        try
        {
            await ReadFramesAsync(process.StandardOutput.BaseStream, onFrame, cancellationToken);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync(CancellationToken.None);
            await stderrTask;
            logger.LogInformation("Capture stopped (FFmpeg exit code {ExitCode})", process.ExitCode);
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException($"FFmpeg exited unexpectedly with code {process.ExitCode}.");
        }
    }

    private async Task ReadFramesAsync(
        Stream stdout, Action<EncodedVideoFrame> onFrame, CancellationToken cancellationToken)
    {
        var reader = new AnnexBAccessUnitReader();
        var clock = Stopwatch.StartNew();
        var buffer = new byte[256 * 1024];

        // FFmpeg writes each frame in one write (-avioflags direct). On a Windows pipe, bytes of a write
        // still in progress count as available, so "nothing available" right after a read means the
        // frame is complete and can go out now instead of waiting for the next frame's AUD.
        var pipe = (stdout as FileStream)?.SafeFileHandle;
        long reportedLateBytes = 0;
        long early = 0, byAud = 0, nextReport = 600;

        while (!cancellationToken.IsCancellationRequested)
        {
            int read;
            try
            {
                read = await stdout.ReadAsync(buffer, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (read == 0)
            {
                return;
            }

            foreach (var (data, isKeyFrame) in reader.Push(buffer.AsSpan(0, read)))
            {
                byAud++;
                onFrame(new EncodedVideoFrame(data, clock.Elapsed, isKeyFrame));
            }

            if (pipe is not null && PipeBytesAvailable(pipe) == 0 && reader.TryCompleteCurrent(out var frame))
            {
                early++;
                onFrame(new EncodedVideoFrame(frame.Data, clock.Elapsed, frame.IsKeyFrame));
            }

            if (early + byAud >= nextReport)
            {
                nextReport += 600;
                logger.LogDebug("Video frames: {Early} sent as soon as written, {ByAud} waited for the next frame", early, byAud);
            }

            if (reader.LateBytes != reportedLateBytes)
            {
                reportedLateBytes = reader.LateBytes;
                logger.LogWarning("A video frame was sent before FFmpeg finished writing it ({Bytes} bytes late so far)", reportedLateBytes);
            }
        }
    }

    private static uint PipeBytesAvailable(Microsoft.Win32.SafeHandles.SafeFileHandle pipe) =>
        NativeMethods.PeekNamedPipe(pipe, IntPtr.Zero, 0, IntPtr.Zero, out var available, IntPtr.Zero) ? available : uint.MaxValue;

    private async Task DrainStandardErrorAsync(Process process)
    {
        while (await process.StandardError.ReadLineAsync() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                logger.LogWarning("ffmpeg: {Line}", line);
            }
        }
    }

    private void TryRaisePriority(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.AboveNormal;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logger.LogDebug(ex, "Could not raise FFmpeg's priority");
        }
    }
}

internal static partial class NativeMethods
{
    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static partial bool PeekNamedPipe(
        Microsoft.Win32.SafeHandles.SafeFileHandle pipe, IntPtr buffer, uint bufferSize, IntPtr bytesRead, out uint totalBytesAvailable, IntPtr bytesLeftThisMessage);
}
