using System.Diagnostics;
using System.Threading.Channels;
using LocalGaming.Core.Input;

namespace LocalGaming.Server.Input;

/// <summary>
/// The controllers of one connected client, each mirrored by its own virtual controller.
/// A virtual controller is plugged in on the first message for that index and unplugged when the
/// client unplugs it or leaves.
/// </summary>
/// <remarks>
/// Safety net: if a controller stops reporting (Wi-Fi drop, tab in background, crash), it is reset
/// to <see cref="GamepadState.Neutral"/> so no button stays pressed in the game.
/// </remarks>
public sealed class RemoteGamepads : IAsyncDisposable
{
    public const int MaxControllers = 4;
    private static readonly TimeSpan SilenceTimeout = TimeSpan.FromMilliseconds(500);

    private readonly IVirtualGamepadFactory _factory;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, Slot> _slots = [];
    private readonly Timer _watchdog;
    private bool _disposed;

    public RemoteGamepads(IVirtualGamepadFactory factory, ILogger logger)
    {
        _factory = factory;
        _logger = logger;
        _watchdog = new Timer(_ => ResetSilentControllers(), null, SilenceTimeout / 2, SilenceTimeout / 2);
    }

    /// <summary>Controllers this client has plugged in right now.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _slots.Count;
            }
        }
    }

    /// <param name="sentAt">Client clock (ms) when the message was sent, if the client reports it.</param>
    public void Apply(int index, GamepadState state, double? sentAt = null)
    {
        if (index is < 0 or >= MaxControllers)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (!_slots.TryGetValue(index, out var slot))
            {
                slot = new Slot(index, _factory, _logger);
                _slots[index] = slot;
            }

            slot.Post(state, sentAt);
        }
    }

    public void Remove(int index)
    {
        Slot? slot;
        lock (_gate)
        {
            if (!_slots.Remove(index, out slot))
            {
                return;
            }
        }

        _logger.LogInformation("Controller {Index} disconnected on the client", index);

        _ = slot.DisposeAsync().AsTask();
    }

    private void ResetSilentControllers()
    {
        lock (_gate)
        {
            foreach (var slot in _slots.Values)
            {
                slot.ResetIfSilent(SilenceTimeout);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        Slot[] slots;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            slots = [.. _slots.Values];
            _slots.Clear();
        }

        await _watchdog.DisposeAsync();
        await Task.WhenAll(slots.Select(s => s.DisposeAsync().AsTask()));
    }

    /// <summary>
    /// One controller. States go through a small queue to the virtual controller:
    /// <list type="bullet">
    /// <item>Stick-only changes are merged (only the newest position matters).</item>
    /// <item>Button changes are never dropped, and each one is held for at least <see cref="MinButtonHold"/>.
    /// When the network delivers "pressed" and "released" together, the game (which reads the controller
    /// about every 16 ms) would otherwise miss the press entirely.</item>
    /// </list>
    /// </summary>
    private sealed class Slot : IAsyncDisposable
    {
        private static readonly TimeSpan MinButtonHold = TimeSpan.FromMilliseconds(20);
        private static readonly TimeSpan GapWarning = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan LateWarning = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan WarningInterval = TimeSpan.FromSeconds(2);

        private readonly Channel<GamepadState> _queue = Channel.CreateBounded<GamepadState>(
            new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        private readonly int _index;
        private readonly ILogger _logger;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _pump;
        private long _lastUpdateTicks = Environment.TickCount64;
        private bool _isNeutral = true;

        // Diagnostics (all under RemoteGamepads._gate): compare when the client sent with when we got it.
        private long _lastArrival = Stopwatch.GetTimestamp();
        private double? _lastSentAt;
        private GamepadButtons _lastButtons;
        private long _pressArrival;
        private double? _pressSentAt;
        // Per warning kind, so a frequent one does not hide a different one.
        private readonly Dictionary<string, (long At, int Suppressed)> _warnings = [];

        public Slot(int index, IVirtualGamepadFactory factory, ILogger logger)
        {
            _index = index;
            _logger = logger;
            _pump = PumpAsync(factory, _cts.Token);
        }

        public void Post(GamepadState state, double? sentAt)
        {
            Diagnose(state, sentAt);
            _lastUpdateTicks = Environment.TickCount64;
            _isNeutral = state == GamepadState.Neutral;
            _queue.Writer.TryWrite(state);
        }

        public void ResetIfSilent(TimeSpan timeout)
        {
            if (!_isNeutral && Environment.TickCount64 - _lastUpdateTicks > timeout.TotalMilliseconds)
            {
                _isNeutral = true;
                _queue.Writer.TryWrite(GamepadState.Neutral);
                Warn("Controller {Index}: no data for {Timeout} ms, buttons released for safety", _index, timeout.TotalMilliseconds);
            }
        }

        /// <summary>
        /// Logs the two things that make a game feel wrong: long silences (and whose fault they were)
        /// and buttons that stayed pressed here longer than the player held them.
        /// </summary>
        private void Diagnose(GamepadState state, double? sentAt)
        {
            var now = Stopwatch.GetTimestamp();
            var arrivalGap = Stopwatch.GetElapsedTime(_lastArrival, now);

            if (arrivalGap > GapWarning)
            {
                var sentGap = sentAt - _lastSentAt;
                var cause = sentGap is null ? "cause unknown"
                    : sentGap.Value >= arrivalGap.TotalMilliseconds - LateWarning.TotalMilliseconds
                        ? $"the browser itself sent nothing for {sentGap.Value:F0} ms (tab hidden or device busy)"
                        : $"the browser sent them {sentGap.Value:F0} ms apart: delayed on the way (network)";
                Warn("Controller {Index}: {Gap} ms without data, {Cause}", _index, (int)arrivalGap.TotalMilliseconds, cause);
            }

            var pressed = state.Buttons & ~_lastButtons;
            var released = _lastButtons & ~state.Buttons;
            if (released != 0 && _pressSentAt is { } pressSent && sentAt is { } releaseSent)
            {
                var heldByPlayer = releaseSent - pressSent;
                var heldHere = Stopwatch.GetElapsedTime(_pressArrival, now).TotalMilliseconds;
                if (heldHere - heldByPlayer > LateWarning.TotalMilliseconds)
                {
                    Warn("Controller {Index}: a button was held {Here} ms here but {Player} ms on the controller (release arrived late)",
                        _index, (int)heldHere, (int)heldByPlayer);
                }
            }

            if (pressed != 0)
            {
                _pressArrival = now;
                _pressSentAt = sentAt;
            }

            _lastButtons = state.Buttons;
            _lastArrival = now;
            _lastSentAt = sentAt ?? _lastSentAt;
        }

        private void Warn(string message, params object[] args)
        {
            var now = Environment.TickCount64;
            _warnings.TryGetValue(message, out var last);
            if (last.At != 0 && now - last.At < WarningInterval.TotalMilliseconds)
            {
                _warnings[message] = (last.At, last.Suppressed + 1);
                return;
            }

            if (last.Suppressed > 0)
            {
                _logger.LogWarning("Controller {Index}: the next warning also happened {Count} more times in the last seconds", _index, last.Suppressed);
            }

            _warnings[message] = (now, 0);
#pragma warning disable CA2254 // The templates above are constants.
            _logger.LogWarning(message, args);
#pragma warning restore CA2254
        }

        private async Task PumpAsync(IVirtualGamepadFactory factory, CancellationToken cancellationToken)
        {
            IVirtualGamepad? pad = null;
            try
            {
                pad = await factory.CreateAsync(cancellationToken);
                var current = GamepadState.Neutral;
                var lastButtonChange = Stopwatch.GetTimestamp();
                var reader = _queue.Reader;

                while (await reader.WaitToReadAsync(cancellationToken))
                {
                    while (reader.TryRead(out var state))
                    {
                        // Merge stick-only updates: skip to the newest state with the same buttons.
                        while (reader.TryPeek(out var next) && next.Buttons == state.Buttons && reader.TryRead(out var merged))
                        {
                            state = merged;
                        }

                        if (state.Buttons != current.Buttons)
                        {
                            var held = Stopwatch.GetElapsedTime(lastButtonChange);
                            if (held < MinButtonHold)
                            {
                                await Task.Delay(MinButtonHold - held, cancellationToken);
                            }

                            lastButtonChange = Stopwatch.GetTimestamp();
                        }

                        await pad.UpdateAsync(state, cancellationToken);
                        current = state;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Controller {Index}: virtual controller failed", _index);
            }
            finally
            {
                if (pad is not null)
                {
                    // Release everything before unplugging, in case the game reads one last state.
                    try
                    {
                        await pad.UpdateAsync(GamepadState.Neutral, CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
                    }
                    catch
                    {
                    }

                    await pad.DisposeAsync();
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _queue.Writer.TryComplete();
            await _cts.CancelAsync();
            await _pump;
        }
    }
}
