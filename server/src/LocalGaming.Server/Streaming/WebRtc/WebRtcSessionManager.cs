using System.Collections.Concurrent;
using LocalGaming.Core.Input;

namespace LocalGaming.Server.Streaming.WebRtc;

/// <summary>Creates and tracks the live viewer sessions.</summary>
public sealed class WebRtcSessionManager(
    StreamSources sources,
    ILoggerFactory loggerFactory,
    IVirtualGamepadFactory? gamepadFactory = null) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, WebRtcViewerSession> _sessions = new();
    private readonly ILogger _logger = loggerFactory.CreateLogger<WebRtcViewerSession>();

    public async Task<(string SessionId, string AnswerSdp)> CreateAsync(string offerSdp)
    {
        var session = new WebRtcViewerSession(sources, gamepadFactory, _logger);
        session.Closed += s =>
        {
            _sessions.TryRemove(s.Id, out _);
            _logger.LogInformation("Session {Id} closed ({Count} active)", s.Id, _sessions.Count);
        };

        try
        {
            var answer = await session.AnswerAsync(offerSdp);
            _sessions[session.Id] = session;
            _logger.LogInformation("Session {Id} created ({Count} active)", session.Id, _sessions.Count);
            return (session.Id, answer);
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    /// <summary>Connected clients and the virtual controllers they drive, for the console panel.</summary>
    public (int Clients, int Controllers) Snapshot()
    {
        var sessions = _sessions.Values.ToArray();
        return (sessions.Length, sessions.Sum(s => s.ControllerCount));
    }

    public async Task<bool> CloseAsync(string sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var session))
        {
            return false;
        }

        await session.DisposeAsync();
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var session in _sessions.Values)
        {
            await session.DisposeAsync();
        }
    }
}
