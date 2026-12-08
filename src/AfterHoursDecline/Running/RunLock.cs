using AfterHoursDecline.Security;

namespace AfterHoursDecline.Running;

public sealed class RunLock : IDisposable
{
    private const string AlreadyRunning = "Another copy of after-hours-decline is already running with this data folder. ";
    private const string RunBusyMessage = AlreadyRunning + $"Stop it first, or give this copy its own {Constants.DataDirEnv}.";
    private const string SignInBusyMessage = AlreadyRunning + $"Stop the service first, then run {Constants.CommandSignIn} again.";

    private readonly FileStream _stream;

    private RunLock(FileStream stream)
    {
        _stream = stream;
    }

    public static RunLock Acquire(string dataDir) => Acquire(dataDir, RunBusyMessage);

    public static RunLock AcquireForSignIn(string dataDir) => Acquire(dataDir, SignInBusyMessage);

    private static RunLock Acquire(string dataDir, string busyMessage)
    {
        PrivateFiles.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, Constants.RunLockFileName);
        try
        {
            return new RunLock(PrivateFiles.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException ex)
        {
            throw new DeclineConfigurationException(busyMessage, ex);
        }
    }

    public void Dispose() => _stream.Dispose();
}
