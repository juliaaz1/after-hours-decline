using System.Runtime.Versioning;
using AfterHoursDecline.Running;

namespace AfterHoursDecline.Tests;

public sealed class RunLockTests : IDisposable
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "ahd-lock-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, true);
        }
    }

    [Fact]
    public void Acquire_CreatesTheLockFileInTheDataFolder()
    {
        using var runLock = RunLock.Acquire(_dataDir);

        Assert.True(File.Exists(Path.Combine(_dataDir, "run.lock")));
    }

    [Fact]
    public void Acquire_WhileAnotherCopyHoldsIt_ThrowsOwnerFacingError()
    {
        using var first = RunLock.Acquire(_dataDir);

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.Acquire(_dataDir));
        Assert.Contains("already running", ex.Message);
        Assert.Contains(Constants.DataDirEnv, ex.Message);
    }

    [Fact]
    public void AcquireForSignIn_WhileARunHoldsIt_TellsTheOwnerToStopTheService()
    {
        using var first = RunLock.Acquire(_dataDir);

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.AcquireForSignIn(_dataDir));
        Assert.Contains("already running", ex.Message);
        Assert.Contains("Stop the service first", ex.Message);
        Assert.Contains(Constants.CommandSignIn, ex.Message);
    }

    [Fact]
    public void Acquire_WhileASignInHoldsIt_ThrowsOwnerFacingError()
    {
        using var signIn = RunLock.AcquireForSignIn(_dataDir);

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.Acquire(_dataDir));
        Assert.Contains("already running", ex.Message);
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Acquire_OnUnix_KeepsFolderAndLockFilePrivate()
    {
        using var runLock = RunLock.Acquire(_dataDir);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_dataDir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_dataDir, "run.lock")));
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Acquire_OnUnix_MakesAnExistingFolderAndLockFilePrivate()
    {
        var lockPath = Path.Combine(_dataDir, "run.lock");
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(lockPath, string.Empty);
        File.SetUnixFileMode(_dataDir, (UnixFileMode)0b111_101_101);
        File.SetUnixFileMode(lockPath, (UnixFileMode)0b110_100_100);

        using var runLock = RunLock.Acquire(_dataDir);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_dataDir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(lockPath));
    }

    [Fact]
    public void Acquire_AfterTheFirstIsReleased_Succeeds()
    {
        RunLock.Acquire(_dataDir).Dispose();

        using var second = RunLock.Acquire(_dataDir);
    }
}
