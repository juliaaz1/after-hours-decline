using AfterHoursDecline.Running;
using AfterHoursDecline.Window;

namespace AfterHoursDecline.Tests;

public sealed class StatusTextTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 15, 30, 0, DateTimeKind.Utc);

    private static RunStatus Status(
        DateTime? checkedAt = null, bool ok = true, string? error = null, string? signIn = null, string? settingsError = null, int poll = 15) =>
        new(
            (checkedAt ?? Now.AddMinutes(-3)).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), ok, 0, 0, 0, 0, error, poll, 1, signIn, settingsError);

    [Fact]
    public void Running_GivesMinutesSinceTheLastCheck()
    {
        Assert.Equal("Running. Last checked 3 minutes ago.", StatusText.ForStatus(Status(), running: true, Now));
    }

    [Fact]
    public void Running_OneMinute_IsSingular()
    {
        Assert.Equal("Running. Last checked 1 minute ago.", StatusText.ForStatus(Status(Now.AddSeconds(-90)), running: true, Now));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(59)]
    public void Running_UnderAMinute_SaysLessThanAMinute(int secondsAgo)
    {
        Assert.Equal(
            "Running. Last checked less than a minute ago.",
            StatusText.ForStatus(Status(Now.AddSeconds(-secondsAgo)), running: true, Now));
    }

    [Fact]
    public void Running_NoStatus_WaitsForTheFirstCheck()
    {
        Assert.Equal("Running. Waiting for the first check.", StatusText.ForStatus(null, running: true, Now));
    }

    [Fact]
    public void NotRunning_IsStopped()
    {
        Assert.Equal("Stopped.", StatusText.ForStatus(Status(), running: false, Now));
        Assert.Equal("Stopped.", StatusText.ForStatus(null, running: false, Now));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("missing")]
    [InlineData("mismatch")]
    public void SignInProblem_AsksToSignInAgain(string signIn)
    {
        var text = StatusText.ForStatus(Status(ok: false, error: "x", signIn: signIn), running: true, Now);

        Assert.Equal("The sign-in has expired. Sign in again on the Account page.", text);
    }

    [Fact]
    public void SettingsError_NamesTheError()
    {
        var text = StatusText.ForStatus(Status(settingsError: "horizonDays is 99"), running: true, Now);

        Assert.Equal("Settings don't load: horizonDays is 99", text);
    }

    [Fact]
    public void FailedCheck_NamesTheError()
    {
        var text = StatusText.ForStatus(Status(ok: false, error: "ODataError 403 Forbidden"), running: true, Now);

        Assert.Equal("The last check failed: ODataError 403 Forbidden", text);
    }

    [Fact]
    public void FailedCheck_NoError_SaysSomeAnswersWereNotSent()
    {
        var text = StatusText.ForStatus(Status(ok: false), running: true, Now);

        Assert.Equal("The last check failed: some answers were not sent.", text);
    }

    [Theory]
    [InlineData(29, "running")]
    [InlineData(31, "attention")]
    public void Stale_IsMeasuredInTwoPolls(int minutesAgo, string state)
    {
        var line = StatusText.Line(Status(Now.AddMinutes(-minutesAgo), poll: 15), running: true, Now);

        Assert.Equal(state, line.State);
    }

    [Fact]
    public void StatusText_RunningButStale_SaysNoCheckFinished()
    {
        var line = StatusText.Line(Status(Now.AddMinutes(-31).AddSeconds(-20), poll: 15), running: true, Now);

        Assert.Equal("attention", line.State);
        Assert.Equal("Running. No check has finished in 31 minutes.", line.Text);
        Assert.Equal("Stopped.", StatusText.ForStatus(Status(Now.AddMinutes(-31)), running: false, Now));
    }

    [Fact]
    public void Stale_ShortPoll_StillAllowsFiveMinutes()
    {
        Assert.Equal("running", StatusText.Line(Status(Now.AddMinutes(-4), poll: 1), running: true, Now).State);
        Assert.Equal("attention", StatusText.Line(Status(Now.AddMinutes(-6), poll: 1), running: true, Now).State);
    }

    [Fact]
    public void States_MatchTheSentences()
    {
        Assert.Equal("attention", StatusText.Line(Status(ok: false, signIn: "expired"), true, Now).State);
        Assert.Equal("failed", StatusText.Line(Status(settingsError: "x"), true, Now).State);
        Assert.Equal("failed", StatusText.Line(Status(ok: false, error: "x"), true, Now).State);
        Assert.Equal("running", StatusText.Line(null, true, Now).State);
        Assert.Equal("stopped", StatusText.Line(Status(), false, Now).State);
    }
}
