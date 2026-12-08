using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace AfterHoursDecline.Running;

public sealed class DeclineRunner(
    IMailbox mailbox,
    InviteDecider decider,
    DeclineSettings settings,
    FirstRunMarker marker,
    IClock clock,
    TextWriter stdout,
    ILogger<DeclineRunner> logger) : IRunner
{
    private static readonly LocalDateTimePattern DateTimePattern =
        LocalDateTimePattern.CreateWithInvariantCulture(Constants.DryRunDateTimeFormat);
    private static readonly LocalDatePattern DatePattern =
        LocalDatePattern.CreateWithInvariantCulture(Constants.DryRunDateFormat);
    private static readonly LocalTimePattern TimePattern =
        LocalTimePattern.CreateWithInvariantCulture(Constants.WorkingHoursTimeFormat);

    private readonly ILogger<DeclineRunner> _logger = logger;

    internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (delay, ct) => Task.Delay(delay, ct);

    public async Task<RunResult> RunOnceAsync(bool dryRun, CancellationToken ct)
    {
        var counts = new ResponseCounts();
        try
        {
            return await RunCoreAsync(dryRun, counts, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogWarning(
                "Run stopped: {Declined} declined, {Tentative} tentative before stopping",
                counts.Declined,
                counts.Tentative);
            throw;
        }
    }

    private async Task<RunResult> RunCoreAsync(bool dryRun, ResponseCounts counts, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant();
        var handleCreatedAfter = HandleCreatedAfter(dryRun, now);

        WorkingHours hours;
        try
        {
            hours = await mailbox.ReadWorkingHoursAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError("Reading working hours failed, so this run answered nothing: {Reason}", ErrorText.Describe(ex));
            return Skipped();
        }

        var hoursText = DescribeHours(hours);
        _logger.LogInformation(Constants.WorkingHoursPrefix + "{WorkingHours}", hoursText);
        if (dryRun)
        {
            stdout.WriteLine(Constants.WorkingHoursPrefix + hoursText);
        }

        IReadOnlyList<Invite> invites;
        try
        {
            invites = await mailbox.ReadPendingInvitesAsync(now, now + Duration.FromDays(settings.HorizonDays), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError("Reading invites failed, so this run answered nothing: {Reason}", ErrorText.Describe(ex));
            return Skipped();
        }

        var wouldAnswer = invites
            .Where(invite => StartsAt(invite, hours.Zone) > now)
            .Select(invite => new PlannedResponse(invite, decider.Decide(invite, hours)))
            .Where(p => p.Decision != Decision.None)
            .OrderBy(p => p.Invite.Start)
            .ToList();
        var planned = wouldAnswer.Where(p => p.Invite.Created >= handleCreatedAfter).ToList();

        if (dryRun)
        {
            foreach (var p in wouldAnswer)
            {
                var line = DescribeForDryRun(p, hours.Zone);
                stdout.WriteLine(p.Invite.Created >= handleCreatedAfter ? line : $"{Constants.DryRunHeld} {line}");
            }
            var held = wouldAnswer.Count - planned.Count;
            if (held > 0)
            {
                _logger.LogInformation(
                    "Dry run: {Held} invites created before the first run are held back and a real run leaves them alone",
                    held);
            }
        }

        if (planned.Count > settings.MaxResponsesPerRun)
        {
            _logger.LogError(
                "This run would answer {Count} invites, more than " + Constants.MaxResponsesPerRunKey
                + " ({Max}), so it answered none. Check your Outlook working hours and settings, or raise "
                + Constants.MaxResponsesPerRunKey + " if that many is expected.",
                planned.Count,
                settings.MaxResponsesPerRun);
            return Skipped();
        }

        var result = dryRun ? CountPlanned(planned) : await RespondAllAsync(planned, counts, ct);
        _logger.LogInformation(
            "Run finished: {Declined} declined, {Tentative} tentative, {LeftAlone} left alone, dry run {DryRun}",
            result.Declined,
            result.Tentative,
            result.LeftAlone,
            dryRun);
        return result;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromMinutes(settings.PollMinutes);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await RunOnceAsync(false, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogError("Run failed: {Reason}", ErrorText.Describe(ex));
            }
            await Delay(interval, ct);
        }
    }

    private Instant HandleCreatedAfter(bool dryRun, Instant now)
    {
        if (settings.HandleExistingInvites)
        {
            return Instant.MinValue;
        }
        return dryRun ? marker.Read() ?? now : marker.GetOrCreate(now);
    }

    private async Task<RunResult> RespondAllAsync(
        IReadOnlyList<PlannedResponse> planned, ResponseCounts counts, CancellationToken ct)
    {
        foreach (var p in planned)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var outcome = await mailbox.RespondAsync(p.Invite.EventId, p.Decision, settings.Message, ct);
                if (outcome == ResponseOutcome.Gone)
                {
                    counts.LeftAlone++;
                    _logger.LogInformation(
                        "An invite was gone when answering it (removed, or already answered), so it was left alone");
                }
                else if (p.Decision == Decision.Decline)
                {
                    counts.Declined++;
                }
                else
                {
                    counts.Tentative++;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                counts.Failed++;
                _logger.LogWarning("Answering an invite failed: {Reason}", ErrorText.Describe(ex));
            }
        }
        return new RunResult(counts.Declined, counts.Tentative, counts.Failed, false, counts.LeftAlone);
    }

    private static Instant StartsAt(Invite invite, DateTimeZone zone) =>
        invite.IsAllDay && invite.AllDayStart is { } day
            ? day.AtStartOfDayInZone(zone).ToInstant()
            : invite.Start;

    private static string DescribeHours(WorkingHours hours)
    {
        var days = hours.Days.Order().Select(d => d.ToString()[..3]);
        return $"{string.Join(", ", days)} {TimePattern.Format(hours.Start)}-{TimePattern.Format(hours.End)} {hours.Zone.Id}";
    }

    private static RunResult CountPlanned(IReadOnlyList<PlannedResponse> planned) =>
        new(
            planned.Count(p => p.Decision == Decision.Decline),
            planned.Count(p => p.Decision == Decision.Tentative),
            0,
            false);

    private static RunResult Skipped() => new(0, 0, 0, true);

    private static string DescribeForDryRun(PlannedResponse p, DateTimeZone zone)
    {
        var action = p.Decision == Decision.Decline ? Constants.DryRunDecline : Constants.DryRunTentative;
        if (p.Invite.IsAllDay)
        {
            var day = p.Invite.AllDayStart ?? p.Invite.Start.InUtc().Date;
            return $"{action} {DatePattern.Format(day)} {Constants.DryRunAllDay}";
        }
        return $"{action} {DateTimePattern.Format(p.Invite.Start.InZone(zone).LocalDateTime)}";
    }

    private sealed record PlannedResponse(Invite Invite, Decision Decision);

    private sealed class ResponseCounts
    {
        public int Declined { get; set; }

        public int Tentative { get; set; }

        public int Failed { get; set; }

        public int LeftAlone { get; set; }
    }
}
