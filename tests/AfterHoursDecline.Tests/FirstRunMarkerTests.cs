using System.Runtime.Versioning;
using AfterHoursDecline.Running;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class FirstRunMarkerTests : IDisposable
{
    private const string Account = "uid1.utid";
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

        var first = marker.GetOrCreate(Now, Account);

        Assert.Equal(Now, first);
        Assert.Equal("2026-12-07T17:00:30Z uid1.utid", File.ReadAllText(MarkerPath));
    }

    [Fact]
    public void GetOrCreate_FileForTheSameAccount_ReturnsStoredTimeAndKeepsIt()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "2026-11-01T08:00:00Z uid1.utid\n");
        var marker = new FirstRunMarker(_dataDir);

        var first = marker.GetOrCreate(Now, Account);

        Assert.Equal(Instant.FromUtc(2026, 11, 1, 8, 0), first);
        Assert.Equal("2026-11-01T08:00:00Z uid1.utid\n", File.ReadAllText(MarkerPath));
    }

    [Theory]
    [InlineData("2026-11-01T08:00:00Z uid2.utid")]
    [InlineData("2026-11-01T08:00:00Z")]
    [InlineData("2026-11-01T08:00:00Z\n")]
    public void GetOrCreate_FileForAnotherAccountOrWithoutAnAccount_ReplacesItWithNow(string saved)
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, saved);

        var first = new FirstRunMarker(_dataDir).GetOrCreate(Now, Account);

        Assert.Equal(Now, first);
        Assert.Equal("2026-12-07T17:00:30Z uid1.utid", File.ReadAllText(MarkerPath));
        Assert.Equal([MarkerPath], Directory.GetFileSystemEntries(_dataDir));
    }

    [Fact]
    public void GetOrCreate_NoFile_LeavesOnlyTheMarker()
    {
        new FirstRunMarker(_dataDir).GetOrCreate(Now, Account);

        Assert.Equal([MarkerPath], Directory.GetFileSystemEntries(_dataDir));
    }

    [Fact]
    public void GetOrCreate_AnotherWriterHoldsTheOldTempName_StillWritesTheMarker()
    {
        Directory.CreateDirectory(_dataDir);
        var otherTemp = MarkerPath + ".tmp";
        using (var other = new FileStream(otherTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            Assert.Equal(Now, new FirstRunMarker(_dataDir).GetOrCreate(Now, Account));
        }

        Assert.Equal("2026-12-07T17:00:30Z uid1.utid", File.ReadAllText(MarkerPath));
        Assert.Equal([MarkerPath, otherTemp], Directory.GetFiles(_dataDir).Order());
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void GetOrCreate_OnUnix_KeepsFolderAndMarkerPrivate()
    {
        new FirstRunMarker(_dataDir).GetOrCreate(Now, Account);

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
        marker.GetOrCreate(Now, Account);

        Assert.Equal(Now, new FirstRunMarker(_dataDir).GetOrCreate(Now + Duration.FromDays(3), Account));
    }

    [Fact]
    public void Read_NoFile_ReturnsNullAndCreatesNothing()
    {
        var marker = new FirstRunMarker(_dataDir);

        Assert.Null(marker.Read());
        Assert.False(Directory.Exists(_dataDir));
    }

    [Fact]
    public void Read_FileExists_ReturnsStoredTimeAndAccount()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "2026-11-01T08:00:00Z uid1.utid\n");

        Assert.Equal(new FirstRun(Instant.FromUtc(2026, 11, 1, 8, 0), Account), new FirstRunMarker(_dataDir).Read());
    }

    [Fact]
    public void Read_OldFileWithOnlyATime_ReturnsTheTimeWithoutAnAccount()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "2026-11-01T08:00:00Z");

        Assert.Equal(new FirstRun(Instant.FromUtc(2026, 11, 1, 8, 0), null), new FirstRunMarker(_dataDir).Read());
    }

    [Theory]
    [InlineData("yesterday")]
    [InlineData("yesterday uid1.utid")]
    [InlineData("2026-11-01T08:00:00Z uid1.utid extra")]
    public void GetOrCreate_UnreadableFile_ThrowsOwnerFacingErrorAndKeepsFile(string saved)
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, saved);
        var marker = new FirstRunMarker(_dataDir);

        var ex = Assert.Throws<DeclineConfigurationException>(() => marker.GetOrCreate(Now, Account));
        Assert.Contains("first-run.txt", ex.Message);
        Assert.Equal(saved, File.ReadAllText(MarkerPath));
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
