using System.Threading.Channels;

namespace LocalGaming.Core.Media;

/// <summary>A unit of encoded media that a broadcaster can hand to viewers.</summary>
public interface IMediaFrame
{
    /// <summary>
    /// True when a decoder can start from this frame. Every audio frame is; for video only key frames are.
    /// </summary>
    bool IsKeyFrame { get; }
}

/// <summary>
/// Shares one media source (video or audio) between any number of viewers.
/// The source starts with the first subscriber and stops when the last one leaves,
/// so nothing is captured or encoded while nobody is watching.
/// </summary>
/// <param name="runSource">Runs the source until cancelled, publishing each frame through the callback.</param>
public sealed class MediaBroadcaster<TFrame>(
    Func<Action<TFrame>, CancellationToken, Task> runSource,
    Action<Exception>? onSourceError = null)
    where TFrame : IMediaFrame
{
    private readonly Lock _gate = new();
    private readonly List<MediaSubscription<TFrame>> _subscribers = [];
    private CancellationTokenSource? _sourceCts;

    public int SubscriberCount
    {
        get
        {
            lock (_gate)
            {
                return _subscribers.Count;
            }
        }
    }

    public MediaSubscription<TFrame> Subscribe()
    {
        var subscription = new MediaSubscription<TFrame>(this);
        lock (_gate)
        {
            _subscribers.Add(subscription);
            if (_sourceCts is null)
            {
                _sourceCts = new CancellationTokenSource();
                _ = RunSourceAsync(_sourceCts.Token);
            }
        }

        return subscription;
    }

    internal void Unsubscribe(MediaSubscription<TFrame> subscription)
    {
        lock (_gate)
        {
            if (!_subscribers.Remove(subscription) || _subscribers.Count > 0)
            {
                return;
            }

            _sourceCts?.Cancel();
            _sourceCts = null;
        }
    }

    private async Task RunSourceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await runSource(Publish, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            onSourceError?.Invoke(ex);
        }
        finally
        {
            lock (_gate)
            {
                // The source died on its own (not because the last viewer left): close everyone
                // so clients see the failure and can reconnect, which restarts the source.
                if (!cancellationToken.IsCancellationRequested)
                {
                    foreach (var subscriber in _subscribers)
                    {
                        subscriber.Complete();
                    }

                    _subscribers.Clear();
                    _sourceCts = null;
                }
            }
        }
    }

    private void Publish(TFrame frame)
    {
        MediaSubscription<TFrame>[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _subscribers];
        }

        foreach (var subscriber in snapshot)
        {
            subscriber.Offer(frame);
        }
    }
}

/// <summary>
/// One viewer's queue of frames. A slow viewer never stalls the others: when its queue is
/// full it drops frames until the next key frame, so its decoder never sees a broken reference.
/// </summary>
public sealed class MediaSubscription<TFrame> : IDisposable
    where TFrame : IMediaFrame
{
    private const int MaxQueuedFrames = 8;

    private readonly MediaBroadcaster<TFrame> _owner;
    private readonly Channel<TFrame> _frames = Channel.CreateBounded<TFrame>(
        new BoundedChannelOptions(MaxQueuedFrames) { SingleReader = true, SingleWriter = true });

    private bool _waitingForKeyFrame = true;

    internal MediaSubscription(MediaBroadcaster<TFrame> owner) => _owner = owner;

    public ChannelReader<TFrame> Frames => _frames.Reader;

    /// <summary>Frames dropped because this viewer fell behind.</summary>
    public long DroppedFrames { get; private set; }

    internal void Offer(TFrame frame)
    {
        if (_waitingForKeyFrame && !frame.IsKeyFrame)
        {
            return;
        }

        if (_frames.Writer.TryWrite(frame))
        {
            _waitingForKeyFrame = false;
            return;
        }

        DroppedFrames++;
        _waitingForKeyFrame = true;
    }

    internal void Complete() => _frames.Writer.TryComplete();

    public void Dispose()
    {
        Complete();
        _owner.Unsubscribe(this);
    }
}
