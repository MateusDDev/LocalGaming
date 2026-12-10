using LocalGaming.Core.Media;

namespace LocalGaming.Core.Audio;

public enum AudioCodec
{
    Opus,
}

/// <summary>One encoded block of audio (an Opus packet of 10 or 20 ms).</summary>
/// <param name="Data">Encoded bytes. Shared between all viewers: never mutate.</param>
/// <param name="TimestampSamples">
/// Position of the first sample, counted in samples at the source's sample rate.
/// Jumps forward after a stretch of silence in which the system played nothing.
/// </param>
/// <param name="SampleCount">How many samples (per channel) this block covers.</param>
public sealed record EncodedAudioFrame(byte[] Data, long TimestampSamples, int SampleCount) : IMediaFrame
{
    /// <summary>Every audio block decodes on its own.</summary>
    public bool IsKeyFrame => true;
}
