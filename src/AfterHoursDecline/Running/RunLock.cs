namespace AfterHoursDecline.Running;

public sealed class RunLock : IDisposable
{
    private const string AlreadyRunning = "Another copy of after-hours-decline is already running with this data folder. ";
    private const string RunBusyMessage = AlreadyRunning + $"Stop it first, or give this copy its own {Constants.DataDirEnv}.";
    private const string SignInBusyMessage = AlreadyRunning + $"Stop the service first, then run {Constants.CommandSignIn} again.";

    private readonly IDisposable _handle;

    private RunLock(IDisposable handle)
    {
        _handle = handle;
    }

    // recordHolder writes run.pid, which Stop reads. Only run records it.
    public static RunLock Acquire(string dataDir, bool recordHolder) => Acquire(dataDir, recordHolder, RunBusyMessage, Thread.Sleep);

    public static RunLock AcquireForSignIn(string dataDir) => Acquire(dataDir, false, SignInBusyMessage, Thread.Sleep);

    // wait waits between the tries to take a lock another copy holds.
    internal static RunLock Acquire(string dataDir, bool recordHolder, Action<TimeSpan> wait) =>
        Acquire(dataDir, recordHolder, RunBusyMessage, wait);

    // Null when another copy holds the lock.
    internal static RunLock? TryAcquire(string dataDir, bool recordHolder) =>
        SingleInstance.TryAcquire(dataDir, recordHolder) is { } handle ? new RunLock(handle) : null;

    private static RunLock Acquire(string dataDir, bool recordHolder, string busyMessage, Action<TimeSpan> wait) =>
        (RunLock?)ServiceLock.Acquire(dataDir, dir => TryAcquire(dir, recordHolder), wait)
            ?? throw new DeclineConfigurationException(busyMessage);

    public void Dispose() => _handle.Dispose();
}
