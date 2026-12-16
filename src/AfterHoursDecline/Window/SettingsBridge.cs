using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AfterHoursDecline.Auth;
using AfterHoursDecline.Running;
using AfterHoursDecline.Security;
using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace AfterHoursDecline.Window;

// Answers the settings page's messages. Each request is JSON {id, type, ...}; each reply is {id, ok, error?, ...}.
// processEnv reads this computer's environment variables. nonce is the value the page was served with; requests without it
// are refused. openUrl opens a web address in the default browser. startWait is how long start waits to see the service run,
// counted in polls; pollWait waits between polls.
internal sealed class SettingsBridge(
    BridgePaths paths,
    TimeProvider time,
    SignInCoordinator signIns,
    IServiceControl service,
    TokenStoreFactory stores,
    WindowPreview preview,
    Func<string, string?> processEnv,
    string nonce,
    Action<string> openUrl,
    ILogger<SettingsBridge> logger,
    TimeSpan? startWait = null,
    Func<TimeSpan, CancellationToken, Task>? pollWait = null)
{
    private static readonly InstantPattern StatusTime = InstantPattern.CreateWithInvariantCulture(Constants.StatusTimeFormat);
    private static readonly TimeSpan StartPoll = TimeSpan.FromMilliseconds(BridgeConstants.StartPollMilliseconds);

    private readonly ILogger<SettingsBridge> _logger = logger;
    private readonly int _startPolls =
        (int)Math.Ceiling((startWait ?? TimeSpan.FromMilliseconds(BridgeConstants.StartWaitMilliseconds)) / StartPoll);
    private readonly Func<TimeSpan, CancellationToken, Task> _pollWait = pollWait ?? ((wait, ct) => Task.Delay(wait, ct));
    private readonly Lock _gate = new();
    private Instant? _stillStartingAt;
    private int _signInsOpen;
    private int _previewsOpen;
    private volatile bool _dirty;

    // True while the page reports changes that are not saved.
    public bool HasUnsavedChanges => _dirty;

    public async Task<string> HandleAsync(string requestJson, CancellationToken ct)
    {
        BridgeRequest? request;
        try
        {
            request = JsonSerializer.Deserialize(requestJson, BridgeJsonContext.Default.BridgeRequest);
        }
        catch (JsonException)
        {
            request = null;
        }
        var reply = request is null ? Failed(BridgeConstants.BadRequest)
            : !BridgeNonce.Matches(nonce, request.Nonce) ? Failed(BridgeConstants.NotFromThePage)
            : await AnswerAsync(request, ct);
        reply.Id = request?.Id;
        return JsonSerializer.Serialize(reply, BridgeJsonContext.Default.BridgeReply);
    }

    private async Task<BridgeReply> AnswerAsync(BridgeRequest request, CancellationToken ct)
    {
        try
        {
            return request.Type switch
            {
                WindowConstants.MessageTypeReady => new BridgeReply { Ok = true, Type = BridgeConstants.ReplyHello },
                WindowConstants.MessageTypeDone => new BridgeReply { Ok = true },
                BridgeConstants.TypeOpen => Open(),
                BridgeConstants.TypeValidate => Validate(request),
                BridgeConstants.TypeSave => Save(request),
                BridgeConstants.TypeStartFromDefaults => StartFromDefaults(),
                BridgeConstants.TypeStatus => Status(),
                BridgeConstants.TypeAccount => Account(),
                BridgeConstants.TypeSignIn => await SignInAsync(ct),
                BridgeConstants.TypeCancelSignIn => new BridgeReply { Ok = true, Cancelled = signIns.Cancel() },
                BridgeConstants.TypeSignOut => await SignOutAsync(),
                BridgeConstants.TypeBackground => Background(),
                BridgeConstants.TypeSetBackground => await SetBackgroundAsync(request, ct),
                BridgeConstants.TypeStart => await StartAsync(ct),
                BridgeConstants.TypeStop => Stop(),
                BridgeConstants.TypePreview => await PreviewAsync(request, ct),
                BridgeConstants.TypeOpenHelp => OpenHelp(),
                WindowConstants.MessageTypeDirty => SetDirty(request),
                WindowConstants.MessageTypeClose => SetDirty(false),
                _ => Failed(BridgeConstants.UnknownRequest)
            };
        }
        catch (Exception ex)
        {
            var reason = ErrorText.Describe(ex);
            _logger.LogWarning(BridgeConstants.RequestFailed, request.Type, reason);
            return Failed(reason);
        }
    }

    private BridgeReply Open()
    {
        var opened = SettingsFile.Open(paths.SettingsFile);
        return new BridgeReply
        {
            Ok = true,
            Document = opened.Document,
            Errors = FieldErrors.From(opened.Errors),
            HasOwnComments = opened.HasOwnComments,
            Exists = opened.Exists,
            LastWrite = Ticks(opened.LastWrite),
            Paths = new FilePaths(paths.SettingsFile, paths.DataFolder)
        };
    }

    // The settings the document gives when it has no errors. Else the errors, at their fields.
    private sealed record Validated(DeclineSettings? Settings, List<FieldError> Errors);

    private BridgeReply Validate(BridgeRequest request) =>
        request.Document is { } document ? new BridgeReply { Ok = true, Errors = ValidateDocument(document).Errors } : Failed(BridgeConstants.BadRequest);

    private Validated ValidateDocument(SettingsDocument document)
    {
        DeclineSettings settings;
        try
        {
            settings = SettingsLoader.Load(paths.SettingsFile, SettingsWriter.ToYaml(document));
        }
        catch (SettingsException ex)
        {
            return new Validated(null, FieldErrors.From(ex.Errors));
        }
        var errors = ConnectionErrors(settings);
        return new Validated(errors.Count == 0 ? settings : null, errors);
    }

    // The app ID the service would find missing at its start, at its field. Checked in the environment the service gets.
    private List<FieldError> ConnectionErrors(DeclineSettings settings)
    {
        var serviceEnv = ServiceEnvironmentOrWindow();
        if (!string.IsNullOrWhiteSpace(EffectiveEnvironment.Create(serviceEnv.Get, settings.Connection)(Constants.MsClientIdEnv)))
        {
            return [];
        }
        return [new FieldError(BridgeConstants.MicrosoftAppIdPath, OnlyInWindowText(Constants.MsClientIdEnv, serviceEnv) ?? BridgeConstants.MicrosoftAppIdNeeded)];
    }

    // The words for a variable the service doesn't get but this window has, or null when that isn't the case.
    private string? OnlyInWindowText(string variable, ServiceEnvironment serviceEnv) =>
        serviceEnv.Source == ServiceEnvironmentSource.Window || string.IsNullOrWhiteSpace(processEnv(variable))
            ? null
            : string.Format(
                serviceEnv.Source == ServiceEnvironmentSource.Entry ? EnvironmentText.NotInEntry : EnvironmentText.NotSavedForUser, variable);

    // The environment the service gets, or this window's when that can't be read.
    private ServiceEnvironment ServiceEnvironmentOrWindow()
    {
        try
        {
            return service.ReadServiceEnvironment() ?? new ServiceEnvironment(processEnv, ServiceEnvironmentSource.Window);
        }
        catch (Exception)
        {
            return new ServiceEnvironment(processEnv, ServiceEnvironmentSource.Window);
        }
    }

    private BridgeReply Save(BridgeRequest request)
    {
        if (request.Document is not { } document
            || !long.TryParse(request.ExpectedLastWrite, NumberStyles.None, CultureInfo.InvariantCulture, out var expected))
        {
            return Failed(BridgeConstants.BadRequest);
        }
        var saved = SettingsFile.Save(paths.SettingsFile, document, expected);
        return new BridgeReply
        {
            Ok = true,
            Saved = saved.Saved,
            ChangedOnDisk = saved.ChangedOnDisk,
            Errors = FieldErrors.From(saved.Errors),
            LastWrite = Ticks(saved.NewLastWrite)
        };
    }

    // Stops a running service, then writes the defaults.
    private BridgeReply StartFromDefaults()
    {
        var wasRunning = IsRunningOrFalse();
        if (wasRunning && !service.TryStop())
        {
            return new BridgeReply { Ok = false, Error = BridgeConstants.DefaultsNotWritten, Running = true };
        }
        bool? stopped = wasRunning ? true : null;
        var saved = SettingsFile.StartFromDefaults(paths.SettingsFile);
        if (!saved.Saved)
        {
            return new BridgeReply
            {
                Ok = true, Saved = false, Stopped = stopped, Errors = FieldErrors.From(saved.Errors), LastWrite = Ticks(saved.NewLastWrite)
            };
        }
        var reply = Open();
        reply.Saved = true;
        reply.Stopped = stopped;
        return reply;
    }

    private BridgeReply Status()
    {
        var running = IsRunningOrFalse();
        var status = SeenFromWindow(ReadStatusOrNull());
        var line = StatusText.Line(status, running, time.GetUtcNow().UtcDateTime);
        return new BridgeReply
        {
            Ok = true,
            State = line.State,
            Text = line.Text,
            LastCheckUtc = status?.LastCheckUtc,
            Declined = status?.Declined,
            Tentative = status?.Tentative,
            LeftAlone = status?.LeftAlone,
            Failed = status?.Failed,
            PollMinutes = status?.PollMinutes,
            Hours = status?.WorkingHours,
            SignIn = status?.SignIn,
            BackgroundOn = !running && !Starting() && EnabledHereOrFalse() ? true : null,
            FolderError = service.DataFolderProblem(),
            DataFolder = paths.ServiceDataFolder
        };
    }

    // The status without a sign-in problem the saved sign-in has answered since the check that found it.
    private RunStatus? SeenFromWindow(RunStatus? status) =>
        status?.SignIn is not null && SignedInSince(ReadSavedSignIn(), status)
            ? status with { SignIn = null, Ok = true, Error = null }
            : status;

    private static bool SignedInSince(SavedMicrosoftSignIn? saved, RunStatus status) =>
        saved?.SavedAtUtc is { } savedAt
        && ParseTime(status.LastCheckUtc) is { } checkedAt
        && Instant.FromDateTimeUtc(DateTime.SpecifyKind(savedAt, DateTimeKind.Utc)) > checkedAt;

    // The saved sign-in, or null when there is none or it can't be read.
    private SavedMicrosoftSignIn? ReadSavedSignIn()
    {
        try
        {
            return SavedMicrosoftSignIn.Parse(stores.Open(MicrosoftSignIn.TokenItemName).Read());
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or DeclineConfigurationException)
        {
            return null;
        }
    }

    private BridgeReply Account()
    {
        var protection = stores.Protection;
        var saved = ReadSavedSignIn();
        var status = ReadStatusOrNull();
        return new BridgeReply
        {
            Ok = true,
            Username = saved?.Username,
            Protection = protection,
            SignedIn = saved?.HasAccount == true,
            Personal = saved?.HasAccount == true ? saved.IsPersonal : null,
            SignIn = SignInProblem(saved, status),
            HoursReadAtUtc = status?.WorkingHours?.ReadAtUtc,
            ConnectionEnvironment = ConnectionEnvironment()
        };
    }

    // missing, mismatch or what the last check found, when the saved sign-in can't be used. Else null.
    private string? SignInProblem(SavedMicrosoftSignIn? saved, RunStatus? status)
    {
        if (saved?.HasAccount != true)
        {
            return Constants.SignInMissingStatus;
        }
        var env = EffectiveEnvironment.Create(processEnv, SettingsFile.SavedConnection(paths.SettingsFile));
        if (!saved.Fits(env(Constants.MsClientIdEnv), MicrosoftSignIn.ResolveTenant(env)))
        {
            return Constants.SignInMismatchStatus;
        }
        return status?.SignIn is not null && !SignedInSince(saved, status) ? status.SignIn : null;
    }

    // The connection values set by environment variables the service gets.
    private List<EnvironmentValue> ConnectionEnvironment()
    {
        var serviceEnv = ServiceEnvironmentOrWindow().Get;
        return BridgeConstants.ConnectionVariables
            .Where(v => !string.IsNullOrWhiteSpace(serviceEnv(v.Variable)))
            .Select(v => v with { Value = serviceEnv(v.Variable)!.Trim() })
            .ToList();
    }

    private static Instant? ParseTime(string? text) =>
        text is not null && StatusTime.Parse(text) is { Success: true } parsed ? parsed.Value : null;

    // A status file or lock that can't be read counts as no status and not running.
    private RunStatus? ReadStatusOrNull()
    {
        try
        {
            return service.ReadStatus();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool EnabledHereOrFalse()
    {
        try
        {
            return service.ReadBackground().EnabledHere;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool IsRunningOrFalse()
    {
        try
        {
            return service.IsRunning();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private Task<BridgeReply> SignInAsync(CancellationToken ct) =>
        WhileNoPreviewAsync(async () => await signIns.SignInAsync(ct) switch
        {
            SignInOutcome.SignedIn => new BridgeReply { Ok = true },
            SignInOutcome.Busy => Failed(BridgeConstants.SignInBusy),
            SignInOutcome.TimedOut => Failed(string.Format(
                CultureInfo.InvariantCulture, BridgeConstants.SignInTimedOut, BridgeConstants.SignInTimeoutMinutes)),
            _ => new BridgeReply { Ok = false, Error = BridgeConstants.SignInCancelled, Cancelled = true }
        });

    private Task<BridgeReply> SignOutAsync() =>
        WhileNoPreviewAsync(async () => await signIns.SignOutAsync() ? new BridgeReply { Ok = true } : Failed(BridgeConstants.SignInBusy));

    // Runs a sign-in or sign-out, or refuses it while a preview runs.
    private async Task<BridgeReply> WhileNoPreviewAsync(Func<Task<BridgeReply>> change)
    {
        lock (_gate)
        {
            if (_previewsOpen > 0)
            {
                return Failed(BridgeConstants.PreviewBusy);
            }
            _signInsOpen++;
        }
        try
        {
            return await change();
        }
        finally
        {
            lock (_gate)
            {
                _signInsOpen--;
            }
        }
    }

    // Refused while a sign-in or sign-out runs.
    private async Task<BridgeReply> PreviewAsync(BridgeRequest request, CancellationToken ct)
    {
        if (request.Document is not { } document)
        {
            return Failed(BridgeConstants.BadRequest);
        }
        var validated = ValidateDocument(document);
        if (validated.Settings is not { } settings)
        {
            return new BridgeReply { Ok = true, Errors = validated.Errors };
        }
        lock (_gate)
        {
            if (_signInsOpen > 0)
            {
                return Failed(BridgeConstants.SignInInProgress);
            }
            _previewsOpen++;
        }
        try
        {
            return await preview.RunAsync(settings, ct) is { } result ? Previewed(result) : Failed(BridgeConstants.PreviewBusy);
        }
        finally
        {
            lock (_gate)
            {
                _previewsOpen--;
            }
        }
    }

    private static BridgeReply Previewed(PreviewResult result) =>
        new()
        {
            Ok = true,
            CheckedAtUtc = result.CheckedAtUtc,
            HorizonDays = result.HorizonDays,
            NeedAnswer = result.NeedAnswer,
            WouldAnswer = result.WouldAnswer,
            Cap = result.Cap,
            OverCap = result.OverCap,
            Rows = result.Rows.Select(row => new PreviewRowView(
                StatusHours.FormatUtc(row.Start),
                row.AllDay,
                row.Subject,
                row.Organizer,
                row.Series,
                row.Action.ToString(),
                row.Reason.ToString(),
                row.Day,
                row.Time)).ToList(),
            Hours = result.Hours,
            Problem = result.Problem,
            SignIn = result.SignIn is { } failure ? StatusReporter.SignInStatus(failure) : null
        };

    private BridgeReply OpenHelp()
    {
        openUrl(Constants.WorkingHoursHelpUrl);
        return new BridgeReply { Ok = true };
    }

    private BridgeReply Background()
    {
        var entry = service.ReadBackground();
        return new BridgeReply
        {
            Ok = true,
            Available = paths.SwitchUnavailableReason is null,
            StartAvailable = paths.BackgroundUnavailableReason is null,
            Reason = paths.SwitchUnavailableReason,
            Enabled = entry.Enabled,
            EnabledHere = entry.EnabledHere,
            OtherPath = entry.OtherPath,
            Running = IsRunningOrFalse()
        };
    }

    // Turning it on waits, as start does, for the service to run. That includes a service the system starts after
    // turning it on stopped the one that ran.
    private async Task<BridgeReply> SetBackgroundAsync(BridgeRequest request, CancellationToken ct)
    {
        if (request.Enabled is not { } enabled)
        {
            return Failed(BridgeConstants.BadRequest);
        }
        if (paths.SwitchUnavailableReason is { } reason)
        {
            return Failed(reason);
        }
        var started = Now();
        ILaunchedProcess? child;
        bool wasRunning;
        bool stoppedForSystem;
        try
        {
            lock (_gate)
            {
                wasRunning = IsRunningOrFalse();
                child = service.SetBackground(enabled);
                stoppedForSystem = enabled && wasRunning && !IsRunningOrFalse();
            }
        }
        catch (Exception ex) when (enabled && EnabledHereOrFalse())
        {
            var state = Background();
            state.Ok = false;
            state.Error = string.Format(BridgeConstants.BackgroundOnStartFailed, ErrorText.Describe(ex));
            return state;
        }
        catch (DeclineConfigurationException ex)
        {
            return Failed(ex.Message);
        }
        catch (Exception ex)
        {
            return Failed(string.Format(
                enabled ? BridgeConstants.BackgroundOnFailed : BridgeConstants.BackgroundOffFailed, ErrorText.Describe(ex)));
        }
        using (child)
        {
            if (enabled && (!wasRunning || stoppedForSystem) && await WaitForStartAsync(child, started, ct) == StartOutcome.StillStarting)
            {
                MarkStillStarting();
            }
        }
        return Background();
    }

    // Starts the service and waits a few seconds to see it run. A service that stops at once gives the reason it left in status.json.
    private async Task<BridgeReply> StartAsync(CancellationToken ct)
    {
        if (paths.BackgroundUnavailableReason is { } reason)
        {
            return Failed(reason);
        }
        var started = Now();
        ILaunchedProcess? child;
        lock (_gate)
        {
            if (service.IsRunning())
            {
                return new BridgeReply { Ok = true, Running = true };
            }
            child = service.Start();
        }
        using (child)
        {
            switch (await WaitForStartAsync(child, started, ct))
            {
                case StartOutcome.Running:
                    return new BridgeReply { Ok = true, Running = true };
                case StartOutcome.Stopped:
                    return new BridgeReply { Ok = false, Error = StoppedReason(started), Running = false };
                default:
                    MarkStillStarting();
                    return new BridgeReply { Ok = true };
            }
        }
    }

    private Instant Now() => Instant.FromDateTimeOffset(time.GetUtcNow());

    private void MarkStillStarting()
    {
        lock (_gate)
        {
            _stillStartingAt = Now();
        }
    }

    // True for StartingGraceSeconds after a start from this window replied that the service was still starting.
    private bool Starting()
    {
        lock (_gate)
        {
            return _stillStartingAt is { } at && Now() < at + Duration.FromSeconds(BridgeConstants.StartingGraceSeconds);
        }
    }

    // Waits until the service has checked since started, the started process ends, a service seen running stops, or the wait is over.
    private async Task<StartOutcome> WaitForStartAsync(ILaunchedProcess? child, Instant started, CancellationToken ct)
    {
        var seenRunning = false;
        for (var polls = 0; ; polls++)
        {
            var running = IsRunningOrFalse();
            if (child is { HasExited: true } || (seenRunning && !running))
            {
                return running ? StartOutcome.Running : StartOutcome.Stopped;
            }
            seenRunning |= running;
            if (running && CheckedSince(ReadStatusOrNull(), started))
            {
                return StartOutcome.Running;
            }
            if (polls >= _startPolls)
            {
                return running ? StartOutcome.Running : StartOutcome.StillStarting;
            }
            await _pollWait(StartPoll, ct);
        }
    }

    // Whether status was written by a check at or after started, with the saved settings in use.
    private static bool CheckedSince(RunStatus? status, Instant started) =>
        status is { SettingsError: null } && WrittenSince(status.LastCheckUtc, started);

    private static bool WrittenSince(string? text, Instant started) =>
        ParseTime(text) is { } at && at >= started - Duration.FromSeconds(BridgeConstants.StatusTimeSlackSeconds);

    // Why a service that was started at started stopped: a settings error or the error of a check, either written since then.
    private string StoppedReason(Instant started)
    {
        var status = ReadStatusOrNull();
        var reason =
            status?.SettingsError is { } settingsError && WrittenSince(status.SettingsErrorUtc, started) ? StatusText.ForSettingsError(settingsError)
            : status is { Ok: false } && WrittenSince(status.LastCheckUtc, started) ? StatusText.ForCheckError(status.Error)
            : null;
        return reason is null ? BridgeConstants.StoppedAfterStart : string.Format(BridgeConstants.StoppedAfterStartReason, reason);
    }

    private enum StartOutcome
    {
        Running,
        Stopped,
        StillStarting
    }

    private BridgeReply Stop()
    {
        if (!service.IsRunning())
        {
            return new BridgeReply { Ok = true, Running = false };
        }
        return service.TryStop()
            ? new BridgeReply { Ok = true, Running = false }
            : new BridgeReply { Ok = false, Error = BridgeConstants.StopFailed, Running = true };
    }

    private BridgeReply SetDirty(BridgeRequest request) =>
        request.Dirty is { } dirty ? SetDirty(dirty) : Failed(BridgeConstants.BadRequest);

    private BridgeReply SetDirty(bool dirty)
    {
        _dirty = dirty;
        return new BridgeReply { Ok = true };
    }

    private static string Ticks(long ticks) => ticks.ToString(CultureInfo.InvariantCulture);

    private static BridgeReply Failed(string error) => new() { Ok = false, Error = error };
}
