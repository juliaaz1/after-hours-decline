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
    public void Acquire_Run_RecordsThePidInTheDataFolder()
    {
        using var runLock = RunLock.Acquire(_dataDir, true);

        Assert.Equal(Environment.ProcessId, SingleInstance.HolderProcessId(_dataDir));
    }

    [Fact]
    public void Acquire_WhileAnotherCopyHoldsIt_ThrowsOwnerFacingError()
    {
        using var first = RunLock.Acquire(_dataDir, true);

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.Acquire(_dataDir, true));
        Assert.Contains("already running", ex.Message);
        Assert.Contains(Constants.DataDirEnv, ex.Message);
    }

    [Fact]
    public void AcquireForSignIn_WhileARunHoldsIt_TellsTheOwnerToStopTheService()
    {
        using var first = RunLock.Acquire(_dataDir, true);

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.AcquireForSignIn(_dataDir));
        Assert.Contains("already running", ex.Message);
        Assert.Contains("Stop the service first", ex.Message);
        Assert.Contains(Constants.CommandSignIn, ex.Message);
    }

    [Fact]
    public void Acquire_WhileASignInHoldsIt_ThrowsOwnerFacingError()
    {
        using var signIn = RunLock.AcquireForSignIn(_dataDir);

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.Acquire(_dataDir, true));
        Assert.Contains("already running", ex.Message);
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Acquire_OnUnix_KeepsFolderAndLockFilePrivate()
    {
        using var runLock = RunLock.Acquire(_dataDir, true);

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

        using var runLock = RunLock.Acquire(_dataDir, true);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_dataDir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(lockPath));
    }

    [Fact]
    public void Acquire_AfterTheFirstIsReleased_Succeeds()
    {
        RunLock.Acquire(_dataDir, true).Dispose();

        using var second = RunLock.Acquire(_dataDir, true);
    }

    [Fact]
    public void RunLock_HeldBriefly_IsAcquiredOnRetry()
    {
        var first = RunLock.Acquire(_dataDir, true);
        var waits = new List<TimeSpan>();

        using var second = RunLock.Acquire(_dataDir, true, span =>
        {
            waits.Add(span);
            first.Dispose();
        });

        Assert.Equal([TimeSpan.FromMilliseconds(200)], waits);
    }

    [Fact]
    public void RunLock_HeldThroughout_ThrowsAfterTheLastTry()
    {
        using var first = RunLock.Acquire(_dataDir, true);
        var waits = 0;

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.Acquire(_dataDir, true, _ => waits++));

        Assert.Contains("already running", ex.Message);
        Assert.Equal(4, waits);
    }

    [Fact]
    public void SecondRun_IsRefused_WithTodaysMessage()
    {
        using var first = RunLock.Acquire(_dataDir, true);

        var ex = Assert.Throws<DeclineConfigurationException>(() => RunLock.Acquire(_dataDir, true));

        Assert.Equal(
            "Another copy of after-hours-decline is already running with this data folder. Stop it first, or give this copy its own AHD_DATA_DIR.",
            ex.Message);
    }

    [Fact]
    public void Once_DoesNotWritePid()
    {
        using var once = RunLock.Acquire(_dataDir, false);

        Assert.True(SingleInstance.IsHeld(_dataDir));
        Assert.Null(SingleInstance.HolderProcessId(_dataDir));
        Assert.False(File.Exists(Path.Combine(_dataDir, "run.pid")));
    }

    [Fact]
    public void SignIn_DoesNotWritePid()
    {
        using var signIn = RunLock.AcquireForSignIn(_dataDir);

        Assert.Null(SingleInstance.HolderProcessId(_dataDir));
    }

    [Fact]
    public void Run_RemovesThePidWhenReleased()
    {
        RunLock.Acquire(_dataDir, true).Dispose();

        Assert.False(File.Exists(Path.Combine(_dataDir, "run.pid")));
    }

    [Fact]
    public void Stop_RefusesWhenOnlyOnceHoldsTheLock()
    {
        var processes = new RecordingProcesses();
        var service = new ServiceProcess(processes, new SystemInstanceState(), Path.GetFileNameWithoutExtension(Environment.ProcessPath));
        using var once = RunLock.Acquire(_dataDir, false);

        Assert.False(service.IsRunning(_dataDir));
        Assert.False(service.TryStop(_dataDir));
        Assert.Empty(processes.Terminated);
    }

    [Theory]
    [InlineData("once")]
    [InlineData("sign-in")]
    [InlineData("window")]
    public void NonRecordingHolder_RemovesAStalePid_SoStopFindsNothing(string holder)
    {
        Directory.CreateDirectory(_dataDir);
        var pidPath = Path.Combine(_dataDir, "run.pid");
        File.WriteAllText(pidPath, "4242");
        var processes = new RecordingProcesses();
        var service = new ServiceProcess(processes, new SystemInstanceState(), Path.GetFileNameWithoutExtension(Environment.ProcessPath));

        using var held = holder switch
        {
            "once" => RunLock.Acquire(_dataDir, false),
            "sign-in" => RunLock.AcquireForSignIn(_dataDir),
            _ => SingleInstance.TryAcquire(_dataDir, recordHolder: false)!
        };

        Assert.False(File.Exists(pidPath));
        Assert.False(service.IsRunning(_dataDir));
        Assert.False(service.TryStop(_dataDir));
        Assert.Empty(processes.Terminated);
    }

    [Fact]
    public void Acquire_LockFileBrieflyBusy_CountsAsHeld()
    {
        var lockPath = ExistingLockFile();

        var handle = SingleInstance.Acquire(
            SingleInstance.MutexName(_dataDir), lockPath, null, _ => throw new IOException("The file is in use."));

        Assert.Null(handle);
    }

    [Fact]
    public void Acquire_LockFileBrieflyBusy_IsTakenOnRetry()
    {
        var lockPath = ExistingLockFile();
        var opens = 0;

        using var handle = ServiceLock.Acquire(
            _dataDir,
            _ => SingleInstance.Acquire(
                SingleInstance.MutexName(_dataDir),
                lockPath,
                null,
                path => ++opens == 1
                    ? throw new IOException("The file is in use.")
                    : new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)),
            _ => { });

        Assert.NotNull(handle);
        Assert.Equal(2, opens);
    }

    [Fact]
    public void Acquire_LockFileCannotBeMade_NamesFolder()
    {
        Directory.CreateDirectory(_dataDir);
        var lockPath = Path.Combine(_dataDir, "run.lock");

        var ex = Assert.Throws<Settings.SettingsException>(() => ServiceLock.Acquire(
            _dataDir,
            _ => SingleInstance.Acquire(SingleInstance.MutexName(_dataDir), lockPath, null, _ => throw new IOException("The disk is full.")),
            _ => { }));

        Assert.Contains(Path.GetFullPath(_dataDir), Assert.Single(ex.Errors));
    }

    private string ExistingLockFile()
    {
        Directory.CreateDirectory(_dataDir);
        var lockPath = Path.Combine(_dataDir, "run.lock");
        File.WriteAllText(lockPath, string.Empty);
        return lockPath;
    }

    private sealed class RecordingProcesses : IProcessLookup
    {
        public List<int> Terminated { get; } = [];
        public string? NameOf(int processId) => Path.GetFileNameWithoutExtension(Environment.ProcessPath);
        public bool Terminate(int processId)
        {
            Terminated.Add(processId);
            return true;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Windows_UnwritableFolder_NamesFolder(bool recordHolder)
    {
        Directory.CreateDirectory(Path.Combine(_dataDir, "run.lock"));

        var ex = Assert.Throws<Settings.SettingsException>(() => RunLock.Acquire(_dataDir, recordHolder));

        Assert.Contains(Path.GetFullPath(_dataDir), ex.Errors[0]);
    }

    [Fact]
    public void Windows_UnwritableFolder_SignInNamesFolder()
    {
        Directory.CreateDirectory(Path.Combine(_dataDir, "run.lock"));

        var ex = Assert.Throws<Settings.SettingsException>(() => RunLock.AcquireForSignIn(_dataDir));

        Assert.Contains(Path.GetFullPath(_dataDir), ex.Errors[0]);
    }
}
