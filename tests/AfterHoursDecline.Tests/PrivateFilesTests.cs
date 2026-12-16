using System.Runtime.Versioning;
using AfterHoursDecline.Security;

namespace AfterHoursDecline.Tests;

public sealed class PrivateFilesTests : IDisposable
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "ahd-private-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, true);
        }
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void MakePrivate_OnUnix_FileGoneBeforeTheModeIsSet_DoesNotThrow()
    {
        Directory.CreateDirectory(_dataDir);
        var link = Path.Combine(_dataDir, "first-run.txt");
        File.CreateSymbolicLink(link, Path.Combine(_dataDir, "missing.txt"));
        Assert.True(File.Exists(link));

        PrivateFiles.MakePrivate(link);

        Assert.False(File.Exists(Path.Combine(_dataDir, "missing.txt")));
    }

    [Fact]
    public void WriteAtomically_TargetHeldOpen_RetriesThenSucceeds()
    {
        Directory.CreateDirectory(_dataDir);
        var target = Path.Combine(_dataDir, "target.bin");
        File.WriteAllText(target, "old");
        var holder = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = new List<TimeSpan>();

        try
        {
            var written = PrivateFiles.WriteAtomically(
                target,
                stream => stream.Write("new"u8),
                _ => true,
                span =>
                {
                    waits.Add(span);
                    holder.Dispose();
                });

            Assert.True(written);
        }
        finally
        {
            holder.Dispose();
        }
        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(_dataDir));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal([TimeSpan.FromMilliseconds(Constants.ReplaceFileRetryMilliseconds)], waits);
        }
    }

    [Fact]
    public void WriteAtomically_BeforeMoveFalse_LeavesTargetAndNoTemp()
    {
        Directory.CreateDirectory(_dataDir);
        var target = Path.Combine(_dataDir, "target.bin");
        File.WriteAllText(target, "old");
        string? seen = null;

        var written = PrivateFiles.WriteAtomically(target, stream => stream.Write("new"u8), temp =>
        {
            seen = temp;
            return false;
        });

        Assert.False(written);
        Assert.NotNull(seen);
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal([target], Directory.GetFiles(_dataDir));
    }

    [Fact]
    public void WriteAtomically_NewFileInNewFolder_CreatesBoth()
    {
        var target = Path.Combine(_dataDir, "inner", "target.bin");

        PrivateFiles.WriteAtomically(target, stream => stream.Write("text"u8));

        Assert.Equal("text", File.ReadAllText(target));
    }

    [Fact]
    public void WriteAtomically_HeldThroughoutAttempts_ThrowsAfterTheLastTry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        Directory.CreateDirectory(_dataDir);
        var target = Path.Combine(_dataDir, "target.bin");
        File.WriteAllText(target, "old");
        using var holder = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = 0;

        Assert.ThrowsAny<IOException>(() =>
            PrivateFiles.WriteAtomically(target, stream => stream.Write("new"u8), _ => true, _ => waits++));

        Assert.Equal(Constants.ReplaceFileAttempts - 1, waits);
        Assert.Equal([target], Directory.GetFiles(_dataDir));
    }
}
