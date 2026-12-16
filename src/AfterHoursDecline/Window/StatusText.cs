using System.Globalization;
using AfterHoursDecline.Running;
using NodaTime;
using NodaTime.Text;

namespace AfterHoursDecline.Window;

// State is running, stopped, failed or attention. Text is the sentence for the status line.
internal sealed record StatusLine(string State, string Text);

// The service's status in the window's words.
internal static class StatusText
{
    private static readonly InstantPattern TimePattern = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat);

    public static string ForStatus(RunStatus? status, bool running, DateTime utcNow) => Line(status, running, utcNow).Text;

    // A stopped service gives Stopped. A running one gives its sign-in, settings or check problem, else attention with the
    // minutes since the last check when that check is older than two polls, else the minutes since the last check.
    public static StatusLine Line(RunStatus? status, bool running, DateTime utcNow)
    {
        if (!running)
        {
            return new StatusLine(BridgeConstants.StateStopped, BridgeConstants.StatusStopped);
        }
        if (status is null)
        {
            return new StatusLine(BridgeConstants.StateRunning, BridgeConstants.StatusRunningWaiting);
        }
        if (status.SignIn is not null)
        {
            return new StatusLine(BridgeConstants.StateAttention, BridgeConstants.StatusSignIn);
        }
        if (status.SettingsError is { } settingsError)
        {
            return new StatusLine(BridgeConstants.StateFailed, ForSettingsError(settingsError));
        }
        if (!status.Ok)
        {
            return new StatusLine(BridgeConstants.StateFailed, ForCheckError(status.Error));
        }
        if (TimePattern.Parse(status.LastCheckUtc) is not { Success: true } parsed)
        {
            return new StatusLine(BridgeConstants.StateRunning, BridgeConstants.StatusRunningWaiting);
        }
        var age = Instant.FromDateTimeUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)) - parsed.Value;
        var limit = Math.Max(
            BridgeConstants.StalePolls * (long)Math.Max(status.PollMinutes, Constants.MinPollMinutes), BridgeConstants.StaleMinimumMinutes);
        var minutes = Math.Max(0, (int)Math.Floor(age.TotalMinutes));
        if (age > Duration.FromMinutes(limit))
        {
            return new StatusLine(
                BridgeConstants.StateAttention,
                minutes == 1
                    ? BridgeConstants.StatusRunningStaleOneMinute
                    : string.Format(CultureInfo.InvariantCulture, BridgeConstants.StatusRunningStaleMinutes, minutes));
        }
        return new StatusLine(
            BridgeConstants.StateRunning,
            minutes switch
            {
                0 => BridgeConstants.StatusRunningUnderAMinute,
                1 => BridgeConstants.StatusRunningOneMinute,
                _ => string.Format(CultureInfo.InvariantCulture, BridgeConstants.StatusRunningMinutes, minutes)
            });
    }

    public static string ForSettingsError(string error) => string.Format(CultureInfo.InvariantCulture, BridgeConstants.StatusSettingsError, error);

    public static string ForCheckError(string? error) =>
        string.Format(CultureInfo.InvariantCulture, BridgeConstants.StatusCheckFailed, error ?? BridgeConstants.StatusSomeNotSent);
}
