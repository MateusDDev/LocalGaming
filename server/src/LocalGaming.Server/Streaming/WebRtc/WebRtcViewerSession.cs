using System.Text;
using System.Text.Json;
using LocalGaming.Core.Media;
using LocalGaming.Core.Input;
using LocalGaming.Core.Protocol;
using LocalGaming.Server.Input;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace LocalGaming.Server.Streaming.WebRtc;

/// <summary>
/// One connected client: a WebRTC peer connection that receives the shared video and audio
/// and exchanges control messages over a DataChannel.
/// </summary>
public sealed class WebRtcViewerSession : IAsyncDisposable
{
    private const int H264PayloadType = 96;
    private const int RtpVideoClockRate = 90_000;
    private const int OpusPayloadType = 111;

    // Constrained baseline, the profile every browser can decode in hardware.
    private const string H264Fmtp = "packetization-mode=1;profile-level-id=42e01f;level-asymmetry-allowed=1";

    // Same parameters browsers offer; stereo=1 tells the receiver to keep both channels.
    private const string OpusFmtp = "minptime=10;useinbandfec=1;stereo=1;sprop-stereo=1";

    private readonly RTCPeerConnection _peer;
    private readonly StreamSources _sources;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cts = new();

    // Null when input is disabled: controller messages are then ignored.
    private readonly RemoteGamepads? _gamepads;
    private int _started;
    private int _disposed;

    public WebRtcViewerSession(StreamSources sources, IVirtualGamepadFactory? gamepadFactory, ILogger logger)
    {
        _sources = sources;
        _logger = logger;
        _gamepads = gamepadFactory is null ? null : new RemoteGamepads(gamepadFactory, logger);

        _peer = new RTCPeerConnection(new RTCConfiguration());

        var videoFormat = new VideoFormat(VideoCodecsEnum.H264, H264PayloadType, RtpVideoClockRate, H264Fmtp);
        _peer.addTrack(new MediaStreamTrack(videoFormat, MediaStreamStatusEnum.SendOnly));

        if (sources.Audio is not null)
        {
            var audioFormat = new AudioFormat(
                AudioCodecsEnum.OPUS, OpusPayloadType, sources.AudioSampleRate, sources.AudioChannels, OpusFmtp);
            _peer.addTrack(new MediaStreamTrack(audioFormat, MediaStreamStatusEnum.SendOnly));
        }

        _peer.onconnectionstatechange += OnConnectionStateChange;
        _peer.ondatachannel += OnDataChannel;
    }

    public string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Virtual controllers this client is driving right now.</summary>
    public int ControllerCount => _gamepads?.Count ?? 0;

    /// <summary>Raised once when the session is over (closed by the client, failed or disposed).</summary>
    public event Action<WebRtcViewerSession>? Closed;

    /// <summary>Applies the client's SDP offer and returns the SDP answer.</summary>
    public async Task<string> AnswerAsync(string offerSdp)
    {
        var result = _peer.setRemoteDescription(new RTCSessionDescriptionInit
        {
            type = RTCSdpType.offer,
            sdp = offerSdp,
        });

        if (result != SetDescriptionResultEnum.OK)
        {
            throw new InvalidOperationException($"The offer was rejected: {result}.");
        }

        var playoutDelayId = PlayoutDelayExtension.FindOfferedId(offerSdp);
        if (playoutDelayId is { } id && _peer.VideoStream?.LocalTrack is { } videoTrack)
        {
            videoTrack.HeaderExtensions[id] = new PlayoutDelayExtension(id);
        }

        var answer = _peer.createAnswer();
        await _peer.setLocalDescription(answer);
        return playoutDelayId is { } negotiated ? PlayoutDelayExtension.EnsureInAnswer(answer.sdp, negotiated) : answer.sdp;
    }

    private void OnConnectionStateChange(RTCPeerConnectionState state)
    {
        _logger.LogInformation("Session {Id}: {State}", Id, state);

        switch (state)
        {
            case RTCPeerConnectionState.connected when Interlocked.Exchange(ref _started, 1) == 0:
                StartPumps();
                break;
            case RTCPeerConnectionState.failed or RTCPeerConnectionState.closed or RTCPeerConnectionState.disconnected:
                _ = DisposeAsync().AsTask();
                break;
        }
    }

    private void StartPumps()
    {
        _ = PumpAsync("video", _sources.Video, frame =>
        {
            var rtpTimestamp = (uint)(long)(frame.Timestamp.TotalSeconds * RtpVideoClockRate);
            _peer.SendVideoAt(rtpTimestamp, frame.Data);
        });

        if (_sources.Audio is not null)
        {
            _ = PumpAsync("audio", _sources.Audio, frame =>
            {
                // Opus' RTP clock is the sample rate itself, so samples are RTP units.
                _peer.SendAudioAt((uint)frame.TimestampSamples, (uint)frame.SampleCount, frame.Data);
            });
        }
    }

    /// <summary>Forwards one shared media stream to this peer until the session or the stream ends.</summary>
    private async Task PumpAsync<TFrame>(string kind, MediaBroadcaster<TFrame> broadcaster, Action<TFrame> send)
        where TFrame : IMediaFrame
    {
        var cancellationToken = _cts.Token;
        using var subscription = broadcaster.Subscribe();
        try
        {
            await foreach (var frame in subscription.Frames.ReadAllAsync(cancellationToken))
            {
                send(frame);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Session {Id}: {Kind} pump failed", Id, kind);
        }

        if (subscription.DroppedFrames > 0)
        {
            _logger.LogInformation(
                "Session {Id}: dropped {Count} {Kind} frames (client too slow)", Id, subscription.DroppedFrames, kind);
        }

        // The stream ended (source stopped or failed): end the session so the client can reconnect.
        _ = DisposeAsync().AsTask();
    }

    private void OnDataChannel(RTCDataChannel channel)
    {
        _logger.LogInformation("Session {Id}: data channel '{Label}' open", Id, channel.label);
        channel.onmessage += (dc, _, data) => OnControlMessage(dc, data);
    }

    private void OnControlMessage(RTCDataChannel channel, byte[] data)
    {
        ControlMessage? message;
        try
        {
            message = JsonSerializer.Deserialize(data, ProtocolJsonContext.Default.ControlMessage);
        }
        catch (JsonException)
        {
            _logger.LogWarning("Session {Id}: invalid control message: {Text}", Id, Encoding.UTF8.GetString(data));
            return;
        }

        switch (message)
        {
            case PingMessage ping:
                var pong = JsonSerializer.Serialize<ControlMessage>(new PongMessage(ping.Sequence, ping.ClientTime),
                    ProtocolJsonContext.Default.ControlMessage);
                channel.send(pong);
                break;
            case GamepadMessage gamepad:
                _gamepads?.Apply(gamepad.Index, gamepad.ToState(), gamepad.SentAt);
                break;
            case GamepadDisconnectedMessage unplugged:
                _gamepads?.Remove(unplugged.Index);
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _cts.CancelAsync();
        _peer.close();

        // Unplug this client's virtual controllers (releasing every button first).
        if (_gamepads is not null)
        {
            await _gamepads.DisposeAsync();
        }

        Closed?.Invoke(this);
    }
}
