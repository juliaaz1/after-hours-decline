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
}
