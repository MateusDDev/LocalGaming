using LocalGaming.Core.Media;

namespace LocalGaming.Core.Video;

public enum VideoCodec
{
    H264,
}

/// <summary>
/// One encoded access unit (a whole frame), ready to be packetized by a transport.
/// For H.264 the payload is Annex B (start codes included).
/// </summary>
/// <param name="Data">Encoded bytes. Shared between all viewers: never mutate.</param>
/// <param name="Timestamp">Capture time, relative to the start of the source.</param>
/// <param name="IsKeyFrame">True when the frame can be decoded on its own (IDR with SPS/PPS).</param>
public sealed record EncodedVideoFrame(byte[] Data, TimeSpan Timestamp, bool IsKeyFrame) : IMediaFrame;
