using System.Runtime.Versioning;
using AfterHoursDecline.Running;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class FirstRunMarkerTests : IDisposable
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 7, 17, 0, 30);

    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "ahd-marker-tests", Guid.NewGuid().ToString("N"));

    private string MarkerPath => Path.Combine(_dataDir, "first-run.txt");

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, true);
        }
    }

    [Fact]
    public void GetOrCreate_NoFile_WritesNowAsIsoInstantAndReturnsIt()
    {
        var marker = new FirstRunMarker(_dataDir);

        var first = marker.GetOrCreate(Now);

        Assert.Equal(Now, first);
        Assert.Equal("2026-12-07T17:00:30Z", File.ReadAllText(MarkerPath).Trim());
    }

    [Fact]
    public void GetOrCreate_FileExists_ReturnsStoredTimeAndKeepsIt()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "2026-11-01T08:00:00Z\n");
        var marker = new FirstRunMarker(_dataDir);

        var first = marker.GetOrCreate(Now);

        Assert.Equal(Instant.FromUtc(2026, 11, 1, 8, 0), first);
        Assert.Equal("2026-11-01T08:00:00Z\n", File.ReadAllText(MarkerPath));
    }

    [Fact]
    public void GetOrCreate_NoFile_LeavesOnlyTheMarker()
    {
        new FirstRunMarker(_dataDir).GetOrCreate(Now);

        Assert.Equal([MarkerPath], Directory.GetFileSystemEntries(_dataDir));
    }

    [Fact]
    public void GetOrCreate_AnotherWriterHoldsTheOldTempName_StillWritesTheMarker()
    {
        Directory.CreateDirectory(_dataDir);
        var otherTemp = MarkerPath + ".tmp";
        using (var other = new FileStream(otherTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            Assert.Equal(Now, new FirstRunMarker(_dataDir).GetOrCreate(Now));
        }

        Assert.Equal("2026-12-07T17:00:30Z", File.ReadAllText(MarkerPath).Trim());
        Assert.Equal([MarkerPath, otherTemp], Directory.GetFiles(_dataDir).Order());
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void GetOrCreate_OnUnix_KeepsFolderAndMarkerPrivate()
    {
        new FirstRunMarker(_dataDir).GetOrCreate(Now);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_dataDir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(MarkerPath));
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Read_OnUnix_MakesAnExistingMarkerPrivate()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "2026-11-01T08:00:00Z");
        File.SetUnixFileMode(MarkerPath, (UnixFileMode)0b110_100_100);

        new FirstRunMarker(_dataDir).Read();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(MarkerPath));
    }

    [Fact]
    public void GetOrCreate_SecondCallLater_ReturnsFirstTime()
    {
        var marker = new FirstRunMarker(_dataDir);
        marker.GetOrCreate(Now);

        Assert.Equal(Now, new FirstRunMarker(_dataDir).GetOrCreate(Now + Duration.FromDays(3)));
    }

    [Fact]
    public void Read_NoFile_ReturnsNullAndCreatesNothing()
    {
        var marker = new FirstRunMarker(_dataDir);

        Assert.Null(marker.Read());
        Assert.False(Directory.Exists(_dataDir));
    }

    [Fact]
    public void Read_FileExists_ReturnsStoredTime()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "2026-11-01T08:00:00Z");

        Assert.Equal(Instant.FromUtc(2026, 11, 1, 8, 0), new FirstRunMarker(_dataDir).Read());
    }

    [Fact]
    public void GetOrCreate_UnreadableFile_ThrowsOwnerFacingErrorAndKeepsFile()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "yesterday");
        var marker = new FirstRunMarker(_dataDir);

        var ex = Assert.Throws<DeclineConfigurationException>(() => marker.GetOrCreate(Now));
        Assert.Contains("first-run.txt", ex.Message);
        Assert.Equal("yesterday", File.ReadAllText(MarkerPath));
    }

    [Fact]
    public void Delete_FileExists_DeletesItAndReturnsTrue()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "2026-11-01T08:00:00Z");

        Assert.True(new FirstRunMarker(_dataDir).Delete());
        Assert.False(File.Exists(MarkerPath));
    }

    [Fact]
    public void Delete_NoFile_ReturnsFalse()
    {
        Assert.False(new FirstRunMarker(_dataDir).Delete());
        Assert.False(Directory.Exists(_dataDir));
    }
}
