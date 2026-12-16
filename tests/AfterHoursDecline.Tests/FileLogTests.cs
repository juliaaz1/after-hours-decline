using System.Runtime.Versioning;
using AfterHoursDecline.Running;
using Microsoft.Extensions.Logging;

namespace AfterHoursDecline.Tests;

public sealed class FileLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void FileLog_RollsAtLimit()
    {
        var path = Path.Combine(_dir, Constants.LogFileName);
        using (var provider = new FileLogProvider(path, 200))
        {
            var logger = provider.CreateLogger("Test");
            for (var i = 0; i < 10; i++)
            {
                logger.LogInformation("line number {Number} with some padding text", i);
            }
        }

        var rolled = path + Constants.LogRollSuffix;
        Assert.True(File.Exists(rolled));
        Assert.True(new FileInfo(path).Length <= 200);
        Assert.Contains("info", File.ReadAllText(path));
        Assert.Contains("line number 9", File.ReadAllText(path));
        Assert.Contains("line number", File.ReadAllText(rolled));
    }

    [Fact]
    public void FileLog_ReplacesOldRolledFile()
    {
        var path = Path.Combine(_dir, Constants.LogFileName);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path + Constants.LogRollSuffix, "old rolled text");
        File.WriteAllText(path, new string('x', 150));
        using (var provider = new FileLogProvider(path, 200))
        {
            provider.CreateLogger("Test").LogInformation("a new line that needs more room than is left");
        }

        Assert.DoesNotContain("old rolled text", File.ReadAllText(path + Constants.LogRollSuffix));
        Assert.StartsWith("xxx", File.ReadAllText(path + Constants.LogRollSuffix));
    }

    [Fact]
    public void FileLog_UnusablePath_NeverThrows()
    {
        using var provider = new FileLogProvider(Path.Combine(_dir, "bad\0folder", Constants.LogFileName), 200);

        provider.CreateLogger("Test").LogInformation("still fine");
    }

    [Fact]
    public void FileLog_FormatterThrows_NeverThrows()
    {
        using var provider = new FileLogProvider(Path.Combine(_dir, Constants.LogFileName), 200);

        provider.CreateLogger("Test").Log(LogLevel.Information, new EventId(1), "state", null, (_, _) => throw new InvalidOperationException());
    }

    [Fact]
    public void FileLog_AddTo_WritesTheLogFileInTheDataFolder()
    {
        using (var factory = LoggerFactory.Create(b => FileLog.AddTo(b, _dir)))
        {
            factory.CreateLogger("Test").LogWarning("hello");
        }

        Assert.Contains("warning: Test: hello", File.ReadAllText(Path.Combine(_dir, "after-hours-decline.log")));
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void FileLog_IsPrivateOnUnix()
    {
        var path = Path.Combine(_dir, Constants.LogFileName);
        using (var provider = new FileLogProvider(path, 200))
        {
            provider.CreateLogger("Test").LogInformation("hello");
        }

        Assert.Equal(Constants.PrivateFileMode, File.GetUnixFileMode(path));
    }
}
