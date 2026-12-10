namespace LocalGaming.Server.Capture.Audio;

public sealed class AudioCaptureOptions
{
    public const string SectionName = "Capture:Audio";

    public bool Enabled { get; set; } = true;

    /// <summary>Opus bitrate. 128 kbps stereo is transparent for game audio.</summary>
    public int BitrateKbps { get; set; } = 128;

    /// <summary>Size of each Opus packet: 10 ms (lower latency) or 20 ms (slightly less overhead).</summary>
    public int FrameDurationMs { get; set; } = 10;
}
