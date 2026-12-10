namespace LocalGaming.Core.Input;

/// <summary>
/// A controller that exists only in software but that games see as a real one.
/// Today it is a VIIPER Xbox 360 pad; it could be another driver without touching the rest.
/// </summary>
public interface IVirtualGamepad : IAsyncDisposable
{
    /// <summary>Applies a new state. Must be cheap: it is called up to once per client frame.</summary>
    ValueTask UpdateAsync(GamepadState state, CancellationToken cancellationToken);
}

/// <summary>Plugs new virtual controllers into the system.</summary>
public interface IVirtualGamepadFactory
{
    Task<IVirtualGamepad> CreateAsync(CancellationToken cancellationToken);
}
