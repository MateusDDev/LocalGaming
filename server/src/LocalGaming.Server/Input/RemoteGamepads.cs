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

    public void Apply(int index, GamepadState state)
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

            slot.Post(state);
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
    /// One controller. Only the newest state matters, so updates go through a one-item mailbox:
    /// if the virtual controller is still busy, an older pending state is simply replaced.
    /// </summary>
    private sealed class Slot : IAsyncDisposable
    {
        private readonly Channel<GamepadState> _latest = Channel.CreateBounded<GamepadState>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        private readonly CancellationTokenSource _cts = new();
        private readonly Task _pump;
        private long _lastUpdateTicks = Environment.TickCount64;
        private bool _isNeutral = true;

        public Slot(int index, IVirtualGamepadFactory factory, ILogger logger) =>
            _pump = PumpAsync(index, factory, logger, _cts.Token);

        public void Post(GamepadState state)
        {
            _lastUpdateTicks = Environment.TickCount64;
            _isNeutral = state == GamepadState.Neutral;
            _latest.Writer.TryWrite(state);
        }

        public void ResetIfSilent(TimeSpan timeout)
        {
            if (!_isNeutral && Environment.TickCount64 - _lastUpdateTicks > timeout.TotalMilliseconds)
            {
                _isNeutral = true;
                _latest.Writer.TryWrite(GamepadState.Neutral);
            }
        }

        private async Task PumpAsync(int index, IVirtualGamepadFactory factory, ILogger logger, CancellationToken cancellationToken)
        {
            IVirtualGamepad? pad = null;
            try
            {
                pad = await factory.CreateAsync(cancellationToken);
                await foreach (var state in _latest.Reader.ReadAllAsync(cancellationToken))
                {
                    await pad.UpdateAsync(state, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Controller {Index}: virtual controller failed", index);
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
            _latest.Writer.TryComplete();
            await _cts.CancelAsync();
            await _pump;
        }
    }
}
