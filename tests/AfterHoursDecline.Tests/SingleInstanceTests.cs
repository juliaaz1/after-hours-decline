using AfterHoursDecline.Running;

namespace AfterHoursDecline.Tests;

public sealed class SingleInstanceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class FakeProcesses(Dictionary<int, string> names) : IProcessLookup
    {
        public List<int> Terminated { get; } = [];
        public string? NameOf(int processId) => names.GetValueOrDefault(processId);
        public bool Exits { get; set; } = true;
        public bool Terminate(int processId)
        {
            Terminated.Add(processId);
            return Exits;
        }
    }

    private sealed class FakeInstance(bool held, int? holder) : IInstanceState
    {
        public bool IsHeld(string dataDir) => held;
        public int? HolderProcessId(string dataDir) => holder;
    }

    private void WriteStatus(int processId) =>
        StatusFile.Write(_dir, new RunStatus("2026-12-10T15:30:00Z", true, 0, 0, 0, 0, null, 2, processId),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

    [Fact]
    public void SecondInstance_IsRefused()
    {
        using var first = SingleInstance.TryAcquire(_dir);
        Assert.NotNull(first);

        var second = SingleInstance.TryAcquire(_dir);

        Assert.Null(second);
    }

    [Fact]
    public void AfterRelease_AnotherInstanceCanStart()
    {
        SingleInstance.TryAcquire(_dir)!.Dispose();

        using var again = SingleInstance.TryAcquire(_dir);

        Assert.NotNull(again);
    }

    [Fact]
    public void DifferentDataFolders_AreIndependent()
    {
        using var first = SingleInstance.TryAcquire(_dir);
        using var other = SingleInstance.TryAcquire(_dir + "-other");

        Assert.NotNull(other);
    }

    [Fact]
    public void IsHeld_FollowsTheLock()
    {
        Assert.False(SingleInstance.IsHeld(_dir));
        var held = SingleInstance.TryAcquire(_dir)!;

        Assert.True(SingleInstance.IsHeld(_dir));
        Assert.Equal(Environment.ProcessId, SingleInstance.HolderProcessId(_dir));

        held.Dispose();
        Assert.False(SingleInstance.IsHeld(_dir));
    }

    [Fact]
    public void MutexName_IgnoresCaseAndTrailingSeparator()
    {
        var plain = SingleInstance.MutexName(_dir);

        Assert.Equal(plain, SingleInstance.MutexName(_dir.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.Equal(plain, SingleInstance.MutexName(_dir.ToLowerInvariant()));
    }

    [Fact]
    public void Stop_RefusesAnotherProgram()
    {
        var processes = new FakeProcesses(new() { [4242] = "notepad" });
        var service = new ServiceProcess(processes, new FakeInstance(true, 4242), "after-hours-decline");

        Assert.False(service.TryStop(_dir));
        Assert.False(service.IsRunning(_dir));
        Assert.Empty(processes.Terminated);
    }

    [Fact]
    public void Stop_NeverTerminatesThisProcess()
    {
        var processes = new FakeProcesses(new() { [Environment.ProcessId] = "after-hours-decline" });
        var service = new ServiceProcess(processes, new FakeInstance(true, Environment.ProcessId), "after-hours-decline");

        Assert.False(service.TryStop(_dir));
        Assert.Empty(processes.Terminated);
    }

    [Fact]
    public void Stop_IgnoresStaleStatusPid()
    {
        WriteStatus(1111);
        var processes = new FakeProcesses(new() { [1111] = "after-hours-decline", [4242] = "after-hours-decline" });
        var service = new ServiceProcess(processes, new FakeInstance(true, 4242), "after-hours-decline");

        Assert.True(service.TryStop(_dir));
        Assert.Equal([4242], processes.Terminated);
    }

    [Fact]
    public void NotRunning_WhenLockIsNotHeld_EvenIfPidExists()
    {
        var processes = new FakeProcesses(new() { [4242] = "after-hours-decline" });
        var service = new ServiceProcess(processes, new FakeInstance(false, 4242), "after-hours-decline");

        Assert.False(service.IsRunning(_dir));
        Assert.False(service.TryStop(_dir));
        Assert.Empty(processes.Terminated);
    }

    [Fact]
    public void Running_WhenLockHeldAndPidMatches()
    {
        var processes = new FakeProcesses(new() { [4242] = "after-hours-decline" });
        var service = new ServiceProcess(processes, new FakeInstance(true, 4242), "after-hours-decline");

        Assert.True(service.IsRunning(_dir));
    }

    [Fact]
    public void RenamedCopy_IsFoundAndStopped_IgnoringCase()
    {
        var processes = new FakeProcesses(new() { [4242] = "AhdCopy" });
        var service = new ServiceProcess(processes, new FakeInstance(true, 4242), "ahdcopy");

        Assert.True(service.IsRunning(_dir));
        Assert.True(service.TryStop(_dir));
        Assert.Equal([4242], processes.Terminated);
    }

    [Fact]
    public void RenamedCopy_OriginalNameIsAnotherProgram()
    {
        var processes = new FakeProcesses(new() { [4242] = "after-hours-decline" });
        var service = new ServiceProcess(processes, new FakeInstance(true, 4242), "ahdcopy");

        Assert.False(service.IsRunning(_dir));
    }

    [Fact]
    public void OwnExe_NameOfAnExeInTheProgramFolder_KeepsItsName()
    {
        var folder = Path.Combine(_dir, "My Tools");

        Assert.Equal("AhdCopy", OwnExe.Name(Path.Combine(folder, "AhdCopy.exe"), folder + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void OwnExe_DotnetHostElsewhere_IsNotTheProgram()
    {
        Assert.Null(OwnExe.Name(Path.Combine(_dir, "dotnet", "dotnet.exe"), Path.Combine(_dir, "app")));
        Assert.Null(OwnExe.Name(null, _dir));
    }

    [Fact]
    public void NotRunning_WhenHolderProcessIsGone()
    {
        var service = new ServiceProcess(new FakeProcesses([]), new FakeInstance(true, 4242), "after-hours-decline");

        Assert.False(service.TryStop(_dir));
    }

    [Fact]
    public void Stop_ReportsFailure_WhenProcessDoesNotExit()
    {
        var processes = new FakeProcesses(new() { [4242] = "after-hours-decline" }) { Exits = false };
        var service = new ServiceProcess(processes, new FakeInstance(true, 4242), "after-hours-decline");

        Assert.False(service.TryStop(_dir));
        Assert.Equal([4242], processes.Terminated);
    }

    [Fact]
    public void Terminate_SignalLibraryMissing_ReportsFailure()
    {
        var lookup = new SystemProcessLookup((_, _) => throw new DllNotFoundException("libc"), useSignal: true);

        Assert.False(lookup.Terminate(Environment.ProcessId));
    }

    [Fact]
    public void Terminate_SignalEntryMissing_ReportsFailure()
    {
        var lookup = new SystemProcessLookup((_, _) => throw new EntryPointNotFoundException("kill"), useSignal: true);

        Assert.False(lookup.Terminate(Environment.ProcessId));
    }

    [Fact]
    public void Terminate_SignalRefused_ReportsFailure()
    {
        var lookup = new SystemProcessLookup((_, _) => -1, useSignal: true);

        Assert.False(lookup.Terminate(Environment.ProcessId));
    }

    [Fact]
    public void Terminate_ProcessAlreadyGone_ReportsExited()
    {
        var lookup = new SystemProcessLookup((_, _) => -1, useSignal: true);

        Assert.True(lookup.Terminate(int.MaxValue));
    }

    [Fact]
    public void PidWriteFails_LockIsReleased()
    {
        Directory.CreateDirectory(Path.Combine(_dir, BackgroundConstants.PidFileName));

        // Windows reports a folder in the way as UnauthorizedAccessException, Linux and macOS as IOException.
        var error = Record.Exception(() => SingleInstance.TryAcquire(_dir));
        Assert.True(error is IOException or UnauthorizedAccessException, $"Unexpected {error?.GetType().Name ?? "no exception"}");
        Directory.Delete(Path.Combine(_dir, BackgroundConstants.PidFileName));

        using var again = SingleInstance.TryAcquire(_dir);
        Assert.NotNull(again);
    }

    [Fact]
    public void AcquireWithoutHolder_DeletesAStalePidFile_AndStillLocks()
    {
        Directory.CreateDirectory(_dir);
        var pidPath = Path.Combine(_dir, BackgroundConstants.PidFileName);
        File.WriteAllText(pidPath, "12345");

        using (var held = SingleInstance.TryAcquire(_dir, recordHolder: false))
        {
            Assert.NotNull(held);
            Assert.True(SingleInstance.IsHeld(_dir));
            Assert.Null(SingleInstance.TryAcquire(_dir));
            Assert.False(File.Exists(pidPath));
        }

        Assert.False(File.Exists(pidPath));
        Assert.False(SingleInstance.IsHeld(_dir));
    }

    [Fact]
    public void Windows_FileLockHeld_BlocksAcquire()
    {
        Directory.CreateDirectory(_dir);
        using var held = new FileStream(
            Path.Combine(_dir, Constants.RunLockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        Assert.Null(SingleInstance.TryAcquire(_dir));
        Assert.True(SingleInstance.IsHeld(_dir));
    }

    [Fact]
    public void FileLockHeld_ReleasesTheMutexItTook()
    {
        Directory.CreateDirectory(_dir);
        var held = new FileStream(
            Path.Combine(_dir, Constants.RunLockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(SingleInstance.TryAcquire(_dir));
        held.Dispose();

        using var again = SingleInstance.TryAcquire(_dir);

        Assert.NotNull(again);
    }

    [Fact]
    public void Acquire_HoldsTheRunLockFile()
    {
        using var first = SingleInstance.TryAcquire(_dir, recordHolder: false);

        Assert.Throws<IOException>(() =>
            new FileStream(Path.Combine(_dir, Constants.RunLockFileName), FileMode.Open, FileAccess.ReadWrite, FileShare.None));
    }
}
