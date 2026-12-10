using LocalGaming.Core.Audio;
using LocalGaming.Core.Media;
using LocalGaming.Core.Video;

namespace LocalGaming.Server.Streaming;

/// <summary>The shared media every viewer session receives. Audio is null when disabled.</summary>
public sealed record StreamSources(
    MediaBroadcaster<EncodedVideoFrame> Video,
    MediaBroadcaster<EncodedAudioFrame>? Audio,
    int AudioSampleRate,
    int AudioChannels);
