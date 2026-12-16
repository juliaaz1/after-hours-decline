using System.Diagnostics;
using AfterHoursDecline.Running;

namespace AfterHoursDecline.Tray;

// Starts the program's own exe with settings --hidden in workingDirectory, after letting it take the foreground.
internal sealed class SettingsOpener(
    string exePath, string workingDirectory, Func<string, string[], string, Process?> launch, Action allowForeground)
{
    public void Open()
    {
        allowForeground();
        launch(exePath, [Constants.CommandSettings, BackgroundConstants.HiddenFlag], workingDirectory)?.Dispose();
    }
}
