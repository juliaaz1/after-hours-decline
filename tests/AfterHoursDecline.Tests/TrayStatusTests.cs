using AfterHoursDecline.Running;
using AfterHoursDecline.Tray;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class TrayStatusTests
{
    private const int Pid = 4242;
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 13, 12, 0);

    private static RunStatus Status(
        bool ok = true, string? error = null, int processId = Pid, string? signIn = null, string lastCheck = "2026-12-13T11:58:00Z") =>
        new(lastCheck, ok, 0, 0, 0, 0, error, 5, processId, signIn);

    [Fact]
    public void For_NoStatus_SaysWaitingForTheFirstCheck()
    {
        var line = TrayStatus.For(null, null, Pid, Now);

        Assert.Equal("Running. Waiting for the first check.", line.Text);
        Assert.False(line.NeedsAttention);
    }

    [Fact]
    public void For_StatusFromAnotherProcess_IsIgnored()
    {
        var line = TrayStatus.For(Status(ok: false, error: "boom", processId: Pid + 1), null, Pid, Now);

        Assert.Equal("Running. Waiting for the first check.", line.Text);
        Assert.False(line.NeedsAttention);
    }

    [Fact]
    public void For_OkCheck_UsesTheWindowSentence()
    {
        var line = TrayStatus.For(Status(), null, Pid, Now);

        Assert.Equal("Running. Last checked 2 minutes ago.", line.Text);
        Assert.False(line.NeedsAttention);
    }

    [Fact]
    public void For_ExpiredSignIn_AsksToSignInAgain()
    {
        var line = TrayStatus.For(Status(ok: false, error: "x", signIn: "expired"), null, Pid, Now);

        Assert.Equal("The sign-in has expired. Sign in again on the Account page.", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_FailedCheck_NamesTheError()
    {
        var line = TrayStatus.For(Status(ok: false, error: "ODataError 403 Forbidden"), null, Pid, Now);

        Assert.Equal("The last check failed: ODataError 403 Forbidden", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_SettingsProblem_WinsOverTheCheck()
    {
        var line = TrayStatus.For(
            Status(ok: false, error: "boom"), new SettingsProblem("horizonDays is 99", "2026-12-13T11:59:00Z"), Pid, Now);

        Assert.Equal("Settings don't load: horizonDays is 99", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_CheckOlderThanTwoPolls_SaysNoCheckFinished()
    {
        var line = TrayStatus.For(Status(lastCheck: "2026-12-13T11:40:00Z"), null, Pid, Now);

        Assert.Equal("Running. No check has finished in 20 minutes.", line.Text);
        Assert.True(line.NeedsAttention);
    }

    [Fact]
    public void For_UnparseableLastCheck_SaysWaitingForTheFirstCheck()
    {
        var line = TrayStatus.For(Status(lastCheck: "soon"), null, Pid, Now);

        Assert.Equal("Running. Waiting for the first check.", line.Text);
        Assert.False(line.NeedsAttention);
    }

    [Fact]
    public void Wrap_BreaksAtSpacesWithinTheWidth()
    {
        var text = string.Join(' ', Enumerable.Range(0, 40).Select(i => "word" + i));

        var lines = TrayStatus.Wrap(text, 64);

        Assert.All(lines, line => Assert.True(line.Length <= 64));
        Assert.Equal(text, string.Join(' ', lines));
        var long70 = new string('x', 70);
        Assert.Equal([long70], TrayStatus.Wrap(long70, 64));
    }
}
