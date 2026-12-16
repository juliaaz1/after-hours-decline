using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;

namespace AfterHoursDecline.Tests;

public sealed class ServiceLockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
        if (File.Exists(_dir))
        {
            File.Delete(_dir);
        }
    }

    private sealed class Handle : IDisposable
    {
        public void Dispose()
        {
        }
    }

    [Fact]
    public void ServiceLock_RetriesThenGivesNull()
    {
        var tries = 0;
        var waits = new List<TimeSpan>();

        var acquired = ServiceLock.Acquire(_dir, _ =>
        {
            tries++;
            return null;
        }, waits.Add);

        Assert.Null(acquired);
        Assert.Equal(5, tries);
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(200), 4), waits);
    }

    [Fact]
    public void ServiceLock_LockBrieflyHeld_TriesAgainAndGetsIt()
    {
        var handle = new Handle();
        var tries = 0;

        var acquired = ServiceLock.Acquire(_dir, _ => ++tries < 3 ? null : handle, _ => { });

        Assert.Same(handle, acquired);
        Assert.Equal(3, tries);
    }

    [Fact]
    public void ServiceLock_FolderUnusable_NamesFolder()
    {
        File.WriteAllText(_dir, "not a folder");

        var ex = Assert.Throws<SettingsException>(
            () => ServiceLock.Acquire(_dir, dir => RunLock.TryAcquire(dir, true), _ => { }));

        var error = Assert.Single(ex.Errors);
        Assert.Contains(Path.GetFullPath(_dir), error);
        Assert.Contains(Constants.DataDirEnv, error);
    }
}
