namespace LocalGaming.Server.Capture.Ffmpeg;

public sealed class FfmpegOptions
{
    public const string SectionName = "Capture:Ffmpeg";

    /// <summary>Full path to ffmpeg.exe, or just "ffmpeg" to use PATH.</summary>
    public string ExecutablePath { get; set; } = "ffmpeg";

    /// <summary>h264_amf (AMD), h264_nvenc (NVIDIA), h264_qsv (Intel) or libx264 (CPU fallback).</summary>
    public string Encoder { get; set; } = "h264_amf";

    /// <summary>Which monitor to capture (Desktop Duplication output index).</summary>
    public int MonitorIndex { get; set; }

    public int Framerate { get; set; } = 60;

    public int BitrateKbps { get; set; } = 10_000;

    /// <summary>
    /// Rate-control buffer, in frames: the most a single frame can grow above the average.
    /// 1 (like Sunshine) keeps every frame, key frames included, close to bitrate/framerate, so none
    /// takes long to cross the Wi-Fi and the player needs a small buffer. Higher = sharper key
    /// frames, bigger spikes, more delay on the client.
    /// </summary>
    public int RateBufferFrames { get; set; } = 1;

    /// <summary>Distance between key frames. A late viewer waits at most this long for a picture.</summary>
    public int KeyFrameIntervalFrames { get; set; } = 60;

    /// <summary>Optional output size, e.g. 1280x720. Empty keeps the monitor's resolution.</summary>
    public string? OutputSize { get; set; }
}
