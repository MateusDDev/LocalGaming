namespace LocalGaming.Core.Audio;

/// <summary>
/// Something that captures and encodes audio: today the Windows loopback (whatever goes to the
/// speakers) encoded with Opus; later, for example, only the game's process.
/// </summary>
public interface IEncodedAudioSource
{
    AudioCodec Codec { get; }

    /// <summary>Samples per second, per channel (48 000 for Opus).</summary>
    int SampleRate { get; }

    int Channels { get; }

    /// <summary>
    /// Captures and encodes until <paramref name="cancellationToken"/> is cancelled,
    /// calling <paramref name="onFrame"/> for every encoded block, in order.
    /// </summary>
    Task RunAsync(Action<EncodedAudioFrame> onFrame, CancellationToken cancellationToken);
}
