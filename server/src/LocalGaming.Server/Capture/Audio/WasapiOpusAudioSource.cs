using System.Diagnostics;
using System.Runtime.InteropServices;
using Concentus;
using Concentus.Enums;
using LocalGaming.Core.Audio;
using Microsoft.Extensions.Options;
using NAudio.Wave;

namespace LocalGaming.Server.Capture.Audio;

/// <summary>
/// Captures whatever Windows is playing on the default output device (WASAPI loopback)
/// and encodes it with Opus.
/// </summary>
/// <remarks>
/// Loopback delivers nothing while the system is silent. Timestamps follow the wall clock,
/// so after a silence the next block jumps forward instead of arriving "late".
/// </remarks>
public sealed class WasapiOpusAudioSource(IOptions<AudioCaptureOptions> options, ILogger<WasapiOpusAudioSource> logger)
    : IEncodedAudioSource
{
    private const int OpusSampleRate = 48_000;
    private const int OpusChannels = 2;
    private const int MaxOpusPacketBytes = 4000;

    // If the next block would start this far behind the wall clock, the system was silent: resync.
    private static readonly TimeSpan ResyncThreshold = TimeSpan.FromMilliseconds(60);

    public AudioCodec Codec => AudioCodec.Opus;

    public int SampleRate => OpusSampleRate;

    public int Channels => OpusChannels;

    public async Task RunAsync(Action<EncodedAudioFrame> onFrame, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var samplesPerFrame = OpusSampleRate * settings.FrameDurationMs / 1000;

        var encoder = OpusCodecFactory.CreateEncoder(
            OpusSampleRate, OpusChannels, OpusApplication.OPUS_APPLICATION_RESTRICTED_LOWDELAY);
        encoder.Bitrate = settings.BitrateKbps * 1000;

        // Loopback on the default output device; Windows converts to 48 kHz stereo float for us.
        await using var recorder = new WasapiRecorderBuilder()
            .WithLoopbackCapture()
            .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(OpusSampleRate, OpusChannels))
            .WithMmcssThreadPriority("Pro Audio") // the capture thread keeps its pace while a game runs
            .Build();

        var pending = new float[samplesPerFrame * OpusChannels * 16];
        var pendingCount = 0;
        var packet = new byte[MaxOpusPacketBytes];
        var clock = Stopwatch.StartNew();
        long nextTimestamp = 0;
        var cadence = new CaptureCadence(logger);

        logger.LogInformation(
            "Starting audio capture: loopback of '{Device}' ({Format}) → Opus {Bitrate} kbps, {Duration} ms packets",
            recorder.DeviceFriendlyName, recorder.WaveFormat, settings.BitrateKbps, settings.FrameDurationMs);

        try
        {
            await foreach (var buffer in recorder.CaptureAsync(cancellationToken))
            {
                var samples = MemoryMarshal.Cast<byte, float>(buffer.Data.Span);
                if (samples.IsEmpty)
                {
                    continue;
                }

                cadence.Observe(clock.Elapsed);

                // Samples that arrive now were played just now: if our counter fell behind the clock,
                // the system was silent (loopback sends nothing) in between.
                var nowSamples = (long)(clock.Elapsed.TotalSeconds * OpusSampleRate);
                var bufferedSamples = pendingCount / OpusChannels;
                if (nowSamples - (nextTimestamp + bufferedSamples) > ResyncThreshold.TotalSeconds * OpusSampleRate)
                {
                    nextTimestamp = nowSamples - samples.Length / OpusChannels;
                    pendingCount = 0;
                }

                if (pendingCount + samples.Length > pending.Length)
                {
                    Array.Resize(ref pending, (pendingCount + samples.Length) * 2);
                }

                samples.CopyTo(pending.AsSpan(pendingCount));
                pendingCount += samples.Length;

                // Encode every complete Opus frame; keep the remainder for the next buffer.
                var frameLength = samplesPerFrame * OpusChannels;
                var offset = 0;
                while (pendingCount - offset >= frameLength)
                {
                    var bytes = encoder.Encode(pending.AsSpan(offset, frameLength), samplesPerFrame, packet, packet.Length);
                    onFrame(new EncodedAudioFrame(packet.AsSpan(0, bytes).ToArray(), nextTimestamp, samplesPerFrame));
                    nextTimestamp += samplesPerFrame;
                    offset += frameLength;
                }

                pending.AsSpan(offset, pendingCount - offset).CopyTo(pending);
                pendingCount -= offset;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }

        logger.LogInformation("Audio capture stopped");

        if (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("Audio capture stopped unexpectedly.");
        }
    }

    /// <summary>
    /// Windows hands over audio every ~10 ms. Longer gaps mean this process was held up (e.g. by a game
    /// using every core); the browser then grows its audio buffer and the sound falls behind the picture.
    /// Reports such gaps at most every 10 s. A real silence (nothing playing) is not counted.
    /// </summary>
    private sealed class CaptureCadence(ILogger logger)
    {
        private static readonly TimeSpan Late = TimeSpan.FromMilliseconds(30);
        private static readonly TimeSpan Silence = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan ReportEvery = TimeSpan.FromSeconds(10);

        private TimeSpan _last = TimeSpan.MinValue;
        private TimeSpan _windowStart;
        private int _lateCount;
        private TimeSpan _worst;

        public void Observe(TimeSpan now)
        {
            if (_last != TimeSpan.MinValue)
            {
                var gap = now - _last;
                if (gap > Late && gap < Silence)
                {
                    _lateCount++;
                    _worst = gap > _worst ? gap : _worst;
                }
            }

            _last = now;
            if (now - _windowStart < ReportEvery)
            {
                return;
            }

            if (_lateCount > 0)
            {
                logger.LogWarning(
                    "Audio capture was held up {Count} times in the last {Seconds:F0} s (worst gap {Worst:F0} ms, expected ~10 ms)",
                    _lateCount, (now - _windowStart).TotalSeconds, _worst.TotalMilliseconds);
            }

            _windowStart = now;
            _lateCount = 0;
            _worst = TimeSpan.Zero;
        }
    }
}
