using AfterHoursDecline.Running;
using AfterHoursDecline.Window;

namespace AfterHoursDecline.Tests;

// Records its calls in Log, in order, so a test can check the order of stop, lock, work, unlock and start.
internal sealed class FakeServiceControl(List<string>? log = null) : IServiceControl
{
    public List<string> Log { get; } = log ?? [];

    public bool Running { get; set; }

    public bool CanStop { get; set; } = true;

    public bool LockHeldElsewhere { get; set; }

    public RunStatus? Status { get; set; }

    public string? FolderProblem { get; set; }

    public BackgroundState Background { get; set; } = new(false, false, null);

    public ServiceEnvironment? ServiceEnv { get; set; }

    public Exception? IsRunningError { get; set; }

    public Action? AfterPoll { get; set; }

    public int Starts { get; private set; }

    public bool IsRunning() => IsRunningError is not null ? throw IsRunningError : Running;

    public bool TryStop()
    {
        Log.Add("stop");
        if (!CanStop)
        {
            return false;
        }
        Running = false;
        return true;
    }

    public ILaunchedProcess? Start()
    {
        Log.Add("start");
        Starts++;
        Running = true;
        return null;
    }

    public BackgroundState ReadBackground() => Background;

    public ILaunchedProcess? SetBackground(bool enabled)
    {
        Log.Add(enabled ? "background on" : "background off");
        Background = new BackgroundState(enabled, enabled, null);
        Running = enabled;
        return null;
    }

    public RunStatus? ReadStatus() => Status;

    public string? DataFolderProblem() => FolderProblem;

    public IDisposable? TryHoldRunLock()
    {
        if (LockHeldElsewhere)
        {
            return null;
        }
        Log.Add("lock");
        return new Release(Log);
    }

    public ServiceEnvironment? ReadServiceEnvironment() => ServiceEnv;

    private sealed class Release(List<string> log) : IDisposable
    {
        public void Dispose() => log.Add("unlock");
    }
}
