using AfterHoursDecline.Running;
using AfterHoursDecline.Window;
using NodaTime;

namespace AfterHoursDecline.Tray;

internal sealed record TrayStatusLine(string Text, bool NeedsAttention);

internal static class TrayStatus
{
    // The status line of this running process in the settings window's words. A status written by another process counts as
    // none. The settings problem held by this process wins over the status file. Any state but running needs attention.
    public static TrayStatusLine For(RunStatus? status, SettingsProblem? settings, int processId, Instant now)
    {
        if (settings is not null)
        {
            return new(StatusText.ForSettingsError(settings.Error), true);
        }
        if (status is not null && status.ProcessId != processId)
        {
            status = null;
        }
        var line = StatusText.Line(status, running: true, now.ToDateTimeUtc());
        return new(line.Text, line.State != BridgeConstants.StateRunning);
    }

    public static IReadOnlyList<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        var line = string.Empty;
        foreach (var word in text.Split(TrayConstants.WordSeparator))
        {
            if (line.Length == 0)
            {
                line = word;
            }
            else if (line.Length + 1 + word.Length <= width)
            {
                line += TrayConstants.WordSeparator + word;
            }
            else
            {
                lines.Add(line);
                line = word;
            }
        }
        lines.Add(line);
        return lines;
    }
}
