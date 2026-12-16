using AfterHoursDecline.Hours;
using AfterHoursDecline.Settings;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class WorkingHoursTests
{
    private static readonly DateTimeZone Pacific = DateTimeZoneProviders.Tzdb["America/Los_Angeles"];

    private static readonly IsoDayOfWeek[] Weekdays =
    [
        IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday
    ];

    private static WorkingHours NineToFive() =>
        new(new HashSet<IsoDayOfWeek>(Weekdays), new LocalTime(9, 0), new LocalTime(17, 0), Pacific);

    private static Instant At(int month, int day, int hour, int minute = 0) =>
        new LocalDateTime(2026, month, day, hour, minute).InZoneStrictly(Pacific).ToInstant();

    [Fact]
    public void Resolve_WindowsZoneName_MapsToIana()
    {
        Assert.Equal("America/Los_Angeles", WindowsZoneMapper.Resolve("Pacific Standard Time").Id);
        Assert.Equal("Europe/Berlin", WindowsZoneMapper.Resolve("W. Europe Standard Time").Id);
    }

    [Fact]
    public void Resolve_IanaZoneName_PassesThrough()
    {
        Assert.Equal("Europe/London", WindowsZoneMapper.Resolve("Europe/London").Id);
        Assert.Equal("UTC", WindowsZoneMapper.Resolve("UTC").Id);
    }

    [Theory]
    [InlineData("pacific standard time")]
    [InlineData("PACIFIC STANDARD TIME")]
    public void Resolve_WindowsZoneName_IgnoresCase(string name)
    {
        Assert.Equal("America/Los_Angeles", WindowsZoneMapper.Resolve(name).Id);
    }

    [Theory]
    [InlineData("tzone://Microsoft/Utc")]
    [InlineData("tzone://microsoft/utc")]
    public void Resolve_MicrosoftUtcName_IsUtc(string name)
    {
        Assert.Equal(DateTimeZone.Utc, WindowsZoneMapper.Resolve(name));
    }

    [Theory]
    [InlineData("Not A Real Zone")]
    [InlineData("tzone://Microsoft/Custom")]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_UnknownZone_ThrowsOwnerFacingError(string name)
    {
        var ex = Assert.Throws<DeclineConfigurationException>(() => WindowsZoneMapper.Resolve(name));

        Assert.Contains("Outlook working hours time zone", ex.Message);
    }

    [Fact]
    public void IsWorkingDay_UsesTheDaySet()
    {
        var hours = NineToFive();

        Assert.True(hours.IsWorkingDay(new LocalDate(2026, 12, 7)));
        Assert.False(hours.IsWorkingDay(new LocalDate(2026, 12, 12)));
    }

    [Fact]
    public void Contains_StartIsInsideAndEndIsOutside()
    {
        var hours = NineToFive();

        Assert.True(hours.Contains(At(12, 7, 9)));
        Assert.True(hours.Contains(At(12, 7, 16, 59)));
        Assert.False(hours.Contains(At(12, 7, 17)));
        Assert.False(hours.Contains(At(12, 7, 8, 59)));
        Assert.False(hours.Contains(At(12, 12, 10)));
    }

    [Fact]
    public void InsideDuration_CountsOnlyMinutesInTheWindow()
    {
        var hours = NineToFive();

        Assert.Equal(Duration.FromHours(1), hours.InsideDuration(At(12, 7, 10), At(12, 7, 11)));
        Assert.Equal(Duration.FromMinutes(30), hours.InsideDuration(At(12, 7, 16, 30), At(12, 7, 17, 30)));
        Assert.Equal(Duration.Zero, hours.InsideDuration(At(12, 12, 10), At(12, 12, 11)));
    }

    [Fact]
    public void InsideDuration_SpansSeveralDays()
    {
        var hours = NineToFive();

        Assert.Equal(Duration.FromHours(16), hours.InsideDuration(At(12, 10, 0), At(12, 13, 0)));
    }

    [Fact]
    public void Contains_EndBeforeStart_WindowRunsIntoNextDay()
    {
        var nights = NineToFive() with { Start = new LocalTime(22, 0), End = new LocalTime(6, 0) };

        Assert.True(nights.Contains(At(12, 7, 23)));
        Assert.True(nights.Contains(At(12, 8, 5)));
        Assert.True(nights.Contains(At(12, 12, 5)));
        Assert.False(nights.Contains(At(12, 7, 5)));
        Assert.False(nights.Contains(At(12, 8, 6)));
        Assert.False(nights.Contains(At(12, 12, 23)));
    }

    [Fact]
    public void InsideDuration_EndAtMidnight_RunsToEndOfDay()
    {
        var lateDays = NineToFive() with { End = LocalTime.Midnight };

        Assert.Equal(Duration.FromHours(1), lateDays.InsideDuration(At(12, 7, 23), At(12, 8, 0)));
        Assert.Equal(Duration.FromHours(1), lateDays.InsideDuration(At(12, 11, 23), At(12, 12, 1)));
    }

    [Fact]
    public void InsideDuration_DaylightSavingDay_KeepsLocalHours()
    {
        var everyDay = new WorkingHours(
            new HashSet<IsoDayOfWeek>(Enum.GetValues<IsoDayOfWeek>().Where(d => d != IsoDayOfWeek.None)),
            new LocalTime(8, 0),
            new LocalTime(17, 0),
            Pacific);

        Assert.Equal(Duration.FromHours(1), everyDay.InsideDuration(At(3, 8, 8), At(3, 8, 9)));
        Assert.Equal(Duration.FromHours(1), everyDay.InsideDuration(At(11, 1, 8), At(11, 1, 9)));
        Assert.Equal(Duration.FromHours(9), everyDay.InsideDuration(At(3, 8, 0), At(3, 9, 0)));
    }

    private static readonly UnavailableBlock Lunch = new(new HashSet<IsoDayOfWeek>(Weekdays), new LocalTime(12, 0), new LocalTime(13, 0));

    [Fact]
    public void Contains_InsideABlock_IsFalse()
    {
        var hours = NineToFive() with { Unavailable = [Lunch] };
        Assert.False(hours.Contains(At(12, 14, 12, 30)));
        Assert.True(hours.Contains(At(12, 14, 13, 0)));
        Assert.True(hours.Contains(At(12, 14, 11, 59)));
    }

    [Fact]
    public void InsideDuration_LeavesOutABlock()
    {
        var hours = NineToFive() with { Unavailable = [Lunch] };
        Assert.Equal(Duration.FromMinutes(60), hours.InsideDuration(At(12, 14, 11, 30), At(12, 14, 13, 30)));
    }

    [Fact]
    public void InsideDuration_OverlappingBlocks_SubtractOnce()
    {
        var late = new UnavailableBlock(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Monday }, new LocalTime(12, 30), new LocalTime(14, 0));
        var hours = NineToFive() with { Unavailable = [Lunch, late] };
        Assert.Equal(Duration.FromHours(6), hours.InsideDuration(At(12, 14, 9, 0), At(12, 14, 17, 0)));
    }

    [Fact]
    public void Block_ToEndOfDay_CutsTheRestOfTheDay()
    {
        var friday = new UnavailableBlock(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Friday }, new LocalTime(15, 0), null);
        var hours = NineToFive() with { Unavailable = [friday] };
        Assert.False(hours.Contains(At(12, 18, 16, 0)));
        Assert.True(hours.Contains(At(12, 17, 16, 0)));
    }

    [Fact]
    public void Block_EndingAtMidnight_RunsToTheEndOfTheDay()
    {
        var friday = new UnavailableBlock(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Friday }, new LocalTime(15, 0), LocalTime.Midnight);
        var hours = NineToFive() with { Unavailable = [friday] };
        Assert.False(hours.Contains(At(12, 18, 16, 0)));
        Assert.True(hours.Contains(At(12, 17, 16, 0)));
    }

    [Fact]
    public void OvernightHours_BlockCutsOnlyItsOwnDay()
    {
        var night = new WorkingHours(new HashSet<IsoDayOfWeek>(Weekdays), new LocalTime(22, 0), new LocalTime(6, 0), Pacific)
        {
            Unavailable = [new UnavailableBlock(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Tuesday }, new LocalTime(4, 0), new LocalTime(6, 0))]
        };
        Assert.False(night.Contains(At(12, 15, 5, 0)));
        Assert.True(night.Contains(At(12, 15, 3, 0)));
        Assert.True(night.Contains(At(12, 16, 5, 0)));
    }

    [Fact]
    public void OvernightHours_InsideDuration_LeavesOutTheBlockOnTheMorningSide()
    {
        var night = new WorkingHours(new HashSet<IsoDayOfWeek>(Weekdays), new LocalTime(22, 0), new LocalTime(6, 0), Pacific)
        {
            Unavailable = [new UnavailableBlock(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Tuesday }, new LocalTime(4, 0), new LocalTime(6, 0))]
        };
        Assert.Equal(Duration.FromHours(6), night.InsideDuration(At(12, 14, 22, 0), At(12, 15, 6, 0)));
    }

    [Fact]
    public void Block_OnADstChangeDay_DoesNotThrow()
    {
        var sunday = new UnavailableBlock(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Sunday }, new LocalTime(1, 30), new LocalTime(3, 30));
        var hours = new WorkingHours(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Sunday }, new LocalTime(0, 0), new LocalTime(6, 0), Pacific)
        {
            Unavailable = [sunday]
        };
        var start = new LocalDateTime(2026, 3, 8, 0, 0).InZoneStrictly(Pacific).ToInstant();
        var end = new LocalDateTime(2026, 3, 8, 6, 0).InZoneStrictly(Pacific).ToInstant();
        Assert.Equal(Duration.FromHours(4), hours.InsideDuration(start, end));
    }
}
