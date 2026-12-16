using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;
using NodaTime;

namespace AfterHoursDecline.Window;

// Runs one preview check at a time. run builds a runner from the settings and previews with it. A check that fails or takes
// longer than timeout gives a result with a Problem, as a run's failure does in status.json.
internal sealed class WindowPreview(
    Func<DeclineSettings, CancellationToken, Task<PreviewResult>> run, TimeProvider time, TimeSpan timeout)
{
    private readonly Lock _lock = new();
    private bool _busy;

    // Null while another check is running.
    public async Task<PreviewResult?> RunAsync(DeclineSettings settings, CancellationToken windowClosing)
    {
        lock (_lock)
        {
            if (_busy)
            {
                return null;
            }
            _busy = true;
        }
        try
        {
            using var timer = new CancellationTokenSource(timeout, time);
            using var open = CancellationTokenSource.CreateLinkedTokenSource(windowClosing, timer.Token);
            try
            {
                return await run(settings, open.Token);
            }
            catch (Exception ex) when (!windowClosing.IsCancellationRequested)
            {
                var problem = timer.IsCancellationRequested
                    ? string.Format(BridgeConstants.PreviewTimedOut, (int)timeout.TotalSeconds)
                    : ErrorText.Describe(ex);
                return Failed(settings, problem, (ex as DeclineConfigurationException)?.SignIn);
            }
        }
        finally
        {
            lock (_lock)
            {
                _busy = false;
            }
        }
    }

    private PreviewResult Failed(DeclineSettings settings, string problem, SignInFailure? signIn) =>
        new(
            StatusHours.FormatUtc(Instant.FromDateTimeOffset(time.GetUtcNow())),
            settings.HorizonDays,
            0,
            0,
            settings.MaxResponsesPerRun,
            false,
            [],
            null,
            problem,
            signIn);
}
