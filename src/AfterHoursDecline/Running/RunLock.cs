using AfterHoursDecline.Security;

namespace AfterHoursDecline.Running;

public sealed class RunLock : IDisposable
{
    private readonly FileStream _stream;

    private RunLock(FileStream stream)
    {
        _stream = stream;
    }

    public static RunLock Acquire(string dataDir)
    {
        PrivateFiles.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, Constants.RunLockFileName);
        try
        {
            return new RunLock(PrivateFiles.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException ex)
        {
            throw new DeclineConfigurationException(
                "Another copy of after-hours-decline is already running with this data folder. "
                + $"Stop it first, or give this copy its own {Constants.DataDirEnv}.",
                ex);
        }
    }

    public void Dispose() => _stream.Dispose();
}
