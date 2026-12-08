using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Graph.Models.ODataErrors;
using NodaTime;
using NodaTime.Testing;

namespace AfterHoursDecline.Tests;

public sealed class DeclineRunnerTests : IDisposable
{
    private const string Message = "Outside my working hours.";

    private static readonly DateTimeZone Pacific = DateTimeZoneProviders.Tzdb["America/Los_Angeles"];
    private static readonly Instant Now = Local(12, 7, 9, 0);
    private static readonly Instant MarkerTime = Instant.FromUtc(2026, 12, 1, 0, 0);
    private static readonly Instant CreatedAfterMarker = Instant.FromUtc(2026, 12, 5, 10, 0);
    private static readonly Instant CreatedBeforeMarker = Instant.FromUtc(2026, 11, 20, 10, 0);

    private static readonly WorkingHours MondayToFriday = new(
        new HashSet<IsoDayOfWeek>
        {
            IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday
        },
        new LocalTime(8, 0),
        new LocalTime(17, 0),
        Pacific);

    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "ahd-runner-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeMailbox _mailbox = new(MondayToFriday);
    private readonly CapturingLogger<DeclineRunner> _logger = new();
    private readonly StringWriter _stdout = new();

    private string MarkerPath => Path.Combine(_dataDir, "first-run.txt");

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, true);
        }
    }

    private static Instant Local(int month, int day, int hour, int minute = 0) =>
        new LocalDateTime(2026, month, day, hour, minute).InZoneStrictly(Pacific).ToInstant();

    private static Invite Timed(
        string id,
        Instant start,
        Instant end,
        string subject,
        string organizer,
        Instant? created = null) =>
        new(id, start, end, false, null, null, subject, organizer, created ?? CreatedAfterMarker);

    private static Invite Weekend(Instant? created = null) =>
        Timed("evt-weekend-7f3a", Local(12, 12, 7, 30), Local(12, 12, 8, 0), "Quarterly budget review", "pat@example.com", created);

    private static Invite Evening(Instant? created = null) =>
        Timed("evt-evening-91bc", Local(12, 9, 18, 0), Local(12, 9, 18, 30), "Late vendor call", "lee@example.com", created);

    private static Invite Inside(string id = "evt-inside-55d0") =>
        Timed(id, Local(12, 8, 10, 0), Local(12, 8, 10, 30), "Design review", "sam@example.com");

    private static Invite WeekendAllDay(Instant? created = null) =>
        new(
            "evt-allday-c2e8",
            Instant.FromUtc(2026, 12, 12, 0, 0),
            Instant.FromUtc(2026, 12, 14, 0, 0),
            true,
            new LocalDate(2026, 12, 12),
            new LocalDate(2026, 12, 14),
            "Weekend retreat",
            "kim@example.com",
            created ?? CreatedAfterMarker);

    private static DeclineSettings Settings(
        ResponseAction action = ResponseAction.Decline,
        bool handleExistingInvites = false,
        int maxResponsesPerRun = 20,
        string? message = Message,
        PartlyOutsidePolicy partlyOutside = PartlyOutsidePolicy.Ignore) =>
        new(60, 5, action, partlyOutside, message, handleExistingInvites, maxResponsesPerRun, new AllowList([], [], []));

    private DeclineRunner Runner(DeclineSettings? settings = null)
    {
        var s = settings ?? Settings();
        return new DeclineRunner(
            _mailbox, new InviteDecider(s), s, new FirstRunMarker(_dataDir), new FakeClock(Now), _stdout, _logger);
    }

    private const string HoursLine = "Working hours: Mon, Tue, Wed, Thu, Fri 08:00-17:00 America/Los_Angeles";

    private IReadOnlyList<string> AnswerLines()
    {
        var lines = _stdout.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(HoursLine, lines[0]);
        return lines.Skip(1).ToList();
    }

    private void WriteMarker(Instant at)
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, at.ToString());
    }

    private void AssertNoPrivateText(string text)
    {
        foreach (var invite in _mailbox.Invites)
        {
            Assert.DoesNotContain(invite.EventId, text);
            Assert.DoesNotContain(invite.Subject, text);
            Assert.DoesNotContain(invite.OrganizerAddress, text);
        }
        Assert.DoesNotContain("example.com", text);
        Assert.DoesNotContain("evt-", text);
    }

    [Fact]
    public async Task RunOnce_AnswersInvitesOutsideHoursOneByOneWithMessage()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Inside(), Evening()]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), result);
        Assert.Equal(
            [
                new SentResponse("evt-weekend-7f3a", Decision.Decline, Message),
                new SentResponse("evt-evening-91bc", Decision.Decline, Message)
            ],
            _mailbox.Responses.OrderByDescending(r => r.EventId));
    }

    [Fact]
    public async Task RunOnce_TentativeAction_MarksTentative()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var result = await Runner(Settings(ResponseAction.Tentative)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 2, 0, false), result);
        Assert.All(_mailbox.Responses, r => Assert.Equal(Decision.Tentative, r.Decision));
    }

    [Fact]
    public async Task RunOnce_ReadsFromNowToHorizon()
    {
        WriteMarker(MarkerTime);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new ReadRange(Now, Now + Duration.FromDays(60)), Assert.Single(_mailbox.Reads));
    }

    [Fact]
    public async Task RunOnce_WorkingHoursReadFails_SkipsWithNoResponses()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);
        _mailbox.HoursError = new ODataError
        {
            ResponseStatusCode = 503,
            Error = new MainError { Code = "ServiceUnavailable", Message = "Quarterly budget review pat@example.com" }
        };

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(_mailbox.Responses);
        Assert.Contains("503", _logger.AllText());
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task RunOnce_WorkingHoursNotSet_LogsOwnerFacingMessage()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(Weekend());
        _mailbox.HoursError = new DeclineConfigurationException("Set your working hours in Outlook.");

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(_mailbox.Responses);
        Assert.Contains("Set your working hours in Outlook.", _logger.AllText());
    }

    [Fact]
    public async Task RunOnce_InviteReadFails_SkipsWithNoResponses()
    {
        WriteMarker(MarkerTime);
        _mailbox.InvitesError = new HttpRequestException("Quarterly budget review");

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, true), result);
        Assert.Empty(_mailbox.Responses);
        Assert.Contains(nameof(HttpRequestException), _logger.AllText());
        Assert.DoesNotContain("Quarterly", _logger.AllText());
    }

    [Fact]
    public async Task RunOnce_MoreResponsesThanCap_SendsNoneAndLogsOwnerFacingError()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var result = await Runner(Settings(maxResponsesPerRun: 1)).RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(_mailbox.Responses);
        var error = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("maxResponsesPerRun", error.Message);
        Assert.Contains("2", error.Message);
    }

    [Fact]
    public async Task RunOnce_CapCountsOnlyPlannedResponses()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);
        _mailbox.Invites.AddRange(Enumerable.Range(1, 5).Select(i => Inside($"evt-inside-{i}")));

        var result = await Runner(Settings(maxResponsesPerRun: 2)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), result);
        Assert.Equal(2, _mailbox.Responses.Count);
    }

    [Fact]
    public async Task RunOnce_ResponseFails_LogsStatusAndCodeAndContinues()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);
        _mailbox.RespondError = id => id == "evt-weekend-7f3a"
            ? new ODataError
            {
                ResponseStatusCode = 409,
                Error = new MainError { Code = "ErrorIrresolvableConflict", Message = "Quarterly budget review evt-weekend-7f3a" }
            }
            : null;

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 1, false), result);
        Assert.Equal("evt-evening-91bc", Assert.Single(_mailbox.Responses).EventId);
        var text = _logger.AllText();
        Assert.Contains("409", text);
        Assert.Contains("ErrorIrresolvableConflict", text);
        AssertNoPrivateText(text);
    }

    [Fact]
    public async Task RunOnce_InviteGoneWhenAnswered_IsLeftAloneAndNotAFailure()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);
        _mailbox.RespondOutcome = id => id == "evt-weekend-7f3a" ? ResponseOutcome.Gone : ResponseOutcome.Sent;

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, 1), result);
        Assert.Equal(Constants.ExitOk, result.ExitCode);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("gone"));
        Assert.DoesNotContain(_logger.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Contains(_logger.Entries, e => e.Message == "Run finished: 1 declined, 0 tentative, 1 left alone, dry run False");
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task DryRun_PrintsLocalTimesAndSendsNothing()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Inside(), Evening(), WeekendAllDay()]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Empty(_mailbox.Responses);
        Assert.Equal(new RunResult(3, 0, 0, false), result);
        Assert.Equal(
            ["decline 2026-12-09 18:00", "decline 2026-12-12 all day", "decline 2026-12-12 07:30"],
            AnswerLines());
        AssertNoPrivateText(_stdout.ToString());
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task DryRun_Tentative_PrintsTentative()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(Evening());

        await Runner(Settings(ResponseAction.Tentative)).RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(["tentative 2026-12-09 18:00"], AnswerLines());
    }

    [Fact]
    public async Task DryRun_NoMarker_UsesNowAndCreatesNoMarker()
    {
        _mailbox.Invites.AddRange([Weekend(), Evening(Now + Duration.FromMinutes(1))]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), result);
        Assert.Equal(
            ["decline 2026-12-09 18:00", "held decline 2026-12-12 07:30"],
            AnswerLines());
        Assert.Empty(_mailbox.Responses);
        Assert.False(File.Exists(MarkerPath));
        Assert.False(Directory.Exists(_dataDir));
    }

    [Fact]
    public async Task DryRun_FreshStart_OldOutOfHoursInvite_PrintsOneHeldLine()
    {
        _mailbox.Invites.AddRange([Weekend(CreatedBeforeMarker), Inside()]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false), result);
        Assert.Equal(["held decline 2026-12-12 07:30"], AnswerLines());
        Assert.Empty(_mailbox.Responses);
        Assert.False(File.Exists(MarkerPath));
        Assert.False(Directory.Exists(_dataDir));
        AssertNoPrivateText(_stdout.ToString());
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task RealRun_FreshStart_OldOutOfHoursInvite_SendsNothing()
    {
        _mailbox.Invites.AddRange([Weekend(CreatedBeforeMarker), Inside()]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false), result);
        Assert.Empty(_mailbox.Responses);
        Assert.Empty(_stdout.ToString());
    }

    [Fact]
    public async Task DryRun_HeldInvites_ShowAllDayAndTentativeAndDoNotCountTowardTheCap()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(
        [
            Weekend(CreatedBeforeMarker),
            WeekendAllDay(CreatedBeforeMarker),
            Evening(CreatedAfterMarker)
        ]);

        var result = await Runner(Settings(ResponseAction.Tentative, maxResponsesPerRun: 1))
            .RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(0, 1, 0, false), result);
        Assert.Equal(
            ["tentative 2026-12-09 18:00", "held tentative 2026-12-12 all day", "held tentative 2026-12-12 07:30"],
            AnswerLines());
        Assert.Empty(_mailbox.Responses);
        Assert.DoesNotContain(_logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task DryRun_OverCap_SendsNothingAndLogsError()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var result = await Runner(Settings(maxResponsesPerRun: 1)).RunOnceAsync(true, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(_mailbox.Responses);
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Equal(
            ["decline 2026-12-09 18:00", "decline 2026-12-12 07:30"],
            AnswerLines());
    }

    [Fact]
    public async Task FirstRealRun_CreatesMarkerAtNowAndLeavesOlderInvites()
    {
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false), result);
        Assert.Empty(_mailbox.Responses);
        Assert.Equal(Now, new FirstRunMarker(_dataDir).Read());
    }

    [Fact]
    public async Task RunOnce_CutoffComesFromMarker()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(CreatedBeforeMarker), Evening(CreatedAfterMarker)]);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal("evt-evening-91bc", Assert.Single(_mailbox.Responses).EventId);
        Assert.Equal(MarkerTime, new FirstRunMarker(_dataDir).Read());
    }

    [Fact]
    public async Task RunOnce_HandleExistingInvites_UsesNoCutoff()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(CreatedBeforeMarker), Evening(Instant.FromUtc(2020, 1, 1, 0, 0))]);

        var result = await Runner(Settings(handleExistingInvites: true)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), result);
    }

    [Fact]
    public async Task FirstRealRun_HandleExistingInvites_AnswersOlderInvitesAndCreatesNoMarker()
    {
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var result = await Runner(Settings(handleExistingInvites: true)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), result);
        Assert.False(File.Exists(MarkerPath));
    }

    [Fact]
    public async Task RunOnce_HandleExistingInvites_DoesNotReadACorruptMarker()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "not a time");
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var real = await Runner(Settings(handleExistingInvites: true)).RunOnceAsync(false, CancellationToken.None);
        var dry = await Runner(Settings(handleExistingInvites: true)).RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), real);
        Assert.Equal(new RunResult(2, 0, 0, false), dry);
        Assert.Equal("not a time", File.ReadAllText(MarkerPath));
    }

    [Fact]
    public async Task RunOnce_InviteAlreadyStarted_IsLeftAlone()
    {
        WriteMarker(MarkerTime);
        var started = Timed("evt-started-0a1b", Now - Duration.FromHours(2), Now + Duration.FromHours(1), "Early call", "pat@example.com");
        var startsNow = Timed("evt-now-0a1c", Now, Now + Duration.FromHours(9), "Long call", "pat@example.com");
        var later = Timed("evt-later-0a1d", Local(12, 7, 16, 30), Local(12, 7, 17, 30), "Late call", "pat@example.com");
        _mailbox.Invites.AddRange([started, startsNow, later]);
        var settings = Settings(partlyOutside: PartlyOutsidePolicy.Decline);

        var result = await Runner(settings).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), result);
        Assert.Equal("evt-later-0a1d", Assert.Single(_mailbox.Responses).EventId);
        Assert.Equal(Decision.Decline, new InviteDecider(settings).Decide(started, MondayToFriday));
    }

    [Fact]
    public async Task RunOnce_CancelledWhileResponding_StopsAndSendsNoMore()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening(), WeekendAllDay()]);
        using var cts = new CancellationTokenSource();
        _mailbox.AfterRespond = _ => cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Runner().RunOnceAsync(false, cts.Token));

        Assert.Single(_mailbox.Responses);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Warning && e.Message == "Run stopped: 1 declined, 0 tentative before stopping");
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains("failed"));
        Assert.DoesNotContain(_logger.Entries, e => e.Message.StartsWith("Run finished"));
        AssertNoPrivateText(_logger.AllText());
    }

    [Theory]
    [InlineData(2, 1, 0, false, 0)]
    [InlineData(0, 0, 0, false, 0)]
    [InlineData(1, 0, 1, false, 1)]
    [InlineData(0, 0, 0, true, 1)]
    public void RunResult_ExitCode_IsOneWhenSkippedOrAnyResponseFailed(
        int declined, int tentative, int failed, bool skipped, int exitCode)
    {
        Assert.Equal(exitCode, new RunResult(declined, tentative, failed, skipped).ExitCode);
    }

    [Fact]
    public async Task RunOnce_LogsRunFinishedWithCountsOnly()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Inside(), Evening(), WeekendAllDay()]);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Contains(_logger.Entries, e => e.Message == "Run finished: 3 declined, 0 tentative, 0 left alone, dry run False");
        AssertNoPrivateText(_logger.AllText());
        Assert.Empty(_stdout.ToString());
    }

    [Fact]
    public async Task RunAsync_FailedPoll_LogsAndWaitsForTheNext()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, "not a time");
        using var cts = new CancellationTokenSource();
        var delays = new List<TimeSpan>();
        var runner = Runner();
        runner.Delay = (delay, ct) =>
        {
            delays.Add(delay);
            if (delays.Count == 2)
            {
                cts.Cancel();
            }
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(cts.Token));

        Assert.Equal([TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5)], delays);
        Assert.Equal(2, _logger.Entries.Count(e => e.Level == LogLevel.Error && e.Message.Contains("first-run.txt")));
    }

    [Fact]
    public async Task RunAsync_ReadFailure_KeepsPolling()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(Weekend());
        _mailbox.InvitesError = new HttpRequestException("network");
        using var cts = new CancellationTokenSource();
        var polls = 0;
        var runner = Runner();
        runner.Delay = (_, ct) =>
        {
            polls++;
            _mailbox.InvitesError = null;
            if (polls == 2)
            {
                cts.Cancel();
            }
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(cts.Token));

        Assert.Equal(2, _mailbox.Reads.Count);
        Assert.Equal("evt-weekend-7f3a", Assert.Single(_mailbox.Responses).EventId);
    }

    [Fact]
    public async Task RunOnce_LogsTheWorkingHoursItRead()
    {
        WriteMarker(MarkerTime);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message == HoursLine);
        Assert.Empty(_stdout.ToString());
    }

    [Fact]
    public async Task DryRun_PrintsTheWorkingHoursLineFirst()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(Evening());

        await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(
            [HoursLine, "decline 2026-12-09 18:00"],
            _stdout.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message == HoursLine);
    }

    [Fact]
    public async Task WorkingHoursLine_ListsDaysFromMondayWithTimesAndZone()
    {
        var hours = new WorkingHours(
            new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Sunday, IsoDayOfWeek.Saturday, IsoDayOfWeek.Monday },
            new LocalTime(22, 0),
            new LocalTime(6, 30),
            DateTimeZoneProviders.Tzdb["Asia/Tokyo"]);
        var settings = Settings(handleExistingInvites: true);
        var runner = new DeclineRunner(
            new FakeMailbox(hours), new InviteDecider(settings), settings, new FirstRunMarker(_dataDir), new FakeClock(Now), _stdout, _logger);

        await runner.RunOnceAsync(true, CancellationToken.None);

        Assert.Equal("Working hours: Mon, Sat, Sun 22:00-06:30 Asia/Tokyo", _stdout.ToString().Trim());
    }

    [Fact]
    public async Task RunOnce_CreatedExactlyAtFirstRunIsAnswered_OneTickEarlierIsNot()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(MarkerTime), Evening(MarkerTime - Duration.Epsilon)]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), result);
        Assert.Equal("evt-weekend-7f3a", Assert.Single(_mailbox.Responses).EventId);
    }

    [Fact]
    public async Task RunOnce_AllDayInviteAlreadyStartedEastOfUtc_IsLeftAlone()
    {
        var tokyo = DateTimeZoneProviders.Tzdb["Asia/Tokyo"];
        var mailbox = new FakeMailbox(MondayToFriday with { Zone = tokyo });
        var saturday = new LocalDate(2026, 12, 12);
        mailbox.Invites.AddRange([AllDayOn("evt-saturday-1e2f", saturday), AllDayOn("evt-sunday-3a4b", saturday.PlusDays(1))]);
        var saturday8amTokyo = new LocalDateTime(2026, 12, 12, 8, 0).InZoneStrictly(tokyo).ToInstant();
        var settings = Settings(handleExistingInvites: true);
        var runner = new DeclineRunner(
            mailbox, new InviteDecider(settings), settings, new FirstRunMarker(_dataDir), new FakeClock(saturday8amTokyo), _stdout, _logger);

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), result);
        Assert.Equal("evt-sunday-3a4b", Assert.Single(mailbox.Responses).EventId);
    }

    private static Invite AllDayOn(string id, LocalDate day) =>
        new(
            id,
            day.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant(),
            day.PlusDays(1).AtStartOfDayInZone(DateTimeZone.Utc).ToInstant(),
            true,
            day,
            day.PlusDays(1),
            "Weekend retreat",
            "kim@example.com",
            CreatedAfterMarker);
}
