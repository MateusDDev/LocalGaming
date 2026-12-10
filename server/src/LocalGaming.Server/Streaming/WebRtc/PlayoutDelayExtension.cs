using SIPSorcery.Net;

namespace LocalGaming.Server.Streaming.WebRtc;

/// <summary>
/// RTP header extension "playout-delay" (min = max = 0) on every video packet. It tells the browser
/// to show each frame as soon as it is decoded, instead of holding frames in its jitter buffer to
/// smooth playback. This is what cloud gaming services send; Chrome offers the extension itself.
/// </summary>
/// <remarks>
/// Payload: 12 bits of minimum delay, 12 bits of maximum delay, in 10 ms units (3 bytes).
/// SIPSorcery has no built-in class for it, so it is written here in its one-byte form (RFC 8285):
/// a first byte with (id &lt;&lt; 4) | (length - 1), then the payload.
/// </remarks>
public sealed class PlayoutDelayExtension(int id)
    : RTPHeaderExtension(id, ExtensionUri, PayloadLength, RTPHeaderExtensionType.OneByte, SDPMediaTypesEnum.video)
{
    public const string ExtensionUri = "http://www.webrtc.org/experiments/rtp-hdrext/playout-delay";
    private const int PayloadLength = 3;

    private readonly byte[] _bytes = [(byte)((id << 4) | (PayloadLength - 1)), 0, 0, 0];

    public override void Set(object obj)
    {
        // Always "no delay": nothing to change per packet.
    }

    public override byte[] Marshal() => _bytes;

    public override object? Unmarshal(RTPHeader header, byte[] data) => null;

    /// <summary>The id the client's offer gave this extension on its video section, if it offered it.</summary>
    public static int? FindOfferedId(string offerSdp)
    {
        var inVideo = false;
        foreach (var line in offerSdp.Split("\r\n"))
        {
            if (line.StartsWith("m=", StringComparison.Ordinal))
            {
                inVideo = line.StartsWith("m=video", StringComparison.Ordinal);
            }
            else if (inVideo && line.StartsWith("a=extmap:", StringComparison.Ordinal) && line.EndsWith(" " + ExtensionUri, StringComparison.Ordinal))
            {
                var id = line["a=extmap:".Length..line.IndexOf(' ')].Split('/')[0];
                return int.TryParse(id, out var value) && value is >= 1 and <= 14 ? value : null;
            }
        }

        return null;
    }

    /// <summary>Adds the a=extmap line to the answer's video section if SIPSorcery left it out.</summary>
    public static string EnsureInAnswer(string answerSdp, int id)
    {
        var extmap = $"a=extmap:{id} {ExtensionUri}";
        if (answerSdp.Contains(extmap, StringComparison.Ordinal))
        {
            return answerSdp;
        }

        var lines = answerSdp.Split("\r\n").ToList();
        var video = lines.FindIndex(l => l.StartsWith("m=video", StringComparison.Ordinal));
        if (video < 0)
        {
            return answerSdp;
        }

        // First a= line of the video section (attributes come after c=/b= lines).
        var insertAt = lines.FindIndex(video + 1, l => l.StartsWith("a=", StringComparison.Ordinal) || l.StartsWith("m=", StringComparison.Ordinal));
        lines.Insert(insertAt < 0 ? lines.Count : insertAt, extmap);
        return string.Join("\r\n", lines);
    }
}
