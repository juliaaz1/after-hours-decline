using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging;

namespace AfterHoursDecline.Running;

// reportSettings is told why the saved settings are not in use, and null once they are. build throws
// DeclineConfigurationException or SettingsException when it can't make a runner, which counts as a failed start.
public sealed class ServiceLoop(
    Func<DeclineSettings, IServiceRunner> build,
    Func<string, DeclineSettings> load,
    string settingsPath,
    ILogger logger,
    Func<TimeSpan, CancellationToken, Task> delay,
    Action<string?>? reportSettings = null,
    CheckNow? checkNow = null)
{
    private readonly ILogger _logger = logger;
    private IServiceRunner? _runner;
    private int _pollMinutes = Constants.MinPollMinutes;
    private long _seenWriteTime;
    private string _loggedKey = string.Empty;
    private bool _retryBuild;

    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!StartChecked())
            {
                await delay(TimeSpan.FromMinutes(Constants.MinPollMinutes), ct);
            }
            reportSettings?.Invoke(null);
            while (!ct.IsCancellationRequested)
            {
                checkNow?.BeginCheck();
                try
                {
                    Reload();
                    await PollAsync(ct);
                }
                finally
                {
                    checkNow?.EndCheck();
                }
                await delay(TimeSpan.FromMinutes(_pollMinutes), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private bool StartChecked()
    {
        checkNow?.BeginCheck();
        try
        {
            return TryStart();
        }
        finally
        {
            checkNow?.EndCheck();
        }
    }

    private async Task PollAsync(CancellationToken ct)
    {
        try
        {
            await _runner!.RunPollAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError(Constants.RunFailedMessage, ErrorText.Describe(ex));
        }
    }

    // Loads and builds the settings. On failure, reports and logs why and returns false.
    private bool TryStart()
    {
        _seenWriteTime = SettingsFile.LastWriteOf(settingsPath);
        try
        {
            Apply(load(settingsPath));
            return true;
        }
        catch (Exception ex)
        {
            var reason = Describe(ex);
            reportSettings?.Invoke(reason);
            LogOnce(reason, () => _logger.LogError(BackgroundConstants.StartFailedMessage, Constants.MinPollMinutes, reason));
            return false;
        }
    }

    private void Apply(DeclineSettings settings)
    {
        _runner = build(settings);
        _pollMinutes = settings.PollMinutes;
    }

    // Loads and builds the settings when the file changed, and at every poll after a failure that was not a read failure.
    private void Reload()
    {
        var writeTime = SettingsFile.LastWriteOf(settingsPath);
        if (writeTime == _seenWriteTime && !_retryBuild)
        {
            return;
        }
        var previous = _seenWriteTime;
        _seenWriteTime = writeTime;
        try
        {
            Apply(load(settingsPath));
            _retryBuild = false;
            _loggedKey = string.Empty;
            reportSettings?.Invoke(null);
            _logger.LogInformation(Constants.SettingsReloadedMessage);
        }
        catch (SettingsException ex)
        {
            var reason = Describe(ex);
            if (ex.ReadFailed)
            {
                _seenWriteTime = previous;
            }
            else
            {
                _retryBuild = true;
                reportSettings?.Invoke(reason);
            }
            LogOnce(string.Join(Constants.LogOnceKeySeparator, writeTime, ex.ReadFailed, reason), () =>
            {
                foreach (var error in ex.Errors)
                {
                    _logger.LogError(Constants.SettingsNotReloadedError, error);
                }
            });
        }
        catch (Exception ex)
        {
            var reason = Describe(ex);
            _retryBuild = true;
            reportSettings?.Invoke(reason);
            LogOnce(string.Join(Constants.LogOnceKeySeparator, writeTime, reason),
                () => _logger.LogError(Constants.SettingsNotReloadedReason, reason));
        }
    }

    private static string Describe(Exception ex) =>
        ex is SettingsException settings ? string.Join(' ', settings.Errors) : ErrorText.Describe(ex);

    private void LogOnce(string key, Action log)
    {
        if (key == _loggedKey)
        {
            return;
        }
        _loggedKey = key;
        log();
    }
}
