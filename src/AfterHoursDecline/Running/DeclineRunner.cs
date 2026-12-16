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

    private async Task<Plan> PlanAsync(bool dryRun, TextWriter hoursOutput, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant();

        MailboxHours mailboxHours;
        try
        {
            mailboxHours = await mailbox.ReadWorkingHoursAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError("Reading working hours failed, so this run answered nothing: {Reason}", ErrorText.Describe(ex));
            return Plan.Stop(Skipped(ErrorText.Describe(ex), SignInOf(ex)));
        }

        if (mailboxHours.ServerTime is { } serverTime)
        {
            var skew = Duration.Max(now - serverTime, serverTime - now);
            if (skew > Duration.FromMinutes(Constants.MaxClockSkewMinutes))
            {
                _logger.LogWarning(
                    "The computer clock is off by {Minutes} minutes from Microsoft's clock, so this run answered nothing. "
                    + "Set the computer clock right, then run again.",
                    (int)Math.Round(skew.TotalMinutes));
                return Plan.Stop(Skipped(string.Format(Constants.ClockSkewProblem, (int)Math.Round(skew.TotalMinutes))));
            }
        }
        else
        {
            _logger.LogInformation("Microsoft's reply had no Date header, so the clock check was skipped");
        }

        var hours = mailboxHours.Hours;
        var handleCreatedAfter = await HandleCreatedAfterAsync(dryRun, mailboxHours.ServerTime ?? now, ct);

        var hoursText = DescribeHours(hours);
        _logger.LogInformation(Constants.WorkingHoursPrefix + "{WorkingHours}", hoursText);
        hoursOutput.WriteLine(Constants.WorkingHoursPrefix + hoursText);

        PendingInvites read;
        try
        {
            read = await mailbox.ReadPendingInvitesAsync(now, now + Duration.FromDays(settings.HorizonDays), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError("Reading invites failed, so this run answered nothing: {Reason}", ErrorText.Describe(ex));
            return Plan.Stop(Skipped(ErrorText.Describe(ex), SignInOf(ex), hours));
        }

        var units = await PlanUnitsAsync(read, hours, now, handleCreatedAfter, dryRun, ct);
        var planned = units
            .SelectMany(unit => unit)
            .Where(a => a.First.Created >= handleCreatedAfter)
            .OrderBy(a => a.First.Start)
            .ToList();
        WarnAboutOrganizersWithoutAddress(planned);
        return new Plan(null, now, hours, handleCreatedAfter, read, units, planned);
    }

    private async Task<RunResult> RunCoreAsync(bool dryRun, ResponseCounts counts, CancellationToken ct)
    {
        var plan = await PlanAsync(dryRun, dryRun ? stdout : TextWriter.Null, ct);
        if (plan.Stopped is { } stopped)
        {
            return stopped;
        }
        var hours = plan.Hours!;
        var handleCreatedAfter = plan.HandleCreatedAfter;
        var wouldAnswer = plan.Units;
        var planned = plan.Planned;

        if (dryRun)
        {
            var all = wouldAnswer.SelectMany(unit => unit).OrderBy(a => a.First.Start).ToList();
            foreach (var a in all)
            {
                var line = DescribeForDryRun(a, hours.Zone);
                stdout.WriteLine(a.First.Created >= handleCreatedAfter ? line : $"{Constants.DryRunHeld} {line}");
            }
            var held = all.Count - planned.Count;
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
                "This run would send {Count} answers, more than " + SettingNames.MaxResponsesPerRun
                + " ({Max}), so it sent none. Check your Outlook working hours and settings, or raise "
                + SettingNames.MaxResponsesPerRun + " if that many is expected.",
                planned.Count,
                settings.MaxResponsesPerRun);
            return Skipped(string.Format(Constants.OverCapProblem, planned.Count, settings.MaxResponsesPerRun), hours: hours);
        }

        var result = dryRun ? CountPlanned(planned, hours) : await RespondAllAsync(planned, hours, counts, ct);
        _logger.LogInformation(
            "Run finished: {Declined} declined, {Tentative} tentative, {LeftAlone} left alone, dry run {DryRun}",
            result.Declined,
            result.Tentative,
            result.LeftAlone,
            dryRun);
        return result;
    }

    public async Task<PreviewResult> PreviewAsync(CancellationToken ct)
    {
        var plan = await PlanAsync(true, TextWriter.Null, ct);
        var checkedAt = StatusHours.FormatUtc(clock.GetCurrentInstant());
        if (plan.Stopped is { } stopped)
        {
            var stoppedHours = stopped.Hours is null ? null : StatusHours.From(stopped.Hours, clock.GetCurrentInstant());
            return new PreviewResult(
                checkedAt, settings.HorizonDays, 0, 0, settings.MaxResponsesPerRun, false, [], stoppedHours,
                stopped.Problem, stopped.SignIn);
        }
        var hours = plan.Hours!;
        var rows = plan.Units
            .SelectMany(unit => unit)
            .Select(a => PreviewRowOf(a, a.First.Created >= plan.HandleCreatedAfter, hours))
            .Concat(plan.Read!.Invites
                .Where(i => !i.IsInSeries && StartsAt(i, hours.Zone) > plan.Now)
                .Where(i => decider.Explain(i, hours) is { Decision: Decision.None, Reason: DecisionReason.PartlyOutside })
                .Select(i => PreviewRowOf(i, PreviewAction.LeaveAlone, DecisionReason.PartlyOutside, hours)))
            .OrderBy(row => row.Start)
            .ToList();
        return new PreviewResult(
            checkedAt,
            settings.HorizonDays,
            plan.Read!.Invites.Count,
            plan.Planned.Count,
            settings.MaxResponsesPerRun,
            plan.Planned.Count > settings.MaxResponsesPerRun,
            rows,
            StatusHours.From(hours, plan.Now),
            null,
            null);
    }

    private PreviewRow PreviewRowOf(PlannedAnswer answer, bool sent, WorkingHours hours)
    {
        var action = (answer.Decision, answer.IsSeries) switch
        {
            _ when !sent => PreviewAction.Wait,
            (Decision.Decline, true) => PreviewAction.DeclineSeries,
            (Decision.Decline, false) => PreviewAction.Decline,
            (_, true) => PreviewAction.TentativeSeries,
            _ => PreviewAction.Tentative
        };
        return PreviewRowOf(answer.First, action, decider.Explain(answer.First, hours).Reason, hours, answer.IsSeries);
    }

    private static PreviewRow PreviewRowOf(
        Invite invite, PreviewAction action, DecisionReason reason, WorkingHours hours, bool series = false) =>
        new(
            invite.Start,
            invite.IsAllDay,
            invite.Subject,
            invite.OrganizerAddress,
            series,
            action,
            reason,
            reason == DecisionReason.NotWorkingDay
                ? (invite.AllDayStart ?? invite.Start.InZone(hours.Zone).Date).DayOfWeek.ToString()
                : null,
            reason switch
            {
                DecisionReason.BeforeHours => TimePattern.Format(hours.Start),
                DecisionReason.AfterHours => TimePattern.Format(hours.End),
                _ => null
            });

    public Task<RunResult> RunPollAsync(CancellationToken ct) => RunOnceAsync(false, ct);

    private void WarnAboutOrganizersWithoutAddress(IReadOnlyList<PlannedAnswer> planned)
    {
        if (settings.Allow.Domains.Count == 0 && settings.Allow.Organizers.Count == 0)
        {
            return;
        }
        var count = planned.Count(a => !a.First.OrganizerAddress.Contains(Constants.EmailSeparator));
        if (count > 0)
        {
            _logger.LogWarning(
                "{Count} invites to answer have an organizer address without '" + Constants.EmailSeparator
                + "' (an old Exchange address), so allow.domains and allow.organizers can't match them",
                count);
        }
    }

    private async Task<Instant> HandleCreatedAfterAsync(bool dryRun, Instant firstRunTime, CancellationToken ct)
    {
        if (settings.HandleExistingInvites)
        {
            return Instant.MinValue;
        }
        var accountId = await mailbox.ReadAccountIdAsync(ct);
        var saved = marker.Read();
        var otherAccount = saved is not null && saved.AccountId != accountId;
        if (dryRun)
        {
            if (otherAccount)
            {
                _logger.LogInformation(
                    "The saved first-run time is for another account or has no account. "
                    + "The first-run time is reset on the next real run, so this dry run holds every invite created before now");
                return firstRunTime;
            }
            return saved?.Time ?? firstRunTime;
        }
        var handleAfter = marker.GetOrCreate(firstRunTime, accountId);
        if (otherAccount)
        {
            _logger.LogInformation(
                "The saved first-run time was for another account or had no account, so the first-run time was reset to now");
        }
        return handleAfter;
    }

    private async Task<RunResult> RespondAllAsync(
        IReadOnlyList<PlannedAnswer> planned, WorkingHours hours, ResponseCounts counts, CancellationToken ct)
    {
        foreach (var a in planned)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var outcome = a.SeriesChangeKey is { } changeKey
                    ? await mailbox.RespondToSeriesAsync(a.EventId, changeKey, a.Decision, settings.Message, ct)
                    : await mailbox.RespondAsync(a.First, a.Decision, settings.Message, ct);
                if (outcome == ResponseOutcome.Gone)
                {
                    counts.LeftAlone++;
                    _logger.LogInformation(
                        "An invite was gone when answering it (removed, or already answered), so it was left alone");
                }
                else if (outcome == ResponseOutcome.Changed)
                {
                    counts.LeftAlone++;
                    _logger.LogInformation(
                        "An invite changed since it was read (answered, moved or cancelled), so it was left alone");
                }
                else if (a.Decision == Decision.Decline)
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
        return new RunResult(counts.Declined, counts.Tentative, counts.Failed, false, counts.LeftAlone, Hours: hours);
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

    private static RunResult CountPlanned(IReadOnlyList<PlannedAnswer> planned, WorkingHours hours) =>
        new(
            planned.Count(a => a.Decision == Decision.Decline),
            planned.Count(a => a.Decision == Decision.Tentative),
            0,
            false,
            Hours: hours);

    private static RunResult Skipped(string problem, SignInFailure? signIn = null, WorkingHours? hours = null) =>
        new(0, 0, 0, true, Problem: problem, SignIn: signIn, Hours: hours);

    private static SignInFailure? SignInOf(Exception ex) => (ex as DeclineConfigurationException)?.SignIn;

    private static string DescribeForDryRun(PlannedAnswer a, DateTimeZone zone)
    {
        var action = a.Decision == Decision.Decline ? Constants.DryRunDecline : Constants.DryRunTentative;
        if (a.IsSeries)
        {
            action = $"{action} {Constants.DryRunSeries}";
        }
        if (a.First.IsAllDay)
        {
            var day = a.First.AllDayStart ?? a.First.Start.InUtc().Date;
            return $"{action} {DatePattern.Format(day)} {Constants.DryRunAllDay}";
        }
        return $"{action} {DateTimePattern.Format(a.First.Start.InZone(zone).LocalDateTime)}";
    }

    private async Task<List<List<PlannedAnswer>>> PlanUnitsAsync(
        PendingInvites read, WorkingHours hours, Instant now, Instant handleCreatedAfter, bool dryRun, CancellationToken ct)
    {
        var units = new List<List<PlannedAnswer>>();
        foreach (var invite in read.Invites.Where(i => !i.IsInSeries && StartsAt(i, hours.Zone) > now))
        {
            var decision = decider.Decide(invite, hours);
            if (decision != Decision.None)
            {
                units.Add([new PlannedAnswer(invite.EventId, decision, invite)]);
            }
        }
        foreach (var series in read.Invites.Where(i => i.IsInSeries).GroupBy(i => i.SeriesMasterId!))
        {
            var unit = await PlanSeriesAsync(series.Key, series.ToList(), read, hours, now, handleCreatedAfter, dryRun, ct);
            if (unit.Count > 0)
            {
                units.Add(unit);
            }
        }
        return units;
    }

    private async Task<List<PlannedAnswer>> PlanSeriesAsync(
        string seriesMasterId,
        IReadOnlyList<Invite> occurrences,
        PendingInvites read,
        WorkingHours hours,
        Instant now,
        Instant handleCreatedAfter,
        bool dryRun,
        CancellationToken ct)
    {
        var upcoming = occurrences
            .Where(i => StartsAt(i, hours.Zone) > now)
            .OrderBy(i => i.Start)
            .Select(i => new PlannedAnswer(i.EventId, decider.Decide(i, hours), i))
            .ToList();
        var answers = upcoming.Where(a => a.Decision != Decision.None).ToList();
        if (answers.Count == 0)
        {
            return [];
        }
        var created = answers.Select(a => a.First.Created >= handleCreatedAfter).Distinct().ToList();
        var oneAnswer = !read.SeriesNotAllPending.Contains(seriesMasterId)
            && answers.Count == upcoming.Count
            && answers.All(a => a.Decision == answers[0].Decision)
            && created.Count == 1;
        if (!oneAnswer)
        {
            return OneByOne(answers, hours, now);
        }
        if (upcoming.Count < occurrences.Count)
        {
            if (created[0])
            {
                _logger.LogInformation(
                    "A recurring series has a meeting in progress, so the series is answered after that meeting ends");
            }
            return [];
        }
        if (!created[0] && !dryRun)
        {
            return [];
        }
        var changeKey = await WholeSeriesChangeKeyAsync(
            seriesMasterId, answers[0].Decision, created[0], hours, now, handleCreatedAfter, ct);
        if (changeKey is null)
        {
            return OneByOne(answers, hours, now);
        }
        return [new PlannedAnswer(seriesMasterId, answers[0].Decision, answers[0].First, changeKey)];
    }

    private static List<PlannedAnswer> OneByOne(List<PlannedAnswer> answers, WorkingHours hours, Instant now)
    {
        var until = now + Duration.FromDays(Constants.SeriesFallbackDays);
        return answers.Where(a => StartsAt(a.First, hours.Zone) < until).ToList();
    }

    private async Task<string?> WholeSeriesChangeKeyAsync(
        string seriesMasterId,
        Decision decision,
        bool createdAfterFirstRun,
        WorkingHours hours,
        Instant now,
        Instant handleCreatedAfter,
        CancellationToken ct)
    {
        var to = now + Duration.FromDays(Constants.SeriesCheckDays);
        SeriesRead series;
        try
        {
            series = await mailbox.ReadSeriesAsync(seriesMasterId, now, to, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(
                "Reading a recurring series failed, so its meetings are answered one by one: {Reason}", ErrorText.Describe(ex));
            return null;
        }
        var whole = !string.IsNullOrEmpty(series.ChangeKey)
            && series.MasterPending
            && series.AllInstancesPending
            && series.Instances.Count > 0
            && series.Instances.All(i =>
                StartsAt(i, hours.Zone) > now
                && (i.Created >= handleCreatedAfter) == createdAfterFirstRun
                && decider.Decide(i, hours) == decision);
        if (!whole)
        {
            _logger.LogInformation(
                "A recurring series has meetings in the next year that get a different answer or can't be answered as a series, "
                + "so its meetings are answered one by one");
            return null;
        }
        return series.ChangeKey;
    }

    private sealed record Plan(
        RunResult? Stopped,
        Instant Now,
        WorkingHours? Hours,
        Instant HandleCreatedAfter,
        PendingInvites? Read,
        List<List<PlannedAnswer>> Units,
        List<PlannedAnswer> Planned)
    {
        public static Plan Stop(RunResult result) => new(result, default, null, default, null, [], []);
    }

    private sealed record PlannedAnswer(string EventId, Decision Decision, Invite First, string? SeriesChangeKey = null)
    {
        public bool IsSeries => SeriesChangeKey is not null;
    }

    private sealed class ResponseCounts
    {
        public int Declined { get; set; }

        public int Tentative { get; set; }

        public int Failed { get; set; }

        public int LeftAlone { get; set; }
    }
}
