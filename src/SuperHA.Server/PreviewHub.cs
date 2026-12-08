using SuperHA.Core;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Server;

/// <summary>
/// Turns the stream of HA changes (states, dashboard edits, connection) into a throttled
/// "something changed" version number that the preview page long-polls over SSE.
/// </summary>
public sealed class PreviewHub : IDisposable
{
    private readonly ChangeThrottle _throttle;
    private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _dashboardVersion;

    public PreviewHub(IDashboardSource source)
    {
        _throttle = new ChangeThrottle(TimeSpan.FromSeconds(1), Bump);
        source.States.Changed += _ => _throttle.Signal();
        source.States.Reset += _throttle.Signal;
        source.StatusChanged += _throttle.Signal;
        source.DashboardChanged += _ =>
        {
            Interlocked.Increment(ref _dashboardVersion);
            _throttle.Signal();
        };
    }

    public int Version { get; private set; }

    /// <summary>Bumped when a dashboard config changes, so the page knows to reload its view list.</summary>
    public int DashboardVersion => _dashboardVersion;

    /// <summary>Completes on the next change after now.</summary>
    public Task NextChange => _next.Task;

    private void Bump()
    {
        Version++;
        Interlocked.Exchange(ref _next, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    public void Dispose() => _throttle.Dispose();
}
