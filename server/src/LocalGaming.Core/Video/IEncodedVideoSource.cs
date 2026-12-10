namespace LocalGaming.Core.Video;

/// <summary>
/// Something that captures and encodes video: today an FFmpeg process, later native
/// capture + hardware encoder. Transports only see this interface.
/// </summary>
public interface IEncodedVideoSource
{
    VideoCodec Codec { get; }

    /// <summary>
    /// Captures and encodes until <paramref name="cancellationToken"/> is cancelled,
    /// calling <paramref name="onFrame"/> for every access unit, in order.
    /// </summary>
    Task RunAsync(Action<EncodedVideoFrame> onFrame, CancellationToken cancellationToken);
}
