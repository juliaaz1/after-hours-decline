using System.Text.Json;
using System.Text.Json.Serialization;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Security;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace AfterHoursDecline.Running;

// SignIn is missing, expired or mismatch when the saved sign-in could not be used, else null. SettingsError says why the saved settings
// are not in use, or is null when they are. SettingsErrorUtc is when the service last tried the saved settings and they failed.
public sealed record RunStatus(
    string LastCheckUtc,
    bool Ok,
    int Declined,
    int Tentative,
    int LeftAlone,
    int Failed,
    string? Error,
    int PollMinutes,
    int ProcessId,
    string? SignIn = null,
    string? SettingsError = null,
    string? SettingsErrorUtc = null,
    StatusHours? WorkingHours = null);

// The working hours read from Outlook at ReadAtUtc. Days are ISO day names, Start and End are HH:mm and Zone is the IANA ID.
public sealed record StatusHours(string ReadAtUtc, string[] Days, string Start, string End, string Zone)
{
    private static readonly InstantPattern TimePattern = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat);
    private static readonly LocalTimePattern HourPattern = LocalTimePattern.CreateWithInvariantCulture(Constants.WorkingHoursTimeFormat);

    public static string FormatUtc(Instant instant) => TimePattern.Format(instant);

    public static StatusHours From(WorkingHours hours, Instant readAt) =>
        new(
            FormatUtc(readAt),
            hours.Days.Order().Select(day => day.ToString()).ToArray(),
            HourPattern.Format(hours.Start),
            HourPattern.Format(hours.End),
            hours.Zone.Id);
}

// Error says why the saved settings are not in use. AtUtc is when the service last tried them.
public sealed record SettingsProblem(string Error, string AtUtc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RunStatus))]
internal sealed partial class StatusJsonContext : JsonSerializerContext;

public static class StatusFile
{
    public static void Write(string dataDir, RunStatus status, ILogger logger)
    {
        try
        {
            PrivateFiles.WriteAtomically(
                Path.Combine(dataDir, Constants.StatusFileName),
                stream => JsonSerializer.Serialize(stream, status, StatusJsonContext.Default.RunStatus));
        }
        catch (Exception ex)
        {
            logger.LogWarning(Constants.StatusWriteFailed, ErrorText.Describe(ex));
        }
    }

    public static RunStatus? Read(string dataDir)
    {
        try
        {
            using var stream = new FileStream(
                Path.Combine(dataDir, Constants.StatusFileName), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(stream, StatusJsonContext.Default.RunStatus);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

public sealed class StatusReporter(
    string dataDir, int pollMinutes, IClock clock, ILogger logger, Func<SettingsProblem?>? settingsProblem = null)
{
    private static readonly InstantPattern TimePattern = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat);

    // A skipped run or a run with an answer that failed is not ok.
    public void Report(RunResult result) =>
        StatusFile.Write(
            dataDir,
            Build(
                !result.Skipped && result.Failed == 0, result.Declined, result.Tentative, result.LeftAlone, result.Failed,
                result.Problem, result.SignIn, result.Hours),
            logger);

    public void ReportFailure(Exception ex) =>
        StatusFile.Write(
            dataDir,
            Build(false, 0, 0, 0, 0, ErrorText.Describe(ex), (ex as DeclineConfigurationException)?.SignIn, null),
            logger);

    private RunStatus Build(
        bool ok, int declined, int tentative, int leftAlone, int failed, string? error, SignInFailure? signIn, WorkingHours? hours)
    {
        var now = clock.GetCurrentInstant();
        var problem = settingsProblem?.Invoke();
        var statusHours = hours is null ? StatusFile.Read(dataDir)?.WorkingHours : StatusHours.From(hours, now);
        return new(
            TimePattern.Format(now), ok, declined, tentative, leftAlone, failed, error, pollMinutes, Environment.ProcessId,
            signIn is { } failure ? SignInStatus(failure) : null, problem?.Error, problem?.AtUtc, statusHours);
    }

    internal static string SignInStatus(SignInFailure failure) => failure switch
    {
        SignInFailure.Expired => Constants.SignInExpiredStatus,
        SignInFailure.Mismatch => Constants.SignInMismatchStatus,
        _ => Constants.SignInMissingStatus
    };
}

public sealed class StatusReportingRunner(
    IServiceRunner inner, string dataDir, int pollMinutes, IClock clock, ILogger logger, Func<SettingsProblem?>? settingsProblem = null)
    : IServiceRunner
{
    private readonly StatusReporter _reporter = new(dataDir, pollMinutes, clock, logger, settingsProblem);

    public async Task<RunResult> RunPollAsync(CancellationToken ct)
    {
        RunResult result;
        try
        {
            result = await inner.RunPollAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _reporter.ReportFailure(ex);
            throw;
        }
        _reporter.Report(result);
        return result;
    }
}

// Keeps settingsError in status.json in step with whether the saved settings are in use.
public sealed class SettingsErrorStatus(string dataDir, IClock clock, ILogger logger)
{
    // Why the saved settings are not in use and when they were last tried, or null when they are in use.
    public SettingsProblem? Current { get; private set; }

    // Records the error with the current time. Writes status.json when the error changed. Null clears an error the file still holds.
    public void Report(string? error)
    {
        var now = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat).Format(clock.GetCurrentInstant());
        var changed = error != Current?.Error;
        Current = error is null ? null : new SettingsProblem(error, now);
        if (error is not null && !changed)
        {
            return;
        }
        var existing = StatusFile.Read(dataDir);
        if (error is null && existing?.SettingsError is null)
        {
            return;
        }
        var status = existing is null
            ? new RunStatus(now, false, 0, 0, 0, 0, null, Constants.DefaultPollMinutes, Environment.ProcessId, null, error, Current?.AtUtc)
            : existing with { SettingsError = error, SettingsErrorUtc = Current?.AtUtc };
        StatusFile.Write(dataDir, status, logger);
    }
}
