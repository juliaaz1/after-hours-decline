using AfterHoursDecline.Running;
using AfterHoursDecline.Window;

namespace AfterHoursDecline.Tests;

public sealed class SettingsWindowInstanceTests : IDisposable
{
    private readonly List<string> _settingsFiles = [];

    private string SettingsFile()
    {
        var file = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"), "settings.yaml");
        _settingsFiles.Add(file);
        return file;
    }

    public void Dispose()
    {
        foreach (var file in _settingsFiles)
        {
            File.Delete(SingleInstance.SettingsWindowLockFile(file));
        }
    }

    [WindowsFact]
    public void TryHold_OnWindows_LeavesNoLockFile()
    {
        var settingsFile = SettingsFile();

        using (var held = SingleInstance.TryHoldSettingsWindow(settingsFile))
        {
            Assert.NotNull(held);
            Assert.False(File.Exists(SingleInstance.SettingsWindowLockFile(settingsFile)));
        }

        Assert.False(File.Exists(SingleInstance.SettingsWindowLockFile(settingsFile)));
    }

    [Fact]
    public void TryHold_SecondHolder_GetsNullAndSeesTheFirstProcessId()
    {
        var settingsFile = SettingsFile();

        using (var first = SingleInstance.TryHoldSettingsWindow(settingsFile))
        {
            Assert.NotNull(first);
            Assert.Null(SingleInstance.TryHoldSettingsWindow(settingsFile));
            Assert.Equal(Environment.ProcessId, SingleInstance.SettingsWindowHolder(settingsFile));
        }

        using var again = SingleInstance.TryHoldSettingsWindow(settingsFile);
        Assert.NotNull(again);
    }

    [Fact]
    public void TryHold_OtherSettingsFile_IsIndependent()
    {
        using var first = SingleInstance.TryHoldSettingsWindow(SettingsFile());

        using var other = SingleInstance.TryHoldSettingsWindow(SettingsFile());

        Assert.NotNull(first);
        Assert.NotNull(other);
    }

    [Fact]
    public void Existing_ServiceLock_IsUnchanged()
    {
        var settingsFile = SettingsFile();
        var dataDir = Path.GetDirectoryName(settingsFile)!;
        try
        {
            using var window = SingleInstance.TryHoldSettingsWindow(settingsFile);
            using var service = SingleInstance.TryAcquire(dataDir);

            Assert.NotNull(window);
            Assert.NotNull(service);
            Assert.Equal(Environment.ProcessId, SingleInstance.HolderProcessId(dataDir));
        }
        finally
        {
            Directory.Delete(dataDir, recursive: true);
        }
    }

    [Fact]
    public void TryHold_CreatesNoFolderForTheSettingsFile()
    {
        var settingsFile = SettingsFile();

        using var held = SingleInstance.TryHoldSettingsWindow(settingsFile);

        Assert.NotNull(held);
        Assert.False(Directory.Exists(Path.GetDirectoryName(settingsFile)));
    }

    [Fact]
    public void SettingsWindowHolder_NobodyHolds_IsNull()
    {
        Assert.Null(SingleInstance.SettingsWindowHolder(SettingsFile()));
    }

    [WindowsFact]
    public void Bring_ProcessWithoutTheWindow_ReturnsFalse()
    {
        Assert.False(WindowFront.Bring(Environment.ProcessId));
    }
}
