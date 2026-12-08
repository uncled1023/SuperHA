namespace SuperHA.Core;

/// <summary>
/// Collapses bursts of change notifications into at most one callback per interval.
/// E-ink redraws are slow and visible, and some sensors report every second, so every
/// "something changed" signal goes through one of these before it reaches a screen.
/// </summary>
public sealed class ChangeThrottle : IDisposable
{
    private readonly TimeSpan _interval;
    private readonly Action _callback;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private DateTime _lastFired = DateTime.MinValue;
    private bool _scheduled;

    /// <param name="callback">Runs on a thread-pool thread.</param>
    public ChangeThrottle(TimeSpan interval, Action callback)
    {
        _interval = interval;
        _callback = callback;
        _timer = new Timer(_ => Fire());
    }

    public void Signal()
    {
        lock (_gate)
        {
            if (_scheduled) return;
            _scheduled = true;
            var wait = _lastFired + _interval - DateTime.UtcNow;
            _timer.Change(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    private void Fire()
    {
        lock (_gate)
        {
            _scheduled = false;
            _lastFired = DateTime.UtcNow;
        }
        _callback();
    }

    public void Dispose() => _timer.Dispose();
}
